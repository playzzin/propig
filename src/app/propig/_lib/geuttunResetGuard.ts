// 그뚠 reset generation (docs/account-deletion-device-contract.md 2.2). After "그뚠 데이터만 지우기" the server
// leaves users/{uid}/accountState/geuttunReset { resetAt }. Before this browser uploads queued 그뚠 work (desktop
// memo and to-do journals) it compares that generation with the last one it applied. Work queued before a newer
// reset is never uploaded: this browser's 그뚠 copies of the account are dropped, then the generation is recorded.
import { clearLocalAccountData } from './geuttunLocalData';

const seenKey = (uid: string) => `geuttun-reset-seen:v1:${encodeURIComponent(uid)}`;
const RECHECK_MS = 60_000;
const checks = new Map<string, { at: number; result: Promise<boolean> }>();

function readSeen(uid: string): number | null {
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

async function check(uid: string, hasQueuedWork: () => boolean): Promise<boolean> {
  const [{ db }, { doc, getDocFromServer }] = await Promise.all([import('@/firebase/config'), import('firebase/firestore')]);
  const snapshot = await getDocFromServer(doc(db, 'users', uid, 'accountState', 'geuttunReset'));
  const value = snapshot.exists() ? snapshot.get('resetAt') : null;
  const resetAt = value && typeof value.toMillis === 'function' ? value.toMillis() as number : null;
  const decision = resetDecision(resetAt, readSeen(uid), hasQueuedWork());
  if (decision === 'discard') {
    const cleanup = await clearLocalAccountData('geuttun', uid);
    // Record the generation only when the copies are gone, so a failed cleanup is retried before any upload.
    if (cleanup.failed.length) throw new Error('그뚠 사본을 지우지 못했습니다.');
  }
  if (decision !== 'none' && resetAt !== null) writeSeen(uid, resetAt);
  return decision === 'discard';
}

/**
 * Resolves true when a newer reset was found and this browser's queued work was dropped (the caller must not upload
 * what it read before). Rejects when the generation cannot be read, so callers retry instead of uploading blind.
 */
export function applyGeuttunReset(uid: string, hasQueuedWork: () => boolean): Promise<boolean> {
  const cached = checks.get(uid);
  if (cached && Date.now() - cached.at < RECHECK_MS) return cached.result.then(() => false);
  const result = check(uid, hasQueuedWork);
  checks.set(uid, { at: Date.now(), result });
  result.catch(() => checks.delete(uid));
  return result;
}
