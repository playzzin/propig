'use client';

import Image from 'next/image';
import { Globe2, Monitor, Smartphone } from 'lucide-react';
import styled, { keyframes } from 'styled-components';

const steps = [
  { id: 'web', label: '웹 개발', Icon: Monitor },
  { id: 'app', label: '앱 개발', Icon: Smartphone },
  { id: 'global', label: '글로벌', Icon: Globe2 },
] as const;

export default function ProductWebJourney({ variant, staticMotion }: { variant: number; staticMotion: boolean }) {
  const activeStep = steps[variant]?.id ?? steps[0].id;

  return (
    <Journey data-product-web-journey data-static-motion={staticMotion} role="group" aria-label="개발 서비스 연결 흐름">
      <Mascot aria-hidden="true">
        <Image src="/images/corp/products/global/ceo-journey.webp" alt="" width={384} height={384} unoptimized />
      </Mascot>
      <Route>
        <Track aria-hidden="true">
          <Note data-journey-note data-note-stop={activeStep} />
        </Track>
        <Stations>
          {steps.map(({ id, label, Icon }) => (
            <Station key={id} data-journey-step={id} aria-current={id === activeStep ? 'step' : undefined}>
              <Icon strokeWidth={1.7} aria-hidden="true" />
              <span>{label}</span>
            </Station>
          ))}
        </Stations>
      </Route>
    </Journey>
  );
}

const fly = keyframes`
  0%, 11% { left: 0%; transform: translate(-50%, -50%) rotate(-9deg); }
  24% { left: 26%; transform: translate(-50%, calc(-50% - 7px)) rotate(14deg); }
  40%, 50% { left: 50%; transform: translate(-50%, -50%) rotate(-7deg); }
  64% { left: 76%; transform: translate(-50%, calc(-50% - 8px)) rotate(14deg); }
  80% { left: 100%; transform: translate(-50%, -50%) rotate(9deg); }
  91%, 100% { left: 100%; transform: translate(-50%, -50%) rotate(-9deg); }
`;

const point = keyframes`
  0%, 13%, 100% { transform: none; }
  25% { transform: translateY(-3px) rotate(5deg) scale(1.04); }
  42% { transform: rotate(-3deg) scale(.98); }
  65% { transform: translateY(-3px) rotate(4deg) scale(1.04); }
  82% { transform: none; }
`;

const Journey = styled.div`
  position: relative;
  display: grid;
  grid-template-columns: clamp(48px, 22%, 82px) minmax(0, 1fr);
  align-items: stretch;
  gap: 6px;
  height: 112px;
  min-width: 0;
  width: 100%;
  overflow: hidden;
  border: 1px solid #355a70;
  border-radius: 14px;
  padding: 8px 8px 0;
  background: #0e2336;

  @container (max-width: 620px) {
    height: 92px;
    padding: 7px 7px 0;
  }
`;

const Mascot = styled.div`
  position: relative;
  align-self: end;
  width: 100%;
  height: 100%;
  border-radius: 52% 52% 8px 8px;
  background: linear-gradient(155deg, #79d8c23d, #79d8c200 78%);

  img {
    position: absolute;
    inset: auto auto -6% -7%;
    width: 120%;
    height: auto;
    max-width: none;
    aspect-ratio: 1;
    object-fit: contain;
    border-radius: 48% 48% 14px 14px;
    mask-image: linear-gradient(#000 82%, transparent);
    transform-origin: 58% 87%;
  }

  [data-static-motion='false'] & img {
    animation: ${point} 2.7s ease-in-out both;
  }

  @media (prefers-reduced-motion: reduce) {
    [data-static-motion='false'] & img { animation: none; }
  }
`;

const Route = styled.div`
  position: relative;
  min-width: 0;
  display: grid;
  align-items: center;
  padding: 24px 0 0;

  @container (max-width: 620px) {
    padding-top: 16px;
  }
`;

const Track = styled.div`
  position: absolute;
  z-index: 1;
  top: 22px;
  inset-inline: 16.667%;
  height: 1px;
  border-top: 1px dashed #6fcbbf;
  pointer-events: none;

  @container (max-width: 620px) {
    top: 17px;
  }
`;

const Note = styled.span`
  position: absolute;
  top: 0;
  left: 0;
  width: 17px;
  height: 18px;
  border-radius: 2px;
  transform: translate(-50%, -50%) rotate(-9deg);
  background: #ffdc74;
  box-shadow: 0 2px 5px #131e26b0;

  &::after {
    content: '';
    position: absolute;
    inset: 4px 4px auto;
    height: 1px;
    background: #9a621c;
    box-shadow: 0 3px #9a621c;
  }

  &[data-note-stop='app'] { left: 50%; }
  &[data-note-stop='global'] { left: 100%; }

  [data-static-motion='false'] & {
    animation: ${fly} 2.7s ease-in-out both;
  }

  @media (prefers-reduced-motion: reduce) {
    [data-static-motion='false'] & { animation: none; }
  }
`;

const Stations = styled.ol`
  display: grid;
  grid-template-columns: repeat(3, minmax(0, 1fr));
  min-width: 0;
  list-style: none;
  padding: 0;
  margin: 0;
`;

const Station = styled.li`
  display: grid;
  justify-items: center;
  gap: 5px;
  min-width: 0;
  color: #c2d7e7;
  font-size: 12px;
  font-weight: 700;
  line-height: 1.2;
  white-space: nowrap;

  svg {
    box-sizing: content-box;
    width: 22px;
    height: 22px;
    padding: 5px;
    border: 1px solid #42627b;
    border-radius: 8px;
    background: #163049;
    color: #acd1ef;
  }

  &[aria-current='step'] {
    color: #ecfffa;

    svg {
      border-color: #8ce3cc;
      background: #24574f;
      color: #d0ffed;
    }
  }

  @container (max-width: 620px) {
    gap: 4px;
    font-size: 11px;

    svg {
      width: 18px;
      height: 18px;
      padding: 4px;
      border-radius: 7px;
    }
  }
`;
