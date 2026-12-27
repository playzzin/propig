'use client';

import { useCallback, useEffect, useLayoutEffect, useMemo, useRef, useState, type CSSProperties, type KeyboardEvent, type PointerEvent, type ReactNode, type Ref } from 'react';
import { ChevronLeft, ChevronRight } from 'lucide-react';
import { useQuietMotion } from '@/components/corp/motion/Motion';
import { CutView } from './CutView';
import { keyboardFocus } from './screen';
import { steady, type ReaderCut, type ReaderEpisode } from './webtoonModel';
import styles from './FlipReader.module.css';

type Page = { kind: 'cover' } | { kind: 'cuts'; from: number; cuts: readonly ReaderCut[] } | { kind: 'end' };
type Frame = { width: number; height: number; double: boolean };

/** 종이가 휘는 마디 수. 많을수록 부드럽지만 한 쪽 그림을 그만큼 겹쳐 그린다. */
const FOLDS = 7;
const GAP = 0.024;
const clamp = (value: number, low: number, high: number) => Math.min(high, Math.max(low, value));

/** 화면에 맞는 책 크기. 가로로 넓은 화면은 두 쪽, 세로로 든 휴대폰은 한 쪽을 꽉 채운다. */
function measure(width: number, height: number, tall: number): Frame {
  const double = width >= 600 && width > height * 1.3;
  const ratio = double ? 1.42 : clamp(height / width, 1.25, Math.max(1.5, Math.min(2, tall)));
  const page = Math.min(double ? width / 2 : width, height / ratio);
  const folded = Math.max(FOLDS, Math.floor(page / FOLDS) * FOLDS);
  return { width: folded, height: Math.floor(folded * ratio), double };
}

/** 납작한 컷은 한 쪽에 여러 개를 쌓고, 긴 컷은 한 쪽을 혼자 쓴다. */
function paginate(cuts: readonly ReaderCut[], ratio: number): Page[] {
  const pages: Page[] = [{ kind: 'cover' }];
  let group: ReaderCut[] = [];
  let used = 0;
  let from = 0;
  const flush = (next: number) => {
    if (group.length) pages.push({ kind: 'cuts', from, cuts: group });
    group = [];
    used = 0;
    from = next;
  };
  cuts.forEach((cut, index) => {
    const height = cut.height / cut.width;
    const gap = cut.joined ? 0 : GAP;
    if (group.length && used + gap + height > ratio) flush(index);
    used += height + (group.length ? gap : 0);
    group.push(cut);
  });
  flush(cuts.length);
  pages.push({ kind: 'end' });
  return pages;
}

const pageOfCut = (pages: readonly Page[], cut: number) => Math.max(0, pages.findIndex((page) => page.kind === 'cuts' && cut >= page.from && cut < page.from + page.cuts.length));

function CutsPage({ page, frame, stage, live }: { page: Extract<Page, { kind: 'cuts' }>; frame: Frame; stage: 'wait' | 'on' | 'still'; live: boolean }) {
  const inner = frame.width * 0.94;
  const room = frame.height * 0.955;
  const heights = page.cuts.reduce((total, cut, index) => total + cut.height / cut.width + (index && !cut.joined ? GAP : 0), 0);
  const width = Math.floor(Math.min(inner, room / heights));
  return (
    <div className={styles.cuts}>
      {page.cuts.map((cut, index) => (
        <div key={cut.id} style={{ width, marginTop: index && !cut.joined ? Math.floor(width * GAP) : 0 }}>
          <CutView cut={{ ...steady(cut, page.cuts[index + 1]), enter: 'none' }} label={`${page.from + index + 1}번째 컷`} stage={stage} live={live} eager />
        </div>
      ))}
    </div>
  );
}

/** 넘어가는 종이 한 장. 마디마다 조금씩 더 꺾어 실제 종이처럼 휘게 한다. */
function Leaf({ frame, front, back, leaf }: { frame: Frame; front: ReactNode; back: ReactNode; leaf: Ref<HTMLDivElement> }) {
  const fold = frame.width / FOLDS;
  let rest: ReactNode = null;
  for (let index = FOLDS - 1; index >= 0; index -= 1) {
    rest = (
      <div className={styles.fold} data-first={index === 0 || undefined} style={{ width: fold, left: index === 0 ? 0 : fold }}>
        <div className={styles.side} data-side="front"><div style={{ width: frame.width, height: frame.height, translate: `${-index * fold}px 0` }}>{front}</div><i /></div>
        <div className={styles.side} data-side="back"><div style={{ width: frame.width, height: frame.height, translate: `${-(FOLDS - 1 - index) * fold}px 0` }}>{back}</div><i /></div>
        {rest}
      </div>
    );
  }
  return <div ref={leaf} className={styles.leaf} aria-hidden="true" inert style={{ width: frame.width, height: frame.height }}>{rest}</div>;
}

export function FlipReader({ episode, cuts, start, auto, onProgress, onTap, cover, end }: {
  episode: ReaderEpisode; cuts: readonly ReaderCut[]; start: number; auto: boolean;
  onProgress: (progress: number) => void; onTap: () => void; cover: ReactNode; end: ReactNode;
}) {
  const quiet = useQuietMotion();
  const stageRef = useRef<HTMLDivElement>(null);
  const bookRef = useRef<HTMLDivElement>(null);
  const leafRef = useRef<HTMLDivElement>(null);
  const [frame, setFrame] = useState<Frame | null>(null);
  const [firstCut, setFirstCut] = useState(() => (start <= 0 ? -1 : start >= 0.999 ? cuts.length : Math.round(start * (cuts.length - 1))));
  const [turn, setTurn] = useState<{ from: number; to: number } | null>(null);
  const [facing, setFacing] = useState(1);

  const tall = useMemo(() => Math.max(1.42, ...cuts.map((cut) => cut.height / cut.width)), [cuts]);
  useLayoutEffect(() => {
    const stage = stageRef.current;
    if (!stage) return undefined;
    const fit = () => {
      const { width, height } = stage.getBoundingClientRect();
      if (width < 40 || height < 40) return;
      const next = measure(width, height, tall);
      setFrame((now) => (now && now.width === next.width && now.height === next.height && now.double === next.double ? now : next));
    };
    fit();
    const observer = new ResizeObserver(fit);
    observer.observe(stage);
    return () => observer.disconnect();
  }, [tall]);

  const ratio = frame ? frame.height / frame.width : 1.42;
  const double = frame?.double ?? false;
  const pages = useMemo(() => paginate(cuts, ratio), [cuts, ratio]);
  // 펼침 하나에 두 쪽(표지는 혼자) 또는 한 쪽. 화면을 돌려 쪽 나눔이 바뀌어도 보던 컷은 그대로다.
  const last = double ? Math.floor(pages.length / 2) : pages.length - 1;
  const pageNow = firstCut < 0 ? 0 : firstCut >= cuts.length ? pages.length - 1 : pageOfCut(pages, firstCut);
  const spot = double ? Math.ceil(pageNow / 2) : pageNow;
  const leftOf = (at: number) => (double && at > 0 ? at * 2 - 1 : -1);
  const rightOf = (at: number) => (double ? at * 2 : at);

  const land = useCallback((at: number) => {
    const page = pages[double && at > 0 ? at * 2 - 1 : double ? 0 : at];
    setFirstCut(!page || page.kind === 'end' || at === last ? cuts.length : page.kind === 'cover' ? -1 : page.from);
  }, [cuts.length, double, last, pages]);

  useEffect(() => { onProgress(last ? spot / last : 1); }, [last, onProgress, spot]);

  /* ── 넘기는 움직임: 0 이 넘기기 전, 1 이 넘긴 뒤 ── */
  const motion = useRef({ p: 0, speed: 0, target: 0, frame: 0, from: 0, to: 0, active: false });

  const paint = useCallback((p: number) => {
    const leaf = leafRef.current;
    const book = bookRef.current;
    const { from, to } = motion.current;
    if (!book) return;
    if (leaf) {
      const lift = Math.sin(p * Math.PI);
      const bend = lift * (double ? 46 : 58);
      leaf.style.setProperty('--base', `${(-180 * p + bend * 0.6).toFixed(2)}deg`);
      leaf.style.setProperty('--bend', `${(-bend / (FOLDS - 1)).toFixed(3)}deg`);
      leaf.style.setProperty('--lift', lift.toFixed(3));
      // 한 쪽 보기에서는 왼쪽에 놓일 자리가 없으니 다 넘어갈 즈음 사라진다.
      leaf.style.setProperty('--fade', double ? '1' : clamp((1 - p) / 0.3, 0, 1).toFixed(3));
    }
    book.style.setProperty('--open', p.toFixed(3));
    // 표지만 보일 때는 책이 가운데에 있다가, 펼치면서 옆으로 자리를 잡는다.
    const shift = (at: number) => (!double ? 0 : at === 0 ? -0.25 : at === last && pages.length % 2 === 0 ? 0.25 : 0);
    const low = Math.min(from, to);
    const high = Math.max(from, to);
    book.style.setProperty('--shift', `${((shift(low) + (shift(high) - shift(low)) * p) * 100).toFixed(2)}%`);
  }, [double, last, pages.length]);

  const settle = useCallback(() => {
    const state = motion.current;
    window.cancelAnimationFrame(state.frame);
    if (!state.active) return;
    state.active = false;
    const forward = state.to > state.from;
    const done = forward ? state.target === 1 : state.target === 0;
    if (done) land(state.to);
    setTurn(null);
  }, [land]);

  const run = useCallback((target: number) => {
    const state = motion.current;
    state.target = target;
    window.cancelAnimationFrame(state.frame);
    let before = performance.now();
    const tick = (now: number) => {
      const dt = Math.min(0.032, (now - before) / 1000);
      before = now;
      state.speed += (62 * (state.target - state.p) - 14.5 * state.speed) * dt;
      state.p = clamp(state.p + state.speed * dt, 0, 1);
      paint(state.p);
      if (Math.abs(state.target - state.p) < 0.004 && Math.abs(state.speed) < 0.06) { settle(); return; }
      state.frame = window.requestAnimationFrame(tick);
    };
    state.frame = window.requestAnimationFrame(tick);
  }, [paint, settle]);

  const begin = useCallback((to: number) => {
    const state = motion.current;
    const from = spot;
    if (to === from || to < 0 || to > last) return false;
    setFacing(to > from ? 1 : -1);
    if (quiet) { land(to); return false; }
    Object.assign(state, { p: to > from ? 0 : 1, speed: 0, from, to, active: true });
    setTurn({ from, to });
    return true;
  }, [land, last, quiet, spot]);

  const queued = useRef<number | null>(null);
  const go = useCallback((to: number) => {
    const at = clamp(to, 0, last);
    // 넘어가는 중에 또 누르면 앞 장을 바로 내려놓고, 그다음 장을 이어서 넘긴다.
    if (motion.current.active) { queued.current = at; settle(); return; }
    if (begin(at)) run(at > spot ? 1 : 0);
  }, [begin, last, run, settle, spot]);
  const step = useCallback((dir: 1 | -1) => {
    const { active, to, from, target } = motion.current;
    const base = !active ? spot : (to > from) === (target === 1) ? to : from;
    go(base + dir);
  }, [go, spot]);
  useEffect(() => {
    if (turn || queued.current === null) return;
    const at = queued.current;
    queued.current = null;
    go(at);
  }, [go, turn]);

  // 새 종이가 그려지기 전에 첫 각도를 잡아 한 프레임도 튀지 않게 한다.
  useLayoutEffect(() => { if (turn) paint(motion.current.p); else { Object.assign(motion.current, { from: spot, to: spot }); paint(0); } }, [turn, paint, spot]);
  useEffect(() => {
    const state = motion.current;
    return () => { window.cancelAnimationFrame(state.frame); state.active = false; };
  }, []);
  useEffect(() => { stageRef.current?.focus({ preventScroll: true }); }, []);

  useEffect(() => {
    if (!auto || turn || spot >= last) return undefined;
    const timer = window.setTimeout(() => { if (!document.hidden) step(1); }, spot === 0 ? 2200 : 5200);
    return () => window.clearTimeout(timer);
  }, [auto, last, spot, step, turn]);

  /* ── 손으로 넘기기 ── */
  const drag = useRef<{ x: number; y: number; at: number; dir: 0 | 1 | -1; lastX: number; lastAt: number; speed: number } | null>(null);
  const zoomed = () => (window.visualViewport?.scale ?? 1) > 1.05;

  const onPointerDown = (event: PointerEvent<HTMLDivElement>) => {
    if (event.button !== 0 || !event.isPrimary || zoomed() || (event.target as Element).closest('a, button, input')) return;
    if (motion.current.active) settle();
    drag.current = { x: event.clientX, y: event.clientY, at: event.timeStamp, dir: 0, lastX: event.clientX, lastAt: event.timeStamp, speed: 0 };
  };
  const onPointerMove = (event: PointerEvent<HTMLDivElement>) => {
    const state = drag.current;
    if (!state || !frame) return;
    const dx = event.clientX - state.x;
    if (!state.dir) {
      if (Math.abs(dx) < 9 || Math.abs(dx) < Math.abs(event.clientY - state.y)) return;
      const dir = dx < 0 ? 1 : -1;
      if (!quiet && !begin(spot + dir)) { drag.current = null; return; }
      state.dir = dir;
      event.currentTarget.setPointerCapture(event.pointerId);
    }
    const span = event.timeStamp - state.lastAt;
    if (span > 0) state.speed = 0.6 * state.speed + 0.4 * ((event.clientX - state.lastX) / span);
    state.lastX = event.clientX;
    state.lastAt = event.timeStamp;
    if (quiet) return;
    const reach = clamp((state.dir === 1 ? -dx : dx) / (frame.width * (double ? 1.7 : 1.05)), 0, 1);
    motion.current.p = state.dir === 1 ? reach : 1 - reach;
    motion.current.speed = 0;
    paint(motion.current.p);
  };
  const onPointerEnd = (event: PointerEvent<HTMLDivElement>) => {
    const state = drag.current;
    drag.current = null;
    if (!state) return;
    const cancelled = event.type !== 'pointerup';
    if (!state.dir) {
      if (cancelled || Math.hypot(event.clientX - state.x, event.clientY - state.y) > 9 || event.timeStamp - state.at > 600) return;
      const bounds = event.currentTarget.getBoundingClientRect();
      const x = (event.clientX - bounds.left) / bounds.width;
      if (x < 0.32) step(-1);
      else if (x > (event.pointerType === 'mouse' ? 0.5 : 0.68)) step(1);
      else onTap();
      return;
    }
    if (quiet) { if (!cancelled) step(state.dir); return; }
    const flung = -state.speed * state.dir > 0.35;
    const reach = state.dir === 1 ? motion.current.p : 1 - motion.current.p;
    const commit = !cancelled && (flung || reach > 0.34);
    motion.current.speed = commit ? state.dir * 1.6 : 0;
    run(state.dir === 1 ? (commit ? 1 : 0) : (commit ? 0 : 1));
  };

  const onKeyDown = (event: KeyboardEvent<HTMLDivElement>) => {
    if (event.altKey || event.ctrlKey || event.metaKey || (event.target as Element).closest('a, button, input')) return;
    if (['ArrowRight', 'PageDown', ' '].includes(event.key)) step(1);
    else if (['ArrowLeft', 'PageUp'].includes(event.key)) step(-1);
    else if (event.key === 'Home') go(0);
    else if (event.key === 'End') go(last);
    else return;
    event.preventDefault();
  };

  /* ── 그리기 ── */
  // 새로 나올 쪽은 그림만 보이다가, 다 넘어온 뒤 말풍선과 그뚠이가 톡톡 뜬다.
  const shown = (index: number) => !turn || index === leftOf(turn.from) || index === rightOf(turn.from);
  const draw = (index: number, moving: boolean) => {
    const page = pages[index];
    if (!page || !frame) return null;
    if (page.kind === 'cover') return cover;
    if (page.kind === 'end') return end;
    return <CutsPage page={page} frame={frame} live={!moving} stage={!shown(index) ? 'wait' : moving || quiet ? 'still' : 'on'} />;
  };
  const side = (index: number, name: 'left' | 'right') => {
    const page = pages[index];
    if (!frame || !page) return null;
    return (
      <div key={index} className={styles.page} data-side={name} data-kind={page.kind} style={{ width: frame.width, height: frame.height }}>
        {draw(index, false)}
        {page.kind === 'cuts' ? <small className={styles.folio}>{index}</small> : null}
      </div>
    );
  };
  const low = turn ? Math.min(turn.from, turn.to) : spot;
  const high = turn ? Math.max(turn.from, turn.to) : spot;
  const sheet = (index: number, name: 'left' | 'right') => (
    <div className={styles.page} data-side={name} data-kind={pages[index]?.kind ?? 'blank'}>{draw(index, true)}</div>
  );
  const upcoming = pages.slice(rightOf(spot) + 1, rightOf(spot) + (double ? 5 : 3)).flatMap((page) => (page.kind === 'cuts' ? page.cuts : []));

  return (
    <div className={styles.root}>
      <div
        ref={stageRef} className={styles.stage} tabIndex={0} role="group" aria-roledescription="책"
        aria-label={`${episode.title} 책으로 보기. 좌우 화살표로 넘깁니다.`}
        {...keyboardFocus} onKeyDown={onKeyDown} onPointerDown={onPointerDown} onPointerMove={onPointerMove} onPointerUp={onPointerEnd} onPointerCancel={onPointerEnd}
      >
        {frame ? (
          <div ref={bookRef} className={styles.book} data-double={double || undefined} data-turning={turn ? '' : undefined}
            style={{ width: frame.width * (double ? 2 : 1), height: frame.height }}>
            {double ? side(leftOf(low), 'left') : null}
            {side(rightOf(high), 'right')}
            {turn ? <Leaf leaf={leafRef} frame={frame} front={sheet(rightOf(low), 'right')} back={double ? sheet(leftOf(high), 'left') : sheet(-1, 'left')} /> : null}
          </div>
        ) : null}
      </div>
      <div className={styles.preload} aria-hidden="true">{upcoming.map((cut) => <img key={cut.id} src={cut.src} alt="" width={1} height={1} />)}</div>
      <div className={styles.pager}>
        <button type="button" onClick={() => step(-1)} disabled={spot === 0} aria-label="이전 쪽"><ChevronLeft size={24} aria-hidden="true" /></button>
        <div className={styles.track} data-facing={facing} style={{ '--at': last ? spot / last : 1 } as CSSProperties}>
          <span className={styles.walker} aria-hidden="true"><img key={spot} src="/images/corp/staff/gddooni/motion/commute.webp" alt="" /></span>
          <input type="range" min={0} max={last} step={1} value={turn ? turn.to : spot} aria-label="쪽 이동" aria-valuetext={`${last + 1}장 중 ${spot + 1}장째`}
            onChange={(event) => go(Number(event.currentTarget.value))} />
        </div>
        <button type="button" onClick={() => step(1)} disabled={spot === last} aria-label="다음 쪽"><ChevronRight size={24} aria-hidden="true" /></button>
        <span className={styles.count} aria-live="polite">{spot + 1} / {last + 1}</span>
      </div>
    </div>
  );
}
