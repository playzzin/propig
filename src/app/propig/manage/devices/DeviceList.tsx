'use client';

import Link from 'next/link';
import { useEffect, useMemo, useState } from 'react';
import { ChevronRight } from 'lucide-react';
import { useAuth } from '@/contexts/AuthContext';
import { db } from '@/firebase/config';
import { countRequests } from '@/lib/geuttunControl';
import type { ChangeRequestRecord } from '@/lib/geuttunChangeRequests';
import { deviceName, subscribeDevices, type DeviceRecord, type DeviceWidgetRecord } from '@/lib/geuttunDevices';
import { copyCountText, shownRequests } from '../retiredWidgets';
import { useDeviceBundles } from '../useManageData';
import { CachedNote, ConnectionStatus, DeviceIcon, LoadingList, OfflinePanel, SignedOut, StatePanel, kindLabels, loadErrorText, useNow, useServerTimeout } from './deviceUi';
import control from '../Control.module.css';
import styles from '../ManageShell.module.css';

type ListState = { uid: string; devices: DeviceRecord[]; fromCache: boolean } | { uid: string; error: Error };

export default function DeviceList() {
  const { currentUser, loading } = useAuth();
  const uid = currentUser?.uid ?? null;
  const [state, setState] = useState<ListState | null>(null);
  const [attempt, setAttempt] = useState(0);
  const now = useNow();

  useEffect(() => {
    if (!uid) return;
    return subscribeDevices(db, uid, ({ value, fromCache }) => setState({ uid, devices: value, fromCache }), error => setState({ uid, error }));
  }, [uid, attempt]);

  const current = uid && state?.uid === uid ? state : null;
  const unconfirmedEmpty = current != null && 'devices' in current && current.fromCache && current.devices.length === 0;
  const offline = useServerTimeout(unconfirmedEmpty);
  const retry = () => { setState(null); setAttempt(value => value + 1); };
  const ids = useMemo(() => (current && 'devices' in current ? current.devices.map(device => device.id) : []), [current]);
  const bundles = useDeviceBundles(uid, ids, { widgets: true });

  if (loading) return <LoadingList />;
  if (!uid) return <SignedOut />;
  if (!current) return <LoadingList />;
  if ('error' in current) {
    return (
      <StatePanel title="기기를 불러오지 못했습니다" role="alert"
        actions={<button type="button" className={styles.button} onClick={retry}>다시 시도</button>}>
        {loadErrorText(current.error)}
      </StatePanel>
    );
  }
  if (unconfirmedEmpty) return offline ? <OfflinePanel retry={retry} /> : <LoadingList />;
  if (current.devices.length === 0) {
    return (
      <StatePanel title="아직 연결된 기기가 없습니다"
        actions={<Link className={styles.button} href="/propig/about" prefetch={false}>기기별 설치 안내</Link>}>
        그뚠뎃(Windows)이나 그뚠앱(Android)에서 이 계정으로 로그인하면 여기에 나타납니다. 위젯 배치는 각 기기에 저장되고, 이곳에는 사본이 표시됩니다.
      </StatePanel>
    );
  }

  return (
    <>
      {current.fromCache ? <CachedNote /> : null}
      <p className={styles.muted} role="status">연결된 기기 {current.devices.length}대 · 2분 안에 연결 기록이 있으면 연결됨으로 표시합니다.</p>
      <ul className={`${styles.grid} ${styles.section}`} style={{ listStyle: 'none', padding: 0, margin: '12px 0 0' }}>
        {current.devices.map(device => (
          <li key={device.id}>
            <Link className={styles.card} href={`/propig/manage/devices/detail?id=${device.id}`} prefetch={false}>
              <div className={styles.cardHead}>
                <DeviceIcon kind={device.kind} />
                <div style={{ minWidth: 0 }}>
                  <h2 className={styles.name}>{deviceName(device)}</h2>
                  <p className={styles.meta}>{kindLabels[device.kind]}</p>
                </div>
              </div>
              <ConnectionStatus lastSeenAt={device.lastSeenAt} now={now} />
              <p className={styles.meta}>
                <span>앱 {device.appVersion}</span>
                <span>{bundles[device.id]?.widgets ? `위젯 ${copyCountText(device.kind, bundles[device.id].widgets!)}` : '위젯 확인 중…'}</span>
              </p>
              <RequestLine device={device} requests={bundles[device.id]?.requests ?? null} widgets={bundles[device.id]?.widgets ?? null} now={now} />
              <span className={control.cardCta}>위젯 관리<ChevronRight size={16} aria-hidden="true" /></span>
            </Link>
          </li>
        ))}
      </ul>
    </>
  );
}

function RequestLine({ device, requests, widgets, now }: {
  device: DeviceRecord;
  requests: ChangeRequestRecord[] | null;
  widgets: DeviceWidgetRecord[] | null;
  now: number;
}) {
  if (!requests || !widgets) return null;
  const counts = countRequests(shownRequests(device.kind, requests, widgets), now);
  const waiting = counts.pending + counts.applying;
  if (!waiting && !counts.failed) return <p className={styles.meta}>처리 중인 요청 없음</p>;
  return (
    <p className={control.requestSummary}>
      {waiting ? <span className={control.summaryChip} data-tone="progress">기기 대기 {waiting}건</span> : null}
      {counts.failed ? <span className={control.summaryChip} data-tone="danger">확인 필요 {counts.failed}건</span> : null}
    </p>
  );
}
