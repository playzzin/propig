'use client';

import { ArrowDown, ChevronLeft, ChevronRight } from 'lucide-react';
import { useState, useSyncExternalStore } from 'react';
import { SITE_MODE_NAMES } from '@/constants/siteHome';
import FounderStory from '@/components/corp/FounderStory';
import { Emo } from '@/components/corp/GeuttunStoryMotion';
import { useNearbyArt, useScene } from '@/components/corp/motion/Motion';
import { MoreStories, SectionHead, StoryHero, StoryPage } from './StoryShell';
import { STORY_COUNTS, TOON_EPISODES } from './storyData';
import { ToonCut } from './ToonCut';
import base from './Story.module.css';
import styles from './StoryPages.module.css';

const onHash = (notify: () => void) => {
  window.addEventListener('hashchange', notify);
  return () => window.removeEventListener('hashchange', notify);
};
const readHash = () => window.location.hash.slice(1);

/** 네 컷 웹툰 읽기. 주소 끝의 #화-id 로 바로 그 화를 열고, 그다음부터는 누른 화를 따른다 */
function ToonReader() {
  const hash = useSyncExternalStore(onHash, readHash, () => '');
  const [picked, setPicked] = useState<{ hash: string; index: number } | null>(null);
  const { ref, near } = useNearbyArt<HTMLElement>();
  const linked = Math.max(0, TOON_EPISODES.findIndex((episode) => episode.id === hash));
  const index = picked?.hash === hash ? picked.index : linked;
  const episode = TOON_EPISODES[index];

  const open = (next: number, scroll = false) => {
    setPicked({ hash, index: next });
    if (scroll) document.getElementById('dev-survival')?.scrollIntoView({ behavior: window.matchMedia('(prefers-reduced-motion: reduce)').matches ? 'instant' : 'smooth', block: 'start' });
  };

  return (
    <section ref={ref} id="dev-survival" className={styles.anchor} aria-labelledby="dev-survival-title">
      <SectionHead id="dev-survival-title" eyebrow="FOUR-CUT TOON" title="그뚠이 개발 생존기">“3일이면 끝나요”로 시작한 앱 하나가 완성되기까지, 네 컷씩 {STORY_COUNTS.toon}편입니다.</SectionHead>
      <div className={styles.episodes} role="group" aria-label="화 고르기">
        {TOON_EPISODES.map((item, position) => (
          <button key={item.id} id={item.id} type="button" aria-pressed={position === index} onClick={() => open(position)}>
            <small>EP.{item.episode}</small><b>{item.label}</b>
          </button>
        ))}
      </div>
      <article key={episode.id} className={styles.reader} aria-labelledby="toon-episode-title">
        <header>
          <span>EP.{episode.episode} · {episode.day}</span>
          <h3 id="toon-episode-title">{episode.title}</h3>
          <p>{episode.description}</p>
        </header>
        <ol className={styles.cuts}>
          {episode.panels.map((panel, position) => (
            <li key={panel.image}><ToonCut panel={panel} label={`${episode.label} ${position + 1}번째 컷`} load={near} /></li>
          ))}
        </ol>
        <footer>
          <button type="button" className={base.ghost} disabled={index === 0} onClick={() => open(index - 1, true)}><ChevronLeft size={20} aria-hidden="true" />이전 화</button>
          <span>{index + 1} / {TOON_EPISODES.length}</span>
          <button type="button" className={base.primary} disabled={index === TOON_EPISODES.length - 1} onClick={() => open(index + 1, true)}>다음 화<ChevronRight size={20} aria-hidden="true" /></button>
        </footer>
      </article>
    </section>
  );
}

export function StoryWebtoon() {
  const { ref, visible } = useScene<HTMLElement>();
  return (
    <StoryPage trail="storyWebtoon">
      <StoryHero
        kicker={`${SITE_MODE_NAMES.blog} · 그뚠웹툰`}
        title={<>웃기지? <em>난 안 웃겼어.</em></>}
        art={(
          <div className={styles.toonArt} aria-hidden="true">
            <img src="/images/corp/founder-story/book/episode-1.webp" width={1024} height={1536} alt="" />
            <img src={TOON_EPISODES[0].panels[3].image} width={1536} height={1024} alt="" />
          </div>
        )}
      >
        <p>창업하다 생긴 일을 만화로 옮겼습니다. 지금 읽을 수 있는 작품은 두 편이고, 모두 무료입니다.</p>
        <div className={styles.works}>
          <a href="#founder-story"><b>창업배경</b><small>본편 {STORY_COUNTS.founderMain}화 · 비하인드 {STORY_COUNTS.founderBehind}편</small><ArrowDown size={18} aria-hidden="true" /></a>
          <a href="#dev-survival"><b>그뚠이 개발 생존기</b><small>네 컷 {STORY_COUNTS.toon}편</small><ArrowDown size={18} aria-hidden="true" /></a>
        </div>
      </StoryHero>

      {/* 창업배경 책은 밝은 바탕을 전제로 만든 화면이라 종이 위에 올린다 */}
      <div className={styles.paper}><FounderStory /></div>

      <ToonReader />

      <section ref={ref} className={base.soon} aria-labelledby="toon-soon-title">
        <div className={base.soonArt}><Emo id="think" play={visible} fx className={base.emoticon} /></div>
        <div>
          <h2 id="toon-soon-title">새 연재는 준비 중입니다</h2>
          <p>아직 공개 날짜가 정해지지 않았습니다. 새 작품이 완성되면 이 화면에 올립니다.</p>
        </div>
      </section>

      <MoreStories current="webtoon" />
    </StoryPage>
  );
}
