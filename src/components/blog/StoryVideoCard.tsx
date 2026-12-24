'use client';

import type { SyntheticEvent } from 'react';
import type { StoryVideo } from './storyData';
import styles from './StoryPages.module.css';

/** 한 편을 재생하면 같은 묶음 안의 다른 영상은 멈춘다 */
export function pauseOtherVideos(event: SyntheticEvent<HTMLElement>) {
  event.currentTarget.querySelectorAll('video').forEach((video) => { if (video !== event.target) video.pause(); });
}

export function StoryVideoCard({ video, layout }: { video: StoryVideo; layout?: 'side' }) {
  return (
    <article id={video.id} className={styles.film} data-shape={video.shape} data-layout={layout}>
      <video controls playsInline preload="none" poster={video.poster} aria-label={video.title}>
        <source src={video.src} type="video/mp4" />
        <track kind="captions" src={video.captions} srcLang="ko" label="한국어" />
        <a href={video.src}>{video.title} 영상 파일 열기</a>
      </video>
      <div className={styles.filmText}>
        <h3>{video.title}</h3>
        <p>{video.description}</p>
        <small>{video.seconds}초 · 한국어 자막{video.silent ? ' · 소리 없는 영상' : ''}</small>
      </div>
    </article>
  );
}
