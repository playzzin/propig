'use client';

import { ChevronDown, Crown, Star, Trophy } from 'lucide-react';
import { useState } from 'react';
import { TypeLine, useQuietMotion, useScene } from '../motion/Motion';
import { DIVISIONS, SUPPORT_UNITS, type Person } from '../staffDirectory';
import common from '../StaffGddooniExperience.module.css';
import { C_SUITE, Face, TEAM_PEOPLE, img, type Style } from './StaffShared';
import { itemSrc, StaffSprite, useStaffPreload } from './StaffSprite';
import s from './AwardCeremony.module.css';

const candidates = [
  ...C_SUITE, ...DIVISIONS.map(d => d.head),
  ...SUPPORT_UNITS.map(unit => unit.lead), ...TEAM_PEOPLE.map(team => team.person),
];

const reasons = [
  '그뚠이 지갑을 끝까지 지켜 냄',
  '회의에서 한 번도 반대하지 않음 (의견이 같아서)',
  '점심을 거르고 일함 (원래 안 먹음)',
  '퇴근 후에도 답장함 (퇴근을 안 함)',
  '결재 서류를 0.3초 만에 올림',
  '사장님 아재개그에 100% 웃어 줌',
  '연차를 한 번도 안 씀 (연차 개념 없음)',
  '사장님과 얼굴이 똑같아서 신뢰감 상승',
];
const speech = '사장님 감사합니다 (본인)';
const confetti = ['heart', 'coin', 'star'];
const tilts = [-3, 3, -1, 2, -2, 4, -3, 1];

type Prize = { round: number; person: Person; reason: string; wins: number };
type Phase = 'idle' | 'spin' | 'bow' | 'cry' | 'done';

function Reels({ prize, previous, spinning, onStop }: {
  prize?: Prize;
  previous?: Prize;
  spinning: boolean;
  onStop: () => void;
}) {
  return (
    <div className={s.reels} aria-hidden="true">
      {[0, 1, 2].map(column => {
        const initial = candidates[column * 4];
        const faces = spinning && prize ? [
          // 위쪽 한 칸은 릴이 멈추며 살짝 튀는 동안에도 창이 비지 않도록 둔다.
          initial, prize.person,
          ...Array.from({ length: 7 }, (_, i) =>
            candidates[(prize.person.photoIndex + 13 * i + column * 9 + 1) % candidates.length]),
          previous?.person ?? initial,
        ] : [prize?.person ?? initial];
        return (
          <span key={column} className={s.reel} data-reel={column + 1}>
            <span className={s.strip} data-spinning={spinning || undefined}
              onAnimationEnd={event => {
                if (column === 2 && event.target === event.currentTarget) onStop();
              }}>
              {faces.map((person, index) =>
                <span className={s.ticket} key={index}>
                  <Face photoIndex={person.photoIndex} name="" className={s.portrait} accent={person.accent} />
                  <b>{person.name}</b>
                </span>
              )}
            </span>
          </span>
        );
      })}
    </div>
  );
}

function Celebration({ prize, phase, play, advance }: {
  prize: Prize;
  phase: Phase;
  play: boolean;
  advance: () => void;
}) {
  const bowing = phase === 'bow';
  return (
    <div className={s.celebration}>
      <div className={s.cone} />
      <div className={s.podium}>
        <div className={s.pose} data-pose={phase} onAnimationEnd={event => {
          if (event.target === event.currentTarget) advance();
        }}>
          <StaffSprite src={bowing ? 'bow' : 'cry'}
            size="100%" ms={bowing ? 1460 : 928} seq={bowing ? 'hold1' : 'loop'} play={play && phase !== 'done'} />
        </div>
        <Trophy className={s.trophy} strokeWidth={1.7} />
        {!bowing && <span className={s.speech}>{phase === 'cry' ? <TypeLine text={speech} /> : speech}</span>}
      </div>
      <div className={s.certificate}>
        <span><Star size={12} /> 이달의 사원 <Star size={12} /></span>
        <strong>{prize.person.name}</strong>
        <small>{prize.person.role}</small>
        <p><b>수상 사유</b> {prize.reason}</p>
        <b className={s.seal}>참 잘했어요</b>
        <b className={s.again}>…또 나네</b>
      </div>
      <div className={s.shower}>
        {Array.from({ length: 18 }, (_, i) =>
          <img loading="lazy" decoding="async" key={i} alt="" src={itemSrc(confetti[i % 3])} width="24" height="24"
            style={{ '--n': i, '--x': (i * 37) % 96 + '%', '--dx': (i % 2 ? 1 : -1) * (i % 5 + 1) * 9 + 'px' } as Style} />
        )}
      </div>
    </div>
  );
}

function HallOfFame({ entries }: { entries: Prize[] }) {
  const round = entries[0]?.round ?? 0;
  return (
    <div className={s.hall} data-motion-scene>
      <div className={s.hallHead}>
        <h3><Crown size={20} aria-hidden="true" />명예의 전당</h3>
        <small>최근 8회 · 총 {round}회 시상</small>
      </div>
      <ol className={s.gallery}>
        {Array.from({ length: 8 }, (_, i) => {
          const prize = entries[i];
          return (
            <li key={prize?.round ?? 'slot-' + i} className={s.frame} aria-hidden={!prize}
              data-won={prize ? '' : undefined} style={{ '--tilt': tilts[i] + 'deg' } as Style}>
              {prize ? (
                <>
                  <Face photoIndex={prize.person.photoIndex} name="" accent="#e8b666" className={s.miniature} />
                  <b>{prize.person.name}</b>
                  {prize.wins > 1 && <span className={s.badge}>{prize.wins}관왕</span>}
                </>
              ) : <Trophy size={22} aria-hidden="true" />}
            </li>
          );
        })}
      </ol>
      <div className={s.banner}>
        {round >= 5 && <strong>공정성 조사 결과: 전원 동일인</strong>}
      </div>
    </div>
  );
}

export function AwardCeremony() {
  const { ref, visible } = useScene<HTMLDivElement>();
  const quiet = useQuietMotion();
  useStaffPreload(ref, 'bow', 'cry');
  const [phase, setPhase] = useState<Phase>('idle');
  const [history, setHistory] = useState<Prize[]>([]);
  const [totals, setTotals] = useState<Record<string, number>>({});
  const busy = phase !== 'idle' && phase !== 'done';
  // 재생 중 동작 줄이기를 켜도 사라진 CSS 애니메이션의 종료 이벤트를 기다리지 않는다.
  if (quiet && busy) setPhase('done');

  const [current, previous] = history;
  const presented = phase === 'cry' || phase === 'done';
  const entries = presented ? history.slice(0, 8) : history.slice(1);
  const draw = () => {
    if (busy) return;
    const person = candidates[Math.floor(Math.random() * candidates.length)];
    const wins = (totals[person.id] ?? 0) + 1;
    const reason = reasons[Math.floor(Math.random() * reasons.length)];
    setTotals({ ...totals, [person.id]: wins });
    // 추첨하는 동안은 직전 여덟 액자를 그대로 보여 준다.
    setHistory([{ round: (current?.round ?? 0) + 1, person, wins, reason }, ...history.slice(0, 8)]);
    setPhase(quiet ? 'done' : 'spin');
  };

  return (
    <section className={s.award} id="staff-award" tabIndex={-1} aria-labelledby="staff-award-title" data-phase={phase}>
      <div className={s.layout}>
        <header className={common.sectionHead}>
          <p>EMPLOYEE OF THE MONTH</p>
          <h2 id="staff-award-title">이달의 사원 뽑기</h2>
          <span>후보 명함 {candidates.length}장. 레버를 당겨 이달의 주인공을 뽑아 보세요.</span>
        </header>
        <figure className={s.photo}>
          <img src={img('staff-award')} loading="lazy" alt="그뚠이가 정장 입은 그뚠이 분신에게 트로피를 주며 함께 우는 장면" />
          <figcaption>시상자도 수상자도 그뚠이</figcaption>
        </figure>
        <div className={s.machine} data-motion-scene>
          <div className={s.console}>
            <Reels prize={current} previous={previous} spinning={phase === 'spin'} onStop={() => setPhase('bow')} />
            <button type="button" className={s.lever} aria-disabled={busy} onClick={draw}>
              <span aria-hidden="true" className={s.handle}><i /><ChevronDown size={17} /></span>
              <span>{busy ? '시상 중…' : current ? '다시 뽑기 (공정성 0%)' : '이달의 사원 뽑기'}</span>
            </button>
          </div>
          <div ref={ref} data-motion-scene className={s.stage} aria-hidden="true">
            {current && phase !== 'spin' ? (
              <Celebration key={current.round} prize={current} phase={phase} play={visible && !quiet}
                advance={() => setPhase(phase === 'bow' ? 'cry' : 'done')} />
            ) : (
              <div className={s.pending}>
                <Trophy size={64} strokeWidth={1.6} />
                <b>{busy ? '두구두구…' : '이달의 주인공은?'}</b>
              </div>
            )}
            <i className={s.curtain} /><i className={s.curtain} />
          </div>
          <span aria-live="polite" aria-atomic="true" className={s.status}>
            {presented && current
              ? current.round + '회 수상자 ' + current.person.name + ', ' + current.person.role + '. 수상 사유 ' +
                current.reason + '. ' + current.wins + '회 수상. ' + speech + (current.round === 5 ? '. 공정성 조사 결과 전원 동일인' : '')
              : busy ? '이달의 사원을 뽑고 있습니다.' : ''}
          </span>
        </div>
      </div>
      <HallOfFame entries={entries} />
    </section>
  );
}
