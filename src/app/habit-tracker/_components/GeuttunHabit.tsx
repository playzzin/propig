import { useState } from 'react';
import styled, { keyframes } from 'styled-components';
import { ArrowRight, BookOpen, Check, Footprints, GlassWater, Star, Zap } from 'lucide-react';

const pop = keyframes`
  from { transform: translateY(5px) scale(.92); }
  to { transform: none; }
`;

const Sticker = styled.img`
  display: block;
  flex: none;
  object-fit: contain;
  @media (prefers-reduced-motion: no-preference) {
    animation: ${pop} 280ms cubic-bezier(.2, 1.6, .35, 1);
  }
`;

type Mood = 'hello' | 'think' | 'work' | 'fighting' | 'ok' | 'dance';

export function GeuttunSticker({ mood, size }: { mood: Mood; size: number }) {
  return (
    <Sticker key={mood} src={`/images/corp/story/emoticons/thumb/${mood}.webp`}
      width={size} height={size} alt="" />
  );
}

const Coach = styled.div`
  position: relative;
  isolation: isolate;
  grid-row: 1 / 3;
  display: grid;
  place-items: center;
  margin: -12px 0 -12px -16px;
  padding: 6px 26px 6px 16px;
  background: var(--ink);
  clip-path: polygon(0 0, 100% 0, 84% 100%, 0 100%);
  &::before {
    content: '';
    position: absolute;
    z-index: -1;
    inset: 0 3px 0 0;
    clip-path: inherit;
    background: repeating-conic-gradient(at 46% 56%, var(--gold) 0deg 14deg, #fff1ae 14deg 26deg);
  }
  img { filter: drop-shadow(1px 2px white) drop-shadow(1px 1px #090e20); }
  @container (max-width: 460px) {
    padding: 7px 16px 7px 5px;
    img { width: 54px; height: 54px; }
  }
`;

const Caption = styled.span`
  position: relative;
  grid-column: 2 / -1;
  justify-self: start;
  padding: 4px 12px;
  border-radius: 12px;
  background: var(--paper);
  color: var(--ink);
  font-weight: 850;
  font-size: .94rem;
  word-break: keep-all;
  &::before {
    content: '';
    position: absolute;
    top: 50%;
    right: 99%;
    border: 6px solid transparent;
    border-right: 10px solid var(--paper);
    transform: translateY(-50%);
  }
  @container (max-width: 460px) { font-size: .82rem; padding: 4px 7px; }
`;

interface PaceProps {
  completed: number;
  total: number;
  touched: number;
  today: boolean;
}

export function GeuttunPace({ completed, total, touched, today }: PaceProps) {
  const done = completed === total;
  const mood = done ? 'dance' : !today ? 'think' : touched ? 'ok' : 'fighting';
  const line = done ? '다 해냈다! 어깨춤이 절로 나와!'
    : !today ? '이날의 기록을 같이 살펴보자!'
    : !touched ? '오늘은 어떤 습관부터 해 볼까?'
    : total - completed === 1 ? '이제 한 개만 더 하면 끝!'
    : '좋아, 한 칸씩 채워 가자!';
  return (
    <>
      <Coach><GeuttunSticker mood={mood} size={80} /></Coach>
      <Caption>{line}</Caption>
    </>
  );
}

const Welcome = styled.section`
  overflow: hidden;
  isolation: isolate;
  position: relative;
  background: var(--paper);
  color: var(--ink);
  border: 3px solid var(--ink);
  border-radius: 24px;
  box-shadow: 0 0 0 2px var(--paper), 6px 7px 0 var(--ink);
  word-break: keep-all;
  button { cursor: pointer; font-family: inherit; }
  button:focus-visible { outline: 3px solid #2655d2; outline-offset: 3px; }
  @container (max-width: 640px) { border-radius: 18px; border-width: 2px; }
`;

const Strip = styled.div`
  position: relative;
  display: grid;
  grid-template-columns: 53% 47%;
  grid-template-rows: auto auto;
  align-items: center;
  isolation: isolate;
  overflow: hidden;
  color: white;
  background:
    radial-gradient(circle at 44% 115%, #31488b, transparent 65%),
    #141c39;
  border-bottom: 3px solid var(--ink);
  --space: clamp(28px, 3.7cqw, 50px);

  &::before {
    content: '';
    position: absolute;
    inset: 0;
    z-index: -1;
    background: radial-gradient(#ffffff30 1.3px, transparent 1.6px) 0 0 / 9px 9px;
    mask-image: linear-gradient(125deg, #0008, transparent 23%, transparent 38%, #000);
  }
  @container (max-width: 640px) {
    grid-template-columns: 54% 46%;
  }
`;

const Punchline = styled.div`
  padding: var(--space) 0 0 5cqw;
  align-self: end;
  z-index: 1;
  > span {
    display: inline-flex;
    align-items: center;
    gap: 5px;
    margin-bottom: clamp(16px, 1.9cqw, 28px);
    padding: 6px 13px;
    transform: rotate(-3deg);
    background: #73e5ff;
    border: 2px solid var(--ink);
    box-shadow: 3px 3px 0 var(--ink);
    color: var(--ink);
    border-radius: 6px;
    font-size: clamp(13px, 1.4cqw, 19px);
    font-weight: 950;
  }
  h2 {
    margin: 0;
    font-weight: 950;
    letter-spacing: -.06em;
    line-height: 1.1;
    font-size: min(6.1cqw, 82px);
    text-shadow: 0 .065em 0 var(--ink);
    white-space: nowrap;
  }
  em {
    display: inline-block;
    position: relative;
    color: var(--gold);
    font-style: normal;
    transform: rotate(-5deg);
    font-size: 1.12em;
    > svg {
      position: absolute;
      width: 112%;
      height: .24em;
      left: -6%;
      bottom: -.11em;
      color: #ff657d;
    }
  }
  @container (max-width: 640px) {
    padding: 8.5cqw 0 8.5cqw 4cqw;
    align-self: center;
    > span { font-size: clamp(11px, 3.2cqw, 16px); padding: 4px 6px; gap: 3px; }
    > span svg { width: 13px; height: 13px; }
    h2 { font-size: 6.8cqw; line-height: 1.21; }
  }
`;

const SignIn = styled.div`
  grid-column: 1;
  align-self: start;
  margin: clamp(18px, 2cqw, 28px) 6cqw var(--space) 5cqw;
  p {
    margin: 0 0 1.25em;
    font-size: clamp(15px, 1.55cqw, 20px);
    line-height: 1.55;
    font-weight: 600;
    color: #e5ecff;
    text-wrap: balance;
  }
  button {
    min-height: 52px;
    display: inline-flex;
    gap: 11px;
    align-items: center;
    justify-content: center;
    padding: 10px 22px;
    font-weight: 900;
    font-size: clamp(16px, 1.6cqw, 20px);
    color: var(--ink);
    background: var(--gold);
    border: 2px solid var(--ink);
    border-radius: 12px;
    box-shadow: 0 4px 0 var(--ink);
    &:focus-visible { outline-color: #73e5ff; }
    &:disabled { opacity: .7; cursor: wait; }
    &:hover:enabled { background: #ffe67f; }
    &:active:enabled { translate: 0 3px; box-shadow: 0 1px 0 var(--ink); }
  }
  small { display: block; margin-top: 10px; }
  @container (max-width: 640px) {
    grid-column: 1 / -1;
    padding: 16px 5cqw 20px;
    margin: 0;
    border-top: 2px solid var(--ink);
    background: #131e41;
    p { font-size: 14px; text-align: center; margin-bottom: 12px; }
    button { width: 100%; min-height: 46px; }
  }
`;

// One transparent four-frame sprite. The pose follows the local checklist, even with motion off.
const Art = styled.div`
  grid-area: 1 / 2 / 3 / 3;
  position: absolute;
  inset: 0 0 0 -8cqw;
  height: 100%;
  background: var(--ink);
  clip-path: polygon(18% 0, 100% 0, 100% 100%, 0 100%);
  isolation: isolate;
  &::before {
    content: '';
    position: absolute;
    inset: 0 0 0 4px;
    clip-path: inherit;
    z-index: -1;
    background:
      radial-gradient(circle, #cc700635 1.3px, transparent 1.7px) 0 0 / 8px 8px,
      repeating-conic-gradient(from -8deg at 54% 58%, #fff2a6 0deg 8deg, transparent 8deg 21deg),
      var(--gold);
  }
  &::after {
    content: '';
    position: absolute;
    z-index: -1;
    width: 43%;
    height: 5%;
    bottom: 6%;
    left: 31%;
    border-radius: 50%;
    background: #94500038;
  }
  > svg { position: absolute; inset: 0; width: 100%; height: 100%; }
  @container (max-width: 640px) {
    grid-row: 1 / 2;
    inset-inline-start: -4cqw;
    &::before { left: 2px; background-size: 5px 5px, auto; }
  }
`;

const Figure = styled.span`
  position: absolute;
  height: 84%;
  max-height: 38cqw;
  aspect-ratio: 1;
  bottom: 4%;
  left: 52%;
  translate: -50% 0;
  overflow: hidden;
  filter: drop-shadow(3px 3px white) drop-shadow(-3px -2px white) drop-shadow(3px 4px #090e20);
  img {
    display: block;
    width: 400%;
    max-width: none;
    height: 100%;
    @media (prefers-reduced-motion: no-preference) { animation: ${pop} 260ms ease-out; }
  }
  @container (max-width: 640px) {
    height: 73%;
    max-height: none;
    bottom: 4%;
    left: 55%;
    filter: drop-shadow(1px 2px white) drop-shadow(-1px -1px white) drop-shadow(2px 2px #090e20);
  }
`;

const Bubble = styled.span`
  position: absolute;
  top: 8%;
  right: 5%;
  transform: rotate(7deg);
  border: 3px solid var(--ink);
  border-radius: 50%;
  background: white;
  color: var(--ink);
  font-size: clamp(14px, 1.7cqw, 24px);
  font-weight: 950;
  line-height: 1.22;
  padding: .75em 1em;
  text-align: center;
  white-space: pre-line;
  box-shadow: 3px 3px 0 var(--ink);
  &::after {
    content: '';
    position: absolute;
    left: 13%;
    bottom: -.35em;
    width: .9em;
    height: .9em;
    background: white;
    border: inherit;
    border-top: 0;
    border-right: 0;
    transform: skew(-26deg, -16deg);
  }
  @container (max-width: 640px) {
    top: 4%;
    right: 5%;
    padding: .36em .8em;
    border-width: 2px;
    font-size: clamp(11px, 3.25cqw, 17px);
    white-space: normal;
    &::after { width: .6em; height: .6em; }
  }
`;

const Practice = styled.div`
  padding: clamp(20px, 2.6cqw, 36px) 4.2cqw clamp(24px, 3.2cqw, 40px);
  > header {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    gap: 5px 14px;
    margin-bottom: 18px;
  }
  h3 { margin: 0; font-size: clamp(18px, 2cqw, 26px); letter-spacing: -.035em; font-weight: 950; }
  p { margin: 0; color: #525362; font-size: clamp(13px, 1.25cqw, 16px); font-weight: 650; }
  output { display: flex; gap: 5px; align-items: center; margin-left: auto; font-weight: 950; font-size: 18px; }
  > div {
    display: grid;
    grid-template-columns: repeat(3, minmax(0, 1fr));
    gap: clamp(12px, 1.6cqw, 24px);
  }
  @container (max-width: 740px) {
    p { order: 1; width: 100%; }
    > header { margin-bottom: 14px; }
    output { font-size: 15px; }
  }
  @container (max-width: 540px) {
    > div { grid-template-columns: 1fr; gap: 10px; }
  }
`;

const TryButton = styled.button`
  display: flex;
  align-items: center;
  gap: clamp(8px, 1.1cqw, 18px);
  min-height: clamp(54px, 6.5cqw, 84px);
  padding: 8px clamp(10px, 1.65cqw, 22px);
  border: 2px solid var(--ink);
  border-radius: 13px;
  background: white;
  color: var(--ink);
  box-shadow: 3px 3px 0 var(--ink);
  font-size: clamp(14px, 1.55cqw, 20px);
  font-weight: 850;
  text-align: left;
  > svg {
    flex: none;
    height: clamp(32px, 3.7cqw, 48px);
    width: auto;
    padding: 6px;
    border-radius: 50%;
    background: #b5eaff;
  }
  &:nth-child(2) > svg { background: #ffc0cd; }
  &:nth-child(3) > svg { background: #d5caff; }
  > span {
    margin-left: auto;
    flex: none;
    display: grid;
    place-items: center;
    width: 25px;
    height: 25px;
    border: 2px solid var(--ink);
    border-radius: 7px;
    background: white;
    svg { visibility: hidden; }
  }
  &:hover { background: #fff3c2; }
  &[aria-pressed='true'] {
    background: #d5f9e7;
    box-shadow: 1px 1px 0 var(--ink);
    translate: 2px 2px;
    > span { background: #42d392; }
    > span svg { visibility: visible; }
  }
  @container (max-width: 540px) {
    min-height: 50px;
    padding: 6px 12px;
    font-size: 15px;
  }
`;

const samples = [
  { label: '물 한 잔 마시기', icon: GlassWater },
  { label: '10분 걷기', icon: Footprints },
  { label: '책 한 쪽 읽기', icon: BookOpen },
];

const poses = [
  { frame: 0, line: '나랑 딱\n세 개만!', alt: '빨간 머리띠를 고쳐 매는 그뚠이' },
  { frame: 1, line: '슬슬 몸이\n풀린다!', alt: '두 주먹을 불끈 쥔 그뚠이' },
  { frame: 3, line: '이제 딱\n하나 남았다!', alt: '활짝 웃는 그뚠이' },
  { frame: 2, line: '다 했다!\n만세!', alt: '두 발을 띄고 환호하는 그뚠이' },
];

interface WelcomeProps {
  view: 'daily' | 'stats' | 'manage';
  onLogin: () => void;
  configured: boolean;
  loading: boolean;
}

export function GeuttunWelcome({ view, onLogin, configured, loading }: WelcomeProps) {
  // Practice belongs to this guest view only. Never seed or persist a workspace.
  const [checked, setChecked] = useState(() => samples.map(() => false));
  const count = checked.filter(Boolean).length;
  const pose = poses[count];
  const help = {
    daily: '로그인하면 매일의 습관을 기록하고 주간·월간 통계로 확인할 수 있어요.',
    stats: '로그인하면 주간·월간 달성률과 가장 오래 이어 온 습관을 볼 수 있어요.',
    manage: '로그인하면 나만의 습관을 만들고 목표와 기록 방식을 정할 수 있어요.',
  };

  return (
    <Welcome aria-label="그뚠이와 습관 시작하기">
      <Strip>
        <Punchline>
          <span><Zap size={17} fill="currentColor" aria-hidden="true" />그뚠이의 습관 도전</span>
          <h2>작심삼일도<br />세 번이면 <em>9일!
            <svg viewBox="0 0 130 20" fill="currentColor" aria-hidden="true">
              <path d="M2 12Q58 -4 129 5L125 10Q51 7 6 18ZM42 16Q97 9 119 13L112 17Q80 14 46 20Z" />
            </svg>
          </em></h2>
        </Punchline>
        <Art>
          <svg viewBox="0 0 540 400" fill="white" stroke="#090e20" strokeWidth="3" strokeLinejoin="round" aria-hidden="true">
            <path d="M111 75l18 38 37 13-37 11-12 39-11-39-32-9 32-13z" />
            <path d="M449 260l13 25 25 7-23 9-9 26-10-24-25-7 24-9z" fill="#ff7688" />
            <path d="M157 45l6 14 14 5-14 4-5 15-6-15-14-4 14-5zM416 206l6 13 14 4-13 6-5 15-6-14-14-4 14-6z" />
            <path d="M126 257l-28 44 24-5-14 39 47-57-24 4 17-29z" fill="#72e4ff" />
          </svg>
          <Figure>
            <img key={count} src="/images/corp/story/emoticons/fighting.webp" alt={pose.alt}
              style={{ translate: `${-25 * pose.frame}%` }} fetchPriority="high" />
          </Figure>
          <Bubble>{pose.line}</Bubble>
        </Art>
        <SignIn>
          <p>{help[view]}</p>
          <button type="button" onClick={onLogin} disabled={!configured || loading}>
            Google 로그인 <ArrowRight size={21} strokeWidth={2.6} aria-hidden="true" />
          </button>
          {!configured && <small>Firebase 환경 설정이 필요합니다.</small>}
        </SignIn>
      </Strip>
      <Practice role="group" aria-label="습관 체크 체험">
        <header>
          <h3>직접 체크해 보세요</h3>
          <p>연습용이라 기록은 저장되지 않아요.</p>
          <output aria-label="연습 완료"><Star size={21} fill="#ffd84d" aria-hidden="true" /> {count} / {samples.length}</output>
        </header>
        <div>
          {samples.map(({ label, icon: Icon }, index) => (
            <TryButton key={label} type="button" aria-pressed={checked[index]}
              onClick={() => setChecked((prev) => prev.map((value, i) => i === index ? !value : value))}>
              <Icon aria-hidden="true" />{label}
              <span><Check size={19} strokeWidth={3.5} aria-hidden="true" /></span>
            </TryButton>
          ))}
        </div>
      </Practice>
    </Welcome>
  );
}
