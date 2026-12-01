'use client';

import Link from 'next/link';
import { useRouter, useSearchParams } from 'next/navigation';
import { useEffect, useState, type FormEvent } from 'react';
import { useAuth } from '@/contexts/AuthContext';
import { db } from '@/firebase/config';
import {
  DEVICE_DISPLAY_NAME_MAX,
  deviceName,
  isDeviceId,
  removeDevice,
  renameDevice,
  subscribeDevice,
  subscribeDeviceWidgets,
  validateDisplayName,
  type DeviceRecord,
  type DeviceWidgetRecord,
} from '@/lib/geuttunDevices';
import { CachedNote, ConnectionStatus, DeviceIcon, LoadingList, OfflinePanel, SignedOut, StatePanel, kindLabels, lastSeenText, loadErrorText, useNow, useServerTimeout, widgetLabels } from '../deviceUi';
import styles from '../../ManageShell.module.css';

type Loaded<T> = { key: string; value: T; fromCache: boolean } | { key: string; error: Error };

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
    name: widgetLabels[widget.kind] ?? widget.kind,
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
            <h3 className={styles.name}>{name}</h3>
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

export default function DeviceDetail() {
  const params = useSearchParams();
  const rawId = params?.get('id') ?? '';
  const deviceId = isDeviceId(rawId) ? rawId : null;
  const { currentUser, loading } = useAuth();
  const uid = currentUser?.uid ?? null;
  const key = `${uid}/${deviceId}`;
  const [device, setDevice] = useState<Loaded<DeviceRecord | null> | null>(null);
  const [widgets, setWidgets] = useState<Loaded<DeviceWidgetRecord[]> | null>(null);
  const [attempt, setAttempt] = useState(0);
  const now = useNow();

  useEffect(() => {
    if (!uid || !deviceId) return;
    const stopDevice = subscribeDevice(db, uid, deviceId, snapshot => setDevice({ key, ...snapshot }), error => setDevice({ key, error }));
    const stopWidgets = subscribeDeviceWidgets(db, uid, deviceId, snapshot => setWidgets({ key, ...snapshot }), error => setWidgets({ key, error }));
    return () => { stopDevice(); stopWidgets(); };
  }, [uid, deviceId, key, attempt]);

  const loadedDevice = device?.key === key ? device : null;
  const unconfirmedMissing = loadedDevice != null && 'value' in loadedDevice && loadedDevice.fromCache && loadedDevice.value == null;
  const offline = useServerTimeout(unconfirmedMissing);
  const retry = () => { setDevice(null); setWidgets(null); setAttempt(value => value + 1); };

  if (!deviceId) return <StatePanel title="기기를 찾을 수 없습니다" actions={backToList}>주소가 올바르지 않습니다. 내 기기 목록에서 다시 선택해 주세요.</StatePanel>;
  if (loading) return <LoadingList count={2} />;
  if (!uid) return <SignedOut />;
  if (!loadedDevice) return <LoadingList count={2} />;
  if ('error' in loadedDevice) {
    return (
      <StatePanel title="기기를 불러오지 못했습니다" role="alert" actions={<>
        <button type="button" className={styles.button} onClick={retry}>다시 시도</button>
        {backToList}
      </>}>
        {loadErrorText(loadedDevice.error)}
      </StatePanel>
    );
  }
  if (unconfirmedMissing) return offline ? <OfflinePanel retry={retry} /> : <LoadingList count={2} />;
  const record = loadedDevice.value;
  if (!record) {
    return <StatePanel title="목록에 없는 기기입니다" actions={backToList}>목록에서 뺀 기기는 같은 계정으로 다시 연결되면 다시 나타납니다.</StatePanel>;
  }
  const loadedWidgets = widgets?.key === key && !('value' in widgets && widgets.fromCache && widgets.value.length === 0) ? widgets : null;

  return (
    <article aria-labelledby="device-name">
      <div className={styles.cardHead} style={{ marginBottom: 12 }}>
        <DeviceIcon kind={record.kind} size={22} />
        <div style={{ minWidth: 0 }}>
          <h2 id="device-name" className={styles.name} style={{ fontSize: '1.25rem' }}>{deviceName(record)}</h2>
          <ConnectionStatus lastSeenAt={record.lastSeenAt} now={now} />
        </div>
      </div>
      {loadedDevice.fromCache ? <CachedNote /> : null}
      <dl className={styles.facts}>
        <div><dt>종류</dt><dd>{kindLabels[record.kind]}</dd></div>
        <div><dt>기기가 보고한 이름</dt><dd>{record.reportedName}</dd></div>
        <div><dt>앱 버전</dt><dd>{record.appVersion}</dd></div>
        <div><dt>OS</dt><dd>{record.osVersion}</dd></div>
        <div><dt>마지막 연결</dt><dd>{lastSeenText(record.lastSeenAt, now)}</dd></div>
        <div><dt>처음 연결</dt><dd>{record.createdAt ? record.createdAt.toLocaleDateString('ko-KR') : '-'}</dd></div>
      </dl>

      <section className={styles.section} aria-labelledby="widgets-title">
        <h3 id="widgets-title" className={styles.sectionTitle}>위젯 {loadedWidgets && 'value' in loadedWidgets ? `${loadedWidgets.value.length}개` : ''}</h3>
        <p className={styles.muted} style={{ marginBottom: 10 }}>읽기 전용 사본입니다. 배치 변경은 이 기기에서 합니다.</p>
        {!loadedWidgets ? <LoadingList count={1} /> : 'error' in loadedWidgets
          ? <p className={`${styles.message} ${styles.error}`} role="alert">{loadErrorText(loadedWidgets.error)}</p>
          : <WidgetTable widgets={loadedWidgets.value} kind={record.kind} />}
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
