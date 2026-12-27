// 그뚠웹툰 저장소: 시리즈와 웹툰(한 화)을 Firestore에, 그림을 Storage에 둔다.
// src/lib/server/webtoon-library.ts 와 functions/src/api/webtoonLibrary.ts 는 같은 내용이어야 한다
// (scripts/verify-webtoon-library.mjs 가 비교한다). 브라우저는 이 저장소를 직접 읽거나 쓰지 않는다.
import { randomUUID } from 'node:crypto';
import { FieldValue, type DocumentData, type Firestore } from 'firebase-admin/firestore';
import type { Storage } from 'firebase-admin/storage';
import * as sharpModule from 'sharp';
import { z } from 'zod';

// 웹 서버는 default 로, 함수 빌드(CommonJS)는 모듈 자체로 sharp 를 준다.
const sharp = sharpModule.default ?? (sharpModule as unknown as typeof sharpModule.default);

type Bucket = ReturnType<Storage['bucket']>;
export type WebtoonStore = { db: Firestore; bucket: Bucket };

export class WebtoonError extends Error {
  constructor(public readonly status: number, message: string) {
    super(message);
    this.name = 'WebtoonError';
  }
}

const SERIES = 'webtoonSeries';
const EPISODES = 'webtoonEpisodes';
const FOLDER = 'webtoon';
/** 공개 목록을 가까운 서버가 대신 들고 있는 시간. 고친 내용은 늦어도 이 시간 뒤에 독자에게 보인다. */
export const WEBTOON_PUBLIC_CACHE = 'public, max-age=0, s-maxage=60';
export const WEBTOON_IMAGE_LIMIT = 25 * 1024 * 1024;

/* ───────── 저장 형식 ───────── */

const EMOTES = [
  'base', 'hello', 'ok', 'lol', 'angry', 'cry', 'heart', 'sleep', 'eat', 'work',
  'run', 'bow', 'shock', 'think', 'dance', 'no', 'fighting', 'phone', 'coffee', 'wallet',
] as const;
const Id = z.string().regex(/^[a-z0-9][a-z0-9-]{7,63}$/);
const Percent = z.number().min(-20).max(110);
const StickerBase = { id: Id, x: Percent, y: Percent };

const StickerSchema = z.discriminatedUnion('type', [
  z.object({
    ...StickerBase, type: z.literal('geuttun'),
    emo: z.enum(EMOTES), size: z.number().min(8).max(90), line: z.string().trim().max(60).default(''),
  }),
  z.object({
    ...StickerBase, type: z.literal('bubble'),
    text: z.string().trim().min(1).max(160), size: z.number().min(12).max(96),
    kind: z.enum(['speech', 'shout', 'think', 'narration', 'whisper']),
    tail: z.enum(['bl', 'br', 'tl', 'tr', 'none']),
  }),
  z.object({
    ...StickerBase, type: z.literal('sfx'),
    text: z.string().trim().min(1).max(24), size: z.number().min(3).max(30), rotate: z.number().min(-45).max(45),
    tone: z.enum(['white', 'red', 'yellow', 'green', 'blue', 'pink', 'gold']), stamp: z.boolean().default(false),
  }),
]);

const ImageSchema = z.object({
  path: z.string().regex(/^webtoon\/[a-z0-9-]{8,64}\/[0-9a-f-]{36}\.(webp|gif)$/),
  token: z.uuid(),
  width: z.int().min(1).max(20_000),
  height: z.int().min(1).max(20_000),
});

const CutSchema = ImageSchema.extend({
  id: Id,
  alt: z.string().trim().max(300).default(''),
  /** 긴 원고를 나눈 조각처럼 앞 컷과 틈 없이 이어진다 */
  joined: z.boolean().default(false),
  enter: z.enum(['none', 'rise', 'left', 'right', 'drop', 'zoom', 'pop']),
  camera: z.enum(['none', 'in', 'out', 'left', 'right', 'up', 'down']),
  fx: z.array(z.enum(['shake', 'flash', 'focus', 'speed', 'dark', 'rain', 'snow', 'sparkle', 'heart'])).max(3)
    .transform((list) => [...new Set(list)]),
  stickers: z.array(StickerSchema).max(8),
});

const SeriesSchema = z.object({
  id: Id,
  title: z.string().trim().min(1).max(60),
  summary: z.string().trim().max(300).default(''),
  genre: z.string().trim().max(20).default(''),
  status: z.enum(['ongoing', 'rest', 'done']),
  color: z.string().regex(/^#[0-9a-f]{6}$/),
  mascot: z.enum(EMOTES),
  mode: z.enum(['scroll', 'flip']),
  published: z.boolean(),
  cover: ImageSchema.nullable(),
});

const EpisodeSchema = z.object({
  id: Id,
  seriesId: Id,
  number: z.int().min(0).max(9999),
  title: z.string().trim().min(1).max(80),
  note: z.string().trim().max(500).default(''),
  mode: z.enum(['series', 'scroll', 'flip']),
  gap: z.enum(['none', 'small', 'wide']),
  published: z.boolean(),
  thumbCutId: Id.nullable(),
  cuts: z.array(CutSchema).max(200),
});

export const WebtoonActionSchema = z.discriminatedUnion('action', [
  z.object({ action: z.literal('series.save'), revision: z.int().min(0), series: SeriesSchema }),
  z.object({ action: z.literal('series.order'), ids: z.array(Id).min(1).max(200) }),
  z.object({ action: z.literal('series.delete'), id: Id, episodes: z.int().min(0) }),
  z.object({ action: z.literal('episode.save'), revision: z.int().min(0), episode: EpisodeSchema }),
  z.object({ action: z.literal('episode.delete'), id: Id }),
  z.object({ action: z.literal('images.discard'), ownerId: Id, paths: z.array(ImageSchema.shape.path).min(1).max(400) }),
]);
export type WebtoonAction = z.infer<typeof WebtoonActionSchema>;

type StoredImage = z.infer<typeof ImageSchema>;
export type WebtoonImage = StoredImage & { src: string };
export type WebtoonSticker = z.infer<typeof StickerSchema>;
export type WebtoonCut = z.infer<typeof CutSchema> & { src: string };
export type WebtoonSeries = Omit<z.infer<typeof SeriesSchema>, 'cover'> & {
  cover: WebtoonImage | null; order: number; revision: number; updatedAt: number;
};
export type WebtoonEpisodeInfo = Omit<z.infer<typeof EpisodeSchema>, 'cuts' | 'thumbCutId'> & {
  thumb: WebtoonImage | null; cutCount: number; revision: number; publishedAt: number; updatedAt: number;
};
export type WebtoonEpisode = WebtoonEpisodeInfo & { thumbCutId: string | null; cuts: WebtoonCut[] };
export type WebtoonCatalog = { series: WebtoonSeries[]; episodes: WebtoonEpisodeInfo[] };
export type UploadedCut = WebtoonImage & { joined: boolean };

/* ───────── 읽기 ───────── */

function imageUrl(bucket: Bucket, image: StoredImage): string {
  const emulator = process.env.FIREBASE_STORAGE_EMULATOR_HOST;
  const host = emulator ? `http://${emulator.replace(/^https?:\/\//, '')}` : 'https://firebasestorage.googleapis.com';
  return `${host}/v0/b/${encodeURIComponent(bucket.name)}/o/${encodeURIComponent(image.path)}?alt=media&token=${image.token}`;
}

const withUrl = <T extends StoredImage>(bucket: Bucket, image: T) => ({ ...image, src: imageUrl(bucket, image) });
const millis = (value: unknown): number =>
  (value && typeof (value as { toMillis?: unknown }).toMillis === 'function' ? (value as { toMillis(): number }).toMillis() : 0);

function readSeries(bucket: Bucket, id: string, data: DocumentData): WebtoonSeries {
  const { createdAt: _created, updatedAt, cover, ...rest } = data;
  return { ...rest, id, cover: cover ? withUrl(bucket, cover) : null, updatedAt: millis(updatedAt) } as WebtoonSeries;
}

function readEpisode(bucket: Bucket, id: string, data: DocumentData): WebtoonEpisodeInfo {
  const { createdAt: _created, cuts: _cuts, thumbCutId: _thumb, updatedAt, publishedAt, thumb, ...rest } = data;
  return {
    ...rest, id, thumb: thumb ? withUrl(bucket, thumb) : null,
    publishedAt: millis(publishedAt), updatedAt: millis(updatedAt),
  } as WebtoonEpisodeInfo;
}

const LIST_FIELDS = [
  'seriesId', 'number', 'title', 'note', 'mode', 'gap', 'published', 'thumb', 'cutCount', 'revision', 'publishedAt', 'updatedAt',
];

/** 시리즈와 화 목록. 공개용은 공개한 시리즈의 공개한 화만 담는다. 컷은 한 화를 열 때 따로 읽는다. */
export async function readCatalog({ db, bucket }: WebtoonStore, everything: boolean): Promise<WebtoonCatalog> {
  const series = db.collection(SERIES);
  const episodes = db.collection(EPISODES).select(...LIST_FIELDS);
  const [seriesSnap, episodeSnap] = await Promise.all([
    everything ? series.get() : series.where('published', '==', true).get(),
    everything ? episodes.get() : episodes.where('published', '==', true).get(),
  ]);
  const list = seriesSnap.docs.map((doc) => readSeries(bucket, doc.id, doc.data()))
    .sort((a, b) => a.order - b.order || a.title.localeCompare(b.title, 'ko'));
  const known = new Set(list.map((item) => item.id));
  return {
    series: list,
    episodes: episodeSnap.docs.map((doc) => readEpisode(bucket, doc.id, doc.data()))
      .filter((episode) => known.has(episode.seriesId))
      .sort((a, b) => a.number - b.number || a.publishedAt - b.publishedAt || a.id.localeCompare(b.id)),
  };
}

export async function readEpisodeById({ db, bucket }: WebtoonStore, id: unknown, everything: boolean): Promise<WebtoonEpisode> {
  const parsed = Id.safeParse(id);
  if (!parsed.success) throw new WebtoonError(400, '웹툰 주소가 올바르지 않습니다.');
  const snap = await db.collection(EPISODES).doc(parsed.data).get();
  const data = snap.data();
  if (!data || (!everything && data.published !== true)) throw new WebtoonError(404, '웹툰을 찾을 수 없습니다.');
  if (!everything) {
    const series = await db.collection(SERIES).doc(data.seriesId).get();
    if (series.data()?.published !== true) throw new WebtoonError(404, '웹툰을 찾을 수 없습니다.');
  }
  return {
    ...readEpisode(bucket, snap.id, data),
    thumbCutId: data.thumbCutId ?? null,
    cuts: (data.cuts as z.infer<typeof CutSchema>[]).map((cut) => withUrl(bucket, cut)),
  };
}

/* ───────── 쓰기 ───────── */

const folderOf = (ownerId: string) => `${FOLDER}/${ownerId}/`;

/** 기록을 먼저 바꾸고 그림은 나중에 지운다. 그림 삭제가 실패해도 화면은 깨지지 않고 파일만 남는다. */
async function dropImages(bucket: Bucket, paths: readonly string[]): Promise<void> {
  const results = await Promise.allSettled(paths.map((path) => bucket.file(path).delete({ ignoreNotFound: true })));
  const failed = results.filter((result) => result.status === 'rejected');
  if (failed.length) console.warn(`[webtoon] ${failed.length} unused images could not be deleted.`);
}

async function dropFolder(bucket: Bucket, ownerId: string): Promise<void> {
  await bucket.deleteFiles({ prefix: folderOf(ownerId), force: true }).catch((error: unknown) => {
    console.warn('[webtoon] Unused image folder could not be deleted:', error);
  });
}

function assertOwned(ownerId: string, images: readonly (StoredImage | null)[]): void {
  if (images.some((image) => image && !image.path.startsWith(folderOf(ownerId)))) {
    throw new WebtoonError(400, '이 웹툰에 올린 그림만 쓸 수 있습니다.');
  }
}

const pathsOf = (data: DocumentData | undefined): string[] => [
  ...(data?.cover ? [data.cover.path as string] : []),
  ...((data?.cuts ?? []) as StoredImage[]).map((cut) => cut.path),
];

const conflict = () => new WebtoonError(409, '다른 창에서 먼저 고친 내용이 있습니다. 새로고침한 뒤 다시 수정해 주세요.');

async function saveSeries({ db, bucket }: WebtoonStore, input: z.infer<typeof SeriesSchema>, revision: number) {
  assertOwned(input.id, [input.cover]);
  const ref = db.collection(SERIES).doc(input.id);
  const { id: _id, ...fields } = input;
  const before = await db.runTransaction(async (transaction) => {
    const [snap, last] = await Promise.all([
      transaction.get(ref),
      transaction.get(db.collection(SERIES).orderBy('order', 'desc').limit(1)),
    ]);
    const current = snap.data();
    if ((current?.revision ?? 0) !== revision) throw conflict();
    transaction.set(ref, {
      ...fields,
      order: current?.order ?? (last.docs[0]?.data().order ?? 0) + 1,
      revision: revision + 1,
      createdAt: current?.createdAt ?? FieldValue.serverTimestamp(),
      updatedAt: FieldValue.serverTimestamp(),
    });
    return current;
  });
  await dropImages(bucket, pathsOf(before).filter((path) => path !== input.cover?.path));
  return { id: input.id, revision: revision + 1 };
}

async function orderSeries({ db }: WebtoonStore, ids: readonly string[]) {
  if (new Set(ids).size !== ids.length) throw new WebtoonError(400, '시리즈 순서가 올바르지 않습니다.');
  await db.runTransaction(async (transaction) => {
    const all = await transaction.get(db.collection(SERIES).select());
    if (all.size !== ids.length || all.docs.some((doc) => !ids.includes(doc.id))) throw conflict();
    ids.forEach((id, index) => transaction.update(db.collection(SERIES).doc(id), { order: index + 1 }));
  });
  return { ids };
}

async function deleteSeries({ db, bucket }: WebtoonStore, id: string, expected: number) {
  const ref = db.collection(SERIES).doc(id);
  const removed = await db.runTransaction(async (transaction) => {
    const [snap, episodes] = await Promise.all([
      transaction.get(ref),
      transaction.get(db.collection(EPISODES).where('seriesId', '==', id).select('title')),
    ]);
    if (!snap.exists) throw new WebtoonError(404, '이미 지워진 시리즈입니다.');
    // 확인 창에서 본 편수와 다르면, 그사이 올라온 웹툰까지 지우지 않는다.
    if (episodes.size !== expected) throw conflict();
    if (episodes.size > 400) throw new WebtoonError(400, '웹툰이 너무 많습니다. 웹툰을 먼저 나눠서 지워 주세요.');
    episodes.docs.forEach((doc) => transaction.delete(doc.ref));
    transaction.delete(ref);
    return { title: snap.data()?.title as string, episodeIds: episodes.docs.map((doc) => doc.id) };
  });
  await Promise.all([id, ...removed.episodeIds].map((owner) => dropFolder(bucket, owner)));
  return { id, title: removed.title, episodes: removed.episodeIds.length };
}

async function saveEpisode({ db, bucket }: WebtoonStore, input: z.infer<typeof EpisodeSchema>, revision: number) {
  assertOwned(input.id, input.cuts);
  if (input.published && !input.cuts.length) throw new WebtoonError(400, '그림을 한 장 이상 올려야 공개할 수 있습니다.');
  if (new Set(input.cuts.map((cut) => cut.id)).size !== input.cuts.length) throw new WebtoonError(400, '컷 정보가 겹칩니다.');
  if (Buffer.byteLength(JSON.stringify(input)) > 800_000) throw new WebtoonError(413, '한 화에 담긴 내용이 너무 많습니다. 두 화로 나눠 주세요.');
  const ref = db.collection(EPISODES).doc(input.id);
  const { id: _id, ...fields } = input;
  const chosen = input.cuts.find((cut) => cut.id === input.thumbCutId) ?? input.cuts[0];
  const thumb = chosen ? { path: chosen.path, token: chosen.token, width: chosen.width, height: chosen.height } : null;
  const before = await db.runTransaction(async (transaction) => {
    const [snap, series] = await Promise.all([transaction.get(ref), transaction.get(db.collection(SERIES).doc(input.seriesId))]);
    if (!series.exists) throw new WebtoonError(404, '시리즈가 지워졌습니다. 다른 시리즈를 골라 주세요.');
    const current = snap.data();
    if ((current?.revision ?? 0) !== revision) throw conflict();
    transaction.set(ref, {
      ...fields,
      thumb,
      cutCount: input.cuts.length,
      revision: revision + 1,
      publishedAt: input.published ? current?.publishedAt ?? FieldValue.serverTimestamp() : current?.publishedAt ?? null,
      createdAt: current?.createdAt ?? FieldValue.serverTimestamp(),
      updatedAt: FieldValue.serverTimestamp(),
    });
    return current;
  });
  const kept = new Set(input.cuts.map((cut) => cut.path));
  await dropImages(bucket, pathsOf(before).filter((path) => !kept.has(path)));
  return { id: input.id, revision: revision + 1 };
}

async function deleteEpisode({ db, bucket }: WebtoonStore, id: string) {
  const ref = db.collection(EPISODES).doc(id);
  const title = await db.runTransaction(async (transaction) => {
    const snap = await transaction.get(ref);
    if (!snap.exists) throw new WebtoonError(404, '이미 지워진 웹툰입니다.');
    transaction.delete(ref);
    return snap.data()?.title as string;
  });
  await dropFolder(bucket, id);
  return { id, title };
}

/** 저장하지 않고 닫은 편집 창의 그림을 지운다. 이미 저장된 그림은 건드리지 않는다. */
async function discardImages({ db, bucket }: WebtoonStore, ownerId: string, paths: readonly string[]) {
  const [series, episode] = await Promise.all([db.collection(SERIES).doc(ownerId).get(), db.collection(EPISODES).doc(ownerId).get()]);
  const used = new Set([...pathsOf(series.data()), ...pathsOf(episode.data())]);
  const unused = paths.filter((path) => path.startsWith(folderOf(ownerId)) && !used.has(path));
  await dropImages(bucket, unused);
  return { removed: unused.length };
}

export type WebtoonLog = { action: string; id: string; label: string; summary: string };

/** 관리자가 누른 일 하나를 처리하고, 활동 기록에 남길 내용을 함께 돌려준다. */
export async function runWebtoonAction(store: WebtoonStore, action: WebtoonAction): Promise<{ result: Record<string, unknown>; log: WebtoonLog | null }> {
  switch (action.action) {
    case 'series.save': {
      const result = await saveSeries(store, action.series, action.revision);
      return { result, log: { action: 'webtoon.series.save', id: result.id, label: action.series.title, summary: action.revision ? '웹툰 시리즈를 수정했습니다.' : '웹툰 시리즈를 추가했습니다.' } };
    }
    case 'series.order':
      return { result: await orderSeries(store, action.ids), log: null };
    case 'series.delete': {
      const result = await deleteSeries(store, action.id, action.episodes);
      return { result, log: { action: 'webtoon.series.delete', id: result.id, label: result.title, summary: `웹툰 시리즈와 웹툰 ${result.episodes}편을 삭제했습니다.` } };
    }
    case 'episode.save': {
      const result = await saveEpisode(store, action.episode, action.revision);
      return { result, log: { action: 'webtoon.episode.save', id: result.id, label: action.episode.title, summary: `웹툰을 ${action.revision ? '수정' : '등록'}했습니다(${action.episode.published ? '공개' : '비공개'}).` } };
    }
    case 'episode.delete': {
      const result = await deleteEpisode(store, action.id);
      return { result, log: { action: 'webtoon.episode.delete', id: result.id, label: result.title, summary: '웹툰을 삭제했습니다.' } };
    }
    case 'images.discard':
      return { result: await discardImages(store, action.ownerId, action.paths), log: null };
  }
}

/* ───────── 그림 올리기 ───────── */

const MAX_WIDTH = 1600;
const MAX_PIXELS = 60_000_000;
const MAX_PIECES = 60;

/**
 * 긴 원고를 나눌 자리. 컷 사이의 한 색으로 된 빈 줄을 먼저 찾고, 없을 때만 그림 중간을 자른다.
 * rows[y] 는 그 줄에서 가장 밝은 점과 어두운 점의 차이다. 돌려주는 at 은 조각의 시작, joined 는 그림 중간에서 이어진 조각인지다.
 */
export function planSlices(rows: ArrayLike<number>, width: number): { at: number; joined: boolean }[] {
  const height = rows.length;
  if (height <= width * 2.2) return [{ at: 0, joined: false }];
  const need = Math.max(6, Math.round(width * 0.012));
  const gutters: number[] = [];
  let run = 0;
  for (let y = 0; y <= height; y += 1) {
    if (y < height && (rows[y] ?? 255) <= 10) { run += 1; continue; }
    if (run >= need) gutters.push(y - Math.round(run / 2));
    run = 0;
  }
  const slices = [{ at: 0, joined: false }];
  let start = 0;
  while (height - start > width * 2.2) {
    const low = start + width * 0.45;
    const ideal = start + width * 1.4;
    const high = start + width * 2.2;
    const spots = gutters.filter((y) => y >= low && y <= high && height - y >= width * 0.2);
    const best = spots.sort((a, b) => Math.abs(a - ideal) - Math.abs(b - ideal))[0];
    start = best ?? Math.round(start + width * 1.6);
    slices.push({ at: start, joined: best === undefined });
  }
  return slices;
}

async function putImage(bucket: Bucket, ownerId: string, data: Buffer, type: 'webp' | 'gif', width: number, height: number, joined: boolean): Promise<UploadedCut> {
  const image = { path: `${folderOf(ownerId)}${randomUUID()}.${type}`, token: randomUUID(), width, height };
  await bucket.file(image.path).save(data, {
    resumable: false,
    metadata: {
      contentType: `image/${type}`,
      cacheControl: 'public, max-age=31536000, immutable',
      metadata: { firebaseStorageDownloadTokens: image.token },
    },
  });
  return { ...withUrl(bucket, image), joined };
}

/** 올린 그림을 웹용으로 줄여 저장한다. 촬영 정보는 빠지고, 움직이는 그림은 그대로 두며, 긴 원고는 여러 컷이 된다. */
export async function saveImage({ bucket }: WebtoonStore, owner: unknown, purpose: unknown, input: Buffer): Promise<UploadedCut[]> {
  const ownerId = Id.safeParse(owner);
  if (!ownerId.success) throw new WebtoonError(400, '그림을 올릴 웹툰이 올바르지 않습니다.');
  if (!input.length) throw new WebtoonError(400, '그림 파일이 비어 있습니다.');
  if (input.length > WEBTOON_IMAGE_LIMIT) throw new WebtoonError(413, '그림 한 장은 25MB까지 올릴 수 있습니다.');
  const meta = await sharp(input, { limitInputPixels: MAX_PIXELS }).metadata().catch(() => null);
  if (!meta?.width || !meta.height || !['webp', 'jpeg', 'png', 'gif'].includes(meta.format ?? '')) {
    throw new WebtoonError(415, 'JPG, PNG, WebP, GIF 그림만 올릴 수 있습니다.');
  }

  const pages = meta.pages ?? 1;
  if (pages > 1 && purpose !== 'cover') {
    if (pages > 150) throw new WebtoonError(413, '움직이는 그림은 150장면까지 올릴 수 있습니다.');
    const height = meta.pageHeight ?? Math.round(meta.height / pages);
    const type = meta.format === 'gif' ? 'gif' : 'webp';
    return [await putImage(bucket, ownerId.data, input, type, meta.width, height, false)];
  }

  const base = sharp(input, { limitInputPixels: MAX_PIXELS }).rotate();
  if (purpose === 'cover') {
    const { data, info } = await base.resize({ width: 960, height: 1280, fit: 'inside', withoutEnlargement: true })
      .webp({ quality: 84, smartSubsample: true }).toBuffer({ resolveWithObject: true });
    return [await putImage(bucket, ownerId.data, data, 'webp', info.width, info.height, false)];
  }

  const { data, info } = await base.resize({ width: MAX_WIDTH, withoutEnlargement: true })
    .flatten({ background: '#ffffff' }).toColourspace('srgb').raw().toBuffer({ resolveWithObject: true });
  const raw = { width: info.width, height: info.height, channels: info.channels };
  const rowBytes = info.width * info.channels;
  const step = Math.max(1, Math.floor(info.width / 160)) * info.channels;
  const rows = new Uint8Array(info.height);
  for (let y = 0; y < info.height; y += 1) {
    let low = 255;
    let high = 0;
    for (let x = y * rowBytes; x < (y + 1) * rowBytes; x += step) {
      for (let channel = 0; channel < info.channels; channel += 1) {
        const value = data[x + channel] ?? 0;
        if (value < low) low = value;
        if (value > high) high = value;
      }
    }
    rows[y] = high - low;
  }
  const slices = planSlices(rows, info.width);
  if (slices.length > MAX_PIECES) throw new WebtoonError(413, '원고가 너무 깁니다. 두 파일로 나눠서 올려 주세요.');
  const cuts: UploadedCut[] = [];
  for (let index = 0; index < slices.length; index += 4) {
    cuts.push(...await Promise.all(slices.slice(index, index + 4).map(async ({ at, joined }, offset) => {
      const height = (slices[index + offset + 1]?.at ?? info.height) - at;
      const piece = await sharp(data, { raw, limitInputPixels: false })
        .extract({ left: 0, top: at, width: info.width, height })
        .webp({ quality: 86, smartSubsample: true }).toBuffer();
      return putImage(bucket, ownerId.data, piece, 'webp', info.width, height, joined);
    })));
  }
  return cuts;
}
