// What `firebase/firestore` resolves to in the app bundle (next.config.ts aliases it here for Turbopack and webpack), so
// every client write, present or future, goes through it (docs/account-deletion-device-contract.md 4.2). The same API, but
// every write whose path is 그뚠 data of an account (users/{uid}/<그뚠 collection>/…, or 그뚠 fields of users/{uid}) first
// checks the page generation fence (src/app/propig/_lib/geuttunWriteGuard.ts): a page whose data predates a newer reset
// refuses the write with GeuttunResetPending instead of putting deleted data back. Batches and transactions check each
// write as it is added. Creates and updates of the collections the server checks (GEUTTUN_GENERATION_COLLECTIONS) also
// carry the generation this page's data was loaded under (geuttunGen) and this write's server time (geuttunGenAt), so the
// server refuses a write that reaches it after a newer reset, from the SDK's own offline queue too (firestore.rules
// geuttunGenCurrent). This module imports the real SDK as `@firebase/firestore` (what `firebase/firestore` re-exports),
// which nothing else may import (scripts/verify-geuttun-write-guard.mjs).
import * as firestore from '@firebase/firestore';
import {
  assertFreshPage, assertMarkerForPage, GENERATION_AT_FIELD, GENERATION_FIELD, generationOwner, geuttunPathOwner,
  pageFenceEnabled, writeGeneration,
} from '@/app/propig/_lib/geuttunWriteGuard';

export * from '@firebase/firestore';

type Ref = { path: string };

const isFieldPath = (value: unknown) => typeof firestore.FieldPath === 'function' && value instanceof firestore.FieldPath;
type Converted = Ref & {
  converter?: { toFirestore: (data: unknown, options?: unknown) => unknown } | null;
  withConverter?: (converter: null) => Ref;
};

/** The field names an update's arguments write: an object's keys, or the field paths of an argument list. */
function updatedFields(rest: readonly unknown[]): unknown[] {
  const [first] = rest;
  if (first && typeof first === 'object' && !isFieldPath(first)) return Object.keys(first);
  return rest.filter((_, index) => index % 2 === 0);
}

const fieldsOf = (data: unknown): unknown[] => (data && typeof data === 'object' ? Object.keys(data) : []);

/** Refuses a write to 그뚠 data of a stale page (see the file comment). [fields]: the written field names. */
export function checkGeuttunWrite(ref: Ref, fields: readonly unknown[] = []) {
  const uid = geuttunPathOwner(ref.path, Object.fromEntries(fields.filter(field => typeof field === 'string').map(field => [field, true])));
  if (uid) assertFreshPage(uid);
}

const generationFields = (uid: string) =>
  ({ [GENERATION_FIELD]: writeGeneration(uid), [GENERATION_AT_FIELD]: firestore.serverTimestamp() });

/** A set's reference, data and options as sent: converted by the reference's converter, then stamped (file comment). */
export function prepareSet(ref: Ref, data: unknown, options?: firestore.SetOptions) {
  let target: Ref = ref;
  let value = data;
  const { converter } = ref as Converted;
  if (converter && typeof (ref as Converted).withConverter === 'function') {
    value = options === undefined ? converter.toFirestore(data) : converter.toFirestore(data, options);
    target = (ref as Converted).withConverter!(null);
  }
  const uid = generationOwner(target.path, fieldsOf(value));
  if (!uid || !value || typeof value !== 'object') return { ref: target, data: value, options };
  const stamped = { ...(value as Record<string, unknown>), ...generationFields(uid) };
  const mergeFields = (options as { mergeFields?: unknown[] } | undefined)?.mergeFields;
  return {
    ref: target, data: stamped,
    options: Array.isArray(mergeFields) ? { ...options, mergeFields: [...mergeFields, GENERATION_FIELD, GENERATION_AT_FIELD] } : options,
  };
}

/** An update's arguments as sent: stamped (file comment), as an object or as an argument list. */
export function prepareUpdate(ref: Ref, rest: readonly unknown[]): unknown[] {
  const uid = generationOwner(ref.path, updatedFields(rest));
  if (!uid) return [...rest];
  const [first] = rest;
  if (first && typeof first === 'object' && !isFieldPath(first)) {
    return [{ ...(first as Record<string, unknown>), ...generationFields(uid) }];
  }
  return [...rest, GENERATION_FIELD, writeGeneration(uid), GENERATION_AT_FIELD, firestore.serverTimestamp()];
}

const rejecting = <T,>(run: () => Promise<T>): Promise<T> => {
  try {
    return run();
  } catch (error) {
    return Promise.reject(error);
  }
};

export const setDoc = ((ref: Ref, data: unknown, options?: firestore.SetOptions) => rejecting(() => {
  checkGeuttunWrite(ref, fieldsOf(data));
  const sent = prepareSet(ref, data, options);
  return sent.options === undefined
    ? firestore.setDoc(sent.ref as firestore.DocumentReference, sent.data as firestore.DocumentData)
    : firestore.setDoc(sent.ref as firestore.DocumentReference, sent.data as firestore.DocumentData, sent.options);
})) as typeof firestore.setDoc;

export const updateDoc = ((ref: Ref, ...rest: unknown[]) => rejecting(() => {
  checkGeuttunWrite(ref, updatedFields(rest));
  return (firestore.updateDoc as (...args: unknown[]) => Promise<void>)(ref, ...prepareUpdate(ref, rest));
})) as typeof firestore.updateDoc;

export const addDoc = ((ref: Ref, data: unknown) => rejecting(() => {
  checkGeuttunWrite(ref, fieldsOf(data));
  const sent = prepareSet(ref, data);
  return firestore.addDoc(sent.ref as firestore.CollectionReference, sent.data as firestore.DocumentData);
})) as typeof firestore.addDoc;

export const deleteDoc = ((ref: Ref) => rejecting(() => {
  checkGeuttunWrite(ref);
  return firestore.deleteDoc(ref as firestore.DocumentReference);
})) as typeof firestore.deleteDoc;

/**
 * set/update/delete of a batch or transaction, checked and stamped as they are added; chaining returns the guarded
 * object. In a transaction ([transaction]), the first read of an account's 그뚠 document also reads that account's reset
 * marker in the same transaction and refuses the transaction when the marker is newer than this page's data: the server's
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
          // Only the owner reads the marker; an admin's transaction on another account (a device removal) goes on.
          const [snapshot, markerSnapshot] = await Promise.all([
            (value as (r: unknown) => Promise<firestore.DocumentSnapshot>).call(object, ref),
            (value as (r: unknown) => Promise<firestore.DocumentSnapshot>).call(object, marker).catch((error: unknown) => {
              if ((error as { code?: string })?.code === 'permission-denied') return null;
              throw error;
            }),
          ]);
          if (markerSnapshot) assertMarkerForPage(uid, markerSnapshot.data()?.resetAt);
          return snapshot;
        };
      }
      const call = (...args: unknown[]) => {
        const result = (value as (...args: unknown[]) => unknown).call(object, ...args);
        return result === object ? guarded : result;
      };
      if (key === 'set') {
        return (ref: Ref, data: unknown, options?: firestore.SetOptions) => {
          checkGeuttunWrite(ref, fieldsOf(data));
          const sent = prepareSet(ref, data, options);
          return sent.options === undefined ? call(sent.ref, sent.data) : call(sent.ref, sent.data, sent.options);
        };
      }
      if (key === 'update') {
        return (ref: Ref, ...rest: unknown[]) => {
          checkGeuttunWrite(ref, updatedFields(rest));
          return call(ref, ...prepareUpdate(ref, rest));
        };
      }
      if (key === 'delete') {
        return (ref: Ref) => {
          checkGeuttunWrite(ref);
          return call(ref);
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
