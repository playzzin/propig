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
  forgetDeletedAccount, keepDeletedAccount, pickQuestions, recordDeletedAccount, recordGeuttunHeld, watchEndedSession,
  DELETED_ACCOUNTS_KEY, type DeletedAccount, type QuestionScope,
} from './deletedAccounts';

export type ResetNotice = { uid: string; resetAt: number };
/** The result of the last [지우기], shown until closed. */
export type CleanupOutcome = { ok: boolean; phoneFailed: boolean; scope: QuestionScope };
export type DeviceNotices = { deleted: DeletedAccount[]; reset: ResetNotice | null; outcome: CleanupOutcome | null; android: boolean };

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
let notices: DeviceNotices = { deleted: [], reset: null, outcome: null, android: false };

const handledHere = new Set<string>();

/**
 * The deletion screen of this page deleted [uid] and already asked about this device (AuthContext.logoutAccount):
 * its sign-out is not checked again, so the question is not asked twice.
 */
export function noteDeletionHandledHere(uid: string) {
  handledHere.add(uid);
}

function emit() {
  notices = { deleted: questions, reset, outcome, android: options?.android ?? false };
  for (const listener of listeners) listener();
}

/** Re-reads the questions (IndexedDB and the phone answer asynchronously); the latest call wins. */
async function publish() {
  const mine = ++round;
  const android = options?.android ?? false;
  try {
    const [local, mobile] = await Promise.all([import('./geuttunLocalData'), import('./mobileDashboardWidget')]);
    const phoneHeld = android ? await mobile.readMobileHeldWork() : [];
    for (const entry of phoneHeld) recordGeuttunHeld(entry.uid, entry.resetAt, Date.now());
    const picked = await pickQuestions({
      now: Date.now(), android,
      hasData: local.hasLocalAccountData,
      heldCount: async uid => {
        const here = await local.heldCount(uid);
        const phone = phoneHeld.filter(entry => entry.uid === uid).reduce((sum, entry) => sum + entry.count, 0);
        return here === null ? (phone > 0 ? phone : null) : here + phone;
      },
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
  window.addEventListener('storage', event => {
    if (event.key === DELETED_ACCOUNTS_KEY || event.key === null) void publish();
  });
  document.addEventListener('visibilitychange', () => {
    if (document.visibilityState === 'visible' && currentUid && Date.now() - lastResetCheck >= RESET_RECHECK_MS) void checkReset(currentUid);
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
    if (before === undefined || before?.uid !== user.uid) void checkReset(user.uid);
    return;
  }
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

/** The user's answer about one question (a deleted account's copies, or the copies a 그뚠 reset held). */
export async function answerDeletedAccount(uid: string, answer: 'clear' | 'keep', scope: QuestionScope = 'account') {
  if (answer === 'keep') {
    keepDeletedAccount(uid, Date.now(), scope);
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
    : await client.clearHeldGeuttunData({ uid, clearHeld: local.clearHeld, clearMobileHeld: mobile.clearMobileHeldWork });
  const ok = !result.failed.length && result.phoneCleared !== false;
  // Answered: an unfinished whole-account clearing is retried at the next start by its own agreement record; a 그뚠
  // clearing that did not finish keeps its question.
  if (result.skipped === null && (scope === 'account' || ok)) forgetDeletedAccount(uid, scope);
  outcome = result.skipped === null ? { ok, phoneFailed: result.phoneCleared === false, scope } : null;
  await publish();
  return result;
}
