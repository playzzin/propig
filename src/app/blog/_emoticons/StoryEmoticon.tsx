'use client';

import { useEffect, useRef, useState } from 'react';
import { Emo, GEUTTUN_EMOTICONS } from '@/components/corp/GeuttunStoryMotion';
import base from '@/components/blog/Story.module.css';
import { motionPacks } from './clips';
import { POSTER_COLUMNS } from './collection';
import { loadClip, type Clip } from './motion';
import posters from './posters.webp';
import styles from './Emoticons.module.css';

// 웹툰 편집기와 기업 소개가 쓰는 원본 ID와 순서는 바꾸지 않는다.
const scenes = motionPacks.flat();
export const STORY_EMOTICONS = [...scenes.map((clip, index) => ({ ...clip, index })), ...GEUTTUN_EMOTICONS];
type Sticker = (typeof STORY_EMOTICONS)[number];

export function Thumbnail({ item }: { item: Sticker }) {
  if (!('index' in item)) return <Emo id={item.id} play={false} className={base.emoticon} />;
  const rows = Math.ceil(scenes.length / POSTER_COLUMNS);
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

function PlayingClip({ clip }: { clip: Clip & { index: number } }) {
  const canvas = useRef<HTMLCanvasElement>(null);
  const [ready, setReady] = useState(false);
  useEffect(() => {
    const ctx = canvas.current?.getContext('2d');
    if (!ctx) return;
    let stopped = false;
    let frame = 0;
    const scale = ctx.canvas.width / 100;
    ctx.setTransform(scale, 0, 0, scale, 0, 0);
    loadClip(clip).then(draw => {
      if (stopped) return;
      const start = performance.now();
      let last = -1;
      const tick = (now: number) => {
        const elapsed = Math.max(0, now - start);
        const step = Math.floor(elapsed * 30 / 1000);
        if (last !== step) {
          draw(ctx, (elapsed % clip.ms) / clip.ms * 100);
          last = step;
        }
        frame = requestAnimationFrame(tick);
      };
      tick(start);
      setReady(true);
    }).catch(() => {
      // 네트워크에서 원화 하나가 빠져도 완성된 대표 컷은 그대로 둔다.
    });
    return () => {
      stopped = true;
      cancelAnimationFrame(frame);
    };
  }, [clip]);

  return (
    <span className={styles.movie} aria-hidden="true">
      {!ready && <Thumbnail item={clip} />}
      <canvas ref={canvas} width={560} height={560} />
    </span>
  );
}

export function StoryEmoticon({ item, play }: { item: Sticker; play: boolean }) {
  if (!play) return <Thumbnail item={item} />;
  return 'index' in item
    ? <PlayingClip key={item.id} clip={item} />
    : <Emo id={item.id} play fx className={base.emoticon} />;
}
