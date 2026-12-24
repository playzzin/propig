'use client';

import {
  BookOpen,
  Camera,
  Clapperboard,
  Eye,
  Heart,
  MessageCircle,
  MessageSquare,
  Pause,
  PenLine,
  Play,
  Share2,
  Smile,
  type LucideIcon,
} from 'lucide-react';
import { useCallback, useEffect, useRef, useState, type CSSProperties } from 'react';
import { RollingNumber, Stamp, TypeLine, useQuietMotion, useScene } from './motion/Motion';
import styles from './GeuttunStoryMotion.module.css';

type Style = CSSProperties & Record<`--${string}`, string | number>;

const reelSrc = (id: string) => `/images/corp/story/emoticons/${id}.webp`;
const thumbSrc = (id: string) => `/images/corp/story/emoticons/thumb/${id}.webp`;
const itemSrc = (id: string) => `/images/corp/story/items/${id}.webp`;
const FRAME = 384;

/* ───────── 아이템 · 효과 ───────── */

type ItemId =
  | 'heart' | 'star' | 'coin' | 'flame' | 'anger' | 'drop' | 'puff' | 'dust'
  | 'note' | 'bang' | 'question' | 'bulb' | 'moth' | 'cross' | 'paper';

/** rise 떠오름 · fall 떨어져 튕김 · burst 터져 나감 · pop 제자리 등장 · orbit 머리 위 맴돌기
 *  flutter 나방 날갯짓 · trail 뒤로 흩어짐 · drip 흘러내림 · flash 움짤 3번째 프레임에 맞춰 번쩍 */
type Pattern = 'rise' | 'fall' | 'burst' | 'pop' | 'orbit' | 'flutter' | 'trail' | 'drip' | 'flash';

/** x · y 는 이모티콘 상자 안 위치(%), s 는 크기(상자 폭 대비 %), dx · dy 는 이동 거리(상자 폭 대비 %) */
type Fx = { item?: ItemId; glyph?: string; p: Pattern; x: number; y: number; s?: number; d?: number; dx?: number; dy?: number; t?: number };

function Item({ id }: { id: ItemId }) {
  return <img src={itemSrc(id)} alt="" width={192} height={192} loading="lazy" decoding="async" />;
}

/* ───────── 이모티콘 20종 (4프레임 움짤) ───────── */

type Move = 'none' | 'shake' | 'vibrate' | 'tremble' | 'pulse' | 'dash' | 'groove';
type Seq = 'loop' | 'hold1' | 'hold3' | 'tail';

type Emoticon = { label: string; word: string; frames: number; ms: number; seq: Seq; move: Move; color: string; fx: readonly Fx[] };

const EMO = {
  base: {
    label: '기본 그뚠이', word: '후…', frames: 4, ms: 3000, seq: 'hold1', move: 'none', color: '#ffd84d',
    fx: [{ item: 'puff', p: 'flash', x: 58, y: 24, s: 15, dx: 18, dy: -8 }, { glyph: '…', p: 'rise', x: 76, y: 12, s: 16, t: 3000 }],
  },
  hello: {
    label: '귀찮은 인사', word: 'ㅎㅇ', frames: 4, ms: 760, seq: 'loop', move: 'none', color: '#ffb347',
    fx: [{ glyph: 'ㅎ', p: 'rise', x: 12, y: 10, s: 15, dx: -6 }, { glyph: 'ㅇ', p: 'rise', x: 24, y: 4, s: 15, d: 350, dx: -2 }, { item: 'star', p: 'pop', x: 8, y: 30, s: 12, d: 700 }],
  },
  ok: {
    label: '엄지척', word: 'ㅇㅋ', frames: 4, ms: 1800, seq: 'hold3', move: 'none', color: '#ffd84d',
    fx: [
      { item: 'star', p: 'burst', x: 32, y: 26, s: 16, dx: -24, dy: -18, t: 1800, d: 540 },
      { item: 'star', p: 'burst', x: 32, y: 26, s: 12, dx: 4, dy: -28, t: 1800, d: 620 },
      { item: 'star', p: 'burst', x: 32, y: 26, s: 10, dx: -26, dy: 8, t: 1800, d: 700 },
    ],
  },
  lol: {
    label: '폭소', word: 'ㅋㅋㅋ', frames: 4, ms: 690, seq: 'tail', move: 'shake', color: '#ff9f1c',
    fx: [
      { glyph: 'ㅋ', p: 'rise', x: 72, y: 12, s: 17 }, { glyph: 'ㅋ', p: 'rise', x: 86, y: 8, s: 14, d: 300 }, { glyph: 'ㅋ', p: 'rise', x: 20, y: 10, s: 15, d: 600, dx: -8 },
      { item: 'drop', p: 'burst', x: 40, y: 18, s: 9, dx: -24, dy: -6, t: 900 }, { item: 'drop', p: 'burst', x: 60, y: 18, s: 9, dx: 24, dy: -6, t: 900, d: 200 },
    ],
  },
  angry: {
    label: '빡침', word: '빡침', frames: 4, ms: 1700, seq: 'loop', move: 'vibrate', color: '#ff4d4d',
    fx: [
      { item: 'anger', p: 'pop', x: 70, y: 8, s: 18, t: 1700 },
      { item: 'flame', p: 'rise', x: 38, y: 6, s: 15, dy: -24, dx: -4 }, { item: 'flame', p: 'rise', x: 60, y: 4, s: 12, dy: -22, dx: 4, d: 500 },
      { item: 'puff', p: 'trail', x: 26, y: 18, s: 13, dx: -20, dy: -10 }, { item: 'puff', p: 'trail', x: 76, y: 18, s: 13, dx: 20, dy: -10, d: 450 },
    ],
  },
  cry: {
    label: '엉엉', word: 'ㅠㅠ', frames: 4, ms: 1500, seq: 'tail', move: 'tremble', color: '#4da3ff',
    fx: [
      { item: 'drop', p: 'drip', x: 36, y: 24, s: 10, dx: -22, dy: 40 }, { item: 'drop', p: 'drip', x: 64, y: 24, s: 10, dx: 22, dy: 40, d: 250 },
      { item: 'drop', p: 'drip', x: 32, y: 26, s: 8, dx: -30, dy: 26, d: 520 }, { item: 'drop', p: 'drip', x: 68, y: 26, s: 8, dx: 30, dy: 26, d: 760 },
      { glyph: 'ㅠ', p: 'rise', x: 82, y: 10, s: 15, d: 300 },
    ],
  },
  heart: {
    label: '시큰둥한 하트', word: '사랑함', frames: 4, ms: 1900, seq: 'hold3', move: 'none', color: '#ff5f9e',
    fx: [
      { item: 'heart', p: 'rise', x: 50, y: 4, s: 18, dy: -26, dx: 0, d: 560 }, { item: 'heart', p: 'rise', x: 20, y: 16, s: 12, dy: -32, dx: -10, d: 860 },
      { item: 'heart', p: 'rise', x: 80, y: 16, s: 12, dy: -32, dx: 10, d: 1160 }, { item: 'heart', p: 'rise', x: 66, y: 6, s: 9, dy: -36, dx: 6, d: 1460 },
    ],
  },
  sleep: {
    label: '대자로 취침', word: 'zzZ', frames: 4, ms: 3400, seq: 'loop', move: 'none', color: '#8b9cff',
    fx: [{ glyph: 'z', p: 'rise', x: 40, y: 24, s: 12, t: 2600 }, { glyph: 'z', p: 'rise', x: 48, y: 16, s: 16, t: 2600, d: 500 }, { glyph: 'Z', p: 'rise', x: 58, y: 8, s: 22, t: 2600, d: 1000 }],
  },
  eat: {
    label: '라면 먹방', word: '냠냠', frames: 4, ms: 1200, seq: 'loop', move: 'none', color: '#ff8a3d',
    fx: [
      { item: 'puff', p: 'rise', x: 44, y: 44, s: 12, dy: -30, dx: -8 }, { item: 'puff', p: 'rise', x: 54, y: 42, s: 10, dy: -32, dx: 6, d: 700 },
      { glyph: '후', p: 'rise', x: 78, y: 16, s: 14 }, { glyph: '룩', p: 'rise', x: 88, y: 10, s: 14, d: 400 },
    ],
  },
  work: {
    label: '야근', word: '야근 중', frames: 4, ms: 1500, seq: 'loop', move: 'none', color: '#7c6cff',
    fx: [
      { glyph: '타', p: 'burst', x: 46, y: 66, s: 12, dx: -30, dy: -14, t: 750 }, { glyph: '닥', p: 'burst', x: 54, y: 66, s: 12, dx: 32, dy: -10, t: 750, d: 375 },
      { item: 'drop', p: 'drip', x: 72, y: 16, s: 9, dx: 6, dy: 20, t: 1800 }, { item: 'anger', p: 'flash', x: 26, y: 8, s: 14, dx: -4, dy: -6 },
    ],
  },
  run: {
    label: '칼퇴 질주', word: '퇴근!', frames: 4, ms: 440, seq: 'loop', move: 'dash', color: '#22c55e',
    fx: [
      { item: 'dust', p: 'trail', x: 16, y: 88, s: 20, dx: -34, dy: -8, t: 900 }, { item: 'dust', p: 'trail', x: 22, y: 90, s: 14, dx: -40, dy: -2, t: 900, d: 300 },
      { item: 'dust', p: 'trail', x: 12, y: 84, s: 12, dx: -30, dy: -14, t: 900, d: 600 }, { item: 'drop', p: 'burst', x: 52, y: 10, s: 8, dx: -28, dy: -8, t: 900, d: 150 },
    ],
  },
  bow: {
    label: '폴더 인사', word: '감사합니다', frames: 4, ms: 1700, seq: 'hold3', move: 'none', color: '#14b8a6',
    fx: [{ glyph: '꾸', p: 'flash', x: 74, y: 14, s: 15, dx: 6, dy: -10 }, { glyph: '벅', p: 'flash', x: 88, y: 20, s: 15, dx: 8, dy: -8 }, { item: 'drop', p: 'burst', x: 70, y: 30, s: 8, dx: 22, dy: -14, t: 1700, d: 620 }],
  },
  shock: {
    label: '깜짝', word: '헐', frames: 4, ms: 1800, seq: 'loop', move: 'none', color: '#f43f5e',
    fx: [
      { item: 'bang', p: 'flash', x: 8, y: 34, s: 20, dx: -4, dy: -8 }, { item: 'bang', p: 'flash', x: 92, y: 34, s: 16, dx: 4, dy: -8 },
      { item: 'star', p: 'burst', x: 50, y: 10, s: 10, dx: -30, dy: -8, t: 1800, d: 900 }, { item: 'star', p: 'burst', x: 50, y: 10, s: 10, dx: 30, dy: -8, t: 1800, d: 900 },
    ],
  },
  think: {
    label: '고민', word: '음…', frames: 4, ms: 3000, seq: 'hold1', move: 'none', color: '#a78bfa',
    fx: [
      { item: 'question', p: 'orbit', x: 50, y: 4, s: 13, dx: 30, t: 2200 }, { item: 'question', p: 'orbit', x: 50, y: 4, s: 10, dx: 30, t: 2200, d: -1100 },
      { item: 'bulb', p: 'flash', x: 20, y: 8, s: 22, dx: -2, dy: -8 },
    ],
  },
  dance: {
    label: '진지한 춤', word: '신남', frames: 4, ms: 920, seq: 'loop', move: 'groove', color: '#e879f9',
    fx: [
      { item: 'note', p: 'rise', x: 16, y: 26, s: 15, dy: -34, dx: -10 }, { item: 'note', p: 'rise', x: 84, y: 22, s: 13, dy: -36, dx: 10, d: 500 },
      { item: 'note', p: 'rise', x: 64, y: 4, s: 10, dy: -26, dx: 4, d: 1000 }, { item: 'star', p: 'pop', x: 10, y: 52, s: 10, d: 300 }, { item: 'star', p: 'pop', x: 92, y: 48, s: 9, d: 900 },
    ],
  },
  no: {
    label: '거절', word: '안 해', frames: 4, ms: 960, seq: 'tail', move: 'none', color: '#ef4444',
    fx: [{ item: 'cross', p: 'pop', x: 82, y: 12, s: 22, t: 1920 }, { item: 'cross', p: 'pop', x: 16, y: 16, s: 14, t: 1920, d: 960 }],
  },
  fighting: {
    label: '의욕', word: '아자!', frames: 4, ms: 1260, seq: 'tail', move: 'none', color: '#f97316',
    fx: [
      { item: 'flame', p: 'rise', x: 18, y: 62, s: 16, dy: -40, dx: -6 }, { item: 'flame', p: 'rise', x: 84, y: 58, s: 14, dy: -38, dx: 6, d: 450 },
      { item: 'star', p: 'flash', x: 26, y: 4, s: 14, dx: -10, dy: -6 }, { item: 'star', p: 'flash', x: 62, y: 2, s: 10, dx: 10, dy: -8 },
    ],
  },
  phone: {
    label: '누워서 폰', word: 'ㅇㅇ', frames: 4, ms: 3000, seq: 'loop', move: 'none', color: '#38bdf8',
    fx: [
      { item: 'heart', p: 'rise', x: 40, y: 30, s: 9, dy: -22, dx: -6, t: 3000 }, { item: 'heart', p: 'rise', x: 46, y: 28, s: 7, dy: -26, dx: 6, t: 3000, d: 600 },
      { item: 'bang', p: 'flash', x: 20, y: 22, s: 18, dx: -4, dy: -8 }, { item: 'star', p: 'flash', x: 36, y: 16, s: 12, dx: 8, dy: -8 },
    ],
  },
  coffee: {
    label: '믹스커피', word: '충전 중', frames: 4, ms: 2200, seq: 'hold3', move: 'none', color: '#b08968',
    fx: [
      { item: 'puff', p: 'rise', x: 40, y: 26, s: 11, dy: -26, dx: -6 }, { item: 'puff', p: 'rise', x: 34, y: 24, s: 9, dy: -28, dx: 4, d: 800 },
      { item: 'heart', p: 'flash', x: 74, y: 10, s: 13, dx: 6, dy: -8 },
    ],
  },
  wallet: {
    label: '빈 지갑', word: '텅', frames: 4, ms: 1600, seq: 'loop', move: 'none', color: '#94a3b8',
    fx: [
      { item: 'moth', p: 'flutter', x: 26, y: 34, s: 15, t: 2400 }, { item: 'moth', p: 'flutter', x: 34, y: 38, s: 11, t: 2400, d: 1200 },
      { item: 'dust', p: 'fall', x: 28, y: 36, s: 11, dx: -4, dy: 40, t: 1600, d: 400 }, { glyph: '텅', p: 'rise', x: 80, y: 14, s: 15, d: 300 },
    ],
  },
} as const satisfies Record<string, Emoticon>;

export type EmoId = keyof typeof EMO;
const ALL = Object.keys(EMO) as EmoId[];

/** 다른 화면에서 이모티콘을 고를 때 쓰는 목록 */
export const GEUTTUN_EMOTICONS = ALL.map((id) => ({ id, label: EMO[id].label, word: EMO[id].word, color: EMO[id].color }));

/** 누르기 판에서 터지는 대표 아이템 */
const SIGNATURE: Record<EmoId, ItemId> = {
  base: 'puff', hello: 'star', ok: 'star', lol: 'drop', angry: 'anger', cry: 'drop', heart: 'heart', sleep: 'puff', eat: 'puff', work: 'paper',
  run: 'dust', bow: 'star', shock: 'bang', think: 'bulb', dance: 'note', no: 'cross', fighting: 'flame', phone: 'heart', coffee: 'puff', wallet: 'moth',
};

function FxLayer({ list, color }: { list: readonly Fx[]; color: string }) {
  return (
    <span className={styles.fx} aria-hidden="true" style={{ '--c': color } as Style}>
      {list.map((fx, i) => {
        const style: Style = { '--x': fx.x, '--y': fx.y, '--s': fx.s ?? 14, '--dx': fx.dx ?? 8, '--dy': fx.dy ?? -40 };
        if (fx.d !== undefined) style['--d'] = `${fx.d}ms`;
        if (fx.t !== undefined) style['--t'] = `${fx.t}ms`;
        return <i key={i} data-p={fx.p} style={style}>{fx.item ? <Item id={fx.item} /> : fx.glyph}</i>;
      })}
    </span>
  );
}

/** play 가 켜지면 4프레임 움짤, 꺼지면 작은 정지 썸네일 */
export function Emo({ id, className, style, play = true, fx = false, word = false, sticker = false }: {
  id: EmoId;
  className?: string;
  style?: Style;
  play?: boolean;
  fx?: boolean;
  word?: boolean;
  sticker?: boolean;
}) {
  const emo: Emoticon = EMO[id];
  const [missing, setMissing] = useState(false);
  return (
    <span
      className={`${styles.emo} ${className ?? ''}`}
      data-move={play ? emo.move : undefined}
      data-seq={play && emo.frames === 4 ? emo.seq : undefined}
      data-sticker={sticker ? '' : undefined}
      style={{ '--c': emo.color, '--ms': `${emo.ms}ms`, ...style } as Style}
    >
      {missing ? <span className={styles.emoFallback} aria-hidden="true">{emo.word}</span> : null}
      {!missing && play ? (
        <span className={styles.reel} style={{ '--n': emo.frames } as Style}>
          <img src={reelSrc(id)} alt="" width={FRAME * emo.frames} height={FRAME} decoding="async" onError={() => setMissing(true)} />
        </span>
      ) : null}
      {!missing && !play ? <img className={styles.still} src={thumbSrc(id)} alt="" width={192} height={192} loading="lazy" decoding="async" onError={() => setMissing(true)} /> : null}
      {fx && play && !missing ? <FxLayer list={emo.fx} color={emo.color} /> : null}
      {word ? <b className={styles.word} aria-hidden="true">{emo.word}</b> : null}
    </span>
  );
}

/* ───────── 장면 ───────── */

type SceneId = 'character' | 'emoticon' | 'webtoon' | 'blog' | 'daily' | 'video';

type Scene = { id: SceneId; Icon: LucideIcon; title: string; line: string; say: string; host: EmoId; color: string; ms: number; uses: readonly EmoId[] };

const SCENES: readonly Scene[] = [
  { id: 'character', Icon: Smile, title: '캐릭터', line: '시큰둥한 얼굴, 볼록한 배, 흰 런닝. 그뚠이 하나로 전부 만듭니다.', say: '…뭐. 내가 그뚠이다.', host: 'base', color: '#ffd84d', ms: 6000, uses: [] },
  { id: 'emoticon', Icon: MessageCircle, title: '이모티콘', line: '할 말 없을 때 대신 보내는 움직이는 그뚠이 20종.', say: '말하기 귀찮을 때 써.', host: 'ok', color: '#ff8fb8', ms: 8400, uses: ['run', 'cry', 'bow'] },
  { id: 'webtoon', Icon: BookOpen, title: '웹툰', line: '창업하다 생긴 일을 네 컷으로. 웃기지만 거의 실화입니다.', say: '웃기지? 난 안 웃겼어.', host: 'think', color: '#6ecbff', ms: 7600, uses: ['fighting', 'shock', 'work', 'sleep'] },
  { id: 'blog', Icon: PenLine, title: '블로그', line: '만들다 막힌 것, 망한 것, 겨우 된 것을 글로 남깁니다.', say: '망한 것도 적어 둔다.', host: 'work', color: '#5fd992', ms: 6600, uses: ['wallet'] },
  { id: 'daily', Icon: Camera, title: '일상', line: '먹고, 눕고, 버티는 하루를 사진 한 장씩.', say: '오늘도 버텼다.', host: 'hello', color: '#ffa55c', ms: 6400, uses: ['eat', 'phone', 'coffee'] },
  { id: 'video', Icon: Clapperboard, title: '영상', line: '짧게 보는 그뚠이. 진지한 얼굴로 춤도 춥니다.', say: '춤은… 시켜서 춘 거야.', host: 'no', color: '#b69cff', ms: 7000, uses: ['dance'] },
];

const PROFILE: readonly (readonly [string, string])[] = [
  ['이름', '그뚠이'],
  ['기본 표정', '시큰둥'],
  ['특기', '버티기 · 눕기'],
  ['복장', '흰 런닝 + 파란 추리닝'],
  ['약점', '서버비'],
];

const BELONGINGS: readonly { item: ItemId; count: string; label: string }[] = [
  { item: 'coin', count: '×0', label: '금화 0개' },
  { item: 'moth', count: '×3', label: '나방 3마리' },
  { item: 'paper', count: '×12', label: '구겨진 청구서 12장' },
];

const STICKERS: readonly { id: EmoId; x: string; y: string; r: number }[] = [
  { id: 'hello', x: '1%', y: '2%', r: -12 },
  { id: 'sleep', x: '0%', y: '36%', r: 7 },
  { id: 'angry', x: '3%', y: '68%', r: -8 },
  { id: 'ok', x: '82%', y: '0%', r: 11 },
  { id: 'lol', x: '84%', y: '34%', r: -7 },
  { id: 'heart', x: '80%', y: '68%', r: 9 },
];

type ChatLine = { text: string } | { emo: EmoId };
const CHAT: readonly ChatLine[] = [
  { text: '대표님, 오늘 회식 어때요?' },
  { emo: 'run' },
  { text: '견적서는 오늘까지 되죠?' },
  { emo: 'cry' },
  { text: '입금했습니다!' },
  { emo: 'bow' },
];
const KEYS: readonly EmoId[] = ['ok', 'lol', 'run', 'cry', 'bow', 'heart', 'angry', 'sleep'];

const PANELS: readonly { emo: EmoId; note?: string; say?: string; sfx?: string; bg: string }[] = [
  { emo: 'fighting', note: '오전 9시', say: '오늘은 칼퇴한다.', bg: '#ffe08a' },
  { emo: 'shock', say: '메일이… 37통?!', sfx: '두둥', bg: '#bfe7ff' },
  { emo: 'work', note: '밤 11시', sfx: '타닥타닥', bg: '#cfc8ff' },
  { emo: 'sleep', say: '내일은… 꼭…', sfx: '털썩', bg: '#ffc6d9' },
];

const TAGS = ['#창업', '#서버비', '#버티기'] as const;

const PHOTOS: readonly { emo: EmoId; text: string; date: string; r: number; bg: string }[] = [
  { emo: 'eat', text: '저녁 아님. 야식임.', date: '화 · 23:40', r: -6, bg: '#ffd9a8' },
  { emo: 'phone', text: '주말 일정: 눕기', date: '토 · 14:10', r: 4, bg: '#cfe8ff' },
  { emo: 'coffee', text: '믹스커피 수혈 중', date: '월 · 08:55', r: -3, bg: '#ead9c6' },
];

const NEXT_UP: readonly { emo: EmoId; title: string; time: string }[] = [
  { emo: 'lol', title: '웃참 실패 모음', time: '0:15' },
  { emo: 'angry', title: '배포 실패 리액션', time: '0:09' },
];

/** 누르기 판에서 아이템이 튀어 나가는 여섯 방향 (px) */
const BURST: readonly (readonly [number, number])[] = [[-46, -30], [-18, -54], [20, -52], [48, -26], [-38, 14], [40, 16]];

function CharacterBoard() {
  return (
    <>
      <div className={styles.profile}>
        <div className={styles.profileHead}><small>CHARACTER PROFILE</small><b>그뚠이</b></div>
        <dl>
          {PROFILE.map(([key, value], i) => (
            <div key={key} style={{ '--i': i } as Style}><dt>{key}</dt><dd>{value}</dd></div>
          ))}
          <div style={{ '--i': PROFILE.length } as Style}>
            <dt>소지품</dt>
            <dd className={styles.bag}>
              {BELONGINGS.map((thing, i) => (
                <span key={thing.item} data-item={thing.item} title={thing.label} style={{ '--i': i } as Style}>
                  <Item id={thing.item} />{thing.count}
                </span>
              ))}
            </dd>
          </div>
        </dl>
        <span className={styles.profileSeal}><Stamp delay={1900}>전부 무료</Stamp></span>
      </div>
      <div className={styles.stickers} aria-hidden="true">
        {STICKERS.map((sticker, i) => (
          <Emo key={sticker.id} id={sticker.id} play={false} sticker className={styles.slap} style={{ '--x': sticker.x, '--y': sticker.y, '--r': `${sticker.r}deg`, '--i': i }} />
        ))}
      </div>
    </>
  );
}

function EmoticonBoard({ beat }: { beat: number }) {
  const shown = CHAT.slice(0, Math.min(beat, CHAT.length));
  const next = CHAT[beat];
  let last: EmoId | undefined;
  for (const line of shown) if ('emo' in line) last = line.emo;
  return (
    <>
      <div className={styles.phone}>
        <div className={styles.phoneTop}><b>그뚠톡</b><small>움직이는 이모티콘 · 무료</small></div>
        <ol className={styles.chat} aria-label="이모티콘 대화 예시">
          {shown.map((line, i) => ('emo' in line ? (
            <li key={i} data-from="me" aria-label={`그뚠이 이모티콘: ${EMO[line.emo].label}`}>
              <Emo id={line.emo} fx word className={styles.chatEmo} />
            </li>
          ) : (
            <li key={i} data-from="them"><span className={styles.bubble}>{line.text}</span></li>
          )))}
          {next && 'text' in next ? (
            <li key="typing" data-from="them" aria-hidden="true"><span className={`${styles.bubble} ${styles.typing}`}><i /><i /><i /></span></li>
          ) : null}
        </ol>
        <div className={styles.keys} aria-hidden="true">
          {KEYS.map((id) => <span key={id} data-on={id === last ? '' : undefined}><Emo id={id} play={false} /></span>)}
        </div>
      </div>
      <span className={styles.noteTag} data-side="left" aria-hidden="true">읽씹 방지용</span>
      <span className={styles.noteTag} data-side="right" aria-hidden="true">20종 · ₩0</span>
    </>
  );
}

function WebtoonBoard({ beat }: { beat: number }) {
  return (
    <div className={styles.comic}>
      <div className={styles.comicHead}><b>그뚠스토리</b><span>7화 · 칼퇴</span></div>
      <ol>
        {PANELS.map((panel, i) => (
          <li key={panel.emo} className={styles.panel} data-on={beat > i ? '' : undefined} data-say={panel.say ? '' : undefined} style={{ '--c': panel.bg } as Style}>
            <Emo id={panel.emo} fx={beat > i} />
            {panel.note ? <span className={styles.note}>{panel.note}</span> : null}
            {panel.say ? <span className={styles.say}>{panel.say}</span> : null}
            {panel.sfx ? <b className={styles.sfx} aria-hidden="true">{panel.sfx}</b> : null}
          </li>
        ))}
      </ol>
    </div>
  );
}

function BlogBoard() {
  return (
    <div className={styles.blog}>
      <article className={styles.post}>
        <div className={styles.postHead}>
          <Emo id="base" play={false} className={styles.avatar} />
          <span><b>그뚠 블로그</b><small>방금 전 · 읽는 데 2분</small></span>
        </div>
        <strong className={styles.postTitle}><TypeLine text="서버비를 또 냈다" /></strong>
        <figure className={styles.cover}>
          <Emo id="wallet" fx />
          <figcaption>이번 달도 매출 ₩0.<br />지출은 성실하게 나갔다.</figcaption>
          <span className={styles.coverCoin} aria-hidden="true"><Item id="coin" /></span>
        </figure>
        <span className={styles.lines} aria-hidden="true">
          {[0, 1, 2].map((i) => <i key={i} style={{ '--i': i } as Style} />)}
        </span>
        <span className={styles.tags}>
          {TAGS.map((tag, i) => <span key={tag} style={{ '--i': i } as Style}>{tag}</span>)}
        </span>
        <div className={styles.postFoot}>
          <span className={styles.like}>
            <Heart aria-hidden="true" />공감 <RollingNumber value={3} delay={1900} />
            <span className={styles.likeHearts} aria-hidden="true">{[0, 1, 2].map((i) => <i key={i} style={{ '--i': i } as Style}><Item id="heart" /></i>)}</span>
          </span>
          <small>(엄마 · 나 · 또 나)</small>
        </div>
      </article>
      <div className={styles.postMini} aria-hidden="true">
        <Emo id="think" play={false} />
        <span><b>오늘의 삽질</b><small>배포했더니 흰 화면만 나왔다</small></span>
      </div>
    </div>
  );
}

function DailyBoard() {
  return (
    <ul className={styles.photos}>
      {PHOTOS.map((photo, i) => (
        <li key={photo.emo} className={styles.photo} style={{ '--i': i, '--r': `${photo.r}deg`, '--c': photo.bg } as Style}>
          <span className={styles.photoArt}><Emo id={photo.emo} fx /></span>
          <b>{photo.text}</b>
          <small>{photo.date}</small>
        </li>
      ))}
    </ul>
  );
}

function VideoBoard({ ms, running }: { ms: number; running: boolean }) {
  return (
    <div className={styles.shorts}>
      <figure className={styles.player}>
        <span className={styles.twinkles} aria-hidden="true">{[0, 1, 2, 3].map((i) => <i key={i} style={{ '--i': i } as Style}><Item id="star" /></i>)}</span>
        <span className={styles.shortsTag}>그뚠 쇼츠</span>
        <span className={styles.eq} aria-hidden="true">{[0, 1, 2, 3].map((i) => <i key={i} style={{ '--i': i } as Style} />)}</span>
        <Emo id="dance" fx className={styles.dancer} />
        <span className={styles.actions} aria-hidden="true">
          <span><Heart /><RollingNumber value={12} delay={900} /></span>
          <span><MessageSquare />1</span>
          <span><Share2 />0</span>
        </span>
        <span className={styles.hearts} aria-hidden="true">{[0, 1, 2, 3].map((i) => <i key={i} style={{ '--i': i } as Style}><Item id="heart" /></i>)}</span>
        <figcaption className={styles.videoText}>
          <b>진지한 얼굴로 추는 춤</b>
          <span><Eye aria-hidden="true" />조회수 12회 (그중 11회 본인)</span>
        </figcaption>
        <span className={styles.seek} aria-hidden="true">{running ? <i style={{ '--d': `${ms}ms` } as Style} /> : null}</span>
      </figure>
      <ul className={styles.nextUp} aria-label="다음 영상">
        {NEXT_UP.map((item, i) => (
          <li key={item.emo} style={{ '--i': i } as Style}>
            <Emo id={item.emo} play={false} />
            <span><b>{item.title}</b><small>{item.time}</small></span>
          </li>
        ))}
      </ul>
    </div>
  );
}

/* ───────── 본체 ───────── */

export default function GeuttunStoryMotion() {
  const reduced = useQuietMotion();
  const { ref: rootRef, visible } = useScene<HTMLDivElement>();
  const tabsRef = useRef<HTMLDivElement>(null);
  const [step, setStep] = useState(0);
  const [run, setRun] = useState(0);
  const [tick, setTick] = useState(0);
  const [playing, setPlaying] = useState(true);
  const [picked, setPicked] = useState<EmoId>('ok');
  const [sent, setSent] = useState(0);

  const scene = SCENES[step] ?? SCENES[0];
  const beat = reduced ? 99 : tick;
  const running = playing && !reduced && visible;

  const goTo = useCallback((index: number) => {
    setStep(index);
    setTick(0);
    setRun((value) => value + 1);
  }, []);

  // 장면 안의 순서(대화 한 줄, 만화 한 컷)를 넘기는 박자
  useEffect(() => {
    if (!running) return undefined;
    const timer = window.setInterval(() => setTick((value) => Math.min(value + 1, 99)), 950);
    return () => window.clearInterval(timer);
  }, [step, run, running]);

  // 장면 자동 진행
  useEffect(() => {
    if (!running) return undefined;
    const timer = window.setTimeout(() => goTo((step + 1) % SCENES.length), scene.ms);
    return () => window.clearTimeout(timer);
  }, [running, step, run, scene.ms, goTo]);

  // 다음 장면의 움짤을 미리 받아 두어 장면이 바뀔 때 빈 칸이 보이지 않게 한다
  useEffect(() => {
    if (!running) return;
    const next = SCENES[(step + 1) % SCENES.length] ?? SCENES[0];
    for (const id of [next.host, ...next.uses]) new Image().src = reelSrc(id);
  }, [step, running]);

  // 좁은 화면에서 지금 장면의 탭이 가려지지 않게 탭 줄만 옆으로 민다 (페이지는 움직이지 않음)
  useEffect(() => {
    const tabs = tabsRef.current;
    const active = tabs?.querySelector<HTMLElement>('[aria-pressed="true"]');
    if (!tabs || !active) return;
    const left = active.offsetLeft - tabs.offsetLeft - 12;
    if (active.offsetLeft - tabs.offsetLeft < tabs.scrollLeft || active.offsetLeft - tabs.offsetLeft + active.offsetWidth > tabs.scrollLeft + tabs.clientWidth) {
      tabs.scrollTo({ left: Math.max(0, left), behavior: reduced ? 'auto' : 'smooth' });
    }
  }, [step, reduced]);

  const pick = (id: EmoId) => {
    setPicked(id);
    setSent((value) => value + 1);
  };

  return (
    <div data-motion-scene ref={rootRef} className={styles.root} aria-label="그뚠스토리 캐릭터 브랜드 소개 모션그래픽">
      <div className={styles.bar}>
        <div ref={tabsRef} className={styles.tabs} role="group" aria-label="그뚠스토리 콘텐츠 종류">
          {SCENES.map((item, i) => (
            <button key={item.id} type="button" className={styles.tab} style={{ '--c': item.color } as Style} aria-pressed={i === step} onClick={() => { setPlaying(false); goTo(i); setTick(99); }}>
              <item.Icon aria-hidden="true" />{item.title}
              {i === step && running ? <i key={run} style={{ '--d': `${item.ms}ms` } as Style} /> : null}
            </button>
          ))}
        </div>
        {!reduced && (
          <button type="button" className={styles.play} onClick={() => setPlaying((value) => !value)} aria-label={playing ? '일시정지' : '재생'}>
            {playing ? <Pause aria-hidden="true" /> : <Play aria-hidden="true" />}
          </button>
        )}
      </div>

      <div className={styles.stage} data-scene={scene.id} style={{ '--c': scene.color } as Style}>
        <div className={styles.host}>
          <span key={`${scene.id}-${run}`} className={styles.hostSay}><TypeLine text={scene.say} /></span>
          <Emo key={`${scene.host}-${run}`} id={scene.host} fx className={styles.hostEmo} />
          <span className={styles.podium} aria-hidden="true" />
        </div>
        <div key={`${scene.id}-${run}`} className={styles.board}>
          {scene.id === 'character' ? <CharacterBoard /> : null}
          {scene.id === 'emoticon' ? <EmoticonBoard beat={beat} /> : null}
          {scene.id === 'webtoon' ? <WebtoonBoard beat={beat} /> : null}
          {scene.id === 'blog' ? <BlogBoard /> : null}
          {scene.id === 'daily' ? <DailyBoard /> : null}
          {scene.id === 'video' ? <VideoBoard ms={scene.ms} running={running} /> : null}
        </div>
      </div>

      <div className={styles.caption} style={{ '--c': scene.color } as Style}>
        <span className={styles.captionIcon}><scene.Icon aria-hidden="true" /></span>
        <div key={scene.id} className={styles.captionText}>
          <strong><small>{step + 1} / {SCENES.length}</small> {scene.title}</strong>
          <span>{scene.line}</span>
        </div>
      </div>

      <div className={styles.tray} style={{ '--c': EMO[picked].color } as Style}>
        <div className={styles.preview} aria-live="polite">
          <Emo key={`${picked}-${sent}`} id={picked} fx word className={styles.previewEmo} />
          <span className={styles.previewText}>
            <b>{EMO[picked].label}</b>
            <small>보낸 이모티콘 <RollingNumber value={sent} revision={sent} />개 · 청구 금액 ₩0{sent >= 10 ? ' (진짜 공짜)' : ''}</small>
          </span>
        </div>
        <div className={styles.trayBody}>
          <div className={styles.trayHead}><b>움직이는 그뚠이 이모티콘 {ALL.length}종</b><span>눌러 보세요. 몇 번을 눌러도 공짜입니다.</span></div>
          <ul className={styles.grid}>
            {ALL.map((id, i) => (
              <li key={id}>
                <button type="button" className={styles.pick} style={{ '--i': i } as Style} aria-pressed={picked === id} aria-label={`${EMO[id].label} 이모티콘 보기`} onClick={() => pick(id)}>
                  <Emo id={id} play={false} sticker />
                  {picked === id && sent > 0 ? (
                    <span key={sent} className={styles.pickBurst} aria-hidden="true">
                      {BURST.map(([dx, dy], n) => <i key={n} style={{ '--dx': `${dx}px`, '--dy': `${dy}px`, '--i': n } as Style}><Item id={SIGNATURE[id]} /></i>)}
                    </span>
                  ) : null}
                </button>
              </li>
            ))}
          </ul>
        </div>
      </div>
    </div>
  );
}
