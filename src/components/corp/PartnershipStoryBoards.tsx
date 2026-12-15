'use client';

import { createContext, useContext, useEffect, useRef, useState, type CSSProperties } from 'react';
import { useQuietMotion } from './motion/Motion';
import styles from './PartnershipStoryHero.module.css';
import { sponsorshipReceipt, spendingShares, sponsorshipTotal } from './partnershipStory';

export const BoardPaused = createContext(false);

function useCountTo(target: number, duration = 1100, delay = 0) {
  const paused = useContext(BoardPaused);
  const reduced = useQuietMotion();
  const [value, setValue] = useState(0);
  const valueRef = useRef(0);

  useEffect(() => {
    if (paused || reduced) return;
    const from = valueRef.current;
    let frame = 0;
    let begin = 0;
    const timer = window.setTimeout(() => {
      const tick = (now: number) => {
        if (!begin) begin = now;
        const progress = Math.min(1, (now - begin) / duration);
        const eased = 1 - (1 - progress) ** 3;
        const next = from + (target - from) * eased;
        valueRef.current = next;
        setValue(next);
        if (progress < 1) frame = window.requestAnimationFrame(tick);
      };
      frame = window.requestAnimationFrame(tick);
    }, delay);
    return () => {
      window.clearTimeout(timer);
      window.cancelAnimationFrame(frame);
    };
  }, [target, duration, delay, paused, reduced]);

  return reduced ? target : value;
}

const sliceOffsets = spendingShares.map((_, index) => spendingShares.slice(0, index).reduce((sum, item) => sum + item.share, 0));
const won = (value: number) => `₩${Math.round(value).toLocaleString('ko-KR')}`;
const count = (value: number) => Math.round(value).toLocaleString('ko-KR');
const pick = <T,>(step: number, values: readonly T[]) => values[Math.min(step, values.length - 1)] as T;

function Pop({ step, text, tone = 'good', at }: { step: number; text: string; tone?: 'good' | 'bad'; at?: CSSProperties }) {
  return <span data-step={step} className={styles.pop} data-tone={tone} style={at} aria-hidden="true">{text}</span>;
}

const businessPoints = [[20, 150], [110, 104], [190, 112], [304, 160]] as const;
const businessBubble = ['준비 중!', '+120% 🎉', '손님 1 (고양이)', '폐업…'] as const;

export function BusinessBoard({ step }: { step: number }) {
  const goal = useCountTo(10000000, 1400, 200);
  const actual = useCountTo(pick(step, [0, 1240000, 380000, 0]), step === 3 ? 1400 : 1000, step === 3 ? 500 : 250);
  const days = useCountTo(pick(step, [-30, 1, 23, 87]), 1200, 200);
  const visitors = useCountTo(pick(step, [0, 214, 1, 0]), 1000, 300);
  const [mx, my] = pick(step, businessPoints);
  return (
    <div className={styles.boardBody}>
      <svg className={styles.chart} viewBox="0 0 320 170" role="img" aria-label="기대 매출은 계속 오르지만 실제 매출은 개업 후 반짝 오르다 0으로 떨어지는 그래프">
        <g className={styles.grid}>{[30, 70, 110, 150].map(y => <line key={y} x1="18" x2="308" y1={y} y2={y} />)}</g>
        <path className={styles.lineGoal} d="M20 150 C90 135 150 95 200 70 S280 30 304 22" pathLength={1} />
        <path className={styles.seg} data-seg="1" d="M20 150 C60 146 85 120 110 104" pathLength={1} />
        <path className={styles.seg} data-seg="2" d="M110 104 C140 96 165 110 190 112" pathLength={1} />
        <path className={`${styles.seg} ${styles.segBad}`} data-seg="3" d="M190 112 C220 112 235 150 304 160" pathLength={1} />
        <g className={styles.marker} style={{ transform: `translate(${mx}px, ${my}px)` }}>
          <circle r="8" />
          <circle r="3" className={styles.markerCore} />
          <text key={step} y="-14" textAnchor="middle">{pick(step, businessBubble)}</text>
        </g>
        <text className={styles.chartLabel} x="236" y="40">기대 매출</text>
      </svg>
      <dl className={styles.kpis}>
        <div><dt>목표 월매출</dt><dd>{won(goal)}</dd></div>
        <div data-hot={step === 3 || undefined} data-bump={step}><dt>실제 월매출</dt><dd>{won(actual)}</dd></div>
        <div data-bump={step}><dt>{step === 0 ? '개업까지' : '개업 후'}</dt><dd>{step === 0 ? `D-${count(Math.max(1, -days))}` : `D+${count(Math.max(1, days))}`}</dd></div>
        <div data-bump={step}><dt>오늘 손님</dt><dd>{count(visitors)}명</dd></div>
      </dl>
      {step === 1 && <Pop step={step} text="매출 +120%!" at={{ insetInline: 'auto 18%', insetBlock: '12% auto' }} />}
      {step === 2 && <Pop step={step} text="손님: 고양이 1" tone="bad" at={{ insetInline: 'auto 12%', insetBlock: '30% auto' }} />}
      <span className={styles.stamp} aria-hidden="true">폐업</span>
      <span className={styles.flashBad} aria-hidden="true" />
    </div>
  );
}

export function AdvertisingBoard({ step }: { step: number }) {
  const views = useCountTo(pick(step, [0, 380000, 1204330, 1204330]), 1600, 200);
  const clicks = useCountTo(pick(step, [0, 0, 1, 3]), 700, 300);
  const spend = useCountTo(pick(step, [500000, 1800000, 3000000, 3000000]), 1300, 200);
  const needle = pick(step, [-30, 30, 78, -88]);
  const hype = pick(step, ['기대감 40%', '기대감 75%', '기대감 MAX', '광고 효과 0%']);
  return (
    <div className={styles.boardBody}>
      <div className={styles.adGrid}>
        <div className={styles.gauge} data-step={step} aria-hidden="true">
          <svg viewBox="0 0 160 96">
            <path className={styles.gaugeTrack} d="M14 86 A66 66 0 0 1 146 86" pathLength={1} />
            <path className={styles.gaugeFill} d="M14 86 A66 66 0 0 1 146 86" pathLength={1} style={{ strokeDashoffset: 1 - (needle + 90) / 180 }} />
            <g className={styles.needle} style={{ rotate: `${needle}deg` }}>
              <line x1="80" y1="86" x2="80" y2="30" />
              <circle cx="80" cy="86" r="6" />
            </g>
          </svg>
          <strong key={hype}>{hype}</strong>
        </div>
        <ol className={styles.funnel}>
          <li style={{ '--w': pick(step, ['8%', '45%', '100%', '100%']) } as CSSProperties}><span>노출</span><b>{count(views)}</b></li>
          <li style={{ '--w': pick(step, ['2%', '10%', '24%', '3%']) } as CSSProperties}><span>클릭</span><b>{count(clicks)}</b><em>{step === 3 ? '그중 2번은 본인' : step === 2 ? '오, 한 명!' : '집계 중…'}</em></li>
          <li style={{ '--w': step === 3 ? '0.5%' : pick(step, ['2%', '6%', '14%']) } as CSSProperties}><span>구매</span><b>0</b></li>
        </ol>
      </div>
      <p className={styles.adSpend}>광고비 <b>{won(spend)}</b> → 매출 <b data-hot>{step === 3 ? '₩0' : '₩???'}</b></p>
      {step === 2 && <Pop step={step} text="클릭 +1!" at={{ insetInline: 'auto 10%', insetBlock: '36% auto' }} />}
      {step === 3 && <Pop step={step} text="ROAS 0%" tone="bad" at={{ insetInline: '6% auto', insetBlock: '6% auto' }} />}
      <span className={styles.cricket} aria-hidden="true">귀뚤… 귀뚤…</span>
      <span className={styles.flashBad} aria-hidden="true" />
    </div>
  );
}

const candleSet = [
  [24, 128, 140], [52, 118, 132], [80, 104, 122], [108, 92, 110], [136, 76, 96], [164, 60, 80], [192, 46, 66], [220, 34, 52],
] as const;

export function InvestmentBoard({ step }: { step: number }) {
  const yieldRate = useCountTo(pick(step, [120, 600, 1000, 0]), step === 3 ? 1600 : 1200, step === 3 ? 300 : 200);
  const cash = useCountTo(pick(step, [100, 100, 18, 0]), 1300, 200);
  const shown = pick(step, [3, 6, 8, 8]);
  return (
    <div className={styles.boardBody}>
      <svg className={styles.chart} viewBox="0 0 320 170" role="img" aria-label="예상 수익률 차트는 계속 오르지만 실제 수익률은 0으로 떨어지는 그래프">
        <g className={styles.grid}>{[30, 70, 110, 150].map(y => <line key={y} x1="18" x2="308" y1={y} y2={y} />)}</g>
        <g className={styles.candles}>
          {candleSet.slice(0, shown).map(([x, top, bottom], index) => (
            <rect key={x} x={x - 7} y={top} width="14" height={bottom - top} rx="2" style={{ '--i': index % 3 } as CSSProperties} />
          ))}
        </g>
        {step >= 1 && <path className={styles.lineHope} d="M20 140 L80 116 L136 88 L192 58 L250 30 L304 14" pathLength={1} />}
        <path className={styles.lineFlat} d="M20 150 L304 150" pathLength={1} />
        <text className={styles.chartLabel} x="222" y="50">예상 +1,000%</text>
        <text className={styles.chartLabelHot} x="236" y="140">실제 0%</text>
        {step === 2 && <text key="rocket" className={styles.rocket} x="250" y="40">🚀</text>}
      </svg>
      <div className={styles.investRow}>
        <div className={styles.yield}>
          <span>{step === 3 ? '실제 수익률' : '예상 수익률'}</span>
          <strong data-hot={step === 3 || undefined} data-bump={step}>{yieldRate >= 0.05 ? '+' : ''}{yieldRate.toFixed(1)}%</strong>
          <small>{pick(step, ['근거: 엑셀 100장', '근거: 느낌이 좋음', '근거: 의자가 편함', '원금은… 열심히 썼습니다.'])}</small>
        </div>
        <div className={styles.cash}>
          <span>통장 잔고</span>
          <i style={{ '--cash': `${cash}%` } as CSSProperties} data-low={cash < 25 || undefined} />
          <b>{Math.round(cash)}%</b>
        </div>
      </div>
      {step === 1 && <Pop step={step} text="투자 유치 성공!" at={{ insetInline: 'auto 8%', insetBlock: '20% auto' }} />}
      {step === 2 && <Pop step={step} text="잔고 -82%" tone="bad" at={{ insetInline: 'auto 6%', insetBlock: '58% auto' }} />}
      <span className={styles.moth} aria-hidden="true" />
      <span className={styles.flashBad} aria-hidden="true" />
    </div>
  );
}

export function SponsorshipBoard({ step }: { step: number }) {
  const balance = useCountTo(pick(step, [0, sponsorshipTotal, sponsorshipTotal - sponsorshipReceipt[0]![1], 0]), step === 3 ? 2600 : 1300, 300);
  const hearts = useCountTo(pick(step, [128, 342, 342, 342]), 1400, 100);
  const filled = pick(step, [0, 0, 1, 4]);
  return (
    <div className={styles.boardBody}>
      <div className={styles.sponsorGrid}>
        <div className={styles.donut}>
          <svg viewBox="0 0 120 120" role="img" aria-label={`후원금 사용 비율: ${spendingShares.map(item => `${item.label} ${item.share}%`).join(', ')}`}>
            <circle className={styles.donutTrack} cx="60" cy="60" r="46" pathLength={100} />
            {spendingShares.map((item, index) => (
              <circle
                key={item.label}
                className={styles.donutSlice}
                data-on={index < filled || undefined}
                cx="60"
                cy="60"
                r="46"
                pathLength={100}
                style={{ '--len': item.share, '--start': sliceOffsets[index] ?? 0, '--i': Math.max(0, index - (filled > 1 ? 1 : 0)), '--slice': item.color } as CSSProperties}
              />
            ))}
          </svg>
          <div className={styles.donutCenter}>
            <span>{pick(step, ['후원 대기 중', '후원금 도착!', '남은 후원금', '남은 후원금'])}</span>
            <strong data-hot={step === 3 || undefined} data-bump={step}>{won(balance)}</strong>
            {step === 0 && <small>♥ {count(hearts)}</small>}
          </div>
        </div>
        <ul className={styles.legend}>
          {spendingShares.map((item, index) => (
            <li key={item.label} data-on={index < filled || undefined} style={{ '--slice': item.color, '--share': `${item.share}%`, '--i': Math.max(0, index - (filled > 1 ? 1 : 0)) } as CSSProperties}>
              <span className={styles.legendDot} aria-hidden="true" />
              <b>{item.label}</b>
              <em>{item.share}%</em>
              <small>{item.note}</small>
              <span className={styles.legendBar} aria-hidden="true" />
            </li>
          ))}
        </ul>
      </div>
      <ol className={styles.receipt} data-on={step === 3 || undefined} aria-label="후원금 영수증 예시">
        {sponsorshipReceipt.map(([item, price]) => (
          <li key={item}><span>{item}</span><b>{won(price)}</b></li>
        ))}
        <li className={styles.receiptTotal}><span>합계</span><b>{won(sponsorshipTotal)}</b></li>
      </ol>
      {step === 1 && <Pop step={step} text={`+${won(sponsorshipTotal)} ♥`} at={{ insetInline: 'auto 10%', insetBlock: '10% auto' }} />}
      {step === 2 && <Pop step={step} text="식대 90% 🍙" tone="bad" at={{ insetInline: 'auto 8%', insetBlock: '6% auto' }} />}
      <span className={styles.stamp} data-tone="pink" aria-hidden="true">다 씀</span>
      <span className={styles.flashBad} aria-hidden="true" />
    </div>
  );
}
