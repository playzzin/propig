'use client';

import Image from 'next/image';
import { Monitor, ReceiptText, Smartphone } from 'lucide-react';
import styled, { keyframes } from 'styled-components';
import { CommandBubble, CommandHeading, CommandModes, CommandPanel, CommandPortrait } from './productShowreelCommandStyles';

const steps = [
  { id: 'web', label: '웹 주문', Icon: Monitor },
  { id: 'app', label: '앱 출고', Icon: Smartphone },
  { id: 'erp', label: 'ERP 정산', Icon: ReceiptText },
] as const;

type Props = {
  variant: number;
  feature: string;
  line: string;
  playing: boolean;
  reducedMotion: boolean;
};

export default function ProductWebJourney({ variant, feature, line, playing, reducedMotion }: Props) {
  const activeStep = steps[variant]?.id ?? steps[0].id;

  return (
    <CommandPanel data-product-web-journey $playing={playing} $reducedMotion={reducedMotion}>
      <CommandHeading>그뚠이</CommandHeading>
      <Speech data-command-bubble>
        <strong>{feature}</strong>
        <p data-web-dialogue aria-live={playing ? 'off' : 'polite'} aria-atomic="true">{line}</p>
      </Speech>
      <Mascot>
        <Image src="/images/corp/products/global/ceo-journey.webp" alt="파란 재킷을 입고 마이크를 든 그뚠이"
          width={384} height={384} unoptimized draggable={false} />
        <Memo data-journey-note data-note-stop={activeStep} aria-hidden="true" />
      </Mascot>
      <Route role="group" aria-label="웹 주문에서 ERP 정산까지">
        {steps.map(({ id, label, Icon }) => (
          <span key={id} data-journey-step={id} data-active={id === activeStep} aria-current={id === activeStep ? 'step' : undefined}>
            <Icon size={13} strokeWidth={1.7} aria-hidden="true" />{label}
          </span>
        ))}
      </Route>
    </CommandPanel>
  );
}

const Mascot = styled(CommandPortrait)`
  justify-self: center;
  width: min(100%, 210px);
  aspect-ratio: 1;
  isolation: isolate;

  img {
    display: block;
    width: 100%;
    height: auto;
    mask-image: radial-gradient(ellipse 69% 64% at 50% 49%, #000 56%, transparent 90%);
  }
  @container (max-width: 640px) { width: min(100%, 96px); }
`;

const Speech = styled(CommandBubble)`
  min-height: 88px;
  strong { color: #284d3f; }
  p { min-height: 0; }
  @container (max-width: 640px) {
    align-self: end; min-height: 60px;
    &::after { top: 22px; }
    p { font-size: 13px; }
  }
`;

const memoArrival = keyframes`
  0% { transform: translate(-28px, 10px) rotate(-24deg); }
  42% { transform: translate(-12px, -12px) rotate(20deg); }
  76% { transform: translate(2px, 2px) rotate(5deg); }
  100% { transform: rotate(13deg); }
`;

const Memo = styled.span`
  position: absolute;
  top: 22%;
  right: 7%;
  width: clamp(11px, 2cqw, 18px);
  aspect-ratio: 1;
  border-radius: 2px;
  background: #ffdc74;
  box-shadow: 0 2px 5px #08172b99;
  transform: rotate(13deg);
  animation: ${memoArrival} 1.1s ease-out;

  &::after {
    content: '';
    position: absolute;
    inset: 28% 18%;
    background: repeating-linear-gradient(90deg, #805116 0 1px, transparent 1px 2px, #805116 2px 4px, transparent 4px 5px);
  }
`;

const Route = styled(CommandModes)`
  justify-content: flex-start;
`;
