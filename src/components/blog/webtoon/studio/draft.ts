import { CAMERAS, ENTERS, type WebtoonCut, type WebtoonSticker } from '../webtoonModel';
import type { UploadedCut } from '@/lib/server/webtoon-library';

export const newId = () => crypto.randomUUID();

export const cutFromUpload = ({ joined, ...image }: UploadedCut): WebtoonCut => ({
  ...image, id: newId(), alt: '', joined, enter: joined ? 'none' : 'rise', camera: 'none', fx: [], stickers: [],
});

export const newSticker = (type: WebtoonSticker['type']): WebtoonSticker => {
  const id = newId();
  if (type === 'geuttun') return { id, type, emo: 'base', x: 60, y: 48, size: 34, line: '' };
  if (type === 'sfx') return { id, type, text: '두둥', x: 52, y: 10, size: 11, rotate: -8, tone: 'yellow', stamp: false };
  return { id, type, text: '말풍선', x: 7, y: 8, size: 56, kind: 'speech', tail: 'bl' };
};

/* ───────── 한 번에 연출 넣기: 말풍선과 그뚠이는 건드리지 않는다 ───────── */

type Motion = Pick<WebtoonCut, 'enter' | 'camera' | 'fx'>;
export type PresetId = 'calm' | 'lively' | 'none';
export const PRESETS: readonly { id: PresetId; label: string; hint: string }[] = [
  { id: 'calm', label: '잔잔하게', hint: '떠오르며 천천히 확대' },
  { id: 'lively', label: '역동적으로', hint: '컷마다 다른 등장과 효과' },
  { id: 'none', label: '연출 빼기', hint: '그림만 그대로' },
];
const LIVELY: readonly Motion[] = [
  { enter: 'zoom', camera: 'in', fx: ['focus'] }, { enter: 'left', camera: 'none', fx: ['speed'] }, { enter: 'right', camera: 'left', fx: [] },
  { enter: 'pop', camera: 'none', fx: ['sparkle'] }, { enter: 'rise', camera: 'out', fx: [] }, { enter: 'drop', camera: 'none', fx: ['shake'] },
];
const motionOf = (preset: PresetId, index: number): Motion => {
  if (preset === 'none') return { enter: 'none', camera: 'none', fx: [] };
  if (preset === 'calm') return { enter: 'rise', camera: index % 2 ? 'out' : 'in', fx: [] };
  return LIVELY[index % LIVELY.length] ?? LIVELY[0];
};
export function applyPreset(cuts: readonly WebtoonCut[], preset: PresetId): WebtoonCut[] {
  let count = -1;
  return cuts.map((cut, index) => {
    const tied = cut.joined || cuts[index + 1]?.joined;
    if (!cut.joined) count += 1;
    return tied ? { ...cut, enter: 'none', camera: 'none', fx: [] } : { ...cut, ...motionOf(preset, count), fx: [...motionOf(preset, count).fx] };
  });
}

const label = <T extends string>(list: readonly { id: T; label: string }[], id: T) => list.find((item) => item.id === id)?.label ?? '';
/** 컷 목록에서 한눈에 보는 연출 요약 */
export const motionSummary = (cut: WebtoonCut) => [
  cut.joined ? '앞 컷과 이어짐' : '', cut.enter !== 'none' ? label(ENTERS, cut.enter) : '', cut.camera !== 'none' ? label(CAMERAS, cut.camera) : '',
  cut.fx.length ? `효과 ${cut.fx.length}` : '', cut.stickers.length ? `얹은 것 ${cut.stickers.length}` : '',
].filter(Boolean).join(' · ') || '연출 없음';
