'use client';

import { useEffect, useRef, useState, useSyncExternalStore, type FormEvent } from 'react';
import type { SnapshotMetadata } from 'firebase/firestore';
import { Check, ChevronDown, CircleAlert, ListTodo, Plus } from 'lucide-react';
import { useAuth } from '@/contexts/AuthContext';
import { auth, ensureFirestorePersistence } from '@/firebase/config';
import {
  DEFAULT_TODO_CATEGORIES,
  getOverdueTodoOccurrences,
  getTodoOccurrencesForDate,
  readTodoWidgetCache,
  TODO_ANYTIME_COMPLETION_KEY,
  todoListService,
  writeTodoWidgetCache,
  type TodoCategoryOption,
  type TodoOccurrence,
  type TodoTask,
  type VerifiedTodoList,
} from '@/services/todoListService';
import styles from './DesktopTodoWidget.module.css';
import shared from './DesktopWidget.module.css';

const todayDisplay = new Intl.DateTimeFormat('ko-KR', { month: 'long', day: 'numeric', weekday: 'long' });
const verifiedDisplay = new Intl.DateTimeFormat('ko-KR', { dateStyle: 'short', timeStyle: 'short' });
const CREATE_TASK = 'create-task';
const CREATE_CATEGORY = 'create-category';

function taskWriteKey(id: string) {
  return `task:${id}`;
}

function getLocalDateKey() {
  const date = new Date();
  const month = String(date.getMonth() + 1).padStart(2, '0');
  const day = String(date.getDate()).padStart(2, '0');
  return `${date.getFullYear()}-${month}-${day}`;
}

function subscribeOnline(update: () => void) {
  window.addEventListener('online', update);
  window.addEventListener('offline', update);
  return () => {
    window.removeEventListener('online', update);
    window.removeEventListener('offline', update);
  };
}

const isOnline = () => navigator.onLine;
const serverOnline = () => true;

function nativeCacheStorage() {
  if (typeof window === 'undefined') return null;
  const host = window as Window & { __geuttunTodoCache?: true; chrome?: { webview?: unknown } };
  if (!host.chrome?.webview || host.__geuttunTodoCache !== true) return null;
  try { return window.localStorage; } catch { return null; }
}

interface TodoFeed<Item> {
  live: Item[] | null;
  confirmed: VerifiedTodoList<Item> | null;
}

interface TodoGroupProps {
  title: string;
  part?: string;
  items: TodoOccurrence[];
  categories: TodoCategoryOption[];
  disabled: boolean;
  pending: ReadonlySet<string>;
  onToggle: (item: TodoOccurrence) => void;
  showDates?: boolean;
}

function TodoGroup({ title, part, items, categories, disabled, pending, onToggle, showDates = false }: TodoGroupProps) {
  const remaining = items.filter(item => !item.completed);
  const completed = items.filter(item => item.completed);
  const taskList = (rows: TodoOccurrence[]) => (
    <ul className={styles.items}>
      {rows.map((item) => {
        const { task, completed } = item;
        const category = categories.find(({ id }) => id === task.categoryId);
        const details = [task.time, category?.label].filter(Boolean).join(' · ');

        return (
          <li key={`${task.id}:${item.dateKey}`}>
            <label className={styles.task} data-completed={completed}>
              <input
                aria-label={showDates ? `${task.title} · ${item.dateKey}` : task.title}
                type="checkbox"
                checked={completed}
                disabled={disabled || pending.has(taskWriteKey(task.id))}
                onChange={() => onToggle(item)}
              />
              <span className={styles.taskBody}>
                <strong>{task.title}</strong>
                {showDates && <time className={styles.taskDetails} dateTime={item.dateKey}>{item.dateKey}</time>}
                {details ? <span className={styles.taskDetails} data-widget-part="todo-details">{details}</span> : null}
              </span>
            </label>
          </li>
        );
      })}
    </ul>
  );
  return (
    <section className={styles.group} aria-label={title} data-widget-part={part}>
      <div className={styles.groupHeading}>
        <h2>{title}</h2>
        <span>{showDates ? `${remaining.length}개 미완료` : `${completed.length}/${items.length} 완료`}</span>
      </div>
      {remaining.length ? taskList(remaining) : <p className={styles.empty}>
        {completed.length ? '남은 할 일이 없습니다.' : '표시할 할 일이 없습니다.'}
      </p>}
      {completed.length > 0 && (
        <details className={styles.completed} data-widget-part="todo-completed">
          <summary className={styles.disclosure}>
            <ChevronDown size={15} aria-hidden="true" /> 완료한 할 일 <span>{completed.length}개</span>
          </summary>
          {taskList(completed)}
        </details>
      )}
    </section>
  );
}

function TodoWidgetSession({ uid, offlineLaunch = false }: { uid: string; offlineLaunch?: boolean }) {
  const [today, setToday] = useState(getLocalDateKey);
  const online = useSyncExternalStore(subscribeOnline, isOnline, serverOnline);
  const [storage] = useState(nativeCacheStorage);
  const [taskFeed, setTasks] = useState<TodoFeed<TodoTask>>(() => ({
    live: null, confirmed: storage && readTodoWidgetCache(storage, uid, 'tasks'),
  }));
  const [categoryFeed, setCategories] = useState<TodoFeed<TodoCategoryOption>>(() => ({
    live: null, confirmed: storage && readTodoWidgetCache(storage, uid, 'categories'),
  }));
  const [retry, setRetry] = useState(0);
  const [connectionError, setConnectionError] = useState<'connection' | 'access' | null>(null);
  const [title, setTitle] = useState('');
  const [time, setTime] = useState('');
  const [categoryId, setCategoryId] = useState('');
  const [categoryName, setCategoryName] = useState('');
  const [writeError, setWriteError] = useState<string | null>(null);
  const [pending, setPending] = useState<ReadonlySet<string>>(new Set());
  const inFlight = useRef(new Set<string>());
  const mounted = useRef(false);

  useEffect(() => {
    mounted.current = true;
    const updateToday = () => setToday(getLocalDateKey());
    const interval = window.setInterval(updateToday, 30_000);
    window.addEventListener('focus', updateToday);
    document.addEventListener('visibilitychange', updateToday);
    return () => {
      mounted.current = false;
      window.clearInterval(interval);
      window.removeEventListener('focus', updateToday);
      document.removeEventListener('visibilitychange', updateToday);
    };
  }, []);

  useEffect(() => {
    if (!offlineLaunch) return;
    const reconnect = () => window.location.reload();
    window.addEventListener('online', reconnect);
    return () => window.removeEventListener('online', reconnect);
  }, [offlineLaunch]);

  useEffect(() => {
    if (offlineLaunch) return;
    let active = true;
    const isCurrent = () => active && auth.currentUser?.uid === uid;
    const onError = (error: unknown) => {
      if (!isCurrent()) return;
      const code = error instanceof Error && 'code' in error ? error.code : null;
      if (code === 'permission-denied' || code === 'unauthenticated') setConnectionError('access');
      else setConnectionError(previous => previous ?? 'connection');
    };
    const unsubscribes: (() => void)[] = [];

    function verified<T>(items: T[], metadata: SnapshotMetadata): VerifiedTodoList<T> | null {
      return metadata.fromCache || metadata.hasPendingWrites ? null : { items, verifiedAt: Date.now() };
    }

    async function subscribe() {
      try {
        await ensureFirestorePersistence();
        if (!isCurrent()) return;
        unsubscribes.push(todoListService.subscribeTasks(
          uid,
          (items, metadata) => {
            if (!isCurrent()) return;
            const confirmed = verified(items, metadata);
            if (storage && confirmed) writeTodoWidgetCache(storage, uid, 'tasks', confirmed);
            setTasks(previous => ({ live: metadata.fromCache ? null : items, confirmed: confirmed ?? previous.confirmed }));
          },
          onError,
          { includeMetadataChanges: true },
        ));
        unsubscribes.push(todoListService.subscribeCategories(
          uid,
          (items, metadata) => {
            if (!isCurrent()) return;
            const confirmed = verified(items, metadata);
            if (storage && confirmed) writeTodoWidgetCache(storage, uid, 'categories', confirmed);
            setCategories(previous => ({ live: metadata.fromCache ? null : items, confirmed: confirmed ?? previous.confirmed }));
          },
          onError,
          { includeMetadataChanges: true },
        ));
      } catch (error) {
        onError(error);
      }
    }

    void subscribe();
    return () => {
      active = false;
      unsubscribes.forEach((unsubscribe) => unsubscribe());
    };
  }, [offlineLaunch, retry, storage, uid]);

  function reconnect() {
    if (offlineLaunch) {
      window.location.reload();
      return;
    }
    setConnectionError(null);
    setTasks(previous => ({ ...previous, live: null }));
    setCategories(previous => ({ ...previous, live: null }));
    setRetry(attempt => attempt + 1);
  }

  const offline = offlineLaunch || !online;
  const denied = connectionError === 'access';
  const ready = !offline && !connectionError && taskFeed.live !== null && categoryFeed.live !== null;
  const confirmed = denied ? null : taskFeed.confirmed;
  const tasks = ready ? taskFeed.live : confirmed?.items ?? null;
  const categories = ready ? categoryFeed.live : categoryFeed.confirmed?.items ?? null;
  const selectedCategory = categories?.find(({ id }) => id === categoryId) ?? categories?.[0];
  const todayItems = getTodoOccurrencesForDate(tasks ?? [], today);
  const overdue = getOverdueTodoOccurrences(tasks ?? [], today);
  const anytimeItems: TodoOccurrence[] = (tasks ?? [])
    .filter((task) => task.recurrence.mode === 'unscheduled')
    .map((task) => ({
      task,
      dateKey: TODO_ANYTIME_COMPLETION_KEY,
      completed: task.completedDates.includes(TODO_ANYTIME_COMPLETION_KEY),
    }))
    .sort((a, b) => Number(a.completed) - Number(b.completed));

  async function write(
    key: string,
    perform: () => Promise<void>,
    error: string,
    onSaved?: () => void,
  ) {
    const signedIn = () => mounted.current && auth.currentUser?.uid === uid;
    if (!ready || !signedIn() || inFlight.current.has(key)) return;
    inFlight.current.add(key);
    setPending(new Set(inFlight.current));
    setWriteError(null);

    try {
      await perform();
      if (signedIn()) onSaved?.();
    } catch {
      if (signedIn()) setWriteError(error);
    } finally {
      inFlight.current.delete(key);
      if (signedIn()) setPending(new Set(inFlight.current));
    }
  }

  function createTask(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (!title.trim() || !selectedCategory) return;
    const category = selectedCategory.id;
    void write(
      CREATE_TASK,
      () => todoListService.create(uid, {
        title,
        note: '',
        startDate: getLocalDateKey(),
        time,
        categoryId: category,
        recurrenceMode: 'once',
        weekdays: [],
        monthDays: [],
        dates: [],
      }),
      '할 일을 추가하지 못했습니다. 입력한 내용을 확인하고 다시 시도해 주세요.',
      () => { setTitle(''); setTime(''); },
    );
  }

  function createCategory(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (!categoryName.trim() || categories?.length !== 0) return;
    void write(
      CREATE_CATEGORY,
      async () => { await todoListService.createCategory(uid, categoryName, DEFAULT_TODO_CATEGORIES[0].color); },
      '분류를 추가하지 못했습니다. 입력한 내용을 확인하고 다시 시도해 주세요.',
      () => setCategoryName(''),
    );
  }

  function toggle(item: TodoOccurrence) {
    void write(
      taskWriteKey(item.task.id),
      () => todoListService.setOccurrenceCompleted(uid, item.task.id, item.dateKey, !item.completed),
      '완료 상태를 저장하지 못했습니다. 다시 시도해 주세요.',
    );
  }

  const addingTask = pending.has(CREATE_TASK);

  return (
    <main className={`${shared.surface} ${styles.widget}`}>
      <header className={styles.header}>
        <span className={styles.icon}><ListTodo size={19} aria-hidden="true" /></span>
        <div>
          <h1>오늘 할 일</h1>
          <time dateTime={today} data-widget-part="todo-date">{todayDisplay.format(new Date(`${today}T00:00:00`))}</time>
        </div>
        <span className={styles.sync} role="status" aria-live="polite">
          {offline ? '오프라인' : ready ? (pending.size ? '저장 중' : <><Check size={13} aria-hidden="true" /> 동기화됨</>)
            : denied ? '접근 확인 필요' : connectionError ? '연결 끊김' : '동기화 대기'}
        </span>
      </header>

      {!ready ? (
        <div className={styles.notice} role={connectionError ? 'alert' : 'status'}>
          {denied ? <p><CircleAlert size={14} aria-hidden="true" /> 할 일에 접근할 수 없습니다. 계정 연결을 확인해 주세요.</p>
            : confirmed ? <>
              <p>{confirmed.items.length ? '마지막으로 확인한 목록을 표시합니다.' : '마지막으로 확인한 목록은 비어 있습니다.'}</p>
              <time dateTime={new Date(confirmed.verifiedAt).toISOString()}>마지막 확인 {verifiedDisplay.format(confirmed.verifiedAt)}</time>
            </> : offline || connectionError ? <p>이 계정에서 확인한 목록이 없습니다. 연결 후 다시 확인해 주세요.</p>
              : <p>서버에서 할 일 목록을 확인하는 중입니다.</p>}
          {(offline || connectionError || confirmed) && <button type="button" onClick={reconnect}>다시 연결</button>}
        </div>
      ) : categories?.length ? (
        <form className={styles.composer} aria-label="오늘 할 일 추가" onSubmit={createTask}>
          <div className={styles.addRow}>
            <input type="text" aria-label="할 일 제목" placeholder="오늘 할 일 추가" value={title} readOnly={addingTask} onChange={(event) => setTitle(event.target.value)} required />
            <button type="submit" disabled={addingTask || !title.trim()}><Plus size={15} aria-hidden="true" /> 추가</button>
          </div>
          <details className={styles.options}>
            <summary className={styles.disclosure}>
              <ChevronDown size={15} aria-hidden="true" /> 시간·분류
              <span>{[time, selectedCategory?.label].filter(Boolean).join(' · ')}</span>
            </summary>
            <div className={styles.fields}>
              <label>
                <span>분류</span>
                <select value={selectedCategory?.id ?? ''} disabled={addingTask} onChange={(event) => setCategoryId(event.target.value)}>
                  {categories.map((category) => <option key={category.id} value={category.id}>{category.label}</option>)}
                </select>
              </label>
              <label>
                <span>시간</span>
                <input type="time" value={time} disabled={addingTask} onChange={(event) => setTime(event.target.value)} />
              </label>
            </div>
          </details>
        </form>
      ) : (
        <form className={styles.composer} aria-label="할 일 분류 추가" onSubmit={createCategory}>
          <p>할 일을 추가하려면 먼저 분류를 만드세요.</p>
          <div className={styles.addRow}>
            <input type="text" aria-label="분류 이름" placeholder="분류 이름" value={categoryName} disabled={pending.has(CREATE_CATEGORY)} onChange={(event) => setCategoryName(event.target.value)} required />
            <button type="submit" disabled={pending.has(CREATE_CATEGORY) || !categoryName.trim()}>분류 추가</button>
          </div>
        </form>
      )}

      {writeError ? <p className={styles.error} role="alert">{writeError}</p> : null}

      {tasks ? (
        <div className={`${shared.scrollArea} ${styles.list}`}>
          <TodoGroup title="오늘 일정" items={todayItems} categories={categories ?? []} disabled={!ready} pending={pending} onToggle={toggle} />
          <TodoGroup title="상시 할 일" part="todo-anytime" items={anytimeItems} categories={categories ?? []} disabled={!ready} pending={pending} onToggle={toggle} />
          {overdue.length > 0 && <TodoGroup title="지난 미완료" items={overdue} categories={categories ?? []}
            disabled={!ready} pending={pending} onToggle={toggle} showDates />}
        </div>
      ) : null}
    </main>
  );
}

export function OfflineDesktopTodoWidget({ uid }: { uid: string }) {
  return <TodoWidgetSession uid={uid} offlineLaunch />;
}

export default function DesktopTodoWidget() {
  const { currentUser } = useAuth();
  return currentUser ? <TodoWidgetSession key={currentUser.uid} uid={currentUser.uid} /> : null;
}
