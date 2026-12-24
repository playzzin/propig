// Offline widget integration. Use the very same inline scripts as Preview.html.
import {createRequire} from 'node:module';
import {pathToFileURL} from 'node:url';
import {resolve} from 'node:path';
import assert from 'node:assert/strict';
const {chromium}=createRequire(import.meta.url)('playwright-core');
const browser=await chromium.launch({headless:true});
const sizes=[[2536,696],[1688,696],[840,696],[840,344],[696,416],[696,840],[696,1688],[696,2536],
  [316,129],[316,262],[633,262],[956,262]];
const page=await browser.newPage({viewport:{width:2536,height:696},hasTouch:true});
const errors=[];
page.on('pageerror',e=>errors.push(e.message));
page.setDefaultTimeout(3800);
const q=selector=>page.locator(selector);
const hit=selector=>q(selector).tap();
const key=text=>q('#keyboard').getByRole('button',{name:text,exact:true}).tap();
const choice=name=>q('#collectionDialog').getByRole('button',{name,exact:true}).tap();
const words=async s=>{for (const c of s) await key(c);};
async function fit(width,height) {
  await page.setViewportSize({width,height});
  await page.evaluate(()=>new Promise(resolve=>requestAnimationFrame(()=>requestAnimationFrame(()=>resolve()))));
}
async function fits(css) {
  const bad=await q(css).evaluateAll(nodes=>nodes.filter(el=>{
    const r=el.getBoundingClientRect();
    const pad=el.closest('.namePad')?.parentElement.getBoundingClientRect();
    if(r.width>0 && pad && (r.bottom>pad.bottom+1 || r.top<pad.top-1))return true;
    if(r.width>0 && el.matches('strong,#workMessage,.namePad button') && el.scrollHeight>el.clientHeight+1)return true;
    return r.width>0 && (r.left < -1 || r.top < -1 || r.right>innerWidth+1 || r.bottom>innerHeight+1 ||
      !el.contains(document.elementFromPoint(r.x+r.width/2,r.y+r.height/2)));
  }).map(el=>[el.id||el.textContent.trim().slice(0,12),Math.round(el.getBoundingClientRect().right)]));
  assert.deepEqual(bad,[],JSON.stringify(page.viewportSize())+' '+css+' '+JSON.stringify(bad));
}
async function checkShelf() {
  await fits('.albumTile strong,#pager button,#albumPage');
  const clipped=await page.evaluate(()=>{
    const bad=[];
    for (const el of document.querySelectorAll('.albumTile strong,.albumTile small')) {
      if (!el.textContent) continue;
      const box=el.getBoundingClientRect(), card=el.closest('.albumTile').getBoundingClientRect();
      const image=el.closest('.albumTile').querySelector('img').getBoundingClientRect();
      const line=parseFloat(getComputedStyle(el).lineHeight);
      if (box.height+1<line || el.scrollHeight>el.clientHeight+1 || (box.left<image.right-1 && box.top<image.bottom-1) || box.bottom>card.bottom+1)
        bad.push([el.textContent,box.height,line]);
    }
    if (!document.querySelector('#pager').hidden) {
      const next=document.querySelector('#nextAlbums').getBoundingClientRect();
      const right=parseFloat(getComputedStyle(document.querySelector('#library')).paddingRight);
      if (innerWidth-next.right<right-1 || innerHeight-next.bottom<2) bad.push(['pager',innerWidth-next.right,right]);
    }
    return bad;
  });
  assert.deepEqual(clipped,[],JSON.stringify([page.viewportSize(),clipped]));
}
async function songControls(w,h) {
  const first=q('.found').first();
  const result=await first.evaluate(row=>{
    const bounds=s=>row.querySelector(s).getBoundingClientRect();
    const cover=bounds('img'),more=bounds('.resultMenu'),main=bounds('.foundMain');
    const points=[.1,.5,.9];
    return {
      x:cover.x+cover.width/2,y:cover.y+cover.height/2,
      play:points.every(x=>points.every(y=>document.elementFromPoint(cover.x+x*cover.width,cover.y+y*cover.height)
        ?.closest('button')===row.querySelector('.foundMain'))),
      size:Math.min(more.width,more.height), separate:more.left>=main.right-.1 && more.right<=innerWidth+.1
    };
  });
  assert.ok(result.play,JSON.stringify({w,h,result}));
  if(h>300)assert.ok(result.separate && result.size>=44,JSON.stringify({w,h,result}));
  else{
    assert.equal(result.size,0);
    await page.mouse.move(result.x,result.y);await page.mouse.down();await page.waitForTimeout(620);await page.mouse.up();
    await q('#collectionDialog').getByText('다음에 재생',{exact:true}).waitFor({state:'attached'});
    await hit('#cancelDialog');
    assert.ok(await q('#explore').isVisible());
  }
  await page.touchscreen.tap(result.x,result.y);
  await q('#explore').waitFor({state:'hidden'});
  assert.equal(await q('#song').textContent(),'파도 너머');
}
async function firstPage(){
  if(!await q('#pager').isVisible())return;
  await hit('#nextAlbums');assert.match(await q('#albumPage').textContent(),/^2 /);
  await q('.albumTile').first().tap();await q('.trackRow').first().waitFor();
  await hit('#albumBack');await q('.albumTile').first().waitFor();
  assert.match(await q('#albumPage').textContent(),/^2 /);
  const isRecord=await q('#viewRecords').getAttribute('aria-pressed')==='true';
  if(await q('#closeAlbums').isVisible()){await hit('#closeAlbums');await hit('#openAlbums');}
  else {await hit('#openHome');await hit('#viewLists');}
  if(isRecord)await hit('#viewRecords');
  await q('.albumTile').first().waitFor();
  assert.match(await q('#albumPage').textContent(),/^1 /);
}
async function shot(name) {
  if (process.env.EDGE_SCREENS) await page.screenshot({path:resolve('output','edge151-'+name+'.png')});
}
try {
  await page.route(/^https?:/,route=>route.abort());
  await page.goto(pathToFileURL(resolve(process.argv[2] || 'output/EdgeMusic','Preview.html')).href);
  const html=await q('iframe').getAttribute('srcdoc');
  await page.goto('about:blank');
  await page.setContent(html);
  await q('#openSearch').waitFor();await shot('main');
  await hit('#openSearch');
  await words('ㄱㅏㅂㅅ');assert.equal(await q('#query').inputValue(),'값');
  await key('ㅣ');assert.equal(await q('#query').inputValue(),'갑시');
  await key('⌫');assert.equal(await q('#query').inputValue(),'값');
  await key('⌫');assert.equal(await q('#query').inputValue(),'갑');
  await hit('#clearQuery');await words('ㅇㅣㄹㄱㅇㅓㄱㅗㅏ');assert.equal(await q('#query').inputValue(),'읽어과');
  await hit('#clearQuery');await key('⇧');await words('ㄲㅏ');assert.equal(await q('#query').inputValue(),'까');
  await hit('#clearQuery');await key('ABC');await words('iu');await key('123');await words('12');
  assert.equal(await q('#query').inputValue(),'iu12');await key('한글');await hit('#clearQuery');
  await words('ㅍㅏㄷㅗ');await key('검색');
  await q('.foundMain').first().waitFor();await shot('search');
  await q('.foundMain').first().tap();
  await q('#explore').waitFor({state:'hidden'});
  assert.equal(await q('#song').textContent(),'파도 너머');
  await hit('#openSearch');await q('.historyChoice').first().waitFor();await hit('.forget');
  assert.equal(await q('.historyChoice').count(),0);
  await q('#query').fill('서하');await q('#query').press('Enter');
  await q('.found').first().waitFor();
  await q('#filters').getByText('아티스트',{exact:true}).tap();
  await q('.foundMain').first().tap();
  await q('#filters').getByText('인기곡').waitFor();
  await hit('#goBack');await hit('#closeSearch');
  await hit('#moreNow');await choice('취침 타이머');await choice('15분');
  await q('#timerBadge').waitFor();await hit('#timerBadge');await choice('타이머 취소');
  await q('#timerBadge').waitFor({state:'hidden'});
  await hit('#openSearch');await q('#query').fill('파도');await q('#query').press('Enter');
  await q('.found').first().waitFor();
  for (const [w,h] of sizes) {
    await fit(w,h);
    if (process.env.EDGE_TRACE) console.log('layout',w,h);
    const small=await q('#player').getAttribute('data-size')==='s';
    if (small) {await hit('#historyView');await q('.historyChoice').first().waitFor();await hit('#query');await fits('#keyboard button');await hit('#submitQuery');}
    if (w===840&&h===344) await shot('small');
    if (w===696&&h===840) await shot('portrait');
    await fits('#query,#submitQuery,#closeSearch,#filters button,.found:first-child button,.found:first-child strong,#keyboard button');
    if (w===2536||w===956) await fits('#song,.transport button');
    await songControls(w,h);
    await page.waitForFunction(()=>!document.querySelector('#player').classList.contains('inMenu')||document.querySelector('#player').classList.contains('wideMusic'));
    await fits('#source,#musicNav button,#moreNow,#openAlbums,.transport button,#words,#list');
    if(w===840&&h===344)await shot('player-small');
    if(await q('#openAlbums').isVisible())await hit('#openAlbums');else await hit('#viewLists');
    await q('.albumTile').first().waitFor();
    await fits('#musicNav button,#albumSearch,#viewLists,#viewRecords,#closeAlbums,#sortAlbums,#shelfMore');
    await checkShelf();
    await hit('#viewLists');await q('.albumTile').filter({hasText:'출근길'}).waitFor();
    await checkShelf();await firstPage();
    if (w===840&&h===344) await shot('lists');
    assert.equal(await q('#newList,#addSongs,#editSongs,#saveRecord,.minusSong').count(),0);
    await q('.albumTile').filter({hasText:'출근길'}).tap();
    await q('.trackRow').first().waitFor();
    await fits('#albumBack,#shelfMore,.recordActions button,.songGroup:first-child .trackLabel strong,#launchMusic');
    await hit('#albumBack');
    await hit('#viewRecords');await q('#viewRecords[aria-pressed=true]').waitFor();
    await firstPage();
    await q('.albumTile').first().tap();await q('.trackRow').first().waitFor();
    await fits('#albumBack,#shelfMore,#closeAlbums,#onlySaved,.recordActions button');
    if(await q('#closeAlbums').isVisible())await hit('#closeAlbums');
    await hit('#openSearch');
    await q('#query').fill('파도');await q('#query').press('Enter');await q('.found').first().waitFor();
  }
  await fit(2536,696);
  assert.equal(await q('.addResult,#workBar,#undoWork,#quickSave').count(),0);
  await fits('#launchMusic,#musicNav button');
  await hit('#closeSearch');await hit('#openHome');
  await q('#mix .pick').first().waitFor();await shot('mix');
  await hit('#moreNow');await shot('more');
  await page.goto('data:text/html,<p>preview</p>#start');
  await page.setContent(html);
  await q('#viewLists[aria-pressed=true]').waitFor();
  await hit('#openHome');
  await q('.pick').first().waitFor();
  await q('#again').waitFor();
  await shot('home');
  for (const [w,h] of sizes) {
    await fit(w,h);
    await fits('#musicNav button,.homeStrip .pick:first-child');
  }
  await q('#mix .pick').first().tap();
  await q('#explore').waitFor({state:'hidden'});
  await q('#player.idle').waitFor({state:'hidden'});
  await q('#song').waitFor();
  assert.deepEqual(errors,[]);
  console.log('PASS Korean compound strokes, deletion, shift, English, digits, touch search to playback, IME/Enter, history, timer, cover hit regions, menu size or hold, read-only controls, page reset, 12 layouts');
} finally {await browser.close();}
