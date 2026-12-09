// 데스크테리어·IoT 쇼릴: 그뚠이가 자비스와 집 안팎에서 IoT 기기를 제어하는 다섯 편의 장면.
// 좌표(x, y)는 방 이미지(16:9) 기준 백분율이다.

export const IOT_SCENE_MS = 16_000;
export const iotSceneMs = (scene: { durationMs?: number }) => scene.durationMs ?? IOT_SCENE_MS;
const ROOM = '/images/corp/products/iot';

export const IOT_MEDIA = {
  rooms: {
    dayOpen: `${ROOM}/room-day.webp`,
    dayClosed: `${ROOM}/room-day-closed.webp`,
    nightRgb: `${ROOM}/room-night.webp`,
    nightWarm: `${ROOM}/room-night-warm.webp`,
    nightOff: `${ROOM}/room-night-off.webp`,
    nightOpen: `${ROOM}/room-night-open.webp`,
  },
  vacuum: `${ROOM}/robot-vacuum.webp`,
  recliner: {
    up: `${ROOM}/recliner-up.webp`,
    recline: `${ROOM}/recliner-recline.webp`,
    bed: `${ROOM}/recliner-bed.webp`,
    gddooni: `${ROOM}/recliner-gddooni.webp`,
    sleep: `${ROOM}/recliner-sleep.webp`,
  },
  projector: `${ROOM}/projector.webp`,
  cinema: `${ROOM}/cinema-movie.webp`,
  mom: { sneak: `${ROOM}/mom-sneak.webp`, shock: `${ROOM}/mom-shock.webp` },
  police: `${ROOM}/police-arrest.webp`,
  tv: { movie: `${ROOM}/tv-movie.webp`, game: `${ROOM}/tv-game.webp` },
  monitor: `${ROOM}/monitor-work.webp`,
  outside: { subway: `${ROOM}/outside-subway.webp`, beach: `${ROOM}/outside-beach.webp` },
  poses: {
    remote: `${ROOM}/gddooni-remote.webp`,
    shock: `${ROOM}/gddooni-shock.webp`,
    snack: `${ROOM}/gddooni-snack.webp`,
    sleep: `${ROOM}/gddooni-sleep.webp`,
    walk: `${ROOM}/gddooni-walk.webp`,
    dance: `${ROOM}/gddooni-dance.webp`,
    yawn: `${ROOM}/gddooni-yawn.webp`,
    sneak: `${ROOM}/gddooni-sneak.webp`,
    cold: `${ROOM}/gddooni-cold.webp`,
    hot: `${ROOM}/gddooni-hot.webp`,
    wave: `${ROOM}/gddooni-wave.webp`,
    type: `${ROOM}/gddooni-type.webp`,
  },
} as const;

export const IOT_PRELOAD: readonly string[] = [
  ...Object.values(IOT_MEDIA.rooms), IOT_MEDIA.vacuum, ...Object.values(IOT_MEDIA.recliner),
  ...Object.values(IOT_MEDIA.tv), IOT_MEDIA.monitor, ...Object.values(IOT_MEDIA.outside), ...Object.values(IOT_MEDIA.poses),
  IOT_MEDIA.projector, IOT_MEDIA.cinema, ...Object.values(IOT_MEDIA.mom), IOT_MEDIA.police,
];

// 'recliner'는 리클라이너에 누운 그뚠이 그림을 소파 자리에 보여 준다.
export type IotPose = keyof typeof IOT_MEDIA.poses | 'recliner';
export type IotDeviceId = 'light' | 'curtain' | 'ac' | 'heater' | 'vent' | 'purifier' | 'monitor' | 'desk' | 'speaker' | 'tv' | 'projector' | 'fridge' | 'vacuum' | 'recliner' | 'camera';
export type IotLight = 'off' | 'warm' | 'cool' | 'rgb' | 'party';
export type IotOutside = keyof typeof IOT_MEDIA.outside;

export type IotControls = {
  light: IotLight;
  brightness: number;
  curtain: boolean;
  ac: 'off' | 'cool' | 'heat';
  acTemp: number;
  heater: boolean;
  vent: boolean;
  purifier: boolean;
  monitor: boolean;
  desk: boolean;
  speaker: boolean;
  volume: number;
  tv: 'off' | 'movie' | 'game';
  projector: boolean;
  fridge: boolean;
  vacuum: boolean;
  recliner: 'up' | 'recline' | 'bed';
  camera: boolean;
};

export const IOT_DEFAULT_CONTROLS: IotControls = {
  light: 'warm', brightness: 70, curtain: true, ac: 'off', acTemp: 24, heater: false, vent: false, purifier: false,
  monitor: false, desk: false, speaker: false, volume: 40, tv: 'off', projector: false, fridge: false, vacuum: false, recliner: 'up', camera: false,
};

export type IotDevice = {
  id: IotDeviceId;
  label: string;
  short: string;
  // 방 안 표시 위치와, 그뚠이가 다가가 서는 자리
  x: number;
  y: number;
  stand: { x: number; y: number };
  power: number;
};

export const IOT_DEVICES: readonly IotDevice[] = [
  { id: 'light', label: '스마트 LED 조명', short: '조명', x: 54, y: 8, stand: { x: 50, y: 92 }, power: 0.06 },
  { id: 'curtain', label: '자동 커튼', short: '커튼', x: 31, y: 40, stand: { x: 47, y: 79 }, power: 0.01 },
  { id: 'ac', label: '에어컨 냉난방', short: '에어컨', x: 81.5, y: 19, stand: { x: 62, y: 84 }, power: 1.2 },
  { id: 'heater', label: '바닥 난방', short: '난방', x: 46, y: 74, stand: { x: 50, y: 92 }, power: 0.9 },
  { id: 'vent', label: '환기 시스템', short: '환기', x: 67, y: 19.5, stand: { x: 58, y: 83 }, power: 0.08 },
  { id: 'purifier', label: '공기청정기', short: '청정기', x: 67, y: 51, stand: { x: 62, y: 80 }, power: 0.05 },
  { id: 'monitor', label: 'PC·모니터 3대', short: 'PC', x: 15, y: 36, stand: { x: 31, y: 84 }, power: 0.45 },
  { id: 'desk', label: '스마트 데스크', short: '데스크', x: 22, y: 59, stand: { x: 29, y: 86 }, power: 0.1 },
  { id: 'speaker', label: '스피커', short: '사운드', x: 5.5, y: 51, stand: { x: 22, y: 90 }, power: 0.04 },
  { id: 'tv', label: '스마트 TV', short: 'TV', x: 81, y: 40, stand: { x: 60, y: 86 }, power: 0.15 },
  { id: 'projector', label: '빔프로젝터·스크린', short: '빔프로젝터', x: 73, y: 11, stand: { x: 60, y: 90 }, power: 0.25 },
  { id: 'fridge', label: '미니 냉장고', short: '냉장고', x: 88.4, y: 50, stand: { x: 68, y: 80 }, power: 0.12 },
  { id: 'vacuum', label: '로봇청소기', short: '청소기', x: 36.4, y: 67, stand: { x: 44, y: 90 }, power: 0.03 },
  { id: 'recliner', label: '전동 리클라이너', short: '리클라이너', x: 86, y: 70, stand: { x: 66, y: 93 }, power: 0.05 },
  { id: 'camera', label: '보안 카메라', short: '카메라', x: 96, y: 6, stand: { x: 64, y: 88 }, power: 0.01 },
];

// 효과를 얹을 방 안의 위치(방 이미지 기준 %)
export const IOT_SPOTS = {
  glass: { x: 33.8, y: 22.8, w: 29, h: 42.2 },
  monitors: [
    { x: 6.9, y: 38.4, w: 8.4, h: 16.2 },
    { x: 15.7, y: 40.2, w: 7, h: 14 },
    { x: 23.1, y: 42, w: 4.8, h: 12 },
  ],
  pc: { x: 10, y: 80 },
  tv: { x: 73.2, y: 28.2, w: 15.5, h: 23.4 },
  ac: { x: 81.5, y: 27 },
  vent: { x: 67, y: 19.5 },
  purifier: { x: 67, y: 52.5 },
  speaker: { x: 5.5, y: 55 },
  fridge: { x: 85.9, y: 52.4, w: 5.1, h: 18.4 },
  desk: { x: 20, y: 61 },
  camera: { x: 96, y: 6 },
  vacuum: { x: 36.4, y: 72 },
  recliner: { x: 72, y: 60, w: 30 },
  projector: { x: 73, y: 11 },
  screen: { x: 31, y: 19.5, w: 37, h: 42 },
} as const;

type Hud = { temp: number; hum: number; co2: number };
type Spot = { x: number; y: number };

export type IotBeat = {
  at: number;
  room?: 'day' | 'night';
  set?: Partial<IotControls>;
  notes?: Partial<Record<IotDeviceId, string | null>>;
  away?: boolean;
  outside?: IotOutside | null;
  pose?: IotPose;
  spot?: Spot;
  facing?: 'left' | 'right';
  focus?: { x: number; y: number; zoom?: number };
  clock?: string;
  gddooni?: string | null;
  jarvis?: string | null;
  alert?: string | null;
  packets?: readonly IotDeviceId[];
  hud?: Partial<Hud>;
  done?: number;
  vacuum?: 'dock' | 'clean' | 'bump' | 'detour';
  // 엄마 침입 소동
  mom?: 'sneak' | 'shock' | null;
  momSpot?: Spot;
  momSay?: string | null;
  police?: 'arrive' | 'leave' | null;
  policeSay?: string | null;
  siren?: boolean;
  alarm?: boolean;
  nightVision?: boolean;
};

export type IotScene = {
  id: string;
  label: string;
  mode: string;
  title: string;
  description: string;
  routine: readonly [string, string, string, string];
  heroSecond: number;
  durationMs?: number;
  start: IotControls;
  beats: readonly IotBeat[];
};

const CENTER = { x: 50, y: 92 };
const DESK = { x: 30, y: 85 };

export const IOT_SCENES: readonly IotScene[] = [
  {
    id: 'iot-morning', label: '출근 모드', mode: 'MORNING',
    title: '바닥 난방부터 책상까지, 침대에서 세 걸음 출근',
    description: '기상 알림 → 바닥 난방·커튼·조명 → 모니터·PC → 스마트 데스크 높이까지 한 번에 켜는 아침 루틴입니다.',
    routine: ['바닥 난방', '커튼·조명', '모니터·PC', '책상 높이'],
    heroSecond: 9,
    start: { ...IOT_DEFAULT_CONTROLS, light: 'off', curtain: false },
    beats: [
      { at: 0, room: 'night', pose: 'sleep', spot: { x: 58, y: 93 }, focus: { x: 56, y: 72, zoom: 1.12 }, clock: '07:30', hud: { temp: 19.4, hum: 52, co2: 1250 }, done: 0, vacuum: 'dock',
        jarvis: '07:30입니다. 그뚠이님, 기상 시간입니다.', gddooni: null, alert: null },
      { at: 2, gddooni: '5분만… 아니 50분만…' },
      { at: 4, room: 'day', set: { curtain: true, light: 'warm', heater: true }, focus: { x: 50, y: 48, zoom: 1.03 }, jarvis: '바닥 난방을 켜고 커튼을 엽니다.', gddooni: null,
        packets: ['heater', 'curtain', 'light'], hud: { temp: 21.6 }, done: 2 },
      { at: 6, pose: 'yawn', gddooni: '으아암~ 바닥이 뜨끈뜨끈하네…', jarvis: null, hud: { temp: 22.8 } },
      { at: 8, pose: 'walk', spot: DESK, facing: 'left', focus: { x: 26, y: 56, zoom: 1.1 }, gddooni: '책상까지 딱 세 걸음!', set: { monitor: true, speaker: true },
        jarvis: 'PC와 모니터를 켜고 오늘 일정을 브리핑합니다.', packets: ['monitor', 'speaker'], done: 3 },
      { at: 10, pose: 'type', gddooni: null, jarvis: '스탠딩 모드로 책상을 올립니다.', set: { desk: true }, notes: { desk: '72 → 118cm' }, packets: ['desk'] },
      { at: 12, pose: 'shock', alert: '책상 높이 140cm · 그뚠이 키 초과', gddooni: '자비스! 책상이 나보다 커!', jarvis: null, notes: { desk: '140cm ↑↑' } },
      { at: 14, pose: 'remote', alert: null, jarvis: '죄송합니다. 앉아서 일하시죠.', gddooni: '역시 출근은 앉아서 하는 거야.',
        set: { desk: false }, notes: { desk: '72cm 복귀' }, packets: ['desk'], hud: { temp: 23.4 }, done: 4 },
    ],
  },
  {
    id: 'iot-focus', label: '집중 모드', mode: 'FOCUS',
    title: '알림은 끄고, 공기는 맑게',
    description: '방해금지 → 5000K 조명 → 24°C 냉방 → 공기질 감지와 자동 환기까지 집중을 지키는 업무 루틴입니다.',
    routine: ['알림 차단', '5000K 조명', '24°C 냉방', '공기질 관리'],
    heroSecond: 10,
    start: { ...IOT_DEFAULT_CONTROLS, monitor: true },
    beats: [
      { at: 0, room: 'day', pose: 'hot', spot: CENTER, focus: { x: 44, y: 55, zoom: 1.05 }, clock: '13:00', hud: { temp: 28.6, hum: 58, co2: 820 }, done: 0, vacuum: 'dock',
        gddooni: '자비스, 방이 사우나야… 집중 모드!', jarvis: null, alert: null },
      { at: 2, set: { light: 'cool', speaker: true, volume: 20 }, notes: { speaker: '방해금지 · Lo-fi' }, jarvis: '알림을 차단하고 조명을 5000K로 맞춥니다.', gddooni: null,
        packets: ['light', 'speaker'], done: 1 },
      { at: 4, focus: { x: 72, y: 32, zoom: 1.08 }, set: { ac: 'cool', acTemp: 24, purifier: true }, jarvis: '실내 28.6°C. 냉방을 24°C로 켭니다.',
        packets: ['ac', 'purifier'], hud: { temp: 26.1 }, done: 2 },
      { at: 6, pose: 'remote', set: { curtain: false }, packets: ['curtain'], hud: { co2: 1040, temp: 24.8 }, jarvis: '모니터 눈부심을 막도록 커튼을 닫습니다.', gddooni: '아~ 이제 좀 살겠다.', done: 3 },
      { at: 8, pose: 'shock', focus: { x: 46, y: 50, zoom: 1.12 }, alert: 'CO₂ 1,180ppm · 산소를 혼자 2인분 쓰는 중', hud: { co2: 1180 },
        gddooni: '내가 숨을 너무 열심히 쉬었나?', jarvis: null },
      { at: 10, alert: null, jarvis: '환기를 시작합니다. 숨은 편하게 쉬세요.', gddooni: null, set: { vent: true }, packets: ['vent'], hud: { co2: 820 } },
      { at: 12, pose: 'type', spot: DESK, facing: 'left', focus: { x: 30, y: 56, zoom: 1.08 }, gddooni: '공기 맑고 시원하고… 이제 일만 하면 되는데.', hud: { co2: 640, temp: 24.1 }, done: 4 },
      { at: 14, pose: 'shock', jarvis: '집중 모드 45분째. 실제 타자 시간은 3분입니다.', gddooni: '그건 비밀로 해 줘…' },
    ],
  },
  {
    id: 'iot-play', label: '게임 모드', mode: 'PLAY',
    title: 'RGB 켜고 리클라이너 눕히고, 청소는 알아서',
    description: 'RGB 조명 → TV·사운드 → 리클라이너 → 냉장고 재고 → 로봇청소기 자동 청소까지 퇴근 후 휴식 루틴입니다.',
    routine: ['RGB 조명', 'TV·사운드', '리클라이너', '자동 청소'],
    heroSecond: 6,
    start: { ...IOT_DEFAULT_CONTROLS, curtain: false, light: 'warm' },
    beats: [
      { at: 0, room: 'night', pose: 'dance', spot: CENTER, focus: { x: 56, y: 58, zoom: 1.05 }, clock: '19:40', hud: { temp: 24.8, hum: 45, co2: 690 }, done: 0, vacuum: 'dock',
        gddooni: '퇴근 완료! 자비스, 게임 모드!', jarvis: null, alert: null },
      { at: 2, set: { light: 'rgb', tv: 'game', speaker: true, volume: 70 }, notes: { speaker: '7.1 서라운드' }, jarvis: 'RGB 조명, 7.1 사운드, 게임 화면을 켭니다.', gddooni: null,
        packets: ['light', 'tv', 'speaker'], done: 2 },
      { at: 4, pose: 'walk', spot: { x: 66, y: 93 }, facing: 'right', focus: { x: 76, y: 62, zoom: 1.1 }, gddooni: '리클라이너, 최대로 눕혀!' },
      { at: 5, pose: 'recliner', set: { recliner: 'recline' }, packets: ['recliner'], jarvis: '리클라이너를 눕히고 발받침을 올립니다.', gddooni: null, done: 3 },
      { at: 7, set: { fridge: true }, notes: { fridge: '콜라 1캔 남음' }, packets: ['fridge'], gddooni: '오늘 밤은 내가 프로게이머다~', jarvis: null },
      { at: 9, focus: { x: 60, y: 76, zoom: 1.1 }, set: { vacuum: true, fridge: false }, notes: { vacuum: '과자 부스러기 감지' }, vacuum: 'clean', packets: ['vacuum'], jarvis: '과자 부스러기를 감지해 청소를 시작합니다.', gddooni: null },
      { at: 11, vacuum: 'bump', alert: '장애물 감지: 그뚠이 발 · 이동 불가', notes: { vacuum: '충돌 · 경로 재계산' }, gddooni: '발 좀 치워 달라고? 싫은데~', jarvis: null },
      { at: 13, alert: null, vacuum: 'detour', jarvis: '그뚠이님 발을 가구로 등록했습니다. 피해서 청소합니다.', gddooni: null, notes: { vacuum: '우회 청소 중' } },
      { at: 15, jarvis: '콜라 0캔. 장보기 목록에 추가했습니다.', notes: { fridge: '콜라 0캔 · 장보기 추가' }, done: 4 },
    ],
  },
  {
    id: 'iot-cinema', label: '영화관 모드', mode: 'CINEMA',
    title: '커튼 닫고 스크린 내리면, 우리 집이 영화관',
    description: '커튼·조명 소등 → 전동 스크린과 빔프로젝터 → 리클라이너 → 7.1 사운드, 졸리면 리클라이너를 침대로 바꿉니다.',
    routine: ['커튼·조명 소등', '스크린·빔프로젝터', '리클라이너', '침대 모드'],
    heroSecond: 10,
    start: { ...IOT_DEFAULT_CONTROLS, curtain: true, light: 'warm' },
    beats: [
      { at: 0, room: 'night', pose: 'snack', spot: CENTER, focus: { x: 50, y: 55, zoom: 1.03 }, clock: '21:00', hud: { temp: 23.8, hum: 46, co2: 640 }, done: 0, vacuum: 'dock',
        gddooni: '팝콘 준비 완료! 자비스, 오늘은 우리 집이 영화관이다!', jarvis: null, alert: null },
      { at: 2, set: { curtain: false, light: 'off' }, packets: ['curtain', 'light'], jarvis: '커튼을 닫고 조명을 끕니다.', gddooni: null, done: 1 },
      { at: 4, set: { projector: true }, packets: ['projector'], jarvis: '전동 스크린을 내리고 빔프로젝터를 켭니다.', focus: { x: 50, y: 40, zoom: 1.02 }, done: 2 },
      { at: 6, pose: 'walk', spot: { x: 66, y: 93 }, facing: 'right', gddooni: '명당 자리는 내 거~', jarvis: null },
      { at: 7, pose: 'recliner', set: { recliner: 'recline', speaker: true, volume: 80 }, notes: { speaker: '7.1 서라운드 · 볼륨 80' }, packets: ['recliner', 'speaker'], jarvis: '리클라이너를 눕히고 7.1 사운드로 상영을 시작합니다.', gddooni: null, done: 3 },
      { at: 10, gddooni: '와… 우주선 진짜 멋있다…', jarvis: null, focus: { x: 52, y: 44, zoom: 1.06 } },
      { at: 12, set: { recliner: 'bed' }, packets: ['recliner'], gddooni: '…근데 왜 이렇게 졸리지…', jarvis: '졸음 감지. 리클라이너를 침대로 바꿉니다.', done: 4 },
      { at: 14, gddooni: '드르렁… 쿠울…', jarvis: '주인공이 우주를 구하는 동안, 그뚠이님은 잠드셨습니다.' },
    ],
  },
  {
    id: 'iot-away', label: '외출 모드', mode: 'AWAY',
    title: '지하철에서도, 휴가지에서도 우리 집은 손안에',
    description: '외출 중 기기 확인 → 원격 전원 차단 → 빈집 청소 → 택배·방문 감지까지, 집 밖에서 휴대폰으로 제어합니다.',
    routine: ['외출 상태 확인', '원격 전원 차단', '빈집 청소', '방문 감지'],
    heroSecond: 6,
    start: { ...IOT_DEFAULT_CONTROLS, light: 'warm', ac: 'cool', tv: 'movie' },
    beats: [
      { at: 0, room: 'day', outside: 'subway', away: true, clock: '08:42', hud: { temp: 22.4, hum: 50, co2: 520 }, done: 0, vacuum: 'dock',
        gddooni: '아 맞다… 에어컨 끄고 나왔나?', jarvis: null, alert: null, focus: { x: 55, y: 50, zoom: 1.02 } },
      { at: 2, jarvis: '거실 카메라에 연결합니다.', gddooni: null },
      { at: 3, outside: null, jarvis: '에어컨·조명·TV가 켜져 있습니다. 빈집에서 TV가 영화를 보는 중입니다.', done: 1 },
      { at: 6, set: { tv: 'off', light: 'off', ac: 'off' }, packets: ['tv', 'light', 'ac'], jarvis: '원격으로 TV·조명·에어컨 전원을 차단했습니다.', done: 2 },
      { at: 8, set: { vacuum: true }, vacuum: 'clean', packets: ['vacuum'], notes: { vacuum: '빈집 청소 중' }, jarvis: '집이 비어 있으니 청소를 시작합니다.', done: 3 },
      { at: 10, set: { curtain: false }, packets: ['curtain'], jarvis: '햇빛을 막아 실내 온도를 지킵니다.' },
      { at: 11, outside: 'beach', clock: 'D+3 14:20', gddooni: '휴가지에서도 우리 집은 내 손안에~', jarvis: null },
      { at: 13, outside: null, set: { camera: true }, packets: ['camera'], vacuum: 'dock', alert: '현관 움직임 감지 · 택배 도착', notes: { camera: '현관 · 택배 감지' }, jarvis: '택배 기사님입니다. 문 앞에 두고 가셨어요.', gddooni: null, done: 4 },
      { at: 15, outside: 'beach', alert: null, gddooni: '자비스 최고! 이따 콜라도 주문해 줘.', jarvis: null },
    ],
  },
  {
    id: 'iot-secure', label: '보안 모드', mode: 'SECURE',
    title: '새벽 2시 침입자 감지! 그런데 범인이…',
    description: '침대 모드·보안 카메라 → 야간 적외선 감시 → 침입 경보 → 112 자동 신고 → 경찰 출동까지, 잠든 사이 집을 지킵니다.',
    routine: ['침대·보안 모드', '침입 감지', '112 자동 신고', '경찰 출동'],
    heroSecond: 11,
    durationMs: 20_000,
    start: { ...IOT_DEFAULT_CONTROLS, light: 'warm', curtain: false, recliner: 'recline' },
    beats: [
      { at: 0, room: 'night', pose: 'yawn', spot: { x: 60, y: 92 }, facing: 'right', focus: { x: 56, y: 58, zoom: 1.04 }, clock: '23:50', hud: { temp: 21.4, hum: 44, co2: 620 }, done: 0, vacuum: 'dock',
        gddooni: '으아암… 자비스, 잘 자 모드.', jarvis: null, alert: null, mom: null, police: null, siren: false, alarm: false, nightVision: false },
      { at: 2, pose: 'recliner', set: { light: 'off', recliner: 'bed', heater: true, camera: true }, notes: { camera: '보안 모드 ON' }, packets: ['recliner', 'heater', 'camera'],
        jarvis: '침대 모드, 바닥 난방, 보안 카메라를 켰습니다. 안녕히 주무세요.', gddooni: '드르렁… 쿠울…', done: 1 },
      { at: 4, clock: '02:13', nightVision: true, gddooni: null, jarvis: null, mom: 'sneak', momSpot: { x: -6, y: 91 }, focus: { x: 40, y: 62, zoom: 1.04 } },
      { at: 5, momSpot: { x: 26, y: 91 }, momSay: '(소곤소곤) 우리 아들 잘 지내나~ 반찬만 두고 가야지…', notes: { camera: '움직임 감지' }, packets: ['camera'] },
      { at: 8, alarm: true, nightVision: false, set: { light: 'warm', brightness: 100 }, mom: 'shock', momSay: '어머나! 깜짝이야!!', alert: '침입자 감지! 거실 · 미등록 인물',
        jarvis: '등록되지 않은 사람입니다. 112에 자동 신고합니다.', notes: { camera: '침입 경보 · 112 신고' }, done: 3 },
      { at: 10, siren: true, alert: '경찰 출동 · 도착까지 0분', jarvis: '경찰이 도착했습니다.', momSay: null },
      { at: 11, mom: null, police: 'arrive', policeSay: '꼼짝 마! 경찰입니다!', momSay: '아니 나 얘 엄마라니까요~! 반찬 갖고 왔어!', alert: null, jarvis: null, done: 4 },
      { at: 14, pose: 'shock', spot: { x: 60, y: 92 }, gddooni: '엄마?!?!', policeSay: null },
      { at: 16, police: 'leave', momSay: '아들~ 반찬은 냉장고에 넣어 놔라~!', gddooni: null, jarvis: '얼굴 인식 결과: 미등록 가족. 가족 등록을 권장합니다.' },
      { at: 18, siren: false, alarm: false, momSay: null, police: null, gddooni: '자비스!! 우리 엄마부터 등록해!!', jarvis: null },
    ],
  },
];

export type IotState = {
  room: 'day' | 'night';
  controls: IotControls;
  notes: Partial<Record<IotDeviceId, string>>;
  away: boolean;
  outside: IotOutside | null;
  pose: IotPose;
  spot: Spot;
  facing: 'left' | 'right';
  focus: { x: number; y: number; zoom: number };
  clock: string;
  gddooni: string | null;
  jarvis: string | null;
  alert: string | null;
  packets: readonly IotDeviceId[];
  hud: Hud;
  done: number;
  vacuum: 'dock' | 'clean' | 'bump' | 'detour' | 'roam';
  mom: 'sneak' | 'shock' | null;
  momSpot: Spot;
  momSay: string | null;
  police: 'arrive' | 'leave' | null;
  policeSay: string | null;
  siren: boolean;
  alarm: boolean;
  nightVision: boolean;
  beat: number;
};

// 장면 시작부터 second초까지의 비트를 차례로 겹쳐 현재 집 상태를 만든다.
export function iotStateAt(scene: IotScene, second: number): IotState {
  let state: IotState = {
    room: 'day', controls: scene.start, notes: {}, away: false, outside: null, pose: 'remote', spot: CENTER, facing: 'right',
    focus: { x: 50, y: 50, zoom: 1 }, clock: '00:00', gddooni: null, jarvis: null, alert: null, packets: [],
    hud: { temp: 24, hum: 45, co2: 600 }, done: 0, vacuum: 'dock', beat: 0,
    mom: null, momSpot: { x: -6, y: 91 }, momSay: null, police: null, policeSay: null, siren: false, alarm: false, nightVision: false,
  };
  scene.beats.forEach((beat, index) => {
    if (beat.at > second) return;
    const notes = { ...state.notes };
    for (const [id, text] of Object.entries(beat.notes ?? {})) {
      if (text) notes[id as IotDeviceId] = text;
      else delete notes[id as IotDeviceId];
    }
    state = {
      room: beat.room ?? state.room,
      controls: { ...state.controls, ...beat.set },
      notes,
      away: beat.away ?? state.away,
      outside: beat.outside !== undefined ? beat.outside : state.outside,
      pose: beat.pose ?? state.pose,
      spot: beat.spot ?? state.spot,
      facing: beat.facing ?? state.facing,
      focus: beat.focus ? { zoom: 1, ...beat.focus } : state.focus,
      clock: beat.clock ?? state.clock,
      gddooni: beat.gddooni !== undefined ? beat.gddooni : state.gddooni,
      jarvis: beat.jarvis !== undefined ? beat.jarvis : state.jarvis,
      alert: beat.alert !== undefined ? beat.alert : state.alert,
      packets: beat.packets ?? [],
      hud: { ...state.hud, ...beat.hud },
      done: beat.done ?? state.done,
      vacuum: beat.vacuum ?? state.vacuum,
      mom: beat.mom !== undefined ? beat.mom : state.mom,
      momSpot: beat.momSpot ?? state.momSpot,
      momSay: beat.momSay !== undefined ? beat.momSay : state.momSay,
      police: beat.police !== undefined ? beat.police : state.police,
      policeSay: beat.policeSay !== undefined ? beat.policeSay : state.policeSay,
      siren: beat.siren ?? state.siren,
      alarm: beat.alarm ?? state.alarm,
      nightVision: beat.nightVision ?? state.nightVision,
      beat: index,
    };
  });
  return state;
}

export function isDeviceOn(id: IotDeviceId, controls: IotControls): boolean {
  switch (id) {
    case 'light': return controls.light !== 'off';
    case 'ac': return controls.ac !== 'off';
    case 'tv': return controls.tv !== 'off';
    case 'recliner': return controls.recliner !== 'up';
    default: return controls[id];
  }
}

export const LIGHT_NAMES: Record<IotLight, string> = { off: '꺼짐', warm: '웜화이트', cool: '집중광 5000K', rgb: 'RGB 웨이브', party: '파티 모드' };

export function deviceStatus(id: IotDeviceId, controls: IotControls): string {
  if (!isDeviceOn(id, controls)) return id === 'curtain' ? '닫힘' : id === 'recliner' ? '세움' : '꺼짐';
  switch (id) {
    case 'light': return `${LIGHT_NAMES[controls.light]} · ${controls.brightness}%`;
    case 'curtain': return '열림';
    case 'ac': return `${controls.ac === 'cool' ? '냉방' : '난방'} ${controls.acTemp}°C`;
    case 'heater': return '바닥 25°C';
    case 'vent': return '환기 중';
    case 'purifier': return '청정 중';
    case 'monitor': return '3대 켜짐';
    case 'desk': return '118cm 스탠딩';
    case 'speaker': return `재생 중 · 볼륨 ${controls.volume}`;
    case 'tv': return controls.tv === 'movie' ? '영화 재생' : '게임 중';
    case 'fridge': return '문 열림';
    case 'vacuum': return '청소 중';
    case 'recliner': return controls.recliner === 'bed' ? '침대 모드' : '눕힘 · 발받침 ON';
    case 'projector': return '스크린 내림 · 상영 중';
    case 'camera': return '녹화 중';
  }
}

export function devicePower(controls: IotControls): number {
  let power = 0.05;
  for (const device of IOT_DEVICES) {
    if (!isDeviceOn(device.id, controls)) continue;
    power += device.id === 'light' ? device.power * (controls.brightness / 50) : device.id === 'speaker' ? device.power * (controls.volume / 50) : device.power;
  }
  return Math.round(power * 10) / 10;
}
