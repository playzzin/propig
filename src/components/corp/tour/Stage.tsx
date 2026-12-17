'use client';

import { ChevronLeft, ChevronRight, Pause, Play, RotateCcw, SkipForward } from 'lucide-react';
import { lazy, Suspense, useCallback, useEffect, useRef, useState, useSyncExternalStore, type ReactNode, type RefObject } from 'react';
import { useQuietMotion } from '../motion/Motion';
import { Seal } from './Seal';
import { useTour } from './Tour';
import { hasBonus, stops, titles, type EggId } from './tourData';
import { showTour, stampFrame } from './tourState';
import s from './Stage.module.css';

const Home = lazy(() => import('./HomeShorts'));
const Studio = lazy(() => import('./StudioShorts'));
const Partner = lazy(() => import('./PartnerShorts'));
const Workshop = lazy(() => import('./WorkshopShorts'));

export type SceneProps = {
  id: EggId;
  beat: 0 | 1 | 2 | 3;
  reduced: boolean;
  detail: string;
  bonus: boolean;
};

function listenVisible(listener: () => void) {
  document.addEventListener('visibilitychange', listener);
  return () => document.removeEventListener('visibilitychange', listener);
}
const visible = () => !document.hidden;
const unavailable = () => false;

// One deadline per cut. Tab switches and the pause key keep the remaining time,
// and a replay remounts the artwork without recording another discovery.
export function useFilm(durations: readonly number[], ready = true) {
  const quiet = useQuietMotion();
  const foreground = useSyncExternalStore(listenVisible, visible, unavailable);
  const [beat, setBeat] = useState(0);
  const [take, setTake] = useState(0);
  const [held, setHeld] = useState(false);
  const [manual, setManual] = useState(false);
  const remaining = useRef<{ beat: number; take: number; ms: number } | null>(null);
  const primary = useRef<HTMLButtonElement>(null);
  const last = beat === durations.length;
  const limit = durations.length;
  const keepFocus = useCallback((next: number) => {
    // A skip or the final Next button vanishes at the end. Retain keyboard
    // focus on the same control strip without stealing it from the close button.
    const button = primary.current;
    if (button && (next === limit || !next) && button.parentElement?.contains(document.activeElement)) {
      button.focus({ preventScroll: true });
    }
  }, [limit]);
  const playing = !held && !quiet && !last;
  const running = playing && ready && foreground;
  const duration = durations[beat];
  useEffect(() => {
    if (!running || duration == null) return;
    let timer: number | null = null;
    let time = duration;
    let start = 0;
    let finished = false;
    const pause = () => {
      if (timer === null || finished) return;
      window.clearTimeout(timer);
      timer = null;
      remaining.current = { beat, take, ms: Math.max(0, time - (performance.now() - start)) };
    };
    const resume = () => {
      if (timer !== null || finished || document.hidden) return;
      const saved = remaining.current;
      time = saved?.take === take && saved.beat === beat ? saved.ms : duration;
      start = performance.now();
      timer = window.setTimeout(() => {
        if (document.hidden) { pause(); return; }
        finished = true;
        remaining.current = null;
        keepFocus(beat + 1);
        setBeat(beat + 1);
      }, time);
    };
    // On a mobile tab freeze React's effect cleanup can run only on resume.
    // Save the remaining exposure synchronously before the page is suspended.
    const visibility = () => document.hidden ? pause() : resume();
    document.addEventListener('visibilitychange', visibility);
    document.addEventListener('freeze', pause);
    document.addEventListener('resume', resume);
    resume();
    return () => {
      pause();
      document.removeEventListener('visibilitychange', visibility);
      document.removeEventListener('freeze', pause);
      document.removeEventListener('resume', resume);
    };
  }, [beat, duration, keepFocus, running, take]);

  const go = (to: number, play = false) => {
    remaining.current = null;
    keepFocus(to);
    setHeld(!play);
    setManual(!play);
    setBeat(Math.min(durations.length, Math.max(0, to)));
    setTake(n => n + 1);
  };
  const controls = (
    <div className={s.controls} role="group" aria-label="장면 재생">
      <button type="button" onClick={() => go(beat - 1)} disabled={!beat} aria-label="이전 컷"><ChevronLeft /></button>
      <button type="button" ref={primary} onClick={() => {
        if (last) go(0, true);
        else if (quiet) go(beat + 1);
        else { setHeld(value => !value); setManual(false); }
      }}>
        {last ? <><RotateCcw />다시 보기</> : quiet ? <>다음 컷<ChevronRight /></>
          : playing ? <><Pause />일시정지</> : <><Play />계속 재생</>}
      </button>
      {!last && <>
        {!quiet && <button type="button" onClick={() => go(beat + 1)} aria-label="다음 컷"><ChevronRight /></button>}
        <button type="button" onClick={() => go(durations.length)} aria-label="마지막 컷으로 건너뛰기"><SkipForward /></button>
      </>}
      <span className={s.counter}>{beat + 1} / {durations.length + 1}</span>
    </div>
  );
  return { beat, take, quiet, last, controls, go, frozen: !foreground || (held && !last), playing, still: quiet || manual };
}

export function Panel({ children, lines, beat }: { children: ReactNode; lines: readonly ReactNode[]; beat: number }) {
  return (
    <div className={s.panel}>
      <div data-tour-art="" className={s.art} aria-hidden="true">{children}</div>
      <div className={s.caption}>
        {/* The longest subtitle reserves its own space at this width and text zoom. */}
        {lines.map((line, i) => <span key={i} aria-hidden="true">{line}</span>)}
        <div data-tour-caption="" aria-live="polite" aria-atomic="true">{lines[beat]}</div>
      </div>
    </div>
  );
}

function Projection({ frame, onReady, screen }: {
  frame: SceneProps;
  onReady: () => void;
  screen: RefObject<HTMLElement | null>;
}) {
  const group = Number(frame.id.slice(0, 2));
  const Short = group === 1 ? Home : group <= 4 ? Studio : group >= 6 && group <= 9 ? Partner : Workshop;
  // Wait for this short's actors, never the entire page. An interrupted download
  // must not stamp a page after the visitor has already closed the player.
  useEffect(() => {
    let raf = 0;
    let cancelled = false;
    let decoded = false;
    const ready = () => {
      cancelAnimationFrame(raf);
      if (decoded && !cancelled && !document.hidden) raf = requestAnimationFrame(() => {
        if (!cancelled && !document.hidden) onReady();
      });
    };
    const actors = [...(screen.current?.querySelectorAll<HTMLImageElement>('[data-tour-art] img') ?? [])];
    const reveal = () => {
      if (decoded || cancelled) return;
      decoded = true;
      ready();
    };
    // The vector artwork and the complete manual captions remain usable even
    // if a thumbnail cannot be fetched.
    const timeout = window.setTimeout(reveal, 3000);
    void Promise.allSettled(actors.map(actor => actor.decode())).then(reveal);
    document.addEventListener('visibilitychange', ready);
    return () => {
      cancelled = true;
      window.clearTimeout(timeout);
      cancelAnimationFrame(raf);
      document.removeEventListener('visibilitychange', ready);
    };
  }, [onReady, screen]);
  return <Short {...frame} />;
}

// Keep each silent-film punchline on screen until the visitor moves on.
// Longer exchanges allow the eye to go from the prop to the subtitle and back.
const cuts: Record<EggId, [number, number, number]> = {
  '01A': [1100, 1170, 1460], '01B': [1490, 1500, 1790],
  '02A': [1430, 1380, 1740], '02B': [1310, 1620, 1560],
  '03A': [1280, 2260, 2070], '03B': [1780, 1930, 1390],
  '04A': [1680, 1860, 1650], '04B': [1800, 2170, 1770],
  '05A': [1160, 1600, 1690], '05B': [1100, 1480, 1280],
  '06A': [1850, 1910, 2180], '06B': [2080, 1660, 2470],
  '07A': [1850, 1890, 1980], '07B': [1670, 1850, 2170],
  '08A': [2190, 1390, 1870], '08B': [2050, 1650, 1930],
  '09A': [1770, 1420, 2080], '09B': [1350, 1680, 2250],
  '10A': [1440, 1430, 1160], '10B': [1270, 1530, 1200],
  '11A': [1210, 1170, 1480], '11B': [1420, 1240, 1370],
};

export function ShortPlayer({ id }: { id: EggId }) {
  const screen = useRef<HTMLElement>(null);
  const [ready, setReady] = useState(false);
  const film = useFilm(cuts[id], ready);
  const { found, mark, detail } = useTour();
  const onReady = useCallback(() => {
    stampFrame(id);
    setReady(true);
  }, [id]);
  const index = Number(id.slice(0, 2)) - 1;
  const stop = stops[index];
  return (
    <section ref={screen} className={s.movie} data-tour-short={id} data-beat={film.beat}
      aria-busy={!ready} data-frozen={!ready || film.frozen || undefined} data-still={film.still || undefined}>
      <header className={s.heading}>
        <small>{stop.floor} · {stop.name}</small>
        <h2 id="tour-title">{titles[id]}</h2>
      </header>
      <Suspense fallback={<div className={s.loading} role="status">필름을 걸고 있어요…</div>}>
        <Projection key={film.take} onReady={onReady} screen={screen} frame={{
          id, beat: film.beat as SceneProps['beat'], bonus: hasBonus(id, found), reduced: film.quiet, detail,
        }} />
      </Suspense>
      {ready && <>
        {film.controls}
        <div className={s.bottom}>
          <div role="status" data-tour-mark={mark ?? 'again'}>
            {mark && <Seal index={index} total={mark === 'stamp' ? 1 : 2} small />}
            {mark === 'stamp' ? `${stop.stamp} 도장 쾅!` : mark === 'star' ? '뒷면에 별 하나!' : '수첩에 담긴 장면'}
          </div>
          <button type="button" data-tour-open-book="" onClick={() => showTour('book')}>견학 수첩 <b>{found.length}/22</b></button>
        </div>
      </>}
    </section>
  );
}
