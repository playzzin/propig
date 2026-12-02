'use client';

import Link from 'next/link';
import { useState, type FormEvent } from 'react';
import { collection, doc } from 'firebase/firestore';
import { useAuth } from '@/contexts/AuthContext';
import { db } from '@/firebase/config';
import { presetWidgetsFromLayout } from '@/lib/geuttunControl';
import { deviceName, type DeviceRecord } from '@/lib/geuttunDevices';
import {
  PRESET_NAME_MAX,
  PresetConflictError,
  deletePreset,
  loadPreset,
  presetProblem,
  savePreset,
  type GeuttunPresetSummary,
} from '@/lib/geuttunPresets';
import { formatTime, submitErrorText } from '../controlUi';
import { LoadingList, SignedOut, StatePanel, loadErrorText } from '../devices/deviceUi';
import { useDeviceDisplays, useDeviceWidgets, useDevices, usePresets } from '../useManageData';
import control from '../Control.module.css';
import styles from '../ManageShell.module.css';

const UNSAFE_NAME = /[A-Za-z][A-Za-z0-9+.-]*:\/\/|[A-Za-z]:[\\/]|\\\\/;

function nameProblem(value: string): string | null {
  const name = value.trim();
  if (!name) return '이름을 입력해 주세요.';
  if (name.length > PRESET_NAME_MAX) return `이름은 ${PRESET_NAME_MAX}자까지 쓸 수 있습니다.`;
  if (UNSAFE_NAME.test(name)) return '주소나 파일 경로는 이름으로 쓸 수 없습니다.';
  return null;
}

/** Creates a preset from a Windows device's current layout, using its screen documents for ratios. */
function CreatePreset({ uid, devices }: { uid: string; devices: DeviceRecord[] }) {
  const windows = devices.filter(device => device.kind === 'windows');
  const [deviceId, setDeviceId] = useState(windows[0]?.id ?? '');
  const [name, setName] = useState('');
  const [saving, setSaving] = useState(false);
  const [message, setMessage] = useState<{ text: string; error: boolean } | null>(null);
  const widgets = useDeviceWidgets(uid, deviceId || null);
  const displays = useDeviceDisplays(uid, deviceId || null);

  if (windows.length === 0) {
    return <p className={control.note}>조합은 그뚠뎃(Windows) 배치로 만듭니다. 이 계정에 연결된 Windows 기기가 없습니다.</p>;
  }

  const ready = widgets.state === 'ready' && displays.state === 'ready';
  const built = ready ? presetWidgetsFromLayout(displays.value, widgets.value) : null;
  const noScreens = displays.state === 'ready' && displays.value.length === 0;
  const problem = nameProblem(name);

  async function submit(event: FormEvent) {
    event.preventDefault();
    if (!built || problem || saving) return;
    const preset = { name: name.trim(), widgets: built.widgets };
    const shape = presetProblem(preset);
    if (shape) {
      setMessage({ text: `배치를 조합으로 바꿀 수 없습니다(${shape}).`, error: true });
      return;
    }
    setSaving(true);
    setMessage(null);
    try {
      const id = doc(collection(db, 'users', uid, 'geuttunPresets')).id;
      await savePreset(db, uid, id, preset, null);
      setName('');
      setMessage({ text: `‘${preset.name}’ 조합을 만들었습니다(위젯 ${preset.widgets.length}개${built.skipped ? `, ${built.skipped}개 제외` : ''}).`, error: false });
    } catch (error) {
      setMessage({ text: submitErrorText(error), error: true });
    } finally {
      setSaving(false);
    }
  }

  return (
    <form className={control.optionsForm} onSubmit={submit}>
      <div className={control.selectRow}>
        <label className={control.field}>
          기준 기기
          <select className={control.input} value={deviceId} onChange={event => setDeviceId(event.target.value)}>
            {windows.map(device => <option key={device.id} value={device.id}>{deviceName(device)}</option>)}
          </select>
        </label>
        <label className={control.field}>
          조합 이름
          <input className={control.input} value={name} maxLength={PRESET_NAME_MAX + 10} placeholder="예: 업무용 3화면"
            onChange={event => setName(event.target.value)} aria-invalid={name && problem ? true : undefined} />
        </label>
      </div>
      <p className={control.note}>
        {!ready ? '기기 배치를 불러오는 중…'
          : noScreens ? '이 기기가 화면 정보를 아직 올리지 않아 비율 좌표로 바꿀 수 없습니다. 그뚠뎃을 업데이트한 뒤 다시 시도해 주세요.'
          : `현재 위젯 ${built!.widgets.length}개를 화면 ${displays.state === 'ready' ? displays.value.length : 0}대의 작업 영역 비율로 저장합니다. 해상도·배율이 다른 PC에서도 같은 자리로 복원됩니다.`}
        {built?.skipped ? ` ${built.skipped}개는 최대 32개를 넘거나 종류를 알 수 없어 뺍니다.` : ''}
      </p>
      <div className={control.actions}>
        <button type="submit" className={`${control.button} ${control.primary}`} disabled={!built || noScreens || Boolean(problem) || saving}>
          {saving ? '만드는 중…' : '현재 배치로 조합 만들기'}
        </button>
        {name && problem ? <span className={`${control.note} ${control.error}`}>{problem}</span> : null}
      </div>
      <p className={`${control.message} ${message?.error ? control.error : ''}`} role={message?.error ? 'alert' : 'status'}>{message?.text ?? ''}</p>
    </form>
  );
}

function PresetRow({ uid, preset }: { uid: string; preset: GeuttunPresetSummary }) {
  const [editing, setEditing] = useState(false);
  const [name, setName] = useState(preset.name);
  const [confirmDelete, setConfirmDelete] = useState(false);
  const [busy, setBusy] = useState(false);
  const [message, setMessage] = useState<{ text: string; error: boolean; conflict?: boolean } | null>(null);
  const problem = nameProblem(name);

  async function rename(event: FormEvent) {
    event.preventDefault();
    if (problem || busy) return;
    setBusy(true);
    setMessage(null);
    try {
      const expected = { generation: preset.generation, version: preset.version };
      const current = await loadPreset(db, uid, preset.id, expected);
      if (!current) throw new PresetConflictError(preset.version, null);
      await savePreset(db, uid, preset.id, { name: name.trim(), widgets: current.widgets }, expected);
      setEditing(false);
      setMessage({ text: `이름을 바꿨습니다(v${preset.version + 1}). 이미 보낸 요청은 이전 버전을 고정하므로, 기기에 다시 보내야 합니다.`, error: false });
    } catch (error) {
      setMessage({ text: submitErrorText(error), error: true, conflict: error instanceof PresetConflictError });
    } finally {
      setBusy(false);
    }
  }

  async function remove() {
    setBusy(true);
    setMessage(null);
    try {
      await deletePreset(db, uid, preset.id, { generation: preset.generation, version: preset.version });
    } catch (error) {
      setMessage({ text: submitErrorText(error), error: true, conflict: error instanceof PresetConflictError });
      setBusy(false);
      setConfirmDelete(false);
    }
  }

  return (
    <li className={control.presetItem}>
      <div className={control.presetHead}>
        <h3 className={control.presetName}>{preset.name}</h3>
        <span className={control.note}>v{preset.version} · 위젯 {preset.widgetCount}개 · {formatTime(preset.updatedAt)}</span>
      </div>
      {editing ? (
        <form className={control.inlineField} onSubmit={rename}>
          <label className="sr-only" htmlFor={`rename-${preset.id}`}>새 이름</label>
          <input id={`rename-${preset.id}`} className={control.input} value={name} maxLength={PRESET_NAME_MAX + 10}
            onChange={event => setName(event.target.value)} aria-invalid={problem ? true : undefined} autoFocus />
          <button type="submit" className={`${control.button} ${control.primary}`} disabled={Boolean(problem) || busy}>{busy ? '저장 중…' : '저장'}</button>
          <button type="button" className={control.button} onClick={() => { setEditing(false); setName(preset.name); }}>취소</button>
          {problem ? <p className={`${control.message} ${control.error}`} style={{ flexBasis: '100%' }}>{problem}</p> : null}
        </form>
      ) : (
        <div className={control.actions}>
          <button type="button" className={control.button} onClick={() => { setEditing(true); setMessage(null); }} disabled={busy}>이름 바꾸기</button>
          {confirmDelete ? (
            <>
              <button type="button" className={`${control.button} ${control.danger}`} onClick={() => void remove()} disabled={busy}>{busy ? '삭제 중…' : `‘${preset.name}’ 삭제`}</button>
              <button type="button" className={control.button} onClick={() => setConfirmDelete(false)} disabled={busy}>취소</button>
            </>
          ) : (
            <button type="button" className={`${control.button} ${control.danger}`} onClick={() => setConfirmDelete(true)} disabled={busy}>삭제</button>
          )}
        </div>
      )}
      {confirmDelete ? <p className={control.note}>삭제하면 이 조합을 고정한 대기 요청은 기기가 거절합니다(충돌). 기기에 이미 적용된 배치는 그대로입니다.</p> : null}
      {message ? (
        <p className={`${control.message} ${message.error ? control.error : ''}`} role={message.error ? 'alert' : 'status'}>
          {message.text}
          {message.conflict ? ' 목록이 최신 버전으로 바뀌었는지 확인한 뒤 다시 시도해 주세요.' : ''}
        </p>
      ) : null}
    </li>
  );
}

export default function PresetManager() {
  const { currentUser, loading } = useAuth();
  const uid = currentUser?.uid ?? null;
  const [attempt, setAttempt] = useState(0);
  const presets = usePresets(uid, attempt);
  const devices = useDevices(uid, attempt);

  if (loading) return <LoadingList count={2} />;
  if (!uid) return <SignedOut />;
  if (presets.state === 'loading') return <LoadingList count={2} />;
  if (presets.state === 'error') {
    return (
      <StatePanel title="조합을 불러오지 못했습니다" role="alert"
        actions={<button type="button" className={styles.button} onClick={() => setAttempt(value => value + 1)}>다시 시도</button>}>
        {loadErrorText(presets.error)}
      </StatePanel>
    );
  }

  return (
    <>
      <p className={control.note}>
        조합은 그뚠뎃 위젯 배치를 화면 비율로 저장한 것입니다. 기기로 보낼 때는 그 순간의 버전을 고정하므로, 보낸 뒤 조합을 고치거나 지우면 기기는 그 요청을 거절하고 최신 버전으로 다시 보내라고 안내합니다.
        기기로 보내기는 <Link href="/propig/manage/devices" prefetch={false} style={{ color: 'var(--gt-color-accent)' }}>내 기기</Link> 상세에서 합니다.
      </p>
      <section className={styles.section} aria-labelledby="preset-create-title">
        <h2 id="preset-create-title" className={styles.sectionTitle}>새 조합</h2>
        {devices.state === 'ready' ? <CreatePreset uid={uid} devices={devices.value} />
          : devices.state === 'error' ? <p className={`${control.note} ${control.error}`} role="alert">{loadErrorText(devices.error)}</p>
          : <LoadingList count={1} />}
      </section>
      <section className={styles.section} aria-labelledby="preset-list-title">
        <h2 id="preset-list-title" className={styles.sectionTitle}>저장한 조합 {presets.value.length}개</h2>
        {presets.value.length === 0 ? <p className={control.note}>아직 저장한 조합이 없습니다.</p> : (
          <ul className={control.presetList}>
            {presets.value.map(preset => <PresetRow key={`${preset.id}/${preset.generation}/${preset.version}`} uid={uid} preset={preset} />)}
          </ul>
        )}
      </section>
    </>
  );
}
