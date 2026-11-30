'use client';

import { useState, useSyncExternalStore } from 'react';
import styles from './DevicePanels.module.css';

type Point = { at: number; value: number | null };
export type GraphSize = 'standard' | 'large' | 'hidden';

const capacity = 30;
const format = new Intl.NumberFormat('ko-KR', { maximumFractionDigits: 1 });
const time = new Intl.DateTimeFormat('ko-KR', { hour: '2-digit', minute: '2-digit', second: '2-digit', hourCycle: 'h23' });

const defaultSize = (): GraphSize => 'standard';
const graphChange = 'geuttun-system-graph-change';
function subscribeSize(update: () => void) {
  window.addEventListener('storage', update);
  window.addEventListener(graphChange, update);
  return () => {
    window.removeEventListener('storage', update);
    window.removeEventListener(graphChange, update);
  };
}

export function useGraphSize(browserScope?: string) {
  const key = browserScope && 'geuttun-system-graphs:v1:' + browserScope;
  const [temporary, setTemporary] = useState<GraphSize | null>(null);
  const stored = useSyncExternalStore(subscribeSize, (): GraphSize => {
    try {
      const size = key ? window.localStorage.getItem(key) : null;
      return size === 'large' || size === 'hidden' ? size : 'standard';
    } catch { return 'standard'; }
  }, defaultSize);
  function choose(size: GraphSize) {
    if (key) {
      try {
        window.localStorage.setItem(key, size);
        setTemporary(null);
        window.dispatchEvent(new Event(graphChange));
        return;
      } catch { /* Storage can be unavailable in a private browser. */ }
    }
    setTemporary(size);
  }
  return { size: temporary ?? stored, choose };
}

/** Keep sensor time, including gaps, so replayed snapshots do not extend the graph. */
export function appendReading(points: Point[], at: number | undefined, value: number | null): Point[] {
  if (!at || !Number.isFinite(at)) return points;
  const last = points.at(-1);
  if (last && at < last.at) return points;
  if (last?.at === at) {
    return last.value === value ? points : [...points.slice(0, -1), { at, value }];
  }
  return [...points.slice(1 - capacity), { at, value }];
}

export function SystemUsageHistory({ label, value, at, now, gapMs, size }: {
  label: string; value: number | null; at?: number; now: number; gapMs: number; size: GraphSize;
}) {
  const [previous, setPoints] = useState<Point[]>([]);
  const points = appendReading(previous, at, value);
  if (previous !== points) setPoints(points);

  if (size === 'hidden') return null;
  const readings = points.flatMap(point => point.value === null ? [] : [point.value]);
  const start = points[0]?.at ?? 0;
  const end = points.at(-1)?.at ?? start;
  const stale = value !== null && now - end > gapMs;
  const range = readings.length ? `최저 ${format.format(Math.min(...readings))}%, 최고 ${format.format(Math.max(...readings))}%` : '';
  const summary = readings.length
    ? `${label} 사용률 최근 측정 ${readings.length}회, ${time.format(start)}–${time.format(end)}, ${range}`
    : `${label} 사용률 측정값 없음`;
  let path = '';
  for (const [index, point] of points.entries()) {
    if (point.value === null) continue;
    const x = end === start ? 98 : 2 + 96 * (point.at - start) / (end - start);
    const y = 23 - 21 * point.value / 100;
    const before = points[index - 1];
    const continues = before && before.value !== null && point.at - before.at <= gapMs;
    path += `${continues ? 'L' : 'M'}${x.toFixed(2)},${y.toFixed(2)}${continues ? '' : 'h0'}`;
  }
  return <span className={styles.trend} data-widget-part="usage-history" data-size={size} data-stale={stale || undefined} title={summary}>
    {readings.length > 0 && <svg role="img" aria-label={summary} viewBox="0 0 100 25" preserveAspectRatio="none">
      <title>{summary}</title>
      <path className={styles.trendGrid} d="M0 12.5H100 M0 23.5H100" vectorEffect="non-scaling-stroke" />
      <path className={styles.trendTrace} d={path} vectorEffect="non-scaling-stroke" />
    </svg>}
    {(value === null || stale || readings.length < 2) && <small>{value === null ? '측정값 없음' : stale ? '이전 측정' : '수집 중'}</small>}
    {size === 'large' && readings.length >= 2 && <span className={styles.trendRange}>{range}</span>}
  </span>;
}
