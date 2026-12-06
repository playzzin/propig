import { doc, runTransaction, serverTimestamp } from 'firebase/firestore';
import { z } from 'zod';
import { auth, db, ensureFirestorePersistence } from '@/firebase/config';
import { StickyNoteColorSchema, StickyNoteSchema, type StickyNote } from '@/types/stickyNote';
import { MAX_MEMO_LENGTH } from '@/utils/smartMemo';
import {
  applyGeuttunReset, assertQueuedGeneration, holdForResetGuard, geuttunResetPath, GeuttunResetPending, predatesReset,
  queuedResetGeneration,
} from '../../_lib/geuttunResetGuard';
import { holdStorageKeys } from '../../_lib/geuttunLocalData';

export const memoJournalChanged = 'geuttun-local-memos-changed';
const fields = ['content', 'color', 'isArchived', 'isPinned'] as const;
const remoteFields: (keyof StickyNote)[] = ['id', ...fields, 'x', 'y', 'w', 'h', 'zIndex', 'tags', 'createdAt', 'updatedAt',
  'memoType', 'checklistItems', 'priority', 'reminderAt', 'reminderAcknowledgedAt'];
const stateSchema = z.object({ content: z.string(), color: StickyNoteColorSchema, isArchived: z.boolean(), isPinned: z.boolean() });
const rowSchema = z.object({
  note: StickyNoteSchema, base: stateSchema.nullable(), revision: z.string(),
  pending: z.boolean(), conflict: z.boolean(), recovery: z.boolean().optional(), awaitingPresence: z.boolean().optional(),
  // 그뚠 reset generation pinned when the row first became pending (geuttunResetGuard); kept until it is sent.
  resetGen: z.number().nullable().optional(),
});
export type MemoRow = z.infer<typeof rowSchema>;
type NoteState = z.infer<typeof stateSchema>;
const validId = (value: string) => /^[A-Za-z0-9_-]{1,128}$/.test(value);
const prefix = (uid: string) => 'geuttun-local-memo:v1:' + (uid ? 'account:' + encodeURIComponent(uid) : 'guest') + ':';
const keyFor = (uid: string, id: string) => prefix(uid) + id;
const newRevision = () => crypto.randomUUID();
const same = (a: NoteState, b: NoteState) => fields.every(field => a[field] === b[field]);

export function newLocalMemo(id: string, layout?: Partial<Pick<StickyNote, 'x' | 'y' | 'w' | 'h' | 'zIndex'>>): StickyNote {
  return { id, content: '', color: 'sun', tags: [], x: 120, y: 120, w: 280, h: 240, zIndex: 1, ...layout,
    isPinned: false, isArchived: false, createdAt: Date.now(), updatedAt: Date.now() };
}

function readRow(uid: string, id: string): MemoRow | null {
  const raw = localStorage.getItem(keyFor(uid, id));
  if (raw === null) return null;
  const row = rowSchema.parse(JSON.parse(raw));
  if (row.note.id !== id || !validId(id)) throw new Error('이 PC의 메모 기록을 확인할 수 없습니다.');
  return row;
}

export function readLocalMemos(uid: string): MemoRow[] {
  const rows: MemoRow[] = [];
  const root = prefix(uid);
  for (let index = 0; index < localStorage.length; index++) {
    const key = localStorage.key(index);
    if (key?.startsWith(root)) {
      const id = key.slice(root.length);
      if (!validId(id)) continue;
      try { const row = readRow(uid, id); if (row) rows.push(row); }
      catch (error) { if (!(error instanceof SyntaxError || error instanceof z.ZodError)) throw error; }
    }
  }
  return rows;
}

function put(uid: string, input: MemoRow) {
  const key = keyFor(uid, input.note.id);
  // A pending row keeps the generation it was first queued under; a row that is not pending has none.
  const row: MemoRow = { ...input, resetGen: input.pending
    ? (input.resetGen !== undefined ? input.resetGen : queuedResetGeneration(uid)) : undefined };
  const value = JSON.stringify(rowSchema.parse(row));
  localStorage.setItem(key, value);
  if (localStorage.getItem(key) !== value) throw new Error('이 PC에 저장한 메모를 확인하지 못했습니다.');
  window.dispatchEvent(new CustomEvent(memoJournalChanged, { detail: uid }));
}

function locked<T>(uid: string, work: () => T): Promise<T> {
  // The desktop WebView uses a secure origin. Never claim an unconditional multi-window write without its lock.
  if (!navigator.locks) return Promise.reject(new Error('이 PC의 메모 저장소를 열지 못했습니다.'));
  return navigator.locks.request(prefix(uid) + 'write', work);
}

export function hasLocalMemo(uid: string, id: string, content: string, color: StickyNote['color']): boolean {
  try {
    const row = readRow(uid, id);
    return !!row && row.note.content === content && row.note.color === color;
  } catch { return false; }
}

export function importLegacyMemoDrafts(uid: string) {
  if (!uid) return Promise.resolve();
  return locked(uid, () => {
    const oldPrefix = 'geuttun-memo-draft:v1:' + encodeURIComponent(uid) + ':';
    const keys = Array.from({ length: localStorage.length }, (_, index) => localStorage.key(index));
    for (const key of keys) {
      if (!key?.startsWith(oldPrefix)) continue;
      const raw = localStorage.getItem(key);
      if (!raw) continue;
      let draft;
      try { draft = JSON.parse(raw); } catch { continue; }
      if (!draft || !validId(key.slice(oldPrefix.length)) || draft.id !== key.slice(oldPrefix.length) ||
        typeof draft.content !== 'string' || draft.previousContent !== undefined && typeof draft.previousContent !== 'string') continue;
      const old = readRow(uid, draft.id);
      const color = StickyNoteColorSchema.catch('sun').parse(draft.color);
      if (!old || old.note.content !== draft.content || old.note.color !== color) {
        const recovery = !!old && (old.pending || old.note.content !== draft.previousContent);
        const note = { ...(old?.note ?? newLocalMemo(draft.id)), id: recovery ? newRevision() : draft.id, content: draft.content, color };
        const base = draft.previousContent === undefined ? null : stateSchema.parse({ ...note, content: draft.previousContent,
          color: StickyNoteColorSchema.catch('sun').parse(draft.previousColor) });
        put(uid, { note, base: recovery ? null : base, pending: !recovery, conflict: recovery, recovery,
          awaitingPresence: !recovery && !base, revision: newRevision() });
      }
      if (localStorage.getItem(key) === raw) localStorage.removeItem(key);
    }
  });
}

export function changeLocalMemo(uid: string, previous: StickyNote, patch: Partial<NoteState>, options: {
  creating?: boolean; recoveryId?: string;
} = {}): Promise<MemoRow> {
  return locked(uid, () => {
    if (!validId(previous.id)) throw new Error('메모 주소를 확인해 주세요.');
    const row = readRow(uid, previous.id);
    const updated = { ...previous, ...patch, updatedAt: Date.now() };
    if (updated.content.length > Math.max(MAX_MEMO_LENGTH, previous.content.length)) throw new Error('메모 글자 수를 확인해 주세요.');
    const overlap = !row ? !options.creating : fields.some(field =>
      patch[field] !== undefined && row.note[field] !== previous[field] && row.note[field] !== patch[field]);
    if (overlap || row?.note.isArchived && (patch.content !== undefined || patch.color !== undefined)) {
      if (!options.recoveryId) throw new Error('다른 창에서 메모가 바뀌었습니다. 목록을 다시 확인해 주세요.');
      const recovery = readRow(uid, options.recoveryId);
      const copy: MemoRow = { note: { ...updated, id: options.recoveryId, isArchived: false, isPinned: false },
        base: recovery?.base ?? null, pending: false, conflict: true, recovery: true, revision: newRevision() };
      put(uid, copy);
      return copy;
    }
    const note = { ...(row?.note ?? previous), ...patch, updatedAt: updated.updatedAt };
    const next: MemoRow = { note, base: row?.base ?? null, revision: newRevision(), recovery: row?.recovery,
      awaitingPresence: row ? row.awaitingPresence : !!uid, resetGen: row?.pending ? (row.resetGen ?? null) : undefined, // an old row without a generation stays the oldest
      pending: !!uid && !row?.recovery &&
        (!!row?.pending || (row?.base ? !same(note, row.base) : !!note.content.trim())), conflict: !!row?.recovery };
    put(uid, next);
    return next;
  });
}

export function saveMemoConflictCopy(uid: string, id: string): Promise<string> {
  return locked(uid, () => {
    const row = readRow(uid, id);
    if (!row?.conflict || !row.note.content.trim()) throw new Error('사본으로 저장할 메모 내용을 확인해 주세요.');
    const copyId = row.recovery ? id : row.revision;
    const copy = { ...row.note, id: copyId, isArchived: false, createdAt: Date.now(), updatedAt: Date.now() };
    if (copyId !== id) {
      const existing = readRow(uid, copyId);
      if (existing && !same(existing.note, copy)) throw new Error('사본이 다른 창에서 변경되었습니다.');
    }
    put(uid, { note: copy, base: null, pending: !!uid, conflict: false, awaitingPresence: !!uid, revision: newRevision() });
    if (copyId !== id) {
      if (row.base) put(uid, { note: { ...row.note, ...row.base }, base: row.base, pending: false, conflict: false, revision: newRevision() });
      else localStorage.removeItem(keyFor(uid, id));
    }
    return copyId;
  });
}

export async function cacheRemoteMemos(uid: string, notes: StickyNote[], current: () => boolean) {
  if (!uid) return;
  await locked(uid, () => {
    if (!current()) return;
    const remote = new Map(notes.filter(note => validId(note.id)).map(note => [note.id, note]));
    for (const row of readLocalMemos(uid)) {
      if (row.pending || row.recovery || row.conflict) {
        const incoming = remote.get(row.note.id);
        if (row.awaitingPresence && incoming && same(row.note, incoming)) put(uid, { ...row, awaitingPresence: false });
        remote.delete(row.note.id);
        continue;
      }
      if (!remote.has(row.note.id) && !row.awaitingPresence) {
        localStorage.removeItem(keyFor(uid, row.note.id));
        window.dispatchEvent(new CustomEvent(memoJournalChanged, { detail: uid }));
      }
    }
    for (const [id, incoming] of remote) {
      const note = StickyNoteSchema.parse({ ...newLocalMemo(id),
        ...Object.fromEntries(remoteFields.filter(key => Object.hasOwn(incoming, key)).map(key => [key, incoming[key]])) });
      const old = readRow(uid, id);
      if (old && !old.awaitingPresence && JSON.stringify(note) === JSON.stringify(old.note)) continue;
      put(uid, { note, base: stateSchema.parse(note), revision: newRevision(), pending: false, conflict: false });
    }
  });
}

class MemoConflict extends Error {}

async function send(uid: string, row: MemoRow, authorized: () => boolean): Promise<NoteState> {
  const account = auth.currentUser;
  const check = () => { if (!uid || account?.uid !== uid || auth.currentUser !== account || !authorized()) throw new Error('계정 연결을 확인해 주세요.'); };
  check();
  await ensureFirestorePersistence();
  check();
  const ref = doc(db, 'users', uid, 'stickyNotes', row.note.id);
  return runTransaction(db, async tx => {
    check();
    const snapshot = await tx.get(ref);
    // Write-time generation check against the generation pinned when this edit was queued: a reset applied since
    // (here or in another tab) aborts this write (GeuttunResetPending).
    assertQueuedGeneration(uid, (await tx.get(doc(db, ...geuttunResetPath(uid)))).data()?.resetAt, row.resetGen);
    check();
    const desired = stateSchema.parse(row.note);
    if (!snapshot.exists()) {
      if (row.base) throw new MemoConflict('다른 기기에서 메모를 삭제했습니다.');
      if (!desired.content.trim()) throw new MemoConflict('저장할 메모 내용이 없습니다.');
      const { x, y, w, h, zIndex } = row.note;
      tx.set(ref, { ...desired, x, y, w, h, zIndex, createdAt: serverTimestamp(), updatedAt: serverTimestamp() });
      return desired;
    }
    const data = snapshot.data();
    const remote = { content: typeof data.content === 'string' ? data.content : '', color: StickyNoteColorSchema.catch('sun').parse(data.color),
      isArchived: data.isArchived === true, isPinned: data.isPinned === true };
    if (!row.base) {
      if (data.memoType !== 'checklist' && same(remote, desired)) return remote;
      throw new MemoConflict('같은 주소에 다른 메모가 있습니다.');
    }
    const changed = fields.filter(field => desired[field] !== row.base![field] && desired[field] !== remote[field]);
    if (!changed.length) return remote;
    if (changed.some(field => remote[field] !== row.base![field]) ||
      remote.isArchived && changed.includes('isPinned') ||
      data.memoType === 'checklist' && changed.includes('isArchived') && desired.isArchived ||
      (remote.isArchived || data.memoType === 'checklist') && changed.some(field => field === 'content' || field === 'color') ||
      changed.includes('isArchived') && remote.content !== row.base.content) {
      throw new MemoConflict('다른 기기에서 메모를 수정했습니다.');
    }
    const patch = Object.fromEntries(changed.map(field => [field, desired[field]]));
    tx.update(ref, { ...patch, updatedAt: serverTimestamp() });
    return { ...remote, ...patch };
  });
}

/** Removes [uid]'s queued memo edits pinned before [resetAt]; edits queued after it (another tab) stay. */
/** Rows queued before [resetAt] leave the journal (never sent) and are held for the user's answer (geuttunLocalData). */
function holdMemosBeforeReset(uid: string, resetAt: number): Promise<number> {
  return locked(uid, () => {
    const stale = readLocalMemos(uid).filter(row => row.pending && predatesReset(row.resetGen, resetAt));
    const held = holdStorageKeys(uid, resetAt, stale.map(row => keyFor(uid, row.note.id)));
    if (held) window.dispatchEvent(new CustomEvent(memoJournalChanged, { detail: uid }));
    return held;
  });
}

export async function syncLocalMemos(uid: string, authorized: () => boolean, retryId?: string): Promise<void> {
  if (!uid || !authorized() || !navigator.locks) return;
  // Memos queued before a 그뚠 reset (그뚠 데이터만 지우기) are never uploaded; an unreadable generation means no upload now.
  const reset = await applyGeuttunReset(uid, () => readLocalMemos(uid).some(row => row.pending)).catch(() => null);
  if (reset !== false) return;
  await navigator.locks.request(prefix(uid) + 'sync', { ifAvailable: true }, async lock => {
    if (!lock || !authorized()) return;
    const pending = readLocalMemos(uid).filter(row => row.pending && (!row.conflict || retryId === row.note.id));
    for (const row of pending) {
      if (!authorized()) return;
      try {
        const base = await send(uid, row, authorized);
        await locked(uid, () => {
          if (!authorized()) return;
          const now = readRow(uid, row.note.id);
          if (!now) return;
          const note = { ...now.note, ...Object.fromEntries(fields.map(field =>
            [field, now.note[field] === row.note[field] ? base[field] : now.note[field]])) };
          put(uid, { ...now, note, base, pending: !same(note, base), conflict: false, resetGen: now.pending ? (now.resetGen ?? null) : undefined });
        });
      } catch (error) {
        if (error instanceof GeuttunResetPending) {
          await holdForResetGuard(uid, error.resetAt, resetAt => holdMemosBeforeReset(uid, resetAt));
          return;
        }
        if (!(error instanceof MemoConflict)) throw error;
        await locked(uid, () => {
          if (!authorized()) return;
          const now = readRow(uid, row.note.id);
          if (now?.revision === row.revision && !now.conflict) put(uid, { ...now, conflict: true });
        });
      }
    }
  });
}
