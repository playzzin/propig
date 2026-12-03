import {
  addDoc,
  arrayRemove,
  arrayUnion,
  collection,
  deleteDoc,
  doc,
  getDocs,
  onSnapshot,
  orderBy,
  query,
  runTransaction,
  serverTimestamp,
  Timestamp,
  updateDoc,
  writeBatch,
  type DocumentData,
  type FirestoreDataConverter,
  type PartialWithFieldValue,
  type Query,
  type QueryDocumentSnapshot,
  type SetOptions,
  type SnapshotMetadata,
  type SnapshotOptions,
  type Unsubscribe,
  type WithFieldValue,
  type WriteBatch,
} from 'firebase/firestore';
import { z } from 'zod';
import { db } from '@/firebase/config';

export type TodoRecurrenceMode = 'unscheduled' | 'once' | 'daily' | 'weekly' | 'monthly' | 'dates';

export const TODO_ANYTIME_COMPLETION_KEY = '__anytime__';

export interface TodoRecurrence {
  mode: TodoRecurrenceMode;
  weekdays: number[];
  monthDays: number[];
  dates: string[];
}

export interface TodoCategoryOption {
  id: string;
  label: string;
  color: string;
  createdAt: string;
  updatedAt: string;
}

export interface TodoTask {
  id: string;
  title: string;
  note: string;
  categoryId: string;
  startDate: string;
  time: string;
  recurrence: TodoRecurrence;
  completedDates: string[];
  createdAt: string;
  updatedAt: string;
}

export interface TodoOccurrence {
  task: TodoTask;
  dateKey: string;
  completed: boolean;
}

export function shouldTodoTaskOccurOn(task: TodoTask, dateKey: string): boolean {
  const recurrence = task.recurrence;
  if (recurrence.mode === 'unscheduled') return false;
  if (recurrence.mode === 'dates') return recurrence.dates.includes(dateKey);
  if (dateKey < task.startDate) return false;
  if (recurrence.mode === 'once') return dateKey === task.startDate;
  if (recurrence.mode === 'daily') return true;

  const [year, month, day] = dateKey.split('-').map(Number);
  const date = new Date(year, month - 1, day);
  if (recurrence.mode === 'weekly') return recurrence.weekdays.includes(date.getDay());
  return recurrence.monthDays.includes(date.getDate());
}

export function getTodoOccurrencesForDate(tasks: readonly TodoTask[], dateKey: string): TodoOccurrence[] {
  return tasks
    .filter((task) => shouldTodoTaskOccurOn(task, dateKey))
    .map((task) => ({
      task,
      dateKey,
      completed: task.completedDates.includes(dateKey),
    }))
    .sort((a, b) => {
      if (a.completed !== b.completed) return a.completed ? 1 : -1;
      const timeCompare = (a.task.time || '00:00').localeCompare(b.task.time || '00:00');
      if (timeCompare !== 0) return timeCompare;
      return new Date(b.task.createdAt).getTime() - new Date(a.task.createdAt).getTime();
    });
}

// A monthly task on the 31st can go almost two months between occurrences.
const RECURRING_LOOKBACK_DAYS = 62;

export function getOverdueTodoOccurrences(tasks: readonly TodoTask[], today: string): TodoOccurrence[] {
  const day = new Date(`${today}T00:00:00Z`);
  if (!Number.isFinite(day.getTime())) return [];
  const recentDates = Array.from({ length: RECURRING_LOOKBACK_DAYS }, () => {
    day.setUTCDate(day.getUTCDate() - 1);
    return day.toISOString().slice(0, 10);
  });

  return tasks.flatMap((task) => {
    const { mode, dates } = task.recurrence;
    if (mode === 'unscheduled') return [];
    const completed = new Set(task.completedDates);
    const unfinished = (date: string) => date < today && !completed.has(date);
    const dateKey = mode === 'once' ? (unfinished(task.startDate) ? task.startDate : undefined)
      : mode === 'dates' ? dates.findLast(unfinished)
        : recentDates.find(date => unfinished(date) && shouldTodoTaskOccurOn(task, date));
    return dateKey ? [{ task, dateKey, completed: false }] : [];
  }).sort((a, b) => b.dateKey.localeCompare(a.dateKey) || a.task.time.localeCompare(b.task.time));
}

export interface TodoTaskDraft {
  title: string;
  note: string;
  categoryId: string;
  startDate: string;
  time: string;
  recurrenceMode: TodoRecurrenceMode;
  weekdays: number[];
  monthDays: number[];
  dates: string[];
}

export type DesktopTodoChange =
  | { type: 'task'; task: TodoTask }
  | { type: 'category'; category: TodoCategoryOption }
  | { type: 'completion'; task: TodoTask; dateKey: string; completed: boolean };

export type DesktopTodoResult = 'applied' | 'already-applied' | 'conflict';

export function makeDesktopTodoTask(id: string, draft: TodoTaskDraft, createdAt: string): TodoTask {
  return { id, ...sanitizeDraft(draft), completedDates: [], createdAt, updatedAt: createdAt };
}

interface TodoTaskDocument {
  title: string;
  note: string;
  categoryId: string;
  startDate: string;
  time: string;
  recurrence: TodoRecurrence;
  completedDates: string[];
  createdAt: unknown;
  updatedAt: unknown;
}

interface TodoCategoryDocument {
  label: string;
  color: string;
  createdAt: unknown;
  updatedAt: unknown;
}

export const DEFAULT_TODO_CATEGORIES: Pick<TodoCategoryOption, 'label' | 'color'>[] = [
  { label: '업무', color: '#4ade80' },
  { label: '개인', color: '#f59e0b' },
  { label: '건강', color: '#22d3ee' },
  { label: '학습', color: '#a78bfa' },
  { label: '생활', color: '#fb7185' },
  { label: '프로젝트', color: '#facc15' },
];

const TodoRecurrenceModeSchema = z.enum(['unscheduled', 'once', 'daily', 'weekly', 'monthly', 'dates']);

const TodoRecurrenceSchema = z.object({
  mode: TodoRecurrenceModeSchema.optional(),
  weekdays: z.array(z.number()).optional(),
  monthDays: z.array(z.number()).optional(),
  dates: z.array(z.string()).optional(),
});

const TodoTaskSchema = z.object({
  title: z.string(),
  note: z.string().optional(),
  categoryId: z.string().optional(),
  startDate: z.string(),
  time: z.string().optional(),
  recurrence: TodoRecurrenceSchema.optional(),
  completedDates: z.array(z.string()).optional(),
  createdAt: z.unknown().optional(),
  updatedAt: z.unknown().optional(),
});

const TodoCategorySchema = z.object({
  label: z.string(),
  color: z.string().optional(),
  createdAt: z.unknown().optional(),
  updatedAt: z.unknown().optional(),
});

function todoTaskToFirestore(modelObject: WithFieldValue<TodoTaskDocument>): WithFieldValue<DocumentData>;
function todoTaskToFirestore(
  modelObject: PartialWithFieldValue<TodoTaskDocument>,
  options: SetOptions,
): PartialWithFieldValue<DocumentData>;
function todoTaskToFirestore(
  modelObject: WithFieldValue<TodoTaskDocument> | PartialWithFieldValue<TodoTaskDocument>,
): DocumentData {
  return modelObject as DocumentData;
}

function todoCategoryToFirestore(modelObject: WithFieldValue<TodoCategoryDocument>): WithFieldValue<DocumentData>;
function todoCategoryToFirestore(
  modelObject: PartialWithFieldValue<TodoCategoryDocument>,
  options: SetOptions,
): PartialWithFieldValue<DocumentData>;
function todoCategoryToFirestore(
  modelObject: WithFieldValue<TodoCategoryDocument> | PartialWithFieldValue<TodoCategoryDocument>,
): DocumentData {
  return modelObject as DocumentData;
}

const todoTaskConverter: FirestoreDataConverter<TodoTaskDocument> = {
  toFirestore: todoTaskToFirestore,
  fromFirestore(snapshot, options?: SnapshotOptions): TodoTaskDocument {
    return snapshot.data(options) as TodoTaskDocument;
  },
};

const todoCategoryConverter: FirestoreDataConverter<TodoCategoryDocument> = {
  toFirestore: todoCategoryToFirestore,
  fromFirestore(snapshot, options?: SnapshotOptions): TodoCategoryDocument {
    return snapshot.data(options) as TodoCategoryDocument;
  },
};

function timestampToIso(value: unknown): string {
  if (value && typeof value === 'object' && 'toDate' in value && typeof value.toDate === 'function') {
    return value.toDate().toISOString();
  }

  if (typeof value === 'string') {
    const parsed = new Date(value);
    return Number.isNaN(parsed.getTime()) ? new Date().toISOString() : parsed.toISOString();
  }

  return new Date().toISOString();
}

function uniqueSortedDates(dates: string[]): string[] {
  return [...new Set(dates.filter((date) => /^\d{4}-\d{2}-\d{2}$/.test(date)))].sort();
}

function uniqueSortedCompletionKeys(keys: string[]): string[] {
  return [...new Set(keys.filter((key) => key === TODO_ANYTIME_COMPLETION_KEY || /^\d{4}-\d{2}-\d{2}$/.test(key)))].sort();
}

function sanitizeNumberList(values: number[] | undefined, min: number, max: number): number[] {
  return [...new Set((values ?? []).filter((value) => Number.isInteger(value) && value >= min && value <= max))].sort(
    (a, b) => a - b,
  );
}

function normalizeRecurrence(value: z.infer<typeof TodoRecurrenceSchema> | undefined): TodoRecurrence {
  return {
    mode: value?.mode ?? 'once',
    weekdays: sanitizeNumberList(value?.weekdays, 0, 6),
    monthDays: sanitizeNumberList(value?.monthDays, 1, 31),
    dates: uniqueSortedDates(value?.dates ?? []),
  };
}

function normalizeTask(id: string, data: unknown): TodoTask | null {
  const parsed = TodoTaskSchema.safeParse(data);
  if (!parsed.success) return null;

  const title = parsed.data.title.trim();
  if (!title) return null;

  return {
    id,
    title,
    note: parsed.data.note?.trim() ?? '',
    categoryId: parsed.data.categoryId?.trim() ?? '',
    startDate: parsed.data.startDate,
    time: parsed.data.time?.trim() ?? '',
    recurrence: normalizeRecurrence(parsed.data.recurrence),
    completedDates: uniqueSortedCompletionKeys(parsed.data.completedDates ?? []),
    createdAt: timestampToIso(parsed.data.createdAt),
    updatedAt: timestampToIso(parsed.data.updatedAt),
  };
}

function normalizeCategory(id: string, data: unknown): TodoCategoryOption | null {
  const parsed = TodoCategorySchema.safeParse(data);
  if (!parsed.success) return null;

  const label = parsed.data.label.trim();
  if (!label) return null;

  return {
    id,
    label,
    color: parsed.data.color && /^#[0-9a-fA-F]{6}$/.test(parsed.data.color) ? parsed.data.color : '#4ade80',
    createdAt: timestampToIso(parsed.data.createdAt),
    updatedAt: timestampToIso(parsed.data.updatedAt),
  };
}

type TodoWidgetLists = { tasks: TodoTask; categories: TodoCategoryOption };
const todoWidgetNormalizers: { [K in keyof TodoWidgetLists]: (id: string, item: unknown) => TodoWidgetLists[K] | null } = {
  tasks: normalizeTask,
  categories: normalizeCategory,
};
export type VerifiedTodoList<Item> = { items: Item[]; verifiedAt: number };
const CachedTodoList = z.object({
  verifiedAt: z.number().int().positive().max(8.64e15),
  items: z.array(z.object({ id: z.string().min(1) }).passthrough()),
});

function widgetCacheKey(uid: string, list: keyof TodoWidgetLists | 'access') {
  return `geuttun-todo:v1:${encodeURIComponent(uid)}:${list}`;
}

export function todoWidgetCacheRevoked(storage: Storage, uid: string): boolean {
  try { return storage.getItem(widgetCacheKey(uid, 'access')) === 'denied'; }
  catch { return false; }
}

export function setTodoWidgetCacheRevoked(storage: Storage, uid: string, revoked: boolean) {
  try {
    if (revoked) {
      storage.removeItem(widgetCacheKey(uid, 'tasks'));
      storage.removeItem(widgetCacheKey(uid, 'categories'));
      storage.setItem(widgetCacheKey(uid, 'access'), 'denied');
    } else {
      storage.removeItem(widgetCacheKey(uid, 'access'));
    }
  } catch { /* The live session still enforces access when storage is unavailable. */ }
}

export function readTodoWidgetCache<K extends keyof TodoWidgetLists>(
  storage: Storage, uid: string, list: K,
): VerifiedTodoList<TodoWidgetLists[K]> | null {
  try {
    if (todoWidgetCacheRevoked(storage, uid)) return null;
    const value = storage.getItem(widgetCacheKey(uid, list));
    if (value === null) return null;
    const cached = CachedTodoList.safeParse(JSON.parse(value));
    if (!cached.success) return null;
    const normalize = todoWidgetNormalizers[list];
    const items = cached.data.items.flatMap(item => {
      const normalized = normalize(item.id, item);
      return normalized ? [normalized] : [];
    });
    if (items.length !== cached.data.items.length) return null;
    return { items, verifiedAt: cached.data.verifiedAt };
  } catch {
    return null;
  }
}

export function writeTodoWidgetCache<K extends keyof TodoWidgetLists>(
  storage: Storage, uid: string, list: K, value: VerifiedTodoList<TodoWidgetLists[K]>,
) {
  try {
    // The quick widget uses scheduling and completion fields only.
    const items = value.items.map(item => {
      if (!('note' in item)) return item;
      const { note: _note, ...summary } = item;
      return summary;
    });
    storage.setItem(widgetCacheKey(uid, list), JSON.stringify({ verifiedAt: value.verifiedAt, items }));
  } catch {
    // A blocked or full local cache does not prevent live use.
  }
}

function todoTaskCollection(uid: string) {
  return collection(db, 'users', uid, 'todoListTasks').withConverter(todoTaskConverter);
}

function todoTaskDoc(uid: string, taskId: string) {
  return doc(db, 'users', uid, 'todoListTasks', taskId).withConverter(todoTaskConverter);
}

function todoCategoryCollection(uid: string) {
  return collection(db, 'users', uid, 'todoListCategories').withConverter(todoCategoryConverter);
}

function todoCategoryDoc(uid: string, categoryId: string) {
  return doc(db, 'users', uid, 'todoListCategories', categoryId).withConverter(todoCategoryConverter);
}

const FIRESTORE_BATCH_LIMIT = 450;

async function commitBatchOperations<T>(items: T[], applyOperation: (batch: WriteBatch, item: T) => void): Promise<void> {
  for (let index = 0; index < items.length; index += FIRESTORE_BATCH_LIMIT) {
    const batch = writeBatch(db);
    items.slice(index, index + FIRESTORE_BATCH_LIMIT).forEach((item) => applyOperation(batch, item));
    await batch.commit();
  }
}

function buildRecurrence(draft: TodoTaskDraft): TodoRecurrence {
  if (draft.recurrenceMode === 'unscheduled') {
    return {
      mode: 'unscheduled',
      weekdays: [],
      monthDays: [],
      dates: [],
    };
  }

  const startDate = new Date(`${draft.startDate}T00:00:00`);
  const fallbackWeekday = Number.isNaN(startDate.getTime()) ? 0 : startDate.getDay();
  const fallbackMonthDay = Number.isNaN(startDate.getTime()) ? 1 : startDate.getDate();

  if (draft.recurrenceMode === 'weekly') {
    const weekdays = sanitizeNumberList(draft.weekdays, 0, 6);
    return {
      mode: 'weekly',
      weekdays: weekdays.length > 0 ? weekdays : [fallbackWeekday],
      monthDays: [],
      dates: [],
    };
  }

  if (draft.recurrenceMode === 'monthly') {
    const monthDays = sanitizeNumberList(draft.monthDays, 1, 31);
    return {
      mode: 'monthly',
      weekdays: [],
      monthDays: monthDays.length > 0 ? monthDays : [fallbackMonthDay],
      dates: [],
    };
  }

  if (draft.recurrenceMode === 'dates') {
    return {
      mode: 'dates',
      weekdays: [],
      monthDays: [],
      dates: uniqueSortedDates([...draft.dates, draft.startDate]),
    };
  }

  return {
    mode: draft.recurrenceMode,
    weekdays: [],
    monthDays: [],
    dates: [],
  };
}

function sanitizeDraft(draft: TodoTaskDraft): Omit<TodoTaskDocument, 'createdAt' | 'updatedAt' | 'completedDates'> {
  const title = draft.title.trim();
  const isUnscheduled = draft.recurrenceMode === 'unscheduled';
  const startDate = isUnscheduled ? '' : draft.startDate.trim();

  if (!title) {
    throw new Error('할일 제목을 입력해 주세요.');
  }

  if (!isUnscheduled && !/^\d{4}-\d{2}-\d{2}$/.test(startDate)) {
    throw new Error('날짜를 선택해 주세요.');
  }

  return {
    title,
    note: draft.note.trim(),
    categoryId: draft.categoryId.trim(),
    startDate,
    time: draft.time.trim(),
    recurrence: buildRecurrence({ ...draft, startDate }),
  };
}

interface TodoSubscriptionOptions {
  waitForServer?: boolean;
  includeMetadataChanges?: boolean;
}

function subscribeSortedItems<Document extends DocumentData, Item>(
  items: Query<Document>,
  normalize: (snapshot: QueryDocumentSnapshot<Document>) => Item | null,
  onData: (items: Item[], metadata: SnapshotMetadata) => void,
  onError: (error: Error) => void,
  { waitForServer = false, includeMetadataChanges = waitForServer }: TodoSubscriptionOptions,
): Unsubscribe {
  let ready = !waitForServer;
  return onSnapshot(
    items,
    { includeMetadataChanges },
    (snapshot) => {
      // An empty initial cache must not be interpreted as missing account data.
      if (waitForServer && !snapshot.metadata.fromCache) ready = true;
      if (!ready) return;
      onData(snapshot.docs.map(normalize).filter((item): item is Item => item !== null), snapshot.metadata);
    },
    (error) => onError(error instanceof Error ? error : new Error(String(error))),
  );
}

class TodoListService {
  subscribeTasks(
    uid: string,
    onData: (items: TodoTask[], metadata: SnapshotMetadata) => void,
    onError: (error: Error) => void,
    options: TodoSubscriptionOptions = {},
  ): Unsubscribe {
    return subscribeSortedItems(
      query(todoTaskCollection(uid), orderBy('createdAt', 'desc')),
      (snapshot) => normalizeTask(snapshot.id, snapshot.data()),
      onData,
      onError,
      options,
    );
  }

  subscribeCategories(
    uid: string,
    onData: (categories: TodoCategoryOption[], metadata: SnapshotMetadata) => void,
    onError: (error: Error) => void,
    options: TodoSubscriptionOptions = {},
  ): Unsubscribe {
    return subscribeSortedItems(
      query(todoCategoryCollection(uid), orderBy('createdAt', 'asc')),
      (snapshot) => normalizeCategory(snapshot.id, snapshot.data()),
      onData,
      onError,
      options,
    );
  }

  async ensureDefaultCategories(uid: string): Promise<void> {
    const snapshot = await getDocs(query(todoCategoryCollection(uid), orderBy('createdAt', 'asc')));
    if (!snapshot.empty) return;

    const batch = writeBatch(db);
    const categories = todoCategoryCollection(uid);

    DEFAULT_TODO_CATEGORIES.forEach((category) => {
      const ref = doc(categories);
      batch.set(ref, {
        label: category.label,
        color: category.color,
        createdAt: serverTimestamp(),
        updatedAt: serverTimestamp(),
      } as WithFieldValue<TodoCategoryDocument>);
    });

    await batch.commit();
  }

  async create(uid: string, draft: TodoTaskDraft): Promise<void> {
    const payload = sanitizeDraft(draft);

    await addDoc(todoTaskCollection(uid), {
      ...payload,
      completedDates: [],
      createdAt: serverTimestamp(),
      updatedAt: serverTimestamp(),
    } as WithFieldValue<TodoTaskDocument>);
  }

  // The cursor and the change commit together. Reopening after a lost reply cannot
  // recreate a deleted task or reapply a completion another device already changed.
  /**
   * [resetCheck]: the 그뚠 reset marker path and a check that throws when the marker read in this transaction is
   * newer than the reset this device applied (desktopTodoJournal passes geuttunResetGuard's).
   */
  async replayDesktopChange(uid: string, clientId: string, sequence: number, change: DesktopTodoChange,
    stillCurrent: () => boolean,
    resetCheck?: { path: readonly [string, ...string[]]; assert: (resetAt: unknown) => void }): Promise<DesktopTodoResult> {
    const cursor = doc(db, 'users', uid, 'todoWidgetSync', clientId);
    return runTransaction(db, async transaction => {
      if (!stillCurrent()) throw new Error('할 일 계정 연결이 변경되었습니다.');
      const last = (await transaction.get(cursor)).data();
      // Write-time 그뚠 reset check: a change queued before a reset this device has not applied is never replayed.
      if (resetCheck) resetCheck.assert((await transaction.get(doc(db, ...resetCheck.path))).data()?.resetAt);
      if (typeof last?.sequence === 'number' && last.sequence >= sequence) {
        return last.sequence === sequence && last.result === 'conflict' ? 'conflict' : 'already-applied';
      }

      let result: DesktopTodoResult = 'applied';
      if (change.type === 'category') {
        const { id, label, color, createdAt } = change.category;
        const target = todoCategoryDoc(uid, id);
        const saved = await transaction.get(target);
        if (saved.exists()) result = 'conflict';
        else transaction.set(target, { label, color, createdAt: Timestamp.fromDate(new Date(createdAt)), updatedAt: serverTimestamp() });
      } else {
        const { id, title, note, categoryId, time, startDate, recurrence, createdAt } = change.task;
        const target = todoTaskDoc(uid, id);
        const saved = await transaction.get(target);
        if (change.type === 'task') {
          if (saved.exists()) result = 'conflict';
          else transaction.set(target, { title, note, categoryId, time, startDate, recurrence, completedDates: uniqueSortedCompletionKeys(change.task.completedDates),
            createdAt: Timestamp.fromDate(new Date(createdAt)), updatedAt: serverTimestamp() });
        } else {
          const current = saved.exists() ? normalizeTask(id, saved.data()) : null;
          const valid = current && (change.dateKey === TODO_ANYTIME_COMPLETION_KEY
            ? current.recurrence.mode === 'unscheduled' : shouldTodoTaskOccurOn(current, change.dateKey));
          if (!valid) result = 'conflict';
          else if (current.completedDates.includes(change.dateKey) !== change.completed) {
            transaction.update(target, { completedDates: change.completed ? arrayUnion(change.dateKey) : arrayRemove(change.dateKey),
              updatedAt: serverTimestamp() });
          }
        }
      }
      if (!stillCurrent()) throw new Error('할 일 계정 연결이 변경되었습니다.');
      transaction.set(cursor, { sequence, result, updatedAt: serverTimestamp() });
      return result;
    });
  }

  async update(uid: string, taskId: string, draft: TodoTaskDraft): Promise<void> {
    const payload = sanitizeDraft(draft);

    await updateDoc(todoTaskDoc(uid, taskId), {
      ...payload,
      updatedAt: serverTimestamp(),
    } as Partial<TodoTaskDocument>);
  }

  async setOccurrenceCompleted(uid: string, taskId: string, dateKey: string, completed: boolean): Promise<void> {
    if (uniqueSortedCompletionKeys([dateKey]).length !== 1) {
      throw new Error('올바른 완료 날짜를 선택해 주세요.');
    }

    // Firestore applies the transform locally too, preserving optimistic snapshots.
    // Never replace other dates using a potentially stale tab's task snapshot.
    await updateDoc(todoTaskDoc(uid, taskId), {
      completedDates: completed ? arrayUnion(dateKey) : arrayRemove(dateKey),
      updatedAt: serverTimestamp(),
    });
  }

  /** @deprecated Full replacement; occurrence toggles must use setOccurrenceCompleted. */
  async setCompletedDates(uid: string, taskId: string, completedDates: string[]): Promise<void> {
    await updateDoc(todoTaskDoc(uid, taskId), {
      completedDates: uniqueSortedCompletionKeys(completedDates),
      updatedAt: serverTimestamp(),
    } as Partial<TodoTaskDocument>);
  }

  async resetCompletionRecords(uid: string): Promise<void> {
    const snapshot = await getDocs(todoTaskCollection(uid));
    await commitBatchOperations(snapshot.docs, (batch, item) => {
      batch.update(item.ref, {
        completedDates: [],
        updatedAt: serverTimestamp(),
      } as Partial<TodoTaskDocument>);
    });
  }

  async remove(uid: string, taskId: string): Promise<void> {
    await deleteDoc(todoTaskDoc(uid, taskId));
  }

  async removeAllTasks(uid: string): Promise<void> {
    const snapshot = await getDocs(todoTaskCollection(uid));
    await commitBatchOperations(snapshot.docs, (batch, item) => {
      batch.delete(item.ref);
    });
  }

  async createCategory(uid: string, label: string, color: string): Promise<string> {
    const cleanedLabel = label.trim();
    if (!cleanedLabel) {
      throw new Error('분류 이름을 입력해 주세요.');
    }

    const ref = await addDoc(todoCategoryCollection(uid), {
      label: cleanedLabel,
      color,
      createdAt: serverTimestamp(),
      updatedAt: serverTimestamp(),
    } as WithFieldValue<TodoCategoryDocument>);

    return ref.id;
  }

  async updateCategory(uid: string, categoryId: string, patch: Pick<TodoCategoryOption, 'label' | 'color'>): Promise<void> {
    const label = patch.label.trim();
    if (!label) {
      throw new Error('분류 이름을 입력해 주세요.');
    }

    await updateDoc(todoCategoryDoc(uid, categoryId), {
      label,
      color: patch.color,
      updatedAt: serverTimestamp(),
    } as Partial<TodoCategoryDocument>);
  }

  async removeCategory(uid: string, categoryId: string): Promise<void> {
    await deleteDoc(todoCategoryDoc(uid, categoryId));
  }

  async resetWorkspace(uid: string): Promise<void> {
    const [tasksSnapshot, categoriesSnapshot] = await Promise.all([
      getDocs(todoTaskCollection(uid)),
      getDocs(todoCategoryCollection(uid)),
    ]);
    const docsToDelete = [...tasksSnapshot.docs, ...categoriesSnapshot.docs];

    await commitBatchOperations(docsToDelete, (batch, item) => {
      batch.delete(item.ref.withConverter(null));
    });
    await this.ensureDefaultCategories(uid);
  }
}

export const todoListService = new TodoListService();
