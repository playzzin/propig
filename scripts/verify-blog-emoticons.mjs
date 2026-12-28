// node scripts/verify-blog-emoticons.mjs [--write-posters]
// 작품 순서나 대표 컷을 바꾸면 같은 플레이어로 미리보기 시트도 갱신한다.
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
  plugins: [{
    name: 'sticker-frames',
    setup(build) {
      build.onLoad({ filter: /[\\/]frames[\\/]\d{2}\.webp$/ }, args => ({
        contents: `export default {src:"/frames/${path.basename(args.path)}"}`,
      }));
    },
  }],
});

const executablePath = process.env.CHROME_PATH || process.env.PLAYWRIGHT_CHROMIUM_EXECUTABLE_PATH;
const channel = !executablePath && process.platform === 'win32' ? 'chrome' : undefined;
const browser = await chromium.launch({ executablePath, channel });
try {
  const page = await browser.newPage();
  await page.route('**/*', route => {
    const { pathname } = new URL(route.request().url());
    if (pathname === '/') return route.fulfill({ contentType: 'text/html', body: '<!doctype html>' });
    if (/^\/frames\/\d{2}\.webp$/.test(pathname)) return route.fulfill({ path: path.join(folder, pathname) });
    if (pathname === '/posters.webp') return route.fulfill({ path: posters });
    if (/^\/images\/corp\/[a-z0-9/-]+\.webp$/.test(pathname)) return route.fulfill({ path: 'public' + pathname });
    return route.abort();
  });
  await page.goto('http://localhost/');
  await page.addScriptTag({ content: outputFiles[0].text });
  const { motionPacks, PACK_SIZE, PACK_NAMES, STORY_EMOTICON_COUNT } = await page.evaluate(() => window.library);
  const clips = motionPacks.flat();
  assert.equal(STORY_EMOTICON_COUNT, 100);
  assert.deepEqual(PACK_NAMES, ['기본', '인사', '답장', '뱃살', '마음']);
  assert.equal(PACK_NAMES.length, motionPacks.length);
  assert.deepEqual(motionPacks[0].map(c => c.id), original.items.map(c => c.id));
  for (const pack of motionPacks) assert.equal(pack.length, PACK_SIZE);
  assert.equal(clips.length, STORY_EMOTICON_COUNT);
  for (const key of ['id', 'label', 'word']) assert.equal(new Set(clips.map(c => c[key])).size, clips.length, key);
  assert.equal(new Set(clips.map(c => c.src + '/' + c.row)).size, clips.length, '중복 원화 행');
  for (const clip of clips) {
    assert.ok(clip.word.trim().length > 0 && clip.word.length <= 8, clip.id);
    const poses = clip.beats.map(([pose]) => pose);
    assert.deepEqual([...new Set(poses)].sort(), [0, 1, 2, 3], clip.id);
    assert.ok(poses.includes(clip.poster), clip.id);
    for (const [index, [pose, ms]] of clip.beats.entries()) {
      assert.ok(Number.isInteger(ms) && ms > 0, clip.id);
      assert.notEqual(pose, poses.at(index - 1), clip.id);
    }
  }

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
    // 대표 컷만 바꿔 같은 그림을 재사용했는지도 재생 픽셀로 확인한다.
    const seen = new Map();
    for (const [index, clip] of clips.entries()) {
      const draw = await loadClip(clip).catch(() => { throw Error(clip.id + ' 원화 로드 실패'); });
      for (const pose of [0, 1, 2, 3]) {
        draw(ctx, pose);
        const name = clip.id + '/' + pose;
        const pixels = ctx.getImageData(0, 0, tile, tile).data;
        let painted = 0;
        for (let i = 0; i < tile * tile; i++) {
          if (pixels[i * 4 + 3] < 128) continue;
          painted++;
          if (i < tile || i >= tile * (tile - 1) || i % tile === 0 || i % tile === tile - 1) {
            throw Error(name + ' 가장자리 잘림');
          }
        }
        if (painted < tile * tile * .08) throw Error(name + ' 빈 컷');
        const key = stage.toDataURL();
        if (seen.has(key)) throw Error(name + ' 중복 컷 ' + seen.get(key));
        seen.set(key, name);
        if (pose === clip.poster) {
          dest.drawImage(stage, index % POSTER_COLUMNS * tile, Math.floor(index / POSTER_COLUMNS) * tile);
        }
      }
    }
    if (write) return sheet.toDataURL('image/webp', .88);
    const current = new Image();
    current.src = '/posters.webp';
    await current.decode();
    if (current.naturalWidth !== sheet.width || current.naturalHeight !== sheet.height) throw Error('대표 컷 크기 불일치');
    // WebP 압축 오차를 허용하면서 각 타일의 색과 실루엣을 대조한다.
    const prior = dest.getImageData(0, 0, sheet.width, sheet.height).data;
    dest.clearRect(0, 0, sheet.width, sheet.height);
    dest.drawImage(current, 0, 0);
    const actual = dest.getImageData(0, 0, sheet.width, sheet.height).data;
    for (const [i, clip] of clips.entries()) {
      let diff = 0;
      const offset = Math.floor(i / POSTER_COLUMNS) * tile * sheet.width + i % POSTER_COLUMNS * tile;
      for (let y = 0; y < tile; y++) for (let x = 0; x < tile; x++) {
        const p = 4 * (offset + y * sheet.width + x);
        diff += Math.abs(actual[p + 3] - prior[p + 3]);
        if (prior[p + 3] > 127) {
          for (let c = 0; c < 3; c++) diff += Math.abs(actual[p + c] - prior[p + c]) / 3;
        }
      }
      if (diff / (tile * tile) > 15) throw Error(clip.id + ' 대표 컷을 다시 생성하세요.');
    }
  }, process.argv.includes('--write-posters'));
  if (result) {
    assert.ok(result.startsWith('data:image/webp;base64,'));
    await writeFile(posters, Buffer.from(result.split(',')[1], 'base64'));
  }
  console.log('PASS blog emoticons • 20 originals + 80 chat stickers • 400 separate frames • 100 posters');
} finally {
  await browser.close();
}
