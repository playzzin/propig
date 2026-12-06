'use client';

import Link from 'next/link';
import { useEffect, useMemo, useState } from 'react';
import { ChevronRight, CircleAlert, CircleCheck, RefreshCw } from 'lucide-react';
import manifest from '@/styles/geuttun/manifest.json';
import { resolveGeuttunTheme } from '@/lib/geuttunTheme';
import { useAuth } from '@/contexts/AuthContext';
import { db } from '@/firebase/config';
import { buildMinimapLayout, countRequests, placementOf, placementRect } from '@/lib/geuttunControl';
import type { ChangeRequestRecord } from '@/lib/geuttunChangeRequests';
import { deviceName, subscribeDevices, type DeviceDisplay, type DeviceRecord, type DeviceWidgetRecord } from '@/lib/geuttunDevices';
import { copyCountText, editableCopies, shownRequests } from '../retiredWidgets';
import { useAccountTheme, useDeviceBundles } from '../useManageData';
import { accentLabels, themeLabels } from './detail/WidgetOptions';
import { CachedNote, ConnectionStatus, DeviceIcon, LoadingList, OfflinePanel, SignedOut, StatePanel, kindLabels, lastSeenText, loadErrorText, useNow, useServerTimeout } from './deviceUi';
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
  const bundles = useDeviceBundles(uid, ids, { widgets: true, displays: true });
  const accountState = useAccountTheme(uid, attempt);
  const accountTheme = accountState.state === 'ready' ? accountState.value : null;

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
      <ul className={`${control.deviceCards} ${styles.section}`}>
        {current.devices.map(device => {
          const bundle = bundles[device.id];
          const look = resolveGeuttunTheme({ device: device.theme, account: accountTheme });
          const color = look.accent ? manifest.accents[look.accent as keyof typeof manifest.accents]?.accent : manifest.themes.find(entry => entry.id === look.theme)?.accent;
          return (
            <li key={device.id}>
              <Link className={control.deviceCard} href={`/propig/manage/devices/detail?id=${device.id}`} prefetch={false}>
                <DevicePreview kind={device.kind} widgets={bundle?.widgets ?? null} displays={bundle?.displays ?? null} />
                <div className={control.deviceCardBody}>
                  <div className={styles.cardHead}>
                    <DeviceIcon kind={device.kind} />
                    <div style={{ minWidth: 0 }}>
                      <h2 className={styles.name}>{deviceName(device)}</h2>
                      <p className={styles.meta}>{kindLabels[device.kind]}</p>
                    </div>
                  </div>
                  <p className={control.deviceFacts}>
                    <ConnectionStatus lastSeenAt={device.lastSeenAt} now={now} />
                    <span>마지막 연결 {lastSeenText(device.lastSeenAt, now)}</span>
                  </p>
                  <p className={control.deviceFacts}>
                    <span>{bundle?.widgets ? `위젯 ${copyCountText(device.kind, bundle.widgets)}` : '위젯 확인 중…'}</span>
                    <span className={control.themeSwatch}>
                      <i style={{ background: color }} aria-hidden="true" />
                      {themeLabels[look.theme]}{look.accent ? ` · ${accentLabels[look.accent] ?? look.accent}` : ''}
                    </span>
                  </p>
                  <RequestLine device={device} requests={bundle?.requests ?? null} widgets={bundle?.widgets ?? null} now={now} />
                  <span className={control.cardCta}>위젯 관리<ChevronRight size={16} aria-hidden="true" /></span>
                </div>
              </Link>
            </li>
          );
        })}
      </ul>
    </>
  );
}

/** A small picture of the device: its screens with the widgets on them (Windows), or a phone with widget tiles. */
function DevicePreview({ kind, widgets, displays }: { kind: DeviceRecord['kind']; widgets: DeviceWidgetRecord[] | null; displays: DeviceDisplay[] | null }) {
  if (!widgets) return <div className={control.devicePreview} aria-hidden="true" />;
  if (kind === 'android') {
    const tiles = Math.min(6, widgets.length);
    return (
      <svg className={control.devicePreview} viewBox="0 0 60 100" aria-hidden="true">
        <rect className={control.previewScreen} x="8" y="4" width="44" height="92" rx="7" />
        {Array.from({ length: tiles }, (_, index) => (
          <rect key={index} className={control.previewWidget} x={index % 2 ? 31 : 13} y={12 + Math.floor(index / 2) * 18} width="16" height="14" rx="2" />
        ))}
      </svg>
    );
  }
  const shown = editableCopies('windows', widgets);
  const layout = buildMinimapLayout(displays ?? [], shown.map(placementOf));
  const pad = Math.max(layout.world.width, layout.world.height) * 0.04;
  const box = [layout.world.x - pad, layout.world.y - pad, layout.world.width + pad * 2, layout.world.height + pad * 2];
  return (
    <svg className={control.devicePreview} viewBox={box.join(' ')} preserveAspectRatio="xMidYMid meet" aria-hidden="true">
      {layout.displays.map(({ display }) => (
        <rect key={display.id} className={control.previewScreen} x={display.bounds.x} y={display.bounds.y} width={display.bounds.width} height={display.bounds.height} rx={pad / 2} />
      ))}
      {shown.map(widget => {
        const rect = placementRect(placementOf(widget), layout);
        return <rect key={widget.id} className={control.previewWidget} x={rect.x} y={rect.y} width={rect.width} height={rect.height} rx={pad / 4} />;
      })}
    </svg>
  );
}

/** The same request line on every device card: 확인 필요, 반영 중, or nothing waiting. */
function RequestLine({ device, requests, widgets, now }: {
  device: DeviceRecord;
  requests: ChangeRequestRecord[] | null;
  widgets: DeviceWidgetRecord[] | null;
  now: number;
}) {
  if (!requests || !widgets) return <p className={control.requestSummary}><span className={control.summaryChip}>요청 확인 중…</span></p>;
  const counts = countRequests(shownRequests(device.kind, requests, widgets), now);
  const waiting = counts.pending + counts.applying;
  return (
    <p className={control.requestSummary}>
      {counts.failed ? <span className={control.summaryChip} data-tone="attention"><CircleAlert size={14} aria-hidden="true" />확인 필요 {counts.failed}건</span> : null}
      {waiting ? <span className={control.summaryChip} data-tone="pending"><RefreshCw size={14} aria-hidden="true" />반영 중 {waiting}건</span> : null}
      {!waiting && !counts.failed ? <span className={control.summaryChip} data-tone="applied"><CircleCheck size={14} aria-hidden="true" />처리 중인 요청 없음</span> : null}
    </p>
  );
}
