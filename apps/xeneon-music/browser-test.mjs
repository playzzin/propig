// Run after build.mjs with a Playwright full Chromium installation (no user profile).
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { pathToFileURL } from 'node:url';
import path from 'node:path';
import { once } from 'node:events';
import { createRequire } from 'node:module';
import fixtureData from '../../scripts/verify-xeneon-music.cjs';
const { chromium } = createRequire(import.meta.url)('playwright-core');
const { fixture, url, setup } = fixtureData;
const out = path.resolve(process.argv[2] || 'output/EdgeMusic');
const file = name => pathToFileURL(path.join(out, name)).href;
const read = name => readFileSync(path.join(out, name), 'utf8');
const extension = path.join(out, 'extension');
const widget = file('widget/index.html');
const browserOptions = process.env.EDGE_TEST_CHROMIUM ?
  { executablePath: process.env.EDGE_TEST_CHROMIUM } : { channel: 'chromium' };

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
  }
  await page.close();
}

async function fallback(context) {
  const p = await context.newPage();
  await p.route('http://127.0.0.1:17832/**', route => route.abort());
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
  await p.close();
}

async function connected(context) {
  const music = await context.newPage();
  await music.route('**/*', route => route.request().url() === url
    ? route.fulfill({ contentType: 'text/html; charset=utf-8', body: fixture + '<script>' + setup + '</script>' })
    : route.abort());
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
  for (const [width, height, size] of [
    [840,344,'s'], [840,696,'m'], [1688,696,'l'], [2536,696,'xl'],
    [696,416,'s'], [696,840,'m'], [696,1688,'l'], [696,2536,'xl'],
    [316,129,'s'], [316,262,'m'], [633,262,'l'], [956,262,'xl']
  ]) {
    await p.setViewportSize({ width, height });
    await p.locator('[data-size="' + size + '"]').waitFor();
    const bad = await p.evaluate(() => [...document.querySelectorAll('.top button, .transport button, .sound button, .meta, input')].filter(el => {
      const r = el.getBoundingClientRect();
      return r.width && (r.left < -1 || r.top < -1 || r.right > innerWidth + 1 || r.bottom > innerHeight + 1 ||
        !el.contains(document.elementFromPoint(r.x + r.width / 2, r.y + r.height / 2)));
    }).map(el => el.id || el.className || el.dataset.action));
    assert.deepEqual(bad, [], 'occluded controls at ' + width + 'x' + height + ' ' + bad);
  }
}

async function main() {
  const { createBridge } = await import('./bridge.mjs');
  const server = createBridge(JSON.parse(read('pair.json')), async () => ({
    lines: [{ at: 0, text: '가사 테스트' }], plain: ''
  }));
  server.listen(17832, '127.0.0.1');
  await once(server, 'listening');
  let context;
  try {
    context = await chromium.launchPersistentContext('', {
      ...browserOptions, headless: true, viewport: { width: 1688, height: 696 },
      args: ['--disable-extensions-except=' + extension, '--load-extension=' + extension]
    });
    const errors = [];
    context.on('page', p => p.on('pageerror', error => errors.push(error.message)));
    context.setDefaultTimeout(9000);
    await context.route('https://**/*', route => route.abort());
    await preview(context);
    await fallback(context);
    await connected(context);
    assert.deepEqual(errors, []);
    console.log('PASS offline preview, media fallback, MV3 worker ↔ loopback ↔ widget, lyrics and 12 layouts');
  } finally {
    await context?.close();
    server.close();
    server.closeAllConnections();
  }
}

main().catch(error => { console.error(error); process.exitCode = 1; });
