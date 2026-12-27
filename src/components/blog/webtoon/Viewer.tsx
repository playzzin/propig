'use client';

import { ArrowLeft, BookOpen, ChevronLeft, ChevronRight, List, Pause, Play, RotateCcw, ScrollText, ZoomIn } from 'lucide-react';
import { useCallback, useEffect, useRef, useState, type CSSProperties } from 'react';
import { createPortal } from 'react-dom';
import { Emo, type EmoId } from '@/components/corp/GeuttunStoryMotion';
import { FlipReader } from './FlipReader';
import { markRead, savedPosition, updateReading, useReading } from './readingStore';
import { useFullDialog } from './screen';
import { ScrollReader } from './ScrollReader';
import type { ReaderEpisode, ReaderSeries, ReadMode } from './webtoonModel';
import styles from './Viewer.module.css';

/** 끝까지 읽은 독자에게 그뚠이가 하는 말. 화마다 하나로 정해져 다시 열어도 같다. */
const REACTIONS: readonly { emo: EmoId; line: string }[] = [
  { emo: 'lol', line: '방금 웃었지? 다 봤어.' }, { emo: 'cry', line: '벌써 다 봤어…? 그리는 데 사흘 걸렸는데.' },
  { emo: 'shock', line: '끝?! 여기서 끊는다고?!' }, { emo: 'heart', line: '끝까지 봐줘서… 고맙다. 두 번은 말 안 해.' },
  { emo: 'dance', line: '다 읽은 기념 춤이다. 진지하다.' }, { emo: 'coffee', line: '커피 한 잔 하고 다음 화 가자.' },
];
const pick = (id: string) => REACTIONS[[...id].reduce((sum, letter) => sum + letter.charCodeAt(0), 0) % REACTIONS.length] ?? REACTIONS[0];
const SIZES = { s: '작게', m: '보통', l: '크게' } as const;

function TitlePage({ series, episode, page }: { series: ReaderSeries; episode: ReaderEpisode; page?: boolean }) {
  return (
    <div className={page ? styles.coverPage : styles.intro}>
      {episode.thumb ? <img src={episode.thumb} alt="" /> : null}
      <div>
        <small>{series.title}</small>
        <h2>{episode.number}화. {episode.title}</h2>
        {episode.note ? <p>{episode.note}</p> : null}
      </div>
      <Emo id={series.mascot} className={styles.host} />
    </div>
  );
}

function EndPage({ series, episode, next, onOpen, onAgain, onClose, page }: {
  series: ReaderSeries; episode: ReaderEpisode; next: ReaderEpisode | undefined; onOpen: (id: string) => void; onAgain: () => void; onClose: () => void; page?: boolean;
}) {
  const { emo, line } = pick(episode.id);
  return (
    <div className={page ? styles.endPage : styles.end}>
      <div className={styles.reaction}><p>{line}</p><Emo id={emo} fx className={styles.reactionEmo} /></div>
      {next ? (
        <button type="button" className={styles.next} onClick={() => onOpen(next.id)}>
          {next.thumb ? <img src={next.thumb} alt="" /> : null}
          <span><small>다음 화</small><b>{next.number}화. {next.title}</b></span>
          <ChevronRight size={24} aria-hidden="true" />
        </button>
      ) : <p className={styles.last}>{series.status === 'done' ? `‘${series.title}’ 끝까지 읽었습니다.` : '다음 화를 그리고 있습니다. 조금만 기다려 주세요.'}</p>}
      <div className={styles.endActions}>
        <button type="button" onClick={onAgain}><RotateCcw size={18} aria-hidden="true" />처음부터</button>
        <button type="button" onClick={onClose}><List size={18} aria-hidden="true" />목록으로</button>
      </div>
    </div>
  );
}

/**
 * 웹툰 보기 화면. 스크롤과 책넘김을 오가도 읽던 자리가 이어진다.
 * cuts 가 아직 없으면 그뚠이가 원고를 가져오는 동안 기다리고, error 가 있으면 다시 부를 수 있다.
 */
export function WebtoonViewer({ series, episode, siblings, error, preview, onRetry, onOpen, onClose }: {
  series: ReaderSeries; episode: ReaderEpisode; siblings: readonly ReaderEpisode[]; error?: string | null; preview?: boolean;
  onRetry?: () => void; onOpen: (id: string) => void; onClose: () => void;
}) {
  const dialog = useFullDialog(onClose);
  const reading = useReading();
  const mode = (preview ? undefined : reading.modes[series.id]) ?? episode.mode;
  const [previewMode, setPreviewMode] = useState<ReadMode | null>(null);
  const shownMode = previewMode ?? mode;
  const [auto, setAuto] = useState(false);
  const [bars, setBars] = useState(true);
  const [again, setAgain] = useState(0);
  const progress = useRef(0);
  const [start, setStart] = useState(() => { const p = preview ? 0 : savedPosition(episode.id); return p >= 0.97 ? 0 : p; });

  const at = siblings.findIndex((item) => item.id === episode.id);
  const previous = siblings[at - 1];
  const next = siblings[at + 1];

  // 읽은 자리는 멈춘 뒤와 닫을 때 저장한다. 스크롤마다 저장하면 느린 휴대폰에서 버벅인다.
  const saveTimer = useRef(0);
  const save = useCallback(() => {
    window.clearTimeout(saveTimer.current);
    if (!preview && progress.current > 0.005) markRead(episode.id, progress.current);
  }, [episode.id, preview]);
  const onProgress = useCallback((value: number) => {
    progress.current = value;
    window.clearTimeout(saveTimer.current);
    saveTimer.current = window.setTimeout(save, 500);
  }, [save]);
  useEffect(() => {
    const onHide = () => { if (document.hidden) save(); };
    document.addEventListener('visibilitychange', onHide);
    return () => { document.removeEventListener('visibilitychange', onHide); save(); };
  }, [save]);

  const onScrollDirection = useCallback((down: boolean) => setBars(!down), []);
  const toggleBars = useCallback(() => setBars((shown) => !shown), []);
  const changeMode = (to: ReadMode) => {
    if (to === shownMode) return;
    setStart(progress.current);
    setBars(true);
    if (preview) setPreviewMode(to);
    else updateReading((now) => ({ ...now, modes: { ...now.modes, [series.id]: to } }));
  };
  const restart = () => { progress.current = 0; setStart(0); setAgain((count) => count + 1); setAuto(false); };
  const nextSize = () => {
    const order = ['s', 'm', 'l'] as const;
    updateReading((now) => ({ ...now, size: order[(order.indexOf(now.size) + 1) % 3] ?? 'm' }));
  };

  const parts = { series, episode, next: preview ? undefined : next, onOpen, onAgain: restart, onClose };
  const flip = shownMode === 'flip';

  return createPortal(
    <dialog
      {...dialog} className={styles.viewer} aria-label={`${series.title} ${episode.number}화 ${episode.title}`} data-bars={bars || flip || undefined} data-mode={shownMode}
      style={{ '--series': series.color } as CSSProperties} onKeyDown={(event) => { if (event.key === 'Tab') setBars(true); }}
    >
      <header className={styles.top}>
        <button type="button" className={styles.icon} onClick={onClose} aria-label="닫고 목록으로"><ArrowLeft size={24} aria-hidden="true" /></button>
        <div className={styles.names}><small>{preview ? '미리보기 · ' : ''}{series.title}</small><b>{episode.number}화. {episode.title}</b></div>
        <div className={styles.modes} role="group" aria-label="보기 방식">
          <button type="button" aria-pressed={!flip} onClick={() => changeMode('scroll')}><ScrollText size={18} aria-hidden="true" /><span>스크롤</span></button>
          <button type="button" aria-pressed={flip} onClick={() => changeMode('flip')}><BookOpen size={18} aria-hidden="true" /><span>책넘김</span></button>
        </div>
      </header>

      <div className={styles.stage}>
        {episode.cuts ? (flip ? (
          <FlipReader
            key={`flip-${again}`} episode={episode} cuts={episode.cuts} start={start} auto={auto} onProgress={onProgress} onTap={toggleBars}
            cover={<TitlePage series={series} episode={episode} page />} end={<EndPage {...parts} page />}
          />
        ) : (
          <ScrollReader
            key={`scroll-${again}`} episode={episode} cuts={episode.cuts} size={reading.size} start={start} auto={auto}
            onProgress={onProgress} onTap={toggleBars} onScrollDirection={onScrollDirection}
            intro={<TitlePage series={series} episode={episode} />} end={<EndPage {...parts} />}
          />
        )) : (
          <div className={styles.waiting} role="status">
            <Emo id={error ? 'cry' : 'run'} className={styles.reactionEmo} />
            <p>{error ?? '그뚠이가 원고를 들고 뛰어오는 중…'}</p>
            {error && onRetry ? <button type="button" onClick={onRetry}><RotateCcw size={18} aria-hidden="true" />다시 불러오기</button> : null}
          </div>
        )}
      </div>

      <nav className={styles.bottom} aria-label="회차 이동">
        <button type="button" onClick={() => previous && onOpen(previous.id)} disabled={!previous || preview}><ChevronLeft size={20} aria-hidden="true" />이전 화</button>
        <button type="button" onClick={() => setAuto((on) => !on)} aria-pressed={auto} disabled={!episode.cuts}>
          {auto ? <Pause size={18} aria-hidden="true" /> : <Play size={18} aria-hidden="true" />}자동
        </button>
        {flip ? null : (
          <button type="button" className={styles.size} onClick={nextSize} aria-label={`그림 크기 ${SIZES[reading.size]}. 눌러서 바꾸기`}><ZoomIn size={18} aria-hidden="true" />{SIZES[reading.size]}</button>
        )}
        <button type="button" onClick={() => next && onOpen(next.id)} disabled={!next || preview}>다음 화<ChevronRight size={20} aria-hidden="true" /></button>
      </nav>
    </dialog>,
    document.body,
  );
}
