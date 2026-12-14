import { Armchair, ArrowDown } from 'lucide-react';
import Link from 'next/link';
import { useRef, useState } from 'react';
import { RollingNumber, useQuietMotion, useScene } from '../motion/Motion';
import { DIVISIONS, GENERAL_MANAGER, SUPPORT_UNITS } from '../staffDirectory';
import { C_SUITE, Face, TEAM_PEOPLE, img, type Style } from './StaffShared';
import { StaffSprite, useStaffDelay, useStaffPreload } from './StaffSprite';
import styles from '../StaffGddooniExperience.module.css';

const MARQUEE_A = [GENERAL_MANAGER, ...C_SUITE, ...DIVISIONS.map((d) => d.head)];
const MARQUEE_B = [...SUPPORT_UNITS.map((u) => u.lead), ...TEAM_PEOPLE.slice(0, 16).map((t) => t.person)];

export function Hero() {
  const { ref, seen: inView, visible } = useScene<HTMLElement>(0.1);
  useStaffPreload(ref, 'commute');
  const [extra, setExtra] = useState(0);
  const [bursts, setBursts] = useState<number[]>([]);
  const [overheated, setOverheated] = useState(false);
  const presses = useRef<number[]>([]);
  const serial = useRef(0);
  const quiet = useQuietMotion();
  useStaffDelay(overheated && visible, 3000, 'overheat', () => setOverheated(false));

  const press = () => {
    if (overheated) return;
    const now = performance.now();
    presses.current = [...presses.current.filter(time => now - time < 4000), now];
    if (presses.current.length >= 10) {
      presses.current = [];
      setOverheated(true);
    }
    setExtra(value => value + 1);
    if (!quiet) {
      const id = ++serial.current;
      setBursts(list => [...list.slice(-2), id]);
    }
  };

  return (
    <section ref={ref} data-hot={overheated || undefined} className={styles.hero} aria-labelledby="staff-hero-title" data-in={inView || undefined}>
      <link rel="preload" as="image" href={img('motion/commute')} media="(prefers-reduced-motion: no-preference)" />
      <div className={styles.heroCopy}>
        <p className={styles.kicker}><span className={styles.blink} aria-hidden="true" />그뚠상사 인사팀 · 극비 문서 공개</p>
        <h1 id="staff-hero-title" className={styles.heroTitle}>
          <span>직원 {101 + extra}명을 공개합니다.</span>
          <span className={styles.glitch} data-text="(알고 보니 전원 그뚠이)">(알고 보니 전원 그뚠이)</span>
        </h1>
        <p className={styles.heroLead}>
          사람 직원은 그뚠이 한 명. 나머지는 그뚠이 얼굴을 한 AI 분신 팀장 100명입니다. 회의도, 점심도, 결재도 같이 하는데… 대화 상대는 늘 자기 자신입니다.
        </p>
        <a href="#staff-directory" className={styles.directoryLink} aria-controls="staff-directory">
          부서별 직원 찾기 <ArrowDown size={18} aria-hidden="true" />
        </a>
        <dl className={styles.counters}>
          <div><dt>사람 직원</dt><dd><RollingNumber value={1} /></dd></div>
          <div><dt>AI 분신 팀장</dt><dd><RollingNumber value={100 + extra} /></dd></div>
          <div><dt>전문 부서</dt><dd><RollingNumber value={10} /></dd></div>
          <div data-hot><dt>오늘 퇴근한 사람</dt><dd><RollingNumber value={1} /></dd></div>
        </dl>
      </div>
      <div className={styles.heroStage}>
        <div className={styles.heroFrame} data-motion-scene>
          <img src={img('staff-clone')} fetchPriority="high" alt="빨간 버튼을 누르자 복제 캡슐에서 그뚠이 분신들이 걸어 나오는 장면" />
          <i className={styles.scan} aria-hidden="true" />
          <span className={styles.heroBadge} role="status">{overheated ? '복제기 과열! 사람은 여전히 1명' : '복제 진행 중…'}</span>
          {extra > 0 && !quiet && <span key={extra} className={styles.steam} aria-hidden="true"><i /><i /><i /></span>}
        </div>
        <button type="button" className={styles.cloneButton} onClick={press} aria-disabled={overheated}>
          <span aria-hidden="true">●</span> 복제 버튼 누르기 <small>{extra > 0 ? `+${extra}명 추가 채용(?)` : '누르면 분신이 늘어납니다'}</small>
        </button>
        {bursts.map((id) => (
          <div key={id} className={styles.burst} aria-hidden="true">
            <span className={styles.newHire} onAnimationEnd={event => {
              if (event.target === event.currentTarget) setBursts(list => list.filter(item => item !== id));
            }}>
              <StaffSprite src="commute" play={visible} size={84} />
            </span>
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
export function CloneParade() {
  return (
    <section className={styles.parade} aria-label="그뚠이 분신 행렬">
      {[MARQUEE_A, MARQUEE_B].map((row, r) => (
        <div key={r} className={styles.paradeRow} data-motion-scene data-dir={r === 0 ? 'left' : 'right'}>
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
export function SupportNotes() {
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
export function Closing() {
  return (
    <section className={styles.closing} aria-labelledby="staff-closing-title">
      <div aria-hidden="true" className={styles.spot}>
        {C_SUITE.slice(0, 4).map((person, i) => (
          <Face key={person.id} photoIndex={person.photoIndex} name="" size={48} className={styles.onlooker} accent={i < 2 ? '#6edfff' : '#ff6fae'} />
        ))}
        <div className={styles.vacancy}><Armchair size={62} strokeWidth={1.6} /><b>진짜 사람</b></div>
      </div>
      <h2 id="staff-closing-title">그래도… 진짜 사람 동료는 구합니다.</h2>
      <p>AI 분신 100명과 일하는 건 편하지만, 같이 라면 먹을 사람이 없습니다. 사람 직원 2호를 모십니다.</p>
      <Link href="/corp/careers/jobs" className={styles.closingCta}>구인 게시판 보러 가기 <span data-motion-arrow aria-hidden="true">→</span></Link>
      <small>※ 이 페이지의 조직은 AI 에이전트 운영 구조를 그뚠이식으로 표현한 연출입니다. 실제 사람 직원 수와 다를 수 있습니다(1명).</small>
    </section>
  );
}
