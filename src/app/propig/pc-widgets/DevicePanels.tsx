'use client';

import { useEffect, useId, useRef, useState, useSyncExternalStore, type KeyboardEvent, type ReactNode } from 'react';
import {
  Activity, AppWindow, ArrowUpRight, Ban, Blocks, Bot, ChartNoAxesCombined, ChevronDown, ChevronLeft, ChevronRight, Cloud, Cpu,
  Download, ExternalLink, Folder, FolderOpen, GitBranch, Globe, Grid2X2, HardDrive, Keyboard, LayoutGrid,
  MessageCircle, Monitor, PanelBottom, PanelsTopLeft, RefreshCw, Settings, Settings2, Sparkles, SquareTerminal,
  type LucideIcon,
} from 'lucide-react';
import type { LocalMiraBox, PcMiraBox, PcSensors, PcSystem, PcUsage } from './pcSnapshot';
import { InternetSpeedTest } from './InternetSpeedTest';
import styles from './DevicePanels.module.css';

type ActionProps = { onAction?: (id: string) => void };
type Provider = PcUsage['providers'][number];

const dateFormat = new Intl.DateTimeFormat('ko-KR', {
  month: 'numeric', day: 'numeric', hour: '2-digit', minute: '2-digit', hourCycle: 'h23',
});
const compactNumber = new Intl.NumberFormat('ko-KR', { notation: 'compact', maximumFractionDigits: 1 });
const numberFormat = new Intl.NumberFormat('ko-KR', { maximumFractionDigits: 1 });
const rateFormat = new Intl.NumberFormat('ko-KR', { maximumFractionDigits: 2 });
const capacityUnits = ['B', 'KiB', 'MiB', 'GiB', 'TiB', 'PiB'];
const minute = 60_000;
const day = 24 * 60 * minute;

function subscribeClock(update: () => void) {
  const timer = window.setInterval(update, 10_000);
  return () => window.clearInterval(timer);
}

const getTime = () => Math.floor(Date.now() / 10_000) * 10_000;
const getServerTime = () => 0;

function timestamp(value: number | null | undefined) {
  if (!value || !Number.isFinite(value) || value < 0) return null;
  const ms = value < 1e11 ? value * 1000 : value;
  return ms <= 8.64e15 ? ms : null;
}

function Stamp({ value, now, staleAfter }: { value?: number; now: number; staleAfter: number }) {
  const at = timestamp(value);
  if (!at) return <span className={styles.stamp}>측정값 없음</span>;
  const stale = now - at > staleAfter;
  return (
    <span className={styles.stamp} data-stale={stale}>
      <span className={styles.dot} aria-hidden="true" />
      {stale ? '이전 측정' : '측정'} <time dateTime={new Date(at).toISOString()}>{dateFormat.format(at)}</time>
    </span>
  );
}

function PanelHeading({ icon: Icon, title }: { icon: LucideIcon; title: string }) {
  return (
    <h2 className={styles.title}>
      <span className={styles.titleIcon}><Icon size={19} strokeWidth={1.8} aria-hidden="true" /></span>
      {title}
    </h2>
  );
}

function percent(value: number | null | undefined) {
  return typeof value === 'number' && Number.isFinite(value) && value >= 0 && value <= 100 ? value : null;
}

function formatCapacity(bytes: number) {
  let unit = 0;
  let size = bytes;
  while (size >= 1024 && unit < capacityUnits.length - 1) {
    size /= 1024;
    unit++;
  }
  return `${numberFormat.format(size)} ${capacityUnits[unit]}`;
}

function formatTransferRate(bytesPerSecond: number) {
  const mbps = bytesPerSecond * 8 / 1_000_000;
  if (mbps > 0 && mbps < 0.01) return '< 0.01 Mbps';
  return `${rateFormat.format(mbps)} Mbps`;
}

function Meter({ label, value, detail }: { label: string; value: number | null | undefined; detail?: string }) {
  const amount = percent(value);
  return (
    <div className={styles.metric}>
      <div className={styles.metricLine}>
        <span>{label}</span>
        <strong>{amount === null ? '—' : `${numberFormat.format(amount)}%`}</strong>
      </div>
      {amount === null
        ? <span className={styles.emptyMeter} role="img" aria-label={`${label} 측정값 없음`} />
        : <progress className={styles.meter} max={100} value={amount} aria-label={label} />}
      {detail && <small>{detail}</small>}
    </div>
  );
}

function SystemSection({ desktop, part, title, preview, children }: {
  desktop: boolean; part: string; title: string; preview?: ReactNode; children: ReactNode;
}) {
  if (!desktop) return children;
  return (
    <details className={styles.systemSection} data-widget-part={part}>
      <summary className={styles.systemSummary}>
        <span>{title}</span>
        {preview && <span className={styles.systemPreview}>{preview}</span>}
        <span className={`${styles.srOnly} ${styles.expandDetails}`}>세부 정보 펼치기</span>
        <span className={`${styles.srOnly} ${styles.collapseDetails}`}>세부 정보 접기</span>
        <ChevronDown size={16} aria-hidden="true" />
      </summary>
      <div className={styles.systemContent}>{children}</div>
    </details>
  );
}

function HardwareDetails({ values, part }: { values: [string, string | null][]; part?: string }) {
  const available = values.filter(([, value]) => value !== null);
  return available.length > 0 ? (
    <dl className={styles.hardwareDetails} data-widget-part={part}>
      {available.map(([label, value]) => <div key={label}><dt>{label}</dt><dd>{value}</dd></div>)}
    </dl>
  ) : <p className={styles.model} data-widget-part={part}>확인 가능한 정보가 없습니다.</p>;
}

function formatPercent(value: number | null | undefined) {
  const amount = percent(value);
  return amount === null ? null : `${numberFormat.format(amount)}%`;
}

export function SystemPanel({ system, sensors, onSensorHelp, desktop = false }: {
  system: PcSystem | null; sensors: PcSensors | null; onSensorHelp?: () => void; desktop?: boolean;
}) {
  const now = useSyncExternalStore(subscribeClock, getTime, getServerTime);
  const drives = system?.drives ?? [];
  const network = system?.network;
  const hardware = desktop ? system?.hardware : undefined;
  const chips = [
    { part: 'cpu', title: 'CPU', name: system?.cpuName, load: system?.cpu, temp: sensors?.cpuTemp },
    { part: 'gpu', title: 'GPU', name: system?.gpuName, load: sensors?.gpu, temp: sensors?.gpuTemp },
  ];
  const cpuTopology = [
    hardware?.cpuCores && `${numberFormat.format(hardware.cpuCores)}코어`,
    hardware?.cpuThreads && `${numberFormat.format(hardware.cpuThreads)}스레드`,
  ].filter(Boolean).join(' · ');
  const cpuHelp = sensors?.cpuTemp == null && (desktop || system?.cpuName) && (
    <p className={styles.sensorHelp} data-widget-part="cpu">
      {system || sensors ? 'CPU 온도를 읽지 못했습니다. 측정할 PC에서 Core Temp를 실행해 주세요. '
        : '아직 CPU 센서 수신 전입니다. PC 연결을 확인해 주세요. '}
      {onSensorHelp
        ? <button className={styles.textButton} type="button" onClick={onSensorHelp}>Core Temp 공식 사이트</button>
        : <a href="https://www.alcpu.com/CoreTemp/" target="_blank" rel="noreferrer">Core Temp 공식 사이트</a>}
    </p>
  );
  const installedMemory = hardware?.memoryInstalledBytes ? formatCapacity(hardware.memoryInstalledBytes) : null;
  const memoryTypes = hardware?.memoryTypes.join(' · ') || null;
  const memorySpecs = [installedMemory, memoryTypes].filter(Boolean).join(' · ');
  const memoryUsage = formatPercent(system?.ram);
  const memory = (
    <SystemSection desktop={desktop} part="memory" title="메모리 (RAM)" preview={
      <span className={styles.memoryPreview}>
        {memorySpecs && <span data-widget-part="memory-details">{memorySpecs}</span>}
        <span className={styles.memoryUsage}>{memoryUsage ?? '사용률 —'}</span>
      </span>
    }>
      {hardware && <HardwareDetails part="memory-details" values={[
        ['RAM 종류', memoryTypes ?? '확인 불가'],
        ['설치 용량', installedMemory],
        ['사용 중', hardware.memoryUsedBytes !== null ? formatCapacity(hardware.memoryUsedBytes) : null],
        ['인식 용량', hardware.memoryUsableBytes ? formatCapacity(hardware.memoryUsableBytes) : null],
        ['동작 속도', hardware.memorySpeeds.map(speed => `${numberFormat.format(speed)} MT/s`).join(' · ') || null],
        ['장착 모듈', hardware.memoryModules ? `${numberFormat.format(hardware.memoryModules)}개` : null],
      ]} />}
      <div className={styles.resourceMeters} data-widget-part={desktop ? undefined : 'memory'}>
        <Meter label="메모리" value={system?.ram} />
        <Meter label="커밋 메모리" value={system?.swap} />
      </div>
    </SystemSection>
  );
  const receive = network && formatTransferRate(network.receiveBytesPerSecond);
  const send = network && formatTransferRate(network.sendBytesPerSecond);
  const networkUsage = <SystemSection desktop={desktop} part="network" title="네트워크 사용량"
    preview={network ? <span className={styles.networkPreview}><span>수신 {receive}</span><span>송신 {send}</span></span> : '측정값 없음'}>
    <section className={styles.block} aria-label="PC 네트워크 사용량" data-widget-part={desktop ? undefined : 'network'}>
      {!desktop && <div className={styles.blockHeading}><h3><Activity size={16} aria-hidden="true" />PC 네트워크 사용량</h3></div>}
      {network ? <>
        <dl className={styles.networkRates}>
          <div><dt>수신</dt><dd>{receive}</dd></div>
          <div><dt>송신</dt><dd>{send}</dd></div>
        </dl>
        <p className={styles.model}>로컬 네트워크 통신 포함</p>
      </> : <p className={styles.model}>측정값 없음</p>}
    </section>
  </SystemSection>;
  return (
    <section className={`${styles.panel} ${styles.system}`} aria-label="시스템 정보">
      <div className={styles.headingRow}><PanelHeading icon={Cpu} title="시스템 정보" /></div>
      {chips.map(({ part, title, name, load, temp }) => (
        <SystemSection key={part} desktop={desktop} part={part} title={title}
          preview={`${formatPercent(load) ?? '사용률 —'} · ${temp == null ? '온도 미제공' : `${numberFormat.format(temp)} °C`}`}>
          <div className={desktop ? styles.block : styles.chip} data-widget-part={desktop ? undefined : part}>
            {!desktop && <div className={styles.chipHeading}>
              <h3>{title}</h3>
              <span>{temp == null ? (sensors ? '온도 미제공' : '온도 —') : <><span className={styles.srOnly}>{title} 온도 </span>{numberFormat.format(temp)} °C</>}</span>
            </div>}
            {(name || (part === 'cpu' && cpuTopology)) && <p className={styles.model}>
              {[name, part === 'cpu' ? cpuTopology : null].filter(Boolean).join(' · ')}
            </p>}
            <Meter label={`${title} 사용률`} value={load} />
          </div>
        </SystemSection>
      ))}
      {memory}
      {desktop && networkUsage}
      {cpuHelp}
      {hardware && <SystemSection desktop part="motherboard" title="메인보드">
        <HardwareDetails values={[
          ['제조사', hardware.boardManufacturer],
          ['모델', hardware.boardModel],
        ]} />
      </SystemSection>}
      {hardware && <SystemSection desktop part="operating-system" title="Windows" preview={hardware.osArchitecture}>
        <HardwareDetails values={[
          ['Windows 빌드', hardware.osBuild?.toString() ?? null],
          ['시스템 아키텍처', hardware.osArchitecture],
        ]} />
      </SystemSection>}
      <SystemSection desktop={desktop} part="disks" title="저장 공간"
        preview={drives.length ? `드라이브 ${drives.length}개` : formatPercent(system?.disk)}>
        {drives.length === 0 ? (
          <div data-widget-part={desktop ? undefined : 'disks'}><Meter label="시스템 드라이브" value={system?.disk} /></div>
        ) : <section className={styles.block} aria-label="저장 공간" data-widget-part={desktop ? undefined : 'disks'}>
          {!desktop && <div className={styles.blockHeading}><h3><HardDrive size={16} aria-hidden="true" />저장 공간</h3></div>}
          {drives.map(drive => {
            const usedBytes = drive.totalBytes - drive.freeBytes;
            return <div className={styles.drive} key={drive.letter}>
              <Meter label={`${drive.letter} 드라이브`} value={100 * (usedBytes / drive.totalBytes)} />
              <dl className={styles.driveCapacity}>
                <div><dt>사용</dt><dd>{formatCapacity(usedBytes)}</dd></div>
                <div><dt>전체</dt><dd>{formatCapacity(drive.totalBytes)}</dd></div>
                <div><dt>남음</dt><dd>{formatCapacity(drive.freeBytes)}</dd></div>
              </dl>
            </div>;
          })}
        </section>}
      </SystemSection>
      {!desktop && networkUsage}
      <SystemSection desktop={desktop} part="speed-test" title="인터넷 속도 측정"><InternetSpeedTest /></SystemSection>
      <SystemSection desktop={desktop} part="sensors" title="센서 출처와 측정 시각">
        <dl className={styles.sources} data-widget-part={desktop ? undefined : 'sensors'}>
          {sensors?.cpuTempSource && <div><dt>CPU 온도 센서</dt><dd>{sensors.cpuTempSource === 'firmware' ? 'Windows CPU 온도 영역' : 'Core Temp · 최고 측정 온도'}</dd></div>}
          <div><dt>Windows 리소스</dt><dd><Stamp value={system?.updatedAt} now={now} staleAfter={2 * minute} /></dd></div>
          <div><dt>하드웨어 센서</dt><dd><Stamp value={sensors?.updatedAt} now={now} staleAfter={30_000} /></dd></div>
        </dl>
      </SystemSection>
    </section>
  );
}

const providers = [
  { id: 'codex', name: 'Codex', note: '계정 한도' },
  { id: 'claude', name: 'Claude', note: 'Claude Code 한도' },
  { id: 'antigravity', name: 'Antigravity', note: 'Gemini 모델 그룹' },
] as const;

const providerStates = new Map([
  ['OK', '조회 완료'], ['WAIT', '조회 중'], ['BUSY', '조회 제한'], ['LOGIN', '로그인 필요'],
  ['INSTALL', 'CLI 설치 필요'], ['IDE', 'IDE에서 직접 기록 가능'], ['SETUP', '상태줄 연결 필요'], ['NONE', '한도 미제공'],
  ['ERROR', '조회 실패'], ['MANUAL', '직접 입력'], ['STALE', '최근 사용량 대기'],
]);

function missingUsageHelp(id: typeof providers[number]['id'], provider: Provider | undefined) {
  const cli = id === 'codex' ? 'Codex CLI' : id === 'claude' ? 'Claude Code' : 'Antigravity CLI';
  switch (provider?.status) {
    case 'OK':
    case 'MANUAL': return provider.short === null && provider.weekly === null ? '현재 표시할 잔여 한도가 없습니다. CLI에서 확인해 주세요.' : null;
    case 'INSTALL': return `측정할 PC에 ${cli}를 설치하고 로그인해 주세요.`;
    case 'LOGIN': return `${cli}에서 다시 로그인해 주세요.`;
    case 'SETUP': return `이 PC 연결 설정에서 ${cli} 상태줄을 연결해 주세요.`;
    case 'IDE': return 'IDE 사용량을 확인하고 사용량 직접 기록에 입력해 주세요.';
    case 'NONE': return `${cli}가 잔여 한도를 보내지 않았습니다. CLI에서 확인해 주세요.`;
    case 'BUSY': return '조회가 제한되었습니다. 잠시 뒤 다시 확인해 주세요.';
    case 'STALE':
    case 'WAIT': return id === 'codex' ? '최신 한도를 기다리는 중입니다. Codex CLI 로그인을 확인해 주세요.'
      : `최근 상태줄 기록이 없습니다. 연결한 ${cli}에서 작업을 한 번 실행해 주세요.`;
    default: return provider ? `${cli} 실행 상태를 확인하고 다시 사용해 주세요.` : '수신한 사용량이 없습니다. 측정할 PC의 연결을 확인해 주세요.';
  }
}

function resetText(reset: number | null | undefined, now: number) {
  const at = timestamp(reset);
  if (!at) return undefined;
  const when = dateFormat.format(at);
  if (!now) return `${when} 리셋`;
  const remaining = Math.ceil((at - now) / minute);
  if (remaining <= 0) return `${when} 리셋 시각 지남`;
  const until = remaining >= 24 * 60 ? `${Math.floor(remaining / (24 * 60))}일 ${Math.floor(remaining / 60) % 24}시간`
    : remaining >= 60 ? `${Math.floor(remaining / 60)}시간 ${remaining % 60}분` : `${remaining}분`;
  return `${when} 리셋 · ${until} 후`;
}

function codexPace(provider: Provider, sampledAt: number, now: number) {
  const reset = timestamp(provider.weeklyReset);
  const sample = timestamp(sampledAt);
  const amount = percent(provider.weekly);
  if (!reset || !sample || amount === null || reset <= sample || reset <= now) return null;
  const window = reset - sample;
  const pace = numberFormat.format(amount * Math.min(1, day / window));
  return window < day ? `리셋까지 사용 가능 ${pace}%p` : `측정 시점 기준 하루 약 ${pace}%p 사용 가능`;
}

function TokenHistory({ daily }: { daily: PcUsage['daily'] }) {
  const days = daily.slice(-7);
  const values = days.flatMap(({ tokens }) => tokens === null ? [] : [tokens]);
  const peak = Math.max(1, ...values);
  const average = values.length ? values.reduce((total, value) => total + value, 0) / values.length : null;
  return (
    <div className={styles.block} data-widget-part="history">
      <div className={styles.blockHeading}>
        <h3>Codex 최근 7일 토큰</h3>
        {average !== null && <span>집계일 평균 {compactNumber.format(average)}</span>}
      </div>
      {days.length === 0 ? <p className={styles.notice}>일별 집계 기록이 없습니다.</p> : (
        <ol className={styles.chart} aria-label="날짜별 Codex 토큰 사용량">
          {days.map(({ date, tokens }) => (
            <li key={date} title={`${date} · ${tokens === null ? '집계 없음' : `${numberFormat.format(tokens)} 토큰`}`}>
              <span className={styles.srOnly}>{date}, {tokens === null ? '집계 없음' : `${numberFormat.format(tokens)} 토큰`}</span>
              <span className={styles.chartValue} aria-hidden="true">{tokens === null ? '—' : compactNumber.format(tokens)}</span>
              <span className={styles.barArea} aria-hidden="true">
                {tokens !== null && tokens > 0 && <span style={{ height: `${Math.max(3, tokens / peak * 100)}%` }} />}
              </span>
              <span className={styles.chartDate} aria-hidden="true">{date.slice(5).replace('-', '/')}</span>
            </li>
          ))}
        </ol>
      )}
    </div>
  );
}

export function UsagePanel({ usage }: { usage: PcUsage | null }) {
  const now = useSyncExternalStore(subscribeClock, getTime, getServerTime);
  return (
    <section className={styles.panel} aria-label="AI 사용량">
      <div className={styles.headingRow}>
        <PanelHeading icon={ChartNoAxesCombined} title="AI 사용량" />
        <Stamp value={usage?.updatedAt} now={now} staleAfter={15 * minute} />
      </div>
      <div className={styles.providerList}>
        {providers.map(({ id, name, note }) => {
          const provider = usage?.providers.find(item => item.id === id);
          const available = provider && (provider.status === 'OK' || provider.status === 'MANUAL');
          const help = missingUsageHelp(id, provider);
          const pace = available && usage && id === 'codex' ? codexPace(provider, provider.measuredAt ?? usage.updatedAt, now) : null;
          return (
            <div className={styles.provider} key={id} data-provider={id}>
              <div className={styles.providerHeader}>
                <h3>{name}<small>{note}</small></h3>
                <span className={styles.providerState}>{provider ? (providerStates.get(provider.status) ?? '상태 미확인') : '수집 전'}</span>
              </div>
              {available && (
                <div className={styles.quotaGrid}>
                  {(id !== 'codex' || provider.short !== null) &&
                    <Meter label="5시간 잔여" value={provider.short} detail={resetText(provider.shortReset, now)} />}
                  <Meter label="주간 잔여" value={provider.weekly} detail={resetText(provider.weeklyReset, now)} />
                </div>
              )}
              {pace && <p className={styles.pace}>{pace}</p>}
              {help && <p className={styles.providerHelp}>{help}</p>}
              {provider?.measuredAt && <Stamp value={provider.measuredAt} now={now} staleAfter={15 * minute}/>}
            </div>
          );
        })}
      </div>
      <TokenHistory daily={usage?.daily ?? []} />
      <details className={styles.credits} data-widget-part="credits">
        <summary>Codex 초기화권 <span>{usage?.resets.length ? `지급 내역 ${usage.resets.length}건` : '내역 없음'}</span></summary>
        {usage?.resets.length ? (
          <ul>{usage.resets.map(({ granted, expires }, index) => (
            <li key={`${granted}-${index}`}><span>지급 {granted}</span><span>{expires ? `만료 ${expires}` : '만료일 표시 없음'}</span></li>
          ))}</ul>
        ) : <p className={styles.notice}>수집된 초기화권 내역이 없습니다.</p>}
      </details>
      <div className={styles.flow} data-widget-part="credits">
        <div className={styles.blockHeading}><h3>Flow 크레딧</h3><span>수동 기록</span></div>
        <strong>{usage?.flow?.balance != null ? `${numberFormat.format(usage.flow.balance)} 크레딧` : '잔액 기록 없음'}</strong>
        {usage?.flow?.recorded && <span>기록 {usage.flow.recorded}</span>}
        {usage?.flow?.reset && <span>리셋 {usage.flow.reset}</span>}
      </div>
    </section>
  );
}

const slotLabels = new Map([
  ['App', '앱'], ['앱', '앱'], ['Website', '웹'], ['웹', '웹'],
  ['Codex', 'Codex'], ['GitHub', 'GitHub'], ['Unavailable', '비활성'], ['비활성', '비활성'],
  ...['폴더', '프로필', '페이지', '동작', '단축키', 'Claude', 'Antigravity', 'Gemini'].map(label => [label, label] as const),
]);
const slotIcons: Record<string, LucideIcon> = {
  '앱': AppWindow, '웹': Globe, Codex: SquareTerminal, GitHub: GitBranch, '비활성': Ban, '등록 키': Keyboard,
};

type MiraBoxProps = ActionProps & {
  mirabox: PcMiraBox | null;
  onPress?: (index: number, layoutId: number) => void;
  waiting?: boolean;
  result?: string;
};

const localSlotIcons: Record<string, LucideIcon> = {
  ...slotIcons, 폴더: Folder, 단축키: Keyboard, 프로필: LayoutGrid, 페이지: PanelsTopLeft,
  Claude: Bot, Antigravity: Sparkles, Gemini: Sparkles, 동작: Blocks,
};

function MiraKeyArt({src, icon: Icon}: {src: string | null; icon: LucideIcon}) {
  const [failed, setFailed] = useState(false);
  // The bridge supplies a bounded PNG already sized for a key face.
  return src && !failed
    ? <img src={src} alt="" draggable={false} onError={() => setFailed(true)} />
    : <Icon className={styles.localKeyIcon} aria-hidden="true" />;
}

export type MiraPress = { index: number; layoutId: number; name: string };

type StandaloneMiraProps = {
  deck: LocalMiraBox | null;
  summary: PcMiraBox | null;
  waiting: boolean;
  syncWaiting?: boolean;
  result?: string;
  pendingPress?: MiraPress;
  resultPress?: MiraPress;
  settings: boolean;
  localSettingsRequest?: number;
  restoreFocusIndex?: number;
  onKeyFocus?: (index: number | null) => void;
  onSettings?: () => void;
  onRefresh: () => void;
  onPress: (index: number, layoutId: number, name: string) => void;
  onBrowse: (profileId: string, pageId: string) => void;
  onFollow: () => void;
  onControls: () => void;
  onSyncChange?: (enabled: boolean) => void;
  onMonitorChange?: (id: string) => void;
};

const miraTabsPerPage = 5;

function MiraBoxNavigation({navigation, panelId, waiting, syncEnabled, canSelect, onBrowse, onFollow}: {
  navigation: NonNullable<LocalMiraBox['navigation']>;
  panelId: string;
  syncEnabled: boolean;
  canSelect: boolean;
} & Pick<StandaloneMiraProps, 'waiting' | 'onBrowse' | 'onFollow'>) {
  const { profiles, selected, deviceActive, following } = navigation;
  const [focusedTab, setFocusedTab] = useState<string | null>(null);
  const [tabPage, setTabPage] = useState<{ page: number; anchor: string | undefined; following: boolean; selectedPage: number } | null>(null);
  const pendingFocus = useRef<string | null>(null);
  const selectedIndex = profiles.findIndex(profile => profile.id === selected?.profileId);
  const selectedProfile = profiles[selectedIndex];
  const selectedTabPage = Math.floor(Math.max(0, selectedIndex) / miraTabsPerPage);
  const tabPages = Math.ceil(profiles.length / miraTabsPerPage);
  const sameSelection = tabPage !== null && tabPage.anchor === selected?.profileId &&
    tabPage.following === following && tabPage.selectedPage === selectedTabPage;
  if (tabPage && !sameSelection) setTabPage(null);
  const shownTabPage = sameSelection ? Math.min(tabPage.page, Math.max(0, tabPages - 1)) : selectedTabPage;
  const firstTab = shownTabPage * miraTabsPerPage;
  const shownTabs = profiles.slice(firstTab, firstTab + miraTabsPerPage);
  const showTabs = (page: number) => setTabPage({ page, anchor: selected?.profileId, following, selectedPage: selectedTabPage });
  useEffect(() => {
    if (!pendingFocus.current) return;
    document.getElementById(pendingFocus.current)?.focus();
    pendingFocus.current = null;
  }, [shownTabPage]);
  const activeIndex = profiles.findIndex(profile => profile.id === deviceActive?.profileId);
  const activeProfile = profiles[activeIndex];
  const activePage = activeProfile?.pages.find(page => page.id === deviceActive?.pageId);
  const activeLabel = activeProfile && activePage
    ? `기기 활성 · ${activeProfile.title || `프로필 ${activeIndex + 1}`} · ${activePage.number}페이지`
    : '기기 활성 · 페이지 확인 불가';
  const compactActive = activeProfile && activePage ? `기기 ${activePage.number} · ${activeProfile.title || '프로필'}` : '기기 —';
  const selectedPageIndex = selectedProfile?.pages.findIndex(page => page.id === selected?.pageId) ?? -1;
  const selectedPage = selectedProfile?.pages[selectedPageIndex];
  const displayedLabel = selectedProfile && selectedPage
    ? `위젯 표시 · ${selectedProfile.title || `프로필 ${selectedIndex + 1}`} · ${selectedPage.number} / ${selectedProfile.pages.length} 페이지`
    : '위젯 표시 · 페이지 확인 불가';
  const compactDisplayed = selectedProfile && selectedPage
    ? `표시 ${selectedPage.number}/${selectedProfile.pages.length} · ${selectedProfile.title || '프로필'}` : '표시 —';
  const previous = selectedProfile?.pages[selectedPageIndex - 1];
  const next = selectedPageIndex >= 0 ? selectedProfile?.pages[selectedPageIndex + 1] : undefined;
  const followLabel = following ? '기기 따라가는 중' : '기기 활성 페이지로 돌아가기';
  const tabbableId = shownTabs.find(profile => profile.id === focusedTab)?.id
    ?? shownTabs.find(profile => profile.id === selected?.profileId)?.id ?? shownTabs[0]?.id;
  const moveTab = (event: KeyboardEvent<HTMLButtonElement>, index: number) => {
    const target = event.key === 'Home' ? 0 : event.key === 'End' ? profiles.length - 1
      : event.key === 'ArrowLeft' ? (index + profiles.length - 1) % profiles.length
        : event.key === 'ArrowRight' ? (index + 1) % profiles.length : null;
    if (target === null) return;
    event.preventDefault();
    const id = `${panelId}-${profiles[target].id}`;
    const page = Math.floor(target / miraTabsPerPage);
    if (page === shownTabPage) document.getElementById(id)?.focus();
    else {
      pendingFocus.current = id;
      showTabs(page);
    }
  };
  return <div className={styles.miraNavigation}>
    {profiles.length > 0 && <div className={styles.miraProfileBar} data-paged={tabPages > 1 || undefined}>
      {tabPages > 1 && <button type="button" aria-label="이전 프로필 목록" aria-disabled={shownTabPage === 0}
        onClick={() => { if (shownTabPage > 0) showTabs(shownTabPage - 1); }}><ChevronLeft size={16} aria-hidden="true"/></button>}
      <div className={styles.miraProfiles} role="tablist" aria-label="MiraBox 프로필"
      onBlur={event => { if (!event.currentTarget.contains(event.relatedTarget)) setFocusedTab(null); }}>
      {shownTabs.map((profile, offset) => {
        const index = firstTab + offset;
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
            if (!alreadySelected) onBrowse(profile.id, profile.preferredPageId);
            else if (selectedPage && (following ? !syncEnabled : syncEnabled)) onBrowse(profile.id, selectedPage.id);
          }}>
          <span>{title}</span>
        </button>;
      })}
      </div>
      {tabPages > 1 && <><button type="button" aria-label="다음 프로필 목록" aria-disabled={shownTabPage + 1 === tabPages}
        onClick={() => { if (shownTabPage + 1 < tabPages) showTabs(shownTabPage + 1); }}><ChevronRight size={16} aria-hidden="true"/></button>
        <span className={styles.srOnly} role="status">프로필 목록 {shownTabPage + 1} / {tabPages}</span></>}
    </div>}
    <div className={styles.miraPages}>
      {selectedProfile && selectedPage ? <div className={styles.miraPager} role="group" aria-label="MiraBox 페이지">
        <button type="button" aria-label="이전 페이지" aria-disabled={!canSelect || !previous}
          onClick={() => { if (canSelect && previous) onBrowse(selectedProfile.id, previous.id); }}>
          <ChevronLeft size={16} aria-hidden="true"/>
        </button>
        <span aria-live="polite" aria-atomic="true" title={displayedLabel} aria-label={displayedLabel}>
          <span className={styles.miraWideLabel}>{displayedLabel}</span>
          <span className={styles.miraCompactLabel} aria-hidden="true">{compactDisplayed}</span>
        </span>
        <button type="button" aria-label="다음 페이지" aria-disabled={!canSelect || !next}
          onClick={() => { if (canSelect && next) onBrowse(selectedProfile.id, next.id); }}>
          <ChevronRight size={16} aria-hidden="true"/>
        </button>
      </div> : <span className={styles.miraPageLabel} aria-live="polite" aria-atomic="true" title={displayedLabel}>{displayedLabel}</span>}
      <span className={styles.miraPageLabel} aria-live="polite" aria-atomic="true" title={activeLabel} aria-label={activeLabel}>
        <span className={styles.miraWideLabel}>{activeLabel}</span>
        <span className={styles.miraCompactLabel} aria-hidden="true">{compactActive}</span>
      </span>
      <button type="button" aria-disabled={waiting || following} aria-label={followLabel} title={followLabel}
        onClick={() => { if (!waiting && !following) onFollow(); }}>
        <Monitor size={15} aria-hidden="true"/><span className={styles.miraControlLabel}>{followLabel}</span>
      </button>
    </div>
  </div>;
}

function MiraMonitorSelector({config, waiting, onSelect}: {
  config: NonNullable<LocalMiraBox['settings']>;
  waiting: boolean;
  onSelect?: (id: string) => void;
}) {
  const {monitors, monitorId, effectiveMonitorId} = config;
  const selectedIndex = monitors.findIndex(monitor => monitor.id === effectiveMonitorId);
  const selected = monitors[selectedIndex];
  const targetPage = Math.floor(Math.max(0, selectedIndex) / miraTabsPerPage);
  const pages = Math.ceil(monitors.length / miraTabsPerPage);
  const [navigation, setNavigation] = useState<{target: string | null; page: number}>();
  const page = navigation?.target === effectiveMonitorId ? Math.min(navigation.page, Math.max(0, pages - 1)) : targetPage;
  const first = page * miraTabsPerPage;
  const buttons = useRef(new Map<string, HTMLButtonElement>());
  const nextFocus = useRef<string>(null);
  useEffect(() => {
    if (!nextFocus.current) return;
    buttons.current.get(nextFocus.current)?.focus();
    nextFocus.current = null;
  }, [page]);
  function changePage(next: number) {
    setNavigation({target: effectiveMonitorId, page: next});
  }
  function navigate(event: KeyboardEvent, index: number) {
    const targets: Record<string, number> = {
      ArrowLeft: index - 1, ArrowRight: index + 1, ArrowUp: index - 1, ArrowDown: index + 1,
      Home: 0, End: monitors.length - 1, PageUp: index - miraTabsPerPage, PageDown: index + miraTabsPerPage,
    };
    if (!Object.hasOwn(targets, event.key)) return;
    event.preventDefault();
    const target = Math.max(0, Math.min(monitors.length - 1, targets[event.key]));
    const id = monitors[target].id;
    const next = Math.floor(target / miraTabsPerPage);
    if (next === page) buttons.current.get(id)?.focus();
    else {
      nextFocus.current = id;
      changePage(next);
    }
  }
  const disconnected = monitorId && !monitors.some(monitor => monitor.id === monitorId);
  const reason = disconnected ? '선택한 화면 연결 끊김 · 대체 화면' : !monitorId ? '자동' : '선택됨';
  return <div className={styles.miraMonitors} role="group" aria-label="실행 모니터">
    <div className={styles.miraMonitorHeading}>
      <span aria-live="polite" title={selected ? `${selected.label} (${reason})` : undefined}>실행 화면 · {selected ? `${selected.label} (${reason})` : '연결된 화면 확인 불가'}</span>
      <button type="button" aria-pressed={!monitorId} aria-disabled={waiting || !onSelect}
        onClick={() => { if (!waiting && monitorId) onSelect?.(''); }}>자동</button>
    </div>
    {monitors.length > 0 && <div className={styles.miraMonitorButtons}>
      {pages > 1 && <button type="button" aria-label="이전 모니터 목록" aria-disabled={page === 0}
        onClick={() => { if (page > 0) changePage(page - 1); }}><ChevronLeft size={15} aria-hidden="true"/></button>}
      {monitors.slice(first, first + miraTabsPerPage).map((monitor, offset) =>
        <button type="button" key={monitor.id} aria-pressed={monitor.id === monitorId}
          aria-disabled={waiting || !onSelect} data-effective={monitor.id === effectiveMonitorId || undefined}
          ref={button => { if (button) buttons.current.set(monitor.id, button); else buttons.current.delete(monitor.id); }}
          onKeyDown={event => navigate(event, first + offset)}
          title={monitor.label} aria-label={monitor.label}
          onClick={() => { if (!waiting && monitor.id !== monitorId) onSelect?.(monitor.id); }}><span>{monitor.label}</span></button>)}
      {pages > 1 && <button type="button" aria-label="다음 모니터 목록" aria-disabled={page + 1 === pages}
        onClick={() => { if (page + 1 < pages) changePage(page + 1); }}><ChevronRight size={15} aria-hidden="true"/></button>}
    </div>}
  </div>;
}

const miraKeyHints = {
  'physical-only': ['기기 전용', 'Stream Dock 기기에서 사용할 수 있는 키가 있습니다.'],
  'local-target-unavailable': ['대상 없음', '이 PC에서 찾거나 확인할 수 없는 로컬 대상이 있습니다.'],
  'plugin-unavailable': ['플러그인 없음', '이 PC에서 필요한 플러그인을 찾을 수 없는 키가 있습니다. Stream Dock 기기에서 사용할 수 있습니다.'],
  'plugin-unsupported': ['플러그인 확인 필요', '플러그인 버전이나 실행 연결을 확인하지 못했습니다. Stream Dock 기기에서 사용할 수 있습니다.'],
  'plugin-unresponsive': ['플러그인 응답 없음', '플러그인 응답을 확인하지 못했습니다. 열린 앱에서 결과를 확인하거나 Stream Dock 기기에서 사용할 수 있습니다.'],
} as const;

const miraKeyStates = {
  running: ['실행 중', '…'], completed: ['완료', '✓'],
  failed: ['실행 확인 실패', '×'], 'confirmation-needed': ['확인 필요', '?'],
} as const;

function nextMiraKey(index: number, key: string, available: ReadonlyMap<number, unknown>) {
  const column = index % 8;
  const row = Math.floor(index / 8);
  if (key === 'Home') return Math.min(...available.keys());
  if (key === 'End') return Math.max(...available.keys());
  const step = { ArrowLeft: -1, ArrowRight: 1, ArrowUp: -8, ArrowDown: 8 }[key];
  if (!step) return null;
  for (let target = index + step; target >= 0 && target < 32; target += step) {
    if (Math.abs(step) === 1 ? Math.floor(target / 8) !== row : target % 8 !== column) break;
    if (available.has(target)) return target;
  }
  return index;
}

export function StandaloneMiraBoxPanel({deck, summary, waiting, syncWaiting, result, pendingPress, resultPress, settings, localSettingsRequest, onSettings, onRefresh, onPress,
  onBrowse, onFollow, onControls, onSyncChange, onMonitorChange, restoreFocusIndex, onKeyFocus}: StandaloneMiraProps) {
  const panelId = useId();
  const slots = new Map(deck?.slots.map(key => [key.index, key]));
  const [focusedIndex, setFocusedIndex] = useState<number>(0);
  const [gridFocused, setGridFocused] = useState(false);
  const buttons = useRef(new Map<number, HTMLButtonElement>());
  const grid = useRef<HTMLOListElement>(null);
  const tabbable = slots.has(focusedIndex) ? focusedIndex : Math.min(...slots.keys());
  const layoutId = deck?.layoutId;
  const localSettings = deck?.settings;
  const settingsDetails = useRef<HTMLDetailsElement>(null);
  const settingsSummary = useRef<HTMLElement>(null);
  useEffect(() => {
    if (restoreFocusIndex !== undefined) buttons.current.get(restoreFocusIndex)?.focus();
  }, [restoreFocusIndex]);
  useEffect(() => {
    if (!gridFocused || !grid.current || grid.current.contains(document.activeElement)) return;
    if (document.activeElement === document.body) (buttons.current.get(tabbable) ?? grid.current).focus();
  }, [gridFocused, tabbable]);
  useEffect(() => {
    if (!localSettingsRequest || !settingsDetails.current) return;
    settingsDetails.current.open = true;
    settingsSummary.current?.focus();
  }, [localSettingsRequest]);
  const syncEnabled = localSettings?.syncDevice === true;
  const syncReady = !!deck?.syncRevision;
  const unsupportedDevice = deck?.unavailableReason === 'unsupported-device';
  const configUnavailable = deck?.unavailableReason === 'config-unavailable';
  const connection = unsupportedDevice ? 'XL 미선택' : configUnavailable ? '설정 확인 필요'
    : deck?.online === true ? '기기 연결됨' : deck?.online === false ? '기기 오프라인' : '기기 연결 미확인';
  const press = pendingPress ?? resultPress;
  const keyHints = new Set(deck?.slots.flatMap(key => key.unavailableReason ? [miraKeyHints[key.unavailableReason][1]] : []));
  const pendingKey = pendingPress && slots.get(pendingPress.index);
  const message = result || (waiting ? (pendingPress ? (pendingKey?.mode === 'confirm' ? '플러그인 키 요청을 처리하는 중…' : '실행을 요청하고 창 위치를 확인하는 중…')
    : syncWaiting ? 'Stream Dock XL 기기에서 결과를 확인하는 중…' : 'Windows에 요청하는 중…')
    : !deck ? '이 PC의 MiraBox를 확인하는 중입니다.'
      : unsupportedDevice ? 'Stream Dock에서 XL을 선택해야 키를 사용할 수 있습니다.'
        : configUnavailable ? 'Stream Dock 설정을 읽지 못했습니다. 제어판에서 XL과 페이지를 확인해 주세요.'
          : deck.online === false ? '선택한 MiraBox의 USB 연결을 확인해 주세요.'
            : !deck.hasPage ? '표시할 XL 페이지가 없습니다. Stream Dock에서 확인해 주세요.'
              : syncEnabled && !syncReady ? 'Stream Dock에서 연결된 XL을 선택해 주세요.'
                : '');
  const status = press ? press.name + ' · ' + message : message;
  const focusedKey = gridFocused ? slots.get(tabbable) : undefined;
  const focusLabel = focusedKey ? (tabbable + 1) + '번 키 · ' + (focusedKey.title || focusedKey.kind) : '';
  const navigation = deck?.navigation;
  const canSelect = !waiting && !configUnavailable && (!syncEnabled || syncReady);
  const handleKey = (event: KeyboardEvent<HTMLButtonElement>, index: number) => {
    const target = nextMiraKey(index, event.key, slots);
    if (target !== null) {
      event.preventDefault();
      buttons.current.get(target)?.focus();
    } else if (canSelect && (event.key === 'PageUp' || event.key === 'PageDown')) {
      const profile = navigation?.profiles.find(item => item.id === navigation.selected?.profileId);
      const page = profile?.pages.findIndex(item => item.id === navigation?.selected?.pageId) ?? -1;
      if (!profile || page < 0) return;
      event.preventDefault();
      const destination = profile.pages[page + (event.key === 'PageUp' ? -1 : 1)];
      if (destination) onBrowse(profile.id, destination.id);
    }
  };
  return <section className={`${styles.panel} ${styles.localMira}`} aria-label="MiraBox">
    <div className={styles.localMiraHeading}>
      <div className={styles.localMiraIdentity}>
        <Keyboard size={16} aria-hidden="true" />
        <strong title="Stream Dock XL">
          <span className={styles.miraWideLabel}>Stream Dock XL</span>
          <span className={styles.miraCompactLabel}>MiraBox XL</span>
        </strong>
        <span className={styles.connection} title={connection} data-live={!configUnavailable && deck?.online === true}>{connection}</span>
      </div>
      <div className={styles.localMiraActions}>
        <button type="button" aria-label="새로고침" title="새로고침" onClick={onRefresh}><RefreshCw size={15} aria-hidden="true"/></button>
        <button type="button" aria-label="Stream Dock 제어판" title="Stream Dock 제어판" disabled={waiting} onClick={onControls}>
          <PanelsTopLeft size={15} aria-hidden="true"/>
          {unsupportedDevice && <span className={styles.miraControlLabel}>Stream Dock 제어판</span>}
        </button>
        <button type="button" aria-label="MiraBox 로컬 설정" title="MiraBox 로컬 설정" onClick={() => {
          const details = settingsDetails.current;
          if (details) {
            details.open = !details.open;
            if (details.open) settingsSummary.current?.focus();
          }
        }}><Settings size={15} aria-hidden="true"/></button>
        {onSettings && <button type="button" aria-label="PC 연결 설정" aria-expanded={settings} onClick={onSettings}><Settings2 size={15} aria-hidden="true"/></button>}
      </div>
    </div>
    {navigation && <MiraBoxNavigation navigation={navigation} panelId={panelId} syncEnabled={syncEnabled}
      canSelect={canSelect} waiting={waiting || configUnavailable} onBrowse={onBrowse} onFollow={onFollow}/>}
    <div id={panelId} className={styles.miraGridPanel} role={navigation?.profiles.length ? 'tabpanel' : undefined}
      aria-label={navigation?.profiles.length ? deck?.profileTitle || 'MiraBox 키' : undefined}>
    <ol className={styles.localMiraKeys} ref={grid} aria-label="선택한 페이지 키 배치" tabIndex={slots.size ? undefined : 0}
      onBlur={event => {
        if (event.currentTarget.contains(event.relatedTarget)) return;
        setGridFocused(false);
        onKeyFocus?.(null);
      }}>
      {Array.from({length: 32}, (_, index) => {
        const key = slots.get(index);
        if (!key) return <li key={index} data-mode="empty" aria-label={(index + 1) + '번 키, 비어 있음'}/>;
        const kind = slotLabels.get(key.kind) ?? '등록 키';
        const title = key.title || kind;
        const mode = key.mode;
        const hint = key.unavailableReason ? miraKeyHints[key.unavailableReason][0]
          : mode === 'hardware' ? miraKeyHints['physical-only'][0] : !layoutId ? '실행 대기' : null;
        const runnable = !!layoutId && deck?.online === true && (mode === 'confirm' || mode === 'local');
        const feedback = press && press.layoutId === layoutId && press.index === index ? pendingPress ? 'pending' : 'result' : undefined;
        const state = feedback === 'pending' ? miraKeyStates.running : key.state ? miraKeyStates[key.state] : null;
        const marker = state?.[1] ?? (mode === 'confirm' ? '?' : hint ? '⊘' : '');
        const description = [(index + 1) + '번 키', title, hint, state?.[0]].filter(Boolean).join(', ') +
          (mode === 'confirm' ? ' 실행 확인' : runnable ? ' 실행' : '');
        return <li key={index} title={description} data-mode={mode} data-runnable={runnable || undefined} data-feedback={feedback}>
          <button type="button" className={styles.localKeyFace} data-mira-index={index} tabIndex={index === tabbable ? 0 : -1}
            aria-disabled={!runnable || waiting || undefined} aria-busy={feedback === 'pending' || undefined}
            aria-label={description} title={description}
            ref={button => { if (button) buttons.current.set(index, button); else buttons.current.delete(index); }}
            onFocus={() => { setGridFocused(true); setFocusedIndex(index); onKeyFocus?.(index); }}
            onKeyDown={event => handleKey(event, index)}
            onClick={() => { if (runnable && !waiting) onPress(index, layoutId, title); }}>
            <MiraKeyArt key={key.art} src={key.art} icon={localSlotIcons[kind] ?? Keyboard} />
            <strong className={styles.localKeyTitle}>{title}</strong>
            {marker && <span className={styles.localKeyMarker} aria-hidden="true">{marker}</span>}
          </button>
        </li>;
      })}
    </ol>
    </div>
    {localSettings && <MiraMonitorSelector config={localSettings} waiting={waiting} onSelect={onMonitorChange}/>}
    <p className={styles.localMiraResult} role="status" title={status || focusLabel}>{status || focusLabel}</p>
    <details className={styles.miraLocalSettings} ref={settingsDetails}>
      <summary ref={settingsSummary} tabIndex={-1}>MiraBox 로컬 설정{localSettings && (' · 기기 동기화 ' + (syncEnabled ? '켬' : '끔'))}</summary>
      {localSettings ? <label><input type="checkbox" checked={syncEnabled} disabled={waiting} onChange={event => onSyncChange?.(event.target.checked)}/>
        기기 동기화</label>
        : <p>로컬 설정을 읽지 못했습니다. Stream Dock을 확인하고 새로고침해 주세요.</p>}
      {summary && <p data-widget-part="counts">프로필 {summary.profiles} · 페이지 {summary.pages} · 등록 키 {summary.keys}</p>}
      <p data-widget-part="legend">? 확인 후 실행 · ⊘ 기기 전용 또는 실행 불가 · … 실행 중 · ✓ 완료 · × 실패</p>
      {keyHints.size > 0 && <p>{[...keyHints].join(' ')}</p>}
    </details>
  </section>;
}

export function MiraBoxPanel({ mirabox, onAction, onPress, waiting, result }: MiraBoxProps) {
  const now = useSyncExternalStore(subscribeClock, getTime, getServerTime);
  const slots = new Map(mirabox?.slots.map(({ index, label }) => [index, slotLabels.get(label) ?? '등록 키']));
  const revision = mirabox?.layoutId;
  const layoutId = typeof revision === 'number' && Number.isSafeInteger(revision) && revision > 0 ? revision : null;
  const runnable = new Set(mirabox?.slots.filter(slot => slot.runnable).map(slot => slot.index));
  const canPress = onPress && layoutId !== null && runnable.size > 0;
  const measuredAt = timestamp(mirabox?.updatedAt);
  const old = measuredAt !== null && now - measuredAt > 2 * minute;
  const connection = mirabox?.online == null || !measuredAt || !now ? '기기 연결 미확인'
    : mirabox.online ? (old ? '마지막 측정 시 연결됨' : '기기 연결됨') : '측정 시 기기 오프라인';
  return (
    <section className={styles.panel} aria-label="MiraBox">
      <div className={styles.headingRow}>
        <PanelHeading icon={Keyboard} title="MiraBox" />
        <span className={styles.connection} data-live={mirabox?.online === true && !!measuredAt && !!now && !old}>{connection}</span>
      </div>
      <dl className={styles.counts} data-widget-part="counts">
        <div><dt>프로필</dt><dd>{mirabox?.profiles ?? '—'}</dd></div>
        <div><dt>페이지</dt><dd>{mirabox?.pages ?? '—'}</dd></div>
        <div><dt>등록 키</dt><dd>{mirabox?.keys ?? '—'}</dd></div>
      </dl>
      {slots.size > 0 ? (
        <div className={styles.block}>
          <div className={styles.blockHeading}><h3>현재 페이지 키 배치</h3><span>{slots.size} / 32</span></div>
          <ol className={styles.slots}>
            {Array.from({ length: 32 }, (_, index) => {
              const label = slots.get(index);
              const Icon = label && slotIcons[label];
              const description = `${index + 1}번 키, ${label ?? '비어 있음'}`;
              const press = onPress && layoutId !== null && runnable.has(index) ? () => onPress(index, layoutId) : null;
              const face = <>
                <span className={styles.slotNumber}>{index + 1}</span><strong className={styles.slotLabel}>{label ?? '—'}</strong>
                {Icon && <Icon size={13} className={styles.slotIcon} aria-hidden="true" />}
              </>;
              return (
                <li key={index} data-filled={!!label} title={description}>
                  {press ? (
                    <button type="button" className={styles.keyFace} disabled={waiting} onClick={press} aria-label={`${description} 실행 확인`}>{face}</button>
                  ) : (
                    <span className={styles.keyFace}><span className={styles.srOnly}>{description}</span><span className={styles.readOnlyFace} aria-hidden="true">{face}</span></span>
                  )}
                </li>
              );
            })}
          </ol>
          <div className={styles.slotLegend} data-widget-part="legend" aria-hidden="true">
            {Array.from(new Set(slots.values()), label => {
              const Icon = slotIcons[label] ?? Keyboard;
              return <span key={label}><Icon size={12} />{label}</span>;
            })}
          </div>
          {canPress && <p className={styles.notice}>키를 선택하면 ProPig Windows 앱에서 실행 여부를 확인합니다.</p>}
        </div>
      ) : <p className={styles.notice}>{mirabox ? '현재 페이지에 표시할 키가 없습니다.' : 'PC에서 키 배치를 수집하면 여기에 표시됩니다.'}</p>}
      <div className={styles.controls}>
        <button type="button" className={styles.primaryButton} disabled={!onAction || waiting} onClick={() => onAction?.('mira-controls')}>
          <PanelsTopLeft size={16} aria-hidden="true" /> PC에서 MiraBox 컨트롤 열기
        </button>
        <Stamp value={mirabox?.updatedAt} now={now} staleAfter={2 * minute} />
      </div>
      {(waiting || result) && <p className={styles.notice} role="status">{result || 'Windows에 요청하는 중…'}</p>}
      <p className={styles.notice}>전용 플러그인과 단축키는 장치에서 누를 수 있습니다. 키 배치는 Stream Dock에서 관리합니다.</p>
    </section>
  );
}

type Shortcut = { id: string; label: string; icon: LucideIcon; url?: string };
const drive: Shortcut = { id: 'drive', label: 'Google Drive', icon: Cloud, url: 'https://drive.google.com/drive/my-drive' };
const webShortcuts: Shortcut[] = [
  { id: 'chatgpt', label: 'ChatGPT', icon: Bot, url: 'https://chatgpt.com/' },
  { id: 'gemini', label: 'Gemini', icon: Sparkles, url: 'https://gemini.google.com/' },
];
const appShortcuts: Shortcut[] = [
  { id: 'chrome', label: 'Chrome', icon: Globe },
  { id: 'codex', label: 'Codex', icon: SquareTerminal },
  { id: 'claude', label: 'Claude', icon: MessageCircle },
  { id: 'antigravity', label: 'Antigravity', icon: Blocks },
  { id: 'kakaotalk', label: '카카오톡', icon: MessageCircle },
];
const pcShortcuts: Shortcut[] = [
  { id: 'explorer', label: '파일 탐색기', icon: Folder },
  { id: 'workspace', label: '작업 폴더', icon: FolderOpen },
  { id: 'downloads', label: '다운로드', icon: Download },
  { id: 'ai-panel', label: 'AI 사용량 패널', icon: ChartNoAxesCombined },
  { id: 'task-manager', label: '작업 관리자', icon: Activity },
  { id: 'windows-settings', label: 'Windows 설정', icon: Settings },
  { id: 'taskbar', label: '작업 표시줄 자동 숨김 전환', icon: PanelBottom },
  { id: 'taskbar-all', label: '작업 표시줄 항상 표시', icon: Monitor },
  { id: 'mira-controls', label: 'MiraBox 컨트롤', icon: Keyboard },
];

function ShortcutGrid({ items, onAction, desktop = false }: { items: Shortcut[]; desktop?: boolean } & ActionProps) {
  return (
    <div className={styles.shortcutGrid}>
      {items.map(({ id, label, icon: Icon, url }) => {
        const content = <><Icon size={17} aria-hidden="true" /><span>{label}</span></>;
        return url && !desktop ? (
          <a key={id} className={styles.shortcut} href={url} target="_blank" rel="noopener noreferrer" aria-label={`${label} 새 창에서 열기`}>
            {content}<ExternalLink className={styles.external} size={12} aria-hidden="true" />
          </a>
        ) : (
          <button key={id} type="button" className={styles.shortcut} disabled={!onAction} onClick={() => onAction?.(id)}>{content}</button>
        );
      })}
    </div>
  );
}

export function DockPanel({ onAction, desktop = false, waiting, result }: ActionProps & { desktop?: boolean; waiting?: boolean; result?: string }) {
  const launch = waiting ? undefined : onAction;
  return (
    <section className={styles.panel} aria-label="바로가기">
      <div className={styles.headingRow}>
        <PanelHeading icon={LayoutGrid} title="바로가기" />
        <button type="button" className={styles.textButton} disabled={!launch} onClick={() => launch?.('dock-controls')}>
          PC 도크 열기 <ArrowUpRight size={14} aria-hidden="true" />
        </button>
      </div>
      {(waiting || result) && <p className={styles.notice} role="status">{result || 'Windows에 요청하는 중…'}</p>}
      <div className={styles.block} data-widget-part="web-shortcuts">
        <div className={styles.blockHeading}><h3>웹 서비스</h3></div>
        <ShortcutGrid items={desktop ? webShortcuts : [...webShortcuts, drive]} onAction={launch} desktop={desktop} />
      </div>
      <div className={styles.block} data-widget-part="app-shortcuts">
        <div className={styles.blockHeading}><h3><AppWindow size={15} aria-hidden="true" /> Windows 앱</h3></div>
        {!desktop && <p className={styles.notice}>PC 바로가기는 설치한 ProPig Windows 앱에서 실행 여부를 확인합니다.</p>}
        <ShortcutGrid items={appShortcuts} onAction={launch} />
      </div>
      <div className={styles.block} data-widget-part="tool-shortcuts">
        <div className={styles.blockHeading}><h3><Grid2X2 size={15} aria-hidden="true" /> 폴더와 도구</h3></div>
        <ShortcutGrid items={desktop ? [drive, ...pcShortcuts] : pcShortcuts} onAction={launch} desktop={desktop} />
      </div>
    </section>
  );
}
