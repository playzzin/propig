'use client';

import { useId, useState } from 'react';
import Image from 'next/image';
import { BookOpen, MonitorSmartphone } from 'lucide-react';
import styled, { keyframes } from 'styled-components';
import ProductErpDemo from './ProductErpDemo';
import { PROJECT_SCENES } from './productDevelopmentScenes';
import { ERP_DEMO_EXAMPLES, type ErpDemo } from './productErpExamples';

type Props = {
  variant: number;
  cycle: number;
  playing: boolean;
  reducedMotion: boolean;
  onSelect: (variant: number) => void;
  onInspect: () => void;
};

const examples: Partial<Record<(typeof PROJECT_SCENES)[number]['id'], ErpDemo>> = ERP_DEMO_EXAMPLES;

export default function ProductDevelopmentStory({ variant, cycle, playing, reducedMotion, onSelect, onInspect }: Props) {
  const scene = PROJECT_SCENES[variant] ?? PROJECT_SCENES[0];
  const example = examples[scene.id];
  const [inspectedCycle, setInspectedCycle] = useState<number | null>(null);
  const panelId = useId();
  const showExample = inspectedCycle === cycle && example;

  function switchView() {
    if (!showExample) onInspect();
    setInspectedCycle(showExample ? null : cycle);
  }

  return (
    <Story data-project-story={scene.id} data-project-view={showExample ? 'demo' : 'comic'}
      data-project-static={reducedMotion} data-product-motion-artwork={showExample ? undefined : '0'}
      aria-label="그뚠이의 프로젝트 개발 웹툰">
      <header>
        <h4>{scene.label}</h4>
        {example && <button type="button" className="view-toggle" data-project-view-toggle
          aria-controls={panelId} onClick={switchView}>
          {showExample ? <BookOpen size={16} aria-hidden="true" /> : <MonitorSmartphone size={16} aria-hidden="true" />}
          {showExample ? '웹툰 보기' : '시연 화면 보기'}
        </button>}
      </header>
      <div className="view" id={panelId}>
        {showExample ? <ProductErpDemo demo={showExample} /> : (
          <div className="comic">
            <figure className="art">
              <div className="frame" data-project-frame data-effect={scene.effect} key={cycle}>
                <div className="camera">
                  <Image src={scene.image} alt={scene.alt} width={768} height={512} unoptimized draggable={false} />
                </div>
                <span className="ink" aria-hidden="true">{scene.sound}</span>
              </div>
            </figure>
            <div className="lettering" aria-live={playing ? 'off' : 'polite'} aria-atomic="true">
              <blockquote data-project-dialogue>“{scene.line}”</blockquote>
            </div>
          </div>
        )}
      </div>
      <div className="cuts" role="group" aria-label="웹툰 장면 선택">
        {PROJECT_SCENES.map((item, index) => (
          <button type="button" key={item.id} data-project-cut={index} aria-pressed={index === variant}
            aria-label={`${index + 1}장면 ${item.label}`} onClick={() => {
              setInspectedCycle(null);
              onSelect(index);
            }}>
            <Image src={item.image} alt="" width={60} height={40} unoptimized draggable={false} />
            <span>{item.label}</span>
          </button>
        ))}
      </div>
    </Story>
  );
}

const inkEnter = keyframes`
  0% { scale: .9; }
  12% { scale: 1.15; }
  25%, 100% { scale: 1; }
`;
const cameraJolt = keyframes`
  0%, 100% { translate: 0; }
  16% { translate: -1.3% .7%; }
  32% { translate: 1.2% -.4%; }
  54% { translate: -.55% .25%; }
  72% { translate: .24% 0; }
`;
const warningGlow = keyframes`
  0%, 100% { box-shadow: inset 0 0 0 1px #eae2cb; }
  45% { box-shadow: inset 0 0 0 7px #ff6758; }
`;

const Story = styled.section`
  display: flex; flex-direction: column; width: 100%; min-width: 0; min-height: 0; gap: 6px;
  &[data-project-view='demo'] { flex: 1; }
  header { display: flex; align-items: center; justify-content: space-between; min-height: 44px; gap: 8px; }
  h4 {
    margin: 0; padding-inline-start: 9px; border-inline-start: 3px solid #ffd17c; color: #fff0ce;
    font-size: clamp(15px, 2.4cqw, 20px); font-weight: 780; line-height: 1.3; word-break: keep-all;
  }
  button { appearance: none; min-width: 44px; min-height: 44px; margin: 0; cursor: pointer; }
  button:focus-visible { outline: 3px solid #fada94; outline-offset: -3px; }
  .view-toggle {
    display: inline-flex; align-items: center; justify-content: center; gap: 6px; flex: none; padding: 4px 11px;
    border: 1px solid #78654a; border-radius: 8px; background: #342b23; color: #ffe8bb;
    font-size: 12px; font-weight: 700; line-height: 1.25;
  }
  .view-toggle:hover { background: #4a3928; }
  .view, .comic { flex: 1; min-height: 0; min-width: 0; }
  .view { display: flex; flex-direction: column; }
  .comic {
    display: grid; grid-template-columns: minmax(0, 2fr) minmax(180px, .8fr);
    border: 1px solid #5e5347; border-radius: 12px; background: #161b25; overflow: hidden;
  }
  .art {
    margin: 0; padding: 5px; min-width: 0; min-height: 0; display: grid; place-items: center; container-type: size; background: #171823;
  }
  .frame {
    --progress: clamp(0, var(--scene-progress, 0), 1);
    --ink-x: 5%;
    position: relative; width: min(100cqw, 150cqh); aspect-ratio: 3 / 2; overflow: hidden; isolation: isolate;
    border: 2px solid #f2e2bd; background: #373342;
  }
  .camera { position: absolute; inset: 0; overflow: hidden; }
  .camera img {
    display: block; width: 100%; height: 100%; object-fit: cover;
    transform-origin: 55% 49%; transform: scale(calc(1 + .075 * var(--progress)));
  }
  .frame[data-effect='paper'] img { transform: scale(calc(1.065 - .06 * var(--progress))); }
  .frame[data-effect='impact'] .camera { inset: -1%; animation: ${cameraJolt} 540ms ease-out; }
  .frame[data-effect='warning']::after {
    content: ''; position: absolute; inset: 0; z-index: 1; pointer-events: none; animation: ${warningGlow} 840ms ease-out 2;
  }
  .ink {
    position: absolute; z-index: 2; top: 6%; right: var(--ink-x);
    padding: 2px 6px; border: 2px solid #141724; background: #ffe19b; color: #201611; box-shadow: 3px 3px 0 #0e122a;
    transform: rotate(-8deg); font-size: clamp(14px, 2.8cqw, 23px); font-weight: 900; line-height: 1.3;
    white-space: nowrap; animation: ${inkEnter} 850ms ease both;
  }
  [data-effect='warning'] .ink { --ink-x: 6%; background: #ff9f7e; }
  [data-effect='impact'] .ink { --ink-x: 9%; top: 14%; background: #ffbd63; transform: rotate(9deg); }
  [data-effect='paper'] .ink { --ink-x: 9%; background: #fff0ca; transform: rotate(-3deg); }
  &[data-project-static='true'] .camera, &[data-project-static='true'] .ink, &[data-project-static='true'] .frame::after { animation: none; }
  &[data-project-static='true'] .camera img { transform: none; }
  .lettering { display: grid; align-items: center; padding: 17px 16px; background: #231f25; }
  blockquote {
    position: relative; margin: 0; padding: 16px 14px; border: 2px solid #17151a; border-radius: 15px 15px 15px 5px;
    background: #fff0cc; box-shadow: 4px 5px 0 #0d121c; color: #261d18;
    font-size: clamp(15px, 2.32cqw, 21px); font-weight: 800; line-height: 1.56; word-break: keep-all;
  }
  blockquote::before {
    content: ''; position: absolute; left: -12px; top: 28%; width: 16px; height: 16px;
    background: #fff0cc; clip-path: polygon(100% 0, 0 72%, 100% 100%);
  }
  .cuts {
    display: grid; grid-template-columns: repeat(8, minmax(0, 1fr)); min-width: 0; gap: 4px;
  }
  [data-project-cut] {
    display: grid; justify-items: center; align-content: center; gap: 3px; min-width: 0; padding: 4px 2px;
    border: 1px solid #495362; border-radius: 7px; background: #172437; color: #d9e4ed; font-size: 11px; line-height: 1.2; word-break: keep-all;
  }
  [data-project-cut] img { display: block; width: min(100%, 54px); height: auto; aspect-ratio: 3 / 2; border-radius: 3px; }
  [data-project-cut][aria-pressed='true'] { border-color: #f8ce80; background: #4c3524; color: #fff1d3; font-weight: 800; }
  [data-project-cut]:hover { border-color: #f8ce80; }
  @container product-showreel (max-width: 760px) {
    &&[data-product-motion-artwork] { height: auto; min-height: 0; flex: none; }
    header:not(:has(button)) { min-height: 30px; }
    .comic { grid-template-columns: minmax(0, 1fr); }
    .art { padding: 4px; container-type: inline-size; }
    .frame { width: min(94%, 440px); }
    .lettering { padding: 6px 10px; }
    blockquote { min-height: 45px; padding: 5px 9px; font-size: 13px; line-height: 1.4; }
    blockquote::before { left: 32px; top: -8px; width: 14px; height: 12px; clip-path: polygon(0 100%, 45% 0, 100% 100%); }
    .cuts { grid-template-columns: repeat(4, minmax(0, 1fr)); }
    [data-project-cut] { padding: 2px 1px; gap: 2px; font-size: 10px; }
    [data-project-cut] img { width: min(100%, 34px); }
  }
  @media (prefers-reduced-motion: reduce) {
    .frame *, .frame::after { animation: none; }
    .camera img { transform: none; }
  }
`;
