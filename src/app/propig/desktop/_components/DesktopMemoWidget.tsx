'use client';

import { useCallback, useEffect, useEffectEvent, useRef, useState, type KeyboardEvent } from 'react';
import { Archive, ArchiveRestore, ArrowLeft, ExternalLink, Pin, Plus, RefreshCw, Search } from 'lucide-react';
import { doc, runTransaction, serverTimestamp } from 'firebase/firestore';
import { useAuth } from '@/contexts/AuthContext';
import { auth, db, ensureFirestorePersistence } from '@/firebase/config';
import { saveStickyNoteText, startStickyNoteText, subscribeMemoCategoryNames, subscribeStickyNotes, watchMemoGeneration } from '@/hooks/useStickyNotes';
import { recordGeuttunHeld } from '@/app/propig/_lib/deletedAccounts';
import { holdLocalValue, holdStorageKeys } from '@/app/propig/_lib/geuttunLocalData';
import { StickyNoteColorSchema, type StickyNote, type StickyNoteColor } from '@/types/stickyNote';
import { memoCategoryName, type MemoCategoryNames } from '@/utils/memoCategories';
import { MAX_MEMO_LENGTH, splitMemo } from '@/utils/smartMemo';
import { applyPinnedAndSort } from '@/utils/stickyNoteUtils';
import { cacheRemoteMemos, changeLocalMemo, hasLocalMemo, importLegacyMemoDrafts, memoJournalChanged, newLocalMemo,
  readLocalMemos, saveMemoConflictCopy, syncLocalMemos, type MemoRow } from './desktopMemoJournal';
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
type CloseResult = 'unchanged' | 'saved' | 'draft' | 'blocked';
type MemoSaveStatus = 'ok' | 'local' | 'attention';
const legacyStorage = { ok: 'ok', local: 'local-only', attention: 'needs-check' } as const;
const memoSaveWarnings = { local: '이 PC에만 저장됨', attention: '저장 확인 필요' } as const;

// A memo's colour is its category: the palette shows the names chosen on the memo screen (read only here).
const paletteOrder: StickyNoteColor[] = ['slate', 'sun', 'lime', 'sky', 'rose', 'violet'];
function useCategoryPalette(uid: string | null): [StickyNoteColor, string][] {
  const [names, setNames] = useState<MemoCategoryNames>({});
  useEffect(() => subscribeMemoCategoryNames(uid, setNames), [uid]);
  return paletteOrder.map(color => [color, memoCategoryName(color, names)]);
}
const paletteName = (palette: [StickyNoteColor, string][], color: StickyNoteColor) =>
  palette.find(([id]) => id === color)?.[1] ?? memoCategoryName(color, {});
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

function keepDraft(uid: string, draft: Draft, mayHaveLocalDraft: { current: boolean }) {
  try {
    const key = draftPrefix(uid) + draft.id;
    if (hasChanges(draft)) {
      const serialized = JSON.stringify(draft);
      localStorage.setItem(key, serialized);
      mayHaveLocalDraft.current = true;
      if (localStorage.getItem(key) !== serialized) return false;
    } else {
      localStorage.removeItem(key);
      if (localStorage.getItem(key) !== null) return false;
      mayHaveLocalDraft.current = false;
    }
    window.dispatchEvent(new Event(localDraftChanged));
    return true;
  } catch {
    return false;
  }
}

/**
 * A newer 그뚠 reset closed the editor of [draft].id: the input it had ([draft], read from the textarea, so an IME
 * composition and a draft that could not be written are included) goes to the reset's held copies, asked about like
 * the reset's own, never to the draft key (it would come back as a memo of the new generation). A draft written for the
 * memo meanwhile is held too. Returns whether the input is held.
 */
function holdResetInput(uid: string, resetAt: number, draft: Draft) {
  try {
    const key = draftPrefix(uid) + draft.id;
    holdStorageKeys(uid, resetAt, [key]);
    holdLocalValue(uid, resetAt, key, JSON.stringify(draft));
    recordGeuttunHeld(uid, resetAt, Date.now());
    window.dispatchEvent(new Event(localDraftChanged));
    return true;
  } catch {
    return false;
  }
}

/** Called by MemoWidgetAccount when a newer reset is learnt or applied while an editor is open (resetEditor). */
type ResetHandler = (resetAt: number) => void;

/**
 * The open editor's part of a reset (docs/memo-performance.md 0.1): it stops showing and saving the older text at once,
 * holds its input (holdResetInput) and closes; when the input cannot be held, it shows only a recovery panel (hold
 * again, copy the input) until the person closes it. [capture]: the input that needs keeping, or null.
 */
function useResetClose(register: ((handle: ResetHandler) => () => void) | undefined, uid: string, capture: () => Draft | null,
  onClosed: () => void) {
  const [unheld, setUnheld] = useState<{ draft: Draft; resetAt: number } | null>(null);
  const closed = useRef(false);
  const latest = useRef({ capture, onClosed });
  useEffect(() => { latest.current = { capture, onClosed }; });
  useEffect(() => {
    const handle: ResetHandler = resetAt => {
      if (closed.current) return;
      closed.current = true;
      const draft = latest.current.capture();
      if (!draft || holdResetInput(uid, resetAt, draft)) latest.current.onClosed();
      else setUnheld({ draft, resetAt });
    };
    return register?.(handle);
  }, [register, uid]);
  return { closed, unheld, setUnheld };
}

function ResetInputPanel({ uid, unheld, onHeld, onClose }: {
  uid: string; unheld: { draft: Draft; resetAt: number }; onHeld: () => void; onClose: () => void;
}) {
  const [message, setMessage] = useState('');
  const holdAgain = useRef<HTMLButtonElement>(null);
  useEffect(() => { holdAgain.current?.focus(); }, []);
  async function copy() {
    try { await navigator.clipboard.writeText(unheld.draft.content); setMessage('입력한 내용을 복사했어요.'); }
    catch { setMessage('복사하지 못했어요. 저장 공간을 확보한 뒤 다시 보관해 주세요.'); }
  }
  return <section className={styles.message} role="alert" aria-label="리셋 뒤 입력 보관">
    <p>그뚠 데이터가 지워져 편집 중이던 메모를 닫았어요. 입력하던 내용을 이 기기에 보관하지 못했어요.
      다시 보관하거나 복사한 뒤 닫아 주세요. 닫으면 이 입력은 남지 않아요.</p>
    <div className={styles.actions}>
      <button ref={holdAgain} className={styles.primary} type="button" data-reset-hold=""
        onClick={() => { if (holdResetInput(uid, unheld.resetAt, unheld.draft)) onHeld(); else setMessage('아직 보관하지 못했어요.'); }}>
        다시 보관</button>
      <button className={styles.secondary} type="button" data-reset-copy="" onClick={() => void copy()}>입력 복사</button>
      <button className={styles.secondary} type="button" data-reset-close="" onClick={onClose}>닫기</button>
    </div>
    {message && <p role="status">{message}</p>}
  </section>;
}

function memoBridge() {
  return (window as Window & { chrome?: { webview?: Bridge } }).chrome?.webview;
}

function useMemoHostCommands(uid: string, requestId: string | undefined, noteId: string,
  onFlush: (attemptId: string, reply: (status: CloseResult) => boolean) => void, onCancel: (attemptId: string) => void,
  onShowRecovery: () => void, local = false) {
  const flush = useEffectEvent(onFlush);
  const cancel = useEffectEvent(onCancel);
  const showRecovery = useEffectEvent(onShowRecovery);
  useEffect(() => {
    const bridge = memoBridge();
    if (!bridge || !requestId || window !== window.top) return;
    let active = true;
    const receive = ({ data }: MessageEvent) => {
      const account = auth.currentUser;
      if (!(account?.uid === uid || local && !account) || data?.version !== 1 || data.requestId !== requestId) return;
      if (data.type === 'workspace-memo-show-recovery') {
        // Older hosts identify the detached document by its unique requestId alone.
        if (!Object.hasOwn(data, 'noteId') || data.noteId === noteId) showRecovery();
        return;
      }
      // Installed Windows builds may still send the original request while the web app rolls forward.
      const legacy = data.type === 'workspace-memo-flush' && data.attemptId === undefined;
      const attemptId = legacy ? 'legacy' : data.attemptId;
      if (!legacy && (typeof attemptId !== 'string' || !/^[a-f0-9-]{36}$/i.test(attemptId))) return;
      if (data.type === 'workspace-memo-flush-cancel') cancel(attemptId);
      if (data.type === 'workspace-memo-flush') flush(attemptId, status => {
        if (!active || auth.currentUser !== account || legacy && status === 'blocked') return false;
        try {
          bridge.postMessage({ type: 'workspace-memo-flushed', version: 1, requestId, ...(!legacy && { attemptId, status }) });
          return true;
        } catch {
          return false;
        }
      });
    };
    bridge.addEventListener('message', receive);
    return () => {
      active = false;
      bridge.removeEventListener('message', receive);
    };
  }, [local, noteId, requestId, uid]);
}

function useMemoWindowState(uid: string, requestId: string | undefined, noteId: string,
  firstLine: string, composing: boolean, status: MemoSaveStatus, dirty: boolean, hasAccountCopy: boolean, local = false) {
  const title = firstLine.slice(0, 80).replace(/[\uD800-\uDBFF]$/, '');
  const shortTitle = Array.from(firstLine.replace(/\s+/gu, ' ')).slice(0, 32).join('');
  const lastReport = useRef<{
    requestId: string; noteId: string; title: string; status: MemoSaveStatus; hasAccountCopy: boolean;
  } | null>(null);
  useEffect(() => {
    const bridge = memoBridge();
    const account = auth.currentUser;
    if (!bridge || !requestId || !(account?.uid === uid || local && !account) || window !== window.top) return;
    let active = true;
    // DesktopSession announces the authenticated document in its parent effect.
    queueMicrotask(() => {
      if (!active || auth.currentUser !== account) return;
      const last = lastReport.current;
      const previous = last?.requestId === requestId && last.noteId === noteId ? last : null;
      const caption = composing ? previous?.title ?? '' : title;
      // Keep a known local copy visible through reconnection until the current edit is acknowledged.
      const storage = status === 'ok' && dirty && previous && previous.status !== 'ok' ? 'local' : status;
      if (previous?.title === caption && previous.status === storage && previous.hasAccountCopy === hasAccountCopy) return;
      const state = { requestId, noteId, title: caption, status: storage, hasAccountCopy };
      try {
        bridge.postMessage({ type: 'workspace-memo-state', version: 1, ...state });
        if (previous?.status !== storage) {
          bridge.postMessage({ type: 'workspace-memo-storage', version: 1, requestId, status: legacyStorage[storage] });
        }
        lastReport.current = state;
      } catch { /* The host may be closing this document. */ }
    });
    return () => { active = false; };
  }, [composing, dirty, hasAccountCopy, local, noteId, requestId, status, title, uid]);

  // Older hosts use a separate, shorter caption once an edit or IME composition settles.
  useEffect(() => {
    const bridge = memoBridge();
    const account = auth.currentUser;
    if (!bridge || !requestId || composing || !(account?.uid === uid || local && !account) || window !== window.top) return;
    const timer = window.setTimeout(() => {
      if (auth.currentUser !== account) return;
      try {
        bridge.postMessage({ type: 'workspace-memo-title', version: 1, requestId, title: shortTitle });
      } catch { /* The host may be closing this document. */ }
    }, 200);
    return () => window.clearTimeout(timer);
  }, [composing, local, requestId, shortTitle, uid]);
}

export default function DesktopMemoWidget(props: Props) {
  const { currentUser } = useAuth();
  return currentUser
    ? <MemoWidgetAccount key={currentUser.uid} uid={currentUser.uid} {...props} />
    : <div className={styles.message} role="status">ProPig 계정을 확인하는 중입니다.</div>;
}

export function LocalDesktopMemoWidget({ uid, authenticated, ...props }: Props & { uid: string | null; authenticated: boolean }) {
  return <MemoWidgetAccount key={uid === null ? 'guest' : 'account:' + uid} uid={uid ?? ''} localAuthenticated={authenticated} {...props} />;
}

function MemoWidgetAccount({ uid, localAuthenticated, detached, openNote, openList, openFullMemo, flushRequestId }: Props & { uid: string; localAuthenticated?: boolean }) {
  const local = localAuthenticated !== undefined;
  const [snapshot, setSnapshot] = useState<Snapshot>({ notes: [], status: 'loading' });
  const [rows, setRows] = useState<MemoRow[] | null>(null);
  const [journalError, setJournalError] = useState('');
  const [syncError, setSyncError] = useState('');
  const [loadAttempt, setLoadAttempt] = useState(0);
  const [drafts, setDrafts] = useState(() => local ? new Map<string, Draft>() : readDrafts(uid));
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
    if (!local) return;
    let active = true, queued = false;
    function refresh() {
      if (queued || !active) return;
      queued = true;
      queueMicrotask(() => {
        queued = false;
        if (!active) return;
        try { setRows(readLocalMemos(uid)); setJournalError(''); }
        catch { setJournalError('이 PC의 메모 저장소를 확인하지 못했어요.'); }
      });
    }
    window.addEventListener('storage', refresh);
    window.addEventListener(memoJournalChanged, refresh);
    void importLegacyMemoDrafts(uid).then(refresh, () => {
      if (active) setJournalError('이 PC의 메모를 복구하지 못했어요.');
    });
    return () => {
      active = false;
      window.removeEventListener('storage', refresh);
      window.removeEventListener(memoJournalChanged, refresh);
    };
  }, [local, uid, loadAttempt]);

  useEffect(() => {
    if (local && (!localAuthenticated || !uid)) return;
    let active = true;
    let unsubscribe: (() => void) | undefined;
    const fail = () => {
      if (active) setSnapshot(previous => ({ ...previous, status: 'error' }));
    };
    try {
      unsubscribe = subscribeStickyNotes(uid, (notes, fromCache) => {
        if (!active) return;
        setSnapshot({ notes, status: fromCache ? 'cached' : 'ready' });
        if (local && !fromCache) void cacheRemoteMemos(uid, notes, () => active && auth.currentUser?.uid === uid)
          .catch(() => { if (active) setJournalError('계정 메모를 이 PC에 저장하지 못했어요.'); });
      }, fail);
    } catch {
      queueMicrotask(fail);
    }
    return () => {
      active = false;
      unsubscribe?.();
    };
  }, [local, localAuthenticated, uid, loadAttempt]);

  // A newer 그뚠 reset learnt or applied (this tab or another): the list is filtered again by subscribeStickyNotes, and any
  // editor opened before it closes at once (docs/memo-performance.md 0.1): an existing memo is from before the reset, and
  // a new memo was started under the older generation too. Embedded editors close to the list; a detached editor
  // window shows that it was closed instead of the older text. What only this device had (drafts, journal rows) stays
  // where the reset keeps it (held, asked about).
  // The selection the reset closed (null: the list was showing), or undefined: nothing closed.
  const [resetClosed, setResetClosed] = useState<{ selection: Selection | null } | undefined>(undefined);
  const chosenRef = useRef<Selection | null>(null);
  // The open editor's handler (useResetClose): it reads its input before anything re-renders, holds it, then closes.
  const resetEditor = useRef<ResetHandler | null>(null);
  const registerResetEditor = useCallback((handle: ResetHandler) => {
    resetEditor.current = handle;
    return () => { if (resetEditor.current === handle) resetEditor.current = null; };
  }, []);
  const closeForReset = useCallback(() => {
    setResetClosed({ selection: chosenRef.current });
    setSelection(null);
  }, []);
  useEffect(() => {
    if (!uid) return;
    return watchMemoGeneration(uid, generation => {
      if (chosenRef.current && resetEditor.current && generation !== null) resetEditor.current(generation);
      else closeForReset();
    });
  }, [closeForReset, uid]);

  useEffect(() => {
    if (local) return;
    function refreshDrafts() { setDrafts(readDrafts(uid)); }
    window.addEventListener('storage', refreshDrafts);
    window.addEventListener(localDraftChanged, refreshDrafts);
    return () => {
      window.removeEventListener('storage', refreshDrafts);
      window.removeEventListener(localDraftChanged, refreshDrafts);
    };
  }, [local, uid]);

  const canSync = !!uid && !!localAuthenticated && snapshot.status === 'ready';
  const syncOwner = useRef(false);
  useEffect(() => {
    syncOwner.current = canSync;
    return () => { syncOwner.current = false; };
  }, [canSync, uid]);
  const replay = useCallback(async (retryId?: string) => {
    if (!canSync || !navigator.onLine || auth.currentUser?.uid !== uid) return;
    const account = auth.currentUser;
    try { await syncLocalMemos(uid, () => syncOwner.current && auth.currentUser === account && navigator.onLine, retryId); setSyncError(''); }
    catch { setSyncError('계정 동기화를 기다리고 있어요. 메모는 이 PC에 저장됩니다.'); }
  }, [canSync, uid]);
  useEffect(() => {
    if (!canSync || !rows?.some(row => row.pending && !row.conflict)) return;
    const run = () => { void replay(); };
    const timer = window.setTimeout(run, autosaveDelay);
    const retry = window.setInterval(run, 30_000);
    window.addEventListener('online', run);
    return () => { window.clearTimeout(timer); window.clearInterval(retry); window.removeEventListener('online', run); };
  }, [canSync, replay, rows]);

  const ready = local ? rows !== null : snapshot.status === 'ready';
  const source = local ? (rows ?? []).map(row => row.note) : snapshot.notes;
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
  const cachedNotice = snapshot.status === 'cached' ? <div className={styles.message}>
    <p role="status">{snapshot.notes.length
      ? '마지막으로 확인한 메모 목록을 표시하고 있어요.'
      : '계정의 메모 목록을 확인하지 못했어요.'}</p>
    <button className={styles.secondary} type="button" onClick={reload}>
      <RefreshCw size={15} aria-hidden="true" /> 다시 연결
    </button>
  </div> : null;
  const choose = useCallback((next: Selection) => {
    setResetClosed(undefined);
    returnFocus.current = document.activeElement instanceof HTMLElement ? document.activeElement : null;
    if (openNote && isDesktopMemoId(next.id)) openNote(next);
    else setSelection(next);
  }, [openNote]);
  const chosen = detached ?? selection;
  chosenRef.current = chosen;
  const resetNotice = resetClosed !== undefined ? <p className={styles.message} role="status">
    그뚠 데이터가 지워져 편집 중이던 메모를 닫았어요. 이 기기에만 있던 내용은 보관돼요.
  </p> : null;
  const newNote = useCallback(() => {
    if (ready) choose({ id: startStickyNoteText(local ? (rows ?? []).map(row => row.note) : snapshot.notes).id, creation: true });
  }, [choose, local, ready, rows, snapshot.notes]);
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
      if (local) {
        const row = rows?.find(item => item.note.id === note.id);
        if (row) await changeLocalMemo(uid, row.note, { isArchived: false });
      } else await saveStickyNoteText(uid, { id: note.id, content: note.content, previousContent: note.content, archive: false });
    } catch {
      setActionFailure('메모를 복원하지 못했어요. 연결을 확인하고 다시 시도해 주세요.');
    } finally {
      setRestoring(null);
    }
  }

  async function changePin(id: string, isPinned: boolean) {
    const account = auth.currentUser;
    if (!ready || !local && account?.uid !== uid || !isDesktopMemoId(id) || pinWrites.current.has(id)) return;
    const assertAccount = () => {
      if (auth.currentUser !== account) throw new Error('로그인 계정이 변경되었습니다.');
    };
    pinWrites.current.add(id);
    setPendingPins(new Set(pinWrites.current));
    setActionFailure('');
    try {
      if (local) {
        const row = rows?.find(item => item.note.id === id);
        if (row) await changeLocalMemo(uid, row.note, { isPinned });
        return;
      }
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

  const selectedNote = chosen ? source.find(note => note.id === chosen.id) : undefined;
  const savedDraft = chosen ? drafts.get(chosen.id) : undefined;
  if (detached && resetClosed?.selection === detached) return <main className={widgetClass} aria-label="메모 위젯">
    <header className={styles.heading}>
      <button className={styles.secondary} type="button" onClick={openList}>
        <ArrowLeft size={16} aria-hidden="true" /> 메모 목록
      </button>
    </header>
    {resetNotice}
  </main>;
  if (chosen) {
    if (local) return <main className={widgetClass} aria-label="메모 위젯">
      {ready ? <LocalMemoEditor key={chosen.id} uid={uid} selection={chosen} rows={rows ?? []}
        resetHandler={registerResetEditor} onResetClosed={closeForReset}
        requestId={detached ? flushRequestId : undefined} onList={detached ? openList : closeEditor}
        onCopySaved={id => { reload(); choose({ id, creation: false }); }}
        detached={!!detached} retryCloud={id => void replay(id)} authenticated={canSync} />
        : <div className={styles.message} role="status">{journalError || '이 PC의 메모를 여는 중입니다.'}
          {journalError && <button type="button" onClick={reload}>다시 열기</button>}</div>}
    </main>;
    return (
      <main className={widgetClass} aria-label="메모 위젯">
        <MemoSelection
          key={chosen.id} uid={uid} selection={chosen} note={selectedNote} recovered={savedDraft}
          createDraft={() => startStickyNoteText(snapshot.notes)} connection={snapshot.status}
          onList={detached ? openList : closeEditor} inline={!detached} flushRequestId={flushRequestId}
          resetHandler={registerResetEditor} onResetClosed={closeForReset}
          fallback={<>
            <header className={styles.heading}>
              <button className={styles.secondary} type="button" onClick={detached ? openList : closeEditor}>
                <ArrowLeft size={16} aria-hidden="true" /> 메모 목록
              </button>
            </header>
            {snapshot.status === 'error' ? loadFailure : cachedNotice ?? <p className={styles.message} role="status">
              {ready ? '편집할 수 있는 메모가 없어요.' : '메모에 연결하는 중입니다.'}
            </p>}
          </>}
        />
      </main>
    );
  }

  const hasArchived = source.some(note => note.isArchived);
  const visible = applyPinnedAndSort(source.filter(note => Boolean(note.isArchived) === showArchive), 'updated_desc');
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
        {resetNotice}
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
      {local ? <>
        {journalError && <div className={styles.message} role="alert">{journalError} <button type="button" onClick={reload}>다시 열기</button></div>}
        <p className={styles.localStatus} role="status">{!uid ? '이 PC의 게스트 메모' : syncError ||
          (!canSync ? '이 PC의 메모 · 연결 후 계정과 동기화' : rows?.some(row => row.pending) ? '이 PC에 저장됨 · 동기화 대기' : '계정 연결됨')}</p>
      </> : snapshot.status === 'error' ? loadFailure : cachedNotice}
      {!local && snapshot.status === 'loading' && <p className={styles.message} role="status">계정에서 메모를 불러오는 중입니다.</p>}
      {ready && !notes.length ? (
        <p className={styles.message} role="status">
          {keywords.length ? '검색 결과가 없어요.' : showArchive ? '보관한 메모가 없어요.' : '아직 메모가 없어요.'}
        </p>
      ) : null}
      <ul className={styles.notes} aria-label="메모 목록">
        {notes.map(note => {
          const draft = drafts.get(note.id);
          const { title } = splitMemo(draft?.content ?? note.content);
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
                  {/* Titles only (the first line); a checklist shows its progress beside the title. */}
                  <strong className={styles.noteTitle}><span>{label}</span>
                    {checklist && <small className={styles.count} data-widget-part="memo-checklist" title="메모장 전체에서 편집">
                      {items.filter(item => item.isChecked).length}/{items.length}</small>}
                  </strong>
                  {draft ? <span className={styles.pending}>{memoSaveWarnings.local}</span> : null}
                  {local && rows?.find(row => row.note.id === note.id)?.conflict &&
                    <span className={styles.pending}>이 PC의 변경 · 확인 필요</span>}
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

function LocalMemoEditor({ uid, selection, rows, requestId, onList, onCopySaved, detached, retryCloud, authenticated,
  resetHandler, onResetClosed }: {
  uid: string; selection: Selection; rows: MemoRow[]; requestId?: string; onList?: () => void; detached: boolean;
  onCopySaved: (id: string) => void; retryCloud: (id: string) => void; authenticated: boolean;
  resetHandler?: (handle: ResetHandler) => () => void; onResetClosed: () => void;
}) {
  const [target, setTarget] = useState(selection.id);
  const row = rows.find(item => item.note.id === target);
  const [note, setNote] = useState(() => row?.note ?? newLocalMemo(selection.id, startStickyNoteText(rows.map(item => item.note)).layout));
  const [failure, setFailure] = useState('');
  const [message, setMessage] = useState('');
  const [showRecovery, setShowRecovery] = useState(false);
  const [showColors, setShowColors] = useState(false);
  const palette = useCategoryPalette(uid || null);
  const [confirmArchive, setConfirmArchive] = useState(false);
  const [closing, setClosing] = useState(false);
  const [composing, setComposing] = useState(false);
  const [writing, setWriting] = useState(false);
  const editor = useRef<HTMLTextAreaElement>(null);
  const recoveryButton = useRef<HTMLButtonElement>(null);
  const buffer = useRef(note);
  const actualId = useRef(target);
  const existed = useRef(!!row);
  const recoveryId = useRef('');
  const work = useRef(Promise.resolve());
  const jobs = useRef(0);
  const baseBeforeFailure = useRef<StickyNote | null>(null);
  const revision = useRef(0);
  const active = useRef(false);
  const ime = useRef(false);
  const closeAttempt = useRef<string | null>(null);
  // A reset: what the textarea shows (a composition included) is kept unless this PC's journal already has exactly it.
  const reset = useResetClose(resetHandler, uid, () => {
    const content = editor.current?.value ?? buffer.current.content;
    const color = buffer.current.color;
    if (!existed.current && !content.trim()) return null;
    if (!ime.current && !jobs.current && !baseBeforeFailure.current && hasLocalMemo(uid, actualId.current, content, color)) return null;
    return { id: actualId.current, content, color,
      ...(existed.current && row ? { previousContent: row.note.content, previousColor: row.note.color } : {}) };
  }, onResetClosed);
  const missing = !row && !selection.creation && !existed.current;
  const title = note.content.split(/[\r\n\u0085\u2028\u2029]/, 1)[0].replace(/\p{Cc}+/gu, ' ').trim();
  const accountMatches = useCallback(() => !auth.currentUser || auth.currentUser.uid === uid, [uid]);
  const checkpoint = useCallback((number: number, durable: boolean) => {
    if (!requestId || !active.current || !accountMatches() || window !== window.top) return;
    try { memoBridge()?.postMessage({ type: 'workspace-memo-checkpoint', version: 1, requestId, noteId: selection.id, revision: number, durable }); }
    catch { /* A terminated renderer cannot establish a new checkpoint. */ }
  }, [accountMatches, requestId, selection.id]);
  const invalidate = useCallback(() => {
    const number = ++revision.current;
    checkpoint(number, false);
    return number;
  }, [checkpoint]);
  const prove = useCallback((number: number) => {
    const value = buffer.current;
    const kept = !ime.current && !jobs.current && !baseBeforeFailure.current && hasLocalMemo(uid, actualId.current, value.content, value.color);
    if (kept && actualId.current === selection.id && number === revision.current) checkpoint(number, true);
    return kept;
  }, [checkpoint, selection.id, uid]);

  useEffect(() => {
    active.current = true;
    const number = invalidate();
    prove(number);
    editor.current?.focus();
    return () => { active.current = false; };
  }, [invalidate, prove]);

  useEffect(() => {
    if (!row) return;
    existed.current = true;
    if (jobs.current || ime.current || baseBeforeFailure.current || closeAttempt.current) return;
    const current = buffer.current;
    if (current.content === row.note.content && current.color === row.note.color && current.id === row.note.id) return;
    const number = invalidate();
    buffer.current = row.note;
    const frame = window.requestAnimationFrame(() => {
      if (revision.current !== number) return;
      setNote(row.note);
      prove(number);
    });
    return () => window.cancelAnimationFrame(frame);
  }, [invalidate, prove, row]);

  useMemoWindowState(uid, requestId, selection.id, title, composing,
    failure || row?.conflict ? 'attention' : uid && row?.pending ? 'local' : 'ok', !!row?.pending, !!row?.base, true);

  function persist(patch: Partial<Pick<StickyNote, 'content' | 'color' | 'isArchived'>>) {
    if (!accountMatches() || closeAttempt.current || reset.closed.current) return work.current;
    const number = invalidate();
    const before = buffer.current;
    const next = { ...before, ...patch };
    buffer.current = next;
    setNote(next);
    setMessage('');
    if (!existed.current && !jobs.current && !next.content.trim()) return work.current;
    setWriting(true);
    jobs.current++;
    work.current = work.current.then(async () => {
      if (!accountMatches()) throw new Error('계정 연결을 확인해 주세요.');
      if (!recoveryId.current) recoveryId.current = crypto.randomUUID();
      const previous = { ...(baseBeforeFailure.current ?? before), id: actualId.current };
      const changes = baseBeforeFailure.current ? {
        ...(next.content !== previous.content && { content: next.content }),
        ...(next.color !== previous.color && { color: next.color }),
        ...(next.isArchived !== previous.isArchived && { isArchived: next.isArchived }),
      } : patch;
      const saved = await changeLocalMemo(uid, previous, changes, {
        creating: !existed.current && selection.creation, recoveryId: recoveryId.current,
      });
      existed.current = true;
      baseBeforeFailure.current = null;
      actualId.current = saved.note.id;
      if (active.current) {
        if (buffer.current === next) {
          buffer.current = saved.note;
          setNote(saved.note);
        }
        setTarget(saved.note.id);
        setFailure('');
        if (saved.recovery) setMessage('다른 창의 내용과 겹쳐 이 PC에 별도 사본을 저장했어요.');
      }
    }).catch(() => {
      baseBeforeFailure.current ??= before;
      if (active.current) { setFailure('이 PC에 저장하지 못했어요. 다시 저장하거나 내용을 복사해 주세요.'); setShowRecovery(true); }
    }).finally(() => {
      jobs.current--;
      if (!jobs.current && active.current) { setWriting(false); prove(number); }
    });
    return work.current;
  }

  async function preserve(): Promise<CloseResult> {
    if (ime.current || !accountMatches()) return 'blocked';
    await work.current;
    if (!active.current || ime.current || !accountMatches() || baseBeforeFailure.current) return 'blocked';
    if (!existed.current && !buffer.current.content.trim()) return 'unchanged';
    return prove(revision.current) ? 'draft' : 'blocked';
  }

  function unlock(attempt: string) {
    if (closeAttempt.current !== attempt) return;
    closeAttempt.current = null;
    setClosing(false);
  }
  useMemoHostCommands(uid, requestId, selection.id, (attempt, reply) => {
    if (reset.closed.current) { reply('blocked'); return; } // the reset panel keeps the window until it is closed
    if (closeAttempt.current) { if (closeAttempt.current !== attempt) reply('blocked'); return; }
    closeAttempt.current = attempt;
    setClosing(true);
    void preserve().then(status => {
      if (!active.current || closeAttempt.current !== attempt) return;
      const delivered = reply(status);
      if (status === 'blocked' || !delivered) {
        unlock(attempt);
        setMessage(ime.current ? '입력을 마친 뒤 다시 닫아 주세요.' : '닫기 전에 이 PC의 저장 상태를 확인해 주세요.');
        setShowRecovery(true);
      }
    });
  }, attempt => { unlock(attempt); setShowRecovery(true); }, () => {
    setShowRecovery(true);
    requestAnimationFrame(() => recoveryButton.current?.focus());
  }, true);

  async function retry() {
    if (ime.current || closeAttempt.current) return;
    if (baseBeforeFailure.current) await persist({});
    if (!baseBeforeFailure.current) {
      retryCloud(actualId.current);
      setMessage(uid ? '이 PC의 저장 상태를 확인했어요. 계정 연결 시 동기화합니다.' : '이 PC의 저장 상태를 확인했어요.');
    }
  }
  async function copy() {
    try { await navigator.clipboard.writeText(buffer.current.content); setMessage('메모 내용을 복사했어요.'); }
    catch { editor.current?.focus(); editor.current?.select(); setMessage('선택한 내용을 복사하려면 Ctrl+C를 누르세요.'); }
  }
  function back() {
    if (detached) { onList?.(); return; }
    void preserve().then(status => {
      if (status === 'blocked') { setShowRecovery(true); setMessage('목록으로 돌아가기 전에 메모를 저장하거나 복사해 주세요.'); }
      else onList?.();
    });
  }
  if (reset.unheld) return <ResetInputPanel uid={uid} unheld={reset.unheld} onHeld={onResetClosed} onClose={onResetClosed} />;
  if (missing || row?.note.memoType === 'checklist') return <div className={styles.message} role="status">
    <p>{missing ? '이 PC에 이 메모의 사본이 없습니다.' : '체크리스트는 메모장 전체에서 편집할 수 있어요.'}</p>
    {onList && <button type="button" className={styles.secondary} onClick={back}>메모 목록</button>}
  </div>;
  if (row?.note.isArchived && !baseBeforeFailure.current) return <div className={styles.archived}>
    <p role="status">메모를 보관했어요.</p>{onList && <button className={styles.secondary} type="button" onClick={back}>메모 목록</button>}
  </div>;
  return <section className={styles.composer} data-color={note.color} aria-label="메모 편집">
    <header className={styles.editorHeader}>
      {onList && <button className={styles.secondary} type="button" onClick={back}><ArrowLeft size={15} aria-hidden="true" /> 목록</button>}
      <button className={styles.secondary} type="button" aria-expanded={showColors} disabled={closing}
        data-widget-part={detached ? 'memo-editor-color' : undefined} onClick={() => setShowColors(!showColors)}>
        <span className={styles.currentColor} aria-hidden="true" /> 색상 · {paletteName(palette, note.color)}</button>
      {row && <button type="button" className={styles.icon} aria-label="메모 보관" disabled={closing || writing}
        onClick={() => setConfirmArchive(true)}><Archive size={16} aria-hidden="true" /></button>}
    </header>
    {showColors && <div className={styles.palette} role="group" aria-label="메모 색상" data-widget-part={detached ? 'memo-editor-color' : undefined}>
      {palette.map(([id, label]) => <button type="button" className={styles.swatch}
        key={id} data-color={id} aria-label={label} title={label} aria-pressed={note.color === id} disabled={closing}
        onClick={() => { void persist({ color: id }); editor.current?.focus(); }} />)}
    </div>}
    {confirmArchive && <div className={styles.message}><p>이 메모를 보관함으로 옮길까요?</p>
      <div className={styles.actions}><button className={styles.secondary} type="button" onClick={() => setConfirmArchive(false)}>취소</button>
        <button className={styles.primary} type="button" onClick={() => { setConfirmArchive(false); void persist({ isArchived: true }); }}>보관</button></div></div>}
    <textarea ref={editor} data-memo-editor="" aria-label="메모 내용" value={note.content} readOnly={closing || confirmArchive}
      maxLength={Math.max(MAX_MEMO_LENGTH, row?.base?.content.length ?? 0)} placeholder="첫 줄에 제목을 쓰고 아래에 내용을 적으세요."
      onBeforeInput={() => { invalidate(); }} onCompositionStart={() => { ime.current = true; invalidate(); setComposing(true); }}
      onCompositionEnd={event => { ime.current = false; setComposing(false); void persist({ content: event.currentTarget.value }); }}
      onChange={event => { void persist({ content: event.target.value }); }} onKeyDown={event => {
        if (event.nativeEvent.isComposing || ime.current) return;
        if ((event.ctrlKey || event.metaKey) && event.key === 'Enter') { event.preventDefault(); void retry(); }
        if (!detached && event.key === 'Escape') { event.preventDefault(); back(); }
      }} />
    <footer className={styles.statusBar}><span role="status" data-widget-part={detached ? 'memo-editor-status' : undefined}>
      {closing ? '닫기 전에 저장을 확인하는 중…' : writing ? '이 PC에 저장 중…' : failure ? '저장 확인 필요' :
        row?.conflict ? '이 PC의 변경 · 확인 필요' : !row ? '입력하면 이 PC에 저장' : !uid ? '이 PC에 저장됨' :
          row.pending ? '이 PC에 저장됨 · 계정 동기화 대기' : authenticated ? '이 PC와 계정에 저장됨' : '이 PC에 저장됨'}
    </span></footer>
    {(showRecovery || failure || row?.conflict || message) && <div className={styles.statusBar} role="region" aria-label="메모 저장 복구">
      <span role="status">{failure || message || (row?.conflict ? '다른 곳의 변경을 보호했습니다. 현재 내용은 이 PC에 있습니다.' : '이 PC의 저장 상태를 확인할 수 있어요.')}</span>
      <button type="button" ref={recoveryButton} className={styles.secondary} disabled={closing || writing} onClick={() => void retry()}>다시 저장</button>
      {row?.conflict && <button type="button" className={styles.secondary} disabled={closing || writing} onClick={() => {
        void saveMemoConflictCopy(uid, actualId.current).then(id => {
          actualId.current = selection.id;
          setTarget(selection.id);
          setShowRecovery(false);
          onCopySaved(id);
        }, () => setMessage('사본을 저장하지 못했어요. 내용을 복사해 주세요.'));
      }}>새 메모로 저장</button>}
      <button type="button" className={styles.secondary} onClick={() => void copy()}>내용 복사</button></div>}
  </section>;
}

type EditorProps = {
  uid: string;
  selection: Selection;
  note?: StickyNote;
  recovered?: Draft;
  createDraft: () => Draft;
  connection: Snapshot['status'];
  onList?: () => void;
  inline: boolean;
  flushRequestId?: string;
  resetHandler?: (handle: ResetHandler) => () => void;
  onResetClosed: () => void;
};

function MemoSelection({ fallback, ...props }: EditorProps & { fallback: React.ReactNode }) {
  const { selection, note, recovered, connection } = props;
  const available = !!(recovered || note?.memoType !== 'checklist' && (note || selection.creation && connection === 'ready'));
  const [opened, setOpened] = useState(available);
  const [emptyClose, setEmptyClose] = useState<string | null>(null);
  const hasEditor = opened || available && !emptyClose;
  const fallbackPanel = useRef<HTMLDivElement>(null);
  useMemoHostCommands(props.uid, hasEditor || props.inline ? undefined : props.flushRequestId, selection.id, (attemptId, reply) => {
    if (emptyClose === attemptId) return;
    if (reply('unchanged')) setEmptyClose(attemptId);
  }, attemptId => setEmptyClose(current => current === attemptId ? null : current), () => fallbackPanel.current?.focus());
  // Keep the active editor mounted if the note disappears or the connection goes offline.
  if (!opened && hasEditor) setOpened(true);
  return hasEditor ? <MemoEditor {...props} /> : <div ref={fallbackPanel} tabIndex={-1}>{fallback}</div>;
}

function MemoEditor({ uid, selection, note, recovered, createDraft, connection, onList, inline, flushRequestId, resetHandler,
  onResetClosed }: EditorProps) {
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
  const palette = useCategoryPalette(uid);
  const [durable, setDurable] = useState(true);
  const [closing, setClosing] = useState(false);
  const [recovery, setRecovery] = useState('');
  const [needsConfirmation, setNeedsConfirmation] = useState(false);
  const [localOnly, setLocalOnly] = useState(!!recovered);
  const [recoveryRequest, setRecoveryRequest] = useState(0);
  const retryButton = useRef<HTMLButtonElement>(null);
  const copyButton = useRef<HTMLButtonElement>(null);
  const editor = useRef<HTMLTextAreaElement>(null);
  const draftRef = useRef(draft);
  const mayHaveLocalDraft = useRef(!!recovered);
  const pendingSave = useRef<Promise<boolean> | null>(null);
  const closeAttempt = useRef<string | null>(null);
  const composingNow = useRef(false);
  const mounted = useRef(false);
  // A reset: what the textarea shows (a composition included), when it differs from the memo as opened.
  const reset = useResetClose(resetHandler, uid, () => {
    const value = { ...draftRef.current, content: editor.current?.value ?? draftRef.current.content };
    return hasChanges(value) ? value : null;
  }, onResetClosed);
  const connected = connection === 'ready';
  const changed = hasChanges(draft);
  const color = StickyNoteColorSchema.catch('sun').parse(draft.color);
  const firstLine = draft.content.split(/[\r\n\u0085\u2028\u2029]/, 1)[0].replace(/\p{Cc}+/gu, ' ').trim();
  const status: MemoSaveStatus = needsConfirmation || !durable ? 'attention'
    : changed && (!connected || localOnly || note?.isArchived) ? 'local' : 'ok';
  if (changed && status !== 'ok' && !localOnly) setLocalOnly(true);
  const hostRequest = inline ? undefined : flushRequestId;
  useMemoWindowState(uid, hostRequest, selection.id, firstLine, composing, status, changed, !!note || draft.previousContent !== undefined);

  useEffect(() => {
    if (recoveryRequest) (retryButton.current?.disabled ? copyButton : retryButton).current?.focus();
  }, [recoveryRequest]);

  useEffect(() => {
    mounted.current = true;
    editor.current?.focus();
    return () => { mounted.current = false; };
  }, []);

  function persist(value: Draft) {
    if (reset.closed.current) return false;
    const kept = keepDraft(uid, value, mayHaveLocalDraft);
    const changed = hasChanges(value);
    const preserved = kept || (!changed && !mayHaveLocalDraft.current);
    setDurable(preserved);
    if (changed && !connected) setLocalOnly(true);
    if (!changed && preserved) {
      setLocalOnly(false);
      setNeedsConfirmation(false);
    }
    return kept;
  }

  function edit(patch: Partial<Draft>) {
    if (closeAttempt.current || reset.closed.current) return;
    const next = { ...draftRef.current, ...patch };
    draftRef.current = next;
    setDraft(next);
    persist(next);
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
    const account = auth.currentUser;
    if (!connected || composingNow.current || note?.isArchived || account?.uid !== uid || reset.closed.current) return Promise.resolve(false);
    setSaving(true);
    setArchiving(Boolean(archive));
    setFailure('');
    const request = saveStickyNoteText(uid, { ...writing, archive })
      .then(() => {
        if (!mounted.current || auth.currentUser !== account) return false;
        const committed = { ...draftRef.current, previousContent: writing.content, previousColor: writing.color };
        draftRef.current = committed;
        setDraft(committed);
        persist(committed);
        if (archive) setArchived(true);
        return true;
      }, error => {
        if (!mounted.current || auth.currentUser !== account) return false;
        setLocalOnly(true);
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

  async function preserve(attemptId?: string): Promise<CloseResult> {
    if (composingNow.current) return 'blocked';
    const account = auth.currentUser;
    const current = () => mounted.current && account?.uid === uid && auth.currentUser === account &&
      (attemptId === undefined || closeAttempt.current === attemptId);
    if (!hasChanges(draftRef.current) && pendingSave.current) {
      // An older write may commit just after the editor was reverted.
      await pendingSave.current;
    }
    if (!current()) return 'blocked';
    if (!hasChanges(draftRef.current)) return !mayHaveLocalDraft.current || persist(draftRef.current) ? 'unchanged' : 'blocked';
    while (current()) {
      if (persist(draftRef.current)) {
        void save();
        return 'draft';
      }
      if (!await save() || !current()) return 'blocked';
      if (!hasChanges(draftRef.current)) return 'saved';
    }
    return 'blocked';
  }

  function unlock(attemptId: string) {
    if (closeAttempt.current !== attemptId) return;
    closeAttempt.current = null;
    setClosing(false);
  }

  useMemoHostCommands(uid, hostRequest, selection.id, (attemptId, reply) => {
    if (reset.closed.current) { reply('blocked'); return; } // the reset panel keeps the window until it is closed
    if (closeAttempt.current) {
      if (closeAttempt.current !== attemptId) reply('blocked');
      return;
    }
    if (composingNow.current) {
      setNeedsConfirmation(true);
      setRecovery('입력을 마친 뒤 다시 닫아 주세요.');
      reply('blocked');
      return;
    }
    closeAttempt.current = attemptId;
    setClosing(true);
    void preserve(attemptId).then(status => {
      if (!mounted.current || closeAttempt.current !== attemptId) return;
      const delivered = reply(status);
      if (status === 'blocked') {
        setNeedsConfirmation(true);
        unlock(attemptId);
        setRecovery('메모를 저장하지 못했어요. 다시 저장하거나 내용을 복사해 주세요.');
      } else if (!delivered) {
        setNeedsConfirmation(true);
        unlock(attemptId);
        setRecovery('저장 결과를 창에 알리지 못했어요. 다시 닫아 주세요.');
      }
    });
  }, attemptId => {
    if (closeAttempt.current !== attemptId) return;
    setNeedsConfirmation(true);
    unlock(attemptId);
    setRecovery('메모 저장을 확인하지 못했어요. 다시 저장하거나 내용을 복사해 주세요.');
  }, () => {
    if (closeAttempt.current) return;
    setRecovery('');
    setRecoveryRequest(current => current + 1);
  });

  function returnToList() {
    if (!inline) onList?.();
    else void preserve().then(status => { if (status !== 'blocked') onList?.(); });
  }

  async function retrySave() {
    const account = auth.currentUser;
    if (account?.uid !== uid || composingNow.current || closeAttempt.current) return;
    setRecovery('');
    const writing = draftRef.current;
    // Retry local durability before waiting for the account so the current text remains recoverable.
    if (hasChanges(writing) || mayHaveLocalDraft.current) persist(writing);
    await save();
    if (!mounted.current || auth.currentUser !== account) return;
    const current = draftRef.current;
    const dirty = hasChanges(current);
    const kept = !(dirty || mayHaveLocalDraft.current) || persist(current);
    setNeedsConfirmation(!kept);
    if (dirty && kept) setLocalOnly(true);
    setRecovery(!kept ? '이 PC의 임시 저장을 확인하지 못했어요. 내용을 복사해 주세요.'
      : dirty ? '이 기기에 임시 저장했어요.'
      : current.previousContent === undefined ? '아직 작성한 내용이 없어요.' : '계정에 저장했어요.');
  }

  async function copyMemo() {
    const account = auth.currentUser;
    if (account?.uid !== uid) return;
    try {
      await navigator.clipboard.writeText(draftRef.current.content);
      if (mounted.current && auth.currentUser === account) setRecovery('메모 내용을 복사했어요.');
    } catch {
      if (!mounted.current || auth.currentUser !== account) return;
      editor.current?.focus();
      editor.current?.select();
      setRecovery('선택한 내용을 복사하려면 Ctrl+C를 눌러 주세요.');
    }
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

  if (reset.unheld) return <ResetInputPanel uid={uid} unheld={reset.unheld} onHeld={onResetClosed} onClose={onResetClosed} />;
  if (archived || (note?.isArchived && !changed)) return <div className={styles.archived}>
    <p role="status">메모를 보관했어요.</p>
    <button className={styles.secondary} type="button" onClick={onList}>메모 목록</button>
  </div>;

  const recoveryDetail = recovery || (recoveryRequest > 0 && (
    !durable ? '이 PC의 임시 저장을 확인하지 못했어요. 다시 저장하거나 내용을 복사해 주세요.' :
    needsConfirmation ? '저장 상태를 다시 확인하거나 메모 내용을 복사할 수 있어요.' :
    changed ? '이 PC에 임시 저장했어요. 계정에 저장하려면 연결을 확인한 뒤 다시 저장해 주세요.' :
    draft.previousContent === undefined ? '아직 작성한 내용이 없어요.' : '계정에 저장했어요.'
  ));
  const warning = status === 'ok' ? null : memoSaveWarnings[status];
  const errorDetail = failure || (!durable && changed ? '이 기기에 임시 저장할 수 없어요.' : '');

  return (
    <section className={styles.composer} data-color={color} aria-label="메모 편집">
      <header className={styles.editorHeader}>
        {onList ? <button className={styles.secondary} type="button" onClick={returnToList}>
          <ArrowLeft size={15} aria-hidden="true" /> 목록
        </button> : null}
        <button className={styles.secondary} type="button" aria-expanded={showColors} disabled={closing}
          data-widget-part={inline ? undefined : 'memo-editor-color'} onClick={() => setShowColors(value => !value)}>
          <span className={styles.currentColor} aria-hidden="true" /> 색상 · {paletteName(palette, color)}
        </button>
        {draft.previousContent !== undefined && !note?.isArchived ? (
          <button className={styles.icon} type="button" aria-label="메모 보관" disabled={closing || changed || saving || !connected}
            onClick={() => setConfirmArchive(true)}><Archive size={16} aria-hidden="true" /></button>
        ) : null}
      </header>
      {showColors ? <div className={styles.palette} role="group" aria-label="메모 색상"
        data-widget-part={inline ? undefined : 'memo-editor-color'}>
        {palette.map(([id, label]) => (
          <button className={styles.swatch} key={id} type="button" data-color={id} aria-label={label} title={label}
            aria-pressed={color === id} disabled={closing}
            onClick={() => { setFailure(''); edit({ color: id }); editor.current?.focus(); }} />
        ))}
      </div> : null}
      {confirmArchive ? <div className={styles.message}>
        <p>이 메모를 보관함으로 옮길까요?</p>
        <div className={styles.actions}>
          <button className={styles.secondary} type="button" onClick={() => setConfirmArchive(false)}>취소</button>
          <button className={styles.primary} type="button" disabled={closing || changed || saving || !connected}
            onClick={() => { setConfirmArchive(false); void save(true); }}>보관</button>
        </div>
      </div> : null}
      <textarea ref={editor} data-memo-editor="" aria-label="메모 내용" value={draft.content} readOnly={closing || confirmArchive || archiving}
        maxLength={Math.max(MAX_MEMO_LENGTH, draft.previousContent?.length ?? 0)}
        placeholder="첫 줄에 제목을 쓰고 아래에 내용을 적으세요."
        onCompositionStart={() => { composingNow.current = true; setComposing(true); }}
        onCompositionEnd={() => { composingNow.current = false; setComposing(false); }}
        onKeyDown={handleEditorKeys} onChange={event => { setFailure(''); edit({ content: event.target.value }); }} />
      {(!warning || closing) && <footer className={styles.statusBar}>
        <span role={failure ? 'alert' : 'status'}
          data-widget-part={inline || failure || !durable || closing ? undefined : 'memo-editor-status'}>
          {closing ? '닫기 전에 저장을 확인하는 중…' : errorDetail || (
            saving ? '저장 중…' : changed ? '자동 저장 대기' : draft.previousContent === undefined ? '입력하면 자동 저장' : '계정에 저장됨')}
        </span>
      </footer>}
      {(warning || recoveryDetail || changed && failure) && <div className={styles.statusBar} role="region" aria-label="메모 저장 복구">
        {warning && <strong role="status">{warning}</strong>}
        {warning && errorDetail && <span role="alert">{errorDetail}</span>}
        {recoveryDetail && <span role="status">{recoveryDetail}</span>}
        <button ref={retryButton} className={styles.secondary} type="button" disabled={closing || saving}
          onClick={() => void retrySave()}><RefreshCw size={14} aria-hidden="true" /> 다시 저장</button>
        <button ref={copyButton} className={styles.secondary} type="button" onClick={() => void copyMemo()}>내용 복사</button>
      </div>}
    </section>
  );
}
