import type { Metadata } from 'next';
import { SITE_MODE_NAMES } from '@/constants/siteHome';

export const SITE_ORIGIN = 'https://propig-63524.web.app';
export const SITE_BRAND = '그뚠';
export const SITE_DESCRIPTION = '방구석에서 세계로. 그뚠이의 회사 SIMPLYPIG를 소개합니다.';

interface CorpPageMeta {
  title: string;
  description: string;
}

const CORP_PAGE_META: Record<string, CorpPageMeta> = {
  '/corp': {
    title: SITE_MODE_NAMES.corp,
    description: SITE_DESCRIPTION,
  },
  '/corp/company/introduction': {
    title: '회사소개',
    description: '방구석에서 세계로. 서울에서 전국과 세계를 꿈꾸는 그뚠이의 이야기와 네 브랜드를 만나보세요.',
  },
  '/corp/company/ceo-intro': {
    title: '대표소개',
    description: '그뚠 대표의 인사말, 이력서, 창업 이야기. 용은 잡는데 파리는 못 잡는 대표를 소개합니다.',
  },
  '/corp/company/staff-intro': {
    title: '직원소개',
    description: '그뚠상사를 함께 굴리는 그뚠이와 동료들을 소개합니다.',
  },
  '/corp/company/product-introduction': {
    title: '제품소개',
    description: '데스크테리어, 스마트홈, 업무자동화까지. 그뚠이 패키지로 준비한 제품들을 만나보세요.',
  },
  '/corp/partnership/business': {
    title: '사업제휴',
    description: '같이 해볼까요? 망해도 웃으면서. 그뚠과 함께하는 사업 제휴 안내입니다.',
  },
  '/corp/partnership/advertising': {
    title: '광고제휴',
    description: '그뚠과 함께하는 광고 제휴 안내입니다. 결과는… 직접 보세요.',
  },
  '/corp/partnership/investment': {
    title: '투자제휴',
    description: '그뚠과 함께하는 투자 제휴 안내입니다. 엑셀 100장 말고 진짜 이야기를 나눠요.',
  },
  '/corp/partnership/sponsorship': {
    title: '후원하기',
    description: '그뚠이를 응원하는 후원 안내입니다.',
  },
  '/corp/careers/jobs': {
    title: '채용정보',
    description: '그뚠상사 상시 채용. 열정만 가져오세요. 월급은… 같이 찾아봐요.',
  },
  '/corp/careers/apply': {
    title: '지원하기',
    description: '그뚠상사 지원 창구. 해본 일과 같이 만들고 싶은 장면을 편하게 적어 주세요.',
  },
};

export const CORP_PAGE_PATHS = Object.keys(CORP_PAGE_META);

export function siteMetadata({
  siteName = SITE_BRAND,
  title = siteName,
  description = SITE_DESCRIPTION,
  path,
}: Partial<CorpPageMeta> & { siteName?: string; path?: string } = {}): Metadata {
  const images = [{
    url: '/images/corp/og/geuttun-og.jpg',
    width: 1200,
    height: 630,
    alt: '그뚠 — 방구석에서, 세계로!',
  }];

  return {
    title,
    description,
    openGraph: {
      type: 'website',
      siteName,
      locale: 'ko_KR',
      url: path,
      title,
      description,
      images,
    },
    twitter: { card: 'summary_large_image', title, description, images },
  };
}

export function corpMetadata(path: string): Metadata {
  const meta = CORP_PAGE_META[path];
  if (!meta) return siteMetadata();

  const title = path === '/corp' ? meta.title : `${meta.title} | ${SITE_MODE_NAMES.corp}`;
  return {
    ...siteMetadata({ siteName: SITE_MODE_NAMES.corp, title, description: meta.description, path }),
    alternates: { canonical: path },
  };
}
