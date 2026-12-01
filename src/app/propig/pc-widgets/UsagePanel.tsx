import { ChartNoAxesCombined } from 'lucide-react';
import type { PcUsage } from './pcSnapshot';
import { Meter, PanelHeading, Stamp, dateFormat, minute, numberFormat, percent, timestamp, usePanelClock } from './DevicePanelControls';
import styles from './DevicePanels.module.css';

type Provider = PcUsage['providers'][number];

const compactNumber = new Intl.NumberFormat('ko-KR', { notation: 'compact', maximumFractionDigits: 1 });
const day = 24 * 60 * minute;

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
  const now = usePanelClock();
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
