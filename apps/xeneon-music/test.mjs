import test from 'node:test';
import assert from 'node:assert/strict';
import { once } from 'node:events';
import { createBridge } from './bridge.mjs';
import { parseLrc, lookup } from './lyrics.mjs';
import { createProfiles } from './profiles.mjs';
import { mkdtempSync, readFileSync, rmSync } from 'node:fs';
import { join } from 'node:path';
import { tmpdir } from 'node:os';

const state = {
  id: 'track-one', title: '가상의 노래', album: '테스트', artist: '테스트 가수', duration: 191.1,
  playing: true, position: 10, volume: .7, art: 'https://example.invalid/wrong.png',
  capabilities: ['like', 'next', 'seek', 'queue', 'volume', 'other'],
  queue: [{ title: '다음', id: 'track-two', artist: '가수' }]
};
const widgetKey = 'a'.repeat(64);
const playerKey = 'b'.repeat(64);

async function start(t, lyrics) {
  const server = createBridge({ widgetKey, playerKey }, lyrics);
  server.listen(0, '127.0.0.1');
  await once(server, 'listening');
  t.after(() => {
    server.close();
    server.closeAllConnections();
  });
  return (route, data = {}, key = widgetKey, headers = {}) => fetch(
    'http://127.0.0.1:' + server.address().port + '/' + route,
    { method: 'POST', body: JSON.stringify(data), headers: { 'Content-Type': 'application/json', 'X-Edge-Key': key, ...headers } }
  );
}

test('loopback rejects websites, missing or swapped keys and arbitrary commands', async t => {
  const post = await start(t);
  for (const [route, key] of [['state',''], ['state',playerKey], ['sync',widgetKey], ['command',playerKey]]) {
    assert.equal((await post(route, {}, key)).status, 403);
  }
  assert.equal((await post('state', {}, widgetKey, { Origin: 'https://unrelated.invalid' })).status, 403);
  assert.equal((await post('command', { action: 'like', id: state.id })).status, 409);
  const poll = post('sync', { session: 'first', state }, playerKey);
  await poll;
  const result = (await (await post('state')).json()).state;
  assert.equal(result.art, '');
  assert.ok(!result.capabilities.includes('other'));
  assert.equal((await post('sync', { session: 'second', state }, playerKey)).status, 409);
  assert.equal((await post('command', { id: 'stale', action: 'next' })).status, 409);
  for (const [action, value] of [['seek', 200], ['volume', -1], ['queue', 'unknown'], ['other'], ['like', true]]) {
    assert.equal((await post('command', { id: state.id, action, value })).status, 400);
  }
});

test('commands are handed to one poll, confirmed by matching acknowledgement and never replayed', async t => {
  let calls = 0;
  const post = await start(t, async song => {
    calls++;
    assert.equal(song.id, state.id);
    return { lines: [{ at: 1, text: '테스트' }] };
  });
  const sync = data => post('sync', { session: 'test', state, ...data }, playerKey).then(r => r.json());
  const poll = sync();
  for (let i = 0; i < 20 && !(await (await post('state')).json()).state; i++) {
    await new Promise(resolve => setTimeout(resolve, 10));
  }
  const waiting = post('command', { id: state.id, action: 'seek', value: 40 });
  const { command } = await poll;
  assert.equal(command.value, 40);
  assert.equal((await post('command', { id: state.id, action: 'next' })).status, 409);
  const after = sync({ ack: { nonce: command.nonce, ok: true } });
  assert.equal((await waiting).status, 200);
  assert.equal(calls, 0);
  assert.equal((await post('lyrics', { id: 'old' })).status, 409);
  for (let i = 0; i < 2; i++) assert.equal((await post('lyrics', { id: state.id })).status, 200);
  assert.equal(calls, 1);
  assert.deepEqual(await after, {});
  const stale = post('command', { id: state.id, action: 'like' });
  const timer = await stale;
  assert.equal(timer.status, 409);
  assert.deepEqual(await sync(), {});
});

test('album queries work without playback, bound to one worker, with no arbitrary URLs or stale results', async t => {
  const post = await start(t);
  assert.equal((await post('library', { action: 'albums' }, playerKey)).status, 403);
  assert.equal((await post('library-result', {})).status, 403);
  assert.equal((await post('library', { action: 'tracks', album: 'https://example.invalid' })).status, 400);
  assert.equal((await post('library', { action: 'albums', offset: -1 })).status, 400);
  assert.equal((await (await post('library', { action: 'albums' })).json()).error, 'offline');
  const poll = post('sync', { library: true, session: 'one', state: null }, playerKey).then(r => r.json());
  for (let i = 0; i < 25 && !(await (await post('state')).json()).library; i++) {
    await new Promise(resolve => setTimeout(resolve, 10));
  }
  const waiting = post('library', { action: 'albums', ignored: 'other' }).then(r => r.json());
  const { library } = await poll;
  assert.equal(library.action, 'albums');
  assert.equal(library.ignored, undefined);
  assert.equal((await (await post('library', { action: 'albums' })).json()).error, 'busy');
  const reply = { session: 'one', nonce: library.nonce, items: [
    { id: 'MPREb123', title: 'A', art: 'https://unrelated.invalid/cover', video: 'internal' },
    { id: 'https://example.invalid/', title: 'B' }
  ] };
  const answer = data => post('library-result', data, playerKey).then(r => r.status);
  assert.equal(await answer({ ...reply, session: 'two' }), 409);
  assert.equal(await answer({ ...reply, nonce: 'expired' }), 409);
  assert.equal(await answer(reply), 200);
  const { items } = await waiting;
  assert.equal(items.length, 1);
  assert.equal(items[0].art, '');
  assert.equal(items[0].video, undefined);
  assert.equal(await answer(reply), 409);
});

test('previous and next serialize rapid taps and bind each one to the new song', async t => {
  const post = await start(t);
  const track = id => ({ ...state, id, capabilities: ['previous', 'next', 'like'] });
  const sync = (id, ack) => post('sync', { session: 'one', state: track(id), library: true, ack }, playerKey).then(r => r.json());
  const ack = cmd => ({ ok: true, nonce: cmd.nonce });
  const tap = (id, action) => post('command', { id, action }).then(r => r.json());
  let poll = sync('original');
  for (let i = 0; i < 30 && !(await (await post('state')).json()).state; i++) {
    await new Promise(resolve => setTimeout(resolve, 10));
  }
  const first = tap('original', 'next');
  const a = (await poll).command;
  assert.equal(a.id, 'original');
  await new Promise(resolve => setTimeout(resolve, 200));
  const second = tap('original', 'previous');
  await new Promise(resolve => setTimeout(resolve, 25));
  poll = sync('original', ack(a));
  assert.ok((await first).ok);
  assert.deepEqual(await poll, {});
  const b = (await sync('track-2')).command;
  assert.equal(b.action, 'previous');
  assert.equal(b.id, 'track-2');
  assert.notEqual(a.nonce, b.nonce);
  poll = sync('track-3', ack(b));
  assert.ok((await second).ok);
  assert.equal((await tap('track-2', 'like')).error, 'stale');
  await new Promise(resolve => setTimeout(resolve, 700));
  await poll;
  poll = sync('track-3');
  const third = tap('track-2', 'next');
  const c = (await poll).command;
  assert.equal(c.id, 'track-3');
  assert.equal(c.action, 'next');
  assert.deepEqual(await sync('track-4', ack(c)), {});
  assert.ok((await third).ok);
});

test('LM accepts reading and playback only', async t => {
  const post = await start(t);
  for (const action of ['rename','remove','add','delete','top','bottom','manage']) {
    assert.equal((await post('library', { action, album: 'LM', name: 'new', confirm: true, song: 's' })).status, 400);
  }
  for (const action of ['play','tracks','cover']) {
    assert.equal((await (await post('library', { action, album: 'LM', song: 's' })).json()).error, 'offline');
  }
});

test('playlist writes require confirmation, a personal playlist and the correct song', async t => {
  const post = await start(t);
  const album = 'PLexample123456', confirm = true;
  for (const request of [
    { action: 'delete', album }, { action: 'rename', album, confirm, name: '\t \n' },
    { action: 'delete', album: 'OLAK5uy_example', confirm }, { action: 'remove', album, confirm },
    { action: 'add', album, current: 'https://x', confirm }, { action: 'top', album: 'LM', song: 'fake', confirm },
    { action: 'create', confirm, name: 'x'.repeat(81) }
  ]) assert.equal((await post('library', request)).status, 400);
  assert.equal((await post('profiles', { action: 'list' }, playerKey)).status, 403);
  const poll = post('sync', { library: true, playlists: true, session: 'one', state: { ...state, id: 'abcdefghijk' } }, playerKey)
    .then(r => r.json());
  for (let i = 0; i < 30 && !(await (await post('state')).json()).library; i++) {
    await new Promise(resolve => setTimeout(resolve, 10));
  }
  const add = { action: 'add', album, current: 'abcdefghijk', confirm };
  assert.equal((await (await post('library', { ...add, current: 'wrongwrong1' })).json()).error, 'stale');
  const waiting = post('library', { ...add, url: 'https://unrelated.invalid' }).then(r => r.json());
  const { library } = await poll;
  assert.equal(library.url, undefined);
  assert.equal(library.current, add.current);
  assert.equal((await (await post('library', add)).json()).error, 'busy');
  await post('library-result', { session: 'one', nonce: library.nonce, error: 'verify' }, playerKey);
  assert.deepEqual(await waiting, { error: 'verify' });
});

test('local profiles survive restarts, reject URLs and use version checks', t => {
  const dir = mkdtempSync(join(tmpdir(), 'edge-profile-'));
  t.after(() => rmSync(dir, { recursive: true, force: true }));
  const profiles = createProfiles(dir);
  assert.equal(profiles({ action: 'preferences' }).allowLyrics, false);
  profiles({ action: 'preferences', allowLyrics: true, recent: 'PLexample123456' });
  assert.deepEqual(createProfiles(dir)({ action: 'preferences' }), { allowLyrics: true, recent: 'PLexample123456' });
  profiles({ action: 'preferences', allowLyrics: false });
  assert.equal(createProfiles(dir)({ action: 'preferences' }).allowLyrics, false);
  const save = { action: 'save', id: 'PLexample123456', pinned: true, photo: '', version: '' };
  for (const photo of ['https://example.invalid', 'data:image/svg+xml,<svg>', 'x'.repeat(150000)]) {
    assert.equal(profiles({ ...save, photo }).error, 'invalid');
  }
  assert.equal(profiles({ ...save, id: '../bad' }).error, 'invalid');
  const { items } = profiles({ ...save, title: 'No music metadata here' });
  assert.equal(items[0].pinned, true);
  assert.equal(items[0].photo, undefined);
  assert.equal(profiles(save).error, 'conflict');
  const fresh = createProfiles(dir);
  const row = fresh({ action: 'get', id: save.id });
  assert.equal(row.pinned, true);
  assert.ok(!readFileSync(join(dir, 'profiles.json'), 'utf8').includes('No music metadata'));
  assert.deepEqual(fresh({ ...save, version: row.version, pinned: false }).items, []);
});

test('LRC supports millisecond, multi-time, CRLF, empty and invalid lines', () => {
  assert.deepEqual(parseLrc('[ar:none]\r\n[01:01.09][00:04.5]가사\n[01:18.011]끝\n[00:70]bad\n[00:05]'), [
    { at: 4.5, text: '가사' }, { at: 61.09, text: '가사' }, { at: 78.011, text: '끝' }
  ]);
});

test('lyrics search only matches the requested title, artist and duration and falls back to plain text', async () => {
  const result = await lookup(state, async url => {
    const parsed = new URL(url);
    assert.equal(parsed.origin, 'https://lrclib.net');
    assert.equal(parsed.searchParams.get('track_name'), state.title);
    if (parsed.pathname === '/api/get') return new Response('', { status: 404 });
    const track = { artistName: state.artist, trackName: state.title, duration: 191 };
    return Response.json([
      { ...track, duration: 160, syncedLyrics: '[00:01]too short' },
      { ...track, artistName: 'unknown', syncedLyrics: '[00:01]different artist' },
      { ...track, plainLyrics: '테스트' }
    ]);
  });
  assert.deepEqual(result, { lines: [], plain: '테스트' });
  await assert.rejects(lookup(state, async () => new Response('', { status: 503 })));
});
