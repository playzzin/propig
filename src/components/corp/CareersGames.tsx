'use client';

import { useEffect, useRef, useState, type CSSProperties } from 'react';
import styles from './CareersGddooniBoard.module.css';
import {
  PLEDGES,
  ROULETTE_ENDS,
  ROULETTE_SLICES,
  SALARY_REELS,
  WELFARE_ITEMS,
  type RouletteEndId,
} from './careersGddooni';

type Style = CSSProperties & Record<`--${string}`, string | number>;

export function usePrefersReducedMotion() {
  const [reduced, setReduced] = useState(false);
  useEffect(() => {
    const query = window.matchMedia('(prefers-reduced-motion: reduce)');
    const update = () => setReduced(query.matches);
    update();
    query.addEventListener('change', update);
    return () => query.removeEventListener('change', update);
  }, []);
  return reduced;
}

const SLOT_LINES = [
  '축하합니다! 열정 풀코스 당첨.',
  '이 정도면 업계 평균… 의 반의반.',
  '통장은 비어도 마음은 꽉 찹니다.',
  '협상 결과: 사장님이 이겼습니다.',
  '내년엔 오를 수도 있습니다 (0에서).',
];

const REEL_LABELS = ['기본급', '상여', '복지'];
const SLOT_STOP_MS = [900, 1350, 1800];

export function SalarySlot({ reduced, onResult }: { reduced: boolean; onResult?: (summary: string) => void }) {
  const [indexes, setIndexes] = useState([0, 0, 0]);
  const [stopped, setStopped] = useState([true, true, true]);
  const [pulls, setPulls] = useState(0);
  const timers = useRef<number[]>([]);

  useEffect(() => () => timers.current.forEach((id) => window.clearTimeout(id)), []);

  const spinning = stopped.some((value) => !value);
  const pull = () => {
    if (spinning) return;
    const next = SALARY_REELS.map((reel) => Math.floor(Math.random() * reel.length));
    setStopped([false, false, false]);
    setPulls((value) => value + 1);
    timers.current = [0, 1, 2].map((reel) =>
      window.setTimeout(() => {
        setIndexes((current) => current.map((value, i) => (i === reel ? (next[reel] ?? 0) : value)));
        setStopped((current) => current.map((value, i) => (i === reel ? true : value)));
        if (reel === 2) {
          const [x = 0, y = 0, z = 0] = next;
          onResult?.(`${SALARY_REELS[0][x]} · ${SALARY_REELS[1][y]} · ${SALARY_REELS[2][z]}`);
        }
      }, reduced ? 60 + reel * 40 : SLOT_STOP_MS[reel]),
    );
  };

  const [a = 0, b = 0, c = 0] = indexes;
  const jackpot = !spinning && pulls > 0 && a === 5;
  const line = pulls === 0 ? '레버를 당겨 내 연봉을 확인하세요.' : jackpot ? '₩3,000,000 당첨! *단, 회사가 잘되면 지급.' : SLOT_LINES[(a + b * 2 + c) % SLOT_LINES.length];

  return (
    <article className={styles.game} data-game="slot">
      <header>
        <p>GAME 01</p>
        <h2>연봉 슬롯머신</h2>
      </header>
      <div className={styles.stage} data-stage="slot" data-jackpot={jackpot || undefined} data-spinning={spinning || undefined}>
        <div className={styles.slotCabinet}>
          <div className={styles.slotMarquee}>
            <span className={styles.slotBulbs} aria-hidden="true">
              {Array.from({ length: 14 }, (_, i) => <i key={i} style={{ '--i': i } as Style} />)}
            </span>
            <strong>{jackpot ? 'JACKPOT!!' : 'SALARY 777'}</strong>
          </div>
          <div className={styles.slotBody}>
            <div className={styles.reels}>
              {SALARY_REELS.map((reel, reelIndex) => (
                <div key={reelIndex} className={styles.reel} data-spin={!stopped[reelIndex] || undefined}>
                  <span className={styles.reelLabel}>{REEL_LABELS[reelIndex]}</span>
                  <div className={styles.reelWindow}>
                    <div className={styles.reelStrip} style={{ '--idx': indexes[reelIndex] ?? 0, '--len': reel.length } as Style}>
                      {[...reel, ...reel, ...reel].map((item, i) => <span key={`${item}-${i}`}>{item}</span>)}
                    </div>
                  </div>
                </div>
              ))}
              <i className={styles.payline} aria-hidden="true" />
            </div>
            <button type="button" className={styles.lever} onClick={pull} disabled={spinning} data-pulled={spinning || undefined} aria-label="연봉 슬롯 레버 당기기">
              <span className={styles.leverKnob} />
            </button>
          </div>
          <div className={styles.slotPanel} aria-hidden="true">
            <span>투입 <b>열정 {pulls}</b></span>
            <span>당첨 <b>{jackpot ? '₩3,000,000*' : '₩0'}</b></span>
          </div>
          <div className={styles.coinTray} aria-hidden="true" />
        </div>
        {jackpot ? (
          <div className={styles.coinRain} aria-hidden="true">
            {Array.from({ length: 16 }, (_, i) => <i key={i} style={{ '--i': i } as Style}>₩</i>)}
          </div>
        ) : null}
      </div>
      <p className={styles.gameResult} aria-live="polite" key={`${pulls}-${spinning}`}>{spinning ? '두구두구두구…' : line}</p>
      <button type="button" className={styles.gameButton} onClick={pull} disabled={spinning}>
        {pulls === 0 ? '레버 당기기' : `한 번 더 (${pulls}회 시도)`}
      </button>
    </article>
  );
}

const RARITY_WEIGHT: Record<string, number> = { N: 50, R: 28, SR: 15, SSR: 7 };
/** 돔 안 캡슐 12개 위치(아래 5 · 가운데 4 · 위 3) */
const CAPSULE_SPOTS = [[6, 4], [34, 2], [62, 5], [90, 3], [118, 4], [20, 28], [48, 30], [76, 27], [104, 29], [34, 54], [62, 52], [90, 55]] as const;
const CAPSULE_COLORS = ['#ff6f9f', '#ffd84d', '#5ec8f2', '#8be37c', '#b892ff', '#ff9d4d', '#ff6f9f', '#5ec8f2', '#ffd84d', '#8be37c', '#b892ff', '#ff9d4d'];
type GachaPhase = 'idle' | 'turning' | 'drop' | 'open';

export function WelfareGacha({ reduced, onResult }: { reduced: boolean; onResult?: (summary: string) => void }) {
  const [phase, setPhase] = useState<GachaPhase>('idle');
  const [current, setCurrent] = useState<number | null>(null);
  const [collected, setCollected] = useState<number[]>([]);
  const [round, setRound] = useState(0);
  const timers = useRef<number[]>([]);

  useEffect(() => () => timers.current.forEach((id) => window.clearTimeout(id)), []);

  const busy = phase === 'turning' || phase === 'drop';
  const play = () => {
    if (busy) return;
    const total = WELFARE_ITEMS.reduce((sum, item) => sum + (RARITY_WEIGHT[item.rarity] ?? 0), 0);
    let roll = Math.random() * total;
    let picked = 0;
    for (let i = 0; i < WELFARE_ITEMS.length; i += 1) {
      roll -= RARITY_WEIGHT[WELFARE_ITEMS[i]?.rarity ?? 'N'] ?? 0;
      if (roll <= 0) { picked = i; break; }
    }
    setCurrent(picked);
    setRound((value) => value + 1);
    setPhase('turning');
    timers.current.forEach((id) => window.clearTimeout(id));
    timers.current = [
      window.setTimeout(() => setPhase('drop'), reduced ? 40 : 900),
      window.setTimeout(() => {
        setPhase('open');
        setCollected((list) => (list.includes(picked) ? list : [...list, picked]));
        const prize = WELFARE_ITEMS[picked];
        if (prize) onResult?.(`${prize.icon} ${prize.name} (${prize.rarity})`);
      }, reduced ? 80 : 1900),
    ];
  };

  const item = current === null ? null : WELFARE_ITEMS[current];
  const isNew = item !== null && phase === 'open' && collected.filter((i) => i === current).length === 1;
  return (
    <article className={styles.game} data-game="gacha">
      <header>
        <p>GAME 02</p>
        <h2>쓸데없는 복지 뽑기</h2>
      </header>
      <div className={styles.stage} data-stage="gacha" data-phase={phase} data-rarity={item?.rarity}>
        <div className={styles.gachaMachine} aria-hidden="true">
          <span className={styles.gachaCap}>복지 뽑기</span>
          <div className={styles.gachaDome}>
            {CAPSULE_COLORS.map((color, i) => <i key={i} style={{ '--i': i, '--cap-c': color, '--x': `${CAPSULE_SPOTS[i]?.[0] ?? 0}px`, '--y': `${CAPSULE_SPOTS[i]?.[1] ?? 0}px` } as Style} />)}
          </div>
          <div className={styles.gachaBase}>
            <span className={styles.gachaPrice}>1회 · 열정 1개</span>
            <span className={styles.gachaKnob} />
            <span className={styles.gachaChute} />
          </div>
        </div>
        <span key={`cap-${round}`} className={styles.capsule} aria-hidden="true"><i /><i /></span>
        {phase === 'open' && item ? (
          <>
            <span className={styles.gachaBurst} aria-hidden="true" />
            <div key={`prize-${round}`} className={styles.prize} role="status">
              <span className={styles.prizeRarity}>{item.rarity}{isNew ? ' · NEW' : ''}</span>
              <span className={styles.prizeIcon}>{item.icon}</span>
              <strong>{item.name}</strong>
              <small>{item.note}</small>
            </div>
          </>
        ) : null}
        <ol className={styles.dex} aria-label={`복지 도감 ${collected.length}/${WELFARE_ITEMS.length}`}>
          {WELFARE_ITEMS.map((entry, i) => (
            <li key={entry.name} data-on={collected.includes(i) || undefined} title={collected.includes(i) ? entry.name : '???'}>
              {collected.includes(i) ? entry.icon : '?'}
            </li>
          ))}
        </ol>
      </div>
      <p className={styles.gameResult} aria-live="polite" key={`gacha-${round}-${phase === 'open'}`}>
        {busy ? '드르륵… 드르륵…' : item && phase === 'open' ? `${item.rarity} 등급! ${item.name} 획득.` : '손잡이를 돌려 쓸데없는 복지를 모아 보세요.'}
      </p>
      <button type="button" className={styles.gameButton} onClick={play} disabled={busy}>
        {collected.length === WELFARE_ITEMS.length ? '도감 완성! 그래도 또 뽑기' : `복지 뽑기 (도감 ${collected.length}/${WELFARE_ITEMS.length})`}
      </button>
    </article>
  );
}

const SLICE_DEG = 360 / ROULETTE_SLICES.length;
const WHEEL_R = 100;
const SPIN_MS = 4600;

function slicePath(index: number) {
  const start = ((index * SLICE_DEG - 90) * Math.PI) / 180;
  const end = (((index + 1) * SLICE_DEG - 90) * Math.PI) / 180;
  const x1 = (WHEEL_R * Math.cos(start)).toFixed(2);
  const y1 = (WHEEL_R * Math.sin(start)).toFixed(2);
  const x2 = (WHEEL_R * Math.cos(end)).toFixed(2);
  const y2 = (WHEEL_R * Math.sin(end)).toFixed(2);
  return `M 0 0 L ${x1} ${y1} A ${WHEEL_R} ${WHEEL_R} 0 0 1 ${x2} ${y2} Z`;
}

export function CareerRoulette({ reduced, onResult }: { reduced: boolean; onResult?: (summary: string) => void }) {
  const [rotation, setRotation] = useState(0);
  const [spin, setSpin] = useState<{ slice: number; key: number } | null>(null);
  const [revealed, setRevealed] = useState(false);
  const [tally, setTally] = useState<Record<RouletteEndId, number>>({ labor: 0, quit: 0, executive: 0 });
  const timer = useRef<number | undefined>(undefined);

  useEffect(() => () => window.clearTimeout(timer.current), []);

  const spinning = Boolean(spin) && !revealed;
  const go = () => {
    if (spinning) return;
    const slice = Math.floor(Math.random() * ROULETTE_SLICES.length);
    const center = slice * SLICE_DEG + SLICE_DEG / 2;
    const jitter = (Math.random() - 0.5) * SLICE_DEG * 0.6;
    const base = rotation - (rotation % 360) + 360 * (reduced ? 1 : 6);
    setRotation(base + ((360 - center - jitter) % 360 + 360) % 360);
    setRevealed(false);
    setSpin((current) => ({ slice, key: (current?.key ?? 0) + 1 }));
    window.clearTimeout(timer.current);
    timer.current = window.setTimeout(() => {
      setRevealed(true);
      const id = ROULETTE_SLICES[slice] ?? 'labor';
      setTally((current) => ({ ...current, [id]: current[id] + 1 }));
      const end = ROULETTE_ENDS.find((item) => item.id === id);
      if (end) onResult?.(end.label);
    }, reduced ? 80 : SPIN_MS + 120);
  };

  const endingId = spin && revealed ? ROULETTE_SLICES[spin.slice] : undefined;
  const ending = endingId ? ROULETTE_ENDS.find((end) => end.id === endingId) : undefined;
  const totalSpins = tally.labor + tally.quit + tally.executive;
  return (
    <article className={styles.game} data-game="roulette">
      <header>
        <p>GAME 03</p>
        <h2>커리어 룰렛</h2>
      </header>
      <div className={styles.stage} data-stage="roulette" data-spinning={spinning || undefined} data-result={endingId}>
        <ul className={styles.odds} aria-label="확률">
          {ROULETTE_ENDS.map((end) => <li key={end.id} style={{ '--c': end.tone } as Style}>{end.label} <b>{end.weight}%</b></li>)}
        </ul>
        <div className={styles.wheelWrap}>
          <span className={styles.wheelPointer} aria-hidden="true" />
          <div className={styles.wheelRim} aria-hidden="true">
            {Array.from({ length: 20 }, (_, i) => <i key={i} style={{ '--i': i, '--d': `${(i % 2) * 450}ms` } as Style} />)}
          </div>
          <div
            className={styles.wheel}
            style={{ '--rot': `${rotation}deg`, '--spin-ms': `${reduced ? 1 : SPIN_MS}ms` } as Style}
          >
            <svg viewBox="-104 -104 208 208" role="img" aria-label="퇴사 80%, 노동청 10%, 임원 10% 커리어 룰렛">
              {ROULETTE_SLICES.map((id, i) => {
                const end = ROULETTE_ENDS.find((item) => item.id === id);
                const mid = i * SLICE_DEG + SLICE_DEG / 2;
                const hit = revealed && spin?.slice === i;
                return (
                  <g key={i} className={styles.slice} data-hit={hit || undefined}>
                    <path d={slicePath(i)} fill={i % 2 === 0 ? end?.tone : end?.toneAlt} />
                    <g transform={`rotate(${mid})`}>
                      <text y={-WHEEL_R * 0.78} textAnchor="middle" className={styles.sliceEmoji}>{end?.emoji}</text>
                      <text y={-WHEEL_R * 0.56} textAnchor="middle" className={styles.sliceText}>{end?.short}</text>
                    </g>
                  </g>
                );
              })}
              <circle r={WHEEL_R} className={styles.wheelEdge} />
            </svg>
          </div>
          <button type="button" className={styles.wheelHub} onClick={go} disabled={spinning} aria-label="커리어 룰렛 돌리기">
            {spinning ? '…' : 'SPIN'}
          </button>
        </div>
        {ending ? (
          <div key={`ending-${spin?.key}`} className={styles.ending} style={{ '--c': ending.tone } as Style} role="status">
            <img src={ending.image} alt="" />
            <div>
              <strong>{ending.title}</strong>
              <p>{ending.text}</p>
            </div>
          </div>
        ) : null}
      </div>
      <p className={styles.gameResult} aria-live="polite" key={`roulette-${spin?.key ?? 0}-${revealed}`}>
        {spinning
          ? '돌아간다 돌아간다… 그뚠이의 커리어가…'
          : totalSpins === 0
            ? '퇴사 80% · 노동청 10% · 임원 10%. 돌려서 그뚠이의 미래를 확인하세요.'
            : `지금까지 ${totalSpins}판 · 퇴사 ${tally.quit} · 노동청 ${tally.labor} · 임원 ${tally.executive}`}
      </p>
      <button type="button" className={styles.gameButton} onClick={go} disabled={spinning}>
        {totalSpins === 0 ? '룰렛 돌리기' : `한 번 더 돌리기 (${totalSpins}판)`}
      </button>
    </article>
  );
}

export function PledgeChecklist({ onReadyChange }: { onReadyChange?: (ready: boolean) => void }) {
  const [checked, setChecked] = useState<boolean[]>(() => PLEDGES.map(() => false));
  const count = checked.filter(Boolean).length;
  const ready = count === PLEDGES.length;
  const percent = Math.round((count / PLEDGES.length) * 100);
  useEffect(() => {
    onReadyChange?.(ready);
  }, [ready, onReadyChange]);
  return (
    <div className={styles.pledge} data-ready={ready || undefined}>
      <div className={styles.pledgeHead}>
        <p>지원 전 마지막 관문</p>
        <h2>각오 체크리스트</h2>
        <div className={styles.meter} aria-label={`각오 지수 ${percent}%`}>
          <span style={{ '--p': `${percent}%` } as Style} />
          <b>각오 지수 {percent}%</b>
        </div>
      </div>
      <ul className={styles.pledgeList}>
        {PLEDGES.map((line, i) => (
          <li key={line}>
            <label>
              <input
                type="checkbox"
                checked={checked[i]}
                onChange={() => setChecked((list) => list.map((value, index) => (index === i ? !value : value)))}
              />
              <span>{line}</span>
            </label>
          </li>
        ))}
      </ul>
      <div className={styles.pledgeActions}>
        {ready ? <span className={styles.pledgeStamp}>각오 완료</span> : null}
        <button type="button" className={styles.realLink} onClick={() => setChecked(PLEDGES.map(() => true))} disabled={ready}>
          {ready ? '각오 지수 100%! 이제 지원서만 남았어요' : `각오 ${PLEDGES.length - count}개 남음 · 한 번에 다 체크하기`}
        </button>
      </div>
    </div>
  );
}
