import {
  BarChart3,
  Bot,
  Camera,
  Captions,
  Clapperboard,
  ClipboardList,
  Cog,
  Database,
  FileSignature,
  FileStack,
  FileText,
  FolderArchive,
  Film,
  Globe,
  Hand,
  HardHat,
  Image as ImageIcon,
  LayoutDashboard,
  LifeBuoy,
  Lightbulb,
  Link2,
  Lock,
  MessagesSquare,
  Mic,
  Monitor,
  MonitorSmartphone,
  MousePointerClick,
  Package,
  PenTool,
  Receipt,
  Refrigerator,
  Rocket,
  ScanSearch,
  Search,
  ShoppingBag,
  Smartphone,
  Sparkles,
  Stamp,
  Timer,
  Wallet,
  type LucideIcon,
} from 'lucide-react';
import type { ProductCategoryId } from './productCatalogData';

/**
 * 제품구매 — 바로 살 수 있는 패키지 상품.
 * 가격은 VAT 별도 "시작가"(만원 단위)이며, 이 파일만 고치면 화면 전체에 반영된다.
 */

export type PackageInclude = { Icon: LucideIcon; title: string; desc: string };
export type PackageOption = { id: string; label: string; price: number; monthly?: boolean };
/** 같은 캔버스에 겹쳐 그린 레이어. smoke 는 담배 불씨 위치(캔버스 기준 %) */
export type PackageLayers = { bg: string; char: string; items?: string; smoke: { x: number; y: number }; box?: { x: number; y: number } };
/** 카드에 마우스를 올렸을 때 돌아가는 "자동화 진행" 연출 */
export type PackageFx = { kind: 'docs' | 'devices' | 'deploy' | 'render' | 'sales'; steps: readonly [string, string, string, string]; done: string };

export type ProductPackage = {
  id: string;
  category: ProductCategoryId;
  name: string;
  tagline: string;
  outcome: string;
  badge?: string;
  target: string;
  /** 시작가 (만원, VAT 별도) */
  price: number;
  /** true 면 월 구독형 */
  monthly?: boolean;
  period: string;
  image: string;
  /** 배경 · 그뚠이 · 떠 있는 제품을 따로 움직이기 위한 레이어 */
  layers: PackageLayers;
  accent: string;
  fx: PackageFx;
  includes: readonly PackageInclude[];
  options: readonly PackageOption[];
};

const img = (name: string) => `/images/corp/products/packages/${name}.webp`;
const layer = (id: string, part: 'bg' | 'char' | 'items') => `/images/corp/products/packages/layers/${id}-${part}.webp`;

/** 담배 불씨 위치 (Codex 가 만든 layers.json 기준, 캔버스 %) */
const SMOKE: Record<string, { x: number; y: number }> = {
  'pkg-iot-starter': { x: 79.29, y: 30.93 },
  'pkg-iot-allinone': { x: 77.86, y: 58.55 },
  'pkg-auto-starter': { x: 72.63, y: 31.81 },
  'pkg-cy-erp': { x: 36.1, y: 25.84 },
  'pkg-web-launch': { x: 77.96, y: 40.84 },
  'pkg-web-ai': { x: 74.86, y: 31.26 },
  'pkg-media-shorts': { x: 74.08, y: 23.81 },
  'pkg-media-film': { x: 79.03, y: 31.25 },
  'pkg-partner-creator': { x: 62.19, y: 31.65 },
  'pkg-store': { x: 53.16, y: 38.43 },
};

/** 패키지 상자 입구 위치 (캔버스 %). 제품이 이 지점으로 빨려 들어갔다 다시 튀어나온다 */
const BOX: Record<string, { x: number; y: number }> = {
  'pkg-iot-starter': { x: 17, y: 61 },
  'pkg-iot-allinone': { x: 20, y: 60 },
  'pkg-auto-starter': { x: 14, y: 64 },
  'pkg-cy-erp': { x: 35, y: 60 },
  'pkg-web-launch': { x: 22, y: 53 },
  'pkg-web-ai': { x: 25, y: 43 },
  'pkg-media-shorts': { x: 14, y: 56 },
  'pkg-media-film': { x: 12, y: 61 },
  'pkg-partner-creator': { x: 18, y: 48 },
};

function layersFor(id: string, withItems = true): PackageLayers {
  return {
    bg: layer(id, 'bg'),
    char: layer(id, 'char'),
    ...(withItems ? { items: layer(id, 'items'), box: BOX[id] ?? { x: 20, y: 60 } } : {}),
    smoke: SMOKE[id] ?? { x: 60, y: 30 },
  };
}

export const STORE_IMAGE = img('pkg-store');
export const STORE_LAYERS = layersFor('pkg-store', false);

export const PRODUCT_PACKAGES: readonly ProductPackage[] = [
  {
    id: 'pkg-iot-starter',
    category: 'iot',
    name: '데스크테리어 IoT 스타터',
    tagline: '책상 위 터치모니터에 위젯과 매크로 대시보드를 깔아 드립니다. 누르면 다 됩니다.',
    outcome: '여러 앱과 조명을 터치 한 번으로 켜요.',
    badge: 'BEST',
    target: '작업실 · 1인 사무실 · 홈오피스',
    price: 39,
    period: '1~2주',
    image: img('pkg-iot-starter'),
    layers: layersFor('pkg-iot-starter'),
    accent: '#c084fc',
    fx: { kind: 'devices', steps: ['위젯', '매크로', '조명', '음성'], done: '책상 세팅 완료' },
    includes: [
      { Icon: Monitor, title: '터치모니터 설치·세팅', desc: '책상 옆 보조 터치모니터 거치와 화면 설정' },
      { Icon: LayoutDashboard, title: '위젯 대시보드', desc: '시계·달력·시스템 정보·메모·할 일을 한 화면에' },
      { Icon: MousePointerClick, title: '매크로 버튼', desc: '앱 실행·단축키·업무 루틴을 터치 한 번에' },
      { Icon: Lightbulb, title: '조명·플러그 원터치', desc: '스마트 조명·멀티탭을 위젯 버튼으로 연결' },
      { Icon: Mic, title: '음성 명령 5개', desc: '"그뚠아, 작업 모드" 같은 명령 설정' },
      { Icon: LifeBuoy, title: '원격 A/S 1개월', desc: '위젯·매크로 수정과 재설정 원격 지원' },
    ],
    options: [
      { id: 'monitor', label: '터치모니터 구매 대행 (모니터 값 실비 별도)', price: 5 },
      { id: 'macro', label: '매크로 버튼 10개 추가', price: 15 },
      { id: 'pad', label: '매크로 버튼 패드 연동', price: 20 },
    ],
  },

  {
    id: 'pkg-iot-allinone',
    category: 'iot',
    name: '스마트홈 올인원',
    tagline: '로봇청소기부터 냉장고·난방까지 — 컴퓨터·음성·손짓으로 집 전체를 움직입니다.',
    outcome: '집 안 가전을 하나의 명령으로 제어해요.',
    badge: 'PREMIUM',
    target: '집 전체 · 소형 사무실 · 매장',
    price: 149,
    period: '2~4주',
    image: img('pkg-iot-allinone'),
    layers: layersFor('pkg-iot-allinone'),
    accent: '#818cf8',
    fx: { kind: 'devices', steps: ['청소기', '공기청정', '에어컨', '난방'], done: '집 전체 자동 모드' },
    includes: [
      { Icon: Bot, title: '생활가전 연동', desc: '로봇청소기·정수기·가습기·공기청정기' },
      { Icon: Refrigerator, title: '대형가전 연동', desc: '냉장고·TV·에어컨·난방' },
      { Icon: Monitor, title: '컴퓨터 제어', desc: 'PC 대시보드에서 집 안 모든 기기를 버튼으로' },
      { Icon: Mic, title: '음성 제어', desc: '"그뚠아, 취침 모드" 한마디로 장면 실행' },
      { Icon: Hand, title: '모션 제어', desc: '손짓·움직임 감지로 켜고 끄기' },
      { Icon: Timer, title: '생활 루틴 10개 + A/S 3개월', desc: '기상·외출·퇴근·취침 자동 실행과 수정 지원' },
    ],
    options: [
      { id: 'room', label: '공간 1곳 추가', price: 40 },
      { id: 'camera', label: '보안 카메라·문 열림 알림', price: 30 },
      { id: 'care', label: '월 관리 플랜', price: 5, monthly: true },
    ],
  },

  {
    id: 'pkg-auto-starter',
    category: 'automation',
    name: '서류 자동화 패키지',
    tagline: '사업계획서·근로계약서·세금계산서·거래명세서 — 한 번 입력하면 서류는 알아서 나옵니다.',
    outcome: '입력한 거래 정보로 여러 서류를 채워요.',
    badge: 'NEW',
    target: '서류 작업에 하루를 쓰는 소규모 사업장 · 현장 사무실',
    price: 99,
    period: '2~3주',
    image: img('pkg-auto-starter'),
    layers: layersFor('pkg-auto-starter'),
    accent: '#34d399',
    fx: { kind: 'docs', steps: ['사업계획서', '근로계약서', '세금계산서', '거래명세서'], done: '서류 4건 자동 작성 완료' },
    includes: [
      { Icon: ScanSearch, title: '서류 양식 진단', desc: '지금 쓰는 엑셀·한글 양식과 작성 순서 분석' },
      { Icon: FileText, title: '사업계획서 자동 작성', desc: '회사 정보·숫자만 넣으면 표·차트까지 초안 완성' },
      { Icon: FileSignature, title: '근로계약서·급여명세서', desc: '직원 정보로 계약서·명세서를 한 번에 여러 장' },
      { Icon: Receipt, title: '세금계산서·거래명세서', desc: '거래 한 번 입력으로 명세서·계산서 발행 준비' },
      { Icon: Stamp, title: '도장·서명·PDF·메일 발송', desc: '직인 찍힌 PDF 생성과 거래처 메일 자동 발송' },
      { Icon: FolderArchive, title: '보관·검색 + 1개월 지원', desc: '거래처·날짜별 자동 보관, 양식 변경 대응' },
    ],
    options: [
      { id: 'forms', label: '서류 종류 3개 추가 (견적서·발주서·위임장 등)', price: 40 },
      { id: 'hometax', label: '세무·회계 프로그램 연동', price: 80 },
      { id: 'care', label: '월 유지보수', price: 15, monthly: true },
    ],
  },


  {
    id: 'pkg-cy-erp',
    category: 'web-app',
    name: 'CY 현장관리 ERP',
    tagline: '건설 현장 문서를 웹과 스마트폰으로 — 청연 ERP 실사용 기반.',
    outcome: '현장일보를 정산에 그대로 반영해요.',
    badge: '실사용 검증',
    target: '시공사 · 전문건설사 · 현장 관리팀',
    price: 590,
    period: '6~10주',
    image: img('pkg-cy-erp'),
    layers: layersFor('pkg-cy-erp'),
    accent: '#38bdf8',
    fx: { kind: 'docs', steps: ['출력일보', '자재 입출고', '노임 명세', '기성 청구'], done: '현장 서류 자동 정리' },
    includes: [
      { Icon: Smartphone, title: '모바일 현장일보', desc: '출근·작업일보·사진을 현장에서 바로' },
      { Icon: HardHat, title: '인력·자격 DB', desc: '인력·자격증·배치 이력 한곳에 관리' },
      { Icon: Package, title: '자재 입출고', desc: '자재 입고·출고·재고를 현장별로' },
      { Icon: Wallet, title: '기성·노임 정산', desc: '출력일보 기준 노임·기성 자동 계산' },
      { Icon: LayoutDashboard, title: '운영 대시보드', desc: '현장별 공정·비용·인력 한눈에' },
      { Icon: Database, title: '기존 엑셀 이관', desc: '쓰던 엑셀 자료를 정리해 옮기기' },
    ],
    options: [
      { id: 'tax', label: '세금계산서·미수금 연동', price: 120 },
      { id: 'sign', label: '전자서명', price: 60 },
      { id: 'care', label: '월 유지보수', price: 30, monthly: true },
    ],
  },
  {
    id: 'pkg-web-launch',
    category: 'web-app',
    name: '웹·앱 런칭',
    tagline: '회사·서비스 소개 사이트를 빠르게 — 홈 화면 앱까지 한 번에.',
    outcome: '소개 사이트와 홈 화면 앱을 함께 열어요.',
    target: '창업 · 소상공인 · 신규 서비스',
    price: 190,
    period: '3~4주',
    image: img('pkg-web-launch'),
    layers: layersFor('pkg-web-launch'),
    accent: '#fb923c',
    fx: { kind: 'deploy', steps: ['디자인', '개발', '도메인', '오픈'], done: '사이트 오픈!' },
    includes: [
      { Icon: MonitorSmartphone, title: '반응형 웹 5페이지', desc: 'PC·태블릿·휴대폰 화면 모두 대응' },
      { Icon: PenTool, title: '관리자 페이지', desc: '공지·게시판·문의 내역 직접 관리' },
      { Icon: Globe, title: '도메인·호스팅·보안 인증', desc: '주소 연결과 https 설정까지' },
      { Icon: Search, title: '검색 등록 기본', desc: '주요 검색엔진 등록과 노출 설정' },
      { Icon: Smartphone, title: '홈 화면 앱(PWA)', desc: '휴대폰 홈 화면에 앱처럼 설치' },
      { Icon: LifeBuoy, title: '수정 지원 1개월', desc: '오픈 후 문구·이미지 수정 포함' },
    ],
    options: [
      { id: 'pages', label: '페이지 5개 추가', price: 50 },
      { id: 'i18n', label: '다국어 (영문)', price: 60 },
      { id: 'booking', label: '예약·결제 기능', price: 120 },
    ],
  },
  {
    id: 'pkg-web-ai',
    category: 'web-app',
    name: 'AI 업무 도우미',
    tagline: '사내 문서로 답하는 우리 회사 전용 AI 비서.',
    outcome: '사내 문서에서 답과 근거를 함께 찾아요.',
    target: '문의·매뉴얼·규정이 많은 팀',
    price: 290,
    period: '4~6주',
    image: img('pkg-web-ai'),
    layers: layersFor('pkg-web-ai'),
    accent: '#22d3ee',
    fx: { kind: 'deploy', steps: ['문서 학습', '질문 접수', '답변 생성', '근거 첨부'], done: '답변 완료' },
    includes: [
      { Icon: FileStack, title: '문서 수집·정리', desc: '매뉴얼·규정·FAQ를 AI가 읽게 정리' },
      { Icon: MessagesSquare, title: '사내 Q&A 챗봇', desc: '웹에서 바로 묻고 답 받기' },
      { Icon: Sparkles, title: '답변 근거 표시', desc: '어느 문서를 보고 답했는지 함께' },
      { Icon: PenTool, title: '관리자 화면', desc: '문서 추가·삭제와 답변 확인' },
      { Icon: BarChart3, title: '사용 통계', desc: '많이 묻는 질문과 사용량 보기' },
      { Icon: Lock, title: '권한·보안 설정', desc: '부서별로 볼 수 있는 문서 나누기' },
    ],
    options: [
      { id: 'kakao', label: '메신저 채널 연결', price: 80 },
      { id: 'voice', label: '음성 대화', price: 60 },
      { id: 'care', label: '월 운영 관리', price: 20, monthly: true },
    ],
  },
  {
    id: 'pkg-media-shorts',
    category: 'media',
    name: '숏폼 콘텐츠 월 패키지',
    tagline: '채널마다 규격에 맞춰 짧은 세로 영상을 매달 8편씩 제작합니다.',
    outcome: '직접 편집할 필요 없이 매달 8편을 받아요.',
    badge: '월 구독',
    target: '브랜드 · 매장 · 1인 사업자 SNS',
    price: 120,
    monthly: true,
    period: '매월 진행',
    image: img('pkg-media-shorts'),
    layers: layersFor('pkg-media-shorts'),
    accent: '#f472b6',
    fx: { kind: 'render', steps: ['기획', '편집', '자막', '업로드'], done: '숏폼 8편 업로드' },
    includes: [
      { Icon: ClipboardList, title: '월 기획 회의', desc: '이번 달 주제·훅·업로드 일정 잡기' },
      { Icon: Film, title: '숏폼 8편 편집', desc: '15~60초 세로 영상 편집' },
      { Icon: Captions, title: '자막·효과음·썸네일', desc: '끝까지 보게 만드는 마감 작업' },
      { Icon: MonitorSmartphone, title: '채널별 규격 변환', desc: '게시할 채널별 영상 규격 맞춤' },
      { Icon: BarChart3, title: '월간 성과 리포트', desc: '조회·저장·반응 좋은 영상 정리' },
    ],
    options: [
      { id: 'shoot', label: '촬영 출장 (월 1회)', price: 40, monthly: true },
      { id: 'more', label: '숏폼 4편 추가', price: 50, monthly: true },
    ],
  },
  {
    id: 'pkg-media-film',
    category: 'media',
    name: '제품 소개 영상',
    tagline: '60~90초 소개 영상 한 편과 숏폼 컷 3편.',
    outcome: '제품 쓰는 법을 90초 안에 보여 줘요.',
    target: '신제품 · 서비스 출시 · 투자 설명',
    price: 180,
    period: '3~4주',
    image: img('pkg-media-film'),
    layers: layersFor('pkg-media-film'),
    accent: '#f87171',
    fx: { kind: 'render', steps: ['콘티', '촬영', '편집', '마스터'], done: '본편 완성' },
    includes: [
      { Icon: ClipboardList, title: '기획·콘티', desc: '핵심 메시지와 장면 순서 설계' },
      { Icon: Clapperboard, title: '촬영 또는 모션그래픽', desc: '제품에 맞는 방식으로 제작' },
      { Icon: Film, title: '본편 60~90초', desc: '홈페이지·발표용 메인 영상' },
      { Icon: Camera, title: '숏폼 컷 3편', desc: '본편에서 뽑은 SNS용 세로 영상' },
      { Icon: Captions, title: '자막·음악', desc: '저작권 걱정 없는 음악 포함' },
      { Icon: PenTool, title: '수정 2회', desc: '편집본 확인 후 두 번까지 수정' },
    ],
    options: [
      { id: 'voice', label: '성우 내레이션', price: 30 },
      { id: 'en', label: '영문 자막', price: 20 },
      { id: '3d', label: '3D 모션그래픽', price: 80 },
    ],
  },
  {
    id: 'pkg-partner-creator',
    category: 'partner',
    name: '크리에이터 판매 패키지',
    tagline: '생성형 콘텐츠로 상품을 만들고 링크 하나로 판매.',
    outcome: '콘텐츠를 상품으로 묶어 링크로 팔아요.',
    target: '1인 크리에이터 · 온라인 셀러',
    price: 90,
    monthly: true,
    period: '매월 진행',
    image: img('pkg-partner-creator'),
    layers: layersFor('pkg-partner-creator'),
    accent: '#facc15',
    fx: { kind: 'sales', steps: ['상품', '링크', '업로드', '주문'], done: '주문 들어옴!' },
    includes: [
      { Icon: ImageIcon, title: '상품 콘텐츠 20종', desc: '생성형 이미지·문구로 상품 소재 제작' },
      { Icon: Link2, title: '판매 링크 페이지', desc: '상품을 모아 보여 주는 링크 하나' },
      { Icon: ShoppingBag, title: '상품 상세 이미지', desc: '구매로 이어지는 상세 컷 구성' },
      { Icon: Rocket, title: '업로드 일정표', desc: '채널별 올릴 날짜와 순서 정리' },
      { Icon: BarChart3, title: '판매 성과 보기', desc: '클릭·판매 흐름 월간 정리' },
    ],
    options: [
      { id: 'ad', label: '광고 영상 2편', price: 40, monthly: true },
      { id: 'more', label: '상품 콘텐츠 10종 추가', price: 30, monthly: true },
    ],
  },
];

const PACKAGES_BY_ID = new Map(PRODUCT_PACKAGES.map((pkg) => [pkg.id, pkg] as const));

export function findPackageById(id: string) {
  return PACKAGES_BY_ID.get(id);
}

export function packageInquiryHref(id: string) {
  return `/corp/partnership/business?product=${id}`;
}

/** 340 → "340만원", 1200 → "1,200만원" */
export function formatManwon(value: number) {
  return `${value.toLocaleString('ko-KR')}만원`;
}

export const PACKAGE_STEPS = [
  { Icon: MessagesSquare, title: '상담', desc: '패키지·옵션 확인, 현장 상황 듣기' },
  { Icon: ClipboardList, title: '견적·계약', desc: '최종 범위와 일정 확정' },
  { Icon: Cog, title: '제작·설치', desc: '진행 상황을 단계마다 공유' },
  { Icon: Rocket, title: '납품·오픈', desc: '사용 교육과 함께 전달' },
  { Icon: LifeBuoy, title: 'A/S', desc: '포함 기간 동안 수정·지원' },
] as const;
