'use client';

import {
  CircleCheck, CircleX, Flag, MapPin, Megaphone, PhoneCall, Rocket,
  RotateCcw, RotateCw, Scissors, Settings, Stamp, Star,
} from 'lucide-react';
import { useState } from 'react';
import { useQuietMotion, useScene } from '../motion/Motion';
import { DIVISIONS, type Division } from '../staffDirectory';
import common from '../StaffGddooniExperience.module.css';
import { Face, type Style } from './StaffShared';
import { itemSrc, StaffSprite, useStaffPreload } from './StaffSprite';
import s from './DivisionScenes.module.css';

function Terminal() {
  return (
    <span className={s.terminal}>
      <span><i /><i /><i /></span>
      <code>{Array.from('run(ai)', (letter, i) =>
        <i key={i} style={{ '--n': i } as Style}>{letter}</i>
      )}<b /></code>
      <span className={s.error}><CircleX />오류</span>
      <span className={s.success}><CircleCheck />성공</span>
    </span>
  );
}

function Conveyor() {
  return (
    <span className={s.factory}>
      <Settings className={s.wheel} /><Settings className={s.gear} />
      <span className={s.belt}><i /></span>
      <span className={s.document}><img loading="lazy" decoding="async" src={itemSrc('paper')} alt="" /><b>승인</b></span>
      <Stamp className={s.press} />
    </span>
  );
}

function Slate() {
  return (
    <>
      <span className={s.slate}><i /><b>01</b><small>TAKE</small></span>
      <span className={s.rec}>REC</span>
      <b className={s.clap}>탁!</b>
      <i className={s.flash} />
    </>
  );
}

function Editing() {
  return (
    <>
      <span className={s.timeline}>
        <span><i /><i /><i /></span>
        <Scissors />
      </span>
      <img loading="lazy" decoding="async" className={s.bulb} src={itemSrc('bulb')} alt="" />
    </>
  );
}

function Campaign() {
  return (
    <>
      <span className={s.chart}><i /><i /><i /><i /></span>
      <Megaphone className={s.horn} />
      {[-12, 8, 21].map((dx, i) =>
        <img loading="lazy" decoding="async" key={dx} src={itemSrc('heart')} className={s.like} alt="" style={{ '--dx': dx + 'px', '--n': i } as Style} />
      )}
    </>
  );
}

function Roadmap({ launch = false }: { launch?: boolean }) {
  const stops = launch ? [[14, 53], [42, 25], [64, 49], [87, 20]] : [[14, 53], [35, 33], [56, 46], [79, 22]];
  return (
    <span className={s.map} data-launch={launch || undefined}>
      <svg viewBox="0 0 100 68" fill="none">
        <path d="M2 6 33 1 66 7 98 1V62L66 67 33 61 2 67Z" fill="#e5f3ce" />
        <path d="M33 1 66 7V67L33 61Z" fill="#bcdda8" />
        <path d="M2 20 20 17 39 23 53 17 70 25 98 17M10 65 28 39 22 28 34 16 42 3M40 62 68 40 77 42 94 61" stroke="white" strokeWidth="4" />
        <path d="M60 66 56 53 73 41 68 24 88 3" stroke="#8ccadf" strokeWidth="5" />
        {stops.slice(1).map(([x, y], i) => {
          const [fromX, fromY] = stops[i];
          return <line key={i} x1={fromX} y1={fromY} x2={x} y2={y}
            stroke="#254477" strokeWidth="3" strokeLinecap="round" strokeDasharray={launch ? undefined : '2 6'}
            style={{ transformOrigin: fromX + 'px ' + fromY + 'px', '--n': i } as Style} />;
        })}
      </svg>
      {launch ? stops.map(([x, y], i) =>
        <MapPin key={i} className={s.pin} style={{ left: x + '%', bottom: (1 - y / 68) * 100 + '%', '--n': i } as Style} />
      ) : <Flag className={s.flag} />}
      {launch && <Rocket className={s.rocket} />}
    </span>
  );
}

function Service({ onAnswer }: { onAnswer: () => void }) {
  return (
    <>
      <PhoneCall className={s.call} onAnimationEnd={onAnswer} />
      <b className={s.answer}>네 고객님</b>
      <span className={s.rating}>{[0, 1, 2, 3, 4].map(i =>
        <Star key={i} style={{ '--n': i } as Style} />
      )}</span>
    </>
  );
}

function Finances() {
  return (
    <>
      {[0, 1, 2].map(i => <img loading="lazy" decoding="async" key={i} src={itemSrc('coin')} alt="" className={s.coin} style={{ '--n': i } as Style} />)}
      <img loading="lazy" decoding="async" className={s.moth} src={itemSrc('moth')} alt="" />
      <span className={s.calculator}>
        <span><b>9,000<br />7,000<br />3,000<br />1,000<br />0</b></span>
        <i /><i /><i /><i /><i /><i /><i /><i /><i />
      </span>
    </>
  );
}

function Passes({ face }: { face: number }) {
  return (
    <span className={s.printer}>
      {[0, 1, 2].map(i => (
        <span className={s.pass} key={i} style={{ '--n': i } as Style}>
          <Face name="" photoIndex={face} size={22} />
          <b>0{i + 1}</b>
        </span>
      ))}
      <img loading="lazy" decoding="async" src={itemSrc('heart')} alt="" />
    </span>
  );
}

const scenes: Record<string, { actor: string; result: string }> = {
  development: { actor: 'work', result: '오류 수정 완료' },
  automation: { actor: 'ok', result: '서류 자동 승인' },
  media: { actor: 'shock', result: '한 번에 촬영 성공' },
  creator: { actor: 'think', result: '편집 완료' },
  marketing: { actor: 'dance', result: '좋아요 급증' },
  strategy: { actor: 'think', result: '경로 확정' },
  'customer-success': { actor: 'phone', result: '별 다섯 개' },
  'finance-management': { actor: 'wallet', result: '잔액 0원' },
  'people-culture': { actor: 'heart', result: '사원증 3장 발급' },
  'business-expansion': { actor: 'fighting', result: '새 시장으로 출발' },
};

function Performance({ division, enabled, visible }: { division: Division; enabled: boolean; visible: boolean }) {
  const [finished, setFinished] = useState(false);
  const [answered, setAnswered] = useState(false);
  const playing = enabled && !finished;
  const id = division.id;
  const bow = id === 'customer-success' && (answered || !playing);
  return (
    <span aria-hidden="true" className={s.stage} data-performing={playing || undefined}
      onAnimationEnd={event => {
        if (event.target === event.currentTarget) setFinished(true);
      }}>
      <span className={s.actor}>
        <StaffSprite src={bow ? 'bow' : scenes[id].actor} size="100%" play={playing && visible}
          ms={bow ? 1300 : 2350} seq={bow ? 'hold3' : 'loop'} />
      </span>
      {id === 'development' && <Terminal />}
      {id === 'automation' && <Conveyor />}
      {id === 'media' && <Slate />}
      {id === 'creator' && <Editing />}
      {id === 'marketing' && <Campaign />}
      {id === 'strategy' && <Roadmap />}
      {id === 'customer-success' && <Service onAnswer={() => setAnswered(true)} />}
      {id === 'finance-management' && <Finances />}
      {id === 'people-culture' && <Passes face={division.head.photoIndex} />}
      {id === 'business-expansion' && <Roadmap launch />}
    </span>
  );
}

type CardProps = {
  division: Division;
  flipped: boolean;
  quiet: boolean;
  toggle: () => void;
};

function DivisionCard({ division, flipped, quiet, toggle }: CardProps) {
  const { ref, seen, visible } = useScene<HTMLLIElement>(0.5);
  const actor = scenes[division.id].actor;
  useStaffPreload(ref, actor, ...(division.id === 'customer-success' ? ['bow'] : []));
  const [take, setTake] = useState(0);
  const [showResult, setShowResult] = useState(false);
  const replay = () => {
    if (!quiet) setTake(previous => previous + 1);
  };
  const { id, label, head, teams, icon: Icon } = division;
  return (
    <li ref={ref} className={s.card} data-motion-scene data-division={id} data-flipped={flipped || undefined}
      style={{ '--accent': division.accent, '--strong': division.accentStrong } as Style}
      onPointerEnter={event => { if (!flipped && event.pointerType === 'mouse') replay(); }}
      onFocus={event => { if (!flipped && event.target.matches(':focus-visible')) replay(); }}>
      <div className={s.panels}>
        <div className={s.front} aria-hidden={flipped}>
          <button type="button" className={s.sceneButton} aria-label={label + (quiet ? ' 장면 결과 보기' : ' 장면 다시 보기')}
            disabled={flipped} aria-pressed={quiet ? showResult : undefined}
            onClick={quiet ? () => setShowResult(value => !value) : replay}>
            <span className={s.replay}>
              <Icon className={s.icon} size={21} aria-hidden="true" />
              <RotateCcw className={s.repeat} size={17} aria-hidden="true" />
              <Performance key={take} division={division} enabled={seen && !quiet && !flipped} visible={visible} />
              {quiet && <span className={s.result} aria-live="polite">{showResult && scenes[id].result}</span>}
            </span>
            <span id={id + '-director'} className={s.caption}>
              <Face name="" photoIndex={head.photoIndex} size={36} accent={division.accent} />
              <span><b>{label}</b><small>{head.name} 본부장</small></span>
            </span>
          </button>
        </div>
        <div className={s.back} aria-hidden={!flipped}>
          <b>{label} 팀 목록</b>
          <ul id={id + '-teams'}>{teams.map(team => <li key={team.name}>{team.name}</li>)}</ul>
          <small>회식은 1인분</small>
        </div>
      </div>
      <button type="button" className={s.turn} aria-label={label + (flipped ? ' 앞면 보기' : ' 팀 목록 보기')}
        aria-pressed={flipped} aria-describedby={id + (flipped ? '-teams' : '-director')}
        onClick={() => { if (flipped) replay(); toggle(); }}>
        <RotateCw size={15} aria-hidden="true" />{flipped ? '앞면 보기' : '팀 ' + teams.length + '개 보기'}
      </button>
    </li>
  );
}

export function DivisionScenes() {
  const [flipped, setFlipped] = useState<string | null>(null);
  const quiet = useQuietMotion();
  const selected = DIVISIONS.find(division => division.id === flipped);
  return (
    <section className={s.divisions} id="staff-div" tabIndex={-1} aria-labelledby="staff-div-title">
      <header className={common.sectionHead}>
        <p>10 DIVISIONS</p>
        <h2 id="staff-div-title">부서는 10개, 부서장 얼굴은 1개</h2>
        <span>그림을 누르면 {quiet ? '장면의 결과를' : '장면을 다시'} 볼 수 있어요. 아래 버튼으로 카드를 뒤집으면 팀 목록이 나옵니다.</span>
      </header>
      <ul className={s.grid}>
        {DIVISIONS.map(division => <DivisionCard key={division.id} division={division}
          flipped={division.id === flipped} quiet={quiet} toggle={() => setFlipped(flipped === division.id ? null : division.id)} />)}
      </ul>
      <span aria-live="polite" className={s.status}>{selected && selected.label + ' 팀 목록을 열었습니다.'}</span>
    </section>
  );
}
