// Exercise the production widget with a controllable, fully intercepted loopback transport.
import assert from 'node:assert/strict';
import { createRequire } from 'node:module';
import { pathToFileURL } from 'node:url';
import path from 'node:path';
import { setTimeout as wait } from 'node:timers/promises';
const { chromium } = createRequire(import.meta.url)('playwright-core');

const url = pathToFileURL(path.resolve(process.argv[2] || 'output/EdgeMusic', 'widget/index.html')).href;
const state = { id: 'abcdefghijk', title: '테스트', artist: '예시', playing: false, liked: false, shuffle: false,
  repeat: 'off', volume: .5, position: 0, duration: 190, queue: [], history: [],
  capabilities: ['next','previous','playPause','shuffle','like','repeat','seek'] };
const prefs = { allowLyrics: false, recent: '' };
const commands = [];
let miss = 0, failedAt = 0, recoveredAt = 0, mode = 'reject', calls = 0;
const headers = { 'access-control-allow-origin': '*', 'access-control-allow-headers': 'content-type,x-edge-key',
  'access-control-allow-methods': 'POST' };
async function serve(route) {
  const req = route.request();
  const uri = new URL(req.url());
  if (uri.origin !== 'http://127.0.0.1:17832') return route.abort();
  if (req.method() === 'OPTIONS') return route.fulfill({ status: 204, headers });
  const send = (json, status = 200) => route.fulfill({ status, headers, json });
  const data = req.postDataJSON();
  if (uri.pathname === '/state') {
    if (miss) {
      miss--;
      failedAt = Date.now();
      return route.abort();
    }
    if (failedAt && !recoveredAt) recoveredAt = Date.now();
    return send({ state: { ...state, sampled: Date.now() }, library: true, playlists: true, preferences: prefs });
  }
  if (uri.pathname === '/profiles') {
    if (data.action === 'preferences') { prefs.allowLyrics = data.allowLyrics; return send(prefs); }
    return send({ items: [] });
  }
  if (uri.pathname === '/lyrics') {
    calls++;
    return send({ lines: Array.from({ length: 64 }, (_, i) => ({ at: i * 2, text: '연습 가사 ' + i })) });
  }
  if (uri.pathname === '/library') {
    return send({ items: [{ id: 'MPREexample', title: '화면 유지', artist: '예시' }] });
  }
  if (uri.pathname === '/command') {
    commands.push(data);
    if (mode === 'skip') {
      const expected = state.id;
      if (data.id !== expected) return send({ error: 'stale' }, 409);
      await wait(330);
      state.id = data.action === 'next' ? 'abcdefghij2' : 'abcdefghij3';
      return send({ ok: true });
    }
    await wait(280);
    return mode === 'reject' ? send({ error: 'rejected' }, 409) : send({ ok: true });
  }
  return route.abort();
}
const browser = await chromium.launch({ headless: true });
try {
  const page = await browser.newPage({ viewport: { width: 1688, height: 696 }, reducedMotion: 'reduce' });
  const errors = [];
  page.on('pageerror', error => errors.push(error.message));
  await page.route(/^https?:/, serve);
  page.setDefaultTimeout(5000);
  await page.goto(url);
  const loc = selector => page.locator(selector);
  const until = (fn, arg) => page.waitForFunction(fn, arg);
  await loc('#song').filter({ hasText: '테스트' }).waitFor();
  for (const key of ['playPause','like','shuffle','repeat']) {
    const changed = await page.evaluate(action => {
      const b = document.querySelector('[data-action="' + action + '"]');
      b.click();
      return action === 'playPause' ? b.getAttribute('aria-label') === '일시정지' : b.getAttribute('aria-pressed') === 'true';
    }, key);
    assert.ok(changed, 'no immediate feedback for ' + key);
    await until(action => {
      const b = document.querySelector('[data-action="' + action + '"]');
      return action === 'playPause' ? b.getAttribute('aria-label') === '재생' : b.getAttribute('aria-pressed') === 'false';
    }, key);
  }
  mode = 'stale';
  await loc('[data-action=like]').click();
  await wait(1850);
  assert.equal(await loc('[data-action=like]').getAttribute('aria-pressed'), 'true', 'stale sample overwrote tap');
  state.liked = true;
  await wait(500);
  mode = 'skip';
  await loc('[data-action=next]').click();
  await wait(200);
  await loc('[data-action=previous]').click();
  await until(() => document.querySelector('#quickSave').getAttribute('aria-disabled') === 'false');
  await wait(900);
  assert.deepEqual(commands.slice(-2).map(x => [x.action,x.id]), [['next','abcdefghijk'],['previous','abcdefghij2']]);
  await loc('#openAlbums').click();
  await loc('.albumTile').waitFor();
  await loc('#albumSearch').fill('유지');
  miss = 1;
  await loc('#reconnecting').waitFor();
  assert.ok(await loc('#library').isVisible());
  assert.equal(await loc('.albumTile').count(), 1);
  await loc('#reconnecting').waitFor({ state: 'hidden' });
  assert.ok(recoveredAt - failedAt < 1800);
  assert.equal(await loc('#albumSearch').inputValue(), '유지');
  assert.equal(await loc('.albumTile').count(), 1);
  await loc('#closeAlbums').click();
  assert.equal(calls, 0);
  await loc('#lines button').click();
  await loc('.line.current').waitFor();
  await page.reload();
  await loc('.line.current').waitFor();
  assert.equal(calls, 2);
  await loc('#lines').evaluate(el => {
    el.dispatchEvent(new WheelEvent('wheel', { deltaY: 300 }));
    el.scrollTop = 450;
  });
  const top = () => loc('#lines').evaluate(el => el.scrollTop);
  const anchor = await top();
  assert.ok(anchor > 150);
  state.position = 84;
  await loc('.line.current').filter({ hasText: '연습 가사 42' }).waitFor();
  await wait(3400);
  assert.ok(Math.abs(await top() - anchor) < 2, 'lyric view moved during manual scroll');
  await until(y => document.querySelector('#lines').scrollTop > y + 150, anchor);
  await loc('#disable').click();
  await loc('#lines .note').waitFor();
  await page.reload();
  await loc('#lines .note button').waitFor();
  assert.equal(calls, 2);
  state.id = 'missing|video';
  state.match = '';
  await until(() => document.querySelector('#quickSave').getAttribute('aria-disabled') === 'true');
  for (const [width, height] of [[696,840], [840,344], [316,129], [1688,696]]) {
    await page.setViewportSize({ width, height });
    await loc('#quickSave').click({ force: true });
    await loc('#toast').filter({ hasText: '곡 ID를 읽지 못했어요' }).waitFor();
    assert.ok(await loc('#toast').evaluate(el => {
      const box = el.getBoundingClientRect();
      return box.left >= 0 && box.right <= innerWidth;
    }));
    assert.ok(!await loc('#collectionDialog').isVisible());
  }
  assert.deepEqual(errors, []);
  console.log('PASS immediate controls, rollback, delayed state, ordered skips, reconnection, lyrics consent and five-second scroll hold');
} finally { await browser.close(); }
