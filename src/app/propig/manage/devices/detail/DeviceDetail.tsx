'use client';

import Link from 'next/link';
import { useRouter, useSearchParams } from 'next/navigation';
import { useState, type FormEvent } from 'react';
import { useAuth } from '@/contexts/AuthContext';
import { db } from '@/firebase/config';
import type { ChangeRequestRecord } from '@/lib/geuttunChangeRequests';
import { isLegacyWindowsHabitWidget, latestRequestByWidget, windowsWidgetCopies } from '@/lib/geuttunControl';
import {
  DEVICE_DISPLAY_NAME_MAX,
  deviceName,
  isDeviceId,
  removeDevice,
  renameDevice,
  validateDisplayName,
  type DeviceRecord,
  type DeviceWidgetRecord,
} from '@/lib/geuttunDevices';
import { RequestStatus } from '../../controlUi';
import RequestHistory from '../../RequestHistory';
import { useAccountTheme, useChangeRequests, useDevice, useDeviceDisplays, useDeviceWidgets, usePresets } from '../../useManageData';
import { DeviceThemeForm, PresetDeployForm } from './DeviceSettings';
import LayoutMinimap from './LayoutMinimap';
import WidgetOptions from './WidgetOptions';
import control from '../../Control.module.css';
import { CachedNote, ConnectionStatus, DeviceIcon, LoadingList, OfflinePanel, SignedOut, StatePanel, kindLabels, lastSeenText, loadErrorText, useNow, useServerTimeout, widgetLabels } from '../deviceUi';
import styles from '../../ManageShell.module.css';

const backToList = <Link className={styles.button} href="/propig/manage/devices" prefetch={false}>내 기기 목록</Link>;

function widgetPosition(widget: DeviceWidgetRecord) {
  return `${widget.monitor ?? '주 화면'} · ${Math.round(widget.x)}, ${Math.round(widget.y)}`;
}

function widgetSize(widget: DeviceWidgetRecord) {
  return `${Math.round(widget.width)} × ${Math.round(widget.height)}`;
}

function WidgetTable({ widgets, kind }: { widgets: DeviceWidgetRecord[]; kind: DeviceRecord['kind'] }) {
  if (widgets.length === 0) {
    return (
      <p className={styles.muted}>
        {kind === 'android'
          ? '홈 화면 위젯 목록은 그뚠앱 홈 위젯 업데이트(3단계) 이후 표시됩니다.'
          : '이 기기에 열린 위젯이 없습니다. 그뚠뎃에서 위젯을 열면 몇 초 뒤 여기에 나타납니다.'}
      </p>
    );
  }
  const rows = widgets.map(widget => ({
    widget,
    name: kind === 'windows' && isLegacyWindowsHabitWidget(widget) ? widgetLabels['habit-daily'] : widgetLabels[widget.kind] ?? widget.kind,
    layer: widget.layer === 'topmost' ? '항상 위' : '바탕화면',
  }));
  return (
    <>
      <div className={styles.tableWrap}>
        <table className={styles.table}>
          <caption className="sr-only">위젯 설정 사본 (읽기 전용)</caption>
          <thead>
            <tr><th scope="col">위젯</th><th scope="col">모니터 · 위치</th><th scope="col">크기</th><th scope="col">층</th><th scope="col">잠금</th><th scope="col">불투명도</th><th scope="col">배율</th><th scope="col">표시 항목</th></tr>
          </thead>
          <tbody>
            {rows.map(({ widget, name, layer }) => (
              <tr key={widget.id}>
                <th scope="row">{name}</th>
                <td>{widgetPosition(widget)}</td>
                <td>{widgetSize(widget)}</td>
                <td>{layer}</td>
                <td>{widget.locked ? '잠금' : '-'}</td>
                <td>{widget.opacity}%</td>
                <td>{widget.scale}%</td>
                <td><span className={styles.chips}>{widget.items.length ? widget.items.map(item => <span key={item} className={styles.chip}>{item}</span>) : '-'}</span></td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
      <ul className={styles.mobileList} style={{ listStyle: 'none', padding: 0, margin: 0 }}>
        {rows.map(({ widget, name, layer }) => (
          <li key={widget.id} className={styles.card}>
            <h4 className={styles.name}>{name}</h4>
            <p className={styles.meta}>
              <span>{widgetPosition(widget)}</span><span>{widgetSize(widget)}</span><span>{layer}</span>
              {widget.locked ? <span>잠금</span> : null}<span>불투명도 {widget.opacity}%</span><span>배율 {widget.scale}%</span>
            </p>
            {widget.items.length ? <span className={styles.chips}>{widget.items.map(item => <span key={item} className={styles.chip}>{item}</span>)}</span> : null}
          </li>
        ))}
      </ul>
    </>
  );
}

function RenameForm({ uid, device }: { uid: string; device: DeviceRecord }) {
  const [value, setValue] = useState(device.displayName ?? '');
  const [message, setMessage] = useState<{ text: string; error: boolean } | null>(null);
  const [saving, setSaving] = useState(false);
  const problem = validateDisplayName(value);

  async function submit(event: FormEvent) {
    event.preventDefault();
    if (problem || saving) return;
    setSaving(true);
    setMessage(null);
    try {
      await renameDevice(db, uid, device.id, value);
      setMessage({ text: value.trim() ? '웹 표시 이름을 저장했습니다.' : '기기가 보고한 이름으로 표시합니다.', error: false });
    } catch (error) {
      setMessage({ text: error instanceof Error && /[가-힣]/.test(error.message) ? error.message : '이름을 저장하지 못했습니다.', error: true });
    } finally {
      setSaving(false);
    }
  }

  return (
    <form className={styles.form} onSubmit={submit}>
      <label className={styles.field}>
        웹 표시 이름
        <input className={styles.input} value={value} maxLength={DEVICE_DISPLAY_NAME_MAX + 10} placeholder={device.reportedName}
          onChange={event => setValue(event.target.value)} aria-invalid={problem ? true : undefined} aria-describedby="rename-help" />
      </label>
      <button type="submit" className={`${styles.button} ${styles.primary}`} disabled={Boolean(problem) || saving}>{saving ? '저장 중…' : '저장'}</button>
      <p id="rename-help" className={`${styles.message} ${problem || message?.error ? styles.error : styles.muted}`} role="status" style={{ flexBasis: '100%' }}>
        {problem ?? message?.text ?? `비워 두면 기기가 보고한 이름(${device.reportedName})을 씁니다. 기기에 저장된 이름은 바뀌지 않습니다.`}
      </p>
    </form>
  );
}

function RemoveDevice({ uid, device }: { uid: string; device: DeviceRecord }) {
  const router = useRouter();
  const [confirming, setConfirming] = useState(false);
  const [removing, setRemoving] = useState(false);
  const [failed, setFailed] = useState(false);

  async function remove() {
    setRemoving(true);
    setFailed(false);
    try {
      await removeDevice(db, uid, device.id);
      router.replace('/propig/manage/devices');
    } catch {
      setFailed(true);
      setRemoving(false);
    }
  }

  return (
    <div>
      <p className={styles.muted}>
        목록에서 빼면 이 기기의 연결 기록과 위젯 사본이 계정에서 지워집니다. 기기 안의 위젯 배치는 그대로이며, 이 기기가 같은 계정으로 다시 연결되면 목록에 다시 나타납니다.
      </p>
      <div className={styles.form} style={{ marginTop: 10 }}>
        {confirming ? (
          <>
            <button type="button" className={`${styles.button} ${styles.danger}`} onClick={() => void remove()} disabled={removing}>
              {removing ? '빼는 중…' : `${deviceName(device)} 목록에서 빼기`}
            </button>
            <button type="button" className={styles.button} onClick={() => setConfirming(false)} disabled={removing}>취소</button>
          </>
        ) : (
          <button type="button" className={`${styles.button} ${styles.danger}`} onClick={() => setConfirming(true)}>목록에서 빼기</button>
        )}
      </div>
      {failed ? <p className={`${styles.message} ${styles.error}`} role="alert">목록에서 빼지 못했습니다. 다시 시도해 주세요.</p> : null}
    </div>
  );
}


function AndroidWidgetList({ widgets, latest, selectedId, onSelect, now }: {
  widgets: DeviceWidgetRecord[];
  latest: Map<string, ChangeRequestRecord>;
  selectedId: string | null;
  onSelect: (id: string) => void;
  now: number;
}) {
  return (
    <>
      <p className={control.note}>Android 홈 화면 위젯의 위치와 크기는 런처가 정하므로 여기서 바꿀 수 없습니다. 위젯을 골라 표시 항목·테마·불투명도를 바꿀 수 있습니다.</p>
      <ul className={control.widgetList} aria-label="위젯과 요청 상태">
        {widgets.map(widget => {
          const request = latest.get(widget.id) ?? null;
          return (
            <li key={widget.id}>
              <button type="button" className={control.widgetRow} aria-pressed={widget.id === selectedId} onClick={() => onSelect(widget.id)}>
                <span className={control.widgetRowName}>{widgetLabels[widget.kind] ?? widget.kind}</span>
                <span className={control.widgetRowMeta}>불투명도 {widget.opacity}% · 항목 {widget.items.length}개 · 위치·크기 변경 불가</span>
              </button>
              {request ? <RequestStatus request={request} now={now} /> : <span className={control.widgetRowMeta}>요청 없음</span>}
            </li>
          );
        })}
      </ul>
    </>
  );
}

export default function DeviceDetail() {
  const params = useSearchParams();
  const rawId = params?.get('id') ?? '';
  const deviceId = isDeviceId(rawId) ? rawId : null;
  const { currentUser, loading } = useAuth();
  const uid = currentUser?.uid ?? null;
  const [attempt, setAttempt] = useState(0);
  const [selected, setSelected] = useState<string | null>(null);
  const now = useNow();
  const device = useDevice(uid, deviceId, attempt);
  const widgets = useDeviceWidgets(uid, deviceId, attempt);
  const record = device.state === 'ready' ? device.value : null;
  const displays = useDeviceDisplays(uid, record?.kind === 'windows' ? deviceId : null, attempt);
  const requests = useChangeRequests(uid, record ? deviceId : null, attempt);
  const presets = usePresets(record?.kind === 'windows' ? uid : null, attempt);
  const accountTheme = useAccountTheme(record ? uid : null, attempt);

  const unconfirmedMissing = device.state === 'ready' && device.fromCache && device.value == null;
  const offline = useServerTimeout(unconfirmedMissing);
  const retry = () => setAttempt(value => value + 1);

  if (!deviceId) return <StatePanel title="기기를 찾을 수 없습니다" actions={backToList}>주소가 올바르지 않습니다. 내 기기 목록에서 다시 선택해 주세요.</StatePanel>;
  if (loading) return <LoadingList count={2} />;
  if (!uid) return <SignedOut />;
  if (device.state === 'loading') return <LoadingList count={2} />;
  if (device.state === 'error') {
    return (
      <StatePanel title="기기를 불러오지 못했습니다" role="alert" actions={<>
        <button type="button" className={styles.button} onClick={retry}>다시 시도</button>
        {backToList}
      </>}>
        {loadErrorText(device.error)}
      </StatePanel>
    );
  }
  if (unconfirmedMissing) return offline ? <OfflinePanel retry={retry} /> : <LoadingList count={2} />;
  if (!record) {
    return <StatePanel title="목록에 없는 기기입니다" actions={backToList}>목록에서 뺀 기기는 같은 계정으로 다시 연결되면 다시 나타납니다.</StatePanel>;
  }

  const rawWidgets = widgets.state === 'ready' && !(widgets.fromCache && widgets.value.length === 0) ? widgets.value : null;
  const reportedWidgets = rawWidgets && record.kind === 'windows' ? windowsWidgetCopies(rawWidgets) : rawWidgets;
  const widgetList = record.kind === 'windows' ? reportedWidgets?.filter(widget => !isLegacyWindowsHabitWidget(widget)) ?? null : reportedWidgets;
  const requestList = requests.state === 'ready' ? requests.value : null;
  const displayList = displays.state === 'ready' ? displays.value : null;
  const latest = latestRequestByWidget(requestList ?? []);
  const theme = accountTheme.state === 'ready' ? accountTheme.value : null;
  const selectedWidget = widgetList?.find(widget => widget.id === selected) ?? widgetList?.[0] ?? null;
  const selectedRequest = selectedWidget ? latest.get(selectedWidget.id) ?? null : null;
  const widgetKinds = Object.fromEntries((rawWidgets ?? []).map(widget => [
    widget.id, record.kind === 'windows' && isLegacyWindowsHabitWidget(widget) ? 'habit-daily' : widget.kind,
  ]));
  // The device slot is shared by theme and preset requests; each form shows the newest of its own kind
  // and merges with the slot's newest request.
  const slotRequest = requestList?.find(request => request.target === 'device') ?? null;
  const presetRequest = requestList?.find(request => request.target === 'device' && 'presetId' in request.changes) ?? null;
  const themeRequest = requestList?.find(request => request.target === 'device' && ('theme' in request.changes || 'accent' in request.changes)) ?? null;
  const layoutReady = widgetList != null && requestList != null && (record.kind !== 'windows' || displayList != null);

  return (
    <article aria-labelledby="device-name">
      <div className={styles.cardHead} style={{ marginBottom: 12 }}>
        <DeviceIcon kind={record.kind} size={22} />
        <div style={{ minWidth: 0 }}>
          <h2 id="device-name" className={styles.name} style={{ fontSize: '1.25rem' }}>{deviceName(record)}</h2>
          <ConnectionStatus lastSeenAt={record.lastSeenAt} now={now} />
        </div>
      </div>
      {device.fromCache ? <CachedNote /> : null}
      <dl className={styles.facts}>
        <div><dt>종류</dt><dd>{kindLabels[record.kind]}</dd></div>
        <div><dt>기기가 보고한 이름</dt><dd>{record.reportedName}</dd></div>
        <div><dt>앱 버전</dt><dd>{record.appVersion}</dd></div>
        <div><dt>OS</dt><dd>{record.osVersion}</dd></div>
        <div><dt>마지막 연결</dt><dd>{lastSeenText(record.lastSeenAt, now)}</dd></div>
        <div><dt>처음 연결</dt><dd>{record.createdAt ? record.createdAt.toLocaleDateString('ko-KR') : '-'}</dd></div>
      </dl>
      <p className={control.note} style={{ marginTop: 12 }}>
        배치의 원본은 이 기기입니다. 여기서 바꾸면 변경 ‘요청’이 만들어지고, 기기가 받아 적용하면 ‘적용됨’으로 바뀝니다. 기기가 7일 안에 받지 못한 요청은 만료됩니다.
      </p>

      <section className={styles.section} aria-labelledby="layout-title">
        <h3 id="layout-title" className={styles.sectionTitle}>위젯 배치{reportedWidgets ? ` ${reportedWidgets.length}개` : ''}</h3>
        {widgets.state === 'error' ? <p className={`${styles.message} ${styles.error}`} role="alert">{loadErrorText(widgets.error)}</p>
          : !layoutReady ? <LoadingList count={1} />
          : widgetList.length === 0 ? <WidgetTable widgets={reportedWidgets ?? []} kind={record.kind} />
          : record.kind === 'windows'
            ? <LayoutMinimap uid={uid} deviceId={record.id} widgets={widgetList} displays={displayList ?? []} latest={latest}
                selectedId={selectedWidget?.id ?? null} onSelect={setSelected} now={now} />
            : <AndroidWidgetList widgets={widgetList} latest={latest} selectedId={selectedWidget?.id ?? null} onSelect={setSelected} now={now} />}
        {requests.state === 'error' ? <p className={`${styles.message} ${styles.error}`} role="alert">요청 상태를 불러오지 못했습니다. {loadErrorText(requests.error)}</p> : null}
        {displays.state === 'error' ? <p className={`${styles.message} ${styles.error}`} role="alert">화면 정보를 불러오지 못했습니다. {loadErrorText(displays.error)}</p> : null}
      </section>

      {selectedWidget && requestList ? (
        <section className={styles.section} aria-labelledby="options-title">
          <h3 id="options-title" className={styles.sectionTitle}>위젯 옵션</h3>
          {/* Keyed by the copy version: an applied request resets the form, a sent one keeps its message. */}
          <WidgetOptions
            key={`${selectedWidget.id}/${selectedWidget.version}`}
            uid={uid} device={record} widget={selectedWidget} request={selectedRequest} accountTheme={theme} now={now} />
        </section>
      ) : null}

      {widgetList?.length && reportedWidgets?.length ? (
        <details className={control.details}>
          <summary>위젯 사본 표 보기 (읽기 전용)</summary>
          <WidgetTable widgets={reportedWidgets} kind={record.kind} />
        </details>
      ) : null}

      <section className={styles.section} aria-labelledby="device-theme-title">
        <h3 id="device-theme-title" className={styles.sectionTitle}>기기 테마</h3>
        {requestList && accountTheme.state !== 'loading' ? (
          <DeviceThemeForm key={record.settingsVersion}
            uid={uid} device={record} request={themeRequest} slotRequest={slotRequest} accountTheme={theme} now={now} />
        ) : <LoadingList count={1} />}
      </section>

      {record.kind === 'windows' ? (
        <section className={styles.section} aria-labelledby="preset-title">
          <h3 id="preset-title" className={styles.sectionTitle}>조합 보내기</h3>
          {requestList && presets.state !== 'loading' ? (
            <PresetDeployForm uid={uid} device={record} request={presetRequest} slotRequest={slotRequest} presets={presets.state === 'ready' ? presets.value : null} now={now} />
          ) : <LoadingList count={1} />}
        </section>
      ) : null}

      <section className={styles.section} aria-labelledby="history-title">
        <h3 id="history-title" className={styles.sectionTitle}>요청 기록</h3>
        {requestList ? <RequestHistory requests={requestList} widgetKinds={widgetKinds} now={now} /> : requests.state === 'error' ? null : <LoadingList count={1} />}
      </section>

      <section className={styles.section} aria-labelledby="rename-title">
        <h3 id="rename-title" className={styles.sectionTitle}>이름</h3>
        <RenameForm key={record.id} uid={uid} device={record} />
      </section>

      <section className={styles.section} aria-labelledby="remove-title">
        <h3 id="remove-title" className={styles.sectionTitle}>목록에서 빼기</h3>
        <RemoveDevice uid={uid} device={record} />
      </section>
    </article>
  );
}
