// 웹·앱 개발 마지막 장면: 그뚠이가 직접 모델·마스코트로 나오는 웹·앱 포트폴리오.
// 화면은 코드로 그리고, 사진 자리는 프로젝트에 이미 있는 이미지를 쓴다.
import {
  Activity, AlarmClock, Baby, Bike, BookOpen, Bus, CalendarCheck, Car, Coffee, CookingPot, CreditCard, Cross, CupSoda,
  Dumbbell, GraduationCap, HeartPulse, Home, Landmark, Lightbulb, Lock, Music, PiggyBank, Pizza, Plane, Shirt, ShoppingBag,
  Smartphone, Snowflake, Stethoscope, Thermometer, Tv, Utensils, Wallet, Zap, type LucideIcon,
} from 'lucide-react';

const PRODUCTS = '/images/corp/products';
const IOT = `${PRODUCTS}/iot`;
const TOON = `${PRODUCTS}/dev-toon`;

/** 장면·제품 사진 */
export const PORTFOLIO_IMAGES = {
  vacuum: `${IOT}/robot-vacuum.webp`,
  projector: `${IOT}/projector.webp`,
  recliner: `${IOT}/recliner-up.webp`,
  sofaBed: `${IOT}/recliner-bed.webp`,
  monitor: `${IOT}/monitor-work.webp`,
  aurora: `${IOT}/tv-movie.webp`,
  racer: `${IOT}/tv-game.webp`,
  space: `${IOT}/cinema-movie.webp`,
  beach: `${IOT}/outside-beach.webp`,
  subway: `${IOT}/outside-subway.webp`,
  roomDay: `${IOT}/room-day.webp`,
  roomWarm: `${IOT}/room-night-warm.webp`,
  roomClosed: `${IOT}/room-day-closed.webp`,
  roomNight: `${IOT}/room-night.webp`,
} as const;

/** 그뚠이 (배경 투명 3D) */
export const GDDOONI = {
  point: `${PRODUCTS}/global/ddunddun-point.webp`,
  success: `${PRODUCTS}/global/ddunddun-success.webp`,
  work: `${PRODUCTS}/global/ddunddun-work.webp`,
  camera: `${PRODUCTS}/commerce/geudduni-camera.webp`,
  clock: `${PRODUCTS}/commerce/geudduni-clock.webp`,
  headphones: `${PRODUCTS}/commerce/geudduni-headphones.webp`,
  lamp: `${PRODUCTS}/commerce/geudduni-lamp.webp`,
  dance: `${IOT}/gddooni-dance.webp`,
  walk: `${IOT}/gddooni-walk.webp`,
  wave: `${IOT}/gddooni-wave.webp`,
  snack: `${IOT}/gddooni-snack.webp`,
  remote: `${IOT}/gddooni-remote.webp`,
  hot: `${IOT}/gddooni-hot.webp`,
  cold: `${IOT}/gddooni-cold.webp`,
  sleep: `${IOT}/gddooni-sleep.webp`,
  deliver: `${PRODUCTS}/dev/dev-deliver.webp`,
  brag: `${PRODUCTS}/dev/dev-brag.webp`,
} as const;

const P = PORTFOLIO_IMAGES;
const G = GDDOONI;
const toon = (scene: number, panel: number) => `${TOON}/s${scene}-p${panel}.webp`;

type Card = { title: string; meta: string; image?: string; cutout?: boolean; icon?: LucideIcon; tone?: string; badge?: string; progress?: number };

export type ShopScreen = {
  kind: 'shop'; brand: string; accent: string; dark?: boolean;
  banner: { title: string; sub: string; mascot?: string; tone?: string };
  items: { name: string; price: string; image: string; tag?: string; tone?: string }[];
};
export type ListScreen = {
  kind: 'list'; brand: string; accent: string; dark?: boolean;
  hero?: { image: string; title: string; sub?: string; mascot?: string };
  search?: string; title?: string; chips?: string[];
  cards: Card[];
  shape?: 'wide' | 'tall';
};
export type DashScreen = {
  kind: 'dash'; brand: string; accent: string; dark?: boolean; title: string; mascot: string; greeting: string;
  kpis: { label: string; value: string; delta: string }[];
  bars: number[]; rows: [string, string, string][]; map?: boolean;
};
export type LandingScreen = { kind: 'landing'; brand: string; accent: string; headline: string; sub: string; cta: string; image: string; mascot: string };
export type BankScreen = { kind: 'bank'; brand: string; accent: string; balance: string; mascot: string; items: { name: string; amount: string; icon: LucideIcon }[] };
export type FitScreen = { kind: 'fit'; brand: string; accent: string; mascot: string };
export type TilesScreen = {
  kind: 'tiles'; brand: string; accent: string; dark?: boolean; title: string; sub: string; mascot?: string;
  tiles: { label: string; icon: LucideIcon; on?: boolean; value?: string }[];
  footer?: string;
};
export type TicketScreen = { kind: 'ticket'; brand: string; accent: string; from: [string, string]; to: [string, string]; image: string };
export type OrderScreen = { kind: 'order'; mascot: string; rider: string };
export type ChatScreen = { kind: 'chat'; avatar: string };

export type PortfolioScreen = ShopScreen | ListScreen | DashScreen | LandingScreen | BankScreen | FitScreen | TilesScreen | TicketScreen | OrderScreen | ChatScreen;
export type PortfolioDevice = 'laptop' | 'tablet' | 'phone';
export type PortfolioProject = { tag: string; device: PortfolioDevice; screen: PortfolioScreen };

/** 노트북 줄: 웹사이트·웹 서비스 */
const WEB_ROW: PortfolioProject[] = [
  {
    tag: '그뚠몰 · 라이프스타일 쇼핑몰', device: 'laptop',
    screen: {
      kind: 'shop', brand: 'GDDOONI MALL', accent: '#ea580c',
      banner: { title: '그뚠이가 직접 써보고 고른\n겨울 신상 최대 40%', sub: 'MD 그뚠이의 찐 추천템', mascot: G.point, tone: '#fff1e6' },
      items: [
        { name: '미러리스 카메라 Z', price: '890,000', image: G.camera, tag: 'BEST', tone: '#e0f2fe' },
        { name: '노이즈캔슬링 헤드폰', price: '329,000', image: G.headphones, tag: '-20%', tone: '#ede9fe' },
        { name: '독서 무드등', price: '59,000', image: G.lamp, tone: '#fef3c7' },
        { name: '레트로 탁상시계', price: '39,000', image: G.clock, tag: 'NEW', tone: '#dcfce7' },
      ],
    },
  },
  {
    tag: '그뚠트립 · 여행 예약', device: 'laptop',
    screen: {
      kind: 'list', brand: 'GDDOONI TRIP', accent: '#0284c7',
      hero: { image: P.beach, title: '그뚠이도 쉬러 갑니다', sub: '항공 + 숙소 한 번에 · 연말 특가' },
      search: '어디로 떠나세요?  ·  12.24 – 12.28  ·  성인 2',
      cards: [
        { title: '트롬쇠 오로라 롯지', meta: '★ 4.9 · 1박 ₩312,000', image: P.aurora, badge: '특가' },
        { title: '발리 오션 빌라', meta: '★ 4.8 · 1박 ₩189,000', image: P.beach },
        { title: '서울 스카이 스위트', meta: '★ 4.9 · 1박 ₩245,000', image: P.roomDay, badge: 'HOT' },
      ],
    },
  },
  {
    tag: '그뚠 AI · SaaS 랜딩', device: 'laptop',
    screen: {
      kind: 'landing', brand: 'GDDOONI AI', accent: '#8b5cf6',
      headline: 'AI가 보고서를 쓰고,\n그뚠이는 칼퇴합니다', sub: '데이터 연결 3분 · 자동 리포트 · 팀 공유', cta: '무료로 시작하기', image: P.monitor, mascot: G.deliver,
    },
  },
  {
    tag: '그뚠하우스 · 부동산', device: 'laptop',
    screen: {
      kind: 'list', brand: 'GDDOONI HOUSE', accent: '#059669',
      hero: { image: P.roomDay, title: '그뚠이가 직접 살아본 방', sub: '역삼동 신축 오피스텔 128개', mascot: G.wave },
      chips: ['원룸', '투룸', '오피스텔', '풀옵션'],
      cards: [
        { title: '선릉 루프탑 하우스', meta: '전세 3억 2천 · 45㎡', image: P.roomWarm, badge: '신축' },
        { title: '강남 무드 스튜디오', meta: '월세 95/1,000 · 28㎡', image: P.roomNight },
        { title: '삼성 화이트 레지던스', meta: '매매 6억 4천 · 59㎡', image: P.roomClosed, badge: '풀옵션' },
      ],
    },
  },
  {
    tag: '그뚠로지스 · 물류 관제', device: 'laptop',
    screen: {
      kind: 'dash', brand: 'GDDOONI LOGIS', accent: '#22d3ee', dark: true, title: '실시간 배송 관제', map: true,
      mascot: G.remote, greeting: '그뚠 센터장님, 지연 14건을 먼저 확인하세요',
      kpis: [{ label: '운행 차량', value: '128대', delta: '정상 97%' }, { label: '오늘 배송', value: '8,420건', delta: '▲ 12%' }, { label: '지연', value: '14건', delta: '▼ 31%' }],
      bars: [40, 62, 55, 78, 70, 88, 94],
      rows: [['서울 12가 3401', '강남 → 판교', '운행 중'], ['경기 80바 1182', '인천 → 부천', '하차 중'], ['서울 34사 9021', '용산 → 마포', '완료']],
    },
  },
  {
    tag: '그뚠전자 · 가전 쇼핑몰', device: 'laptop',
    screen: {
      kind: 'shop', brand: 'GDDOONI ELECTRO', accent: '#2563eb', dark: true,
      banner: { title: '블랙 프라이데이\n스마트홈 가전 최대 40%', sub: '그뚠이 신나서 춤추는 가격', mascot: G.dance, tone: '#1e3a8a' },
      items: [
        { name: '4K 빔프로젝터', price: '1,190,000', image: P.projector, tag: '-40%', tone: '#1e293b' },
        { name: '로봇청소기 AI', price: '599,000', image: P.vacuum, tag: 'HOT', tone: '#1e293b' },
        { name: '모션 리클라이너', price: '1,450,000', image: P.recliner, tone: '#1e293b' },
        { name: '소파베드 플랫', price: '1,090,000', image: P.sofaBed, tag: 'NEW', tone: '#1e293b' },
      ],
    },
  },
  {
    tag: '그뚠뉴스 · 미디어', device: 'laptop',
    screen: {
      kind: 'list', brand: 'GDDOONI NEWS', accent: '#dc2626', chips: ['경제', 'IT', '여행', '라이프'],
      hero: { image: P.subway, title: '“출근길 앱 하나로 20분 단축”', sub: '인터뷰 · 직장인 그뚠 씨' },
      cards: [
        { title: '개발자 생존기, 웹툰 1위', meta: '문화 · 12분 전', image: toon(4, 3) },
        { title: '겨울 오로라 여행 2배', meta: '여행 · 30분 전', image: P.aurora },
        { title: '민간 우주여행 첫 운항', meta: 'IT · 1시간 전', image: P.space },
      ],
    },
  },
  {
    tag: '그뚠세일즈 · 매출 대시보드', device: 'laptop',
    screen: {
      kind: 'dash', brand: 'GDDOONI SALES', accent: '#6366f1', title: '이번 달 매출 리포트',
      mascot: G.brag, greeting: '그뚠 대표님, 목표 매출 112% 달성!',
      kpis: [{ label: '매출', value: '₩3.8억', delta: '▲ 18%' }, { label: '주문', value: '12,840', delta: '▲ 9%' }, { label: '객단가', value: '₩29,600', delta: '▲ 6%' }],
      bars: [35, 48, 44, 60, 58, 72, 90],
      rows: [['#20481', '스마트스토어', '정산 완료'], ['#20480', '자사몰', '배송 중'], ['#20479', '쿠팡', '결제 완료']],
    },
  },
];

/** 휴대폰 줄: 모바일 앱 */
const APP_ROW: PortfolioProject[] = [
  {
    tag: '그뚠뱅크', device: 'phone',
    screen: {
      kind: 'bank', brand: '그뚠뱅크', accent: '#4f46e5', balance: '₩ 12,480,500', mascot: G.success,
      items: [{ name: '월급 입금', amount: '+3,200,000', icon: Landmark }, { name: '편의점 간식', amount: '-6,300', icon: Coffee }, { name: '적금 자동이체', amount: '-500,000', icon: PiggyBank }],
    },
  },
  { tag: '그뚠배달', device: 'phone', screen: { kind: 'order', mascot: G.snack, rider: G.walk } },
  { tag: '그뚠핏', device: 'phone', screen: { kind: 'fit', brand: '그뚠핏', accent: '#f43f5e', mascot: G.dance } },
  {
    tag: '그뚠툰', device: 'phone',
    screen: {
      kind: 'list', brand: '그뚠툰', accent: '#22c55e', title: '실시간 인기 웹툰', shape: 'tall',
      cards: [
        { title: '개발자 생존기', meta: '★ 9.9', image: toon(1, 4), badge: 'UP' },
        { title: '새벽 3시의 전화', meta: '★ 9.8', image: toon(2, 3) },
        { title: '폐인의 기도', meta: '★ 9.7', image: toon(3, 3) },
        { title: '빌드 성공?!', meta: '★ 9.9', image: toon(4, 3), badge: 'NEW' },
      ],
    },
  },
  {
    tag: '그뚠홈 IoT', device: 'phone',
    screen: {
      kind: 'tiles', brand: '그뚠홈', accent: '#8b5cf6', dark: true, title: '거실', sub: '실내 23℃ · 습도 45%', mascot: G.remote,
      tiles: [
        { label: '조명', icon: Lightbulb, on: true, value: '80%' }, { label: '에어컨', icon: Snowflake, value: '꺼짐' },
        { label: 'TV', icon: Tv, on: true, value: '시청 중' }, { label: '도어락', icon: Lock, on: true, value: '잠김' },
      ],
      footer: '외출 모드 실행',
    },
  },
  { tag: '그뚠 AI 상담', device: 'phone', screen: { kind: 'chat', avatar: G.point } },
  {
    tag: '그뚠메디 · 병원 예약', device: 'phone',
    screen: {
      kind: 'list', brand: '그뚠메디', accent: '#0d9488', chips: ['내과', '치과', '소아과'],
      hero: { image: P.roomClosed, title: '감기 기운 있으세요?', sub: '지금 바로 진료 가능 12곳', mascot: G.cold },
      cards: [
        { title: '강남 바른내과', meta: '대기 3명 · 0.4km', icon: Stethoscope, tone: '#ccfbf1', badge: '예약' },
        { title: '튼튼 소아과', meta: '대기 5명 · 0.8km', icon: Baby, tone: '#fef3c7' },
        { title: '미소 치과의원', meta: '대기 1명 · 1.1km', icon: Cross, tone: '#e0e7ff' },
      ],
    },
  },
  {
    tag: '그뚠플릭스 · OTT', device: 'phone',
    screen: {
      kind: 'list', brand: 'GDDOONIFLIX', accent: '#e50914', dark: true,
      hero: { image: toon(5, 1), title: '그뚠이: 개발자 생존기', sub: '코미디 · 오리지널 시리즈' },
      title: '지금 뜨는 콘텐츠', shape: 'tall',
      cards: [{ title: '오로라', meta: '다큐', image: P.aurora }, { title: '네온 드라이브', meta: '액션', image: P.racer }, { title: '폐인의 기도', meta: '드라마', image: toon(3, 1) }],
    },
  },
  {
    tag: '그뚠마켓 앱', device: 'phone',
    screen: {
      kind: 'shop', brand: '그뚠마켓', accent: '#db2777',
      banner: { title: '오늘만 특가', sub: '앱 전용 쿠폰 20%', mascot: G.success, tone: '#fdf2f8' },
      items: [
        { name: '헤드폰', price: '329,000', image: G.headphones, tag: 'BEST', tone: '#fce7f3' },
        { name: '카메라', price: '890,000', image: G.camera, tone: '#e0f2fe' },
        { name: '무드등', price: '59,000', image: G.lamp, tone: '#fef3c7' },
        { name: '탁상시계', price: '39,000', image: G.clock, tag: 'NEW', tone: '#dcfce7' },
      ],
    },
  },
  {
    tag: '그뚠에어 · 항공권', device: 'phone',
    screen: { kind: 'ticket', brand: 'GDDOONI AIR', accent: '#0284c7', from: ['ICN', '서울/인천'], to: ['DPS', '발리'], image: P.beach },
  },
];

/** 태블릿 줄: 업무용·매장용 서비스 */
const TABLET_ROW: PortfolioProject[] = [
  {
    tag: '그뚠카페 · 키오스크', device: 'tablet',
    screen: {
      kind: 'tiles', brand: '그뚠카페', accent: '#b45309', title: '메뉴를 골라주세요', sub: '오늘의 추천: 그뚠이 간식 세트', mascot: G.snack,
      tiles: [
        { label: '아메리카노', icon: Coffee, value: '4,500' }, { label: '카페라떼', icon: CupSoda, on: true, value: '5,000' },
        { label: '바닐라 라떼', icon: CupSoda, value: '5,500' }, { label: '크로플', icon: Utensils, value: '6,000' },
        { label: '치즈케이크', icon: CookingPot, value: '6,500' }, { label: '피자 토스트', icon: Pizza, value: '7,000' },
      ],
      footer: '결제하기 · 2개 ₩11,000',
    },
  },
  {
    tag: '그뚠스쿨 · 온라인 강의', device: 'tablet',
    screen: {
      kind: 'list', brand: '그뚠스쿨', accent: '#7c3aed', chips: ['개발', '디자인', 'AI'],
      hero: { image: P.monitor, title: '그뚠 쌤과 웹·앱 만들기', sub: '수강생 12,400명 · 평점 4.9', mascot: G.work },
      cards: [
        { title: 'Next.js 실전 프로젝트', meta: '24강', image: toon(1, 1), progress: 72 },
        { title: '데이터 대시보드', meta: '18강', image: P.monitor, progress: 45 },
        { title: 'AI 상담봇 개발', meta: '12강', image: toon(5, 3), progress: 90 },
      ],
    },
  },
  {
    tag: '그뚠 ERP · 업무 시스템', device: 'tablet',
    screen: {
      kind: 'dash', brand: 'GDDOONI ERP', accent: '#0f766e', title: '현장 인력 · 정산 현황',
      mascot: G.work, greeting: '오늘 출근 214명, 미정산 0건입니다',
      kpis: [{ label: '오늘 출근', value: '214명', delta: '▲ 8명' }, { label: '이번 달 공수', value: '3,920', delta: '▲ 4%' }, { label: '미정산', value: '₩0', delta: '완료' }],
      bars: [52, 61, 58, 70, 66, 74, 80],
      rows: [['A현장', '철근팀 12명', '출근 완료'], ['B현장', '설비팀 8명', '작업 중'], ['C현장', '전기팀 6명', '정산 완료']],
    },
  },
  {
    tag: '그뚠스테이 · 호텔', device: 'tablet',
    screen: {
      kind: 'list', brand: 'GDDOONI STAY', accent: '#be123c', chips: ['스탠다드', '디럭스', '스위트'],
      hero: { image: P.roomWarm, title: '오늘 밤은 푹 쉬세요', sub: '체크인 18객실 · 만족도 4.9', mascot: G.sleep },
      cards: [
        { title: '1201 디럭스', meta: '청소 완료 · 15:00', image: P.roomDay, badge: '준비 완료' },
        { title: '1405 스위트', meta: '청소 중 · 16:00', image: P.roomNight },
        { title: '0903 스탠다드', meta: '점검 필요', image: P.roomClosed, badge: '확인' },
      ],
    },
  },
  {
    tag: '그뚠짐 · 회원 관리', device: 'tablet',
    screen: {
      kind: 'tiles', brand: '그뚠짐', accent: '#16a34a', dark: true, title: '오늘 수업 · 출석 현황', sub: '회원 482명 · 출석률 81%', mascot: G.hot,
      tiles: [
        { label: '요가', icon: Activity, on: true, value: '18/20' }, { label: 'PT', icon: Dumbbell, value: '9건' },
        { label: '스피닝', icon: Bike, on: true, value: '24/24' }, { label: '필라테스', icon: HeartPulse, value: '12/15' },
        { label: '알림 발송', icon: AlarmClock, value: '42건' }, { label: '결제', icon: CreditCard, on: true, value: '₩2.1M' },
      ],
    },
  },
  {
    tag: '그뚠그로스 · 마케팅 분석', device: 'tablet',
    screen: {
      kind: 'dash', brand: 'GDDOONI GROWTH', accent: '#f59e0b', dark: true, title: '캠페인 성과 분석',
      mascot: G.deliver, greeting: '릴스 캠페인 ROAS 612%, 예산 확대 추천!',
      kpis: [{ label: '방문자', value: '182K', delta: '▲ 34%' }, { label: '전환율', value: '4.8%', delta: '▲ 1.2p' }, { label: 'ROAS', value: '612%', delta: '▲ 88p' }],
      bars: [30, 45, 52, 61, 74, 83, 97],
      rows: [['인스타 릴스', '전환 1,240', '확대'], ['유튜브 쇼츠', '전환 980', '유지'], ['검색 광고', '전환 640', '최적화']],
    },
  },
  {
    tag: '그뚠라이드 · 모빌리티', device: 'tablet',
    screen: {
      kind: 'tiles', brand: '그뚠라이드', accent: '#0ea5e9', title: '어디로 갈까요?', sub: '역삼역 → 판교 테크노밸리', mascot: G.walk,
      tiles: [
        { label: '택시', icon: Car, on: true, value: '3분' }, { label: '버스', icon: Bus, value: '12분' },
        { label: '자전거', icon: Bike, value: '8대' }, { label: '공항', icon: Plane, value: '예약' },
        { label: '충전소', icon: Zap, value: '2km' }, { label: '결제', icon: Wallet, on: true, value: '자동' },
      ],
      footer: '호출하기 · 예상 ₩18,400',
    },
  },
];

export const PORTFOLIO_ROWS: readonly (readonly PortfolioProject[])[] = [WEB_ROW, APP_ROW, TABLET_ROW];

/** 업종 칩 */
export const PORTFOLIO_INDUSTRIES: { label: string; icon: LucideIcon }[] = [
  { label: '쇼핑몰', icon: ShoppingBag }, { label: '예약', icon: CalendarCheck }, { label: '핀테크', icon: Wallet },
  { label: '헬스케어', icon: HeartPulse }, { label: '교육', icon: GraduationCap }, { label: '부동산', icon: Home },
  { label: '물류', icon: Bus }, { label: '미디어', icon: Music }, { label: '스마트홈', icon: Thermometer },
  { label: '모바일 앱', icon: Smartphone }, { label: '패션', icon: Shirt }, { label: '출판·콘텐츠', icon: BookOpen },
];

export const PORTFOLIO_PRELOAD: readonly string[] = [
  ...Object.values(PORTFOLIO_IMAGES),
  ...Object.values(GDDOONI),
  toon(1, 1), toon(1, 4), toon(2, 3), toon(3, 1), toon(3, 3), toon(4, 3), toon(5, 1), toon(5, 3),
];
