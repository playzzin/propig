export type PartnershipStoryId = 'business' | 'advertising' | 'investment' | 'sponsorship';
export type PartnershipStoryPhase = 'start' | 'end';
export type StoryFrameAction = 'zoomIn' | 'bounce' | 'panLeft' | 'panRight' | 'crash';
export type StoryFrameEffect =
  | 'sweat' | 'confetti' | 'flyers' | 'leaves'
  | 'ideas' | 'flash' | 'rain' | 'tumbleweed'
  | 'zzz' | 'coins' | 'cashOut' | 'ticker'
  | 'live' | 'hearts' | 'calc' | 'receipt';

export interface PartnershipStoryFrame {
  reaction: string;
  caption: string;
  alt: string;
  action: StoryFrameAction;
  effect: StoryFrameEffect;
}

export interface PartnershipStoryChapter {
  id: PartnershipStoryId;
  number: string;
  label: string;
  accent: string;
  ink: string;
  image: string;
  boardTitle: string;
  frames: readonly [PartnershipStoryFrame, PartnershipStoryFrame, PartnershipStoryFrame, PartnershipStoryFrame];
  punchline: string;
  aside: string;
}

export const PARTNERSHIP_STORY: readonly PartnershipStoryChapter[] = [
  {
    id: 'business',
    number: '01',
    label: '사업',
    accent: '#5eead4',
    ink: '#0d8f7d',
    image: 'business',
    boardTitle: '그뚠상회 사업 계획서',
    frames: [
      { reaction: '밤샘 페인트칠! 꿈의 가게!', caption: '준비', alt: '밤새 사다리 위에서 땀 흘리며 가게 벽을 칠하는 그뚠이', action: 'zoomIn', effect: 'sweat' },
      { reaction: '그뚠상회, 오늘 오픈!', caption: '개업', alt: '그뚠상회 개업식에서 리본을 자르며 신난 그뚠이', action: 'bounce', effect: 'confetti' },
      { reaction: '어서 오세요~ 고양이님…?', caption: '영업', alt: '텅 빈 가게 앞에서 전단지를 들고 호객하지만 고양이만 지나가는 모습', action: 'panRight', effect: 'flyers' },
      { reaction: '망하면… 어쩔 수 없죠.', caption: '폐업', alt: '셔터가 내려간 가게 앞에서 임대문의를 곁눈질하며 라면을 먹는 그뚠이', action: 'crash', effect: 'leaves' },
    ],
    punchline: '사업은 하다 망하면, 어쩔 수 없고.',
    aside: '그래도 같이 시작하면 망해도 둘이 웃을 수 있어요.',
  },
  {
    id: 'advertising',
    number: '02',
    label: '광고',
    accent: '#ffcf5a',
    ink: '#b7790a',
    image: 'ad',
    boardTitle: '광고 집행 결과 보고서',
    frames: [
      { reaction: '아이디어 1,000개 나왔다!', caption: '기획', alt: '밤새 화이트보드에 광고 아이디어를 빼곡히 적는 그뚠이', action: 'zoomIn', effect: 'ideas' },
      { reaction: '이 얼굴이면 대박이지!', caption: '촬영', alt: '조명 아래 진지한 포즈로 확성기를 든 광고 모델 그뚠이', action: 'bounce', effect: 'flash' },
      { reaction: '전단 받아 가세요~!', caption: '홍보', alt: '비 오는 거리에서 아무도 받지 않는 전단지를 나눠주다 바람에 날리는 모습', action: 'panLeft', effect: 'rain' },
      { reaction: '효과 없어도… 어쩔 수 없죠.', caption: '결과', alt: '성과 0인 노트북과 귀뚜라미 앞에서 어깨를 으쓱하는 그뚠이', action: 'crash', effect: 'tumbleweed' },
    ],
    punchline: '광고는 효과가 없어도, 어쩔 수 없고.',
    aside: '노출 숫자 대신 기억에 남는 장면 하나는 꼭 만들게요.',
  },
  {
    id: 'investment',
    number: '03',
    label: '투자',
    accent: '#7dd3fc',
    ink: '#1a76ad',
    image: 'invest',
    boardTitle: '투자 수익 리포트',
    frames: [
      { reaction: '엑셀 100장 완성!', caption: '계획서', alt: '밤새 노트북으로 사업계획서와 차트를 만드는 그뚠이와 쌓인 음료 캔', action: 'zoomIn', effect: 'zzz' },
      { reaction: '10배 갑니다!', caption: '피칭', alt: '단추가 터질 듯한 정장 차림으로 투자자와 악수하며 돈주머니를 받는 그뚠이', action: 'bounce', effect: 'coins' },
      { reaction: '장비부터 플렉스!', caption: '집행', alt: '투자금으로 들인 게이밍 의자와 서버 장비 앞에서 신나게 일하지만 돈이 줄어드는 모습', action: 'panRight', effect: 'cashOut' },
      { reaction: '수익은… 없을 수도 있어요.', caption: '정산', alt: '빈 돼지저금통에서 날아오른 나방을 바라보는 그뚠이', action: 'crash', effect: 'ticker' },
    ],
    punchline: '투자는 했다가 수익이 없을 수도 있고.',
    aside: '좋은 날 그래프보다, 어려운 날 숨기지 않는 태도를 약속해요.',
  },
  {
    id: 'sponsorship',
    number: '04',
    label: '후원',
    accent: '#fb8da1',
    ink: '#d9466b',
    image: 'sponsor',
    boardTitle: '후원금 사용 내역 · 투명 공개',
    frames: [
      { reaction: '후원… 부탁드립니다 ㅠㅠ', caption: '호소', alt: '작은 방에서 라이브 방송 카메라를 향해 두 손 모아 후원을 호소하는 그뚠이', action: 'zoomIn', effect: 'live' },
      { reaction: '감사합니다… ㅠㅠ', caption: '도착', alt: '후원 봉투를 두 손으로 받고 울컥한 그뚠이', action: 'bounce', effect: 'hearts' },
      { reaction: '식비가… 제일 많이 드네?', caption: '계산', alt: '편의점에서 계산기를 두드리며 식비를 계산하는 그뚠이와 넘치는 장바구니', action: 'panLeft', effect: 'calc' },
      { reaction: '그냥… 다 썼습니다.', caption: '완판', alt: '계산대에서 긴 영수증을 우승 깃발처럼 든 그뚠이', action: 'crash', effect: 'receipt' },
    ],
    punchline: '후원은… 그냥 다 씁니다.',
    aside: '어디에 썼는지는 숨기지 않아요. 영수증까지 전부 공개.',
  },
];

export const PARTNERSHIP_FRAME_TIMING = [2100, 2100, 2300, 4200] as const;

export const sponsorshipSpending = [
  { label: '식대', share: 40, color: '#ffcf5a', note: '삼각김밥·제육·치킨' },
  { label: '담배값', share: 26, color: '#fb8da1', note: '하루 한 갑의 위로' },
  { label: '생활비', share: 22, color: '#7dd3fc', note: '월세·전기·통신' },
  { label: '기타', share: 12, color: '#b9a4ff', note: '커피·PC방' },
] as const;

export const sponsorshipReceipt = [
  ['삼각김밥·컵라면', 4000],
  ['담배 1갑', 4500],
  ['제육볶음 정식', 9000],
  ['김밥·떡볶이', 12300],
  ['전기·통신비', 14000],
  ['담배 2갑', 9000],
  ['치킨 반 마리', 9500],
  ['아이스 아메리카노', 4500],
  ['에너지 음료', 2200],
  ['월세 보탬', 8000],
  ['담배 2갑 (또)', 9000],
  ['바나나우유·빵', 3000],
  ['라이터', 3500],
  ['PC방·야식', 7500],
] as const;

export const sponsorshipTotal = 100000;

export function storyFramePath(chapter: PartnershipStoryChapter, index: number) {
  return `/images/corp/partnership/story/${chapter.image}-${index + 1}.webp`;
}
