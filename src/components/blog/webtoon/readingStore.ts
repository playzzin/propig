import { useSyncExternalStore } from 'react';
import type { ReadMode } from './webtoonModel';

/** 읽던 자리, 고른 보기 방식, 그림 크기. 이 기기 브라우저에만 남는다. */
export type Reading = {
  /** 화 id → 읽은 만큼(0~1)과 마지막으로 본 때 */
  read: Record<string, { p: number; at: number }>;
  /** 시리즈 id → 독자가 고른 보기 방식 */
  modes: Record<string, ReadMode>;
  size: 's' | 'm' | 'l';
};

const KEY = 'geuttun-webtoon';
const EMPTY: Reading = { read: {}, modes: {}, size: 'm' };
const listeners = new Set<() => void>();
let current: Reading | null = null;

function load(): Reading {
  if (current) return current;
  try {
    const saved = JSON.parse(window.localStorage.getItem(KEY) ?? 'null') as Partial<Reading> | null;
    current = { read: saved?.read ?? {}, modes: saved?.modes ?? {}, size: saved?.size ?? 'm' };
  } catch {
    current = EMPTY;
  }
  return current;
}

export function updateReading(change: (reading: Reading) => Reading) {
  const next = change(load());
  const recent = Object.entries(next.read).sort(([, a], [, b]) => b.at - a.at).slice(0, 300);
  current = { ...next, read: Object.fromEntries(recent) };
  // 저장 공간이 막힌 브라우저에서도 이번 방문 동안은 기억한다.
  try { window.localStorage.setItem(KEY, JSON.stringify(current)); } catch { /* private mode */ }
  listeners.forEach((notify) => notify());
}

export const markRead = (id: string, p: number) => updateReading((reading) => ({ ...reading, read: { ...reading.read, [id]: { p, at: Date.now() } } }));
export const savedPosition = (id: string) => load().read[id]?.p ?? 0;

const subscribe = (notify: () => void) => {
  listeners.add(notify);
  return () => { listeners.delete(notify); };
};
export const useReading = () => useSyncExternalStore(subscribe, load, () => EMPTY);
