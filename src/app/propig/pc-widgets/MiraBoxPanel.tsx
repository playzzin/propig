import { useEffect, useId, useRef, useState, type CSSProperties, type KeyboardEvent, type ReactNode } from 'react';
import {
  AppWindow, ArrowRightLeft, ArrowUpRight, Ban, Blocks, Bot, ChevronLeft, ChevronRight, Folder, GitBranch, Globe,
  Keyboard, LayoutGrid, Monitor, PanelsTopLeft, RefreshCw, Settings2, Sparkles, Square, SquareTerminal, X, type LucideIcon,
} from 'lucide-react';
import { miraDecks, type LocalMiraBox, type MiraModel, type PcMiraBox } from './pcSnapshot';
import { PanelHeading, Stamp, minute, timestamp, usePanelClock } from './DevicePanelControls';
import styles from './DevicePanels.module.css';

const slotLabels = new Map([
  ['App', '앱'], ['앱', '앱'], ['Website', '웹'], ['웹', '웹'],
  ['Codex', 'Codex'], ['GitHub', 'GitHub'], ['Unavailable', '비활성'], ['비활성', '비활성'],
  ...['폴더', '프로필', '페이지', '동작', '단축키', '노브', 'Claude', 'Antigravity', 'Gemini'].map(label => [label, label] as const),
]);
const slotIcons: Record<string, LucideIcon> = {
  '앱': AppWindow, '웹': Globe, Codex: SquareTerminal, GitHub: GitBranch, '비활성': Ban, '등록 키': Keyboard,
  폴더: Folder, 단축키: Keyboard, 프로필: LayoutGrid, 페이지: PanelsTopLeft,
  Claude: Bot, Antigravity: Sparkles, Gemini: Sparkles, 동작: Blocks,
};

type MiraBoxProps = {
  onAction?: (id: string) => void;
  model?: MiraModel;
  mirabox: PcMiraBox | null;
  onPress?: (index: number, layoutId: number) => void;
  waiting?: boolean;
  result?: string;
};

function MiraKeyArt({src, animation, icon: Icon}: {
  src: string | null; animation?: LocalMiraBox['slots'][number]['animation']; icon: LucideIcon;
}) {
  const [failed, setFailed] = useState<'animation' | 'art' | null>(null);
  if (animation && !failed) return <span className={styles.miraAnimatedArt} data-animation={animation} aria-hidden="true">
    <span className={styles.miraSheetRows}><img src={`/widgets/mirabox/${animation}-frames.png`}
      alt="" draggable={false} onError={() => setFailed('animation')}/></span>
  </span>;
  if (!src || failed === 'art') return <Icon className={styles.localKeyIcon} aria-hidden="true" />;
  return <picture><img src={src} alt="" draggable={false} onError={() => setFailed('art')}/></picture>;
}

export type MiraPress = { index: number; layoutId: number; name: string };

type StandaloneMiraProps = {
  deck: LocalMiraBox | null;
  model?: MiraModel;
  missingLocalDeck?: boolean;
  waiting: boolean;
  syncWaiting?: boolean;
  result?: string;
  pendingPress?: MiraPress;
  resultPress?: MiraPress;
  settings: boolean;
  localSettingsRequest?: number;
  onSettings?: () => void;
  onRefresh: () => void;
  onPress: (index: number, layoutId: number, name: string) => void;
  onBrowse: (profileId: string, pageId: string) => void;
  onFollow: () => void;
  onControls?: () => void;
  onClose?: () => void;
  onWindowSettings?: () => void;
  onSyncChange?: (enabled: boolean) => void;
  onMonitorChange?: (id: string) => void;
};

const miraStripSize = 5;

function revealInStrip(offset: number, index: number, last: number) {
  if (index < 0) return Math.min(offset, last);
  return Math.max(0, Math.min(last, index, Math.max(offset, index - miraStripSize + 1)));
}

// The two Rainmeter strips scroll by one item. Browsing a strip must never select a device target.
function useMiraStrip(element: HTMLDivElement | null, count: number, index: number, anchor: string) {
  const last = Math.max(0, count - miraStripSize);
  const [view, setView] = useState(() => ({ anchor, offset: revealInStrip(0, index, last) }));
  const offset = view.anchor === anchor ? Math.min(last, view.offset) : revealInStrip(view.offset, index, last);
  if (anchor !== view.anchor || offset !== view.offset) setView({ anchor, offset });
  const scroll = (target: number) => setView({ anchor, offset: Math.max(0, Math.min(last, target)) });
  useEffect(() => {
    if (!element || !last) return;
    const move = (event: WheelEvent) => {
      if (event.ctrlKey || !(event.deltaY || event.deltaX)) return;
      event.preventDefault();
      const direction = Math.sign(event.deltaY || event.deltaX);
      setView(current => ({anchor, offset: Math.max(0, Math.min(last, current.offset + direction))}));
    };
    element.addEventListener('wheel', move, { passive: false });
    return () => element.removeEventListener('wheel', move);
  }, [anchor, element, last]);
  return {offset, last, scroll};
}

function MiraBoxNavigation({navigation, panelId, reveal, syncEnabled, canSelect, onBrowse, onFollow}: {
  navigation: NonNullable<LocalMiraBox['navigation']>;
  panelId: string;
  reveal: number;
  syncEnabled: boolean;
  canSelect: boolean;
} & Pick<StandaloneMiraProps, 'onBrowse' | 'onFollow'>) {
  const { profiles, selected, deviceActive, following } = navigation;
  const [focusedTab, setFocusedTab] = useState<string | null>(null);
  const pendingFocus = useRef<string | null>(null);
  const selectedIndex = profiles.findIndex(profile => profile.id === selected?.profileId);
  const selectedProfile = profiles[selectedIndex];
  const [stripElement, setStripElement] = useState<HTMLDivElement | null>(null);
  const strip = useMiraStrip(stripElement, profiles.length, selectedIndex, `${selected?.profileId}/${selectedIndex}/${following}/${reveal}`);
  const shownTabs = profiles.slice(strip.offset, strip.offset + miraStripSize);
  useEffect(() => {
    if (!pendingFocus.current) return;
    document.getElementById(pendingFocus.current)?.focus();
    pendingFocus.current = null;
  }, [strip.offset]);
  const activeIndex = profiles.findIndex(profile => profile.id === deviceActive?.profileId);
  const activeProfile = profiles[activeIndex];
  const activePage = activeProfile?.pages.find(page => page.id === deviceActive?.pageId);
  const activeLabel = activeProfile && activePage
    ? `기기 활성 · ${activeProfile.title || `프로필 ${activeIndex + 1}`} · ${activePage.number}페이지`
    : '기기 활성 · 페이지 확인 불가';
  const selectedPageIndex = selectedProfile?.pages.findIndex(page => page.id === selected?.pageId) ?? -1;
  const selectedPage = selectedProfile?.pages[selectedPageIndex];
  const displayedLabel = selectedProfile && selectedPage
    ? `위젯 표시 · ${selectedProfile.title || `프로필 ${selectedIndex + 1}`} · ${selectedPage.number} / ${selectedProfile.pages.length} 페이지`
    : '위젯 표시 · 페이지 확인 불가';
  const previous = selectedProfile?.pages[selectedPageIndex - 1];
  const next = selectedPageIndex >= 0 ? selectedProfile?.pages[selectedPageIndex + 1] : undefined;
  const tabbableId = shownTabs.find(profile => profile.id === focusedTab)?.id
    ?? shownTabs.find(profile => profile.id === selected?.profileId)?.id ?? shownTabs[0]?.id;
  const moveTab = (event: KeyboardEvent<HTMLButtonElement>, index: number) => {
    const target = event.key === 'Home' ? 0 : event.key === 'End' ? profiles.length - 1
      : event.key === 'ArrowLeft' ? (index + profiles.length - 1) % profiles.length
        : event.key === 'ArrowRight' ? (index + 1) % profiles.length : null;
    if (target === null) return;
    event.preventDefault();
    const id = `${panelId}-${profiles[target].id}`;
    const offset = revealInStrip(strip.offset, target, strip.last);
    if (offset === strip.offset) document.getElementById(id)?.focus();
    else {
      pendingFocus.current = id;
      strip.scroll(offset);
    }
  };
  return <div className={styles.miraNavigation}>
    {profiles.length > 0 && <div className={styles.miraProfileBar} ref={setStripElement}>
      <div className={styles.miraProfiles} role="tablist" aria-label="MiraBox 프로필"
      onBlur={event => { if (!event.currentTarget.contains(event.relatedTarget)) setFocusedTab(null); }}>
      {shownTabs.map((profile, offset) => {
        const index = strip.offset + offset;
        const title = profile.title || `프로필 ${index + 1}`;
        const active = index === activeIndex;
        const alreadySelected = profile.id === selected?.profileId;
        return <button key={profile.id} type="button" role="tab" id={`${panelId}-${profile.id}`} aria-controls={panelId}
          aria-selected={alreadySelected} aria-disabled={!canSelect || undefined}
          aria-label={active ? `${title} · 기기 활성` : title} data-device-active={active || undefined} title={title}
          tabIndex={profile.id === tabbableId ? 0 : -1}
          onFocus={() => setFocusedTab(profile.id)} onKeyDown={event => moveTab(event, index)}
          onClick={() => {
            if (!canSelect) return;
            if (syncEnabled && active) onFollow();
            else if (!alreadySelected) onBrowse(profile.id, profile.preferredPageId);
            else if (selectedPage && following) onBrowse(profile.id, selectedPage.id);
          }}>
          <span>{title}</span>
        </button>;
      })}
      </div>
      {strip.last > 0 && <div className={styles.miraStripArrows}>
        <button type="button" aria-label="이전 프로필 목록" aria-disabled={strip.offset === 0}
          onClick={() => strip.scroll(strip.offset - 1)}><ChevronLeft aria-hidden="true"/></button>
        <button type="button" aria-label="다음 프로필 목록" aria-disabled={strip.offset === strip.last}
          onClick={() => strip.scroll(strip.offset + 1)}><ChevronRight aria-hidden="true"/></button>
      </div>}
    </div>}
    <div className={styles.miraPages}>
      {selectedProfile && selectedPage ? <div className={styles.miraPager} role="group" aria-label="MiraBox 페이지"
        title={displayedLabel + ' · ' + activeLabel}>
        <button type="button" aria-label="이전 페이지" aria-disabled={!canSelect || !previous}
          onClick={() => { if (canSelect && previous) onBrowse(selectedProfile.id, previous.id); }}>
          <ChevronLeft size={16} aria-hidden="true"/>
        </button>
        <span aria-hidden="true">{selectedPageIndex + 1} / {selectedProfile.pages.length}</span>
        <button type="button" aria-label="다음 페이지" aria-disabled={!canSelect || !next}
          onClick={() => { if (canSelect && next) onBrowse(selectedProfile.id, next.id); }}>
          <ChevronRight size={16} aria-hidden="true"/>
        </button>
      </div> : null}
      <span className={styles.srOnly} aria-live="polite" aria-atomic="true">{displayedLabel}</span>
      <span className={styles.srOnly} aria-live="polite" aria-atomic="true">{activeLabel}</span>
    </div>
  </div>;
}

function MiraMonitorSelector({config, waiting, onSelect}: {
  config: NonNullable<LocalMiraBox['settings']>;
  waiting: boolean;
  onSelect?: (id: string) => void;
}) {
  const {monitors, monitorId, effectiveMonitorId} = config;
  const selectedId = monitorId ?? effectiveMonitorId;
  const selectedIndex = monitors.findIndex(monitor => monitor.id === selectedId);
  const selected = monitors[selectedIndex];
  const [stripElement, setStripElement] = useState<HTMLDivElement | null>(null);
  const strip = useMiraStrip(stripElement, monitors.length, selectedIndex, `${selectedId}/${selectedIndex}`);
  const buttons = useRef(new Map<string, HTMLButtonElement>());
  const nextFocus = useRef<string>(null);
  useEffect(() => {
    if (!nextFocus.current) return;
    buttons.current.get(nextFocus.current)?.focus();
    nextFocus.current = null;
  }, [strip.offset]);
  function navigate(event: KeyboardEvent, index: number) {
    const targets: Record<string, number> = {
      ArrowLeft: index - 1, ArrowRight: index + 1, ArrowUp: index - 1, ArrowDown: index + 1,
      Home: 0, End: monitors.length - 1, PageUp: index - miraStripSize, PageDown: index + miraStripSize,
    };
    if (!Object.hasOwn(targets, event.key)) return;
    event.preventDefault();
    const target = Math.max(0, Math.min(monitors.length - 1, targets[event.key]));
    const id = monitors[target].id;
    const offset = revealInStrip(strip.offset, target, strip.last);
    if (offset === strip.offset) buttons.current.get(id)?.focus();
    else {
      nextFocus.current = id;
      strip.scroll(offset);
    }
  }
  const disconnected = monitorId !== null && selectedIndex < 0;
  const label = disconnected ? '선택한 실행 모니터가 연결되어 있지 않습니다. 화면을 다시 선택해 주세요.'
    : selected ? `실행 화면 · ${selected.label} (${monitorId ? '선택됨' : '자동'})` : '실행 화면 · 연결된 화면 확인 불가';
  return <div className={styles.miraMonitors} role="group" aria-label="실행 모니터" ref={setStripElement}>
    <div className={styles.miraMonitorHeading} title={label}>
      <strong>실행 모니터</strong>
      <span className={styles.srOnly} aria-live="polite">{label}</span>
      <button type="button" aria-pressed={!monitorId} aria-disabled={waiting || !onSelect} title="위젯이 있는 화면에서 실행"
        onClick={() => { if (!waiting && monitorId) onSelect?.(''); }}>자동</button>
    </div>
    {monitors.length > 0 && <div className={styles.miraMonitorButtons}>
      {monitors.slice(strip.offset, strip.offset + miraStripSize).map((monitor, offset) =>
        <button type="button" key={monitor.id} aria-pressed={monitor.id === monitorId}
          aria-disabled={waiting || !onSelect} data-effective={monitor.id === selectedId || undefined}
          title={monitor.label + (monitor.id === selectedId ? ' · 현재 실행 위치' : ' · 이 화면에서 실행')}
          ref={button => { if (button) buttons.current.set(monitor.id, button); else buttons.current.delete(monitor.id); }}
          onKeyDown={event => navigate(event, strip.offset + offset)}
          onClick={() => { if (!waiting && monitor.id !== monitorId) onSelect?.(monitor.id); }}>{monitor.label}</button>)}
    </div>}
    {strip.last > 0 && <div className={styles.miraStripArrows}>
      <button type="button" aria-label="이전 모니터 목록" aria-disabled={strip.offset === 0}
        onClick={() => strip.scroll(strip.offset - 1)}><ChevronLeft aria-hidden="true"/></button>
      <button type="button" aria-label="다음 모니터 목록" aria-disabled={strip.offset === strip.last}
        onClick={() => strip.scroll(strip.offset + 1)}><ChevronRight aria-hidden="true"/></button>
    </div>}
  </div>;
}

const miraKeyHints = {
  'physical-only': '기기 전용',
  'local-target-unavailable': '대상 없음',
  'plugin-unavailable': '플러그인 없음',
  'plugin-unsupported': '플러그인 확인 필요',
  'plugin-unresponsive': '플러그인 응답 없음',
} as const;

const miraKeyStates = {running: '실행 중', completed: '완료', failed: '실행 확인 실패', 'confirmation-needed': '확인 필요'} as const;

function MiraKeyCell({slot, index, layoutId, online, waiting, pendingPress, resultPress, gitHubSummary, onPress}: {
  slot?: LocalMiraBox['slots'][number];
  index: number;
  layoutId?: number | null;
  online: boolean;
  gitHubSummary?: string | null;
} & Pick<StandaloneMiraProps, 'waiting' | 'pendingPress' | 'resultPress' | 'onPress'>) {
  if (!slot) return <li data-mode="empty" title={`${index + 1}번 키, 비어 있음`}><span className={styles.emptyKey} aria-hidden="true"/></li>;
  const title = slot.title || slotLabels.get(slot.kind) || '등록 키';
  const hint = slot.unavailableReason ? miraKeyHints[slot.unavailableReason]
    : slot.mode === 'hardware' ? miraKeyHints['physical-only'] : !layoutId ? '실행 대기' : !online ? '기기 연결 필요' : null;
  const state = slot.state ? miraKeyStates[slot.state] : null;
  const detail = slot.state === 'failed' ? '실패' : state || slot.detail;
  const description = [`${index + 1}번 키`, title, slot.detail, hint, state].filter(Boolean).join(', ');
  const codex = slot.kind === 'Codex', github = slot.kind === 'GitHub';
  const keyInfo = [slot.group, github && /^PR [＃#]/.test(title) && gitHubSummary, !hint &&
    (codex ? '선택한 모니터의 Codex에서 실행' : github ? '선택한 저장소의 GitHub 작업' : slot.kind === '웹' ? '웹사이트 열기' : '앱 또는 폴더 열기')];
  const tooltip = [description, ...keyInfo].filter(Boolean).join(' · ');
  const runnable = !!layoutId && online && (slot.mode === 'confirm' || slot.mode === 'local');
  const press = pendingPress ?? resultPress;
  const feedback = press && press.layoutId === layoutId && press.index === index ? pendingPress ? 'pending' : 'result' : undefined;
  const art = <MiraKeyArt key={slot.animation || slot.art} src={slot.art} animation={slot.animation}
    icon={slot.kind === '웹' ? ArrowUpRight : codex ? SquareTerminal : github ? GitBranch : Square}/>;
  const face = <>
    <span className={styles.miraKeyArtSlot} aria-hidden="true">{art}</span>
    <span className={styles.localKeyCaption}>
      {detail && <span className={styles.localKeyDetail}>{detail}</span>}
      <strong className={styles.localKeyTitle}>{title}</strong>
    </span>
  </>;
  const alert = github && (/^실패 [1-9]/.test(title) ? 'failed' : /^리뷰 [1-9]/.test(title) ? 'review' : undefined);
  return <li data-mode={slot.mode} data-kind={slot.kind} data-runnable={runnable || undefined} data-feedback={feedback}
    data-state={slot.state || undefined} data-alert={alert || undefined}
    style={slot.accent ? {'--key-accent': slot.accent} as CSSProperties : undefined} title={tooltip}>
    {runnable ? <button type="button" className={styles.localKeyFace} aria-disabled={waiting}
      aria-busy={feedback === 'pending' || slot.state === 'running' || undefined}
      aria-label={description + (slot.mode === 'confirm' ? ' 실행 확인' : ' 실행')}
      onClick={() => { if (!waiting) onPress(index, layoutId, title); }}>{face}</button>
      : <span className={styles.localKeyFace}><span className={styles.srOnly}>{description}</span>
          <span className={styles.readOnlyFace} aria-hidden="true">{face}</span>
        </span>}
  </li>;
}

function MiraKeyLayout({model, label, renderKey, knobAt}: {
  model: MiraModel;
  label: string;
  renderKey: (index: number) => ReactNode;
  knobAt: (index: number) => { title: string; art?: string | null } | undefined;
}) {
  const spec = miraDecks[model];
  const keypad = <ol className={styles.localMiraKeys} aria-label={label}>
    {Array.from({length: spec.keys}, (_, index) => renderKey(index))}
  </ol>;
  if (!spec.knobs) return keypad;
  return <div className={styles.n4Controls}>
    {keypad}
    <ol className={styles.n4Strip} aria-label="터치바·노브">
      {Array.from({length: spec.knobs}, (_, index) => {
        const name = `노브 ${index + 1}`;
        const slot = knobAt(spec.keys + index);
        const description = slot ? `${name} · ${slot.title} · 기기에서 조작` : `${name} · 비어 있음`;
        return <li key={index} data-mode={slot ? 'hardware' : 'empty'} title={description} aria-label={description}>
          <span className={styles.n4Dial} aria-hidden="true">{slot?.art && <img src={slot.art} alt=""/>}</span>
          <span className={styles.n4DialLabel}>{slot?.title || name}</span>
        </li>;
      })}
    </ol>
  </div>;
}

function miraKeySummary(slots: LocalMiraBox['slots'], model: MiraModel) {
  if (!slots.length) return '이 페이지에 설정된 버튼이 없습니다.';
  const spec = miraDecks[model];
  const deviceOnly = slots.filter(key => key.mode === 'hardware').length;
  const keypadCount = slots.filter(key => key.index < spec.keys).length;
  return [slots.length > deviceOnly && `${slots.length - deviceOnly}개 실행 가능`,
    deviceOnly > 0 && `${deviceOnly}개는 Stream Dock에서 실행`, keypadCount < spec.keys && `빈 슬롯 ${spec.keys - keypadCount}개`].filter(Boolean).join(' · ');
}

function miraIdleStatus(deck: LocalMiraBox | null, model: MiraModel, missing?: boolean) {
  const family = model === 'n4' ? 'N4' : 'XL';
  if (!deck) return missing ? `그뚠뎃을 업데이트한 뒤 MiraBox ${family} 위젯을 다시 열어 주세요.` : `이 PC의 MiraBox ${family}를 확인하는 중입니다.`;
  if (deck.unavailableReason === 'unsupported-device') return `Stream Dock에서 ${model === 'n4' ? 'N4를' : 'XL을'} 선택해야 키를 사용할 수 있습니다.`;
  if (deck.settings?.syncDevice && !deck.syncRevision) return `Stream Dock에서 ${family} 기기를 선택해 주세요. 위젯에서 둘러보려면 기기 동기화를 꺼 주세요.`;
  if (deck.online === false) return 'Stream Dock에서 기기 연결을 확인해 주세요.';
  if (!deck.hasPage) return `표시할 ${family} 페이지가 없습니다. Stream Dock에서 확인해 주세요.`;
  const pinned = deck.navigation?.following === false;
  if (pinned && deck.settings?.syncDevice) return '기기 활성 페이지로 돌아가거나 기기 동기화를 끄면 키를 실행할 수 있습니다.';
  if (deck.online !== true) return `Stream Dock ${family} 연결을 확인해 주세요.`;
  const summary = deck.status?.gitHubFooter || miraKeySummary(deck.slots, model);
  return pinned ? `고정한 페이지 · ${summary}` : summary;
}

function useMiraResult(message: string | undefined, press: MiraPress | undefined, pageId?: string) {
  const [feedback, setFeedback] = useState({message, press, pageId, expired: false});
  if (feedback.message !== message || feedback.press !== press) setFeedback({message, press, pageId, expired: false});
  else if (feedback.pageId !== pageId) setFeedback({...feedback, pageId, expired: true});
  useEffect(() => {
    if (!message) return;
    const timer = setTimeout(() => setFeedback(current =>
      current.message === message && current.press === press ? {...current, expired: true} : current), press ? 5000 : 7000);
    return () => clearTimeout(timer);
  }, [message, press]);
  return feedback.expired ? '' : message;
}

export function StandaloneMiraBoxPanel({deck, model = deck?.model ?? 'xl', missingLocalDeck, waiting, syncWaiting, result, pendingPress, resultPress, settings, localSettingsRequest, onSettings, onWindowSettings, onClose, onRefresh, onPress,
  onBrowse, onFollow, onControls, onSyncChange, onMonitorChange}: StandaloneMiraProps) {
  const panelId = useId();
  const now = usePanelClock();
  const slots = new Map(deck?.slots.map(key => [key.index, key]));
  const stale = !!deck && now - deck.updatedAt > 15_000;
  const layoutId = deck?.layoutId;
  const localSettings = deck?.settings;
  const settingsDetails = useRef<HTMLDetailsElement>(null);
  const settingsSummary = useRef<HTMLElement>(null);
  useEffect(() => {
    if (!localSettingsRequest || !settingsDetails.current) return;
    settingsDetails.current.open = true;
    settingsSummary.current?.focus();
  }, [localSettingsRequest]);
  const syncEnabled = localSettings?.syncDevice === true;
  const syncReady = !!deck?.syncRevision;
  const [reveal, setReveal] = useState(0);
  const navigation = deck?.navigation;
  const following = navigation?.following === true && !!navigation.selected &&
    navigation.selected.profileId === navigation.deviceActive?.profileId && navigation.selected.pageId === navigation.deviceActive.pageId;
  function follow() {
    setReveal(value => value + 1);
    if (!following) onFollow();
  }
  const disconnected = deck?.online === false;
  const connection = !deck ? '키 배치 확인 중'
    : disconnected ? '기기 연결 끊김' : deck.online !== true ? '기기 연결 미확인'
      : stale ? '마지막 확인 배치' : '기기 연결됨';
  const feedback = useMiraResult(result, resultPress, navigation?.selected?.pageId);
  const press = pendingPress ?? (feedback ? resultPress : undefined);
  const unsupportedDevice = deck?.unavailableReason === 'unsupported-device';
  const directControls = disconnected || unsupportedDevice;
  const pendingKey = pendingPress && slots.get(pendingPress.index);
  const message = feedback || (waiting ? (pendingPress ? (pendingKey?.mode === 'confirm' ? '플러그인 키 요청을 처리하는 중…' : '실행을 요청하고 창 위치를 확인하는 중…')
    : syncWaiting ? `${miraDecks[model].label} 전환을 요청하고 기기에서 결과를 확인하는 중…` : 'Windows에 요청하는 중…')
    : miraIdleStatus(deck, model, missingLocalDeck));
  const status = press ? `${press.name} · ${message}` : message;
  const headerStatus = disconnected ? '' : deck?.status?.gitHub || deck?.status?.codex || (!navigation && deck?.profileTitle) || '';
  const headerTone = deck?.status?.gitHub ? 'github' : headerStatus === 'Codex 상태 연결됨' ? 'live'
    : headerStatus === 'Codex 연결 끊김' ? 'offline' : undefined;
  return <section className={`${styles.panel} ${styles.miraSkin}`} aria-label="MiraBox" data-mira-model={model} data-page-navigation={!!navigation || undefined}>
    <div className={styles.miraFrame}>
      <header className={styles.localMiraHeading}>
        <div className={styles.deckDrag}>
          <h2>{miraDecks[model].label}</h2>
          {headerStatus && <span className={styles.miraHeaderStatus} data-source={headerTone}
            title={headerStatus}>{headerStatus}</span>}
          <span className={headerStatus ? styles.srOnly : styles.miraConnection} data-widget-part="connection"
            title={connection} data-live={deck?.online === true && !stale}>{connection}</span>
        </div>
        <div className={styles.localMiraActions}>
          {onWindowSettings && <button type="button" aria-label="위젯 설정" title="위젯 설정" onClick={onWindowSettings}><Settings2 aria-hidden="true"/></button>}
          {navigation && <button type="button" aria-pressed={following} disabled={waiting || !navigation.deviceActive}
            title={following ? '장치의 현재 장면과 페이지를 표시 중' : '장치의 현재 장면과 페이지를 표시'} onClick={follow}>
            <Monitor aria-hidden="true"/><span className={styles.srOnly}>기기 활성 페이지로 돌아가기</span></button>}
          {localSettings && onSyncChange && <button type="button" aria-pressed={syncEnabled} disabled={waiting}
            title={syncEnabled ? '장치 동기화 켜짐 · 장면과 페이지를 이동하면 미라박스도 함께 전환됩니다.' : '장치 동기화 꺼짐 · 위젯에서만 둘러보기'}
            onClick={() => onSyncChange(!syncEnabled)}><ArrowRightLeft aria-hidden="true"/><span className={styles.srOnly}>기기 동기화</span></button>}
          <button type="button" className={styles.miraRefresh} title="Stream Dock 버튼 다시 읽기" onClick={onRefresh}>
            <RefreshCw aria-hidden="true"/><span>새로고침</span></button>
          {!onWindowSettings && onSettings && <button type="button" aria-label="PC 연결 설정" title="PC 연결 설정" aria-expanded={settings} onClick={onSettings}><Settings2 aria-hidden="true"/></button>}
          {onClose && <button type="button" className={styles.miraClose} aria-label="미라박스 닫기" title="미라박스 닫기" onClick={onClose}><X aria-hidden="true"/></button>}
        </div>
      </header>
      {navigation && <MiraBoxNavigation navigation={navigation} panelId={panelId} reveal={reveal} syncEnabled={syncEnabled}
        canSelect={!waiting && (!syncEnabled || syncReady)} onBrowse={onBrowse} onFollow={follow}/>}
      <div id={panelId} className={styles.miraKeyArea} role={deck?.navigation?.profiles.length ? 'tabpanel' : undefined}
        aria-label={deck?.navigation?.profiles.length ? deck.profileTitle || 'MiraBox 키' : undefined}>
        <MiraKeyLayout model={model} label="선택한 페이지 키 배치" knobAt={index => {
          const slot = slots.get(index);
          return slot && { title: slot.title || slot.kind, art: slot.art };
        }} renderKey={index => <MiraKeyCell key={index} index={index} slot={slots.get(index)}
            layoutId={layoutId} online={deck?.online === true} waiting={waiting} pendingPress={pendingPress}
            resultPress={feedback ? resultPress : undefined} gitHubSummary={deck?.status?.gitHub} onPress={onPress}/>}/>
      </div>
      {localSettings && <MiraMonitorSelector config={localSettings} waiting={waiting} onSelect={onMonitorChange}/>}
      <footer className={styles.localMiraFooter}>
        {directControls && onControls && <button type="button" disabled={waiting} onClick={onControls}>
          <PanelsTopLeft size={15} aria-hidden="true"/>{disconnected ? 'Stream Dock 제어판 열기' : 'Stream Dock 열기'}
        </button>}
        <p className={styles.miraResult} role="status" title={status}>{status}</p>
        {(localSettings || !!localSettingsRequest) && <details className={styles.miraLocalSettings} ref={settingsDetails}>
          <summary ref={settingsSummary} title="MiraBox 로컬 설정"><Settings2 aria-hidden="true"/><span className={styles.srOnly}>MiraBox 로컬 설정</span></summary>
          <div className={styles.miraSettingsMenu}>
            {localSettings ? <label><input type="checkbox" checked={syncEnabled} disabled={waiting} onChange={event => onSyncChange?.(event.target.checked)}/>
              기기 동기화</label>
              : <p>이 PC에서 Stream Dock을 확인하고 새로고침해 주세요.</p>}
            {!directControls && onControls && <button type="button" disabled={waiting} onClick={onControls}>Stream Dock 열기</button>}
          </div>
        </details>}
      </footer>
    </div>
  </section>;
}

export function MiraBoxPanel({ model = 'xl', mirabox, onAction, onPress, waiting, result }: MiraBoxProps) {
  const now = usePanelClock();
  const slots = new Map(mirabox?.slots.map(({ index, label }) => [index, slotLabels.get(label) ?? '등록 키']));
  const revision = mirabox?.layoutId;
  const layoutId = typeof revision === 'number' && Number.isSafeInteger(revision) && revision > 0 ? revision : null;
  const runnable = new Set(mirabox?.slots.filter(slot => slot.runnable).map(slot => slot.index));
  const measuredAt = timestamp(mirabox?.updatedAt);
  const old = measuredAt !== null && now - measuredAt > 2 * minute;
  const connection = mirabox?.online == null || !measuredAt || !now ? '기기 연결 미확인'
    : mirabox.online ? (old ? '마지막 측정 시 연결됨' : '기기 연결됨') : '측정 시 기기 오프라인';
  const disconnected = mirabox?.online === false && !!measuredAt && !!now;
  const controls = <button type="button" className={styles.primaryButton} disabled={!onAction || waiting}
    onClick={() => onAction?.('mira-controls')}>
    <PanelsTopLeft size={16} aria-hidden="true" />{disconnected ? 'Stream Dock 제어판 열기' : 'PC에서 MiraBox 컨트롤 열기'}
  </button>;
  return (
    <section className={`${styles.panel} ${styles.localMira}`} aria-label="MiraBox" data-mira-model={model}>
      <div className={styles.headingRow}>
        <PanelHeading icon={Keyboard} title={miraDecks[model].label} />
        <div className={styles.controls}>
          <span className={styles.connection} data-widget-part="connection" data-live={mirabox?.online === true && !!measuredAt && !!now && !old}>{connection}</span>
          {disconnected && controls}
        </div>
      </div>
      <MiraKeyLayout model={model} label="현재 페이지 키 배치" knobAt={index => {
        const title = slots.get(index);
        return title ? {title} : undefined;
      }} renderKey={index => {
        const label = slots.get(index);
        const Icon = label ? slotIcons[label] ?? Keyboard : Keyboard;
        const description = (index + 1) + '번 키, ' + (label ?? '비어 있음');
        const press = onPress && layoutId !== null && runnable.has(index) ? () => onPress(index, layoutId) : null;
        const face = <><Icon className={styles.localKeyIcon} aria-hidden="true" /><strong className={styles.localKeyTitle}>{label}</strong></>;
        return <li key={index} data-mode={label ? 'shared' : 'empty'} title={description}>
          {press ? <button type="button" className={styles.localKeyFace} disabled={waiting} onClick={press} aria-label={description + ' 실행 확인'}>{face}</button>
            : label ? <span className={styles.localKeyFace}><span className={styles.srOnly}>{description}</span><span className={styles.readOnlyFace} aria-hidden="true">{face}</span></span>
              : <span className={styles.emptyKey} aria-hidden="true" />}
        </li>;
      }}/>
      <div className={styles.controls}>
        {!disconnected && controls}
        <Stamp value={mirabox?.updatedAt} now={now} staleAfter={2 * minute} />
      </div>
      {(waiting || result) && <p className={styles.miraResult} role="status" title={result}>{result || 'Windows에 요청하는 중…'}</p>}
    </section>
  );
}
