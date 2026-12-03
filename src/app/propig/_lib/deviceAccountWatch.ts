// Deletions made on another device, seen from this browser or the Android app's screens
// (docs/account-deletion-device-contract.md: web and Android rows). Driven by AuthContext:
// - a session that ends without this browser signing it out, or that the SDK dropped at start, is checked against
//   Firebase Auth (accountGoneSignal). A deletion stops the phone's uploads at once and asks about the local copies.
// - every sign-in and app start (and a return to the tab after a while) reads the 그뚠 reset marker; a newer reset
//   removes this browser's 그뚠 copies without asking (applyGeuttunResetOnOpen) and says so once.
// Not used by the Windows desktop documents (그뚠뎃 handles both itself).
import type { User } from 'firebase/auth';
import { credentialsOf, probeEndpoints } from './accountGoneSignal';
import { hasLocalAccountData } from './geuttunLocalData';
import {
  dueQuestions, forgetDeletedAccount, keepDeletedAccount, readDeletedAccounts, recordDeletedAccount, watchEndedSession,
  DELETED_ACCOUNTS_KEY, type DeletedAccount,
} from './deletedAccounts';

export type ResetNotice = { uid: string; resetAt: number };
/** The result of the last [지우기], shown until closed. */
export type CleanupOutcome = { ok: boolean; phoneFailed: boolean };
export type DeviceNotices = { deleted: DeletedAccount[]; reset: ResetNotice | null; outcome: CleanupOutcome | null; android: boolean };

const RESET_RECHECK_MS = 10 * 60_000;

type Options = { apiKey: string; emulatorOrigin: string | null; android: boolean; persisted: Promise<unknown> };

let options: Options | null = null;
let previous: User | null | undefined; // undefined: no auth state seen yet
let currentUid: string | null = null;
let reset: ResetNotice | null = null;
let outcome: CleanupOutcome | null = null;
let lastResetCheck = 0;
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

function publish() {
  const android = options?.android ?? false;
  // In a browser, only a deleted account that still has data here is asked about (another tab or the deletion screen
  // may have cleared it already). The phone keeps native data the browser cannot see, so it always asks.
  const deleted = dueQuestions(readDeletedAccounts(), Date.now()).filter(entry => {
    if (android || hasLocalAccountData(entry.uid)) return true;
    forgetDeletedAccount(entry.uid);
    return false;
  });
  notices = { deleted, reset, outcome, android };
  for (const listener of listeners) listener();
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
    onDeleted: publish,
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
    if (applied && applied.removed > 0 && currentUid === uid) {
      reset = { uid, resetAt: applied.resetAt };
      publish();
    }
  } catch {
    // Offline or not readable: the journals still check before every upload; the next start asks again.
  }
}

/** Once per page, before the first auth state. [persisted] is the session record read at start (sessionSnapshot). */
export function startDeviceAccountWatch(next: Options) {
  if (options || typeof window === 'undefined') return;
  options = next;
  window.addEventListener('storage', event => {
    if (event.key === DELETED_ACCOUNTS_KEY || event.key === null) publish();
  });
  document.addEventListener('visibilitychange', () => {
    if (document.visibilityState === 'visible' && currentUid && Date.now() - lastResetCheck >= RESET_RECHECK_MS) void checkReset(currentUid);
  });
  publish();
  // Deletions the phone found while the app was closed (a widget refresh or flush).
  void import('./mobileDashboardWidget').then(async ({ readMobileDeletedAccounts }) => {
    const found = await readMobileDeletedAccounts();
    for (const entry of found) recordDeletedAccount(entry.uid, entry.email, entry.detectedAt);
    if (found.length) publish();
  }).catch(() => undefined);
}

/** Every auth state (onAuthStateChanged). */
export function noteAuthState(user: User | null) {
  if (!options) return;
  const before = previous;
  previous = user;
  currentUid = user?.uid ?? null;
  if (reset && reset.uid !== currentUid) {
    reset = null;
    publish();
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
  publish();
}

export function dismissCleanupOutcome() {
  outcome = null;
  publish();
}

/** The user's answer about a deleted account's copies on this device. */
export async function answerDeletedAccount(uid: string, answer: 'clear' | 'keep') {
  if (answer === 'keep') {
    keepDeletedAccount(uid, Date.now());
    publish();
    return null;
  }
  const [{ clearDeletedAccountData }, { clearLocalAccountData }, { forgetMobileAccountData }] = await Promise.all([
    import('../account-deletion/accountDeletionClient'), import('./geuttunLocalData'), import('./mobileDashboardWidget'),
  ]);
  const result = await clearDeletedAccountData({
    uid, android: options?.android ?? false, currentUid: () => currentUid,
    forgetMobile: forgetMobileAccountData, clearLocal: clearLocalAccountData,
  });
  // Answered: an unfinished clearing is retried at the next start by its own agreement record.
  if (result.skipped === null) forgetDeletedAccount(uid);
  outcome = result.skipped === null ? { ok: !result.failed.length && result.phoneCleared !== false, phoneFailed: result.phoneCleared === false } : null;
  publish();
  return result;
}
