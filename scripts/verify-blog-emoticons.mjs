// node scripts/verify-blog-emoticons.mjs [--write-posters]
// 작품 순서나 대표 시점을 바꾸면 같은 플레이어로 미리보기 시트도 갱신한다.
import assert from 'node:assert/strict';
import { readFile, writeFile } from 'node:fs/promises';
import path from 'node:path';
import { build } from 'esbuild';
import { chromium } from 'playwright-core';

const folder = 'src/app/blog/_emoticons';
const posters = path.join(folder, 'posters.webp');
const original = JSON.parse(await readFile('public/images/corp/story/emoticons/emoticons.json', 'utf8'));
const { outputFiles } = await build({
  stdin: {
    contents: `export { motionPacks } from './clips'; export * from './collection'; export { loadClip } from './motion';`,
    resolveDir: path.resolve(folder),
  },
  bundle: true, write: false, globalName: 'library',
});

const executablePath = process.env.CHROME_PATH || process.env.PLAYWRIGHT_CHROMIUM_EXECUTABLE_PATH;
const channel = !executablePath && process.platform === 'win32' ? 'chrome' : undefined;
const browser = await chromium.launch({ executablePath, channel });
try {
  const page = await browser.newPage();
  await page.route('**/*', route => {
    const { pathname } = new URL(route.request().url());
    if (pathname === '/') return route.fulfill({ contentType: 'text/html', body: '<!doctype html>' });
    if (pathname === '/posters.webp') return route.fulfill({ path: posters });
    if (/^\/images\/corp\/[a-z0-9/-]+\.webp$/.test(pathname)) return route.fulfill({ path: 'public' + pathname });
    return route.abort();
  });
  await page.goto('http://localhost/');
  await page.addScriptTag({ content: outputFiles[0].text });
  const { motionPacks, PACK_SIZE, PACK_NAMES, STORY_EMOTICON_COUNT } = await page.evaluate(() => window.library);
  const clips = motionPacks.flat();
  const ids = [...original.items, ...clips].map(item => item.id);
  assert.equal(STORY_EMOTICON_COUNT, 100);
  assert.deepEqual(PACK_NAMES, ['기본', '인사', '답장', '반응', '마음']);
  assert.equal(PACK_NAMES.length, motionPacks.length + 1);
  for (const pack of [original.items, ...motionPacks]) assert.equal(pack.length, PACK_SIZE);
  assert.equal(clips.length, 80);
  assert.equal(new Set(ids).size, 100);
  for (const key of ['label', 'word', 'layers']) assert.equal(new Set(clips.map(clip => JSON.stringify(clip[key]))).size, 80, key);
  // 문구나 효과만 바꾼 중복을 걸러 내도록 대표 자세와 동작을 따로 비교한다.
  const poses = new Set();
  const gestures = new Set();
  for (const clip of clips) {
    assert.ok(clip.poster >= 0 && clip.poster <= 100 && clip.ms > 0, clip.id);
    const body = clip.layers[0];
    assert.equal(body[0][0], 0);
    assert.equal(body.at(-1)[0], 100);
    poses.add(body.findLast(([time]) => time <= clip.poster)[1]);
    gestures.add(JSON.stringify(body));
    assert.ok(clip.word.trim().length > 0 && clip.word.length <= 8, clip.id);
    for (const track of clip.layers) {
      assert.ok(track.length > 1);
      let last = -1;
      for (const [time] of track) {
        assert.ok(time > last && time <= 100, clip.id);
        last = time;
      }
    }
  }

  assert.equal(poses.size, clips.length, '중복 대표 자세');
  assert.equal(gestures.size, clips.length, '중복 몸짓');

  const result = await page.evaluate(async write => {
    const { motionPacks, POSTER_COLUMNS, loadClip } = window.library;
    const clips = motionPacks.flat();
    const tile = 160;
    const sheet = document.createElement('canvas');
    sheet.width = POSTER_COLUMNS * tile;
    sheet.height = Math.ceil(clips.length / POSTER_COLUMNS) * tile;
    const dest = sheet.getContext('2d', { willReadFrequently: true });
    const stage = document.createElement('canvas');
    stage.width = stage.height = tile;
    const ctx = stage.getContext('2d', { willReadFrequently: true });
    ctx.scale(tile / 100, tile / 100);
    const seen = new Set();
    for (const [index, clip] of clips.entries()) {
      const draw = await loadClip(clip).catch(() => { throw Error(clip.id + ' 원화 로드 실패'); });
      const frames = new Set();
      for (const t of [0, 15, 30, 45, 60, 75, 90, clip.poster]) {
        draw(ctx, t);
        frames.add(stage.toDataURL());
      }
      if (frames.size < 5) throw Error(clip.id + ' 동작 부족');
      const pixels = ctx.getImageData(0, 0, tile, tile).data;
      let painted = 0;
      for (let i = 3; i < pixels.length; i += 4) if (pixels[i] > 127) painted++;
      if (painted < tile * tile * .08) throw Error(clip.id + ' 빈 대표 컷');
      seen.add(stage.toDataURL());
      dest.drawImage(stage, index % POSTER_COLUMNS * tile, Math.floor(index / POSTER_COLUMNS) * tile);
    }
    if (seen.size !== clips.length) throw Error('중복 대표 컷');
    if (write) return sheet.toDataURL('image/webp', .88);
    const current = new Image();
    current.src = '/posters.webp';
    await current.decode();
    if (current.naturalWidth !== sheet.width || current.naturalHeight !== sheet.height) throw Error('대표 컷 크기 불일치');
    // WebP 압축·운영체제별 글꼴 차이를 허용하면서 순서와 원화 변경을 검사한다.
    const prior = dest.getImageData(0, 0, sheet.width, sheet.height).data;
    dest.clearRect(0, 0, sheet.width, sheet.height);
    dest.drawImage(current, 0, 0);
    const actual = dest.getImageData(0, 0, sheet.width, sheet.height).data;
    for (const [i, clip] of clips.entries()) {
      let diff = 0;
      const offset = Math.floor(i / POSTER_COLUMNS) * tile * sheet.width + i % POSTER_COLUMNS * tile;
      for (let y = 0; y < tile; y++) for (let x = 0; x < tile; x++) {
        const p = 4 * (offset + y * sheet.width + x) + 3;
        diff += Math.abs(actual[p] - prior[p]);
      }
      if (diff / (tile * tile) > 15) throw Error(clip.id + ' 대표 컷을 다시 생성하세요.');
    }
  }, process.argv.includes('--write-posters'));
  if (result) {
    assert.ok(result.startsWith('data:image/webp;base64,'));
    await writeFile(posters, Buffer.from(result.split(',')[1], 'base64'));
  }
  console.log('PASS blog emoticons • 20 originals + 80 chat stickers • 80 distinct poses and gestures');
} finally {
  await browser.close();
}
