import { ledgers } from './partnershipLedgerData';

export type PartnershipStoryId = 'business' | 'advertising' | 'investment' | 'sponsorship';
interface PartnershipStoryFrame {
  reaction: string;
  caption: string;
  alt: string;
}

export interface PartnershipStoryChapter {
  id: PartnershipStoryId;
  number: string;
  label: string;
  accent: string;
  image: string;
  frames: readonly [PartnershipStoryFrame, PartnershipStoryFrame, PartnershipStoryFrame, PartnershipStoryFrame];
  punchline: string;
}

export const PARTNERSHIP_STORY: readonly PartnershipStoryChapter[] = [
  {
    id: 'business',
    number: '01',
    label: '사업',
    accent: '#5eead4',
    image: 'business',
    frames: [
      { reaction: '밤샘 페인트칠! 꿈의 가게!', caption: '준비', alt: '밤새 사다리 위에서 땀 흘리며 가게 벽을 칠하는 그뚠이' },
      { reaction: '그뚠상회, 오늘 오픈!', caption: '개업', alt: '그뚠상회 개업식에서 리본을 자르며 신난 그뚠이' },
      { reaction: '어서 오세요~ 고양이님…?', caption: '영업', alt: '텅 빈 가게 앞에서 전단지를 들고 호객하지만 고양이만 지나가는 모습' },
      { reaction: '망하면… 어쩔 수 없죠.', caption: '폐업', alt: '셔터가 내려간 가게 앞에서 임대문의를 곁눈질하며 라면을 먹는 그뚠이' },
    ],
    punchline: '사업은 하다 망하면, 어쩔 수 없고.',
  },
  {
    id: 'advertising',
    number: '02',
    label: '광고',
    accent: '#ffcf5a',
    image: 'ad',
    frames: [
      { reaction: '아이디어 1,000개 나왔다!', caption: '기획', alt: '밤새 화이트보드에 광고 아이디어를 빼곡히 적는 그뚠이' },
      { reaction: '이 얼굴이면 대박이지!', caption: '촬영', alt: '조명 아래 진지한 포즈로 확성기를 든 광고 모델 그뚠이' },
      { reaction: '전단 받아 가세요~!', caption: '홍보', alt: '비 오는 거리에서 아무도 받지 않는 전단지를 나눠주다 바람에 날리는 모습' },
      { reaction: '효과 없어도… 어쩔 수 없죠.', caption: '결과', alt: '성과 0인 노트북과 귀뚜라미 앞에서 어깨를 으쓱하는 그뚠이' },
    ],
    punchline: '광고는 효과가 없어도, 어쩔 수 없고.',
  },
  {
    id: 'investment',
    number: '03',
    label: '투자',
    accent: '#7dd3fc',
    image: 'invest',
    frames: [
      { reaction: '엑셀 100장 완성!', caption: '계획서', alt: '밤새 노트북으로 사업계획서와 차트를 만드는 그뚠이와 쌓인 음료 캔' },
      { reaction: '10배 갑니다!', caption: '피칭', alt: '단추가 터질 듯한 정장 차림으로 투자자와 악수하며 돈주머니를 받는 그뚠이' },
      { reaction: '장비부터 플렉스!', caption: '집행', alt: '투자금으로 들인 게이밍 의자와 서버 장비 앞에서 신나게 일하지만 돈이 줄어드는 모습' },
      { reaction: '수익은… 없을 수도 있어요.', caption: '정산', alt: '빈 돼지저금통에서 날아오른 나방을 바라보는 그뚠이' },
    ],
    punchline: '투자는 했다가 수익이 없을 수도 있고.',
  },
  {
    id: 'sponsorship',
    number: '04',
    label: '후원',
    accent: '#fb8da1',
    image: 'sponsor',
    frames: [
      { reaction: '후원… 부탁드립니다 ㅠㅠ', caption: '호소', alt: '작은 방에서 라이브 방송 카메라를 향해 두 손 모아 후원을 호소하는 그뚠이' },
      { reaction: '감사합니다… ㅠㅠ', caption: '도착', alt: '후원 봉투를 두 손으로 받고 울컥한 그뚠이' },
      { reaction: '식비가… 90%?!', caption: '계산', alt: '편의점에서 계산기를 두드리며 식비를 계산하는 그뚠이와 넘치는 장바구니' },
      { reaction: '그냥… 다 썼습니다.', caption: '완판', alt: '계산대에서 긴 영수증을 우승 깃발처럼 든 그뚠이' },
    ],
    punchline: '후원은 정말 감사하게, 정말 잘 쓰고 있습니다…',
  },
];

export const sponsorshipSpending = [
  { label: '식대', color: '#ffcf5a', note: '한 해의 식사와 야식', items: [
    ['식권 60장', 480000], ['국밥 특 20회', 220000], ['편의점 야식', 120000], ['치킨 4회', 80000],
  ] },
  { label: '담배값', color: '#fb8da1', note: '담배 10갑', items: [['담배 10갑', 45000]] },
  { label: '구독료', color: '#7dd3fc', note: 'AI 도구·OTT·클라우드', items: [
    ['AI 도구 구독', 29000], ['OTT 구독', 13500], ['클라우드 저장공간', 2900],
  ] },
  { label: '기타', color: '#b9a4ff', note: '영수증 보관함', items: [['영수증 보관함', 9600]] },
] satisfies { label: string; color: string; note: string; items: [string, number][] }[];

export const sponsorshipReceipt = sponsorshipSpending.flatMap(item => item.items);
export const sponsorshipTotal = sponsorshipReceipt.reduce((sum, [, price]) => sum + price, 0);
export const spendingShares = sponsorshipSpending.map(item => ({
  ...item,
  share: item.items.reduce((sum, [, price]) => sum + price, 0) * 100 / sponsorshipTotal,
}));

function storyFramePath(chapter: PartnershipStoryChapter, index: number) {
  return `/images/corp/partnership/story/${chapter.image}-${index + 1}.webp`;
}

export const money = (value: number) => value !== 0 && value % 10000 === 0
  ? `${(value / 10000).toLocaleString('ko-KR')}만 원`
  : `${value.toLocaleString('ko-KR')}원`;

export interface FilmShot {
  kind: 'open' | 'hope' | 'real' | 'sum' | 'end' | 'receipt';
  src: string;
  alt: string;
  duration: number;
  title: string;
  line: string;
  attempt?: number;
  from: number;
  to: number;
  expected: number;
  actual: number;
}

// Each frame owns a snapshot of the totals. Jumping backward never counts a sale twice.
export function buildFilm(chapter: PartnershipStoryChapter): FilmShot[] {
  const { entries, closing } = ledgers[chapter.id];
  const shots: FilmShot[] = [];
  const sponsor = chapter.id === 'sponsorship';
  let expected = 0;
  let actual = 0;
  const cut = (i: 0 | 1 | 2 | 3, kind: FilmShot['kind'], duration: number, line = chapter.frames[i].reaction) => {
    shots.push({
      kind, duration, src: storyFramePath(chapter, i), alt: chapter.frames[i].alt,
      title: kind === 'sum' ? `${chapter.label} 결산` : chapter.frames[i].caption,
      line, expected, actual,
      from: kind === 'sum' ? expected : 0,
      to: kind === 'open' ? (i + 1) * 50 : actual,
    });
  };
  cut(0, 'open', 2000);
  cut(1, 'open', 2000);
  entries.forEach((entry, i) => {
    const path = `/images/corp/partnership/story/${chapter.image}-${entry.id}`;
    const common = { title: entry.name, attempt: i + 1 };
    expected += entry.expected;
    shots.push({
      ...common, kind: 'hope', duration: 2200, src: path + '-hope.webp', alt: entry.hopeAlt,
      line: entry.pitch, expected, actual, from: 0, to: entry.expected,
    });
    actual += entry.actual;
    shots.push({
      ...common, kind: 'real', duration: 2600, src: path + '-real.webp', alt: entry.alt,
      line: entry.excuse, expected, actual, from: entry.expected, to: entry.actual,
    });
  });
  cut(2, 'sum', 3500, closing);
  cut(3, 'end', sponsor ? 2100 : 4500);
  if (sponsor) shots.push({
    kind: 'receipt', duration: 4800, src: '/images/corp/partnership/sponsor-ending.webp',
    alt: '밤늦게 영수증 더미 앞에서 담배를 피우며 한숨을 푹 쉬는 그뚠이',
    title: '그날 밤', line: '후우… 식대가 90%네요. 남은 돈은 0원.', expected, actual,
    from: sponsorshipTotal, to: 0,
  });
  return shots;
}
