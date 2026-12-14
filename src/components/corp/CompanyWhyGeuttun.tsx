'use client';

import Link from 'next/link';
import { useEffect, useState, type CSSProperties, type ReactNode } from 'react';
import { RollingNumber, useQuietMotion, useScene } from './motion/Motion';
import styles from './CompanyWhyGeuttun.module.css';

type Style = CSSProperties & Record<`--${string}`, string | number>;

const emoSrc = (id: string) => `/images/corp/story/emoticons/${id}.webp`;
const itemSrc = (id: string) => `/images/corp/story/items/${id}.webp`;

/** 그뚠이 4프레임 움짤 가운데 이 모션이 쓰는 것. 미리 받아 두면 장면이 바뀔 때 비지 않는다. */
export const WHY_SPRITES = ['base', 'wallet', 'phone', 'think', 'shock', 'fighting', 'work', 'bow'] as const;
type SpriteId = (typeof WHY_SPRITES)[number];
const WHY_ITEMS = ['moth', 'dust', 'bang', 'flame', 'drop', 'star'] as const;
type ItemId = (typeof WHY_ITEMS)[number];

export function preloadWhyGeuttun() {
  for (const id of WHY_SPRITES) new window.Image().src = emoSrc(id);
  for (const id of WHY_ITEMS) new window.Image().src = itemSrc(id);
}

/* ───────── 대본: 가진 것도 잃을 것도 없고, 하나 걸리면 온몸을 갈아 넣는다 ───────── */

const ACTS = [
  { id: 'intro', ms: 2800, kicker: '투자자님께 드리는 25초 변론', title: '왜 하필, 그뚠인가?', line: '이유는 딱 네 가지입니다. 금방 끝납니다.' },
  { id: 'have', ms: 4800, kicker: '이유 하나', title: '가진 것이 없습니다', line: '가진 게 없으니 빼돌릴 것도, 숨길 것도 없습니다.' },
  { id: 'lose', ms: 4800, kicker: '이유 둘', title: '잃을 것도 없습니다', line: '더 내려갈 바닥이 없습니다. 올라갈 일만 남았습니다.' },
  { id: 'hook', ms: 5200, kicker: '이유 셋', title: '하나만 걸리면 됩니다', line: '하나만 걸리면 됩니다. 그 하나가 당신이면 좋겠습니다.' },
  { id: 'grind', ms: 5800, kicker: '이유 넷', title: '걸리면, 온몸을 갈아 넣습니다', line: '잠 · 주말 · 허리까지 전부 갈아 넣습니다. 성공할 때까지요.' },
  { id: 'finale', ms: 0, kicker: '결론', title: '그래서, 그뚠입니다', line: '잃을 게 없는 사람이 제일 무섭습니다. 그 사람이 당신 편에 서겠습니다.' },
] as const;
type ActId = (typeof ACTS)[number]['id'];

const DOCKET = [['사건', '투자할까, 말까'], ['변호인', '그뚠 (본인)'], ['증거', '없음 — 그게 핵심']] as const;
const ASSETS = [['자본금', '₩0'], ['사무실', '방구석'], ['직원', '1명 (본인)'], ['든든한 뒷배', '없음']] as const;
const LOST = ['체면', '통장 잔고', '도망갈 곳'] as const;
// [이름표, 물속 높이(%), 출발 지연(ms), 한 바퀴(ms)] — 마지막 '투자'는 CATCH_AT 에 찌 바로 아래를 지나가도록 맞춘 값이다.
const FISH = [['계약', 60, -2600, 5200], ['기회', 86, -4500, 6000], ['투자', 73, 280, 4600]] as const;
const FEED = ['잠', '주말', '허리', '영혼', '연휴'] as const;
const OUTPUT = ['출시', '납품', '성공'] as const;
const CATCH_AT = 2700;
const FIRE_AT = 1500;

function gear(teeth: number, outer: number, inner: number) {
  const points: string[] = [];
  for (let i = 0; i < teeth * 4; i += 1) {
    const radius = i % 4 < 2 ? outer : inner;
    const angle = ((i - 0.5) / (teeth * 4)) * Math.PI * 2;
    points.push(`${(Math.cos(angle) * radius).toFixed(2)},${(Math.sin(angle) * radius).toFixed(2)}`);
  }
  return points.join(' ');
}
const GEAR_BIG = gear(9, 11, 8.3);
const GEAR_SMALL = gear(7, 8, 5.8);

function Sprite({ id, ms, seq }: { id: SpriteId; ms: number; seq?: 'bow' }) {
  return (
    <span className={styles.sprite} data-seq={seq} style={{ '--ms': `${ms}ms` } as Style}>
      <img src={emoSrc(id)} alt="" width={1536} height={384} decoding="async" draggable={false} />
    </span>
  );
}

function Fx({ id, kind, style }: { id: ItemId; kind: string; style?: Style }) {
  return <img className={styles.fx} data-fx={kind} src={itemSrc(id)} alt="" width={192} height={192} decoding="async" draggable={false} style={style} />;
}

/** 장면 안에서 한 번 일어나는 일(입질, 머리띠 → 야근)을 시간에 맞춰 켠다 */
function useLater(ms: number, quiet: boolean) {
  const [on, setOn] = useState(quiet);
  useEffect(() => {
    if (quiet) return undefined;
    const id = window.setTimeout(() => setOn(true), ms);
    return () => window.clearTimeout(id);
  }, [ms, quiet]);
  return on;
}

/* ───────── 장면별 그뚠이 ───────── */

function Actor({ id, quiet }: { id: ActId; quiet: boolean }) {
  const caught = useLater(CATCH_AT, quiet);
  const fired = useLater(FIRE_AT, quiet);
  let body: ReactNode = <Sprite id="base" ms={3000} />;
  if (id === 'have') {
    body = (
      <>
        <Sprite id="wallet" ms={1700} />
        <Fx id="moth" kind="moth" style={{ '--d': '300ms', '--x': '4%', '--dx': '-30%' }} />
        <Fx id="moth" kind="moth" style={{ '--d': '1400ms', '--x': '20%', '--dx': '36%' }} />
      </>
    );
  }
  if (id === 'lose') {
    body = (
      <>
        <Sprite id="phone" ms={3200} />
        <Fx id="dust" kind="tumble" />
        <span className={styles.zzz} aria-hidden="true">태평…</span>
      </>
    );
  }
  if (id === 'hook') {
    body = caught ? (
      <>
        <Sprite key="shock" id="shock" ms={1500} />
        <Fx id="bang" kind="bang" />
      </>
    ) : <Sprite key="think" id="think" ms={2700} />;
  }
  if (id === 'grind') {
    body = fired ? (
      <>
        <Sprite key="work" id="work" ms={900} />
        <Fx id="flame" kind="flame" style={{ '--x': '14%', '--d': '0ms' }} />
        <Fx id="flame" kind="flame" style={{ '--x': '66%', '--d': '420ms' }} />
        <Fx id="drop" kind="sweat" style={{ '--x': '8%', '--dx': '-26%', '--d': '200ms' }} />
        <Fx id="drop" kind="sweat" style={{ '--x': '74%', '--dx': '26%', '--d': '650ms' }} />
      </>
    ) : <Sprite key="fighting" id="fighting" ms={1300} />;
  }
  if (id === 'finale') {
    body = (
      <>
        <Sprite id="bow" ms={2600} seq="bow" />
        <Fx id="star" kind="twinkle" style={{ '--x': '6%', '--y': '14%', '--d': '500ms' }} />
        <Fx id="star" kind="twinkle" style={{ '--x': '78%', '--y': '6%', '--d': '900ms' }} />
        <Fx id="star" kind="twinkle" style={{ '--x': '70%', '--y': '58%', '--d': '1300ms' }} />
      </>
    );
  }
  return (
    <div className={styles.actor} data-shake={id === 'grind' && fired ? true : undefined} aria-hidden="true">
      <span className={styles.spot} />
      <div className={styles.actorBox}>{body}</div>
    </div>
  );
}

/* ───────── 장면별 소품 ───────── */

function Docket() {
  return (
    <div className={styles.docket}>
      {DOCKET.map(([label, value], i) => (
        <span key={label} style={{ '--i': i } as Style}><i>{label}</i><b>{value}</b></span>
      ))}
    </div>
  );
}

function Receipt() {
  return (
    <div className={styles.receipt}>
      <b className={styles.receiptHead}>재 산 목 록</b>
      {ASSETS.map(([label, value], i) => (
        <span key={label} className={styles.receiptRow} style={{ '--i': i } as Style}><i>{label}</i><em>{value}</em></span>
      ))}
      <span className={styles.receiptTotal}><i>가진 것 합계</i><em>없음</em></span>
      <span className={styles.stamp} data-at="late">없 음</span>
    </div>
  );
}

function RiskGauge() {
  return (
    <div className={styles.risk}>
      <div className={styles.gauge}>
        <svg viewBox="0 0 120 70" aria-hidden="true">
          <path className={styles.gaugeTrack} d="M12 62 A48 48 0 0 1 108 62" />
          <path className={styles.gaugeSafe} d="M12 62 A48 48 0 0 1 36 20.4" />
          <path className={styles.gaugeWarn} d="M36 20.4 A48 48 0 0 1 84 20.4" />
          <path className={styles.gaugeHot} d="M84 20.4 A48 48 0 0 1 108 62" />
          <g className={styles.needle}>
            <path d="M60 62 L57.6 60 L60 20 L62.4 60 Z" />
          </g>
          <circle className={styles.hubDot} cx="60" cy="62" r="5" />
        </svg>
        <span className={styles.gaugeLow}>0</span>
        <span className={styles.gaugeHigh}>많음</span>
        <b className={styles.gaugeRead}>잃을 것 <RollingNumber value={0} delay={1500} /></b>
      </div>
      <ul className={styles.lost}>
        {LOST.map((label, i) => (
          <li key={label} style={{ '--i': i } as Style}><span>{label}</span><em>이미 없음</em></li>
        ))}
      </ul>
    </div>
  );
}

function Pond({ quiet }: { quiet: boolean }) {
  const caught = useLater(CATCH_AT, quiet);
  return (
    <div className={styles.pond} data-caught={caught || undefined}>
      <span className={styles.water} />
      <span className={styles.string} />
      <span className={styles.bobber} />
      <span className={styles.ripple} />
      {FISH.map(([label, top, delay, ms], i) => (
        <span key={label} className={styles.fish} data-prize={i === FISH.length - 1 || undefined} style={{ '--top': `${top}%`, '--d': `${delay}ms`, '--ms': `${ms}ms` } as Style}>{label}</span>
      ))}
      {caught ? (
        <>
          <span className={styles.prize}>투자 1건</span>
          <b className={styles.gotcha}>걸렸다!</b>
        </>
      ) : <span className={styles.waiting}>입질 기다리는 중…</span>}
    </div>
  );
}

function Grinder() {
  return (
    <div className={styles.grinder}>
      <div className={styles.feed}>
        {FEED.map((label, i) => (
          <i key={label} style={{ '--i': i, '--x': `${[18, 46, 70, 30, 58][i]}%` } as Style}>{label}</i>
        ))}
      </div>
      <span className={styles.hopper} />
      <div className={styles.mill}>
        <svg viewBox="-24 -13 48 26" aria-hidden="true">
          <g transform="translate(-9 0)"><g className={styles.gearA}><polygon points={GEAR_BIG} /><circle r="3.4" /></g></g>
          <g transform="translate(11 2)"><g className={styles.gearB}><polygon points={GEAR_SMALL} /><circle r="2.6" /></g></g>
        </svg>
        <span className={styles.millTag}>그뚠 전신 분쇄기</span>
      </div>
      <span className={styles.chute} />
      <ul className={styles.output}>
        {OUTPUT.map((label, i) => (
          <li key={label} style={{ '--i': i } as Style}>✔ {label}</li>
        ))}
      </ul>
      <p className={styles.meter}>
        <span>갈아 넣는 중</span>
        <b><RollingNumber value={300} delay={700} />%</b>
        <i aria-hidden="true"><u /></i>
      </p>
    </div>
  );
}

function Verdict() {
  return (
    <div className={styles.verdict}>
      <div className={styles.sum}>
        <span style={{ '--i': 0 } as Style}><small>가진 것</small><b>0</b></span>
        <i aria-hidden="true">+</i>
        <span style={{ '--i': 1 } as Style}><small>잃을 것</small><b>0</b></span>
        <i aria-hidden="true">+</i>
        <span style={{ '--i': 2 } as Style}><small>걸리면</small><b>올인</b></span>
        <span className={styles.sumResult}>
          <i aria-hidden="true">=</i>
          <strong>될 때까지 합니다</strong>
        </span>
      </div>
      <span className={styles.stamp} data-at="end">선 택</span>
    </div>
  );
}

function Prop({ id, quiet }: { id: ActId; quiet: boolean }) {
  if (id === 'have') return <Receipt />;
  if (id === 'lose') return <RiskGauge />;
  if (id === 'hook') return <Pond quiet={quiet} />;
  if (id === 'grind') return <Grinder />;
  if (id === 'finale') return <Verdict />;
  return <Docket />;
}

/* ───────── 무대 ───────── */

export default function CompanyWhyGeuttun({ onClose }: { onClose: () => void }) {
  const quiet = useQuietMotion();
  const { ref, visible } = useScene<HTMLDivElement>();
  const last = ACTS.length - 1;
  // 움직임을 줄인 환경에서는 결론부터 보여 주고, 위쪽 막대로 장면을 직접 넘겨 본다.
  const [step, setStep] = useState(() => (quiet ? last : 0));
  const [take, setTake] = useState(0);
  const index = step;
  const act = ACTS[index] ?? ACTS[0];

  useEffect(() => {
    preloadWhyGeuttun();
    ref.current?.focus({ preventScroll: true });
  }, [ref]);

  useEffect(() => {
    if (quiet || !visible || !act.ms) return undefined;
    const id = window.setTimeout(() => setStep(value => Math.min(value + 1, last)), act.ms);
    return () => window.clearTimeout(id);
  }, [act, quiet, visible, take, last]);

  const jump = (next: number) => {
    setStep(next);
    setTake(value => value + 1);
  };

  return (
    <div
      ref={ref}
      tabIndex={-1}
      data-motion-scene
      data-why-show
      data-act={act.id}
      className={styles.show}
      role="group"
      aria-label="왜 그뚠인가 — 풍자 모션"
      onKeyDown={event => {
        if (event.key !== 'Escape') return;
        event.stopPropagation();
        onClose();
      }}
    >
      <div className={styles.stage}>
        <div className={styles.bar}>
          <span className={styles.barTitle}>왜 그뚠인가</span>
          <div className={styles.pips} role="group" aria-label="장면 선택">
            {ACTS.map((item, i) => (
              <button key={item.id} type="button" aria-label={`${i + 1}번 장면: ${item.title}`} aria-pressed={i === index} data-done={i < index || undefined} onClick={() => jump(i)}>
                {i === index && item.ms && !quiet ? <i key={take} style={{ '--ms': `${item.ms}ms` } as Style} /> : null}
              </button>
            ))}
          </div>
          <button type="button" className={styles.close} onClick={onClose} aria-label="풍자 모션 닫기">✕</button>
        </div>

        <div key={`${act.id}-${take}`} className={styles.act}>
          <div className={styles.head}>
            <p className={styles.kicker}>{act.kicker}</p>
            <h4 className={styles.title}>{act.title}</h4>
          </div>
          <Actor id={act.id} quiet={quiet} />
          <div className={styles.prop}>
            <Prop id={act.id} quiet={quiet} />
            {act.id === 'finale' ? (
              <div className={styles.cta}>
                <Link href="/corp/partnership/business" className={styles.ctaMain}>투자 · 제휴 문의 <span aria-hidden="true">↗</span></Link>
                {quiet ? null : <button type="button" onClick={() => jump(0)}><span aria-hidden="true">↺</span> 다시 보기</button>}
                <button type="button" onClick={onClose}>닫기</button>
              </div>
            ) : null}
          </div>
          <p className={styles.line} aria-live="polite">{act.line}</p>
        </div>
      </div>
    </div>
  );
}
