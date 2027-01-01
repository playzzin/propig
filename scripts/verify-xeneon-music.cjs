// Isolated Chromium fixture. No account, media playback, extension install or live YouTube requests.
const assert = require('node:assert/strict');
const path = require('node:path');
const { chromium } = require('playwright-core');

const videoId = 'abc123DEF45';
const nextId = 'uvw123XYZ89';
const url = 'https://music.youtube.com/watch?v=' + videoId;
const fixture = `<!DOCTYPE html><html lang="ko"><meta charset="utf-8">
  <div id="movie_player"><video class="html5-main-video"></video></div>
  <ytmusic-player-bar>
    <img class="image" src="https://lh3.googleusercontent.com/test-cover" alt="">
    <yt-formatted-string class="title">별빛 산책</yt-formatted-string>
    <yt-formatted-string class="byline">
      <a href="/channel/artist">가상 가수</a> • <a href="/browse/album">가상 앨범</a> • 2026
    </yt-formatted-string>
    <button id="play-pause-button" data-action="playPause">일시중지</button>
    <button class="previous-button" data-action="previous">이전 곡</button>
    <button class="next-button" data-action="next">다음 곡</button>
    <button class="shuffle" aria-pressed="false" data-action="shuffle">셔플</button>
    <button class="repeat" aria-pressed="false" data-action="repeat">반복</button>
    <ytmusic-like-button-renderer like-status="INDIFFERENT">
      <div id="button-shape-like"><button aria-pressed="false" data-action="like">좋아요</button></div>
    </ytmusic-like-button-renderer>
  </ytmusic-player-bar>
  <ytmusic-player-queue>
    <ytmusic-player-queue-item selected>
      <a href="/watch?v=${videoId}" class="song-title">별빛 산책</a>
    </ytmusic-player-queue-item>
    <ytmusic-player-queue-item data-action="queue">
      <a href="/watch?v=${nextId}" class="song-title">바닷바람</a>
      <span class="byline">두 번째 가수</span>
    </ytmusic-player-queue-item>
  </ytmusic-player-queue>
  <button class="next-button" data-action="unrelated">다른 섹션</button>
</html>`;

const setup = `
  const video = document.querySelector('video');
  Object.defineProperties(video, {
    currentTime: { writable: true, value: 21 },
    duration: { value: 185 },
    paused: { writable: true, value: false },
    play: { value: async () => { video.paused = false; } },
    pause: { value: () => { video.paused = true; } },
  });
  video.volume = 0.5;
  window.hits = [];
  document.addEventListener('click', event => {
    event.preventDefault();
    const action = event.target.closest('[data-action]')?.dataset.action;
    window.hits.push(action);
    if (action === 'playPause') video.paused = !video.paused;
  });
`;

async function exercise(page) {
  await page.goto(url);
  await page.evaluate(() => {
    window.chrome ??= {};
    window.chrome.runtime = {
      onMessage: { addListener: listener => { window.receive = listener; } },
      sendMessage: async () => {},
    };
  });
  await page.addScriptTag({ path: path.resolve(__dirname, '../apps/xeneon-edge/music/extension/youtube.js') });
  const send = message => page.evaluate(payload => new Promise((resolve, reject) => {
    const timer = setTimeout(() => reject(new Error('Missing response to ' + payload.type)), 2000);
    window.receive(payload, {}, result => {
      clearTimeout(timer);
      resolve(result);
    });
  }), message);
  const snapshot = () => send({ type: 'snapshot' });
  const command = (action, value, id = videoId) => send({ type: 'command', id, action, value });
  const state = await snapshot();
  assert.equal(state.id, videoId);
  assert.equal(state.title, '별빛 산책');
  assert.equal(state.artist, '가상 가수');
  assert.equal(state.album, '가상 앨범');
  assert.match(state.art, /^https:\/\/lh3\.googleusercontent\.com\/test-cover/);
  assert.equal(state.playing, true);
  assert.equal(state.position, 21);
  assert.equal(state.duration, 185);
  assert.equal(state.volume, 0.5);
  assert.equal(state.liked, false);
  assert.equal(state.shuffle, false);
  assert.equal(state.repeat, 'off');
  assert.ok(state.queue.some(item => item.id === nextId && item.title === '바닷바람'));
  for (const action of ['playPause', 'next', 'previous', 'like', 'shuffle', 'repeat', 'queue', 'seek', 'volume']) {
    assert.ok(state.capabilities.includes(action), 'Missing action ' + action);
  }

  assert.equal((await command('seek', 71.5)).ok, true);
  assert.equal((await command('volume', 0.25)).ok, true);
  assert.equal((await command('playPause')).ok, true);
  const paused = await snapshot();
  assert.equal(paused.playing, false);
  assert.equal(paused.position, 71.5);
  assert.equal(paused.volume, 0.25);
  await page.evaluate(() => { window.hits.length = 0; });
  const actions = ['previous', 'next', 'like', 'shuffle', 'repeat', 'queue'];
  for (const action of actions) {
    assert.equal((await command(action, action === 'queue' ? nextId : undefined)).ok, true, action);
  }
  assert.deepEqual(await page.evaluate(() => window.hits), actions);

  // A late click must never control a different song, a disabled button, or another section.
  await page.evaluate(() => {
    window.hits.length = 0;
    document.querySelector('ytmusic-player-bar .next-button').remove();
    document.querySelector('.previous-button').disabled = true;
  });
  for (const action of ['next', 'previous']) {
    assert.equal((await command(action)).ok, false, action);
  }
  assert.equal((await command('like', undefined, nextId)).ok, false);
  assert.equal((await command('queue', 'missingItem')).ok, false);
  assert.equal((await command('volume', 2)).ok, false);
  assert.equal((await command('seek', state.duration + 1)).ok, false);
  assert.equal((await snapshot()).position, paused.position);
  assert.equal((await snapshot()).volume, paused.volume);
  await page.evaluate(() => document.querySelector('#movie_player').classList.add('ad-showing'));
  assert.equal(await snapshot(), null);
  assert.equal((await command('playPause')).ok, false);
  assert.deepEqual(await page.evaluate(() => window.hits), []);
}

async function main() {
  const browser = await chromium.launch({ headless: true });
  try {
    const context = await browser.newContext({ serviceWorkers: 'block' });
    await context.route('**/*', route => route.request().url() === url
      ? route.fulfill({ contentType: 'text/html; charset=utf-8', body: fixture + '<script>' + setup + '</script>' })
      : route.abort());
    const page = await context.newPage();
    const errors = [];
    page.on('pageerror', error => errors.push(error.message));
    await exercise(page);
    assert.deepEqual(errors, []);
    console.log('PASS XENEON offline Chromium fixture: metadata, commands, stale/disabled controls');
  } finally {
    await browser.close();
  }
}

module.exports = { fixture, url, setup };

if (require.main === module) main().catch(error => {
  console.error(error);
  process.exitCode = 1;
});
