const products = '/images/corp/products';

export const YOUTUBE_SHORT = {
  id: 'geuttun-armor',
  title: '그뚠이의 갑옷 점검',
  description: '그뚠이와 자비스의 갑옷 자동 착용 테스트. 헬멧·어깨·장갑까지는 착착 잠겼는데, 배 판이 끝내 안 닫히더니 펑 터져 버립니다.',
  src: '/videos/corp/youtube-geuttun-armor-flow.mp4',
  poster: '/videos/corp/youtube-geuttun-armor-flow.webp',
  captions: '/videos/corp/youtube-geuttun-armor-flow.vtt',
  durationMs: 16_000,
} as const;

export const SIMPLYPIG_INTRO_SHORT = {
  id: 'simplypig-intro',
  title: '그뚠이와 서류 폭주',
  description: '프린터가 쏟아낸 서류 더미 앞에서 그뚠이는 자동화 버튼을 누릅니다. SIMPLYPIG의 회사 인트로입니다.',
  src: '/videos/corp/youtube-simplypig-intro.mp4',
  poster: '/videos/corp/youtube-simplypig-intro.webp',
  captions: '/videos/corp/youtube-simplypig-intro.vtt',
  durationMs: 20_000,
} as const;

export const DUCK_DIRECTOR_SHORT = {
  id: 'duck-director',
  title: '오리 감독의 첫 촬영',
  description: '슬레이트를 든 그뚠이와 빨간 녹화 버튼을 노리는 고무오리. 오늘 촬영장의 감독은 누구일까요?',
  src: '/videos/corp/youtube-duck-director.mp4',
  poster: '/videos/corp/youtube-duck-director.webp',
  captions: '/videos/corp/youtube-duck-director.vtt',
  durationMs: 20_000,
} as const;

export type YouTubeShortFilm = typeof YOUTUBE_SHORT | typeof DUCK_DIRECTOR_SHORT | typeof SIMPLYPIG_INTRO_SHORT;

export const SHOWREEL_MEDIA = {
  screens: {
    desktop: `${products}/global/desktop-workspace.svg`,
    mobile: `${products}/global/mobile-workspace.svg`,
  },
  mascots: {
    work: `${products}/global/ddunddun-work.webp`,
    point: `${products}/global/ddunddun-point.webp`,
    success: `${products}/global/ddunddun-success.webp`,
  },
  automation: {
    pc: `${products}/automation/geudduni-pc.webp`,
    phone: `${products}/automation/geudduni-phone.webp`,
    voice: `${products}/automation/geudduni-voice.webp`,
  },
  webtoon: '/images/corp/founder-story/episode-1.webp',
  productFilmPoster: '/videos/corp/product-story-youtube.jpg',
} as const;
