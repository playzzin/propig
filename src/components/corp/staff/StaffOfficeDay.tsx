'use client';

import { Camera, Pause, Play } from 'lucide-react';
import { memo, useEffect, useRef, useState, type CSSProperties, type KeyboardEvent } from 'react';
import { TypeLine, useQuietMotion, useScene } from '../motion/Motion';
import { SITE_MODE_NAMES } from '@/constants/siteHome';
import common from '../StaffGddooniExperience.module.css';
import { StaffSprite, itemSrc, useStaffMobile, useStaffPreload } from './StaffSprite';
import styles from './StaffOfficeDay.module.css';

const DAY = [
  {
    id: 'meeting', time: '09:00', title: '전체 회의', tag: '출석률 100%', host: 'hello', ms: 2380,
    line: '참석자 101명, 발언자 1명. 노트북 100대가 전부 고개를 끄덕입니다.',
  },
  {
    id: 'lunch', time: '12:00', title: '점심시간', tag: '식비 절감 99%', host: 'eat', ms: 2150,
    line: '구내식당 좌석 100석 예약 완료. 실제로 먹는 입은 하나, 메뉴는 컵라면.',
  },
  {
    id: 'approve', time: '15:00', title: '결재 지옥', tag: '쉴 틈 없는 도장', host: 'stamp', ms: 2000,
    line: 'AI 팀장 100명이 올린 결재를 사람 한 명이 찍습니다. 팔이 여러 개로 보이면 정상입니다.',
  },
  {
    id: 'night', time: '23:00', title: '퇴근', tag: 'AI는 야근 수당 없음', host: 'leave', ms: 2600,
    line: '사람은 불을 끄고 퇴근합니다. 모니터 속 분신들은… 아직 일하는 중입니다.',
  },
] as const;
type Scene = (typeof DAY)[number]['id'];
const STEP_MS = 250;
const END = 24;
const ROWS = 5;
const FLIGHT = 4;
const RETURNED = { at: 7, col: 13, row: 3 };
const PAPERS = [
  { at: 1, col: 6, row: 2 }, { at: 3, col: 17, row: 4 }, { at: 5, col: 10, row: 0 },
  RETURNED, { at: 10, col: 4, row: 3 }, { at: 12, col: 18, row: 1 },
  { at: 15, col: 9, row: 4 }, { at: 17, col: 15, row: 2 }, { at: 19, col: 2, row: 1 },
];

function OfficeWindows({ time }: { time: string }) {
  const angle = (parseInt(time, 10) % 12) * 30;
  return (
    <div className={styles.wall}>
      <div className={styles.sky}>
        <span className={styles.orb} />
        <span className={styles.city} />
        {Array.from({ length: 8 }, (_, i) => (
          <i key={i} className={styles.pane} style={{ '--delay': `${640 + i * 240}ms` } as CSSProperties} />
        ))}
      </div>
      <span className={styles.clock} style={{ '--hour': `${angle}deg` } as CSSProperties}>
        <i /><i />
      </span>
    </div>
  );
}

function FrontDesk({ scene, play, gone }: { scene: (typeof DAY)[number]; play: boolean; gone: boolean }) {
  return (
    <div className={styles.booth}>
      <figure className={styles.photo}>
        <img src={`/images/corp/staff/gddooni/staff-${scene.id}.webp`} width={240} height={180} alt="" loading="lazy" />
        <figcaption><Camera size={13} /> 증거 사진 · {scene.time}</figcaption>
      </figure>
      <div className={styles.title}>
        <strong>{scene.title}</strong>
        <b>{scene.tag}</b>
      </div>
      <div className={styles.host}>
        {!gone && <div className={styles.actor}>
          <StaffSprite src={scene.host} repeat={scene.id !== 'night'} play={play} size="100%" ms={scene.ms} flip={scene.id === 'night'} />
        </div>}
        <span>{gone ? '퇴근 완료' : '사람 1명'}</span>
      </div>
    </div>
  );
}

// 한 번에 두 열, 휴대폰은 한 열만 스트립으로 교체한다. 나머지 좌석은 다시 그리지 않는다.
const DeskColumn = memo(function DeskColumn({ scene, delay, active, returned, sender, play }: {
  scene: Scene; delay: number; active: boolean; returned: boolean; sender: number; play: boolean;
}) {
  const sprite = scene === 'meeting' ? 'nod' : scene === 'night' ? 'overtime' : 'sit';
  return (
    <div className={styles.column} data-wave={scene === 'meeting' && active || undefined}
      style={{ '--delay': `${delay}ms` } as CSSProperties}>
      {Array.from({ length: ROWS }, (_, row) => {
        const crying = returned && row === RETURNED.row;
        return (
          <div key={row} className={styles.seat} data-cry={crying || undefined}>
            {scene === 'lunch' && <i className={styles.battery} />}
            <StaffSprite src={crying ? 'cry' : sprite} play={play && (active || crying || sender === row)}
              size="var(--person)" ms={scene === 'meeting' ? 500 : 880 + row * 55} />
            {scene === 'lunch' && <b className={styles.reserved}>예약</b>}
            {crying && <b className={styles.redStamp}>반려</b>}
          </div>
        );
      })}
    </div>
  );
});

function Paperwork({ tick, columns }: { tick: number; columns: number }) {
  const stack = PAPERS.filter(paper => paper !== RETURNED && paper.at + FLIGHT <= tick);
  return (
    <>
      <div className={styles.pile}>{stack.map((paper, i) => (
        <i key={paper.at} style={{ '--sheet': i, transform: `rotate(${i % 2 ? 3 : -3}deg)` } as CSSProperties} />
      ))}</div>
      {PAPERS.map(paper => {
        const rejected = paper === RETURNED;
        const elapsed = tick - paper.at;
        if (elapsed < 0 || elapsed >= (rejected ? 2 : 1) * FLIGHT) return null;
        const col = Math.floor(paper.col * columns / 20);
        return (
          <span key={paper.at} data-reject={rejected || undefined} className={styles.flight} style={{
            '--x': `${(col + .5) * 100 / columns}%`, '--y': `${(paper.row + .5) * 100 / ROWS}%`,
            '--duration': `${FLIGHT * STEP_MS}ms`,
          } as CSSProperties}>
            <span>
              <img loading="lazy" decoding="async" src={itemSrc('paper')} width={42} height={42} alt="" />
              {rejected && <b className={styles.redStamp}>반려</b>}
            </span>
          </span>
        );
      })}
    </>
  );
}

function Seats({ scene, tick, mobile, play }: { scene: Scene; tick: number; mobile: boolean; play: boolean }) {
  const stride = mobile ? 2 : 1;
  const columns = 20 / stride;
  const returned = scene === 'approve' && tick >= RETURNED.at + 2 * FLIGHT;
  const sent = scene === 'approve' ? PAPERS.find(paper => tick >= paper.at && tick < paper.at + 2) : null;
  return (
    <div className={styles.desks}>
      {Array.from({ length: columns }, (_, col) => {
        const start = col * stride;
        const wave = scene === 'meeting' && tick >= start && tick < start + 2;
        const night = scene === 'night' && col % 10 === (Math.floor(tick / 5) * 7) % 10;
        return (
          <DeskColumn key={col} scene={scene} play={play} delay={start * STEP_MS} active={wave || night}
            sender={sent && Math.floor(sent.col / stride) === col ? sent.row : -1}
            returned={returned && Math.floor(RETURNED.col / stride) === col} />
        );
      })}
      {scene === 'approve' && <Paperwork tick={tick} columns={columns} />}
    </div>
  );
}

function statusText(scene: Scene, tick: number) {
  if (scene === 'meeting') return `끄덕임 누적 ${Math.min(100, tick * 5)}회`;
  if (scene === 'lunch') return 'AI는 충전 중';
  if (scene === 'night') return '야근 중 100명';
  return tick >= RETURNED.at + FLIGHT ? '반려 1건' : '결재 진행 중';
}

export function StaffOfficeDay() {
  const { ref, visible } = useScene<HTMLDivElement>();
  useStaffPreload(ref, 'nod', 'hello', 'eat', 'sit', 'stamp', 'cry', 'leave', 'overtime');
  const quiet = useQuietMotion();
  const mobile = useStaffMobile();
  const tabs = useRef<(HTMLButtonElement | null)[]>([]);
  const [auto, setAuto] = useState<boolean>();
  const [{ index, tick, take }, setTime] = useState({ index: 0, tick: 0, take: 0 });
  const automatic = auto ?? !quiet;
  const running = automatic && visible;
  const play = running && !quiet;
  const scene = DAY[index];
  const still = quiet || tick === END;
  const step = still ? END : tick;

  useEffect(() => {
    if (!running) return;
    const interval = window.setInterval(() => {
      setTime(current => quiet || current.tick + 1 >= END
        ? { index: (current.index + 1) % DAY.length, tick: 0, take: current.take + 1 }
        : { ...current, tick: current.tick + 1 });
    }, quiet ? STEP_MS * END : STEP_MS);
    return () => window.clearInterval(interval);
  }, [running, quiet, take]);

  // 멈춘 채 다른 시간을 고르면 그 장면의 결과를 보여 주고, 다시 재생할 때 처음부터 시작한다.
  const select = (next: number) => setTime(current => ({ index: next, tick: automatic ? 0 : END, take: current.take + 1 }));
  const toggle = () => {
    if (tick === END) setTime(current => ({ ...current, tick: 0 }));
    setAuto(!automatic);
  };
  const moveTab = (event: KeyboardEvent<HTMLButtonElement>, from: number) => {
    const next = { ArrowRight: (from + 1) % DAY.length, ArrowLeft: (from + DAY.length - 1) % DAY.length,
      Home: 0, End: DAY.length - 1 }[event.key];
    if (next === undefined) return;
    event.preventDefault();
    tabs.current[next]?.focus();
    select(next);
  };
  const pauseLabel = automatic ? '일시정지' : '자동 재생';
  return (
    <section className={styles.day} id="staff-day" tabIndex={-1} aria-labelledby="staff-day-title">
      <header className={common.sectionHead}>
        <p>A DAY AT {SITE_MODE_NAMES.corp}</p>
        <h2 id="staff-day-title">직원 101명의 하루 (실제 사람 1명 기준)</h2>
      </header>
      <div ref={ref} className={styles.stage} data-scene={scene.id} data-still={still || undefined}
        data-motion-paused={!play ? '' : undefined}>
        <div className={styles.controls}>
          <div role="tablist" aria-label={`${SITE_MODE_NAMES.corp} 시간대`} className={styles.tabs}>
            {DAY.map((item, i) => (
              <button type="button" role="tab" id={`office-tab-${item.id}`} key={item.id}
                ref={node => { tabs.current[i] = node; }} aria-controls="office-scene"
                aria-selected={i === index} aria-label={`${item.time} ${item.title}`} tabIndex={i === index ? 0 : -1}
                onClick={() => select(i)} onKeyDown={event => moveTab(event, i)}>
                {item.time} <span>{item.title}</span>
                {i === index && !quiet && <i key={take} aria-hidden="true" style={{ animationDuration: `${END * STEP_MS}ms` }} />}
              </button>
            ))}
          </div>
          <button type="button" className={styles.play} onClick={toggle} aria-label={pauseLabel}>
            {automatic ? <Pause size={17} aria-hidden="true" /> : <Play size={17} aria-hidden="true" />}
            <span>{pauseLabel}</span>
          </button>
        </div>
        <div role="tabpanel" id="office-scene" aria-labelledby={`office-tab-${scene.id}`}>
          <div key={take} className={styles.room} aria-hidden="true">
            <OfficeWindows time={scene.time} />
            <FrontDesk scene={scene} play={play} gone={scene.id === 'night' && step >= 10} />
            <div className={styles.board}>
              <span>AI 팀장 100명{mobile && <small> · 50석 외 50명</small>}</span>
              <strong>{statusText(scene.id, step)}</strong>
            </div>
            <Seats scene={scene.id} tick={step} mobile={mobile} play={play} />
          </div>
          <div className={styles.caption} aria-live="polite" aria-atomic="true">
            <span className={styles.sr}>{scene.time} {scene.title}, {scene.tag}. {scene.line}</span>
            <div aria-hidden="true">
              {DAY.map(item => <span key={item.id} className={styles.reserve}>{item.line}</span>)}
              {play ? <TypeLine key={take} text={scene.line} /> : <span>{scene.line}</span>}
            </div>
          </div>
          <span aria-live="polite" className={styles.sr}>
            {scene.id === 'meeting' && step >= 20 && '끄덕임 누적 100회'}
            {scene.id === 'approve' && step >= RETURNED.at + 2 * FLIGHT && '서류 한 장이 반려되어 분신에게 돌아갔습니다.'}
          </span>
        </div>
      </div>
    </section>
  );
}
