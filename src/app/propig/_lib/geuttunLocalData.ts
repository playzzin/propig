// What this browser keeps for one account's 그뚠 data, listed key by key (no prefix guessing: other products'
// drafts such as the emoticon studio, storyboard presets and career applications must stay).
// Used by the account deletion screen (after the user agrees) and by the 그뚠 reset guard (./geuttunResetGuard).
// Each entry names the code that writes it.

import { newestKnownReset, pageIsStale } from './geuttunWriteGuard';

type IdbRecord = { database: string; store: string; key: string };

/** localStorage keys held for [uid] after a 그뚠 reset: `geuttun-held:v1:<uid>:<resetAt>:<original key>`. */
export const heldPrefix = (uid: string) => `geuttun-held:v1:${encodeURIComponent(uid)}:`;
const heldKey = (uid: string, resetAt: number, key: string) => `${heldPrefix(uid)}${resetAt}:${key}`;
/** The reset a held localStorage key of [uid] was held under (null: not a held key of [uid]). */
const heldKeyReset = (uid: string, key: string): number | null => {
  if (!key.startsWith(heldPrefix(uid))) return null;
  const value = Number(key.slice(heldPrefix(uid).length).split(':')[0]);
  return Number.isFinite(value) && value > 0 ? value : null;
};
/** IndexedDB records held for one original key: `held:v1:<resetAt>:<original key>` in the same store. */
const heldRecordPrefix = 'held:v1:';
export const heldRecordKey = (resetAt: number, key: string) => `${heldRecordPrefix}${resetAt}:${key}`;
const isHeldRecordOf = (key: string) => (name: IDBValidKey) =>
  typeof name === 'string' && name.startsWith(heldRecordPrefix) && name.slice(heldRecordPrefix.length).replace(/^\d+:/, '').replace(/~\d+$/, '') === key;
/** The reset a held IndexedDB record key was held under, or null. */
const heldRecordReset = (name: IDBValidKey): number | null => {
  if (typeof name !== 'string' || !name.startsWith(heldRecordPrefix)) return null;
  const value = Number(name.slice(heldRecordPrefix.length).split(':')[0]);
  return Number.isFinite(value) && value > 0 ? value : null;
};

/** localStorage keys and key prefixes of [uid]'s 그뚠 data in this browser. */
export function geuttunLocalKeys(uid: string): { exact: string[]; prefixes: string[]; records: IdbRecord[] } {
  const encoded = encodeURIComponent(uid);
  return {
    exact: [
      `propig:installed-apps:v1:user:${encoded}`, // src/hooks/usePropigAppRegistry.ts
      `sticky_notes:v1:${uid}`, `sticky_notes:v1:${uid}:recovery`, `sticky_notes:tag_colors:v1:${uid}`, // src/utils/stickyNoteUtils.ts
      `propig:doodle-pad:${uid}:v1`, // src/components/propig/DoodlePad.tsx
      `propig:calculator:${uid}:v1`, // src/components/propig/PropigCalculator.tsx
      `propig-smart-memo:v1:${uid}`, // src/components/propig/memos/SmartMemoWorkspace.tsx
      `geuttun.device.android.${uid}`, // src/lib/geuttunAndroidDevice.ts
    ],
    prefixes: [
      `geuttun-local-memo:v1:account:${encoded}:`, // src/app/propig/desktop/_components/desktopMemoJournal.ts
      `geuttun-memo-draft:v1:${encoded}:`, // src/app/propig/desktop/_components/DesktopMemoWidget.tsx
      `geuttun-todo:v1:${encoded}:`, // src/services/todoListService.ts widgetCacheKey
      heldPrefix(uid), // held after a 그뚠 reset (holdForReset) until the user answers
    ],
    records: [
      { database: 'geuttun-desktop-todos', store: 'owners', key: `account:${uid}` }, // desktopTodoJournal.ts
      { database: 'geuttun-market', store: 'connections', key: `user:${uid}` }, // src/app/propig/market/marketConnection.ts
    ],
  };
}

export type LocalCleanup = { removedKeys: number; failed: string[] };

/**
 * Whether [key] belongs to [uid]: the uid (or its URI encoding) is a whole segment of the key, between the key's
 * separators (`:`, `.`, `/`) or its ends. A uid that only occurs inside a longer value, such as another account's
 * uid that contains it, does not match.
 */
export function keyOwnedBy(key: string, uid: string): boolean {
  if (!uid) return false;
  const segments = key.split(/[:./]/);
  return segments.includes(uid) || segments.includes(encodeURIComponent(uid));
}

function storageKeys(storage: Storage): string[] {
  return Array.from({ length: storage.length }, (_, index) => storage.key(index)).filter((key): key is string => Boolean(key));
}

/**
 * Runs [work] in one transaction on [store] of [database] when both exist; never creates a database (resolves
 * [missing] then). [done] sets the result, resolved once the transaction commits.
 */
function withStore<T>(database: string, store: string, mode: IDBTransactionMode,
  work: (objects: IDBObjectStore, done: (value: T) => void) => void, missing: T): Promise<T> {
  return new Promise((resolve, reject) => {
    let created = false;
    const request = indexedDB.open(database);
    request.onupgradeneeded = () => {
      // The database did not exist: stop without creating it.
      created = true;
      request.transaction?.abort();
    };
    request.onerror = () => (created ? resolve(missing) : reject(request.error ?? new Error('open failed')));
    request.onblocked = () => reject(new Error('blocked'));
    request.onsuccess = () => {
      const db = request.result;
      if (!db.objectStoreNames.contains(store)) {
        db.close();
        resolve(missing);
        return;
      }
      let result = missing;
      const transaction = db.transaction(store, mode);
      transaction.oncomplete = () => { db.close(); resolve(result); };
      transaction.onerror = () => { db.close(); reject(transaction.error ?? new Error('transaction failed')); };
      transaction.onabort = () => { db.close(); reject(transaction.error ?? new Error('transaction aborted')); };
      work(transaction.objectStore(store), value => { result = value; });
    };
  });
}

/** Keys of [record] and of its held copies in one store. */
function recordKeys(objects: IDBObjectStore, key: string, then: (keys: IDBValidKey[]) => void) {
  const keys = objects.getAllKeys();
  keys.onsuccess = () => then(keys.result.filter(name => name === key || isHeldRecordOf(key)(name)));
}

/** Deletes [key] and its held copies; resolves how many records went. */
function deleteRecord({ database, store, key }: IdbRecord): Promise<number> {
  return withStore(database, store, 'readwrite', (objects, done) => recordKeys(objects, key, names => {
    for (const name of names) objects.delete(name);
    done(names.length);
  }), 0);
}

/** How many records [key] has, held copies included (with [heldOnly], only those); null when it cannot be read. */
function countRecord({ database, store, key }: IdbRecord, heldOnly = false): Promise<number | null> {
  return withStore(database, store, 'readonly', (objects, done) => recordKeys(objects, key, names => {
    done(heldOnly ? names.filter(isHeldRecordOf(key)).length : names.length);
  }), 0).catch(() => null);
}

/**
 * Removes [uid]'s data from this browser. 그뚠 only: the keys and records of [geuttunLocalKeys] and what a reset held.
 * Whole account: those, plus every other key that names the uid (per-account keys of other products). Other
 * accounts', guests' and device settings stay. [removedKeys] counts localStorage keys and IndexedDB records. Reports
 * what could not be removed instead of claiming success.
 */
export async function clearLocalAccountData(scope: 'account' | 'geuttun', uid: string): Promise<LocalCleanup> {
  const { exact, prefixes, records } = geuttunLocalKeys(uid);
  const failed: string[] = [];
  let removedKeys = 0;
  for (const [label, storage] of [['localStorage', () => localStorage], ['sessionStorage', () => sessionStorage]] as const) {
    try {
      const store = storage();
      for (const key of storageKeys(store)) {
        const geuttun = exact.includes(key) || prefixes.some(prefix => key.startsWith(prefix));
        const account = scope === 'account' && keyOwnedBy(key, uid);
        if (geuttun || account) {
          store.removeItem(key);
          removedKeys += 1;
        }
      }
    } catch {
      failed.push(label);
    }
  }
  if (typeof indexedDB !== 'undefined') {
    for (const record of records) {
      try {
        removedKeys += await deleteRecord(record);
      } catch {
        failed.push(`${record.database}/${record.store}`);
      }
    }
  }
  return { removedKeys, failed };
}

// ---- after a 그뚠 reset: server copies go, what only this device can restore is held -------------------------------
//
// A reset (그뚠 데이터만 지우기 on another device) removed the server data. This browser then sorts [uid]'s copies:
// - display caches of server data are removed without asking (the next read fills them from the server);
// - what only this device can restore (unsent edits, conflict and recovery copies, drafts, the market connection key)
//   is held: moved under keys no screen or uploader reads, so it is neither shown nor uploaded, until the user agrees
//   to clear it (the 그뚠 question) or keeps it;
// - device-local things that never were server data (the doodle pad, the smart memo view settings, the Android
//   device ID) stay where they are.

/** Display caches of server data: removed at a reset without asking. */
function cacheKeys(uid: string) {
  const encoded = encodeURIComponent(uid);
  return {
    exact: [`propig:installed-apps:v1:user:${encoded}`, `sticky_notes:tag_colors:v1:${uid}`],
    prefixes: [`geuttun-todo:v1:${encoded}:`],
  };
}

/** Held at a reset. Memo journal rows are sorted one by one (unsent or conflict: held; else a cache). */
function holdKeys(uid: string) {
  const encoded = encodeURIComponent(uid);
  return {
    // The sticky memo store also feeds a one-time import into an empty server: left in place it would upload the
    // deleted memos again, so it is held, not kept in place.
    exact: [`sticky_notes:v1:${uid}`, `sticky_notes:v1:${uid}:recovery`],
    prefixes: [`geuttun-memo-draft:v1:${encoded}:`],
    memoRows: `geuttun-local-memo:v1:account:${encoded}:`,
    // The calculator's own copy: a cache only once the account confirmed the same values (PropigCalculator
    // writeLocalData); an unconfirmed (offline) or older copy without the flag is held.
    calculator: `propig:calculator:${uid}:v1`,
  };
}

/** Whether a memo journal row holds something only this device has (an unsent edit or a conflict copy). */
function memoRowIsLocal(raw: string | null): boolean {
  try {
    const row = JSON.parse(raw ?? 'null') as { pending?: unknown; conflict?: unknown } | null;
    return !row || row.pending === true || row.conflict === true; // unreadable: keep it rather than lose it
  } catch {
    return true;
  }
}

/** An empty sticky memo store (`{ version, notes: [] }`) holds nothing to keep. */
function memoStoreIsEmpty(raw: string | null): boolean {
  try {
    const store = JSON.parse(raw ?? 'null') as { notes?: unknown } | null;
    return Array.isArray(store?.notes) && store.notes.length === 0;
  } catch {
    return false;
  }
}

/** Whether the calculator copy is a confirmed copy of the account's values. */
function calculatorIsConfirmed(raw: string | null): boolean {
  try {
    return (JSON.parse(raw ?? 'null') as { geuttunConfirmed?: unknown } | null)?.geuttunConfirmed === true;
  } catch {
    return false;
  }
}

/** Whether a todo journal record holds unsent changes or conflicts (unreadable: yes). */
function todoRecordIsLocal(value: unknown): boolean {
  const record = value as { pending?: unknown; conflicts?: unknown } | null;
  if (!record || !Array.isArray(record.pending) || !Array.isArray(record.conflicts)) return true;
  return record.pending.length > 0 || record.conflicts.length > 0;
}

export type HoldResult = { removed: number; held: number; failed: string[] };

/** Moves one record to its held key when [keep] says so, else deletes it; one transaction. */
/**
 * Moves one record to its held key when [keep] says so, else deletes it; one transaction (a retry after a failure
 * finds the original again, never a half move). A copy already held under that reset and key (an earlier record of
 * the same reset, held by a pass whose generation write failed) is never replaced: the new one gets the next free
 * `~n` key, so different held copies all stay.
 */
function holdRecord({ database, store, key }: IdbRecord, resetAt: number, keep: (value: unknown) => boolean): Promise<'held' | 'removed' | 'none'> {
  return withStore<'held' | 'removed' | 'none'>(database, store, 'readwrite', (objects, done) => {
    const read = objects.get(key);
    read.onsuccess = () => {
      if (read.result === undefined) return done('none');
      if (!keep(read.result)) {
        objects.delete(key);
        return done('removed');
      }
      const names = objects.getAllKeys();
      names.onsuccess = () => {
        const taken = new Set(names.result.map(String));
        let target = heldRecordKey(resetAt, key);
        for (let copy = 2; taken.has(target); copy += 1) target = `${heldRecordKey(resetAt, key)}~${copy}`;
        objects.put(read.result, target);
        objects.delete(key);
        done('held');
      };
    };
  }, 'none');
}

/**
 * Sorts [uid]'s copies after the reset [resetAt] (see above). A held key is written before its original is removed,
 * so a failure never loses it; failures are reported and the caller does not record the generation (it runs again).
 */
export async function holdForReset(uid: string, resetAt: number): Promise<HoldResult> {
  const cache = cacheKeys(uid);
  const hold = holdKeys(uid);
  const result: HoldResult = { removed: 0, held: 0, failed: [] };
  try {
    for (const key of storageKeys(localStorage)) {
      if (cache.exact.includes(key) || cache.prefixes.some(prefix => key.startsWith(prefix))) {
        localStorage.removeItem(key);
        result.removed += 1;
        continue;
      }
      const memoRow = key.startsWith(hold.memoRows);
      const calculator = key === hold.calculator;
      if (!memoRow && !calculator && !hold.exact.includes(key) && !hold.prefixes.some(prefix => key.startsWith(prefix))) continue;
      const value = localStorage.getItem(key);
      if ((memoRow && !memoRowIsLocal(value)) || (key === hold.exact[0] && memoStoreIsEmpty(value)) ||
        (calculator && calculatorIsConfirmed(value))) {
        localStorage.removeItem(key);
        result.removed += 1;
        continue;
      }
      result.held += holdStorageKeys(uid, resetAt, [key]);
    }
  } catch {
    result.failed.push('localStorage');
  }
  if (typeof indexedDB !== 'undefined') {
    const [todos, market] = geuttunLocalKeys(uid).records;
    for (const [record, keep] of [[todos, todoRecordIsLocal], [market, () => true]] as const) {
      try {
        const outcome = await holdRecord(record, resetAt, keep);
        if (outcome === 'held') result.held += 1;
        if (outcome === 'removed') result.removed += 1;
      } catch {
        result.failed.push(`${record.database}/${record.store}`);
      }
    }
  }
  return result;
}

/**
 * Holds [keys] (localStorage keys of [uid]) under [resetAt]: copied to their held keys, checked, then removed. A retry
 * after a crash between the copy and the removal finds the same value already held and only removes the original (no
 * duplicate); a different value already held under that key is kept and the new one gets a numbered key (no loss).
 */
export function holdStorageKeys(uid: string, resetAt: number, keys: string[]): number {
  let held = 0;
  for (const key of keys) {
    const value = localStorage.getItem(key);
    if (value === null) continue;
    let target = heldKey(uid, resetAt, key);
    for (let copy = 2; localStorage.getItem(target) !== null && localStorage.getItem(target) !== value; copy += 1) {
      target = `${heldKey(uid, resetAt, key)}~${copy}`;
    }
    localStorage.setItem(target, value);
    if (localStorage.getItem(target) !== value) throw new Error('could not hold ' + key);
    localStorage.removeItem(key);
    held += 1;
  }
  return held;
}

/**
 * Whether this browser still keeps anything of [uid]: a listed 그뚠 key, a held copy or any key naming the uid (what a
 * whole-account cleanup removes), apart from the applied reset generation, or a 그뚠 IndexedDB record (held ones too).
 * null when a store could not be read: the caller then keeps its question.
 */
export async function hasLocalAccountData(uid: string): Promise<boolean | null> {
  const { exact, prefixes, records } = geuttunLocalKeys(uid);
  let unknown = false;
  for (const storage of [() => localStorage, () => sessionStorage]) {
    try {
      if (storageKeys(storage()).some(key => !key.startsWith('geuttun-reset-seen:') &&
        (exact.includes(key) || prefixes.some(prefix => key.startsWith(prefix)) || keyOwnedBy(key, uid)))) return true;
    } catch {
      unknown = true;
    }
  }
  if (typeof indexedDB !== 'undefined') {
    for (const record of records) {
      const count = await countRecord(record);
      if (count === null) unknown = true;
      else if (count > 0) return true;
    }
  }
  return unknown ? null : false;
}

/** How many copies a reset held for [uid] (localStorage keys and IndexedDB records); null when not readable. */
export async function heldCount(uid: string): Promise<number | null> {
  let count: number;
  try {
    count = storageKeys(localStorage).filter(key => key.startsWith(heldPrefix(uid))).length;
  } catch {
    return null;
  }
  if (typeof indexedDB !== 'undefined') {
    for (const record of geuttunLocalKeys(uid).records) {
      const held = await countRecord(record, true);
      if (held === null) return null;
      count += held;
    }
  }
  return count;
}

/**
 * The 그뚠 question's [지우기]: removes only what resets up to [upTo] (the reset the question showed) held for [uid]
 * (held localStorage keys and held IndexedDB records). Copies held by a later reset, copies made after the reset and
 * things kept in place stay: the later reset gets its own question.
 */
export async function clearHeld(uid: string, upTo: number): Promise<LocalCleanup> {
  const failed: string[] = [];
  let removedKeys = 0;
  try {
    for (const key of storageKeys(localStorage)) {
      const reset = heldKeyReset(uid, key);
      if (reset === null || reset > upTo) continue;
      localStorage.removeItem(key);
      removedKeys += 1;
    }
  } catch {
    failed.push('localStorage');
  }
  if (typeof indexedDB !== 'undefined') {
    for (const record of geuttunLocalKeys(uid).records) {
      try {
        removedKeys += await withStore(record.database, record.store, 'readwrite', (objects, done) => recordKeys(objects, record.key, names => {
          const held = names.filter(name => isHeldRecordOf(record.key)(name) && (heldRecordReset(name) ?? Infinity) <= upTo);
          for (const name of held) objects.delete(name);
          done(held.length);
        }), 0);
      } catch {
        failed.push(`${record.database}/${record.store}`);
      }
    }
  }
  return { removedKeys, failed };
}

/**
 * Writes a local copy only this device keeps (the sticky memo store and its recovery copy, the calculator's own copy).
 * In a page that is stale for [uid] (geuttunWriteGuard: its data predates a reset it now knows) the value goes to its
 * held key instead: never read by a screen or an uploader, kept for the 그뚠 question. Throws like setItem.
 */
export function setDeviceLocal(uid: string | null, key: string, value: string) {
  // The page's storage (the callers wrote window.localStorage before this helper existed).
  const storage = typeof window !== 'undefined' && window.localStorage ? window.localStorage : localStorage;
  const reset = uid ? newestKnownReset(uid) : null;
  // Its own held key per value ("stale:<hash>:"): it never overwrites the copy the reset itself held, two stale tabs
  // (or two states of one tab) never overwrite each other, and writing the same value again lands on the same key.
  if (uid && reset !== null && pageIsStale(uid)) storage.setItem(heldKey(uid, reset, `stale:${valueHash(value)}:${key}`), value);
  else storage.setItem(key, value);
}

/** A short content hash for held keys (two 32-bit FNV-1a rounds); not a security measure. */
export function valueHash(value: string): string {
  let a = 0x811c9dc5, b = 0x01000193 ^ value.length;
  for (let index = 0; index < value.length; index += 1) {
    const code = value.charCodeAt(index);
    a = Math.imul(a ^ code, 0x01000193) >>> 0;
    b = Math.imul(b ^ code, 0x5bd1e995) >>> 0;
  }
  return a.toString(16).padStart(8, '0') + b.toString(16).padStart(8, '0');
}

export type HeldInventory = Map<string, { count: number; newest: number }>;

/**
 * Every account with copies held after a reset in this browser: how many and the newest reset they were held under.
 * Read at start to restore a 그뚠 question that was not recorded (a failed write, a crash between the move and the
 * record). null when a store could not be read (nothing is concluded then).
 */
export async function heldInventory(): Promise<HeldInventory | null> {
  const inventory: HeldInventory = new Map();
  const add = (uid: string, reset: number) => {
    const entry = inventory.get(uid) ?? { count: 0, newest: 0 };
    inventory.set(uid, { count: entry.count + 1, newest: Math.max(entry.newest, reset) });
  };
  try {
    for (const key of storageKeys(localStorage)) {
      const match = /^geuttun-held:v1:([^:]+):(\d+):/.exec(key);
      if (match) add(decodeURIComponent(match[1]), Number(match[2]));
    }
  } catch {
    return null;
  }
  if (typeof indexedDB !== 'undefined') {
    for (const [database, store, prefix] of [['geuttun-desktop-todos', 'owners', 'account:'], ['geuttun-market', 'connections', 'user:']] as const) {
      const names = await withStore<IDBValidKey[]>(database, store, 'readonly', (objects, done) => {
        const keys = objects.getAllKeys();
        keys.onsuccess = () => done(keys.result);
      }, []).catch(() => null);
      if (names === null) return null;
      for (const name of names) {
        const reset = heldRecordReset(name);
        if (reset === null || typeof name !== 'string') continue;
        const original = name.slice(heldRecordPrefix.length).replace(/^\d+:/, '').replace(/~\d+$/, '');
        if (original.startsWith(prefix)) add(original.slice(prefix.length), reset);
      }
    }
  }
  return inventory;
}
