// Renderer-level regression test. Never opens a network page or an account.
// The same fixture runs with the original 1.6.0 renderer and the current one.
import assert from 'node:assert/strict';
import {createRequire} from 'node:module';
import {readFileSync} from 'node:fs';
import {execFileSync} from 'node:child_process';
import {musicPage} from './surface-fixture.mjs';

const {chromium}=createRequire(import.meta.url)('playwright-core');
const baseline=process.argv.includes('--baseline');
const previous=process.argv.includes('--previous');
const source=file=>baseline||previous?
  execFileSync('git',['show',(baseline?'0dbcf088':'2f5856a5')+':apps/xeneon-music/'+file],{encoding:'utf8',windowsHide:true}):
  readFileSync(new URL(file,import.meta.url),'utf8');
const browser=await chromium.launch({executablePath:process.env.EDGE_TEST_CHROMIUM,headless:true});
const page=await browser.newPage({viewport:{width:2560,height:720},hasTouch:true});
const errors=[],failures=[];
page.on('pageerror',error=>errors.push(error.message));
page.setDefaultTimeout(2500);
const check=(id,pass,data)=>{
  console.log(pass?'PASS':'FAIL',id,JSON.stringify(data));
  if(!pass)failures.push(id);
};
const widths=()=>page.evaluate(()=>[...document.querySelectorAll('.strip')].map(strip=>strip.firstElementChild.offsetWidth));
const reset=()=>page.evaluate(()=>{window.visit('/','home');window.moves.length=window.enterKeys.length=window.submits=0;});
const show=route=>page.evaluate(route=>window.showSurface(route),route);
const result=()=>page.evaluate(()=>({path:location.pathname+location.search,moves:window.moves,submits:window.submits,keys:window.enterKeys,
  hint:document.querySelector('[popover]')?.shadowRoot.querySelector('.notice:not([hidden])')?.textContent||''}));
const settle=async fn=>{
  for(let i=0;i<50;i++){const state=await result();if(fn(state))return state;await page.waitForTimeout(50);}
  return result();
};
try{
  await page.route('**/*',route=>route.request().url()==='http://127.0.0.1/'?
    route.fulfill({contentType:'text/html; charset=utf-8',body:musicPage('/')}):route.abort());
  await page.goto('http://127.0.0.1/');
  const first=await page.evaluate(()=>{
    const id='fixture';
    let receive,ticket,heartbeat;
    chrome.runtime={id,onMessage:{addListener:fn=>{receive=fn;}}};
    const send=m=>{let response;receive(m,{id},r=>{response=r;});return response;};
    window.endSurface=()=>{clearInterval(heartbeat);if(ticket)send({type:'surfaceEnd',ticket});};
    window.showSurface=route=>{
      window.endSurface();ticket=crypto.randomUUID();
      const {doc}=send({type:'surfaceInfo'});
      send({type:'surfaceStart',doc,ticket});
      heartbeat=setInterval(()=>send({type:'surfacePulse',ticket}),400);
      send({type:'surfaceRoute',ticket,route});
    };
    return window.pageIdentity;
  });
  await page.addScriptTag({content:source('widget/keyboard.js')});
  await page.addScriptTag({content:source('extension/surface.js')});
  assert.deepEqual(await widths(),[226,226]);
  await show({view:'music'});
  const cards=await widths();
  check('R1',cards.every(w=>w===226),cards);
  const icons=await page.evaluate(()=>{
    const bounds=n=>n.getBoundingClientRect();
    const back=bounds(document.querySelector('[popover]').shadowRoot.querySelector('.back'));
    const shapes=[...document.querySelectorAll('#avatar-btn img,#right-content yt-icon,main header yt-icon')];
    const pictures=shapes.map(n=>[n.offsetWidth,n.offsetHeight]);
    const buttons=shapes.map(n=>bounds(n.closest('button')));
    return {pictures,navRight:Math.max(...buttons.slice(0,3).map(b=>b.right)),backLeft:back.left,targets:buttons.every(b=>b.width>=64 && b.height>=64),
      separated:buttons.every(b=>b.right<=back.left || b.top>=back.bottom),back:back.height,
      guide:parseFloat(getComputedStyle(document.querySelector('ytmusic-guide-entry-renderer .title')).fontSize)};
  });
  check('S2.nav',icons.navRight+12<=icons.backLeft,[icons.navRight,icons.backLeft]);
  check('R6.icons',icons.pictures.length>=5 && icons.pictures.every(([w,h])=>w>0 && w<=32 && h>0 && h<=32) &&
    icons.guide>=20 && icons.targets && icons.separated && icons.back>=64,icons);

  const measure=key=>page.evaluate(key=>{
    window.visit(key==='results'?'/search?q=demo':'/playlist?list=PLfixture001',key);
    const rect=n=>n.getBoundingClientRect();
    const $=s=>document.querySelector(s);
    const row=$('main ytmusic-responsive-list-item-renderer');
    const menu=row.querySelector('ytmusic-menu-renderer'),button=menu.querySelector('[aria-label="작업 메뉴"]');
    const m=rect(menu),b=rect(button);
    const bar=rect($('ytmusic-player-bar')),top=rect($('ytmusic-nav-bar')).bottom;
    const rows=[...document.querySelectorAll('main ytmusic-responsive-list-item-renderer')].map(rect)
      .filter(r=>r.height>=64 && r.top>=top && r.bottom<=bar.top &&
        document.elementFromPoint(r.left+5,r.bottom-2)?.closest('ytmusic-responsive-list-item-renderer')).length;
    const popup=$('ytmusic-menu-popup-renderer');
    const chip=$('ytmusic-chip-cloud-chip-renderer yt-formatted-string');
    const play=$('#primary #buttons button');
    return {width:Math.round(rect(row).width),rows,bar:bar.height,barTop:bar.top,
      playBottom:play&&rect(play).bottom,reachablePlay:!!play && rect(play).height>=64 &&
        play.contains(document.elementFromPoint(rect(play).left+30,rect(play).bottom-1)),
      card:Math.round($('ytmusic-card-shelf-renderer .content')?.getBoundingClientRect().width||0),
      chip:chip?parseFloat(getComputedStyle(chip).fontSize):0,
      opacity:Number(getComputedStyle(button.parentNode).opacity),menu:m.width,
      reachable:b.width>=64 && b.height>=64 && b.right<=innerWidth && button.contains(document.elementFromPoint(b.x+b.width/2,b.y+b.height/2)),
      rowLike:row.querySelector('ytmusic-like-button-renderer').offsetWidth,
      playerLike:$('ytmusic-player-bar ytmusic-like-button-renderer').offsetWidth,
      menuLike:!!popup.querySelector('ytmusic-toggle-menu-service-item-renderer')};
  },key);
  const search=await measure('results'),list=await measure('playlist');
  for(const [name,g] of Object.entries({search,list})){
    check('R2.'+name,g.opacity===1 && g.reachable && g.menu>=64,g);
    check('R6.'+name,g.rowLike===0 && g.playerLike>0 && g.menuLike && g.bar===80 && g.rows>=5 &&
      (name==='list'||g.chip>=18),{visibleRows:g.rows,bar:g.bar,chip:g.chip});
  }
  check('S5.play',list.playBottom+8<=list.barTop && list.reachablePlay,[list.playBottom,list.barTop]);
  check('S3.card',search.card>=search.width*.95,[search.card,search.width]);
  check('R5.layout',search.width>=1900 && list.width>=1650 && search.card>=search.width*.95,[list.width,search.width,search.card]);
  if(list.reachable && list.opacity===1)await page.locator('main [aria-label="작업 메뉴"]').first().tap();
  else await page.evaluate(()=>window.openMenu()); // Collect independent baseline failures too.
  await page.locator('ytmusic-menu-popup-renderer').waitFor();
  const popup=await page.evaluate(()=>{
    const host=document.querySelector('ytmusic-menu-popup-renderer');
    const items=[...host.querySelector('#items').children];
    const labels=items.map(n=>n.querySelector('yt-formatted-string'));
    const starts=labels.map(n=>Math.round(n.getBoundingClientRect().left));
    return {starts,width:host.offsetWidth,heights:items.map(n=>n.offsetHeight),
      aligned:starts.every(left=>left===starts[0]),oneLine:labels.every(n=>n.offsetHeight<38 && n.scrollWidth<=n.clientWidth+1)};
  });
  check('S3.download',popup.aligned,popup.starts);
  check('R5.menu',popup.width===440 && popup.heights.length>=6 && popup.heights.every(h=>h===64) && popup.aligned && popup.oneLine,popup);
  await page.locator('ytmusic-menu-navigation-item-renderer').tap();
  await page.locator('ytmusic-add-to-playlist-renderer').waitFor();
  const dialog=await page.evaluate(()=>{
    const size=s=>parseFloat(getComputedStyle(document.querySelector(s)).fontSize);
    return {width:document.querySelector('ytmusic-add-to-playlist-renderer').offsetWidth,
      count:size('ytmusic-playlist-add-to-option-renderer small'),create:size('#new-playlist-button yt-formatted-string')};
  });
  check('R5.save',dialog.width===760,dialog);
  check('R6.save',dialog.count>=18 && dialog.create>=18,dialog);
  await page.getByRole('button',{name:'취소',exact:true}).tap();

  await reset();await show({view:'search'});
  for(const name of ['ㅂ','ㅏ','ㅁ','검색'])await page.getByRole('button',{name,exact:true}).tap();
  const keySequence=s=>s.keys.map(k=>k[0]).join(',')==='keydown,keypress,keyup' && s.keys[1].slice(1).every(code=>code===13);
  const typed=await result();
  check('R3.touch',typed.submits===1 && new URL(typed.path,page.url()).searchParams.get('q')==='밤' && keySequence(typed),typed);
  const query='음악 + 노래 & #';
  await reset();await show({view:'search',query});
  await page.waitForTimeout(350);
  const routed=await result();
  check('R3.route',routed.submits===1 && new URL(routed.path,page.url()).searchParams.get('q')===query && keySequence(routed),routed);
  await reset();
  await page.evaluate(()=>{window.searchEvent='keydown';});
  await show({view:'search',query:'repeat'});
  await page.waitForTimeout(100);
  const legacy=await result();
  check('R3.once',legacy.submits===1,legacy);
  await reset();await show({view:'lists'});
  const lib=await settle(s=>s.path==='/library' || s.hint);
  check('R4.library',lib.path==='/library' && !lib.hint && lib.moves.length===1,lib);
  const request={view:'playlist',title:'저녁 산책',album:'PLfixture001'};
  await reset();await show(request);
  const hit=await settle(s=>s.path!=='/' || s.hint);
  check('R4.title',hit.path==='/playlist?list=PLfixture001&feature=fixture' && hit.moves.length===1 && !hit.hint,hit);
  await reset();await show({...request,title:'같은 이름',album:'PLduplicate1'});
  const duplicate=await settle(s=>s.hint);
  check('R4.duplicate',duplicate.path==='/library' && duplicate.moves.join()==='/library' && !!duplicate.hint,duplicate);
  await reset();await show({...request,album:'PLdifferent1'});
  const wrong=await settle(s=>s.hint);
  check('R4.wrong',wrong.path==='/library' && wrong.moves.length===2 && !!wrong.hint,wrong);
  await reset();
  await page.evaluate(()=>{document.querySelector('[data-path*="PLfixture001"]').dataset.path='/playlist?list=PLfixture001&list=PLduplicate1';});
  await show(request);
  const repeated=await settle(s=>s.hint);
  check('R4.multiID',repeated.path==='/library' && repeated.moves.length===2 && !!repeated.hint,repeated);
  await reset();
  await page.evaluate(()=>{
    const row=document.querySelector('[data-path*="PLfixture001"]');
    row.closest('ytmusic-guide-entry-renderer').remove();
    const link=document.createElement('a');
    link.href='/playlist?list=PLfixture001';
    link.setAttribute('aria-label','저녁 산책 재생');
    link.textContent='▶';
    link.onclick=event=>{event.preventDefault();window.playLink=true;};
    document.querySelector('aside').append(link);
  });
  await show(request);
  const notPlay=await settle(s=>s.hint);
  check('R4.noPlay',notPlay.path==='/library' && !!notPlay.hint && await page.evaluate(()=>!window.playLink && window.bad===0),notPlay);
  await reset();await page.evaluate(()=>window.endSurface());
  assert.deepEqual(await widths(),[226,226]);
  assert.equal(await page.locator('[popover]').count(),0);
  assert.deepEqual(await page.evaluate(()=>[window.bad,window.writes,window.pageIdentity]),[0,0,first]);
  assert.deepEqual(errors,[]);
  console.log('SAME DOCUMENT, ordinary style restored, zero playlist/like writes. Failed:',failures.join(',')||'none');
  if(baseline){
    for(const r of ['R1','R2.search','R2.list','R3.touch','R3.route','R4.library','R4.title','R4.duplicate','R4.wrong','R5.layout','R5.menu','R5.save','R6.icons'])
      assert.ok(failures.includes(r),'Old renderer must reproduce '+r);
  }else if(previous){
    for(const s of ['S2.nav','S5.play','S3.card','S3.download'])assert.ok(failures.includes(s),s);
  }else assert.deepEqual(failures,[]);
}finally{await browser.close();}
