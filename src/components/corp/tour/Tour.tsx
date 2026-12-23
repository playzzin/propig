'use client';

import { useCallback, useEffect, useState, useSyncExternalStore, type ReactNode } from 'react';
import { BookOpen } from 'lucide-react';
import { acceptTransfer, readTour, rememberClue, serverSnapshot, showTour, startShort, subscribe } from './tourState';
import { stamps, type EggId } from './tourData';
import styles from './Tour.module.css';

export { coffeeAtDesk, markTransfer, takeCoffeeStamp } from './tourState';
export type { EggId } from './tourData';

export function useTour() {
  return useSyncExternalStore(subscribe, readTour, serverSnapshot);
}

const getPause = () => readTour().paused;
const inactive = () => false;
export function useTourPaused() {
  return useSyncExternalStore(subscribe, getPause, inactive);
}

export function useClue(id: EggId): [boolean, () => void] {
  const ready = useSyncExternalStore(subscribe, () => {
    const { clues, found } = readTour();
    return clues.includes(id) || found.includes(id);
  }, inactive);
  return [ready, useCallback(() => rememberClue(id), [id])];
}

export function useArrival(to: Parameters<typeof acceptTransfer>[0]) {
  const [arrived, setArrived] = useState<string | null>(null);
  useEffect(() => {
    const frame = window.requestAnimationFrame(() => setArrived(acceptTransfer(to)));
    return () => window.cancelAnimationFrame(frame);
  }, [to]);
  return arrived;
}

type CueProps = {
  egg: EggId;
  label: string;
  children: ReactNode;
  detail?: string;
  plain?: boolean;
  className?: string;
};

export function TourCue({ egg, label, children, detail, plain, className = '' }: CueProps) {
  const found = useSyncExternalStore(subscribe, () => readTour().found.includes(egg), inactive);
  return (
    <button type="button" className={`${styles.cue} ${className}`} aria-label={label} aria-haspopup="dialog"
      data-tour-egg={egg} data-tour-detail={detail} data-plain={plain || undefined} data-found={found || undefined}
      onClick={event => {
        // A WebKit tap can leave focus on the previous heading. The dialog
        // captures its return target as it opens, before any film is loaded.
        event.currentTarget.focus({ preventScroll: true });
        startShort(egg, detail);
      }}>
      {children}
    </button>
  );
}

export function TourBookButton() {
  const { found } = useTour();
  if (!found.length) return null;
  return (
    <button type="button" className={styles.bookButton} aria-haspopup="dialog" data-tour-book=""
      onClick={event => {
        event.currentTarget.focus({ preventScroll: true });
        showTour('book');
      }}>
      <BookOpen size={19} aria-hidden="true" />
      <b>견학 수첩</b><span>도장 {stamps(found)}/11 · 장면 {found.length}/22</span>
    </button>
  );
}
