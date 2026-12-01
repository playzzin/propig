import type { DocumentData, Firestore, Precondition } from 'firebase-admin/firestore';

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
export const WIDGET_SCOPES = ['todo', 'habit', 'memo', 'summary', 'weather', 'market'] as const;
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

type QueueState = { lastSentAt?: number; pendingScopes?: string[]; dueAt?: number; attempts?: number };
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
const int = (value: unknown, fallback: number) => Number.isSafeInteger(value) ? Number(value) : fallback;
const scopesOf = (state: QueueState) => normalizeScopes(Array.isArray(state.pendingScopes) ? state.pendingScopes : []);

/** Delay before retry number `attempt` (1-based): 30s, 60s, 120s. */
export const retryDelayMs = (attempt: number) => WIDGET_PUSH_WINDOW_MS * 2 ** (attempt - 1);

/**
 * Coalesces one user's widget changes. The first change after a quiet window sends at once
 * (returns its scopes); later changes inside the window are merged and flushed once by
 * {@link flushDueWidgetRefreshes} when the window ends. A user gets at most one push per
 * window.
 */
export async function queueWidgetRefresh(db: Firestore, uid: string, scopes: readonly WidgetScope[], now: number): Promise<WidgetScope[] | null> {
  const wanted = normalizeScopes(scopes);
  if (!wanted.length) return null;
  const ref = queueRef(db, uid);
  return db.runTransaction(async tx => {
    const state = ((await tx.get(ref)).data() ?? {}) as QueueState;
    const lastSentAt = int(state.lastSentAt, 0);
    const pending = scopesOf(state);
    if (!pending.length && now - lastSentAt >= WIDGET_PUSH_WINDOW_MS) {
      tx.set(ref, { lastSentAt: now, pendingScopes: [], attempts: 0 });
      return wanted;
    }
    const dueAt = int(state.dueAt, Math.max(now, lastSentAt + WIDGET_PUSH_WINDOW_MS));
    tx.set(ref, { lastSentAt, pendingScopes: normalizeScopes([...pending, ...wanted]), dueAt, attempts: int(state.attempts, 0) });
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
  db: Firestore, uid: string, failed: readonly WidgetScope[], attempt: number, now: number,
): Promise<'retry' | 'dropped'> {
  const ref = queueRef(db, uid);
  return db.runTransaction(async tx => {
    const state = ((await tx.get(ref)).data() ?? {}) as QueueState;
    const lastSentAt = int(state.lastSentAt, 0);
    const pending = scopesOf(state);
    const next = attempt + 1;
    if (next > WIDGET_PUSH_MAX_RETRIES) {
      if (pending.length) tx.set(ref, { lastSentAt, pendingScopes: pending, dueAt: int(state.dueAt, lastSentAt + WIDGET_PUSH_WINDOW_MS), attempts: 0 });
      return 'dropped';
    }
    const retryAt = Math.max(now + retryDelayMs(next), lastSentAt + WIDGET_PUSH_WINDOW_MS);
    const dueAt = pending.length ? Math.min(int(state.dueAt, retryAt), retryAt) : retryAt;
    tx.set(ref, { lastSentAt, pendingScopes: normalizeScopes([...pending, ...failed]), dueAt, attempts: next });
    return 'retry';
  });
}

/**
 * Delivers once and settles the outcome: a thrown send or any device-level failure other
 * than a dead token re-queues the scopes with backoff. Successful devices and dead-token
 * cleanup are unaffected; a retry reaches every device again, which only re-reads data.
 */
export async function sendWidgetRefresh(
  db: Firestore, sender: WidgetPushSender, uid: string, scopes: readonly WidgetScope[], attempt: number, clock: Clock,
): Promise<'sent' | 'retry' | 'dropped'> {
  let retry: boolean;
  try { retry = (await deliverWidgetRefresh(db, sender, uid, scopes, clock())).transient > 0; }
  catch { retry = true; }
  if (!retry) return 'sent';
  return rescheduleWidgetRefresh(db, uid, normalizeScopes(scopes), attempt, clock());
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
      tx.set(entry.ref, { lastSentAt: now, pendingScopes: [], attempts: 0 });
      return { scopes: scopesOf(state), attempts: int(state.attempts, 0) };
    });
    if (!claim?.scopes.length) continue;
    result.claimed++;
    const outcome = await sendWidgetRefresh(db, sender, entry.id, claim.scopes, claim.attempts, clock);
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
): Promise<{ targets: number; sent: number; removed: number; transient: number }> {
  const encoded = encodeScopes(scopes);
  if (!encoded) return { targets: 0, sent: 0, removed: 0, transient: 0 };
  const snapshot = await db.collection(`users/${uid}/pushTargets`).orderBy('updatedAt', 'desc').limit(WIDGET_PUSH_MAX_TARGETS).get();
  const targets = snapshot.docs.filter(target => {
    const data = target.data();
    return data.platform === 'android' && typeof data.token === 'string' && data.token.length > 0;
  });
  let sent = 0, removed = 0, transient = 0;
  for (let index = 0; index < targets.length; index += FCM_BATCH) {
    const batch = targets.slice(index, index + FCM_BATCH);
    const result = await sender.sendEach(batch.map(target => ({
      token: target.get('token') as string,
      data: { kind: WIDGET_PUSH_KIND, scopes: encoded, at: String(now) },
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
  before: DocumentData | undefined, after: DocumentData | undefined, clock: Clock,
): Promise<'ignored' | 'queued' | 'sent' | 'retry' | 'dropped'> {
  const scopes = scopesForChange(source, before, after);
  if (!scopes.length) return 'ignored';
  const sendNow = await queueWidgetRefresh(db, uid, scopes, clock());
  if (!sendNow) return 'queued';
  return sendWidgetRefresh(db, sender, uid, sendNow, 0, clock);
}
