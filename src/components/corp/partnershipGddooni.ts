import { CORP_CONTACT_EMAIL } from '@/constants/corpContact';
import { SITE_MODE_NAMES } from '@/constants/siteHome';
import type { PartnershipChapterId } from './PartnershipHubExperience';

const img = (name: string) => `/images/corp/partnership/gddooni/${name}.webp`;

export const PARTNER_IMAGES = {
  meeting: img('partner-meeting'),
  deal: img('partner-deal'),
  fail: img('partner-fail'),
} as const;

export interface PartnerWanted {
  id: PartnershipChapterId;
  label: string;
  wanted: string;
  brief: string;
  tag: string;
  color: string;
  ink: string;
  image: string;
  caption: string;
  tabLabel: string;
  specs: { label: string; value: string }[];
  gives: string[];
  wants: string[];
  prefers: string[];
  translations: { ad: string; real: string }[];
  closing: string;
  cta: string;
}

export type InquiryProduct = { id: string; name: string };
export const PARTNER_EMAIL = CORP_CONTACT_EMAIL;

export const PARTNER_SUBJECTS = {
  business: '[제휴-사업]',
  advertising: '[제휴-광고]',
  investment: '[제휴-투자]',
  sponsorship: '[제휴-후원]',
} satisfies Record<PartnershipChapterId, string>;

export type PartnerTopic = PartnershipChapterId | 'unsure';
export type Proposal = { line: string; budget: string; schedule: string };

/** 게시판의 기존 다섯 줄 양식과 한 줄 티켓이 같은 수신처·제품 문맥을 공유한다. */
export function getPartnerInquiry(partner: PartnerWanted | undefined, product?: InquiryProduct, extra?: string | Proposal) {
  const ticket = typeof extra === 'object' ? extra : undefined;
  const prefix = partner ? PARTNER_SUBJECTS[partner.id] : '[제휴-기타]';
  const title = product ? `${product.name} 문의`
    : ticket ? (partner ? `${SITE_MODE_NAMES.corp} ${partner.label} 문의` : '협업 방법을 상의하고 싶어요')
      : partner ? `${partner.wanted} 보고 연락드립니다` : '유형은 몰라도 같이 해보고 싶어요';
  const subject = `${prefix} ${title}`;
  const body = [
    partner ? `안녕하세요. ${SITE_MODE_NAMES.corp} 제휴 게시판을 보고 연락드립니다.`
      : '안녕하세요. 아직 제휴의 이름은 못 정했지만 함께 풀고 싶은 문제가 있어 연락드립니다.',
    '',
    `관심 있는 제휴: ${partner?.label ?? '아직 못 정함'}`,
    ...(product ? [`관심 제품·서비스: ${product.name}`, `제품 ID: ${product.id}`] : []),
    ...(ticket ? [
      '',
      `한 줄 제안: ${ticket.line.trim().replace(/\s+/g, ' ') || '(함께하고 싶은 일을 적어 주세요)'}`,
      ...(ticket.budget.trim() ? [`예산: ${ticket.budget.trim()}`] : []),
      ...(ticket.schedule.trim() ? [`일정: ${ticket.schedule.trim()}`] : []),
    ] : [
      ...(typeof extra === 'string' && extra ? [extra] : []),
      '',
      '1. 저희는 누구인가요?',
      '2. 함께 해결하고 싶은 문제는 무엇인가요?',
      '3. 기대하는 결과는 무엇인가요?',
      '4. 희망 기간과 예산 범위는 어떻게 되나요?',
      '5. 저희가 제공할 수 있는 자원은 무엇인가요?',
      '',
      '담당자 이름 / 연락처:',
    ]),
  ].join('\n');
  return {
    subject,
    body,
    href: `mailto:${PARTNER_EMAIL}?subject=${encodeURIComponent(subject)}&body=${encodeURIComponent(body)}`,
    text: `${subject}\n\n${body}`,
  };
}

/** 제휴 구함 게시판 — 사업·광고·투자·후원 */
export const PARTNER_WANTED: PartnerWanted[] = [
  {
    id: 'business',
    label: '사업 제휴',
    wanted: '동업자 구함',
    brief: '함께 사업을 시험해 볼 팀이라면 고객이 겪는 문제와 서로 맡을 역할을 알려 주세요.',
    tag: '동업자 급구',
    color: '#2bb673',
    ink: '#15803d',
    image: img('partner-business'),
    caption: '악수 준비 완료 (손에 땀 주의)',
    tabLabel: '☎ 동업-0101',
    specs: [
      { label: '조건', value: '같이 벌고, 망하면 같이 웃기' },
      { label: '기간', value: '4–8주 파일럿부터' },
      { label: '예산', value: '작아도 OK (0원은 곤란)' },
    ],
    gives: ['그뚠이 개발력 (밤샘 옵션 포함)', '작게 시작하는 파일럿 설계', '실패해도 웃는 멘탈'],
    wants: ['고객 문제를 솔직히 말하는 팀', '역할과 멈출 기준을 같이 정할 팀', '“시너지”를 3번 이하로 말하는 분'],
    prefers: ['같이 라면 먹을 수 있는 분', '실패 회의도 웃으며 하는 분'],
    translations: [
      { ad: '함께 성장할 파트너를 찾습니다', real: '혼자 하다 지쳤습니다' },
      { ad: '시너지를 극대화하겠습니다', real: '일단 만나서 밥부터 먹죠' },
      { ad: '유연한 협업 구조', real: '계약서는 같이 쓰면서 배웁니다' },
    ],
    closing: '좋은 사람 나타날 때까지 (상시)',
    cta: '동업 제안 보내기',
  },
  {
    id: 'advertising',
    label: '광고 제휴',
    wanted: '광고주 구함',
    brief: '그뚠이와 웹툰·쇼츠를 만들 브랜드를 찾습니다. 소개할 상품과 원하는 채널을 알려 주세요.',
    tag: '광고주 대환영',
    color: '#ff7a45',
    ink: '#c2410c',
    image: img('partner-ad'),
    caption: '그뚠이 몸통 광고판 임대 중',
    tabLabel: '☎ 광고-0202',
    specs: [
      { label: '매체', value: '그뚠이 몸통 (앞뒤 양면)' },
      { label: '노출', value: '그뚠이가 갈 수 있는 모든 곳' },
      { label: '단가', value: '광고비보다 진심 우선' },
    ],
    gives: ['그뚠이 캐릭터 협업 콘텐츠', '웹툰·쇼츠 기획과 제작', '웃다가 기억나는 장면'],
    wants: ['자랑보다 이야기가 있는 브랜드', '그뚠이가 망가져도 괜찮은 분', '숫자와 웃음을 둘 다 보는 담당자'],
    prefers: ['B급 감성에 관대한 분', '“이거 우리 얘기 같은데?” 하는 분'],
    translations: [
      { ad: '바이럴 보장', real: '그뚠이 엄마는 무조건 공유합니다' },
      { ad: '타깃 정밀 도달', real: '동네 단골 세 분은 확실히 봅니다' },
      { ad: '고퀄리티 크리에이티브', real: '그뚠이가 직접 몸으로 뜁니다' },
    ],
    closing: '광고판이 배에 걸려 있는 동안',
    cta: '광고 협업 제안 보내기',
  },
  {
    id: 'investment',
    label: '투자 제휴',
    wanted: '투자자 구함',
    brief: '긴 호흡으로 함께할 투자자라면 관심 분야와 사업에서 먼저 확인하고 싶은 내용을 알려 주세요.',
    tag: '투자자 모심',
    color: '#6d7cff',
    ink: '#3f48cc',
    image: img('partner-invest'),
    caption: '그래프는 하늘로, 무릎은 바닥으로',
    tabLabel: '☎ 투자-0303',
    specs: [
      { label: '보는 것', value: '좋은 날 그래프보다 어려운 날 태도' },
      { label: '보고', value: '매달 숫자 그대로 (망하면 더 빨리)' },
      { label: '회수', value: '언젠가 (진심입니다)' },
    ],
    gives: ['매달 숫자 그대로 보고', '나쁜 소식 먼저 말하기', '그뚠이 피땀 (측정 가능)'],
    wants: ['길게 보는 분', '숫자 뒤의 사람도 보는 분', '조언과 간섭의 차이를 아는 분'],
    prefers: ['IR 자료보다 국밥을 좋아하는 분', '“왜?”를 다섯 번 물어 주는 분'],
    translations: [
      { ad: 'J커브 성장 예정', real: '지금은 J의 아래쪽 꼬리입니다' },
      { ad: '검증된 비즈니스 모델', real: '그뚠이가 몸으로 검증 중입니다' },
      { ad: '높은 수익률 기대', real: '기대는 자유, 보고는 정직' },
    ],
    closing: '저금통이 찰 때까지',
    cta: '투자 이야기 나누기',
  },
  {
    id: 'sponsorship',
    label: '후원',
    wanted: '후원자 구함',
    brief: '그뚠이를 응원하고 싶다면 어떤 방식으로 함께하고 싶은지 알려 주세요. 여기서는 문의만 받습니다.',
    tag: '후원자 상시',
    color: '#ff6f9f',
    ink: '#db2777',
    image: img('partner-sponsor'),
    caption: '컵라면 식기 전에 와 주세요',
    tabLabel: '☎ 후원-0404',
    specs: [
      { label: '쓰임', value: '식대 90% (투명 공개)' },
      { label: '금액', value: '컵라면 한 개부터' },
      { label: '보답', value: '감사 인사 + 그뚠이 근황' },
    ],
    gives: ['쓴 곳 투명 공개', '원하면 후원자 이름 크레딧', '그뚠이 근황 편지'],
    wants: ['그뚠이가 계속하길 바라는 분', '큰돈보다 꾸준한 응원', '가끔 “힘내” 한마디'],
    prefers: ['라면 취향 공유해 주는 분', '근황에 답장해 주는 분'],
    translations: [
      { ad: '의미 있는 사회 공헌', real: '그뚠이 오늘 저녁이 해결됩니다' },
      { ad: '후원금은 투명하게', real: '90%는 밥입니다, 진짜로' },
      { ad: '함께 만드는 변화', real: '적어도 그뚠이 체중은 변합니다' },
    ],
    closing: '그뚠이가 버티는 동안 (상시)',
    cta: '후원 문의하기',
  },
];

export const CHEMISTRY_QUIZ: { q: string; good: boolean }[] = [
  { q: '첫 미팅에서 “시너지”라는 단어를 세 번 이상 쓸 예정이다', good: false },
  { q: '실패해도 같이 웃으며 회의할 수 있다', good: true },
  { q: '계약서는 끝까지 읽는 편이다', good: true },
  { q: '나쁜 소식은 빨리 듣는 게 낫다', good: true },
  { q: '라면은 국물까지 마신다', good: true },
];

export const MOU_CLAUSES = [
  ['갑과 을', `갑(${SITE_MODE_NAMES.corp})과 을(당신)은 서로에게 거짓말하지 않는다`],
  ['나쁜 소식', '나쁜 소식은 24시간 안에, 좋은 소식은 바로 공유한다'],
  ['망했을 때', '망하면 같이 라면을 먹고, 다음 판을 같이 고민한다'],
  ['잘됐을 때', '잘되면 그뚠이가 국밥을 산다 (특 사이즈)'],
  ['진짜 계약', '진짜 계약은 변호사가 읽고, 조건은 문서로 먼저 맞춘다 (이건 진짜)'],
] as const;
