'use client';

import { useEffect, useState, type CSSProperties } from 'react';
import { RollingNumber, useQuietMotion, useScene } from './Motion';
import styles from './CeoResumeScenes.module.css';

/* 대표이력서의 짧은 풍자 장면들.
   신체정보: 2m를 재 봤는데 쪼끔(24cm) 모자람 · 130kg에서 멈춘 체중계에 기뻐하다 뻘쭘
   성격정보: 소도 때려잡을 체구지만 도망은 제일 빠름 · 기대 안 하던 사람들이 결과 보고 당황 */

type Style = CSSProperties & Record<`--${string}`, string | number>;
const emoSrc = (id: string) => `/images/corp/story/emoticons/${id}.webp`;
const itemSrc = (id: string) => `/images/corp/story/items/${id}.webp`;

/** 장면이 화면에 들어오면 시작하고, 다시 보기 누르면 처음부터. 시간표의 각 순간을 켠다. */
function useTimeline(marks: readonly number[]) {
  const quiet = useQuietMotion();
  const { ref, seen } = useScene<HTMLDivElement>(0.35);
  const [take, setTake] = useState(0);
  const [elapsed, setElapsed] = useState(-1);

  useEffect(() => {
    if (quiet) return undefined;
    if (!seen) return undefined;
    const timers = marks.map((at, i) => window.setTimeout(() => setElapsed(i), at));
    const reset = window.setTimeout(() => setElapsed(-1), 0);
    return () => { timers.forEach(window.clearTimeout); window.clearTimeout(reset); };
  }, [marks, quiet, seen, take]);

  const step = quiet ? marks.length - 1 : elapsed;
  return { ref, step, take, quiet, replay: () => setTake(value => value + 1) };
}

const castSrc = (id: string) => `/images/corp/ceo-show/cast/${id}.webp`;

function Sprite({ id, ms = 1400, frame, cast }: { id: string; ms?: number; frame?: number; cast?: boolean }) {
  return (
    <span className={styles.sprite} data-still={frame === undefined ? undefined : true} style={{ '--ms': `${ms}ms`, '--frame': frame ?? 0 } as Style}>
      <img src={cast ? castSrc(id) : emoSrc(id)} alt="" width={1536} height={384} decoding="async" draggable={false} />
    </span>
  );
}

function Replay({ onClick, label }: { onClick: () => void; label: string }) {
  return <button type="button" className={styles.replay} onClick={onClick} aria-label={label}>↺</button>;
}

/* ───────── 신체 1. 2m를 재 봤다 ───────── */

// 0 섰다 · 1 측정 막대 내려옴 · 2 176 표시 · 3 까치발 · 4 쪼끔 = 24cm
const HEIGHT_MARKS = [0, 700, 1600, 2600, 3700] as const;
const RULER = [200, 190, 180, 170, 160, 150, 140] as const;

export function CeoHeightCard() {
  const { ref, step, take, quiet, replay } = useTimeline(HEIGHT_MARKS);
  return (
    <div className={styles.card}>
      <span className={styles.label}>키 · 목표 2m</span>
      <strong className={styles.headline}>2m를 재 봤습니다.<br />아주 쪼끔 모자라네요.</strong>
      <div ref={ref} key={take} className={styles.stage} data-motion-scene data-started={step >= 0 || undefined} data-height={step} aria-hidden="true">
        <span className={styles.sky} data-tone="clinic" />
        <span className={styles.ground} data-tone="clinic" />
        <span className={styles.ruler}>
          {RULER.map(cm => <i key={cm} style={{ '--cm': cm } as Style}><em>{cm}</em></i>)}
        </span>
        <span className={styles.goal}><em>목표 2m</em></span>
        <span className={styles.headBar} data-on={step >= 1 || undefined} />
        <span className={styles.tall}>
          <Sprite id="base" frame={0} />
        </span>
        <span className={styles.gap} data-on={step >= 4 || undefined}><em>쪼끔<br />= 24cm</em></span>
        <span className={styles.readout} data-on={step >= 2 || undefined}>
          <em>측정</em>
          {step >= 2 ? <strong><RollingNumber value={176} />cm</strong> : <strong>—</strong>}
        </span>
        {step >= 3 ? <span className={styles.think} key={step >= 4 ? 'b' : 'a'}>{step >= 4 ? '2m… 거의 다 왔네.' : '쪼끔만 더…!'}</span> : null}
      </div>
      <span className={styles.note}>176cm. 2m까지 남은 24cm는 본인 기준으로 ‘쪼끔’.</span>
      {quiet ? null : <Replay onClick={replay} label="키 재는 장면 다시 보기" />}
    </div>
  );
}

/* ───────── 신체 2. 130kg에서 멈춘 체중계 ───────── */

// 0 올라감 · 1 숫자 올라감 · 2 130 MAX · 3 살 빠졌다! · 4 간호사 등장 · 5 뻘쭘
const SCALE_MARKS = [0, 600, 1500, 2500, 3900, 5500] as const;

export function CeoScaleCard() {
  const { ref, step, take, quiet, replay } = useTimeline(SCALE_MARKS);
  const mood = step >= 5 ? 'awkward' : step >= 3 ? 'happy' : 'still';
  return (
    <div className={styles.card}>
      <span className={styles.label}>몸무게 · 오늘의 측정</span>
      <strong className={styles.headline}>체중계가 130kg에서 멈췄다. “나 살 빠졌나 봐!”<br />…그런데 그게 최대치였다.</strong>
      <div ref={ref} key={take} className={styles.stage} data-motion-scene data-started={step >= 0 || undefined} data-mood={mood} aria-hidden="true">
        <span className={styles.sky} data-tone="clinic" />
        <span className={styles.ground} data-tone="clinic" />
        <span className={styles.screen} data-max={step >= 2 || undefined}>
          <em>체중</em>
          <strong>{step >= 1 ? <><RollingNumber value={130} />.0</> : '0.0'}<span className={styles.unit}>kg</span></strong>
          <span className={styles.maxTag}>MAX</span>
        </span>
        <span className={styles.platform} />
        <span className={styles.weigher} data-mood={mood}>
          {mood === 'awkward' ? <Sprite key="awk" id="think" frame={3} /> : mood === 'happy' ? <Sprite key="dance" id="dance" ms={1300} /> : <Sprite key="base" id="base" ms={2400} />}
          {mood === 'awkward' ? (
            <>
              <img className={styles.drip} src={itemSrc('drop')} alt="" width={192} height={192} style={{ '--d': '0ms', '--x': '62%' } as Style} />
              <img className={styles.drip} src={itemSrc('drop')} alt="" width={192} height={192} style={{ '--d': '500ms', '--x': '30%' } as Style} />
            </>
          ) : null}
        </span>
        {mood === 'happy' ? <span className={styles.cheer}>나 살 빠졌나 봐!</span> : null}
        {mood === 'awkward' ? <span className={styles.cheer} data-awk>…아, 네.</span> : null}
        {step >= 4 ? (
          <>
            <span className={styles.nurse}>{step >= 5 ? <Sprite key="explain" id="nurse-explain" ms={1800} cast /> : <Sprite key="walk" id="nurse-walkin" ms={700} cast />}</span>
            <span className={styles.nurseSay}>저기… 이거 130kg까지밖에 못 재는 체중계예요.</span>
          </>
        ) : null}
        {mood === 'awkward' ? <span className={styles.awkTag}>뻘쭘…</span> : null}
      </div>
      <span className={styles.note}>표시는 130kg, 실제는 측정 불가. 기쁨은 딱 3초.</span>
      {quiet ? null : <Replay onClick={replay} label="체중계 장면 다시 보기" />}
    </div>
  );
}

/* ───────── 1. 든든한 체구, 빠른 도망 ───────── */

// 0 체구 자랑 · 1 위기 감지 · 2 도망 · 3 벽 뒤 · 4 관망
const COWARD_MARKS = [0, 2300, 3000, 3900, 4700] as const;

export function CeoCowardCard() {
  const { ref, step, take, quiet, replay } = useTimeline(COWARD_MARKS);
  const phase = step < 1 ? 'proud' : step < 2 ? 'alarm' : step < 3 ? 'flee' : 'hide';
  return (
    <div className={styles.card}>
      <span className={styles.label}>생존 본능</span>
      <strong className={styles.headline}>소도 때려잡을 듯한 든든한 체구.<br />하지만 비겁해서, 도망은 누구보다 빠르다.</strong>
      <div ref={ref} key={take} className={styles.stage} data-motion-scene data-phase={phase} data-started={step >= 0 || undefined} aria-hidden="true">
        <span className={styles.sky} />
        <span className={styles.ground} />

        <span className={styles.wall}><i /></span>
        <span className={styles.peeker}>
          <Sprite id="base" frame={0} />
        </span>
        {step >= 4 ? <span className={styles.whisper}>…멀리서 지켜보는 중</span> : null}

        <span className={styles.hero}>
          {phase === 'proud' ? <Sprite id="fighting" frame={3} /> : phase === 'alarm' ? <Sprite id="shock" ms={900} /> : <Sprite id="run" ms={480} />}
          {phase === 'alarm' ? <img className={styles.alarm} src={itemSrc('bang')} alt="" width={192} height={192} /> : null}
        </span>
        {phase === 'flee' ? <span className={styles.speed}><i /><i /><i /><i /></span> : null}
        {step >= 2 ? <img className={styles.dust} src={itemSrc('dust')} alt="" width={192} height={192} /> : null}

        <span className={styles.chips}>
          <span className={styles.chip} data-on={step >= 0 || undefined} style={{ '--d': '300ms' } as Style}><em>체급</em>헤비급</span>
          <span className={styles.chip} data-on={step >= 0 || undefined} style={{ '--d': '700ms' } as Style}><em>든든함</em>MAX</span>
          <span className={styles.chip} data-hot data-on={step >= 2 || undefined}><em>도망 속도</em>경량급 ⚡</span>
        </span>
        {phase === 'alarm' ? <span className={styles.alert}>위기 감지!</span> : null}
      </div>
      <span className={styles.note}>몸은 중량급, 위기 감지 후 퇴장은 경량급. 그리고 멀리서, 벽 뒤에서, 조용히 지켜본다.</span>
      {quiet ? null : <Replay onClick={replay} label="생존 본능 장면 다시 보기" />}
    </div>
  );
}

/* ───────── 2. 기대 안 했는데 왜 잘해? ───────── */

const DOUBTS = ['그냥 뚱땡이 아냐?', '별 기대 안 함~', '쟤가 뭘 하겠어'] as const;
const SHOCKS = ['어? 왜 잘해?', '어? 뭐야 너?', '어… 좋은데?'] as const;
const PEOPLE = [1, 2, 3] as const;
// 0 수군수군 시작 · 1 기대치 바닥 · 2 결과 공개 · 3 당황 · 4 매번 이 패턴
const SURPRISE_MARKS = [0, 1700, 2800, 3400, 5200] as const;

export function CeoSurpriseCard() {
  const { ref, step, take, quiet, replay } = useTimeline(SURPRISE_MARKS);
  const revealed = step >= 2;
  const shocked = step >= 3;
  return (
    <div className={styles.card}>
      <span className={styles.label}>남들 평가 · 그리고 결과</span>
      <strong className={styles.headline}>“그냥 뚱땡이 아냐?” 하고 기대 안 하다가,<br />결과 보면 다들 “어? 왜 잘해?”</strong>
      <div ref={ref} key={take} className={styles.stage} data-motion-scene data-started={step >= 0 || undefined} data-revealed={revealed || undefined} data-shocked={shocked || undefined} aria-hidden="true">
        <span className={styles.sky} data-tone="office" />

        <span className={styles.crowd}>
          {PEOPLE.map((n, i) => (
            <span key={n} className={styles.person} style={{ '--i': i } as Style}>
              <span className={styles.say} data-on={step >= 0 || undefined} data-shock={shocked || undefined} key={shocked ? 'shock' : 'doubt'} style={{ '--d': `${shocked ? i * 450 : 250 + i * 450}ms` } as Style}>
                {shocked ? SHOCKS[i] : DOUBTS[i]}
              </span>
              <span className={styles.faceWrap} data-shake={shocked || undefined}>
                {shocked ? <Sprite key="shock" id={`crowd-${n}-shock`} ms={1300} cast /> : <Sprite key="doubt" id={`crowd-${n}-doubt`} ms={2200} cast />}
              </span>
              {shocked ? <img className={styles.question} src={itemSrc('question')} alt="" width={192} height={192} style={{ '--d': `${i * 450 + 150}ms` } as Style} /> : null}
            </span>
          ))}
        </span>

        <span className={styles.worker}>
          {revealed ? <Sprite key="ok" id="ok" ms={1600} /> : <Sprite key="work" id="work" ms={900} />}
        </span>

        <span className={styles.meter}>
          <em>{revealed ? '결과' : '기대치'}</em>
          <strong>{revealed ? '120%' : step >= 1 ? '3%' : '…'}</strong>
          <i><u data-level={revealed ? 'over' : step >= 1 ? 'low' : 'mid'} /></i>
        </span>

        <span className={styles.result} data-on={revealed || undefined}>
          <span className={styles.resultHead}>결과물 <em>✔ 완성</em></span>
          <span className={styles.bars}><i style={{ '--h': '46%', '--i': 0 } as Style} /><i style={{ '--h': '72%', '--i': 1 } as Style} /><i style={{ '--h': '100%', '--i': 2 } as Style} /></span>
          <span className={styles.stars}>★★★★★</span>
          {revealed ? <img className={styles.sparkle} src={itemSrc('star')} alt="" width={192} height={192} /> : null}
        </span>

        {step >= 4 ? <span className={styles.pattern}>매번 이 패턴</span> : null}
      </div>
      <span className={styles.note}>기대치는 늘 바닥에서 시작. 결과가 나오면 당황하는 건 늘 상대 쪽.</span>
      {quiet ? null : <Replay onClick={replay} label="남들 평가 장면 다시 보기" />}
    </div>
  );
}

/* ───────── 경력. 능력자인가? 아니. ───────── */

const JOBS = [
  { label: '건설 일용직', x: 4, y: 12 },
  { label: '택배 · 대리', x: 2, y: 38 },
  { label: '오락실', x: 8, y: 64 },
  { label: '광고회사', x: 70, y: 18 },
  { label: 'TM 사무실', x: 72, y: 42 },
  { label: '직업소개소', x: 68, y: 66 },
  { label: '건설 시공', x: 40, y: 84 },
] as const;
const WINNER = JOBS.length - 1;
// 0 이것저것 · 1 능력자인가? · 2 아니. · 3 찔러보기 · 4 지친 몸, 담배 한 대
const CAREER_MARKS = [0, 2200, 3600, 5000, 7600] as const;
const CAREER_LINES = [
  '하는 일이 일곱 가지. 손도 일곱 개쯤 필요하다.',
  '이 정도면… 능력자인가?',
  '아니. 이도저도 돈이 안 되니까.',
  '이것저것 찔러보고, 되는 걸 하는 거지.',
  '후우… 능력자는 무슨. 되는 걸 하는 거지 뭐.',
] as const;

export function CeoCareerCard() {
  const { ref, step, take, quiet, replay } = useTimeline(CAREER_MARKS);
  const at = Math.max(step, 0);
  return (
    <div className={styles.card} data-wide>
      <span className={styles.label}>경력 총정리</span>
      <strong className={styles.headline}>여러 가지를 다 하는 능력자? 아니요.<br />돈이 안 되니까 이것저것 찔러보고, 되는 걸 하는 겁니다.</strong>
      <div ref={ref} key={take} className={styles.stage} data-motion-scene data-started={step >= 0 || undefined} data-career={at} aria-hidden="true">
        <span className={styles.sky} data-tone="dusk" />
        <span className={styles.juggler}>
          <img src="/images/corp/ceo-show/ceo-juggle.webp" alt="" width={1024} height={1024} decoding="async" draggable={false} />
        </span>
        <span className={styles.jobs}>
          {JOBS.map((job, i) => (
            <span
              key={job.label}
              className={styles.job}
              data-win={i === WINNER || undefined}
              style={{ '--x': `${job.x}%`, '--y': `${job.y}%`, '--i': i } as Style}
            >
              {job.label}
              <em>{i === WINNER && at >= 3 ? '되는 거!' : '₩0'}</em>
            </span>
          ))}
        </span>
        <span className={styles.poke}>콕!</span>
        <span className={styles.ability}>능력자인가?</span>
        <span className={styles.nope}>아니.</span>
        <span className={styles.rooftop}>
          <img src="/images/corp/ceo-show/ceo-rooftop.webp" alt="" width={1600} height={900} decoding="async" draggable={false} />
          <span className={styles.roofSmoke}><i /><i /><i /></span>
          <span className={styles.tired}>피로도 MAX</span>
        </span>
        <span className={styles.subtitle} key={at}>{CAREER_LINES[at]}</span>
      </div>
      <span className={styles.note}>능력자라서가 아니라, 하나만 해서는 안 돼서. 그래서 오늘도 찔러보는 중.</span>
      {quiet ? null : <Replay onClick={replay} label="경력 장면 다시 보기" />}
    </div>
  );
}
