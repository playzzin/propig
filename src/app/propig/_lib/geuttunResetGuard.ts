// 그뚠 reset generation (docs/account-deletion-device-contract.md 2.2). After "그뚠 데이터만 지우기" the server
// leaves users/{uid}/accountState/geuttunReset { resetAt }. This browser never uploads 그뚠 work queued before a
// reset it has not applied:
// 1. Before an upload pass, applyGeuttunReset reads the generation from the server (every time, no cache) and drops
//    this browser's 그뚠 copies of the account when a newer reset exists. Callers that wait for the same read all get
//    its result.
// 2. Every queued edit carries the generation this browser had applied when the edit was queued
//    (queuedResetGeneration). Inside each write transaction the marker is read again and compared with that pinned
//    value (assertQueuedGeneration), never with the shared latest value: another tab may have applied a newer reset
//    after this tab read the edit from its queue. A newer marker aborts the write (GeuttunResetPending) and the
//    caller discards with discardForReset.
import { clearLocalAccountData } from './geuttunLocalData';

const seenKey = (uid: string) => `geuttun-reset-seen:v1:${encodeURIComponent(uid)}`;
const inflight = new Map<string, Promise<ResetCheck>>();

/** Path segments of the marker document, for `doc(db, ...geuttunResetPath(uid))` in a transaction. */
export const geuttunResetPath = (uid: string) => ['users', uid, 'accountState', 'geuttunReset'] as const;

/** A newer reset than this browser applied: the write that found it must not happen. */
export class GeuttunResetPending extends Error {
  constructor(public readonly resetAt: number) {
    super('그뚠 데이터가 지워져 이전 작업을 보내지 않습니다.');
    this.name = 'GeuttunResetPending';
  }
}

export function readSeen(uid: string): number | null {
  try {
    const value = Number(localStorage.getItem(seenKey(uid)));
    return Number.isFinite(value) && value > 0 ? value : null;
  } catch {
    return null;
  }
}

function writeSeen(uid: string, resetAt: number) {
  try { localStorage.setItem(seenKey(uid), String(resetAt)); } catch { /* the next check reads the server again */ }
}

/** `resetAt` of a marker document's data (Firestore Timestamp), or null. */
export function resetAtOf(value: unknown): number | null {
  const candidate = value as { toMillis?: () => number } | null | undefined;
  const millis = typeof candidate?.toMillis === 'function' ? candidate.toMillis() : NaN;
  return Number.isFinite(millis) && millis > 0 ? millis : null;
}

/**
 * Pure decision, exported for the checks: [resetAt] the server's generation (ms, null = never reset), [seen] the last
 * applied one, [hasQueuedWork] whether this browser holds unsent 그뚠 work for the account. A browser that never saw a
 * generation cannot tell old work from new, so it drops queued work rather than bringing deleted data back.
 */
export function resetDecision(resetAt: number | null, seen: number | null, hasQueuedWork: boolean): 'none' | 'record' | 'discard' {
  if (resetAt === null || (seen !== null && seen >= resetAt)) return 'none';
  if (seen === null && !hasQueuedWork) return 'record';
  return 'discard';
}

/** The generation to pin on an edit queued now: the last reset this browser applied (null = none). */
export const queuedResetGeneration = (uid: string): number | null => readSeen(uid);

/**
 * Whether an edit pinned to [queuedGeneration] predates the reset [resetAt]. No pinned value (null: queued before any
 * applied reset; undefined: queued by a version before this field) counts as the oldest generation: never compared
 * with the shared applied value, which another tab may have raised after this tab read the edit.
 */
export function predatesReset(queuedGeneration: number | null | undefined, resetAt: number): boolean {
  return queuedGeneration === null || queuedGeneration === undefined || resetAt > queuedGeneration;
}

/**
 * Throws GeuttunResetPending when [markerResetAt] (read in the write's transaction) is newer than [queuedGeneration],
 * the generation pinned on the edit when it was queued (see predatesReset).
 */
export function assertQueuedGeneration(_uid: string, markerResetAt: unknown, queuedGeneration: number | null | undefined) {
  const resetAt = resetAtOf(markerResetAt);
  if (resetAt !== null && predatesReset(queuedGeneration, resetAt)) throw new GeuttunResetPending(resetAt);
}

/** The same check against the applied generation (writes that are not queued edits). */
export function assertNoNewerReset(uid: string, markerResetAt: unknown) {
  const resetAt = resetAtOf(markerResetAt);
  const seen = readSeen(uid);
  if (resetAt !== null && (seen === null || resetAt > seen)) throw new GeuttunResetPending(resetAt);
}

/**
 * A write found the reset [resetAt]. Not applied here yet: drops this browser's 그뚠 copies of [uid] and records
 * [resetAt] (throws when the copies could not be removed). Already applied (another tab did it after this tab read its
 * queue): only [dropStale] runs, removing the edits pinned before [resetAt]; edits queued after the reset stay.
 */
export async function discardForReset(uid: string, resetAt: number, dropStale?: (resetAt: number) => Promise<void>): Promise<number> {
  const seen = readSeen(uid);
  if (dropStale && seen !== null && seen >= resetAt) {
    await dropStale(resetAt);
    return 0;
  }
  const cleanup = await clearLocalAccountData('geuttun', uid);
  // Record the generation only when the copies are gone, so a failed cleanup is retried before any upload.
  if (cleanup.failed.length) throw new Error('그뚠 사본을 지우지 못했습니다.');
  writeSeen(uid, resetAt);
  return cleanup.removedKeys;
}

type ResetCheck = { decision: 'none' | 'record' | 'discard'; resetAt: number | null; removed: number };

async function check(uid: string, hasQueuedWork: () => boolean): Promise<ResetCheck> {
  const [{ db }, { doc, getDocFromServer }] = await Promise.all([import('@/firebase/config'), import('firebase/firestore')]);
  const snapshot = await getDocFromServer(doc(db, ...geuttunResetPath(uid)));
  const resetAt = snapshot.exists() ? resetAtOf(snapshot.get('resetAt')) : null;
  const decision = resetDecision(resetAt, readSeen(uid), hasQueuedWork());
  let removed = 0;
  if (decision === 'discard' && resetAt !== null) removed = await discardForReset(uid, resetAt);
  if (decision === 'record' && resetAt !== null) writeSeen(uid, resetAt);
  return { decision, resetAt, removed };
}

/** One server read per uid at a time; callers that wait for it get its result. */
function shared(uid: string, hasQueuedWork: () => boolean): Promise<ResetCheck> {
  const running = inflight.get(uid);
  if (running) return running;
  const result = check(uid, hasQueuedWork).finally(() => inflight.delete(uid));
  inflight.set(uid, result);
  return result;
}

/**
 * Resolves true when a newer reset was found and this browser's queued work was dropped (the caller must re-read
 * its journal and not upload what it read before). Rejects when the generation cannot be read, so callers retry
 * instead of uploading blind. Reads the server on every call; concurrent callers share one read and its result.
 */
export function applyGeuttunReset(uid: string, hasQueuedWork: () => boolean): Promise<boolean> {
  return shared(uid, hasQueuedWork).then(result => result.decision === 'discard');
}

/**
 * App start and sign-in (the web and the Android app's screens; not the Windows desktop documents). Any reset newer
 * than the one this browser applied, also the first one it ever sees, removes this browser's 그뚠 copies of [uid]
 * without asking: they mirror data the owner deleted on purpose, would keep showing it, and some screens would write
 * it back while the account stays signed in. Copies made after an applied reset stay (the generation is recorded).
 * Resolves the reset and the number of removed keys when copies were dropped, else null. Rejects when the marker
 * cannot be read (the next start asks again).
 */
export async function applyGeuttunResetOnOpen(uid: string): Promise<{ resetAt: number; removed: number } | null> {
  const result = await shared(uid, () => true);
  return result.decision === 'discard' && result.resetAt !== null ? { resetAt: result.resetAt, removed: result.removed } : null;
}
