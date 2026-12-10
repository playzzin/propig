'use client';

import { useEffect, useMemo, useRef, useState, type KeyboardEvent as ReactKeyboardEvent } from 'react';
import { Bell, Check, CheckSquare, FileText, ListChecks, Pencil, Pin, Plus, RotateCcw, Search, SlidersHorizontal, Trash2, X } from 'lucide-react';
import { toast } from 'sonner';
import { z } from 'zod';
import { useAuth } from '@/contexts/AuthContext';
import { useStickyNotes } from '@/hooks/useStickyNotes';
import type { StickyNote, StickyNoteColor } from '@/types/stickyNote';
import { createId, uniqueTags } from '@/utils/stickyNoteUtils';
import { filterSmartMemos, isReminderDue, MAX_MEMO_LENGTH, splitMemo, type SmartMemoSort } from '@/utils/smartMemo';
import {
  MEMO_CATEGORY_COLORS, MEMO_CATEGORY_DEFAULT_NAMES, MEMO_CATEGORY_NAME_MAX, MEMO_CATEGORY_ORDER, memoCategoryName, memoTitle,
  type MemoCategoryNames,
} from '@/utils/memoCategories';
import SmartMemoEditor from './SmartMemoEditor';
import * as S from './SmartMemo.styles';

// `categories` is the earlier tag list, kept so an older copy of this page reads the same preferences.
const Preferences = z.object({ sort: z.enum(['updated_desc', 'created_desc', 'title_asc']).default('updated_desc'), categories: z.array(z.string().max(40)).default([]) });
type ColorFilter = 'all' | StickyNoteColor;

export default function SmartMemoWorkspace() {
  const { currentUser, loading } = useAuth();
  // Until Auth's first notice (docs/memo-performance.md 4.1) only the frame shows, with a loading line: no memo,
  // category or reminder of any account (the guest's copy included) appears before that. Reading and writing follow
  // Auth exactly as before (useStickyNotes); this only keeps the screen from showing anything earlier.
  const pending = !currentUser && loading;
  return <MemoSession key={currentUser?.uid ?? (pending ? 'pending' : 'anonymous')} owner={currentUser?.uid ?? 'anonymous'} pending={pending} />;
}

const NO_MEMOS: StickyNote[] = [];

function MemoSession({ owner, pending }: { owner: string; pending: boolean }) {
  const memos = useStickyNotes();
  const { storageError, createNote, updateNote, deleteNote, restoreNote, flushNote, categoryNames, renameCategories } = memos;
  const inactive = pending;
  const notes = inactive ? NO_MEMOS : memos.notes;
  const [activeId, setActiveId] = useState<string | null>(null);
  const [mobileEditing, setMobileEditing] = useState(false);
  const [search, setSearch] = useState('');
  const [tag, setTag] = useState('');
  const [type, setType] = useState('all');
  const [color, setColor] = useState<ColorFilter>('all');
  const [pinned, setPinned] = useState(false);
  const [sort, setSort] = useState<SmartMemoSort>('updated_desc');
  const [selecting, setSelecting] = useState(false);
  const [selected, setSelected] = useState<Set<string>>(new Set());
  const [undo, setUndo] = useState<StickyNote[]>([]);
  const [legacyCategories, setLegacyCategories] = useState<string[]>([]);
  const [optionsOpen, setOptionsOpen] = useState(false);
  const [editingCategories, setEditingCategories] = useState(false);
  const [now, setNow] = useState(() => Date.now());
  const searchRef = useRef<HTMLInputElement>(null);
  const prefsKey = `propig-smart-memo:v1:${owner}`;
  const [preferencesLoaded, setPreferencesLoaded] = useState(false);
  useEffect(() => {
    const task = window.setTimeout(() => {
      try {
        const parsed = Preferences.safeParse(JSON.parse(localStorage.getItem(prefsKey) ?? '{}'));
        if (parsed.success) { setSort(parsed.data.sort); setLegacyCategories(parsed.data.categories); }
      } catch { /* Optional view preferences do not block editing. */ }
      setPreferencesLoaded(true);
      const memoId = new URLSearchParams(window.location.search).get('memoId');
      if (memoId) { setActiveId(memoId); setMobileEditing(true); }
    }, 0);
    return () => clearTimeout(task);
  }, [prefsKey]);
  useEffect(() => {
    const openMemo = () => {
      const id = new URLSearchParams(window.location.search).get('memoId');
      if (id) { setActiveId(id); setMobileEditing(true); setSearch(''); setTag(''); setType('all'); setColor('all'); setPinned(false); }
    };
    window.addEventListener('propig:open-memo', openMemo);
    window.addEventListener('popstate', openMemo);
    return () => { window.removeEventListener('propig:open-memo', openMemo); window.removeEventListener('popstate', openMemo); };
  }, []);
  useEffect(() => {
    if (!preferencesLoaded || pending) return;
    try { localStorage.setItem(prefsKey, JSON.stringify({ sort, categories: legacyCategories })); } catch { /* Notes have their own visible storage error. */ }
  }, [legacyCategories, sort, prefsKey, preferencesLoaded, pending]);
  useEffect(() => {
    const timer = window.setInterval(() => setNow(Date.now()), 30_000);
    return () => clearInterval(timer);
  }, []);
  const tags = useMemo(() => inactive ? [] : uniqueTags(notes.flatMap(note => note.tags)).sort((a, b) => a.localeCompare(b, 'ko')), [notes, inactive]);
  const counts = useMemo(() => {
    const result = Object.fromEntries(MEMO_CATEGORY_ORDER.map(key => [key, 0])) as Record<StickyNoteColor, number>;
    notes.forEach(note => { result[note.color] += 1; });
    return result;
  }, [notes]);
  const visible = useMemo(() => filterSmartMemos(notes, search, tag, type, pinned, sort).filter(note => color === 'all' || note.color === color), [notes, search, tag, type, pinned, sort, color]);
  const activeNote = notes.find(note => note.id === activeId) ?? null;
  const due = notes.filter(note => isReminderDue(note, now));
  const selectedNotes = selecting ? notes.filter(note => selected.has(note.id)) : [];
  const filtered = !!search || !!tag || type !== 'all' || color !== 'all' || pinned;
  const resetFilters = () => { setSearch(''); setTag(''); setType('all'); setColor('all'); setPinned(false); };
  const selectNote = (id: string) => { setActiveId(id); setMobileEditing(true); };
  /** A new memo lands in the category being looked at, and the cursor goes straight to its first line. */
  const create = (memoType: 'text' | 'checklist' = 'text', content = '') => {
    if (inactive) return;
    const id = createNote();
    updateNote(id, { content, memoType, ...(memoType === 'checklist' ? { checklistItems: [] } : {}), ...(color !== 'all' ? { color } : {}), tags: tag ? [tag] : [] });
    const keepColor = color;
    resetFilters(); setColor(keepColor); selectNote(id);
    requestAnimationFrame(() => {
      const field = document.querySelector<HTMLInputElement | HTMLTextAreaElement>(memoType === 'checklist' ? '[aria-label="메모 제목"]' : '[aria-label="메모 내용"]');
      field?.focus();
      if (field && content) field.setSelectionRange(content.length, content.length);
    });
  };
  const createRef = useRef(create);
  useEffect(() => { createRef.current = create; });
  useEffect(() => {
    const keydown = (event: KeyboardEvent) => {
      if (event.isComposing || event.defaultPrevented || !(event.ctrlKey || event.metaKey)) return;
      if (event.key.toLowerCase() === 'k') { event.preventDefault(); searchRef.current?.focus(); return; }
      if (event.key.toLowerCase() === 'n' && !(event.target instanceof HTMLInputElement) && !(event.target instanceof HTMLTextAreaElement)) {
        event.preventDefault(); createRef.current();
      }
    };
    window.addEventListener('keydown', keydown);
    return () => window.removeEventListener('keydown', keydown);
  }, []);
  const remove = (targets: StickyNote[]) => {
    setUndo(targets); targets.forEach(note => deleteNote(note.id));
    setSelected(new Set()); setMobileEditing(false);
    if (targets.some(note => note.id === activeId)) setActiveId(null);
  };
  const duplicate = (note: StickyNote) => {
    const id = createNote();
    const { title, body } = splitMemo(note.content);
    const content = `${title} (사본)\n${body}`;
    updateNote(id, { content: content.length <= MAX_MEMO_LENGTH ? content : note.content, tags: [...note.tags], color: note.color,
      memoType: note.memoType ?? 'text', checklistItems: (note.checklistItems ?? []).map(item => ({ ...item, id: createId(), comments: item.comments.map(entry => ({ ...entry, id: createId() })) })),
      priority: note.priority ?? 'medium', isPinned: false, reminderAt: null });
    resetFilters(); selectNote(id); toast.success('메모를 복제했습니다.');
  };
  const stopSelecting = () => { setSelecting(false); setSelected(new Set()); };
  const searchKey = (event: ReactKeyboardEvent<HTMLInputElement>) => {
    if (event.key !== 'Enter' || event.nativeEvent.isComposing || event.keyCode === 229) return;
    event.preventDefault();
    if (visible.length) selectNote(visible[0].id);
    else if (search.trim()) create('text', search.trim().slice(0, MAX_MEMO_LENGTH));
  };
  /** Up and down move between memo titles, as in a file list. */
  const listKey = (event: ReactKeyboardEvent<HTMLDivElement>) => {
    if (event.key !== 'ArrowDown' && event.key !== 'ArrowUp') return;
    const rows = Array.from(event.currentTarget.querySelectorAll<HTMLButtonElement>('[data-memo-open]'));
    const index = rows.indexOf(document.activeElement as HTMLButtonElement);
    if (index < 0) return;
    event.preventDefault();
    rows[Math.max(0, Math.min(rows.length - 1, index + (event.key === 'ArrowDown' ? 1 : -1)))]?.focus();
  };

  // Inactive (no focus, no clicks) until Auth's first notice.
  return <S.Workspace aria-label="스마트 메모장" data-basic-memo-workspace $editing={mobileEditing && !!activeNote} inert={inactive} aria-busy={pending}>
    <S.Toolbar data-memo-controls>
      <S.Button $primary type="button" onClick={() => create()} title="새 메모 (Ctrl/⌘ + N)"><Plus size={16} />새 메모</S.Button>
      <S.Search><Search size={15} aria-hidden="true" />
        <input ref={searchRef} type="search" value={search} onChange={event => setSearch(event.target.value)} onKeyDown={searchKey}
          placeholder="검색" title="메모 검색 (Ctrl/⌘ + K) · 결과가 없으면 Enter로 새 메모" aria-label="메모 검색" />
      </S.Search>
      <S.IconButton type="button" aria-label="체크리스트 만들기" title="체크리스트 만들기" onClick={() => create('checklist')}><ListChecks size={17} /></S.IconButton>
      <S.IconButton type="button" aria-label="목록 옵션" title="정렬·필터·여러 개 선택" aria-expanded={optionsOpen} onClick={() => setOptionsOpen(!optionsOpen)}><SlidersHorizontal size={17} /></S.IconButton>
    </S.Toolbar>
    {optionsOpen && <S.Options data-memo-controls aria-label="목록 옵션">
      <select value={sort} onChange={event => setSort(event.target.value as SmartMemoSort)} aria-label="메모 정렬"><option value="updated_desc">최근 수정순</option><option value="created_desc">최근 생성순</option><option value="title_asc">제목순</option></select>
      <select aria-label="메모 유형 필터" value={type} onChange={event => setType(event.target.value)}><option value="all">모든 유형</option><option value="text">일반 메모</option><option value="checklist">체크리스트</option></select>
      {(tags.length > 0 || tag) && <select aria-label="태그 필터" value={tag} onChange={event => setTag(event.target.value)}><option value="">모든 태그</option>{tags.map(name => <option key={name} value={name}>#{name}</option>)}</select>}
      <S.Button type="button" aria-pressed={pinned} onClick={() => setPinned(!pinned)}><Pin size={14} />고정만</S.Button>
      <S.Button type="button" aria-pressed={selecting} onClick={() => selecting ? stopSelecting() : setSelecting(true)}><CheckSquare size={14} />여러 개 선택</S.Button>
      {filtered && <S.Button type="button" onClick={resetFilters}><RotateCcw size={14} />필터 초기화</S.Button>}
    </S.Options>}
    <S.Categories data-memo-controls role="group" aria-label="카테고리">
      <S.Chip type="button" aria-pressed={color === 'all'} onClick={() => setColor('all')}>전체 <small>{notes.length}</small></S.Chip>
      {MEMO_CATEGORY_ORDER.map(key => <S.Chip key={key} type="button" aria-pressed={color === key} onClick={() => setColor(color === key ? 'all' : key)}>
        <S.Dot $color={MEMO_CATEGORY_COLORS[key]} aria-hidden="true" />{memoCategoryName(key, categoryNames)} <small>{counts[key]}</small>
      </S.Chip>)}
      <S.Chip type="button" aria-label="카테고리 이름 편집" title="카테고리 이름 편집" aria-expanded={editingCategories} onClick={() => setEditingCategories(!editingCategories)}><Pencil size={13} /></S.Chip>
    </S.Categories>
    {editingCategories && <CategoryNamesEditor names={categoryNames} onRename={renameCategories} onClose={() => setEditingCategories(false)} />}
    {selecting && <S.Notice data-memo-controls>
      <span>{selectedNotes.length ? `${selectedNotes.length}개 선택` : '메모를 골라주세요'}</span>
      <select aria-label="선택 메모 카테고리 이동" value="" disabled={!selectedNotes.length} onChange={event => { const value = event.target.value as StickyNoteColor; if (!value) return; selectedNotes.forEach(note => updateNote(note.id, { color: value })); setSelected(new Set()); }}>
        <option value="">카테고리 이동</option>{MEMO_CATEGORY_ORDER.map(key => <option value={key} key={key}>{memoCategoryName(key, categoryNames)}</option>)}
      </select>
      <S.Button $danger type="button" disabled={!selectedNotes.length} onClick={() => remove(selectedNotes)}><Trash2 size={14} />선택 삭제</S.Button>
      <S.Button type="button" onClick={stopSelecting}>선택 끝내기</S.Button>
    </S.Notice>}
    {undo.length > 0 && <S.Notice role="status"><span>{undo.length}개 메모를 삭제했습니다.</span><S.Button type="button" onClick={() => { const restored = undo.map(note => restoreNote(note)); selectNote(restored[0]); resetFilters(); setUndo([]); }}><RotateCcw size={14} />삭제 되돌리기</S.Button><S.Button type="button" aria-label="삭제 안내 닫기" onClick={() => setUndo([])}><X size={14} /></S.Button></S.Notice>}
    {storageError && <S.Notice role="alert"><span>{storageError}</span></S.Notice>}
    {due.length > 0 && <S.Notice role="status"><Bell size={15} /><span>확인할 메모 알림 {due.length}개 · {memoTitle(due[0].content) || '제목 없는 메모'}</span><S.Button type="button" onClick={() => { resetFilters(); selectNote(due[0].id); }}>메모 확인</S.Button><S.Button type="button" onClick={() => due.forEach(note => updateNote(note.id, { reminderAcknowledgedAt: Math.max(Date.now(), note.reminderAt ?? 0) }))}>알림 모두 확인</S.Button></S.Notice>}
    <S.Body $editing={mobileEditing && !!activeNote}>
      <S.List data-smart-memo-list data-basic-memo-list aria-label="메모 목록" onKeyDown={listKey}>
        {selecting && visible.length > 0 && <S.Button type="button" onClick={() => setSelected(current => visible.every(note => current.has(note.id)) ? new Set() : new Set(visible.map(note => note.id)))}>{visible.every(note => selected.has(note.id)) ? '전체 선택 해제' : '전체 선택'}</S.Button>}
        {visible.map(note => {
          const title = memoTitle(note.content) || '제목 없는 메모';
          const items = note.checklistItems ?? [];
          return <S.ListRow key={note.id} $active={note.id === activeId} data-basic-memo-id={note.id}>
            {selecting && <input type="checkbox" aria-label={`${title} 선택`} checked={selected.has(note.id)} onChange={() => setSelected(current => { const next = new Set(current); if (next.has(note.id)) next.delete(note.id); else next.add(note.id); return next; })} />}
            <button type="button" data-memo-open onClick={() => selecting ? setSelected(current => { const next = new Set(current); if (next.has(note.id)) next.delete(note.id); else next.add(note.id); return next; }) : selectNote(note.id)}
              aria-label={`${title} 열기`} aria-current={note.id === activeId ? 'true' : undefined}
              title={`${title}\n${memoCategoryName(note.color, categoryNames)} · ${new Date(note.updatedAt).toLocaleString('ko-KR')} 수정`}>
              <S.Dot $color={MEMO_CATEGORY_COLORS[note.color]} aria-hidden="true" />
              <strong>{title}</strong>
              {note.memoType === 'checklist' && <small data-widget-part="metadata">{items.filter(item => item.isChecked).length}/{items.length}</small>}
              {isReminderDue(note, now) && <Bell size={13} aria-label="알림" />}
              {note.isPinned && <Pin size={13} aria-label="고정됨" />}
            </button>
          </S.ListRow>;
        })}
        {inactive && <S.Empty role="status"><strong>메모를 불러오는 중…</strong></S.Empty>}
        {!inactive && !visible.length && <S.Empty>
          <Search size={24} aria-hidden="true" />
          <strong>{notes.length ? '조건에 맞는 메모가 없습니다' : '첫 메모를 남겨보세요'}</strong>
          {search.trim() ? <S.Button $primary type="button" onClick={() => create('text', search.trim().slice(0, MAX_MEMO_LENGTH))}><Plus size={15} />“{search.trim().slice(0, 30)}” 새 메모로</S.Button>
            : <p>{notes.length ? '필터를 바꾸거나 새 메모를 만들어보세요.' : '첫 줄이 제목이 됩니다. 색은 카테고리예요.'}</p>}
          {notes.length > 0 && filtered && <S.Button type="button" onClick={resetFilters}>필터 초기화</S.Button>}
        </S.Empty>}
      </S.List>
      {activeNote ? <SmartMemoEditor key={activeNote.id} note={activeNote} categoryNames={categoryNames} storageError={storageError} flushNote={flushNote} onUpdate={updateNote} onDelete={remove} onDuplicate={duplicate} onBack={() => setMobileEditing(false)} />
        : <S.Editor data-smart-memo-editor><S.Empty><FileText size={32} aria-hidden="true" /><strong>메모를 고르거나 새로 만들어보세요</strong><p>첫 줄이 곧 제목입니다. 따로 제목을 적지 않아도 돼요.<br />Ctrl/⌘ + N 새 메모 · Ctrl/⌘ + K 검색 · ↑↓ 목록 이동</p><S.Button $primary type="button" onClick={() => create()}><Plus size={15} />새 메모 만들기</S.Button></S.Empty></S.Editor>}
    </S.Body>
  </S.Workspace>;
}

/** The six category names in one place: type a name, it is kept when the field is left or Enter is pressed. */
function CategoryNamesEditor({ names, onRename, onClose }: { names: MemoCategoryNames; onRename: (names: Partial<Record<StickyNoteColor, string>>) => void; onClose: () => void }) {
  const [drafts, setDrafts] = useState(() => Object.fromEntries(MEMO_CATEGORY_ORDER.map(key => [key, names[key] ?? ''])) as Record<StickyNoteColor, string>);
  const commit = (key: StickyNoteColor) => onRename({ [key]: drafts[key] });
  return <S.CategoryEditor data-memo-controls role="group" aria-label="카테고리 이름">
    {MEMO_CATEGORY_ORDER.map(key => <label key={key}>
      <S.Dot $color={MEMO_CATEGORY_COLORS[key]} $size={14} aria-hidden="true" />
      <input aria-label={`${MEMO_CATEGORY_DEFAULT_NAMES[key]} 카테고리 이름`} value={drafts[key]} maxLength={MEMO_CATEGORY_NAME_MAX} placeholder={MEMO_CATEGORY_DEFAULT_NAMES[key]}
        onChange={event => setDrafts(current => ({ ...current, [key]: event.target.value }))} onBlur={() => commit(key)}
        onKeyDown={event => { if (event.key === 'Enter' && !event.nativeEvent.isComposing && event.keyCode !== 229) { event.preventDefault(); commit(key); } }} />
    </label>)}
    <p><span>색이 곧 카테고리예요. 비워두면 색 이름이 보입니다.</span><S.Button type="button" onClick={() => { onRename(drafts); onClose(); }}><Check size={14} />완료</S.Button></p>
  </S.CategoryEditor>;
}
