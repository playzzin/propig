import test from 'node:test';
import assert from 'node:assert/strict';
import { once } from 'node:events';
import { createBridge } from './bridge.mjs';
import { parseLrc, lookup } from './lyrics.mjs';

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
