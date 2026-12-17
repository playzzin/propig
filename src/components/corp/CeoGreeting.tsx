'use client';

import { Stamp, useQuietMotion, useScene } from './motion/Motion';
import { takeCoffeeStamp, TourCue, useTour } from './tour/Tour';
import { SITE_MODE_NAMES } from '@/constants/siteHome';

import { useCallback, useEffect, useReducer, useRef, useState, type CSSProperties, type KeyboardEvent } from 'react';
import Image from 'next/image';
import { ChevronDown, Cpu, Fuel, MapPin, MonitorSmartphone, Pause, Play, RotateCcw, ScanBarcode, SkipBack, SkipForward, Star, Tv } from 'lucide-react';
import { Cable, Clapperboard, CodeXml, Handshake, Headset, Mic, Paintbrush } from 'lucide-react';
import styles from './CeoGreeting.module.css';
import {
  CEO_ACTS, CEO_DAY, CEO_GIG_TOASTS, CEO_ORG, CEO_PARTNERS, CEO_PAY_DEDUCTIONS, CEO_PAY_GROSS, CEO_PAY_STEP_MS,
  CEO_REVENUE, CEO_ROLE_MS, CEO_ROLES, CEO_SHOW_MEDIA, CEO_TUTOR_CHAT,
} from './ceoShowScript';

type Vars = CSSProperties & Record<`--${string}`, string | number>;

const TICK_MS = 100;
const CONFETTI = Array.from({ length: 24 }, (_, index) => index);
const BULBS = Array.from({ length: 22 }, (_, index) => index);
const SMOKE = Array.from({ length: 9 }, (_, index) => index);
const STARS = Array.from({ length: 18 }, (_, index) => index);
const PARTNER_ICONS = [Cpu, Fuel, Tv, MonitorSmartphone];
const BOXES = Array.from({ length: 7 }, (_, index) => index);
const won = (value: number) => `₩${value.toLocaleString('ko-KR')}`;

type Playhead = { act: number; t: number };
type PlayheadAction = { type: 'tick' } | { type: 'go'; act: number };
const LAST_ACT = CEO_ACTS.length - 1;
const actMs = (act: number) => CEO_ACTS[act]?.ms ?? 0;

function playheadReducer(state: Playhead, action: PlayheadAction): Playhead {
  if (action.type === 'go') {
    const act = Math.max(0, Math.min(LAST_ACT, action.act));
    return { act, t: 0 };
  }
  const t = state.t + TICK_MS;
  if (t < actMs(state.act)) return { act: state.act, t };
  return state.act < LAST_ACT ? { act: state.act + 1, t: 0 } : { act: state.act, t: actMs(state.act) };
}

function Opening({ s }: { s: number }) {
  return (
    <>
      <i className={styles.curtainLeft} aria-hidden />
      <i className={styles.curtainRight} aria-hidden />
      {s >= .6 ? (
        <div className={styles.sign}>
          <span className={styles.bulbs} aria-hidden>{BULBS.map(index => <i key={index} style={{ '--i': index } as Vars} />)}</span>
          <small>THE ONE-MAN SHOW</small>
          <b>대표 그뚠이</b>
          <span>개발 · 디자인 · 영상 · 영업 · 설치 · 고객센터 전부 혼자</span>
        </div>
      ) : null}
      <img fetchPriority="high" loading="eager" className={styles.starCeo} src={CEO_SHOW_MEDIA.star} alt="금색 재킷을 입고 마이크를 든 그뚠이 대표" draggable={false} />
      {s >= 2.4 && s < 4.6 ? <p className={styles.bubble} data-side="right">안녕하세요!<br />{SITE_MODE_NAMES.corp} 대표 <b>그뚠이</b>입니다!</p> : null}
      {s >= 4.6 ? <p className={styles.bubble} data-side="right" data-tone="gold">오늘 이 무대,<br /><b>전부 제가 합니다!</b></p> : null}
      {s >= 3.8 ? (
        <>
          <b className={styles.sfx} style={{ '--x': '10%', '--y': '58%', '--r': '-10deg' } as Vars}>짝짝짝!</b>
          <i className={styles.confetti} aria-hidden>{CONFETTI.map(index => <i key={index} style={{ '--i': index } as Vars} />)}</i>
        </>
      ) : null}
    </>
  );
}

const JOB_PROPS = [CodeXml, Paintbrush, Clapperboard, Mic, Handshake, Cable, Headset];

function Backstage() {
  return (
    <svg viewBox="0 0 240 220" fill="none" strokeLinejoin="round" strokeLinecap="round" aria-hidden="true"
      className={styles.backstage}>
      <g className={styles.double}>
        <ellipse cx="113" cy="190" rx="74" ry="12" fill="#080918" />
        <path fill="#100e22" stroke="#785e60" strokeWidth="2"
          d="M75 76Q42 59 65 36L56 30 73 28 70 16 86 22Q118 1 136 33Q159 42 143 72L159 89 177 71Q201 62 195 89Q177 125 157 115Q171 142 156 166L157 192H123L108 165 93 191H63L68 154Q45 122 69 106L38 90Q19 67 34 58Q45 53 56 72L75 76" />
        <path className={styles.eyes} d="M99 43Q108 34 113 46M120 46Q130 30 137 43" stroke="#ffe69a" strokeWidth="6" />
        <path d="M44 42 31 26M35 49 14 44" stroke="#ffdc71" strokeWidth="6" />
      </g>
      <g className={styles.hanger} stroke="#fdd176" strokeWidth="7">
        <path d="M171 25Q169 12 181 12Q198 14 191 25L181 34V44L131 76H229L181 44" />
      </g>
      <g className={styles.jacket} strokeWidth="4" stroke="#181d36">
        <path d="M83 32 48 44 16 136 46 146 70 88 63 178 113 188 125 163 132 188 177 180 169 90 196 147 224 136 194 45 160 30 119 45Z" fill="var(--tone)" />
        <path d="M88 32 121 102 155 32 121 46Z" fill="#fff9e7" />
        <path d="M81 29 70 65 86 65 78 73 122 117 158 75 150 65 169 62 156 28 121 99Z" fill="#ffdc72" />
        <path d="M122 117V164M143 132H162" />
        <circle cx="108" cy="140" r="5" fill="#ffda76" />
      </g>
    </svg>
  );
}

function Roles({ s, t }: { s: number; t: number }) {
  const index = Math.min(CEO_ROLES.length - 1, Math.floor(t / CEO_ROLE_MS));
  const role = CEO_ROLES[index] ?? CEO_ROLES[0];
  const done = t >= CEO_ROLES.length * CEO_ROLE_MS;
  const Prop = JOB_PROPS[index] ?? CodeXml;
  return (
    <>
      <p className={styles.actTitle}><small>ACT 2</small>만능 엔터테이너</p>
      <div className={styles.jobCard} key={`job-${index}`} style={{ '--tone': role.tone } as Vars}>
        <small>오늘의 직업 {index + 1} <Prop className={styles.jobProp} aria-hidden /></small>
        <b>{role.title}</b>
      </div>
      <div className={styles.roleStage} key={`role-${index}`} style={{ '--tone': role.tone } as Vars}>
        <Backstage />
        <i className={styles.poof} aria-hidden><i /><i /><i /><i /><i /></i>
        <img src={role.image} alt={`${role.title} 복장을 한 그뚠이`} draggable={false} />
      </div>
      <div className={styles.bizStack}>
        <p className={styles.bizCount}>
          운영 중인 사업 <b key={index}>{index + 1}</b>개 <span>· 직원 1명 (본인)</span>
        </p>
        <ol>
          {CEO_ROLES.slice(0, index + 1).map((item, itemIndex) => (
            <li key={item.business} style={{ '--tone': item.tone, '--k': itemIndex } as Vars}>
              <i />{item.business}
            </li>
          ))}
        </ol>
      </div>
      {done ? <b className={styles.stamp} data-tone="gold">만능 엔터테이너 인증</b> : null}
      {s >= .3 && !done ? <b className={styles.sfx} key={`sfx-${index}`} style={{ '--x': '30%', '--y': '14%', '--r': '8deg' } as Vars}>환복!</b> : null}
    </>
  );
}

function Org({ s }: { s: number }) {
  const question = s >= 3.5 && s < 5.8;
  const avatar = (seat: number) => {
    const reacts = seat === 0 ? s >= 4.8 : s >= 3.8 + seat * .08;
    const pose = seat === 0 ? 'shock' : seat % 2 ? 'ok' : 'hello';
    return (
      <span className={styles.avatar} data-answer={reacts || undefined}>
        <img src={reacts ? `/images/corp/story/emoticons/thumb/${pose}.webp` : CEO_SHOW_MEDIA.star} alt="" draggable={false} />
      </span>
    );
  };
  return (
    <>
      <p className={styles.actTitle}><small>ACT 3</small>{SITE_MODE_NAMES.corp} 조직도</p>
      <div className={styles.org}>
        <svg className={styles.orgLines} viewBox="0 0 100 60" preserveAspectRatio="none" aria-hidden>
          <path d="M50 12 V20 M14 20 H86 M14 20 V26 M38 20 V26 M62 20 V26 M86 20 V26 M50 34 V40 M8 40 H92 M8 40 V46 M22.6 40 V46 M37.3 40 V46 M50 40 V46 M62.6 40 V46 M77.3 40 V46 M92 40 V46" pathLength={100} />
        </svg>
        <p className={styles.node} data-level="top" style={{ '--k': 0 } as Vars}>{avatar(0)}<span><small>{CEO_ORG.top}</small>그뚠이</span></p>
        <div className={styles.chiefs}>
          {CEO_ORG.chiefs.map((chief, index) => (
            <p key={chief} className={styles.node} style={{ '--k': index + 1 } as Vars}>{avatar(index + 1)}<span><small>{chief}</small>그뚠이</span></p>
          ))}
        </div>
        <div className={styles.teams}>
          {CEO_ORG.teams.map((team, index) => (
            <p key={team} className={styles.node} data-level="team" style={{ '--k': index + 5 } as Vars}>{avatar(index + 5)}<span><small>{team}</small>그뚠이</span></p>
          ))}
        </div>
      </div>
      {question && <p className={styles.caption}>{s < 4.8 ? '반대하시는 분?' : '…아, 전부 저네요.'}</p>}
      {s >= 5.4 ? <b className={styles.stamp}>전 직원 1명 · 겸직 12개</b> : null}
      {s >= 5.8 ? <p className={styles.caption}>회의는 혼자, 결재도 혼자, 회식도… 혼자.</p> : null}
    </>
  );
}

function Day({ t }: { t: number }) {
  const shown = Math.min(CEO_DAY.length, Math.floor(t / 850) + 1);
  const latest = CEO_DAY[shown - 1] ?? CEO_DAY[0];
  const coffee = Math.min(9, Math.floor(t / 900));
  return (
    <>
      <img className={styles.officeBg} src={CEO_SHOW_MEDIA.office} alt="" draggable={false} />
      <i className={styles.officeShade} aria-hidden />
      <p className={styles.actTitle}><small>ACT 4</small>그뚠이의 하루</p>
      <div className={styles.clock}>
        <span className={styles.dial}><i className={styles.hourHand} /><i className={styles.minuteHand} /></span>
        <b key={latest.time}>{latest.time}</b>
        <small>커피 {coffee}잔째</small>
      </div>
      <img className={styles.juggle} src={CEO_SHOW_MEDIA.juggle} alt="팔 여섯 개로 노트북, 카메라, 드릴, 휴대폰을 저글링하는 그뚠이" draggable={false} />
      <i className={styles.sweat} aria-hidden><i /><i /><i /></i>
      <ul className={styles.toasts}>
        {CEO_DAY.slice(Math.max(0, shown - 4), shown).map(item => (
          <li key={item.time} style={{ '--tone': item.tone } as Vars}>
            <small>{item.time}</small>{item.text}
          </li>
        ))}
      </ul>
      {t >= 6600 ? <b className={styles.sfx} style={{ '--x': '40%', '--y': '8%', '--r': '-6deg' } as Vars}>멘붕!</b> : null}
    </>
  );
}

function Reality({ s, t }: { s: number; t: number }) {
  const progress = Math.min(1, Math.max(0, (t - 1800) / 3200));
  const balance = Math.round(3_200_000 - (3_200_000 - 3_200) * progress);
  return (
    <>
      <p className={styles.actTitle} data-tone="gloom"><small>ACT 5</small>그리고 현실</p>
      {s < 5.6 ? (
        <img key="broke" className={styles.broke} src={CEO_SHOW_MEDIA.broke} alt="빈 주머니를 뒤집어 보이는 그뚠이" draggable={false} />
      ) : (
        <img key="sigh" className={styles.broke} data-pose="sigh" src={CEO_SHOW_MEDIA.sigh} alt="담배를 꺼내 들고 한숨 쉬는 그뚠이" draggable={false} />
      )}
      <i className={styles.moth} aria-hidden />
      <div className={styles.ledger}>
        <p className={styles.ledgerHead}>이번 달 사업별 매출</p>
        {CEO_REVENUE.map((item, index) => (
          <p key={item.name} className={styles.revenue} style={{ '--k': index, '--w': `${Math.max(item.ratio, .6)}%` } as Vars}>
            <span>{item.name}</span>
            <i />
            <b>{item.value}</b>
          </p>
        ))}
        {s >= 4.4 ? <b className={styles.redStamp}>적자</b> : null}
      </div>
      <div className={styles.bank}>
        <small>통장 잔고</small>
        <b>₩{balance.toLocaleString('ko-KR')}</b>
      </div>
      {s >= 1.2 ? <p className={styles.caption} data-tone="gloom">사실… 이도 저도 돈이 안 되니까</p> : null}
      {s >= 3.2 ? <p className={styles.caption} data-tone="gloom" data-line="2">이것도 하고, 저것도 하는 거였습니다.</p> : null}
      {s >= 5.6 ? <b className={styles.sfx} data-tone="grey" style={{ '--x': '8%', '--y': '40%', '--r': '-4deg' } as Vars}>텅…</b> : null}
    </>
  );
}

function Partner({ s }: { s: number }) {
  const revealed = s >= 4;
  const inCar = s >= 7.8;
  return (
    <>
      <p className={styles.actTitle}><small>ACT 6</small>부업 ① 대기업 협력사?</p>
      {revealed ? (
        <>
          <img key={inCar ? 'car' : 'site'} className={styles.sceneImg} src={inCar ? CEO_SHOW_MEDIA.car : CEO_SHOW_MEDIA.site}
            alt={inCar ? '새벽 차 안에서 핸들에 엎드려 지친 그뚠이' : '공장 신축 현장에서 시멘트 포대를 멘 잡부 그뚠이'} draggable={false} />
          <i className={styles.sceneShade} aria-hidden />
        </>
      ) : null}
      {!inCar ? (
        <div className={styles.partners} data-fall={revealed || undefined}>
          <p className={styles.partnersHead}>국내 굴지의 대기업 협력사</p>
          <ul>
            {CEO_PARTNERS.map((name, index) => {
              const Icon = PARTNER_ICONS[index] ?? Cpu;
              return (
                <li key={name} style={{ '--k': index } as Vars}>
                  <i aria-hidden><Icon /></i>
                  <b>{name}</b>
                  <small>OFFICIAL PARTNER?</small>
                </li>
              );
            })}
          </ul>
        </div>
      ) : null}
      {s >= .8 && !revealed ? <img className={styles.salesCeo} src={CEO_SHOW_MEDIA.sales} alt="정장을 입고 악수를 청하는 그뚠이" draggable={false} /> : null}
      {s >= 1.6 && !revealed ? <p className={styles.bubble} data-side="right">저희 {SITE_MODE_NAMES.corp}는<br /><b>대기업들과 함께</b>합니다!</p> : null}
      {s >= 3.6 && s < 4.6 ? <><b className={styles.sfx} style={{ '--x': '36%', '--y': '40%', '--r': '-8deg' } as Vars}>끼이익—</b><i className={styles.glitch} aria-hidden /></> : null}
      {revealed && !inCar ? (
        <>
          <p className={styles.caption}>…의 공장 신축 현장 <b>잡부</b>입니다. (일당)</p>
          {s >= 5 ? <b className={styles.stamp} data-tone="gold">협력사 → 잡부</b> : null}
          {s >= 5.8 ? <b className={styles.sfx} style={{ '--x': '8%', '--y': '46%', '--r': '6deg' } as Vars}>영차!</b> : null}
        </>
      ) : null}
      {inCar ? (
        <>
          <p className={styles.timeChip}>05:10 · 현장 가는 길</p>
          <i className={styles.zzz} aria-hidden><i>Z</i><i>z</i><i>z</i></i>
          <p className={styles.caption}>현장 가는 길인데… 벌써 퇴근하고 싶다.</p>
        </>
      ) : null}
    </>
  );
}

function Gig({ s }: { s: number }) {
  const crashed = s >= 4;
  const warehouse = s >= 8.2;
  return (
    <>
      <p className={styles.actTitle}><small>ACT 7</small>부업 ② 배달 · 물류</p>
      {!crashed ? (
        <>
          <i className={styles.road} aria-hidden />
          <img className={styles.rider} src={CEO_SHOW_MEDIA.rider} alt="배달 스쿠터를 타고 달리는 그뚠이" draggable={false} />
          <ul className={styles.gigToasts}>
            {CEO_GIG_TOASTS.filter(item => s >= item.at).map(item => <li key={item.text}>{item.text}</li>)}
          </ul>
        </>
      ) : null}
      {crashed && !warehouse ? (
        <>
          <img key="spill" className={styles.sceneImg} src={CEO_SHOW_MEDIA.spill} alt="넘어진 오토바이 옆에서 쏟아진 치킨을 집어먹는 그뚠이" draggable={false} />
          <i className={styles.sceneShade} aria-hidden />
          {s < 5 ? <i className={styles.glitch} aria-hidden /> : null}
          <b className={styles.sfx} style={{ '--x': '10%', '--y': '30%', '--r': '-10deg' } as Vars}>{s < 5.8 ? '콰당!' : '냠냠…'}</b>
          <p className={styles.caption}>{s < 5.8 ? '엎었다…' : '어차피 물어줄 거, 그냥 내가 먹는다.'}</p>
        </>
      ) : null}
      {warehouse ? (
        <>
          <img key="warehouse" className={styles.sceneImg} src={CEO_SHOW_MEDIA.warehouse} alt="새벽 물류센터에서 상자를 안고 스캐너를 든 그뚠이" draggable={false} />
          <i className={styles.sceneShade} aria-hidden />
          <i className={styles.conveyor} aria-hidden>{BOXES.map(index => <i key={index} style={{ '--k': index } as Vars} />)}</i>
          <p className={styles.timeChip}><ScanBarcode aria-hidden /> 오늘 스캔 {Math.min(2841, Math.round((s - 8.2) * 900)).toLocaleString('ko-KR')}개</p>
          <p className={styles.caption}>새벽 물류센터 10시간. 허리는… 내일 생각하자.</p>
        </>
      ) : null}
    </>
  );
}

function Tutor({ s }: { s: number }) {
  const lesson = s >= 5.2;
  return (
    <>
      <p className={styles.actTitle}><small>ACT 8</small>부업 ③ 동네 개발 과외</p>
      {!lesson ? (
        <div className={styles.chatPhone}>
          <p className={styles.chatTop}><b>동네 알바</b><span><MapPin aria-hidden />역삼동 · 0.4km</span></p>
          <p className={styles.chatPost}><b>개발 과외 해주실 분 구해요</b><small>시급 협의 · 2시간 · 오늘 저녁</small></p>
          <ul className={styles.chatList}>
            {CEO_TUTOR_CHAT.filter(item => s >= item.at).map(item => (
              <li key={item.text} data-me={item.me || undefined}>{item.text}</li>
            ))}
          </ul>
        </div>
      ) : (
        <div className={styles.lessonCode} aria-hidden>
          <p className={styles.lessonBar}><i /><i /><i /><span>homework.js</span></p>
          <p><small>1</small><span data-tone="k">const</span> total = items.<span data-tone="f">reduce</span>(...)</p>
          <p><small>2</small><span data-tone="k">return</span> total.<span data-tone="f">toFixed</span>(2)</p>
          <p data-error><small>3</small>TypeError: Cannot read properties of undefined</p>
          <p data-error><small>4</small>    at homework.js:2:16</p>
        </div>
      )}
      <img className={styles.tutorCeo} data-lesson={lesson || undefined} src={CEO_SHOW_MEDIA.dev} alt="노트북을 든 그뚠이 과외 선생님" draggable={false} />
      {s >= .5 && !lesson ? <b className={styles.sfx} style={{ '--x': '44%', '--y': '20%', '--r': '8deg' } as Vars}>띠링!</b> : null}
      {lesson && s < 6.6 ? <p className={styles.bubble} data-side="left" data-who="student">선생님,<br />이거 왜 안 돼요?</p> : null}
      {s >= 6.6 && s < 9.4 ? <p className={styles.bubble} data-side="left" data-tone="gold">어? 이게…<br /><b>왜 안 되지…?</b></p> : null}
      {s >= 6.6 && s < 9.4 ? <i className={styles.sweat} data-tutor aria-hidden><i /><i /><i /></i> : null}
      {s >= 9.4 ? (
        <div className={styles.review}>
          <p className={styles.stars} aria-label="별점 3.5점">
            <Star aria-hidden data-on /><Star aria-hidden data-on /><Star aria-hidden data-on /><Star aria-hidden data-half /><Star aria-hidden />
            <b>3.5</b>
          </p>
          <p>“친절하시지만 선생님도 같이 헤매세요.”</p>
          <small>과외비 +₩10,000 (2시간) · 커피는 선생님이 샀음</small>
        </div>
      ) : null}
    </>
  );
}

function Payslip({ s, t }: { s: number; t: number }) {
  const shown = Math.min(CEO_PAY_DEDUCTIONS.length, Math.max(0, Math.floor((t - 800) / CEO_PAY_STEP_MS) + 1));
  const deducted = CEO_PAY_DEDUCTIONS.slice(0, shown).reduce((sum, [, value]) => sum + value, 0);
  const net = CEO_PAY_GROSS - deducted;
  const done = shown === CEO_PAY_DEDUCTIONS.length;
  return (
    <>
      <p className={styles.actTitle} data-tone="gloom"><small>ACT 9</small>이번 달 급여 명세서</p>
      <img className={styles.payCeo} src={CEO_SHOW_MEDIA.payslip} alt="글자 없는 급여 명세서를 들고 절망한 그뚠이" draggable={false} />
      {done ? <i className={styles.breath} aria-hidden><i /><i /><i /></i> : null}
      <div className={styles.paper}>
        <p className={styles.paperHead}><b>급여 명세서</b><small>부업 합계 · 이번 달</small></p>
        <p className={styles.payRow} data-gross><span>지급 합계</span><b>{won(CEO_PAY_GROSS)}</b></p>
        <ul>
          {CEO_PAY_DEDUCTIONS.slice(0, shown).map(([label, value]) => (
            <li key={label} className={styles.payRow}><span>{label}</span><b>-{won(value)}</b></li>
          ))}
        </ul>
        <p className={styles.payNet} data-done={done || undefined}><span>실수령액</span><b key={shown}>{won(net)}</b></p>
        {done ? <b className={styles.redStamp}>남는 게 없음</b> : null}
      </div>
      {s >= 6.6 ? <p className={styles.caption} data-tone="gloom" data-line="2">차 떼고, 포 떼고… 남는 게 없네.</p> : null}
      {s >= 7.2 ? <b className={styles.sfx} data-tone="grey" style={{ '--x': '6%', '--y': '40%', '--r': '-4deg' } as Vars}>하아…</b> : null}
    </>
  );
}

function Ending({ s, onReplay, onLetter }: { s: number; onReplay: () => void; onLetter: () => void }) {
  return (
    <>
      <img className={styles.rooftop} src={CEO_SHOW_MEDIA.rooftop} alt="밤 옥상 난간에 기대어 담배를 들고 한숨 쉬는 그뚠이" draggable={false} />
      <i className={styles.night} aria-hidden />
      <i className={styles.stars} aria-hidden>{STARS.map(index => <i key={index} style={{ '--i': index } as Vars} />)}</i>
      <i className={styles.smoke} aria-hidden>{SMOKE.map(index => <i key={index} style={{ '--i': index } as Vars} />)}</i>
      {s >= 1.6 ? <b className={styles.sighText}>하아……</b> : null}
      <div className={styles.endingCopy}>
        {s >= 3.4 ? <p>만능 엔터테이너는 무슨…</p> : null}
        {s >= 5.2 ? <p>그냥 이것저것 하는 <b>뚠뚠이</b>입니다.</p> : null}
        {s >= 7 ? <p className={styles.tomorrow}>그래도, 내일 또 합니다.</p> : null}
      </div>
      {s >= 8 ? (
        <p className={styles.endingActions}>
          <button type="button" onClick={onReplay}><RotateCcw aria-hidden />다시 보기</button>
          <button type="button" data-primary onClick={onLetter}><ChevronDown aria-hidden />진지한 인사말 읽기</button>
        </p>
      ) : null}
    </>
  );
}

function CoffeeSeal() {
  const { coffee, paused, resetVersion } = useTour();
  const { ref, visible } = useScene<HTMLSpanElement>(.35);
  const [printed, setPrinted] = useState<number | null>(null);
  const reduced = useQuietMotion();
  useEffect(() => {
    if (!visible || paused || coffee !== 'pending') return;
    // Wait for the actual seal to land. Leaving the letter or opening another scene defers the extra print.
    const timer = window.setTimeout(() => {
      if (!document.hidden && takeCoffeeStamp()) setPrinted(resetVersion);
    }, reduced ? 0 : 1360);
    return () => window.clearTimeout(timer);
  }, [visible, paused, coffee, reduced, resetVersion]);
  return (
    <>
      <span ref={ref} className={styles.ink} aria-hidden="true"><Stamp delay={1100}>{SITE_MODE_NAMES.corp.slice(0, 2)}<br />{SITE_MODE_NAMES.corp.slice(2)}</Stamp></span>
      {printed === resetVersion && (
        <span data-tour-coffee="" className={styles.caffeine} role="status">
          <b>결재는 한 건입니다.</b>
          <i data-seal={SITE_MODE_NAMES.corp} />
        </span>
      )}
    </>
  );
}

export default function CeoGreeting() {
  const reduced = useQuietMotion();
  const [{ act, t }, dispatch] = useReducer(playheadReducer, { act: 0, t: 0 });
  const [playing, setPlaying] = useState(true);
  const [run, restart] = useReducer((n: number) => n + 1, 0);
  const { ref: stageRef, visible } = useScene<HTMLDivElement>();
  const letterRef = useRef<HTMLElement>(null);
  const current = CEO_ACTS[act] ?? CEO_ACTS[0]!;
  const last = act === CEO_ACTS.length - 1;
  const finished = last && t >= current.ms;

  const running = playing && visible && !reduced && !finished;
  useEffect(() => {
    if (!running) return;
    const id = window.setInterval(() => dispatch({ type: 'tick' }), TICK_MS);
    return () => window.clearInterval(id);
  }, [running]);

  const goTo = useCallback((index: number) => {
    dispatch({ type: 'go', act: index });
  }, []);

  const replay = useCallback(() => {
    restart();
    goTo(0);
    if (!reduced) setPlaying(true);
  }, [goTo, reduced]);

  const readLetter = useCallback(() => {
    setPlaying(false);
    letterRef.current?.focus({ preventScroll: true });
    letterRef.current?.scrollIntoView({ behavior: reduced ? 'auto' : 'smooth', block: 'start' });
  }, [reduced]);

  const togglePlay = () => {
    if (finished) replay();
    else setPlaying(value => !value);
  };
  const onKeyDown = (event: KeyboardEvent<HTMLDivElement>) => {
    if (event.target !== event.currentTarget || event.altKey || event.metaKey || event.ctrlKey) return;
    if (event.key === 'ArrowRight') { event.preventDefault(); goTo(act + 1); }
    else if (event.key === 'ArrowLeft') { event.preventDefault(); goTo(act - 1); }
    else if (event.key === ' ' && !reduced) { event.preventDefault(); togglePlay(); }
  };

  // 정지 중에 다른 막을 골라도 빈 무대에서 대사를 기다리지 않도록 한다.
  const still = reduced || (!playing && t === 0);
  const time = still ? current.ms : t;
  const s = time / 1000;
  // 의상 전환 직전에는 다음 한 장만 준비한다.
  const nextCostume = current.id === 'opening' && t >= current.ms - 1500
    ? CEO_ROLES[0].image
    : current.id === 'roles' ? CEO_ROLES[Math.floor(t / CEO_ROLE_MS) + 1]?.image : null;

  return (
    <section className={styles.greeting} aria-label="대표인사말">
      <link rel="preload" as="image" fetchPriority="high" href={CEO_SHOW_MEDIA.star} />
      {running && nextCostume && <link rel="preload" as="image" href={nextCostume} />}

      <div className={styles.controls}>
        <div className={styles.playbill}>
          <strong aria-live="polite" aria-atomic="true">{act + 1}막 / {CEO_ACTS.length}막 · {current.label}</strong>
          <progress aria-label="원맨쇼 진행률" value={act + time / current.ms} max={CEO_ACTS.length} />
        </div>
        <button type="button" className={styles.toLetter} onClick={readLetter}>건너뛰기 <ChevronDown aria-hidden /></button>
        <button type="button" className={styles.restart} onClick={replay}><RotateCcw aria-hidden />처음부터</button>
        <button type="button" className={styles.ctrl} onClick={() => goTo(act - 1)} disabled={act === 0} aria-label="이전 막"><SkipBack aria-hidden /></button>
        {!reduced && <button type="button" className={styles.ctrl} data-main onClick={togglePlay} aria-label={finished ? '처음부터 다시 보기' : playing ? '일시정지' : '재생'}>
          {finished ? <RotateCcw aria-hidden /> : playing ? <Pause aria-hidden /> : <Play aria-hidden />}
        </button>}
        <button type="button" className={styles.ctrl} onClick={() => goTo(act + 1)} disabled={last} aria-label="다음 막"><SkipForward aria-hidden /></button>
      </div>

      <div className={styles.stageWrap}>
      <div
        ref={stageRef} data-motion-scene data-tour-hero="03"
        className={styles.stage}
        data-act={current.id}
        data-reduced={reduced}
        data-playing={running}
        data-still={still || undefined}
        tabIndex={0}
        role="region"
        aria-roledescription="애니메이션 무대"
        aria-label={`그뚠이 원맨쇼 ${act + 1}막: ${current.label}. 좌우 화살표로 막 이동${reduced ? '' : ', 스페이스로 재생·정지'}`}
        onKeyDown={onKeyDown}
      >
        <i className={styles.backdrop} aria-hidden />
        <i className={styles.spot} aria-hidden />
        <i className={styles.valance} aria-hidden />
        <div className={styles.act} key={`${current.id}-${run}`}>
          {current.id === 'opening' ? <Opening s={s} /> : null}
          {current.id === 'roles' ? <Roles s={s} t={time} /> : null}
          {current.id === 'org' ? <Org s={s} /> : null}
          {current.id === 'day' ? <Day t={time} /> : null}
          {current.id === 'reality' ? <Reality s={s} t={time} /> : null}
          {current.id === 'partner' ? <Partner s={s} /> : null}
          {current.id === 'gig' ? <Gig s={s} /> : null}
          {current.id === 'tutor' ? <Tutor s={s} /> : null}
          {current.id === 'payslip' ? <Payslip s={s} t={time} /> : null}
          {current.id === 'ending' ? <Ending s={s} onReplay={() => { replay(); stageRef.current?.focus(); }} onLetter={readLetter} /> : null}
        </div>
        <p className={styles.badge}><span>{reduced ? '수동' : finished ? '끝' : running ? 'LIVE' : '정지'}</span>그뚠이 원맨쇼 · {act + 1}/{CEO_ACTS.length}막</p>
      </div>
      </div>

      <div className={styles.controls}>
        <TourCue egg="03A" label="손바닥 표식 살펴보기" plain className={styles.applause}>
          <svg viewBox="0 0 64 56" aria-hidden="true" stroke="#412d34" strokeWidth="2.5" strokeLinejoin="round" strokeLinecap="round" fill="#ffdc83">
            <path d="M8 52Q-2 36 4 29L8 22 7 11Q11 7 14 14L17 22 18 8Q23 4 24 10L25 20 31 10Q37 7 36 15L28 43 23 49Z" fill="#ef9f5b" />
            <path d="M29 50 15 27Q15 19 23 24L29 30 28 10Q32 5 35 11L37 21 39 6Q45 3 46 10V23L51 10Q57 9 57 15L53 26 59 21Q65 19 62 29L52 49Z" />
            <path d="M38 39 35 32 39 35V29L42 33 44 28 46 34 50 31 49 39Q44 43 38 39" stroke="#b93d2e" fill="#b93d2e" />
          </svg>
          짝짝짝
        </TourCue>
        <ol className={styles.chapters}>
          {CEO_ACTS.map((item, index) => (
            <li key={item.id}>
              <button
                type="button"
                aria-current={index === act ? 'step' : undefined}
                data-done={index < act || undefined}
                onClick={() => {
                  goTo(index);
                  stageRef.current?.scrollIntoView({ behavior: reduced ? 'instant' : 'smooth', block: 'nearest' });
                }}
                style={{ '--p': index === act ? Math.min(1, time / item.ms) : index < act ? 1 : 0 } as Vars}
              >
                <small>{index + 1}막</small>{item.label}
              </button>
            </li>
          ))}
        </ol>
      </div>

      <article ref={letterRef} tabIndex={-1} className={styles.letter} aria-labelledby="ceo-greeting-title">
        <p className={styles.letterEyebrow}>MESSAGE FROM THE CEO · 무대 밖에서</p>
        <h2 id="ceo-greeting-title">더 물러설 곳이 없어서,<br />오늘도 그냥 열심히 합니다.</h2>
        <p className={styles.salutation}>안녕하세요. {SITE_MODE_NAMES.corp} 대표 그뚠이입니다.</p>
        <div className={styles.letterBody}>
          <p>무대 위 이야기가 웃자고 만든 풍자 같으셨다면, 죄송하지만 거의 다 실화입니다. 개발도 해 보고, 디자인도 해 보고, 영상도 찍고, 현장에서 시멘트 포대도 날라 봤습니다. 이것저것 다 해 봤고, 딱 그만큼 여러 번 망가져 봤습니다.</p>
          <p>돌아보면 인생 40년이 통째로 부정당한 것 같은 날이 많았습니다. 남은 건 나이와 뱃살뿐이었고, 사업도, 연애도, 애써 쌓아 둔 기반도 하나둘 무너졌습니다. 거창한 꿈을 좇아 여기까지 왔다고 말씀드리고 싶지만, 솔직히는 먹고 살려고 이것저것 하다 보니 여기까지 왔습니다. (뱃살은 아직 협상 중입니다.)</p>
          <p>저는 멋있는 사람이 못 됩니다. 모든 걸 내려놓을 용기도 없는 겁쟁이라서, 대신 하루하루 버티며 살아 보기로 했습니다. 그런데 그 비겁한 버팀이 결국 저를 여기까지 데려왔습니다.</p>
          <p>이제는 더 물러설 곳도, 더 도망갈 곳도 없습니다. 그래서 그냥 열심히 합니다. 망가져 본 사람은 일이 어디서 무너지는지 압니다. 현장에서 구르고, 배달하다 엎어 보고, 밤새 에러와 싸워 본 경험을 전부 쏟아서 맡겨 주신 일이 다시는 무너지지 않도록 끝까지 붙잡겠습니다.</p>
          <p className={styles.closing}>거창한 약속 대신, 오늘 맡은 일 하나를 제대로 끝내는 것부터 하겠습니다.<br />{SITE_MODE_NAMES.corp} 대표로서 이 뚠뚠한 몸으로 끝까지 버티겠습니다. 고맙습니다.</p>
        </div>
        <footer data-motion-scene className={styles.signoff}>
          <span>{SITE_MODE_NAMES.corp} 대표</span>
          <span className={styles.signature}>
            <Image src="/images/corp/founder-story/geuttun-signature.png" alt="그뚠이 손글씨 사인" width={1774} height={887} sizes="360px" className={styles.signatureImage} />
          </span>
          <CoffeeSeal />
        </footer>
      </article>
    </section>
  );
}
