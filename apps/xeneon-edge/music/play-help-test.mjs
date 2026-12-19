// Real widget with a loopback response fixture. Never connect to the installed helper.
import assert from 'node:assert/strict';
import {createRequire} from 'node:module';
import {resolve} from 'node:path';
import {pathToFileURL} from 'node:url';
import {mkdirSync} from 'node:fs';
import {setTimeout as wait} from 'node:timers/promises';
const {chromium}=createRequire(import.meta.url)('playwright-core');
const file=pathToFileURL(resolve(process.argv[2]||'output/EdgeMusic','widget/index.html')).href;
const capture=process.argv[3];
const sizes=[[2536,696],[1688,696],[840,696],[840,344],[696,416],[696,840],[696,1688],[696,2536],
  [316,129],[316,262],[633,262],[956,262]];
const help='YouTube Music을 열고 ▶를 한 번 눌러 주세요';
const track={id:'fixture0001',title:'푸른 새벽',artist:'소라',position:0,duration:242,volume:.4,playing:false,
  capabilities:['playPause','next','previous','seek','volume'],queue:[],history:[]};
const album={id:'MPREfixture001',title:'첫 앨범'},list={id:'PLfixture001',title:'저녁 산책'};
const song={id:'S-fixture0001',title:track.title,kind:'song'};
const browser=await chromium.launch({headless:true,executablePath:process.env.EDGE_TEST_CHROMIUM});
try{
  const page=await browser.newPage({viewport:{width:2536,height:696},hasTouch:true,reducedMotion:'reduce'});
  const errors=[],opens=[],commands=[],starts=[];
  let reject=false,blocked=false;
  page.on('pageerror',e=>errors.push(e.message));
  page.setDefaultTimeout(8500);
  await page.route(/^https?:/,async route=>{
    const req=route.request(),url=new URL(req.url());
    if(url.origin!=='http://127.0.0.1:17832')return route.abort();
    const headers={'access-control-allow-origin':'*','access-control-allow-headers':'content-type,x-edge-key',
      'access-control-allow-methods':'POST'};
    if(req.method()==='OPTIONS')return route.fulfill({status:204,headers});
    const send=(json,status=200)=>route.fulfill({status,headers,json});
    const data=req.postDataJSON();
    switch(url.pathname){
      case '/state':return send({state:{...track,sampled:Date.now()},library:true,playlists:true,
        scope:'a'.repeat(64),workerVersion:'1.6.5',surface:true,discover:true,canOpen:true,preferences:{allowLyrics:false}});
      case '/surface':opens.push(data);await wait(350);return send({ok:true});
      case '/profiles':return send({items:[]});
      case '/command':
        commands.push(data.action);
        return reject?send({error:'rejected'},409):send({ok:true});
      case '/library':
        if(['play','startList','playSong'].includes(data.action)){
          starts.push(data.action);
          return send({error:blocked?'manualPlay':'paused'});
        }
        return send({items:({home:[album,list,song],albums:[album],lists:[list],tracks:[{...track,id:'1'}]})[data.action]||[]});
      default:return route.abort();
    }
  });
  await page.goto(file);
  const q=selector=>page.locator(selector);
  const hint=q('#playHelp'),play=q('[data-action=playPause]');
  await q('#song').filter({hasText:track.title}).waitFor();
  await page.evaluate(()=>{
    window.guides=0;
    const hint=document.getElementById('playHelp');
    new MutationObserver(()=>{if(!hint.hidden)window.guides++;}).observe(hint,{attributeFilter:['hidden']});
  });
  const visible=async()=>{
    await hint.waitFor();
    assert.equal(await hint.textContent(),help);
    assert.ok(await q('#status').isHidden());
  };
  const confirmed=async()=>{
    track.playing=true;
    await hint.waitFor({state:'hidden',timeout:1700});
    await q('[data-action=playPause][aria-label="일시정지"]').waitFor();
  };
  const stopped=async()=>{
    track.playing=false;
    await q('[data-action=playPause][aria-label="재생"]').waitFor();
  };
  await play.tap();
  await wait(3800);
  assert.ok(await hint.isHidden() && await q('#toast').isHidden());
  await confirmed();
  assert.equal(await page.evaluate(()=>window.guides),0);
  console.log('PASS 3.8s buffered start without an early guide or rollback toast');

  await play.tap();
  await q('#toast').filter({hasText:'변경을 확인하지 못해 원래 상태로 돌아왔어요.'}).waitFor();
  assert.ok(await hint.isHidden());
  reject=true;
  await play.tap();
  await q('#toast').filter({hasText:'YouTube Music에서 명령을 실행하지 못했어요.'}).waitFor();
  assert.ok(await hint.isHidden());
  console.log('PASS unconfirmed and rejected pause keep their original messages');

  await stopped();reject=false;
  await play.tap();
  await visible();
  const shown=Date.now();
  assert.ok(await q('#toast').isHidden());
  assert.deepEqual(commands,Array(4).fill('playPause'));
  for(const [width,height] of sizes){
    await page.setViewportSize({width,height});
    await page.evaluate(()=>new Promise(r=>requestAnimationFrame(()=>requestAnimationFrame(r))));
    const box=await hint.evaluate(n=>{
      const r=n.getBoundingClientRect();
      const range=document.createRange();range.selectNodeContents(n);
      const text=range.getBoundingClientRect();
      const clearOfPlayer=[...document.querySelectorAll('#song,.transport button,#launchMusic')].every(el=>{
        const b=el.getBoundingClientRect();
        return !b.width || b.bottom<=r.top || b.top>=r.bottom || b.right<=r.left || b.left>=r.right;
      });
      return {clearOfPlayer,font:parseFloat(getComputedStyle(n).fontSize),height:r.height,width:r.width,
        fits:r.left>=0&&r.right<=innerWidth&&r.top>=0&&r.bottom<=innerHeight&&
          text.top>=r.top&&text.bottom<=r.bottom&&text.left>=r.left&&text.right<=r.right,
        hit:n.contains(document.elementFromPoint(r.x+r.width/2,r.y+r.height/2))};
    });
    assert.ok(box.font>=22 && box.height>=64 && box.width>=64 && box.fits && box.hit && (width<680||box.clearOfPlayer),
      width+'x'+height+' '+JSON.stringify(box));
    if(capture && [2536,1688,840,696,316].includes(width) && [696,416,344,129].includes(height)){
      mkdirSync(capture,{recursive:true});
      await page.screenshot({path:resolve(capture,width+'x'+height+'.png')});
    }
  }
  await page.setViewportSize({width:2536,height:696});
  await wait(Math.max(0,6200-(Date.now()-shown)));
  assert.ok(await hint.isVisible());
  assert.deepEqual(opens,[]);
  await hint.tap();
  await hint.evaluate(b=>b.click());
  await wait(450);
  assert.deepEqual(opens,[{view:'music'}]);
  assert.equal(commands.length,4);
  await confirmed();
  console.log('PASS stalled play, 12 sizes, 6.2s visible, one explicit launch, no retry, cleared on playback');

  await stopped();reject=true;
  await play.tap();await visible();
  reject=false;
  await play.tap();
  await wait(300);
  assert.ok(await hint.isVisible(),'an optimistic icon must not dismiss the guide');
  await confirmed();
  console.log('PASS refused play, optimistic retry and confirmed recovery');

  await stopped();
  track.timingPending=true;
  const prior=await page.evaluate(()=>window.guides);
  await play.tap();
  await wait(6750);
  track.timingPending=false;
  await confirmed();
  assert.equal(await page.evaluate(()=>window.guides),prior);
  console.log('PASS 6.75s pending clock does not trigger a false start warning');

  await q('#openHome').tap();
  for(const item of [album,list,song]){
    await stopped();
    await q('#picks .pick').filter({hasText:item.title}).tap();
    await visible();await confirmed();
  }
  await stopped();
  await q('#viewLists').tap();
  await q('.albumTile').filter({hasText:list.title}).tap();
  await q('.trackRow').first().tap();
  await visible();
  await hint.tap();
  await wait(450);
  assert.deepEqual(opens.at(-1),{view:'playlist',album:list.id,title:list.title});
  assert.equal(opens.length,2);
  await confirmed();
  assert.deepEqual(starts,['startList','startList','playSong','play']);
  blocked=true;
  await q('.trackRow').first().tap();
  await hint.filter({hasText:'YouTube Music에서 열어 재생해 주세요'}).waitFor();
  await wait(1500);
  assert.ok(await hint.isVisible(),'old song still playing must not dismiss the action');
  await hint.tap();await wait(420);
  assert.deepEqual(opens.at(-1),{view:'playlist',album:list.id,title:list.title});
  assert.equal(opens.length,3);
  assert.equal(starts.length,5);
  console.log('PASS manual playback keeps the previous song and opens only the selected playlist on tap');
  assert.deepEqual(errors,[]);
  console.log('PASS album, playlist, song, track and contextual launch, no extra commands');
}finally{await browser.close();}
