// 대표인사말 "원맨쇼": 만능 엔터테이너인 척하는 그뚠이 대표의 풍자극 대본.
const SHOW = '/images/corp/ceo-show';

export const CEO_SHOW_MEDIA = {
  star: `${SHOW}/ceo-star.webp`,
  juggle: `${SHOW}/ceo-juggle.webp`,
  broke: `${SHOW}/ceo-broke.webp`,
  sigh: `${SHOW}/ceo-sigh.webp`,
  rooftop: `${SHOW}/ceo-rooftop.webp`,
  office: `${SHOW}/ceo-office.webp`,
  sales: `${SHOW}/ceo-sales.webp`,
  dev: `${SHOW}/ceo-dev.webp`,
  site: `${SHOW}/side-site.webp`,
  car: `${SHOW}/side-car.webp`,
  spill: `${SHOW}/side-spill.webp`,
  warehouse: `${SHOW}/side-warehouse.webp`,
  rider: `${SHOW}/side-rider.webp`,
  payslip: `${SHOW}/side-payslip.webp`,
} as const;

export type CeoActId = 'opening' | 'roles' | 'org' | 'day' | 'reality' | 'partner' | 'gig' | 'tutor' | 'payslip' | 'ending';

export const CEO_ACTS: readonly { id: CeoActId; label: string; ms: number }[] = [
  { id: 'opening', label: '오프닝', ms: 6500 },
  { id: 'roles', label: '만능 엔터테이너', ms: 9800 },
  { id: 'org', label: '1인 조직도', ms: 7500 },
  { id: 'day', label: '하루 일과', ms: 8000 },
  { id: 'reality', label: '현실', ms: 8000 },
  { id: 'partner', label: '부업: 협력사?', ms: 11500 },
  { id: 'gig', label: '부업: 배달·물류', ms: 12500 },
  { id: 'tutor', label: '부업: 동네 과외', ms: 11500 },
  { id: 'payslip', label: '급여 명세서', ms: 9500 },
  { id: 'ending', label: '엔딩', ms: 10000 },
];

/** 2막: 의상이 바뀔 때마다 직업과 사업이 하나씩 늘어난다 */
export const CEO_ROLES = [
  { image: `${SHOW}/ceo-dev.webp`, title: '개발자', business: '웹·앱 개발', tone: '#2563eb' },
  { image: `${SHOW}/ceo-designer.webp`, title: '디자이너', business: '브랜드 디자인', tone: '#db2777' },
  { image: `${SHOW}/ceo-director.webp`, title: '영상 감독', business: '생성형 콘텐츠', tone: '#f59e0b' },
  { image: `${SHOW}/ceo-youtuber.webp`, title: '유튜버', business: '그뚠TV', tone: '#ef4444' },
  { image: `${SHOW}/ceo-sales.webp`, title: '영업왕', business: '크리에디터', tone: '#0ea5e9' },
  { image: `${SHOW}/ceo-installer.webp`, title: 'IoT 설치기사', business: '데스크테리어 IoT', tone: '#16a34a' },
  { image: `${SHOW}/ceo-cs.webp`, title: '고객센터 상담원', business: '업무자동화·ERP', tone: '#8b5cf6' },
] as const;
export const CEO_ROLE_MS = 1300;

/** 3막: 조직도의 모든 칸이 그뚠이 */
export const CEO_ORG = {
  top: '대표이사',
  chiefs: ['CTO', 'CFO', 'CDO', 'CMO'],
  teams: ['개발팀', '디자인팀', '영상팀', '영업팀', '설치팀', '고객센터', '총무·청소'],
} as const;

/** 4막: 하루 일과 알림 */
export const CEO_DAY = [
  { time: '06:00', text: '현장 IoT 설치 출발', tone: '#16a34a' },
  { time: '09:30', text: '고객사: “버튼 색 조금만 바꿔주세요”', tone: '#2563eb' },
  { time: '11:00', text: '세금계산서 발행 마감 D-0', tone: '#ef4444' },
  { time: '14:00', text: '유튜브 썸네일 아직 안 만듦', tone: '#f59e0b' },
  { time: '17:30', text: 'ERP 오류 문의 3건 (급함)', tone: '#8b5cf6' },
  { time: '21:00', text: '크리에디터 정산 문의', tone: '#0ea5e9' },
  { time: '01:00', text: '영상 렌더링 남은 시간 4시간', tone: '#db2777' },
  { time: '03:00', text: '내일 회의 자료… 내일의 내가 하겠지', tone: '#64748b' },
] as const;

/** 5막: 사업별 이번 달 매출 (풍자) */
export const CEO_REVENUE = [
  { name: '웹·앱 개발', value: '₩120,000', ratio: 9 },
  { name: '업무자동화', value: '₩0', ratio: 0 },
  { name: 'IoT', value: '₩0', ratio: 0 },
  { name: '생성형 콘텐츠', value: '₩3,300', ratio: 2 },
  { name: '그뚠TV', value: '₩870', ratio: 1 },
  { name: '크리에디터', value: '₩0', ratio: 0 },
] as const;

/** 6막: 대기업 협력사인 척 (실제 회사 이름·로고는 쓰지 않는다) */
export const CEO_PARTNERS = ['반도체 대기업', '에너지 대기업', '전자 대기업', '디스플레이 대기업'] as const;

/** 7막: 배달 알림 */
export const CEO_GIG_TOASTS = [
  { at: .6, text: '배달 완료 +₩3,500' },
  { at: 1.6, text: '배달 완료 +₩3,200' },
  { at: 2.6, text: '피크 할증 +₩1,000' },
] as const;

/** 8막: 부업 급여 명세서 (풍자) */
export const CEO_PAY_GROSS = 2_194_000;
export const CEO_PAY_DEDUCTIONS: readonly (readonly [string, number])[] = [
  ['기름값 (현장 왕복)', 186_000],
  ['고속도로 통행료', 42_600],
  ['배달 오토바이 리스', 198_000],
  ['엎은 치킨 변상', 23_000],
  ['과외 카페 음료 (학생 것까지)', 13_000],
  ['안전화 · 목장갑', 54_000],
  ['소득세 3.3%', 72_072],
  ['식대 (편의점)', 211_000],
  ['커피 (카페인 수혈)', 96_400],
  ['본업 회사 서버비', 179_000],
  ['지난달 카드값', 812_000],
];
export const CEO_PAY_STEP_MS = 480;

/** 9막: 동네 앱으로 구한 개발 과외 (실제 앱 이름·로고는 쓰지 않는다) */
export const CEO_TUTOR_CHAT = [
  { at: .8, me: false, text: '코딩 과외 하시죠? 시급 1만 원 가능할까요?' },
  { at: 1.9, me: true, text: '네… 네! 가능합니다!' },
  { at: 3, me: false, text: '혹시 과제도 대신 해주시나요…?' },
  { at: 3.9, me: true, text: '그건… 좀…' },
] as const;

export const CEO_SHOW_PRELOAD: readonly string[] = [...new Set<string>([...Object.values(CEO_SHOW_MEDIA), ...CEO_ROLES.map(role => role.image)])];
