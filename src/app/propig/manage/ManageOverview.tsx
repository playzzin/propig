'use client';

import Link from 'next/link';
import { useMemo, useState } from 'react';
import { Activity, Download, Layers, MonitorSmartphone, Palette, Rocket } from 'lucide-react';
import { useAuth } from '@/contexts/AuthContext';
import { countRequests, deviceHealth } from '@/lib/geuttunControl';
import { deviceName } from '@/lib/geuttunDevices';
import { CachedNote, LoadingList, OfflinePanel, SignedOut, StatePanel, lastSeenText, loadErrorText, useNow, useServerTimeout } from './devices/deviceUi';
import { shownRequests } from './retiredWidgets';
import { useDeviceBundles, useDevices } from './useManageData';
import styles from './ManageShell.module.css';
import control from './Control.module.css';

const links = [
  { href: '/propig/manage/devices', title: '내 기기', icon: MonitorSmartphone, text: '기기별 위젯 배치를 미니맵으로 보고 위치·크기·옵션 변경을 요청합니다.' },
  { href: '/propig/manage/themes', title: '테마', icon: Palette, text: '계정 기본 테마와 강조색을 고르고 테마 4종을 미리 봅니다.' },
  { href: '/propig/manage/presets', title: '조합', icon: Layers, text: '그뚠뎃 배치를 조합으로 저장하고 다른 PC로 보냅니다.' },
  { href: '/propig/manage/diagnostics', title: '진단', icon: Activity, text: '연결이 끊긴 기기, 오래된 위젯 사본, 곧 만료될 요청을 확인합니다.' },
  { href: '/propig/manage/backup', title: '백업', icon: Download, text: '그뚠 설정을 JSON 파일로 내려받습니다.' },
];

function Stat({ label, value, hint, tone }: { label: string; value: string; hint?: string; tone?: 'danger' | 'warning' }) {
  return (
    <li className={control.stat} data-tone={tone}>
      <span className={control.statLabel}>{label}</span>
      <span className={control.statValue}>{value}</span>
      {hint ? <span className={control.statHint}>{hint}</span> : null}
    </li>
  );
}

export default function ManageOverview() {
  const { currentUser, loading } = useAuth();
  const uid = currentUser?.uid ?? null;
  const [attempt, setAttempt] = useState(0);
  const now = useNow();
  const devices = useDevices(uid, attempt);
  const list = useMemo(() => (devices.state === 'ready' ? devices.value : []), [devices]);
  const ids = useMemo(() => list.map(device => device.id), [list]);
  const bundles = useDeviceBundles(uid, ids, { widgets: true });
  const unconfirmedEmpty = devices.state === 'ready' && devices.fromCache && devices.value.length === 0;
  const offline = useServerTimeout(unconfirmedEmpty);

  const linkCards = (
    <ul className={`${styles.grid} ${styles.section}`} style={{ listStyle: 'none', padding: 0 }}>
      {links.map(({ href, title, icon: Icon, text }) => (
        <li key={href}>
          <Link className={styles.card} href={href} prefetch={false}>
            <div className={styles.cardHead}>
              <span className={styles.icon}><Icon size={20} aria-hidden="true" /></span>
              <h2 className={styles.name}>{title}</h2>
            </div>
            <p className={styles.muted}>{text}</p>
          </Link>
        </li>
      ))}
    </ul>
  );

  if (loading) return <><LoadingList count={4} />{linkCards}</>;
  if (!uid) return <><SignedOut />{linkCards}</>;
  if (devices.state === 'loading') return <><LoadingList count={4} />{linkCards}</>;
  if (devices.state === 'error') {
    return (
      <StatePanel title="기기 정보를 불러오지 못했습니다" role="alert"
        actions={<button type="button" className={styles.button} onClick={() => setAttempt(value => value + 1)}>다시 시도</button>}>
        {loadErrorText(devices.error)}
      </StatePanel>
    );
  }
  if (unconfirmedEmpty) return offline ? <OfflinePanel retry={() => setAttempt(value => value + 1)} /> : <LoadingList count={4} />;

  const health = list.map(device => ({ device, health: deviceHealth(device.lastSeenAt, now) }));
  const connected = health.filter(entry => entry.health === 'connected').length;
  const stale = health.filter(entry => entry.health === 'stale');
  const loaded = ids.filter(id => bundles[id]?.requests && bundles[id]?.widgets);
  const counts = loaded.reduce((total, id) => {
    const kind = list.find(device => device.id === id)?.kind ?? 'android';
    const next = countRequests(shownRequests(kind, bundles[id].requests!, bundles[id].widgets), now);
    return { pending: total.pending + next.pending, applying: total.applying + next.applying, failed: total.failed + next.failed };
  }, { pending: 0, applying: 0, failed: 0 });
  const countsReady = loaded.length === ids.length;
  const value = (count: number) => (countsReady ? String(count) : '…');

  return (
    <>
      {devices.fromCache ? <CachedNote /> : null}
      <section aria-labelledby="overview-stats">
        <h2 id="overview-stats" className={styles.sectionTitle}>한눈에 보기</h2>
        <ul className={control.stats}>
          <Stat label="연결된 기기" value={`${connected} / ${list.length}`} hint="2분 안에 연결 기록이 있는 기기" />
          <Stat label="대기 중 요청" value={value(counts.pending)} hint="기기가 아직 받지 않음" />
          <Stat label="적용 중 요청" value={value(counts.applying)} hint="기기가 받아 적용하는 중" />
          <Stat label="실패한 요청" value={value(counts.failed)} hint="최근 7일 거절·만료" tone={counts.failed ? 'danger' : undefined} />
          <Stat label="오래 연결되지 않은 기기" value={String(stale.length)} hint="3일 넘게 연결 기록 없음" tone={stale.length ? 'warning' : undefined} />
        </ul>
        {list.length === 0 ? (
          <Link className={styles.card} style={{ marginTop: 12 }} href="/propig/about#start" prefetch={false} data-overview-empty="start">
            <div className={styles.cardHead}>
              <span className={styles.icon}><Rocket size={20} aria-hidden="true" /></span>
              <h3 className={styles.name}>첫 기기 연결하기</h3>
            </div>
            <p className={styles.muted}>아직 연결된 기기가 없습니다. 그뚠뎃(Windows)이나 그뚠앱(Android)을 설치하고 이 계정으로 로그인하면 여기에 나타납니다. 시작하기 안내에서 설치부터 위젯 추가까지 차례로 따라 해 보세요.</p>
          </Link>
        ) : null}
        {stale.length ? (
          <ul className={control.issueList} style={{ marginTop: 12 }} aria-label="오래 연결되지 않은 기기">
            {stale.map(({ device }) => (
              <li key={device.id} className={control.issue}>
                <p><strong>{deviceName(device)}</strong> · 마지막 연결 {lastSeenText(device.lastSeenAt, now)}. 이 기기로 보낸 요청은 다시 연결될 때 처리됩니다.</p>
                <Link href={`/propig/manage/devices/detail?id=${device.id}`} prefetch={false}>기기 보기</Link>
              </li>
            ))}
          </ul>
        ) : null}
      </section>
      {linkCards}
    </>
  );
}
