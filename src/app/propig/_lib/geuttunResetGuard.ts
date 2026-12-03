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
const inflight = new Map<string, Promise<boolean>>();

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
 * Throws GeuttunResetPending when [markerResetAt] (read in the write's transaction) is newer than [queuedGeneration],
 * the generation pinned on the edit when it was queued. [queuedGeneration] undefined = an edit queued by an older
 * version without a pinned value: compared with the applied generation as before.
 */
export function assertQueuedGeneration(uid: string, markerResetAt: unknown, queuedGeneration: number | null | undefined) {
  const resetAt = resetAtOf(markerResetAt);
  const pinned = queuedGeneration === undefined ? readSeen(uid) : queuedGeneration;
  if (resetAt !== null && (pinned === null || resetAt > pinned)) throw new GeuttunResetPending(resetAt);
}

/** Same check against the applied generation (writes that are not queued edits). */
export function assertNoNewerReset(uid: string, markerResetAt: unknown) {
  assertQueuedGeneration(uid, markerResetAt, undefined);
}

/** Drops this browser's 그뚠 copies of [uid] and records [resetAt]; throws when the copies could not be removed. */
export async function discardForReset(uid: string, resetAt: number) {
  const cleanup = await clearLocalAccountData('geuttun', uid);
  // Record the generation only when the copies are gone, so a failed cleanup is retried before any upload.
  if (cleanup.failed.length) throw new Error('그뚠 사본을 지우지 못했습니다.');
  writeSeen(uid, resetAt);
}

async function check(uid: string, hasQueuedWork: () => boolean): Promise<boolean> {
  const [{ db }, { doc, getDocFromServer }] = await Promise.all([import('@/firebase/config'), import('firebase/firestore')]);
  const snapshot = await getDocFromServer(doc(db, ...geuttunResetPath(uid)));
  const resetAt = snapshot.exists() ? resetAtOf(snapshot.get('resetAt')) : null;
  const decision = resetDecision(resetAt, readSeen(uid), hasQueuedWork());
  if (decision === 'discard' && resetAt !== null) await discardForReset(uid, resetAt);
  if (decision === 'record' && resetAt !== null) writeSeen(uid, resetAt);
  return decision === 'discard';
}

/**
 * Resolves true when a newer reset was found and this browser's queued work was dropped (the caller must re-read
 * its journal and not upload what it read before). Rejects when the generation cannot be read, so callers retry
 * instead of uploading blind. Reads the server on every call; concurrent callers share one read and its result.
 */
export function applyGeuttunReset(uid: string, hasQueuedWork: () => boolean): Promise<boolean> {
  const running = inflight.get(uid);
  if (running) return running;
  const result = check(uid, hasQueuedWork).finally(() => inflight.delete(uid));
  inflight.set(uid, result);
  return result;
}
