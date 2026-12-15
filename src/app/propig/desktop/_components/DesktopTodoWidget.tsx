'use client';

import { useEffect, useId, useRef, useState, useSyncExternalStore, type CompositionEvent, type FormEvent, type KeyboardEvent } from 'react';
import type { SnapshotMetadata } from 'firebase/firestore';
import { Check, ChevronDown, CircleAlert, ListTodo, Plus } from 'lucide-react';
import { useAuth } from '@/contexts/AuthContext';
import { auth, ensureFirestorePersistence } from '@/firebase/config';
import { matchingTodo, useCompletionUndo } from '@/app/todo-list/_lib/useCompletionUndo';
import {
  DEFAULT_TODO_CATEGORIES,
  getOverdueTodoOccurrences,
  getTodoOccurrencesForDate,
  makeDesktopTodoTask,
  readTodoWidgetCache,
  setTodoWidgetCacheRevoked,
  TODO_ANYTIME_COMPLETION_KEY,
  todoListService,
  todoWidgetCacheRevoked,
  writeTodoWidgetCache,
  type TodoCategoryOption,
  type TodoOccurrence,
  type TodoTask,
  type VerifiedTodoList,
} from '@/services/todoListService';
import { restoreTodoConflict, storeDesktopTodo, useDesktopTodoJournal } from './desktopTodoJournal';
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
  cached: Item[] | null;
  confirmed: VerifiedTodoList<Item> | null;
  pendingWrites: boolean;
}
const emptyFeed = { live: null, cached: null, confirmed: null, pendingWrites: false };

function nextFeed<Item>(previous: TodoFeed<Item>, items: Item[], metadata: SnapshotMetadata, confirmed: VerifiedTodoList<Item> | null): TodoFeed<Item> {
  return {
    live: metadata.fromCache ? null : items,
    cached: metadata.fromCache && !metadata.hasPendingWrites ? items : null,
    confirmed: confirmed ?? previous.confirmed,
    pendingWrites: metadata.hasPendingWrites,
  };
}

interface TodoWrite {
  key: string;
  perform: () => Promise<void>;
  error: string;
  onSaved?: () => void;
  occurrence?: TodoOccurrence;
  day?: string;
}
const emptyDraft = { title: '', time: '', categoryId: '' };

interface TodoGroupProps {
  title: string;
  part?: string;
  items: TodoOccurrence[];
  categories: TodoCategoryOption[];
  disabled: boolean;
  pending: ReadonlySet<string>;
  onToggle: (item: TodoOccurrence) => void;
  controlId: (item: TodoOccurrence) => string;
  showDates?: boolean;
}

function TodoGroup({ title, part, items, categories, disabled, pending, onToggle, controlId, showDates = false }: TodoGroupProps) {
  const remaining = items.filter(item => !item.completed);
  const completed = items.filter(item => item.completed);
  const taskList = (rows: TodoOccurrence[]) => (
    <ul className={styles.items}>
      {rows.map((item) => {
        const { task, completed } = item;
        const category = categories.find(({ id }) => id === task.categoryId);
        const details = [task.time, category?.label ?? '미분류'].filter(Boolean).join(' · ');

        return (
          <li key={`${task.id}:${item.dateKey}`}>
            <label className={styles.task} data-completed={completed}>
              <input
                id={controlId(item)}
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

function TodoWidgetSession({ uid, offlineLaunch = false, local = false, guest = false, authenticated = true }: {
  uid: string; offlineLaunch?: boolean; local?: boolean; guest?: boolean; authenticated?: boolean;
}) {
  const [today, setToday] = useState(getLocalDateKey);
  const online = useSyncExternalStore(subscribeOnline, isOnline, serverOnline);
  const owner = guest ? null : uid;
  const journal = useDesktopTodoJournal(owner, local, authenticated, online);
  const [storage] = useState(() => local ? null : nativeCacheStorage());
  const [taskFeed, setTasks] = useState<TodoFeed<TodoTask>>(() => ({
    ...emptyFeed, confirmed: storage && readTodoWidgetCache(storage, uid, 'tasks'),
  }));
  const [categoryFeed, setCategories] = useState<TodoFeed<TodoCategoryOption>>(() => ({
    ...emptyFeed, confirmed: storage && readTodoWidgetCache(storage, uid, 'categories'),
  }));
  const [retry, setRetry] = useState(0);
  const [connectionError, setConnectionError] = useState<'connection' | 'access' | null>(
    () => storage && todoWidgetCacheRevoked(storage, uid) ? 'access' : null,
  );
  const [draft, setDraft] = useState(emptyDraft);
  const titleInput = useRef<HTMLInputElement>(null);
  const composingInput = useRef<HTMLInputElement | null>(null);
  const taskFormId = useId();
  const [categoryName, setCategoryName] = useState('');
  const [failedWrite, setFailedWrite] = useState<TodoWrite | null>(null);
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
    if (offlineLaunch || local) return;
    let active = true;
    const serverReads = new Set<'tasks' | 'categories'>();
    const isCurrent = () => active && auth.currentUser?.uid === uid;
    const onError = (error: unknown) => {
      if (!isCurrent()) return;
      const code = error instanceof Error && 'code' in error ? error.code : null;
      if (code === 'permission-denied' || code === 'unauthenticated') {
        active = false;
        if (storage) setTodoWidgetCacheRevoked(storage, uid, true);
        setConnectionError('access');
        setTasks(emptyFeed);
        setCategories(emptyFeed);
      } else setConnectionError(previous => previous ?? 'connection');
    };
    const unsubscribes: (() => void)[] = [];

    function verified<T>(list: 'tasks' | 'categories', items: T[], metadata: SnapshotMetadata): VerifiedTodoList<T> | null {
      if (metadata.fromCache || metadata.hasPendingWrites) return null;
      if (!serverReads.has(list)) {
        serverReads.add(list);
        if (serverReads.size === 2) {
          if (storage && todoWidgetCacheRevoked(storage, uid)) setTodoWidgetCacheRevoked(storage, uid, false);
          setConnectionError(previous => previous === 'access' ? null : previous);
        }
      }
      return { items, verifiedAt: Date.now() };
    }

    async function subscribe() {
      try {
        await ensureFirestorePersistence();
        if (!isCurrent()) return;
        unsubscribes.push(todoListService.subscribeTasks(
          uid,
          (items, metadata) => {
            if (!isCurrent()) return;
            const confirmed = verified('tasks', items, metadata);
            if (storage && confirmed) writeTodoWidgetCache(storage, uid, 'tasks', confirmed);
            setTasks(previous => nextFeed(previous, items, metadata, confirmed));
          },
          onError,
          { includeMetadataChanges: true },
        ));
        if (!isCurrent()) return;
        unsubscribes.push(todoListService.subscribeCategories(
          uid,
          (items, metadata) => {
            if (!isCurrent()) return;
            const confirmed = verified('categories', items, metadata);
            if (storage && confirmed) writeTodoWidgetCache(storage, uid, 'categories', confirmed);
            setCategories(previous => nextFeed(previous, items, metadata, confirmed));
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
  }, [offlineLaunch, local, retry, storage, uid]);

  function reconnect() {
    if (local) { journal.retry(); return; }
    if (offlineLaunch) {
      window.location.reload();
      return;
    }
    setConnectionError(previous => previous === 'access' ? previous : null);
    setTasks(previous => ({ ...previous, live: null }));
    setCategories(previous => ({ ...previous, live: null }));
    setRetry(attempt => attempt + 1);
  }

  const offline = offlineLaunch || !online;
  const denied = local ? journal.revoked : connectionError === 'access';
  const ready = local ? !!journal.state && !denied && !journal.diskError :
    !offline && !connectionError && taskFeed.live !== null && categoryFeed.live !== null;
  const confirmed = denied ? null : taskFeed.confirmed;
  const tasks = local ? journal.lists?.tasks : denied ? null : ready ? taskFeed.live : confirmed?.items ?? (taskFeed.cached?.length ? taskFeed.cached : null);
  const completion = useCompletionUndo(tasks, JSON.stringify([owner, authenticated, today]), ready);
  const undo = completion.offer;
  const categories = local ? journal.lists?.categories : denied ? null : ready ? categoryFeed.live : categoryFeed.confirmed?.items ?? categoryFeed.cached;
  const selectedCategory = categories?.find(({ id }) => id === draft.categoryId);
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

  function stillApplicable(attempt: TodoWrite) {
    if (!attempt.occurrence) return true;
    const { task, dateKey, completed } = attempt.occurrence;
    return attempt.day === today && today === getLocalDateKey() &&
      matchingTodo(tasks, task)?.completedDates.includes(dateKey) === completed;
  }

  async function write(attempt: TodoWrite) {
    const { key, perform, onSaved } = attempt;
    const signedIn = () => mounted.current && (local && (guest || !authenticated) || auth.currentUser?.uid === uid);
    if (!ready || !local && !isOnline() || !signedIn() || inFlight.current.has(key) || !stillApplicable(attempt)) return;
    inFlight.current.add(key);
    setPending(new Set(inFlight.current));
    setFailedWrite(previous => previous?.key === key ? null : previous);

    try {
      await perform();
      if (signedIn()) onSaved?.();
    } catch {
      if (signedIn()) setFailedWrite(attempt);
    } finally {
      inFlight.current.delete(key);
      if (signedIn()) setPending(new Set(inFlight.current));
    }
  }

  function updateDraft(field: keyof typeof emptyDraft, value: string) {
    setDraft(current => ({ ...current, [field]: value }));
  }

  const inputHandlers = {
    onCompositionStart(event: CompositionEvent<HTMLInputElement>) { composingInput.current = event.currentTarget; },
    onCompositionEnd() { composingInput.current = null; },
    onKeyDown(event: KeyboardEvent<HTMLInputElement>) {
      const composing = composingInput.current === event.currentTarget || event.nativeEvent.isComposing || event.nativeEvent.keyCode === 229;
      if (event.key === 'Enter' && (composing || event.repeat)) event.preventDefault();
    },
  };

  function createTask(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (!draft.title.trim() || composingInput.current?.form === event.currentTarget || inFlight.current.has(CREATE_TASK)) return;
    const startDate = getLocalDateKey();
    const taskDraft = {
      title: draft.title.trim(), note: '', startDate, time: draft.time, categoryId: selectedCategory?.id ?? '',
      recurrenceMode: 'once' as const, weekdays: [], monthDays: [], dates: [],
    };
    const task = local ? makeDesktopTodoTask(crypto.randomUUID(), taskDraft, new Date().toISOString()) : null;
    titleInput.current?.focus({ preventScroll: true });
    titleInput.current?.select();
    void write({
      key: CREATE_TASK,
      perform: async () => {
        if (task) await storeDesktopTodo(owner, { type: 'task', task });
        else await todoListService.create(uid, taskDraft);
      },
      error: `‘${draft.title.trim()}’ 할 일을 추가하지 못했습니다.`,
      onSaved: () => setDraft(current => current === draft ? emptyDraft : current),
    });
  }

  function createCategory(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (!categoryName.trim() || composingInput.current?.form === event.currentTarget || categories?.length !== 0) return;
    const stamp = new Date().toISOString();
    const category = local ? { id: crypto.randomUUID(), label: categoryName.trim(), color: DEFAULT_TODO_CATEGORIES[0].color,
      createdAt: stamp, updatedAt: stamp } : null;
    void write({
      key: CREATE_CATEGORY,
      perform: async () => {
        if (category) await storeDesktopTodo(owner, { type: 'category', category });
        else await todoListService.createCategory(uid, categoryName, DEFAULT_TODO_CATEGORIES[0].color);
      },
      error: '분류를 추가하지 못했습니다.',
      onSaved: () => setCategoryName(current => current === categoryName ? '' : current),
    });
  }

  function toggle(item: TodoOccurrence, restoreTarget?: string) {
    if (inFlight.current.has(taskWriteKey(item.task.id)) || today !== getLocalDateKey()) return;
    void write({
      key: taskWriteKey(item.task.id),
      occurrence: item,
      day: today,
      onSaved: completion.begin(item, restoreTarget ?? completion.controlId(item), !!restoreTarget),
      perform: async () => {
        if (local) await storeDesktopTodo(owner, { type: 'completion', task: item.task, dateKey: item.dateKey, completed: !item.completed });
        else await todoListService.setOccurrenceCompleted(uid, item.task.id, item.dateKey, !item.completed);
      },
      error: '완료 상태를 저장하지 못했습니다.',
    });
  }

  const addingTask = pending.has(CREATE_TASK);
  const saving = pending.size > 0 || taskFeed.pendingWrites || categoryFeed.pendingWrites;
  const queued = journal.state?.pending.length ?? 0;
  const localStatus = journal.diskError ? '이 PC 저장 확인 필요' : denied ? '접근 확인 필요' :
    !journal.state ? '이 PC 목록 확인 중' : guest ? '게스트 · 이 PC에 저장' : saving ? '이 PC에 저장 중' :
    journal.state.conflicts.length ? '계정 변경 확인 필요' : queued ? `이 PC에 저장 · 동기화 대기 ${queued}건` :
    authenticated && online && journal.connection === 'ready' ? '동기화됨' : '이 PC에 저장';

  return (
    <main className={`${shared.surface} ${styles.widget}`} data-local-todo={local || undefined}>
      <header className={styles.header}>
        <span className={styles.icon}><ListTodo size={19} aria-hidden="true" /></span>
        <div>
          <h1>오늘 할 일</h1>
          <time dateTime={today} data-widget-part="todo-date">{todayDisplay.format(new Date(`${today}T00:00:00`))}</time>
        </div>
        <span className={styles.sync} role="status" aria-live="polite">
          {local ? localStatus : denied ? '접근 확인 필요' : offline ? '오프라인' : ready ? (saving ? '저장 중' : <><Check size={13} aria-hidden="true" /> 동기화됨</>)
            : connectionError ? '연결 끊김' : taskFeed.cached !== null ? '서버 확인 대기' : '동기화 대기'}
        </span>
      </header>

      {!ready ? (
        <div className={styles.notice} role={connectionError ? 'alert' : 'status'}>
          {denied ? <p><CircleAlert size={14} aria-hidden="true" /> 할 일에 접근할 수 없습니다. 계정 연결을 확인해 주세요.</p>
            : local ? <p>{journal.diskError ? '이 PC의 할 일 저장소를 열지 못했습니다.' : '이 PC에 저장한 할 일을 불러오는 중입니다.'}</p>
            : confirmed ? <>
              <p>{confirmed.items.length ? '마지막으로 확인한 목록을 표시합니다.' : '마지막으로 확인한 목록은 비어 있습니다.'}</p>
              <time dateTime={new Date(confirmed.verifiedAt).toISOString()}>마지막 확인 {verifiedDisplay.format(confirmed.verifiedAt)}</time>
            </> : tasks?.length ? <p>이 기기에 저장된 목록입니다. 서버에 연결하면 수정할 수 있습니다.</p>
              : connectionError ? <p>할 일 목록을 불러오지 못했습니다. 다시 연결해 주세요.</p>
              : offline ? <p>이 계정에서 확인한 목록이 없습니다. 연결 후 다시 확인해 주세요.</p>
              : <p>서버에서 할 일 목록을 확인하는 중입니다.</p>}
          <button type="button" onClick={reconnect}>다시 연결</button>
        </div>
      ) : (
        <div className={styles.composer}>
          <form id={taskFormId} className={styles.addRow} aria-label="오늘 할 일 추가" onSubmit={createTask}>
            <input ref={titleInput} type="text" aria-label="할 일 제목" placeholder="오늘 할 일 추가" value={draft.title}
              {...inputHandlers} onChange={event => updateDraft('title', event.target.value)} required />
            <button type="submit" disabled={addingTask || !draft.title.trim()}><Plus size={15} aria-hidden="true" /> 추가</button>
          </form>
          <details className={styles.options}>
            <summary className={styles.disclosure}>
              <ChevronDown size={15} aria-hidden="true" /> 시간·분류
              <span>{[draft.time, selectedCategory?.label ?? '미분류'].filter(Boolean).join(' · ')}</span>
            </summary>
            <div className={styles.fields}>
              <label>
                <span>분류</span>
                <select form={taskFormId} value={selectedCategory?.id ?? ''}
                  onChange={event => updateDraft('categoryId', event.target.value)}>
                  <option value="">미분류</option>
                  {categories?.map((category) => <option key={category.id} value={category.id}>{category.label}</option>)}
                </select>
              </label>
              <label>
                <span>시간</span>
                <input type="time" form={taskFormId} value={draft.time}
                  onChange={event => updateDraft('time', event.target.value)} />
              </label>
            </div>
            {categories?.length === 0 && <form className={styles.addRow} aria-label="할 일 분류 추가" onSubmit={createCategory}>
              <input type="text" aria-label="분류 이름" placeholder="새 분류 이름" value={categoryName} disabled={pending.has(CREATE_CATEGORY)}
                {...inputHandlers} onChange={event => setCategoryName(event.target.value)} required />
              <button type="submit" disabled={pending.has(CREATE_CATEGORY) || !categoryName.trim()}>분류 추가</button>
            </form>}
          </details>
        </div>
      )}

      {local && ready && !guest && (journal.connection === 'error' || (!authenticated || !online) && queued > 0) &&
        <div className={styles.notice} role="status">
          <p>{online && authenticated ? '계정과 동기화하지 못했습니다.' : '계정에 다시 연결하면 이 PC의 변경을 동기화합니다.'}</p>
          {online && authenticated && <button type="button" onClick={reconnect}>동기화 다시 시도</button>}
        </div>}
      {local && ready && owner !== null && journal.state?.conflicts.map(({ sequence, change, dependentTasks }) => (
        <div key={sequence} className={styles.error} role="alert">
          <span>‘{change.type === 'category' ? change.category.label : change.task.title}’의 계정 항목이 바뀌어 이 PC의 변경을 보관했습니다.</span>
          {!!dependentTasks?.length && <span>연결된 할 일 {dependentTasks.length}개는 선택한 분류에 저장합니다.</span>}
          {[true, false].map(copy => <button key={String(copy)} type="button" disabled={pending.has('conflict:' + sequence)}
            onClick={() => void write({ key: 'conflict:' + sequence, error: '이 PC에 복구 결과를 저장하지 못했습니다.',
              perform: async () => { await restoreTodoConflict(owner, sequence, copy); } })}>
            {copy ? '새 항목으로 복구' : '계정 상태 사용'}
          </button>)}
        </div>
      ))}
      {ready && failedWrite && stillApplicable(failedWrite) && <div className={styles.error} role="alert">
        <span>{failedWrite.error}</span>
        <button type="button" onClick={() => {
          if (failedWrite.key === CREATE_TASK) titleInput.current?.focus({ preventScroll: true });
          void write(failedWrite);
        }}>다시 시도</button>
      </div>}

      {tasks && (ready || tasks.length > 0) ? (
        <div className={`${shared.scrollArea} ${styles.list}`}>
          <TodoGroup title="오늘 일정" items={todayItems} categories={categories ?? []} disabled={!ready} pending={pending} onToggle={toggle} controlId={completion.controlId} />
          <TodoGroup title="상시 할 일" part="todo-anytime" items={anytimeItems} categories={categories ?? []} disabled={!ready} pending={pending} onToggle={toggle} controlId={completion.controlId} />
          {overdue.length > 0 && <TodoGroup title="지난 미완료" items={overdue} categories={categories ?? []}
            disabled={!ready} pending={pending} onToggle={toggle} controlId={completion.controlId} showDates />}
        </div>
      ) : null}
      {undo && <div className={styles.undo} role="status">
        <span title={undo.task.title}>{undo.task.title}</span> 완료
        <button type="button" disabled={pending.has(taskWriteKey(undo.task.id))}
          aria-label={`${undo.task.title} 완료 되돌리기`} onClick={() => toggle(undo, undo.target)}>되돌리기</button>
      </div>}
    </main>
  );
}

export function OfflineDesktopTodoWidget({ uid }: { uid: string }) {
  return <TodoWidgetSession uid={uid} offlineLaunch />;
}

export function LocalDesktopTodoWidget({ uid, authenticated }: { uid: string | null; authenticated: boolean }) {
  return <TodoWidgetSession key={uid === null ? 'guest' : 'account:' + uid} uid={uid ?? ''} local guest={uid === null} authenticated={authenticated} />;
}

export default function DesktopTodoWidget() {
  const { currentUser } = useAuth();
  return currentUser ? <TodoWidgetSession key={currentUser.uid} uid={currentUser.uid} /> : null;
}
