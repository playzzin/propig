'use client';

import { useCallback, useEffect, useRef, useState, useSyncExternalStore, type ReactNode } from 'react';
import dynamic from 'next/dynamic';
import { collection, limit, onSnapshot, query } from 'firebase/firestore';
import { CalendarDays, ChartCandlestick, CircleAlert, CircleCheck, CircleDashed, CircleX, Clock3, RefreshCw, Cpu, Gauge, Grid2X2, ListChecks, ListTodo, Monitor, MonitorUp, NotebookPen, PanelsTopLeft, Settings2 } from 'lucide-react';
import { useAuth } from '@/contexts/AuthContext';
import { db } from '@/firebase/config';
import { isWindowsDashboard } from '@/lib/desktopWorkspaceRoute';
import { CalendarPanel } from './ClockCalendar';
import { WeatherPanel } from './WeatherPanel';
import { UsageNotes } from './UsageNotes';
import { DockPanel, MiraBoxPanel, StandaloneMiraBoxPanel, SystemPanel, UsagePanel, type MiraPress } from './DevicePanels';
import { isPcPanel, pcPanels, webPcPanels, windowsOnlyPcPanels, readLocalMiraBox, readPcAlias, readPcDock, readPcShareItems, readPcSnapshot, type LocalMiraBox, type MiraModel, type PcDockItem, type PcPanel, type PcShareItems, type PcSnapshot } from './pcSnapshot';
import styles from './PcWidgetBoard.module.css';

type Device = { id: string; sample: PcSnapshot };
type Cloud = { uid: string; devices: Device[]; failed?: boolean; cached?: boolean };
const deletionLabels = {
  pending: '공유를 중지했어요. 웹 사본 삭제를 기다리는 중입니다.',
  deleting: '웹에서 이 PC의 측정값을 삭제하는 중입니다.',
  failed: '웹 사본을 삭제하지 못했어요. 앱이 자동으로 다시 시도합니다.',
  complete: '웹에서 이 PC의 측정값을 삭제했어요.',
};
type DeletionStatus = keyof typeof deletionLabels;
type Personalization = { alias: string | null; shareItems: PcShareItems; dock: PcDockItem[] | null };
type Native = { requestId: string; sample: PcSnapshot; sharing: boolean; removing: boolean; deletionStatus: DeletionStatus | null;
  cloudStatus: string; result: string; localMiraBox: LocalMiraBox | null; personalization: Personalization | null };
type Bridge = {
  postMessage: (data: object) => void;
  addEventListener: (type: 'message', callback: (e: MessageEvent) => void) => void;
  removeEventListener: (type: 'message', callback: (e: MessageEvent) => void) => void;
};
const MarketDashboard = dynamic(() => import('../market/MarketDashboard'));
const icons = { system: Cpu, clock: Clock3, calendar: CalendarDays, usage: Gauge, mirabox: Grid2X2, 'mirabox-n4': Grid2X2, dock: PanelsTopLeft, market: ChartCandlestick };
const everydayWidgets = [
  { label: '할 일', icon: ListTodo, entries: [{ id: 'todo', label: '빠른 할 일' }, { id: 'todo-planner', label: '전체 일정표' }] },
  { label: '메모', icon: NotebookPen, entries: [{ id: 'memo', label: '빠른 메모' }, { id: 'memo-workspace', label: '메모장 전체 보기' }, { id: 'sticky-notes', label: '스티커 메모' }] },
  { label: '습관', icon: ListChecks, entries: [{ id: 'habit-daily', label: '습관 트래커' }] },
];
const subscribeRoute = () => () => {};
const initialPanel = (): PcPanel => { const p = new URLSearchParams(window.location.search).get('panel'); return isPcPanel(p) ? p : 'system'; };
const serverPanel = (): PcPanel => 'system';
const hasNativeSettings = () => (window as Window & { __geuttunCaptionSettings?: boolean }).__geuttunCaptionSettings === true;
const noNativeSettings = () => false;
const bridge = () => (window as Window & {chrome?: {webview?: Bridge}}).chrome?.webview;
const hasNativeVisibility = () => (window as Window & { __geuttunPcWidgetVisibility?: boolean }).__geuttunPcWidgetVisibility === true;
const hasNativeActionIds = () => (window as Window & { __geuttunPcWidgetActionIds?: boolean }).__geuttunPcWidgetActionIds === true;
const hasMiraSkinFrame = () => (window as Window & { __geuttunMiraSkinFrame?: boolean }).__geuttunMiraSkinFrame === true;
const actionTimeout = 30_000;
const missingActionResult = 'Windows 응답을 받지 못했습니다. 확인 창이나 실행된 창에서 동작 결과를 확인해 주세요.';

function useNativeWidget(requestId?: string, standaloneMira?: MiraModel, recoverActions = false) {
  const [state, setState] = useState<Native | null>(null);
  const [pendingAction, setPending] = useState<{ requestId: string; target: string; press?: MiraPress } | null>(null);
  const [actionResult, setActionResult] = useState<{ requestId: string; message: string; press?: MiraPress } | null>(null);
  const pending = pendingAction?.requestId === requestId ? pendingAction?.target ?? null : null;
  const waiting = pending !== null;
  const nextActionId = useRef(0);
  const inFlight = useRef<{ requestId: string; actionId?: number; timer: number; press?: MiraPress } | null>(null);
  const send = useCallback((target?: string) => {
    if (!requestId) return;
    bridge()?.postMessage({ version: 1, requestId, type: target ? 'pc-widget-action' : 'pc-widget-read', ...(target && {target}) });
  }, [requestId]);
  useEffect(() => {
    const host = requestId && bridge();
    if (!host || !requestId) return;
    const nativeVisibility = hasNativeVisibility();
    let expanded = !nativeVisibility;
    let interval: number | undefined;
    const syncPolling = () => {
      if (standaloneMira) document.documentElement.toggleAttribute('data-mira-collapsed', !expanded || document.visibilityState === 'hidden');
      if (!expanded || document.visibilityState === 'hidden') {
        window.clearInterval(interval);
        interval = undefined;
      } else if (interval === undefined) {
        send();
        interval = window.setInterval(() => send(), 4000);
      }
    };
    const receive = ({data}: MessageEvent) => {
      if (data?.version !== 1 || data.requestId !== requestId) return;
      if (nativeVisibility && data.type === 'pc-widget-visibility' && typeof data.expanded === 'boolean') {
        expanded = data.expanded;
        syncPolling();
        return;
      }
      const finish = (result: string, actionId?: number) => {
        const active = inFlight.current;
        if (active?.requestId !== requestId || active.actionId !== actionId) return;
        window.clearTimeout(active.timer);
        inFlight.current = null;
        setPending(null);
        setActionResult({requestId, message: result, press: active.press});
      };
      if (data.type === 'pc-widget-action-result') {
        if (recoverActions && typeof data.actionId === 'number' && typeof data.result === 'string') finish(data.result, data.actionId);
        return;
      }
      if (data.type !== 'pc-widget-state') return;
      if (recoverActions && typeof data.result === 'string') finish(data.result);
      const sample = readPcSnapshot(data.data?.sample);
      if (!sample) return;
      const deletion = data.data.deletionStatus;
      const deletionStatus = typeof deletion === 'string' && Object.hasOwn(deletionLabels, deletion) ? deletion as DeletionStatus : null;
      const preferences = data.data.personalization;
      const shareItems = readPcShareItems(preferences?.shareItems);
      const personalization = shareItems ? { alias: readPcAlias(preferences?.alias), shareItems,
        dock: readPcDock(preferences?.dock),
      } : null;
      setState(previous => ({ requestId, sample, personalization, sharing: data.data.sharing === true, removing: data.data.removing === true,
        deletionStatus,
        localMiraBox: standaloneMira ? readLocalMiraBox(data.localMiraBox, standaloneMira) : null,
        cloudStatus: typeof data.data.cloudStatus === 'string' ? data.data.cloudStatus : '',
        result: !recoverActions && typeof data.result === 'string' ? data.result : previous?.requestId === requestId ? previous.result : '' }));
      if (!recoverActions && typeof data.result === 'string') setPending(null);
    };
    host.addEventListener('message', receive);
    document.addEventListener('visibilitychange', syncPolling);
    if (nativeVisibility) host.postMessage({ version: 1, requestId, type: 'pc-widget-visibility-ready' });
    syncPolling();
    return () => {
      host.removeEventListener('message', receive);
      window.clearInterval(interval);
      const active = inFlight.current;
      if (active && active.requestId === requestId) {
        window.clearTimeout(active.timer);
        inFlight.current = null;
      }
      document.removeEventListener('visibilitychange', syncPolling);
      if (standaloneMira) document.documentElement.removeAttribute('data-mira-collapsed');
    };
  }, [requestId, send, standaloneMira, recoverActions]);
  const action = (target: string, press?: MiraPress) => {
    if (!requestId) return;
    if (!recoverActions) {
      setPending({requestId, target});
      send(target);
      return;
    }
    if (inFlight.current?.requestId === requestId) return;
    const host = bridge();
    if (!host) {
      setActionResult({requestId, message: 'Windows 위젯에 연결할 수 없습니다. 위젯을 다시 열어 주세요.', press});
      return;
    }
    const actionId = hasNativeActionIds() ? ++nextActionId.current : undefined;
    const active = {requestId, actionId, press, timer: window.setTimeout(() => {
      if (inFlight.current !== active) return;
      setActionResult({requestId, message: actionId === undefined
        ? `${missingActionResult} 계속하려면 위젯을 다시 열어 주세요.` : missingActionResult, press});
      // Untagged old hosts can only complete the outstanding action in this document.
      if (actionId !== undefined) {
        inFlight.current = null;
        setPending(null);
      }
    }, actionTimeout)};
    inFlight.current = active;
    setPending({requestId, target, press});
    setActionResult(null);
    try {
      host.postMessage({version: 1, requestId, type: 'pc-widget-action', target, ...(actionId !== undefined && {actionId})});
    } catch {
      window.clearTimeout(active.timer);
      inFlight.current = null;
      setPending(null);
      setActionResult({requestId, message: missingActionResult, press});
    }
  };
  const refresh = () => {
    if (inFlight.current?.requestId !== requestId) setActionResult(null);
    setState(previous => previous?.requestId === requestId && previous ? { ...previous, result: '' } : previous);
    send();
  };
  const feedback = actionResult?.requestId === requestId ? actionResult : null;
  return { native: state?.requestId === requestId ? state : null, waiting, syncWaiting: pending?.startsWith('mira-sync/'),
    pendingPress: pendingAction?.requestId === requestId ? pendingAction?.press : undefined,
    result: feedback?.message, resultPress: feedback?.press, action, refresh, windowAction: send };
}

function useCloudDevices(uid: string | undefined) {
  const [state, setState] = useState<Cloud | null>(null);
  useEffect(() => {
    if (!uid) return;
    let active = true;
    const source = query(collection(db, 'users', uid, 'pcWidgetDevices'), limit(50));
    // Metadata changes too, so a cached first answer is followed by the server's confirmation.
    const unsubscribe = onSnapshot(source, { includeMetadataChanges: true }, snapshot => {
      if (!active) return;
      const devices = snapshot.docs.flatMap(doc => {
        const value = doc.get('sample');
        const sample = typeof value === 'string' && value.length <= 32768 ? readPcSnapshot(value) : null;
        return sample && /^[a-f0-9]{32}$/.test(doc.id) ? [{ id: doc.id, sample }] : [];
      }).sort((a,b) => Number(b.sample.source === 'windows') - Number(a.sample.source === 'windows') || a.id.localeCompare(b.id));
      setState({uid, devices, cached: snapshot.metadata?.fromCache === true});
    }, () => { if (active) setState({uid, devices: [], failed: true}); });
    return () => { active = false; unsubscribe(); };
  }, [uid]);
  return uid && state?.uid === uid ? state : null;
}

const shareOptions = [
  { id: 'system', label: '시스템 정보와 센서' },
  { id: 'usage', label: 'AI 사용량' },
  { id: 'mirabox', label: 'MiraBox XL·N4 키 종류' },
] as const;

function shareMask(items: PcShareItems) {
  return shareOptions.map(({id}) => items[id] ? '1' : '0').join('');
}

function PcSharingSettings({personalization, waiting, save, shareControl}: {
  personalization: Personalization; waiting: boolean; save: (target: string) => void;
  shareControl: (hasUnsavedChanges: boolean) => ReactNode;
}) {
  const [alias, setAlias] = useState(personalization.alias ?? '');
  const [items, setItems] = useState(personalization.shareItems);
  const mask = shareMask(items);
  const changed = alias.trim() !== (personalization.alias ?? '') || mask !== shareMask(personalization.shareItems);
  return <><form className={styles.personalization} onSubmit={event => {
    event.preventDefault();
    save('pc-personalize/' + mask + '/' + encodeURIComponent(alias.trim()));
  }}>
    <label className={styles.alias}>PC 별칭
      <input type="text" value={alias} maxLength={32} disabled={waiting} onChange={event => setAlias(event.target.value)} />
    </label>
    <fieldset disabled={waiting}>
      <legend>웹 공유 항목</legend>
      {shareOptions.map(({id, label}) => <label key={id}>
        <input type="checkbox" checked={items[id]} onChange={event => setItems({...items, [id]: event.target.checked})} />
        {label}
      </label>)}
    </fieldset>
    <button type="submit" disabled={waiting || !changed}>
      PC 설정 저장
    </button>
  </form>{shareControl(changed)}</>;
}

export default function PcWidgetBoard({requestId}: { requestId?: string }) {
  const { currentUser, loading } = useAuth();
  const desktop = Boolean(requestId);
  const entry = useSyncExternalStore(subscribeRoute, initialPanel, serverPanel);
  const [selected, setPanel] = useState<PcPanel | null>(null);
  // 그뚠웹(일반 브라우저)에는 달력·바로가기 독·국내 증시가 없다. Windows 위젯과 그뚠뎃 대시보드만 연다.
  const windowsHost = desktop || isWindowsDashboard;
  const tabs = windowsHost ? pcPanels : webPcPanels;
  const requested = selected ?? entry;
  const panel: PcPanel = windowsHost || !windowsOnlyPcPanels.includes(requested) ? requested : 'system';
  const panelLabel = pcPanels.find(p => p.id === panel)?.label;
  function selectPanel(next: PcPanel) {
    setPanel(next);
    if (isWindowsDashboard && !desktop) {
      const url = new URL(window.location.href);
      url.searchParams.set('panel', next);
      window.history.replaceState(window.history.state, '', url);
    }
  }
  const localPanel = panel === 'clock' || panel === 'calendar' || panel === 'market';
  const compactSystem = desktop && panel === 'system';
  const [deviceId, chooseDevice] = useState('');
  const [settings, setSettings] = useState(false);
  const [miraSettingsRequest, setMiraSettingsRequest] = useState(0);
  const connectionHeading = useRef<HTMLHeadingElement>(null);
  const nativeSettings = useSyncExternalStore(subscribeRoute, hasNativeSettings, noNativeSettings);
  const skinFrame = useSyncExternalStore(subscribeRoute, hasMiraSkinFrame, noNativeSettings);
  const [now, setNow] = useState(0);
  const miraModel = panel === 'mirabox-n4' ? 'n4' : panel === 'mirabox' ? 'xl' : undefined;
  const standaloneMira = desktop ? miraModel : undefined;
  const {native, waiting, syncWaiting, pendingPress, result, resultPress, action, refresh, windowAction} = useNativeWidget(panel === 'market' ? undefined : requestId,
    standaloneMira, !!miraModel || panel === 'dock');
  const mira = native?.localMiraBox?.model === miraModel ? native?.localMiraBox : null;
  const localMiraView = !!standaloneMira && (standaloneMira === 'n4' || !native || !!mira || miraSettingsRequest > 0);
  const deletionStatus = native?.deletionStatus ?? (native?.removing
    ? native.cloudStatus.startsWith('웹과 연결하지 못했습니다.') ? 'failed' : 'pending' : null);
  const sharingStatus = deletionStatus ? deletionLabels[deletionStatus] : native?.cloudStatus;
  const cloud = useCloudDevices(desktop || localPanel ? undefined : currentUser?.uid);
  useEffect(() => {
    if (!desktop || !nativeSettings) return;
    const open = (event: Event) => {
      if (standaloneMira && event instanceof CustomEvent && event.detail === 'mirabox-local') {
        setMiraSettingsRequest(value => value + 1);
        return;
      }
      setSettings(true);
      connectionHeading.current?.focus();
    };
    window.addEventListener('geuttun-pc-connection-settings', open);
    return () => window.removeEventListener('geuttun-pc-connection-settings', open);
  }, [desktop, nativeSettings, standaloneMira]);
  useEffect(() => {
    if (settings && nativeSettings) connectionHeading.current?.focus();
  }, [settings, nativeSettings]);
  useEffect(() => {
    let active = true;
    queueMicrotask(() => { if (active) setNow(Date.now()); });
    const timer = window.setInterval(() => setNow(Date.now()), 30_000);
    return () => { active = false; window.clearInterval(timer); };
  }, []);
  const device = cloud?.devices.find(row => row.id === deviceId) ?? cloud?.devices[0];
  const sample = desktop ? native?.sample : device?.sample;
  const systemScope = desktop ? requestId : `${currentUser?.uid ?? ''}/${device?.id ?? ''}`;
  const onPc = sample?.source === 'windows';
  const sharedItems = desktop ? undefined : sample?.sharedItems;
  const shareItem = miraModel ? 'mirabox' : panel === 'system' || panel === 'usage' ? panel : undefined;
  const omitted = shareItem && sharedItems && !sharedItems[shareItem];
  const fresh = !!sample && now - sample.sampledAt <= 180_000;
  const stamp = sample && new Date(sample.sampledAt).toLocaleTimeString('ko-KR', {hour:'2-digit', minute:'2-digit', timeZone:'Asia/Seoul'});
  const status = sample ? ((fresh ? '측정 ' : '마지막 수신 ') + stamp + ' · 한국 시각')
    : desktop ? '이 PC 측정 중' : loading ? '계정 확인 중' : !currentUser ? '로그인하면 공유한 PC가 표시됩니다.'
    : cloud?.failed ? 'PC 목록을 불러오지 못했습니다.' : !cloud ? '공유한 PC 확인 중' : '공유한 PC가 없습니다.';
  // 그뚠 공통 규칙(docs/geuttun-design-rules.md): 상태는 색·아이콘·말을 함께 쓴다. 웹은 PC가 기록한 측정 시각
  // (sampledAt)만 알 수 있으므로 '실행 중'이라고 단정하지 않고 측정 시각과 측정 뒤 경과를 보여 준다. 서버에서 확인한
  // 3분 이내 값만 적용됨, 이 기기의 캐시 사본은 반영 중(서버 확인 대기), 오래된 값·구형 형식·시각 오차는 확인 필요,
  // 목록 실패만 오류다. 캐시에서 온 값은 어느 경우든 '이 기기에 저장된 사본, 서버 확인 중'을 함께 쓴다.
  const fromCache = !!cloud?.cached;
  const emptyCache = !desktop && !sample && fromCache && !!cloud && cloud.devices.length === 0;
  const pcName = cloud && cloud.devices.length > 1 ? '선택한 PC' : sample?.alias || '공유한 PC';
  const age = sample && now ? now - sample.sampledAt : null;
  const minutes = (ms: number) => Math.max(1, Math.round(Math.abs(ms) / 60_000));
  const link: 'checking' | 'legacy' | 'future' | 'stale' | 'cached' | 'recent' | undefined = !sample ? undefined
    : age === null ? 'checking' : sample.source === 'legacy' ? 'legacy' : age < -60_000 ? 'future'
    : age > 180_000 ? 'stale' : cloud?.cached ? 'cached' : 'recent';
  const tone = link === 'recent' ? 'applied' : link === 'cached' ? 'pending' : link && link !== 'checking' ? 'attention'
    : !sample && cloud?.failed ? 'error' : emptyCache ? 'pending' : undefined;
  const ToneIcon = tone === 'applied' ? CircleCheck : tone === 'pending' ? RefreshCw : tone === 'attention' ? CircleAlert
    : tone === 'error' ? CircleX : CircleDashed;
  const elapsed = age === null ? '' : age < 60_000 ? '1분 이내' : age < 90 * 60_000 ? `${minutes(age)}분`
    : age < 36 * 3_600_000 ? `${Math.round(age / 3_600_000)}시간` : `${Math.round(age / 86_400_000)}일`;
  const cacheNote = '이 기기에 저장된 사본, 서버 확인 중';
  const connection = !sample ? (emptyCache ? '이 기기에 저장된 PC 목록이 비어 있습니다 · 서버 확인 중' : status) : {
    checking: `${pcName} · 측정 시각 확인 중`,
    legacy: `${pcName} · 이전 형식의 측정값`,
    future: `${pcName} · 측정 시각이 이 기기보다 ${age === null ? 0 : minutes(age)}분 앞섭니다`,
    stale: `${pcName} · 측정 뒤 ${elapsed} 지남, 새 값 없음`,
    cached: `${pcName} · ${cacheNote}`,
    recent: `${pcName} · 서버에서 받은 측정값, 측정 뒤 ${elapsed}`,
  }[link ?? 'checking'];
  const connectionDetail = !sample ? null : [`측정 ${stamp}`, {
    checking: null,
    legacy: '그뚠뎃을 업데이트하면 연결 상태가 보입니다',
    future: 'PC와 이 기기의 시계를 확인해 주세요',
    stale: '그뚠뎃이 꺼져 있거나 공유가 멈췄을 수 있습니다',
    cached: `측정 뒤 ${elapsed} · 서버에서 새 값을 받으면 바뀝니다`,
    recent: '그때까지 그뚠뎃이 이 PC에서 공유하고 있었습니다',
  }[link ?? 'checking'], fromCache && link !== 'cached' ? cacheNote : null].filter(Boolean).join(' · ');
  const launch = (id: string) => {
    if (desktop) action(id);
    else window.location.href = 'propig-widgets:dock/' + (device ? device.id + '/' : '') + id;
  };
  const pressKey = (index: number, layoutId: number) => {
    if (desktop) action('key/' + layoutId + '/' + index);
    else if (device) window.location.href = 'propig-widgets:' + (miraModel === 'n4' ? 'press-n4/' : 'press/') + device.id + '/' + layoutId + '/' + index;
  };
  const shareControl = (hasUnsavedChanges: boolean) => native?.removing ? (
    <button type="button" disabled={waiting || deletionStatus === 'deleting'}
      onClick={() => action(native.deletionStatus ? 'share-delete-retry' : 'share-off')}>웹 사본 삭제 다시 시도</button>
  ) : (
    <button type="button" disabled={waiting || !native || (!native.sharing && hasUnsavedChanges)}
      title={!native?.sharing && hasUnsavedChanges ? 'PC 설정을 먼저 저장해 주세요.' : undefined}
      onClick={() => action(native?.sharing ? 'share-off' : 'share-on')}>
      {native?.sharing ? '공유 중지 및 웹 측정값 삭제' : '이 PC를 내 웹에 공유'}
    </button>
  );
  return <main className={styles.board} data-compact={desktop || undefined} data-compact-system={compactSystem || undefined}
    data-local-mira={localMiraView || undefined} data-geuttun-theme={desktop ? undefined : 'neon-glass'}>
    {!localMiraView && (!desktop || !nativeSettings) && <header className={styles.heading}>
      <div className={styles.title}><Monitor size={22} aria-hidden="true"/><h1>PC 위젯</h1></div>
      {desktop && panel !== 'market' && <div className={styles.actions}>
        <button type="button" className={styles.option} aria-expanded={settings} onClick={() => setSettings(!settings)}>
          <Settings2 size={16} aria-hidden="true"/>{compactSystem ? 'PC 연결 설정' : '연결 설정'}
        </button>
      </div>}
    </header>}
    {!desktop && <section className={styles.everyday} aria-labelledby="everyday-widgets-title">
      <h2 id="everyday-widgets-title">생활 위젯</h2>
      <p>그뚠뎃에서 바탕화면 위젯으로 열립니다.</p>
      <div className={styles.everydayGrid}>
        {everydayWidgets.map(({ label, icon: Icon, entries }) => <div key={label} className={styles.everydayGroup}>
          <h3><Icon size={17} aria-hidden="true"/>{label}</h3>
          <div className={styles.actions}>
            {entries.map(entry => <a key={entry.id} className={styles.option} href={'propig-widgets:' + entry.id}>
              {entry.label}
            </a>)}
          </div>
        </div>)}
      </div>
    </section>}
    {!desktop && <nav className={styles.tabs} aria-label="PC 위젯 선택">
      {tabs.map(p => {const Icon = icons[p.id]; return <button type="button" key={p.id} aria-current={p.id === panel ? 'page' : undefined} onClick={() => selectPanel(p.id)}>
        <Icon size={17} aria-hidden="true"/>{p.label}</button>;})}
    </nav>}
    {!desktop && <div className={styles.launch} data-dashboard={isWindowsDashboard || undefined}>
      {!localPanel && <div className={styles.connection} data-tone={tone} data-connection={link ?? (emptyCache ? 'empty-cached' : undefined)}
        data-source={cloud ? (fromCache ? 'cache' : 'server') : undefined}>
        <p role="status"><ToneIcon size={16} aria-hidden="true"/><span className={styles.connectionText}>{connection}</span>
          {connectionDetail && <span className={styles.connectionDetail}>{connectionDetail}</span>}</p>
        {cloud && cloud.devices.length > 1 && <select aria-label="표시할 PC" value={device?.id ?? ''} onChange={e => chooseDevice(e.target.value)}>
          {cloud.devices.map(row => <option key={row.id} value={row.id}>{row.sample.alias || 'PC · ' + row.id.slice(-6).toUpperCase()}</option>)}
        </select>}
      </div>}
      <div className={styles.launchActions}>
        {panel !== 'market' && <a className={styles.primary} href={'propig-widgets:' + panel}>
          <MonitorUp size={16} aria-hidden="true"/>{isWindowsDashboard ? `바탕화면에 ${panelLabel} 열기` : `이 PC에서 ${panelLabel} 열기`}
        </a>}
        <a className={styles.secondary} href={'propig-widgets:settings/' + panel}>
          <Settings2 size={16} aria-hidden="true"/>{panelLabel} 위젯 설정
        </a>
      </div>
      {!isWindowsDashboard && <p className={styles.launchHint}>그뚠뎃이 설치된 이 PC에서 바탕화면 위젯과 설정 창으로 열립니다.</p>}
    </div>}
    {desktop && !localPanel && !localMiraView && (!compactSystem || !fresh) && <div className={styles.status}>
      <span className={styles.dot} data-live={fresh || undefined}/>{status}
      {cloud?.devices.length === 1 && device?.sample.alias && <strong>{device.sample.alias}</strong>}
      {cloud && cloud.devices.length > 1 && <select aria-label="표시할 PC" value={device?.id ?? ''} onChange={e => chooseDevice(e.target.value)}>
        {cloud.devices.map(row => <option key={row.id} value={row.id}>{row.sample.alias || 'PC · ' + row.id.slice(-6).toUpperCase()}</option>)}
      </select>}
    </div>}
    {desktop && settings && panel !== 'market' && <section className={styles.settings} aria-label="PC 연결 설정">
      <h2 tabIndex={-1} ref={connectionHeading}>이 PC 연결</h2>
      {nativeSettings && <button type="button" onClick={() => setSettings(false)}>연결 설정 닫기</button>}
      <p>웹 공유를 켜면 약 1분마다 내 계정에 측정값을 보냅니다.</p>
      {native?.personalization ? <PcSharingSettings
        key={JSON.stringify([native.personalization.alias, native.personalization.shareItems])}
        personalization={native.personalization} waiting={waiting} save={action} shareControl={shareControl}/>
        : <><p>공유 데이터는 시스템 정보, AI 사용량, MiraBox XL·N4 키 종류입니다.</p>{shareControl(false)}</>}
      {sharingStatus && <p role={deletionStatus === 'failed' ? 'alert' : 'status'}>{sharingStatus}</p>}
      {onPc && <>
        <h3>AI 사용량 연결</h3>
        <p>Codex는 로그인된 CLI에서 한도를 읽습니다. Claude Code는 로그인 상태와 이 PC의 일별 토큰을 자동으로 확인합니다. Claude의 5시간·7일 한도와 Antigravity CLI 한도는 상태줄을 연결하면 갱신됩니다.</p>
        {([['claude','Claude Code'], ['antigravity','Antigravity CLI']] as const).map(([id,name]) =>
          <div className={styles.actions} key={id}><button type="button" disabled={waiting} onClick={() => action('statusline/'+id+'/connect')}>{name} 연결</button>
            <button type="button" disabled={waiting} aria-label={name+' 연결 해제'} onClick={() => action('statusline/'+id+'/remove')}>연결 해제</button></div>)}
        <h3>바로가기 독</h3>
        <button type="button" disabled={waiting} onClick={() => action('choose-workspace')}>작업 폴더 선택</button>
      </>}
    </section>}
    {!localPanel && sample?.source === 'legacy' && <p className={styles.help}>이 PC는 이전 버전으로 연결되어 있습니다. 독립형 위젯을 사용하려면 그뚠뎃을 업데이트해 주세요.</p>}
    {!localPanel && !desktop && !sample && !loading && <p className={styles.help}>그뚠뎃의 <strong>위젯 → 시스템 정보 → 연결 설정</strong>에서 이 PC를 웹에 공유할 수 있습니다.</p>}
    {omitted && <p className={styles.help} role="status">이 PC의 웹 공유에서 선택하지 않은 항목입니다.</p>}
    {!omitted && <div className={styles.panel}>
      {panel === 'system' && <SystemPanel key={`${systemScope}/${sample?.source ?? ''}`} browserScope={desktop ? undefined : systemScope}
        system={sample?.system ?? null} sensors={sample?.sensors ?? null} desktop={desktop}
        onSensorHelp={desktop || isWindowsDashboard ? () => launch('core-temp-info') : undefined}/>}
      {panel === 'clock' && <WeatherPanel externalLinks={!desktop}/>}
      {panel === 'calendar' && <CalendarPanel/>}
      {panel === 'usage' && <><UsagePanel usage={sample?.usage ?? null}/>
        {desktop && onPc && <UsageNotes key={requestId} action={action} waiting={waiting} usage={sample?.usage ?? null}/>}</>}
      {miraModel && (localMiraView
        ? <StandaloneMiraBoxPanel model={miraModel} deck={mira ?? null} missingLocalDeck={!!native && !mira}
            result={result} resultPress={resultPress} pendingPress={pendingPress}
            waiting={waiting} syncWaiting={syncWaiting} settings={settings} localSettingsRequest={miraSettingsRequest}
            onSettings={nativeSettings ? undefined : () => setSettings(!settings)}
            onClose={skinFrame ? () => windowAction('mira-window-close') : undefined}
            onWindowSettings={skinFrame ? () => windowAction('mira-window-settings') : undefined}
            onRefresh={refresh} onPress={(index, layoutId, name) => action(`mira-key/${layoutId}/${index}`, {index, layoutId, name})}
            onBrowse={(profileId, pageId) => {
              if (!mira?.settings?.syncDevice) action(`mira-view/${profileId}/${pageId}`);
              else if (mira.syncRevision) action(`mira-sync/${mira.syncRevision}/${profileId}/${pageId}`);
            }}
            onSyncChange={enabled => action(enabled ? 'mira-sync-on' : 'mira-sync-off')}
            onMonitorChange={id => action(`mira-monitor/${id || 'default'}`)}
            onFollow={() => action('mira-follow')}
            onControls={onPc ? () => action('mira-controls') : undefined}/>
        : <MiraBoxPanel model={miraModel} mirabox={(miraModel === 'n4' ? sample?.miraboxN4 : sample?.mirabox) ?? null}
            onAction={onPc ? launch : undefined} onPress={onPc ? pressKey : undefined}
            waiting={waiting} result={result}/>)}
      {panel === 'dock' && <DockPanel onAction={onPc ? launch : undefined} desktop={desktop} waiting={waiting} result={result}
        items={native?.personalization?.dock} onEdit={native?.personalization?.dock ? () => action('dock-edit') : undefined}/>}
      {panel === 'market' && <MarketDashboard compact={desktop}/>}
    </div>}
    {!localMiraView && native?.result && <p className={styles.help} role="status">{native.result}</p>}
  </main>;
}
