'use client';

import { useCallback, useEffect, useLayoutEffect, useRef, useState, type ReactNode, type RefObject } from 'react';
import { PageTrail, useQuietMotion } from '@/components/corp/motion/Motion';
import { CutView } from './CutView';
import { keyboardFocus } from './screen';
import { steady, type ReaderCut, type ReaderEpisode } from './webtoonModel';
import styles from './Viewer.module.css';

/** 자기 자리가 가까워지면 그림을 받고, 화면에 들어오면 연출을 시작한다. */
function Slot({ cut, label, root, first }: { cut: ReaderCut; label: string; root: RefObject<HTMLElement | null>; first: boolean }) {
  const ref = useRef<HTMLDivElement>(null);
  const quiet = useQuietMotion();
  const [near, setNear] = useState(first);
  const [seen, setSeen] = useState(false);
  const [live, setLive] = useState(false);

  useEffect(() => {
    const node = ref.current;
    if (!node || !root.current) return undefined;
    const ahead = new IntersectionObserver(([entry]) => {
      if (!entry?.isIntersecting) return;
      setNear(true);
      ahead.disconnect();
    }, { root: root.current, rootMargin: '1600px 0px' });
    const inside = new IntersectionObserver(([entry]) => {
      setLive(Boolean(entry?.isIntersecting));
      // 빠르게 지나친 컷도 다시 올라오면 이미 그려져 있도록, 위로 지나간 컷은 등장한 것으로 친다.
      if (entry && (entry.isIntersecting || entry.boundingClientRect.top < (entry.rootBounds?.top ?? 0))) setSeen(true);
    }, { root: root.current, rootMargin: '0px 0px -14% 0px' });
    ahead.observe(node);
    inside.observe(node);
    return () => { ahead.disconnect(); inside.disconnect(); };
  }, [root]);

  return (
    <div ref={ref} className={styles.slot} data-joined={cut.joined || undefined}>
      <CutView cut={cut} label={label} load={near} live={live} stage={quiet ? 'still' : seen ? 'on' : 'wait'} eager={first} />
    </div>
  );
}

export function ScrollReader({ episode, cuts, size, start, auto, onProgress, onTap, onScrollDirection, intro, end }: {
  episode: ReaderEpisode; cuts: readonly ReaderCut[]; size: 's' | 'm' | 'l'; start: number; auto: boolean;
  onProgress: (progress: number) => void; onTap: () => void; onScrollDirection: (down: boolean) => void; intro: ReactNode; end: ReactNode;
}) {
  const root = useRef<HTMLDivElement>(null);
  const place = useRef(start);
  const quiet = useQuietMotion();

  // 자리가 그림 비율대로 잡혀 있어 그림을 받기 전에도 읽던 곳으로 바로 갈 수 있다.
  const settle = useCallback(() => {
    const node = root.current;
    if (node) node.scrollTop = place.current * (node.scrollHeight - node.clientHeight);
  }, []);
  useLayoutEffect(() => {
    const node = root.current;
    if (!node) return undefined;
    settle();
    // 휴대폰을 돌리면 그림 높이가 모두 바뀐다. 읽던 컷을 놓치지 않는다.
    let width = node.clientWidth;
    const observer = new ResizeObserver(() => {
      if (node.clientWidth === width) return;
      width = node.clientWidth;
      settle();
    });
    observer.observe(node);
    return () => observer.disconnect();
  }, [settle, size]);

  useEffect(() => {
    const node = root.current;
    if (!node) return undefined;
    // 대화창이 열린 뒤에야 높이가 생긴다. 위치를 읽기 전에 한 번 더 맞춘다.
    settle();
    let frame = 0;
    let last = node.scrollTop;
    const onScroll = () => {
      if (frame) return;
      frame = window.requestAnimationFrame(() => {
        frame = 0;
        const distance = node.scrollHeight - node.clientHeight;
        const top = node.scrollTop;
        place.current = distance > 0 ? Math.min(1, Math.max(0, top / distance)) : 1;
        onProgress(place.current);
        if (Math.abs(top - last) > 6) { onScrollDirection(top > last && top > 80 && place.current < 0.995); last = top; }
      });
    };
    node.addEventListener('scroll', onScroll, { passive: true });
    node.focus({ preventScroll: true });
    onScroll();
    return () => { node.removeEventListener('scroll', onScroll); window.cancelAnimationFrame(frame); };
  }, [onProgress, onScrollDirection, settle]);

  // 자동 보기: 손을 대거나 휠을 굴리는 동안은 독자가 이긴다.
  useEffect(() => {
    const node = root.current;
    if (!node || !auto) return undefined;
    let frame = 0;
    let last = 0;
    let rest = 0;
    let holdUntil = 0;
    const hold = () => { holdUntil = performance.now() + 1500; };
    const tick = (now: number) => {
      const dt = Math.min(60, last ? now - last : 16);
      last = now;
      if (now > holdUntil && !document.hidden) {
        rest += dt * Math.max(0.09, node.clientHeight / 9000);
        const step = Math.floor(rest);
        if (step) { node.scrollTop += step; rest -= step; }
      }
      frame = window.requestAnimationFrame(tick);
    };
    const events = ['wheel', 'touchstart', 'touchmove', 'pointerdown', 'keydown'] as const;
    events.forEach((name) => node.addEventListener(name, hold, { passive: true }));
    node.style.scrollBehavior = 'auto';
    frame = window.requestAnimationFrame(tick);
    return () => {
      window.cancelAnimationFrame(frame);
      node.style.scrollBehavior = '';
      events.forEach((name) => node.removeEventListener(name, hold));
    };
  }, [auto]);

  return (
    <div
      ref={root} data-trail-root="" className={styles.scroller} data-gap={episode.gap} data-size={size} tabIndex={0} role="region" aria-label={`${episode.title} 스크롤 보기`}
      {...keyboardFocus} onClick={(event) => { if (!(event.target as Element).closest('a, button')) onTap(); }}
    >
      <PageTrail cast="webtoonReader" quiet={quiet} />
      <div className={styles.strip}>
        {intro}
        {cuts.map((cut, index) => <Slot key={cut.id} cut={steady(cut, cuts[index + 1])} label={`${index + 1}번째 컷`} root={root} first={index < 2} />)}
        {end}
      </div>
    </div>
  );
}
