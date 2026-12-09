'use client';

import Link from 'next/link';
import { useEffect, useState, type ReactNode } from 'react';
import { Monitor, Smartphone } from 'lucide-react';
import { isDeviceConnected, type DeviceKind } from '@/lib/geuttunDevices';
import styles from '../ManageShell.module.css';

export const kindLabels: Record<DeviceKind, string> = { windows: '그뚠뎃 · Windows', android: '그뚠앱 · Android' };

// Widget IDs reported by 그뚠뎃 (apps/habit-windows WidgetEntry.All) and 그뚠앱 (WidgetKind.kt; adds summary).
// habit-daily is the one habit tracker window (기록·통계·관리·설명서). habit-stats/manage/manual are reported only
// by older 그뚠뎃 builds that opened them as separate windows. Android still uses habit for 오늘 습관.
export const widgetLabels: Record<string, string> = {
  todo: '빠른 할 일', bucket: '버킷리스트', memo: '빠른 메모', habit: '오늘 습관', 'todo-planner': '할 일 일정표',
  'memo-workspace': '메모장', 'sticky-notes': '스티커 메모', 'habit-daily': '습관 트래커', 'habit-stats': '습관 통계',
  'habit-manage': '습관 관리', 'habit-manual': '습관 사용 설명서', system: '시스템 정보', clock: '시계·날씨', calendar: '달력',
  usage: 'AI 사용량', 'geuttun-xl': '그뚠XL', 'geuttun-n4': '그뚠N4', mirabox: 'MiraBox XL (이전 버전)', 'mirabox-n4': 'MiraBox N4 (이전 버전)', dock: '바로가기 독', market: '국내 증시',
  calculator: '계산기', summary: '오늘 요약', bookmarks: '스마트 북마크', dashboard: '대시보드', store: '상점', guide: '기기별 위젯 안내',
};

export function DeviceIcon({ kind, size = 20 }: { kind: DeviceKind; size?: number }) {
  const Icon = kind === 'windows' ? Monitor : Smartphone;
  return <span className={styles.icon}><Icon size={size} aria-label={kindLabels[kind]} /></span>;
}

/** Re-renders every 30 seconds so "연결됨" expires without a new snapshot. */
export function useNow(): number {
  const [now, setNow] = useState(() => Date.now());
  useEffect(() => {
    const timer = window.setInterval(() => setNow(Date.now()), 30_000);
    return () => window.clearInterval(timer);
  }, []);
  return now;
}

const dateTime = new Intl.DateTimeFormat('ko-KR', { month: 'long', day: 'numeric', hour: '2-digit', minute: '2-digit' });

/** True once a cache-only result has waited this long for the server. */
export function useServerTimeout(waiting: boolean, ms = 10_000): boolean {
  const [expired, setExpired] = useState(false);
  useEffect(() => {
    if (!waiting) return;
    const timer = window.setTimeout(() => setExpired(true), ms);
    return () => { window.clearTimeout(timer); setExpired(false); };
  }, [waiting, ms]);
  return waiting && expired;
}

export function OfflinePanel({ retry }: { retry: () => void }) {
  return (
    <StatePanel title="서버에 연결하지 못했습니다" role="alert"
      actions={<button type="button" className={styles.button} onClick={retry}>다시 시도</button>}>
      네트워크 연결을 확인해 주세요. 연결되면 기기 목록을 자동으로 불러옵니다.
    </StatePanel>
  );
}

export function CachedNote() {
  return <p className={`${styles.message} ${styles.muted}`} role="status">오프라인 상태입니다. 마지막으로 받은 정보를 표시합니다.</p>;
}

export function lastSeenText(lastSeenAt: Date | null, now: number): string {
  if (!lastSeenAt) return '연결 기록 없음';
  const minutes = Math.floor((now - lastSeenAt.getTime()) / 60_000);
  if (minutes < 1) return '방금 전';
  if (minutes < 60) return `${minutes}분 전`;
  if (minutes < 60 * 24) return `${Math.floor(minutes / 60)}시간 전`;
  return dateTime.format(lastSeenAt);
}

export function ConnectionStatus({ lastSeenAt, now }: { lastSeenAt: Date | null; now: number }) {
  const online = isDeviceConnected(lastSeenAt, now);
  return (
    <span className={`${styles.status} ${online ? styles.online : ''}`}>
      {online ? '연결됨' : `마지막 연결 ${lastSeenText(lastSeenAt, now)}`}
    </span>
  );
}

export function StatePanel({ title, children, actions, role }: { title: string; children: ReactNode; actions?: ReactNode; role?: 'alert' | 'status' }) {
  return (
    <section className={styles.panel} role={role}>
      <h2>{title}</h2>
      <p className={styles.muted}>{children}</p>
      {actions ? <div className={styles.panelActions}>{actions}</div> : null}
    </section>
  );
}

export function SignedOut() {
  return (
    <StatePanel title="로그인이 필요합니다" actions={<Link className={`${styles.button} ${styles.primary}`} href="/propig" prefetch={false}>대시보드에서 로그인</Link>}>
      내 기기 목록은 계정에 연결된 기기만 보여 줍니다. 로그인하지 않은 기기는 아무것도 올리지 않습니다.
    </StatePanel>
  );
}

export function LoadingList({ count = 3 }: { count?: number }) {
  return (
    <div className={styles.grid} aria-busy="true" aria-label="불러오는 중">
      {Array.from({ length: count }, (_, index) => <div key={index} className={styles.skeleton} />)}
    </div>
  );
}

export function loadErrorText(error: Error): string {
  return /permission/i.test(error.message)
    ? '이 계정으로 기기 정보를 읽을 권한이 없습니다. 다시 로그인해 주세요.'
    : '기기 정보를 불러오지 못했습니다. 네트워크를 확인한 뒤 다시 시도해 주세요.';
}
