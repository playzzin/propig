'use client';

import { useEffect, useRef, useState } from 'react';
import { useQuietMotion, useScene } from '../motion/Motion';
import type { FilmShot, PartnershipStoryId } from '../partnershipStory';
import { Cat } from './StudioArt';
import { TourCue, useClue, useTour } from './Tour';
import s from './PartnerExtras.module.css';

interface ExtrasProps {
  id: PartnershipStoryId;
  kind: FilmShot['kind'];
  take: number;
  paused: boolean;
}

function FirstCustomer({ kind }: Pick<ExtrasProps, 'kind'>) {
  return (
    <>
      <div className={s.set}>
        <div key={kind === 'sum' || kind === 'end' ? 'sale' : 'preview'} className={s.store} aria-hidden="true">
          <span className={s.rollingDoor} />
          <span className={s.eaves} />
          <span className={s.offer} />
          <span className={s.customer}><Cat pose="run" /></span>
        </div>
        <TourCue plain egg="06A" label="발도장이 찍힌 빈 그릇 살펴보기" className={s.dish}>
          <svg viewBox="0 0 100 65" fill="#fc7159" stroke="#142437" strokeWidth="3.5" strokeLinejoin="round" aria-hidden="true">
            <ellipse cx="50" cy="56" rx="46" ry="7" fill="#192235" opacity=".19" stroke="none" />
            <path d="M17 14H83L97 50Q52 63 3 50Z" />
            <path d="M9 43Q50 54 91 43" fill="none" />
            <ellipse cx="50" cy="14" rx="33" ry="11" fill="#fff8e8" />
            <path d="M26 17Q50 5 74 17" fill="#f3dbb8" stroke="none" />
            <g fill="#fffdf6" stroke="none">
              <circle cx="40" cy="35" r="2.6" /><circle cx="45" cy="30" r="3" />
              <circle cx="54" cy="30" r="3" /><circle cx="60" cy="35" r="2.6" />
              <path d="M43 40Q50 28 57 40C59 48 52 42 50 43S40 47 43 40" />
            </g>
          </svg>
        </TourCue>
      </div>
      <p className={s.message}>
        <b>어떤 고객 문제를 함께 풀까요?</b>
        겪은 일과 맡을 역할을 나눠 적고 작은 시험부터 제안해 보세요.
      </p>
    </>
  );
}

export function Cricket() {
  return (
    <svg viewBox="0 0 152 125" fill="none" stroke="#172637" strokeWidth="5" strokeLinecap="round" strokeLinejoin="round">
      <path d="M78 72Q89 9 122 14M86 79Q91 44 148 31" />
      <path d="M8 88Q6 63 58 55L87 80Q53 119 8 88Z" fill="#0d766b" />
      <path d="M10 86Q38 57 74 69" stroke="#68deac" />
      <path d="M54 81Q22 50 14 60L27 102H9M53 82L29 111H12M74 90L84 109H96M86 89L102 104H112" />
      <circle cx="89" cy="67" r="32" fill="#8fd47c" />
      <path d="M66 44Q98 22 114 49" stroke="#c3ed94" strokeWidth="4" />
      <ellipse cx="87" cy="61" rx="4" ry="6" fill="#172637" />
      <ellipse cx="106" cy="61" rx="4" ry="6" fill="#172637" />
      <path d="M92 75Q98 83 104 75" strokeWidth="4" />
      <path d="M72 71H77" stroke="#ff8f57" />
    </svg>
  );
}

export function Soda() {
  return (
    <svg viewBox="0 0 72 126" stroke="#16273a" strokeWidth="4" strokeLinejoin="round" fill="#fed15b">
      <path d="M26 23L30 5H52V12H37L35 25" fill="#ff735b" />
      <path d="M6 32H66L56 119Q36 126 16 119Z" />
      <path d="M10 54H62L58 101H14Z" fill="#ff8461" />
      <path d="M8 21H64L70 34H2Z" fill="#fffaee" />
      <circle cx="36" cy="78" r="16" fill="#fffaee" />
      <path d="M30 71V77M42 71V77M30 82Q36 89 42 82" strokeWidth="3" strokeLinecap="round" fill="none" />
    </svg>
  );
}

const formats = { comic: '웹툰', short: '세로 영상' };
type Format = keyof typeof formats;

function MediaTest({ kind }: Pick<ExtrasProps, 'kind'>) {
  const [unlocked, reveal] = useClue('07B');
  const [format, setFormat] = useState<Format | null>(null);
  const [take, setTake] = useState(0);
  const promo = kind === 'sum' || kind === 'end';
  function choose(value: Format) {
    if (format && format !== value) reveal();
    setFormat(value);
    setTake(n => n + 1);
  }
  return (
    <>
      <div className={s.set} data-sky="">
        <div className={s.editor} data-format={format || 'preview'} key={take || (promo ? 'promo' : 'opening')} aria-hidden="true">
          <span className={s.flyer}>
            <i><img src="/images/corp/story/emoticons/thumb/cry.webp" alt="" width={192} height={192} /></i>
            <i />
            <i><img src="/images/corp/story/emoticons/thumb/lol.webp" alt="" width={192} height={192} /></i>
          </span>
          <span className={s.soda}><Soda /></span>
          {format !== 'comic' && <span className={s.fizz}><i /><i /><i /></span>}
        </div>
        <div className={s.model}>
          <img src="/images/corp/story/emoticons/thumb/base.webp" alt="" width={192} height={192} />
          <b aria-hidden="true">광고</b>
        </div>
        <TourCue plain egg="07A" label="광고판의 세탁 라벨 살펴보기" className={s.care}>
          <svg viewBox="0 0 70 70" fill="#fffaf0" stroke="#16273a" strokeWidth="3" strokeLinejoin="round" aria-hidden="true">
            <path d="M16 6L62 14 55 63 8 54Z" />
            <path d="M16 16L61 24" strokeDasharray="4 4" />
            <path d="M22 26L22 43 44 47 49 31M22 32Q31 30 34 35T47 36" fill="none" strokeLinecap="round" />
          </svg>
        </TourCue>
        <span className={s.fan} aria-hidden="true"><Cricket /></span>
        {unlocked && (
          <TourCue plain egg="07B" label="귀뚜라미 옆 자막 말풍선 살펴보기" className={s.subtitles}>
            <svg viewBox="0 0 70 58" fill="#fffefa" stroke="#172637" strokeWidth="4" strokeLinejoin="round" aria-hidden="true">
              <path d="M12 4H58Q66 4 66 12V35Q66 43 58 43H44L33 54 30 43H12Q4 43 4 35V12Q4 4 12 4Z" />
              <path d="M14 18H24M31 18H55M14 29H39M46 29H55" strokeLinecap="round" />
            </svg>
          </TourCue>
        )}
      </div>
      <div className={s.message}>
        <b>어떤 상품을 어느 채널에서 보여 줄까요?</b>
        <div className={s.examples} role="group" aria-label="광고 예시">
          {(['comic', 'short'] as const).map(value => (
            <button key={value} type="button" data-ad-example={value} aria-pressed={value === format}
              data-viewed={unlocked || value === format || undefined} onClick={() => choose(value)}>
              {formats[value]}
            </button>
          ))}
          <span role="status" aria-atomic="true">
            예시 {unlocked ? 2 : format ? 1 : 0}/2
            {format && <span className={s.voice}>{format === 'comic'
              ? '웹툰. 울던 그뚠이가 한 모금 마시고 활짝 웃어요.'
              : '세로 영상. 같은 음료에서 탄산 방울이 올라와요.'}</span>}
          </span>
        </div>
      </div>
    </>
  );
}

export function Moth() {
  return (
    <svg viewBox="0 0 148 122" stroke="#19293a" strokeWidth="4.5" fill="#fad183" strokeLinejoin="round" strokeLinecap="round">
      <path d="M68 73C20 138 0 80 30 60C-14 25 8-21 67 45M80 73C128 138 148 80 118 60C162 25 140-21 81 45" />
      <path d="M19 34Q42 48 49 62Q34 62 28 53M129 34Q106 48 99 62Q114 62 120 53" stroke="#af562f" fill="none" />
      <path d="M62 46Q47 24 53 18M86 46Q101 24 95 18M65 84L53 106M83 84L95 106" fill="none" />
      <ellipse cx="74" cy="74" rx="15" ry="26" fill="#965d43" />
      <circle cx="74" cy="54" r="21" fill="#fff7da" />
      <path d="M65 51V57M82 51V57" />
      <path d="M58 43L70 48M90 43L78 48" strokeWidth="3" />
      <circle cx="37" cy="83" r="6" fill="#e65d42" /><circle cx="111" cy="83" r="6" fill="#e65d42" />
    </svg>
  );
}

export function Glass() {
  return (
    <svg viewBox="0 0 120 122" stroke="#16273a" strokeWidth="5" strokeLinecap="round">
      <path d="M71 71L106 106" strokeWidth="19" />
      <path d="M82 82L106 106" stroke="#ffb444" strokeWidth="10" />
      <circle cx="45" cy="45" r="38" fill="#d5f7ff" fillOpacity=".3" strokeWidth="13" />
      <circle cx="45" cy="45" r="38" fill="none" stroke="#ffda76" strokeWidth="6" />
      <path d="M24 42Q27 30 38 25" stroke="white" />
    </svg>
  );
}

function Pitch({ kind, take }: Pick<ExtrasProps, 'kind' | 'take'>) {
  const [unlocked, reveal] = useClue('08B');
  // A reset while the closing frame is still on screen must not immediately unlock the moth again.
  const counted = useRef(-1);
  useEffect(() => {
    if (kind !== 'end' || take === counted.current) return;
    counted.current = take;
    reveal();
  }, [kind, take, reveal]);
  return (
    <>
      <div className={s.set} data-room="">
        <div className={s.spotlight} key={kind === 'end' ? 'audit' : 'pitch'} aria-hidden="true">
          <span className={s.plans}><i>?</i></span>
          <span className={s.glass}><Glass /></span>
          <span className={s.moth}><Moth /></span>
        </div>
        <TourCue plain egg="08A" label="계획서의 빈 종이 탭 살펴보기" className={s.tab}>
          <svg viewBox="0 0 74 62" stroke="#16273a" strokeWidth="3.5" strokeLinejoin="round" aria-hidden="true">
            <path d="M5 14H51Q58 14 58 21V28H68V56H5Z" fill="#fffaf0" />
            <path d="M14 8H62Q70 8 70 16V37H14Z" fill="#ffe180" />
            <path d="M5 44H41" strokeDasharray="4 4" />
          </svg>
        </TourCue>
        <span className={s.bank} aria-hidden="true">
          <svg viewBox="0 0 130 103" fill="#f89b93" stroke="#16273a" strokeWidth="4.5" strokeLinejoin="round" strokeLinecap="round">
            <path d="M103 44Q131 48 123 28C113 16 106 44 126 37" strokeWidth="4" fill="none" />
            <path d="M22 46C32 1 99 8 110 41Q117 62 98 76V96H78L76 85H53L49 96H30V77Q10 63 22 46Z" />
            <rect x="7" y="46" width="25" height="25" rx="10" fill="#ed786b" />
            <path d="M12 55V61M22 55V61M38 25L31 8Q44 4 53 20M41 43V47M65 26H84" />
          </svg>
        </span>
        {unlocked && (
          <TourCue plain egg="08B" label="저금통 아래 날개 그림자 살펴보기" className={s.shadow}>
            <Moth />
          </TourCue>
        )}
      </div>
      <div className={s.message}>
        <div className={s.branches}><span>현재 확인한 것</span><span>앞으로 검증할 것</span></div>
        <b>가장 먼저 확인할 질문은 뭔가요?</b>
        투자 문의에 관심 분야와 질문 하나를 적어 주세요.
      </div>
    </>
  );
}

export function NoodleCup() {
  return (
    <svg viewBox="0 0 100 108" stroke="#16273a" fill="#ed563a" strokeWidth="4" strokeLinejoin="round" strokeLinecap="round">
      <path d="M6 16H94L81 95Q49 108 19 95Z" />
      <path d="M9 34Q50 43 91 34L85 74Q50 82 15 74Z" fill="#ffcd56" />
      <path d="M18 39L26 93" stroke="#ffedaa" strokeOpacity=".6" />
      <path d="M32 62L37 52 45 57 52 47 59 57 68 50" fill="none" strokeWidth="6" />
      <ellipse cx="50" cy="16" rx="47" ry="13" fill="#fff6cd" />
      <path d="M19 16Q50 4 82 16Q50 8 19 16" fill="#d69b39" stroke="#b37f36" strokeWidth="2" />
    </svg>
  );
}

function EmergencyRations({ kind }: Pick<ExtrasProps, 'kind'>) {
  return (
    <>
      <div className={s.set} data-safe="">
        <div key={kind === 'end' || kind === 'receipt' ? 'receipt' : 'preview'} className={s.safe} aria-hidden="true">
          <span className={s.hinge} />
          <span className={s.handle}><i /></span>
          <span className={s.paper} />
        </div>
        <div className={s.cup} aria-hidden="true"><NoodleCup /></div>
        <TourCue plain egg="09A" label="비상 라면 뚜껑 끝 살펴보기" className={s.lid}>
          <svg viewBox="0 0 94 55" stroke="#192638" strokeWidth="3" fill="#fdc646" strokeLinejoin="round" aria-hidden="true">
            <path d="M4 15Q34-5 76 9L90 4Q95 12 86 20Q57 28 49 51Q32 16 4 15Z" />
            <path d="M4 15Q37 17 49 51Q33 43 4 15" fill="#fff3cf" />
            <path d="M66 18Q78 18 83 9" strokeLinecap="round" />
          </svg>
        </TourCue>
      </div>
      <p className={s.message}>
        <b>후원은 어떻게 문의하나요?</b>
        희망하는 후원 방식과 공개 범위를 적어 메일 앱에서 직접 보내 주세요.
      </p>
    </>
  );
}

const room = { business: '06', advertising: '07', investment: '08', sponsorship: '09' };

export function PartnerExtras({ id, kind, take, paused }: ExtrasProps) {
  const { ref, seen, visible } = useScene<HTMLDivElement>(.2);
  const quiet = useQuietMotion();
  const { resetVersion } = useTour();
  return (
    <div className={s.wrap} ref={ref} data-motion-scene="" data-tour-hero={room[id]}
      data-animate={(seen && !quiet) || undefined} data-rest={(!visible || paused) || undefined}>
      <div className={s.reel}>
        {id === 'business' && <FirstCustomer kind={kind} />}
        {id === 'advertising' && <MediaTest kind={kind} key={resetVersion} />}
        {id === 'investment' && <Pitch kind={kind} take={take} />}
        {id === 'sponsorship' && <EmergencyRations kind={kind} />}
      </div>
    </div>
  );
}

export function SynergyBookmark() {
  const { resetVersion } = useTour();
  return <Dictionary key={resetVersion} />;
}

function Dictionary() {
  const [discovered] = useClue('06B');
  const [opened, setOpened] = useState<boolean>();
  const [count, setCount] = useState(0);
  const word = useRef<HTMLDivElement>(null);
  const expanded = opened ?? discovered;

  // The third press opens the shared player. Keep Enter and Space on the same word.
  useEffect(() => {
    if (count === 2) word.current?.querySelector('button')?.focus({ preventScroll: true });
  }, [count]);

  return (
    <div className={s.dictionary}>
      <button type="button" data-synergy-bookmark="" aria-expanded={expanded} className={s.bookmark}
        onClick={() => setOpened(!expanded)}>
        <svg width="18" height="28" viewBox="0 0 18 28" aria-hidden="true">
          <path d="M2 2H16V26L9 20 2 26Z" fill="#f0694e" stroke="#172637" strokeWidth="2" strokeLinejoin="round" />
          <path d="M6 8H12" stroke="#fff1c9" strokeWidth="2" />
        </svg>
        연습용 사전
      </button>
      {expanded && (
        <div className={s.entry} ref={word}>
          {count === 2 || discovered ? (
            <TourCue plain egg="06B" label="시너지 견본" className={s.sample}>시너지</TourCue>
          ) : (
            <button type="button" className={s.sample} aria-label="시너지 견본" onClick={() => setCount(n => n + 1)}>
              시너지
            </button>
          )}
          <span role="status" aria-atomic="true">
            {discovered ? '회의록 완성' : (['견본을 골라요', '좋습니다', '구체적으로는요?'] as const)[count]}
            <b>{discovered ? 3 : count}/3</b>
          </span>
        </div>
      )}
    </div>
  );
}

export function PaperClip() {
  return (
    <svg viewBox="0 0 54 95" fill="none" strokeLinecap="round" strokeLinejoin="round">
      <path d="M45 67V23C45-1 9-1 9 23V73C9 93 36 93 36 73V29C36 19 22 19 22 29V64" stroke="#152537" strokeWidth="11" />
      <path d="M45 67V23C45-1 9-1 9 23V73C9 93 36 93 36 73V29C36 19 22 19 22 29V64" stroke="#77dce1" strokeWidth="5" />
    </svg>
  );
}

export function ClipCue() {
  return (
    <TourCue egg="09B" plain label="영수증 보관함의 종이 클립 살펴보기" className={s.clip}>
      <PaperClip />
    </TourCue>
  );
}
