'use client';

import type { User } from 'firebase/auth';
import { ImagePlus, Save, X } from 'lucide-react';
import { useCallback, useEffect, useRef, useState, type CSSProperties } from 'react';
import type { EmoId } from '@/components/corp/GeuttunStoryMotion';
import { sendWebtoonAction, uploadWebtoonImage } from '@/services/webtoonService';
import { SERIES_COLORS, STATUS_LABEL, type WebtoonSeries } from '../webtoonModel';
import { Choice, Field, GeuttunPicker, messageOf } from './fields';
import styles from './Studio.module.css';

type Draft = Pick<WebtoonSeries, 'id' | 'title' | 'summary' | 'genre' | 'status' | 'color' | 'mascot' | 'mode' | 'published' | 'cover'>;
const STATUSES = (Object.keys(STATUS_LABEL) as WebtoonSeries['status'][]).map((id) => ({ id, label: STATUS_LABEL[id] }));
const MODES = [{ id: 'scroll', label: '스크롤로 내려 읽기' }, { id: 'flip', label: '책처럼 넘겨 읽기' }] as const;

const draftOf = (series: WebtoonSeries | null): Draft => (series
  ? { id: series.id, title: series.title, summary: series.summary, genre: series.genre, status: series.status, color: series.color, mascot: series.mascot, mode: series.mode, published: series.published, cover: series.cover }
  : { id: crypto.randomUUID(), title: '', summary: '', genre: '', status: 'ongoing', color: SERIES_COLORS[0], mascot: 'hello', mode: 'scroll', published: true, cover: null });

export function SeriesForm({ manager, series, genres, onDirty, onSaved, onCancel }: {
  manager: User; series: WebtoonSeries | null; genres: readonly string[];
  onDirty: (dirty: boolean) => void; onSaved: (id: string, message: string) => Promise<void>; onCancel: () => void;
}) {
  const [first] = useState(() => draftOf(series));
  const [draft, setDraft] = useState(first);
  const [busy, setBusy] = useState<'' | 'save' | 'cover'>('');
  const [error, setError] = useState('');
  const loose = useRef(new Set<string>());
  const dirty = JSON.stringify(first) !== JSON.stringify(draft);
  const set = (change: Partial<Draft>) => setDraft((now) => ({ ...now, ...change }));

  useEffect(() => { onDirty(dirty); }, [dirty, onDirty]);

  // 저장하지 않은 표지는 닫을 때 지운다.
  const discard = useCallback(() => {
    const paths = [...loose.current];
    loose.current.clear();
    if (paths.length) void sendWebtoonAction(manager, { action: 'images.discard', ownerId: first.id, paths }).catch(() => undefined);
  }, [first.id, manager]);
  useEffect(() => discard, [discard]);

  const addCover = async (file: File | undefined) => {
    if (!file) return;
    setBusy('cover');
    setError('');
    try {
      const [image] = await uploadWebtoonImage(manager, draft.id, file, 'cover');
      if (!image) throw new Error('표지를 올리지 못했습니다.');
      loose.current.add(image.path);
      set({ cover: { path: image.path, token: image.token, width: image.width, height: image.height, src: image.src } });
    } catch (failure) {
      setError(messageOf(failure));
    } finally {
      setBusy('');
    }
  };

  const save = async () => {
    if (!draft.title.trim()) { setError('시리즈 이름을 적어 주세요.'); return; }
    setBusy('save');
    setError('');
    try {
      await sendWebtoonAction(manager, { action: 'series.save', revision: series?.revision ?? 0, series: draft });
      if (draft.cover) loose.current.delete(draft.cover.path);
      onDirty(false);
      await onSaved(draft.id, series ? '시리즈를 고쳤습니다.' : '시리즈를 만들었습니다. 이제 첫 화를 등록하세요.');
    } catch (failure) {
      setError(messageOf(failure));
      setBusy('');
    }
  };

  return (
    <form className={styles.form} onSubmit={(event) => { event.preventDefault(); void save(); }}>
      <h3>{series ? '시리즈 고치기' : '새 시리즈'}</h3>
      <div className={styles.seriesGrid}>
        <div className={styles.coverBox} style={{ '--series': draft.color } as CSSProperties}>
          <b>표지</b>
          <label className={styles.coverDrop} data-busy={busy === 'cover' || undefined}
            onDragOver={(event) => event.preventDefault()} onDrop={(event) => { event.preventDefault(); void addCover(event.dataTransfer.files[0]); }}>
            {draft.cover ? <img src={draft.cover.src} alt="지금 표지" /> : <span><ImagePlus size={28} aria-hidden="true" />{busy === 'cover' ? '올리는 중…' : '세로 그림 고르기'}</span>}
            <input type="file" accept="image/png,image/jpeg,image/webp,image/gif" aria-label="표지 그림 고르기" disabled={Boolean(busy)}
              onChange={(event) => { void addCover(event.currentTarget.files?.[0]); event.currentTarget.value = ''; }} />
          </label>
          {draft.cover ? <button type="button" className={styles.plain} onClick={() => set({ cover: null })}><X size={16} aria-hidden="true" />표지 빼기</button> : <small>비워 두면 첫 화 대표 그림을 씁니다.</small>}
        </div>
        <div className={styles.stack}>
          <Field label="시리즈 이름">{(id) => <input id={id} value={draft.title} maxLength={60} required onChange={(event) => set({ title: event.currentTarget.value })} />}</Field>
          <Field label="소개">{(id) => <textarea id={id} value={draft.summary} maxLength={300} rows={3} onChange={(event) => set({ summary: event.currentTarget.value })} />}</Field>
          <Field label="장르" hint="예: 일상, 창업, 개그. 독자가 장르별로 골라 볼 때 씁니다.">
            {(id) => (
              <>
                <input id={id} value={draft.genre} maxLength={20} list={`${id}-list`} onChange={(event) => set({ genre: event.currentTarget.value })} />
                <datalist id={`${id}-list`}>{genres.map((genre) => <option key={genre} value={genre} />)}</datalist>
              </>
            )}
          </Field>
          <Choice label="연재 상태" options={STATUSES} value={draft.status} onChange={(status) => set({ status })} />
          <Choice label="기본 보기 방식" options={MODES} value={draft.mode} onChange={(mode) => set({ mode })} />
          <div className={styles.field} role="group" aria-label="대표색">
            <b>대표색</b>
            <div className={styles.swatches}>
              {SERIES_COLORS.map((color) => <button key={color} type="button" aria-pressed={draft.color === color} aria-label={`대표색 ${color}`} style={{ background: color }} onClick={() => set({ color })} />)}
            </div>
          </div>
          <GeuttunPicker label="시리즈를 소개할 그뚠이" value={draft.mascot as EmoId} onChange={(mascot) => set({ mascot })} />
          <label className={styles.check}><input type="checkbox" checked={draft.published} onChange={(event) => set({ published: event.currentTarget.checked })} />독자에게 공개 <small>끄면 안에 있는 웹툰도 함께 숨습니다.</small></label>
        </div>
      </div>
      {error ? <p className={styles.error} role="alert">{error}</p> : null}
      <footer className={styles.formFoot}>
        <button type="button" className={styles.plain} onClick={onCancel} disabled={busy === 'save'}>취소</button>
        <button type="submit" className={styles.go} disabled={Boolean(busy)}><Save size={18} aria-hidden="true" />{busy === 'save' ? '저장하는 중…' : '저장'}</button>
      </footer>
    </form>
  );
}
