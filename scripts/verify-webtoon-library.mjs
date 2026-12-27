// 그뚠웹툰 저장소 검사: 두 서버의 사본이 같은지, 함수 빌드(CommonJS)에서 그림이 실제로 저장되는지, 긴 원고를 어디서 나누는지 본다.
import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import { createRequire } from 'node:module';
import ts from 'typescript';

const require = createRequire(import.meta.url);
const read = (path) => readFile(new URL(`../${path}`, import.meta.url), 'utf8').then((text) => text.replaceAll('\r\n', '\n'));
const [site, functions, hostingApi, hostingRoutes, publicRoute, adminRoute, imageRoute, boundary, rules] = await Promise.all([
  'src/lib/server/webtoon-library.ts', 'functions/src/api/webtoonLibrary.ts', 'functions/src/api/hostingApi.ts', 'functions/src/api/hostingWebtoonRoutes.ts',
  'src/app/api/webtoon/route.ts', 'src/app/api/admin/webtoon/route.ts', 'src/app/api/admin/webtoon/images/route.ts', 'docs/api-runtime-boundary.json', 'firestore.rules',
].map(read));

assert.equal(site, functions, 'webtoon-library.ts and webtoonLibrary.ts must stay identical');

for (const route of ['/api/webtoon', '/api/admin/webtoon', '/api/admin/webtoon/images']) {
  assert.ok(hostingApi.includes(`'${route}'`), `${route} must be registered in hostingApi`);
  assert.ok(boundary.includes(route.slice('/api/'.length)), `${route} must be classified in the runtime boundary`);
}
// 관리 경로는 두 서버 모두 관리자 확인을 거친다. 공개 경로는 공개한 것만 읽는다.
for (const source of [adminRoute, imageRoute]) assert.match(source, /requireWebtoonAdmin\(/);
assert.equal(hostingRoutes.match(/await requireAdmin\(req\)/g)?.length, 2);
assert.doesNotMatch(publicRoute, /, true\)/);
assert.doesNotMatch(hostingRoutes.split('handleAdminWebtoon')[0], /, true\)/);
// 브라우저가 저장소를 직접 읽거나 쓰는 규칙은 두지 않는다.
assert.doesNotMatch(rules, /webtoon(Series|Episodes)/);

/* 함수와 같은 CommonJS 로 바꿔, esModuleInterop 없이 실제 sharp 와 zod 로 돌린다. */
const { outputText } = ts.transpileModule(functions, {
  compilerOptions: { target: ts.ScriptTarget.ES2017, module: ts.ModuleKind.CommonJS, esModuleInterop: false },
});
const library = {};
new Function('exports', 'require', outputText)(library, require);
const { planSlices, saveImage, WebtoonActionSchema, WebtoonError } = library;

const rows = (height, gutters, fill = 200) => {
  const list = new Uint8Array(height).fill(fill);
  for (const [from, to] of gutters) list.fill(0, from, to);
  return list;
};
assert.deepEqual(planSlices(rows(1700, []), 800), [{ at: 0, joined: false }], 'a page-shaped cut stays whole');
assert.deepEqual(planSlices(rows(3000, [[1090, 1130], [2050, 2090]]), 800), [{ at: 0, joined: false }, { at: 1110, joined: false }, { at: 2070, joined: false }].slice(0, 3), 'cuts split at blank rows');
const solid = planSlices(rows(4000, []), 800);
assert.ok(solid.length > 1 && solid.slice(1).every((slice) => slice.joined), 'art without blank rows stays joined');
for (const plan of [solid, planSlices(rows(9000, [[700, 710], [3000, 3080], [8900, 8990]]), 700)]) {
  assert.ok(plan.every((slice, index) => index === 0 || slice.at > plan[index - 1].at), 'slices move forward');
}

const saved = [];
const bucket = { name: 'test-bucket', file: (path) => ({ save: async (data, options) => { saved.push({ path, data, options }); } }) };
const sharp = require('sharp');
const art = await sharp({ create: { width: 2000, height: 1000, channels: 3, background: '#cc4422' } }).png().toBuffer();
const owner = 'verify-owner-1';
const [cut] = await saveImage({ bucket }, owner, 'cut', art);
assert.deepEqual([cut.width, cut.height, cut.joined, saved.length], [1600, 800, false, 1]);
assert.match(cut.path, /^webtoon\/verify-owner-1\/[0-9a-f-]{36}\.webp$/);
assert.equal((await sharp(saved[0].data).metadata()).format, 'webp');
assert.ok(cut.src.includes(encodeURIComponent(cut.path)) && cut.src.endsWith(`token=${cut.token}`));
await assert.rejects(saveImage({ bucket }, owner, 'cut', Buffer.from('not an image')), (error) => error instanceof WebtoonError && error.status === 415);
await assert.rejects(saveImage({ bucket }, '../escape', 'cut', art), (error) => error.status === 400);

const { src: _src, ...image } = cut;
const episode = {
  id: owner, seriesId: 'verify-series-1', number: 1, title: '검사', mode: 'series', gap: 'small', published: true, thumbCutId: null,
  cuts: [{ ...image, id: 'verify-cut-1', enter: 'rise', camera: 'in', fx: ['rain', 'rain'], stickers: [{ id: 'verify-sticker', type: 'geuttun', emo: 'shock', x: 10, y: 10, size: 30 }] }],
};
const parse = (value) => WebtoonActionSchema.safeParse({ action: 'episode.save', revision: 0, episode: value });
const parsed = parse(episode);
assert.ok(parsed.success);
assert.deepEqual(parsed.data.episode.cuts[0].fx, ['rain']);
assert.ok(!parse({ ...episode, cuts: [{ ...episode.cuts[0], path: 'users/someone/private.webp' }] }).success, 'only webtoon images are accepted');
assert.ok(!WebtoonActionSchema.safeParse({ action: 'series.delete', id: owner }).success, 'deleting a series needs the confirmed count');

console.log('webtoon library verified');
