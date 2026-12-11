import { ChartNoAxesCombined } from 'lucide-react';
import type { PcDay, PcLimitWindow, PcUsage } from './pcSnapshot';
import { Meter, PanelHeading, Stamp, dateFormat, minute, numberFormat, timestamp, usePanelClock } from './DevicePanelControls';
import styles from './DevicePanels.module.css';

type Provider = PcUsage['providers'][number];

const compactNumber = new Intl.NumberFormat('ko-KR', { notation: 'compact', maximumFractionDigits: 1 });
const day = 24 * 60 * minute;
const usageFreshness = 15 * minute;

const providers = [
  { id: 'codex', name: 'Codex · GPT', note: 'Codex 계정 한도' },
  { id: 'claude', name: 'Claude Code', note: 'Anthropic 계정 한도' },
  { id: 'antigravity', name: 'Gemini · Antigravity', note: 'Antigravity 모델 한도' },
] as const;

const providerStates = new Map([
  ['OK', '조회 완료'], ['WAIT', '조회 중'], ['BUSY', '조회 제한'], ['LOGIN', '로그인 필요'],
  ['INSTALL', 'CLI 설치 필요'], ['IDE', 'IDE에서 직접 기록 가능'], ['SETUP', '상태줄 연결 필요'], ['NONE', '한도 미제공'],
  ['ERROR', '조회 실패'], ['MANUAL', '직접 입력'], ['STALE', '최근 사용량 대기'],
]);

const claudeStates = new Map([['WAIT', '수집 대기'], ['STALE', '갱신 대기']]);
const claudeAuthLabel = {
  connected: 'CLI 로그인 확인됨',
  'signed-out': 'CLI 로그아웃 상태',
  unavailable: 'CLI 로그인 상태 미확인',
  checking: 'CLI 로그인 확인 중',
} as const;

function currentProvider(provider: Provider | undefined, now: number): Provider | undefined {
  if (!provider) return undefined;
  if (provider.authStatus === 'signed-out') return { ...provider, status: 'LOGIN', plan: undefined };
  const measured = timestamp(provider.measuredAt);
  if (!now || measured === null) return provider;
  if (measured > now + minute) return { ...provider, status: 'STALE', measuredAt: null, plan: undefined };
  if ((provider.status === 'OK' || provider.status === 'NONE') && now - measured > usageFreshness) {
    return { ...provider, status: 'STALE' };
  }
  return provider;
}

function reportedWindows(provider: Provider | undefined): PcLimitWindow[] {
  if (!provider || (provider.status !== 'OK' && !(provider.id === 'antigravity' && provider.status === 'MANUAL'))) return [];
  if (provider.limits) return provider.limits;
  const limits: PcLimitWindow[] = [];
  if (provider.short !== null) limits.push({ id: '5h', remaining: provider.short, resetsAt: provider.shortReset, minutes: 300 });
  if (provider.weekly !== null) limits.push({ id: '7d', remaining: provider.weekly, resetsAt: provider.weeklyReset, minutes: 10_080 });
  return limits;
}

function elapsed(limit: PcLimitWindow, now: number) {
  return limit.expired === true || (timestamp(limit.resetsAt) ?? Infinity) <= now;
}

function windowLabel(id: Provider['id'], limit: PcLimitWindow) {
  const { minutes, model } = limit;
  let period = '';
  if (minutes === 10_080) period = id === 'claude' ? '7일' : '주간';
  else if (minutes !== null) {
    if (minutes % 1440 === 0) period = `${minutes / 1440}일`;
    else {
      const hours = Math.floor(minutes / 60);
      const remainder = minutes % 60;
      period = [hours > 0 && `${hours}시간`, remainder > 0 && `${remainder}분`].filter(Boolean).join(' ');
    }
  }
  return [model, period, period ? '잔여' : '잔여 한도'].filter(Boolean).join(' ');
}

function usageSource(provider: Provider) {
  if (provider.status === 'MANUAL') return 'Antigravity 화면에서 직접 기록';
  switch (provider.source) {
    case 'app': return 'Codex 계정에서 조회';
    case 'log': return '측정 PC의 Codex 기록';
    case 'api': return 'Anthropic 계정에서 조회';
    case 'api-expired': return 'Anthropic 계정의 이전 측정';
    case 'statusline': return provider.id === 'claude' ? 'Claude Code 상태줄에서 수집' : 'Antigravity 상태줄에서 수집';
    case 'cli': return 'Antigravity CLI에서 조회';
    case 'ide': return 'Antigravity IDE에서 조회';
    default: return '측정 PC에서 수신';
  }
}

function missingUsageHelp(id: Provider['id'], provider: Provider | undefined, hasWindows: boolean) {
  const cli = id === 'codex' ? 'Codex CLI' : id === 'claude' ? 'Claude Code' : 'Antigravity CLI';
  if (id === 'claude') {
    if (provider?.authStatus === 'signed-out' && provider.status !== 'OK') {
      return '측정할 PC의 Claude Code에 로그인한 뒤 작업을 실행해 주세요.';
    }
    if (provider?.status === 'WAIT') return '이 PC에 연결된 Claude Code 계정의 한도를 확인하는 중입니다.';
    if (provider?.status === 'SETUP') return '이 PC 연결 설정에서 Claude Code 자동 확인을 켜 주세요.';
    if (provider?.status === 'STALE') return '새 한도를 받으려면 연결한 Claude Code에서 작업을 실행해 주세요.';
    if (provider?.status === 'NONE') return '연결된 Claude Code 계정에서 제공한 한도가 없습니다.';
  }
  switch (provider?.status) {
    case 'OK':
    case 'MANUAL': return hasWindows ? null : '현재 표시할 잔여 한도가 없습니다.';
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

function weeklyPace(weekly: PcLimitWindow | undefined, sampledAt: number | null | undefined, now: number) {
  if (!weekly || elapsed(weekly, now)) return null;
  const reset = timestamp(weekly.resetsAt);
  const sample = timestamp(sampledAt);
  if (!reset || !sample || reset <= sample) return null;
  const window = reset - sample;
  const pace = numberFormat.format(weekly.remaining * Math.min(1, day / window));
  return window < day ? `리셋까지 사용 가능 ${pace}%p` : `측정 시점 기준 하루 약 ${pace}%p 사용 가능`;
}

function TokenHistory({ daily, provider }: { daily: PcDay[] | undefined; provider: 'Codex' | 'Claude' }) {
  const days = daily?.slice(-7) ?? [];
  const isClaude = provider === 'Claude';
  const values = days.flatMap(({ tokens }) => tokens === null ? [] : [tokens]);
  const peak = Math.max(1, ...values);
  const average = values.length ? values.reduce((total, value) => total + value, 0) / values.length : null;
  return (
    <div className={styles.block} data-widget-part="history" data-token-history={isClaude ? 'claude' : undefined}>
      <div className={styles.blockHeading}>
        <h3>{provider} 최근 7일 토큰</h3>
        {average !== null && <span>집계일 평균 {compactNumber.format(average)}</span>}
      </div>
      {isClaude && daily !== undefined && <p className={styles.usageSource}>측정 PC의 Claude Code 세션 기록 · PC 현지 날짜 기준</p>}
      {days.length === 0 ? <p className={styles.notice}>{daily === undefined ? 'Claude Code 일별 토큰을 확인하지 못했습니다.' : '일별 집계 기록이 없습니다.'}</p> : (
        <ol className={styles.chart} aria-label={'날짜별 ' + provider + ' 토큰 사용량'}>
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
        <Stamp value={usage?.updatedAt} now={now} staleAfter={usageFreshness} />
      </div>
      <div className={styles.providerList}>
        {providers.map(({ id, name, note }) => {
          const provider = currentProvider(usage?.providers.find(item => item.id === id), now);
          const windows = reportedWindows(provider);
          const help = missingUsageHelp(id, provider, windows.length > 0);
          const allExpired = windows.length > 0 && windows.every(limit => elapsed(limit, now));
          const status = provider
            ? (id === 'claude' ? claudeStates.get(provider.status) : undefined) ?? providerStates.get(provider.status) ?? '상태 미확인'
            : '수집 전';
          const weekly = id === 'antigravity' ? undefined : windows.find(limit => limit.minutes === 10_080 && !limit.model);
          const pace = weeklyPace(weekly, provider?.measuredAt ?? (id === 'codex' ? usage?.updatedAt : undefined), now);
          const plan = provider?.plan;
          const connection = plan === 'API 키' || plan === '외부 공급자';
          const planLabel = connection ? '연결 방식' : provider?.status === 'STALE' && plan ? '마지막 확인 플랜' : '구독 플랜';
          const source = provider && (provider.source || plan || windows.length > 0) ? usageSource(provider) : null;
          return (
            <div className={styles.provider} key={id} data-provider={id}>
              <div className={styles.providerHeader}>
                <h3>{name}<small>{note}</small></h3>
                <span className={styles.providerState}>{allExpired ? '갱신 대기' : status}</span>
              </div>
              <div className={styles.metricLine}><span>{planLabel}</span><strong>{plan ?? '미확인'}</strong></div>
              {windows.length > 0 && (
                <div className={styles.quotaGrid}>
                  {windows.map(limit => {
                    const label = windowLabel(id, limit);
                    return elapsed(limit, now)
                      ? <p className={styles.providerHelp} key={limit.id}>{label} · 초기화 후 측정 대기
                          {timestamp(limit.resetsAt) !== null && <span> · 직전 측정 {numberFormat.format(limit.remaining)}%</span>}
                        </p>
                      : <Meter key={limit.id} label={label} value={limit.remaining} detail={resetText(limit.resetsAt, now)} />;
                  })}
                </div>
              )}
              {id === 'claude' && provider?.authStatus && <p className={styles.usageSource}>{claudeAuthLabel[provider.authStatus]}</p>}
              {source && <p className={styles.usageSource}>{source}{provider?.measuredAt === null && ' · 측정 시각 미제공'}</p>}
              {pace && <p className={styles.pace}>{pace}</p>}
              {help && <p className={styles.providerHelp}>{help}</p>}
              {provider?.measuredAt && <Stamp value={provider.measuredAt} now={now} staleAfter={usageFreshness}/>}
            </div>
          );
        })}
      </div>
      <TokenHistory daily={usage?.daily ?? []} provider="Codex" />
      <TokenHistory daily={usage?.claudeDaily} provider="Claude" />
      <details className={styles.credits} data-widget-part="credits">
        <summary>Codex 초기화권 <span>{usage?.resets.length ? `지급 내역 ${usage.resets.length}건` : '내역 없음'}</span></summary>
        {usage?.resets.length ? (
          <ul>{usage.resets.map(({ granted, expires }, index) => (
            <li key={`${granted}-${index}`}><span>지급 {granted}</span><span>{expires ? `만료 ${expires}` : '만료일 표시 없음'}</span></li>
          ))}</ul>
        ) : <p className={styles.notice}>수집된 초기화권 내역이 없습니다.</p>}
      </details>
    </section>
  );
}
