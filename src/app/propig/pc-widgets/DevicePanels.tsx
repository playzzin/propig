'use client';

import { useCallback, useEffect, useId, useRef, useState, useSyncExternalStore, type CSSProperties, type KeyboardEvent, type PointerEvent, type ReactNode } from 'react';
import {
  Activity, AppWindow, ArrowRightLeft, ArrowUpRight, Ban, Blocks, Bot, ChartNoAxesCombined, ChevronDown, ChevronLeft, ChevronRight, Cloud, Cpu,
  Download, ExternalLink, Folder, FolderOpen, GitBranch, Globe, Grid2X2, HardDrive, Keyboard, LayoutGrid,
  MessageCircle, Monitor, PanelBottom, PanelsTopLeft, RefreshCw, Settings, Settings2, Sparkles, Square, SquareTerminal, X,
  type LucideIcon,
} from 'lucide-react';
import { miraDecks, type LocalMiraBox, type MiraModel, type PcDockItem, type PcMiraBox, type PcSensors, type PcSystem, type PcUsage } from './pcSnapshot';
import { InternetSpeedTest } from './InternetSpeedTest';
import { SystemUsageHistory, useGraphSize, type GraphSize } from './SystemUsageHistory';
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

function SystemSection({ desktop, part, title, preview, trend, load, children }: {
  desktop: boolean; part: string; title: string; preview?: ReactNode; trend?: ReactNode; load?: number | null; children: ReactNode;
}) {
  if (!desktop) return children;
  return (
    <details className={styles.systemSection} data-widget-part={part}>
      <summary className={styles.systemSummary}>
        <span className={styles.systemName}>{title}{trend}</span>
        {preview && <span className={styles.systemPreview}>{preview}</span>}
        <span className={`${styles.srOnly} ${styles.expandDetails}`}>세부 정보 펼치기</span>
        <span className={`${styles.srOnly} ${styles.collapseDetails}`}>세부 정보 접기</span>
        <ChevronDown size={16} aria-hidden="true" />
        {load !== undefined && <span className={styles.summaryRail} data-empty={load === null || undefined} aria-hidden="true">
          {load !== null && <i style={{ width: `${load}%` }} />}
        </span>}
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

export function SystemPanel({ system, sensors, onSensorHelp, desktop = false, browserScope }: {
  system: PcSystem | null; sensors: PcSensors | null; onSensorHelp?: () => void; desktop?: boolean; browserScope?: string;
}) {
  const now = useSyncExternalStore(subscribeClock, getTime, getServerTime);
  const graphs = useGraphSize(desktop ? undefined : browserScope);
  function graph(label: string, load: number | null | undefined, at: number | undefined) {
    return <SystemUsageHistory label={label} value={percent(load)} at={at} now={now}
      gapMs={desktop ? 30_000 : 150_000} size={desktop ? 'standard' : graphs.size} />;
  }
  const drives = system?.drives ?? [];
  const primaryDrive = drives.find(drive => drive.letter === 'C:');
  const diskLoad = primaryDrive ? 100 * (1 - primaryDrive.freeBytes / primaryDrive.totalBytes) : system?.disk ?? null;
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
    <SystemSection desktop={desktop} part="memory" title="메모리 (RAM)" load={system?.ram ?? null}
      trend={graph('메모리', system?.ram, system?.updatedAt)} preview={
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
      <div className={desktop ? styles.block : styles.chip} data-widget-part={desktop ? undefined : 'memory'}>
        <Meter label="메모리" value={system?.ram} />
        {!desktop && graph('메모리', system?.ram, system?.updatedAt)}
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
      <div className={styles.headingRow}><PanelHeading icon={Cpu} title="시스템 정보" />
        {!desktop && <label className={styles.graphSetting}>사용량 그래프
          <select value={graphs.size} onChange={event => graphs.choose(event.target.value as GraphSize)}>
            <option value="standard">기본</option><option value="large">크게</option><option value="hidden">숨김</option>
          </select>
        </label>}
      </div>
      <div className={styles.thermalTiles} data-widget-part="thermal-cards" role="group" aria-label="CPU와 GPU 온도">
        {chips.map(({ part, title, name, temp }) => <div className={styles.thermalTile} key={part} data-widget-part={part}>
          <div className={styles.thermalReading}>
            <span>{title}</span>
            <strong aria-label={`${title} 온도 ${temp == null ? '미제공' : numberFormat.format(temp) + ' °C'}`}>
              {temp == null ? '—' : numberFormat.format(temp)}<small> °C</small>
            </strong>
          </div>
          <span className={styles.thermalModel} title={name || undefined} aria-label={name || undefined}>
            {name?.replace(/^(?:AMD |NVIDIA )/i, '').replace(/^Radeon (?=RX )/i, '').replace(/\s+\d+-Core Processor$/i, '') || '모델 미제공'}
          </span>
        </div>)}
      </div>
      {chips.map(({ part, title, name, load, temp }) => (
        <SystemSection key={part} desktop={desktop} part={part} title={title} load={load ?? null}
          trend={graph(title, load, part === 'gpu' ? sensors?.updatedAt ?? system?.updatedAt : system?.updatedAt)}
          preview={<>{formatPercent(load) ?? '사용률 —'}<span className={styles.srOnly}> · {temp == null ? '온도 미제공' : `${numberFormat.format(temp)} °C`}</span></>}>
          <div className={desktop ? styles.block : styles.chip} data-widget-part={desktop ? undefined : part}>
            {desktop && (name || (part === 'cpu' && cpuTopology)) && <p className={styles.model}>
              {[name, part === 'cpu' ? cpuTopology : null].filter(Boolean).join(' · ')}
            </p>}
            <Meter label={`${title} 사용률`} value={load} />
            {!desktop && graph(title, load, part === 'gpu' ? sensors?.updatedAt ?? system?.updatedAt : system?.updatedAt)}
          </div>
        </SystemSection>
      ))}
      {memory}
      {desktop && networkUsage}
      <div data-widget-part="commit" className={styles.commitMeter}><Meter label="커밋 메모리" value={system?.swap} /></div>
      <SystemSection desktop={desktop} part="disks" title="저장 공간" load={diskLoad}
        preview={primaryDrive ? `C: · ${formatPercent(diskLoad)}` : drives.length ? `드라이브 ${drives.length}개` : formatPercent(diskLoad)}>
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
  ...['폴더', '프로필', '페이지', '동작', '단축키', '노브', 'Claude', 'Antigravity', 'Gemini'].map(label => [label, label] as const),
]);
const slotIcons: Record<string, LucideIcon> = {
  '앱': AppWindow, '웹': Globe, Codex: SquareTerminal, GitHub: GitBranch, '비활성': Ban, '등록 키': Keyboard,
  폴더: Folder, 단축키: Keyboard, 프로필: LayoutGrid, 페이지: PanelsTopLeft,
  Claude: Bot, Antigravity: Sparkles, Gemini: Sparkles, 동작: Blocks,
};

type MiraBoxProps = ActionProps & {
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
type MiraSwipeDirection = 'next' | 'previous';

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
  onSwipe?: (revision: string, direction: MiraSwipeDirection) => void;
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

const miraSnapshotMaxAge = 15_000;
const miraSwipeHint = '밀기 ← 다음, → 이전 · 방향키 ← 이전, → 다음';

type MiraSwipeProps = {
  mode: 'scene' | 'page';
  revision: string;
  expiresAt: number;
  blocked: boolean;
  syncEnabled: boolean;
  onSwipe: NonNullable<StandaloneMiraProps['onSwipe']>;
};

function MiraSwipeStrip({children, mode, revision, expiresAt, blocked, syncEnabled, onSwipe}: MiraSwipeProps & { children: ReactNode }) {
  const gesture = useRef<{id: number; x: number; y: number; context: string; expiresAt: number; vertical: boolean} | null>(null);
  const hintId = useId();
  const context = `${mode}/${revision}/${syncEnabled}`;
  const subscribeToExpiry = useCallback((update: () => void) => {
    const remaining = expiresAt - Date.now();
    if (remaining <= 0) return () => {};
    const timer = window.setTimeout(update, remaining);
    return () => window.clearTimeout(timer);
  }, [expiresAt]);
  const isExpired = () => Date.now() >= expiresAt;
  const disabled = useSyncExternalStore(subscribeToExpiry, isExpired, () => true) || blocked;
  useEffect(() => { gesture.current = null; }, [context, disabled]);

  function start(event: PointerEvent<HTMLDivElement>) {
    if (disabled || isExpired() || !event.isPrimary || event.button !== 0 || gesture.current) return;
    event.currentTarget.setPointerCapture(event.pointerId);
    gesture.current = {id: event.pointerId, x: event.clientX, y: event.clientY, context, expiresAt, vertical: false};
  }
  function move(event: PointerEvent<HTMLDivElement>) {
    const active = gesture.current;
    if (active?.id !== event.pointerId) return;
    const dy = Math.abs(event.clientY - active.y);
    if (dy >= 12 && dy > Math.abs(event.clientX - active.x)) active.vertical = true;
  }
  function cancel(event: PointerEvent<HTMLDivElement>) {
    if (gesture.current?.id === event.pointerId) gesture.current = null;
  }
  function end(event: PointerEvent<HTMLDivElement>) {
    const active = gesture.current;
    if (active?.id !== event.pointerId) return;
    gesture.current = null;
    if (disabled || isExpired() || Date.now() >= active.expiresAt || active.context !== context || active.vertical ||
        !event.currentTarget.hasPointerCapture(event.pointerId)) return;
    const dx = event.clientX - active.x;
    const dy = event.clientY - active.y;
    if (Math.abs(dx) >= 32 && Math.abs(dx) >= 1.5 * Math.abs(dy)) onSwipe(revision, dx < 0 ? 'next' : 'previous');
  }
  function moveByKey(event: KeyboardEvent<HTMLDivElement>) {
    if (event.key !== 'ArrowLeft' && event.key !== 'ArrowRight') return;
    if (disabled || isExpired() || event.altKey || event.ctrlKey || event.metaKey || event.shiftKey) return;
    event.preventDefault();
    if (event.repeat || gesture.current) return;
    onSwipe(revision, event.key === 'ArrowRight' ? 'next' : 'previous');
  }
  const label = mode === 'scene' ? '장면' : '페이지';
  return <div className={styles.n4Swipe} role="group" aria-label={`터치바 ${label} 전환`} aria-describedby={hintId}
    aria-disabled={disabled || undefined} aria-keyshortcuts="ArrowLeft ArrowRight" tabIndex={0} title={miraSwipeHint}
    onPointerDown={start} onPointerMove={move} onPointerUp={end} onPointerCancel={cancel} onLostPointerCapture={cancel}
    onKeyDown={moveByKey} onDragStart={event => event.preventDefault()}>
    <span className={styles.n4SwipeCaption} aria-hidden="true">↔ {label} 전환</span>
    {children}
    <span id={hintId} className={styles.srOnly}>{miraSwipeHint}</span>
  </div>;
}

function MiraKeyLayout({model, label, renderKey, knobAt, swipe}: {
  model: MiraModel;
  label: string;
  renderKey: (index: number) => ReactNode;
  knobAt: (index: number) => { title: string; art?: string | null } | undefined;
  swipe?: MiraSwipeProps;
}) {
  const spec = miraDecks[model];
  const keypad = <ol className={styles.localMiraKeys} aria-label={label}>
    {Array.from({length: spec.keys}, (_, index) => renderKey(index))}
  </ol>;
  if (!spec.knobs) return keypad;
  const knobs = <ol className={styles.n4Strip} aria-label="터치바·노브">
    {Array.from({length: spec.knobs}, (_, index) => {
      const name = `노브 ${index + 1}`;
      const slot = knobAt(spec.keys + index);
      const description = slot ? `${name} · ${slot.title} · 기기에서 조작` : `${name} · 비어 있음`;
      return <li key={index} data-mode={slot ? 'hardware' : 'empty'} title={swipe ? `${description} · ${miraSwipeHint}` : description}
        aria-label={description}>
        <span className={styles.n4Dial} aria-hidden="true">{slot?.art && <img src={slot.art} alt=""/>}</span>
        <span className={styles.n4DialLabel}>{slot?.title || name}</span>
      </li>;
    })}
  </ol>;
  return <div className={styles.n4Controls}>
    {keypad}
    {swipe ? <MiraSwipeStrip {...swipe}>{knobs}</MiraSwipeStrip> : knobs}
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

export function StandaloneMiraBoxPanel({deck, model = deck?.model ?? 'xl', missingLocalDeck, waiting, syncWaiting, result, pendingPress, resultPress, settings, localSettingsRequest, onSettings, onWindowSettings, onClose, onRefresh, onPress, onSwipe,
  onBrowse, onFollow, onControls, onSyncChange, onMonitorChange}: StandaloneMiraProps) {
  const panelId = useId();
  const now = useSyncExternalStore(subscribeClock, getTime, getServerTime);
  const slots = new Map(deck?.slots.map(key => [key.index, key]));
  const stale = !!deck && now - deck.updatedAt > miraSnapshotMaxAge;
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
  const swipe = deck?.swipe;
  const swipeControls = deck?.model === 'n4' && model === 'n4' && onSwipe && swipe?.revision &&
    (swipe.mode === 'scene' || swipe.mode === 'page') ? {mode: swipe.mode, revision: swipe.revision, onSwipe,
      expiresAt: deck.updatedAt + miraSnapshotMaxAge, blocked: waiting || deck.online !== true, syncEnabled} : undefined;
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
        <MiraKeyLayout model={model} label="선택한 페이지 키 배치" swipe={swipeControls} knobAt={index => {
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
  const now = useSyncExternalStore(subscribeClock, getTime, getServerTime);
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

type Shortcut = { id: string; label: string; icon: LucideIcon; url?: string; part?: PcDockItem['part'] };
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

const dockIcons = new Map([...webShortcuts, drive, ...appShortcuts, ...pcShortcuts].map(item => [item.id, item.icon]));
const kindIcons = {web: Globe, app: AppWindow, folder: Folder, tool: Settings};

function ShortcutGrid({ items, onAction, desktop = false }: { items: Shortcut[]; desktop?: boolean } & ActionProps) {
  return (
    <div className={styles.shortcutGrid}>
      {items.map(({ id, label, icon: Icon, url, part }) => {
        const content = <><Icon size={17} aria-hidden="true" /><span>{label}</span></>;
        return url && !desktop ? (
          <a key={id} className={styles.shortcut} href={url} target="_blank" rel="noopener noreferrer" aria-label={`${label} 새 창에서 열기`}>
            {content}<ExternalLink className={styles.external} size={12} aria-hidden="true" />
          </a>
        ) : (
          <button key={id} type="button" className={styles.shortcut} data-widget-part={part} disabled={!onAction} onClick={() => onAction?.(id)}>{content}</button>
        );
      })}
    </div>
  );
}

export function DockPanel({ onAction, desktop = false, waiting, result, items, onEdit }: ActionProps & {
  desktop?: boolean; waiting?: boolean; result?: string; items?: PcDockItem[] | null; onEdit?: () => void;
}) {
  const launch = waiting ? undefined : onAction;
  const ordered = desktop && items ? items.map(item => ({
    ...item, icon: dockIcons.get(item.id) ?? kindIcons[item.kind],
  })) : null;
  const web = desktop ? webShortcuts : [...webShortcuts, drive];
  const tools = desktop ? [drive, ...pcShortcuts] : pcShortcuts;
  return (
    <section className={styles.panel} aria-label="바로가기">
      <div className={styles.headingRow}>
        <PanelHeading icon={LayoutGrid} title="바로가기" />
        {desktop && onEdit
          ? <button type="button" className={styles.textButton} disabled={waiting} onClick={onEdit}>바로가기 편집</button>
          : <button type="button" className={styles.textButton} disabled={!launch} onClick={() => launch?.('dock-controls')}>
              PC 도크 열기 <ArrowUpRight size={14} aria-hidden="true" />
            </button>}
      </div>
      {(waiting || result) && <p className={styles.notice} role="status">{result || 'Windows에 요청하는 중…'}</p>}
      {ordered ? <ShortcutGrid items={ordered} desktop onAction={launch && (id => launch('dock-item/' + id))} /> : <>
      <div className={styles.block} data-widget-part="web-shortcuts">
        <div className={styles.blockHeading}><h3>웹 서비스</h3></div>
        <ShortcutGrid items={web} onAction={launch} desktop={desktop} />
      </div>
      <div className={styles.block} data-widget-part="app-shortcuts">
        <div className={styles.blockHeading}><h3><AppWindow size={15} aria-hidden="true" /> Windows 앱</h3></div>
        {!desktop && <p className={styles.notice}>PC 바로가기는 설치한 ProPig Windows 앱에서 실행 여부를 확인합니다.</p>}
        <ShortcutGrid items={appShortcuts} onAction={launch} />
      </div>
      <div className={styles.block} data-widget-part="tool-shortcuts">
        <div className={styles.blockHeading}><h3><Grid2X2 size={15} aria-hidden="true" /> 폴더와 도구</h3></div>
        <ShortcutGrid items={tools} onAction={launch} desktop={desktop} />
      </div>
      </>}
    </section>
  );
}
