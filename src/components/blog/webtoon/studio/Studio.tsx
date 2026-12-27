'use client';

import type { User } from 'firebase/auth';
import { ArrowDown, ArrowLeft, ArrowUp, EyeOff, PencilLine, Plus, Trash2, X } from 'lucide-react';
import { useCallback, useEffect, useRef, useState, type CSSProperties } from 'react';
import { Emo } from '@/components/corp/GeuttunStoryMotion';
import { fetchWebtoonEpisode, sendWebtoonAction } from '@/services/webtoonService';
import { useFullDialog, useHashHold } from '../screen';
import { STATUS_LABEL, type WebtoonCatalog, type WebtoonEpisode, type WebtoonEpisodeInfo, type WebtoonSeries } from '../webtoonModel';
import { EpisodeEditor } from './EpisodeEditor';
import { Confirm, messageOf } from './fields';
import { SeriesForm } from './SeriesForm';
import styles from './Studio.module.css';

type View = { name: 'home' } | { name: 'opening' } | { name: 'series'; series: WebtoonSeries | null } | { name: 'episode'; episode: WebtoonEpisode | null; seriesId: string };
type Doomed = { kind: 'series'; series: WebtoonSeries; count: number } | { kind: 'episode'; episode: WebtoonEpisodeInfo };

/** 관리자가 시리즈와 웹툰을 올리고 고치고 지우는 곳 */
export function WebtoonStudio({ manager, catalog, firstEpisode, refresh, onClose }: {
  manager: User; catalog: WebtoonCatalog; firstEpisode: string | null; refresh: () => Promise<void>; onClose: () => void;
}) {
  const [view, setView] = useState<View>(firstEpisode ? { name: 'opening' } : { name: 'home' });
  const [picked, setPicked] = useState<string | null>(null);
  const [dirty, setDirty] = useState(false);
  const [leaving, setLeaving] = useState<{ go: () => void } | null>(null);
  const [doomed, setDoomed] = useState<Doomed | null>(null);
  const [busy, setBusy] = useState(false);
  const [note, setNote] = useState<{ tone: 'good' | 'bad'; text: string } | null>(null);
  const scroller = useRef<HTMLDivElement>(null);

  const current = catalog.series.find((series) => series.id === picked) ?? catalog.series[0];
  const episodes = catalog.episodes.filter((episode) => episode.seriesId === current?.id);
  const countOf = (id: string) => catalog.episodes.filter((episode) => episode.seriesId === id).length;

  const show = useCallback((next: View) => {
    setDirty(false);
    setView(next);
    scroller.current?.scrollTo({ top: 0, behavior: 'instant' });
  }, []);
  const home = useCallback(() => show({ name: 'home' }), [show]);
  /** 저장하지 않은 내용이 있으면 먼저 묻는다 */
  const leave = (go: () => void) => { if (dirty) setLeaving({ go }); else go(); };
  const askToLeave = useCallback(() => setLeaving({ go: onClose }), [onClose]);
  useHashHold(dirty, askToLeave);
  const dialog = useFullDialog(() => leave(view.name === 'home' ? onClose : home));

  const openEpisode = useCallback(async (id: string) => {
    setNote(null);
    show({ name: 'opening' });
    try {
      const episode = await fetchWebtoonEpisode(id, manager);
      setPicked(episode.seriesId);
      show({ name: 'episode', episode, seriesId: episode.seriesId });
    } catch (failure) {
      setNote({ tone: 'bad', text: messageOf(failure) });
      show({ name: 'home' });
    }
  }, [manager, show]);
  const started = useRef(false);
  useEffect(() => {
    if (!firstEpisode || started.current) return;
    started.current = true;
    void Promise.resolve().then(() => openEpisode(firstEpisode));
  }, [firstEpisode, openEpisode]);

  const saved = async (seriesId: string, text: string) => {
    await refresh();
    setPicked(seriesId);
    setNote({ tone: 'good', text });
    home();
  };
  const run = async (work: () => Promise<string>) => {
    setBusy(true);
    setNote(null);
    try {
      setNote({ tone: 'good', text: await work() });
    } catch (failure) {
      setNote({ tone: 'bad', text: messageOf(failure) });
    }
    await refresh();
    setBusy(false);
    setDoomed(null);
  };
  const move = (index: number, by: 1 | -1) => run(async () => {
    const ids = catalog.series.map((series) => series.id);
    [ids[index], ids[index + by]] = [ids[index + by], ids[index]];
    await sendWebtoonAction(manager, { action: 'series.order', ids });
    return '시리즈 순서를 바꿨습니다.';
  });
  const remove = (target: Doomed) => run(async () => {
    if (target.kind === 'series') {
      await sendWebtoonAction(manager, { action: 'series.delete', id: target.series.id, episodes: target.count });
      return `‘${target.series.title}’ 시리즈를 지웠습니다.`;
    }
    await sendWebtoonAction(manager, { action: 'episode.delete', id: target.episode.id });
    return `‘${target.episode.title}’ 웹툰을 지웠습니다.`;
  });

  return (
    <dialog {...dialog} className={styles.studio} aria-label="웹툰 작업실">
      <header className={styles.bar}>
        {view.name === 'home' ? <Emo id="work" className={styles.barEmo} /> : (
          <button type="button" className={styles.icon} onClick={() => leave(home)} aria-label="작업실 첫 화면으로"><ArrowLeft size={24} aria-hidden="true" /></button>
        )}
        <h2>웹툰 작업실</h2>
        <button type="button" className={styles.icon} onClick={() => leave(onClose)} aria-label="작업실 닫기"><X size={26} aria-hidden="true" /></button>
      </header>
      <div ref={scroller} className={styles.floor}>
        <p className={styles.note} role="status" data-tone={note?.tone}>{note?.text}</p>
        {view.name === 'opening' ? <div className={styles.opening}><Emo id="run" className={styles.confirmEmo} /><p>원고를 꺼내는 중…</p></div> : null}
        {view.name === 'series' ? (
          <SeriesForm key={view.series?.id ?? 'new'} manager={manager} series={view.series} genres={[...new Set(catalog.series.map((series) => series.genre).filter(Boolean))]}
            onDirty={setDirty} onSaved={saved} onCancel={() => leave(home)} />
        ) : null}
        {view.name === 'episode' ? (
          <EpisodeEditor key={view.episode?.id ?? 'new'} manager={manager} catalog={catalog} episode={view.episode} seriesId={view.seriesId} onDirty={setDirty} onSaved={saved} onCancel={() => leave(home)} />
        ) : null}
        {view.name === 'home' ? (
          <div className={styles.home}>
            <section className={styles.panel} aria-labelledby="studio-series">
              <header><h3 id="studio-series">시리즈 {catalog.series.length}</h3><button type="button" className={styles.go} onClick={() => { setNote(null); show({ name: 'series', series: null }); }}><Plus size={18} aria-hidden="true" />시리즈 추가</button></header>
              {catalog.series.length ? (
                <ol className={styles.rows}>
                  {catalog.series.map((series, index) => (
                    <li key={series.id} data-selected={series.id === current?.id || undefined} style={{ '--series': series.color } as CSSProperties}>
                      <button type="button" className={styles.rowPick} aria-pressed={series.id === current?.id} onClick={() => setPicked(series.id)}>
                        <span className={styles.rowArt}>{series.cover ? <img src={series.cover.src} alt="" loading="lazy" /> : <Emo id={series.mascot} play={false} />}</span>
                        <span><b>{series.title}</b><small>{[series.published ? STATUS_LABEL[series.status] : '비공개', series.genre, `${countOf(series.id)}화`].filter(Boolean).join(' · ')}</small></span>
                      </button>
                      <div className={styles.rowTools}>
                        <button type="button" onClick={() => void move(index, -1)} disabled={busy || index === 0} aria-label={`${series.title} 위로`}><ArrowUp size={18} aria-hidden="true" /></button>
                        <button type="button" onClick={() => void move(index, 1)} disabled={busy || index === catalog.series.length - 1} aria-label={`${series.title} 아래로`}><ArrowDown size={18} aria-hidden="true" /></button>
                        <button type="button" onClick={() => { setNote(null); show({ name: 'series', series }); }} disabled={busy} aria-label={`${series.title} 고치기`}><PencilLine size={18} aria-hidden="true" /></button>
                        <button type="button" onClick={() => setDoomed({ kind: 'series', series, count: countOf(series.id) })} disabled={busy} aria-label={`${series.title} 지우기`}><Trash2 size={18} aria-hidden="true" /></button>
                      </div>
                    </li>
                  ))}
                </ol>
              ) : <p className={styles.empty}>아직 만든 시리즈가 없습니다. 시리즈를 먼저 만들고 그 안에 웹툰을 올립니다.</p>}
              <small className={styles.tip}>‘창업배경’과 ‘그뚠이 개발 생존기’는 사이트에 처음부터 들어 있는 작품이라 여기서 고칠 수 없습니다.</small>
            </section>
            <section className={styles.panel} aria-labelledby="studio-episodes">
              <header>
                <h3 id="studio-episodes">{current ? `${current.title} · ${episodes.length}편` : '웹툰'}</h3>
                <button type="button" className={styles.go} disabled={!current} onClick={() => { if (current) { setNote(null); show({ name: 'episode', episode: null, seriesId: current.id }); } }}><Plus size={18} aria-hidden="true" />웹툰 등록</button>
              </header>
              {episodes.length ? (
                <ol className={styles.rows}>
                  {episodes.map((episode) => (
                    <li key={episode.id}>
                      <button type="button" className={styles.rowPick} onClick={() => void openEpisode(episode.id)}>
                        <span className={styles.rowArt}>{episode.thumb ? <img src={episode.thumb.src} alt="" loading="lazy" /> : null}</span>
                        <span><b>{episode.number}화. {episode.title}</b><small>{episode.published ? '' : <em><EyeOff size={13} aria-hidden="true" />비공개</em>}{episode.cutCount}컷</small></span>
                      </button>
                      <div className={styles.rowTools}>
                        <button type="button" onClick={() => void openEpisode(episode.id)} disabled={busy} aria-label={`${episode.number}화 ${episode.title} 고치기`}><PencilLine size={18} aria-hidden="true" /></button>
                        <button type="button" onClick={() => setDoomed({ kind: 'episode', episode })} disabled={busy} aria-label={`${episode.number}화 ${episode.title} 지우기`}><Trash2 size={18} aria-hidden="true" /></button>
                      </div>
                    </li>
                  ))}
                </ol>
              ) : <p className={styles.empty}>{current ? '아직 올린 웹툰이 없습니다. 첫 화를 등록해 보세요.' : '시리즈를 먼저 만들어 주세요.'}</p>}
            </section>
          </div>
        ) : null}
      </div>

      {leaving ? (
        <Confirm title="저장하지 않은 내용이 있습니다" yes="저장하지 않고 나가기" no="계속 편집" onNo={() => setLeaving(null)} onYes={() => { setLeaving(null); setDirty(false); leaving.go(); }}>
          <p>지금 나가면 고친 내용과 새로 올린 그림이 사라집니다.</p>
        </Confirm>
      ) : null}
      {doomed ? (
        <Confirm title={doomed.kind === 'series' ? `‘${doomed.series.title}’ 시리즈를 지울까요?` : `‘${doomed.episode.title}’ 웹툰을 지울까요?`} yes="완전히 지우기" no="그만두기" busy={busy} onNo={() => setDoomed(null)} onYes={() => void remove(doomed)}>
          <p>{doomed.kind === 'series' ? `이 시리즈의 웹툰 ${doomed.count}편과 그림이 모두 지워집니다.` : `그림 ${doomed.episode.cutCount}컷이 함께 지워집니다.`} 되돌릴 수 없습니다.</p>
          <p>잠시 숨기려면 지우지 말고 비공개로 바꾸세요.</p>
        </Confirm>
      ) : null}
    </dialog>
  );
}
