'use client';

import { ArrowUpRight, BookOpen, ChevronLeft, ChevronRight, Maximize2, RotateCcw } from 'lucide-react';
import {
  useCallback, useEffect, useImperativeHandle, useRef, useState,
  type CSSProperties, type KeyboardEvent, type PointerEvent, type Ref,
} from 'react';
import { flushSync } from 'react-dom';
import { FOUNDER_STORY_BASE as base, episodes, founderBehindCount, founderSheets, type FounderSheet } from './founderStoryData';
import { useQuietMotion } from './motion/Motion';
import styles from './FounderStoryBook.module.css';

type Style = CSSProperties & Record<`--${string}`, string | number>;

const bookImage = (name: string) => `${base}/book/${name}.webp`;

/** 책장: 0 = 표지, 1~12 = 웹툰 한 쪽씩, 13 = 맺음 */
const SHEETS = founderSheets;
const LAST = SHEETS.length + 1;
const LEAVES = LAST + 1;
const TURN_MS = 900;
const FAST_MS = 420;
const RIFFLE_MS = 120;

/** 회차 번호 → 그 회차 본편이 실린 책장 */
export const leafOfEpisode = (episode: number) => 1 + SHEETS.findIndex((sheet) => sheet.kind === 'main' && sheet.episode === episode);

/** 지금 펼친 책장이 몇 화인지 (표지 · 맺음은 null) */
export const episodeOfPage = (page: number) => (page >= 1 && page <= SHEETS.length ? SHEETS[page - 1].episode : null);

export type FounderBookHandle = {
  /** 해당 책장까지 연달아 넘긴다 */
  goTo: (page: number) => void;
};

const TAB_COLORS = ['#f5b942', '#f0895a', '#5fb3f0', '#8b7cf6', '#4fc48a'];

function Cover() {
  return (
    <div className={styles.cover}>
      <small>GEUTTUN STORY</small>
      <strong>창업배경</strong>
      <span className={styles.coverLine}>화장실 있는 방, 내 오토바이,<br />그리고 한 대의 컴퓨터.</span>
      <span className={styles.coverArt}>
        <img src={`${base}/reading-guide-character.png`} alt="" width={196} height={196} />
      </span>
      <em>본편 {episodes.length}화 · 비하인드 {founderBehindCount}편</em>
      <span className={styles.coverHint}><BookOpen aria-hidden="true" />표지를 눌러 펼치기</span>
    </div>
  );
}

/** 웹툰 한 쪽. 좁은 화면(한 쪽 보기)에서는 머리말에 회차와 제목을 같이 보여 준다 */
function SheetPage({ sheet, order, load }: { sheet: FounderSheet; order: number; load: boolean }) {
  const [failed, setFailed] = useState(false);
  return (
    <div className={styles.sheet} data-kind={sheet.kind}>
      <div className={styles.sheetHead}>
        <small>{sheet.label}</small>
        <strong>{sheet.title}</strong>
      </div>
      <div className={styles.sheetArt}>
        {failed ? <span className={styles.sheetError} role="status">그림을 불러오지 못했습니다. ‘크게 보기’로 열어 주세요.</span> : null}
        {load && !failed ? (
          <img src={bookImage(sheet.file)} alt={`${sheet.label} — ${sheet.title}. ${sheet.summary}`} width={1024} height={1536} decoding="async" draggable={false} onError={() => setFailed(true)} />
        ) : null}
      </div>
      <div className={styles.sheetFoot}>
        <span>{order} / {SHEETS.length}</span>
        <a href={`${base}/${sheet.file}.png`} target="_blank" rel="noopener noreferrer">
          크게 보기<span className={styles.srOnly}> — {sheet.label} {sheet.title} (새 탭)</span><ArrowUpRight aria-hidden="true" />
        </a>
      </div>
    </div>
  );
}

/** 왼쪽 쪽: 다음 웹툰 쪽을 소개하는 글 */
function IntroPage({ sheet }: { sheet: FounderSheet }) {
  const main = sheet.kind === 'main';
  return (
    <div className={styles.intro} data-kind={sheet.kind} style={{ '--tab': TAB_COLORS[sheet.episode - 1] } as Style}>
      <span className={styles.introNo} aria-hidden="true">{main ? `0${sheet.episode}` : '+'}</span>
      <small>{main ? `${sheet.episode}화 · 본편` : `${sheet.episode}화 · 비하인드`}</small>
      <strong>{sheet.title}</strong>
      {sheet.description ? <em>{sheet.description}</em> : null}
      <span className={styles.introRule} aria-hidden="true" />
      <span className={styles.introSummary}>{sheet.summary}</span>
      {main ? (
        <span className={styles.introArt}><img src={bookImage(`guide-${sheet.episode}`)} alt="" width={320} height={320} loading="lazy" decoding="async" draggable={false} /></span>
      ) : <span className={styles.introQuote} aria-hidden="true">“ ”</span>}
    </div>
  );
}

function ThanksPage() {
  return (
    <div className={styles.intro} data-kind="thanks">
      <small>작가의 말</small>
      <strong>여기까지 읽어 주셔서<br />고맙습니다.</strong>
      <span className={styles.introRule} aria-hidden="true" />
      <span className={styles.introSummary}>웃자고 그렸지만 거의 다 실화입니다. 화장실 있는 방에서 시작한 이야기는 지금도 이어지고 있습니다.</span>
      <span className={styles.signature}><img src={bookImage('signature')} alt="그뚠이 서명" width={600} height={300} loading="lazy" decoding="async" draggable={false} /></span>
    </div>
  );
}

function EndPage({ onRestart }: { onRestart: () => void }) {
  return (
    <div className={styles.end}>
      <small>THE END?</small>
      <strong>끝이 아니라,<br />지금도 쓰는 중.</strong>
      <span>다음 화는 이 사이트를 만드는 오늘입니다.</span>
      <button type="button" onClick={onRestart}><RotateCcw aria-hidden="true" />처음부터 다시 읽기</button>
    </div>
  );
}

export default function FounderStoryBook({ ref, onPage }: { ref?: Ref<FounderBookHandle>; onPage?: (page: number) => void }) {
  const reduced = useQuietMotion();
  const rootRef = useRef<HTMLDivElement>(null);
  const bookRef = useRef<HTMLDivElement>(null);
  const leafEls = useRef<(HTMLDivElement | null)[]>([]);
  const pageRef = useRef(0);
  const riffle = useRef<number | null>(null);
  const timers = useRef<number[]>([]);
  const drag = useRef<{ startX: number; dir: 1 | -1; leaf: number; width: number; moved: boolean; progress: number } | null>(null);

  const [page, setPage] = useState(0);
  const [reach, setReach] = useState(2);
  const [flying, setFlying] = useState<number[]>([]);
  const [lift, setLift] = useState<number | null>(null);
  const [fast, setFast] = useState(false);
  const [narrow, setNarrow] = useState(false);
  const [wantSingle, setWantSingle] = useState(false);
  const [touched, setTouched] = useState(false);

  const single = narrow || wantSingle;

  // 좁은 화면에서는 한 쪽씩 넘긴다
  useEffect(() => {
    const root = rootRef.current;
    if (!root) return undefined;
    const observer = new ResizeObserver(([entry]) => setNarrow(entry.contentRect.width < 700));
    observer.observe(root);
    return () => observer.disconnect();
  }, []);

  useEffect(() => () => {
    if (riffle.current !== null) window.clearInterval(riffle.current);
    timers.current.forEach((id) => window.clearTimeout(id));
  }, []);

  const later = useCallback((run: () => void, ms: number) => {
    const id = window.setTimeout(() => {
      timers.current = timers.current.filter((item) => item !== id);
      run();
    }, ms);
    timers.current.push(id);
  }, []);

  /** 넘어가는 동안 그 책장을 맨 위로 올려 둔다 */
  const fly = useCallback((leaf: number, ms: number) => {
    setFlying((list) => [...list, leaf]);
    later(() => setFlying((list) => {
      const at = list.indexOf(leaf);
      return at < 0 ? list : [...list.slice(0, at), ...list.slice(at + 1)];
    }), ms + 80);
  }, [later]);

  /** 책장 한 장을 넘긴다 */
  const turnTo = useCallback((next: number, quick: boolean) => {
    const from = pageRef.current;
    const to = Math.min(LAST, Math.max(0, next));
    if (to === from) return;
    pageRef.current = to;
    setFast(quick);
    setPage(to);
    setReach((value) => Math.max(value, to + 2));
    fly(to > from ? from : from - 1, quick ? FAST_MS : TURN_MS);
    onPage?.(to);
  }, [fly, onPage]);

  /** 목표 책장까지 연달아 넘긴다 */
  const goTo = useCallback((target: number) => {
    const goal = Math.min(LAST, Math.max(0, target));
    if (riffle.current !== null) { window.clearInterval(riffle.current); riffle.current = null; }
    setTouched(true);
    const distance = Math.abs(goal - pageRef.current);
    if (distance === 0) return;
    if (distance === 1 || reduced) {
      // 한 장이거나 움직임을 줄여야 하면 바로 넘긴다
      if (reduced) { pageRef.current = goal; setPage(goal); setReach((value) => Math.max(value, goal + 2)); onPage?.(goal); } else turnTo(goal, false);
      return;
    }
    turnTo(pageRef.current + Math.sign(goal - pageRef.current), true);
    riffle.current = window.setInterval(() => {
      const now = pageRef.current;
      if (now === goal) {
        if (riffle.current !== null) window.clearInterval(riffle.current);
        riffle.current = null;
        later(() => setFast(false), FAST_MS);
        return;
      }
      turnTo(now + Math.sign(goal - now), true);
    }, RIFFLE_MS);
  }, [later, onPage, reduced, turnTo]);

  useImperativeHandle(ref, () => ({ goTo }), [goTo]);

  const step = (dir: 1 | -1) => {
    if (riffle.current !== null) return;
    setTouched(true);
    turnTo(pageRef.current + dir, false);
  };

  const onKeyDown = (event: KeyboardEvent<HTMLDivElement>) => {
    if ((event.target as Element).closest('a, button')) return;
    if (event.key === 'ArrowRight' || event.key === 'PageDown') { event.preventDefault(); step(1); }
    else if (event.key === 'ArrowLeft' || event.key === 'PageUp') { event.preventDefault(); step(-1); }
    else if (event.key === 'Home') { event.preventDefault(); goTo(0); }
    else if (event.key === 'End') { event.preventDefault(); goTo(LAST); }
  };

  /* ── 끌어서 넘기기: 손가락 · 마우스를 따라 책장이 돌아간다 ── */
  const maxAngle = single ? 112 : 180;

  const onPointerDown = (event: PointerEvent<HTMLDivElement>) => {
    if (event.button !== 0 || riffle.current !== null) return;
    if ((event.target as Element).closest('a, button')) return;
    const rect = event.currentTarget.getBoundingClientRect();
    const x = event.clientX - rect.left;
    const now = pageRef.current;
    const rightSide = single ? x > rect.width * 0.36 : x > rect.width / 2;
    if (!single && now === 0 && !rightSide) return;
    const dir: 1 | -1 = rightSide ? 1 : -1;
    if ((dir === 1 && now >= LAST) || (dir === -1 && now <= 0)) return;
    drag.current = { startX: event.clientX, dir, leaf: dir === 1 ? now : now - 1, width: single ? rect.width : rect.width / 2, moved: false, progress: 0 };
    event.currentTarget.setPointerCapture(event.pointerId);
  };

  const onPointerMove = (event: PointerEvent<HTMLDivElement>) => {
    const state = drag.current;
    if (!state) return;
    const dx = event.clientX - state.startX;
    if (!state.moved) {
      if (Math.abs(dx) < 8) return;
      state.moved = true;
      setTouched(true);
      setLift(state.leaf);
    }
    const leaf = leafEls.current[state.leaf];
    if (!leaf) return;
    state.progress = Math.min(1, Math.max(0, (state.dir === 1 ? -dx : dx) / (state.width * 0.9)));
    const angle = state.dir === 1 ? -maxAngle * state.progress : -maxAngle * (1 - state.progress);
    leaf.style.transition = 'none';
    leaf.style.transform = `rotateY(${angle}deg)`;
    leaf.style.visibility = 'visible';
    leaf.style.opacity = '1';
  };

  const onPointerEnd = (event: PointerEvent<HTMLDivElement>) => {
    const state = drag.current;
    drag.current = null;
    if (!state) return;
    if (!state.moved) {
      if (event.type === 'pointerup') step(state.dir);
      return;
    }
    const leaf = leafEls.current[state.leaf];
    const commit = event.type === 'pointerup' && state.progress > 0.28;
    // 놓는 순간의 각도에서 이어서 넘어가도록, 상태를 먼저 반영한 뒤 손으로 준 값을 걷어 낸다
    flushSync(() => {
      if (commit) turnTo(pageRef.current + state.dir, false);
      else fly(state.leaf, TURN_MS);
      setLift(null);
    });
    if (leaf) {
      leaf.style.transition = '';
      leaf.style.transform = '';
      leaf.style.visibility = '';
      leaf.style.opacity = '';
    }
  };

  const chapter = episodeOfPage(page);
  const current = page >= 1 && page <= SHEETS.length ? SHEETS[page - 1] : null;
  const status = page === 0 ? '표지' : current ? `${current.label}${current.kind === 'main' ? ' 본편' : ''} · ${current.title}` : '맺음말';

  return (
    <div
      ref={rootRef}
      className={styles.root}
      data-view={single ? 'single' : 'spread'}
      data-closed={page === 0 ? '' : undefined}
      data-fast={fast ? '' : undefined}
      data-hint={touched ? undefined : ''}
    >
      <div
        ref={bookRef}
        className={styles.book}
        role="group"
        aria-roledescription="책"
        aria-label="창업배경 웹툰 책. 좌우 화살표 키로 책장을 넘깁니다."
        tabIndex={0}
        onKeyDown={onKeyDown}
        onPointerDown={onPointerDown}
        onPointerMove={onPointerMove}
        onPointerUp={onPointerEnd}
        onPointerCancel={onPointerEnd}
      >
        <span className={styles.board} aria-hidden="true" />
        <span className={styles.ribbon} aria-hidden="true" />
        {Array.from({ length: LEAVES }, (_, i) => {
          const flipped = i < page;
          const inAir = flying.lastIndexOf(i);
          const zIndex = lift === i ? 90 : inAir >= 0 ? 60 + inAir : flipped ? i + 1 : LEAVES - i;
          const frontShown = i === page;
          const backShown = !single && i === page - 1;
          const next = i < SHEETS.length ? SHEETS[i] : null;
          return (
            <div
              key={i}
              ref={(node) => { leafEls.current[i] = node; }}
              className={styles.leaf}
              data-flipped={flipped ? '' : undefined}
              data-top={frontShown ? '' : undefined}
              data-under={backShown ? '' : undefined}
              data-turning={inAir >= 0 || lift === i ? '' : undefined}
              data-cover={i === 0 ? '' : undefined}
              style={{ zIndex }}
            >
              <div className={`${styles.face} ${styles.front}`} inert={!frontShown}>
                {i === 0 ? <Cover /> : null}
                {i >= 1 && i <= SHEETS.length ? <SheetPage sheet={SHEETS[i - 1]} order={i} load={i <= reach} /> : null}
                {i === LAST ? <EndPage onRestart={() => goTo(0)} /> : null}
                {i < LAST ? <span className={styles.corner} aria-hidden="true" /> : null}
              </div>
              <div className={`${styles.face} ${styles.back}`} inert={!backShown}>
                {next ? <IntroPage sheet={next} /> : null}
                {i === SHEETS.length ? <ThanksPage /> : null}
                {i < LAST ? <span className={styles.corner} aria-hidden="true" /> : null}
              </div>
            </div>
          );
        })}
        <div className={styles.indexTabs} role="group" aria-label="회차 책갈피">
          {episodes.map((episode, index) => (
            <button
              key={episode.title}
              type="button"
              style={{ '--tab': TAB_COLORS[index], '--i': index } as Style}
              aria-pressed={chapter === index + 1}
              aria-label={`${index + 1}화 ${episode.title} 펼치기`}
              onClick={() => goTo(leafOfEpisode(index + 1))}
            >
              {index + 1}화
            </button>
          ))}
        </div>
      </div>

      <div className={styles.controls}>
        <button type="button" className={styles.arrow} onClick={() => step(-1)} disabled={page === 0} aria-label="이전 장">
          <ChevronLeft aria-hidden="true" />
        </button>
        <div className={styles.progress}>
          <span className={styles.status} aria-live="polite">{status}</span>
          <div className={styles.dots} role="group" aria-label="책장 바로 가기">
            <button type="button" data-kind="cover" aria-pressed={page === 0} aria-label="표지로" onClick={() => goTo(0)} />
            {SHEETS.map((sheet, i) => (
              <button
                key={sheet.file}
                type="button"
                data-kind={sheet.kind}
                style={{ '--tab': TAB_COLORS[sheet.episode - 1] } as Style}
                aria-pressed={page === i + 1}
                aria-label={`${sheet.label}${sheet.kind === 'main' ? ' 본편' : ''} — ${sheet.title}`}
                onClick={() => goTo(i + 1)}
              />
            ))}
            <button type="button" data-kind="cover" aria-pressed={page === LAST} aria-label="맺음말로" onClick={() => goTo(LAST)} />
          </div>
        </div>
        <button type="button" className={styles.arrow} onClick={() => step(1)} disabled={page === LAST} aria-label="다음 장">
          <ChevronRight aria-hidden="true" />
        </button>
        {narrow ? null : (
          <button type="button" className={styles.viewToggle} onClick={() => setWantSingle((value) => !value)} aria-pressed={wantSingle}>
            {wantSingle ? <BookOpen aria-hidden="true" /> : <Maximize2 aria-hidden="true" />}
            {wantSingle ? '두 쪽 보기' : '한 쪽 크게'}
          </button>
        )}
      </div>
      <p className={styles.help}>책장을 누르거나 옆으로 끌면 넘어갑니다. 키보드 ← → 도 됩니다.</p>
    </div>
  );
}
