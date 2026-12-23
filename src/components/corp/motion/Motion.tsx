'use client';

import { useEffect, useLayoutEffect, useRef, useState, useSyncExternalStore, type CSSProperties, type ReactNode, type RefObject } from 'react';
import styles from './Motion.module.css';
import { useTourPaused } from '../tour/Tour';

const preference = '(prefers-reduced-motion: reduce)';
const motionScenes = 'section, article, [data-motion-scene]';

function subscribePreference(notify: () => void) {
  const query = window.matchMedia(preference);
  query.addEventListener('change', notify);
  return () => query.removeEventListener('change', notify);
}

// Keep server-rendered action buttons inactive until React can handle the first click.
const subscribeHydration = () => () => {};

export function useCorpHydrated() {
  return useSyncExternalStore(subscribeHydration, () => true, () => false);
}

export function useQuietMotion() {
  return useSyncExternalStore(subscribePreference, () => window.matchMedia(preference).matches, () => true);
}

// One observer per scrolling page. Newly mounted tabs, dialogs and filtered cards join it too.
export function useMotionPage(existing?: RefObject<HTMLElement | null>, enabled = true) {
  const local = useRef<HTMLElement>(null);
  const rootRef = existing ?? local;
  const paused = useTourPaused();
  useLayoutEffect(() => {
    const root = rootRef.current;
    if (!root || !enabled) return;
    root.toggleAttribute('data-tour-paused', paused);
    return () => root.removeAttribute('data-tour-paused');
  }, [rootRef, paused, enabled]);
  useEffect(() => {
    const root = rootRef.current;
    if (!enabled || !root) return;
    root.classList.add(styles.scope);
    // On constrained devices, trim ambient effects only. Story cues keep their timing.
    const device = navigator as Navigator & { deviceMemory?: number; connection?: { saveData?: boolean } };
    const lite = device.connection?.saveData || (device.deviceMemory ?? 8) <= 2 ||
      (device.hardwareConcurrency || 8) <= 4 || window.matchMedia('(update: slow)').matches;
    root.toggleAttribute('data-motion-lite', lite);
    const onVisibility = () => root.toggleAttribute('data-motion-paused', document.hidden);
    const press = (event: PointerEvent | KeyboardEvent) => {
      if (event instanceof KeyboardEvent && (event.repeat || !['Enter', ' '].includes(event.key))) return;
      if (event instanceof PointerEvent && event.button !== 0) return;
      const control = event.target instanceof Element && event.target.closest('button:enabled, a[href]');
      if (!control || control.hasAttribute('data-tour-egg') || control.getAttribute('aria-disabled') === 'true' || window.matchMedia(preference).matches) return;
      control.animate([
        { scale: '1' }, { scale: '.97', offset: .53 }, { scale: '1.012', offset: .8 }, { scale: '1' },
      ], { duration: 220, easing: 'ease-out' });
    };
    root.addEventListener('pointerdown', press);
    root.addEventListener('keydown', press);
    onVisibility();
    document.addEventListener('visibilitychange', onVisibility);
    const observer = new IntersectionObserver(entries => {
      for (const entry of entries) {
        entry.target.toggleAttribute('data-motion-paused', !entry.isIntersecting);
        if (entry.isIntersecting) entry.target.setAttribute('data-motion-seen', '');
      }
    }, { root });
    const register = (element: Element) => {
      element.toggleAttribute('data-motion-paused', true);
      observer.observe(element);
    };
    root.querySelectorAll(motionScenes).forEach(register);
    const mutations = new MutationObserver(records => {
      for (const record of records) {
        for (const node of record.removedNodes) {
          if (!(node instanceof Element)) continue;
          if (node.matches(motionScenes)) observer.unobserve(node);
          node.querySelectorAll(motionScenes).forEach(element => observer.unobserve(element));
        }
        for (const node of record.addedNodes) {
          if (!(node instanceof Element)) continue;
          if (node.matches(motionScenes)) register(node);
          node.querySelectorAll(motionScenes).forEach(register);
        }
      }
    });
    mutations.observe(root, { childList: true, subtree: true });
    return () => {
      document.removeEventListener('visibilitychange', onVisibility);
      root.removeEventListener('pointerdown', press);
      root.removeEventListener('keydown', press);
      observer.disconnect();
      mutations.disconnect();
      root.classList.remove(styles.scope);
      root.removeAttribute('data-motion-lite');
      root.removeAttribute('data-motion-paused');
      root.querySelectorAll('[data-motion-paused]').forEach(node => node.removeAttribute('data-motion-paused'));
    };
  }, [enabled, rootRef]);
  return rootRef;
}

// The scrollport here is main, not the window. Browser lazy loading alone can
// fetch several screens of overlapping artwork before the first interaction.
// Prepare only the pictures a little ahead of the reader. Keep both controls
// and the box that reserves the picture's space in the initial document.
export function useNearbyArt<T extends HTMLElement>(container?: RefObject<T | null>) {
  const local = useRef<T>(null);
  const ref = container ?? local;
  const [near, setNear] = useState(false);
  useEffect(() => {
    const node = ref.current;
    if (!node || near) return;
    const observer = new IntersectionObserver(entries => {
      if (!entries.some(entry => entry.isIntersecting)) return;
      observer.disconnect();
      setNear(true);
    }, { root: node.closest('main'), rootMargin: '380px 0px' });
    observer.observe(node);
    return () => observer.disconnect();
  }, [ref, near]);
  return { ref, near };
}

// For scenes that also have a JS playhead, expose both first entry and current visibility.
export function useScene<T extends HTMLElement>(threshold = 0) {
  const ref = useRef<T>(null);
  const paused = useTourPaused();
  const [seen, setSeen] = useState(false);
  const [visible, setVisible] = useState(false);
  useEffect(() => {
    const element = ref.current;
    if (!element) return;
    let inside = false;
    const update = () => {
      const active = inside && !document.hidden;
      setVisible(active);
      if (active) setSeen(true);
    };
    const observer = new IntersectionObserver(([entry]) => {
      inside = entry.isIntersecting && entry.intersectionRatio >= threshold;
      update();
    }, { root: element.closest('main'), threshold });
    observer.observe(element);
    document.addEventListener('visibilitychange', update);
    return () => {
      observer.disconnect();
      document.removeEventListener('visibilitychange', update);
    };
  }, [threshold]);
  return { ref, seen, visible: visible && !paused };
}

export function PageTrail() {
  const ref = useRef<HTMLDivElement>(null);
  useLayoutEffect(() => {
    const rail = ref.current;
    const main = rail?.closest('main');
    if (!rail || !main) return;
    let frame = 0;
    let idle = 0;
    const paint = () => {
      frame = 0;
      const distance = main.scrollHeight - main.clientHeight;
      const progress = distance > 0 ? Math.min(1, Math.max(0, main.scrollTop / distance)) : 0;
      rail.hidden = distance <= 1;
      rail.style.setProperty('--progress', String(progress));
      rail.toggleAttribute('data-end', distance - main.scrollTop <= 1);
      rail.toggleAttribute('data-between', main.scrollTop > 1 && distance - main.scrollTop > 1);
    };
    const measure = () => {
      const bounds = main.getBoundingClientRect();
      rail.style.top = `${bounds.top}px`;
      rail.style.left = `${bounds.left}px`;
      rail.style.width = `${main.clientWidth}px`;
      rail.style.setProperty('--travel-width', `${main.clientWidth - 42}px`);
      paint();
    };
    const scroll = () => {
      if (!frame) frame = requestAnimationFrame(paint);
      if (!rail.hasAttribute('data-walking')) rail.setAttribute('data-walking', '');
      window.clearTimeout(idle);
      idle = window.setTimeout(() => rail.removeAttribute('data-walking'), 180);
    };
    const resize = new ResizeObserver(measure);
    resize.observe(main);
    for (const child of main.children) if (child !== rail) resize.observe(child);
    main.addEventListener('scroll', scroll, { passive: true });
    window.addEventListener('resize', measure);
    measure();
    return () => {
      main.removeEventListener('scroll', scroll);
      window.removeEventListener('resize', measure);
      resize.disconnect();
      window.clearTimeout(idle);
      cancelAnimationFrame(frame);
    };
  }, []);
  return (
    <div className={styles.rail} ref={ref} aria-hidden="true" data-page-trail="">
      <span>
        <img src="/images/corp/products/iot/gddooni-walk.webp" width="34" height="34" alt="" loading="lazy" fetchPriority="low" decoding="async" />
        <img src="/images/corp/products/iot/gddooni-sleep.webp" width="42" height="42" alt="" loading="lazy" fetchPriority="low" decoding="async" />
      </span>
    </div>
  );
}

export function RollingNumber({ value, delay = 0, revision }: { value: number | string; delay?: number; revision?: number }) {
  const label = String(value);
  return (
    <span className={styles.number} key={revision ?? label}>
      <span className={styles.accessible}>{label}</span>
      <span aria-hidden="true">{Array.from(label, (glyph, index) => {
        if (!/\d/.test(glyph)) return <span key={index} data-glyph={glyph} />;
        const strip = Array.from({ length: 7 }, (_, i) => (Number(glyph) + 4 * i + 3) % 10).join('\n');
        return <span key={index} className={styles.digit} style={{ '--roll-delay': `${delay + index * 55}ms` } as CSSProperties}>
          <span data-strip={strip} data-glyph={glyph} />
        </span>;
      })}</span>
    </span>
  );
}

export function Stamp({ children, delay = 0 }: { children: ReactNode; delay?: number }) {
  return <span className={styles.seal} style={{ '--stamp-delay': `${delay}ms` } as CSSProperties}>{children}</span>;
}

export function TypeLine({ text }: { text: string }) {
  const { ref, visible } = useScene<HTMLSpanElement>();
  const quiet = useQuietMotion();
  const [typed, setTyped] = useState(0);
  useEffect(() => {
    if (!visible || quiet || typed >= text.length) return;
    const timer = window.setTimeout(() => setTyped(typed + 1), Math.min(64, 1350 / text.length));
    return () => window.clearTimeout(timer);
  }, [typed, text, visible, quiet]);
  return (
    <span ref={ref} className={styles.type}>
      <span className={styles.accessible}>{text}</span>
      <span aria-hidden="true">{quiet ? text : text.slice(0, typed)}<span className={styles.caret} /></span>
    </span>
  );
}
