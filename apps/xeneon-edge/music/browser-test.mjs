// Run after build.mjs with a Playwright full Chromium installation (no user profile).
import assert from 'node:assert/strict';
import { readFileSync, mkdtempSync, cpSync, writeFileSync, rmSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { pathToFileURL } from 'node:url';
import path from 'node:path';
import { once } from 'node:events';
import { createServer } from 'node:http';
import { createRequire } from 'node:module';
import fixtureData from '../../../scripts/verify-xeneon-music.cjs';
import { servePlaylist, playerMenu } from './playlist-fixture.mjs';
import { discovery, serveDiscovery } from './discover-fixture.mjs';
import { hiddenNav, readerFixture } from './reader-fixture.mjs';
import {audit,checkSafety,plShelf} from './music-dom-fixture.mjs';
import { recovery } from './recovery-fixture.mjs';
import { createProfiles } from './profiles.mjs';
const { chromium } = createRequire(import.meta.url)('playwright-core');
const { fixture, setup } = fixtureData;
const initial = new URL(fixtureData.url);
let base, url;
let signedIn = 'UCabcdefghijklmnopqrstuv';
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
    .replace('<video ', '<video muted autoplay loop src="data:audio/wav;base64,' + wave.toString('base64') + '" ')
    .replace('class="shuffle"', 'class="shuffle" onclick="this.setAttribute(&quot;aria-pressed&quot;,&quot;true&quot;)"');
}
const built = path.resolve(process.argv[2] || 'output/EdgeMusic');
const out = mkdtempSync(path.join(tmpdir(), 'edge-album-qa-'));
const file = name => pathToFileURL(path.join(out, name)).href;
const read = name => readFileSync(path.join(out, name), 'utf8');
const extension = path.join(out, 'extension');
const legacy = process.env.EDGE_LEGACY_FIXTURE;
const widget = file('widget/index.html');
const browserOptions = process.env.EDGE_TEST_CHROMIUM ?
  { executablePath: process.env.EDGE_TEST_CHROMIUM } : { channel: 'chromium' };
const layouts = [
  [840,344,'s'], [840,696,'m'], [1688,696,'l'], [2536,696,'xl'],
  [696,416,'s'], [696,840,'m'], [696,1688,'l'], [696,2536,'xl'],
  [316,129,'s'], [316,262,'m'], [633,262,'l'], [956,262,'xl']
];

async function openPlayerPanel(frame,id) {
  const button=frame.locator('#'+id);
  if(await button.isVisible())return button.click();
  await frame.locator('#moreNow').click();
  await frame.locator('#collectionDialog').getByRole('button',{name:id==='words'?'가사':'다음 곡',exact:true}).click();
}
async function preview(context) {
  const page = await context.newPage();
  await page.goto(file('Preview.html'));
  const frame = page.frames()[1];
  await frame.getByText('파도 너머', { exact: true }).first().waitFor();
  await frame.getByRole('button', { name: '일시정지' }).click();
  await frame.getByRole('button', { name: '재생', exact: true }).waitFor();
  await openPlayerPanel(frame,'words');await frame.locator('#lines .current').waitFor();await openPlayerPanel(frame,'list');
  await frame.locator('#playlist').click();
  assert.equal(await frame.locator('.item:disabled').count(), 1);
  assert.equal(await frame.locator('.queue .sectionTitle').isVisible(),false);
  await frame.locator('#listenTabs #list').click();
  assert.equal(await frame.locator('#listenTabs #list').getAttribute('aria-pressed'),'true');
  assert.equal(await frame.locator('.item:disabled').count(),0);
  await frame.locator('.item').first().click();
  assert.equal(await frame.locator('#song').textContent(), '여름의 끝');
  await openPlayerPanel(frame,'words');
  assert.equal(await frame.locator('#quickSave,#undoWork,#workMessage').count(),0);
  await frame.locator('#moreNow').click();
  await frame.locator('#collectionDialog').waitFor();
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
      await openPlayerPanel(frame,'words');
      await frame.locator('#lines').waitFor();
      await openPlayerPanel(frame,'list');
      await frame.locator('#items').waitFor();
      await openPlayerPanel(frame,'list');
    }
    assert.equal(await frame.locator('.lyrics').isVisible(), size==='XL');
    assert.equal(await frame.locator('.queue').isVisible(), false);
    assert.equal(await frame.locator('.sleeve').isVisible(), true);
    if(size!=='XL')await frame.locator('#openAlbums').click();
    assert.equal(await frame.locator('#viewLists').getAttribute('aria-pressed'),'true');
    await frame.locator('#viewRecords').click();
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
    if(size==='XL')await frame.locator('#openHome').click();
    else await frame.locator('#closeAlbums').click();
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
  if (process.env.EDGE_TRACE) context.on('response',async response=>{
    if (response.url().endsWith('/library')) {
      const data=await response.json().catch(()=>({}));
      console.log(response.request().postDataJSON()?.action,data.error || data.items?.length || data.ok);
    }
  });
  await music.goto(url);
  const p = await context.newPage();
  await p.goto(widget);
  await p.getByText('별빛 산책', { exact: true }).first().waitFor();
  await p.locator('[data-action=next]').click();
  await music.waitForFunction(() => window.hits.includes('next'));
  await openPlayerPanel(p,'words');await p.locator('#lines button').click();
  await p.locator('.line').first().waitFor();
  await p.locator('#disable').click();
  await p.locator('#lines button').waitFor();
  await openPlayerPanel(p,'words');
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
  await p.setViewportSize({width:1688,height:696});
  await library(context, music, p);
}

// A fixture-only SPA. Explicitly expose a finite set of real, rendered
// links. Navigating one replaces the fake player, never the document.
async function playbackLinks(page,paths,delay=false){
  if(legacy)return;
  await page.evaluate(({paths,delay})=>{
    function install(){
      for(const path of paths){
        let link=[...document.querySelectorAll('a[href]')].find(a=>
          !a.closest('ytmusic-player-queue-item') && a.getAttribute('href')===path);
        if(!link){
          link=document.createElement('a');link.href=path;link.textContent='Music';
          document.body.append(link);
        }
        link.onclick=async e=>{
          e.preventDefault();
          const response=await fetch(path);
          if(!response.ok || new URL(response.url).origin!==location.origin)return;
          const dom=new DOMParser().parseFromString(await response.text(),'text/html');
          const nav=document.querySelector('ytmusic-nav-bar');
          dom.querySelectorAll('script,ytmusic-nav-bar').forEach(el=>el.remove());
          history.pushState({},'',response.url);
          document.body.replaceChildren(...dom.body.children);
          if(nav)document.body.append(nav);
          if(delay){
            const bar=document.querySelector('ytmusic-player-bar');bar.remove();
            setTimeout(()=>document.body.append(bar),1700);
            const image=nav.innerHTML;nav.innerHTML='';
            setTimeout(()=>nav.innerHTML=image,5800);
          }
          install();
          void document.querySelector('video').play();
        };
      }
    }
    install();
  },{paths,delay});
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
  assert.equal(await p.locator('#newList,#editSongs,.addResult').count(),0);
  await p.locator('#openAlbums').click();
  await p.locator('#viewRecords').click();
  await p.getByText('42장').waitFor();
  assert.match(await p.locator('.albumTile').first().innerText(), /저장 2곡/);
  assert.equal(await p.locator('.albumImage').first().getAttribute('src'), 'https://yt3.googleusercontent.com/real-cover');
  const songsPage = pages.get('/library/songs');
  const empty = '<ytmusic-message-renderer>아직 음악 없음</ytmusic-message-renderer>';
  pages.set('/library/albums', empty);
  pages.set('/library/songs', empty);
  await p.locator('#shelfMore').click();await p.locator('#refreshAlbums').click();
  await p.getByText(/저장한 앨범이 없어요/).waitFor();
  pages.set('/library/songs', songsPage);
  // Empty Albums tab: the saved Songs page must still yield the two distinct records.
  pages.set('/library/albums', '<ytmusic-message-renderer>아직 앨범 없음</ytmusic-message-renderer>');
  await p.locator('#shelfMore').click();await p.locator('#refreshAlbums').click();
  await p.getByText('2장', { exact: true }).waitFor();
  assert.equal(await p.locator('.albumTile').count(), 2);
  assert.deepEqual(await p.locator('.albumImage').evaluateAll(images => images.map(image => image.src)),
    ['https://i.ytimg.com/vi/ABCDEF01232/hqdefault.jpg', 'https://i.ytimg.com/vi/ABCDEF01234/hqdefault.jpg']);
  pages.set('/library/albums', collection);
  await p.locator('#shelfMore').click();await p.locator('#refreshAlbums').click();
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
  await p.setViewportSize({width:1688,height:696});
  assert.equal(music.url(), url);
  assert.equal(context.pages().filter(t => t.url().startsWith(base)).length, 1);
  await p.locator('#onlySaved').click();
  assert.equal(await p.locator('.trackRow').count(), 2);
  assert.equal(await p.locator('.savedTag').count(), 2);
  await p.locator('#onlySaved').click();
  assert.equal(await p.locator('.trackRow').count(), 8);
  await playbackLinks(music,[trackUrl.slice(base.length),'/watch?v=abcdefghij1&list=PLsample01234','/watch?v=abc123DEF45&list=LM']);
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
  if (legacy) console.log('PASS mixed legacy extension and 1.7 widget, bridge, controls, album and playlist playback');
  else await verifyReaders(context, music, p);
}

async function verifyReaders(context, music, p) {
  const first = 'PLbudget00000';
  const sampleList = Array.from({length:8}, (_,i) =>
    '<ytmusic-two-row-item-renderer><a class="title" href="/playlist?list=PLbudget0000' +
    i + '">테스트 모음 ' + i + '</a></ytmusic-two-row-item-renderer>').join('');
  pages.set('/library/playlists', sampleList);
  const video = 'abc123DEF45';
  const single = '<ytmusic-shelf-renderer><ytmusic-responsive-list-item-renderer><a class="title-column" href="/watch?v=' +
    video + '&list=' + first + '">별빛 산책</a></ytmusic-responsive-list-item-renderer></ytmusic-shelf-renderer>';
  pages.set('/playlist?list=' + first, plShelf('테스트',single.replace(/<\/?ytmusic-shelf-renderer>/g,''),1));
  pages.set('/watch?v=' + video + '&list=' + first, silentPlayer(video, '별빛 산책'));
  await playbackLinks(music,['/watch?v='+video+'&list='+first,'/watch?list='+first]);
  const started = [];
  let peak = 0;
  const active = new Set();
  const count = tab => {
    started.push(tab);
    active.add(tab);
    peak = Math.max(peak, active.size);
    tab.once('close', () => active.delete(tab));
  };
  context.on('page', count);
  const hit = selector => p.locator(selector).click();
  const shown = text => p.getByText(text, { exact: true }).filter({visible:true}).first().waitFor({timeout:20000});
  const slot = () => p.locator('.albumTile').filter({hasText:'테스트 모음 0'});
  async function budget(expected, message) {
    await p.waitForTimeout(300);
    assert.equal(started.length,expected,message);
    assert.ok(peak<=1, message+' peak '+peak);
    assert.equal(active.size,0, message+' orphan tab');
    started.length=0;
    peak=0;
  }
  // Use the modal L layout for close/reopen and reader-budget checks.
  await p.setViewportSize({width:1688,height:696});
  await hit('#openAlbums'); await hit('#viewLists');
  // The previous tests may already have run long enough to trigger the automatic refresh.
  await p.waitForTimeout(600);
  if (!started.length){await hit('#shelfMore');await hit('#refreshAlbums');}
  await shown('9개');
  await p.waitForTimeout(1500);
  await budget(1,'8 blank playlists + LM: one index reader, zero cover readers');
  // LM was already opened. Every other visible tile still needs initials.
  assert.equal(await p.locator('.albumTile img[src^="data:image/svg"]').count(),2);
  assert.equal(await p.locator('.albumTile img').first().getAttribute('src'),'https://i.ytimg.com/vi/abc123DEF45/hqdefault.jpg');
  await hit('#closeAlbums');await hit('#openAlbums');await shown('9개');
  await budget(0,'reopen in memory');
  await hit('#viewRecords');await shown('42장');
  await p.waitForTimeout(550);
  if(started.length)await p.waitForTimeout(3200);
  await budget(started.length?1:0,'switch to albums uses at most one automatic refresh');
  await hit('#shelfMore');await hit('#refreshAlbums');await shown('42장');
  await budget(1,'albums + songs share one tab');
  await hit('#viewLists');await shown('9개');await budget(0,'return to lists');
  await slot().click();await shown('1곡');
  await budget(1,'load only requested track list');
  await hit('#shelfMore');await hit('#profileAlbum');await hit('.pinChoice');await hit('#dialogActions .primary');
  await p.locator('#collectionDialog').waitFor({state:'hidden'});
  await hit('#albumBack');
  assert.equal(await slot().locator('img').getAttribute('src'),'https://i.ytimg.com/vi/' + video + '/hqdefault.jpg');
  await hit('#shelfMore');await hit('#refreshAlbums');await shown('9개');await budget(1,'refresh with saved cover');
  assert.equal(await slot().locator('img').getAttribute('src'),'https://i.ytimg.com/vi/' + video + '/hqdefault.jpg');
  await slot().click();await shown('1곡');await hit('.shuffleAlbum');
  await p.locator('#library').waitFor({state:'hidden',timeout:18000});
  await music.locator('.shuffle[aria-pressed=true]').waitFor();
  await budget(0,'shuffle uses existing detail, plays on original tab');
  // A slow avatar during same-tab reload must keep the panel and forbid edits.
  await hit('#openAlbums');await shown('9개');
  await music.evaluate(()=>{document.querySelector('#avatar-btn').remove();});
  await p.locator('#player.checking').waitFor({timeout:4000});
  await p.waitForTimeout(1500);
  assert.ok(await slot().isVisible());
  await music.evaluate(()=>{ document.querySelector('ytmusic-nav-bar').innerHTML=
    '<button id="avatar-btn" data-channel-id="UCabcdefghijklmnopqrstuv">demo</button>'; });
  await p.locator('#player.checking').waitFor({state:'hidden'});
  assert.ok(await slot().isVisible());
  await budget(0,'late avatar retains the same open collection');
  await hit('#closeAlbums');
  // Different visible account, sign-out, and original account on the same worker.
  const switchTo = async id => {
    signedIn = id;
    await music.evaluate(key => {
      const nav = document.querySelector('ytmusic-nav-bar');
      nav.innerHTML = key ? '<button id="avatar-btn" data-channel-id="' + key + '">demo</button>' :
        '<a href="/signin">Sign in</a>';
    }, id);
    await p.locator('#library').waitFor({state:'hidden',timeout:4200});
  };
  await hit('#openAlbums');await shown('9개');
  await switchTo('UCzyxwvutsrqponmlkjihgfe');
  pages.set('/library/playlists',sampleList.replaceAll('테스트 모음','다른 계정'));
  await hit('#openAlbums');await hit('#viewLists');await shown('다른 계정 0');
  assert.equal(await slot().count(),0);
  assert.equal(await p.locator('.pinTag').count(),0);
  assert.equal(await p.locator('.albumTile img[src^="https:"]').count(),0);
  await budget(1,'new account has no prior rows, pins or first song cover');
  await switchTo('');
  await hit('#openAlbums');
  await p.getByText(/로그인 상태를 확인/).waitFor();
  await budget(0,'logout cannot restore either index');
  await switchTo('UCabcdefghijklmnopqrstuv');
  await p.reload();
  await p.locator('#song').filter({hasText:'별빛 산책'}).waitFor();
  await hit('#openAlbums');await hit('#viewRecords');await shown('42장');await hit('#viewLists');await shown('테스트 모음 0');
  assert.equal(await slot().locator('img').getAttribute('src'),'https://i.ytimg.com/vi/' + video + '/hqdefault.jpg');
  assert.equal(await slot().locator('.pinTag').count(),0);
  await budget(0,'IndexedDB restore after account switch and widget reload');
  await hit('#closeAlbums');
  await music.evaluate(()=>document.querySelector('ytmusic-player-bar').remove());
  await p.locator('.pick').first().waitFor();
  assert.equal(await p.locator('.pick strong').first().textContent(),'테스트 모음 0');
  assert.ok((await p.locator('.pick strong').allTextContents()).indexOf('좋아요 표시한 음악')>=1);
  await p.locator('#picks .pick').first().click();
  await music.waitForURL(base + '/watch?v=' + video + '&list=' + first);
  await p.locator('#player.idle').waitFor({ state: 'hidden', timeout: 18000 });
  await p.getByRole('button',{name:'일시정지',exact:true}).first().waitFor();
  await budget(0,'one tap from home plays a list without opening its detail panel');
  assert.equal(await p.locator('#library').isVisible(),false);
  context.off('page',count);
  console.log('PASS 8 blank playlists, no art tabs, one reader per refresh, zero on cache hit, scoped disk restore, logout, real shuffle and recent picks');
}

async function main() {
  const { createBridge } = await import('./bridge.mjs');
  let mock;
  const server = createBridge(JSON.parse(readFileSync(path.join(built, 'pair.json'), 'utf8')), async () => ({
    lines: [{ at: 0, text: '가사 테스트' }], plain: ''
  }), createProfiles(path.join(out, 'test-profiles')), async()=>{}, Date.now, path.join(out,'display'));
  server.listen(0, '127.0.0.1');
  await once(server, 'listening');
  // The initial navigation of an extension-created tab can precede Playwright routing.
  // Keep the entire Music origin on loopback, including the initial document.
  let profileMarkup;
  const site = createServer((req, res) => {
    if(audit(req,res))return;
    if(!legacy && req.url.startsWith('/search?')){
      // Music rewrites %20 to + and may add unrelated tracking parameters.
      const end=res.end.bind(res);
      res.end=html=>end('<script>{const url=new URL(location.href);url.searchParams.set("extra","1");'+
        'url.searchParams.sort();history.replaceState(null,"",url)}</script>'+html);
    }
    if(mock?.(req,res))return;
    if (serveDiscovery(req,res,pages)) return;
    const nav=!req.url.startsWith('/watch?') && !legacy ? hiddenNav : profileMarkup ?? '<ytmusic-nav-bar><button id="avatar-btn" data-channel-id="'+signedIn+'">demo</button></ytmusic-nav-bar>';
    if (req.url==='/watch?list=PLbudget00000') {
      res.writeHead(302,{Location:'/watch?v=abc123DEF45&list=PLbudget00000'});return res.end();
    }
    if (!pages.has(req.url) && servePlaylist(req, res, nav)) return;
    if (req.url === '/browse/MPREb1000') {
      res.writeHead(302, { Location: '/playlist?list=OLAK5uy_123456' });
      return res.end();
    }
    res.writeHead(pages.has(req.url) ? 200 : 404, { 'Content-Type': 'text/html; charset=utf-8', 'Cache-Control': 'no-store' });
    res.end((pages.get(req.url) || '') + nav);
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
    if (legacy) {
      const source = name => readFileSync(path.join(legacy,name),'utf8');
      assert.ok(['1.2.1','1.3.0'].includes(JSON.parse(source('manifest.json')).version));
      if (JSON.parse(source('manifest.json')).version==='1.3.0') writeFileSync(path.join(extension,'catalog.js'),source('catalog.js'));
      const keys = JSON.parse(readFileSync(path.join(built,'pair.json'),'utf8'));
      for (const name of ['manifest.json','albums.js','youtube.js','playlists.js','worker.js']) {
        writeFileSync(path.join(extension,name), source(name).replace('__PLAYER_KEY__',keys.playerKey));
      }
    }
    for (const name of ['extension/manifest.json','extension/worker.js', 'widget/player.js']) {
      writeFileSync(path.join(out, name), read(name)
        .replaceAll('127.0.0.1:17832/', '127.0.0.1:' + server.address().port + '/')
        .replaceAll('https://music.youtube.com/*', 'http://127.0.0.1/*')
        .replaceAll('https://music.youtube.com', base));
    }
    if(process.env.EDGE_READER_ONLY){
      const file=path.join(extension,'manifest.json');
      const spec=JSON.parse(readFileSync(file,'utf8'));
      spec.content_scripts[0].exclude_matches=['http://127.0.0.1/disconnected*'];
      writeFileSync(file,JSON.stringify(spec));
    }
    // Cover the optional, read-only widget fallback here. The production
    // display listener is tested with a real native guard by surface-test.
    const listener=path.join(extension,'worker.js');
    if(!legacy)writeFileSync(listener,readFileSync(listener,'utf8').replace('if(globalThis.indexedDB && chrome.windows?.create)','if(false)'));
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
        contentType: 'image/svg+xml', body: '<svg xmlns="http://www.w3.org/2000/svg" width="480" height="360"/>'
      }));
    }
    if(process.env.EDGE_READER_ONLY){
      assert.ok(!legacy);
      const {widgetKey}=JSON.parse(readFileSync(path.join(built,'pair.json'),'utf8'));
      const request=async(route,data={})=>(await fetch('http://127.0.0.1:'+server.address().port+'/'+route,
        {method:'POST',headers:{'Content-Type':'application/json','X-Edge-Key':widgetKey},body:JSON.stringify(data)})).json();
      await readerFixture({context,base,widget,silentPlayer,request,serve:fn=>{mock=fn;}});
      assert.deepEqual(errors,[]);
      return;
    }
    const onlyRecovery=!!process.env.EDGE_RECOVERY_ONLY;
    if (!process.env.EDGE_DISCOVER_ONLY && !onlyRecovery) {
      await preview(context);
      await fallback(context);
      await connected(context);
    }
    if (!legacy) {
      const idle=await context.newPage();
      for (const tab of context.pages().filter(page=>page!==idle)) await tab.close();
      signedIn='UCtestdiscovery1234567890';
      if (!onlyRecovery) await discovery({context,pages,base,widget,silentPlayer,playbackLinks});
      if (!process.env.EDGE_DISCOVER_ONLY) {
        for (const tab of context.pages().filter(page=>page!==idle)) await tab.close();
        const endpoint='http://127.0.0.1:'+server.address().port+'/state';
        const {widgetKey}=JSON.parse(readFileSync(path.join(built,'pair.json'),'utf8'));
        const state=async()=> (await fetch(endpoint,{method:'POST',headers:{'Content-Type':'application/json','X-Edge-Key':widgetKey},body:'{}'})).json();
        await recovery({context,pages,base,widget,silentPlayer,playbackLinks,state,nav:markup=>{profileMarkup=markup;}});
      }
    }
    assert.deepEqual(errors, []);
    if (!process.env.EDGE_DISCOVER_ONLY && !onlyRecovery) console.log('PASS offline preview, fallback, MV3 ↔ loopback ↔ widget, lyrics, saved albums, tracks and 12 layouts');
  } finally {
    await context?.close();
    server.close();
    server.closeAllConnections();
    site.close();
    site.closeAllConnections();
    checkSafety();
  }
}

main().catch(error => { console.error(error); process.exitCode = 1; }).finally(() => {
  if (path.dirname(out) === path.resolve(tmpdir()) && /^edge-album-qa-[\w-]+$/.test(path.basename(out))) {
    rmSync(out, { recursive: true, force: true });
  }
});
