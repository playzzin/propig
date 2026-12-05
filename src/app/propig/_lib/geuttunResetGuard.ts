// 그뚠 reset generation (docs/account-deletion-device-contract.md 2.2). After "그뚠 데이터만 지우기" the server
// leaves users/{uid}/accountState/geuttunReset { resetAt }. This browser never uploads 그뚠 work queued before a
// reset it has not applied:
// 1. Before an upload pass, applyGeuttunReset reads the generation from the server (every time, no cache) and, when a
//    newer reset exists, replaces this browser's server caches of the account and holds what only it can restore
//    (never uploaded, kept until the user answers; holdForResetGuard). Callers that wait for the same read all get
//    its result.
// 2. Every queued edit carries the generation this browser had applied when the edit was queued
//    (queuedResetGeneration). Inside each write transaction the marker is read again and compared with that pinned
//    value (assertQueuedGeneration), never with the shared latest value: another tab may have applied a newer reset
//    after this tab read the edit from its queue. A newer marker aborts the write (GeuttunResetPending) and the
//    caller holds the old edits with holdForResetGuard.
import { holdForReset, type HoldResult } from './geuttunLocalData';
import { recordGeuttunHeld } from './deletedAccounts';
import {
  GeuttunResetPending, noteKnownReset, noteResetApplied, pageFenceEnabled, pageGeneration, readSeen,
} from './geuttunWriteGuard';

export { GeuttunResetPending, readSeen };

const seenKey = (uid: string) => `geuttun-reset-seen:v1:${encodeURIComponent(uid)}`;
const inflight = new Map<string, Promise<ResetCheck>>();

/** Path segments of the marker document, for `doc(db, ...geuttunResetPath(uid))` in a transaction. */
export const geuttunResetPath = (uid: string) => ['users', uid, 'accountState', 'geuttunReset'] as const;

function writeSeen(uid: string, resetAt: number) {
  noteKnownReset(uid, resetAt); // a failed record still leaves this page knowing the generation
  try { localStorage.setItem(seenKey(uid), String(resetAt)); } catch { /* the next check reads the server again */ }
  // The applied generation is recorded: this tab's screens drop what predates it (other tabs: the storage event).
  noteResetApplied(uid);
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

/**
 * The generation to pin on an edit queued now. With the page fence on (web, Android screens) it is the page generation:
 * an edit made in a page whose data predates a newer reset is pinned to the old generation and never uploaded. Without
 * it (Windows desktop documents) it is the last reset this browser applied (null = none).
 */
export const queuedResetGeneration = (uid: string): number | null => (pageFenceEnabled() ? pageGeneration(uid) : readSeen(uid));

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
export function assertQueuedGeneration(uid: string, markerResetAt: unknown, queuedGeneration: number | null | undefined) {
  const resetAt = resetAtOf(markerResetAt);
  if (resetAt !== null) noteKnownReset(uid, resetAt);
  if (resetAt !== null && predatesReset(queuedGeneration, resetAt)) throw new GeuttunResetPending(resetAt);
}

/**
 * A live edit of this page (not a queued one): inside the write's transaction, [markerResetAt] must not be newer than the
 * page generation (geuttunWriteGuard). Used by the calculator and the sticky memo text save.
 */
export function assertPageGenerationInTx(uid: string, markerResetAt: unknown) {
  assertQueuedGeneration(uid, markerResetAt, queuedResetGeneration(uid));
}

/** The same check against the applied generation (writes that are not queued edits). */
export function assertNoNewerReset(uid: string, markerResetAt: unknown) {
  const resetAt = resetAtOf(markerResetAt);
  const seen = readSeen(uid);
  if (resetAt !== null && (seen === null || resetAt > seen)) throw new GeuttunResetPending(resetAt);
}

/**
 * A write or a check found the reset [resetAt]. Nothing is uploaded from before it, and nothing only this device can
 * restore is deleted without the user's agreement:
 * - not applied here yet: this browser's 그뚠 copies of [uid] are sorted (holdForReset: server caches go, unsent edits,
 *   conflict and recovery copies, drafts and the market key are held where nothing reads or uploads them), then
 *   [resetAt] is recorded (throws when the copies could not be sorted, so the next pass tries again);
 * - applied already (another tab did it after this tab read its queue): only [holdStale] runs, holding the edits
 *   pinned before [resetAt]; edits queued after the reset stay.
 * Held copies record the 그뚠 question (deletedAccounts) so the user decides about them.
 */
export async function holdForResetGuard(uid: string, resetAt: number, holdStale?: (resetAt: number) => Promise<number>): Promise<HoldResult> {
  noteKnownReset(uid, resetAt);
  const seen = readSeen(uid);
  let result: HoldResult;
  if (holdStale && seen !== null && seen >= resetAt) {
    result = { removed: 0, held: await holdStale(resetAt), failed: [] };
  } else {
    result = await holdForReset(uid, resetAt);
    // Record the generation only when the copies are sorted, so a failure is retried before any upload.
    if (result.failed.length) throw new Error('그뚠 사본을 정리하지 못했습니다.');
    writeSeen(uid, resetAt);
  }
  if (result.held > 0) recordGeuttunHeld(uid, resetAt, Date.now());
  return result;
}

type ResetCheck = { decision: 'none' | 'record' | 'discard'; resetAt: number | null; removed: number; held: number };

async function check(uid: string, hasQueuedWork: () => boolean): Promise<ResetCheck> {
  const [{ db }, { doc, getDocFromServer }] = await Promise.all([import('@/firebase/config'), import('firebase/firestore')]);
  const snapshot = await getDocFromServer(doc(db, ...geuttunResetPath(uid)));
  const resetAt = snapshot.exists() ? resetAtOf(snapshot.get('resetAt')) : null;
  // Any newer reset sorts the copies (server caches replaced, device-only copies held): holding never loses anything,
  // so even a first sight with nothing queued sorts (a retry after a partly failed hold finishes it here).
  void hasQueuedWork;
  const decision = resetDecision(resetAt, readSeen(uid), true);
  let sorted: HoldResult = { removed: 0, held: 0, failed: [] };
  if (decision === 'discard' && resetAt !== null) sorted = await holdForResetGuard(uid, resetAt);
  if (decision === 'record' && resetAt !== null) writeSeen(uid, resetAt);
  return { decision, resetAt, removed: sorted.removed, held: sorted.held };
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
 * Resolves true when a newer reset was found and this browser's queued work was taken out of its queue (held, never
 * sent; the caller must re-read its journal and not upload what it read before). Rejects when the generation cannot be
 * read, so callers retry instead of uploading blind. Reads the server on every call; concurrent callers share one read.
 */
export function applyGeuttunReset(uid: string, hasQueuedWork: () => boolean): Promise<boolean> {
  return shared(uid, hasQueuedWork).then(result => result.decision === 'discard');
}

/**
 * App start and sign-in (the web and the Android app's screens; not the Windows desktop documents). Any reset newer
 * than the one this browser applied, also the first one it ever sees, sorts this browser's 그뚠 copies of [uid]
 * (holdForResetGuard): server caches are replaced without asking, what only this device can restore is held for the
 * user's answer. Copies made after an applied reset stay. Resolves what was removed and held, or null when nothing
 * changed. Rejects when the marker cannot be read (the next start asks again).
 */
export async function applyGeuttunResetOnOpen(uid: string): Promise<{ resetAt: number; removed: number; held: number } | null> {
  const result = await shared(uid, () => true);
  return result.decision === 'discard' && result.resetAt !== null
    ? { resetAt: result.resetAt, removed: result.removed, held: result.held } : null;
}
