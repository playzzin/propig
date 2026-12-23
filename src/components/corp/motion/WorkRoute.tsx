'use client';

import Link from 'next/link';
import { GddooniReaction } from '../CorpGuide';
import { useEffect, useId, useRef } from 'react';
import { useQuietMotion, useScene } from './Motion';
import styles from './WorkRoute.module.css';

function WorkDrawing({ step }: { step: number }) {
  return (
    <svg aria-hidden="true" viewBox="0 0 170 88" fill="none" stroke="#1b344a" strokeWidth="2.5" strokeLinecap="round" strokeLinejoin="round">
      {step === 0 && <>
        <rect x="28" y="14" width="94" height="61" rx="6" fill="#deedff" />
        <path stroke="#6f9ccc" d="M39 64V25h32v14h16V25h24v39H80V49H57v15H39Zm15-39v11h8m37 9v19" />
        <g className={styles.lens}>
          <circle cx="81" cy="40" r="21" fill="#ffffffb8" strokeWidth="4" />
          <path d="m97 56 18 17" strokeWidth="8" /><path d="M68 38q2-10 12-11" stroke="white" strokeWidth="4" />
        </g>
        <path className={styles.check} pathLength="1" d="m70 40 8 8 15-17" stroke="#008660" strokeWidth="5" />
      </>}
      {step === 1 && <>
        <path d="M20 73h130M116 54v14m-13 0h26" />
        <rect x="85" y="15" width="62" height="40" rx="6" fill="#fff" />
        {[0,1,2].map(i => <rect key={i} x={28 + i * 4} y={57 - i * 16} width="44" height="16" rx="4"
          className={styles.block} fill={['#66c9ae','#ffd65a','#ff9266'][i]} style={{ animationDelay: `${i * 210}ms` }} />)}
        <path className={styles.check} pathLength="1" d="m104 34 9 9 15-17" stroke="#008660" strokeWidth="5" />
      </>}
      {step === 2 && <>
        <path className={styles.rough} d="m18 58 15-15 10 16 15-32 11 15 10-10 9 21 11-12" stroke="#cb7245" strokeWidth="4" />
        <path className={styles.polished} pathLength="1" d="M18 58C53 58 50 27 75 35S95 29 123 32" stroke="#008660" strokeWidth="4" />
        <circle cx="120" cy="34" r="18" fill="white" />
        <path d="m120 23 10 6v10l-10 6-10-6V29Z" fill="#ffc849" />
        <path className={styles.wrench} d="M133 22a16 16 0 0 0-23 22L85 65a6 6 0 1 0 8 8l24-24a16 16 0 0 0 19-18l-12 10-9-5 1-10 9-6Z" fill="#a1bce6" />
      </>}
    </svg>
  );
}

type Step = { title: string; description: string; example: string; pose: string; item: string };

export function WorkRoute({ steps }: { steps: readonly Step[] }) {
  const maskId = useId();
  const quiet = useQuietMotion();
  const { ref, visible } = useScene<HTMLDivElement>();
  const route = useRef<SVGPathElement>(null);
  const walker = useRef<HTMLSpanElement>(null);
  const finish = useRef<HTMLAnchorElement>(null);
  useEffect(() => {
    const panel = ref.current;
    const main = panel?.closest('main');
    const path = route.current;
    const person = walker.current;
    const link = finish.current;
    if (!panel || !main || !path || !person || !link || !visible) return;

    const cards = Array.from(panel.querySelectorAll('li'));
    let distance = 0;
    let target = 0;
    let previous = 0;
    let frame = 0;
    let holdUntil = 0;
    let stops: number[] = [];
    let length = 0;
    const paint = () => {
      const point = path.getPointAtLength(distance);
      person.style.transform = `translate3d(${point.x}px,${point.y}px,0)`;
      panel.style.setProperty('--travel', String(distance / length));
      person.toggleAttribute('data-arrived', distance >= length - .1);
    };
    const advance = (now: number) => {
      frame = 0;
      const stride = length * Math.min(45, now - previous) / 1860;
      previous = now;
      if (now >= holdUntil) {
        const next = Math.min(target, distance + stride);
        const stop = stops.findIndex(x => x > distance && x <= next);
        if (stop >= 0) {
          distance = stops[stop];
          cards[stop].setAttribute('data-reached', '');
          person.dataset.act = String(stop);
          holdUntil = now + 560;
        } else {
          delete person.dataset.act;
          distance = next;
        }
        paint();
      }
      if (distance < target || now < holdUntil) frame = requestAnimationFrame(advance);
    };
    const onScroll = () => {
      // The first scroll can precede ResizeObserver. measure() sets the path and replays this scroll.
      if (length === 0) return;
      const bottom = main.getBoundingClientRect().bottom;
      const rect = panel.getBoundingClientRect();
      const progress = Math.min(1, Math.max(0, (bottom - rect.top) / (link.offsetTop + link.offsetHeight / 2)));
      target = progress * length;
      if (quiet) {
        cards.forEach(card => card.setAttribute('data-reached', ''));
        distance = length;
        paint();
      } else if (distance > target) {
        distance = target;
        holdUntil = 0;
        delete person.dataset.act;
        paint();
      } else if (!frame && distance < target) {
        previous = performance.now();
        frame = requestAnimationFrame(advance);
      }
    };
    const measure = () => {
      const fraction = length > 0 ? distance / length : 0;
      const vertical = window.matchMedia('(max-width: 760px)').matches;
      const list = panel.querySelector('ol')!;
      const points = cards.map(card => vertical
        ? [24, list.offsetTop + card.offsetTop + 46]
        : [list.offsetLeft + card.offsetLeft + card.offsetWidth / 2, 42]);
      const origin = vertical ? [24, 0] : [0, 42];
      const end = [link.offsetLeft - 36, link.offsetTop + link.offsetHeight / 2];
      const turns = vertical
        ? [[24, end[1]]]
        : [[panel.clientWidth + 9, 42], [panel.clientWidth + 9, link.offsetTop - 15], [end[0], link.offsetTop - 15]];
      const vertices = [origin, ...points, ...turns, end];
      stops = [];
      length = 0;
      vertices.forEach(([x,y], i) => {
        if (i === 0) return;
        length += Math.hypot(x - vertices[i - 1][0], y - vertices[i - 1][1]);
        if (i <= 3) stops.push(length);
      });
      const d = 'M' + vertices.map(point => point.join(' ')).join(' L');
      path.setAttribute('d', d);
      panel.querySelector('mask path')?.setAttribute('d', d);
      distance = fraction * length;
      onScroll();
      paint();
    };
    const resize = new ResizeObserver(measure);
    resize.observe(panel);
    main.addEventListener('scroll', onScroll, { passive: true });
    return () => {
      resize.disconnect();
      main.removeEventListener('scroll', onScroll);
      cancelAnimationFrame(frame);
    };
  }, [quiet, ref, visible]);

  return (
    <div className={styles.route} ref={ref} data-motion-scene>
      <svg className={styles.road} width="100%" height="100%" aria-hidden="true">
        <mask id={maskId} maskUnits="userSpaceOnUse" x="-2%" y="-2%" width="104%" height="104%">
          <path pathLength={1} stroke="white" strokeWidth="9" strokeDasharray="1" fill="none" />
        </mask>
        <path ref={route} mask={`url(#${maskId})`} stroke="#be812f" strokeWidth="3" strokeDasharray="3 8" strokeLinecap="round" fill="none" />
      </svg>
      <ol>
        {steps.map(({ title, description, example, pose, item }, index) => <li key={title}>
          <div className={styles.sketch}><WorkDrawing step={index} /><GddooniReaction pose={pose} item={item} size={66} /></div>
          <h3>{title}</h3><p>{description}</p><p className={styles.example}>{example}</p>
        </li>)}
      </ol>
      <span className={styles.walker} ref={walker} aria-hidden="true">
        <img loading="lazy" src="/images/corp/products/iot/gddooni-walk.webp" alt="" />
        <img loading="lazy" src="/images/corp/products/iot/gddooni-remote.webp" alt="" />
      </span>
      <Link ref={finish} href="/corp/partnership/business" className={styles.contact}>사업 제휴 문의 <span data-motion-arrow aria-hidden="true">↗</span></Link>
    </div>
  );
}
