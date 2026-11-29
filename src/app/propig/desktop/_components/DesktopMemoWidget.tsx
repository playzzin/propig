'use client';

import { useCallback, useEffect, useEffectEvent, useRef, useState, type KeyboardEvent } from 'react';
import { Archive, ArchiveRestore, ArrowLeft, ExternalLink, Pin, Plus, RefreshCw, Search } from 'lucide-react';
import { doc, runTransaction, serverTimestamp } from 'firebase/firestore';
import { useAuth } from '@/contexts/AuthContext';
import { auth, db, ensureFirestorePersistence } from '@/firebase/config';
import { saveStickyNoteText, startStickyNoteText, subscribeStickyNotes } from '@/hooks/useStickyNotes';
import { StickyNoteColorSchema, type StickyNote, type StickyNoteColor } from '@/types/stickyNote';
import { MAX_MEMO_LENGTH, splitMemo } from '@/utils/smartMemo';
import { applyPinnedAndSort } from '@/utils/stickyNoteUtils';
import styles from './DesktopMemoWidget.module.css';
import shared from './DesktopWidget.module.css';

type Snapshot = { notes: StickyNote[]; status: 'loading' | 'cached' | 'ready' | 'error' };
type Draft = ReturnType<typeof startStickyNoteText>;
type NotePreview = Pick<StickyNote, 'id' | 'content' | 'color'> & Partial<StickyNote>;
type Selection = { id: string; creation: boolean };
type Props = {
  detached?: Selection;
  openNote?: (note: Selection) => void;
  openList?: () => void;
  openFullMemo?: () => void;
  flushRequestId?: string;
};
type Bridge = {
  addEventListener: Window['addEventListener'];
  removeEventListener: Window['removeEventListener'];
  postMessage: (value: unknown) => void;
};

const colors: Record<StickyNoteColor, string> = {
  slate: '회색', sun: '노랑', lime: '연두', sky: '하늘색', rose: '분홍', violet: '보라',
};
const autosaveDelay = 500;
const localDraftChanged = 'geuttun-memo-draft-change';
const widgetClass = `${shared.surface} ${styles.widget}`;

export function isDesktopMemoId(id: string | null | undefined): id is string {
  return typeof id === 'string' && /^[A-Za-z0-9_-]{1,128}$/.test(id);
}

const draftPrefix = (uid: string) => `geuttun-memo-draft:v1:${encodeURIComponent(uid)}:`;

function readDrafts(uid: string): Map<string, Draft> {
  const drafts = new Map<string, Draft>();
  try {
    const prefix = draftPrefix(uid);
    for (let index = 0; index < localStorage.length; index += 1) {
      const key = localStorage.key(index);
      if (!key?.startsWith(prefix)) continue;
      const id = key.slice(prefix.length);
      try {
        const draft = JSON.parse(localStorage.getItem(key) ?? 'null');
        if (isDesktopMemoId(id) && draft?.id === id && typeof draft.content === 'string' &&
            (draft.previousContent === undefined || typeof draft.previousContent === 'string')) {
          drafts.set(id, draft);
        }
      } catch { /* A damaged key does not prevent opening other drafts. */ }
    }
  } catch { /* The editor can still attempt cloud saves when storage is unavailable. */ }
  return drafts;
}

function hasChanges(draft: Draft) {
  return draft.previousContent === undefined
    ? !!draft.content.trim()
    : draft.content !== draft.previousContent || draft.color !== draft.previousColor;
}

function keepDraft(uid: string, draft: Draft) {
  try {
    const key = draftPrefix(uid) + draft.id;
    if (hasChanges(draft)) localStorage.setItem(key, JSON.stringify(draft));
    else localStorage.removeItem(key);
    window.dispatchEvent(new Event(localDraftChanged));
    return true;
  } catch {
    return false;
  }
}

export default function DesktopMemoWidget(props: Props) {
  const { currentUser } = useAuth();
  return currentUser
    ? <MemoWidgetAccount key={currentUser.uid} uid={currentUser.uid} {...props} />
    : <div className={styles.message} role="status">ProPig 계정을 확인하는 중입니다.</div>;
}

function MemoWidgetAccount({ uid, detached, openNote, openList, openFullMemo, flushRequestId }: Props & { uid: string }) {
  const [snapshot, setSnapshot] = useState<Snapshot>({ notes: [], status: 'loading' });
  const [loadAttempt, setLoadAttempt] = useState(0);
  const [drafts, setDrafts] = useState(() => readDrafts(uid));
  const [selection, setSelection] = useState<Selection | null>(null);
  const [search, setSearch] = useState('');
  const [showArchive, setShowArchive] = useState(false);
  const [restoring, setRestoring] = useState<string | null>(null);
  const [actionFailure, setActionFailure] = useState('');
  const [pendingPins, setPendingPins] = useState<ReadonlySet<string>>(new Set());
  const pinWrites = useRef(new Set<string>());
  const searchInput = useRef<HTMLInputElement>(null);
  const newButton = useRef<HTMLButtonElement>(null);
  const returnFocus = useRef<HTMLElement | null>(null);

  useEffect(() => {
    let active = true;
    let unsubscribe: (() => void) | undefined;
    const fail = () => {
      if (active) setSnapshot(previous => ({ ...previous, status: 'error' }));
    };
    try {
      unsubscribe = subscribeStickyNotes(uid, (notes, fromCache) => {
        if (active) setSnapshot({ notes, status: fromCache ? 'cached' : 'ready' });
      }, fail);
    } catch {
      queueMicrotask(fail);
    }
    return () => {
      active = false;
      unsubscribe?.();
    };
  }, [uid, loadAttempt]);

  useEffect(() => {
    function refreshDrafts() { setDrafts(readDrafts(uid)); }
    window.addEventListener('storage', refreshDrafts);
    window.addEventListener(localDraftChanged, refreshDrafts);
    return () => {
      window.removeEventListener('storage', refreshDrafts);
      window.removeEventListener(localDraftChanged, refreshDrafts);
    };
  }, [uid]);

  const ready = snapshot.status === 'ready';
  const reload = () => {
    setSnapshot(previous => ({ ...previous, status: 'loading' }));
    setLoadAttempt(previous => previous + 1);
  };
  const loadFailure = <div className={styles.message} role="alert">
    <p>메모를 불러오지 못했어요.</p>
    <button className={styles.secondary} type="button" onClick={reload}>
      <RefreshCw size={15} aria-hidden="true" /> 다시 불러오기
    </button>
  </div>;
  const choose = useCallback((next: Selection) => {
    returnFocus.current = document.activeElement instanceof HTMLElement ? document.activeElement : null;
    if (openNote && isDesktopMemoId(next.id)) openNote(next);
    else setSelection(next);
  }, [openNote]);
  const chosen = detached ?? selection;
  const newNote = useCallback(() => {
    if (ready) choose({ id: startStickyNoteText(snapshot.notes).id, creation: true });
  }, [choose, ready, snapshot.notes]);
  const closeEditor = useCallback(() => {
    setSelection(null);
    requestAnimationFrame(() => {
      const control = returnFocus.current;
      if (control?.isConnected) control.focus();
      else newButton.current?.focus();
    });
  }, []);

  async function restore(note: NotePreview) {
    setRestoring(note.id);
    setActionFailure('');
    try {
      await saveStickyNoteText(uid, { id: note.id, content: note.content, previousContent: note.content, archive: false });
    } catch {
      setActionFailure('메모를 복원하지 못했어요. 연결을 확인하고 다시 시도해 주세요.');
    } finally {
      setRestoring(null);
    }
  }

  async function changePin(id: string, isPinned: boolean) {
    const account = auth.currentUser;
    if (!ready || account?.uid !== uid || !isDesktopMemoId(id) || pinWrites.current.has(id)) return;
    const assertAccount = () => {
      if (auth.currentUser !== account) throw new Error('로그인 계정이 변경되었습니다.');
    };
    pinWrites.current.add(id);
    setPendingPins(new Set(pinWrites.current));
    setActionFailure('');
    try {
      await ensureFirestorePersistence();
      assertAccount();
      const ref = doc(db, 'users', uid, 'stickyNotes', id);
      await runTransaction(db, async (transaction) => {
        assertAccount();
        const note = await transaction.get(ref);
        assertAccount();
        if (!note.exists() || note.data().isArchived === true) throw new Error('고정할 메모를 찾을 수 없습니다.');
        if ((note.data().isPinned === true) !== isPinned) {
          transaction.update(ref, { isPinned, updatedAt: serverTimestamp() });
        }
      });
    } catch {
      if (auth.currentUser === account) setActionFailure('고정 상태를 저장하지 못했어요. 다시 시도해 주세요.');
    } finally {
      pinWrites.current.delete(id);
      if (auth.currentUser === account) setPendingPins(new Set(pinWrites.current));
    }
  }

  useEffect(() => {
    function shortcuts(event: globalThis.KeyboardEvent) {
      if (event.isComposing || (!event.ctrlKey && !event.metaKey)) return;
      if (event.key.toLowerCase() === 'n' && (!chosen || (detached && openNote))) {
        event.preventDefault();
        newNote();
      }
      if (event.key.toLowerCase() === 'f') {
        if (searchInput.current || (detached && openList)) event.preventDefault();
        if (detached) openList?.();
        else searchInput.current?.focus();
      }
    }
    window.addEventListener('keydown', shortcuts);
    return () => window.removeEventListener('keydown', shortcuts);
  }, [chosen, detached, newNote, openList, openNote]);

  const selectedNote = chosen ? snapshot.notes.find(note => note.id === chosen.id) : undefined;
  const savedDraft = chosen ? drafts.get(chosen.id) : undefined;
  const canEdit = chosen && (savedDraft || selectedNote?.memoType !== 'checklist' && (selectedNote || chosen.creation && ready));

  if (chosen) {
    return (
      <main className={widgetClass} aria-label="메모 위젯">
        {canEdit ? (
          <MemoEditor
            key={chosen.id} uid={uid} selection={chosen} note={selectedNote} recovered={savedDraft}
            createDraft={() => startStickyNoteText(snapshot.notes)} connection={snapshot.status}
            onList={detached ? openList : closeEditor} inline={!detached} flushRequestId={flushRequestId}
          />
        ) : <>
          <header className={styles.heading}>
            <button className={styles.secondary} type="button" onClick={detached ? openList : closeEditor}>
              <ArrowLeft size={16} aria-hidden="true" /> 메모 목록
            </button>
          </header>
          {snapshot.status === 'error' ? loadFailure : <p className={styles.message} role="status">
            {ready ? '편집할 수 있는 메모가 없어요.' : '메모에 연결하는 중입니다.'}
          </p>}
        </>}
      </main>
    );
  }

  const hasArchived = snapshot.notes.some(note => note.isArchived);
  const visible = applyPinnedAndSort(snapshot.notes.filter(note => Boolean(note.isArchived) === showArchive), 'updated_desc');
  const unlistedDrafts = showArchive ? [] : [...drafts.values()]
    .filter(draft => !snapshot.notes.some(note => note.id === draft.id))
    .map<NotePreview>(draft => ({ id: draft.id, content: draft.content, color: draft.color ?? 'sun' }));
  const keywords = search.trim().toLocaleLowerCase('ko').split(/\s+/).filter(Boolean);
  const notes = [...unlistedDrafts, ...visible].filter(note => {
    const content = drafts.get(note.id)?.content ?? note.content;
    const checklist = note.checklistItems?.map(item => item.text).join(' ');
    const terms = [content, checklist, ...(note.tags ?? [])].join(' ').toLocaleLowerCase('ko');
    return keywords.every(word => terms.includes(word));
  });

  return (
    <main className={widgetClass} aria-label="메모 위젯">
      <header className={styles.heading}>
        <h1 data-memo-heading={showArchive ? 'archive' : 'list'}>{showArchive ? '보관함' : '메모'}</h1>
        <button className={styles.primary} type="button" ref={newButton} disabled={!ready}
          aria-keyshortcuts="Control+N" onClick={newNote}>
          <Plus size={17} aria-hidden="true" /> 새 메모
        </button>
        <label className={styles.search}>
          <Search size={16} aria-hidden="true" />
          <input ref={searchInput} type="search" aria-label="메모 검색" aria-keyshortcuts="Control+F"
            placeholder="메모 검색" value={search} onChange={event => setSearch(event.target.value)} />
        </label>
        {hasArchived || showArchive ? <button className={styles.secondary} type="button" aria-pressed={showArchive}
          onClick={() => { setSearch(''); setActionFailure(''); setShowArchive(value => !value); }}>
          {showArchive ? <ArrowLeft size={15} aria-hidden="true" /> : <Archive size={15} aria-hidden="true" />}
          {showArchive ? '전체 메모' : '보관함'}
        </button> : null}
      </header>
      {actionFailure ? <p className={styles.message} role="alert">{actionFailure}</p> : null}
      {snapshot.status === 'error' ? loadFailure : !ready ? <p className={styles.message} role="status">계정에서 메모를 불러오는 중입니다.</p> : null}
      {ready && !notes.length ? (
        <p className={styles.message} role="status">
          {keywords.length ? '검색 결과가 없어요.' : showArchive ? '보관한 메모가 없어요.' : '아직 메모가 없어요.'}
        </p>
      ) : null}
      <ul className={styles.notes} aria-label="메모 목록">
        {notes.map(note => {
          const draft = drafts.get(note.id);
          const { title, body } = splitMemo(draft?.content ?? note.content);
          const label = title.trim() || '제목 없는 메모';
          const checklist = note.memoType === 'checklist';
          const showPin = !showArchive && note.isPinned !== undefined && isDesktopMemoId(note.id);
          const items = note.checklistItems ?? [];
          return (
            <li key={note.id} className={styles.note} data-color={draft?.color ?? note.color}>
              <button className={styles.noteButton} type="button" aria-label={`${label} ${showArchive ? '복원' : '열기'}`}
                disabled={showArchive ? !ready || restoring !== null : checklist ? !openFullMemo : !ready && !draft} onClick={() => {
                  if (showArchive) void restore(note);
                  else if (checklist) openFullMemo?.();
                  else choose({ id: note.id, creation: !!draft && draft.previousContent === undefined });
                }}>
                <span className={styles.noteDetails}>
                  <strong className={styles.noteTitle}><span>{label}</span></strong>
                  {checklist ? (
                    <span className={styles.preview}>
                      <span data-widget-part="memo-checklist">{items.filter(item => item.isChecked).length}/{items.length} 완료 · </span>
                      메모장 전체에서 편집
                    </span>
                  ) : <span className={styles.preview} data-widget-part="memo-body">{body.trim() || '내용 없음'}</span>}
                  {draft ? <span className={styles.pending}>동기화 대기</span> : null}
                </span>
                {showArchive ? <span className={styles.restore}><ArchiveRestore size={15} aria-hidden="true" /> 복원</span> :
                  !checklist && openNote ? <ExternalLink size={14} aria-hidden="true" /> : null}
              </button>
              {showPin && <button type="button" className={styles.pin} data-widget-part="memo-pin"
                aria-label={`${label} 고정`} aria-pressed={note.isPinned === true} title={note.isPinned ? '고정 해제' : '상단 고정'}
                disabled={!ready || pendingPins.has(note.id)} onClick={() => void changePin(note.id, !note.isPinned)}>
                <Pin size={15} aria-hidden="true" />
              </button>}
            </li>
          );
        })}
      </ul>
    </main>
  );
}

function MemoEditor({ uid, selection, note, recovered, createDraft, connection, onList, inline, flushRequestId }: {
  uid: string;
  selection: Selection;
  note?: StickyNote;
  recovered?: Draft;
  createDraft: () => Draft;
  connection: Snapshot['status'];
  onList?: () => void;
  inline: boolean;
  flushRequestId?: string;
}) {
  const [draft, setDraft] = useState<Draft>(() => recovered ?? (note ? {
    id: note.id, content: note.content, previousContent: note.content, color: note.color, previousColor: note.color,
  } : { ...createDraft(), id: selection.id, color: 'sun' }));
  const [failure, setFailure] = useState('');
  const [saving, setSaving] = useState(false);
  const [composing, setComposing] = useState(false);
  const [confirmArchive, setConfirmArchive] = useState(false);
  const [archiving, setArchiving] = useState(false);
  const [archived, setArchived] = useState(false);
  const [showColors, setShowColors] = useState(false);
  const [durable, setDurable] = useState(true);
  const editor = useRef<HTMLTextAreaElement>(null);
  const draftRef = useRef(draft);
  const pendingSave = useRef<Promise<boolean> | null>(null);
  const connected = connection === 'ready';
  const changed = hasChanges(draft);
  const color = StickyNoteColorSchema.catch('sun').parse(draft.color);

  useEffect(() => { editor.current?.focus(); }, []);

  function edit(patch: Partial<Draft>) {
    const next = { ...draftRef.current, ...patch };
    draftRef.current = next;
    setDraft(next);
    setDurable(keepDraft(uid, next));
  }

  useEffect(() => {
    if (!note || note.isArchived || note.memoType === 'checklist') return;
    const current = draftRef.current;
    if (hasChanges(current) || pendingSave.current || (current.previousContent === note.content && current.previousColor === note.color)) return;
    const observed = { ...current, content: note.content, previousContent: note.content, color: note.color, previousColor: note.color };
    const task = window.setTimeout(() => {
      if (draftRef.current !== current || pendingSave.current) return;
      draftRef.current = observed;
      setDraft(observed);
    }, 0);
    return () => clearTimeout(task);
  }, [note]);

  function save(archive?: true): Promise<boolean> {
    if (pendingSave.current) return pendingSave.current;
    const writing = draftRef.current;
    if (!archive && !hasChanges(writing)) return Promise.resolve(true);
    if (!connected || composing || note?.isArchived) return Promise.resolve(false);
    setSaving(true);
    setArchiving(Boolean(archive));
    setFailure('');
    const request = saveStickyNoteText(uid, { ...writing, archive })
      .then(() => {
        const committed = { ...draftRef.current, previousContent: writing.content, previousColor: writing.color };
        draftRef.current = committed;
        setDraft(committed);
        setDurable(keepDraft(uid, committed));
        if (archive) setArchived(true);
        return true;
      }, error => {
        setFailure(error instanceof Error && error.name !== 'FirebaseError'
          ? error.message
          : '계정에 저장하지 못했어요. 연결을 확인하고 다시 시도해 주세요.');
        return false;
      })
      .finally(() => { pendingSave.current = null; setSaving(false); setArchiving(false); });
    pendingSave.current = request;
    return request;
  }

  const saveAfterPause = useEffectEvent(() => { void save(); });
  useEffect(() => {
    if (!changed || failure || saving || !connected || composing) return;
    const timer = window.setTimeout(() => saveAfterPause(), autosaveDelay);
    return () => clearTimeout(timer);
  }, [changed, composing, connected, draft, failure, saving]);

  async function flush() {
    while (hasChanges(draftRef.current)) {
      if (!await save()) return false;
    }
    return true;
  }

  const flushForHost = useEffectEvent((bridge: Bridge, requestId: string) => {
    void flush().then(ok => {
      if (ok || durable) bridge.postMessage({ type: 'workspace-memo-flushed', version: 1, requestId });
    });
  });
  useEffect(() => {
    const bridge = (window as Window & { chrome?: { webview?: Bridge } }).chrome?.webview;
    if (!bridge || !flushRequestId) return;
    const requestId = flushRequestId;
    function handleFlush(event: MessageEvent) {
      if (event.data?.type !== 'workspace-memo-flush' || event.data?.version !== 1 || event.data?.requestId !== requestId) return;
      if (bridge) flushForHost(bridge, requestId);
    }
    bridge.addEventListener('message', handleFlush);
    return () => bridge.removeEventListener('message', handleFlush);
  }, [flushRequestId]);

  function returnToList() {
    if (!inline) onList?.();
    else void flush().then(ok => { if (ok || durable) onList?.(); });
  }

  function handleEditorKeys(event: KeyboardEvent<HTMLTextAreaElement>) {
    if (event.nativeEvent.isComposing) return;
    if (event.key === 'Enter' && (event.ctrlKey || event.metaKey)) {
      event.preventDefault();
      void save();
    }
    if (event.key === 'Escape' && inline) {
      event.preventDefault();
      returnToList();
    }
  }

  if (archived || (note?.isArchived && !changed)) return <div className={styles.archived}>
    <p role="status">메모를 보관했어요.</p>
    <button className={styles.secondary} type="button" onClick={onList}>메모 목록</button>
  </div>;

  return (
    <section className={styles.composer} data-color={color} aria-label="메모 편집">
      <header className={styles.editorHeader}>
        {onList ? <button className={styles.secondary} type="button" onClick={returnToList}>
          <ArrowLeft size={15} aria-hidden="true" /> 목록
        </button> : null}
        <button className={styles.secondary} type="button" aria-expanded={showColors}
          onClick={() => setShowColors(value => !value)}>
          <span className={styles.currentColor} aria-hidden="true" /> 색상
        </button>
        {draft.previousContent !== undefined && !note?.isArchived ? (
          <button className={styles.icon} type="button" aria-label="메모 보관" disabled={changed || saving || !connected}
            onClick={() => setConfirmArchive(true)}><Archive size={16} aria-hidden="true" /></button>
        ) : null}
      </header>
      {showColors ? <div className={styles.palette} role="group" aria-label="메모 색상">
        {(Object.entries(colors) as [StickyNoteColor, string][]).map(([id, label]) => (
          <button className={styles.swatch} key={id} type="button" data-color={id} aria-label={label}
            aria-pressed={color === id} onClick={() => { setFailure(''); edit({ color: id }); editor.current?.focus(); }} />
        ))}
      </div> : null}
      {confirmArchive ? <div className={styles.message}>
        <p>이 메모를 보관함으로 옮길까요?</p>
        <div className={styles.actions}>
          <button className={styles.secondary} type="button" onClick={() => setConfirmArchive(false)}>취소</button>
          <button className={styles.primary} type="button" disabled={changed || saving || !connected}
            onClick={() => { setConfirmArchive(false); void save(true); }}>보관</button>
        </div>
      </div> : null}
      <textarea ref={editor} aria-label="메모 내용" value={draft.content} readOnly={confirmArchive || archiving}
        maxLength={Math.max(MAX_MEMO_LENGTH, draft.previousContent?.length ?? 0)}
        placeholder="첫 줄에 제목을 쓰고 아래에 내용을 적으세요."
        onCompositionStart={() => setComposing(true)} onCompositionEnd={() => setComposing(false)}
        onKeyDown={handleEditorKeys} onChange={event => { setFailure(''); edit({ content: event.target.value }); }} />
      <footer className={styles.statusBar}>
        <span role={failure ? 'alert' : 'status'}>
          {failure || (!durable && changed ? '이 기기에 임시 저장할 수 없어요.' :
            saving ? '저장 중…' : changed ? '자동 저장 대기' : draft.previousContent === undefined ? '입력하면 자동 저장' : '계정에 저장됨')}
        </span>
        {failure && connected && changed ? <button className={styles.secondary} type="button"
          onClick={() => void save()}><RefreshCw size={14} aria-hidden="true" /> 다시 저장</button> : null}
      </footer>
    </section>
  );
}
