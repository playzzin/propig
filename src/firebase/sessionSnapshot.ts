// The session Firebase Auth persisted in this browser, read once as the page starts. When the account was deleted
// on another device, the SDK's start-up reload fails and the SDK removes this record before any listener sees the
// user; this copy lets the app still ask Auth whether that account was deleted (src/app/propig/_lib/accountGoneSignal.ts).
// The copy stays in memory only. Nothing is written, and a missing database is never created.
//
// Format: the SDK's indexedDBLocalPersistence (`firebaseLocalStorageDb` / `firebaseLocalStorage`, key
// `firebase:authUser:<apiKey>:[DEFAULT]`, the User's toJSON() under `value`), or browserLocalPersistence (the same key
// in localStorage) where IndexedDB is not available.

const DATABASE = 'firebaseLocalStorageDb';
const STORE = 'firebaseLocalStorage';

export const persistedUserKey = (apiKey: string) => `firebase:authUser:${apiKey}:[DEFAULT]`;

function readIndexedDb(key: string): Promise<unknown> {
  return new Promise(resolve => {
    let request: IDBOpenDBRequest;
    try {
      request = indexedDB.open(DATABASE);
    } catch {
      resolve(null);
      return;
    }
    request.onupgradeneeded = () => request.transaction?.abort(); // did not exist: do not create it
    request.onerror = () => resolve(null);
    request.onblocked = () => resolve(null);
    request.onsuccess = () => {
      const db = request.result;
      try {
        if (!db.objectStoreNames.contains(STORE)) {
          db.close();
          resolve(null);
          return;
        }
        const read = db.transaction(STORE, 'readonly').objectStore(STORE).get(key);
        read.onsuccess = () => { db.close(); resolve((read.result as { value?: unknown } | undefined)?.value ?? null); };
        read.onerror = () => { db.close(); resolve(null); };
      } catch {
        db.close();
        resolve(null);
      }
    };
  });
}

function readLocalStorage(key: string): unknown {
  try {
    return JSON.parse(localStorage.getItem(key) ?? 'null');
  } catch {
    return null;
  }
}

let snapshot: Promise<unknown> | null = null;

/**
 * Starts reading the persisted user (once per page). Call it while the module graph loads, before the SDK's start-up
 * reload can finish. Resolves the record (the User's toJSON()) or null.
 */
export function persistedSessionAtStart(apiKey: string | undefined): Promise<unknown> {
  if (snapshot) return snapshot;
  if (typeof window === 'undefined' || !apiKey) return Promise.resolve(null);
  const key = persistedUserKey(apiKey);
  snapshot = (typeof indexedDB === 'undefined' ? Promise.resolve(null) : readIndexedDb(key))
    .then(value => value ?? readLocalStorage(key))
    .catch(() => null);
  return snapshot;
}
