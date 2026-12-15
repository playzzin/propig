'use client';

import { ArrowDownRight, Mail, Pause, Play, RotateCcw } from 'lucide-react';
import { useEffect, useRef, useState, type CSSProperties } from 'react';
import CompanyGlobalAmbient from './CompanyGlobalAmbient';
import {
  AdvertisingBoard,
  BusinessBoard,
  InvestmentBoard,
  SponsorshipBoard,
} from './PartnershipStoryBoards';
import styles from './PartnershipStoryHero.module.css';
import {
  PARTNERSHIP_FRAME_TIMING,
  PARTNERSHIP_STORY,
  storyFramePath,
  type PartnershipStoryId,
  type StoryFrameEffect,
} from './partnershipStory';

type StoryStatus = 'ready' | 'playing' | 'single' | 'paused' | 'complete';

interface StoryState {
  index: number;
  step: number;
  status: StoryStatus;
  revision: number;
}

const LAST_STEP = 3;

const boards = {
  business: BusinessBoard,
  advertising: AdvertisingBoard,
  investment: InvestmentBoard,
  sponsorship: SponsorshipBoard,
} as const;

function Letters({ text, offset = 0 }: { text: string; offset?: number }) {
  return Array.from(text).map((letter, index) => (
    <span key={`${letter}-${index}`} className={styles.letter} style={{ '--i': index + offset } as CSSProperties}>
      {letter}
    </span>
  ));
}

function FrameEffect({ effect }: { effect: StoryFrameEffect }) {
  const many = Array.from({ length: 8 }, (_, index) => index);
  const few = many.slice(0, 4);
  const bits = (className: string | undefined, list = many) => list.map(index => <i key={index} className={className} style={{ '--i': index } as CSSProperties} />);
  return (
    <div className={styles.effects} data-effect={effect} aria-hidden="true">
      {effect === 'sweat' && <>{bits(styles.drop, few)}<span className={styles.label} data-pos="top">영차! 영차!</span></>}
      {effect === 'confetti' && bits(styles.confetti)}
      {effect === 'flyers' && <>{bits(styles.flyer, few)}<span className={styles.label} data-pos="top">…아무도 없다</span></>}
      {effect === 'leaves' && bits(styles.leaf, few.slice(0, 3))}
      {effect === 'ideas' && <>{bits(styles.bulb, few)}<span className={styles.label} data-pos="top">번뜩!</span></>}
      {effect === 'flash' && <><span className={styles.cameraFlash} />{bits(styles.wave, few.slice(0, 3))}</>}
      {effect === 'rain' && <>{bits(styles.rain)}{bits(styles.flyer, few)}</>}
      {effect === 'tumbleweed' && <><span className={styles.tumbleweed} /><span className={styles.label} data-pos="right">찌르르…</span></>}
      {effect === 'zzz' && <>{bits(styles.zzz, few.slice(0, 3))}<span className={styles.label} data-pos="top">새벽 4시</span></>}
      {effect === 'coins' && bits(styles.coin)}
      {effect === 'cashOut' && <>{bits(styles.bill, few)}<span className={styles.label} data-pos="top">잔고 -82%</span></>}
      {effect === 'ticker' && <span className={styles.ticker}>수익률 0.0%</span>}
      {effect === 'live' && <><span className={styles.rec}>● LIVE</span>{bits(styles.heart, few)}</>}
      {effect === 'hearts' && bits(styles.heart, many.slice(0, 6))}
      {effect === 'calc' && ['+4,000', '+9,000', '+12,300', '+9,500'].map((text, index) => <span key={text} className={styles.calc} style={{ '--i': index } as CSSProperties}>{text}</span>)}
      {effect === 'receipt' && <span className={styles.receiptStrip} />}
    </div>
  );
}

export function PartnershipStoryHero({
  initialChapter,
  onChapterChange,
  onInquiry,
  mailHref,
  partnerLabel,
  productName,
}: {
  initialChapter: PartnershipStoryId;
  onChapterChange: (id: PartnershipStoryId) => void;
  onInquiry: () => void;
  mailHref: string;
  partnerLabel: string;
  productName?: string;
}) {
  const firstIndex = Math.max(0, PARTNERSHIP_STORY.findIndex(chapter => chapter.id === initialChapter));
  const [story, setStory] = useState<StoryState>({ index: firstIndex, step: 0, status: 'ready', revision: 0 });
  const heroRef = useRef<HTMLElement>(null);
  const autoStarted = useRef(false);
  const [offscreen, setOffscreen] = useState(false);
  const chapter = PARTNERSHIP_STORY[story.index] ?? PARTNERSHIP_STORY[0]!;
  const Board = boards[chapter.id];
  const frame = chapter.frames[story.step] ?? chapter.frames[0];
  const complete = story.status === 'complete';
  const phase = story.step === LAST_STEP ? 'end' : 'start';

  useEffect(() => {
    if (offscreen || (story.status !== 'playing' && story.status !== 'single')) return;
    const timer = window.setTimeout(() => {
      setStory(current => {
        if (current !== story) return current;
        if (current.step < LAST_STEP) return { ...current, step: current.step + 1 };
        if (current.status === 'single') return { ...current, status: 'ready' };
        if (current.index >= PARTNERSHIP_STORY.length - 1) return { ...current, status: 'complete' };
        return { index: current.index + 1, step: 0, status: 'playing', revision: current.revision + 1 };
      });
    }, PARTNERSHIP_FRAME_TIMING[story.step] ?? 2000);
    return () => window.clearTimeout(timer);
  }, [story, offscreen]);

  useEffect(() => {
    const hero = heroRef.current;
    if (!hero || !('IntersectionObserver' in window)) return;
    const reduced = window.matchMedia('(prefers-reduced-motion: reduce)');
    let ratio = 0;
    const update = () => {
      setOffscreen(document.hidden || ratio < 0.12);
      if (!document.hidden && ratio >= 0.35 && !reduced.matches && !autoStarted.current) {
        autoStarted.current = true;
        setStory(current => (current.status === 'ready' && current.step === 0
          ? { ...current, status: 'playing', revision: current.revision + 1 }
          : current));
      }
    };
    const observer = new IntersectionObserver(([entry]) => {
      ratio = entry?.intersectionRatio ?? 0;
      update();
    }, { threshold: [0, 0.12, 0.35] });
    observer.observe(hero);
    document.addEventListener('visibilitychange', update);
    return () => {
      observer.disconnect();
      document.removeEventListener('visibilitychange', update);
    };
  }, []);

  function selectChapter(index: number) {
    autoStarted.current = true;
    const reduced = window.matchMedia('(prefers-reduced-motion: reduce)').matches;
    setStory(current => ({ index, step: 0, status: reduced ? 'ready' : 'single', revision: current.revision + 1 }));
    onChapterChange(PARTNERSHIP_STORY[index]!.id);
  }

  function selectStep(step: number) {
    autoStarted.current = true;
    setStory(current => ({ ...current, step, status: current.status === 'playing' || current.status === 'paused' ? 'paused' : 'ready' }));
  }

  function togglePlay() {
    autoStarted.current = true;
    setStory(current => {
      if (current.status === 'playing' || current.status === 'single') return { ...current, status: 'paused' };
      if (current.status === 'paused') return { ...current, status: 'playing' };
      const from = current.status === 'complete' ? 0 : current.index;
      return { index: from, step: 0, status: 'playing', revision: current.revision + 1 };
    });
  }

  const playing = story.status === 'playing';
  const running = playing || story.status === 'single';
  const playLabel = running ? '일시정지' : story.status === 'paused' ? '이어 보기' : complete ? '다시 보기' : '스토리 재생';
  const PlayIcon = running ? Pause : complete ? RotateCcw : Play;

  return (
    <section
      ref={heroRef}
      className={styles.hero}
      aria-labelledby="partnership-hub-title"
      data-story-chapter={chapter.id}
      data-story-phase={phase}
      data-story-status={offscreen && running ? 'paused' : story.status}
      data-paused={offscreen || story.status === 'paused' || undefined}
      style={{ '--accent': chapter.accent, '--ink': chapter.ink, '--scene-color': chapter.accent } as CSSProperties}
    >
      <CompanyGlobalAmbient accent={chapter.accent} time="day" />

      <div className={styles.intro}>
        <p className={styles.kicker}>SIMPLYPIG · 제휴하기</p>
        <h1 id="partnership-hub-title" className={styles.title} aria-label="같이 해볼까요? 망해도 웃으면서.">
          <span className={styles.titleLine} aria-hidden="true"><Letters text="같이 해볼까요?" /></span>{' '}
          <span className={styles.titleHot} aria-hidden="true"><Letters text="망해도 웃으면서." offset={8} /></span>
        </h1>
        <p className={styles.lead}>사업·광고·투자·후원, 그뚠이가 먼저 열심히 다 해봤습니다. 결과는… 직접 보세요.</p>

        <div className={styles.stage} data-step={story.step}>
          {chapter.frames.map((item, index) => (
            <img
              key={`${chapter.id}-${index}`}
              className={styles.frame}
              data-action={item.action}
              data-visible={story.step === index || undefined}
              src={storyFramePath(chapter, index)}
              alt={story.step === index ? item.alt : ''}
              aria-hidden={story.step === index ? undefined : true}
              decoding="async"
            />
          ))}
          <FrameEffect key={`${story.revision}-${chapter.id}-${story.step}`} effect={frame.effect} />
          <span key={`cut-${story.revision}-${story.step}`} className={styles.badge} aria-hidden="true">
            {chapter.label} · 컷 {story.step + 1}/4 · {frame.caption}
          </span>
          <span key={`reaction-${story.revision}-${story.step}`} className={styles.reaction} aria-hidden="true">{frame.reaction}</span>
          {story.step === LAST_STEP && <span key={`crash-${story.revision}`} className={styles.crashBurst} aria-hidden="true">쾅!</span>}
          <span key={`wipe-${story.revision}`} className={styles.wipe} aria-hidden="true" />
          <div className={styles.cuts} role="group" aria-label={`${chapter.label} 컷 선택`}>
            {chapter.frames.map((item, index) => (
              <button
                key={item.caption}
                type="button"
                aria-label={`컷 ${index + 1}: ${item.caption}`}
                aria-pressed={story.step === index}
                data-done={story.step > index || undefined}
                onClick={() => selectStep(index)}
              >
                {running && story.step === index && (
                  <i key={`${story.revision}-${index}`} style={{ '--d': `${PARTNERSHIP_FRAME_TIMING[index]}ms` } as CSSProperties} aria-hidden="true" />
                )}
              </button>
            ))}
          </div>
        </div>

        <div className={styles.chapters} role="group" aria-label="제휴 스토리 장면">
          {PARTNERSHIP_STORY.map((item, index) => {
            const current = index === story.index;
            const done = (playing || story.status === 'paused' || complete) && (index < story.index || complete);
            return (
              <button
                key={item.id}
                type="button"
                aria-pressed={current}
                data-done={done || undefined}
                style={{ '--chip': item.accent, '--chip-ink': item.ink, '--i': index } as CSSProperties}
                onClick={() => selectChapter(index)}
              >
                <span>{item.number}</span>
                {item.label}
              </button>
            );
          })}
        </div>

        <div className={styles.actions}>
          <button type="button" className={styles.play} onClick={togglePlay}>
            <PlayIcon size={16} aria-hidden="true" /> {playLabel}
          </button>
          <button type="button" className={styles.primary} onClick={onInquiry}>
            제휴 구함 게시판 보기 <ArrowDownRight size={17} aria-hidden="true" />
          </button>
          <a className={styles.mail} href={mailHref}>{productName ? productName + ' 문의' : partnerLabel + ' 문의'} <Mail size={16} aria-hidden="true" /></a>
        </div>
      </div>

      <div className={styles.board} data-phase={phase}>
        <div className={styles.boardHeader}>
          <p>{complete ? '그뚠이의 제휴 결산' : chapter.boardTitle}</p>
          <span>{complete ? 'FINAL' : `${chapter.number} / 04`}</span>
        </div>
        <div className={styles.boardFrame}>
          {complete ? (
            <div key={`final-${story.revision}`} className={styles.final}>
              <ul>
                {PARTNERSHIP_STORY.map((item, index) => (
                  <li key={item.id} style={{ '--chip': item.accent, '--i': index } as CSSProperties}>
                    <b>{item.label}</b><span>{item.punchline}</span>
                  </li>
                ))}
              </ul>
              <strong>그래도… 같이 해볼래요?</strong>
              <button type="button" className={styles.primary} onClick={onInquiry}>
                제휴 구함 게시판 보기 <ArrowDownRight size={17} aria-hidden="true" />
              </button>
            </div>
          ) : (
            <div key={`${chapter.id}-${story.revision}`} className={styles.boardScene} data-board={chapter.id} data-phase={phase} data-step={story.step}>
              <Board step={story.step} />
            </div>
          )}
        </div>
        <div className={styles.caption} aria-live="polite">
          {complete ? (
            <div key="final-caption" className={styles.captionCopy}>
              <p className={styles.captionTag}>결산 · 농담 반 진담 반</p>
              <h2>망해도, 효과 없어도, 수익 없어도, 다 써도.</h2>
              <p>그래도 끝까지 솔직하게 같이 갑니다. 실제 조건과 약속은 아래에서 차근차근 정리했어요.</p>
            </div>
          ) : (
            <div key={`${chapter.id}-${story.revision}-${story.step}`} className={styles.captionCopy}>
              <p className={styles.captionTag}>{chapter.number} · {chapter.label} · 컷 {story.step + 1} {frame.caption}</p>
              <h2>{phase === 'end' ? chapter.punchline : frame.reaction}</h2>
              <p>{phase === 'end' ? chapter.aside : pick3(story.step)}</p>
            </div>
          )}
        </div>
      </div>
    </section>
  );
}

function pick3(step: number) {
  return ['그뚠이의 계획은 언제나 완벽합니다. 일단은요.', '시작은 언제나 화려합니다.', '열심히는… 정말 열심히 했습니다.'][step] ?? '';
}
