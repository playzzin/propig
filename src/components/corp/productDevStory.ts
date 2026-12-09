// 웹·앱 개발 쇼릴: 그뚠이 개발 생존기를 4컷 웹툰 페이지로 보여 준다.
import { PORTFOLIO_PRELOAD } from './productDevPortfolio';

const TOON = '/images/corp/products/dev-toon';
const cut = (scene: number, panel: number) => `${TOON}/s${scene}-p${panel}.webp`;

/** 말풍선 모양 */
export type BubbleKind = 'speech' | 'shout' | 'think' | 'narration' | 'whisper';
/** 말꼬리 방향: 아래 왼쪽·아래 오른쪽·위 왼쪽·위 오른쪽 */
export type BubbleTail = 'bl' | 'br' | 'tl' | 'tr' | 'none';
export type ToonTone = 'red' | 'yellow' | 'green' | 'blue' | 'pink' | 'white' | 'gold';
/** 컷 연출 효과 */
export type ToonFx = 'focus' | 'speed' | 'shake' | 'vibrate' | 'flash' | 'glowRed' | 'glowGreen' | 'glowWarm' | 'dark' | 'sparkle' | 'punch';

export type ToonBubble = {
  text: string;
  /** 컷 안 위치(%) */
  x: number;
  y: number;
  kind?: BubbleKind;
  tail?: BubbleTail;
  /** 최대 너비(컷 너비 대비 %) */
  w?: number;
  /** 컷이 나타난 뒤 몇 초 뒤에 뜨는지 */
  at?: number;
};

export type ToonSfx = {
  text: string;
  x: number;
  y: number;
  rot?: number;
  size?: 's' | 'm' | 'l';
  tone?: ToonTone;
  /** 도장처럼 테두리 박스로 찍기 */
  stamp?: boolean;
  at?: number;
};

export type ToonPanel = {
  image: string;
  /** 장면 시작 후 몇 초에 이 컷이 나타나는지 */
  at: number;
  /** 그림에서 보여 줄 중심(object-position) */
  focus?: string;
  /** 등장 방식 */
  enter?: 'pop' | 'left' | 'right' | 'drop' | 'zoom';
  fx?: readonly ToonFx[];
  bubbles?: readonly ToonBubble[];
  sfx?: readonly ToonSfx[];
};

export type ToonLayout = 'a' | 'b' | 'c' | 'd' | 'e';

export type DevScene = {
  id: string;
  /** toon: 4컷 웹툰 페이지, showcase: 완성된 웹·앱 공개 장면 */
  kind?: 'toon' | 'showcase';
  label: string;
  title: string;
  description: string;
  durationMs: number;
  episode: number;
  day: string;
  layout: ToonLayout;
  panels: readonly ToonPanel[];
};

export const DEV_SCENE_MS = 13_000;
export const DEV_SHOWCASE_MS = 15_000;

/** 마지막 장면에서 결과물을 소개하는 그뚠이 */
export const DEV_SHOWCASE_MEDIA = {
  present: `${TOON}/s6-present.webp`,
  thumbs: `${TOON}/s6-thumbs.webp`,
} as const;

export const DEV_SCENES: readonly DevScene[] = [
  {
    id: 'dev-errors', label: '에러 지옥', title: '3일이면 끝난다던 앱, 빌드부터 터지다',
    description: '기능 개발 → 빌드 실패 → 에러 폭탄 → 병목 구간 발견. 웹·앱 개발의 첫날은 언제나 이렇게 시작합니다.',
    durationMs: DEV_SCENE_MS, episode: 1, day: 'D+1', layout: 'a',
    panels: [
      {
        image: cut(1, 1), at: 0, enter: 'pop', fx: ['speed'],
        bubbles: [
          { text: '개발 1일차', x: 3, y: 4, kind: 'narration' },
          { text: '이 정도 앱은 3일이면 끝이지~♪', x: 50, y: 10, tail: 'bl', w: 46, at: .5 },
        ],
        sfx: [{ text: '타닥 타닥', x: 60, y: 70, rot: -8, tone: 'blue', at: .2 }],
      },
      {
        image: cut(1, 2), at: 3, enter: 'right', fx: ['glowRed', 'shake'],
        bubbles: [{ text: '빌드 실패 ×12', x: 4, y: 80, kind: 'narration', at: .6 }],
        sfx: [{ text: '삐빅!!', x: 56, y: 12, rot: 10, size: 'l', tone: 'red' }],
      },
      {
        image: cut(1, 3), at: 6, enter: 'left',
        bubbles: [{ text: '병목은 또 어디서 생긴 거야…', x: 44, y: 5, tail: 'bl', w: 50, at: .4 }],
        sfx: [{ text: '응답 38초', x: 62, y: 72, rot: -6, tone: 'red', stamp: true, size: 's', at: 1 }],
      },
      {
        image: cut(1, 4), at: 9, enter: 'zoom', focus: '50% 30%', fx: ['focus', 'shake', 'flash'],
        bubbles: [{ text: '으아아아악!!', x: 64, y: 4, kind: 'shout', w: 34, at: .2 }],
        sfx: [{ text: '쾅!', x: 6, y: 58, rot: -14, size: 'l', tone: 'red' }],
      },
    ],
  },
  {
    id: 'dev-calls', label: '클라이언트 전화', title: '낮에도, 밤에도, 새벽 3시에도 울리는 전화',
    description: '진행 상황 확인 → 밤샘 미팅 요청 → 새벽 수정 요청 → 부재중 27통. 그래도 그뚠이는 친절하게 받습니다.',
    durationMs: DEV_SCENE_MS, episode: 2, day: 'D+3', layout: 'b',
    panels: [
      {
        image: cut(2, 1), at: 0, enter: 'drop', fx: ['vibrate'], focus: '36% 50%',
        bubbles: [{ text: '오후 2시', x: 4, y: 4, kind: 'narration' }],
        sfx: [{ text: '지이잉~ 지이잉~', x: 10, y: 66, rot: -8, tone: 'yellow', at: .3 }],
      },
      {
        image: cut(2, 2), at: 3, enter: 'right', focus: '50% 16%',
        bubbles: [
          { text: '그뚠 씨~ 버튼 색을 빨갛게… 아니, 조금 덜 빨갛게요!', x: 2, y: 6, tail: 'br', w: 38, at: .4 },
        ],
      },
      {
        image: cut(2, 3), at: 6, enter: 'pop', fx: ['dark', 'shake'],
        bubbles: [
          { text: '새벽 3시', x: 4, y: 4, kind: 'narration' },
          { text: '네… 네, 대표님…', x: 34, y: 74, kind: 'whisper', at: 1.2 },
        ],
        sfx: [{ text: '띠리링!!', x: 50, y: 8, rot: 10, size: 'l', tone: 'yellow' }],
      },
      {
        image: cut(2, 4), at: 9, enter: 'left', fx: ['dark'],
        bubbles: [
          { text: '부재중 전화 27통', x: 4, y: 4, kind: 'narration' },
          { text: '(커피 일곱 잔째…)', x: 52, y: 18, kind: 'think', w: 44, at: .8 },
        ],
        sfx: [{ text: '후루룩', x: 70, y: 70, rot: 6, size: 's', tone: 'white', at: 1.4 }],
      },
    ],
  },
  {
    id: 'dev-hermit', label: '기도와 폐인', title: '빌드 실패 1,024번, 머리와 수염이 자라다',
    description: '실패 기록 갱신 → 서버 앞 기도 → DAY 46 폐인 완성. 그뚠이는 아직 포기하지 않았습니다. (아마도)',
    durationMs: DEV_SCENE_MS, episode: 3, day: 'D+46', layout: 'c',
    panels: [
      {
        image: cut(3, 1), at: 0, enter: 'pop', focus: '50% 18%', fx: ['glowWarm'],
        bubbles: [{ text: '제발… 딱 한 번만 되게 해주세요…', x: 46, y: 8, tail: 'bl', w: 48, at: .5 }],
        sfx: [{ text: '일렁', x: 8, y: 66, rot: -6, size: 's', tone: 'gold', at: .2 }],
      },
      {
        image: cut(3, 2), at: 3, enter: 'drop', fx: ['dark'],
        bubbles: [{ text: '그리고 46일 후', x: 5, y: 4, kind: 'narration' }],
        sfx: [{ text: '빌드 실패 ×1,024', x: 12, y: 70, rot: -10, tone: 'red', stamp: true, at: .9 }],
      },
      {
        image: cut(3, 3), at: 6, enter: 'left', fx: ['dark'],
        bubbles: [{ text: '코드야… 너도 나를 버리는구나…', x: 46, y: 72, tail: 'tl', w: 50, at: .5 }],
        sfx: [{ text: '주륵', x: 10, y: 40, rot: 8, size: 's', tone: 'blue', at: 1 }],
      },
      {
        image: cut(3, 4), at: 9, enter: 'zoom',
        bubbles: [{ text: '(거미도 이사 옴)', x: 6, y: 74, kind: 'narration', at: .6 }],
        sfx: [{ text: '스윽 스윽', x: 66, y: 34, rot: 12, size: 's', tone: 'white', at: .2 }],
      },
    ],
  },
  {
    id: 'dev-lucky', label: '얻어걸린 성공', title: '졸다가 키보드에 쿵, 그런데 빌드 성공?!',
    description: '꾸벅 졸기 → 키보드 박치기 → BUILD SUCCESS → 아무도 건드리지 마 → 일단 배포. 개발에는 운도 실력입니다.',
    durationMs: DEV_SCENE_MS, episode: 4, day: 'D+47', layout: 'd',
    panels: [
      {
        image: cut(4, 1), at: 0, enter: 'drop', fx: ['focus', 'shake'],
        bubbles: [{ text: '새벽 5시 58분', x: 5, y: 4, kind: 'narration' }],
        sfx: [{ text: '쿵!!', x: 44, y: 36, rot: -12, size: 'l', tone: 'red', at: .3 }],
      },
      {
        image: cut(4, 2), at: 3, enter: 'pop', fx: ['glowGreen', 'flash'],
        sfx: [
          { text: '띠링♪', x: 8, y: 8, rot: -8, tone: 'green' },
          { text: 'BUILD SUCCESS', x: 14, y: 62, rot: -8, tone: 'green', stamp: true, at: .6 },
        ],
      },
      {
        image: cut(4, 3), at: 6, enter: 'zoom', fx: ['focus', 'punch'],
        bubbles: [{ text: '어? 이게… 왜 되지…?', x: 50, y: 8, tail: 'bl', w: 46, at: .4 }],
        sfx: [{ text: '!?', x: 8, y: 14, rot: -10, size: 'l', tone: 'yellow' }],
      },
      {
        image: cut(4, 4), at: 9, enter: 'right', focus: '50% 26%', fx: ['speed'],
        bubbles: [
          { text: '아무도… 아무것도 건드리지 마!!', x: 30, y: 6, kind: 'shout', w: 38, at: .2 },
          { text: '(일단 배포…)', x: 6, y: 74, kind: 'whisper', at: 1.4 },
        ],
        sfx: [{ text: '살금 살금', x: 58, y: 76, rot: -6, size: 's', tone: 'blue', at: .8 }],
      },
    ],
  },
  {
    id: 'dev-brag', label: '납품과 잘난척', title: '다 계획대로였습니다 (라고 합니다)',
    description: '말끔하게 변신 → 클라이언트 감동 → 납품 완료 도장 → 잘난척. 그리고… 2차 수정 요청.',
    durationMs: DEV_SCENE_MS, episode: 5, day: 'D+48', layout: 'e',
    panels: [
      {
        image: cut(5, 1), at: 0, enter: 'zoom', fx: ['flash', 'sparkle'],
        bubbles: [{ text: '납품 당일', x: 4, y: 4, kind: 'narration' }],
        sfx: [{ text: '번쩍!', x: 60, y: 62, rot: 10, size: 'l', tone: 'yellow', at: .2 }],
      },
      {
        image: cut(5, 2), at: 3, enter: 'right', fx: ['sparkle'],
        bubbles: [{ text: '역시 프로세요! 완벽합니다!', x: 60, y: 6, tail: 'bl', w: 38, at: .4 }],
        sfx: [{ text: '짝짝짝', x: 8, y: 68, rot: -8, tone: 'pink', at: .8 }],
      },
      {
        image: cut(5, 3), at: 6, enter: 'left', focus: '50% 10%', fx: ['sparkle', 'speed'],
        bubbles: [{ text: '후훗, 다 계획대로였습니다.', x: 65, y: 8, tail: 'bl', w: 32, at: .4 }],
        sfx: [{ text: '납품 완료', x: 8, y: 62, rot: -10, tone: 'gold', stamp: true, at: 1 }],
      },
      {
        image: cut(5, 4), at: 9, enter: 'pop', fx: ['shake'],
        bubbles: [
          { text: '(근데 왜 되는지는 아직 모름)', x: 5, y: 5, kind: 'think', w: 60, at: .4 },
          { text: '2차 수정 요청 도착', x: 6, y: 78, kind: 'narration', at: 1.8 },
        ],
        sfx: [{ text: '띠리링…', x: 66, y: 82, rot: 8, size: 's', tone: 'yellow', at: 1.6 }],
      },
    ],
  },
  {
    id: 'dev-showcase', kind: 'showcase', label: '완성작 공개', title: '그래서 완성된 웹·앱은요?',
    description: '쇼핑몰·예약·핀테크·헬스케어·교육·부동산·물류·IoT까지. 업종별 웹과 앱을 기획부터 디자인·개발·배포·운영까지 퀄리티 있게 만들어 드립니다.',
    durationMs: DEV_SHOWCASE_MS, episode: 6, day: 'D-DAY', layout: 'a',
    panels: [],
  },
];

export const DEV_PRELOAD: readonly string[] = [
  ...DEV_SCENES.flatMap(scene => scene.panels.map(panel => panel.image)),
  DEV_SHOWCASE_MEDIA.present,
  DEV_SHOWCASE_MEDIA.thumbs,
  ...PORTFOLIO_PRELOAD,
];
