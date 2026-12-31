// Only synthetic Music pages, random pairing, throwaway profile and private
// loopback servers. This does not attach to the installed browser or helper.
import assert from 'node:assert/strict';
import {createRequire} from 'node:module';
import {createServer} from 'node:http';
import {once} from 'node:events';
import {execFileSync,spawn} from 'node:child_process';
import {cpSync,readFileSync,writeFileSync,mkdtempSync,mkdirSync,rmSync} from 'node:fs';
import {tmpdir} from 'node:os';
import {join,resolve} from 'node:path';
import {pathToFileURL} from 'node:url';
import {createBridge} from './bridge.mjs';
import {createSurface,nativeLink} from './edge-window.mjs';
import {createProfiles} from './profiles.mjs';
import {musicPage} from './surface-fixture.mjs';
const {chromium}=createRequire(import.meta.url)('playwright-core');
const dir=mkdtempSync(join(tmpdir(),'edge-display-'));
const built=resolve(process.argv[2]||'output/EdgeMusic16'),ext=join(dir,'extension'),exe=join(dir,'GuardTest.exe');
const keys=JSON.parse(readFileSync(join(built,'pair.json'),'utf8'));
const chrome=process.env.EDGE_TEST_CHROMIUM;
const shots=resolve('output/edge-180-surface');
mkdirSync(shots,{recursive:true});
const delay=ms=>new Promise(resolve=>setTimeout(resolve,ms));
const listen=async server=>{server.listen(0,'127.0.0.1');await once(server,'listening');return 'http://127.0.0.1:'+server.address().port;};
const wave=Buffer.alloc(44+8000*240,128);
wave.write('RIFF');wave.writeUInt32LE(wave.length-8,4);wave.write('WAVEfmt ',8);
wave.writeUInt32LE(16,16);wave.writeUInt16LE(1,20);wave.writeUInt16LE(1,22);wave.writeUInt32LE(8000,24);
wave.writeUInt32LE(8000,28);wave.writeUInt16LE(1,32);wave.writeUInt16LE(8,34);wave.write('data',36);wave.writeUInt32LE(wave.length-44,40);
let loads=0,expectPlayer=true;
const site=createServer((req,res)=>{
  if(req.url==='/sound'){
    const range=req.headers.range?.match(/^bytes=(\d+)-(\d*)$/);
    const start=range?Number(range[1]):0;
    const end=Math.min(Number(range?.[2]||wave.length-1),wave.length-1);
    if(start>end){res.writeHead(416);return res.end();}
    res.writeHead(range?206:200,{'Content-Type':'audio/wav','Content-Length':end-start+1,'Accept-Ranges':'bytes',
      ...(range?{'Content-Range':'bytes '+start+'-'+end+'/'+wave.length}:{})});
    return res.end(wave.subarray(start,end+1));
  }
  res.writeHead(200,{'Content-Type':'text/html; charset=utf-8','Cache-Control':'no-store'});
  if(req.url==='/favicon.ico')return res.end();
  // Only a playback tab should contain an autoplaying video. Home readers
  // visit the same path, but render the hidden carousel without playback.
  const playback=req.url==='/' && expectPlayer;
  if(playback)loads++;
  res.end(musicPage(req.url,playback));
});
let link;
const display=createSurface({connect:lost=>{
  link=nativeLink(lost,exe);
  if(process.env.EDGE_TRACE){
    const send=link.send;
    link.send=async cmd=>{const result=await send(cmd);if(cmd!=='beat')console.log(cmd.split(' ')[0],result);return result;};
  }
  return link;
}});
const bridge=createBridge(keys,undefined,createProfiles(dir),undefined,Date.now,dir,display);
const base=await listen(site),api=await listen(bridge);
const request=async (path,body={},key=keys.widgetKey)=>{
  const result=await fetch(api+'/'+path,{method:'POST',headers:{'Content-Type':'application/json','X-Edge-Key':key},body:JSON.stringify(body)});
  return result.status===200?result.json():{http:result.status};
};
const until=async(fn,ms=6000)=>{
  const end=Date.now()+ms;
  do{if(await fn())return;await delay(60);}while(Date.now()<end);
  throw Error('Timed out waiting for fixture');
};
let context;
try{
  execFileSync(join(process.env.SystemRoot,'Microsoft.NET/Framework64/v4.0.30319/csc.exe'),
    ['/nologo','/codepage:65001','/target:exe','/platform:x64','/define:TEST',...['WindowsBase','UIAutomationClient','UIAutomationTypes'].map(d=>'/reference:'+join(process.env.SystemRoot,'Microsoft.NET','Framework64','v4.0.30319','WPF',d+'.dll')),'/out:'+exe,resolve('apps/xeneon-music/DisplayHost.cs')],{windowsHide:true});
  console.log('physical pixels @ effective dpi',execFileSync(exe,['screens'],{encoding:'utf8',windowsHide:true}).trim().split(/\s+/));
  process.env.EDGE_TEST_UNPLUG='1';
  const absent=nativeLink(()=>{},exe);
  delete process.env.EDGE_TEST_UNPLUG;
  assert.equal(await absent.ready,'monitor');absent.close();
  const unknown=nativeLink(()=>{},exe);
  assert.equal(await unknown.ready,'ok');
  assert.equal(await unknown.send('probe'),'ok');
  assert.equal(await unknown.send('bind '+crypto.randomUUID()),'identify');unknown.close();
  console.log('PASS absent display (injected), missing window identity');
  for(const name of ['extension','widget'])cpSync(join(built,name),join(dir,name),{recursive:true});
  for(const name of ['extension/manifest.json','extension/worker.js','widget/player.js']){
    const path=join(dir,name);
    writeFileSync(path,readFileSync(path,'utf8').replaceAll('http://127.0.0.1:17832',api)
      .replaceAll('https://music.youtube.com/*','http://127.0.0.1/*').replaceAll('https://music.youtube.com',base));
  }
  if(process.env.EDGE_TRACE) {
    const file=join(ext,'edge.js');
    writeFileSync(file,readFileSync(file,'utf8').replace('await stop(item,[\'tabs\',\'changed\'].includes(error.message)?\'detach\':\'abort\',error.message);',s=>'console.log("edge failure",error.message,error.stack);'+s));
  }
  context=await chromium.launchPersistentContext(join(dir,'profile'),{
    executablePath:chrome,headless:false,viewport:null,
    args:['--disable-extensions-except='+ext,'--load-extension='+ext,'--no-first-run','--window-size=820,540','--mute-audio']
  });
  context.setDefaultTimeout(5000);
  await context.route('https://**/*',r=>r.abort());
  if(process.env.EDGE_TRACE)context.on('console',msg=>{if(msg.text().startsWith('edge failure'))console.log(msg.text());});
  if(process.argv.includes('--blocked')){
    const worker=context.serviceWorkers()[0] || await context.waitForEvent('serviceworker');
    const pageReady=context.waitForEvent('page');
    const win=await worker.evaluate(async url=>{
      const w=await chrome.windows.create({type:'normal',url,width:914,height:570});
      return {id:w.id,tab:w.tabs[0].id};
    },base+'/');
    const page=await pageReady;
    await page.waitForLoadState();
    expectPlayer=false;
    await page.evaluate(()=>{
      document.querySelector('ytmusic-player-bar strong').classList.add('title');
      const play=document.createElement('button');
      play.id='activate';play.textContent='Play';play.style.cssText='position:fixed;z-index:9999;top:120px;left:50px';
      const v=document.querySelector('video');
      play.onclick=()=>v.play();
      document.body.append(play);
      window.addEventListener('beforeunload',e=>{if(!v.paused)e.preventDefault();});
    });
    await page.locator('#activate').click();
    await page.waitForFunction(()=>navigator.userActivation.hasBeenActive && !document.querySelector('video').paused);
    await until(async()=>!!(await request('state')).state?.playing);
    const widget=context.pages().find(p=>p!==page && p.url()==='about:blank');
    await widget.goto(pathToFileURL(join(dir,'widget/index.html')).href);
    const snapshot=()=>worker.evaluate(async win=>{
      const t=await chrome.tabs.get(win.tab),w=await chrome.windows.get(win.id);
      return {win:t.windowId,id:t.id,url:t.url,state:w.state,type:w.type,count:(await chrome.tabs.query({})).length};
    },win);
    // An unavailable content script on an existing minimized window.
    // Model a stalled reply separately from the real beforeunload below,
    // so recovery can be exercised without accepting a confirmation.
    await worker.evaluate(id=>chrome.windows.update(id,{state:'fullscreen'}),win.id);
    await until(async()=>(await snapshot()).state==='fullscreen');
    await worker.evaluate(async win=>{
      await chrome.windows.update(win.id,{state:'minimized'});
      globalThis.savedTell=chrome.tabs.sendMessage;
      chrome.tabs.sendMessage=(id,...args)=>id===win.tab ? Promise.resolve(undefined) : globalThis.savedTell(id,...args);
    },win);
    const inspect=widget.locator('#playHelp').filter({hasText:'YouTube Music 화면을 확인해 주세요'});
    await inspect.waitFor({timeout:8000});
    const extra=await worker.evaluate(async id=>(await chrome.tabs.create({windowId:id,url:'about:blank',active:false})).id,win.id);
    const crowded=await snapshot();
    assert.equal((await request('surface',{view:'music'})).error,'tabs');
    assert.deepEqual(await snapshot(),crowded);
    await worker.evaluate(tabId=>chrome.tabs.remove(tabId),extra);
    console.log('PASS extra tab in unresponsive window is left alone');
    await inspect.click();
    await until(()=>display.displayed());
    assert.equal(await link.send('present'),'ok');
    assert.equal((await snapshot()).id,win.tab);
    await worker.evaluate(()=>{chrome.tabs.sendMessage=globalThis.savedTell;delete globalThis.savedTell;});
    await page.getByRole('button',{name:'위젯으로'}).waitFor();
    await until(async()=>!(await request('state')).reloadNeeded);
    await page.getByRole('button',{name:'위젯으로'}).click();
    await until(async()=>!display.displayed() && (await snapshot()).state==='minimized');
    console.log('PASS minimized stalled page, tappable inspection notice, same-document recovery and Back');
    await worker.evaluate(id=>chrome.windows.update(id,{state:'normal'}),win.id);
    const before=await snapshot(),requests=loads;
    let navigations=0,created=0;
    page.on('framenavigated',frame=>{if(frame===page.mainFrame())navigations++;});
    context.on('page',()=>{created++;});
    const modal=page.waitForEvent('dialog');
    // A navigation initiated by the fixture, never by this extension. Leave
    // the dialog unanswered through the entire test, even during cleanup.
    await page.evaluate(url=>{
      const a=document.createElement('a');
      a.id='manualLeave';a.href=url;a.textContent='Leave';
      a.style.cssText='position:fixed;top:90px;left:10px;z-index:20000;width:140px;height:100px';
      document.body.append(a);
    },base+'/other');
    void page.locator('#manualLeave').click({noWaitAfter:true}).catch(()=>{});
    assert.equal((await modal).type(),'beforeunload');
    await until(async()=>!!(await request('state')).reloadNeeded,9000);
    const initial=await request('state');
    assert.ok(!initial.screenChecked);
    const start=Date.now();
    const answer=await request('surface',{view:'search',query:'not delivered'});
    assert.equal(answer.ok,true,JSON.stringify(answer));
    console.log('PASS blocked Music displayed',Date.now()-start,'ms');
    await until(async()=>(await request('state')).screenChecked,8000);
    await delay(2100);
    const after=await snapshot();
    assert.deepEqual(after,{...before,state:'fullscreen'});
    assert.equal(loads,requests);
    assert.equal(navigations,0);
    assert.equal(created,0);
    assert.equal(await link.send('present'),'ok');
    console.log('native Esc owner in focus:',await link.send('focus'));
    assert.equal(await link.send('present'),'ok');
    assert.ok(display.displayed());
    console.log('PASS unanswered beforeunload, same normal window, tab and URL, no reload, guarded topmost');
    assert.equal(await link.send('escape'),'ok');
    await until(async()=>(await snapshot()).state==='minimized' && !display.displayed());
    console.log('PASS simulated native Esc branch with renderer frozen');
    // The browser prompt remains unanswered. Isolate the deadline from
    // keyboard focus, including a second press on the minimized window.
    await delay(650);
    const reopen=await request('surface',{view:'music'});
    assert.equal(reopen.ok,true,JSON.stringify(reopen));
    assert.equal(await link.send('present'),'ok');
    await worker.evaluate(()=>{
      const clock=Date.now;
      Date.now=()=>clock()+61000;
    });
    await until(async()=>(await snapshot()).state==='minimized' && !display.displayed());
    assert.equal(navigations+created,0);
    console.log('PASS guarded return after simulated 61 seconds without a response');
  }else if(process.argv.includes('--dialog')){
    const player=await context.newPage();
    await player.goto(base+'/');
    expectPlayer=false;
    await player.evaluate(()=>{
      document.querySelector('ytmusic-player-bar strong').classList.add('title');
      window.unloads=0;
      window.addEventListener('beforeunload',e=>{window.unloads++;e.preventDefault();});
    });
    await player.locator('video').evaluate(v=>v.play());
    await until(async()=>(await request('state')).state?.playing);
    const worker=context.serviceWorkers()[0];
    const id=await worker.evaluate(async()=> (await chrome.tabs.query({url:pattern}))[0].id);
    const result=await request('surface',{view:'music'});
    assert.ok(result.ok,JSON.stringify(result));
    assert.match(await link.send('cancel-confirm'),/^unsafe/);
    await player.getByRole('button',{name:'위젯으로'}).click();
    await until(async()=>!display.displayed() && await link.send('status')==='ok');
    const noInvoke=process.argv.includes('--no-invoke');
    if(noInvoke)assert.equal(await link.send('no-invoke'),'ok');
    const initial=await player.evaluate(()=>document.querySelector('video').currentTime);
    const waiting=player.waitForEvent('dialog',{timeout:6000});
    void player.goto(base+'/leave',{timeout:12000}).catch(()=>{});
    const dialog=await waiting;
    assert.equal(dialog.type(),'beforeunload');
    const win=await worker.evaluate(async id=>(await chrome.tabs.get(id)).windowId,id);
    const status=()=>worker.evaluate(async win=>(await chrome.windows.get(win)).state,win);
    console.log('prompt state',await status());
    if(await status()!=='minimized'){
      // Reproduce the hidden prompt on the isolated popup only. The guard
      // never minimizes an unconfirmed window itself.
      await worker.evaluate(win=>chrome.windows.update(win,{state:'minimized'}),win);
      await until(async()=>await status()==='minimized');
    }
    await delay(6500);
    const st=await request('state');
    const actions=st.diagnostics.navigation.filter(e=>e.kind==='dialog').map(e=>e.action);
    console.log('dialog recovery actions',actions,'display visible',display.displayed());
    if(!actions.length)console.log('dialog status',st.reloadNeeded,await status());
    if(noInvoke){
      await until(()=>display.displayed(),5000);
      assert.deepEqual((await request('state')).diagnostics.navigation.filter(e=>e.kind==='dialog').map(e=>e.action),['shown']);
      assert.equal(await link.send('present'),'ok');
      // Stand in for the user's own touch on the now-visible fixture.
      await dialog.dismiss();
      await player.getByRole('button',{name:'위젯으로'}).click();
      await until(()=>!display.displayed());
      console.log('PASS exact hidden dialog, Cancel unavailable, same popup shown automatically');
    }else{
    assert.deepEqual(actions,['cancelled']);
    await until(async()=>(await request('state')).state?.playing && !(await request('state')).reloadNeeded);
    const after=await player.evaluate(()=>[document.querySelector('video').currentTime,window.unloads]);
    assert.ok(after[0]>initial && after[1]===1);
    // The native UI already closed the prompt. Retire Playwright's stale
    // handle only after independently proving cancellation and playback.
    await assert.rejects(dialog.dismiss(),/No dialog is showing/);
    console.log('PASS real hidden confirmation cancelled once, same page, clock advanced');
    }
  }else{
  const player=await context.newPage();
  await player.goto(base+'/');
  await player.locator('video').evaluate(v=>v.play());
  expectPlayer=false;
  await player.evaluate(()=>{
    window.sample={token:crypto.randomUUID(),stops:0};
    const video=document.querySelector('video');
    for(const e of ['pause','emptied','abort','waiting','stalled','ended'])video.addEventListener(e,()=>window.sample.stops++);
  });
  const current=()=>player.evaluate(()=>({token:window.sample?.token,time:document.querySelector('video')?.currentTime,stops:window.sample?.stops}));
  const before=await current();
  assert.ok(loads>=1);
  const widget=await context.newPage();
  await widget.goto(pathToFileURL(join(dir,'widget/index.html')).href);
  await until(async()=>{const s=await request('state');return s.surface && s.library;});
  const service=context.serviceWorkers()[0];
  // Chrome has one active tab per window. A background reader may become
  // active in the old window when the player is moved after a fault.
  let tracked;
  const sample=()=>service.evaluate(async id=>{
    const tabs=await chrome.tabs.query({url:'http://127.0.0.1/*',active:true});
    const tab=id?tabs.find(t=>t.id===id):tabs.find(t=>new URL(t.url).pathname==='/');
    if(!tab)return {};
    const win=await chrome.windows.get(tab.windowId);
    return {id:tab.id,state:win.state,width:win.width,height:win.height,url:tab.url,type:win.type,win:win.id};
  },tracked);
  const open=async (route={view:'music'})=>{
    const start=Date.now();
    const result=await request('surface',route);
    if(!result.ok && process.env.EDGE_TRACE)console.log(result,await sample());
    assert.ok(result.ok,JSON.stringify(result));
    await player.getByRole('button',{name:'위젯으로'}).waitFor();
    return Date.now()-start;
  };
  const close=async()=>{await player.getByRole('button',{name:'위젯으로'}).click();await until(async()=>(await sample()).state==='minimized');};
  assert.equal(await player.getByRole('button',{name:'위젯으로'}).count(),0);
  const snap=async file=>{
    const size=await player.evaluate(()=>[innerWidth,innerHeight,devicePixelRatio]);
    assert.deepEqual(size,[2560,720,1]);
    const target=await player.getByRole('button',{name:'위젯으로'}).boundingBox();
    assert.ok(target.height>=64);
    await player.screenshot({path:join(shots,file+'.png')});
  };
  const hidden=await context.newPage();
  await hidden.goto(base+'/search?q=fixture');
  await widget.bringToFront();
  assert.deepEqual(await hidden.evaluate(()=>[...document.querySelectorAll('tp-yt-iron-dropdown,tp-yt-paper-dialog')].map(e=>
    [e.opened,e.hasAttribute('aria-hidden'),getComputedStyle(e).display,e.clientWidth])),[[true,false,'none',0],[true,false,'none',0]]);
  assert.equal(await hidden.evaluate(()=>window.bad+window.writes),0);
  const scanned=await service.evaluate(async()=>{
    const [t]=await chrome.tabs.query({url:'http://127.0.0.1/search*'});
    const found=await chrome.tabs.sendMessage(t.id,{type:'musicDiscover',mode:'find',expires:Date.now()+1000});
    return found.items.map(i=>i.video);
  });
  assert.equal(scanned[0],'official001');assert.ok(scanned.includes('clipOther01'));
  await hidden.close();
  console.log('PASS hidden requestAnimationFrame stopped, opened dialogs 0px, official audio before nested video');
  // During startup the widget can legitimately start a single background
  // library read. Compare all tabs at rest on each side, including any leak.
  const settleReaders=()=>until(()=>service.evaluate(()=>readers.size===0 && !libraryBusy),25000);
  await settleReaders();
  const existing=await service.evaluate(async()=> (await chrome.windows.getAll()).map(w=>w.id));
  const original=await service.evaluate(async()=>{
    const [w]=await chrome.windows.getAll({populate:true});
    return {id:w.id,x:w.left,y:w.top,width:w.width,height:w.height,tab:w.tabs[0].id,count:w.tabs.length-1,
      tabs:w.tabs.map(t=>t.id)};
  });
  const openStart=Date.now();
  await widget.locator('#launchMusic').click();
  await player.getByRole('button',{name:'위젯으로'}).waitFor({timeout:7000});
  await until(()=>display.displayed());
  assert.deepEqual(await request('surface',{view:'music'}),{error:'busy'});
  const first=await sample();
  assert.ok(first.id && first.state==='fullscreen' && first.url===player.url());
  assert.equal(first.type,'popup');
  tracked=first.id;
  assert.equal(await player.title(),'가상 Music');
  const firstOpenMs=Date.now()-openStart;
  await settleReaders();
  const stayed=await service.evaluate(async id=>(await chrome.tabs.query({windowId:id})).map(t=>t.id),original.id);
  assert.deepEqual(stayed,original.tabs.filter(id=>id!==first.id));
  assert.ok(stayed.length>=2);
  console.log('PASS other tabs stayed in original normal window, temporary title restored');
  console.log('first',firstOpenMs,first.state,first.width,first.height);
  await snap('home');
  // Simulate an OS link handoff to this throwaway profile, never the
  // default browser. Use a separate origin outside the fixture extension.
  const external=async (path,newWindow)=>{
    const url=base.replace('127.0.0.1','localhost')+'/'+path;
    const launched=spawn(chrome,['--user-data-dir='+join(dir,'profile'),...(newWindow?['--new-window']:[]),url],
      {windowsHide:true,shell:false,stdio:'ignore'});
    launched.unref();
    await until(()=>context.pages().some(p=>p.url()===url));
    const windows=await service.evaluate(async()=> (await chrome.windows.getAll({populate:true})).map(w=>({
      id:w.id,type:w.type,state:w.state,x:w.left,y:w.top,width:w.width,height:w.height,tabs:w.tabs.map(t=>t.id)
    })));
    const popup=windows.find(w=>w.id===first.win);
    assert.deepEqual(popup.tabs,[first.id]);
    const normal=windows.find(w=>w.type==='normal' && !existing.includes(w.id));
    if(newWindow){
      assert.ok(normal);
      assert.ok(Math.abs(normal.x-popup.x)>100 || Math.abs(normal.y-popup.y)>100,'new normal window landed on EDGE');
      assert.ok(Math.abs(normal.x-original.x)<original.width && Math.abs(normal.y-original.y)<original.height,
        'new window outside original monitor');
      console.log('PASS normal window placement',original.x,original.y,'->',normal.x,normal.y,'popup',popup.x,popup.y);
    }else{
      assert.ok(windows.some(w=>w.type==='normal' && w.tabs.includes(original.tab) && w.tabs.length>original.count));
      console.log('PASS external URL opened in a normal window, popup still has only the Music tab');
    }
    await context.pages().find(p=>p.url()===url).close();
  };
  await external('regular-window',true);
  await close();
  await external('external-link',false);
  const reader=await service.evaluate(async({url,player})=>{
    const tab=await chrome.tabs.get(player);
    return readSerial(async open=>{
      const expected=routeFor(url);
      const id=await open(url,tab.windowId,expected);
      for(let i=0;i<30;i++){
        const r=await chrome.tabs.get(id);
        if(r.status==='complete' && expected(r.url) && await identity(r)){
          const result=await checkPair(bindPlayer(tab,undefined,'find'),id,expected);
          return {type:(await chrome.windows.get(r.windowId)).type,active:r.active,ok:!result,error:result?.error||''};
        }
        await sleep(100);
      }
    });
  },{url:base+'/search?q=fixture',player:first.id});
  assert.deepEqual(reader,{type:'normal',active:false,ok:true,error:''});
  console.log('PASS account-checked inactive reader in original profile, no additional popup tab');
  assert.equal(await player.getByRole('button',{name:'위젯으로'}).count(),0);
  await widget.locator('#openSearch').click();
  await player.getByRole('button',{name:'ㅍ',exact:true}).waitFor();
  for(const name of ['ㅍ','ㅜ','ㄹ','ㅡ','ㄴ','띄어쓰기','ㅅ','ㅐ','ㅂ','ㅕ','ㄱ','검색'])
    await player.getByRole('button',{name,exact:true}).click();
  await player.locator('ytmusic-card-shelf-renderer').waitFor();
  assert.equal(new URL(player.url()).searchParams.get('q'),'푸른 새벽');
  assert.equal(await player.evaluate(()=>window.submits),1);
  await snap('search');
  await close();
  await open({view:'playlist',album:'PLfixture001',title:'저녁 산책'});
  await player.locator('ytmusic-playlist-shelf-renderer').waitFor();
  const rows=await player.locator('ytmusic-responsive-list-item-renderer').evaluateAll(rows=>rows.filter(row=>{
    const b=row.getBoundingClientRect();return b.top>=80 && b.bottom<=innerHeight-80 && b.height>=64;
  }).length);
  assert.ok(rows>=5,'at least five full rows');
  assert.equal(new URL(player.url()).searchParams.get('list'),'PLfixture001');
  assert.deepEqual(await player.evaluate(()=>window.moves),['/playlist?list=PLfixture001&feature=fixture']);
  await snap('playlist');
  await player.getByRole('button',{name:'작업 메뉴'}).first().click();
  await player.locator('ytmusic-menu-popup-renderer').waitFor();
  await snap('menu');
  await player.getByText('재생목록에 저장',{exact:true}).filter({visible:true}).click();
  await player.locator('ytmusic-add-to-playlist-renderer').waitFor();
  await snap('save');
  await player.keyboard.press('Escape');
  await until(async()=>(await sample()).state==='minimized');
  assert.equal(await player.evaluate(()=>window.bad+window.writes),0);
  console.log('PASS touch keyboard, same document playlist, full rows',rows,'save dialog, Esc, zero playlist/like writes');
  const times=[];
  for(let i=0;i<20;i++){
    times.push(await open());
    const win=await sample();
    assert.equal(win.id,first.id);
    assert.equal(win.state,'fullscreen');
    await close();
  }
  times.sort((a,b)=>a-b);
  console.log('PASS 20x open/return, median',times[10],'max',times[19]);
  assert.ok(times[19]<1000);
  const after=await current();
  console.log('media',after.time-before.time,'stops',after.stops);
  assert.equal(before.token,after.token);assert.equal(after.stops,0);
  assert.ok(after.time>before.time);
  await until(async()=>await link.send('status')==='ok');
  const quiet=async()=>{
    await until(async()=>(await sample()).state==='minimized');
    await until(()=>!display.displayed());
    await until(async()=>await player.getByRole('button',{name:'위젯으로'}).count()===0);
    assert.equal((await current()).token,before.token);
    const restored=await sample();
    assert.equal(restored.id,first.id);
    assert.equal(restored.url,player.url());
    if(process.env.EDGE_TRACE)console.log('active Music documents',await service.evaluate(async()=>
      (await chrome.tabs.query({url:'http://127.0.0.1/*',active:true})).map(t=>new URL(t.url).pathname)));
    await delay(150);
  };
  const beforeBlocked=player.url();
  await player.evaluate(()=>{
    const a=document.createElement('a');a.href='/playlist?list=PLrejected01';a.textContent='ordinary non-SPA link';
    a.onclick=()=>setTimeout(()=>location.assign(a.href),80);
    document.body.append(a);
  });
  await open({view:'playlist',album:'PLrejected01'});
  await player.getByText('재생을 유지했어요.',{exact:false}).waitFor();
  assert.equal(player.url(),beforeBlocked);
  assert.equal((await current()).token,before.token);
  await close();
  console.log('PASS default anchor and deferred document load blocked');
  await open();await link.send('unplug');await quiet();
  console.log('PASS display lost during presentation (injected)');
  await open();link.close();await quiet();
  console.log('PASS disconnected bridge pipe');
  await open();await link.send('crash');await quiet();
  console.log('PASS native helper killed, independent cleanup');
  await open();
  const send=link.send;
  link.send=cmd=>cmd==='beat'?Promise.resolve('ok'):send(cmd);
  await quiet();
  console.log('PASS missing worker heartbeats');
  assert.equal((await current()).stops,0);
  assert.equal(await player.evaluate(()=>window.bad+window.writes),0);
  // Check the full widget -> bridge -> MV3 -> Music path after minimizing.
  // This fake slider owns the only writes to the local, silent audio file.
  await player.evaluate(()=>{
    const bar=document.querySelector('ytmusic-player-bar');
    bar.querySelector('strong').classList.add('title');
    const progress=document.createElement('div');
    progress.id='progress-bar';
    progress.setAttribute('aria-valuemax','240');
    const video=document.querySelector('video');
    progress.setAttribute('aria-valuenow',Math.floor(video.currentTime));
    const slider=document.createElement('div');
    slider.id='sliderBar';slider.style.cssText='position:fixed;left:0;top:0;width:100%;height:8px';
    progress.append(slider);bar.append(progress);
    window.gestures=0;
    slider.onclick=e=>{
      if(++window.gestures!==2)return;
      const box=slider.getBoundingClientRect();
      const target=Math.round((e.clientX-box.left)*240/box.width);
      video.currentTime=target;
      progress.setAttribute('aria-valuenow',target);
    };
  });
  await until(async()=>await widget.locator('#seek').isEnabled());
  const seek=seconds=>widget.locator('#seek').evaluate((input,value)=>{
    input.value=String(value);
    for(const name of ['input','change'])input.dispatchEvent(new Event(name,{bubbles:true}));
  },seconds);
  await seek(135);
  await until(async()=> (await request('state')).diagnostics.seek==='ok');
  assert.equal(await player.evaluate(()=>window.gestures),2);
  const observed=await player.evaluate(()=>{
    const video=document.querySelector('video');
    return {now:video.currentTime,seekable:video.seekable.length?video.seekable.end(0):null,
      aria:Number(document.querySelector('#progress-bar').getAttribute('aria-valuenow'))};
  });
  assert.ok(Math.abs(observed.aria-135)<=1.5 && Math.abs(observed.now-135)<2.5,JSON.stringify(observed));
  await seek(60);
  await widget.locator('#toast').filter({hasText:'재생 위치를 확인하지 못했어요'}).waitFor({timeout:6000});
  assert.equal(await player.evaluate(()=>window.gestures),4);
  assert.equal((await request('state')).diagnostics.seek,'rejected');
  console.log('PASS minimized popup seek via widget, one retry then success, one retry then visible failure');
  tracked=undefined;
  await player.close();
  await until(async()=>(await request('state')).noTab);
  assert.equal(display.displayed(),false);
  const total=loads;expectPlayer=true;
  const cold=await request('surface',{view:'music'});
  assert.ok(cold.ok,JSON.stringify(cold));
  expectPlayer=false;
  const opened=context.pages().filter(p=>p.url()===base+'/');
  assert.equal(opened.length,1);
  assert.equal(loads,total+1);
  await opened[0].getByRole('button',{name:'위젯으로'}).click();
  await until(async()=>(await sample()).state==='minimized');
  console.log('PASS with no Music tab, one user press creates one Music tab');
  }
}finally{
  display.close();
  await context?.close();
  bridge.close();site.close();
  await delay(340);
  rmSync(dir,{recursive:true,force:true,maxRetries:4,retryDelay:200});
}
