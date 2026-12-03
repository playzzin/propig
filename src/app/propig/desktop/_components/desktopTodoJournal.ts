'use client';

import { useEffect, useMemo, useState } from 'react';
import type { SnapshotMetadata } from 'firebase/firestore';
import { auth, ensureFirestorePersistence } from '@/firebase/config';
import {
  applyGeuttunReset, assertQueuedGeneration, holdForResetGuard, geuttunResetPath, GeuttunResetPending, predatesReset,
  queuedResetGeneration,
} from '../../_lib/geuttunResetGuard';
import { heldRecordKey } from '../../_lib/geuttunLocalData';
import {
  readTodoWidgetCache, setTodoWidgetCacheRevoked, todoWidgetCacheRevoked, todoListService,
  type DesktopTodoChange, type DesktopTodoResult, type TodoCategoryOption, type TodoTask,
} from '@/services/todoListService';

type Lists = { tasks: TodoTask[]; categories: TodoCategoryOption[] };
// resetGen: the 그뚠 reset generation this browser had applied when the change was queued (geuttunResetGuard).
type Entry = { sequence: number; change: DesktopTodoChange; resetGen?: number | null };
type Conflict = Entry & { dependentTasks?: TodoTask[] };
type Journal = Lists & {
  version: 1; clientId: string; sequence: number; revision: number; verifiedAt: number | null; revoked: boolean;
  pending: Entry[]; conflicts: Conflict[];
};
const databaseName = 'geuttun-desktop-todos';
const storeName = 'owners';
const eventName = 'geuttun-todo-journal-change';
const ownerKey = (uid: string | null) => uid === null ? 'guest' : 'account:' + uid;
let opening: Promise<IDBDatabase> | undefined;
let channel: BroadcastChannel | undefined;

function database() {
  if (opening) return opening;
  opening = new Promise<IDBDatabase>((resolve, reject) => {
    const request = indexedDB.open(databaseName, 1);
    request.onupgradeneeded = () => request.result.createObjectStore(storeName);
    request.onerror = () => reject(request.error);
    request.onsuccess = () => {
      const db = request.result;
      db.onversionchange = () => { db.close(); opening = undefined; };
      db.onclose = () => { opening = undefined; };
      resolve(db);
    };
  }).catch(error => { opening = undefined; throw error; });
  return opening;
}

function legacyStorage() {
  try { return window.localStorage; } catch { return null; }
}

function initial(uid: string | null): Journal {
  const storage = uid === null ? null : legacyStorage();
  const tasks = storage && uid && readTodoWidgetCache(storage, uid, 'tasks');
  const categories = storage && uid && readTodoWidgetCache(storage, uid, 'categories');
  return { version: 1, clientId: crypto.randomUUID(), sequence: 0, revision: 0,
    tasks: tasks ? tasks.items : [], categories: categories ? categories.items : [],
    verifiedAt: tasks ? tasks.verifiedAt : null, revoked: !!(storage && uid && todoWidgetCacheRevoked(storage, uid)),
    pending: [], conflicts: [] };
}

function changes() {
  if (typeof BroadcastChannel === 'undefined') return undefined;
  try { return channel ??= new BroadcastChannel(eventName); } catch { return undefined; }
}

function subscribe(uid: string | null, refresh: () => void) {
  const key = ownerKey(uid), bus = changes();
  const local = (event: Event) => { if ((event as CustomEvent).detail === key) refresh(); };
  const remote = (event: MessageEvent) => { if (event.data === key) refresh(); };
  const storage = (event: StorageEvent) => { if (event.key === eventName && event.newValue === key) refresh(); };
  window.addEventListener(eventName, local);
  window.addEventListener('storage', storage);
  window.addEventListener('focus', refresh);
  bus?.addEventListener('message', remote);
  return () => {
    window.removeEventListener(eventName, local);
    window.removeEventListener('storage', storage);
    window.removeEventListener('focus', refresh);
    bus?.removeEventListener('message', remote);
  };
}

// IndexedDB serializes read/modify/write transactions across WebViews sharing the owner profile.
// Broadcasts contain only an owner key. Peers always read the committed record.
async function access(uid: string | null, update?: (state: Journal) => boolean): Promise<Journal> {
  const db = await database(), key = ownerKey(uid);
  return new Promise((resolve, reject) => {
    const tx = db.transaction(storeName, 'readwrite', { durability: 'strict' });
    const store = tx.objectStore(storeName), read = store.get(key);
    let state: Journal, changed = false, failure: unknown;
    read.onsuccess = () => {
      try {
        state = read.result ?? initial(uid);
        if (state.version !== 1 || typeof state.clientId !== 'string' || !Number.isSafeInteger(state.sequence) ||
          !Number.isSafeInteger(state.revision) || !Array.isArray(state.tasks) || !Array.isArray(state.categories) ||
          !Array.isArray(state.pending) || !Array.isArray(state.conflicts)) throw new Error('할 일 저장 형식을 확인할 수 없습니다.');
        changed = !!update?.(state) || read.result === undefined;
        if (changed) { state.revision++; store.put(state, key); }
      } catch (error) { failure = error; tx.abort(); }
    };
    tx.onabort = () => reject(failure ?? tx.error ?? new Error('할 일을 이 PC에 저장하지 못했습니다.'));
    tx.oncomplete = () => {
      resolve(state);
      if (changed) {
        window.dispatchEvent(new CustomEvent(eventName, { detail: key }));
        try {
          const bus = changes();
          if (bus) bus.postMessage(key);
          else {
            const storage = legacyStorage();
            storage?.setItem(eventName, key);
            storage?.removeItem(eventName);
          }
        } catch { /* Peers also re-read on focus if browser messaging is unavailable. */ }
      }
    };
  });
}

/**
 * Moves the changes and conflicts pinned before [resetAt] out of [uid]'s journal into its held record (geuttunLocalData
 * heldRecordKey), in one transaction: never replayed, kept until the user answers the 그뚠 question.
 */
async function holdBeforeReset(uid: string, resetAt: number): Promise<number> {
  const db = await database(), key = ownerKey(uid), target = heldRecordKey(resetAt, key);
  const held = await new Promise<number>((resolve, reject) => {
    const tx = db.transaction(storeName, 'readwrite', { durability: 'strict' });
    const store = tx.objectStore(storeName);
    let moved = 0;
    const read = store.get(key);
    read.onsuccess = () => {
      const state = read.result as Journal | undefined;
      if (!state || !Array.isArray(state.pending) || !Array.isArray(state.conflicts)) return;
      const pending = state.pending.filter(entry => predatesReset(entry.resetGen, resetAt));
      const conflicts = state.conflicts.filter(entry => predatesReset(entry.resetGen, resetAt));
      moved = pending.length + conflicts.length;
      if (!moved) return;
      const previous = store.get(target);
      previous.onsuccess = () => {
        const kept = (previous.result as Journal | undefined) ?? { ...state, pending: [], conflicts: [] };
        store.put({ ...kept, pending: [...kept.pending, ...pending], conflicts: [...kept.conflicts, ...conflicts] }, target);
        state.pending = state.pending.filter(entry => !pending.includes(entry));
        state.conflicts = state.conflicts.filter(entry => !conflicts.includes(entry));
        state.revision++;
        store.put(state, key);
      };
    };
    tx.oncomplete = () => resolve(moved);
    tx.onabort = () => reject(tx.error ?? new Error('할 일을 이 PC에 저장하지 못했습니다.'));
  });
  if (held) window.dispatchEvent(new CustomEvent(eventName, { detail: key }));
  return held;
}

function apply(lists: Lists, change: DesktopTodoChange) {
  if (change.type === 'category') {
    if (!lists.categories.some(item => item.id === change.category.id)) lists.categories.push(change.category);
    return;
  }
  const index = lists.tasks.findIndex(task => task.id === change.task.id);
  if (change.type === 'task') {
    if (index < 0) lists.tasks.unshift(change.task);
    return;
  }
  const original = lists.tasks[index] ?? change.task;
  const dates = new Set(original.completedDates);
  if (change.completed) dates.add(change.dateKey); else dates.delete(change.dateKey);
  const task = { ...original, completedDates: [...dates].sort() };
  if (index < 0) lists.tasks.unshift(task); else lists.tasks[index] = task;
}

function append(state: Journal, uid: string | null, change: DesktopTodoChange) {
  if (state.revoked) throw new Error('계정 접근 권한을 확인해 주세요.');
  if (uid === null) apply(state, change);
  else state.pending.push({ sequence: ++state.sequence, change, resetGen: queuedResetGeneration(uid) });
}

export function storeDesktopTodo(uid: string | null, change: DesktopTodoChange) {
  return access(uid, state => { append(state, uid, change); return true; });
}

function view(state: Journal): Lists {
  const lists = { tasks: [...state.tasks], categories: [...state.categories] };
  for (const { change } of state.pending) apply(lists, change);
  return lists;
}

export function restoreTodoConflict(uid: string, sequence: number, keepCopy: boolean) {
  return access(uid, state => {
    const index = state.conflicts.findIndex(entry => entry.sequence === sequence);
    if (index < 0 || state.revoked) return false;
    const { change, dependentTasks = [] } = state.conflicts[index];
    let categoryId = change.type === 'category' ? change.category.id : '';
    if (keepCopy) {
      const stamp = new Date().toISOString(), id = crypto.randomUUID();
      if (change.type === 'category') {
        append(state, uid, { type: 'category', category: { ...change.category, id, createdAt: stamp, updatedAt: stamp } });
        categoryId = id;
      } else {
        const dates = new Set(change.task.completedDates);
        if (change.type === 'completion') {
          if (change.completed) dates.add(change.dateKey); else dates.delete(change.dateKey);
        }
        const task = { ...change.task, id, createdAt: stamp, updatedAt: stamp, completedDates: [...dates].sort() };
        append(state, uid, { type: 'task', task });
      }
    }
    for (const task of dependentTasks) append(state, uid, { type: 'task', task: { ...task, categoryId } });
    state.conflicts.splice(index, 1);
    return true;
  });
}

function acknowledge(state: Journal, sent: Entry, result: DesktopTodoResult) {
  if (state.revoked || state.pending[0]?.sequence !== sent.sequence) return false;
  state.pending.shift();
  // Reconnection already loaded the current server replica. A recovered receipt
  // may predate another device's deletion or change to the same occurrence.
  if (result === 'already-applied') return true;
  if (result === 'applied') {
    apply(state, sent.change);
    return true;
  }
  // Keep later offline toggles attached to the local item. They must never
  // update a different remote item that happens to occupy the same ID.
  const backup: Lists = { tasks: [], categories: [] };
  const change = sent.change;
  if (change.type !== 'category') apply(backup, change);
  state.pending = state.pending.filter(({ change: next }) => {
    const dependentTask = next.type === 'task' && change.type === 'category' && next.task.categoryId === change.category.id;
    const dependentToggle = next.type === 'completion' && backup.tasks.some(task => task.id === next.task.id);
    if (!dependentTask && !dependentToggle) return true;
    apply(backup, next);
    return false;
  });
  state.conflicts.push(change.type === 'category'
    ? { ...sent, dependentTasks: backup.tasks }
    : { sequence: sent.sequence, change: { type: 'task', task: backup.tasks[0] } });
  return true;
}

type Connection = 'waiting' | 'ready' | 'sending' | 'error' | 'denied' | 'disk-error';

function mergeRemote<T extends { id: string }>(current: T[], previous: T[] | undefined, next: T[]) {
  if (!previous) return next;
  // A second listener event may arrive before the echo of our successful write.
  // Apply only the changes this server stream has actually observed.
  const before = new Map(previous.map(item => [item.id, item])), after = new Set(next.map(item => item.id));
  const result = new Map(current.map(item => [item.id, item]));
  for (const id of before.keys()) if (!after.has(id)) result.delete(id);
  for (const item of next) if (JSON.stringify(before.get(item.id)) !== JSON.stringify(item)) result.set(item.id, item);
  return [...result.values()];
}

function startSync(uid: string, signal: AbortSignal, report: (connection: Connection) => void, retry: () => void) {
  const current = () => !signal.aborted && auth.currentUser?.uid === uid;
  let tasks: TodoTask[] | undefined, categories: TodoCategoryOption[] | undefined;
  let publishedTasks: TodoTask[] | undefined, publishedCategories: TodoCategoryOption[] | undefined;
  let stopped = false, draining = false, requested = false;
  let releaseLeader: (() => void) | undefined;
  const cleanup: (() => void)[] = [];
  let timer: number | undefined;
  const active = () => !stopped && current();
  function stop() {
    stopped = true;
    for (const close of cleanup.splice(0)) close();
    releaseLeader?.();
  }
  function diskFailure() {
    if (!active()) return;
    stop();
    report('disk-error');
  }
  function failed(error: unknown) {
    if (!active()) return;
    stop();
    const code = error instanceof Error && 'code' in error ? error.code : null;
    if (code === 'permission-denied' || code === 'unauthenticated') {
      report('denied');
      const storage = legacyStorage();
      if (storage) setTodoWidgetCacheRevoked(storage, uid, true);
      void access(uid, state => {
        state.revoked = true; state.tasks = []; state.categories = []; state.verifiedAt = null; return true;
      }).catch(() => { /* Keep the live view closed even if persistent storage is unavailable. */ });
    } else {
      report('error');
      timer = window.setTimeout(() => { if (current()) retry(); }, 15_000);
    }
  }
  async function drain() {
    requested = true;
    if (draining || !active() || !tasks || !categories) return;
    draining = true;
    try {
      while (requested && active()) {
        requested = false;
        const queued = await access(uid).catch(error => { diskFailure(); throw error; });
        if (!active() || queued.revoked) break;
        if (!queued.pending.length) continue;
        // Changes queued before a 그뚠 reset (그뚠 데이터만 지우기) are never replayed (geuttunResetGuard). After the
        // check the journal is read again: what was read before it may already be discarded.
        if (await applyGeuttunReset(uid, () => queued.pending.length > 0)) break;
        const state = await access(uid).catch(error => { diskFailure(); throw error; });
        const next = state.pending[0];
        if (!active() || state.revoked) break;
        if (!next) continue;
        report('sending');
        let result: Awaited<ReturnType<typeof todoListService.replayDesktopChange>>;
        try {
          result = await todoListService.replayDesktopChange(uid, state.clientId, next.sequence, next.change, active,
            { path: geuttunResetPath(uid), assert: resetAt => assertQueuedGeneration(uid, resetAt, next.resetGen) });
        } catch (error) {
          if (!(error instanceof GeuttunResetPending)) throw error;
          // Applied already in another window: only changes pinned before the reset leave the queue (held, never
          // sent); later ones stay queued.
          await holdForResetGuard(uid, error.resetAt, resetAt => holdBeforeReset(uid, resetAt));
          break;
        }
        if (!active()) break;
        await access(uid, record => active() && acknowledge(record, next, result))
          .catch(error => { diskFailure(); throw error; });
        requested = true;
      }
      if (active()) report('ready');
    } catch (error) { failed(error); }
    finally { draining = false; }
  }
  function received() {
    if (!active() || !tasks || !categories) return;
    const nextTasks = tasks, nextCategories = categories, beforeTasks = publishedTasks, beforeCategories = publishedCategories;
    publishedTasks = tasks; publishedCategories = categories;
    void access(uid, state => {
      if (!active()) return false;
      if (nextTasks !== beforeTasks) state.tasks = mergeRemote(state.tasks, beforeTasks, nextTasks);
      if (nextCategories !== beforeCategories) state.categories = mergeRemote(state.categories, beforeCategories, nextCategories);
      state.verifiedAt = Date.now(); state.revoked = false;
      return true;
    }).then(() => {
      if (!active()) return;
      const storage = legacyStorage();
      if (storage && todoWidgetCacheRevoked(storage, uid)) setTodoWidgetCacheRevoked(storage, uid, false);
      void drain();
    }).catch(diskFailure);
  }
  const confirmed = (metadata: SnapshotMetadata) => !metadata.fromCache && !metadata.hasPendingWrites;
  async function subscribeRemote() {
    if (!active()) return;
    await ensureFirestorePersistence();
    if (!active()) return;
    cleanup.push(subscribe(uid, () => { void drain(); }));
    cleanup.push(todoListService.subscribeTasks(uid, (items, metadata) => {
      if (!active() || !confirmed(metadata)) return;
      // The desktop list does not use or retain private task notes.
      tasks = items.map(task => ({ ...task, note: '' })); received();
    }, failed, { includeMetadataChanges: true }));
    if (!active()) return;
    cleanup.push(todoListService.subscribeCategories(uid, (items, metadata) => {
      if (!active() || !confirmed(metadata)) return;
      categories = items; received();
    }, failed, { includeMetadataChanges: true }));
    if (active()) await new Promise<void>(resolve => { releaseLeader = resolve; });
  }
  const run = navigator.locks
    ? navigator.locks.request(databaseName + ':' + ownerKey(uid), { signal }, subscribeRemote) : subscribeRemote();
  void run.catch(failed);
  signal.addEventListener('abort', () => { stop(); window.clearTimeout(timer); }, { once: true });
}

export function useDesktopTodoJournal(uid: string | null, enabled: boolean, authenticated: boolean, online: boolean) {
  const [state, setState] = useState<Journal | null>(null);
  const [diskError, setDiskError] = useState(false);
  const [connection, setConnection] = useState<Connection>(() => {
    const storage = enabled && uid ? legacyStorage() : null;
    return storage && uid && todoWidgetCacheRevoked(storage, uid) ? 'denied' : 'waiting';
  });
  const [attempt, setAttempt] = useState(0);
  const retry = () => {
    setConnection(previous => previous === 'disk-error' ? 'waiting' : previous);
    setAttempt(number => number + 1);
  };
  useEffect(() => {
    if (!enabled) return;
    let active = true;
    const read = () => {
      void access(uid).then(next => {
        if (!active) return;
        setState(previous => previous && previous.revision > next.revision ? previous : next);
        setDiskError(false);
        const storage = uid && legacyStorage();
        if (storage && uid && !next.revoked && next.verifiedAt && !todoWidgetCacheRevoked(storage, uid)) {
          setConnection(previous => previous === 'denied' ? 'ready' : previous);
        }
      }).catch(() => { if (active) setDiskError(true); });
    };
    const unsubscribe = subscribe(uid, read);
    read();
    return () => { active = false; unsubscribe(); };
  }, [uid, enabled, attempt]);
  useEffect(() => {
    if (!enabled || uid === null || !authenticated || !online) return;
    const controller = new AbortController();
    startSync(uid, controller.signal, setConnection, () => setAttempt(number => number + 1));
    return () => controller.abort();
  }, [uid, enabled, authenticated, online, attempt]);
  const revoked = state?.revoked || connection === 'denied';
  const lists = useMemo(() => state && !revoked ? view(state) : null, [state, revoked]);
  return { state, lists, revoked, diskError: diskError || connection === 'disk-error', connection, retry };
}
