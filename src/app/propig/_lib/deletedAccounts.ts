// Accounts this browser (or this phone) found deleted on another device, waiting for the user's answer about the
// local copies (docs/account-deletion-device-contract.md 3, web and Android). One localStorage key holds every entry,
// so a whole-account cleanup of one uid (which removes the keys naming that uid) never removes the question itself.
//
// The question is shown at app start and whenever an entry is added. [남겨 두기] keeps the copies (they are never
// uploaded: the account cannot sign in again) and asks again ASK_AGAIN_MS later.
import { probeAccount, type AccountVerdict, type ProbeEndpoints, type SessionCredentials } from './accountGoneSignal';

export const DELETED_ACCOUNTS_KEY = 'geuttun-deleted-accounts:v1';
/** [남겨 두기] asks again after this long (at the next app start after it). */
export const ASK_AGAIN_MS = 30 * 86_400_000;

export type DeletedAccount = { uid: string; email: string | null; detectedAt: number; keptAt: number | null };
type Store = Pick<Storage, 'getItem' | 'setItem'>;

const defaultStore = (): Store | null => {
  try { return typeof localStorage === 'undefined' ? null : localStorage; } catch { return null; }
};

export function readDeletedAccounts(store: Store | null = defaultStore()): DeletedAccount[] {
  try {
    const raw = JSON.parse(store?.getItem(DELETED_ACCOUNTS_KEY) ?? 'null') as Record<string, Partial<DeletedAccount>> | null;
    if (!raw || typeof raw !== 'object') return [];
    return Object.entries(raw).flatMap(([uid, entry]) => (uid && entry && typeof entry.detectedAt === 'number' ? [{
      uid,
      email: typeof entry.email === 'string' ? entry.email : null,
      detectedAt: entry.detectedAt,
      keptAt: typeof entry.keptAt === 'number' ? entry.keptAt : null,
    }] : []));
  } catch {
    return [];
  }
}

function write(store: Store | null, entries: DeletedAccount[]) {
  const value = Object.fromEntries(entries.map(({ uid, ...entry }) => [uid, entry]));
  try { store?.setItem(DELETED_ACCOUNTS_KEY, JSON.stringify(value)); } catch { /* storage closed: asked again next detection */ }
}

/** Adds [uid] (idempotent: a repeated detection keeps the first time and an earlier [남겨 두기]). */
export function recordDeletedAccount(uid: string, email: string | null, now: number, store: Store | null = defaultStore()) {
  const entries = readDeletedAccounts(store);
  const existing = entries.find(entry => entry.uid === uid);
  if (existing) {
    if (!existing.email && email) write(store, entries.map(entry => (entry.uid === uid ? { ...entry, email } : entry)));
    return;
  }
  write(store, [...entries, { uid, email, detectedAt: now, keptAt: null }]);
}

/** [남겨 두기]: keep the copies and ask again after ASK_AGAIN_MS. */
export function keepDeletedAccount(uid: string, now: number, store: Store | null = defaultStore()) {
  write(store, readDeletedAccounts(store).map(entry => (entry.uid === uid ? { ...entry, keptAt: now } : entry)));
}

/** The question for [uid] is answered by a cleanup (the cleanup's own agreement record takes over its retries). */
export function forgetDeletedAccount(uid: string, store: Store | null = defaultStore()) {
  write(store, readDeletedAccounts(store).filter(entry => entry.uid !== uid));
}

/** Entries to ask about now: never answered, or kept at least ASK_AGAIN_MS ago. */
export function dueQuestions(entries: DeletedAccount[], now: number): DeletedAccount[] {
  return entries.filter(entry => entry.keptAt === null || now - entry.keptAt >= ASK_AGAIN_MS);
}

// ---- detection ----------------------------------------------------------------------------------------------------

export type SessionEndDeps = {
  endpoints: ProbeEndpoints;
  fetch: Parameters<typeof probeAccount>[1]['fetch'];
  now: () => number;
  /** The uid signed in now (null when signed out). */
  currentUid: () => string | null;
  /** Android: stop this phone's uploads and push registration for [uid] at once (no question needed for that). */
  stopUploads: (uid: string, email: string | null) => Promise<void>;
  /** A deletion was recorded; the screen shows the question. */
  onDeleted: (uid: string) => void;
};

const inflight = new Map<string, Promise<AccountVerdict>>();

/**
 * A session of [credentials] ended without this browser signing it out (or was gone at start). Asks Auth once per
 * uid at a time; concurrent callers share the answer. A deletion is recorded only while that uid is not signed in
 * again (a deleted account cannot be; a session that comes back proves the account exists).
 */
export function checkEndedSession(credentials: SessionCredentials, deps: SessionEndDeps, store: Store | null = defaultStore()): Promise<AccountVerdict> {
  const running = inflight.get(credentials.uid);
  if (running) return running;
  const result = (async () => {
    const verdict = await probeAccount(credentials, deps);
    if (verdict !== 'deleted' || deps.currentUid() === credentials.uid) return verdict === 'deleted' ? 'active' : verdict;
    recordDeletedAccount(credentials.uid, credentials.email, deps.now(), store);
    await deps.stopUploads(credentials.uid, credentials.email).catch(() => undefined);
    deps.onDeleted(credentials.uid);
    return verdict;
  })().finally(() => inflight.delete(credentials.uid));
  inflight.set(credentials.uid, result);
  return result;
}

/**
 * checkEndedSession again while the answer is `unknown` (offline, a server error): after each delay in [delays] and
 * when the browser comes back online, while this page is open. The credentials stay in memory only, so a reload
 * ends the retries (documented limit).
 */
export function watchEndedSession(
  credentials: SessionCredentials,
  deps: SessionEndDeps & { delays?: number[]; schedule?: (run: () => void, ms: number) => () => void; onOnline?: (run: () => void) => () => void },
  store: Store | null = defaultStore(),
): () => void {
  const delays = deps.delays ?? [30_000, 120_000, 600_000, 1_800_000];
  let stopped = false;
  let attempt = 0;
  let cancelTimer: (() => void) | null = null;
  let cancelOnline: (() => void) | null = null;
  const stop = () => {
    stopped = true;
    cancelTimer?.();
    cancelOnline?.();
  };
  const run = async () => {
    if (stopped) return;
    cancelTimer?.();
    cancelTimer = null;
    const verdict = await checkEndedSession(credentials, deps, store);
    if (stopped) return;
    if (verdict !== 'unknown' || attempt >= delays.length) {
      stop();
      return;
    }
    const delay = delays[attempt++];
    cancelTimer = (deps.schedule ?? ((fn, ms) => { const id = setTimeout(fn, ms); return () => clearTimeout(id); }))(() => void run(), delay);
  };
  cancelOnline = deps.onOnline?.(() => void run()) ?? null;
  void run();
  return stop;
}
