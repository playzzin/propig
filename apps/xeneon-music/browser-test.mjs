// Run after build.mjs with a Playwright full Chromium installation (no user profile).
import assert from 'node:assert/strict';
import { readFileSync, mkdtempSync, cpSync, writeFileSync, rmSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { pathToFileURL } from 'node:url';
import path from 'node:path';
import { once } from 'node:events';
import { createServer } from 'node:http';
import { createRequire } from 'node:module';
import fixtureData from '../../scripts/verify-xeneon-music.cjs';
import { servePlaylist, checkPlaylists, playerMenu } from './playlist-fixture.mjs';
const { chromium } = createRequire(import.meta.url)('playwright-core');
const { fixture, setup } = fixtureData;
const initial = new URL(fixtureData.url);
let base, url;
const pages = new Map([[initial.pathname + initial.search, fixture + '<script>' + setup + '</script>' + playerMenu]]);
// Native playback can be observed across Chrome's isolated script worlds.
// A muted eight-second PCM file keeps the entire test offline.
function silentPlayer(video, title) {
  const wave = Buffer.alloc(44 + 8000 * 8, 128);
  wave.write('RIFF'); wave.writeUInt32LE(wave.length - 8, 4); wave.write('WAVEfmt ', 8);
  wave.writeUInt32LE(16, 16); wave.writeUInt16LE(1, 20); wave.writeUInt16LE(1, 22);
  wave.writeUInt32LE(8000, 24); wave.writeUInt32LE(8000, 28); wave.writeUInt16LE(1, 32);
  wave.writeUInt16LE(8, 34); wave.write('data', 36); wave.writeUInt32LE(wave.length - 44, 40);
  return fixture.replaceAll('abc123DEF45', video).replaceAll('별빛 산책', title)
    .replace('<video ', '<video muted autoplay loop src="data:audio/wav;base64,' + wave.toString('base64') + '" ');
}
const built = path.resolve(process.argv[2] || 'output/EdgeMusic');
const out = mkdtempSync(path.join(tmpdir(), 'edge-album-qa-'));
const file = name => pathToFileURL(path.join(out, name)).href;
const read = name => readFileSync(path.join(out, name), 'utf8');
const extension = path.join(out, 'extension');
const widget = file('widget/index.html');
const browserOptions = process.env.EDGE_TEST_CHROMIUM ?
  { executablePath: process.env.EDGE_TEST_CHROMIUM } : { channel: 'chromium' };
const layouts = [
  [840,344,'s'], [840,696,'m'], [1688,696,'l'], [2536,696,'xl'],
  [696,416,'s'], [696,840,'m'], [696,1688,'l'], [696,2536,'xl'],
  [316,129,'s'], [316,262,'m'], [633,262,'l'], [956,262,'xl']
];

async function preview(context) {
  const page = await context.newPage();
  await page.goto(file('Preview.html'));
  const frame = page.frames()[1];
  await frame.getByText('파도 너머', { exact: true }).first().waitFor();
  await frame.getByRole('button', { name: '일시정지' }).click();
  await frame.getByRole('button', { name: '재생', exact: true }).waitFor();
  await frame.locator('#lines .current').waitFor();
  await frame.locator('#playlist').click();
  assert.equal(await frame.locator('.item:disabled').count(), 1);
  await frame.locator('#upcoming').click();
  await frame.locator('.item').first().click();
  assert.equal(await frame.locator('#song').textContent(), '여름의 끝');
  await frame.locator('#quickSave').click();
  await frame.locator('.listChoice').first().waitFor();
  await frame.waitForFunction(() => document.documentElement.style.getPropertyValue('--accent'));
  assert.ok(await frame.evaluate(() => {
    const color = el => getComputedStyle(el).getPropertyValue('--accent').trim();
    return color(document.querySelector('#player')) === color(document.querySelector('#collectionDialog'));
  }));
  await frame.locator('#cancelDialog').click();
  for (const size of ['XL','L','M','S']) {
    await page.getByRole('button', { name: size, exact: true }).click();
    await frame.locator('[data-size="' + size.toLowerCase() + '"]').waitFor();
    if (size === 'M') {
      await frame.locator('#words').click();
      await frame.locator('#lines').waitFor();
      await frame.locator('#list').click();
      await frame.locator('#items').waitFor();
      await frame.locator('#list').click();
    }
    assert.equal(await frame.locator('.lyrics').isVisible(), ['XL','L'].includes(size));
    assert.equal(await frame.locator('.queue').isVisible(), size === 'XL');
    assert.equal(await frame.locator('.sleeve').isVisible(), true);
    await frame.locator('#openAlbums').click();
    await frame.locator('.albumTile').first().waitFor();
    await frame.locator('#nextAlbums').click();
    assert.match(await frame.locator('#albumPage').textContent(), /^2 /);
    await frame.locator('#prevAlbums').click();
    await frame.locator('#sortAlbums').click();
    await frame.locator('#albumSearch').fill('서하');
    assert.equal(await frame.locator('.albumTile').count(), 2);
    await frame.locator('#albumSearch').fill('missing');
    await frame.getByText('검색 지우기').click();
    await frame.locator('.albumTile').first().click();
    await frame.locator('#albumBack').click();
    await frame.locator('#closeAlbums').click();
  }
  await page.close();
}

async function fallback(context) {
  const p = await context.newPage();
  await p.route('http://127.0.0.1:*/**', route => route.abort());
  await p.addInitScript(() => {
    window.plugins = { Mediadataprovider: {
      songName: '미디어 테스트', artist: '가수', isPlaying: true,
      triggerNextTrack() { window.pressed = true; }
    } };
  });
  await p.goto(widget);
  assert.equal(await p.locator('#song').textContent(), '미디어 테스트');
  await p.locator('[data-action=next]').click();
  assert.ok(await p.evaluate(() => window.pressed));
  assert.ok(await p.locator('[data-action=like]').isDisabled());
  await p.locator('#openAlbums').click();
  await p.getByText('다시 시도').waitFor();
  await p.close();
}

async function connected(context) {
  const music = await context.newPage();
  await music.goto(url);
  const p = await context.newPage();
  await p.goto(widget);
  await p.getByText('별빛 산책', { exact: true }).first().waitFor();
  await p.locator('[data-action=next]').click();
  await music.waitForFunction(() => window.hits.includes('next'));
  await p.locator('#lines button').click();
  await p.locator('.line').first().waitFor();
  await p.locator('#disable').click();
  await p.locator('#lines button').waitFor();
  for (const [width, height, size] of layouts) {
    await p.setViewportSize({ width, height });
    await p.locator('[data-size="' + size + '"]').waitFor();
    const bad = await p.evaluate(() => [...document.querySelectorAll('.top button, .transport button, .sound button, .meta, input')].filter(el => {
      const r = el.getBoundingClientRect();
      return r.width && (r.left < -1 || r.top < -1 || r.right > innerWidth + 1 || r.bottom > innerHeight + 1 ||
        !el.contains(document.elementFromPoint(r.x + r.width / 2, r.y + r.height / 2)));
    }).map(el => el.id || el.className || el.dataset.action));
    assert.deepEqual(bad, [], 'occluded controls at ' + width + 'x' + height + ' ' + bad);
  }
  await library(context, music, p);
}

async function library(context, music, p) {
  const card = i => '<ytmusic-two-row-item-renderer>' +
    (i === 0 ? '<img src="https://yt3.googleusercontent.com/real-cover">' : '') +
    '<div class="title"><a href="/browse/MPREb' + (1000 + i) +
    '">음반 ' + i + '</a></div><div class="subtitle">앨범 • 가수 ' + i + '</div></ytmusic-two-row-item-renderer>';
  const collection = Array.from({ length: 41 }, (_, i) => card(i)).join('') +
    card(0) + '<a href="https://unrelated.invalid/browse/MPREb1234">외부</a>';
  const record = '<ytmusic-shelf-renderer>' + Array.from({ length: 8 }, (_, i) =>
    '<ytmusic-responsive-list-item-renderer><div class="title-column"><a href="/watch?v=ABCDEF0123' + i +
    '&list=OLAK5uy_123456">수록곡 ' + i + '</a></div><span class="fixed-column">3:40</span></ytmusic-responsive-list-item-renderer>'
  ).join('') + '</ytmusic-shelf-renderer>';
  const savedSong = (album, i) => '<ytmusic-responsive-list-item-renderer play-button-state="default">' +
    '<div class="title-column"><a href="watch?v=ABCDEF0123' + i + '&list=ML">수록곡 ' + i + '</a></div>' +
    '<div class="flex-column">테스트 가수</div><div class="flex-column"><a href="/browse/MPREb' + album +
    '">음반 ' + album + '</a></div></ytmusic-responsive-list-item-renderer>';
  pages.set('/library/albums', collection);
  pages.set('/library/songs', '<ytmusic-shelf-renderer>' + savedSong(1000, 2) + savedSong(1000, 3) +
    savedSong(9999, 4) + '</ytmusic-shelf-renderer>');
  pages.set('/playlist?list=OLAK5uy_123456', record);
  const trackUrl = base + '/watch?v=ABCDEF01232&list=OLAK5uy_123456';
  pages.set('/playlist?list=LM', '<ytmusic-shelf-renderer><ytmusic-responsive-list-item-renderer>' +
    '<div class="title-column"><a href="/watch?v=abc123DEF45&list=LM">별빛 산책</a></div>' +
    '</ytmusic-responsive-list-item-renderer></ytmusic-shelf-renderer>');
  pages.set(trackUrl.slice(base.length), silentPlayer('ABCDEF01232', '수록곡 2'));
  pages.set('/watch?v=abc123DEF45&list=LM', silentPlayer('abc123DEF45', '별빛 산책'));
  pages.set('/watch?v=abcdefghij1&list=PLsample01234', silentPlayer('abcdefghij1', '음악 1'));
  await checkPlaylists(p);
  await p.locator('#openAlbums').click();
  await p.getByText('42장').waitFor();
  assert.match(await p.locator('.albumTile').first().innerText(), /저장 2곡/);
  assert.equal(await p.locator('.albumImage').first().getAttribute('src'), 'https://yt3.googleusercontent.com/real-cover');
  const songsPage = pages.get('/library/songs');
  const empty = '<ytmusic-message-renderer>아직 음악 없음</ytmusic-message-renderer>';
  pages.set('/library/albums', empty);
  pages.set('/library/songs', empty);
  await p.locator('#refreshAlbums').click();
  await p.getByText(/저장한 앨범이 없어요/).waitFor();
  pages.set('/library/songs', songsPage);
  // Empty Albums tab: the saved Songs page must still yield the two distinct records.
  pages.set('/library/albums', '<ytmusic-message-renderer>아직 앨범 없음</ytmusic-message-renderer>');
  await p.locator('#refreshAlbums').click();
  await p.getByText('2장', { exact: true }).waitFor();
  assert.equal(await p.locator('.albumTile').count(), 2);
  assert.deepEqual(await p.locator('.albumImage').evaluateAll(images => images.map(image => image.src)),
    ['https://i.ytimg.com/vi/ABCDEF01232/hqdefault.jpg', 'https://i.ytimg.com/vi/ABCDEF01234/hqdefault.jpg']);
  pages.set('/library/albums', collection);
  await p.locator('#refreshAlbums').click();
  await p.getByText('42장').waitFor();
  for (const detail of [false, true]) {
    if (detail) {
      await p.locator('.albumTile').first().click();
      await p.getByText('8곡').waitFor();
    }
    for (const [width, height, size] of layouts) {
      await p.setViewportSize({ width, height });
      await p.locator('[data-size="' + size + '"]').waitFor();
      const bad = await p.evaluate(() => [...document.querySelectorAll('#library button,#library input')].filter(el => {
        if (el.closest('.songGroup')?.previousSibling) return false;
        const r = el.getBoundingClientRect();
        return r.width && (r.left < -1 || r.top < -1 || r.right > innerWidth + 1 || r.bottom > innerHeight + 1 ||
          !el.contains(document.elementFromPoint(r.x + r.width/2, r.y + r.height/2)));
      }).map(el => el.id || el.className));
      assert.deepEqual(bad, [], 'album controls at ' + width + 'x' + height + ': ' + bad);
    }
  }
  assert.equal(music.url(), url);
  assert.equal(context.pages().filter(t => t.url().startsWith(base)).length, 1);
  await p.locator('#onlySaved').click();
  assert.equal(await p.locator('.trackRow').count(), 2);
  assert.equal(await p.locator('.savedTag').count(), 2);
  await p.locator('#onlySaved').click();
  assert.equal(await p.locator('.trackRow').count(), 8);
  await p.locator('.trackRow').nth(2).click();
  await music.waitForURL(trackUrl);
  try {
    await p.locator('#library').waitFor({ state: 'hidden', timeout: 17800 });
  } catch (error) {
    console.error('Offline player after navigation:', await music.evaluate(() => ({
      at: document.querySelector('video')?.currentTime, running: document.querySelector('video')?.paused === false,
      bar: document.querySelector('ytmusic-player-bar .title')?.textContent
    })), await p.locator('#toast').textContent(), await p.locator('#song').textContent());
    throw error;
  }
  await p.locator('#song').filter({ hasText: '수록곡 2' }).waitFor();
  assert.ok(await music.evaluate(() => !document.querySelector('video').paused && document.querySelector('video').currentTime > 0));
  await p.setViewportSize({ width: 1688, height: 696 });
  for (const [name, target, title] of [
    ['첫 번째 목록', '/watch?v=abcdefghij1&list=PLsample01234', '음악 1'],
    ['좋아요 표시한 음악', '/watch?v=abc123DEF45&list=LM', '별빛 산책']
  ]) {
    await p.locator('#openAlbums').click();
    await p.locator('#viewLists').click();
    await p.locator('.albumTile').filter({ hasText: name }).click();
    await p.locator('.trackRow').first().click();
    await music.waitForURL(base + target);
    await p.locator('#library').waitFor({ state: 'hidden', timeout: 17800 });
    await p.locator('#song').filter({ hasText: title }).waitFor();
    assert.ok(await music.evaluate(() => !document.querySelector('video').paused && document.querySelector('video').currentTime > 0));
  }
  console.log('PASS native media progress after album, playlist and liked music selections');
}

async function main() {
  const { createBridge } = await import('./bridge.mjs');
  const server = createBridge(JSON.parse(readFileSync(path.join(built, 'pair.json'), 'utf8')), async () => ({
    lines: [{ at: 0, text: '가사 테스트' }], plain: ''
  }));
  server.listen(0, '127.0.0.1');
  await once(server, 'listening');
  // The initial navigation of an extension-created tab can precede Playwright routing.
  // Keep the entire Music origin on loopback, including the initial document.
  const site = createServer((req, res) => {
    if (servePlaylist(req, res)) return;
    if (req.url === '/browse/MPREb1000') {
      res.writeHead(302, { Location: '/playlist?list=OLAK5uy_123456' });
      return res.end();
    }
    res.writeHead(pages.has(req.url) ? 200 : 404, { 'Content-Type': 'text/html; charset=utf-8', 'Cache-Control': 'no-store' });
    res.end(pages.get(req.url) || '');
  });
  site.listen(0, '127.0.0.1');
  await once(site, 'listening');
  base = 'http://127.0.0.1:' + site.address().port;
  url = base + initial.pathname + initial.search;
  let context;
  try {
    for (const name of ['widget', 'extension', 'Preview.html', 'Manage.html']) {
      cpSync(path.join(built, name), path.join(out, name), { recursive: true });
    }
    for (const name of ['extension/manifest.json','extension/worker.js', 'widget/player.js']) {
      writeFileSync(path.join(out, name), read(name)
        .replaceAll('127.0.0.1:17832/', '127.0.0.1:' + server.address().port + '/')
        .replaceAll('https://music.youtube.com/*', 'http://127.0.0.1/*')
        .replaceAll('https://music.youtube.com', base));
    }
    context = await chromium.launchPersistentContext('', {
      ...browserOptions, headless: true, viewport: { width: 1688, height: 696 },
      args: ['--disable-extensions-except=' + extension, '--load-extension=' + extension]
    });
    const errors = [];
    context.on('page', p => p.on('pageerror', error => { errors.push(error.message); console.error(error.message); }));
    context.setDefaultTimeout(9000);
    await context.route('https://**/*', route => route.abort());
    for (const src of ['https://yt3.googleusercontent.com/real-cover', 'https://i.ytimg.com/vi/*/hqdefault.jpg']) {
      await context.route(src, route => route.fulfill({
        contentType: 'image/svg+xml', body: '<svg xmlns="http://www.w3.org/2000/svg" width="32" height="32"/>'
      }));
    }
    await preview(context);
    await fallback(context);
    await connected(context);
    assert.deepEqual(errors, []);
    console.log('PASS offline preview, fallback, MV3 ↔ loopback ↔ widget, lyrics, saved albums, tracks and 12 layouts');
  } finally {
    await context?.close();
    server.close();
    server.closeAllConnections();
    site.close();
    site.closeAllConnections();
  }
}

main().catch(error => { console.error(error); process.exitCode = 1; }).finally(() => {
  if (path.dirname(out) === path.resolve(tmpdir()) && /^edge-album-qa-[\w-]+$/.test(path.basename(out))) {
    rmSync(out, { recursive: true, force: true });
  }
});
