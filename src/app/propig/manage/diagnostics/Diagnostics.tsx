'use client';

import Link from 'next/link';
import { useMemo, useState, type ReactNode } from 'react';
import { useAuth } from '@/contexts/AuthContext';
import { isChangeRequestExpired } from '@/lib/geuttunChangeRequests';
import { describeChanges, deviceHealth, requestsNearExpiry, widgetCopyIssues, type WidgetCopyIssue } from '@/lib/geuttunControl';
import { deviceName, type DeviceRecord } from '@/lib/geuttunDevices';
import { formatTime } from '../controlUi';
import RequestHistory from '../RequestHistory';
import { requestWidgetKinds, shownCopies, shownRequests } from '../retiredWidgets';
import { CachedNote, LoadingList, OfflinePanel, SignedOut, StatePanel, kindLabels, lastSeenText, loadErrorText, useNow, useServerTimeout, widgetLabels } from '../devices/deviceUi';
import { useDeviceBundles, useDevices } from '../useManageData';
import control from '../Control.module.css';
import styles from '../ManageShell.module.css';

const detailHref = (device: DeviceRecord) => `/propig/manage/devices/detail?id=${device.id}`;

export function issueText(issue: WidgetCopyIssue, kinds: Record<string, string>): string {
  switch (issue.kind) {
    case 'device-stale': return `기기가 3일 넘게 연결되지 않아 위젯 사본 ${issue.count}개가 실제와 다를 수 있습니다.`;
    case 'count-mismatch': return `기기가 보고한 위젯 수(${issue.reported})와 올라온 사본 수(${issue.copies})가 다릅니다. 다음 동기화 때 맞춰집니다.`;
    case 'unknown-monitor': {
      const kind = kinds[issue.widgetId];
      return `${kind ? widgetLabels[kind] ?? kind : issue.widgetId} 위젯이 기기가 더 이상 보고하지 않는 화면(${issue.monitor})에 있습니다.`;
    }
  }
}

function Section({ id, title, count, children }: { id: string; title: string; count: number | null; children: ReactNode }) {
  return (
    <section className={styles.section} aria-labelledby={id}>
      <h2 id={id} className={styles.sectionTitle}>{title}{count != null ? ` ${count}건` : ''}</h2>
      {children}
    </section>
  );
}

export default function Diagnostics() {
  const { currentUser, loading } = useAuth();
  const uid = currentUser?.uid ?? null;
  const [attempt, setAttempt] = useState(0);
  const now = useNow();
  const devices = useDevices(uid, attempt);
  const list = useMemo(() => (devices.state === 'ready' ? devices.value : []), [devices]);
  const ids = useMemo(() => list.map(device => device.id), [list]);
  const bundles = useDeviceBundles(uid, ids, { widgets: true, displays: true });
  const unconfirmedEmpty = devices.state === 'ready' && devices.fromCache && devices.value.length === 0;
  const offline = useServerTimeout(unconfirmedEmpty);
  const retry = () => setAttempt(value => value + 1);

  if (loading) return <LoadingList count={3} />;
  if (!uid) return <SignedOut />;
  if (devices.state === 'loading') return <LoadingList count={3} />;
  if (devices.state === 'error') {
    return (
      <StatePanel title="진단 정보를 불러오지 못했습니다" role="alert" actions={<button type="button" className={styles.button} onClick={retry}>다시 시도</button>}>
        {loadErrorText(devices.error)}
      </StatePanel>
    );
  }
  if (unconfirmedEmpty) return offline ? <OfflinePanel retry={retry} /> : <LoadingList count={3} />;
  if (list.length === 0) {
    return <StatePanel title="진단할 기기가 없습니다">그뚠뎃이나 그뚠앱에서 이 계정으로 로그인하면 연결 상태와 요청을 여기서 점검할 수 있습니다.</StatePanel>;
  }

  const allLoaded = ids.every(id => bundles[id]?.requests && bundles[id]?.widgets && (list.find(device => device.id === id)?.kind !== 'windows' || bundles[id]?.displays));
  const errors = ids.filter(id => bundles[id]?.error);
  const heartbeat = list
    .map(device => ({ device, health: deviceHealth(device.lastSeenAt, now) }))
    .filter(entry => entry.health !== 'connected');
  const copyIssues = list.flatMap(device => {
    const bundle = bundles[device.id];
    if (!bundle?.widgets) return [];
    const kinds = requestWidgetKinds(device.kind, bundle.widgets);
    return widgetCopyIssues(device, shownCopies(device.kind, bundle.widgets), bundle.displays, now).map((issue, index) => ({ device, issue, kinds, key: `${device.id}-${index}` }));
  });
  const expiring = list.flatMap(device => {
    const requests = shownRequests(device.kind, bundles[device.id]?.requests ?? [], bundles[device.id]?.widgets ?? null);
    const soon = requestsNearExpiry(requests, now).map(entry => ({ device, request: entry.request, expiresAt: entry.expiresAt, expired: false }));
    const lapsed = requests.filter(request => request.status === 'pending' && isChangeRequestExpired(request, now))
      .map(request => ({ device, request, expiresAt: null, expired: true }));
    return [...lapsed, ...soon];
  });

  return (
    <>
      {devices.fromCache ? <CachedNote /> : null}
      {!allLoaded ? <p className={control.note} role="status">기기별 정보를 불러오는 중…</p> : null}
      {errors.length ? <p className={`${control.note} ${control.error}`} role="alert">일부 기기 정보를 불러오지 못했습니다: {errors.map(id => deviceName(list.find(device => device.id === id)!)).join(', ')}</p> : null}

      <Section id="diag-heartbeat" title="연결이 늦은 기기" count={heartbeat.length}>
        {heartbeat.length === 0 ? <p className={control.note}>모든 기기가 2분 안에 연결 기록을 보냈습니다.</p> : (
          <ul className={control.issueList}>
            {heartbeat.map(({ device, health }) => (
              <li key={device.id} className={control.issue} data-tone={health === 'stale' ? 'danger' : undefined}>
                <p>
                  <strong>{deviceName(device)}</strong> ({kindLabels[device.kind]}) · 마지막 연결 {lastSeenText(device.lastSeenAt, now)}.
                  {health === 'stale' ? ' 3일 넘게 연결되지 않았습니다. 기기에서 앱이 켜져 있고 로그인되어 있는지 확인해 주세요.' : ' 하트비트가 늦습니다. 기기가 꺼져 있거나 오프라인일 수 있습니다.'}
                </p>
                <Link href={detailHref(device)} prefetch={false}>기기 보기</Link>
              </li>
            ))}
          </ul>
        )}
      </Section>

      <Section id="diag-copies" title="오래되었거나 맞지 않는 위젯 사본" count={allLoaded ? copyIssues.length : null}>
        {copyIssues.length === 0 ? <p className={control.note}>{allLoaded ? '위젯 사본에서 문제를 찾지 못했습니다.' : '확인하는 중…'}</p> : (
          <ul className={control.issueList}>
            {copyIssues.map(({ device, issue, kinds, key }) => (
              <li key={key} className={control.issue}>
                <p><strong>{deviceName(device)}</strong> · {issueText(issue, kinds)}</p>
                <Link href={detailHref(device)} prefetch={false}>기기 보기</Link>
              </li>
            ))}
          </ul>
        )}
      </Section>

      <Section id="diag-expiry" title="7일 만료가 가까운 요청" count={allLoaded ? expiring.length : null}>
        {expiring.length === 0 ? <p className={control.note}>{allLoaded ? '24시간 안에 만료될 대기 요청이 없습니다.' : '확인하는 중…'}</p> : (
          <ul className={control.issueList}>
            {expiring.map(({ device, request, expiresAt, expired }) => (
              <li key={`${device.id}/${request.id}`} className={control.issue} data-tone={expired ? 'danger' : undefined}>
                <p>
                  <strong>{deviceName(device)}</strong> · {request.target === 'device' ? '기기 설정' : '위젯'} 요청({describeChanges(request.changes)}) ·{' '}
                  {expired ? '7일이 지나 만료되었습니다. 기기가 연결되면 만료로 정리합니다.' : `${formatTime(expiresAt)}에 만료됩니다. 기기를 켜서 연결하면 적용됩니다.`}
                </p>
                <Link href={detailHref(device)} prefetch={false}>기기 보기</Link>
              </li>
            ))}
          </ul>
        )}
      </Section>

      <Section id="diag-history" title="기기별 요청 기록" count={null}>
        {list.map(device => {
          const bundle = bundles[device.id];
          const kinds = requestWidgetKinds(device.kind, bundle?.widgets ?? []);
          const requests = bundle?.requests && bundle.widgets ? shownRequests(device.kind, bundle.requests, bundle.widgets) : null;
          return (
            <details key={device.id} className={control.details}>
              <summary>{deviceName(device)} — 요청 {requests ? `${requests.length}건` : '불러오는 중'}</summary>
              {requests ? <RequestHistory requests={requests} widgetKinds={kinds} now={now} /> : <LoadingList count={1} />}
            </details>
          );
        })}
      </Section>
    </>
  );
}
