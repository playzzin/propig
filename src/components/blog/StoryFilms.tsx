'use client';

import { SITE_MODE_NAMES } from '@/constants/siteHome';
import { Emo } from '@/components/corp/GeuttunStoryMotion';
import { useScene } from '@/components/corp/motion/Motion';
import { MoreStories, SectionHead, StoryHero, StoryPage } from './StoryShell';
import { STORY_COUNTS, STORY_VIDEOS } from './storyData';
import { pauseOtherVideos, StoryVideoCard } from './StoryVideoCard';
import base from './Story.module.css';
import styles from './StoryPages.module.css';

const WIDE = STORY_VIDEOS.filter((video) => video.shape === 'wide');
const TALL = STORY_VIDEOS.filter((video) => video.shape === 'tall');

export function StoryFilms() {
  const { ref, visible } = useScene<HTMLElement>();
  return (
    <StoryPage trail="storyVideo">
      <StoryHero
        kicker={`${SITE_MODE_NAMES.blog} · 그뚠영상`}
        title={<>길어야 <em>30초.</em><br />짧아서 다행입니다.</>}
        art={(
          <div className={styles.filmArt} aria-hidden="true">
            {TALL.slice(0, 3).map((video) => <img key={video.id} src={video.poster} width={720} height={1280} alt="" />)}
          </div>
        )}
      >
        <p>그뚠이가 나오는 영상 {STORY_COUNTS.video}편을 모았습니다. 재생 화면의 메뉴에서 한국어 자막을 켤 수 있습니다.</p>
        <div className={base.actions}>
          <a href="#shorts" className={base.primary}>쇼츠 {TALL.length}편 보기 ↓</a>
          <a href="#films" className={base.ghost}>가로 영상 {WIDE.length}편 보기 ↓</a>
        </div>
      </StoryHero>

      <div className={styles.films} onPlayCapture={pauseOtherVideos}>
        <section id="shorts" className={styles.anchor} aria-labelledby="shorts-title">
          <SectionHead id="shorts-title" eyebrow="SHORTS" title="세로로 보는 그뚠이">휴대폰을 돌리지 않아도 됩니다.</SectionHead>
          <div className={styles.filmsTall}>{TALL.map((video) => <StoryVideoCard key={video.id} video={video} />)}</div>
        </section>
        <section id="films" className={styles.anchor} aria-labelledby="films-title">
          <SectionHead id="films-title" eyebrow="FILMS" title="가로로 보는 그뚠이" />
          <div className={styles.filmsWide}>{WIDE.map((video) => <StoryVideoCard key={video.id} video={video} />)}</div>
        </section>
      </div>

      <section ref={ref} className={base.soon} aria-labelledby="film-soon-title">
        <div className={base.soonArt}><Emo id="dance" play={visible} fx className={base.emoticon} /></div>
        <div>
          <h2 id="film-soon-title">새 영상은 준비 중입니다</h2>
          <p>아직 공개 날짜가 정해지지 않았습니다. 새 영상이 완성되면 이 화면에 올립니다.</p>
        </div>
      </section>

      <MoreStories current="video" />
    </StoryPage>
  );
}
