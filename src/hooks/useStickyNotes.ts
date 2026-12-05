
import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { z } from 'zod';
import { useAuth } from '@/contexts/AuthContext';
import { auth, db, ensureFirestorePersistence } from '@/firebase/config';
import {
    collection,
    deleteDoc,
    doc,
    getDocs,
    onSnapshot,
    query,
    runTransaction,
    serverTimestamp,
    setDoc,
    writeBatch,
    type QuerySnapshot,
} from 'firebase/firestore';
import {
    StickyNote,
    StickyNoteColor,
    StickyNoteColorSchema,
    StickyNoteSchema
} from '@/types/stickyNote';
import { SmartMemoFields } from '@/types/stickyNote';
import { MAX_MEMO_LENGTH, normalizeSmartMemoPatch } from '@/utils/smartMemo';
import { assertPageGenerationInTx, geuttunResetPath } from '@/app/propig/_lib/geuttunResetGuard';
import { holdLocalValue, setDeviceLocal } from '@/app/propig/_lib/geuttunLocalData';
import { recordGeuttunHeld } from '@/app/propig/_lib/deletedAccounts';
import {
    newestKnownReset, onKnownReset, onResetApplied, resetSeenKey, rewriteId, writeGeneration,
} from '@/app/propig/_lib/geuttunWriteGuard';
import {
    createId,
    clamp,
    getMaxZIndex,
    getStorageKey,
    getTagColorsStorageKey,
    normalizeTagKey,
} from '@/utils/stickyNoteUtils';

const isPlainRecord = (value: unknown): value is Record<string, unknown> => {
    return typeof value === 'object' && value !== null && !Array.isArray(value);
};

const CANVAS_WIDTH = 4000;
const CANVAS_HEIGHT = 2400;
const FIRESTORE_BATCH_LIMIT = 450;

const StickyNotesLocalStateV1Schema = z.object({
    version: z.literal(1),
    notes: z.array(StickyNoteSchema),
}).strict();

const StickyNotesTagColorsLocalStateV1Schema = z.object({
    version: z.literal(1),
    colors: z.record(z.string(), StickyNoteColorSchema),
}).strict();

const FirestoreMillisSchema = z.unknown().transform((value, ctx) => {
    if (value === null || value === undefined) return Date.now();
    if (typeof value === 'number') return value;
    if (typeof value === 'object' && value !== null && 'toMillis' in value && typeof (value as { toMillis?: unknown }).toMillis === 'function') {
        return (value as { toMillis: () => number }).toMillis();
    }
    ctx.addIssue({ code: z.ZodIssueCode.custom, message: 'Invalid timestamp' });
    return z.NEVER;
});

const FirestoreStickyNoteSchema = z.object({
    content: z.string().default(''),
    x: z.number().default(120),
    y: z.number().default(120),
    w: z.number().default(280),
    h: z.number().default(240),
    zIndex: z.number().default(1),
    color: StickyNoteColorSchema.default('sun'),
    tags: z.array(z.string()).default([]),
    isPinned: z.boolean().default(false),
    isArchived: z.boolean().default(false),
    createdAt: FirestoreMillisSchema,
    updatedAt: FirestoreMillisSchema,
    ...SmartMemoFields,
    // The reset generation the server checked on this document's last write (firestore.rules geuttunGenCurrent).
    geuttunGen: z.number().optional().catch(undefined),
});
// Unknown fields are dropped (no passthrough): the memo store's schema is strict, and a stored note with an extra field
// (geuttunGenAt, a Timestamp) made every later load fall back to the recovery path (docs/memo-performance.md 0.1).

const toFirestoreStickyNote = (note: StickyNote): Omit<StickyNote, 'id'> => ({
    content: note.content,
    x: note.x,
    y: note.y,
    w: note.w,
    h: note.h,
    zIndex: note.zIndex,
    color: note.color,
    tags: note.tags,
    isPinned: note.isPinned,
    isArchived: note.isArchived,
    createdAt: note.createdAt,
    updatedAt: note.updatedAt,
    ...(note.memoType !== undefined ? { memoType: note.memoType } : {}),
    ...(note.checklistItems !== undefined ? { checklistItems: note.checklistItems } : {}),
    ...(note.priority !== undefined ? { priority: note.priority } : {}),
    ...(note.reminderAt !== undefined ? { reminderAt: note.reminderAt } : {}),
    ...(note.reminderAcknowledgedAt !== undefined ? { reminderAcknowledgedAt: note.reminderAcknowledgedAt } : {}),
});

const parseFirestoreStickyNote = (id: string, data: unknown): StickyNote | null => {
    const parsed = FirestoreStickyNoteSchema.safeParse(data);
    if (!parsed.success) {
        console.warn('[StickyNotes] Ignored invalid Firestore document.', { documentId: id });
        return null;
    }

    return { id, ...parsed.data } as StickyNote;
};

const stickyNotesQuery = (uid: string) => query(collection(db, 'users', uid, 'stickyNotes'));

/**
 * The newest 그뚠 reset this page knows for [uid]: applied in this browser (localStorage) or learnt in this page (the
 * marker listener, a check, a refused write), so a failed or unreadable localStorage still counts what the page knows.
 * null: none.
 */
const knownGeneration = (uid: string): number | null => newestKnownReset(uid);

/**
 * Whether a memo document belongs to the reset generation [generation] (docs/memo-performance.md 0.1). A 그뚠 reset
 * removes every memo on the server, and the server accepts a create or update only with the account's current
 * generation (firestore.rules geuttunGenCurrent): after reset G, every memo that exists on the server carries
 * geuttunGen G. A document with another generation can only come from before the reset: Firestore's device cache, an
 * already open query's last view (the SDK hands it to every new listener of the same query), or a late callback.
 * Before any reset (null) every document counts, as before.
 */
export const inGeneration = (note: Pick<StickyNote, 'geuttunGen'>, generation: number | null) =>
    generation === null || note.geuttunGen === generation;

/** The readable memos of a memo store value (each row on its own, like the load's recovery path), or none. */
function readStoredNotes(raw: string | null): StickyNote[] {
    if (!raw) return [];
    try {
        const value: unknown = JSON.parse(raw);
        const rows = isPlainRecord(value) && Array.isArray(value.notes) ? value.notes : [];
        return rows.flatMap(row => {
            const note = StickyNoteSchema.safeParse(row);
            return note.success ? [note.data] : [];
        });
    } catch {
        return [];
    }
}

/**
 * Keeps [notes] in the memo store's recovery copy (`<store key>:recovery`, held and cleared with the memo store by the
 * reset and account deletion paths): memos of the current generation this browser has and the server never listed,
 * about to leave the list. Rows already there stay (a newer copy of the same memo replaces the older); a recovery copy
 * that is not a list (a damaged memo store kept by the load) stays whole under `previous`. Throws when it could not be
 * kept.
 */
function keepUnsentCopy(uid: string, storageKey: string, notes: StickyNote[]) {
    const key = `${storageKey}:recovery`;
    const raw = window.localStorage.getItem(key);
    let rows: unknown[] = [];
    let previous: unknown;
    if (raw) {
        try {
            const parsed: unknown = JSON.parse(raw);
            if (isPlainRecord(parsed) && Array.isArray(parsed.notes)) { rows = parsed.notes; previous = parsed.previous; }
            else previous = raw;
        } catch {
            previous = raw;
        }
    }
    const ids = new Set(notes.map(note => note.id));
    const value = JSON.stringify({
        version: 1,
        notes: [...rows.filter(row => !(isPlainRecord(row) && ids.has(String(row.id)))), ...notes],
        ...(previous === undefined ? {} : { previous }),
    });
    setDeviceLocal(uid, key, value);
    if (window.localStorage.getItem(key) !== value) throw new Error('could not keep the unsent memos');
}

/** The memos of [snapshot] that belong to [generation] (inGeneration). */
function readStickyNotes(snapshot: QuerySnapshot, generation: number | null): StickyNote[] {
    const notes: StickyNote[] = [];
    snapshot.forEach((document) => {
        const note = parseFirestoreStickyNote(document.id, document.data());
        if (note && inGeneration(note, generation)) notes.push(note);
    });
    return notes;
}

/**
 * Calls [onChange] when the newest reset generation this page knows for [uid] changes: learnt in this tab
 * (onKnownReset, before it is applied), applied in this tab (onResetApplied, once recorded) or applied in another tab
 * (the storage event of its record; `key === null`: the site data was cleared). Returns the unsubscribe function.
 */
export function watchMemoGeneration(uid: string, onChange: (generation: number | null) => void): () => void {
    let current = knownGeneration(uid);
    const check = () => {
        const next = knownGeneration(uid);
        if (next === current) return;
        current = next;
        onChange(next);
    };
    const onReset = (resetUid: string) => { if (resetUid === uid) check(); };
    const onStorage = (event: StorageEvent) => { if (event.key === null || event.key === resetSeenKey(uid)) check(); };
    const stopKnown = onKnownReset(onReset);
    const stopApplied = onResetApplied(onReset);
    if (typeof window !== 'undefined') window.addEventListener?.('storage', onStorage);
    return () => {
        stopKnown();
        stopApplied();
        if (typeof window !== 'undefined') window.removeEventListener?.('storage', onStorage);
    };
}

// Desktop widgets read the same documents without starting a local backup import. The same generation check as the
// memo screen (inGeneration); a newer reset learnt or applied (watchMemoGeneration) filters the last answer again at
// once, without waiting for the next one (it may be late, or the connection gone).
export function subscribeStickyNotes(
    uid: string,
    onNotes: (notes: StickyNote[], fromCache: boolean) => void,
    onError: () => void,
) {
    const account = auth.currentUser;
    if (account?.uid !== uid) throw new Error('로그인이 필요합니다.');
    let last: { snapshot: QuerySnapshot; fromCache: boolean } | null = null;
    const stopSnapshots = onSnapshot(stickyNotesQuery(uid), { includeMetadataChanges: true }, (snapshot) => {
        if (auth.currentUser !== account) return;
        last = { snapshot, fromCache: snapshot.metadata.fromCache };
        onNotes(readStickyNotes(snapshot, knownGeneration(uid)), snapshot.metadata.fromCache);
    }, () => {
        if (auth.currentUser === account) onError();
    });
    const stopGeneration = watchMemoGeneration(uid, (generation) => {
        if (auth.currentUser === account && last) onNotes(readStickyNotes(last.snapshot, generation), last.fromCache);
    });
    return () => {
        stopSnapshots();
        stopGeneration();
    };
}

type StickyNoteViewport = { scrollLeft: number; scrollTop: number; clientWidth?: number; clientHeight?: number };
type StickyNoteLayout = Pick<StickyNote, 'x' | 'y' | 'w' | 'h' | 'zIndex'>;
type StickyNoteTextDraft = {
    id: string;
    content: string;
    previousContent?: string;
    layout?: StickyNoteLayout;
    color?: StickyNoteColor;
    previousColor?: StickyNoteColor;
    archive?: boolean;
};

function defaultNoteLayout(notes: StickyNote[], viewport?: StickyNoteViewport): StickyNoteLayout {
    const compact = typeof viewport?.clientWidth === 'number' && viewport.clientWidth <= 520;
    const w = compact ? clamp((viewport?.clientWidth ?? 320) - 32, 240, 320) : 280;
    const h = compact ? 340 : 240;
    const x = viewport ? viewport.scrollLeft + (compact ? 16 : 80) : 120;
    const y = viewport ? viewport.scrollTop + (compact ? 16 : 80) : 120;
    const stagger = (notes.length % 10) * 22;
    return {
        x: clamp(x + stagger, 0, CANVAS_WIDTH - w),
        y: clamp(y + stagger, 0, CANVAS_HEIGHT - h),
        w, h, zIndex: getMaxZIndex(notes) + 1,
    };
}

export function startStickyNoteText(notes: StickyNote[]): StickyNoteTextDraft {
    return { id: createId(), content: '', layout: defaultNoteLayout(notes) };
}

export async function saveStickyNoteText(uid: string, { id, content, previousContent, layout, color, previousColor, archive }: StickyNoteTextDraft): Promise<void> {
    const account = auth.currentUser;
    if (account?.uid !== uid) throw new Error('로그인이 필요합니다.');
    if (!id || id.includes('/')) throw new Error('메모를 찾을 수 없습니다.');
    const creation = previousContent === undefined;
    const maxLength = Math.max(MAX_MEMO_LENGTH, previousContent?.length ?? 0);
    if ((creation && (!content.trim() || archive !== undefined)) || content.length > maxLength) {
        throw new Error(`메모 내용을 최대 ${maxLength.toLocaleString('ko-KR')}자까지 입력해 주세요.`);
    }

    function assertAccount() {
        if (auth.currentUser !== account) throw new Error('로그인 계정이 변경되었습니다.');
    }

    await ensureFirestorePersistence();
    assertAccount();
    const noteRef = doc(db, 'users', uid, 'stickyNotes', id);
    await runTransaction(db, async (transaction) => {
        assertAccount();
        // A 그뚠 reset newer than this page's data refuses the save inside the transaction (geuttunResetGuard). Both
        // reads go out together: one round trip instead of two (docs/memo-performance.md 4.2).
        const [snapshot, marker] = await Promise.all([transaction.get(noteRef), transaction.get(doc(db, ...geuttunResetPath(uid)))]);
        assertPageGenerationInTx(uid, marker.data()?.resetAt);
        assertAccount();
        if (creation && !snapshot.exists()) {
            transaction.set(noteRef, {
                ...layout,
                content,
                ...(color ? { color } : {}),
                createdAt: serverTimestamp(),
                updatedAt: serverTimestamp(),
            });
            return;
        }

        // The note may be deleted or changed elsewhere while its editor is open.
        if (!snapshot.exists()) throw new Error('다른 화면에서 이 메모를 삭제했습니다.');
        const saved = snapshot.data();
        const wasArchived = saved.isArchived === true;
        const savedContent = typeof saved.content === 'string' ? saved.content : '';
        const checklistRestore = archive === false && savedContent === content && color === undefined;
        if ((saved.memoType === 'checklist' && !checklistRestore) || (wasArchived && archive === undefined)) {
            throw new Error('이 메모는 앱 본창에서 편집해 주세요.');
        }
        const savedColor = StickyNoteColorSchema.catch('sun').parse(saved.color);
        const changesColor = color !== undefined && color !== previousColor;
        const changesArchive = archive !== undefined && wasArchived !== archive;
        if (savedContent === content && (!changesColor || savedColor === color) && !changesArchive) return;
        if ((savedContent !== content && (creation || savedContent !== previousContent)) ||
            (changesArchive && savedContent !== previousContent) ||
            (changesColor && savedColor !== color && (creation || savedColor !== previousColor))) {
            throw new Error('다른 화면에서 메모를 수정했습니다. 작성 중인 내용은 여기에 남아 있습니다.');
        }
        transaction.update(noteRef, {
            ...(savedContent === content ? {} : { content }),
            ...(changesColor && savedColor !== color ? { color } : {}),
            ...(changesArchive ? { isArchived: archive } : {}),
            updatedAt: serverTimestamp(),
        });
    });
    assertAccount();
}

// Shared across view remounts: a delete must follow every already-started write.
const noteWriteChains = new Map<string, Promise<void>>();
const deletedNoteKeys = new Set<string>();
const serializeNoteWrite = (uid: string, id: string, operation: () => Promise<void>) => {
    const key = `${uid}/${id}`;
    const next = (noteWriteChains.get(key) ?? Promise.resolve()).then(operation);
    const settled = next.catch(() => {});
    noteWriteChains.set(key, settled);
    void settled.then(() => {
        if (noteWriteChains.get(key) === settled) noteWriteChains.delete(key);
    });
    return next;
};

export function useStickyNotes() {
    const { currentUser } = useAuth();

    const [notes, setNotesState] = useState<StickyNote[]>([]);
    const [tagColors, setTagColors] = useState<Record<string, StickyNoteColor>>({});
    const [storageError, setStorageError] = useState<string | null>(null);
    /** Bumped to start the memo listener again (a newer reset became known). */
    const [listenerRun, setListenerRun] = useState(0);
    /** The reset generation the shown list belongs to (knownGeneration when it was loaded or last emptied). */
    const shownGenerationRef = useRef<number | null>(null);

    const notesRef = useRef<StickyNote[]>([]);
    const notesOwnerRef = useRef<string | null>(null);
    /** `uid/id` of every memo this page queued a server write for (the import's "written by this page" check). */
    const writtenHereRef = useRef(new Set<string>());
    const pendingFirestoreWritesRef = useRef<Map<string, Record<string, unknown>>>(new Map());
    const inFlightFirestoreWritesRef = useRef<Set<string>>(new Set());
    const pendingDeletedNoteIdsRef = useRef<Set<string>>(new Set());
    const firestoreWriteTimerRef = useRef<number | null>(null);
    const didAutoImportRef = useRef<Record<string, boolean>>({});
    const deletedGenerationsRef = useRef(new Map<string, number>());
    const didAutoImportTagColorsRef = useRef<Record<string, boolean>>({});
    const pendingUserDocWritesRef = useRef<Record<string, unknown> | null>(null);
    const userDocWriteTimerRef = useRef<number | null>(null);

    const storageKey = useMemo(() => getStorageKey(currentUser?.uid ?? null), [currentUser?.uid]);
    const tagColorsStorageKey = useMemo(() => getTagColorsStorageKey(currentUser?.uid ?? null), [currentUser?.uid]);

    const clearPendingWrites = useCallback(() => {
        if (typeof window !== 'undefined' && firestoreWriteTimerRef.current !== null) {
            window.clearTimeout(firestoreWriteTimerRef.current);
            firestoreWriteTimerRef.current = null;
        }
        if (typeof window !== 'undefined' && userDocWriteTimerRef.current !== null) {
            window.clearTimeout(userDocWriteTimerRef.current);
            userDocWriteTimerRef.current = null;
        }
        pendingFirestoreWritesRef.current.clear();
        pendingUserDocWritesRef.current = null;
    }, []);

    const deleteStickyNoteDocs = useCallback(async (uid: string) => {
        await Promise.all(Array.from(noteWriteChains.entries())
            .filter(([key]) => key.startsWith(`${uid}/`)).map(([, pending]) => pending));
        await ensureFirestorePersistence();
        if (auth.currentUser?.uid !== uid) return;
        const snapshot = await getDocs(collection(db, 'users', uid, 'stickyNotes'));

        for (let index = 0; index < snapshot.docs.length; index += FIRESTORE_BATCH_LIMIT) {
            const batch = writeBatch(db);
            snapshot.docs.slice(index, index + FIRESTORE_BATCH_LIMIT).forEach((noteDoc) => {
                batch.delete(noteDoc.ref);
            });
            await batch.commit();
        }
    }, []);

    const flushFirestoreWrites = useCallback((uid: string) => {
        const pending = pendingFirestoreWritesRef.current;
        const deleted = pendingDeletedNoteIdsRef.current;
        const inFlight = inFlightFirestoreWritesRef.current;
        const entries = Array.from(pending.entries());
        const writes = new Map<string, Promise<void>>();
        pending.clear();
        for (const [id, patch] of entries) {
            if (deleted.has(id)) continue;
            inFlight.add(id);
            const write = serializeNoteWrite(uid, id, async () => {
                await ensureFirestorePersistence();
                if (auth.currentUser?.uid !== uid || deleted.has(id) || deletedNoteKeys.has(`${uid}/${id}`)) return;
                await setDoc(doc(db, 'users', uid, 'stickyNotes', id),
                    { ...patch, updatedAt: serverTimestamp() }, { merge: true });
            });
            writes.set(id, write);
            void write.catch(() => setStorageError('Sync failed')).finally(() => inFlight.delete(id));
        }
        return writes;
    }, []);

    // Flush using the owning UID, never the next render's identity. Local edits
    // are already durable; network completion during page exit is best effort.
    useEffect(() => {
        const uid = currentUser?.uid;
        return () => {
            if (uid && auth.currentUser?.uid === uid) flushFirestoreWrites(uid);
            clearPendingWrites();
            pendingFirestoreWritesRef.current = new Map();
            inFlightFirestoreWritesRef.current = new Set();
            pendingDeletedNoteIdsRef.current = new Set();
        };
    }, [currentUser?.uid, clearPendingWrites, flushFirestoreWrites]);

    const recoveryBlockedRef = useRef<string | null>(null);
    const setNotes = useCallback((action: StickyNote[] | ((prev: StickyNote[]) => StickyNote[])) => {
        if (getStorageKey(auth.currentUser?.uid ?? null) !== storageKey) return;
        if (typeof action === 'function' && notesOwnerRef.current !== storageKey) return;
        if (recoveryBlockedRef.current === storageKey) {
            setStorageError('기존 메모 원본을 보존 중입니다. 저장 공간을 확보한 뒤 새로고침해주세요.');
            return;
        }
        const next = typeof action === 'function' ? action(notesRef.current) : action;
        notesRef.current = next;
        notesOwnerRef.current = storageKey;
        // Synchronous persistence also covers edit + unmount in the same batch.
        if (typeof window !== 'undefined') {
            try {
                // A page stale for this account after a 그뚠 reset keeps the copy held (never imported or shown).
                setDeviceLocal(auth.currentUser?.uid ?? null, storageKey, JSON.stringify({ version: 1, notes: next }));
                setStorageError(null);
            } catch {
                setStorageError('저장 공간 부족으로 로컬 저장 실패');
            }
        }
        setNotesState(next);
    }, [storageKey]);

    /**
     * A newer reset of [uid] became known: the list keeps only memos of that generation (in practice, it empties) and
     * the listener starts again to fill it from the new generation. Only this page's list changes: the reset itself
     * held the memo store, and a page that learns a reset late writes to held keys (setDeviceLocal).
     */
    const dropOlderGeneration = useCallback((uid: string) => {
        if (auth.currentUser?.uid !== uid) return;
        const generation = knownGeneration(uid);
        if (generation === shownGenerationRef.current) return;
        shownGenerationRef.current = generation;
        const kept = notesRef.current.filter(note => inGeneration(note, generation));
        notesRef.current = kept;
        setNotesState(kept);
        setListenerRun(run => run + 1);
    }, []);

    // Load from Local Storage (Notes)
    useEffect(() => {
        if (typeof window === 'undefined') return;
        let cancelled = false;
        queueMicrotask(() => {
            if (cancelled) return;
            // The memo store is written after the reset it belongs to (a reset holds the previous one): its list counts
            // as the generation known now.
            const owner = auth.currentUser?.uid;
            shownGenerationRef.current = owner ? knownGeneration(owner) : null;
            let raw: string | null = null;
            try {
                raw = window.localStorage.getItem(storageKey);
                if (!raw) { setNotes([]); setStorageError(null); return; }
                const parsedJson = JSON.parse(raw);
                const parsed = StickyNotesLocalStateV1Schema.safeParse(parsedJson);

                if (!parsed.success) {
                    setDeviceLocal(auth.currentUser?.uid ?? null, `${storageKey}:recovery`, raw);
                    const candidates = isPlainRecord(parsedJson) && Array.isArray(parsedJson.notes) ? parsedJson.notes : [];
                    // The same generation check as every other source (inGeneration): rows of another generation stay
                    // only in the recovery copy written above.
                    const recoveryOwner = auth.currentUser?.uid ?? null;
                    const recoveryGeneration = recoveryOwner ? knownGeneration(recoveryOwner) : null;
                    const recovered = candidates.flatMap(value => {
                        const note = StickyNoteSchema.safeParse(value);
                        return note.success && inGeneration(note.data, recoveryGeneration) ? [note.data] : [];
                    });
                    notesRef.current = recovered;
                    notesOwnerRef.current = storageKey;
                    setNotesState(recovered);
                    setStorageError('읽을 수 있는 메모를 복구했습니다. 원본 데이터는 복구 사본으로 보존했습니다.');
                    return;
                }
                // Hydration reads an already durable payload; do not synchronously
                // stringify/write the entire collection again on every mount.
                if (getStorageKey(auth.currentUser?.uid ?? null) !== storageKey) return;
                if (recoveryBlockedRef.current === storageKey) return;
                // The same generation check as the server's answers (inGeneration). A copy can hold memos from before a
                // reset: another tab wrote its older list while the reset was being held, or the copy predates this
                // check. Those are never shown or uploaded, and never deleted: the stored copy goes to the reset's held
                // copies (asked about like the reset's own) and only the memos of the generation stay in the store.
                // Another tab may write the store while this one holds and rewrites it (its own edit of the current
                // generation): the rewrite happens only over the value that was held, and a newer value is read and
                // checked again, so that tab's write stays.
                const owner = auth.currentUser?.uid ?? null;
                const generation = owner ? knownGeneration(owner) : null;
                let current = parsed.data.notes.filter(note => inGeneration(note, generation));
                if (owner && generation !== null && current.length !== parsed.data.notes.length) {
                    try {
                        let value: string | null = raw;
                        for (let attempt = 0; attempt < 5 && value !== null; attempt += 1) {
                            const listed = StickyNotesLocalStateV1Schema.safeParse(JSON.parse(value));
                            if (!listed.success) { recoveryBlockedRef.current = storageKey; break; }
                            current = listed.data.notes.filter(note => inGeneration(note, generation));
                            if (current.length === listed.data.notes.length) break; // only memos of the generation
                            holdLocalValue(owner, generation, storageKey, value);
                            recordGeuttunHeld(owner, generation, Date.now());
                            const latest = window.localStorage.getItem(storageKey);
                            if (latest === value) {
                                setDeviceLocal(owner, storageKey, JSON.stringify({ version: 1, notes: current }));
                                break;
                            }
                            value = latest;
                        }
                    } catch {
                        // Not held: the stored copy stays as it is and this page does not write over it.
                        recoveryBlockedRef.current = storageKey;
                    }
                }
                notesRef.current = current;
                notesOwnerRef.current = storageKey;
                setNotesState(current);
                setStorageError(null);
            } catch {
                if (raw) {
                    try { setDeviceLocal(auth.currentUser?.uid ?? null, `${storageKey}:recovery`, raw); }
                    catch { recoveryBlockedRef.current = storageKey; }
                }
                notesRef.current = [];
                notesOwnerRef.current = storageKey;
                setNotesState([]);
                setStorageError('저장된 메모를 읽지 못했습니다. 원본은 삭제하지 않았습니다.');
            }
        });
        return () => { cancelled = true; };
    }, [storageKey, setNotes]);

    // Load from Local Storage (Tag Colors)
    useEffect(() => {
        if (typeof window === 'undefined') return;
        queueMicrotask(() => {
            const raw = window.localStorage.getItem(tagColorsStorageKey);
            if (!raw) {
                setTagColors({});
                return;
            }
            try {
                const parsedJson = JSON.parse(raw);
                const parsed = StickyNotesTagColorsLocalStateV1Schema.safeParse(parsedJson);
                if (!parsed.success) {
                    setTagColors({});
                    return;
                }
                const normalized: Record<string, StickyNoteColor> = {};
                for (const k of Object.keys(parsed.data.colors)) {
                    const v = parsed.data.colors[k];
                    const key = normalizeTagKey(k);
                    if (key) normalized[key] = v;
                }
                setTagColors(normalized);
            } catch {
                setTagColors({});
            }
        });
    }, [tagColorsStorageKey]);

    // Save to Local Storage (Tag Colors)
    useEffect(() => {
        if (typeof window === 'undefined') return;
        const handle = window.setTimeout(() => {
            const payload = { version: 1, colors: tagColors } as const;
            try {
                window.localStorage.setItem(tagColorsStorageKey, JSON.stringify(payload));
            } catch {
                // ignore
            }
        }, 250);
        return () => window.clearTimeout(handle);
    }, [tagColors, tagColorsStorageKey]);

    const queueUserDocWrite = useCallback((patch: Record<string, unknown>) => {
        if (!currentUser) return;
        if (typeof window === 'undefined') return;

        const prev = pendingUserDocWritesRef.current ?? {};
        pendingUserDocWritesRef.current = { ...prev, ...patch };

        if (userDocWriteTimerRef.current !== null) return;

        userDocWriteTimerRef.current = window.setTimeout(() => {
            const p = pendingUserDocWritesRef.current;
            pendingUserDocWritesRef.current = null;
            userDocWriteTimerRef.current = null;
            if (!p) return;

            const uid = currentUser.uid;
            ensureFirestorePersistence().then(() => {
                if (auth.currentUser?.uid !== uid) return;
                return setDoc(doc(db, 'users', uid), p, { merge: true }).catch(() => setStorageError('Firestore 동기화 실패'));
            });
        }, 450);
    }, [currentUser]);

    /** [keepUnlisted]: keep every current memo the answer does not list (an answer of the device cache before the server's). */
    const mergeSyncedNotes = useCallback((currentNotes: StickyNote[], syncedNotes: StickyNote[], keepUnlisted = false): StickyNote[] => {
        const currentById = new Map(currentNotes.map((note) => [note.id, note]));
        const syncedIds = new Set(syncedNotes.map((note) => note.id));
        const protectedIds = new Set<string>([
            ...pendingFirestoreWritesRef.current.keys(),
            ...inFlightFirestoreWritesRef.current,
            ...Array.from(noteWriteChains.keys())
                .filter((key) => key.startsWith(`${currentUser?.uid}/`))
                .map((key) => key.slice(key.indexOf('/') + 1)),
        ]);
        const deletedIds = pendingDeletedNoteIdsRef.current;

        const merged = syncedNotes
            .filter((note) => !deletedIds.has(note.id) && !deletedNoteKeys.has(`${currentUser?.uid}/${note.id}`))
            .map((syncedNote) => {
                const currentNote = currentById.get(syncedNote.id);
                if (currentNote && protectedIds.has(syncedNote.id)) {
                    return currentNote;
                }
                return syncedNote;
            });

        for (const currentNote of currentNotes) {
            if ((!keepUnlisted && !protectedIds.has(currentNote.id)) || syncedIds.has(currentNote.id) || deletedIds.has(currentNote.id)) {
                continue;
            }
            merged.push(currentNote);
        }

        return merged;
    }, [currentUser?.uid]);

    // Firestore Sync Setup
    useEffect(() => {
        if (!currentUser) return;
        if (typeof window === 'undefined') return;

        let unsubscribeNotes: (() => void) | null = null;
        let unsubscribeUserDoc: (() => void) | null = null;
        let didCancel = false;
        // Whether the server answered this listener once (see the memo listener below).
        let serverAnswered = false;
        // Memo IDs this listener already completed from this browser's copy (completeFromLocal).
        const completing = new Set<string>();
        // The last answer's merge, applied again when a completion finds its document gone: the answer that dropped it
        // came while the completion's write still protected the memo in the list.
        let lastMerge: ((currentNotes: StickyNote[]) => StickyNote[]) | null = null;
        // Memo IDs any answer of this listener listed (the device cache's too: the server had them once). A memo never
        // listed that leaves the list is one the server never had: it is kept in the recovery copy first (keepUnsentCopy).
        const listedOnce = new Set<string>();
        // Memo IDs listed with this browser's own unsent write (the SDK's queue, from this page or an earlier one).
        const pendingHere = new Set<string>();

        /**
         * Writes the fields of [note] (this browser's copy) that its partial server document lacks. Only an update of the
         * document still on the server: a document that is gone (deleted on another device, or not yet committed from
         * this browser's queue) gets nothing, so a deletion is never undone. Resolves false when the document was not
         * there (a later answer that lists it again tries once more).
         */
        const completeFromLocal = (note: StickyNote) => {
            let found = true;
            return serializeNoteWrite(currentUser.uid, note.id, async () => {
                const uid = currentUser.uid;
                if (didCancel || auth.currentUser?.uid !== uid || pendingDeletedNoteIdsRef.current.has(note.id)
                    || deletedNoteKeys.has(`${uid}/${note.id}`)) return;
                const ref = doc(db, 'users', uid, 'stickyNotes', note.id);
                await runTransaction(db, async (transaction) => {
                    if (auth.currentUser?.uid !== uid) throw new Error('계정이 변경되었습니다.');
                    const saved = await transaction.get(ref);
                    found = saved.exists();
                    if (!found) return;
                    const data = saved.data() ?? {};
                    if ('createdAt' in data) return; // completed meanwhile (another tab)
                    const whole: Record<string, unknown> = { ...toFirestoreStickyNote(note) };
                    const missing = Object.fromEntries(Object.entries(whole).filter(([key]) => !(key in data)));
                    if (Object.keys(missing).length > 0) transaction.update(ref, missing);
                });
            }).then(() => found);
        };

        const bootstrap = async () => {
            try {
                await ensureFirestorePersistence();
                if (didCancel) return;
                setStorageError(null);

                // Only memos of the reset generation this page knows are used, whatever answers (inGeneration): the
                // device cache, an already open query's earlier view and a late callback may all still hold memos from
                // before a reset. The generation is read for every event, so a reset learnt in between is applied at
                // once (dropOlderGeneration empties the list of the older memos first).
                const uid = currentUser.uid;
                // Metadata events too: an empty list from the device cache and the server's confirmation of it differ
                // only in fromCache, and the one-time import below waits for the server's.
                unsubscribeNotes = onSnapshot(stickyNotesQuery(uid), { includeMetadataChanges: true }, (snapshot) => {
                    if (didCancel || auth.currentUser?.uid !== uid) return;
                    const generation = knownGeneration(uid);
                    if (generation !== shownGenerationRef.current) dropOlderGeneration(uid);
                    // Until the server answered once, answers from the device cache only add to the local list: an
                    // empty (or, once filtered, emptied) cache answer proves nothing, and memos of the generation made or
                    // edited here before the first answer must stay.
                    if (!snapshot.metadata.fromCache) serverAnswered = true;
                    // A memo document without createdAt was made by a write of changed fields alone (every path that
                    // creates a memo sets createdAt; an edit never does). This happens when this browser edits a memo
                    // that only its memo store has before the import below runs: the import waits for the server's
                    // answer, and the edit's write, queued in the SDK (offline too, and across a reload), reaches the
                    // server first. The memo's other fields come from this browser's copy, read now (before the merge
                    // below can replace it with the parser's defaults), and only fields the server document does not
                    // have are written, so nothing another device saved is overwritten (completeFromLocal).
                    let stored: StickyNote[] | null = null;
                    const storedNotes = () => stored ??= readStoredNotes(window.localStorage.getItem(getStorageKey(uid)))
                        .filter(note => inGeneration(note, generation));
                    // The fields each document made by an edit alone has: the shown memo keeps this browser's values
                    // for the rest (the parser would fill them with defaults, and the memo store would keep those).
                    const partial = new Map<string, Set<string>>();
                    snapshot.forEach((document) => {
                        listedOnce.add(document.id);
                        if (document.metadata?.hasPendingWrites) pendingHere.add(document.id);
                    });
                    snapshot.forEach((document) => {
                        const data = document.data() ?? {};
                        if ('createdAt' in data) return;
                        partial.set(document.id, new Set(Object.keys(data)));
                        if (snapshot.metadata.fromCache || completing.has(document.id)) return;
                        const note = storedNotes().find(item => item.id === document.id);
                        if (!note) return;
                        completing.add(document.id);
                        void completeFromLocal(note).then(found => {
                            if (found) return;
                            completing.delete(document.id);
                            // After the write chain lets go of the memo (its entry goes a tick later).
                            window.setTimeout(() => {
                                if (lastMerge && !didCancel && auth.currentUser?.uid === uid) setNotes(lastMerge);
                            }, 0);
                        }, () => {
                            completing.delete(document.id);
                            setStorageError('메모 일부를 서버에 저장하지 못했습니다.');
                        });
                    });
                    // Auto Import Logic (as before #198, plus the generation check): decided once, on the server's first
                    // answer, and only when that list is empty. A list holding only partial documents this browser wrote
                    // itself (edits of memos only its memo store had, which reached the server before this answer: queued
                    // by this page, or listed with this browser's unsent write) counts as empty: those are completed above
                    // and the rest of the memo store goes up too, so its other memos do not drop out. A partial document
                    // from anywhere else keeps the list non-empty (nothing else goes up). A list that empties later (memos
                    // deleted on another device) never re-uploads this browser's copies. The memo store of this listener's
                    // account read now, its memos of the generation the list does not hold. Each goes up only if no
                    // document has its ID by then (a create on another device stays).
                    if (!snapshot.metadata.fromCache && !didAutoImportRef.current[uid]) {
                        didAutoImportRef.current[uid] = true;
                        let ownPartialsOnly = true;
                        snapshot.forEach((document) => {
                            if (!partial.has(document.id)) ownPartialsOnly = false;
                            else if (!writtenHereRef.current.has(`${uid}/${document.id}`) && !pendingHere.has(document.id)) ownPartialsOnly = false;
                        });
                        const importable = ownPartialsOnly ? storedNotes().filter(note => !partial.has(note.id)) : [];
                        if (importable.length > 0) {
                            Promise.all(importable.map(async (note) => {
                                // A memo last written after the reset keeps its ID, the one this page's own writes use, so
                                // an edit made here and the import are one document. An older one (no generation known)
                                // goes up under an ID no delete from before the reset can name.
                                const id = rewriteId(uid, note.id, note.geuttunGen);
                                const ref = doc(db, 'users', uid, 'stickyNotes', id);
                                await serializeNoteWrite(uid, id, async () => {
                                    if (didCancel || auth.currentUser?.uid !== uid || pendingDeletedNoteIdsRef.current.has(note.id)
                                        || pendingDeletedNoteIdsRef.current.has(id) || deletedNoteKeys.has(`${uid}/${id}`)) return;
                                    // The newest local version: an edit made since the read goes up whole too.
                                    const latest = notesOwnerRef.current === getStorageKey(uid)
                                        ? notesRef.current.find(item => item.id === id) : undefined;
                                    await runTransaction(db, async (transaction) => {
                                        if (auth.currentUser?.uid !== uid) throw new Error('계정이 변경되었습니다.');
                                        if ((await transaction.get(ref)).exists()) return;
                                        transaction.set(ref, toFirestoreStickyNote(latest ?? note));
                                    });
                                });
                            })).catch(() => setStorageError('메모 가져오기에 실패했습니다.'));
                        }
                    }

                    const notes = readStickyNotes(snapshot, generation);
                    const keepUnlisted = !serverAnswered;
                    const merge = (currentNotes: StickyNote[]) => {
                        const synced = partial.size === 0 ? notes : notes.map(note => {
                            const fields = partial.get(note.id);
                            const local = fields && currentNotes.find(item => item.id === note.id);
                            if (!fields || !local) return note;
                            const given = Object.fromEntries(Object.entries(note).filter(([key]) => key === 'id' || fields.has(key)));
                            return { ...local, ...given } as StickyNote;
                        });
                        const merged = mergeSyncedNotes(currentNotes, synced, keepUnlisted);
                        if (keepUnlisted) return merged;
                        // Last safety net: a memo of the generation the server never listed, about to leave the list (and
                        // the memo store), goes to the recovery copy first. If it cannot, it stays in the list.
                        const kept = new Set(merged.map(note => note.id));
                        const unsent = currentNotes.filter(note => !kept.has(note.id) && !listedOnce.has(note.id)
                            && inGeneration(note, generation) && !pendingDeletedNoteIdsRef.current.has(note.id)
                            && !deletedNoteKeys.has(`${uid}/${note.id}`));
                        if (unsent.length === 0) return merged;
                        try {
                            keepUnsentCopy(uid, getStorageKey(uid), unsent);
                            return merged;
                        } catch {
                            setStorageError('서버에 없는 메모를 보관하지 못해 목록에 남겼습니다.');
                            return [...merged, ...unsent];
                        }
                    };
                    lastMerge = merge;
                    setNotes(merge);
                }, (err) => {
                    console.error(err);
                    setStorageError('Firestore Connection Failed');
                });

                const userDocRef = doc(db, 'users', currentUser.uid);
                unsubscribeUserDoc = onSnapshot(userDocRef, (snap) => {
                    const rawData = snap.data({ serverTimestamps: 'estimate' }) as unknown;
                    const rawColors = isPlainRecord(rawData) ? rawData.stickyNotesTagColors : undefined;

                    if (rawColors === undefined) {
                        if (!didAutoImportTagColorsRef.current[currentUser.uid]) {
                            didAutoImportTagColorsRef.current[currentUser.uid] = true;
                            const rawLocal = window.localStorage.getItem(getTagColorsStorageKey(currentUser.uid));
                            if (rawLocal) {
                                try {
                                    const parsedLocal = StickyNotesTagColorsLocalStateV1Schema.parse(JSON.parse(rawLocal));
                                    const normalized: Record<string, StickyNoteColor> = {};
                                    for (const k of Object.keys(parsedLocal.colors)) {
                                        const key = normalizeTagKey(k);
                                        if (key) normalized[key] = parsedLocal.colors[k];
                                    }
                                    if (Object.keys(normalized).length > 0) {
                                        queueUserDocWrite({ stickyNotesTagColors: normalized });
                                    }
                                } catch { }
                            }
                        }
                        return;
                    }

                    const parsed = z.record(z.string(), StickyNoteColorSchema).safeParse(rawColors);
                    if (parsed.success) {
                        const normalized: Record<string, StickyNoteColor> = {};
                        for (const k of Object.keys(parsed.data)) {
                            const key = normalizeTagKey(k);
                            if (key) normalized[key] = parsed.data[k];
                        }
                        setTagColors(normalized);
                    }
                }, () => setStorageError('User data sync fail'));

            } catch {
                if (!didCancel) setStorageError('Init fail');
            }
        };

        bootstrap();

        return () => {
            didCancel = true;
            unsubscribeNotes?.();
            unsubscribeUserDoc?.();
        };
    }, [currentUser, mergeSyncedNotes, queueUserDocWrite, setNotes, listenerRun, dropOlderGeneration]);

    // A newer reset of this account, learnt in this tab (onKnownReset: before it is applied; onResetApplied: once the
    // applied generation is recorded) or applied by another tab (the storage event of its record), empties the list of
    // older memos at once and starts the listener again, which fills it with memos of the new generation only.
    useEffect(() => {
        const uid = currentUser?.uid;
        if (!uid || typeof window === 'undefined') return;
        const onReset = (resetUid: string) => { if (resetUid === uid) dropOlderGeneration(uid); };
        const onStorage = (event: StorageEvent) => {
            if (event.key === null || event.key === resetSeenKey(uid)) dropOlderGeneration(uid);
        };
        const stopKnown = onKnownReset(onReset);
        const stopApplied = onResetApplied(onReset);
        window.addEventListener?.('storage', onStorage);
        return () => { stopKnown(); stopApplied(); window.removeEventListener?.('storage', onStorage); };
    }, [currentUser?.uid, dropOlderGeneration]);

    const queueFirestoreWrite = useCallback((noteId: string, patch: Record<string, unknown>) => {
        if (!currentUser || auth.currentUser?.uid !== currentUser.uid || pendingDeletedNoteIdsRef.current.has(noteId) || deletedNoteKeys.has(`${currentUser.uid}/${noteId}`)) return;
        if (typeof window === 'undefined') return;

        const prev = pendingFirestoreWritesRef.current.get(noteId) ?? {};
        pendingFirestoreWritesRef.current.set(noteId, { ...prev, ...patch });
        writtenHereRef.current.add(`${currentUser.uid}/${noteId}`);

        if (firestoreWriteTimerRef.current !== null) return;

        const uid = currentUser.uid;
        firestoreWriteTimerRef.current = window.setTimeout(() => {
            firestoreWriteTimerRef.current = null;
            flushFirestoreWrites(uid);
        }, 450);
    }, [currentUser, flushFirestoreWrites]);

    // Actions
    const createNote = useCallback((viewport?: StickyNoteViewport) => {
        const nextId = createId();

        setNotes(prev => {
            const next: StickyNote = {
                ...defaultNoteLayout(prev, viewport),
                id: nextId,
                content: '',
                color: 'sun', tags: [], isPinned: false, isArchived: false,
                createdAt: Date.now(), updatedAt: Date.now(),
                // The generation its server write carries (the wrapper stamps the same), so the list keeps it.
                ...(currentUser ? { geuttunGen: writeGeneration(currentUser.uid) } : {}),
            };

            if (currentUser) {
                queueFirestoreWrite(next.id, {
                    content: next.content, x: next.x, y: next.y, w: next.w, h: next.h,
                    zIndex: next.zIndex, color: next.color, tags: next.tags,
                    isPinned: next.isPinned, isArchived: next.isArchived,
                    createdAt: serverTimestamp()
                });
            }
            return [...prev, next];
        });

        return nextId;
    }, [currentUser, queueFirestoreWrite, setNotes]);

    const updateNote = useCallback((noteId: string, patch: Partial<StickyNote>) => {
        setNotes(prev => prev.map(n => {
            if (n.id !== noteId) return n;
            const safePatch = normalizeSmartMemoPatch(n, patch);
            const next = { ...n, ...safePatch, updatedAt: Date.now() };
            if (currentUser) {
                const firestorePatch: Record<string, unknown> = {};
                for (const [key, value] of Object.entries(safePatch)) {
                    if (value === undefined || key === 'id' || key === 'createdAt' || key === 'updatedAt') continue;
                    firestorePatch[key] = value;
                }
                if (Object.keys(firestorePatch).length > 0) queueFirestoreWrite(noteId, firestorePatch);
            }
            return next;
        }));
    }, [currentUser, queueFirestoreWrite, setNotes]);

    const deleteNote = useCallback((noteId: string) => {
        if (getStorageKey(auth.currentUser?.uid ?? null) !== storageKey) return;
        const removedNote = notesRef.current.find((note) => note.id === noteId);
        const deletedIds = pendingDeletedNoteIdsRef.current;
        pendingDeletedNoteIdsRef.current.add(noteId);
        if (currentUser) deletedNoteKeys.add(`${currentUser.uid}/${noteId}`);
        // The generation this memo was deleted in: an undo in the same one keeps its ID (rewriteId).
        if (currentUser) deletedGenerationsRef.current.set(noteId, writeGeneration(currentUser.uid));
        pendingFirestoreWritesRef.current.delete(noteId);
        setNotes(prev => prev.filter(n => n.id !== noteId));
        if (currentUser) {
            const uid = currentUser.uid;
            void serializeNoteWrite(uid, noteId, async () => {
                await ensureFirestorePersistence();
                if (auth.currentUser?.uid !== uid) return;
                await deleteDoc(doc(db, 'users', uid, 'stickyNotes', noteId));
            }).catch(() => {
                deletedIds.delete(noteId);
                deletedNoteKeys.delete(`${uid}/${noteId}`);
                if (auth.currentUser?.uid === uid && removedNote) {
                    setNotes((prev) => prev.some((note) => note.id === noteId) ? prev : [...prev, removedNote]);
                    setStorageError('메모를 삭제하지 못했습니다. 내용을 복원했으니 다시 시도해주세요.');
                }
            });
        }
    }, [currentUser, setNotes, storageKey]);

    /**
     * Undo of a deletion. Returns the restored memo's ID: the same one in the generation it was deleted in, a new one
     * when a 그뚠 reset came in between (rewriteId).
     */
    const restoreNote = useCallback((note: StickyNote): string => {
        if (getStorageKey(auth.currentUser?.uid ?? null) !== storageKey) return note.id;
        const restored = currentUser
            ? { ...note, id: rewriteId(currentUser.uid, note.id, deletedGenerationsRef.current.get(note.id)), geuttunGen: writeGeneration(currentUser.uid) }
            : note;
        pendingDeletedNoteIdsRef.current.delete(restored.id);
        if (currentUser) deletedNoteKeys.delete(`${currentUser.uid}/${restored.id}`);
        setNotes(previous => {
            if (previous.some(existing => existing.id === restored.id)) return previous;
            if (currentUser) queueFirestoreWrite(restored.id, { ...toFirestoreStickyNote(restored) });
            return [...previous, restored];
        });
        return restored.id;
    }, [currentUser, queueFirestoreWrite, setNotes, storageKey]);

    const clearNotes = useCallback(async () => {
        clearPendingWrites();
        setNotes([]);

        if (!currentUser) return;

        didAutoImportRef.current[currentUser.uid] = true;
        await deleteStickyNoteDocs(currentUser.uid);
    }, [clearPendingWrites, currentUser, deleteStickyNoteDocs, setNotes]);

    const clearAllNotesData = useCallback(async () => {
        clearPendingWrites();
        setNotes([]);
        setTagColors({});

        if (!currentUser) return;

        didAutoImportRef.current[currentUser.uid] = true;
        didAutoImportTagColorsRef.current[currentUser.uid] = true;
        await deleteStickyNoteDocs(currentUser.uid);
        await setDoc(doc(db, 'users', currentUser.uid), { stickyNotesTagColors: {} }, { merge: true });
    }, [clearPendingWrites, currentUser, deleteStickyNoteDocs, setNotes]);

    const bringToFront = useCallback((noteId: string) => {
        setNotes(prev => {
            const maxZ = getMaxZIndex(prev);
            const next = prev.map(n => n.id === noteId ? { ...n, zIndex: maxZ + 1, updatedAt: Date.now() } : n);
            if (currentUser) queueFirestoreWrite(noteId, { zIndex: maxZ + 1 });
            return next;
        });
    }, [currentUser, queueFirestoreWrite, setNotes]);

    const flushNote = useCallback(async (noteId: string) => {
        const uid = currentUser?.uid;
        if (!uid || auth.currentUser?.uid !== uid) throw new Error('로그인이 필요합니다.');
        const note = notesRef.current.find(item => item.id === noteId);
        if (!note || deletedNoteKeys.has(`${uid}/${noteId}`)) throw new Error('메모를 찾을 수 없습니다.');
        pendingFirestoreWritesRef.current.set(noteId, toFirestoreStickyNote(note));
        await flushFirestoreWrites(uid).get(noteId);
        if (auth.currentUser?.uid !== uid) throw new Error('계정이 변경되었습니다.');
    }, [currentUser?.uid, flushFirestoreWrites]);

    return {
        notes,
        storageError,
        createNote,
        updateNote,
        deleteNote,
        restoreNote,
        flushNote,
        clearNotes,
        clearAllNotesData,
        bringToFront,
        setNotes
    };
}
