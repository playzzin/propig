import { FOUNDER_STORY_BASE, episodes as founderEpisodes, founderSheets } from '@/components/corp/founderStoryData';
import type { EmoId } from '@/components/corp/GeuttunStoryMotion';
import type { ToonFx, ToonPanel } from '@/components/corp/productDevStory';
import type { WebtoonCatalog, WebtoonCut, WebtoonEpisode, WebtoonEpisodeInfo, WebtoonSeries, WebtoonSticker } from '@/lib/server/webtoon-library';
import { TOON_EPISODES } from '../storyData';

export type { WebtoonCatalog, WebtoonCut, WebtoonEpisode, WebtoonEpisodeInfo, WebtoonSeries, WebtoonSticker };
export type ReadMode = WebtoonSeries['mode'];

/* ───────── 읽는 화면이 쓰는 모양 ───────── */

export type ReaderCut = Omit<WebtoonCut, 'path' | 'token'>;
export type ReaderSeries = Pick<WebtoonSeries, 'id' | 'title' | 'summary' | 'genre' | 'status' | 'color' | 'mascot' | 'mode'> & {
  cover: string | null;
  /** 코드에 들어 있는 기본 작품. 작업실에서 고칠 수 없다 */
  builtin?: boolean;
  hidden?: boolean;
};
export type ReaderEpisode = {
  id: string; seriesId: string; number: number; title: string; note: string;
  mode: ReadMode; gap: WebtoonEpisode['gap']; thumb: string | null; cutCount: number; publishedAt: number;
  hidden?: boolean;
  /** 올린 웹툰은 열 때 읽어 온다 */
  cuts: ReaderCut[] | null;
};
export type Shelf = { series: ReaderSeries[]; episodes: ReaderEpisode[] };

/* ───────── 고를 수 있는 연출 ───────── */

type Named<T extends string> = readonly { id: T; label: string }[];

export const STATUS_LABEL: Record<WebtoonSeries['status'], string> = { ongoing: '연재 중', rest: '휴재', done: '완결' };
export const ENTERS: Named<WebtoonCut['enter']> = [
  { id: 'none', label: '없음' }, { id: 'rise', label: '떠오르기' }, { id: 'left', label: '왼쪽에서' }, { id: 'right', label: '오른쪽에서' },
  { id: 'drop', label: '뚝 떨어지기' }, { id: 'zoom', label: '확 다가오기' }, { id: 'pop', label: '톡 튀어나오기' },
];
export const CAMERAS: Named<WebtoonCut['camera']> = [
  { id: 'none', label: '고정' }, { id: 'in', label: '천천히 확대' }, { id: 'out', label: '천천히 축소' }, { id: 'left', label: '왼쪽으로' },
  { id: 'right', label: '오른쪽으로' }, { id: 'up', label: '위로' }, { id: 'down', label: '아래로' },
];
export const EFFECTS: Named<WebtoonCut['fx'][number]> = [
  { id: 'shake', label: '흔들림' }, { id: 'flash', label: '번쩍' }, { id: 'focus', label: '집중선' }, { id: 'speed', label: '속도선' },
  { id: 'dark', label: '어둠' }, { id: 'rain', label: '비' }, { id: 'snow', label: '눈' }, { id: 'sparkle', label: '반짝이' }, { id: 'heart', label: '하트' },
];
type Bubble = Extract<WebtoonSticker, { type: 'bubble' }>;
type Sfx = Extract<WebtoonSticker, { type: 'sfx' }>;
export const BUBBLES: Named<Bubble['kind']> = [
  { id: 'speech', label: '말' }, { id: 'shout', label: '외침' }, { id: 'think', label: '생각' }, { id: 'narration', label: '해설' }, { id: 'whisper', label: '속삭임' },
];
export const TAILS: Named<Bubble['tail']> = [
  { id: 'bl', label: '아래 왼쪽' }, { id: 'br', label: '아래 오른쪽' }, { id: 'tl', label: '위 왼쪽' }, { id: 'tr', label: '위 오른쪽' }, { id: 'none', label: '꼬리 없음' },
];
export const TONES: Named<Sfx['tone']> = [
  { id: 'white', label: '흰색' }, { id: 'red', label: '빨강' }, { id: 'yellow', label: '노랑' }, { id: 'green', label: '초록' },
  { id: 'blue', label: '파랑' }, { id: 'pink', label: '분홍' }, { id: 'gold', label: '금색' },
];
export const SERIES_COLORS = ['#ffb04f', '#ffd84d', '#ff8fb8', '#6edfff', '#7be495', '#c4a5ff', '#ff7a6b', '#f4f1e8'] as const;

/* ───────── 기본 작품 ───────── */

const TOON_FX: Record<ToonFx, WebtoonCut['fx'][number] | null> = {
  focus: 'focus', speed: 'speed', shake: 'shake', vibrate: 'shake', punch: 'shake', flash: 'flash', dark: 'dark', sparkle: 'sparkle',
  glowRed: null, glowGreen: null, glowWarm: null,
};
const SFX_SIZE = { s: 4.4, m: 6.6, l: 9.8 } as const;

const toonCut = (panel: ToonPanel, id: string): ReaderCut => ({
  id, src: panel.image, width: 1536, height: 1024, alt: '', joined: false, camera: 'none', enter: panel.enter ?? 'rise',
  fx: [...new Set((panel.fx ?? []).flatMap((fx) => TOON_FX[fx] ?? []))],
  stickers: [
    ...(panel.sfx ?? []).map((sfx, i): WebtoonSticker => ({
      id: `${id}-sfx-${i}`, type: 'sfx', text: sfx.text, x: sfx.x, y: sfx.y, rotate: sfx.rot ?? 0,
      size: SFX_SIZE[sfx.size ?? 'm'] * (sfx.stamp ? 0.74 : 1), tone: sfx.tone ?? 'white', stamp: sfx.stamp ?? false,
    })),
    ...(panel.bubbles ?? []).map((bubble, i): WebtoonSticker => ({
      id: `${id}-say-${i}`, type: 'bubble', text: bubble.text, x: bubble.x, y: bubble.y, size: bubble.w ?? 56,
      kind: bubble.kind ?? 'speech', tail: bubble.kind === 'narration' ? 'none' : bubble.tail ?? 'none',
    })),
  ],
});

const FOUNDER_COLORS = ['#f5b942', '#f0895a', '#5fb3f0', '#8b7cf6', '#4fc48a'] as const;
const founderImage = (file: string) => `${FOUNDER_STORY_BASE}/book/${file}.webp`;

/** 코드에 들어 있는 작품 두 편. 올린 시리즈와 같은 화면에서 읽는다. */
export const BUILTIN_SHELF: Shelf = {
  series: [
    {
      id: 'founder', builtin: true, title: '창업배경', genre: '실화', status: 'done', color: FOUNDER_COLORS[0], mascot: 'coffee', mode: 'flip',
      summary: '화장실 있는 방, 내 오토바이, 그리고 한 대의 컴퓨터. 다시 살기 시작한 시간을 책 한 권에 담았습니다.', cover: founderImage('episode-1'),
    },
    {
      id: 'dev-survival', builtin: true, title: '그뚠이 개발 생존기', genre: '네 컷', status: 'done', color: '#6edfff', mascot: 'work', mode: 'scroll',
      summary: '“3일이면 끝나요”로 시작한 앱 하나가 완성되기까지. 네 컷마다 살아 움직이는 개발 지옥입니다.', cover: TOON_EPISODES[0].panels[3].image,
    },
  ],
  episodes: [
    ...founderEpisodes.map((episode, index): ReaderEpisode => {
      const sheets = founderSheets.filter((sheet) => sheet.episode === index + 1);
      return {
        id: `founder-${index + 1}`, seriesId: 'founder', number: index + 1, title: episode.title, note: episode.description, mode: 'flip', gap: 'small',
        thumb: founderImage(`guide-${index + 1}`), cutCount: sheets.length, publishedAt: 0,
        cuts: sheets.map((sheet) => ({
          id: `founder-${sheet.file}`, src: founderImage(sheet.file), width: 1024, height: 1536, joined: false,
          alt: `${sheet.label}, ${sheet.title}. ${sheet.summary}`, enter: 'rise', camera: 'none', fx: [], stickers: [],
        })),
      };
    }),
    ...TOON_EPISODES.map((scene): ReaderEpisode => ({
      id: scene.id, seriesId: 'dev-survival', number: scene.episode, title: scene.title, note: scene.description, mode: 'scroll', gap: 'small',
      thumb: scene.panels[3].image, cutCount: scene.panels.length, publishedAt: 0,
      cuts: scene.panels.map((panel, index) => toonCut(panel, `${scene.id}-${index + 1}`)),
    })),
  ],
};

/* ───────── 올린 작품을 읽는 모양으로 ───────── */

export function toReaderEpisode(episode: WebtoonEpisodeInfo & { cuts?: WebtoonCut[] }, series: Pick<WebtoonSeries, 'mode'>): ReaderEpisode {
  return {
    id: episode.id, seriesId: episode.seriesId, number: episode.number, title: episode.title, note: episode.note, gap: episode.gap,
    mode: episode.mode === 'series' ? series.mode : episode.mode,
    thumb: episode.thumb?.src ?? null, cutCount: episode.cutCount, publishedAt: episode.publishedAt,
    hidden: !episode.published, cuts: episode.cuts ?? null,
  };
}

/** 올린 시리즈를 앞에, 기본 작품을 뒤에 둔 책장 */
export function buildShelf(catalog: WebtoonCatalog | undefined): Shelf {
  if (!catalog) return BUILTIN_SHELF;
  const series = catalog.series.map((item): ReaderSeries => ({
    id: item.id, title: item.title, summary: item.summary, genre: item.genre, status: item.status, color: item.color, mascot: item.mascot as EmoId,
    mode: item.mode, hidden: !item.published,
    cover: item.cover?.src ?? catalog.episodes.find((episode) => episode.seriesId === item.id)?.thumb?.src ?? null,
  }));
  const modes = new Map(catalog.series.map((item) => [item.id, item]));
  return {
    series: [...series, ...BUILTIN_SHELF.series],
    episodes: [
      ...catalog.episodes.flatMap((episode) => {
        const owner = modes.get(episode.seriesId);
        return owner ? [toReaderEpisode(episode, owner)] : [];
      }),
      ...BUILTIN_SHELF.episodes,
    ],
  };
}

/** 긴 원고를 나눈 조각은 따로 움직이면 이음매가 벌어진다. 이어진 컷은 가만히 둔다. */
export const steady = (cut: ReaderCut, next: ReaderCut | undefined): ReaderCut =>
  (cut.joined || next?.joined ? { ...cut, enter: 'none', camera: 'none' } : cut);

export const episodesOf = (shelf: Shelf, seriesId: string) => shelf.episodes.filter((episode) => episode.seriesId === seriesId);
