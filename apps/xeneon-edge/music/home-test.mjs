// Fast UI regressions. Every HTTP request, including the bridge, is intercepted.
import assert from 'node:assert/strict';
import { createRequire } from 'node:module';
import { pathToFileURL } from 'node:url';
import { resolve } from 'node:path';
import { setTimeout as wait } from 'node:timers/promises';
const { chromium } = createRequire(import.meta.url)('playwright-core');
const file = pathToFileURL(resolve(process.argv[2] || 'output/EdgeMusic', 'widget/index.html')).href;
const sizes = [[2536,696],[1688,696],[840,696],[840,344],[696,416],[696,840],[696,1688],[696,2536],
  [316,129],[316,262],[633,262],[956,262]];
const a = { id: 'PLpinned000000', title: '고정 음악', art: 'https://lh3.googleusercontent.com/test=w80-h80-l90-rj', artist: '테스트' };
const b = { id: 'PLregular00001', title: '저녁 시간', art: 'https://i.ytimg.com/vi/abcdefghijk/hqdefault.jpg', artist: '가수' };
const c = { id: 'PLrecent000001', title: '최근 목록', artist: '가수' };
const lm = { id: 'LM', title: '좋아요 표시한 음악', artist: 'YouTube Music' };
const track = { id:'abcdefghijk', title:'첫 노래', match:'abc', artist:'가수', playing:true, duration:200,
  capabilities:['playPause','next','previous','shuffle'], queue: [{title:'예측한 다음 노래', id:'next', artist:'가수', art:a.art}], history:[] };
let openError,screenChecked=false;
let offlineTest=false,audibleReload=false;
let state = null, connected = true, legacy = false, launches = 0, plays = [], mode = '';
let commands = [];
const requests = [],routes=[];
const images = [];
const browser = await chromium.launch({headless:true});
try {
  const p = await browser.newPage({ reducedMotion: 'reduce' });
  const errors = [];
  p.on('pageerror', e => errors.push(e.message));
  const q = selector => p.locator(selector);
  p.setDefaultTimeout(4200);
  await p.route(/^https?:/, async route => {
    const req = route.request(), u = new URL(req.url());
    if (u.protocol === 'https:') {
      images.push(u.href);
      if (u.hostname === 'lh3.googleusercontent.com' && !u.href.includes('=w80-h80')) return route.abort();
      const dims = u.hostname === 'i.ytimg.com' ? [120,90] : [80,80];
      return route.fulfill({contentType:'image/svg+xml', body:'<svg xmlns="http://www.w3.org/2000/svg" width="' +
        dims[0] + '" height="' + dims[1] + '"/>'});
    }
    if (u.origin !== 'http://127.0.0.1:17832') return route.abort();
    const headers = {'access-control-allow-origin':'*','access-control-allow-headers':'content-type,x-edge-key',
      'access-control-allow-methods':'POST'};
    if (req.method() === 'OPTIONS') return route.fulfill({ status: 204, headers });
    const send = json => route.fulfill({ status: 200, headers, json });
    const data = req.postDataJSON();
    if (u.pathname === '/state' && audibleReload) return send({
      library:true,playerGuard:true,reloadNeeded:true,audibleReload:true,screenChecked,workerVersion:'1.6.5',surface:true,checking:true
    });
    if (u.pathname === '/state' && offlineTest) return send({
      library:connected,noTab:!connected,canOpen:true,surface:connected,discover:connected,workerVersion:connected?'1.6.5':'',
      state:connected && offlineTest==='match'?state:null,
      covers:connected?(offlineTest==='match'?{ticket:'old',ready:true}:{ticket:'new',ready:false}):{ticket:'old',items:[a]},
      scope:connected?(offlineTest==='match'?'a':'b').repeat(64):''
    });
    if (u.pathname === '/state') return send({ state, library: connected, playlists:connected, canOpen:true,
      workerVersion: legacy ? '1.2.1' : '1.3.0', scope: legacy ? '' : 'a'.repeat(64), preferences:{allowLyrics:false} });
    if (u.pathname === '/surface') {
      if(data.view==='playlist'){routes.push(data);return send({ok:true});}
      launches++;
      if(openError)return send({error:openError});
      assert.deepEqual(data, {view:'music'});
      return send({ ok:true });
    }
    if (u.pathname === '/profiles') return send({items:[{id:a.id, pinned:true}]});
    if (u.pathname === '/command') {
      commands.push(data);
      await wait(260);
      state = {...track, id:'abcdefghi' + String(commands.length).padStart(2,'0'), title:'실제 결과 ' + commands.length};
      return send({ok:true});
    }
    if (u.pathname !== '/library') return route.abort();
    requests.push(data.action);
    if (data.action === 'home') {
      assert.ok(!legacy);
      return send({items:[c,a,lm]});
    }
    if (data.action === 'albums') return send({items:[{ ...a, id:'MPREalbum001' }, { ...b, id:'MPREalbum002' }]});
    if (data.action === 'lists') return send({items:[b,c,lm,a]});
    if (data.action === 'tracks') return send({items:[{ ...track, id:'1', disabled:true },{ ...track, id:'2' }]});
    if (data.action === 'startList' && offlineTest==='match'){
      plays.push(data);
      state={...track,list:a.id};
      return send({ok:true});
    }
    if (data.action === 'play') {
      plays.push(data);
      if (mode === 'paused') return send({error:'paused'});
      state = {...track};
      return send({ok:true,shuffled:!!data.shuffle});
    }
    assert.ok(!['add','delete','remove','create','rename'].includes(data.action));
    return route.abort();
  });
  const fit = async (width,height) => {
    await p.setViewportSize({width,height});
    await p.evaluate(() => new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(() => resolve()))));
  };
  async function checkInside(selector,w,h) {
    const bad = await q(selector).evaluateAll(nodes=>nodes.filter(el=>{
      const r=el.getBoundingClientRect();
      return r.width && (r.x < -1 || r.y < -1 || r.right>innerWidth+1 || r.bottom>innerHeight+1 ||
        !el.contains(document.elementFromPoint(r.x+r.width/2, r.y+r.height/2)));
    }).map(el=>el.id||el.className));
    assert.deepEqual(bad,[],w+'x'+h+' '+bad);
  }
  await fit(2536,696);
  await p.goto(file);
  await q('.albumTile').first().waitFor();
  await q('#openHome').click();
  await q('.pick').first().waitFor();
  assert.deepEqual(await q('.pick strong').allTextContents(),[c.title,a.title,lm.title]);
  assert.deepEqual(requests, ['lists','home']);
  for (const [w,h] of sizes) {
    await fit(w,h);
    await checkInside('#openHome,#openAlbums,.pick:first-child',w,h);
  }
  await fit(2536,696);
  await q('.pickImage').first().click();
  await q('#song').filter({hasText:'첫 노래'}).waitFor();
  assert.equal(plays[0].album,c.id); assert.equal(plays[0].song,'2');
  assert.equal(await q('#openAlbums').getAttribute('aria-label'),'보관함');
  assert.equal(await q('#playlist').textContent(),'대기열');
  await q('#viewRecords').click();
  await q('.albumImage').first().waitFor();
  await q('.albumCard:nth-child(2) img[src^="data:image/svg"]').waitFor();
  assert.ok(images.some(src=>src.endsWith('=w640-h640-l90-rj')));
  await p.waitForFunction(src=>document.querySelector('.albumImage').src===src,a.art);
  await q('.playAll').first().click();
  await q('.playAll[aria-busy=true]').waitFor({state:'hidden'});
  assert.ok(await q('#library').isVisible());
  assert.equal(plays.at(-1).album,'MPREalbum001');
  assert.equal(plays.at(-1).song,'2');
  await q('#viewLists').click();
  await p.getByText('4개',{ exact:true }).waitFor();
  assert.deepEqual(await q('.albumTile strong').allTextContents(),[lm.title,b.title,c.title,a.title]);
  for (const [w,h] of sizes) {
    await fit(w,h);
    await checkInside('#shelfTools input,.playAll,#closeAlbums,#viewLists',w,h);
    assert.equal(await q('#albumSearch').getAttribute('placeholder'),w/h>3?'필터':'검색');
  }
  await fit(2536,696);
  await q('.albumTile').filter({hasText:b.title}).click();
  await q('.recordInfo .albumImage').waitFor();
  await q('#launchMusic').click();await q('#launchMusic:not([disabled])').waitFor();
  await q('.songMore').last().click();
  await q('#collectionDialog').getByRole('button',{name:'YouTube Music에서 열기',exact:true}).click();
  await q('#launchMusic:not([disabled])').waitFor();
  const route={view:'playlist',album:b.id,title:b.title};
  assert.deepEqual(routes,[route,route]);
  await q('#albumBack').click();
  await q('.albumTile').first().click();
  await q('.recordInfo .albumImage').waitFor();
  const art=await q('.recordInfo .albumImage').boundingBox();
  assert.ok(art.width>=64 && art.height===art.width,'square cover in the compact action row');
  for (const [w,h] of sizes) {
    await fit(w,h);
    await checkInside('.startAlbum,.shuffleAlbum,#albumBack,#closeAlbums',w,h);
  }
  await fit(2536,696);
  await q('.shuffleAlbum').click();
  await q('#toast').filter({hasText:'셔플 상태'}).or(q('#toast').filter({hasText:'재생 중'})).first().waitFor();
  assert.ok(await q('#library').isVisible());
  assert.equal(plays.at(-1).shuffle,true);
  assert.equal(await q('#quickSave,#editSongs,#workBar,.addResult').count(),0);
  assert.ok(await q('#launchMusic').isVisible());
  const next = q('[data-action=next]');
  await next.click();
  assert.equal(await q('#song').textContent(),'예측한 다음 노래');
  assert.equal(await q('#albumArt').getAttribute('src'),a.art);
  await wait(180); await next.click();
  assert.ok(await q('#transition').isVisible());
  await wait(180);await q('[data-action=previous]').click();
  await q('#song').filter({hasText:'실제 결과 3'}).waitFor();
  assert.deepEqual(commands.map(x=>x.action),['next','next','previous']);
  assert.equal(new Set(commands.map(x=>x.id)).size,3);
  assert.ok(!requests.includes('cover'));
  state=null;connected=false;legacy=true;
  await p.reload();await q('#launchMusic').waitFor();
  await q('#launchMusic').evaluate(el=>{el.click();el.click();el.click();});
  await wait(120);assert.equal(launches,1);
  connected=true;
  await q('.albumTile').first().waitFor();await q('#openHome').click();
  await q('.pick').waitFor();
  assert.ok(await q('#launchMusic').isVisible());
  mode='paused';
  await q('.pick').click();
  await q('#playHelp').filter({hasText:'YouTube Music을 열고 ▶를 한 번 눌러 주세요'}).waitFor();
  assert.ok(await q('#status').isHidden());
  assert.deepEqual(requests.slice(-3),['lists','tracks','play']);
  const prior=plays.length;
  offlineTest=true;connected=false;legacy=false;
  await p.addInitScript(()=>{
    const schedule=window.setTimeout;
    window.setTimeout=(fn,ms,...args)=>{
      if(ms===60000)window.expire=fn;
      return schedule(fn,ms,...args);
    };
  });
  await p.reload();await q('#picks .pick').click();
  await q('#launchWait').waitFor();await q('#cancelLaunch').click();
  assert.equal(await q('#launchWait').isVisible(),false);
  await q('#picks .pick').click();await p.evaluate(()=>window.expire());
  await q('#toast').filter({hasText:'연결 상태'}).waitFor();assert.ok(await q('#launchWait').isHidden());
  await q('#picks .pick').click();connected=true;
  await q('#toast').filter({hasText:'계정이 바뀌어'}).waitFor();
  assert.equal(plays.length,prior);assert.equal(launches,4);
  console.log('PASS offline play cancellation, 60-second deadline, mismatched ticket and one launch per explicit press');
  offlineTest='match';connected=false;state=null;
  await p.reload();
  const beforeResume=requests.length;
  await q('#picks .pick').click();connected=true;
  await q('.albumCard[aria-current=true]').waitFor();
  assert.equal(plays.length,prior+1);
  assert.equal(plays.at(-1).resume,'old');
  assert.equal(plays.at(-1).album,a.id);
  assert.deepEqual(requests.slice(beforeResume),['startList','lists']);
  assert.equal(launches,5);
  console.log('PASS offline one tap resumes once before XL starts its automatic playlist read');
  offlineTest=false;legacy=false;connected=true;
  state=track;audibleReload=true;
  await p.reload();
  const hint='YouTube Music 다시 열기';
  await q('#playHelp').filter({hasText:'YouTube Music 화면을 확인해 주세요'}).waitFor();
  assert.ok(await q('#launchMusic').isEnabled());
  assert.doesNotMatch(await q('body').innerText(),/F5/);
  for(const [width,height] of sizes){
    await fit(width,height);
    await checkInside('#playHelp',width,height);
  }
  await fit(2536,696);
  await q('#playHelp').click();
  await wait(200);
  assert.equal(launches,6);
  screenChecked=true;
  await q('#playHelp').filter({hasText:hint}).waitFor();
  audibleReload=false;
  await q('#song').filter({hasText:track.title}).waitFor();
  assert.ok(await q('#launchMusic').isEnabled());
  assert.ok(await q('#playHelp').isHidden());
  for(const [code,hint] of Object.entries({tabs:'다른 탭',closed:'끊겼어요',returning:'돌아오는 중',busy:'여는 중',
      timeout:'제시간에',worker:'확장이 응답하지',helper:'도우미',popup:'전용 창을 만들지',bounds:'맞추지',old:'업데이트',reload:'화면을 확인',changed:'주소가 바뀌어'})){
    openError=code;
    await q('#launchMusic').click();
    await q('#toast').filter({hasText:hint}).waitFor();
    assert.ok(await q('#launchMusic').isEnabled());
  }
  console.log('PASS 12 distinct window errors and launch button recovery');
  console.log('PASS audible stalled tab, tap to inspect, touch-only retry after inspection and reconnect');
  assert.deepEqual(errors,[]);
  console.log('PASS home and controls at 12 sizes, cover play, shuffle, artwork, progress, skip preview, 3 taps, launcher, legacy and paused help');
} finally { await browser.close(); }
