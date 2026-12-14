'use client';

import { useCallback, useRef, useState } from 'react';
import Image from 'next/image';
import { ChevronDown, BookOpen } from 'lucide-react';
import styled from 'styled-components';
import FounderStoryBook, { episodeOfPage, leafOfEpisode, type FounderBookHandle } from './FounderStoryBook';
import { FOUNDER_STORY_BASE as base, episodes, founderBehindCount } from './founderStoryData';

/** 책이 화면에 다 보이지 않으면, 책을 감싼 스크롤 영역만 움직여 책을 보여 준다 (바깥 앱 틀은 움직이지 않는다) */
function bringIntoView(target: HTMLElement | null) {
  if (!target) return;
  let scrollport = target.parentElement;
  while (scrollport && !/(auto|scroll)/.test(getComputedStyle(scrollport).overflowY)) scrollport = scrollport.parentElement;
  const view = scrollport?.getBoundingClientRect();
  const top = view ? Math.max(0, view.top) : 0;
  const bottom = view ? Math.min(window.innerHeight, view.bottom) : window.innerHeight;
  const bounds = target.getBoundingClientRect();
  if (bounds.top >= top + 12 && bounds.bottom <= bottom - 12) return;
  const delta = bounds.top - top - 24;
  const behavior = window.matchMedia('(prefers-reduced-motion: reduce)').matches ? 'instant' : 'smooth';
  if (scrollport) scrollport.scrollBy({ top: delta, behavior });
  else window.scrollBy({ top: delta, behavior });
}

export default function FounderStory() {
  const book = useRef<FounderBookHandle>(null);
  const shelf = useRef<HTMLDivElement>(null);
  const [page, setPage] = useState(0);
  const reading = episodeOfPage(page);
  const selectedEpisode = reading === null ? null : episodes[reading - 1];
  const onPage = useCallback((next: number) => setPage(next), []);

  const openEpisode = (episode: number) => {
    book.current?.goTo(leafOfEpisode(episode));
    bringIntoView(shelf.current);
  };

  return <StorySection id="founder-story" aria-labelledby="founder-story-title">
    <div className="inner">
      <header>
        <div className="story-copy">
        <span className="eyebrow"><BookOpen size={17} aria-hidden="true" /> 그뚠이 스토리</span>
        <h2 id="founder-story-title">창업배경</h2>
        <p>화장실 있는 방, 내 오토바이, 그리고 한 대의 컴퓨터.<br />지금의 나를 만든 시간을 웹툰 책 한 권에 담았습니다.</p>
        <div className="reading-note"><span>본편 {episodes.length}화 · 비하인드 {founderBehindCount}편</span><span>책장을 넘기거나 회차를 눌러 읽어 보세요.</span></div>
        </div>
        <button data-motion-scene className="reading-guide" onClick={() => openEpisode(reading ?? 1)} aria-label={`그뚠이와 창업배경 ${reading ?? 1}화 펼쳐 읽기`}>
          <span className="guide-bubble">
            <strong>{reading === null ? '내 이야기, 한번 들어볼래?' : `지금 읽는 이야기 · ${reading}화`}</strong>
            <span>{selectedEpisode ? selectedEpisode.title : <>책장을 넘기면<br />웹툰이 펼쳐져요.</>}</span>
            <span className="guide-action">{reading === null ? '1화부터 읽기' : `${reading}화 이어 읽기`} <ChevronDown size={16} aria-hidden="true" /></span>
          </span>
          <span className="guide-portrait" aria-hidden="true">
            {reading === null
              ? <Image key="guide" src={`${base}/reading-guide-character.png`} alt="" width={312} height={312} sizes="(max-width: 640px) 144px, 156px" className="guide-character" />
              : <Image key={reading} src={`${base}/book/guide-${reading}.webp`} alt="" width={320} height={320} unoptimized className="guide-character" />}
          </span>
        </button>
      </header>
      <div className="episodes">
        <div className="episode-navigation" role="group" aria-label="창업배경 회차 선택">
          {episodes.map((episode, index) => (
            <button key={episode.title} data-motion-scene style={{ animationDelay: `${index * 82}ms` }} className="episode-trigger"
              aria-pressed={reading === index + 1} onClick={() => openEpisode(index + 1)}>
              <span className="number">0{index + 1}화</span>
              <span className="episode-portrait" aria-hidden="true">
                <span className="episode-character">
                  <Image src={`${base}/book/guide-${index + 1}.webp`} alt="" width={320} height={320} unoptimized loading="lazy" />
                </span>
              </span>
              <span className="episode-copy"><strong>{episode.title}</strong></span>
              <span className="episode-action">
                <span className="toggle-label">{reading === index + 1 ? '읽는 중' : '이 화 펼치기'}</span>
                <BookOpen size={15} className="chevron" aria-hidden="true" />
              </span>
            </button>
          ))}
        </div>
        <div className="shelf" ref={shelf}>
          <FounderStoryBook ref={book} onPage={onPage} />
        </div>
      </div>
    </div>
  </StorySection>;
}

const StorySection = styled.section`
  --story-surface: #ffffff;
  --story-soft: #edf3ff;
  --story-border: #dfe6ef;
  --story-accent: #2563eb;
  --story-muted: #64748b;
  background: transparent;
  color: #172033;
  padding: 56px 32px;
  .inner { width: min(100%, 1120px); margin: 0 auto; }
  header { display: grid; grid-template-columns: minmax(0, 1fr) 340px; align-items: center; gap: 24px; margin-bottom: 28px; }
  .story-copy { min-width: 0; }
  .reading-guide { display: flex; align-items: center; justify-content: center; position: relative; isolation: isolate; width: 100%; min-height: 184px; padding: 12px 0; border-radius: 16px; background: transparent; text-align: left; touch-action: manipulation; }
  .reading-guide::before { content: ''; position: absolute; z-index: -1; right: 6px; bottom: 16px; width: 148px; height: 148px; border-radius: 50%; background: var(--story-soft); }
  .guide-bubble { position: relative; z-index: 1; display: grid; gap: 10px; width: 188px; flex-shrink: 0; padding: 18px 16px; border: 1px solid #cbdcfb; border-radius: 16px 16px 4px 16px; background: var(--story-surface); box-shadow: 0 8px 24px rgba(37, 99, 235, 0.06); }
  .guide-bubble strong { font-size: 14px; line-height: 1.5; word-break: keep-all; }
  .guide-bubble > span { font-size: 13px; line-height: 1.65; color: var(--story-muted); }
  .guide-bubble .guide-action { display: flex; align-items: center; gap: 6px; color: var(--story-accent); font-weight: 750; }
  .guide-portrait { display: block; width: 156px; height: 156px; flex-shrink: 0; margin-left: -12px; align-self: flex-end; transform-origin: 50% 90%; transition: transform 240ms ease; }
  .guide-character { display: block; border-radius: 16px; width: 100%; height: 100%; object-fit: contain; animation: story-character-pop 520ms ease both; }
  .guide-bubble { transition: border-color 180ms ease, background-color 180ms ease; }
  .reading-guide:focus-visible .guide-bubble { border-color: var(--story-accent); background: #f5f8ff; }
  .reading-guide:focus-visible .guide-portrait { transform: translateY(-5px) rotate(3deg); }
  .reading-guide:active .guide-portrait { transform: translateY(2px) scale(0.96); }
  .eyebrow { display: flex; align-items: center; gap: 8px; color: var(--story-accent); font-size: 13px; font-weight: 750; }
  h2 { margin: 14px 0; font-size: 32px; line-height: 1.35; font-weight: 850; }
  .story-copy > p { font-size: 15px; line-height: 1.8; color: var(--story-muted); margin: 0; word-break: keep-all; }
  .reading-note { display: flex; flex-wrap: wrap; gap: 8px 20px; margin-top: 24px; color: var(--story-muted); font-size: 12px; }
  .reading-note > :first-child { font-weight: 700; color: var(--story-accent); }
  .episodes { min-width: 0; }
  .episode-navigation { display: grid; grid-template-columns: repeat(5, minmax(144px, 1fr)); align-items: stretch; gap: 12px; overflow-x: auto; padding: 10px 3px 14px; scrollbar-width: thin; scrollbar-color: #b9c9e4 transparent; }
  .shelf { min-width: 0; overflow: hidden; margin: 0 -8px; padding: 0 8px; }
  .reading-guide, .episode-trigger { border: 0; cursor: pointer; color: inherit; }
  .episode-trigger { display: grid; grid-template-rows: auto 72px 1fr auto; justify-items: center; min-width: 0; gap: 10px; padding: 16px 12px; border: 1px solid var(--story-border); border-radius: 14px; text-align: center; background: var(--story-surface); touch-action: manipulation; transition: background-color 180ms ease, border-color 180ms ease; }
  .episode-trigger:focus-visible, .episode-trigger[aria-pressed='true'] { background: var(--story-soft); border-color: var(--story-accent); }
  .reading-guide:focus-visible, .episode-trigger:focus-visible { outline: 3px solid var(--story-accent); outline-offset: -3px; }
  .number { font-size: 13px; color: var(--story-muted); font-weight: 750; font-variant-numeric: tabular-nums; }
  .episode-portrait { display: block; width: 72px; height: 72px; border-radius: 18px; background: var(--story-soft); transform-origin: 50% 85%; transition: transform 240ms ease; }
  .episode-character { display: block; width: 100%; height: 100%; transform-origin: 50% 85%; }
  .episode-character img { display: block; width: 100%; height: 100%; object-fit: contain; border-radius: 18px; }
  .episode-trigger:focus-visible .episode-portrait { transform: translateY(-4px) rotate(-4deg); }
  .episode-trigger:active .episode-portrait { transform: translateY(2px) scale(0.94); }
  .episode-trigger[aria-pressed='true'] .episode-character { animation: story-character-pop 520ms ease both; }
  .episode-trigger[aria-pressed='true'] .number { color: var(--story-accent); }
  .episode-copy { min-width: 0; min-height: 63px; display: grid; align-content: start; }
  .episode-copy strong { font-size: 14px; line-height: 1.5; word-break: keep-all; overflow-wrap: anywhere; }
  .episode-action { display: flex; align-items: center; justify-content: center; gap: 6px; }
  .toggle-label { font-size: 12px; font-weight: 650; color: var(--story-muted); white-space: nowrap; }
  .chevron { flex-shrink: 0; color: var(--story-accent); }
  [aria-pressed='true'] .toggle-label { color: var(--story-accent); }
  @media (prefers-reduced-motion: no-preference) {
    .episode-navigation { perspective: 950px; }
    .episode-trigger { transform-origin: 4% 50%; transition: transform 370ms var(--settle), box-shadow .3s; animation: deal .53s var(--settle) backwards; }
    .episode-trigger:is(:hover,:focus-visible,[aria-pressed=true]) { transform: rotateY(-12deg) translateY(-3px); box-shadow: 6px 5px 0 #cbd9f0; }
    .episode-trigger:is(:hover,:focus-visible,[aria-pressed=true]) img { animation: readerBreath 4s ease-in-out infinite; }
    .reading-guide .guide-portrait img { transform-origin: 55% 90%; animation: guideWave 4.6s ease-in-out infinite; }
    .guide-bubble::after { content: ''; position: absolute; top: 62%; right: -10px; border-block: 7px solid transparent; border-left: 10px solid #aec8f7; transform-origin: left; animation: guideTail 4.6s ease-in-out infinite; }
  }
  @keyframes deal { from { opacity: 0; translate: -38px 12px; rotate: -7deg; } 72% { translate: 4px -2px; rotate: 1deg; } }
  @keyframes readerBreath { 45% { scale: 1.04 1.08; translate: 0 -2px; } }
  @keyframes guideWave { 8%,22% { rotate: 7deg; translate: 3px -4px; } 15%,29% { rotate: -4deg; } 35% { rotate: 0deg; } }
  @keyframes guideTail { 10%,24% { rotate: 22deg; } 17%,31% { rotate: -14deg; } 38% { rotate: 0deg; } }
  @keyframes story-character-pop {
    0% { transform: translateY(0) rotate(0); }
    35% { transform: translateY(-8px) rotate(-5deg); }
    65% { transform: translateY(-2px) rotate(3deg); }
    100% { transform: translateY(0) rotate(0); }
  }
  @media (hover: hover) and (pointer: fine) {
    .reading-guide:hover .guide-bubble { border-color: var(--story-accent); background: #f5f8ff; }
    .reading-guide:hover .guide-portrait { transform: translateY(-5px) rotate(3deg); }
    .reading-guide:active .guide-portrait { transform: translateY(2px) scale(0.96); }
    .episode-trigger:hover { background: var(--story-soft); border-color: var(--story-accent); }
    .episode-trigger:hover .episode-portrait { transform: translateY(-4px) rotate(-4deg); }
    .episode-trigger:active .episode-portrait { transform: translateY(2px) scale(0.94); }
  }
  @media (max-width: 1000px) {
    header { grid-template-columns: minmax(0, 1fr); gap: 16px; }
    .reading-guide { width: min(100%, 340px); justify-self: end; }
  }
  @media (max-width: 640px) {
    padding: 32px 16px;
    h2 { font-size: 25px; }
    .reading-guide { min-height: 180px; }
    .guide-bubble { width: min(58%, 168px); padding: 14px 12px; }
    .guide-portrait { width: 42%; max-width: 144px; height: auto; aspect-ratio: 1; margin-left: -12px; }
    .reading-guide::before { width: 144px; height: 144px; }
    .guide-bubble strong { font-size: 13px; }
    .guide-bubble > span { font-size: 12px; }
    .episode-navigation { gap: 10px; }
  }
  @media (prefers-reduced-motion: reduce) {
    .episode-trigger, .episode-portrait, .guide-portrait, .guide-bubble { transition: none; }
    .episode-character, .guide-character { animation: none !important; }
    .episode-trigger .episode-portrait, .reading-guide .guide-portrait { transform: none !important; }
  }
`;
