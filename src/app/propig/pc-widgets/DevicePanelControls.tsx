import { useSyncExternalStore } from 'react';
import type { LucideIcon } from 'lucide-react';
import styles from './DevicePanels.module.css';

export const dateFormat = new Intl.DateTimeFormat('ko-KR', {
  month: 'numeric', day: 'numeric', hour: '2-digit', minute: '2-digit', hourCycle: 'h23',
});
const measurementFormat = new Intl.DateTimeFormat('ko-KR', {
  year: 'numeric', month: 'numeric', day: 'numeric', hour: '2-digit', minute: '2-digit', second: '2-digit', hourCycle: 'h23',
});
export const numberFormat = new Intl.NumberFormat('ko-KR', { maximumFractionDigits: 1 });
export const minute = 60_000;

function subscribeClock(update: () => void) {
  const timer = window.setInterval(update, 10_000);
  return () => window.clearInterval(timer);
}

const getTime = () => Math.floor(Date.now() / 10_000) * 10_000;
const getServerTime = () => 0;

export function usePanelClock() {
  return useSyncExternalStore(subscribeClock, getTime, getServerTime);
}

export function timestamp(value: number | null | undefined) {
  if (!value || !Number.isFinite(value) || value < 0) return null;
  const ms = value < 1e11 ? value * 1000 : value;
  return ms <= 8.64e15 ? ms : null;
}

export function Stamp({ value, now, staleAfter, lastMeasurement = false }: {
  value?: number; now: number; staleAfter: number; lastMeasurement?: boolean;
}) {
  const at = timestamp(value);
  if (!at) return <span className={styles.stamp}>측정값 없음</span>;
  const stale = now - at > staleAfter;
  return (
    <span className={styles.stamp} data-stale={stale}>
      <span className={styles.dot} aria-hidden="true" />
      {lastMeasurement ? '마지막 측정' : stale ? '이전 측정' : '측정'}{' '}
      <time dateTime={new Date(at).toISOString()}>{(lastMeasurement ? measurementFormat : dateFormat).format(at)}</time>
    </span>
  );
}

export function PanelHeading({ icon: Icon, title }: { icon: LucideIcon; title: string }) {
  return (
    <h2 className={styles.title}>
      <span className={styles.titleIcon}><Icon size={19} strokeWidth={1.8} aria-hidden="true" /></span>
      {title}
    </h2>
  );
}

export function percent(value: number | null | undefined) {
  return typeof value === 'number' && Number.isFinite(value) && value >= 0 && value <= 100 ? value : null;
}

export function Meter({ label, value, detail }: { label: string; value: number | null | undefined; detail?: string }) {
  const amount = percent(value);
  return (
    <div className={styles.metric}>
      <div className={styles.metricLine}>
        <span>{label}</span>
        <strong>{amount === null ? '—' : `${numberFormat.format(amount)}%`}</strong>
      </div>
      {amount === null
        ? <span className={styles.emptyMeter} role="img" aria-label={`${label} 측정값 없음`} />
        : <progress className={styles.meter} max={100} value={amount} aria-label={label} />}
      {detail && <small>{detail}</small>}
    </div>
  );
}
