// What `firebase/firestore` resolves to in the app bundle (next.config.ts aliases it here for Turbopack and webpack), so
// every client write, present or future, goes through it (docs/account-deletion-device-contract.md 4.2). The same API, but
// every write whose path is 그뚠 data of an account (users/{uid}/<그뚠 collection>/…, or 그뚠 fields of users/{uid}) first
// checks the page generation fence (src/app/propig/_lib/geuttunWriteGuard.ts): a page whose data predates a newer reset
// refuses the write with GeuttunResetPending instead of putting deleted data back. Batches and transactions check each
// write as it is added. This module imports the real SDK as `@firebase/firestore` (what `firebase/firestore`
// re-exports), which nothing else may import (scripts/verify-geuttun-write-guard.mjs).
import * as firestore from '@firebase/firestore';
import { assertFreshPage, assertMarkerForPage, geuttunPathOwner, pageFenceEnabled } from '@/app/propig/_lib/geuttunWriteGuard';

export * from '@firebase/firestore';

type Ref = { path: string };

/** Refuses a write to 그뚠 data of a stale page (see the file comment). */
export function checkGeuttunWrite(ref: Ref, data?: unknown) {
  const uid = geuttunPathOwner(ref.path, data);
  if (uid) assertFreshPage(uid);
}

const rejecting = <T,>(run: () => Promise<T>): Promise<T> => {
  try {
    return run();
  } catch (error) {
    return Promise.reject(error);
  }
};

export const setDoc = ((ref: Ref, data: unknown, options?: firestore.SetOptions) => rejecting(() => {
  checkGeuttunWrite(ref, data);
  return options === undefined
    ? firestore.setDoc(ref as firestore.DocumentReference, data as firestore.DocumentData)
    : firestore.setDoc(ref as firestore.DocumentReference, data as firestore.DocumentData, options);
})) as typeof firestore.setDoc;

export const updateDoc = ((ref: Ref, ...rest: unknown[]) => rejecting(() => {
  checkGeuttunWrite(ref, rest[0]);
  return (firestore.updateDoc as (...args: unknown[]) => Promise<void>)(ref, ...rest);
})) as typeof firestore.updateDoc;

export const addDoc = ((ref: Ref, data: unknown) => rejecting(() => {
  checkGeuttunWrite(ref, data);
  return firestore.addDoc(ref as firestore.CollectionReference, data as firestore.DocumentData);
})) as typeof firestore.addDoc;

export const deleteDoc = ((ref: Ref) => rejecting(() => {
  checkGeuttunWrite(ref);
  return firestore.deleteDoc(ref as firestore.DocumentReference);
})) as typeof firestore.deleteDoc;

/**
 * set/update/delete of a batch or transaction, checked as they are added; chaining returns the guarded object. In a
 * transaction ([transaction]), the first read of an account's 그뚠 document also reads that account's reset marker in
 * the same transaction and refuses the transaction when the marker is newer than this page's data: the server's
 * answer, not only what this page knows, decides (geuttunWriteGuard.assertMarkerForPage).
 */
function guardWrites<T extends object>(target: T, transaction = false): T {
  const checked = new Set<string>();
  const guarded: T = new Proxy(target, {
    get(object, key) {
      const value = Reflect.get(object, key, object) as unknown;
      if (typeof value !== 'function') return value;
      if (transaction && key === 'get') {
        return async (ref: firestore.DocumentReference) => {
          const uid = geuttunPathOwner(ref.path);
          if (!uid || !pageFenceEnabled() || checked.has(uid)) return (value as (r: unknown) => unknown).call(object, ref);
          checked.add(uid);
          const marker = firestore.doc(ref.firestore, 'users', uid, 'accountState', 'geuttunReset');
          const [snapshot, markerSnapshot] = await Promise.all([
            (value as (r: unknown) => Promise<firestore.DocumentSnapshot>).call(object, ref),
            (value as (r: unknown) => Promise<firestore.DocumentSnapshot>).call(object, marker),
          ]);
          assertMarkerForPage(uid, markerSnapshot.data()?.resetAt);
          return snapshot;
        };
      }
      if (key === 'set' || key === 'update' || key === 'delete') {
        return (ref: Ref, ...rest: unknown[]) => {
          checkGeuttunWrite(ref, rest[0]);
          const result = (value as (...args: unknown[]) => unknown).call(object, ref, ...rest);
          return result === object ? guarded : result;
        };
      }
      return (value as (...args: unknown[]) => unknown).bind(object);
    },
  });
  return guarded;
}

export const writeBatch = ((db: firestore.Firestore) => guardWrites(firestore.writeBatch(db))) as typeof firestore.writeBatch;

export const runTransaction = (<T,>(db: firestore.Firestore, update: (transaction: firestore.Transaction) => Promise<T>,
  options?: firestore.TransactionOptions) =>
  firestore.runTransaction(db, transaction => update(guardWrites(transaction, true)), options)) as typeof firestore.runTransaction;
