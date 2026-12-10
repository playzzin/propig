'use client';

import Link from 'next/link';
import { useCallback, useEffect, useMemo, useRef, useState, type CSSProperties } from 'react';
import styles from './StaffGddooniExperience.module.css';
import {
  CEO,
  CORE_EXECUTIVES,
  DIVISIONS,
  EXECUTIVES,
  GENERAL_MANAGER,
  PROFILE_ATLAS_PATHS,
  SUPPORT_UNITS,
  buildTeamPerson,
  type Division,
  type Person,
} from './staffDirectory';

type Style = CSSProperties & Record<`--${string}`, string | number>;

const img = (name: string) => `/images/corp/staff/gddooni/${name}.webp`;

const DAY = [
  { time: '09:00', title: '전체 회의', image: img('staff-meeting'), line: '참석자 101명, 발언자 1명. 노트북 100대가 전부 고개를 끄덕입니다.', tag: '출석률 100%' },
  { time: '12:00', title: '점심시간', image: img('staff-lunch'), line: '구내식당 좌석 100석 예약 완료. 실제로 먹는 입은 하나, 메뉴는 컵라면.', tag: '식비 절감 99%' },
  { time: '15:00', title: '결재 지옥', image: img('staff-approve'), line: 'AI 팀장 100명이 올린 결재를 사람 한 명이 찍습니다. 팔이 여러 개로 보이면 정상입니다.', tag: '도장 분당 300회' },
  { time: '23:00', title: '퇴근', image: img('staff-night'), line: '사람은 불을 끄고 퇴근합니다. 모니터 속 분신들은… 아직 일하는 중입니다.', tag: 'AI는 야근 수당 없음' },
] as const;

const AWARD_REASONS = [
  '그뚠이 지갑을 끝까지 지켜 냄',
  '회의에서 한 번도 반대하지 않음 (의견이 같아서)',
  '점심을 거르고 일함 (원래 안 먹음)',
  '퇴근 후에도 답장함 (퇴근을 안 함)',
  '결재 서류를 0.3초 만에 올림',
  '사장님 아재개그에 100% 웃어 줌',
  '연차를 한 번도 안 씀 (연차 개념 없음)',
  '사장님과 얼굴이 똑같아서 신뢰감 상승',
];

const C_SUITE: Person[] = [...EXECUTIVES, ...CORE_EXECUTIVES];
const TEAM_PEOPLE = DIVISIONS.flatMap((division) => division.teams.map((team) => ({ division, person: buildTeamPerson(division, team) })));
const MARQUEE_A = [GENERAL_MANAGER, ...C_SUITE, ...DIVISIONS.map((d) => d.head)];
const MARQUEE_B = [...SUPPORT_UNITS.map((u) => u.lead), ...TEAM_PEOPLE.slice(0, 16).map((t) => t.person)];

function Face({ photoIndex, name, size, accent, className }: { photoIndex: number; name: string; size?: number; accent?: string; className?: string }) {
  const atlas = PROFILE_ATLAS_PATHS[Math.floor(photoIndex / 16)] ?? PROFILE_ATLAS_PATHS[0];
  const local = photoIndex % 16;
  return (
    <span
      className={`${styles.face} ${className ?? ''}`}
      style={{ '--col': local % 4, '--row': Math.floor(local / 4), '--accent': accent ?? '#6edfff', ...(size ? { '--size': `${size}px` } : {}) } as Style}
    >
      <img src={atlas} alt={name} loading="lazy" decoding="async" />
    </span>
  );
}

function useInView<T extends HTMLElement>(threshold = 0.2) {
  const ref = useRef<T | null>(null);
  const [inView, setInView] = useState(false);
  useEffect(() => {
    const node = ref.current;
    if (!node) return undefined;
    if (typeof IntersectionObserver === 'undefined') {
      const frame = window.requestAnimationFrame(() => setInView(true));
      return () => window.cancelAnimationFrame(frame);
    }
    const observer = new IntersectionObserver((entries) => {
      if (entries.some((entry) => entry.isIntersecting)) {
        setInView(true);
        observer.disconnect();
      }
    }, { root: node.closest('main'), threshold });
    observer.observe(node);
    return () => observer.disconnect();
  }, [threshold]);
  return [ref, inView] as const;
}

function useCountUp(target: number, run: boolean, duration = 1400) {
  const [value, setValue] = useState(0);
  useEffect(() => {
    if (!run) return undefined;
    const reduced = window.matchMedia('(prefers-reduced-motion: reduce)').matches;
    const start = performance.now();
    let frame = 0;
    const tick = (now: number) => {
      const p = reduced ? 1 : Math.min(1, (now - start) / duration);
      setValue(Math.round(target * (1 - Math.pow(1 - p, 3))));
      if (p < 1) frame = window.requestAnimationFrame(tick);
    };
    frame = window.requestAnimationFrame(tick);
    return () => window.cancelAnimationFrame(frame);
  }, [target, run, duration]);
  return value;
}

/* ── 1. 히어로: 복제 버튼 ── */
function Hero() {
  const [ref, inView] = useInView<HTMLElement>(0.1);
  const [extra, setExtra] = useState(0);
  const [bursts, setBursts] = useState<number[]>([]);
  const humans = useCountUp(1, inView, 600);
  const clones = useCountUp(100, inView);
  const divisions = useCountUp(10, inView, 1000);
  const home = useCountUp(1, inView, 900);

  const press = () => {
    setExtra((value) => value + 1);
    const id = Date.now();
    setBursts((list) => [...list.slice(-3), id]);
    window.setTimeout(() => setBursts((list) => list.filter((item) => item !== id)), 1600);
  };

  return (
    <section ref={ref} className={styles.hero} aria-labelledby="staff-hero-title" data-in={inView || undefined}>
      <div className={styles.heroCopy}>
        <p className={styles.kicker}><span className={styles.blink} aria-hidden="true" />그뚠상사 인사팀 · 극비 문서 공개</p>
        <h1 id="staff-hero-title" className={styles.heroTitle}>
          <span>직원 {101 + extra}명을 공개합니다.</span>
          <span className={styles.glitch} data-text="(알고 보니 전원 그뚠이)">(알고 보니 전원 그뚠이)</span>
        </h1>
        <p className={styles.heroLead}>
          사람 직원은 그뚠이 한 명. 나머지는 그뚠이 얼굴을 한 AI 분신 팀장 100명입니다. 회의도, 점심도, 결재도 같이 하는데… 대화 상대는 늘 자기 자신입니다.
        </p>
        <dl className={styles.counters}>
          <div><dt>사람 직원</dt><dd>{humans}</dd></div>
          <div><dt>AI 분신 팀장</dt><dd>{clones + extra}</dd></div>
          <div><dt>전문 부서</dt><dd>{divisions}</dd></div>
          <div data-hot><dt>오늘 퇴근한 사람</dt><dd>{home}</dd></div>
        </dl>
      </div>
      <div className={styles.heroStage}>
        <div className={styles.heroFrame}>
          <img src={img('staff-clone')} alt="빨간 버튼을 누르자 복제 캡슐에서 그뚠이 분신들이 걸어 나오는 장면" />
          <i className={styles.scan} aria-hidden="true" />
          <span className={styles.heroBadge}>복제 진행 중…</span>
        </div>
        <button type="button" className={styles.cloneButton} onClick={press}>
          <span aria-hidden="true">●</span> 복제 버튼 누르기 <small>{extra > 0 ? `+${extra}명 추가 채용(?)` : '누르면 분신이 늘어납니다'}</small>
        </button>
        {bursts.map((id) => (
          <div key={id} className={styles.burst} aria-hidden="true">
            {Array.from({ length: 10 }, (_, i) => (
              <span key={i} className={styles.burstFace} style={{ '--a': `${i * 36 + (id % 30)}deg`, '--d': `${120 + (i % 3) * 40}px` } as Style}>
                <Face photoIndex={(id + i * 7) % 128} name="" size={44} />
              </span>
            ))}
          </div>
        ))}
      </div>
    </section>
  );
}

/* ── 2. 분신 행렬(마퀴) ── */
function CloneParade() {
  return (
    <section className={styles.parade} aria-label="그뚠이 분신 행렬">
      {[MARQUEE_A, MARQUEE_B].map((row, r) => (
        <div key={r} className={styles.paradeRow} data-dir={r === 0 ? 'left' : 'right'}>
          <div className={styles.paradeTrack}>
            {[...row, ...row].map((person, i) => (
              <span key={`${person.id}-${i}`} className={styles.paradeItem} aria-hidden={i >= row.length || undefined}>
                <Face photoIndex={person.photoIndex} name={person.name} size={58} accent={person.accent} />
                <b>{person.name}</b>
                <small>{person.role}</small>
              </span>
            ))}
          </div>
        </div>
      ))}
    </section>
  );
}

/* ── 3. 조직도 궤도: CEO 중심 ── */
function Orbit() {
  const [selected, setSelected] = useState<Person>(CEO);
  const [paused, setPaused] = useState(false);
  return (
    <section className={styles.orbitSection} aria-labelledby="staff-orbit-title">
      <header className={styles.sectionHead}>
        <p>ORG CHART · 모든 길은 그뚠이로</p>
        <h2 id="staff-orbit-title">경영진 9명이 그뚠이 주위를 돕니다</h2>
        <span>얼굴을 누르면 명함이 나와요. 명함도 사실 다 그뚠이 얼굴입니다.</span>
      </header>
      <div className={styles.orbitLayout}>
        <div className={styles.orbit} data-paused={paused || undefined} onMouseEnter={() => setPaused(true)} onMouseLeave={() => setPaused(false)}>
          <i className={styles.orbitRing} aria-hidden="true" />
          <i className={styles.orbitRing} data-ring="2" aria-hidden="true" />
          <button type="button" className={styles.orbitCenter} onClick={() => setSelected(CEO)} aria-pressed={selected.id === CEO.id}>
            <Face photoIndex={CEO.photoIndex} name={CEO.name} size={120} accent={CEO.accent} />
            <b>{CEO.name}</b><small>HUMAN · CEO (진짜 사람)</small>
          </button>
          <div className={styles.orbitSpin}>
            {C_SUITE.map((person, i) => (
              <button
                key={person.id}
                type="button"
                className={styles.orbitNode}
                style={{ '--i': i, '--n': C_SUITE.length } as Style}
                onClick={() => setSelected(person)}
                aria-pressed={selected.id === person.id}
              >
                <span className={styles.orbitNodeInner}>
                  <Face photoIndex={person.photoIndex} name={person.name} size={64} accent={person.accent} />
                  <b>{person.role}</b>
                </span>
              </button>
            ))}
          </div>
        </div>
        <article key={selected.id} className={styles.card} style={{ '--accent': selected.accent } as Style} aria-live="polite">
          <Face photoIndex={selected.photoIndex} name={selected.name} size={96} accent={selected.accent} />
          <div>
            <p className={styles.cardRole}>{selected.role} · {selected.title}</p>
            <h3>{selected.name}</h3>
            <p>{selected.description}</p>
            <ul>{selected.responsibilities.map((line) => <li key={line}>{line}</li>)}</ul>
            <p className={styles.cardJoke}>{selected.id === CEO.id ? '※ 이 회사의 유일한 사람. 월급도 혼자 줍니다.' : '※ 실제 얼굴: 그뚠이와 99.9% 일치. 결재권: 없음 (그뚠이에게 있음).'}</p>
          </div>
        </article>
      </div>
      <p className={styles.chain}>
        <span>AI 팀장 100명</span><i aria-hidden="true" />
        <span>본부장 10명</span><i aria-hidden="true" />
        <span>{GENERAL_MANAGER.name} 총괄본부장</span><i aria-hidden="true" />
        <span data-hot>그뚠이 (결재)</span>
      </p>
    </section>
  );
}

/* ── 4. 그뚠이의 하루 ── */
function DayTimeline() {
  return (
    <section className={styles.day} aria-labelledby="staff-day-title">
      <header className={styles.sectionHead}>
        <p>A DAY AT 그뚠상사</p>
        <h2 id="staff-day-title">직원 101명의 하루 (실제 사람 1명 기준)</h2>
      </header>
      <ol className={styles.dayList}>
        {DAY.map((item, i) => <DayCard key={item.time} item={item} index={i} />)}
      </ol>
    </section>
  );
}

function DayCard({ item, index }: { item: (typeof DAY)[number]; index: number }) {
  const [ref, inView] = useInView<HTMLLIElement>(0.25);
  return (
    <li ref={ref} className={styles.dayItem} data-in={inView || undefined} data-side={index % 2 === 0 ? 'left' : 'right'}>
      <span className={styles.dayTime}>{item.time}</span>
      <figure className={styles.dayFigure}>
        <img src={item.image} alt={`${item.time} ${item.title}`} loading="lazy" />
        <span className={styles.dayTag}>{item.tag}</span>
      </figure>
      <div className={styles.dayCopy}>
        <h3>{item.title}</h3>
        <p>{item.line}</p>
      </div>
    </li>
  );
}

/* ── 5. 아침 점호: AI 팀장 100명 ── */
function RollCall() {
  const [ref, inView] = useInView<HTMLElement>(0.1);
  const [filter, setFilter] = useState<string>('all');
  const [active, setActive] = useState<{ division: Division; person: Person } | null>(null);
  const [calling, setCalling] = useState(-1);
  const timer = useRef<number | undefined>(undefined);
  const dossierRef = useRef<HTMLDialogElement>(null);
  const openerRef = useRef<HTMLButtonElement>(null);

  useEffect(() => () => window.clearInterval(timer.current), []);
  useEffect(() => {
    const dossier = dossierRef.current;
    if (active && dossier && !dossier.open) dossier.showModal();
  }, [active]);

  const closeDossier = () => {
    dossierRef.current?.close();
    setActive(null);
    openerRef.current?.focus({ preventScroll: true });
  };

  const selectDivision = (next: string) => {
    window.clearInterval(timer.current);
    setFilter(next);
    setCalling(-1);
  };

  const list = useMemo(() => TEAM_PEOPLE.filter((item) => filter === 'all' || item.division.id === filter), [filter]);
  const callRoll = () => {
    window.clearInterval(timer.current);
    let i = 0;
    setCalling(0);
    timer.current = window.setInterval(() => {
      i += 1;
      if (i >= list.length) {
        window.clearInterval(timer.current);
        setCalling(-2);
        return;
      }
      setCalling(i);
    }, list.length > 20 ? 45 : 160);
  };
  const callingName = calling >= 0 ? list[calling]?.person.name : null;

  return (
    <section ref={ref} className={styles.roll} aria-labelledby="staff-roll-title" data-in={inView || undefined}>
      <header className={styles.sectionHead}>
        <p>MORNING ROLL CALL</p>
        <h2 id="staff-roll-title">아침 점호 · AI 팀장 {TEAM_PEOPLE.length}명</h2>
        <span>얼굴을 누르면 인사기록카드가 열립니다. 지각자는 0명 (AI라서).</span>
      </header>
      <div className={styles.rollBar}>
        <div className={styles.chips} role="group" aria-label="부서 필터">
          <button type="button" aria-pressed={filter === 'all'} onClick={() => selectDivision('all')}>전체</button>
          {DIVISIONS.map((division) => (
            <button key={division.id} type="button" aria-pressed={filter === division.id} style={{ '--accent': division.accent } as Style} onClick={() => selectDivision(division.id)}>
              {division.label}
            </button>
          ))}
        </div>
        <button type="button" className={styles.rollButton} onClick={callRoll} disabled={calling >= 0}>
          📣 {calling >= 0 ? `${callingName}!` : calling === -2 ? `출석 ${list.length}/${list.length} 완료! 다시 부르기` : '점호 시작'}
        </button>
      </div>
      <ul className={styles.rollGrid}>
        {list.map((item, i) => (
          <li key={item.person.id} style={{ '--i': i % 40, '--accent': item.division.accent } as Style} data-calling={calling === i || undefined} data-called={(calling === -2 || (calling >= 0 && i < calling)) || undefined}>
            <button
              type="button"
              onClick={(event) => { openerRef.current = event.currentTarget; setActive(item); }}
              aria-label={`${item.person.name} · ${item.person.role}`}>
              <Face photoIndex={item.person.photoIndex} name={item.person.name} accent={item.division.accent} />
              <b>{item.person.name}</b>
              <small>{item.person.role}</small>
            </button>
            {calling === i ? <span className={styles.rollBubble} aria-hidden="true">네!</span> : null}
          </li>
        ))}
      </ul>
      {active ? (
        <dialog
          ref={dossierRef}
          className={styles.dossierBackdrop}
          aria-labelledby="dossier-title"
          onCancel={(event) => { event.preventDefault(); closeDossier(); }}
          onClick={(event) => { if (event.target === event.currentTarget) closeDossier(); }}
        >
          <div className={styles.dossier} style={{ '--accent': active.division.accent } as Style}>
            <span className={styles.dossierStamp} aria-hidden="true">AI 분신</span>
            <Face photoIndex={active.person.photoIndex} name={active.person.name} size={120} accent={active.division.accent} />
            <div>
              <p className={styles.cardRole}>인사기록카드 · {active.division.label}</p>
              <h3 id="dossier-title">{active.person.name}</h3>
              <dl>
                <div><dt>소속</dt><dd>{active.division.label} · {active.person.role}</dd></div>
                <div><dt>직책</dt><dd>팀장 (부하 직원 0명)</dd></div>
                <div><dt>입사</dt><dd>복제 버튼 누른 날</dd></div>
                <div><dt>특이사항</dt><dd>사장님과 얼굴이 같음</dd></div>
              </dl>
              <ul>{active.person.responsibilities.map((line) => <li key={line}>{line}</li>)}</ul>
              <button type="button" onClick={closeDossier}>닫기</button>
            </div>
          </div>
        </dialog>
      ) : null}
    </section>
  );
}

/* ── 6. 10개 부서 카드(뒤집기) ── */
function Divisions() {
  const [flipped, setFlipped] = useState<string | null>(null);
  return (
    <section className={styles.divisions} aria-labelledby="staff-div-title">
      <header className={styles.sectionHead}>
        <p>10 DIVISIONS</p>
        <h2 id="staff-div-title">부서는 10개, 부서장 얼굴은 1개</h2>
        <span>카드를 누르면 뒤집혀서 팀 10개가 나와요.</span>
      </header>
      <ul className={styles.divGrid}>
        {DIVISIONS.map((division, i) => {
          const Icon = division.icon;
          const isFlipped = flipped === division.id;
          return (
            <li key={division.id} style={{ '--accent': division.accent, '--strong': division.accentStrong, '--i': i } as Style}>
              <button type="button" className={styles.divCard} data-flipped={isFlipped || undefined} aria-pressed={isFlipped} onClick={() => setFlipped(isFlipped ? null : division.id)}>
                <span className={styles.divFront}>
                  <span className={styles.divIcon}><Icon size={20} aria-hidden="true" /></span>
                  <Face photoIndex={division.head.photoIndex} name={division.head.name} size={78} accent={division.accent} />
                  <b>{division.label}</b>
                  <small>{division.head.name} 본부장 · 팀 {division.teams.length}개</small>
                </span>
                <span className={styles.divBack}>
                  <b>{division.label} 팀 목록</b>
                  <span className={styles.divTeams}>{division.teams.map((team) => <span key={team.name}>{team.name}</span>)}</span>
                  <small>전원 그뚠이 얼굴 · 회식은 1인분</small>
                </span>
              </button>
            </li>
          );
        })}
      </ul>
    </section>
  );
}

/* ── 7. 이달의 사원 뽑기 ── */
function EmployeeOfMonth() {
  const pool = useMemo(() => [...C_SUITE, ...DIVISIONS.map((d) => d.head), ...SUPPORT_UNITS.map((u) => u.lead), ...TEAM_PEOPLE.map((t) => t.person)], []);
  const [index, setIndex] = useState(0);
  const [phase, setPhase] = useState<'idle' | 'spin' | 'done'>('idle');
  const [reason, setReason] = useState(AWARD_REASONS[0]);
  const timers = useRef<number[]>([]);
  useEffect(() => () => timers.current.forEach((id) => window.clearTimeout(id)), []);

  const draw = useCallback(() => {
    timers.current.forEach((id) => window.clearTimeout(id));
    const reduced = window.matchMedia('(prefers-reduced-motion: reduce)').matches;
    const final = Math.floor(Math.random() * pool.length);
    const steps = reduced ? 1 : 22;
    setPhase('spin');
    timers.current = Array.from({ length: steps }, (_, s) => {
      const delay = reduced ? 0 : Math.round(40 + s * s * 2.4 + s * 18);
      return window.setTimeout(() => {
        if (s === steps - 1) {
          setIndex(final);
          setReason(AWARD_REASONS[Math.floor(Math.random() * AWARD_REASONS.length)] ?? AWARD_REASONS[0]);
          setPhase('done');
        } else {
          setIndex(Math.floor(Math.random() * pool.length));
        }
      }, delay + s * 20);
    });
  }, [pool.length]);

  const winner = pool[index] ?? CEO;
  return (
    <section className={styles.award} aria-labelledby="staff-award-title" data-phase={phase}>
      <figure className={styles.awardFigure}>
        <img src={img('staff-award')} alt="그뚠이가 정장 입은 그뚠이 분신에게 트로피를 주며 함께 우는 장면" loading="lazy" />
      </figure>
      <div className={styles.awardBody}>
        <header className={styles.sectionHead}>
          <p>EMPLOYEE OF THE MONTH</p>
          <h2 id="staff-award-title">이달의 사원 뽑기</h2>
          <span>후보 {pool.length}명. 누가 뽑혀도 수상 소감은 “사장님 감사합니다(본인)”.</span>
        </header>
        <div className={styles.awardSlot}>
          <Face key={phase === 'done' ? `w-${index}` : undefined} photoIndex={winner.photoIndex} name={winner.name} size={128} accent={winner.accent} className={phase === 'done' ? styles.winner : undefined} />
          <div aria-live="polite">
            {phase === 'idle' ? <p>버튼을 누르면 룰렛처럼 얼굴이 돌아갑니다.</p> : null}
            {phase === 'spin' ? <p className={styles.spinning}>두구두구… {winner.name}?</p> : null}
            {phase === 'done' ? (
              <div className={styles.certificate}>
                <span>🏆 이달의 사원</span>
                <strong>{winner.name}</strong>
                <small>{winner.role}</small>
                <p>수상 사유: {reason}</p>
              </div>
            ) : null}
          </div>
        </div>
        <button type="button" className={styles.awardButton} onClick={draw} disabled={phase === 'spin'}>
          {phase === 'done' ? '다시 뽑기 (공정성 0%)' : '이달의 사원 뽑기'}
        </button>
      </div>
    </section>
  );
}

/* ── 8. 전략 지원 조직 메모 ── */
function SupportNotes() {
  return (
    <section className={styles.support} aria-labelledby="staff-support-title">
      <header className={styles.sectionHead}>
        <p>STRATEGIC SUPPORT</p>
        <h2 id="staff-support-title">전략 지원 조직 · 모니터 옆 포스트잇</h2>
      </header>
      <ul className={styles.notes}>
        {SUPPORT_UNITS.map((unit, i) => {
          const Icon = unit.icon;
          return (
            <li key={unit.id} style={{ '--accent': unit.accent, '--rot': `${[-3, 2, -1.5, 3, -2][i % 5]}deg`, '--i': i } as Style}>
              <span className={styles.noteIcon}><Icon size={18} aria-hidden="true" /></span>
              <b>{unit.label}</b>
              <small>{unit.lead.name} · {unit.executive} 직속</small>
              <p>{unit.mission}</p>
            </li>
          );
        })}
      </ul>
    </section>
  );
}

export function StaffGddooniExperience() {
  return (
    <main id="content-area" className={styles.page} aria-labelledby="staff-hero-title">
      <div className={styles.inner}>
        <Hero />
        <CloneParade />
        <Orbit />
        <DayTimeline />
        <RollCall />
        <Divisions />
        <EmployeeOfMonth />
        <SupportNotes />
        <section className={styles.closing} aria-labelledby="staff-closing-title">
          <h2 id="staff-closing-title">그래도… 진짜 사람 동료는 구합니다.</h2>
          <p>AI 분신 100명과 일하는 건 편하지만, 같이 라면 먹을 사람이 없습니다. 사람 직원 2호를 모십니다.</p>
          <Link href="/corp/careers/jobs" className={styles.closingCta}>구인 게시판 보러 가기 →</Link>
          <small>※ 이 페이지의 조직은 AI 에이전트 운영 구조를 그뚠이식으로 표현한 연출입니다. 실제 사람 직원 수와 다를 수 있습니다(1명).</small>
        </section>
      </div>
    </main>
  );
}
