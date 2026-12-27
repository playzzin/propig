'use client';

import Link from 'next/link';
import { BLOG_PATHS } from '@/constants/blogMenu';
import { SITE_MODE_NAMES } from '@/constants/siteHome';
import GeuttunStoryMotion from '@/components/corp/GeuttunStoryMotion';
import { STORY_EMOTICON_COUNT } from '@/app/blog/_emoticons/collection';
import { MoreStories, SectionHead, StoryHero, StoryPage, type StoryStyle } from './StoryShell';
import { STORY_COUNTS, STORY_VIDEOS } from './storyData';
import { StoryVideoCard } from './StoryVideoCard';
import base from './Story.module.css';
import styles from './StoryPages.module.css';

const MAKES = [
  { name: '웹툰', count: `${STORY_COUNTS.founderPages + STORY_COUNTS.toon}편`, text: '창업하며 겪은 일을 책 한 권과 네 컷 만화로 옮겼습니다.', href: BLOG_PATHS.webtoon, image: '/images/corp/founder-story/book/episode-1.webp', accent: '#6edfff' },
  { name: '영상', count: `${STORY_COUNTS.video}편`, text: '길어야 30초. 그뚠이가 움직이고, 넘어지고, 퇴근합니다.', href: BLOG_PATHS.video, image: '/videos/corp/youtube-five-second-shift.webp', accent: '#7be495' },
  { name: '이모티콘', count: `${STORY_EMOTICON_COUNT}종`, text: '말하기 귀찮을 때 대신 움직이는 그뚠이입니다.', href: `${BLOG_PATHS.characters}#emoticons`, image: '/images/corp/story/emoticons/thumb/lol.webp', accent: '#ff8fb8', cutout: true },
] as const;

export function StoryBrand() {
  const film = STORY_VIDEOS.find((video) => video.id === 'brand-film') ?? STORY_VIDEOS[0];
  return (
    <StoryPage trail="storyBrand">
      <StoryHero
        kicker={`${SITE_MODE_NAMES.blog} · 브랜드소개`}
        title={<>빈 종이에서 시작한 <em>{SITE_MODE_NAMES.blog}</em></>}
        art={<img className={styles.logo} src="/images/corp/introduction-day/geuttun-story.webp" width={256} height={256} alt={`${SITE_MODE_NAMES.blog} 로고`} />}
      >
        <p>작은 목표에서 시작한 창업과 일상, 그 뒤의 솔직한 이야기를 웹툰으로 전하는 캐릭터 브랜드입니다.</p>
        <div className={base.actions}>
          <Link href={BLOG_PATHS.webtoon} prefetch={false} className={base.primary}>웹툰부터 보기</Link>
          <Link href={BLOG_PATHS.characters} prefetch={false} className={base.ghost}>그뚠이 만나기</Link>
        </div>
      </StoryHero>

      <section aria-labelledby="brand-film-title">
        <SectionHead id="brand-film-title" eyebrow="BRAND FILM" title="30초로 보는 시작">빈 스케치북 한 장이 웹툰 한 페이지가 되기까지의 이야기입니다.</SectionHead>
        <StoryVideoCard video={film} layout="side" />
      </section>

      <section aria-labelledby="brand-make-title">
        <SectionHead id="brand-make-title" eyebrow="WHAT WE MAKE" title="그뚠이 하나로 만드는 것들">지금 바로 볼 수 있는 것만 적었습니다.</SectionHead>
        <ul className={styles.makes}>
          {MAKES.map((item) => (
            <li key={item.name}>
              <Link href={item.href} prefetch={false} style={{ '--accent': item.accent } as StoryStyle}>
                <figure data-cutout={'cutout' in item || undefined}><img src={item.image} alt="" loading="lazy" decoding="async" /></figure>
                <span><b>{item.name} <em>{item.count}</em></b><small>{item.text}</small></span>
              </Link>
            </li>
          ))}
        </ul>
      </section>

      <section aria-labelledby="brand-plan-title">
        <SectionHead id="brand-plan-title" eyebrow="PLAN & REALITY" title="계획과 현실" />
        <div className={styles.plans}>
          <article data-tone="plan"><h3>계획</h3><p>그뚠이 캐릭터로 돈을 번다.</p></article>
          <article data-tone="now"><h3>지금</h3><p>돈 대신 웃음을 받기로 했습니다. 웹툰도 영상도 이모티콘도 전부 무료, 서버비는 그뚠이가 웃으며 냅니다.</p></article>
          <article data-tone="next"><h3>다음</h3><p>이모티콘 정식 출시와 굿즈를 준비하고 있습니다. 아직 파는 물건은 없습니다.</p></article>
        </div>
      </section>

      <section aria-labelledby="brand-motion-title">
        <SectionHead id="brand-motion-title" eyebrow="MOTION" title="움직이는 브랜드 소개">소개용으로 만든 연출입니다. 화면 속 글과 숫자는 예시이고, 실제 작품은 그뚠웹툰과 그뚠영상에 있습니다.</SectionHead>
        <GeuttunStoryMotion />
      </section>

      <MoreStories current="brand" />
    </StoryPage>
  );
}
