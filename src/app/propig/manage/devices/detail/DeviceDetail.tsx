'use client';

import Link from 'next/link';
import { useRouter, useSearchParams } from 'next/navigation';
import { useCallback, useEffect, useRef, useState, type FormEvent, type ReactNode } from 'react';
import { CircleAlert, CircleCheck, Info, Move, RefreshCw } from 'lucide-react';
import { useAuth } from '@/contexts/AuthContext';
import { db } from '@/firebase/config';
import type { ChangeRequestRecord } from '@/lib/geuttunChangeRequests';
import {
  countRequests,
  describeChanges,
  deviceHealth,
  isLegacyWindowsHabitWidget,
  latestRequestByWidget,
  requestsNearExpiry,
} from '@/lib/geuttunControl';
import {
  DEVICE_DISPLAY_NAME_MAX,
  deviceName,
  isDeviceId,
  removeDevice,
  renameDevice,
  validateDisplayName,
  type DeviceDisplay,
  type DeviceRecord,
  type DeviceWidgetRecord,
} from '@/lib/geuttunDevices';
import { formatTime } from '../../controlUi';
import { issueText } from '../../diagnostics/Diagnostics';
import RequestHistory from '../../RequestHistory';
import { copyCountText, copyIntegrityIssues, editableCopies, requestWidgetKinds, shownCopies, shownRequests } from '../../retiredWidgets';
import { useAccountTheme, useChangeRequests, useDevice, useDeviceDisplays, useDeviceWidgets, usePresets } from '../../useManageData';
import { NARROW_QUERY, useMedia } from '../../useMedia';
import { DeviceThemeForm, PresetDeployForm } from './DeviceSettings';
import LayoutMinimap from './LayoutMinimap';
import Sheet from './Sheet';
import WidgetCards, { type WidgetFilter } from './WidgetCards';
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
      // Only the registration shown here (a device that registered again meanwhile stays).
      await removeDevice(db, uid, device.id, device.createdAt);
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


const SECTIONS = [
  { id: 'widgets', label: '위젯', windowsOnly: false },
  { id: 'layout', label: '배치', windowsOnly: true },
  { id: 'theme', label: '테마', windowsOnly: false },
  { id: 'presets', label: '조합', windowsOnly: true },
  { id: 'activity', label: '진단·기록', windowsOnly: false },
  { id: 'device', label: '기기 관리', windowsOnly: false },
] as const;

function scrollToSection(id: string) {
  const reduce = typeof window !== 'undefined' && window.matchMedia?.('(prefers-reduced-motion: reduce)').matches;
  document.getElementById(id)?.scrollIntoView({ behavior: reduce ? 'auto' : 'smooth', block: 'start' });
}

/**
 * A row that scrolls sideways on narrow screens, with a fading edge on each side that has more to see.
 * The edges are DOM attributes (data-more-start, data-more-end) the CSS turns into a mask.
 */
function ScrollRow({ label, children }: { label: string; children: ReactNode }) {
  const row = useRef<HTMLElement>(null);
  useEffect(() => {
    const element = row.current;
    if (!element) return;
    const update = () => {
      element.toggleAttribute('data-more-start', element.scrollLeft > 2);
      element.toggleAttribute('data-more-end', element.scrollLeft + element.clientWidth < element.scrollWidth - 2);
    };
    update();
    element.addEventListener('scroll', update, { passive: true });
    const resize = new ResizeObserver(update);
    resize.observe(element);
    return () => { element.removeEventListener('scroll', update); resize.disconnect(); };
  }, []);
  return <nav ref={row} aria-label={label} className={control.sectionLinks}>{children}</nav>;
}

/** 반영 중 and 확인 필요 counts of the requests this device has not finished. */
function RequestSummary({ requests, now, onShowFailed, className }: {
  requests: ChangeRequestRecord[] | null;
  now: number;
  onShowFailed: () => void;
  className: string;
}) {
  const counts = requests ? countRequests(requests, now) : null;
  const waiting = counts ? counts.pending + counts.applying : 0;
  return (
    <p className={`${control.requestSummary} ${className}`} aria-label="보낸 요청 요약">
      {counts == null ? <span>요청 확인 중…</span> : waiting === 0 && counts.failed === 0 ? (
        <span className={control.summaryCalm}><CircleCheck size={15} aria-hidden="true" /> 처리 중인 요청 없음</span>
      ) : (
        <>
          {counts.failed ? (
            <button type="button" className={control.summaryChip} data-tone="attention" onClick={onShowFailed}>
              <CircleAlert size={14} aria-hidden="true" /> 확인 필요 {counts.failed}건
            </button>
          ) : null}
          {waiting ? <span className={control.summaryChip} data-tone="pending"><RefreshCw size={14} aria-hidden="true" /> 반영 중 {waiting}건</span> : null}
        </>
      )}
    </p>
  );
}

/** Sticky section menu in one line; the request summary sits at its end on wide screens. */
function DetailNav({ windows, requests, now, onShowFailed }: {
  windows: boolean;
  requests: ChangeRequestRecord[] | null;
  now: number;
  onShowFailed: () => void;
}) {
  return (
    <div className={control.detailNav}>
      <ScrollRow label="기기 상세 구역">
        {SECTIONS.filter(section => windows || !section.windowsOnly).map(section => (
          <a key={section.id} href={`#${section.id}`} onClick={event => { event.preventDefault(); scrollToSection(section.id); }}>{section.label}</a>
        ))}
      </ScrollRow>
      <RequestSummary requests={requests} now={now} onShowFailed={onShowFailed} className={control.wideOnly} />
    </div>
  );
}

const INTRO_KEY = 'geuttun-manage-intro-seen';

/** One line about how changes reach the device, with the full explanation behind ⓘ (open once). */
function IntroHelp() {
  const [open, setOpen] = useState(() => {
    if (typeof window === 'undefined') return false;
    try { return window.localStorage.getItem(INTRO_KEY) !== '1'; } catch { return false; }
  });
  useEffect(() => {
    if (!open) return;
    try { window.localStorage.setItem(INTRO_KEY, '1'); } catch { /* shown again next time */ }
  }, [open]);
  return (
    <div className={control.intro}>
      <p className={control.introLine}>
        여기서 바꾼 값은 기기로 보내고, 기기가 받으면 적용됩니다.
        <button type="button" className={control.infoButton} aria-expanded={open} aria-controls="intro-help" onClick={() => setOpen(value => !value)}>
          <Info size={16} aria-hidden="true" /><span className="sr-only">어떻게 반영되나요?</span>
        </button>
      </p>
      {open ? (
        <div id="intro-help" className={control.introHelp}>
          <p>위젯 배치의 원본은 이 기기에 있습니다. 여기서 바꾸면 ‘요청’이 기기로 가고, 기기가 받아 적용하면 ‘적용됨’으로 바뀝니다.</p>
          <p>기기가 꺼져 있으면 ‘반영 중’으로 기다립니다. 7일 안에 받지 못한 요청은 만료되어 ‘확인 필요’가 되고, ‘다시 보내기’로 다시 보낼 수 있습니다.</p>
          <button type="button" className={styles.button} onClick={() => setOpen(false)}>알겠습니다</button>
        </div>
      ) : null}
    </div>
  );
}

/** Rejected or expired requests that the summary counts as 확인 필요 (failed in the last 7 days). */
export function needsAttention(request: ChangeRequestRecord, now: number): boolean {
  return countRequests([request], now).failed === 1;
}

function DeviceIssues({ record, widgets, displays, requests, now }: {
  record: DeviceRecord;
  widgets: DeviceWidgetRecord[] | null;
  displays: DeviceDisplay[] | null;
  requests: ChangeRequestRecord[] | null;
  now: number;
}) {
  if (!widgets || !requests) return <LoadingList count={1} />;
  const kinds = requestWidgetKinds(record.kind, widgets);
  const health = deviceHealth(record.lastSeenAt, now);
  // Integrity against the raw copies (retiredWidgets.copyIntegrityIssues); names use the request kinds.
  const copies = copyIntegrityIssues(record, widgets, displays, now);
  const expiring = requestsNearExpiry(requests, now);
  const items: Array<{ key: string; text: string; danger?: boolean }> = [
    ...(health === 'connected' ? [] : [{
      key: 'health', danger: health === 'stale',
      text: health === 'stale'
        ? `3일 넘게 연결되지 않았습니다(마지막 연결 ${lastSeenText(record.lastSeenAt, now)}). 기기에서 앱이 켜져 있고 로그인되어 있는지 확인해 주세요.`
        : `마지막 연결이 ${lastSeenText(record.lastSeenAt, now)}입니다. 기기가 꺼져 있으면 요청은 켜진 뒤 적용됩니다.`,
    }]),
    ...copies.map((issue, index) => ({ key: `copy-${index}`, text: issueText(issue, kinds) })),
    ...expiring.map(({ request, expiresAt }) => ({
      key: `expiry-${request.id}`,
      text: `${request.target === 'device' ? '기기 설정' : '위젯'} 요청(${describeChanges(request.changes)})이 ${formatTime(expiresAt)}에 만료됩니다. 그 전에 기기를 켜 주세요.`,
    })),
  ];
  if (items.length === 0) {
    return <p className={control.allGood}><CircleCheck size={16} aria-hidden="true" /> 이 기기에서 확인할 문제가 없습니다.</p>;
  }
  return (
    <ul className={control.issueList}>
      {items.map(item => (
        <li key={item.key} className={control.issue} data-tone={item.danger ? 'danger' : undefined}><p>{item.text}</p></li>
      ))}
    </ul>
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
  const [filter, setFilter] = useState<WidgetFilter>('all');
  const [historyFailedOnly, setHistoryFailedOnly] = useState(false);
  // Phones: widget options open as a sheet, and the minimap opens one screen at a time on 배치 편집.
  const narrow = useMedia(NARROW_QUERY);
  const [sheetOpen, setSheetOpen] = useState(false);
  const [layoutOpen, setLayoutOpen] = useState(false);
  const [locateSeq, setLocateSeq] = useState(0);
  const closeSheet = useCallback(() => setSheetOpen(false), []);
  // 배치에서 보기 requests: each takes a generation; a newer one or a screen the user picks ends the older ones.
  const locateGeneration = useRef(0);
  const cancelLocate = useCallback(() => { locateGeneration.current += 1; }, []);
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

  const windows = record.kind === 'windows';
  const rawWidgets = widgets.state === 'ready' && !(widgets.fromCache && widgets.value.length === 0) ? widgets.value : null;
  // One boundary for retired widgets (retiredWidgets.ts), shared with the list, overview and diagnostics.
  const reportedWidgets = rawWidgets ? shownCopies(record.kind, rawWidgets) : null;
  const widgetList = rawWidgets ? editableCopies(record.kind, rawWidgets) : null;
  const requestList = requests.state === 'ready' ? shownRequests(record.kind, requests.value, rawWidgets) : null;
  const failedRequests = requestList?.filter(request => needsAttention(request, now)) ?? [];
  const displayList = displays.state === 'ready' ? displays.value : null;
  const latest = latestRequestByWidget(requestList ?? []);
  const theme = accountTheme.state === 'ready' ? accountTheme.value : null;
  const selectedWidget = widgetList?.find(widget => widget.id === selected) ?? widgetList?.[0] ?? null;
  const selectedRequest = selectedWidget ? latest.get(selectedWidget.id) ?? null : null;
  const widgetKinds = requestWidgetKinds(record.kind, rawWidgets ?? []);
  // The device slot is shared by theme and preset requests; each form shows the newest of its own kind
  // and merges with the slot's newest request.
  const slotRequest = requestList?.find(request => request.target === 'device') ?? null;
  const presetRequest = requestList?.find(request => request.target === 'device' && 'presetId' in request.changes) ?? null;
  const themeRequest = requestList?.find(request => request.target === 'device' && ('theme' in request.changes || 'accent' in request.changes)) ?? null;
  const layoutReady = widgetList != null && requestList != null && (!windows || displayList != null);
  const widgetCount = widgetList ? widgetList.length : null;
  const countText = rawWidgets ? ` ${copyCountText(record.kind, rawWidgets)}` : '';

  // Card taps select; on phones they also open the options sheet. The minimap selects without it.
  const selectFromCard = (id: string) => {
    setSelected(id);
    if (narrow) setSheetOpen(true);
  };
  const editWidget = (id: string) => {
    setSelected(id);
    if (narrow) setSheetOpen(true);
    // After the options panel has re-rendered for this widget.
    else window.requestAnimationFrame(() => scrollToSection('options'));
  };
  /**
   * 배치에서 보기 moves focus once, to the widget of the newest request, when it is drawn: the minimap may
   * first open (phones), wait for the screen reports, and switch to the screen the widget is drawn on.
   * Each request takes a new generation; a newer 배치에서 보기 or a screen the user picks ends the older
   * ones, so a late screen list never hands focus or the selection to an earlier request.
   */
  const locateWidget = (id: string) => {
    setSelected(id);
    setLayoutOpen(true);
    setLocateSeq(value => value + 1);
    const generation = ++locateGeneration.current;
    const until = Date.now() + 15_000;
    const focusShape = () => {
      if (generation !== locateGeneration.current) return;
      const shape = document.querySelector<SVGGElement>(`svg[role="group"] g[data-widget-id="${CSS.escape(id)}"]`);
      if (shape) {
        locateGeneration.current += 1;
        shape.closest('section')?.scrollIntoView({ block: 'start' });
        shape.focus({ preventScroll: true });
      } else if (Date.now() < until) window.requestAnimationFrame(focusShape);
    };
    window.requestAnimationFrame(focusShape);
  };
  // The summary counts device, preset and widget requests, so it opens the history filtered the same way.
  const showFailed = () => {
    setHistoryFailedOnly(true);
    scrollToSection('activity');
  };
  const options = selectedWidget ? (
    // Keyed by widget only: the form follows the copy and pending request itself and keeps unsent edits.
    <WidgetOptions key={selectedWidget.id}
      uid={uid} device={record} widget={selectedWidget} request={selectedRequest} accountTheme={theme} now={now} />
  ) : null;

  return (
    <article aria-labelledby="device-name" className={control.detail}>
      <header className={control.deviceHeader}>
        <DeviceIcon kind={record.kind} size={24} />
        <div className={control.deviceTitle}>
          <h2 id="device-name" className={control.deviceName}>{deviceName(record)}</h2>
          <p className={control.deviceMeta}>
            <ConnectionStatus lastSeenAt={record.lastSeenAt} now={now} />
            <span>{kindLabels[record.kind]}</span>
            {widgetCount != null ? <span>위젯{countText}</span> : null}
          </p>
        </div>
      </header>
      <RequestSummary requests={requestList} now={now} onShowFailed={showFailed} className={control.narrowOnly} />
      {device.fromCache ? <CachedNote /> : null}
      <IntroHelp />

      <DetailNav windows={windows} requests={requestList} now={now} onShowFailed={showFailed} />

      <section id="widgets" className={control.panel} aria-labelledby="widgets-title">
        <div className={control.panelHead}>
          <h3 id="widgets-title" className={control.panelTitle}>위젯{widgetList ? ` ${widgetList.length}개` : ''}</h3>
          <p className={control.panelHint}>{narrow ? '위젯을 누르면 불투명도·표시 항목·테마를 바꿀 수 있습니다.' : '위젯을 고르면 옆에서 불투명도·표시 항목·테마를 바꿀 수 있습니다.'}</p>
        </div>
        {widgets.state === 'error' && !windows ? <p className={`${styles.message} ${styles.error}`} role="alert">{loadErrorText(widgets.error)}</p>
          : widgetList == null || requestList == null ? (requests.state === 'error' || widgets.state === 'error' ? null : <LoadingList count={1} />)
          : widgetList.length === 0 ? (windows ? <p className={control.note}>바꿀 수 있는 위젯이 없습니다.</p> : <WidgetTable widgets={reportedWidgets ?? []} kind={record.kind} />)
          : (
            <>
              {!windows ? <p className={control.note}>Android 홈 화면 위젯의 위치와 크기는 런처가 정하므로 여기서 바꿀 수 없습니다. 위젯을 골라 표시 항목·테마·불투명도를 바꿀 수 있습니다.</p> : null}
              <div className={control.widgetsLayout}>
                <WidgetCards uid={uid} deviceId={record.id} kind={record.kind} widgets={widgetList} displays={windows ? displayList : null} latest={latest}
                  selectedId={selectedWidget?.id ?? null} onSelect={selectFromCard} onEdit={editWidget} onLocate={locateWidget}
                  filter={filter} onFilter={setFilter} now={now} />
                {!narrow && options ? <div id="options" className={control.optionsColumn}>{options}</div> : null}
              </div>
              {narrow ? <Sheet title="위젯 옵션" open={sheetOpen && options != null} onClose={closeSheet}
                returnFocus={() => selectedWidget ? document.querySelector<HTMLElement>(`[data-widget-card="${CSS.escape(selectedWidget.id)}"]`) : null}>{options}</Sheet> : null}
            </>
          )}
        {requests.state === 'error' ? <p className={`${styles.message} ${styles.error}`} role="alert">요청 상태를 불러오지 못했습니다. {loadErrorText(requests.error)}</p> : null}
        {widgetList?.length && reportedWidgets?.length ? (
          <details className={control.details}>
            <summary>모든 값을 표로 보기</summary>
            <WidgetTable widgets={reportedWidgets} kind={record.kind} />
          </details>
        ) : null}
      </section>

      {windows ? (
        <section id="layout" className={control.panel} aria-labelledby="layout-title">
          <div className={control.panelHead}>
            <h3 id="layout-title" className={control.panelTitle}>위젯 배치{countText}</h3>
            <p className={control.panelHint}>위젯을 끌어 옮기고, 고른 위젯의 오른쪽 아래 손잡이를 끌어 크기를 바꿉니다.</p>
          </div>
          {widgets.state === 'error' ? <p className={`${styles.message} ${styles.error}`} role="alert">{loadErrorText(widgets.error)}</p>
            : !layoutReady ? <LoadingList count={1} />
            : widgetList.length === 0 ? <WidgetTable widgets={reportedWidgets ?? []} kind={record.kind} />
            : narrow && !layoutOpen ? (
              <div className={control.layoutClosed}>
                <p className={control.note}>{displayList?.length ? `화면 ${displayList.length}대` : '화면 정보 없음'} · 위젯 {widgetList.length}개. 배치를 바꾸려면 화면을 하나씩 크게 엽니다.</p>
                <button type="button" className={`${styles.button} ${styles.primary}`} aria-expanded={false} onClick={() => setLayoutOpen(true)}>
                  <Move size={16} aria-hidden="true" />배치 편집
                </button>
              </div>
            )
            : (
              <>
                {narrow ? (
                  <button type="button" className={control.closeLayout} aria-expanded onClick={() => setLayoutOpen(false)}>배치 편집 닫기</button>
                ) : null}
                <LayoutMinimap uid={uid} deviceId={record.id} widgets={widgetList} displays={displayList ?? []} latest={latest}
                  selectedId={selectedWidget?.id ?? null} onSelect={setSelected} now={now} oneScreen={narrow} locateSeq={locateSeq} onScreenPick={cancelLocate} />
              </>
            )}
          {displays.state === 'error' ? <p className={`${styles.message} ${styles.error}`} role="alert">화면 정보를 불러오지 못했습니다. {loadErrorText(displays.error)}</p> : null}
        </section>
      ) : null}

      <section id="theme" className={control.panel} aria-labelledby="device-theme-title">
        <div className={control.panelHead}>
          <h3 id="device-theme-title" className={control.panelTitle}>기기 테마</h3>
          <p className={control.panelHint}>이 기기의 모든 위젯에 쓰는 색입니다. 위젯마다 따로 정할 수도 있습니다.</p>
        </div>
        {requestList && accountTheme.state !== 'loading' ? (
          <DeviceThemeForm key={record.settingsVersion}
            uid={uid} device={record} request={themeRequest} slotRequest={slotRequest} accountTheme={theme} now={now} />
        ) : <LoadingList count={1} />}
      </section>

      {windows ? (
        <section id="presets" className={control.panel} aria-labelledby="preset-title">
          <div className={control.panelHead}>
            <h3 id="preset-title" className={control.panelTitle}>조합 보내기</h3>
            <p className={control.panelHint}>저장해 둔 위젯 배치(조합)를 이 PC로 한 번에 보냅니다.</p>
          </div>
          {requestList && presets.state !== 'loading' ? (
            <PresetDeployForm uid={uid} device={record} request={presetRequest} slotRequest={slotRequest} presets={presets.state === 'ready' ? presets.value : null} now={now} />
          ) : <LoadingList count={1} />}
        </section>
      ) : null}

      <section id="activity" className={control.panel} aria-labelledby="history-title">
        <div className={control.panelHead}>
          <h3 id="history-title" className={control.panelTitle}>진단과 요청 기록</h3>
        </div>
        <DeviceIssues record={record} widgets={rawWidgets} displays={displayList} requests={requestList} now={now} />
        <div className={control.historyHead}>
          <h4 className={control.subHeading}>요청 기록</h4>
          {requestList && requestList.length ? (
            <div className={control.filterChips} role="group" aria-label="요청 기록 거르기">
              <button type="button" className={control.filterChip} aria-pressed={!historyFailedOnly} onClick={() => setHistoryFailedOnly(false)}>
                전체 <span className={control.count}>{requestList.length}</span>
              </button>
              <button type="button" className={control.filterChip} aria-pressed={historyFailedOnly} onClick={() => setHistoryFailedOnly(true)}
                data-tone={failedRequests.length ? 'attention' : undefined}>
                확인 필요 <span className={control.count}>{failedRequests.length}</span>
              </button>
            </div>
          ) : null}
        </div>
        {!requestList ? (requests.state === 'error' ? null : <LoadingList count={1} />)
          : historyFailedOnly && failedRequests.length === 0 ? <p className={control.note}>최근 7일 안에 거절되거나 만료된 요청이 없습니다.</p>
          : <RequestHistory key={historyFailedOnly ? 'failed' : 'all'} requests={historyFailedOnly ? failedRequests : requestList} widgetKinds={widgetKinds} now={now} />}
      </section>

      <section id="device" className={control.panel} aria-labelledby="device-manage-title">
        <div className={control.panelHead}>
          <h3 id="device-manage-title" className={control.panelTitle}>기기 관리</h3>
        </div>
        <details className={control.details}>
          <summary>기기 정보 보기</summary>
          <dl className={styles.facts}>
            <div><dt>종류</dt><dd>{kindLabels[record.kind]}</dd></div>
            <div><dt>기기가 보고한 이름</dt><dd>{record.reportedName}</dd></div>
            <div><dt>앱 버전</dt><dd>{record.appVersion}</dd></div>
            <div><dt>OS</dt><dd>{record.osVersion}</dd></div>
            <div><dt>마지막 연결</dt><dd>{lastSeenText(record.lastSeenAt, now)}</dd></div>
            <div><dt>처음 연결</dt><dd>{record.createdAt ? record.createdAt.toLocaleDateString('ko-KR') : '-'}</dd></div>
          </dl>
        </details>
        <h4 className={control.subHeading}>이름</h4>
        <RenameForm key={record.id} uid={uid} device={record} />
        <h4 className={control.subHeading}>목록에서 빼기</h4>
        <RemoveDevice uid={uid} device={record} />
      </section>
    </article>
  );
}
