'use client';

import { useState, type FormEvent } from 'react';
import type { ChangeRequestRecord, DeviceChanges } from '@/lib/geuttunChangeRequests';
import type { DeviceRecord } from '@/lib/geuttunDevices';
import type { GeuttunPresetSummary } from '@/lib/geuttunPresets';
import {
  GEUTTUN_THEME_IDS,
  accentsForTheme,
  resolveGeuttunTheme,
  type GeuttunThemeChoice,
  type GeuttunThemeId,
} from '@/lib/geuttunTheme';
import { RotateCcw } from 'lucide-react';
import { RequestStatus, STALE_PRESET_NOTE, canSendAgain, isOpen, sendDeviceRequest, submitErrorText } from '../../controlUi';
import { accentLabels, themeLabels } from './WidgetOptions';
import styles from '../../Control.module.css';

const SOURCE_TEXT = { widget: '위젯', device: '이 기기 설정', account: '계정 기본값', default: '그뚠 기본 테마' } as const;

interface Props {
  uid: string;
  device: DeviceRecord;
  /** Newest request of this form's kind (theme or preset), shown with its status. */
  request: ChangeRequestRecord | null;
  /**
   * Newest device request of any kind. Theme and preset requests share the device slot, so a new
   * request replaces it and carries its pending changes over.
   */
  slotRequest: ChangeRequestRecord | null;
  accountTheme: GeuttunThemeChoice | null;
  now: number;
}

/** Device theme override as a device request. Empty selections send null, which means inherit. */
export function DeviceThemeForm({ uid, device, request, slotRequest, accountTheme, now }: Props) {
  const open = isOpen(slotRequest, now) ? slotRequest : null;
  const pending = (open?.changes ?? {}) as DeviceChanges;
  // Snapshot of what the form showed when editing started (the pending request over the device
  // settings) and the fields the user touched. A value another tab sends meanwhile is not resent.
  const [start, setStart] = useState(() => ({
    theme: ('theme' in pending ? pending.theme : device.theme.theme) ?? '',
    accent: ('accent' in pending ? pending.accent : device.theme.accent) ?? '',
  }));
  const [touched, setTouched] = useState<ReadonlySet<'theme' | 'accent'>>(() => new Set());
  const touch = (...fields: Array<'theme' | 'accent'>) => setTouched(previous => new Set([...previous, ...fields]));
  const [theme, setTheme] = useState<string>(start.theme);
  const [accent, setAccent] = useState<string>(start.accent);
  const [accentNote, setAccentNote] = useState<string | null>(null);
  const [sending, setSending] = useState(false);
  const [message, setMessage] = useState<{ text: string; error: boolean } | null>(null);

  const current = resolveGeuttunTheme({ device: device.theme, account: accountTheme });
  const chosen = resolveGeuttunTheme({ device: { theme: (theme || null) as GeuttunThemeId | null, accent: accent || null }, account: accountTheme });
  const allowed = accentsForTheme(chosen.theme);
  const accountName = accountTheme?.theme ? themeLabels[accountTheme.theme] : `${themeLabels[current.theme]}(그뚠 기본)`;
  const accountResolved = resolveGeuttunTheme({ account: accountTheme });
  const choiceText = (themeId: GeuttunThemeId, accentId: string | null) => `${themeLabels[themeId]} · ${accentId ? accentLabels[accentId] ?? accentId : '테마 기본색'}`;

  /**
   * Changing the theme only changes the theme. If the accent shown is not allowed by the new theme,
   * the select shows inherit, but that is a display change, not the user's choice: no accent is
   * sent, and the transaction checks the latest accent (this form's, another tab's or the stored
   * one) and returns it to inherit only if the new theme does not allow it.
   */
  function chooseTheme(next: string) {
    setTheme(next);
    touch('theme');
    const nextTheme = resolveGeuttunTheme({ device: { theme: (next || null) as GeuttunThemeId | null }, account: accountTheme }).theme;
    setAccentNote(accent && !accentsForTheme(nextTheme).includes(accent)
      ? `${accentLabels[accent] ?? accent} 강조색은 ${themeLabels[nextTheme]} 테마에서 쓸 수 없습니다. 보낼 때 기기의 최신 강조색이 이 테마에 맞지 않으면 계정 기본값으로 돌아가고, 맞으면 그대로 둡니다.`
      : null);
  }

  async function submit(event: FormEvent) {
    event.preventDefault();
    // Only the fields the user touched and changed since editing started. A theme-only edit never
    // sends an accent, so an accent another tab chose stays (the merge refuses a clash).
    const edits: DeviceChanges = {};
    const nextAccent = accent && allowed.includes(accent) ? accent : '';
    if (touched.has('theme') && theme !== start.theme) edits.theme = (theme || null) as GeuttunThemeId | null;
    // Only an explicit choice is sent: a chosen accent the theme allows, or 상속 picked by the user.
    // An accent hidden because the theme changed is not a choice.
    const accentChoice = accent === '' || allowed.includes(accent);
    if (touched.has('accent') && accentChoice && nextAccent !== start.accent) edits.accent = nextAccent || null;
    if (Object.keys(edits).length === 0) {
      setMessage({ text: '지금 기기 설정이나 대기 중인 요청과 같습니다.', error: false });
      return;
    }
    setSending(true);
    setMessage(null);
    try {
      const result = await sendDeviceRequest(uid, device, edits);
      // Show and edit from what the transaction actually stored (it may keep another tab's accent or
      // return a clashing one to inherit), not from what this form sent.
      const stored = result.changes as DeviceChanges;
      const next = {
        theme: ('theme' in stored ? stored.theme : device.theme.theme) ?? '',
        accent: ('accent' in stored ? stored.accent : device.theme.accent) ?? '',
      };
      setStart(next);
      setTheme(next.theme);
      setAccent(next.accent);
      setAccentNote(null);
      setTouched(new Set());
      setMessage({ text: `기기 테마 요청을 보냈습니다. 기기가 적용하면 ‘적용됨’으로 바뀝니다.${result.droppedStalePreset ? STALE_PRESET_NOTE : ''}`, error: false });
    } catch (error) {
      setMessage({ text: submitErrorText(error), error: true });
    } finally {
      setSending(false);
    }
  }

  /** The refused theme and accent again, from the current device settings. */
  async function sendAgain(previous: ChangeRequestRecord) {
    const edits: DeviceChanges = {};
    if ('theme' in previous.changes) edits.theme = previous.changes.theme as DeviceChanges['theme'];
    if ('accent' in previous.changes) edits.accent = previous.changes.accent as DeviceChanges['accent'];
    setSending(true);
    setMessage(null);
    try {
      await sendDeviceRequest(uid, device, edits);
      setMessage({ text: '기기 테마를 다시 보냈습니다. 기기가 받으면 ‘반영 중’에서 ‘적용됨’으로 바뀝니다.', error: false });
    } catch (error) {
      setMessage({ text: submitErrorText(error), error: true });
    } finally {
      setSending(false);
    }
  }

  return (
    <form className={styles.optionsForm} onSubmit={submit}>
      <ol className={styles.themeChain} aria-label="테마가 정해지는 순서: 계정 기본값, 이 기기, 위젯">
        <li data-active={current.themeSource === 'account' || current.themeSource === 'default' || undefined}>
          <span>계정 기본값</span>
          <strong>{choiceText(accountResolved.theme, accountResolved.accent)}</strong>
        </li>
        <li data-active={current.themeSource === 'device' || undefined}>
          <span>이 기기</span>
          <strong>{device.theme.theme || device.theme.accent ? choiceText(current.theme, current.accent) : '계정 기본값 따름'}</strong>
        </li>
        <li>
          <span>각 위젯</span>
          <strong>위젯 옵션에서 따로 정하지 않으면 기기 테마</strong>
        </li>
      </ol>
      <p className={styles.note}>
        지금: 테마 <strong>{themeLabels[current.theme]}</strong>({SOURCE_TEXT[current.themeSource]}) · 강조색 <strong>{current.accent ? accentLabels[current.accent] ?? current.accent : '테마 기본'}</strong>
        ({SOURCE_TEXT[current.accentSource]}).
        {device.theme.theme == null && device.theme.accent == null ? ' 이 기기는 덮어쓰기 없이 계정 기본값을 상속합니다.' : ''}
      </p>
      <div className={styles.selectRow}>
        <label className={styles.field}>
          기기 테마
          <select className={styles.input} value={theme} onChange={event => chooseTheme(event.target.value)}>
            <option value="">계정 기본값 따르기 ({accountName})</option>
            {GEUTTUN_THEME_IDS.map(id => <option key={id} value={id}>{themeLabels[id]}</option>)}
          </select>
        </label>
        <label className={styles.field}>
          강조색
          <select className={styles.input} value={allowed.includes(accent) ? accent : ''} onChange={event => { setAccent(event.target.value); touch('accent'); setAccentNote(null); }}>
            <option value="">계정 기본값 따르기</option>
            {allowed.map(id => <option key={id} value={id}>{accentLabels[id] ?? id}</option>)}
          </select>
        </label>
      </div>
      {accentNote ? <p className={styles.note} role="status">{accentNote}</p> : null}
      <p className={styles.note}>‘계정 기본값 따르기’를 고르면 이 기기만의 테마를 지우고 계정 기본 테마를 따릅니다. 계정 기본 테마는 ‘테마’ 탭에서 바꿉니다.</p>
      <div className={styles.actions}>
        <button type="submit" className={`${styles.button} ${styles.primary}`} disabled={sending || open?.status === 'applying'}>{sending ? '보내는 중…' : '기기 테마 요청 보내기'}</button>
        {request ? <RequestStatus request={request} now={now} /> : null}
        {request && canSendAgain(request, now) ? (
          <button type="button" className={styles.resend} disabled={sending || open?.status === 'applying'} onClick={() => void sendAgain(request)}>
            <RotateCcw size={15} aria-hidden="true" />다시 보내기
          </button>
        ) : null}
      </div>
      <p className={`${styles.message} ${message?.error ? styles.error : ''}`} role={message?.error ? 'alert' : 'status'}>{message?.text ?? ''}</p>
    </form>
  );
}

/**
 * Sends a preset to a Windows device: a device request that pins presetId, generation and version.
 * A request whose preset changed afterwards is rejected by the device with `conflict`; the latest
 * revision can be sent again from here.
 */
export function PresetDeployForm({ uid, device, request, slotRequest, presets, now }: Omit<Props, 'accountTheme'> & { presets: GeuttunPresetSummary[] | null }) {
  const open = isOpen(slotRequest, now) ? slotRequest : null;
  const [presetId, setPresetId] = useState('');
  const [sending, setSending] = useState(false);
  const [message, setMessage] = useState<{ text: string; error: boolean } | null>(null);

  const applied = device.preset;
  const appliedSummary = applied ? presets?.find(preset => preset.id === applied.id) ?? null : null;
  const appliedOutdated = applied && appliedSummary && (appliedSummary.generation !== applied.generation || appliedSummary.version !== applied.version);
  const requestedPresetId = request && typeof request.changes.presetId === 'string' ? request.changes.presetId : null;
  // A pending preset pin whose preset changed since cannot be sent again as it is.
  const pendingPin = open?.status === 'pending' && typeof open.changes.presetId === 'string' ? open.changes : null;
  const pendingPreset = pendingPin ? presets?.find(preset => preset.id === pendingPin.presetId) ?? null : null;
  const stalePin = pendingPin != null && presets != null &&
    (!pendingPreset || pendingPreset.generation !== pendingPin.presetGeneration || pendingPreset.version !== pendingPin.presetVersion);
  const rejectedPreset = request?.status === 'rejected' && request.reason === 'conflict' && requestedPresetId
    ? presets?.find(preset => preset.id === requestedPresetId) ?? null : null;

  async function send(changes: DeviceChanges, label: string) {
    setSending(true);
    setMessage(null);
    try {
      const result = await sendDeviceRequest(uid, device, changes);
      setMessage({ text: `${label} 요청을 보냈습니다. 그뚠뎃이 받아 적용하면 ‘적용됨’으로 바뀝니다.${result.droppedStalePreset ? STALE_PRESET_NOTE : ''}`, error: false });
    } catch (error) {
      setMessage({ text: submitErrorText(error), error: true });
    } finally {
      setSending(false);
    }
  }

  const deploy = (preset: GeuttunPresetSummary) => send(
    { presetId: preset.id, presetGeneration: preset.generation, presetVersion: preset.version },
    `‘${preset.name}’ v${preset.version}`,
  );

  function submit(event: FormEvent) {
    event.preventDefault();
    const preset = presets?.find(entry => entry.id === presetId);
    if (preset) void deploy(preset);
  }

  return (
    <form className={styles.optionsForm} onSubmit={submit}>
      <p className={styles.note}>
        {applied
          ? <>지금 적용된 조합: <strong>{appliedSummary?.name ?? '삭제된 조합'}</strong> v{applied.version}{appliedOutdated ? ' — 그 뒤 조합이 바뀌었습니다. 최신 버전을 다시 보낼 수 있습니다.' : ''}</>
          : '이 기기에 적용된 조합이 없습니다.'}
      </p>
      {presets && presets.length === 0 ? <p className={styles.note}>저장한 조합이 없습니다. ‘조합’ 탭에서 기기의 현재 배치로 만들 수 있습니다.</p> : null}
      <div className={styles.selectRow}>
        <label className={styles.field}>
          보낼 조합
          <select className={styles.input} value={presetId} onChange={event => setPresetId(event.target.value)} disabled={!presets?.length}>
            <option value="">조합 선택</option>
            {(presets ?? []).map(preset => <option key={preset.id} value={preset.id}>{preset.name} · v{preset.version} · 위젯 {preset.widgetCount}개</option>)}
          </select>
        </label>
      </div>
      <div className={styles.actions}>
        <button type="submit" className={`${styles.button} ${styles.primary}`} disabled={!presetId || sending || open?.status === 'applying'}>이 기기로 보내기</button>
        {applied ? (
          <button type="button" className={styles.button} disabled={sending || open?.status === 'applying'}
            onClick={() => void send({ presetId: null, presetGeneration: null, presetVersion: null }, '조합 해제')}>조합 해제</button>
        ) : null}
        {request && 'presetId' in request.changes ? <RequestStatus request={request} now={now} /> : null}
      </div>
      {stalePin ? (
        <div className={styles.callout} role="note">
          <p>대기 중인 조합 요청은 보낸 뒤 조합이 {pendingPreset ? `v${pendingPreset.version}으로 바뀌어` : '지워져'} 기기가 거절합니다. {pendingPreset ? '최신 버전으로 다시 보내거나, ' : ''}조합 없이 테마만 보내면 대기 조합은 빠집니다.</p>
          {pendingPreset ? <button type="button" className={styles.button} disabled={sending} onClick={() => void deploy(pendingPreset)}>최신 버전으로 다시 보내기</button> : null}
        </div>
      ) : null}
      {rejectedPreset ? (
        <div className={styles.callout} role="note">
          <p>보낸 조합이 그 뒤 바뀌어 기기가 거절했습니다. 최신 버전(v{rejectedPreset.version})으로 다시 보낼 수 있습니다.</p>
          <button type="button" className={styles.button} disabled={sending} onClick={() => void deploy(rejectedPreset)}>최신 버전으로 다시 보내기</button>
        </div>
      ) : null}
      <p className={`${styles.message} ${message?.error ? styles.error : ''}`} role={message?.error ? 'alert' : 'status'}>{message?.text ?? ''}</p>
    </form>
  );
}
