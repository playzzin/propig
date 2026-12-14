import type { GlobalIntroPose } from './CompanyGlobalStoryStage';

type Point = readonly [x: number, y: number];

type Scene = {
  pose: GlobalIntroPose;
  title: string;
  description: string;
  reaction: string;
};

export type IntroRegion = Scene & {
  id: string;
  label: string;
  shortLabel?: string;
  labelOffset?: Point;
  /** 라벨을 핀의 어느 쪽에 붙일지. 비우면 labelOffset 의 방향을 따른다. */
  labelSide?: 'start' | 'end';
  color: string;
  point: Point;
};

export type IntroDestination = IntroRegion & { bend: Point };

export type IntroMapScope = 'korea' | 'world';

export type IntroSea = { label: string; point: Point };
/** 도시 불빛: [x, y, 불이 켜지는 권역 순번(0이면 처음부터 켜짐)] */
export type IntroLight = readonly [x: number, y: number, owner?: number];

type IntroMap = {
  caption: string;
  file: string;
  origin: IntroRegion;
  destinations: IntroDestination[];
  seas: readonly IntroSea[];
  lights: readonly IntroLight[];
};

const seoul: IntroRegion = {
  id: 'seoul', label: '서울', color: '#ffda84', point: [406, 109], labelOffset: [-10, -30], pose: 'seoul',
  title: '서울에서 첫 주문이 들어왔습니다.',
  description: '작은 작업실에서 만든 화면이 처음으로 방 밖에서 켜집니다. 그뚠이는 플러그를 꽂고 다음 주문을 기다립니다.',
  reaction: '진짜 주문 맞죠?',
};

const koreaDestinations: IntroDestination[] = [
  {
    id: 'metro', label: '경기·인천', color: '#88e5ff', point: [348, 119], bend: [386, 80], labelOffset: [-19, 9], pose: 'build',
    title: '한 화면으로 두 곳을 잇습니다.',
    description: '웹과 앱에서 현장 기록과 고객 문의를 함께 확인합니다.',
    reaction: '탭 하나 덜 열었다!',
  },
  {
    id: 'gangwon', label: '강원', color: '#aaf2c4', point: [486, 88], bend: [439, 34], labelOffset: [19, -15], pose: 'connect',
    title: '산 너머에서도 딸깍!',
    description: '현장 센서의 신호를 받아 작업 화면에 표시합니다.',
    reaction: '여기서도 잡힌다!',
  },
  {
    id: 'chungcheong', label: '충청', color: '#e6c9ff', point: [467, 196], bend: [476, 137], labelOffset: [19, 9], pose: 'growth',
    title: '수기로 하던 일을 화면에.',
    description: '작업일지와 배치 현황을 모아 같은 기록을 함께 봅니다.',
    reaction: '서류는 한 묶음만!',
  },
  {
    id: 'gyeongsang', label: '경상', color: '#ffc294', point: [603, 263], bend: [582, 104], labelOffset: [19, 5], pose: 'connect',
    title: '도구를 켜고 현장부터 확인합니다.',
    description: '현장 데이터와 운영 내역을 연결해 지금 필요한 조치를 찾습니다.',
    reaction: '현장 연결 완료!',
  },
  {
    id: 'jeolla', label: '전라', color: '#ffafd4', point: [476, 309], bend: [389, 236], labelOffset: [19, 9], pose: 'story',
    title: '일하는 이야기도 전해집니다.',
    description: '현장 개발에서 발견한 문제와 해결 과정을 알아보기 쉬운 콘텐츠로 만듭니다.',
    reaction: '이건 웹툰감이다!',
  },
  {
    id: 'jeju', label: '제주', color: '#a8bbff', point: [517, 427], bend: [371, 380], labelOffset: [19, 7], pose: 'seoul',
    title: '바다 건너 도착한 다음 주문.',
    description: '그뚠앱으로 웹·모바일·데스크톱에서 메모와 일정을 이어서 확인합니다.',
    reaction: '보낸 건 소포, 온 건 알림!',
  },
];

const worldOrigin: IntroRegion = {
  id: 'origin', label: '대한민국', color: '#ffdd88', point: [766, 200], labelOffset: [-4, -36], labelSide: 'start', pose: 'orbit',
  title: '대한민국에서 세계로.',
  description: 'SIMPLYPIG는 현장에서 발견한 불편을 웹·앱, 업무 도구, 콘텐츠로 해결합니다.',
  reaction: '지구 한 바퀴 가능?',
};

const asia: IntroDestination = {
  id: 'asia', label: '아시아', color: '#7af0ca', point: [720, 282], bend: [810, 282], labelOffset: [14, 34], pose: 'connect',
  title: '딸깍! 현장이 켜졌습니다.',
  description: 'IoT 센서가 모은 신호를 현장 화면에 연결해 작업 흐름을 한눈에 보여줍니다.',
  reaction: '신호 잡았다!',
};

const europe: IntroDestination = {
  id: 'europe', label: '유럽', color: '#dcbfff', point: [474, 151], bend: [660, 26], labelOffset: [-18, 8], pose: 'contract',
  title: '계약서는 꽃가루처럼!',
  description: '꿈속에서는 해외 시연도 대성공. 그뚠이는 한 손으로 악수하고 다른 손으로 계약서를 꽃가루처럼 뿌립니다.',
  reaction: '사인 한 번, 종이 여덟 장!',
};

const northAmerica: IntroDestination = {
  id: 'north-america', label: '북아메리카', shortLabel: '북미', color: '#8fe6ff', point: [185, 190], bend: [458, -83], labelOffset: [-18, 8], pose: 'cash',
  title: '정산 끝! 지폐는 상자로.',
  description: '꿈속 정산표의 숫자가 자꾸 늘어납니다. 그뚠이는 날아오는 지폐와 동전을 금빛 상자에 양팔로 쓸어 담습니다.',
  reaction: '한 장도 놓치면 안 돼!',
};

const worldDestinations: IntroDestination[] = [
  asia,
  europe,
  northAmerica,
  {
    id: 'south-america', label: '남아메리카', shortLabel: '남미', color: '#ffb8d4', point: [316, 330], bend: [526, 424], labelOffset: [-18, 8], pose: 'story',
    title: '브랜드 이야기, 지도 밖까지.',
    description: '복잡한 제품과 일하는 방식을 한 장면씩 쉽게 이해할 수 있게 만듭니다.',
    reaction: '다음 편도 있어요!',
  },
  {
    id: 'africa', label: '아프리카', color: '#ffbc8a', point: [541, 294], bend: [648, 294], labelOffset: [-18, 8], pose: 'build',
    title: '기록을 모으니 일이 보입니다.',
    description: '작업일지와 인력 현황을 ERP에 모아 현장과 사무실이 같은 기록을 봅니다.',
    reaction: '엑셀 창 하나 줄었다!',
  },
  {
    id: 'oceania', label: '오세아니아', color: '#adc5ff', point: [783, 375], bend: [895, 266], labelOffset: [-18, 8], pose: 'connect',
    title: '플러그 꽂고, 오늘 할 일 끝!',
    description: '그뚠앱 위젯으로 메모, 일정, 할 일을 웹·모바일·데스크톱에서 이어서 씁니다.',
    reaction: '이번엔 한 번에!',
  },
];

// 지도 좌표계(895.92 x 471.76) 기준. 전국 지도의 불빛은 광역시 경계의 중심과 주요 도시의 실제 위치를 지도에 맞춰 옮긴 값이다.
const koreaSeas: IntroSea[] = [
  { label: '서해', point: [300, 262] },
  { label: '동해', point: [716, 176] },
  { label: '남해', point: [628, 378] },
];

const koreaLights: IntroLight[] = [
  [389, 116, 1], [417, 131, 1],
  [446, 92, 2], [477, 131, 2], [528, 108, 2],
  [466, 177, 3],
  [553, 190, 4], [565, 238, 4], [611, 232, 4], [623, 265, 4], [589, 283, 4], [617, 289, 4],
  [467, 232, 5], [466, 277, 5], [445, 298, 5], [533, 310, 5],
];

// 세계 지도는 밀러 도법(적도 y=292.8). 주요 도시의 경위도를 같은 식으로 옮겼다.
const worldSeas: IntroSea[] = [
  { label: '태평양', point: [92, 286] },
  { label: '대서양', point: [338, 238] },
  { label: '인도양', point: [618, 340] },
];

const worldLights: IntroLight[] = [
  [796, 200], [738, 188], [750, 213], [698, 258], [714, 308], [640, 220], [629, 245], [586, 229],
  [520, 185], [542, 138], [448, 152], [439, 186], [526, 216], [456, 277], [518, 360],
  [264, 186], [230, 182], [154, 205], [142, 159], [201, 244], [264, 281], [256, 323], [332, 353], [303, 383],
  [824, 380], [736, 375], [883, 389],
];

export const introMaps: Record<IntroMapScope, IntroMap> = {
  korea: { caption: '서울에서 전국으로', file: 'korea-map.svg', origin: seoul, destinations: koreaDestinations, seas: koreaSeas, lights: koreaLights },
  world: { caption: '대한민국에서 세계로', file: 'world-map.svg', origin: worldOrigin, destinations: worldDestinations, seas: worldSeas, lights: worldLights },
};

const room: Scene = {
  pose: 'room', title: '시작은 방구석 책상 하나.',
  description: '식은 커피와 구겨진 서류 사이에 한국 지도를 펼칩니다. 그뚠이는 서울에 손가락을 올려놓고 이 작은 방에서 세계까지 가는 모습을 상상합니다.',
  reaction: '서울부터 가볼까?',
};

const nationwide: Scene = {
  pose: 'nationwide', title: '서울에서 딸깍! 전국이 켜집니다.',
  description: '꿈속의 첫 주문은 서울에서 시작합니다. 서울에 꽂은 플러그에서 경기·인천부터 제주까지 불빛이 번지고 주문 상자가 쌓입니다.',
  reaction: '책상이 먼저 꽉 찼다!',
};

const dream: Scene = {
  pose: 'dream', title: '지구를 안고, 의자째 출발!',
  description: '책상 위 한국 지도가 지구로 커집니다. 그뚠이는 떠오른 지구를 두 팔로 안고 바퀴 달린 의자째 세계로 날아오릅니다.',
  reaction: '이제 진짜 세계로!',
};

const wake: Scene = {
  pose: 'wake', title: '꿈은 세계로. 방은 그대로.',
  description: '책상에 엎드려 잠들었던 그뚠이가 눈을 뜹니다. 식은 커피 옆에는 아까 펼친 한국 지도와 노트가 그대로 있습니다. 그뚠이는 담배를 물고 길게 한숨을 내쉽니다.',
  reaction: '후우...',
};

export const introChapters = [
  { id: 'room', label: '방구석', scope: 'korea', region: seoul, scene: room, duration: 2250 },
  { id: 'korea', label: '전국', scope: 'korea', region: seoul, scene: nationwide, duration: 4950 },
  { id: 'world', label: '세계', scope: 'world', region: worldOrigin, scene: dream, duration: 3200 },
  { id: 'contract', label: '계약', scope: 'world', region: europe, scene: europe, duration: 2300 },
  { id: 'cash', label: '정산', scope: 'world', region: northAmerica, scene: northAmerica, duration: 2600 },
  { id: 'wake', label: '현실', scope: 'korea', region: seoul, scene: wake, duration: 4550 },
] as const;
