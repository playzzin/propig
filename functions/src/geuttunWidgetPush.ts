import type { DocumentData, DocumentSnapshot, Firestore, Precondition, Transaction } from 'firebase-admin/firestore';

// 그뚠앱 home-widget refresh push (stage 3-B). See docs/geuttun-widget-push.md.
// Data-only FCM messages tell the user's Android devices which widget data to re-read.
// Messages never carry user content: only the kind, the scope names and a timestamp.

export const WIDGET_PUSH_KIND = 'geuttun-widget-refresh';
export const WIDGET_PUSH_QUEUE = 'geuttunWidgetPushQueue';
export const WIDGET_PUSH_WINDOW_MS = 30_000;
export const WIDGET_PUSH_TTL_MS = 6 * 3_600_000;
export const WIDGET_PUSH_MAX_TARGETS = 20;
// Failed deliveries are retried after 30s, 60s and 120s, then dropped.
export const WIDGET_PUSH_MAX_RETRIES = 3;
// `settings` (stage 4) asks one device to apply its open change requests. Unlike the data scopes it
// goes only to the devices named in the queue's `settingsDevices`, not to every device of the user.
export const WIDGET_SCOPES = ['todo', 'habit', 'memo', 'summary', 'weather', 'market', 'settings'] as const;
export const SETTINGS_SCOPE = 'settings';
/** Devices one queue entry can name for `settings` (the user's push targets are capped the same way). */
export const WIDGET_PUSH_MAX_SETTINGS_DEVICES = WIDGET_PUSH_MAX_TARGETS;
const DEVICE_ID = /^[a-f0-9]{32}$/;
export type WidgetScope = typeof WIDGET_SCOPES[number];
export type WidgetSource = 'habit' | 'todo' | 'memo' | 'market' | 'weather';

// Firestore documents whose writes change what a home widget shows.
export const WIDGET_SOURCE_DOCUMENTS: Record<WidgetSource, string> = {
  habit: 'users/{uid}/habitTracker/workspace',
  todo: 'users/{uid}/todoListTasks/{taskId}',
  memo: 'users/{uid}/stickyNotes/{noteId}',
  market: 'users/{uid}/propigStore/marketView',
  weather: 'users/{uid}/pcWidgetSettings/weather',
};

// FCM answers that mean the token will never work again.
const DEAD_TOKEN_CODES = new Set([
  'messaging/registration-token-not-registered',
  'messaging/invalid-registration-token',
]);
const FCM_BATCH = 500;

export type WidgetPushMessage = {
  token: string;
  data: { kind: string; scopes: string; at: string };
  android: { priority: 'normal'; ttl: number };
};
export type WidgetPushSender = {
  sendEach(messages: WidgetPushMessage[]): Promise<{ responses: { success: boolean; error?: { code?: string } }[] }>;
};

// resetGen: the 그뚠 reset generation (resetAt ms, 0 = none) read when the queued changes were first recorded.
type QueueState = {
  lastSentAt?: number; pendingScopes?: string[]; dueAt?: number; attempts?: number; settingsDevices?: string[]; resetGen?: number;
};
export type Clock = () => number;

export function normalizeScopes(values: readonly unknown[]): WidgetScope[] {
  return WIDGET_SCOPES.filter(scope => values.some(value => value === scope));
}

export function encodeScopes(values: readonly unknown[]): string {
  return normalizeScopes(values).join(',');
}

// Only pinned memos appear on the memo widget, so other memo edits do not push.
export function scopesForChange(source: WidgetSource, before?: DocumentData, after?: DocumentData): WidgetScope[] {
  if (!before && !after) return [];
  switch (source) {
    case 'habit': return ['habit', 'summary'];
    case 'todo': return ['todo', 'summary'];
    case 'memo': return before?.isPinned === true || after?.isPinned === true ? ['memo'] : [];
    case 'market': return ['market'];
    case 'weather': return ['weather'];
  }
}

const queueRef = (db: Firestore, uid: string) => db.collection(WIDGET_PUSH_QUEUE).doc(uid);

/**
 * Account deletion (docs/account-deletion.md), read inside every queue transaction: whether the account is being
 * deleted (`accountDeletionLocks/{uid}`) and its current 그뚠 reset generation
 * (`users/{uid}/accountState/geuttunReset.resetAt`, ms, 0 = none). The deletion itself fires these triggers.
 * - A change made at or before the current reset never queues.
 * - Each queued entry pins the generation of its first change (`resetGen`). A retry or a scheduled flush whose
 *   pinned generation is older than the current one is dropped, and new changes never merge into such an entry,
 *   so nothing from before a reset is sent after it, even when the deletion's own queue removal raced with it.
 */
async function deletionState(tx: Transaction, db: Firestore, uid: string) {
  const [lock, reset] = await Promise.all([
    tx.get(db.collection('accountDeletionLocks').doc(uid)),
    tx.get(db.collection('users').doc(uid).collection('accountState').doc('geuttunReset')),
  ]);
  const resetAt = reset.get('resetAt') as { toMillis?: () => number } | undefined;
  return { locked: lock.exists, resetGen: typeof resetAt?.toMillis === 'function' ? resetAt.toMillis() : 0 };
}
const int = (value: unknown, fallback: number) => Number.isSafeInteger(value) ? Number(value) : fallback;
/** The pinned generation of a queue entry (an entry written before generations were pinned counts as 0). */
const pinnedGen = (state: QueueState) => int(state.resetGen, 0);
const scopesOf = (state: QueueState) => normalizeScopes(Array.isArray(state.pendingScopes) ? state.pendingScopes : []);

/** Distinct valid device IDs, keeping the newest {@link WIDGET_PUSH_MAX_SETTINGS_DEVICES}. */
export function normalizeSettingsDevices(values: readonly unknown[]): string[] {
  const ids = values.filter((value): value is string => typeof value === 'string' && DEVICE_ID.test(value));
  return [...new Set(ids)].slice(-WIDGET_PUSH_MAX_SETTINGS_DEVICES);
}
const devicesOf = (state: QueueState) => normalizeSettingsDevices(Array.isArray(state.settingsDevices) ? state.settingsDevices : []);

/** What to deliver: data scopes for every device, plus `settings` for the named devices only. [resetGen]: see deletionState. */
export type WidgetRefresh = { scopes: WidgetScope[]; settingsDevices: string[]; resetGen?: number };

export function widgetRefresh(scopes: readonly unknown[], devices: readonly unknown[] = []): WidgetRefresh {
  const settingsDevices = normalizeSettingsDevices(devices);
  const data = normalizeScopes(scopes).filter(scope => scope !== SETTINGS_SCOPE);
  return { scopes: settingsDevices.length ? normalizeScopes([...data, SETTINGS_SCOPE]) : data, settingsDevices };
}

function queued(state: QueueState, extra?: WidgetRefresh): WidgetRefresh {
  return widgetRefresh([...scopesOf(state), ...(extra?.scopes ?? [])], [...devicesOf(state), ...(extra?.settingsDevices ?? [])]);
}

const asRefresh = (value: readonly WidgetScope[] | WidgetRefresh): WidgetRefresh =>
  Array.isArray(value) ? widgetRefresh(value) : value as WidgetRefresh;

/** Delay before retry number `attempt` (1-based): 30s, 60s, 120s. */
export const retryDelayMs = (attempt: number) => WIDGET_PUSH_WINDOW_MS * 2 ** (attempt - 1);

/**
 * Coalesces one user's widget changes. The first change after a quiet window sends at once
 * (returns its scopes); later changes inside the window are merged and flushed once by
 * {@link flushDueWidgetRefreshes} when the window ends. A user gets at most one push per
 * window.
 */
export async function queueWidgetRefresh(
  db: Firestore, uid: string, scopes: readonly WidgetScope[], now: number, settingsDevices: readonly string[] = [],
  changedAt: number = now,
): Promise<WidgetRefresh | null | 'skipped'> {
  const wanted = widgetRefresh(scopes, settingsDevices);
  if (!wanted.scopes.length) return null;
  const ref = queueRef(db, uid);
  return db.runTransaction(async tx => {
    const snapshot = await tx.get(ref);
    const { locked, resetGen } = await deletionState(tx, db, uid);
    if (locked || (resetGen > 0 && changedAt <= resetGen)) return 'skipped' as const;
    const stored = (snapshot.data() ?? {}) as QueueState;
    // An entry pinned to an older generation holds changes from before the reset: never merged, never sent.
    const state: QueueState = pinnedGen(stored) < resetGen ? { lastSentAt: stored.lastSentAt } : stored;
    const lastSentAt = int(state.lastSentAt, 0);
    const pending = scopesOf(state);
    if (!pending.length && now - lastSentAt >= WIDGET_PUSH_WINDOW_MS) {
      tx.set(ref, { lastSentAt: now, pendingScopes: [], settingsDevices: [], attempts: 0, resetGen });
      return { ...wanted, resetGen };
    }
    const merged = queued(state, wanted);
    const dueAt = int(state.dueAt, Math.max(now, lastSentAt + WIDGET_PUSH_WINDOW_MS));
    tx.set(ref, {
      lastSentAt, pendingScopes: merged.scopes, settingsDevices: merged.settingsDevices, dueAt, attempts: int(state.attempts, 0), resetGen,
    });
    return null;
  });
}

/**
 * Puts scopes whose delivery failed back into the user's queue, merged with any change that
 * arrived meanwhile. `attempt` is how many retries this delivery already was; after
 * {@link WIDGET_PUSH_MAX_RETRIES} retries the failed scopes are dropped (newer changes stay
 * queued). Retries keep the 30-second window after the last push.
 */
export async function rescheduleWidgetRefresh(
  db: Firestore, uid: string, failed: readonly WidgetScope[] | WidgetRefresh, attempt: number, now: number,
): Promise<'retry' | 'dropped'> {
  const ref = queueRef(db, uid);
  const failedRefresh = asRefresh(failed);
  return db.runTransaction(async tx => {
    const snapshot = await tx.get(ref);
    // An account being deleted gets no retry (the deletion removes the queue); a delivery whose first change came
    // before the current 그뚠 reset is not retried either (generation pinned by queueWidgetRefresh).
    const { locked, resetGen } = await deletionState(tx, db, uid);
    if (locked || int(failedRefresh.resetGen, 0) < resetGen) return 'dropped' as const;
    const stored = (snapshot.data() ?? {}) as QueueState;
    const state: QueueState = pinnedGen(stored) < resetGen ? { lastSentAt: stored.lastSentAt } : stored;
    const lastSentAt = int(state.lastSentAt, 0);
    const pending = queued(state);
    const next = attempt + 1;
    if (next > WIDGET_PUSH_MAX_RETRIES) {
      if (pending.scopes.length) {
        tx.set(ref, {
          lastSentAt, pendingScopes: pending.scopes, settingsDevices: pending.settingsDevices,
          dueAt: int(state.dueAt, lastSentAt + WIDGET_PUSH_WINDOW_MS), attempts: 0, resetGen,
        });
      }
      return 'dropped';
    }
    const retryAt = Math.max(now + retryDelayMs(next), lastSentAt + WIDGET_PUSH_WINDOW_MS);
    const dueAt = pending.scopes.length ? Math.min(int(state.dueAt, retryAt), retryAt) : retryAt;
    const merged = queued(state, failedRefresh);
    tx.set(ref, { lastSentAt, pendingScopes: merged.scopes, settingsDevices: merged.settingsDevices, dueAt, attempts: next, resetGen });
    return 'retry';
  });
}

/**
 * Delivers once and settles the outcome: a thrown send or any device-level failure other
 * than a dead token re-queues the scopes with backoff. Successful devices and dead-token
 * cleanup are unaffected; a retry reaches every device again, which only re-reads data.
 */
export async function sendWidgetRefresh(
  db: Firestore, sender: WidgetPushSender, uid: string, refresh: readonly WidgetScope[] | WidgetRefresh, attempt: number, clock: Clock,
): Promise<'sent' | 'retry' | 'dropped'> {
  const wanted = asRefresh(refresh);
  let retry: boolean;
  try { retry = (await deliverWidgetRefresh(db, sender, uid, wanted.scopes, clock(), wanted.settingsDevices)).transient > 0; }
  catch { retry = true; }
  if (!retry) return 'sent';
  return rescheduleWidgetRefresh(db, uid, wanted, attempt, clock());
}

/**
 * Finds users whose window has ended as of the sweep start, then claims and sends each one
 * stamping the time it is actually processed, so a slow sweep never sends to a user sooner
 * than one window after their previous push.
 */
export async function flushDueWidgetRefreshes(
  db: Firestore, clock: Clock, sender: WidgetPushSender, limit = 200,
): Promise<{ claimed: number; sent: number; retried: number; dropped: number }> {
  const startedAt = clock();
  const due = await db.collection(WIDGET_PUSH_QUEUE).where('dueAt', '<=', startedAt).orderBy('dueAt').limit(limit).get();
  const result = { claimed: 0, sent: 0, retried: 0, dropped: 0 };
  for (const entry of due.docs) {
    const claim = await db.runTransaction(async tx => {
      const now = clock();
      const state = ((await tx.get(entry.ref)).data() ?? {}) as QueueState;
      if (!Number.isSafeInteger(state.dueAt) || Number(state.dueAt) > now) return null;
      const { locked, resetGen } = await deletionState(tx, db, entry.id);
      // Being deleted, or queued before the current 그뚠 reset: drop the entry, send nothing.
      if (locked || pinnedGen(state) < resetGen) {
        tx.delete(entry.ref);
        return null;
      }
      tx.set(entry.ref, { lastSentAt: now, pendingScopes: [], settingsDevices: [], attempts: 0, resetGen });
      return { refresh: { ...queued(state), resetGen: pinnedGen(state) }, attempts: int(state.attempts, 0) };
    });
    if (!claim?.refresh.scopes.length) continue;
    result.claimed++;
    const outcome = await sendWidgetRefresh(db, sender, entry.id, claim.refresh, claim.attempts, clock);
    if (outcome === 'sent') result.sent++;
    else if (outcome === 'retry') result.retried++;
    else result.dropped++;
  }
  return result;
}

/**
 * Sends one data-only refresh to each registered Android device of `uid` and removes
 * targets whose token FCM reports as no longer registered. A target rewritten with a new
 * token after it was read is kept (delete precondition on its update time). `transient`
 * counts the other per-device failures.
 */
export async function deliverWidgetRefresh(
  db: Firestore, sender: WidgetPushSender, uid: string, scopes: readonly WidgetScope[], now: number,
  settingsDevices: readonly string[] = [],
): Promise<{ targets: number; sent: number; removed: number; transient: number }> {
  const devices = new Set(normalizeSettingsDevices(settingsDevices));
  const dataScopes = normalizeScopes(scopes).filter(scope => scope !== SETTINGS_SCOPE);
  const settings = normalizeScopes(scopes).includes(SETTINGS_SCOPE) && devices.size > 0;
  if (!dataScopes.length && !settings) return { targets: 0, sent: 0, removed: 0, transient: 0 };
  const collection = db.collection(`users/${uid}/pushTargets`);
  const usable = (target: DocumentSnapshot) => {
    const data = target.data();
    return target.exists && data?.platform === 'android' && typeof data.token === 'string' && data.token.length > 0;
  };
  // Data scopes reach the user's newest devices; `settings` reaches each requested device by ID.
  const listed = dataScopes.length ? (await collection.orderBy('updatedAt', 'desc').limit(WIDGET_PUSH_MAX_TARGETS).get()).docs : [];
  const missing = settings ? [...devices].filter(id => !listed.some(target => target.id === id)) : [];
  const extra = await Promise.all(missing.map(id => collection.doc(id).get()));
  const messages = [...listed, ...extra].filter(usable).map(target => ({
    target, scopes: encodeScopes([...dataScopes, ...(settings && devices.has(target.id) ? [SETTINGS_SCOPE] : [])]),
  })).filter(entry => entry.scopes.length > 0);
  const targets = messages.map(entry => entry.target);
  let sent = 0, removed = 0, transient = 0;
  for (let index = 0; index < messages.length; index += FCM_BATCH) {
    const batch = targets.slice(index, index + FCM_BATCH);
    const result = await sender.sendEach(messages.slice(index, index + FCM_BATCH).map(entry => ({
      token: entry.target.get('token') as string,
      data: { kind: WIDGET_PUSH_KIND, scopes: entry.scopes, at: String(now) },
      android: { priority: 'normal', ttl: WIDGET_PUSH_TTL_MS },
    })));
    await Promise.all(result.responses.map(async (response, position) => {
      if (response.success) { sent++; return; }
      if (!DEAD_TOKEN_CODES.has(response.error?.code ?? '')) { transient++; return; }
      const target = batch[position];
      const precondition: Precondition = { lastUpdateTime: target.updateTime };
      try { await target.ref.delete(precondition); removed++; }
      catch { /* Rewritten with a fresh token meanwhile, or already gone. */ }
    }));
  }
  return { targets: targets.length, sent, removed, transient };
}

/** Trigger body shared by every widget source; returns what happened for logging and checks. */
export async function handleWidgetSourceWrite(
  db: Firestore, sender: WidgetPushSender, source: WidgetSource, uid: string,
  before: DocumentData | undefined, after: DocumentData | undefined, clock: Clock, changedAt?: number,
): Promise<'ignored' | 'queued' | 'sent' | 'retry' | 'dropped' | 'skipped'> {
  const scopes = scopesForChange(source, before, after);
  if (!scopes.length) return 'ignored';
  const now = clock();
  const sendNow = await queueWidgetRefresh(db, uid, scopes, now, [], changedAt ?? now);
  if (sendNow === 'skipped') return 'skipped';
  if (!sendNow) return 'queued';
  return sendWidgetRefresh(db, sender, uid, sendNow, 0, clock);
}

/**
 * A change request is waiting for an Android device (stage 4): asks that device, and only that
 * device, to apply its open requests. Fires when a request becomes `pending` (the web always
 * creates requests pending; a merged edit is a new request). Windows devices check on their own
 * heartbeat and have no push target. The message carries only the `settings` scope, never the
 * request or its changes.
 */
export async function handleChangeRequestWrite(
  db: Firestore, sender: WidgetPushSender, uid: string, deviceId: string,
  before: DocumentData | undefined, after: DocumentData | undefined, clock: Clock, changedAt?: number,
): Promise<'ignored' | 'queued' | 'sent' | 'retry' | 'dropped' | 'skipped'> {
  if (after?.status !== 'pending' || before?.status === 'pending' || !DEVICE_ID.test(deviceId)) return 'ignored';
  const device = await db.doc(`users/${uid}/devices/${deviceId}`).get();
  if (device.get('kind') !== 'android') return 'ignored';
  const now = clock();
  const sendNow = await queueWidgetRefresh(db, uid, [SETTINGS_SCOPE], now, [deviceId], changedAt ?? now);
  if (sendNow === 'skipped') return 'skipped';
  if (!sendNow) return 'queued';
  return sendWidgetRefresh(db, sender, uid, sendNow, 0, clock);
}
