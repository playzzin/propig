// What this browser keeps for one account's 그뚠 data, listed key by key (no prefix guessing: other products'
// drafts such as the emoticon studio, storyboard presets and career applications must stay).
// Used by the account deletion screen (after the user agrees) and by the 그뚠 reset guard (./geuttunResetGuard).
// Each entry names the code that writes it.

type IdbRecord = { database: string; store: string; key: string };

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

/** Deletes one record if its database exists; never creates a database. */
function deleteRecord({ database, store, key }: IdbRecord): Promise<void> {
  return new Promise((resolve, reject) => {
    let created = false;
    const request = indexedDB.open(database);
    request.onupgradeneeded = () => {
      // The database did not exist: stop without creating it.
      created = true;
      request.transaction?.abort();
    };
    request.onerror = () => (created ? resolve() : reject(request.error ?? new Error('open failed')));
    request.onblocked = () => reject(new Error('blocked'));
    request.onsuccess = () => {
      const db = request.result;
      if (!db.objectStoreNames.contains(store)) {
        db.close();
        resolve();
        return;
      }
      const transaction = db.transaction(store, 'readwrite');
      transaction.objectStore(store).delete(key);
      transaction.oncomplete = () => { db.close(); resolve(); };
      transaction.onerror = () => { db.close(); reject(transaction.error ?? new Error('delete failed')); };
      transaction.onabort = () => { db.close(); reject(transaction.error ?? new Error('delete aborted')); };
    };
  });
}

/**
 * Removes [uid]'s data from this browser. 그뚠 only: the keys and records of [geuttunLocalKeys]. Whole account:
 * those, plus every other key that names the uid (per-account keys of other products). Other accounts', guests'
 * and device settings stay. Reports what could not be removed instead of claiming success.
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
        await deleteRecord(record);
      } catch {
        failed.push(`${record.database}/${record.store}`);
      }
    }
  }
  return { removedKeys, failed };
}

/**
 * Whether this browser still keeps anything of [uid] in localStorage or sessionStorage: a listed 그뚠 key or any key
 * naming the uid (what a whole-account cleanup removes), apart from the applied reset generation. IndexedDB records
 * are not looked at.
 */
export function hasLocalAccountData(uid: string): boolean {
  const { exact, prefixes } = geuttunLocalKeys(uid);
  for (const storage of [() => localStorage, () => sessionStorage]) {
    try {
      if (storageKeys(storage()).some(key => !key.startsWith('geuttun-reset-seen:') && (exact.includes(key) || prefixes.some(prefix => key.startsWith(prefix)) || keyOwnedBy(key, uid)))) return true;
    } catch {
      // storage closed: nothing readable
    }
  }
  return false;
}
