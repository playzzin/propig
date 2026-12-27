'use client';

import { closestCenter, DndContext, KeyboardSensor, PointerSensor, useSensor, useSensors, type DragEndEvent } from '@dnd-kit/core';
import { arrayMove, rectSortingStrategy, SortableContext, sortableKeyboardCoordinates, useSortable } from '@dnd-kit/sortable';
import { CSS } from '@dnd-kit/utilities';
import type { User } from 'firebase/auth';
import { ArrowDown, ArrowUp, Eye, EyeOff, GripVertical, Images, Save, Send } from 'lucide-react';
import { useCallback, useEffect, useRef, useState } from 'react';
import { Emo } from '@/components/corp/GeuttunStoryMotion';
import { sendWebtoonAction, uploadWebtoonImage } from '@/services/webtoonService';
import { WebtoonViewer } from '../Viewer';
import { toReaderEpisode, type WebtoonCatalog, type WebtoonCut, type WebtoonEpisode } from '../webtoonModel';
import { CutEditor } from './CutEditor';
import { applyPreset, cutFromUpload, motionSummary, newId, PRESETS } from './draft';
import { Choice, Field, messageOf } from './fields';
import styles from './Studio.module.css';

type Draft = Pick<WebtoonEpisode, 'id' | 'seriesId' | 'number' | 'title' | 'note' | 'mode' | 'gap' | 'published' | 'thumbCutId' | 'cuts'>;
const GAPS = [{ id: 'none', label: '붙이기' }, { id: 'small', label: '좁게' }, { id: 'wide', label: '넓게' }] as const;
const LIMIT = 200;

const draftOf = (episode: WebtoonEpisode | null, seriesId: string, number: number): Draft => (episode
  ? { id: episode.id, seriesId: episode.seriesId, number: episode.number, title: episode.title, note: episode.note, mode: episode.mode, gap: episode.gap, published: episode.published, thumbCutId: episode.thumbCutId, cuts: episode.cuts }
  : { id: newId(), seriesId, number, title: '', note: '', mode: 'series', gap: 'small', published: false, thumbCutId: null, cuts: [] });

function CutTile({ cut, index, total, selected, thumb, onSelect, onMove }: {
  cut: WebtoonCut; index: number; total: number; selected: boolean; thumb: boolean; onSelect: () => void; onMove: (by: 1 | -1) => void;
}) {
  const { attributes, listeners, setNodeRef, setActivatorNodeRef, transform, transition, isDragging } = useSortable({ id: cut.id });
  return (
    <li ref={setNodeRef} className={styles.tile} data-selected={selected || undefined} data-dragging={isDragging || undefined} style={{ transform: CSS.Transform.toString(transform), transition }}>
      <button type="button" className={styles.tilePick} aria-pressed={selected} onClick={onSelect}>
        <img src={cut.src} alt="" loading="lazy" decoding="async" />
        <span><b>{index + 1}{thumb ? ' · 대표' : ''}</b><small>{motionSummary(cut)}</small></span>
      </button>
      <div className={styles.tileTools}>
        <button type="button" ref={setActivatorNodeRef} className={styles.grip} aria-label={`${index + 1}번째 컷 끌어서 옮기기`} {...attributes} {...listeners}><GripVertical size={18} aria-hidden="true" /></button>
        <button type="button" onClick={() => onMove(-1)} disabled={index === 0} aria-label={`${index + 1}번째 컷 앞으로`}><ArrowUp size={17} aria-hidden="true" /></button>
        <button type="button" onClick={() => onMove(1)} disabled={index === total - 1} aria-label={`${index + 1}번째 컷 뒤로`}><ArrowDown size={17} aria-hidden="true" /></button>
      </div>
    </li>
  );
}

/** 웹툰 한 화 등록과 수정. 그림은 고르는 즉시 올라가고, 저장해야 독자에게 보인다. */
export function EpisodeEditor({ manager, catalog, episode, seriesId, onDirty, onSaved, onCancel }: {
  manager: User; catalog: WebtoonCatalog; episode: WebtoonEpisode | null; seriesId: string;
  onDirty: (dirty: boolean) => void; onSaved: (seriesId: string, message: string) => Promise<void>; onCancel: () => void;
}) {
  const nextNumber = (id: string) => Math.max(0, ...catalog.episodes.filter((item) => item.seriesId === id).map((item) => item.number)) + 1;
  const [first] = useState(() => draftOf(episode, seriesId, nextNumber(seriesId)));
  const [draft, setDraft] = useState(first);
  const [selected, setSelected] = useState<string | null>(first.cuts[0]?.id ?? null);
  const [uploading, setUploading] = useState<{ done: number; total: number } | null>(null);
  const [saving, setSaving] = useState(false);
  const [errors, setErrors] = useState<string[]>([]);
  const [preview, setPreview] = useState(false);
  const [over, setOver] = useState(false);
  const loose = useRef(new Set<string>());
  const closed = useRef(false);
  const cutPanel = useRef<HTMLDivElement>(null);
  const dirty = JSON.stringify(first) !== JSON.stringify(draft);
  const set = (change: Partial<Draft>) => setDraft((now) => ({ ...now, ...change }));
  const setCuts = (change: (cuts: WebtoonCut[]) => WebtoonCut[]) => setDraft((now) => ({ ...now, cuts: change(now.cuts) }));

  useEffect(() => { onDirty(dirty || uploading !== null); }, [dirty, onDirty, uploading]);

  // 올렸지만 저장하지 않은 그림은 편집을 마칠 때 지운다.
  const discard = useCallback(() => {
    const paths = [...loose.current];
    loose.current.clear();
    if (paths.length) void sendWebtoonAction(manager, { action: 'images.discard', ownerId: first.id, paths }).catch(() => undefined);
  }, [first.id, manager]);
  useEffect(() => {
    closed.current = false;
    return () => { closed.current = true; discard(); };
  }, [discard]);

  /** 두 장씩 올리되, 목록에는 고른 순서대로 들어간다. */
  const upload = async (files: readonly File[], place: (cuts: WebtoonCut[]) => void) => {
    if (!files.length) return;
    setErrors([]);
    setUploading({ done: 0, total: files.length });
    const ready: (WebtoonCut[] | undefined)[] = files.map(() => undefined);
    const failures: string[] = [];
    let shown = 0;
    let turn = 0;
    const work = async () => {
      while (turn < files.length && !closed.current) {
        const at = turn;
        turn += 1;
        const file = files[at];
        try {
          const cuts = (await uploadWebtoonImage(manager, first.id, file, 'cut')).map(cutFromUpload);
          cuts.forEach((cut) => loose.current.add(cut.path));
          ready[at] = cuts;
        } catch (failure) {
          failures.push(`${file.name}: ${messageOf(failure)}`);
          ready[at] = [];
        }
        // 올리는 도중에 창을 닫았으면 방금 올라간 그림까지 지운다.
        if (closed.current) { discard(); return; }
        while (shown < ready.length && ready[shown]) { place(ready[shown] ?? []); shown += 1; }
        setUploading({ done: shown, total: files.length });
      }
    };
    await Promise.all([work(), work()]);
    if (closed.current) return;
    setUploading(null);
    setErrors(failures);
  };
  const addFiles = (list: Iterable<File>) => {
    const files = [...list].filter((file) => file.type.startsWith('image/')).sort((a, b) => a.name.localeCompare(b.name, 'ko', { numeric: true }));
    void upload(files, (cuts) => {
      setCuts((now) => [...now, ...cuts].slice(0, LIMIT));
      setSelected((now) => now ?? cuts[0]?.id ?? null);
    });
  };
  const replace = (target: WebtoonCut, file: File) => void upload([file], (cuts) => {
    if (!cuts.length) return;
    // 연출은 그대로 두고 그림만 바꾼다. 긴 그림이면 나머지 조각이 바로 뒤에 붙는다.
    setCuts((now) => now.flatMap((cut) => (cut.id === target.id
      ? cuts.map((piece, index) => (index ? piece : { ...cut, path: piece.path, token: piece.token, width: piece.width, height: piece.height, src: piece.src }))
      : [cut])));
  });

  const sensors = useSensors(useSensor(PointerSensor, { activationConstraint: { distance: 5 } }), useSensor(KeyboardSensor, { coordinateGetter: sortableKeyboardCoordinates }));
  const onDragEnd = ({ active, over: target }: DragEndEvent) => {
    if (!target || active.id === target.id) return;
    setCuts((cuts) => arrayMove(cuts, cuts.findIndex((cut) => cut.id === active.id), cuts.findIndex((cut) => cut.id === target.id)));
  };
  const at = draft.cuts.findIndex((cut) => cut.id === selected);
  const cut = draft.cuts[at];
  const thumbId = draft.cuts.some((item) => item.id === draft.thumbCutId) ? draft.thumbCutId : draft.cuts[0]?.id;
  const pick = (id: string) => {
    setSelected(id);
    if (window.matchMedia('(max-width: 899px)').matches) window.requestAnimationFrame(() => cutPanel.current?.scrollIntoView({ block: 'start', behavior: 'instant' }));
  };
  const removeCut = (id: string) => {
    const index = draft.cuts.findIndex((item) => item.id === id);
    setCuts((cuts) => cuts.filter((item) => item.id !== id));
    setSelected(draft.cuts[index + 1]?.id ?? draft.cuts[index - 1]?.id ?? null);
  };

  const save = async (published: boolean) => {
    const title = draft.title.trim();
    if (!title) { setErrors(['웹툰 제목을 적어 주세요.']); return; }
    if (published && !draft.cuts.length) { setErrors(['그림을 한 장 이상 올려야 공개할 수 있습니다.']); return; }
    setSaving(true);
    setErrors([]);
    const clean: Draft = {
      ...draft, title, published, thumbCutId: thumbId ?? null,
      cuts: draft.cuts.map((item) => ({ ...item, stickers: item.stickers.filter((sticker) => sticker.type === 'geuttun' || sticker.text.trim()) })),
    };
    try {
      await sendWebtoonAction(manager, { action: 'episode.save', revision: episode?.revision ?? 0, episode: clean });
      clean.cuts.forEach((item) => loose.current.delete(item.path));
      onDirty(false);
      await onSaved(draft.seriesId, published ? `‘${title}’ 공개했습니다. 독자 화면에는 1분 안에 보입니다.` : `‘${title}’ 비공개로 저장했습니다.`);
    } catch (failure) {
      setErrors([messageOf(failure)]);
      setSaving(false);
    }
  };

  const series = catalog.series.find((item) => item.id === draft.seriesId);
  const waiting = saving || uploading !== null;
  return (
    <div className={styles.form}>
      <div className={styles.editorHead}>
        <h3>{episode ? '웹툰 고치기' : '새 웹툰 등록'}</h3>
        <button type="button" className={styles.plain} onClick={() => setPreview(true)} disabled={!draft.cuts.length || !series}><Eye size={18} aria-hidden="true" />독자 화면으로 미리보기</button>
      </div>

      <div className={styles.episodeInfo}>
        <Field label="시리즈">
          {(id) => (
            <select id={id} value={draft.seriesId} onChange={(event) => { const to = event.currentTarget.value; set({ seriesId: to, number: episode?.seriesId === to ? episode.number : nextNumber(to) }); }}>
              {catalog.series.map((item) => <option key={item.id} value={item.id}>{item.title}{item.published ? '' : ' (비공개)'}</option>)}
            </select>
          )}
        </Field>
        <Field label="몇 화">{(id) => <input id={id} type="number" inputMode="numeric" min={0} max={9999} value={draft.number} onChange={(event) => set({ number: Math.min(9999, Math.max(0, Math.round(Number(event.currentTarget.value) || 0))) })} />}</Field>
        <Field label="제목">{(id) => <input id={id} value={draft.title} maxLength={80} onChange={(event) => set({ title: event.currentTarget.value })} />}</Field>
        <Field label="작가의 말">{(id) => <textarea id={id} rows={2} value={draft.note} maxLength={500} onChange={(event) => set({ note: event.currentTarget.value })} />}</Field>
        <Choice label="보기 방식" value={draft.mode} onChange={(mode) => set({ mode })}
          options={[{ id: 'series', label: `시리즈 따라가기 (${series?.mode === 'flip' ? '책넘김' : '스크롤'})` }, { id: 'scroll', label: '스크롤' }, { id: 'flip', label: '책넘김' }]} />
        <Choice label="스크롤에서 컷 사이" options={GAPS} value={draft.gap} onChange={(gap) => set({ gap })} />
      </div>

      <label className={styles.drop} data-over={over || undefined} data-busy={waiting || undefined}
        onDragOver={(event) => { event.preventDefault(); setOver(true); }} onDragLeave={() => setOver(false)}
        onDrop={(event) => { event.preventDefault(); setOver(false); if (!waiting) addFiles(event.dataTransfer.files); }}>
        {uploading ? <Emo id="run" className={styles.dropEmo} /> : <Images size={30} aria-hidden="true" />}
        <span role="status">
          <b>{uploading ? `그림 올리는 중… ${uploading.done} / ${uploading.total}` : '그림 고르기 또는 여기로 끌어 놓기'}</b>
          <small>JPG, PNG, WebP, GIF · 한 장 25MB까지 · 파일 이름 순서로 들어가고, 긴 원고는 컷 사이에서 알아서 나눕니다.</small>
        </span>
        <input type="file" multiple accept="image/png,image/jpeg,image/webp,image/gif" aria-label="웹툰 그림 고르기" disabled={waiting}
          onChange={(event) => { const files = [...(event.currentTarget.files ?? [])]; event.currentTarget.value = ''; addFiles(files); }} />
      </label>
      {errors.length ? <ul className={styles.error} role="alert">{errors.map((text) => <li key={text}>{text}</li>)}</ul> : null}

      {draft.cuts.length ? (
        <>
          <div className={styles.presets} role="group" aria-label="모든 컷에 연출 넣기">
            <b>모든 컷에 한 번에</b>
            {PRESETS.map((preset) => <button key={preset.id} type="button" onClick={() => setCuts((cuts) => applyPreset(cuts, preset.id))}>{preset.label}<small>{preset.hint}</small></button>)}
          </div>
          <div className={styles.workbench}>
            <DndContext sensors={sensors} collisionDetection={closestCenter} onDragEnd={onDragEnd}>
              <SortableContext items={draft.cuts.map((item) => item.id)} strategy={rectSortingStrategy}>
                <ol className={styles.tiles} aria-label={`컷 ${draft.cuts.length}개`}>
                  {draft.cuts.map((item, index) => (
                    <CutTile key={item.id} cut={item} index={index} total={draft.cuts.length} selected={item.id === selected} thumb={item.id === thumbId}
                      onSelect={() => pick(item.id)} onMove={(by) => setCuts((cuts) => arrayMove(cuts, index, index + by))} />
                  ))}
                </ol>
              </SortableContext>
            </DndContext>
            <div ref={cutPanel} className={styles.cutPanel}>
              {cut ? (
                <CutEditor key={cut.id} cut={cut} index={at} first={at === 0} busy={waiting} thumb={cut.id === thumbId}
                  onChange={(next) => setCuts((cuts) => cuts.map((item) => (item.id === next.id ? next : item)))}
                  onReplace={(file) => replace(cut, file)} onRemove={() => removeCut(cut.id)} onThumb={() => set({ thumbCutId: cut.id })} />
              ) : <p className={styles.empty}>고칠 컷을 고르세요.</p>}
            </div>
          </div>
        </>
      ) : null}

      <footer className={styles.formFoot}>
        {series && !series.published ? <small>시리즈가 비공개라, 공개해도 아직 독자에게는 보이지 않습니다.</small> : null}
        <button type="button" className={styles.plain} onClick={onCancel} disabled={saving}>취소</button>
        <button type="button" className={styles.plain} onClick={() => void save(false)} disabled={waiting}>
          {draft.published ? <EyeOff size={18} aria-hidden="true" /> : <Save size={18} aria-hidden="true" />}{draft.published ? '비공개로 돌리기' : '비공개로 저장'}
        </button>
        <button type="button" className={styles.go} onClick={() => void save(true)} disabled={waiting}><Send size={18} aria-hidden="true" />{saving ? '저장하는 중…' : draft.published ? '고친 내용 저장' : '공개하기'}</button>
      </footer>

      {preview && series ? (
        <WebtoonViewer
          preview siblings={[]} onOpen={() => undefined} onClose={() => setPreview(false)}
          series={{ id: series.id, title: series.title, summary: series.summary, genre: series.genre, status: series.status, color: series.color, mascot: series.mascot, mode: series.mode, cover: null }}
          episode={toReaderEpisode({ ...draft, title: draft.title || '제목 없음', thumb: draft.cuts.find((item) => item.id === thumbId) ?? null, cutCount: draft.cuts.length, revision: 0, publishedAt: 0, updatedAt: 0 }, series)}
        />
      ) : null}
    </div>
  );
}
