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
    duties: ['한강에서 라면 나눠 먹기', '그뚠이가 꽃다발 뒤에 숨으면 찾아주기'],
    requires: ['그뚠이의 칼퇴 연습 응원하기', '데이트에 업무 얘기 꺼낸 그뚠이에게 벌점 주기'],
    prefers: ['그뚠이의 아재개그를 멈출 용기'],
    translations: [],
    closing: '없음 (상시 급구)',
  },
];
