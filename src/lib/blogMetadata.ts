import type { Metadata } from 'next';
import { BLOG_PATHS } from '@/constants/blogMenu';
import { STORY_EMOTICON_COUNT } from '@/app/blog/_emoticons/collection';
import { SITE_MODE_NAMES } from '@/constants/siteHome';

type BlogPage = keyof typeof BLOG_PATHS;

const BLOG_PAGE_META: Record<BlogPage, { title?: string; description: string }> = {
  home: {
    description: '웃자고 그렸는데 거의 다 실화입니다. 그뚠이의 웹툰과 영상, 캐릭터 이야기를 한곳에서 만나보세요.',
  },
  brand: {
    title: '브랜드소개',
    description: '빈 종이에서 시작한 캐릭터 브랜드 그뚠스토리. 왜 그리고 무엇을 만드는지 소개합니다.',
  },
  characters: {
    title: '캐릭터소개',
    description: `흰 런닝에 파란 추리닝, 시큰둥한 얼굴. 그뚠이와 주변 인물, 움직이는 이모티콘 ${STORY_EMOTICON_COUNT}종을 소개합니다.`,
  },
  webtoon: {
    title: '그뚠웹툰',
    description: '창업배경, 개발 생존기, 새 연재까지. 움직이는 그뚠이 웹툰을 시리즈별로 골라 스크롤이나 책넘김으로 읽어보세요.',
  },
  video: {
    title: '그뚠영상',
    description: '그뚠스토리 브랜드 영상과 그뚠이가 나오는 짧은 영상을 자막과 함께 봅니다.',
  },
};

/** 그뚠스토리 화면의 탭 제목과 공유 카드. 회사 화면(corpMetadata)과 사이트 이름이 다르다. */
export function blogMetadata(page: BlogPage): Metadata {
  const site = SITE_MODE_NAMES.blog;
  const { title: name, description } = BLOG_PAGE_META[page];
  const title = name ? `${name} | ${site}` : site;
  const path = BLOG_PATHS[page];
  const images = [{ url: '/images/corp/og/geuttun-og.jpg', width: 1200, height: 630, alt: `${site} — 그뚠이 이야기` }];

  return {
    title,
    description,
    alternates: { canonical: path },
    openGraph: { type: 'website', siteName: site, locale: 'ko_KR', url: path, title, description, images },
    twitter: { card: 'summary_large_image', title, description, images },
  };
}
