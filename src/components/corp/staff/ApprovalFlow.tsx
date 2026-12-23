'use client';

import { ChevronRight, Send, Stamp } from 'lucide-react';
import { useCallback, useEffect, useRef, useState } from 'react';
import { useQuietMotion, useScene } from '../motion/Motion';
import { CEO, DIVISIONS, GENERAL_MANAGER, type Person } from '../staffDirectory';
import common from '../StaffGddooniExperience.module.css';
import { C_SUITE, Face, TEAM_PEOPLE, type Style } from './StaffShared';
import { itemSrc, StaffSprite, useStaffDelay, useStaffPreload } from './StaffSprite';
import styles from './ApprovalFlow.module.css';

type Flight = { id: number; style: Style };

function BusinessCard({ person, pending }: { person: Person; pending: boolean }) {
  const human = person.id === CEO.id;
  return (
    <article className={styles.card} style={{ '--accent': person.accent } as Style}>
      <header className={styles.identity}>
        <Face photoIndex={person.photoIndex} name="" accent={person.accent} className={styles.portrait} />
        <div>
          <p>{person.role} · {person.title}</p>
          <h3>{person.name}</h3>
        </div>
        {human || pending
          ? <span className={styles.authority}>{human ? '최종 결재' : '결재 중…'}</span>
          : <strong className={styles.seal}>결재 완료</strong>}
      </header>
      <p className={styles.bio}>{person.description}</p>
      <ul>{person.responsibilities.map(line => <li key={line}>{line}</li>)}</ul>
      <p className={styles.joke}>{human
        ? '※ 이 회사의 유일한 사람. 월급도 혼자 줍니다.'
        : '※ 그뚠이와 얼굴은 99.9% 일치합니다. 결재권은 그뚠이에게만 있습니다.'}</p>
    </article>
  );
}

function Orbit() {
  const { ref, visible } = useScene<HTMLDivElement>();
  const quiet = useQuietMotion();
  const serial = useRef(0);
  const [selection, setSelection] = useState({ person: CEO, id: 0 });
  const [flights, setFlights] = useState<Flight[]>([]);
  const [impact, setImpact] = useState(0);

  // A motion preference change also completes any sheets already in flight.
  if (quiet && flights.length) setFlights([]);
  if (quiet && impact) setImpact(0);

  const send = useCallback((button: HTMLButtonElement, person?: Person) => {
    const id = ++serial.current;
    if (person) setSelection({ person, id });
    if (quiet || !ref.current) return;

    // Sample the moving portrait once. Both coordinates share the scrollport's origin.
    const face = button.getBoundingClientRect();
    const stage = ref.current.getBoundingClientRect();
    const x = face.left + face.width / 2 - stage.left - stage.width / 2;
    const y = face.top + face.height / 2 - stage.top - stage.height / 2;
    const style = { '--x': `${x}px`, '--y': `${y}px` } as Style;
    setFlights(current => [...current.slice(-2), { id, style }]);
  }, [quiet, ref]);

  useEffect(() => {
    if (!visible || quiet) return;
    const timer = window.setInterval(() => {
      const buttons = ref.current?.querySelectorAll<HTMLButtonElement>('[data-executive]');
      if (buttons?.length) send(buttons[Math.floor(Math.random() * buttons.length)]);
    }, 4000);
    return () => window.clearInterval(timer);
  }, [quiet, ref, send, visible]);

  return (
    <div className={styles.layout}>
      <div className={styles.orbit} ref={ref} data-motion-scene="">
        <button type="button" className={styles.ceo} aria-pressed={selection.person.id === CEO.id}
          onClick={() => setSelection({ person: CEO, id: 0 })}>
          <span key={impact} className={impact ? styles.flinch : undefined}>
            <Face photoIndex={CEO.photoIndex} name="" className={styles.portrait} accent={CEO.accent} />
          </span>
          <b>{CEO.name}<small>CEO · 사람</small></b>
        </button>
        <div className={styles.wheel}>
          {C_SUITE.map((person, index) => (
            <div key={person.id} className={styles.arm}
              style={{ '--angle': `${index * 360 / C_SUITE.length}deg` } as Style}>
              <span className={styles.pivot}>
                <button type="button" className={styles.node} data-executive={person.id}
                  aria-pressed={selection.person.id === person.id}
                  aria-label={`${person.name} ${person.role} 명함 보기 및 결재 요청`}
                  onClick={event => send(event.currentTarget, person)}>
                  <Face photoIndex={person.photoIndex} name="" className={styles.portrait} accent={person.accent} />
                  <b>{person.role}</b>
                </button>
              </span>
            </div>
          ))}
        </div>
        {flights.map(({ id, style }) => (
          <span key={id} className={styles.flight} style={style} aria-hidden="true" onAnimationEnd={event => {
            if (event.target !== event.currentTarget) return;
            setFlights(current => current.filter(sheet => sheet.id !== id));
            setImpact(id);
          }}>
            <i className={styles.sheet} />
          </span>
        ))}
        {impact > 0 && <span key={impact} className={styles.impact} aria-hidden="true">
          <Stamp strokeWidth={2.5} /><b>쾅!</b>
        </span>}
      </div>
      <div aria-live="polite">
        <BusinessCard key={selection.person.id} person={selection.person}
          pending={flights.some(sheet => sheet.id === selection.id)} />
      </div>
    </div>
  );
}

const STATIONS = [
  { label: 'AI 팀장', detail: `${TEAM_PEOPLE.length}명`, person: TEAM_PEOPLE[0].person },
  { label: '본부장', detail: `${DIVISIONS.length}명`, person: DIVISIONS[0].head },
  { label: '총괄본부장', detail: GENERAL_MANAGER.name, person: GENERAL_MANAGER },
  { label: '그뚠이', detail: '(결재)', person: CEO },
];

const DURATIONS = { relay: 900, signing: 2200, returning: 1000, resting: 3000 };
type Phase = keyof typeof DURATIONS | 'ready';
const afterDecision = (ticket: number) => ticket % 11 === 0 ? 'resting' : 'ready';

function ApprovalLine() {
  const { ref, visible } = useScene<HTMLDivElement>();
  const quiet = useQuietMotion();
  useStaffPreload(ref, 'stamp', 'cry');
  const [ticket, setTicket] = useState(0);
  const [phase, setPhase] = useState<Phase>('ready');
  const rejected = ticket > 0 && ticket % 4 === 0;
  const decided = ticket > 0 && phase !== 'relay' && phase !== 'signing';
  const total = decided ? ticket : Math.max(0, ticket - 1);
  const returned = decided && rejected && phase !== 'returning';
  const busy = phase !== 'ready';

  const delay = !busy || (quiet && phase !== 'resting') ? 0 : DURATIONS[phase];
  useStaffDelay(visible && busy, delay, `${ticket}-${phase}`, () => {
    if (phase === 'resting') setPhase('ready');
    else if (!quiet && phase === 'relay') setPhase('signing');
    else if (!quiet && phase === 'signing' && rejected) setPhase('returning');
    else setPhase(afterDecision(ticket));
  });

  const submit = () => {
    if (busy) return;
    const next = ticket + 1;
    setTicket(next);
    setPhase(quiet ? afterDecision(next) : 'relay');
  };
  const message = {
    relay: '팀장부터 총괄본부장까지 확인 중!',
    signing: '사장님이 읽고 있습니다. 한 글자씩…',
    returning: '반려! 서류가 팀장에게 돌아갑니다.',
    resting: '도장 잉크 부족 — 사장님 손목 휴식 중',
    ready: !ticket ? '서류 한 장, 몇 초면 될까요?' : rejected
      ? '반려! 팀장님, 다시 부탁해요.' : '승인! 오늘도 도장 하나로 해냈습니다.',
  }[phase];

  return (
    <div ref={ref} data-motion-scene="" className={styles.line} data-phase={phase}>
      <header className={styles.stats}>
        <h3>오늘 결재 <strong>{total}</strong>건</h3>
        <p>AI 구간 평균 <b>0.3초</b> · 사람 구간 평균 <b>4시간</b></p>
      </header>
      <div className={styles.track} key={ticket} style={{
        '--relay': `${DURATIONS.relay}ms`, '--sign': `${DURATIONS.signing}ms`, '--return': `${DURATIONS.returning}ms`,
      } as Style}>
        <ol aria-label="결재선">
          {STATIONS.map(({ label, detail, person }, index) => (
            <li key={person.id} style={{ '--step': index } as Style}>
              <span className={styles.station} aria-hidden="true">
                {index === 0 && returned
                  ? <StaffSprite src="cry" size="var(--desk)" play={visible && !quiet && !busy} repeat ms={2250} />
                  : person === CEO
                    ? <StaffSprite src="stamp" size="var(--desk)" play={visible && !quiet && phase === 'signing'} ms={1980} />
                    : <Face photoIndex={person.photoIndex} name="" accent={person.accent} className={styles.portrait} />}
                {person !== CEO && <ChevronRight className={styles.arrow} />}
                {ticket > 0 && person !== CEO && <b className={styles.checked}>확인</b>}
                {person === CEO && decided && <b className={styles.verdict} data-red={rejected || undefined}>
                  {rejected ? '반려' : '승인'}
                </b>}
              </span>
              <b>{label}</b>
              <small>{detail}</small>
            </li>
          ))}
        </ol>
        {!decided && <span className={styles.packet} aria-hidden="true"><i className={styles.sheet} /></span>}
        {phase === 'returning' && <span className={styles.ball} aria-hidden="true">
          <img loading="lazy" decoding="async" src={itemSrc('paper')} alt="" width="45" height="45" />
        </span>}
      </div>
      <footer className={styles.controls}>
        <p aria-live="polite" aria-atomic="true">
          {decided && <span className={styles.srOnly}>오늘 결재 {total}건. </span>}
          {message}
        </p>
        <button type="button" aria-disabled={busy} onClick={submit}>
          <Send size={18} aria-hidden="true" /> 결재 올리기
        </button>
      </footer>
    </div>
  );
}

export function ApprovalFlow() {
  return (
    <section className={styles.approval} id="staff-orbit" tabIndex={-1} aria-labelledby="staff-orbit-title">
      <header className={common.sectionHead}>
        <p>ORG CHART · 모든 길은 그뚠이로</p>
        <h2 id="staff-orbit-title">경영진 역할은 {C_SUITE.length + 1}개, 도장은 그뚠이만 찍습니다</h2>
        <span>임원 얼굴을 누르면 명함이 열리고 그뚠이에게 결재 서류가 날아갑니다.</span>
      </header>
      <Orbit />
      <ApprovalLine />
    </section>
  );
}
