import { BLOG_PATHS } from '@/constants/blogMenu';
import { STORY_EMOTICON_COUNT } from '@/app/blog/_emoticons/collection';
import { founderBehindCount, founderSheets, episodes } from '@/components/corp/founderStoryData';
import { DEV_SCENES, type ToonPanel } from '@/components/corp/productDevStory';
import { DUCK_DIRECTOR_SHORT, SIMPLYPIG_INTRO_SHORT, YOUTUBE_SHORT } from '@/components/corp/productShowreelMedia';

/* 화면에 적는 편수는 모두 실제로 공개된 작품에서 센다. 없는 작품은 넣지 않는다. */

/* ───────── 웹툰 ───────── */

/** 그뚠이 개발 생존기: 네 컷 웹툰만 고른다(마지막 완성작 공개 장면은 만화가 아니다) */
export const TOON_EPISODES = DEV_SCENES.filter((scene) => scene.kind !== 'showcase');

export type ToonEpisode = (typeof TOON_EPISODES)[number];

/** 홈의 ‘오늘의 한 컷’에서 뽑는 컷 전부 */
export const TOON_CUTS: readonly { episode: ToonEpisode; panel: ToonPanel; order: number }[] = TOON_EPISODES.flatMap(
  (episode) => episode.panels.map((panel, index) => ({ episode, panel, order: index + 1 })),
);

/** 창업배경 책의 화별 쪽수(본편 + 비하인드) */
export const FOUNDER_PAGES = episodes.map((episode, index) => ({
  episode: index + 1,
  title: episode.title,
  pages: founderSheets.filter((sheet) => sheet.episode === index + 1).length,
}));

/* ───────── 영상 ───────── */

export type StoryVideo = {
  id: string;
  title: string;
  description: string;
  src: string;
  poster: string;
  captions: string;
  seconds: number;
  shape: 'wide' | 'tall';
  silent?: boolean;
};

const fromShort = (short: typeof YOUTUBE_SHORT | typeof DUCK_DIRECTOR_SHORT | typeof SIMPLYPIG_INTRO_SHORT): StoryVideo => ({
  id: short.id,
  title: short.title,
  description: short.description,
  src: short.src,
  poster: short.poster,
  captions: short.captions,
  seconds: Math.round(short.durationMs / 1000),
  shape: 'tall',
});

export const STORY_VIDEOS: readonly StoryVideo[] = [
  {
    id: 'brand-film',
    title: '빈 종이에서 시작한 하루',
    description: '빈 스케치북 앞에서 머뭇거리던 주인공이 작은 선 하나를 긋고, 하루의 순간이 웹툰 한 페이지가 되기까지. 그뚠스토리 브랜드 영상입니다.',
    src: '/videos/corp/brands/geuttun-story.mp4',
    poster: '/videos/corp/brands/geuttun-story.webp',
    captions: '/videos/corp/brands/geuttun-story.vtt',
    seconds: 30,
    shape: 'wide',
  },
  {
    id: 'geuttuni-day',
    title: '그뚠이의 하루',
    description: '현장에서 인사하고, 작업일지를 쓰고, 할 일을 하나 지웠더니 둘이 늘어난 날. 그 소동을 밤에 웹툰 한 컷으로 옮깁니다.',
    src: '/videos/corp/geuttuni-day.mp4',
    poster: '/images/corp/introduction-day/morning.webp',
    captions: '/videos/corp/geuttuni-day.vtt',
    seconds: 15,
    shape: 'wide',
    silent: true,
  },
  fromShort(DUCK_DIRECTOR_SHORT),
  {
    id: 'five-second-shift',
    title: '그뚠이의 5초 출근',
    description: '신나게 타자를 치던 그뚠이가 5초 만에 방전됩니다. 마음은 아직 전력 질주, 손가락은 하나만 근무 중.',
    src: '/videos/corp/youtube-five-second-shift.mp4',
    poster: '/videos/corp/youtube-five-second-shift.webp',
    captions: '/videos/corp/youtube-five-second-shift.vtt',
    seconds: 20,
    shape: 'tall',
  },
  fromShort(YOUTUBE_SHORT),
  fromShort(SIMPLYPIG_INTRO_SHORT),
];

/* ───────── 집계 ───────── */

export const STORY_COUNTS = {
  founderMain: episodes.length,
  founderBehind: founderBehindCount,
  founderPages: founderSheets.length,
  toon: TOON_EPISODES.length,
  video: STORY_VIDEOS.length,
} as const;

export const STORY_TOTAL = STORY_COUNTS.founderPages + STORY_COUNTS.toon + STORY_COUNTS.video;

/* ───────── 안내 책장 ───────── */

export type StoryGuide = {
  id: 'brand' | 'characters' | 'webtoon' | 'video';
  name: string;
  href: string;
  image: string;
  /** 그림에서 보여 줄 중심(object-position) */
  focus?: string;
  line: string;
  joke: string;
  accent: string;
};

export const STORY_GUIDES: readonly StoryGuide[] = [
  {
    id: 'brand', name: '브랜드소개', href: BLOG_PATHS.brand, accent: '#ffd84d',
    image: '/videos/corp/brands/geuttun-story.webp',
    line: '빈 종이에서 시작한 캐릭터 브랜드. 왜 그리고, 무엇을 만드는지 소개합니다.',
    joke: '수익 모델은 웃음입니다. (현금 아님)',
  },
  {
    id: 'characters', name: '캐릭터소개', href: BLOG_PATHS.characters, accent: '#ff8fb8',
    image: '/images/corp/home/gddooni/home-mood.webp',
    line: `흰 런닝에 파란 추리닝. 그뚠이와 주변 인물, 움직이는 이모티콘 ${STORY_EMOTICON_COUNT}종.`,
    joke: '기본 표정이 시큰둥할 뿐, 화난 거 아닙니다.',
  },
  {
    id: 'webtoon', name: '그뚠웹툰', href: BLOG_PATHS.webtoon, accent: '#6edfff',
    image: '/images/corp/products/dev-toon/s1-p4.webp',
    line: `창업배경 본편 ${STORY_COUNTS.founderMain}화와 비하인드 ${STORY_COUNTS.founderBehind}편, 네 컷 개발 생존기 ${STORY_COUNTS.toon}편.`,
    joke: '웃기지만 거의 실화라서 더 슬픕니다.',
  },
  {
    id: 'video', name: '그뚠영상', href: BLOG_PATHS.video, accent: '#7be495',
    image: '/videos/corp/youtube-duck-director.webp', focus: 'center 34%',
    line: `브랜드 영상부터 20초 쇼츠까지 ${STORY_COUNTS.video}편. 전부 한국어 자막이 있습니다.`,
    joke: '감독은 고무오리, 배우는 그뚠이.',
  },
];

/* ───────── 작업 도구 (예전 블로그 대시보드에서 쓰던 기능) ───────── */

export const STORY_TOOLS = [
  { label: '글감 수집', path: '/bookmarks', icon: 'bookmark', description: '참고할 링크와 자료를 저장합니다.' },
  { label: '기본 메모', path: '/propig/memos', icon: 'file-lines', description: '제목 후보와 초안을 적어 둡니다.' },
  { label: 'YouTube 분석', path: '/youtube-analyze', icon: 'circle-play', description: '영상에서 참고할 내용을 뽑습니다.' },
  { label: '사진첩', path: '/admin/photos', icon: 'images', description: '그림과 사진 자료를 찾습니다.' },
] as const;

/* ───────── 캐릭터 ───────── */

export const GEUTTUN_PROFILE: readonly (readonly [string, string])[] = [
  ['이름', '그뚠이'],
  ['기본 표정', '시큰둥'],
  ['특기', '버티기 · 눕기'],
  ['복장', '흰 런닝 + 파란 추리닝'],
  ['약점', '서버비, 그리고 파리'],
  ['소지품', '금화 0개 · 나방 3마리 · 구겨진 청구서 12장'],
];

export type StoryCast = {
  id: string;
  name: string;
  role: string;
  line: string;
  image: string;
  /** strip: 4프레임 가로 스트립, cutout: 배경 없는 그림, photo: 장면 그림 */
  kind: 'strip' | 'cutout' | 'photo';
  focus?: string;
  /** 큰 장면에서 인물만 크게 보일 배율 */
  zoom?: number;
  /** 스트립 한 바퀴 시간 */
  ms?: number;
  href: string;
  where: string;
  accent: string;
};

export const STORY_CAST: readonly StoryCast[] = [
  {
    id: 'duck', name: '고무오리', role: '감독', kind: 'photo', image: '/videos/corp/youtube-duck-director.webp', focus: '0% 100%', zoom: 1.6, accent: '#ffd84d',
    line: '쿠션에서 날아올라 녹화 버튼을 몸으로 누릅니다. 촬영장에서 제일 높은 분.',
    href: `${BLOG_PATHS.video}#duck-director`, where: '오리 감독의 첫 촬영',
  },
  {
    id: 'clones', name: 'AI 분신들', role: '직원 100명', kind: 'photo', image: '/images/corp/staff/gddooni/staff-clone.webp', focus: '78% 30%', accent: '#6edfff',
    line: '빨간 버튼을 누를 때마다 늘어납니다. 얼굴도 의견도 전원 그뚠이.',
    href: '/corp/company/staff-intro', where: '그뚠엔터 직원소개',
  },
  {
    id: 'dragon', name: '용', role: '이길 수 있는 상대', kind: 'strip', image: '/images/corp/ceo-show/cast/dragon-idle.webp', ms: 1100, accent: '#7be495',
    line: '그뚠이가 칼 한 자루로 쓰러뜨린 상대. 그런데 용 잡을 일이 없습니다.',
    href: '/corp/company/ceo-intro', where: '그뚠엔터 대표소개',
  },
  {
    id: 'fly', name: '파리', role: '이길 수 없는 상대', kind: 'strip', image: '/images/corp/ceo-show/cast/fly.webp', ms: 420, accent: '#ff8fb8',
    line: '용도 잡은 그뚠이가 유일하게 도망친 상대. 한 마리면 충분합니다.',
    href: '/corp/company/ceo-intro', where: '그뚠엔터 대표소개',
  },
  {
    id: 'mom', name: '엄마', role: '반찬 배달', kind: 'cutout', image: '/images/corp/products/iot/mom-sneak.webp', accent: '#c4a5ff',
    line: '반찬을 들고 왔다가 스마트홈 경보에 걸렸습니다. “아니 나 얘 엄마라니까요~!”',
    href: '/corp/company/product-introduction', where: '그뚠엔터 제품소개',
  },
];
