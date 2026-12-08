export type GddooniJobId = 'rookie' | 'career' | 'tech' | 'girlfriend';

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
    prefers: ['“네!”를 3초 안에 하는 분', '기타 등등에 강한 분'],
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
    prefers: ['영업 · 개발 · 디자인 · 회계 동시 가능자', '퇴근할 때 알아서 불 끄는 분'],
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
    prefers: ['사무실 와이파이 비번 암기자', '리모컨 건전지 돌려 끼우기 장인'],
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
    requires: ['「그뚠이 연애법」 전 33조 준수 (아래 참조)', '그뚠이를 귀엽게 볼 수 있는 시력', '코 고는 소리 내성'],
    prefers: ['라면 물 조절 장인', '아재개그 리액션 장인'],
    translations: [],
    closing: '없음 (상시 급구)',
  },
];

export type GirlfriendAnswer = 'pretty' | 'normal' | 'heart';

export const GIRLFRIEND_ANSWERS: { id: GirlfriendAnswer; label: string }[] = [
  { id: 'pretty', label: '네, 이쁩니다 😎' },
  { id: 'normal', label: '음… 보통?' },
  { id: 'heart', label: '마음이 이쁩니다' },
];

export const GIRLFRIEND_DOCUMENTS = [
  { id: 'asset', name: '재산 증빙서류', note: '통장 사본 3개월분 (그뚠이 통장보다 많으면 우대)' },
  { id: 'guarantor', name: '연대 보증인 2인', note: '그뚠이 어머니는 보증인 불가' },
  { id: 'pledge', name: '각서', note: '컵라면 국물은 반드시 반반' },
  { id: 'snore', name: '코골이 감수 서약서', note: '그뚠이 코골이 90dB 이상 감수' },
  { id: 'parents', name: '부모님 동의서', note: '양가 모두, 인감 날인' },
  { id: 'essay', name: '자기소개서', note: '주제: 그뚠이 칭찬 1,000자 이상' },
] as const;

export const HEART_DOCUMENTS = ['pledge', 'snore', 'essay'] as const;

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

export type LadderEndId = 'executive' | 'labor' | 'intern';

export const LADDER_STARTS = ['신입 그뚠이', '경력 그뚠이', '기술 그뚠이'] as const;

export const LADDER_ENDS: { id: LadderEndId; label: string; image: string; title: string; text: string; tone: string }[] = [
  {
    id: 'executive',
    label: '임원 🎉',
    image: img('ending-exec'),
    title: '잘되면… 임원!',
    text: '회사가 잘됐다는 가정 하에 축하드립니다. 가죽 의자는 내일 지급(예정)입니다.',
    tone: '#c8a14a',
  },
  {
    id: 'labor',
    label: '노동청 📮',
    image: img('ending-labor'),
    title: '안되면… 노동청!',
    text: '그뚠이도 이해합니다. 월급이 밀리면 참지 말고 고용노동부 고객상담센터 1350에 물어보세요.',
    tone: '#e23b3b',
  },
  {
    id: 'intern',
    label: '원점 🌀',
    image: img('ending-intern'),
    title: '돌고 돌아 다시 신입!',
    text: '회전문 한 바퀴 더. 경험은 쌓였습니다 (고급 경험).',
    tone: '#26a5c9',
  },
];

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
