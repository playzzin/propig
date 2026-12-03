// Deletions made on another device, seen from this browser or the Android app's screens
// (docs/account-deletion-device-contract.md 4.2: web and Android). Driven by AuthContext:
// - a session that ends without this browser signing it out, or that the SDK dropped at start, is checked against
//   Firebase Auth (accountGoneSignal). A deletion stops the phone's uploads at once and asks about the local copies.
// - every sign-in and app start (and a return to the tab after a while) reads the 그뚠 reset marker. A newer reset
//   replaces the server caches without asking and holds what only this device can restore (never uploaded); held
//   copies, here or in the phone's widget queue, are asked about (scope 그뚠); replaced caches alone are reported once.
// Not used by the Windows desktop documents (그뚠뎃 handles both itself).
import type { User } from 'firebase/auth';
import { credentialsOf, probeEndpoints } from './accountGoneSignal';
import {
  forgetDeletedAccount, keepDeletedAccount, recordDeletedAccount, settleQuestions, watchEndedSession,
  DELETED_ACCOUNTS_KEY, type DeletedAccount, type QuestionScope,
} from './deletedAccounts';
import { enablePageFence, noteKnownReset, onKnownReset, pageIsStale, pinPage } from './geuttunWriteGuard';

export type ResetNotice = { uid: string; resetAt: number };
/** The result of the last [지우기], shown until closed. */
export type CleanupOutcome = { ok: boolean; phoneFailed: boolean; scope: QuestionScope };
/** [stale]: this page's 그뚠 data of the signed-in account predates a reset; its 그뚠 writes wait for a reload. */
export type DeviceNotices = {
  deleted: DeletedAccount[]; reset: ResetNotice | null; outcome: CleanupOutcome | null; android: boolean; stale: boolean;
};

const RESET_RECHECK_MS = 10 * 60_000;

type Options = { apiKey: string; emulatorOrigin: string | null; android: boolean; persisted: Promise<unknown> };

let options: Options | null = null;
let previous: User | null | undefined; // undefined: no auth state seen yet
let currentUid: string | null = null;
let reset: ResetNotice | null = null;
let outcome: CleanupOutcome | null = null;
let lastResetCheck = 0;
let questions: DeletedAccount[] = [];
let round = 0;
const listeners = new Set<() => void>();
const stops = new Map<string, () => void>();
let notices: DeviceNotices = { deleted: [], reset: null, outcome: null, android: false, stale: false };
let stopMarker: (() => void) | null = null;

const handledHere = new Set<string>();

/**
 * The deletion screen of this page deleted [uid] and already asked about this device (AuthContext.logoutAccount):
 * its sign-out is not checked again, so the question is not asked twice.
 */
export function noteDeletionHandledHere(uid: string) {
  handledHere.add(uid);
}

function emit() {
  notices = {
    deleted: questions, reset, outcome, android: options?.android ?? false,
    stale: currentUid !== null && pageIsStale(currentUid),
  };
  for (const listener of listeners) listener();
}

/** Re-reads the questions (IndexedDB and the phone answer asynchronously); the latest call wins. */
async function publish() {
  const mine = ++round;
  const android = options?.android ?? false;
  try {
    const [local, mobile] = await Promise.all([import('./geuttunLocalData'), import('./mobileDashboardWidget')]);
    // What is actually held decides the 그뚠 questions (deletedAccounts.settleQuestions).
    const picked = await settleQuestions({
      now: Date.now(), android,
      inventory: local.heldInventory,
      phoneHeld: mobile.readMobileHeldWork,
      hasData: local.hasLocalAccountData,
      heldHere: local.heldCount,
    });
    if (mine !== round) return;
    questions = picked;
  } catch {
    // Kept as they were; the next change or start reads again.
  }
  if (mine === round) emit();
}

export function subscribeDeviceNotices(listener: () => void) {
  listeners.add(listener);
  return () => { listeners.delete(listener); };
}

export const deviceNotices = () => notices;

function watchSession(json: unknown) {
  const credentials = credentialsOf(json);
  if (!options || !credentials || handledHere.has(credentials.uid)) return;
  stops.get(credentials.uid)?.();
  const stop = watchEndedSession(credentials, {
    endpoints: probeEndpoints(options.apiKey, options.emulatorOrigin),
    fetch: (url, init) => fetch(url, init),
    now: () => Date.now(),
    currentUid: () => currentUid,
    stopUploads: async (uid, email) => {
      const { markMobileAccountDeleted } = await import('./mobileDashboardWidget');
      await markMobileAccountDeleted(uid, email);
    },
    onDeleted: () => void publish(),
    onOnline: run => {
      window.addEventListener('online', run);
      return () => window.removeEventListener('online', run);
    },
  });
  stops.set(credentials.uid, stop);
}

/** Live 그뚠 reset marker of the signed-in account: a reset elsewhere fences this page at once and sorts its copies. */
async function watchMarker(uid: string) {
  stopMarker?.();
  stopMarker = null;
  try {
    const [{ db }, firestore, guard] = await Promise.all([
      import('@/firebase/config'), import('firebase/firestore'), import('./geuttunResetGuard'),
    ]);
    if (currentUid !== uid) return;
    stopMarker = firestore.onSnapshot(firestore.doc(db, ...guard.geuttunResetPath(uid)), snapshot => {
      const resetAt = snapshot.exists() ? guard.resetAtOf(snapshot.get('resetAt')) : null;
      if (resetAt === null || currentUid !== uid) return;
      noteKnownReset(uid, resetAt);
      if (guard.readSeen(uid) === null || resetAt > (guard.readSeen(uid) ?? 0)) void checkReset(uid);
    }, () => undefined);
  } catch {
    // The start check and every upload check still read the marker.
  }
}

async function checkReset(uid: string) {
  lastResetCheck = Date.now();
  try {
    const { applyGeuttunResetOnOpen } = await import('./geuttunResetGuard');
    const applied = await applyGeuttunResetOnOpen(uid);
    // Held copies are asked about (the question names the reset); replaced caches alone are reported once.
    if (applied && applied.held === 0 && applied.removed > 0 && currentUid === uid) reset = { uid, resetAt: applied.resetAt };
    if (applied) await publish();
  } catch {
    // Offline or not readable: the journals still check before every upload; the next start asks again.
  }
}

/** Once per page, before the first auth state. [persisted] is the session record read at start (sessionSnapshot). */
export function startDeviceAccountWatch(next: Options) {
  if (options || typeof window === 'undefined') return;
  options = next;
  enablePageFence();
  onKnownReset(() => emit());
  window.addEventListener('storage', event => {
    // Another tab recorded a question or applied a reset (geuttun-reset-seen: this page may be stale now).
    if (event.key === DELETED_ACCOUNTS_KEY || event.key === null || event.key.startsWith('geuttun-reset-seen:')) void publish();
  });
  document.addEventListener('visibilitychange', () => {
    if (document.visibilityState !== 'visible') return;
    // A return to the app re-reads the questions (the phone may have held writes meanwhile) and, after a while, the marker.
    void publish();
    if (currentUid && Date.now() - lastResetCheck >= RESET_RECHECK_MS) void checkReset(currentUid);
  });
  // Deletions the phone found while the app was closed (a widget refresh or flush), then every question.
  void import('./mobileDashboardWidget').then(async ({ readMobileDeletedAccounts }) => {
    for (const entry of await readMobileDeletedAccounts()) recordDeletedAccount(entry.uid, entry.email, entry.detectedAt);
  }).catch(() => undefined).finally(() => void publish());
}

/** Every auth state (onAuthStateChanged). */
export function noteAuthState(user: User | null) {
  if (!options) return;
  const before = previous;
  previous = user;
  currentUid = user?.uid ?? null;
  if (reset && reset.uid !== currentUid) {
    reset = null;
    emit();
  }
  if (user) {
    // The page generation of this account is the one its data is loaded under from now on (geuttunWriteGuard).
    pinPage(user.uid);
    if (before === undefined || before?.uid !== user.uid) {
      void checkReset(user.uid);
      void watchMarker(user.uid);
    }
    return;
  }
  stopMarker?.();
  stopMarker = null;
  if (before === undefined) {
    // Start: a session persisted here that the SDK did not restore (it drops a deleted account's record at start).
    void options.persisted.then(value => { if (currentUid === null) watchSession(value); });
  } else if (before) {
    watchSession(before.toJSON());
  }
}

export function dismissResetNotice() {
  reset = null;
  emit();
}

export function dismissCleanupOutcome() {
  outcome = null;
  emit();
}

/**
 * The user's answer about the question on screen ([shown]: a deleted account's copies, or the copies a 그뚠 reset held).
 * It applies to that version only: [지우기] of a 그뚠 question clears what resets up to the shown one held, and a newer
 * reset recorded meanwhile keeps its own question.
 */
export async function answerDeletedAccount(shown: DeletedAccount, answer: 'clear' | 'keep') {
  const { uid, scope } = shown;
  if (answer === 'keep') {
    keepDeletedAccount(uid, Date.now(), scope, undefined, shown);
    await publish();
    return null;
  }
  const [client, local, mobile] = await Promise.all([
    import('../account-deletion/accountDeletionClient'), import('./geuttunLocalData'), import('./mobileDashboardWidget'),
  ]);
  const result = scope === 'account'
    ? await client.clearDeletedAccountData({
      uid, android: options?.android ?? false, currentUid: () => currentUid,
      forgetMobile: mobile.forgetMobileAccountData, clearLocal: local.clearLocalAccountData,
    })
    : await client.clearHeldGeuttunData({
      uid, upTo: shown.resetAt ?? shown.detectedAt, clearHeld: local.clearHeld, clearMobileHeld: mobile.clearMobileHeldWork,
    });
  const ok = !result.failed.length && result.phoneCleared !== false;
  // Answered: an unfinished whole-account clearing is retried at the next start by its own agreement record; a 그뚠
  // clearing that did not finish keeps its question.
  if (result.skipped === null && (scope === 'account' || ok)) forgetDeletedAccount(uid, scope, undefined, scope === 'account' ? undefined : shown);
  outcome = result.skipped === null ? { ok, phoneFailed: result.phoneCleared === false, scope } : null;
  await publish();
  return result;
}
