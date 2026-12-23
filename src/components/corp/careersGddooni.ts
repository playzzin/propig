import type { CareerTrackId } from '@/constants/careersExperience';

export type GddooniJobId = 'rookie' | 'career' | 'tech' | 'girlfriend';

export type BoardReturn = { job: GddooniJobId; photo: number; top: number; road: boolean; brief?: boolean };

// After reloading the application page the router can replace history.state
// before the board mounts. Keep just the Back event's board details until then.
let returningToBoard: BoardReturn | undefined;
export function rememberBoardReturn(event: PopStateEvent) {
  returningToBoard = event.state?.careerSheet;
}

export function takeBoardReturn(): BoardReturn | undefined {
  const saved = window.history.state?.careerSheet ?? returningToBoard;
  returningToBoard = undefined;
  return saved;
}

export const JOB_TO_TRACK: Record<GddooniJobId, CareerTrackId> = {
  rookie: 'operations',
  career: 'creative',
  tech: 'product',
  girlfriend: 'open',
};

export interface GddooniFrame {
  src: string;
  caption: string;
}

export interface GddooniJob {
  id: GddooniJobId;
  title: string;
  tag: string;
  color: string;
  ink: string;
  frames: GddooniFrame[];
  salary: string;
  hours: string;
  perk: string;
  tabLabel: string;
  duties: string[];
  requires: string[];
  prefers: string[];
  translations: { ad: string; real: string }[];
  skills?: { name: string; level: number }[];
  closing: string;
}

const img = (name: string) => `/images/corp/careers/gddooni/${name}.webp`;
const frames = (prefix: string, captions: string[]) =>
  captions.map((caption, index) => ({ src: img(`${prefix}-${index + 1}`), caption }));

export const GDDOONI_JOBS: GddooniJob[] = [
  {
    id: 'rookie',
    title: '신입직',
    tag: '열정 필수',
    color: '#ff7a45',
    ink: '#c2410c',
    frames: frames('rookie', ['열정 장착 완료', '잡일 동시 처리 중', '월급… 있을까?', '뿅! 피드백 수령']),
    salary: '있을 수도, 없을 수도',
    hours: '해 뜰 때 ~ 일 끝날 때 (안 끝남)',
    perk: '욕먹을 수도 · 맞을 수도 (뿅망치)',
    tabLabel: '☎ 열정-0000',
    duties: ['잡일 전반', '기타 등등', '기타 등등의 기타', '커피 · 복사 · 택배 · 열정'],
    requires: ['열정', '더 많은 열정', '뿅망치 맞고도 웃는 멘탈'],
    prefers: ['“네!”를 3초 안에 하는 분', '기타 등등에 강한 분', '전과자 우대 (전과: 지각·야식 상습범)', '사회부적응자 우대 (회식 부적응자 환영)', '정신줄 놓은 열정러 우대'],
    translations: [
      { ad: '다양한 업무 경험', real: '잡일 전부입니다' },
      { ad: '열정 있는 신입 환영', real: '열정 말고 드릴 게 없습니다' },
      { ad: '피드백이 활발한 문화', real: '욕먹습니다 (뿅망치 포함)' },
    ],
    closing: '열정이 식기 전',
  },
  {
    id: 'career',
    title: '경력직',
    tag: '눈치 필수',
    color: '#6d7cff',
    ink: '#3f48cc',
    frames: frames('career', ['사장님 표정 판독 중', '알아서 영업 중', '수익 반띵 (회사가 큰 반)', '알아서 소등 후 퇴근']),
    salary: '알아서 벌어서 회사랑 반반 (회사가 큰 반)',
    hours: '알아서',
    perk: '알아서 챙기기 (회사는 모름)',
    tabLabel: '☎ 눈치-0101',
    duties: ['시키기 전에 알아서 하기', '사장님 표정으로 업무 파악', '알아서 벌어 오기', '번 돈 회사랑 나눠먹기'],
    requires: ['눈치 경력 10년 이상', '말 안 해도 아는 능력', '혼자 다 하는 능력'],
    prefers: ['영업 · 개발 · 디자인 · 회계 동시 가능자', '퇴근할 때 알아서 불 끄는 분', '전과자 우대 (이직 전과 5범 환영)', '사회부적응자 우대 (단톡방 읽씹 상습범)', '정신줄 놓고 일하는 분 우대'],
    translations: [
      { ad: '자율적인 업무 환경', real: '아무도 안 알려줍니다' },
      { ad: '성과에 따른 보상', real: '벌어온 만큼 나눠요 (회사 먼저)' },
      { ad: '즉시 전력감 우대', real: '내일부터 혼자 다 하세요' },
    ],
    closing: '눈치껏',
  },
  {
    id: 'tech',
    title: '기술직',
    tag: '쓸데없음',
    color: '#2bb673',
    ink: '#15803d',
    frames: frames('tech', ['엑셀 셀 병합 예술', '복사기 청진 진료', '바쁜 척 타이핑', '컵라면 3분 신공']),
    salary: '기술 사용료 0원',
    hours: '기술 쓸 일이 생길 때까지',
    perk: '주 1회 기술 자랑 시간',
    tabLabel: '☎ 기술-3333',
    duties: ['엑셀 셀 병합을 예술로 승화', '복사기 종이 걸림 진찰', '바쁜 척 타이핑', '컵라면 3분 오차 0초'],
    requires: ['아무도 안 물어본 기술 3개 이상', '쓸데없는 진지함'],
    prefers: ['사무실 와이파이 비번 암기자', '리모컨 건전지 돌려 끼우기 장인', '전과자 우대 (서버 날려 먹은 전과 인정)', '사회부적응자 우대 (사람보다 기계가 편한 분)', '정신줄 놓고 디버깅하는 분 우대'],
    translations: [
      { ad: '전문 기술 보유자 우대', real: '쓸 데는 없습니다' },
      { ad: '기술 중심 조직', real: '프린터가 자주 고장 납니다' },
      { ad: '장인 정신', real: '셀 병합에 3시간 씁니다' },
    ],
    skills: [
      { name: '엑셀 셀 병합', level: 98 },
      { name: '복사기 진찰', level: 91 },
      { name: '바쁜 척 타이핑', level: 100 },
      { name: '컵라면 3분 감각', level: 95 },
      { name: '실제 업무 기술', level: 7 },
    ],
    closing: '기술이 쓸모 있어질 때 (영원히 상시)',
  },
  {
    id: 'girlfriend',
    title: '여자친구',
    tag: '365일 상시',
    color: '#ff6f9f',
    ink: '#db2777',
    frames: frames('girlfriend', ['장미 한 송이 준비 완료', '면접 전 꽃단장', '합격 도장 대기 중', '서류 전형 준비 완료']),
    salary: '사랑으로 지급 (전액)',
    hours: '평생 (협의 가능)',
    perk: '컵라면 반 개 나눔',
    tabLabel: '☎ 사랑-0214',
    duties: ['그뚠이 이야기 들어주기', '야근 끝나면 같이 컵라면', '가끔 웃어주기'],
    requires: ['「그뚠이 연애법」 전 33조 준수 (지원 창구에서 확인)', '그뚠이를 귀엽게 볼 수 있는 시력', '코 고는 소리 내성'],
    prefers: ['라면 물 조절 장인', '아재개그 리액션 장인'],
    translations: [],
    closing: '없음 (상시 급구)',
  },
];

export type GirlfriendAnswer = 'pretty' | 'plain';

export const GIRLFRIEND_ANSWERS: { id: GirlfriendAnswer; label: string }[] = [
  { id: 'pretty', label: '네, 이쁩니다 😎' },
  { id: 'plain', label: '아니요, 안 이쁩니다' },
];

/** '안 이쁩니다' 지원자 서류 전형 20종 (실제로 받지 않음) */
export const GIRLFRIEND_DOCUMENTS = [
  { id: 'asset', name: '재산증명서', note: '재산세 과세증명서 · 그뚠이 재산보다 많으면 우대' },
  { id: 'income', name: '소득금액증명원', note: '최근 3년분 · 홈택스 출력본만 인정' },
  { id: 'jongbu', name: '종합부동산세 납부내역서', note: '납부 이력이 없으면 감점 (그뚠이도 없음)' },
  { id: 'bank', name: '최근 6개월 통장 거래내역서', note: '배달앱 지출 내역 포함, 형광펜 표시 금지' },
  { id: 'guarantor', name: '연대보증인 2인', note: '보증인 재산증명서 첨부 · 그뚠이 어머니는 보증인 불가' },
  { id: 'credit', name: '신용점수 확인서', note: '900점 이상 · 그뚠이 점수는 묻지 말 것' },
  { id: 'registry', name: '부동산 등기부등본', note: '전세여도 제출 · 고시원은 사진으로 대체' },
  { id: 'car', name: '자동차 등록증', note: '경차도 인정 (마음은 외제차)' },
  { id: 'employ', name: '재직증명서 + 4대보험 가입내역', note: '그뚠상사 재직 경력은 인정 불가' },
  { id: 'seal', name: '인감증명서', note: '본인 발급분 · 대리 발급 시 서류 1종 추가' },
  { id: 'family', name: '가족관계증명서', note: '상세 발급 · 형제자매 MBTI 별지 첨부' },
  { id: 'parents', name: '양가 부모님 동의서', note: '인감 날인 · 영상 통화 인증 별도' },
  { id: 'school', name: '졸업증명서 및 성적증명서', note: '초등학교 체육 성적까지' },
  { id: 'snore', name: '코골이 감수 서약서', note: '그뚠이 코골이 90dB 이상 감수' },
  { id: 'joke', name: '아재개그 웃음 반응 확인서', note: '하루 3회 이상 · 억지 웃음 판별 테스트 포함' },
  { id: 'ramen', name: '라면 물 조절 실기 영상', note: '오차 ±10ml 이내 · 계량컵 사용 금지' },
  { id: 'ex', name: '전 연인 연락 차단 확약서', note: '공증 필수 · 생일 축하 문자 포함 차단' },
  { id: 'dutch', name: '데이트 비용 반반 약정서', note: '컵라면 포함 · 국물은 반드시 반반' },
  { id: 'essay', name: '그뚠이 칭찬 자기소개서', note: '손글씨 A4 10장 · 궁서체 · 맞춤법 틀리면 재제출' },
  { id: 'mother', name: '그뚠이 어머니 면접 통과 확인서', note: '최종 관문 · 김치 맛 평가 포함' },
] as const;

export const SALARY_REELS = [
  ['₩0', '열정', '₩10', '박수 👏', '추후 협의', '₩3,000,000*'],
  ['칭찬 스티커', '없음', '어깨 토닥', '사장님 셀카', '스팸 1캔', '성과급*'],
  ['맹물 무제한', '효자손', '계단 헬스장', '책상 밑 낮잠', '퇴근 버튼', '뿅망치 1대'],
] as const;

export const WELFARE_ITEMS = [
  { name: '무제한 맹물 정수기', note: '물맛이 좋습니다 (수돗물)', rarity: 'N', icon: '🚰' },
  { name: '사내 헬스장 (계단 5층)', note: '엘리베이터 없음이 곧 복지', rarity: 'N', icon: '🏋️' },
  { name: '책상 밑 낮잠 캡슐', note: '무릎을 접으면 들어갑니다', rarity: 'R', icon: '😴' },
  { name: '효자손 1인 1개', note: '등은 스스로 긁습니다', rarity: 'N', icon: '🪮' },
  { name: '사장님 생일 축하 노래', note: '육성 · 앙코르 불가', rarity: 'R', icon: '🎤' },
  { name: '퇴근 버튼', note: '장식용입니다', rarity: 'SSR', icon: '🔴' },
  { name: '법인카드 구경권', note: '만지지는 마세요', rarity: 'SR', icon: '💳' },
  { name: '형광등 야간 조명', note: '24시간 무료 제공', rarity: 'N', icon: '💡' },
  { name: '칭찬 스티커 10장', note: '10장 모으면 칭찬 1회', rarity: 'R', icon: '⭐' },
  { name: '욕 면제권 1회', note: '뿅망치는 별도', rarity: 'SR', icon: '🙊' },
  { name: '월요일 아침 단체 체조', note: '참여는 자율 (전원 자율 참여)', rarity: 'N', icon: '🤸' },
  { name: '진짜 정시 퇴근 1회권', note: '전설 속의 복지', rarity: 'SSR', icon: '🏃' },
] as const;

export type RouletteEndId = 'labor' | 'quit' | 'executive';

export interface RouletteEnd {
  id: RouletteEndId;
  label: string;
  short: string;
  emoji: string;
  weight: number;
  image: string;
  title: string;
  text: string;
  tone: string;
  toneAlt: string;
}

/** 커리어 룰렛 결과 — 퇴사 80% · 노동청 10% · 임원 10% */
export const ROULETTE_ENDS: RouletteEnd[] = [
  {
    id: 'quit',
    label: '퇴사 🚪',
    short: '퇴사',
    emoji: '🚪',
    weight: 80,
    image: img('ending-intern'),
    title: '회전문 타고… 퇴사!',
    text: '버티고 버티다 회전문 밖으로 튕겨 나갔습니다. 그래도 이력서에 경력 한 줄은 남았습니다 (고급 경험).',
    tone: '#26a5c9',
    toneAlt: '#1d89a8',
  },
  {
    id: 'labor',
    label: '노동청 📮',
    short: '노동청',
    emoji: '📮',
    weight: 10,
    image: img('ending-labor'),
    title: '안되면… 노동청!',
    text: '그뚠이도 이해합니다. 월급이 밀리면 참지 말고 고용노동부 고객상담센터 1350에 물어보세요.',
    tone: '#e23b3b',
    toneAlt: '#c42e2e',
  },
  {
    id: 'executive',
    label: '임원 🎉',
    short: '임원',
    emoji: '🎉',
    weight: 10,
    image: img('ending-exec'),
    title: '잘되면… 임원!',
    text: '10%를 뚫었습니다! 회사가 잘됐다는 가정 하에 축하드립니다. 가죽 의자는 내일 지급(예정)입니다.',
    tone: '#f2b33d',
    toneAlt: '#d99a22',
  },
];

/** 룰렛 10칸 — 칸 수가 곧 확률(퇴사 8칸 · 노동청 1칸 · 임원 1칸) */
export const ROULETTE_SLICES: RouletteEndId[] = ['quit', 'quit', 'labor', 'quit', 'quit', 'quit', 'executive', 'quit', 'quit', 'quit'];

export const PLEDGES = [
  '월급이 “있을 수도, 없을 수도” 있다는 걸 이해했습니다.',
  '잡일 · 기타 · 기타 등등도 열정으로 하겠습니다.',
  '뿅망치 피드백에도 웃을 수 있습니다.',
  '경력직이라면 알아서, 눈치껏 하겠습니다.',
  '잘되면 임원, 안되면… 1350 번호를 저장했습니다.',
] as const;

export const TICKER_LINES = [
  '🚨 그뚠상사 대규모 상시 채용',
  '신입 · 경력 · 기술직 · 여자친구',
  '신입: 열정 필수 · 월급은 있을 수도 없을 수도',
  '경력: 알아서 벌어서 회사랑 반반',
  '기술직: 쓸데없는 기술 우대',
  '💘 여자친구: 이쁘면 즉시 합격',
  '⚖️ 여자친구 자격: 그뚠이 연애법 전 7장 33조',
  '잘되면 임원 · 안되면 1350',
] as const;

export interface LoveLawArticle {
  no: number;
  title: string;
  text: string;
}

export interface LoveLawChapter {
  id: string;
  label: string;
  title: string;
  articles: LoveLawArticle[];
}

const law = (start: number, rows: [string, string][]) =>
  rows.map(([title, text], index) => ({ no: start + index, title, text }));

export const LOVE_LAW: LoveLawChapter[] = [
  {
    id: 'trial',
    label: '제1장',
    title: '공정한 재판을 받을 권리',
    articles: law(1, [
      ['병합 심리 금지', '다퉜을 때 과거 사건 38건을 병합하지 않고 오늘 사건만 단독 심리하는 여자'],
      ['유죄 추정 금지', '답장이 늦었다고 유죄로 추정하지 않고 바빴을 가능성도 인정해주는 여자'],
      ['알리바이 제출권', '“여자랑 있었지?”라고 기소부터 하지 않고 최소한 알리바이 제출 기회는 주는 여자'],
      ['영장주의', '내 휴대폰을 압수수색하기 전에 영장부터 보여주는 여자'],
      ['과실 검토', '내가 말실수했을 때 고의가 아니라 과실일 가능성도 검토해주는 여자'],
      ['별건 수사 금지', '싸우는 도중 갑자기 전 여자친구 사건을 별건으로 수사하지 않는 여자'],
      ['증거재판주의', 'SNS ‘좋아요’ 하나만으로 불륜을 확정하지 않고 추가 증거를 확인하는 여자'],
      ['피고인 진술권', '친구의 목격담만 믿고 판결하지 않고 피고인인 내 진술도 한 번은 들어주는 여자'],
    ]),
  },
  {
    id: 'mercy',
    label: '제2장',
    title: '정상참작',
    articles: law(9, [
      ['초범 참작', '다른 여자에게 잠시 한눈을 팔아도 초범임을 참작해주는 여자'],
      ['정상참작 사유 검토', '같은 잘못을 다시 했을 때도 바로 최고형을 선고하지 않고 정상참작 사유를 살펴보는 여자'],
    ]),
  },
  {
    id: 'statement',
    label: '제3장',
    title: '진술의 일관성과 불구속 수사',
    articles: law(11, [
      ['진술 번복 금지', '“아무거나 먹자”라고 진술해놓고 내가 고른 메뉴를 두고 진술을 번복하지 않는 여자'],
      ['불구속 수사 원칙', '게임 중 연락이 늦어도 도주 우려가 없으면 불구속 상태로 수사를 진행하는 여자'],
    ]),
  },
  {
    id: 'cost',
    label: '제4장',
    title: '공동책임 원칙',
    articles: law(13, [
      ['공동 부담', '데이트 비용을 매번 남자에게 부과하지 않고 공동책임 원칙을 적용하는 여자'],
      ['재판부 감동 조항', '내 카드로 밥을 사려다가 자기 카드로 결제해 재판부를 감동시키는 여자'],
    ]),
  },
  {
    id: 'settle',
    label: '제5장',
    title: '비공개 조정과 화해',
    articles: law(15, [
      ['비공개 조정', '싸웠다고 SNS에 사건 기록을 공개하지 않고 비공개 조정 절차로 해결하는 여자'],
      ['당사자 합의 우선', '친구들에게 사건을 실시간 중계하지 않고 당사자 간 합의를 우선하는 여자'],
      ['방어권 보장', '화가 났다고 연락을 끊어 피고인의 방어권을 박탈하지 않는 여자'],
      ['자백 감경', '내가 잘못을 인정하고 사과하면 자백과 반성을 양형에 충분히 반영하는 여자'],
      ['공소 취소', '진심 어린 사과와 재발 방지 대책을 제출하면 공소를 취소해주는 여자'],
      ['조정 우선', '싸움에서 이겼더라도 관계 회복을 위해 판결보다 조정을 선택하는 여자'],
    ]),
  },
  {
    id: 'debt',
    label: '제6장',
    title: '채권 · 채무와 무죄추정',
    articles: law(21, [
      ['상환 유예', '내가 힘들 때 채무불이행자로 취급하지 않고 상환 기간을 연장해주는 여자'],
      ['애정 압류 금지', '돈이 없을 때 사랑까지 압류하지 않고 최소한의 애정은 압류금지채권으로 남겨주는 여자'],
      ['소급 청구 금지', '헤어질 때 선물과 데이트 비용 전부를 소급해 부당이득반환 청구하지 않는 여자'],
      ['연대책임 배제', '모든 남자의 잘못을 내게 연대책임으로 청구하지 않는 여자'],
      ['무죄추정의 원칙', '남자친구는 유죄라는 사회적 통념보다 무죄추정의 원칙을 지켜주는 여자'],
      ['변론 종결', '최종 판결을 내리기 전에 서로의 주장을 듣고 변론을 종결하는 여자'],
    ]),
  },
  {
    id: 'life',
    label: '제7장',
    title: '생활 밀착 조항',
    articles: law(27, [
      ['공개석상 편들기', '내가 실수했을 때 사람들 앞에서는 편을 들어주고 둘이 있을 때 혼내는 여자'],
      ['직접 대화 원칙', '싸운 다음 SNS 상태를 바꾸지 않고 직접 대화하는 여자'],
      ['“아무거나” 이행', '“아무거나”라고 말한 뒤 진짜 아무거나 잘 먹는 여자'],
      ['지갑 페이크', '계산한다고 지갑 달래 놓고 자기 카드 긁는 여자'],
      ['판 단위 연락', '게임 중일 때 전화해서 “당장 나와”가 아니라 “이번 판 이기고 연락해”라고 하는 여자'],
      ['동행 의무', '내가 성공해서 좋은 게 옆에 있는 여자가 아니라, 힘들 때도 혼자가 아니게 해주는 여자'],
      ['잔여 시간 확인', '게임 중에 전화해서 “게임이 중요해, 내가 중요해?”가 아니라 “이번 판 몇 분 남았어?”라고 묻는 여자'],
    ]),
  },
];

export const LOVE_LAW_TOTAL = LOVE_LAW.reduce((sum, chapter) => sum + chapter.articles.length, 0);

export const LOVE_LAW_EPILOGUE = [
  '잘나가는 남자의 옆에 서고 싶은 여자가 아니라,',
  '남자가 다시 잘나갈 때까지 옆에서 같이 걸어주는 여자',
] as const;

/* ── 직무별 채용 전 각서 (여자친구 = 그뚠이 연애법) ── */
export interface JobCovenant {
  jobId: GddooniJobId;
  kicker: string;
  title: string;
  chapters: LoveLawChapter[];
  epilogueTitle: string;
  epilogue: readonly string[];
  sign: string;
  stampOn: string;
  stampOff: string;
  allLabel: string;
  resetLabel: string;
  scoreLabel: string;
  hint: string;
  verdicts: { all: string; half: string; some: string; none: string };
  accent: string;
  soft: string;
  gavel: string;
}

export const JOB_COVENANTS: Record<GddooniJobId, JobCovenant> = {
  rookie: {
    jobId: 'rookie',
    kicker: '채용 전 각서 · 신입직',
    title: '신입 열정 각서',
    chapters: [
      {
        id: 'commute',
        label: '제1장',
        title: '출근의 자세',
        articles: law(1, [
          ['출근 시각', '출근은 9시지만, 사장님 기분은 8시 50분부터 시작된다는 사실을 인정한다'],
          ['인사 의무', '엘리베이터 없는 5층 계단을 오르면서도 웃으며 인사한다'],
          ['믹스커피 원칙', '믹스커피 물 조절은 신입의 고유 권한이자 무거운 책임이다'],
          ['막내 조항', '회식 메뉴를 고를 수는 있으나 최종 결정권은 없음을 이해한다'],
        ]),
      },
      {
        id: 'chores',
        label: '제2장',
        title: '잡무의 범위',
        articles: law(5, [
          ['기타 등등', '업무 분장표의 “기타 등등”에 우주의 모든 일이 포함될 수 있음을 이해한다'],
          ['프린터 조항', '프린터 종이 걸림은 전공과 무관하게 신입이 먼저 출동한다'],
          ['택배 외교', '택배 기사님과 사무실에서 가장 먼저 친해진다'],
          ['화분 관리', '사무실 화분이 시들면 1차 관리 책임은 신입에게 있다'],
        ]),
      },
      {
        id: 'growth',
        label: '제3장',
        title: '성장과 보상',
        articles: law(9, [
          ['열정·월급 분리', '열정은 마음껏 내되, 월급은 법대로 받는다 (이건 진짜)'],
          ['칭찬 스티커', '칭찬 스티커 10장을 모으면 칭찬 1회와 교환할 수 있다'],
          ['질문 보장', '모르는 건 모른다고 말하고, 그뚠이는 화내지 않고 알려 준다'],
          ['퇴근 버튼', '퇴근 버튼은 장식이 아니며, 누르면 실제로 퇴근한다'],
        ]),
      },
    ],
    epilogueTitle: '부칙 제1조 (신입을 대하는 법)',
    epilogue: ['신입은 막내가 아니라, 처음 온 동료입니다.', '모르는 건 물어보세요. 그뚠이도 다 처음이었습니다.', '열정은 감사히 받고, 월급과 근로조건은 법대로 지킵니다.'],
    sign: '— 그뚠이, 신입 시절 프린터와 싸워 본 사장',
    stampOn: '서약',
    stampOff: '검토',
    allLabel: '전 조항 서약 (열정 풀충전)',
    resetLabel: '다시 읽기',
    scoreLabel: '서약한 조항',
    hint: '조항을 누르면 “서약” 도장이 찍힙니다. 전 조항 서약 시 열정 인증.',
    verdicts: { all: '열정 인증 완료! 믹스커피 타러 가시죠 ☕', half: '열정 충전 중 — 거의 다 왔어요', some: '각서 검토 중…', none: '서명 대기 중' },
    accent: '#ea580c',
    soft: '#ffedd5',
    gavel: '☕',
  },
  career: {
    jobId: 'career',
    kicker: '채용 전 각서 · 경력직',
    title: '경력 눈치 서약서',
    chapters: [
      {
        id: 'sense',
        label: '제1장',
        title: '“알아서” 조항',
        articles: law(1, [
          ['“알아서”의 해석', '“알아서 해”의 뜻을 사장님보다 먼저 알아서 해석한다'],
          ['표정 판독', '사장님 표정만 보고 결재 여부를 85% 확률로 맞힌다'],
          ['회의 요약', '1시간 회의를 세 줄로 요약하고, 네 번째 줄은 쓰지 않는다'],
          ['반반 원칙', '벌어 온 매출은 회사와 반반, 단 회사가 큰 반임을 인지한다'],
        ]),
      },
      {
        id: 'dignity',
        label: '제2장',
        title: '경력의 품격',
        articles: law(5, [
          ['라떼 제한', '“나 때는 말이야”는 하루 1회로 제한한다'],
          ['후배 보호', '신입이 프린터와 싸울 때 모른 척하지 않는다'],
          ['전 직장 언급', '전 직장 자랑은 커피 한 잔이 식기 전까지만 허용된다'],
          ['무음 단축키', '단축키를 쓸 때 소리를 내지 않는다 (탁탁탁 금지)'],
        ]),
      },
      {
        id: 'stay',
        label: '제3장',
        title: '오래 가는 사이',
        articles: law(9, [
          ['헤드헌터 대응', '헤드헌터 전화는 최소한 그뚠이 앞에서는 받지 않는다'],
          ['연봉 협상', '연봉 협상 중 사장님이 울면 3초간 기다려 준다'],
          ['경력 상호 존중', '그뚠상사는 당신의 경력을 존중하고, 당신은 그뚠이의 (짧은) 경력도 존중한다'],
          ['계약서 우선', '모든 “알아서”는 계약서에 적은 만큼만 알아서 한다 (이건 진짜)'],
        ]),
      },
    ],
    epilogueTitle: '부칙 제1조 (경력을 대하는 법)',
    epilogue: ['당신의 경력은 우리가 아직 못 가 본 길입니다.', '“알아서 해” 대신, 같이 정하고 믿고 맡기겠습니다.', '약속은 말보다 계약서에 먼저 적겠습니다.'],
    sign: '— 그뚠이, 눈치 경력 40년 차 사장',
    stampOn: '눈치',
    stampOff: '검토',
    allLabel: '전 조항 서약 (눈치 만렙)',
    resetLabel: '다시 읽기',
    scoreLabel: '서약한 조항',
    hint: '조항을 누르면 “눈치” 도장이 찍힙니다. 전 조항 서약 시 눈치 만렙 인증.',
    verdicts: { all: '눈치 만렙 인증! 말 안 해도 다 아시는 분 🫡', half: '눈치 상위 50% — 계속 판독 중', some: '서약서 검토 중…', none: '서명 대기 중' },
    accent: '#4f46e5',
    soft: '#e0e7ff',
    gavel: '🫡',
  },
  tech: {
    jobId: 'tech',
    kicker: '채용 전 각서 · 기술직',
    title: '쓸데없는 기술 각서',
    chapters: [
      {
        id: 'gear',
        label: '제1장',
        title: '장비 사용 수칙',
        articles: law(1, [
          ['복사기 우선 출동', '복사기가 고장 나면 기술직이 먼저 불려 감을 인정한다'],
          ['껐다 켜기 원칙', '모든 문제는 껐다 켜기로 1차 해결을 시도한다'],
          ['와이파이 책임', '와이파이가 느리면 일단 공유기 앞에 가서 서 있는다'],
          ['케이블 탐험', '책상 밑 케이블 정글을 1년에 한 번은 탐험한다'],
        ]),
      },
      {
        id: 'level',
        label: '제2장',
        title: '기술 레벨',
        articles: law(5, [
          ['쓸데없는 기술 우대', '엑셀로 게임 만들기 같은 쓸데없는 기술을 숨기지 않는다'],
          ['사장님 IT 지원', '사장님 휴대폰 글씨 크기 조절은 기술직의 숙명이다'],
          ['금요일 배포 금지', '금요일 오후 6시에는 배포하지 않는다 (절대)'],
          ['백업 의무', '백업 없는 자신감은 자신감이 아니라 도박임을 인정한다'],
        ]),
      },
      {
        id: 'respect',
        label: '제3장',
        title: '상호 존중',
        articles: law(9, [
          ['일정 설명권', '“그거 금방 되죠?”에 화내지 않고 일정을 차분히 설명한다'],
          ['“금방” 제한', '그뚠이는 “금방 되죠?”를 하루 1회 이하로만 묻는다'],
          ['AI 공존', 'AI가 코드를 짜도 리뷰는 사람이 한다'],
          ['안전 우선', '전기·사다리 작업은 안전장비 먼저, 장비 값은 회사가 낸다 (이건 진짜)'],
        ]),
      },
    ],
    epilogueTitle: '부칙 제1조 (기술을 대하는 법)',
    epilogue: ['쓸데없어 보이는 기술이 언젠가 회사를 살립니다.', '“금방 되죠?” 대신 “얼마나 걸려요?”라고 묻겠습니다.', '장비와 안전에는 아끼지 않겠습니다.'],
    sign: '— 그뚠이, 공유기 껐다 켜기 1급 사장',
    stampOn: '장착',
    stampOff: '점검',
    allLabel: '전 조항 장착 (풀옵션)',
    resetLabel: '재부팅',
    scoreLabel: '장착한 조항',
    hint: '조항을 누르면 “장착” 도장이 찍힙니다. 전 조항 장착 시 풀옵션 인증.',
    verdicts: { all: '풀옵션 장착 완료! 공유기가 당신을 기다립니다 🔧', half: '부팅 중… 50% 이상 로딩', some: '각서 점검 중…', none: '전원 대기 중' },
    accent: '#15803d',
    soft: '#dcfce7',
    gavel: '🔧',
  },
  girlfriend: {
    jobId: 'girlfriend',
    kicker: '자격 요건 · 상세',
    title: '그뚠이 연애법',
    chapters: LOVE_LAW,
    epilogueTitle: '부칙 제1조 (이 법의 목적)',
    epilogue: LOVE_LAW_EPILOGUE,
    sign: '— 그뚠이, 여자친구 상시 급구 중',
    stampOn: '해당',
    stampOff: '심리',
    allLabel: '전 조항 해당 (자백)',
    resetLabel: '다시 심리',
    scoreLabel: '해당 조항',
    hint: '조항을 누르면 “해당” 도장이 찍힙니다. 전 조항 해당 시 즉시 합격.',
    verdicts: { all: '만장일치 합격! 그뚠이가 무릎을 꿇었습니다 💍', half: '유력 후보 — 계속 심리 중', some: '심리 진행 중…', none: '개정 대기 중' },
    accent: '#db2777',
    soft: '#fde7ef',
    gavel: '🔨',
  },
};
