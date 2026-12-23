'use client';

import { useEffect, useRef, useState, type CSSProperties, type ReactNode } from 'react';
import { useQuietMotion, useScene } from './Motion';
import { TourCue, useClue } from '../tour/Tour';
import styles from './CeoDragonSkill.module.css';

/* 대표이력서 · 기술정보 — 특수기술 '도룡지기(屠龍之技)'.
   칼을 쥔 그뚠이가 용과 싸워 쓰러뜨리지만, 정작 파리 한 마리 못 잡고 담배 피우며 한숨 쉬는 풍자 모션.
   캐릭터 · 이펙트는 4프레임 스트립(1536×384, 투명 WebP) — public/images/corp/ceo-show/cast/ */

type Style = CSSProperties & Record<`--${string}`, string | number>;

const castSrc = (id: string) => `/images/corp/ceo-show/cast/${id}.webp`;
const itemSrc = (id: string) => `/images/corp/story/items/${id}.webp`;
const SIGH_SRC = '/images/corp/ceo-show/ceo-sigh.webp';

const CAST = [
  'geuttun-sword-ready', 'geuttun-sword-dash', 'geuttun-sword-slash', 'geuttun-sword-jump', 'geuttun-sword-victory',
  'geuttun-sword-scared', 'geuttun-sword-flail',
  'dragon-idle', 'dragon-roar', 'dragon-fire', 'dragon-hit', 'dragon-down',
  'fx-slash', 'fx-fire', 'fx-impact', 'fx-ko', 'fly',
] as const;
type CastId = (typeof CAST)[number];

function preload() {
  for (const id of CAST) new window.Image().src = castSrc(id);
  new window.Image().src = itemSrc('puff');
  new window.Image().src = SIGH_SRC;
}

const ACTS = [
  { id: 'summon', ms: 3200, kicker: '특수기술', title: '도룡지기(屠龍之技) — 용을 잡는 기술', line: '수십 년 갈고닦은 비기를 지금 공개합니다.' },
  { id: 'fight', ms: 7600, kicker: '기술 시연', title: '불길을 피하고, 베고, 날아올라 또 벤다', line: '용의 체력이 순식간에 바닥납니다.' },
  { id: 'ko', ms: 4000, kicker: '결과', title: '용, 쓰러졌습니다', line: '이 기술 하나로 평생 먹고살 줄 알았습니다.' },
  { id: 'fly', ms: 6200, kicker: '그런데', title: '파리 한 마리가 나타났다', line: '용은 잡아도… 파리는 무섭습니다.' },
  { id: 'sigh', ms: 0, kicker: '결론', title: '용 잡는 기술, 써먹을 데가 없다', line: '용 잡는 법은 배웠는데, 파리 잡는 법은 안 배웠다….' },
] as const;
type ActId = (typeof ACTS)[number]['id'];

/* 전투 박자(ms): 0 용이 불을 뿜음 · 1 돌진 · 2 내려베기 · 3 물러남 · 4 점프 회전베기 · 5 마무리 */
const FIGHT_BEATS = [0, 1700, 2500, 3500, 4600, 6000] as const;
const HITS = [
  { beat: 2, text: '-30,000', x: '70%', y: '20%' },
  { beat: 4, text: '크리티컬! -99,999', x: '66%', y: '10%' },
] as const;
/* 파리 장면 박자: 0 여유 · 1 겁먹음 · 2 헛스윙 · 3 도망 */
const FLY_BEATS = [0, 1000, 2400, 4500] as const;
const MISSES = [
  { at: 2600, x: '40%', y: '24%' },
  { at: 3200, x: '56%', y: '12%' },
  { at: 3800, x: '30%', y: '40%' },
] as const;
const SIGHS = [
  { at: 700, text: '후우…' },
  { at: 2100, text: '이 동네에 용이 어딨다고…' },
  { at: 3600, text: '쓸데없는 기술이지….' },
] as const;
const LEDGER = [
  ['동네에서 본 용', '0마리'],
  ['오늘 본 파리', '3마리'],
  ['기술 활용도', '0%'],
] as const;

/** 장면이 시작된 뒤 박자표대로 몇 번째 박자인지 돌려준다. 움직임을 줄인 환경에서는 마지막 박자. */
function useBeat(marks: readonly number[], quiet: boolean, running: boolean) {
  const [beat, setBeat] = useState(0);
  const elapsed = useRef(0);
  useEffect(() => {
    if (!running || quiet || marks.length < 2) return;
    const began = performance.now();
    const timers = marks.slice(1).flatMap((at, i) => at <= elapsed.current ? [] :
      [window.setTimeout(() => setBeat(i + 1), at - elapsed.current)]);
    return () => {
      elapsed.current += performance.now() - began;
      timers.forEach(window.clearTimeout);
    };
  }, [marks, running, quiet]);
  return quiet ? marks.length - 1 : beat;
}

/** 4프레임 스트립. loop 는 계속 반복, once 는 한 번 재생하고 마지막 프레임에서 멈춘다. */
function Strip({ id, ms, once, className, style }: { id: CastId; ms: number; once?: boolean; className?: string; style?: Style }) {
  return (
    <span className={`${styles.sprite} ${className ?? ''}`} data-once={once || undefined} style={{ '--ms': `${ms}ms`, ...style } as Style}>
      <img src={castSrc(id)} alt="" width={1536} height={384} decoding="async" draggable={false} />
    </span>
  );
}

function Hp({ who, tone, kind }: { who: string; tone: 'hero' | 'foe' | 'fly'; kind: string }) {
  return (
    <span className={styles.hp} data-tone={tone}>
      <span className={styles.hpName}>{who}</span>
      <span className={styles.hpTrack}><span className={styles.hpFill} data-kind={kind} /></span>
    </span>
  );
}

/* ───────── 장면 ───────── */

type Playback = { quiet: boolean; running: boolean };

function Arena({ id, quiet, running }: Playback & { id: ActId }) {
  if (id === 'sigh') {
    return (
      <div className={styles.arena} data-act={id}>
        <div className={styles.sigh}>
          <img className={styles.sighArt} src={SIGH_SRC} alt="" width={1024} height={1024} decoding="async" draggable={false} />
          <span className={styles.smoke} aria-hidden="true"><i /><i /><i /></span>
          <img className={styles.breath} src={itemSrc('puff')} alt="" width={192} height={192} aria-hidden="true" />
        </div>
        <div className={styles.bubbles}>
          {SIGHS.map((item, i) => (
            <span key={item.text} className={styles.bubble} style={{ '--d': `${item.at}ms`, '--i': i } as Style}>{item.text}</span>
          ))}
        </div>
        <div className={styles.ledger}>
          {LEDGER.map(([label, value], i) => (
            <span key={label} style={{ '--i': i } as Style}><em>{label}</em><strong>{value}</strong></span>
          ))}
          <span className={styles.verdict}>쓸데없는 기술 인정</span>
        </div>
      </div>
    );
  }

  if (id === 'fly') return <FlyArena quiet={quiet} running={running} />;
  return <BattleArena id={id} quiet={quiet} running={running} />;
}

function BattleArena({ id, quiet, running }: Playback & { id: 'summon' | 'fight' | 'ko' }) {
  const beat = useBeat(id === 'fight' ? FIGHT_BEATS : [0], quiet, running);
  const fight = id === 'fight';

  let hero: ReactNode = <Strip key="ready" id="geuttun-sword-ready" ms={1200} />;
  if (fight && beat === 1) hero = <Strip key="dash" id="geuttun-sword-dash" ms={480} />;
  if (fight && beat === 2) hero = <Strip key="slash" id="geuttun-sword-slash" ms={520} once />;
  if (fight && beat === 4) hero = <Strip key="jump" id="geuttun-sword-jump" ms={900} once />;
  if (id === 'ko') hero = <Strip key="victory" id="geuttun-sword-victory" ms={1600} />;

  let dragon: ReactNode = <Strip key="roar" id="dragon-roar" ms={1000} />;
  if (fight) {
    dragon = beat === 0 ? <Strip key="fire" id="dragon-fire" ms={1400} once />
      : beat === 2 || beat === 4 ? <Strip key={`hit${beat}`} id="dragon-hit" ms={700} once />
      : beat >= 5 ? <Strip key="wobble" id="dragon-hit" ms={1400} />
      : <Strip key="idle" id="dragon-idle" ms={900} />;
  }
  if (id === 'ko') dragon = <Strip key="down" id="dragon-down" ms={1100} once />;

  const hit = fight ? HITS.find(item => item.beat === beat) : undefined;

  return (
    <div className={styles.arena} data-act={id} data-beat={fight ? beat : undefined}>
      <span className={styles.ground} aria-hidden="true" />
      <span className={styles.flash} aria-hidden="true" />
      <div className={styles.huds}>
        <Hp who="그뚠이" tone="hero" kind="full" />
        <Hp who="용" tone="foe" kind={id === 'summon' ? 'full' : fight ? `drain${beat}` : 'empty'} />
      </div>

      <div className={styles.dragon} aria-hidden="true">{dragon}</div>
      <div className={styles.hero} aria-hidden="true">{hero}</div>

      {fight && beat === 0 ? <Strip key="fxfire" id="fx-fire" ms={1300} once className={styles.fxFire} /> : null}
      {hit ? (
        <>
          <Strip key={`slash${beat}`} id="fx-slash" ms={420} once className={styles.fxSlash} style={{ '--r': beat === 4 ? '-30deg' : '0deg' }} />
          <Strip key={`impact${beat}`} id="fx-impact" ms={520} once className={styles.fxImpact} />
          <span key={`dmg${beat}`} className={styles.damage} data-crit={beat === 4 || undefined} style={{ '--x': hit.x, '--y': hit.y } as Style} aria-hidden="true">{hit.text}</span>
        </>
      ) : null}
      {fight && beat === 0 ? <span className={styles.dodge} aria-hidden="true">회피!</span> : null}

      {id === 'ko' ? (
        <>
          <Strip id="fx-ko" ms={1100} once className={styles.fxKo} />
          <span className={styles.stamp}>용 처치 완료</span>
          <span className={styles.mastery}>숙련도 <strong>MAX</strong></span>
        </>
      ) : null}
      {id === 'summon' ? <span className={styles.vs} aria-hidden="true">VS</span> : null}
    </div>
  );
}

function FlyArena({ quiet, running }: Playback) {
  const beat = useBeat(FLY_BEATS, quiet, running);
  const hero = beat === 0 ? <Strip key="victory" id="geuttun-sword-victory" ms={1600} />
    : beat === 1 ? <Strip key="scared" id="geuttun-sword-scared" ms={520} />
    : beat === 2 ? <Strip key="flail" id="geuttun-sword-flail" ms={440} />
    : <Strip key="flee" id="geuttun-sword-dash" ms={360} className={styles.flipped} />;
  return (
    <div className={styles.arena} data-act="fly" data-beat={beat}>
      <span className={styles.ground} aria-hidden="true" />
      <div className={styles.huds}>
        <Hp who="그뚠이 멘탈" tone="hero" kind="fear" />
        <Hp who="파리" tone="fly" kind="full" />
      </div>
      <div className={styles.hero} aria-hidden="true">{hero}</div>
      {beat === 1 ? <img className={styles.bang} src={itemSrc('bang')} alt="" width={192} height={192} aria-hidden="true" /> : null}
      <span className={styles.fly} aria-hidden="true"><Strip id="fly" ms={240} /><em>윙~</em></span>
      {MISSES.map(miss => (
        <span key={miss.at} className={styles.miss} style={{ '--d': `${miss.at}ms`, '--x': miss.x, '--y': miss.y } as Style} aria-hidden="true">MISS</span>
      ))}
    </div>
  );
}

export default function CeoDragonSkill() {
  const quiet = useQuietMotion();
  const { ref, visible } = useScene<HTMLDivElement>();
  const last = ACTS.length - 1;
  const [playing, setPlaying] = useState(false);
  const [step, setStep] = useState(0);
  const [take, setTake] = useState(0);
  const act = ACTS[step] ?? ACTS[0];
  const [held, setHeld] = useState(false);
  const [canReview, revealPencil] = useClue('03B');
  const progress = useRef({ step, take, elapsed: 0 });
  const running = playing && !held && !quiet && visible;

  useEffect(() => {
    if (!running || !act.ms) return;
    const elapsed = progress.current.step === step && progress.current.take === take ? progress.current.elapsed : 0;
    const began = performance.now();
    const id = window.setTimeout(() => setStep(value => Math.min(value + 1, last)), Math.max(0, act.ms - elapsed));
    return () => {
      window.clearTimeout(id);
      progress.current = { step, take, elapsed: elapsed + performance.now() - began };
    };
  }, [act, running, step, take, last]);
  useEffect(() => {
    if (step >= 2) revealPencil();
  }, [step, take, revealPencil]);

  const jump = (next: number) => {
    setHeld(false);
    setPlaying(true);
    setStep(next);
    setTake(value => value + 1);
  };

  return (
    <div ref={ref} className={styles.box} data-motion-scene data-dragon-skill role="group" aria-label="특수기술 도룡지기 — 풍자 모션">
      <div className={styles.stage} data-hold={held || undefined}>
        <div className={styles.bar}>
          <span className={styles.barTitle}>도룡지기</span>
          {playing ? (
            <span className={styles.pips} role="group" aria-label="장면 선택">
              {ACTS.map((item, i) => (
                <button key={item.id} type="button" aria-label={`${i + 1}번 장면: ${item.title}`} aria-pressed={i === step} data-done={i < step || undefined} onClick={() => jump(i)}>
                  {i === step && item.ms && !quiet ? <i key={take} style={{ '--ms': `${item.ms}ms` } as Style} /> : null}
                </button>
              ))}
            </span>
          ) : <span />}
          {playing ? (
            <button type="button" className={styles.replay} onClick={() => jump(0)} aria-label="처음부터 다시 보기">↺</button>
          ) : <span />}
        </div>

        {playing ? (
          <div key={`${act.id}-${take}`} className={styles.act}>
            <Arena id={act.id} quiet={quiet} running={running} />
            <div className={styles.caption} aria-live="polite">
              <span className={styles.kicker}>{act.kicker}</span>
              <strong className={styles.title}>{act.title}</strong>
              <span className={styles.line}>{act.line}</span>
            </div>
          </div>
        ) : (
          <div className={styles.poster}>
            <div className={styles.posterArt} aria-hidden="true">
              <span className={styles.posterDragon}><Strip id="dragon-idle" ms={900} /></span>
              <span className={styles.posterHero}><Strip id="geuttun-sword-ready" ms={1200} /></span>
            </div>
            <div className={styles.posterCopy}>
              <span className={styles.kicker}>특수기술 · 屠龍之技</span>
              <strong className={styles.posterTitle}>도룡지기 — 용을 잡는 기술</strong>
              <span className={styles.line}>평생 갈고닦은 비기. 시연을 보시겠습니까?</span>
              <button
                type="button"
                className={styles.start}
                onPointerEnter={preload}
                onFocus={preload}
                onClick={() => { preload(); jump(quiet ? last : 0); }}
              >
                <span aria-hidden="true">▶</span> 기술 시연 보기
              </button>
            </div>
          </div>
        )}
      </div>
      <div className={styles.editBar}>
        {playing && !quiet && <button type="button" onClick={() => setHeld(value => !value)}>
          {held ? '계속 재생' : '일시정지'}
        </button>}
        <button type="button" onClick={() => jump(step === last ? 0 : last)}>
          {step === last ? '첫 장면 보기' : '결말로 건너뛰기'}
        </button>
        <span className={styles.scales}>
          <svg viewBox="0 0 82 46" aria-hidden="true" stroke="#092d2a" strokeWidth="3">
            {[3, 24, 45].map(x => (
              <g key={x} transform={`translate(${x} 0)`}>
                <path fill="#70b45c" d="M0 13Q3 3 18 8L32 33Q21 48 7 34Z" />
                <path fill="none" d="M7 16 14 30" stroke="#d7efa6" />
              </g>
            ))}
          </svg>
          {canReview && <TourCue plain egg="03B" label="빨간 연필 살펴보기" className={styles.pencil}>
            <svg viewBox="0 0 82 46" aria-hidden="true" stroke="#522922" strokeWidth="2" strokeLinejoin="round">
              <g transform="rotate(-20 40 23)">
                <path d="M6 23 21 14H75V32H21Z" fill="#ffdeb1" />
                <path d="M6 23 14 19V27Z" fill="#a82523" />
                <path d="M22 14H72V32H22L27 23Z" fill="#ea4639" />
                <path d="M62 14H69V32H62Z" fill="#ffe393" />
                <path d="M28 20H59" stroke="#ffb279" strokeWidth="3" />
              </g>
            </svg>
          </TourCue>}
        </span>
      </div>
    </div>
  );
}
