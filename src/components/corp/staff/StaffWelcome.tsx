import { Armchair, ArrowDown } from 'lucide-react';
import Link from 'next/link';
import { useRef, useState } from 'react';
import { GddooniReaction } from '@/components/corp/CorpGuide';
import { RollingNumber, useQuietMotion, useScene } from '../motion/Motion';
import { StaffTicket } from '../tour/StudioExtras';
import { DIVISIONS, GENERAL_MANAGER, SUPPORT_UNITS } from '../staffDirectory';
import { SITE_MODE_NAMES } from '@/constants/siteHome';
import { C_SUITE, Face, TEAM_PEOPLE, img, type Style } from './StaffShared';
import { StaffSprite, useStaffDelay } from './StaffSprite';
import styles from '../StaffGddooniExperience.module.css';

const MARQUEE_A = [GENERAL_MANAGER, ...C_SUITE, ...DIVISIONS.map((d) => d.head)];
const MARQUEE_B = [...SUPPORT_UNITS.map((u) => u.lead), ...TEAM_PEOPLE.slice(0, 16).map((t) => t.person)];

export function Hero() {
  const { ref, visible } = useScene<HTMLElement>(0.1);
  const [extra, setExtra] = useState(0);
  const leads = TEAM_PEOPLE.length + extra;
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
    <section ref={ref} data-hot={overheated || undefined} className={styles.hero} id="staff-hero" tabIndex={-1} aria-labelledby="staff-hero-title">
      <div className={styles.heroCopy}>
        <p className={styles.kicker}>
          <StaffTicket />
          <span className={styles.blink} aria-hidden="true" />
          <span>{SITE_MODE_NAMES.corp} 인사팀 · 직원소개</span>
        </p>
        <h1 id="staff-hero-title" className={styles.heroTitle}>
          <span>직원 {leads + 1}명을 공개합니다.</span>
          <span className={styles.glitch} data-text="(알고 보니 전원 그뚠이)">(알고 보니 전원 그뚠이)</span>
        </h1>
        <div className={styles.heroLead}>
          <GddooniReaction pose={overheated ? 'shock' : extra ? 'fighting' : 'hello'} item={extra ? 'bang' : 'star'} size={62} />
          <p>AI 팀장들은 개발과 고객 응대를, 그뚠이는 현장과 결재를 맡습니다.</p>
        </div>
        <dl className={styles.counters}>
          <div><dt>전체 직원</dt><dd>{extra ? <RollingNumber value={leads + 1} /> : leads + 1}<small>명</small></dd></div>
          <div><dt>사람 · 그뚠이</dt><dd>1<small>명</small></dd></div>
          <div><dt>AI 팀장</dt><dd>{extra ? <RollingNumber value={leads} /> : leads}<small>명</small></dd></div>
        </dl>
        <a href="#staff-directory" className={styles.directoryLink} aria-controls="staff-directory">
          부서별 직원 찾기 <ArrowDown size={18} aria-hidden="true" />
        </a>
      </div>
      <div className={styles.heroStage}>
        <div className={styles.heroFrame} data-motion-scene>
          <img src={img('staff-clone')} width={1200} height={900} fetchPriority="high" loading="eager" alt="빨간 버튼을 누르자 복제 캡슐에서 그뚠이 분신들이 걸어 나오는 장면" />
          <i className={styles.scan} aria-hidden="true" />
          <span className={styles.heroBadge} role="status">{overheated ? '복제기 과열! 사람은 여전히 1명' : extra ? `복제 성공! AI 팀장 ${leads}명` : '그뚠이 복제실'}</span>
          {extra > 0 && !quiet && <span key={extra} className={styles.steam} aria-hidden="true"><i /><i /><i /></span>}
        </div>
        <button type="button" className={styles.cloneButton} onClick={press} aria-disabled={overheated}>
          <span aria-hidden="true">●</span> 복제 버튼 누르기 <small>{extra > 0 ? `+${extra}명 추가 채용(?)` : 'AI 팀장 한 명 더!'}</small>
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
    <section className={styles.support} id="staff-support" tabIndex={-1} aria-labelledby="staff-support-title">
      <header className={styles.supportHead}>
        <div className={styles.sectionHead}>
          <p>STRATEGIC SUPPORT</p>
          <h2 id="staff-support-title">전략 지원 조직 · 모니터 옆 포스트잇</h2>
        </div>
        <GddooniReaction pose="think" item="note" size={58} />
      </header>
      <ul className={styles.notes}>
        {SUPPORT_UNITS.map((unit, i) => {
          const Icon = unit.icon;
          return (
            <li key={unit.id} data-motion-scene style={{ '--accent': unit.accent, '--rot': `${[-3, 2, -1.5, 3, -2][i % 5]}deg`, '--i': i } as Style}>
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
    <section className={styles.closing} id="staff-closing" tabIndex={-1} aria-labelledby="staff-closing-title">
      <div aria-hidden="true" className={styles.spot}>
        {C_SUITE.slice(0, 4).map((person, i) => (
          <Face key={person.id} photoIndex={person.photoIndex} name="" size={48} className={styles.onlooker} accent={i < 2 ? '#6edfff' : '#ff6fae'} />
        ))}
        <div className={styles.vacancy}><Armchair size={62} strokeWidth={1.6} /><b>진짜 사람</b></div>
      </div>
      <h2 id="staff-closing-title">진짜 사람 동료 구합니다.</h2>
      <p>AI 분신 100명과 일하는 건 편하지만, 같이 라면 먹을 사람이 없습니다. 사람 직원 2호를 모십니다.</p>
      <div className={styles.closingActions}>
        <Link href="/corp/careers/jobs" className={styles.closingCta}>채용정보 <span data-motion-arrow aria-hidden="true">→</span></Link>
        <Link href="/corp/careers/apply" className={styles.closingCta}>지원하기 <span data-motion-arrow aria-hidden="true">→</span></Link>
      </div>
      <small>이 페이지는 그뚠이가 AI 에이전트와 일하는 방식을 회사 조직에 빗대어 소개합니다.</small>
    </section>
  );
}
