import type { ReactNode } from 'react';
import { Activity, ChevronDown, Cpu, HardDrive } from 'lucide-react';
import type { PcSensors, PcSystem } from './pcSnapshot';
import { InternetSpeedTest } from './InternetSpeedTest';
import { SystemUsageHistory, useGraphSize, type GraphSize } from './SystemUsageHistory';
import { Meter, PanelHeading, Stamp, minute, numberFormat, percent, usePanelClock } from './DevicePanelControls';
import styles from './DevicePanels.module.css';

const rateFormat = new Intl.NumberFormat('ko-KR', { maximumFractionDigits: 2 });
const capacityUnits = ['B', 'KiB', 'MiB', 'GiB', 'TiB', 'PiB'];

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
  const now = usePanelClock();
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
