// Real unpacked MV3 in an isolated profile. Never reuse installation credentials.
import {createRequire} from 'node:module';
import {randomBytes} from 'node:crypto';
import {createServer} from 'node:http';
import {once} from 'node:events';
import {execFileSync,spawn} from 'node:child_process';
import {existsSync,readFileSync,writeFileSync,mkdtempSync,rmSync,cpSync} from 'node:fs';
import {join,resolve} from 'node:path';
import {fileURLToPath,pathToFileURL} from 'node:url';
import {tmpdir} from 'node:os';
import assert from 'node:assert/strict';
import {createBridge} from './bridge.mjs';
import {createSurface} from './edge-window.mjs';
import {createProfiles} from './profiles.mjs';
import {queueSelection} from './queue-selection-fixture.mjs';
import {queuePair} from './queue-pair-fixture.mjs';
import {stall} from './stall-fixture.mjs';
const {chromium}=createRequire(import.meta.url)('playwright-core');
const root=mkdtempSync(join(tmpdir(),'edge-updates-'));
// Source replays run without a paired build or access to the user's installation.
const source=process.argv[2]==='--source';
const built=source?fileURLToPath(new URL('.',import.meta.url)):resolve(process.argv[2]||'output/EdgeMusic183-test');
const ext=join(root,'extension'),manifest=join(ext,'manifest.json');
const keys=source?{widgetKey:randomBytes(32).toString('hex'),playerKey:randomBytes(32).toString('hex')}:
  JSON.parse(readFileSync(join(built,'pair.json'),'utf8'));
const wait=ms=>new Promise(r=>setTimeout(r,ms));
const until=async(fn,name,ms=12000)=>{
  const end=Date.now()+ms;
  while(Date.now()<end){if(await fn())return;await wait(90);}
  const sample=await state();
  console.log('state',sample.workerVersion,sample.recovery,sample.surface,sample.state?.playing,sample.reloadNeeded);
  for(const w of browser.serviceWorkers())console.log('worker',await w.evaluate(async()=>{
    const ts=await chrome.tabs.query({url:pattern});
    return [chrome.runtime.getManifest().version,typeof recovery,typeof running,await Promise.all(ts.map(async t=>{
      const ping=await chrome.tabs.sendMessage(t.id,{type:'edgeReady'}).catch(e=>e.message);
      return [t.status,t.id,!!t.pendingUrl,typeof ping==='object'?ping.ready:ping];
    }))];
  }).catch(e=>e.message.slice(0,90)));
  throw new Error('timeout '+name);
};
const listen=async s=>{s.listen(0,'127.0.0.1');await once(s,'listening');return 'http://127.0.0.1:'+s.address().port;};
const sound=Buffer.alloc(44+8000*200,128);
sound.write('RIFF');sound.writeUInt32LE(sound.length-8,4);sound.write('WAVEfmt ',8);
sound.writeUInt32LE(16,16);sound.writeUInt16LE(1,20);sound.writeUInt16LE(1,22);sound.writeUInt32LE(8000,24);
sound.writeUInt32LE(8000,28);sound.writeUInt16LE(1,32);sound.writeUInt16LE(8,34);sound.write('data',36);sound.writeUInt32LE(sound.length-44,40);
const list='PLfixture12345';
const allowed=process.argv.includes('--allow-autoplay');
const experiment=process.argv.find(arg=>arg.startsWith('--first='))?.slice(8);
let loads=0,reads=0,presentations=0,landings=[];
const site=createServer((req,res)=>{
  if(req.url==='/sound'){res.writeHead(200,{'Content-Type':'audio/wav','Content-Length':sound.length});return res.end(sound);}
  if(req.url==='/favicon.ico'){res.writeHead(204);return res.end();}
  res.writeHead(200,{'Content-Type':'text/html; charset=utf-8','Cache-Control':'no-store'});
  if(req.url.startsWith('/library')){
    reads++;
    return res.end('<ytmusic-two-row-item-renderer><a class="title" href="/playlist?list='+list+'">출근길</a></ytmusic-two-row-item-renderer>');
  }
  loads++;landings.push(req.url);
  res.end(`<html><head><title>Fixture</title><style>#avatar-btn{width:70px;height:70px}</style></head><body>
  <ytmusic-nav-bar><button id="avatar-btn" data-channel-id="UCabcdefghijklmnopqrstuv">profile</button></ytmusic-nav-bar>
  <ytmusic-player-bar><span class="title">Fixture A</span><span class="byline">Test</span><span id="progress-bar" aria-valuenow="0" aria-valuemax="199"><i id="sliderBar"></i></span><button id="play-pause-button">play</button>
  <button class="previous-button">prev</button><button class="next-button">next</button></ytmusic-player-bar><video src="/sound" preload="auto"></video>
  <ytmusic-guide-entry-renderer><a href="/playlist?list=${list}">Private example</a></ytmusic-guide-entry-renderer>
  <ytmusic-guide-entry-renderer><ytmusic-playlist-play-button-renderer></ytmusic-playlist-play-button-renderer></ytmusic-guide-entry-renderer>
  <ytmusic-player-queue-item></ytmusic-player-queue-item>
  <button id="trusted">fixture click</button>
  <a id="record" href="/watch?list=${list}">출근길</a><a id="likes" href="/watch?list=LM">LM</a>
  <script>
    const v=document.querySelector('video');
    window.stats={unload:0,pauses:0,commands:0,starts:0,maxGap:0};
    let last=performance.now(),prior=0;
    const play=v.play.bind(v);
    window.stats.denials=0;
    v.play=()=>play().catch(error=>{if(error.name==='NotAllowedError')stats.denials++;throw error;});
    v.addEventListener('timeupdate',()=>document.querySelector('#progress-bar').setAttribute('aria-valuenow',Math.floor(v.currentTime)));
    v.addEventListener('pause',()=>stats.pauses++);
    setInterval(()=>{if(v.currentTime>prior){stats.maxGap=Math.max(stats.maxGap,performance.now()-last);prior=v.currentTime;last=performance.now();}else if(v.paused)last=performance.now()},75);
    document.querySelector('.next-button').onclick=()=>stats.commands++;
    document.querySelector('#play-pause-button').onclick=()=>v.paused?v.play():v.pause();
    for(const a of document.links)a.onclick=e=>{e.preventDefault();stats.starts++;v.currentTime=0;history.pushState(null,'','/watch?v=fixture0002&list='+new URL(a.href).searchParams.get('list'));v.play().catch(()=>{});};
    window.addEventListener('beforeunload',e=>{stats.unload++;if(!v.paused)e.preventDefault()});
  </script></body></html>`);
});
const base=await listen(site);
let wake;
const display=createSurface({wake:async()=>wake?.(),connect:()=>({ready:Promise.resolve('ok'),send:async step=>{
  if(step==='show')presentations++;
  if(step==='cancel-confirm')return 'unsafe'; // No native access in this fixture.
  return 'ok';
},close(){}})});
// Only this comparison runs against the bridge from each isolated test
// build. Otherwise a 1.9.3 widget would silently use today's bridge.
const pairReplay=process.argv.includes('--repeat-pair');
const stalled=process.argv.includes('--stall');
const factory=pairReplay||stalled?(await import(pathToFileURL(join(built,'bridge.mjs')))).createBridge:createBridge;
const bridge=factory(keys,undefined,createProfiles(root),async()=>wake?.(),Date.now,root,display,manifest);
const api=await listen(bridge);
const post=async(path,data={})=>(await fetch(api+'/'+path,{method:'POST',headers:{'Content-Type':'application/json','X-Edge-Key':keys.widgetKey},body:JSON.stringify(data)})).json();
const state=()=>post('state');
for(const name of ['extension','widget'])cpSync(join(built,name),join(root,name),{recursive:true});
if(source)cpSync(join(root,'widget','keyboard.js'),join(ext,'keyboard.js'));
const adjust=source=>source.replaceAll('http://127.0.0.1:17832',api).replaceAll('https://music.youtube.com/*','http://127.0.0.1/*').replaceAll('https://music.youtube.com',base);
const write=(file,text)=>writeFileSync(join(root,file),adjust(text));
const read=f=>{
  const text=readFileSync(join(built,f),'utf8');
  if(!source)return text;
  if(f==='extension/worker.js')return text.replace('__PLAYER_KEY__',keys.playerKey);
  if(f==='widget/player.js')return text.replace('__WIDGET_KEY__',keys.widgetKey);
  return text;
};
const spec=JSON.parse(read('extension/manifest.json'));
const bump=version=>write('extension/manifest.json',JSON.stringify({...spec,version}));
// Simulate a media call that did not settle, then let the real trusted
// screen click use the unmodified video element under the default policy.
if(experiment==='timeout')write('extension/youtube.js',read('extension/youtube.js').replace(
  'if(actual.media.paused)await actual.media.play();','if(actual.media.paused)await new Promise(()=>{});'));
const previous=process.argv.includes('--previous');
const managed=process.argv.includes('--unpacked159'),from180=process.argv.includes('--from180'),from181=process.argv.includes('--from181');
const from184=process.argv.includes('--from184'),from192=process.argv.includes('--from192');
if(managed && process.argv.includes('--cold'))throw Error('Developer test needs the isolated setup page');
let manager,protocol,extensionId;
const evidence={developerMode:false,loaded:false,automatic:[],failures:[]};
async function loadInTestProfile(){
  // This is a new mkdtemp profile. Never connect to a running browser.
  manager=await browser.newPage();
  await manager.goto('chrome://extensions/');
  const toggle=manager.locator('extensions-manager extensions-toolbar #devMode');
  await toggle.waitFor();
  if(await toggle.getAttribute('aria-pressed')!=='true' && !await toggle.evaluate(el=>el.checked))await toggle.click();
  evidence.developerMode=await toggle.evaluate(el=>!!el.checked);
  assert.ok(evidence.developerMode);
  protocol=await browser.browser().newBrowserCDPSession();
  evidence.browser=(await protocol.send('Browser.getVersion')).product;
  assert.match(evidence.browser,/\/159\./);
  extensionId=(await protocol.send('Extensions.loadUnpacked',{path:ext,enableInIncognito:false})).id;
  const info=(await protocol.send('Extensions.getExtensions')).extensions.find(e=>e.id===extensionId);
  assert.ok(info?.enabled);
  evidence.loaded=true;evidence.initial=info.version;
  console.log('Isolated development profile',evidence.browser,'developer mode on, Extensions.loadUnpacked',info.version);
}
async function recordFailure(){
  if(!manager || !extensionId)return;
  const card=manager.locator('extensions-item').filter({hasText:'Edge Music'}).first();
  const line=await card.innerText({timeout:2200}).catch(()=>'card unavailable');
  const info=(await protocol.send('Extensions.getExtensions')).extensions.find(e=>e.id===extensionId);
  evidence.failures.push({card:line.replaceAll(extensionId,'[id]').replaceAll(root,'[temp]').slice(0,390),enabled:info?.enabled??false});
}
const legacy=name=>execFileSync('git',['show','99d31e77:apps/xeneon-music/extension/'+name],{encoding:'utf8'}).replace('__PLAYER_KEY__',keys.playerKey);
const oldView=pairReplay && process.argv.includes('--old-widget');
write('widget/player.js',oldView?execFileSync('git',['show','731f5a76:apps/xeneon-music/widget/player.js'],
  {encoding:'utf8'}).replace('__WIDGET_KEY__',keys.widgetKey):read('widget/player.js'));
if(previous)for(const name of ['worker.js','manifest.json','albums.js','discover.js','youtube.js','surface.js','edge.js','catalog.js'])write('extension/'+name,legacy(name));
else {bump(spec.version);write('extension/worker.js',read('extension/worker.js'));}
const source180=name=>execFileSync('git',['show',(from192?'d212da13':from184?'517899a6':from181?'61465f6a':'de61532e')+':apps/xeneon-music/extension/'+name],{encoding:'utf8'}).replace('__PLAYER_KEY__',keys.playerKey);
const files180=['manifest.json','worker.js','albums.js','discover.js','youtube.js','surface.js','edge.js','catalog.js','lifecycle.js','recovery.js','browse.js'];
if(from180 || from181 || from184 || from192)for(const name of files180)write('extension/'+name,source180(name));
let browser,remote,queueBrowser,queueChild;
async function boot(windowless=false){
 if(process.argv.includes('--queue')){
   // Playwright's default focus emulation keeps background documents visible.
   // Attach without it so Chromium actually hides the inactive/minimized page.
   const profile=join(root,'queue-profile'),portFile=join(profile,'DevToolsActivePort');
   queueChild=spawn(process.env.EDGE_TEST_CHROMIUM||chromium.executablePath(),[
     '--headless=new','--user-data-dir='+profile,'--remote-debugging-port=0','--no-first-run',
     '--mute-audio','--disable-background-networking','--host-resolver-rules=MAP * ~NOTFOUND, EXCLUDE 127.0.0.1',
     '--load-extension='+ext,'about:blank'],{stdio:'ignore',windowsHide:true});
   for(let i=0;i<100 && !existsSync(portFile);i++)await wait(100);
   const port=Number(readFileSync(portFile,'utf8').split('\n')[0]);
   queueBrowser=await chromium.connectOverCDP('http://127.0.0.1:'+port,{noDefaults:true});
   browser=queueBrowser.contexts()[0];
   return;
 }
 browser=await chromium.launchPersistentContext(join(root,'profile'),{headless:true,executablePath:process.env.EDGE_TEST_CHROMIUM,viewport:null,
  ignoreDefaultArgs:['--disable-extensions',...(windowless?['about:blank']:[])],args:[...(allowed?['--autoplay-policy=no-user-gesture-required']:[]),...(windowless?['--no-startup-window']:[]),'--no-first-run','--mute-audio','--disable-background-networking','--host-resolver-rules=MAP * ~NOTFOUND, EXCLUDE 127.0.0.1',...(managed?['--enable-unsafe-extension-debugging']:['--load-extension='+ext]),'--window-size=1500,790']});
 await browser.route('https://**/*',r=>r.abort());
 browser.on('weberror',e=>console.log('context error',e.error()?.message?.slice(0,150)));
 browser.on('serviceworker',()=>console.log('new service worker'));
 browser.setDefaultTimeout(5000);
 if(process.env.EDGE_TRACE){
   const protocol=await browser.newCDPSession(browser.pages()[0]);
   protocol.on('ServiceWorker.workerErrorReported',({errorMessage:e})=>console.log('worker error',e.errorMessage.slice(0,80)));
   protocol.on('ServiceWorker.workerVersionUpdated',ev=>console.log('versions',ev.versions.map(v=>v.status+'/'+v.runningStatus)));
   await protocol.send('ServiceWorker.enable');
 }
 }
try{
 await boot();
 if(managed)await loadInTestProfile();
 const worker=browser.serviceWorkers()[0]||await browser.waitForEvent('serviceworker');
 const page=browser.pages()[0];
 await browser.newPage();
 const errors=[];
 page.on('dialog',d=>{errors.push(d.type());void d.dismiss();});
 await page.goto(base+'/watch?v=fixture0001');
 const connected=async v=>{const s=await state();return s.workerVersion===v && !!s.state?.id && !!s.surface;};
 await until(()=>connected(previous?'1.6.5':from180?'1.8.0':from181?'1.8.1':from184?'1.8.4':from192?'1.9.2':spec.version),'initial');
 if(stalled){
   assert.ok(process.argv.includes('--queue'));
   await stall({page,browser,state,post,until,chromium,api,widgetURL:pathToFileURL(join(root,'widget/index.html')).href,
     baseline:process.argv.includes('--baseline')});
   assert.equal(loads,1);
   assert.equal(presentations,1);
   assert.deepEqual(errors,[]);
 }else if(pairReplay){
   assert.ok(process.argv.includes('--queue'));
   assert.ok(['1.9.2','1.9.6'].includes(spec.version));
   const baseline=process.argv.includes('--baseline');
   const widgetVersion=oldView?'1.9.3':JSON.parse(read('widget/manifest.json')).version;
   const version=(await state()).bridgeVersion;
   assert.equal(baseline,version==='1.9.3');
   assert.equal(widgetVersion,oldView?'1.9.3':version);
   console.log('Pair replay, widget / bridge / extension',widgetVersion,version,spec.version);
   await queuePair({page,browser,state,post,until,chromium,api,widgetURL:pathToFileURL(join(root,'widget/index.html')).href,
     baseline,lateClock:process.argv.includes('--late-clock')});
   assert.equal(loads,1);
 }else if(process.argv.includes('--select-queue')){
   assert.ok(process.argv.includes('--queue'));
   await queueSelection({page,browser,state,post,until,chromium,api,widgetURL:pathToFileURL(join(root,'widget/index.html')).href,
     before:process.argv.includes('--before-queue')});
   assert.equal(loads,1);
 }else if(process.argv.includes('--queue')){
   await page.bringToFront();
   const {scope}=await state();
   const index=await post('library',{action:'lists',scope});
   assert.ok(index.items?.length);
   // Two copies of the player plus disabled, duplicate, empty and hidden rows.
   await page.evaluate(()=>{
     const tag='ytmusic-player-queue-item';
     document.querySelector(tag).remove();
     const queue=document.createElement('ytmusic-player-queue');
     document.body.append(queue);
     const image=document.createElement('canvas');image.width=image.height=72;
     const pen=image.getContext('2d');pen.fillStyle='#369688';pen.fillRect(0,0,72,72);
     const art=image.toDataURL();
     const add=(num,flags='')=>{
       const id=num===15?'fixture0001':'track'+String(num).padStart(6,'0');
       const item=document.createElement(tag);
       if(flags==='hidden')item.hidden=true;
       if(flags==='disabled')item.setAttribute('disabled','');
       if(flags==='style')item.style.display='none';
       if(flags==='active')item.setAttribute('selected','');
       if(flags!=='empty')item.innerHTML='<a class="song-title" href="/watch?v='+id+'">곡 '+num+'</a>'+
         '<span class="byline">예시</span>'+(num===16?'':'<span class="duration">'+(num===17?'1:02:03':'3:09')+'</span>')+
         (num===15||num===17?'<img src="'+art+'">':'');
       queue.append(item);
     };
     for(let n=0;n<45;n++)add(n,n===15?'active':'');
     add(22);add(94,'style');add(92,'disabled');add(90,'empty');
     for(let n=49;n<110;n++)add(n,'hidden');
     const copy=document.createElement('ytmusic-player-queue');
     for(const row of [...queue.children].slice(0,45))copy.append(row.cloneNode(true));
     document.body.append(copy);
     const guide=document.querySelector('ytmusic-guide-entry-renderer');
     document.body.append(guide.cloneNode(true));
     const hidden=guide.cloneNode(true);hidden.hidden=true;document.body.append(hidden);
   });
   await until(async()=> (await state()).diagnostics.page?.queueRows===155,'raw queue count');
   const {state:player,diagnostics:{page:p}}=await state();
   assert.equal(p.libraryRead,true);assert.equal(p.libraryPlaylists,index.items.length);
   assert.equal(p.guideEntries,3);assert.equal(p.guidePlaylists,2);
   assert.equal(p.queueVisible,45);assert.equal(p.queueShown,30);
   assert.equal(p.queueUpcoming,29);assert.equal(p.queueNextShown,20);
   assert.equal(player.queueTotal,45);assert.equal(player.upcomingTotal,29);
   assert.equal(player.history.length,10);assert.equal(player.queue.length,20);
   assert.ok(player.history.at(-1).current);
   assert.equal(player.history.at(-1).duration,189);
   assert.equal(player.queue[0].duration,0);assert.equal(player.queue[0].art,'');
   assert.equal(player.queue[1].duration,3723);
   assert.match(player.queue[1].art,/^data:image\/jpeg;base64,/);
   assert.equal(new Set([...player.history,...player.queue].map(i=>i.id)).size,30);
   // Wait for a new worker sample each time, even when every playable ID stays the same.
   const background=browser.pages().find(tab=>tab!==page && tab.url()==='about:blank');
   const cdp=await browser.newCDPSession(page);
   const {windowId}=await cdp.send('Browser.getWindowForTarget');
   for(const mode of ['display','hidden','aria-hidden','background','minimized','inside','fallback','restored','sparse']){
     const hidden=mode==='background' || mode==='minimized';
     if(mode==='background')await background.bringToFront();
     else await page.bringToFront();
     if(mode==='minimized' || mode==='inside')
       await cdp.send('Browser.setWindowBounds',{windowId,bounds:{windowState:mode==='minimized'?'minimized':'normal'}});
     await until(async()=> (await page.evaluate(()=>document.hidden))===hidden,mode+' visibility');
     const total=await page.evaluate(mode=>{
       const tag='ytmusic-player-queue-item';
       const lists=[...document.querySelectorAll('ytmusic-player-queue')];
       let panel=document.querySelector('#player-page');
       if(!panel){
         panel=document.createElement('section');panel.id='player-page';
         document.body.append(panel);panel.append(...lists);
         // A compact, stale player without [selected] must never win.
         lists[1].querySelector('[selected]').removeAttribute('selected');
         lists[1].firstChild.setAttribute('play-button-state','playing');
         panel.prepend(lists[1]);
       }
       const active=panel.querySelector('[selected]').closest('ytmusic-player-queue');
       panel.style.display=mode==='display'?'none':'';
       panel.hidden=mode==='hidden';
       panel.setAttribute('aria-hidden',String(mode==='aria-hidden'));
       active.setAttribute('aria-hidden',String(mode==='fallback'));
       if(mode==='inside'){
         const group=document.createElement('div');group.setAttribute('aria-hidden','true');
         const duplicate=active.children[17].cloneNode(true);
         duplicate.querySelector('a').textContent='숨은 복제본';
         group.append(duplicate,active.children[44].cloneNode(true));
         group.lastChild.querySelector('a').href='/watch?v=hidden00001';
         active.prepend(group);
       }else active.querySelector('div')?.remove();
       if(mode==='sparse'){
         // 1.8.1 sliced first. Keep 4 previous, current and 13 upcoming.
         active.hidden=true;
         for(const i of [6,7,8,9,10])active.children[i].replaceChildren();
         for(let i=29;i<=35;i++)active.children[i].querySelector('a').setAttribute('aria-disabled','true');
       }
       panel.append(document.createElement(tag));
       return document.querySelectorAll(tag).length;
     },mode);
     await until(async()=> (await state()).diagnostics.page?.queueRows===total,mode+' fresh queue');
     const {state:s,diagnostics:{page:d}}=await state();
     const sparse=mode==='sparse',fallback=mode==='fallback' || sparse;
     assert.equal(d.queueVisible,sparse?18:fallback?30:45,mode);
     assert.equal(d.queueShown,sparse?18:30,mode);
     assert.equal(d.queueUpcoming,sparse?13:fallback?20:29,mode);
     assert.equal(d.queueNextShown,sparse?13:20,mode);
     assert.equal(d.queueFallback,fallback,mode);
     assert.equal(d.visible,!hidden,mode);
     assert.equal(s.queueTotal,d.queueVisible);assert.equal(s.upcomingTotal,d.queueUpcoming);
     assert.deepEqual(s.history,sparse?player.history.slice(-5):player.history,mode);
     assert.deepEqual(s.queue,sparse?player.queue.slice(0,13):player.queue,mode);
     assert.equal(s.playing,false);
     console.log('PASS',mode,d.queueVisible,d.queueShown,d.queueUpcoming,d.queueNextShown,'fallback',d.queueFallback);
   }
   assert.equal(player.playing,false);
   assert.equal(await page.evaluate(()=>stats.starts+stats.commands),0);
   assert.equal(loads,1);
   console.log('PASS 155 raw, 45 usable, 30 shown, 29 upcoming, 20 next, two covers and missing duration, zero playback or extra navigation');
 }else if(experiment){
   assert.ok(['resume','list','changed','changedList','timeout'].includes(experiment));
   const first=await state();
   assert.ok(first.touchRequired && !first.state.playing);
   const selecting=['list','changedList'].includes(experiment);
   const change=experiment.startsWith('changed');
   if(selecting){
     const library=await post('library',{scope:first.scope,action:'lists'});
     assert.ok(library.items?.some(r=>r.id===list));
   }
   const began=Date.now();
   const sent=selecting?post('library',{scope:first.scope,action:'startList',album:list}):
     post('command',{id:first.state.id,action:'playPause'});
   if(!allowed){
     await until(()=>display.displayed(),'trusted touch requested',7500);
     if(experiment==='timeout')assert.ok(Date.now()-began>=1750,'early fallback');
     const overlay=page.locator('.activate');
     await overlay.waitFor();
     if(change){
       await page.evaluate(()=>history.pushState(null,'','/watch?v=fixture9999'));
       await overlay.waitFor({state:'hidden'});
     }else await overlay.click();
   }
   const result=await sent;
   const elapsed=Date.now()-began;
   assert.equal(!!result.ok,!change,JSON.stringify(result));
   await until(async()=>!display.displayed() && !!(await state()).state?.playing===!change,'return after first play');
   const stats=await page.evaluate(()=>window.stats);
   const outcomes=(await state()).diagnostics.firstPlay;
   assert.deepEqual(outcomes,[change?'blocked':allowed?'direct':'touch']);
   assert.equal(presentations,allowed?0:1);
   assert.equal(stats.starts,selecting?1:0);
   assert.equal(stats.unload,0);assert.equal(loads,1);
   if(allowed)assert.ok(elapsed<2400,'response '+elapsed);
   console.log('PASS',experiment,allowed?'allow':'default',outcomes,elapsed+'ms',{presentations,starts:stats.starts,denials:stats.denials});
 }else if(process.argv.includes('--cold') || process.argv.includes('--empty')){
   const cold=process.argv.includes('--cold');
   const {scope}=await state();
   const {items}=await post('library',{scope,action:'lists'});
   assert.ok(items?.some(r=>r.id===list));
   await post('profiles',{action:'preferences',scope,recent:list});
   await post('library',{scope,action:'lists',cached:true});
   await page.close();
   await until(async()=>!!(await state()).noTab,'no player');
   assert.equal((await state()).covers?.recent,list);
   let starts=0,booted;
   if(cold){
     await browser.close();
     await wait(5500);
     wake=async()=>{
       starts++;
       // Production also launches Chrome without a startup URL. The first
       // tab is the popup created by the extension after the bridge responds.
       if(process.argv.includes('--windowless')){booted=boot(true);return;}
       await boot();
     };
   }
   remote=await chromium.launch({headless:true,executablePath:process.env.EDGE_TEST_CHROMIUM});
   const widget=await remote.newPage({viewport:{width:2536,height:696}});
   await widget.route('https://**/*',r=>r.abort());
   await widget.goto(pathToFileURL(join(root,'widget/index.html')).href);
   const quick=widget.locator('#resumeList').filter({hasText:'출근길'});
   await quick.click({timeout:6000});
   await until(async()=>allowed?!!(await state()).state?.playing:display.displayed(),'cold surface',20000);
   await booted;
   assert.deepEqual(landings,['/watch?v=fixture0001','/playlist?list='+list]);
   const playing=browser.pages().find(p=>p.url().startsWith(base+'/watch?') && new URL(p.url()).searchParams.get('list')===list);
   assert.ok(playing,'the exact playlist was not selected in place');
   // Locator probing itself can set sticky activation via the driver.
   // Do not run anything in the new tab until the widget has sent its intent.
   await wait(2100);
   const offer=playing.locator('.activate');
   try{if(!allowed)await offer.click({timeout:8500});}catch(e){
     const probe=await state();
     console.log('touch state',probe.touchRequired,probe.diagnostics,await widget.locator('#toast').textContent());
     throw e;
   }
   await until(async()=>!display.displayed() && (await state()).state?.playing,'automatic return');
   assert.equal(presentations,allowed?0:1);
   assert.deepEqual((await state()).diagnostics.firstPlay,[allowed?'direct':'touch']);
   assert.equal(starts,cold?1:0);
   assert.equal(await playing.evaluate(()=>stats.starts),1);
   await until(()=>browser.pages().filter(p=>p.url().startsWith(base)).length===1,'background reader closed',10000);
   assert.equal(loads,2,'one original document and exactly one cold document');
   if(booted)assert.equal(browser.pages().length,1,'unexpected normal tab on cold start');
   console.log('PASS',booted?'windowless browser':cold?'browser cold start':'no music tab',allowed?'1 widget tap, no presentation, one playlist':'1 widget tap, 1 trusted screen tap, one playlist, auto return');
 }else{
 if(previous)await page.click('#play-pause-button');
 else{
   const first=await state();
   assert.ok(first.touchRequired && first.state.touchRequired && !first.state.playing);
   const result=post('command',{id:first.state.id,action:'playPause'});
   await until(async()=>display.displayed() || !!(await state()).diagnostics.playPause,'first touch');
   if(!display.displayed())throw Error('first touch failed '+JSON.stringify([await result,(await state()).diagnostics.surface]));
   await page.locator('.activate').click();
   const firstResult=await result;assert.ok(firstResult.ok,JSON.stringify(firstResult));
   await until(async()=>!display.displayed()&&(await state()).state.playing,'auto return');
   console.log('PASS first resume, 1 command + 1 trusted screen click, automatic return');
 }
 await until(async()=>!!(await state()).state?.playing,'playing');
 await page.evaluate(()=>{window.stats.maxGap=0;});
 const before=await page.evaluate(()=>document.querySelector('video').currentTime);
 if(previous){
   for(const name of ['worker.js','albums.js','discover.js','youtube.js','surface.js','edge.js','catalog.js'])write('extension/'+name,read('extension/'+name));
   bump(spec.version);
   await worker.evaluate(()=>setTimeout(()=>chrome.runtime.reload(),80));
   await until(()=>connected(spec.version),'legacy transition',18000);
   console.log('PASS 1.6.5 to current with one isolated extension reload');
 }
 if(from180 || from181 || from184 || from192)for(const name of files180.filter(n=>n!=='manifest.json'))write('extension/'+name,read('extension/'+name));
 const exerciseReturn=process.argv.includes('--held');
 if(exerciseReturn){
   // The simulated native host deliberately reports success without moving
   // the window. A real Chrome popup still has to become minimized.
   await until(async()=>(await state()).diagnostics.screen.popup==='minimized','verified initial return');
   const restored=await worker.evaluate(async()=>{
     const owner=musicPopup;
     const before=await chrome.windows.get(owner.win);
     if(before.type!=='popup' || before.state!=='minimized')return false;
     await chrome.windows.update(owner.win,{state:'fullscreen'});
     return true;
   });
   assert.equal(restored,true);
   await until(async()=>(await state()).diagnostics.screen.worker==='returnOnly','recovered control');
   const restoredState=await state();
   assert.ok(restoredState.displayed && !display.displayed());
   assert.equal(restoredState.diagnostics.screen.hold,'surface');
   assert.equal(await page.locator('.back').count(),1);
   await page.locator('.back').click();
   await until(async()=>{const s=await state();return !s.displayed && s.diagnostics.screen.popup==='minimized';},'recovered minimize');
   assert.equal(loads,1);
   console.log('PASS restored fullscreen popup, return-only overlay, touch minimization verified by Chrome');
   assert.ok((await post('surface',{view:'music'})).ok);
   await until(async()=>(await state()).diagnostics.screen.worker==='active','active surface');
 }
 const rounds=previous||from184||from192?1:5;
 const nextVersion=i=>from184||from192?spec.version:from180||from181?'1.8.'+((from181?1:0)+i):
   spec.version.replace(/\d+$/,n=>String(Number(n)+i));
 for(let i=1;i<=rounds;i++){
   const v=nextVersion(i);
   const publishedAt=Date.now();
   bump(v);
   if(exerciseReturn && i===1){
     await wait(3000);
     const protectedState=await state();
     assert.equal(protectedState.workerVersion,from192?'1.9.2':spec.version);
     assert.equal(protectedState.diagnostics.screen.hold,'surface');
     assert.ok(display.displayed() && protectedState.state.playing && await page.locator('.back').count()===1);
     await page.locator('.back').click();
     await until(async()=>(await state()).diagnostics.screen.popup==='minimized','minimized before update');
     console.log('PASS extension update held while surface was in use, release after one return touch');
   }
   await until(()=>connected(v),v,25000);
   (evidence.reconnectMs??=[]).push(Date.now()-publishedAt);
   if(from184){
     // On 1.8.4 the simulated host's successful hide leaves a fullscreen
     // popup with no native lease. The successor has only its document proof.
     await until(async()=>(await state()).diagnostics.screen.worker==='returnOnly','adopt stranded 1.8.4 popup');
     assert.equal(await page.locator('.back').count(),1);
     await page.locator('.back').click();
     await until(async()=>(await state()).diagnostics.screen.popup==='minimized','legacy popup minimize');
     assert.deepEqual((await state()).diagnostics.firstPlay,['touch']);
     console.log('PASS 1.8.4 popup recovered by document identity, touch return, first-play evidence retained');
   }
   const s=await state();
   assert.equal(s.state.id,'fixture0001');
   assert.equal(s.recovery,'');
   const pageInfo=s.diagnostics.page;
   assert.equal(pageInfo.contentVersion,v);
   assert.ok(pageInfo.playerBar && pageInfo.progressBar && pageInfo.slider && pageInfo.ariaValueMax);
   assert.equal(pageInfo.play,1);assert.equal(pageInfo.previous,1);assert.equal(pageInfo.next,1);
   assert.equal(pageInfo.guidePlaylists,2);assert.equal(pageInfo.queueRows,1);
   assert.ok(pageInfo.hasBeenActive && !pageInfo.legacyRemnants);
   assert.ok(Object.entries(pageInfo).every(([key,val])=>key==='contentVersion' || typeof val==='boolean' || Number.isSafeInteger(val)));
   assert.doesNotMatch(JSON.stringify(pageInfo),/example|fixture|https?:|출근길|UCabc/i);
   assert.ok(s.state.playing);
   assert.ok((await post('command',{action:'next',id:s.state.id})).ok);
   assert.equal(await page.evaluate(()=>stats.commands),i);
   if(managed){
     const installed=(await protocol.send('Extensions.getExtensions')).extensions.find(e=>e.id===extensionId);
     assert.ok(installed?.enabled,'updated extension disabled');
     assert.equal(installed.version,v);
   }
   evidence.automatic.push(v);
   console.log('PASS automatic upgrade',v,'playing, one command');
 }
 const stats=await page.evaluate(()=>({...window.stats,time:document.querySelector('video').currentTime}));
 assert.ok(stats.time>before+.5);
 assert.equal(stats.pauses,0);
 assert.equal(stats.unload,0);
 assert.equal(loads,1);
 assert.ok(stats.maxGap<1000,'maxGap '+stats.maxGap);
 assert.deepEqual(errors,[]);
 Object.assign(evidence,{additionalLoads:loads-1,beforeunload:stats.unload,pauses:stats.pauses,maxGapMs:Math.round(stats.maxGap)});
 console.log('PASS loads after start',loads-1,'beforeunload',stats.unload,'paused',stats.pauses,'max media interval',Math.round(stats.maxGap),'ms');
 const active=browser.serviceWorkers().at(-1);
 await active.evaluate(async()=>{
   const [t]=await chrome.tabs.query({url:pattern});
   for(let i=0;i<2;i++)await chrome.scripting.executeScript({target:{tabId:t.id},files:chrome.runtime.getManifest().content_scripts[0].js});
 });
 const s=await state();
 await wait(800);
 assert.ok((await post('command',{action:'next',id:s.state.id})).ok);
 assert.equal(await page.evaluate(()=>stats.commands),rounds+1);
 assert.ok((await post('surface',{view:'music'})).ok);
 assert.equal(await page.locator('.back').count(),1);
 await page.locator('.back').click();
 await until(()=>!display.displayed(),'touch return');
 await page.locator('.back').waitFor({state:'hidden'});
 assert.equal(await page.locator('.back').count(),0);
 console.log('PASS duplicate injection, single listener and touch return');
 // A guard in the fixture cancels only the test probe after our listener
 // recorded its decision. Never allow the probe to replace the player.
 await page.bringToFront();
 await page.evaluate(()=>{
   navigation.addEventListener('navigate',e=>{if(e.navigationType==='reload')e.preventDefault();});
   document.querySelector('#trusted').onclick=()=>setTimeout(()=>location.reload(),320);
 });
 const probes=async()=>(await state()).diagnostics.navigation.filter(e=>e.mode==='reload');
 await page.click('#trusted');
 await until(async()=>!!(await probes()).find(e=>e.recent && !e.blocked),'visible deferred navigation');
 const other=await browser.newPage();
 await other.bringToFront();
 await wait(260);
 if(await page.evaluate(()=>document.hidden)){
   await page.evaluate(()=>location.reload());
   await until(async()=>(await probes()).at(-1).blocked,'hidden protection');
 }
 await other.close();
 await page.bringToFront();
 await wait(5150);
 const probeCount=(await probes()).length;
 await page.evaluate(()=>{location.reload();});
 await until(async()=>{const list=await probes();return list.length>probeCount && list.at(-1).blocked && !list.at(-1).recent;},'visible protection after 5s');
 await until(async()=>(await state()).diagnostics.navigation.some(e=>e.kind==='navigate' && e.blocked && e.mode==='reload'),'blocked reload');
 await page.evaluate(()=>history.pushState(null,'','/watch?v=fixture0001&list=LM'));
 await wait(300);
 assert.equal(loads,1);
 assert.equal(await page.evaluate(()=>stats.unload),0);
 assert.deepEqual(errors,[]);
 console.log('PASS recent visible interaction, delayed and idle routing, page self-check, no forced document reload');
 if(!previous){
   const listResult=await post('library',{scope:s.scope,action:'lists'});
   assert.ok(listResult.items?.some(row=>row.id===list),'lost popup ownership '+listResult.error);
   const outcome=await post('library',{scope:s.scope,action:'startList',album:list});
   assert.ok(outcome.ok,'list '+outcome.error);
   assert.equal((await state()).preferences.recent,list);
   assert.equal(await page.evaluate(()=>stats.starts),1);
   assert.equal(browser.pages().filter(p=>p.url().startsWith(base)).length,1);
   assert.equal(reads,1);
   assert.ok(!display.displayed());
   console.log('PASS restored popup and reader ownership, one-tap normal playlist, no orphans');
   // Simulate termination in the middle of a read. The next worker must
   // close only the exact background document, never a user-owned page.
   const stranded=await active.evaluate(async base=>{
     const win=(await chrome.windows.getAll({windowTypes:['normal']}))[0];
     const tab=await chrome.tabs.create({url:base+'/library/playlists',windowId:win.id,active:false});
     readers.add(tab.id);
     for(let n=0;n<50;n++){
       const roles=await catalog.roles();
       if(roles?.some(role=>role.id===tab.id && role.reader && role.doc)){
         setTimeout(()=>chrome.runtime.reload(),100);
         return true;
       }
       await sleep(80);
     }
     return false;
   },base);
   assert.ok(stranded,'reader document was not recorded');
   await until(()=>browser.pages().filter(p=>p.url().startsWith(base)).length===1,'remove stranded reader');
   await until(()=>connected(nextVersion(rounds)),'restart same version');
   assert.equal(await page.evaluate(()=>stats.unload+stats.pauses),0);
   console.log('PASS worker restarted mid-read, verified orphan cleaned up without interrupting the player');
 }
 }
}catch(error){
 if(managed)await recordFailure().catch(()=>{});
 throw error;
}finally{
 await remote?.close();
 if(queueChild){
   if(queueBrowser){
     const session=await queueBrowser.newBrowserCDPSession();
     await session.send('Browser.close').catch(()=>{});
     await queueBrowser.close();
   }
   for(let i=0;i<30 && queueChild.exitCode===null;i++)await wait(50);
   if(queueChild.exitCode===null)queueChild.kill();
 }else await browser?.close();
 if(managed){
   // Read just this test extension's disable reasons in this disposable profile.
   if(evidence.failures.length)for(const f of ['Preferences','Secure Preferences']){
     try{
       const local=JSON.parse(readFileSync(join(root,'profile','Default',f),'utf8'));
       const disabled=local.extensions?.settings?.[extensionId]?.disable_reasons;
       evidence[f]=disabled===undefined?'absent':disabled;
     }catch{ evidence[f]='unavailable'; }
   }
   console.log(JSON.stringify(evidence));
   writeFileSync(resolve('output/edge-196-159'+(from192?'-from192':from184?'-from184':from181?'-transition':from180?'-from180':previous?'-legacy':'')+'.json'),JSON.stringify(evidence,null,2));
 }
 bridge.closeAllConnections();bridge.close();site.closeAllConnections();site.close();
 rmSync(root,{recursive:true,force:true,maxRetries:5,retryDelay:300});
}
