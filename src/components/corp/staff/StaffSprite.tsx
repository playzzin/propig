import {
  createContext, memo, useCallback, useContext, useEffect, useEffectEvent,
  useRef, useState, useSyncExternalStore, type ReactNode, type RefObject,
} from 'react';
import { useQuietMotion } from '../motion/Motion';
import type { Style } from './StaffShared';
import styles from './StaffSprite.module.css';

const media = '(max-width: 720px)';
function subscribeScreen(callback: () => void) {
  const screen = window.matchMedia(media);
  screen.addEventListener('change', callback);
  return () => screen.removeEventListener('change', callback);
}
export function useStaffMobile() {
  return useSyncExternalStore(subscribeScreen, () => window.matchMedia(media).matches, () => true);
}

// Pause the remaining time, including when a tab is hidden, without running a polling loop.
export function useStaffDelay(enabled: boolean, delay: number, step: string | number, onFinish: () => void) {
  const timer = useRef({ step, delay, left: delay });
  const finish = useEffectEvent(onFinish);
  useEffect(() => {
    if (timer.current.step !== step || timer.current.delay !== delay) {
      timer.current = { step, delay, left: delay };
    }
    if (!enabled) return;
    const clock = timer.current;
    const start = performance.now();
    let fired = false;
    const handle = window.setTimeout(() => {
      fired = true;
      clock.left = delay;
      finish();
    }, clock.left);
    return () => {
      window.clearTimeout(handle);
      if (!fired) clock.left = Math.max(0, clock.left - (performance.now() - start));
    };
  }, [enabled, step, delay]);
}

const staffIds = new Set(['commute', 'sit', 'nod', 'yes', 'stamp', 'leave', 'overtime', 'face-clone', 'face-human']);
const story = '/images/corp/story';
export const itemSrc = (name: string) => `${story}/items/${name}.webp`;
const asset = (name: string, thumb = false) => {
  if (name.startsWith('/')) return name;
  const folder = staffIds.has(name) ? '/images/corp/staff/gddooni/motion' : story + '/emoticons';
  return `${folder}/${thumb ? 'thumb/' : ''}${name}.webp`;
};

// Keep the decoded image alive across short-lived seats and repeated scenes.
// An unsuccessful request must not prevent a later attempt.
const prepared = new Map<string, HTMLImageElement>();
const firstActions = new Set(['commute', 'yes', 'bow', 'cry', 'face-human', 'hello', 'nod']);
function preload(url: string, priority: 'high' | 'auto' | 'low') {
  if (prepared.has(url)) return;
  const image = new Image();
  prepared.set(url, image);
  image.fetchPriority = priority;
  image.src = url;
  void image.decode().catch(() => prepared.delete(url));
}

export function useStaffPreload(ref: RefObject<HTMLElement | null>, ...ids: string[]) {
  const animate = useContext(Budget) !== null;
  const names = ids.join(' ');
  useEffect(() => {
    const element = ref.current;
    if (!element) return;
    const observer = new IntersectionObserver(([entry]) => {
      if (!entry.isIntersecting) return;
      observer.disconnect();
      // Later actions such as the night shift must not crowd out the first visible frame.
      const bounds = element.closest('main')?.getBoundingClientRect();
      const inView = bounds && entry.boundingClientRect.top < bounds.bottom && entry.boundingClientRect.bottom > bounds.top;
      for (const name of names.split(' ')) {
        const first = firstActions.has(name);
        preload(asset(name, true), inView ? 'auto' : 'low');
        if (animate) preload(asset(name), first && inView ? 'high' : 'low');
      }
    }, { root: element.closest('main'), rootMargin: '240px 0px' });
    observer.observe(element);
    return () => observer.disconnect();
  }, [ref, names, animate]);
}

type Props = {
  src: string;
  thumb?: string;
  frames?: number;
  ms?: number;
  repeat?: boolean;
  seq?: 'loop' | 'hold1' | 'hold3' | 'tail';
  play: boolean;
  priority?: boolean;
  size?: number | string;
  flip?: boolean;
  className?: string;
};

// Only requested sprites subscribe. A single observer budgets overlapping scenes and tall grids.
function createPool() {
  let observer: IntersectionObserver | undefined;
  const watchers = new Map<Element, (playing: boolean) => void>();
  const visible = new Set<Element>();
  const priority = new Set<Element>();
  let active = new Set<Element>();
  function refresh() {
    const cap = window.matchMedia(media).matches ? 12 : 24;
    // Reserve the answer's slot first, then preserve entry order for ordinary sprites.
    const queue = [...visible];
    if (priority.size) queue.sort((a, b) => Number(priority.has(b)) - Number(priority.has(a)));
    const next = new Set(queue.slice(0, cap));
    for (const el of active) if (!next.has(el)) watchers.get(el)?.(false);
    for (const el of next) if (!active.has(el)) watchers.get(el)?.(true);
    active = next;
  }
  return (el: Element, urgent: boolean, update: (playing: boolean) => void) => {
    if (!observer) {
      observer = new IntersectionObserver(entries => {
        for (const entry of entries) {
          if (!watchers.has(entry.target)) continue;
          if (entry.isIntersecting) visible.add(entry.target);
          else visible.delete(entry.target);
        }
        refresh();
      }, { root: el.closest('main') });
      window.matchMedia(media).addEventListener('change', refresh);
    }
    watchers.set(el, update);
    if (urgent) priority.add(el);
    observer.observe(el);
    return () => {
      observer?.unobserve(el);
      watchers.delete(el);
      priority.delete(el);
      visible.delete(el);
      refresh();
      if (!watchers.size) {
        observer?.disconnect();
        observer = undefined;
        window.matchMedia(media).removeEventListener('change', refresh);
      }
    };
  };
}

const Budget = createContext<ReturnType<typeof createPool> | null>(null);
export function StaffSpriteProvider({ children }: { children: ReactNode }) {
  const [pool] = useState(createPool);
  const quiet = useQuietMotion();
  return <Budget.Provider value={quiet ? null : pool}>{children}</Budget.Provider>;
}

function Reel({ src, thumb, play, priority = false, frames = 4, ms = 1200, repeat = false, seq = 'loop', size = 96, flip, className }: Props) {
  const pool = useContext(Budget);
  const holder = useRef<HTMLSpanElement>(null);
  const granted = useRef(false);
  const subscribe = useCallback((notify: () => void) => {
    if (!play || !pool || !holder.current) return () => {};
    const release = pool(holder.current, priority, value => {
      granted.current = value;
      notify();
    });
    return () => { granted.current = false; release(); };
  }, [play, pool, priority]);
  const allowed = useSyncExternalStore(subscribe, () => granted.current, () => false);
  const active = Boolean(play && pool && allowed);
  const [decoded, setDecoded] = useState(false);
  // Decode the actual overlay too. Preloading alone cannot guarantee a painted frame.
  const decodeStrip = useCallback((image: HTMLImageElement | null) => {
    if (!image) return;
    let mounted = true;
    // A lazy image can reject decode() before the browser starts its request.
    const reveal = () => {
      void image.decode().then(() => {
        if (mounted) setDecoded(true);
      }, () => { /* Keep the still if the strip fails. */ });
    };
    if (image.complete && image.naturalWidth) reveal();
    else image.addEventListener('load', reveal, { once: true });
    return () => {
      mounted = false;
      image.removeEventListener('load', reveal);
      setDecoded(false);
    };
  }, []);
  const still = asset(thumb ?? src, true);
  return (
    <span ref={holder} aria-hidden="true" data-staff-sprite={src} data-playing={active && decoded || undefined}
      data-seq={seq} data-repeat={repeat || undefined} data-flip={flip || undefined} className={`${styles.sprite} ${className ?? ''}`}
      style={{ width: size, '--frames': frames, '--cycle': `${repeat ? Math.max(2000, ms) : ms}ms` } as Style}>
      <img className={styles.still} draggable={false} alt="" src={still} loading="lazy" decoding="async" />
      {active && <img key={src} ref={decodeStrip} className={styles.strip}
        draggable={false} alt="" loading="lazy" src={asset(src)} decoding="async" />}
    </span>
  );
}
export const StaffSprite = memo(Reel);
