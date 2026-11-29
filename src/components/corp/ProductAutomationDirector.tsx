'use client';

import Image from 'next/image';
import { ArrowRight, Mic, Monitor, Smartphone } from 'lucide-react';
import styled, { keyframes } from 'styled-components';
import ProductAutomationDeskEffects from './ProductAutomationDeskEffects';
import { CommandBubble, CommandHeading, CommandModes, CommandPanel, CommandPortrait } from './productShowreelCommandStyles';
import { SHOWREEL_MEDIA } from './productShowreelMedia';

const MODES = [
  { id: 'pc', label: 'PC 명령', icon: Monitor, title: '클릭 한 번, 맡겨두기.' },
  { id: 'phone', label: '스마트폰', icon: Smartphone, title: '손안에서, 가볍게.' },
  { id: 'voice', label: '음성 명령', icon: Mic, title: '말 한마디면 충분해.' },
] as const;
type CommandMode = (typeof MODES)[number]['id'];
const COMMANDS = [
  ['오늘 들어온 자료 정리해 줘.', '작성된 서류를 보여 줘.', '다음 업무도 이어서 해 줘.'],
  ['이번 달 급여 자료 정리해 줘.', '급여명세서 검토본 보내 줘.', '완성된 명세서를 모아 줘.'],
  ['계약서 초안 만들어 줘.', '발주 내역 확인해 줘.', '확인할 항목만 알려 줘.'],
  ['이번 주 업무보고 정리해 줘.', '출장 신청 내역 보여 줘.', '완성된 보고서 모아 줘.'],
  ['거래 내역으로 계산서 준비해 줘.', '발행할 내용을 보여 줘.', '확인된 발행 결과 정리해 줘.'],
  ['급여이체 내역 준비해 줘.', '검토할 명단을 보여 줘.', '처리 결과를 정리해 줘.'],
  ['안내 메시지 초안 만들어 줘.', '보낼 내용 확인해 줘.', '발송 결과 모아서 알려 줘.'],
  ['주문 내역 정리해 줘.', '결제 상태를 확인해 줘.', '완료된 주문을 모아 줘.'],
  ['반복 입력할 자료 가져와 줘.', '브라우저 작업을 이어 줘.', '처리가 끝나면 알려 줘.'],
  ['오늘 할 일을 나눠서 맡아 줘.', '진행 상황을 한눈에 보여 줘.', '완료된 일부터 보고해 줘.'],
] as const;

export default function ProductAutomationDirector({ elapsedMs, variant, cycle, playing, reducedMotion }: { elapsedMs: number; variant: number; cycle: number; playing: boolean; reducedMotion: boolean }) {
  const phase = Math.min(2, Math.max(0, Math.floor(elapsedMs / 4000)));
  const mode = MODES[phase];
  const command = (COMMANDS[variant] ?? COMMANDS[0])[phase];
  return (
    <CommandPanel data-automation-director data-command-mode={mode.id} $playing={playing} $reducedMotion={reducedMotion}>
      <CommandHeading><span>그뚠이의 업무자동화</span><small>시연</small></CommandHeading>
      <CommandBubble key={`${variant}-${phase}`} data-command-bubble>
        <strong>{mode.title}</strong>
        <p>“{command}”</p>
        <span><i aria-hidden="true" /><span>명령을 업무 흐름으로</span><ArrowRight size={14} aria-hidden="true" /></span>
      </CommandBubble>
      <CommandPortrait role="img" aria-label={`책상에 발을 올리고 담배를 피우며 ${mode.label}으로 업무를 지시하는 그뚠이. ${variant < 4 ? '서류가 날아와 책상 위에 쌓입니다.' : variant < 8 ? '디지털 화면들이 날아와 모니터 주변에 모입니다.' : '모니터 속 봇들이 순서대로 답장합니다.'}`}>
        {MODES.map(({ id }, index) => {
          const source = SHOWREEL_MEDIA.automation[id];
          const moving = index === phase && !reducedMotion;
          return (
            <Pose key={id} data-command-pose={id} data-command-animated={moving} $active={index === phase}>
              <Image src={source} alt="" fill sizes="(max-width: 760px) 150px, 300px" unoptimized draggable={false} />
              {moving && (
                <CommandGesture key={cycle} mode={id} source={source} />
              )}
            </Pose>
          );
        })}
        <ProductAutomationDeskEffects key={`${variant}-${cycle}`} variant={variant} playing={playing} reducedMotion={reducedMotion} />
      </CommandPortrait>
      <CommandModes role="group" aria-label="명령 방식">
        {MODES.map(({ id, label, icon: Icon }, index) => <span key={id} data-active={index === phase}><Icon size={13} aria-hidden="true" />{label}</span>)}
      </CommandModes>
      <Note>{variant < 4 ? '서류는 차곡차곡, 내 책상으로.' : variant < 8 ? '필요한 화면이 알아서 연결돼요.' : '모니터 속 봇들이 답장을 보내요.'}</Note>
    </CommandPanel>
  );
}

const Pose = styled.div<{ $active: boolean }>`
  position: absolute;
  inset: 0;
  opacity: ${({ $active }) => $active ? 1 : 0};
  transition: opacity 500ms cubic-bezier(.25, .65, .3, 1);
  --head-center: 23% 20%;
  --head-prepare: rotate(-2deg);
  --head-action: translate(.4%, .8%) rotate(4deg);
  --head-settle: rotate(-.8deg);

  img { object-fit: contain; object-position: center bottom; }
  &[data-command-animated='true'] img {
    mask-image: radial-gradient(ellipse 13% 20% at var(--head-center), transparent 92%, #000 100%);
  }
  &[data-command-pose='phone'] {
    --head-center: 24% 20%;
    --head-prepare: rotate(-1.7deg);
    --head-action: translate(.9%, 1.15%) rotate(4deg);
    --head-settle: translate(.5%, .4%) rotate(1.5deg);
  }
  &[data-command-pose='voice'] {
    --head-center: 24% 21%;
    --head-prepare: translateY(.6%) rotate(1.5deg);
    --head-action: translate(-.4%, -1%) rotate(-4deg);
    --head-settle: rotate(1.2deg);
  }
`;

const deskGesture = keyframes`
  0%, 11%, 100% { transform: none; }
  24% { transform: var(--head-prepare); }
  38%, 47% { transform: var(--head-action); }
  64% { transform: var(--head-settle); }
  84% { transform: none; }
`;
const commandFeedback = keyframes`
  0%, 34%, 72%, 100% { opacity: 0; transform: scale(.82); }
  44%, 52% { opacity: .95; transform: scale(1); }
  64% { opacity: .19; transform: scale(1.18); }
`;
const HeadMask = styled.svg`
  position: absolute;
  inset: 0;
  width: 100%;
  height: 100%;
  pointer-events: none;
  mask-image: radial-gradient(ellipse 15.5% 23% at var(--head-center), #000 93%, transparent 100%);
`;
const Head = styled.image`
  transform-box: fill-box;
  transform-origin: 24% 28%;
  animation: ${deskGesture} 4s ease-in-out both;
`;
const CommandFeedback = styled.svg`
  position: absolute;
  inset: 0;
  width: 100%;
  height: 100%;
  pointer-events: none;

  path {
    opacity: 0;
    transform-box: fill-box;
    transform-origin: center;
    animation: ${commandFeedback} 4s ease-out both;
  }
`;

const commandMarks: Record<CommandMode, { path: string; color: string }> = {
  pc: { path: 'M83 20h-3v-3m12 3h3v-3M83 27h-3v3m12-3h3v3', color: '#a1d7fc' },
  phone: { path: 'M45 19v-2m3 3 2-2m-1 5h3', color: '#9edbff' },
  voice: { path: 'M40 16q3 3 0 6m4-8q5 5 0 10m4-12q7 7 0 14', color: '#a2eed4' },
};

function CommandGesture({ mode, source }: { mode: CommandMode; source: string }) {
  const { path, color } = commandMarks[mode];
  return (
    <>
      <HeadMask aria-hidden="true" viewBox="0 0 100 75">
        <Head data-character-head={mode} href={source} width="100" height="75" />
      </HeadMask>
      <CommandFeedback aria-hidden="true" viewBox="0 0 100 75">
        <path d={path} fill="none" stroke={color} strokeWidth=".8" strokeLinecap="round" />
      </CommandFeedback>
    </>
  );
}

const Note = styled.p`
  margin: 12px 0 0; color: #a6bdd1; font-size: 11px; line-height: 1.5;
  @container (max-width: 640px) { display: none; }
`;
