import { DEFAULT_SITE_HOME_MENU_ITEMS } from '@/constants/siteHome';
import type { MenuItem } from '@/types/menu';

/** 그뚠스토리(blog 모드)의 공개 화면 주소. 화면 안 링크와 메뉴가 같은 값을 쓴다. */
export const BLOG_PATHS = {
  home: '/blog',
  brand: '/blog/brand',
  characters: '/blog/characters',
  webtoon: '/blog/webtoon',
  video: '/blog/video',
} as const;

const PUBLIC_ACCESS: Pick<MenuItem, 'type' | 'roles' | 'position'> = {
  type: 'link',
  roles: ['admin', 'user', 'partner', 'guest'],
  position: ['ceo', 'manager', 'staff'],
};

/**
 * 통합 메뉴에 등록하는 그뚠스토리 기본 메뉴.
 * 저장된 메뉴에는 menuService가 47판으로 올릴 때 한 번만 더하므로, 그 뒤 관리자가 고친 내용은 그대로 남는다.
 */
export const BLOG_MENU_ITEMS: MenuItem[] = [
  {
    ...DEFAULT_SITE_HOME_MENU_ITEMS.blog,
    sub: [
      { ...PUBLIC_ACCESS, id: 'blog-brand', text: '브랜드소개', path: BLOG_PATHS.brand, icon: 'star' },
      { ...PUBLIC_ACCESS, id: 'blog-characters', text: '캐릭터소개', path: BLOG_PATHS.characters, icon: 'user' },
    ],
  },
  { ...PUBLIC_ACCESS, id: 'blog-webtoon', text: '그뚠웹툰', path: BLOG_PATHS.webtoon, icon: 'book-open' },
  { ...PUBLIC_ACCESS, id: 'blog-video', text: '그뚠영상', path: BLOG_PATHS.video, icon: 'circle-play' },
];
