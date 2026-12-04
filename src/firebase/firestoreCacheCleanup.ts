// This browser's Firestore IndexedDB cache (enableMultiTabIndexedDbPersistence in ./config) after an explicit sign-out
// (docs/memo-performance.md 0, docs/account-data-inventory.md). The cache is a copy of server data the screens read,
// and it also holds the SDK's queue of writes not yet sent. On logout it is cleared only when that queue is empty:
// 1. before signing out, [markCacheForClearingIfSent] waits a moment for the account's writes to reach the server and,
//    when they did, marks the cache for clearing. A write still waiting (offline) leaves the cache as it is, so the
//    write is sent when that account signs in again.
// 2. the cache can only be cleared before Firestore starts in a page, so [settleMarkedCache] runs at the next start
//    (ensureFirestorePersistence waits for it, AuthContext runs it at the first auth notice). Another open tab of this
//    site keeps the cache in use: the mark stays for a later start.
// 3. a sign-in before the cache could be cleared (the same page, or a start while another tab holds it) drops the mark
//    ([forgetCacheMark]): from then on the cache may hold that session's own unsent writes.
// The memo store in localStorage (sticky_notes:v1:{uid}) is not touched here: it can hold unsent edits and stays.
import { clearIndexedDbPersistence, waitForPendingWrites, type Firestore } from 'firebase/firestore';

export const CACHE_CLEAR_KEY = 'propig:firestore-cache-clear:v1';
/** How long logout waits for the account's writes to reach the server before it leaves the cache in place. */
export const PENDING_WRITES_WAIT_MS = 1500;

function storage(): Storage | null {
  try {
    return typeof localStorage === 'undefined' ? null : localStorage;
  } catch {
    return null;
  }
}

export const cacheMarked = () => storage()?.getItem(CACHE_CLEAR_KEY) === '1';

export function forgetCacheMark() {
  try { storage()?.removeItem(CACHE_CLEAR_KEY); } catch { /* nothing to forget */ }
}

/**
 * Before an explicit sign-out: marks the cache for clearing when every write of the signed-in account reached the
 * server within [waitMs]. [ensure] starts Firestore with its persistent cache first, so writes queued by an earlier
 * page are counted too. Resolves whether it marked.
 */
export async function markCacheForClearingIfSent(db: Firestore, ensure: () => Promise<void>, waitMs = PENDING_WRITES_WAIT_MS): Promise<boolean> {
  try {
    await ensure();
    let timer: ReturnType<typeof setTimeout> | undefined;
    const sent = await Promise.race([
      waitForPendingWrites(db).then(() => true),
      new Promise<boolean>(resolve => { timer = setTimeout(() => resolve(false), waitMs); }),
    ]).finally(() => clearTimeout(timer));
    if (sent) storage()?.setItem(CACHE_CLEAR_KEY, '1');
    return sent;
  } catch {
    return false;
  }
}

const settled = new WeakMap<object, Promise<'none' | 'cleared' | 'kept'>>();

/**
 * Clears the cache marked at the last sign-out, once per page and before Firestore starts. 'kept' when it is in use
 * (Firestore already started in this page, or another tab has it open): the mark stays for a later start.
 */
export function settleMarkedCache(db: Firestore): Promise<'none' | 'cleared' | 'kept'> {
  const running = settled.get(db);
  if (running) return running;
  const result = (async () => {
    if (!cacheMarked()) return 'none' as const;
    try {
      await clearIndexedDbPersistence(db);
      forgetCacheMark();
      return 'cleared' as const;
    } catch {
      return 'kept' as const;
    }
  })();
  settled.set(db, result);
  return result;
}
