'use client';

import { useEffect, useRef, useState } from 'react';
import { motionPacks } from './clips';
import { POSTER_COLUMNS } from './collection';
import { loadClip } from './motion';
import posters from './posters.webp';
import styles from './Emoticons.module.css';

export const STORY_EMOTICONS = motionPacks.flat().map((clip, index) => ({ ...clip, index }));
type Sticker = (typeof STORY_EMOTICONS)[number];

export function Thumbnail({ item }: { item: Sticker }) {
  const rows = Math.ceil(STORY_EMOTICONS.length / POSTER_COLUMNS);
  const x = (item.index % POSTER_COLUMNS) / (POSTER_COLUMNS - 1);
  const y = Math.floor(item.index / POSTER_COLUMNS) / (rows - 1);
  return (
    <span aria-hidden="true" className={styles.poster} style={{
      backgroundImage: `url("${posters.src}")`,
      backgroundSize: `${POSTER_COLUMNS * 100}% ${rows * 100}%`,
      backgroundPosition: `${x * 100}% ${y * 100}%`,
    }} />
  );
}

function PlayingClip({ clip }: { clip: Sticker }) {
  const canvas = useRef<HTMLCanvasElement>(null);
  const [ready, setReady] = useState(false);
  useEffect(() => {
    const ctx = canvas.current?.getContext('2d');
    if (!ctx) return;
    let stopped = false;
    let timer: number | undefined;
    loadClip(clip).then(draw => {
      if (stopped) return;
      let index = 0;
      const step = () => {
        const [pose, holdMs] = clip.beats[index];
        draw(ctx, pose);
        index = (index + 1) % clip.beats.length;
        timer = window.setTimeout(step, holdMs);
      };
      step();
      setReady(true);
    }).catch(() => {
      // 원화 로드 실패 시 미리 받아 둔 대표 컷을 유지한다.
    });
    return () => {
      stopped = true;
      window.clearTimeout(timer);
    };
  }, [clip]);

  return (
    <span className={styles.movie} aria-hidden="true">
      {!ready && <Thumbnail item={clip} />}
      <canvas ref={canvas} width={384} height={384} />
    </span>
  );
}

export function StoryEmoticon({ item, play }: { item: Sticker; play: boolean }) {
  return play ? <PlayingClip key={item.id} clip={item} /> : <Thumbnail item={item} />;
}
