'use client';

import { ArrowDownRight, Pause, Play, RotateCcw } from 'lucide-react';
import { useEffect, useRef, useState, type CSSProperties } from 'react';
import { useQuietMotion, useScene } from './motion/Motion';
import { ReceiptScene } from './PartnershipLedger';
import PartnershipBrief from './PartnershipBrief';
import type { PartnerWanted, InquiryProduct } from './partnershipGddooni';
import CompanyGlobalAmbient from './CompanyGlobalAmbient';
import {
  AdvertisingBoard,
  BusinessBoard,
  BoardPaused,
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
  partner,
  product,
}: {
  initialChapter: PartnershipStoryId;
  onChapterChange: (id: PartnershipStoryId) => void;
  onInquiry: () => void;
  partner: PartnerWanted;
  product?: InquiryProduct;
}) {
  const firstIndex = Math.max(0, PARTNERSHIP_STORY.findIndex(chapter => chapter.id === initialChapter));
  const [story, setStory] = useState<StoryState>({ index: firstIndex, step: 0, status: 'ready', revision: 0 });
  const { ref: stageRef, visible } = useScene<HTMLDivElement>(0.12);
  const { ref: boardRef, visible: boardVisible } = useScene<HTMLDivElement>();
  const quiet = useQuietMotion();
  const autoStarted = useRef(false);
  const offscreen = !visible && !boardVisible;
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
    if (offscreen) return;
    const frame = window.requestAnimationFrame(() => {
      if (quiet) {
        setStory(current => current.status === 'playing' || current.status === 'single'
          ? { ...current, status: 'paused' } : current);
      } else if (!autoStarted.current) {
        autoStarted.current = true;
        setStory(current => current.status === 'ready' && current.step === 0
          ? { ...current, status: 'playing' } : current);
      }
    });
    return () => window.cancelAnimationFrame(frame);
  }, [quiet, offscreen]);

  function selectChapter(index: number) {
    autoStarted.current = true;
    setStory(current => ({ index, step: 0, status: quiet ? 'ready' : 'single', revision: current.revision + 1 }));
    onChapterChange(PARTNERSHIP_STORY[index]!.id);
  }

  function selectStep(step: number) {
    autoStarted.current = true;
    setStory(current => ({ ...current, step, status: 'ready' }));
  }

  function togglePlay() {
    autoStarted.current = true;
    setStory(current => {
      if (current.status === 'playing' || current.status === 'single') return { ...current, status: 'paused' };
      if (current.status === 'paused' || (current.status === 'ready' && current.step < LAST_STEP)) return { ...current, status: 'playing' };
      const from = current.status === 'complete' ? 0 : current.index;
      return { index: from, step: 0, status: 'playing', revision: current.revision + 1 };
    });
  }

  const playing = story.status === 'playing';
  const running = playing || story.status === 'single';
  const resume = story.status === 'paused' || (story.status === 'ready' && story.step > 0 && story.step < LAST_STEP);
  const playLabel = running ? '일시정지' : resume ? '이어 보기' : complete ? '다시 보기' : '스토리 재생';
  const PlayIcon = running ? Pause : complete ? RotateCcw : Play;

  return (
    <section
      className={styles.hero}
      aria-labelledby="partnership-hub-title"
      data-story-chapter={chapter.id}
      data-story-phase={phase}
      data-story-status={offscreen && running ? 'paused' : story.status}
      data-paused={offscreen || story.status === 'paused' || undefined}
      style={{ '--accent': chapter.accent, '--ink': chapter.ink, '--scene-color': chapter.accent } as CSSProperties}
    >
      <CompanyGlobalAmbient accent={chapter.accent} time="day" />

      <div className={styles.intro} data-motion-scene>
        <p className={styles.kicker}>SIMPLYPIG · 제휴하기</p>
        <h1 id="partnership-hub-title" className={styles.title} aria-label="같이 해볼까요? 망해도 웃으면서.">
          <span className={styles.titleLine} aria-hidden="true"><Letters text="같이 해볼까요?" /></span>{' '}
          <span className={styles.titleHot} aria-hidden="true"><Letters text="망해도 웃으면서." offset={8} /></span>
        </h1>
        <p className={styles.lead}>사업·광고·투자·후원 중 하나를 골라 보세요. 제안은 이메일로 받습니다.</p>
        <div className={styles.chapters} role="group" aria-label="제휴 분야">
          {PARTNERSHIP_STORY.map((item, index) => {
            const current = item.id === partner.id;
            return (
              <button
                key={item.id}
                type="button"
                aria-pressed={current}
                aria-controls="partnership-brief partnership-ledger"
                style={{ '--chip': item.accent, '--chip-ink': item.ink, '--i': index } as CSSProperties}
                onClick={() => selectChapter(index)}
              >
                <span>{item.number}</span>
                {item.label}
              </button>
            );
          })}
        </div>
      </div>

      <PartnershipBrief partner={partner} product={product} />

      <div className={styles.story} ref={stageRef} data-motion-scene>
        <div className={styles.stage} data-step={story.step}>
          {chapter.frames.map((item, index) => index === 0 || (visible && index <= story.step + 1) || story.step === index ? (
            <img
              key={`${chapter.id}-${index}`}
              className={styles.frame}
              data-action={item.action}
              data-visible={story.step === index || undefined}
              src={storyFramePath(chapter, index)}
              alt={story.step === index ? item.alt : ''}
              aria-hidden={story.step === index ? undefined : true}
              loading={index === 0 ? 'eager' : 'lazy'}
              fetchPriority={index === 0 ? 'high' : 'auto'}
              decoding="async"
            />
          ) : null)}
          <FrameEffect key={`${story.revision}-${chapter.id}-${story.step}`} effect={frame.effect} />
          <span key={`cut-${story.revision}-${story.step}`} className={styles.badge} aria-hidden="true">
            {chapter.label} · 컷 {story.step + 1}/4 · {frame.caption}
          </span>
          <span key={`reaction-${story.revision}-${story.step}`} className={styles.reaction} aria-hidden="true">{frame.reaction}</span>
          {story.step === LAST_STEP && <span key={`crash-${story.revision}`} className={styles.crashBurst} aria-hidden="true">쾅!</span>}
          {story.revision > 0 && <span key={`wipe-${story.revision}`} className={styles.wipe} aria-hidden="true" />}
          {chapter.id === 'sponsorship' && story.step === LAST_STEP && !quiet && (
            <ReceiptScene key={story.revision} afterStory />
          )}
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

        <div className={styles.actions}>
          <button type="button" className={styles.play} onClick={togglePlay}>
            <PlayIcon size={16} aria-hidden="true" /> {playLabel}
          </button>
          <button type="button" className={styles.primary} onClick={onInquiry}>
            제휴 구함 게시판 보기 <ArrowDownRight size={17} aria-hidden="true" />
          </button>
        </div>
        <a className={styles.toLedger} href={partner.id === 'sponsorship' && phase === 'end' ? '#sponsor-ending' : '#partnership-ledger'}>
          {partner.id === 'sponsorship' && phase === 'end' ? '마지막 영수증 보기' : `${partner.label} · 기대 vs 현실 장부`}
          <ArrowDownRight size={17} aria-hidden="true" />
        </a>
      </div>

      <div className={styles.board} data-phase={phase} ref={boardRef} data-motion-scene>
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
              <BoardPaused.Provider value={!boardVisible || story.status === 'paused'}>
                <Board step={story.step} />
              </BoardPaused.Provider>
            </div>
          )}
        </div>
        <div className={styles.caption} aria-live={running ? 'off' : 'polite'}>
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
