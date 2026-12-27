'use client';

import { ChevronLeft, ChevronRight, Pause, Play } from 'lucide-react';
import { useRef, useState } from 'react';
import { SectionHead, type StoryStyle } from '@/components/blog/StoryShell';
import { useQuietMotion, useScene } from '@/components/corp/motion/Motion';
import { PACK_NAMES, PACK_SIZE } from './collection';
import { STORY_EMOTICONS, StoryEmoticon, Thumbnail } from './StoryEmoticon';
import styles from './Emoticons.module.css';

const total = STORY_EMOTICONS.length;

export function Emoticons() {
  const { ref, visible } = useScene<HTMLDivElement>();
  const grid = useRef<HTMLDivElement>(null);
  const reduced = useQuietMotion();
  const [still, setStill] = useState(false);
  const [picked, setPicked] = useState(0);
  const [replay, setReplay] = useState(0);
  const current = STORY_EMOTICONS[picked];
  const pack = Math.floor(picked / PACK_SIZE);
  const start = pack * PACK_SIZE;
  function pick(index: number, reveal = false) {
    const next = (index + total) % total;
    setPicked(next);
    setReplay(n => n + 1);
    if (!visible) {
      ref.current?.scrollIntoView({ block: 'nearest', behavior: 'instant' });
    } else if (reveal) {
      grid.current?.children[next % PACK_SIZE]?.scrollIntoView({ block: 'nearest', behavior: 'instant' });
    }
  }

  return (
    <section id="emoticons" aria-labelledby="emoticons-title" className={styles.gallery}>
      <SectionHead id="emoticons-title" eyebrow="EMOTICONS" title={`움직이는 이모티콘 ${total}종`}>
        양말 하나 신는 데도 온 힘을 다하는 그뚠이. 지금 내 기분에 딱 맞는 한마디를 골라 보세요.
      </SectionHead>
      <div className={styles.layout}>
        <div className={styles.player}>
          <div className={styles.stage} ref={ref} style={{ '--c': current.color } as StoryStyle}>
            <span className={styles.number}>{String(picked + 1).padStart(3, '0')} / {total}</span>
            {!reduced && (
              <button type="button" className={styles.toggle} aria-label={still ? '움직임 켜기' : '움직임 끄기'} onClick={() => setStill(!still)}>
                {still ? <Play size={17} fill="currentColor" /> : <Pause size={17} fill="currentColor" />}
              </button>
            )}
            <div key={replay} className={styles.art}>
              <StoryEmoticon item={current} visible={visible} play={!reduced && !still} />
            </div>
            <div className={styles.nav}>
              <button type="button" aria-label="이전 이모티콘" onClick={() => pick(picked - 1, true)}><ChevronLeft /></button>
              <span aria-live="polite" aria-atomic="true">
                <b>{current.word}</b>
                <span>{current.label}</span>
              </span>
              <button type="button" aria-label="다음 이모티콘" onClick={() => pick(picked + 1, true)}><ChevronRight /></button>
            </div>
          </div>
          <div className={styles.packs} role="group" aria-label="이모티콘 종류">
            {PACK_NAMES.map((name, index) => (
              <button key={name} type="button" aria-pressed={index === pack} onClick={() => pick(index * PACK_SIZE, true)}>
                {name}<small>{PACK_SIZE}</small>
              </button>
            ))}
          </div>
        </div>
        <div ref={grid} className={styles.grid} role="group" aria-label="이모티콘 고르기">
          {STORY_EMOTICONS.slice(start, start + PACK_SIZE).map((item, index) => (
            <button key={item.id} type="button" aria-label={`${item.word} · ${item.label}`} aria-pressed={picked === start + index}
              style={{ '--c': item.color } as StoryStyle} onClick={() => pick(start + index)}>
              <Thumbnail item={item} />
              <span>{item.word}</span>
            </button>
          ))}
        </div>
      </div>
    </section>
  );
}
