'use client';

import styled, { css, keyframes } from 'styled-components';

const arrive = keyframes`from { transform: translateY(5px); } to { transform: translateY(0); }`;
const breathe = keyframes`0%, 100% { opacity: .45; } 50% { opacity: 1; }`;
export const CommandPanel = styled.div<{ $playing: boolean; $reducedMotion: boolean }>`
  display: grid; align-content: center; min-width: 0; padding: 8px 0; color: #f3f7ff;
  *, *::before, *::after { animation-play-state: ${({ $playing }) => $playing ? 'running' : 'paused'} !important; }
  ${({ $playing }) => !$playing && css`[data-command-bubble] { animation: none !important; } [data-command-pose] { transition: none !important; }`}
  ${({ $reducedMotion }) => $reducedMotion && css`*, *::before, *::after { animation: none !important; transition: none !important; }`}
  @media (prefers-reduced-motion: reduce) { *, *::before, *::after { animation: none !important; transition: none !important; } }
  @container (max-width: 640px) {
    grid-template-columns: 42% minmax(0, 1fr); grid-template-rows: 1fr auto; column-gap: 12px; padding: 0 0 6px; border-bottom: 1px solid #29445c;
  }
`;
export const CommandHeading = styled.div`
  display: flex; align-items: center; justify-content: space-between; gap: 8px; margin-bottom: 12px; font-size: 12px; font-weight: 700; color: #a8ceeb;
  small { padding: 2px 5px; border: 1px solid #395671; border-radius: 4px; color: #c4d7e8; font-size: 12px; }
  @container (max-width: 640px) { display: none; }
`;
export const CommandPortrait = styled.div`
  position: relative; width: 100%; aspect-ratio: 4 / 3; margin: 18px 0 10px;
  @container (max-width: 640px) { grid-column: 1; grid-row: 1 / 3; align-self: center; margin: 0; }
`;
export const CommandModes = styled.div`
  display: flex; justify-content: space-between; gap: 4px; flex-wrap: wrap; margin-bottom: 0;
  > span { display: inline-flex; align-items: center; gap: 4px; padding: 5px 6px; border-radius: 5px; font-size: 12px; line-height: 1.4; white-space: nowrap; color: #b7cbe0; background: #10243b; }
  > span[data-active='true'] { color: #071b28; background: #80dfcc; }
  @container (max-width: 640px) { grid-column: 2; grid-row: 2; margin: 6px 0 0; gap: 3px; > span { font-size: 12px; padding: 3px; gap: 2px; svg { display: none; } } }
`;
export const CommandBubble = styled.div`
  position: relative; min-height: 108px; margin: 0 5px 0 12px; padding: 12px 15px; border-radius: 17px 17px 17px 5px; background: #edf7ef; box-shadow: 0 7px 20px #030d1c30; animation: ${arrive} 400ms ease both;
  &::after { content: ''; position: absolute; bottom: -11px; left: 28px; width: 23px; height: 20px; background: #edf7ef; clip-path: polygon(0 0, 100% 0, 0 100%); }
  strong { display: block; font-size: 12px; font-weight: 600; line-height: 1.4; color: #355d4c; }
  p { min-height: 45px; margin: 6px 0; color: #173e30; font-size: 16px; font-weight: 700; line-height: 1.5; word-break: keep-all; }
  > span { display: flex; align-items: center; gap: 6px; color: #426e58; font-size: 12px; line-height: 1.5; }
  i { width: 5px; height: 5px; flex-shrink: 0; border-radius: 50%; background: #428d6c; animation: ${breathe} 2s ease-in-out infinite; }
  @container (max-width: 640px) {
    grid-column: 2; grid-row: 1; min-height: 0; margin: 0; padding: 5px 9px; border-radius: 12px 12px 12px 3px;
    &::after { left: -10px; bottom: auto; top: 32px; width: 15px; height: 16px; clip-path: polygon(100% 0, 100% 100%, 0 100%); }
    strong { font-size: 12px; } p { min-height: 0; margin: 3px 0; font-size: 12px; } > span { font-size: 12px; gap: 4px; svg { width: 11px; } }
  }
`;
export const CommandStage = styled.div`
  display: grid; grid-template-columns: minmax(220px, .95fr) minmax(0, 1.65fr); gap: 18px; align-items: center; flex: 1; min-width: 0;
  @container (max-width: 640px) { display: flex; flex-direction: column; align-items: stretch; gap: 4px; flex: none; }
`;
