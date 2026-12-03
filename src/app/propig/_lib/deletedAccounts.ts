// Questions about this browser's (or this phone's) local copies after a deletion elsewhere
// (docs/account-deletion-device-contract.md 3 and 4.2, web and Android). Two kinds:
// - account: the account was deleted on another device; its copies here wait for [지우기] or [남겨 두기];
// - 그뚠 (scope 'geuttun'): another device ran 그뚠 데이터만 지우기 and this device held what only it can restore
//   (unsent edits, conflict and recovery copies, drafts, the market key); the account stays.
// One localStorage key holds every entry, so a whole-account cleanup of one uid (which removes the keys naming that
// uid) never removes the question itself. [남겨 두기] keeps the copies (never uploaded) and asks again ASK_AGAIN_MS later.
import { probeAccount, type AccountVerdict, type ProbeEndpoints, type SessionCredentials } from './accountGoneSignal';

export const DELETED_ACCOUNTS_KEY = 'geuttun-deleted-accounts:v1';
/** [남겨 두기] asks again after this long (at the next app start after it). */
export const ASK_AGAIN_MS = 30 * 86_400_000;

export type QuestionScope = 'account' | 'geuttun';
export type DeletedAccount = {
  uid: string; scope: QuestionScope; email: string | null; detectedAt: number; keptAt: number | null;
  /** 그뚠 only: the reset whose older copies are held. */
  resetAt: number | null;
};
type Store = Pick<Storage, 'getItem' | 'setItem'>;

const defaultStore = (): Store | null => {
  try { return typeof localStorage === 'undefined' ? null : localStorage; } catch { return null; }
};
const entryId = (uid: string, scope: QuestionScope) => (scope === 'account' ? uid : `geuttun:${uid}`);

export function readDeletedAccounts(store: Store | null = defaultStore()): DeletedAccount[] {
  try {
    const raw = JSON.parse(store?.getItem(DELETED_ACCOUNTS_KEY) ?? 'null') as Record<string, Partial<DeletedAccount>> | null;
    if (!raw || typeof raw !== 'object') return [];
    return Object.entries(raw).flatMap(([id, entry]) => {
      if (!id || !entry || typeof entry.detectedAt !== 'number') return [];
      const scope: QuestionScope = entry.scope === 'geuttun' ? 'geuttun' : 'account';
      const uid = typeof entry.uid === 'string' && entry.uid ? entry.uid : scope === 'account' ? id : '';
      if (!uid || id !== entryId(uid, scope)) return [];
      return [{
        uid, scope,
        email: typeof entry.email === 'string' ? entry.email : null,
        detectedAt: entry.detectedAt,
        keptAt: typeof entry.keptAt === 'number' ? entry.keptAt : null,
        resetAt: typeof entry.resetAt === 'number' ? entry.resetAt : null,
      }];
    });
  } catch {
    return [];
  }
}

function write(store: Store | null, entries: DeletedAccount[]) {
  const value = Object.fromEntries(entries.map(entry => [entryId(entry.uid, entry.scope), entry]));
  try { store?.setItem(DELETED_ACCOUNTS_KEY, JSON.stringify(value)); } catch { /* storage closed: asked again next detection */ }
}

function add(store: Store | null, next: DeletedAccount) {
  const entries = readDeletedAccounts(store);
  const existing = entries.find(entry => entry.uid === next.uid && entry.scope === next.scope);
  if (!existing) return write(store, [...entries, next]);
  // Idempotent: the first time and an earlier [남겨 두기] stay; an email or a newer reset learnt later is added.
  const email = existing.email ?? next.email;
  const resetAt = Math.max(existing.resetAt ?? 0, next.resetAt ?? 0) || null;
  if (email !== existing.email || resetAt !== existing.resetAt) {
    write(store, entries.map(entry => (entry === existing ? { ...entry, email, resetAt } : entry)));
  }
}

/** The account [uid] was found deleted (idempotent). */
export function recordDeletedAccount(uid: string, email: string | null, now: number, store: Store | null = defaultStore()) {
  add(store, { uid, scope: 'account', email, detectedAt: now, keptAt: null, resetAt: null });
}

/** A 그뚠 reset [resetAt] left copies of [uid] held on this device (idempotent). */
export function recordGeuttunHeld(uid: string, resetAt: number, now: number, store: Store | null = defaultStore()) {
  add(store, { uid, scope: 'geuttun', email: null, detectedAt: now, keptAt: null, resetAt });
}

/** [남겨 두기]: keep the copies and ask again after ASK_AGAIN_MS. */
export function keepDeletedAccount(uid: string, now: number, scope: QuestionScope = 'account', store: Store | null = defaultStore()) {
  write(store, readDeletedAccounts(store).map(entry => (entry.uid === uid && entry.scope === scope ? { ...entry, keptAt: now } : entry)));
}

/** The question is answered by a cleanup (the cleanup's own agreement record takes over its retries). A whole-account
 * answer also settles that uid's 그뚠 question. */
export function forgetDeletedAccount(uid: string, scope: QuestionScope = 'account', store: Store | null = defaultStore()) {
  write(store, readDeletedAccounts(store).filter(entry => entry.uid !== uid || (scope === 'geuttun' && entry.scope === 'account')));
}

/** Entries to ask about now: never answered, or kept at least ASK_AGAIN_MS ago. A deleted account's question comes
 * before (and replaces) a 그뚠 question of the same uid. */
export function dueQuestions(entries: DeletedAccount[], now: number): DeletedAccount[] {
  const deleted = new Set(entries.filter(entry => entry.scope === 'account').map(entry => entry.uid));
  return entries
    .filter(entry => entry.scope === 'account' || !deleted.has(entry.uid))
    .filter(entry => entry.keptAt === null || now - entry.keptAt >= ASK_AGAIN_MS)
    .sort((a, b) => (a.scope === b.scope ? a.detectedAt - b.detectedAt : a.scope === 'account' ? -1 : 1));
}

/**
 * The questions to show now (dueQuestions), dropping only those known to have nothing left. An account question
 * stays while [hasData] says there is data or cannot tell (null: a store was not readable); a 그뚠 question while
 * [heldCount] (held copies here plus the phone's held widget writes) is above 0 or unknown. On the phone the account
 * question always stays: native data cannot be seen from here. Settled questions are forgotten.
 */
export async function pickQuestions(deps: {
  now: number; android: boolean;
  hasData: (uid: string) => Promise<boolean | null>;
  heldCount: (uid: string) => Promise<number | null>;
}, store: Store | null = defaultStore()): Promise<DeletedAccount[]> {
  const shown: DeletedAccount[] = [];
  for (const entry of dueQuestions(readDeletedAccounts(store), deps.now)) {
    const left = entry.scope === 'account'
      ? (deps.android ? true : await deps.hasData(entry.uid).catch(() => null))
      : await deps.heldCount(entry.uid).then(count => (count === null ? null : count > 0)).catch(() => null);
    if (left === false) forgetDeletedAccount(entry.uid, entry.scope, store);
    else shown.push(entry);
  }
  return shown;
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
