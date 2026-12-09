// simply pig 유튜브 채널에 '일부 공개'로 올린 프로젝트 영상 목록.
// 로컬 영상(src)과 유튜브 영상 ID를 짝지어 두어, 페이지에서 유튜브 플레이어로도 쓸 수 있게 한다.
// youtubeId가 null인 영상은 유튜브 하루 업로드 한도 때문에 아직 올리지 못한 것이다.

export type ProjectYouTubeVideo = {
  key: string;
  title: string;
  src: string;
  format: 'short' | 'video';
  youtubeId: string | null;
};

export const PROJECT_YOUTUBE_VIDEOS = [
  { key: 'geuttun-armor', title: '그뚠이의 갑옷 점검', src: '/videos/corp/youtube-geuttun-armor-flow.mp4', format: 'short', youtubeId: 'TAfyvzxKvvM' },
  { key: 'duck-director', title: '오리 감독의 첫 촬영', src: '/videos/corp/youtube-duck-director.mp4', format: 'short', youtubeId: 'VD-Ni15G__M' },
  { key: 'simplypig-intro', title: '그뚠이와 서류 폭주', src: '/videos/corp/youtube-simplypig-intro.mp4', format: 'short', youtubeId: 'FvlQRmQnUzA' },
  { key: 'five-second-shift', title: '그뚠이의 5초 출근', src: '/videos/corp/youtube-five-second-shift.mp4', format: 'short', youtubeId: 'MlyT4eQkjxI' },
  { key: 'geuttuni-day', title: '그뚠이의 하루', src: '/videos/corp/geuttuni-day.mp4', format: 'video', youtubeId: 'FclONYqQw3s' },
  { key: 'erp-orders', title: '그뚠웹 - 송장이 왜 날아와', src: '/videos/corp/erp-orders.mp4', format: 'video', youtubeId: '4VjvCZi9F2o' },
  { key: 'erp-inventory', title: '그뚠앱 - 제 소매는 재고가 아닙니다', src: '/videos/corp/erp-inventory.mp4', format: 'video', youtubeId: 'TGDJ_XXeJBI' },
  { key: 'erp-settlement', title: 'ERP 정산 - 4500원 차액의 범인', src: '/videos/corp/erp-settlement.mp4', format: 'video', youtubeId: 'Zv-RxwfJK9k' },
  { key: 'web-desk', title: '그뚠 웹 - 책상 앞 승인', src: '/videos/corp/web-desk.mp4', format: 'video', youtubeId: 'D9xf5pMm5OI' },
  { key: 'web-phone', title: '그뚠 앱 - 지하철 승인', src: '/videos/corp/web-phone.mp4', format: 'video', youtubeId: 'rDWrKCcr5Es' },
  { key: 'web-world', title: '그뚠 웹 - 세계로 가는 승인', src: '/videos/corp/web-world.mp4', format: 'video', youtubeId: null },
  { key: 'reseller-chair', title: '그뚠이 리뷰 - 원목 의자', src: '/videos/corp/reseller-chair-motion.mp4', format: 'video', youtubeId: null },
  { key: 'reseller-shirt', title: '그뚠이 리뷰 - 버튼 셔츠', src: '/videos/corp/reseller-shirt-motion.mp4', format: 'video', youtubeId: null },
  { key: 'reseller-television', title: '그뚠이 리뷰 - TV', src: '/videos/corp/reseller-television-motion.mp4', format: 'video', youtubeId: null },
  { key: 'reseller-vacuum', title: '그뚠이 리뷰 - 로봇청소기', src: '/videos/corp/reseller-vacuum-motion.mp4', format: 'video', youtubeId: null },
  { key: 'product-story-vertical', title: 'PROPIG 제품 스토리 세로', src: '/videos/corp/product-story-tiktok.mp4', format: 'short', youtubeId: null },
  { key: 'product-story-landscape', title: 'PROPIG 제품 스토리 가로', src: '/videos/corp/product-story-youtube.mp4', format: 'video', youtubeId: null },
  { key: 'brand-cyeng', title: '청연ENG 브랜드 영상', src: '/videos/corp/brands/cyeng.mp4', format: 'video', youtubeId: null },
  { key: 'brand-geuttun-story', title: '그뚠스토리 브랜드 영상', src: '/videos/corp/brands/geuttun-story.mp4', format: 'video', youtubeId: null },
  { key: 'brand-geuttun', title: '그뚠앱 브랜드 영상', src: '/videos/corp/brands/geuttun.mp4', format: 'video', youtubeId: null },
  { key: 'brand-jeonguk', title: '전국시스템 브랜드 영상', src: '/videos/corp/brands/jeonguk.mp4', format: 'video', youtubeId: null },
] as const satisfies readonly ProjectYouTubeVideo[];

export type ProjectYouTubeVideoKey = (typeof PROJECT_YOUTUBE_VIDEOS)[number]['key'];

export function findProjectYouTubeVideo(key: ProjectYouTubeVideoKey): ProjectYouTubeVideo {
  return PROJECT_YOUTUBE_VIDEOS.find(video => video.key === key) as ProjectYouTubeVideo;
}

export function youTubeWatchUrl(video: ProjectYouTubeVideo) {
  if (!video.youtubeId) return null;
  return video.format === 'short' ? `https://youtube.com/shorts/${video.youtubeId}` : `https://youtu.be/${video.youtubeId}`;
}
