// Only synthetic documents on the private loopback origin. No real profile.
import {plShelf} from './music-dom-fixture.mjs';
import assert from 'node:assert/strict';
import {spawn} from 'node:child_process';
import {createServer} from 'node:http';
import {once} from 'node:events';
import {readFileSync,cpSync,writeFileSync,mkdirSync,mkdtempSync,rmSync} from 'node:fs';
import {join,dirname} from 'node:path';
import {tmpdir} from 'node:os';
// Playwright-attached tabs can report document.hidden=false even when inactive.
// Use Chrome for Testing without an attached debugger, on a new loopback-only profile.
async function detachedLazy(minimized){
  const root=mkdtempSync(join(tmpdir(),'edge-hidden-'));
  const extension=join(root,'extension'),profile=join(root,'isolated');
  const done=Promise.withResolvers();
  const site=createServer((req,res)=>{
    if(req.url==='/sync'||req.url==='/gone'){
      req.resume();setTimeout(()=>res.end('{}'),180);
    }else if(req.url==='/observed'){
      let data='';
      req.on('data',chunk=>{data+=chunk;});
      req.on('end',()=>{res.end('ok');done.resolve(JSON.parse(data));});
    }else if(req.url==='/probe.svg'){
      res.writeHead(200,{'Content-Type':'image/svg+xml'});
      res.end('<svg xmlns="http://www.w3.org/2000/svg" width="30" height="30"/>');
    }else{
      res.writeHead(200,{'Content-Type':'text/html','Content-Security-Policy':"img-src 'self'"});
      res.end('<ytmusic-nav-bar><button id="avatar-btn"><img loading="lazy" width="30" height="30"></button></ytmusic-nav-bar>'+
        '<a href="/watch?v=SPA123abc89" onclick="event.preventDefault();history.pushState(null,[],this.href)">SPA</a>'+
        '<a href="/watch?v=Full123ab89">normal</a>'+
        '<img id="probe" src="/probe.svg" loading="lazy" width="30" height="30">'+
        '<script>if(location.pathname==="/declared"||!document.hidden)document.querySelector("button img").src="https://yt3.ggpht.com/yti/FakeAvatarOnlyForLazyReproduction"<\/script>');
    }
  });
  site.listen(0,'127.0.0.1');await once(site,'listening');
  const base='http://127.0.0.1:'+site.address().port;
  let child,timeout;
  try{
    mkdirSync(extension);
    cpSync(new URL('./extension/albums.js',import.meta.url),join(extension,'albums.js'));
    for(const file of ['worker.js','catalog.js','browse.js','edge.js']){
      const code=readFileSync(new URL('./extension/'+file,import.meta.url),'utf8')
        .replaceAll('https://music.youtube.com/*','http://127.0.0.1/*').replaceAll('https://music.youtube.com',base)
        .replaceAll('http://127.0.0.1:17832/',base+'/');
      writeFileSync(join(extension,file),code);
    }
    const matches=['http://127.0.0.1/*'];
    writeFileSync(join(extension,'manifest.json'),JSON.stringify({manifest_version:3,name:'Detached loopback probe',version:'1.0',
      host_permissions:matches,background:{service_worker:'scenario.js'},content_scripts:[{matches,js:['albums.js','probe.js']}]}));
    writeFileSync(join(extension,'probe.js'),`chrome.runtime.onMessage.addListener((data,sender,answer)=>{
      if(data.type==='snapshot')answer(null);
      if(data.type==='probe')answer({hidden:document.hidden,loaded:!!document.querySelector('#probe').naturalWidth,
        src:!!document.querySelector('button img').src});
    });`);
    writeFileSync(join(extension,'scenario.js'),`importScripts('worker.js');
    chrome.runtime.onInstalled.addListener(async()=>{
      await sleep(600);
      const result=[];
      for(const path of ['/declared','/deferred']){
        const {id}=await chrome.tabs.create({url:'${base}'+path,active:false});
        await new Promise(done=>setTimeout(done,1400));
        const tab=await chrome.tabs.get(id);
        const state=await chrome.tabs.sendMessage(id,{type:'probe'});
        const key=await chrome.tabs.sendMessage(id,{type:'libraryIdentity'});
        result.push({active:tab.active,...state,temporary:key.startsWith('temp-')});
        await chrome.tabs.remove(id);
      }
      const player=await chrome.tabs.create({url:'${base}/watch?v=abc123DEF45',active:true});
      await sleep(800);
      void run();
      await sleep(650);
      const before=account, original=await playerInfo(player);
      await tell(player.id,{type:'albumNavigate',video:'SPA123abc89',expires:Date.now()+3000});
      await sleep(850);
      const spa=await playerInfo(player);
      const stayed=spa.document===original.document && (await getTab(player.id)).url==='${base}/watch?v=SPA123abc89';
      const plain=await tell(player.id,{type:'albumNavigate',video:'Full123ab89',expires:Date.now()+3000});
      await sleep(1500);
      result.push({stayed,blocked:plain.error==='manualPlay' && (await playerInfo(player)).document===spa.document &&
        (await getTab(player.id)).url==='${base}/watch?v=SPA123abc89'});

      if(${minimized})await chrome.windows.update(player.windowId,{state:'minimized'});
      else await chrome.tabs.create({url:'about:blank',active:true});
      await sleep(300);
      // External reload, distinct from the widget's strictly SPA-only path.
      await chrome.tabs.update(player.id,{url:'${base}/watch?list=PLreader00001'});
      await sleep(9600);
      const tab=await getTab(player.id),state=await tell(player.id,{type:'probe'});
      const read=await libraryRequest({action:'home',offset:0,expires:Date.now()+2400},tab);
      result.push({confirmed:knownAccount(before),active:tab.active,hidden:state.hidden,temporary:isDocument(await identity(tab)),
        same:before===account,read:!!read.items,edit:await verified(tab,revision)});
      if(${minimized}){
        const minimized=(await chrome.windows.get(player.windowId)).state;
        await chrome.windows.update(player.windowId,{state:'normal'});
        await sleep(650);
        const restored=await tell(player.id,{type:'probe'});
        const attempt=await libraryRequest({action:'home',offset:0,expires:Date.now()+2000},tab);
        result.push({minimized,window:(await chrome.windows.get(player.windowId)).state,
          hidden:restored.hidden,read:!!attempt.items,edit:await verified(tab,revision)});
      }
      await fetch('${base}/observed',{method:'POST',body:JSON.stringify(result)});
    });`);
    child=spawn(process.env.EDGE_TEST_CHROMIUM,['--headless=new','--user-data-dir='+profile,'--no-first-run','--disable-background-networking',
      '--no-proxy-server','--host-resolver-rules=MAP * ~NOTFOUND, EXCLUDE 127.0.0.1','--disable-extensions-except='+extension,
      '--load-extension='+extension,'about:blank'],{windowsHide:true,stdio:'ignore'});
    child.once('error',done.reject);
    timeout=setTimeout(()=>done.reject(new Error('Detached probe timed out')),36000);
    const result=await done.promise;
    console.log('Detached Chromium',result);
    assert.deepEqual(result,[
      {active:false,hidden:true,loaded:false,src:true,temporary:false},
      {active:false,hidden:true,loaded:false,src:false,temporary:true},
      {stayed:true,blocked:true},
      {confirmed:true,active:minimized,hidden:true,temporary:true,same:true,read:true,edit:false},
      ...(minimized?[{minimized:'minimized',window:'normal',hidden:false,read:false,edit:false}]:[])
    ]);
  }finally{
    clearTimeout(timeout);
    if(child?.pid && child.exitCode===null){const exited=once(child,'exit');child.kill();await exited;}
    site.close();site.closeAllConnections();
    if(dirname(root)===tmpdir())rmSync(root,{recursive:true,force:true,maxRetries:5});
  }
}

export const hiddenNav='<ytmusic-nav-bar><ytmusic-settings-button><button id="avatar-btn">'+
  '<yt-img-shadow><img loading="lazy" width="30" height="30"></yt-img-shadow></button></ytmusic-settings-button></ytmusic-nav-bar>';
const nav=id=>'<ytmusic-nav-bar><button id="avatar-btn" data-channel-id="'+id+'">demo</button></ytmusic-nav-bar>';
const account='UCabcdefghijklmnopqrstuv',list='PLreader00001',video='abc123DEF45';
const tile='<ytmusic-two-row-item-renderer><a class="title" href="/playlist?list='+list+'">숨은 목록</a></ytmusic-two-row-item-renderer>';
const other=nav('UCzyxwvutsrqponmlkjihgfe'),logout='<ytmusic-nav-bar><button id="sign-in-button">로그인</button></ytmusic-nav-bar>';
const album='MPREread00010';
const row='<ytmusic-responsive-list-item-renderer><div class="title-column"><a class="title" href="/watch?v='+video+'">가상 노래</a></div>'+
  '<div class="flex-column">노래 • 예시</div></ytmusic-responsive-list-item-renderer>';
const albumTile=tile.replace('/playlist?list='+list,'/browse/'+album);
const shelf=(title,body)=>'<ytmusic-shelf-renderer><h2>'+title+'</h2>'+body+'</ytmusic-shelf-renderer>';
const home=shelf('다시 듣기',row+tile+albumTile)+shelf('맞춤 믹스',tile.replace(list,'RDCLAK5uy_reader'));
const changeNav=markup=>'document.querySelector("ytmusic-nav-bar").outerHTML='+JSON.stringify(markup);
export async function readerFixture({context,base,widget,silentPlayer,request,serve}){
  if(process.env.EDGE_TEST_CHROMIUM)for(const minimized of [false,true])await detachedLazy(minimized);
  const cover='https://yt3.googleusercontent.com/real-cover';
  const withArt=markup=>markup.replace('<a class="title"', '<img loading="lazy" data-src="'+cover+'"><a class="title"');
  let avatar=hiddenNav,second,indexReads=0,requests=0;
  const player=silentPlayer(video,'재생 탭');
  serve((req,res)=>{
    const {pathname}=new URL(req.url,base);
    res.writeHead(200,{'Content-Type':'text/html; charset=utf-8','Cache-Control':'no-store'});
    if(pathname==='/watch')res.end(player+nav(account));
    else if(pathname==='/library/albums')res.end(withArt(albumTile)+avatar);
    else if(pathname==='/library/songs')res.end('<ytmusic-message-renderer>비어 있음</ytmusic-message-renderer>'+(second||avatar));
    else if(pathname==='/library/playlists'){indexReads++;res.end(withArt(tile)+avatar);}
    else if(pathname==='/search')res.end(row+albumTile+avatar);
    else if(pathname==='/'){requests++;res.end(home+avatar);}
    else if(pathname==='/playlist')res.end(plShelf('숨은 목록',row,1)+avatar);
    else res.end(tile+avatar);
    return true;
  });
  const music=await context.newPage();
  await music.goto(base+'/watch?v='+video);
  const until=async check=>{
    const end=Date.now()+30000;
    while(Date.now()<end){const value=await request('state');if(check(value))return value;await new Promise(done=>setTimeout(done,100));}
    assert.fail('state did not settle');
  };
  const confirmed=await until(s=>s.scope?.length===64&&!s.checking);
  const worker=context.serviceWorkers()[0];
  const query=data=>request('library',{scope:confirmed.scope,force:true,...data});
  const result=await query({action:'lists'});
  console.log('inactive list',result.error||result.items?.length);
  assert.ok(result.items?.some(row=>row.id===list));
  const song=(await query({action:'find',name:'demo'})).items.find(i=>i.kind==='song');
  await query({action:'forget'});
  assert.ok(song);
  const rename={action:'rename',name:'바뀐 이름',album:list,confirm:true};
  const checkDenied=async(data,error,side='reader')=>{
    const result=await query(data);
    assert.equal(result.error,error,data.action+' denial');
    assert.equal(result.side,side,data.action+' diagnosis');
    assert.ok(!result.items && !result.ok);
    const state=await request('state');
    assert.equal(state.diagnostics[data.action],side+'_'+error);
  };
  const originalActive=()=>worker.evaluate(async()=> (await chrome.tabs.query({active:true})).map(tab=>tab.id).sort());
  const before=await originalActive();
  for(const [markup,error] of [[logout,'login'],[other,'account']]){
    avatar=markup;
    for(const data of [{action:'lists'},{action:'find',name:'test'},{action:'suggest'},{action:'tracks',album:list}]){
      await checkDenied(data,error);
    }
    avatar=hiddenNav;second=markup;
    await checkDenied({action:'albums'},error);
    second=null;
  }
  avatar=hiddenNav;
  assert.deepEqual(await originalActive(),before);
  assert.deepEqual((await query({action:'history'})).history,[]);
  console.log('PASS blocked out/other reader, checked second album page, same focus');
  // A valid first scan is not permission to retain a later conflicting one.
  avatar=hiddenNav+'<script>setTimeout(()=>{'+changeNav(other)+'},260)</script>';
  await checkDenied({action:'find',name:'hidden-change'},'account');
  avatar=hiddenNav;
  assert.deepEqual((await query({action:'history'})).history,[]);
  const setPlayer=markup=>music.evaluate(value=>document.querySelector('ytmusic-nav-bar').outerHTML=value,markup);
  const settled=()=>until(s=>s.scope===confirmed.scope&&!s.checking);
  for(const action of ['lists','find']){
    const firstRead=context.waitForEvent('page');
    const pending=query({action,name:'drop-this-query'});
    const processing=await firstRead;
    await processing.waitForLoadState();await music.waitForTimeout(170);
    await setPlayer(other);
    const result=await pending;
    assert.equal(result.error,'account');
    assert.equal(result.side,'player');
    assert.ok(!result.items);
    await until(s=>s.scope?.length===64 && s.scope!==confirmed.scope);
    await setPlayer(nav(account));await settled();
    assert.deepEqual((await query({action:'history'})).history,[]);
  }
  console.log('PASS discarded interrupted list/search, no leaked history');
  await query({action:'albums'});
  await setPlayer(hiddenNav);
  const temporary=await until(s=>s.scope?.startsWith('temp-')&&!s.checking);
  const count=indexReads;
  for(const op of ['library','operations']){
    const result=await request(op,{...rename,scope:temporary.scope});
    assert.equal(result.error,'retired');
  }
  assert.equal(indexReads,count);
  const priorRequests=requests;
  const p=await context.newPage();await p.setViewportSize({width:1688,height:696});
  const q=s=>p.locator(s);
  const calls={home:0,suggest:0};
  let interfere=false;
  await p.route('**/library',async route=>{
    const req=route.request();
    if(req.method()==='POST'){
      const {action}=req.postDataJSON();
      if(Object.hasOwn(calls,action)){
        calls[action]++;
        if(interfere && calls[action]===1)return route.fulfill({json:{error:action==='home'?'stale':'account',side:'player'},
          headers:{'Access-Control-Allow-Origin':'*'}});
      }
    }
    return route.continue();
  });
  await p.goto(widget);
  await q('#song').filter({hasText:'재생 탭'}).waitFor();
  await setPlayer(nav(account));await settled();
  const ready=async()=>{
    await q('#again .pick').first().waitFor({timeout:10000});
    await q('#mix .pick').first().waitFor();
  };
  await ready();assert.equal(requests-priorRequests,1);
  const artwork=await q('#again img.pickImage').evaluateAll(images=>images.map(i=>i.src));
  assert.deepEqual(artwork,['https://i.ytimg.com/vi/'+video+'/hqdefault.jpg',cover,cover]);
  assert.match(await q('#mix img.pickImage').first().getAttribute('src'),/^data:image/);
  console.log('PASS home video thumbnail, stored playlist and album covers, unknown mix initials');
  assert.deepEqual(calls,{home:1,suggest:1});
  interfere=true;calls.home=calls.suggest=0;
  await p.reload();await ready();await p.waitForTimeout(1100);
  assert.deepEqual(calls,{home:2,suggest:2});
  assert.equal(requests-priorRequests,1,'retry reuses verified suggestions');
  console.log('PASS automatic home on confirmed login, stale/account retry once and cached recommendations');
  avatar=other;
  await q('#openSearch').click();await q('#query').fill('test');await q('#submitQuery').click();
  await q('#matches').filter({hasText:'계정이 달라요'}).waitFor();
  assert.ok(!(await q('#matches').textContent()).includes('결과를 찾지'));
  await q('#closeSearch').click();await q('#source').click();await q('#copyStatus').click();
  await q('#diagnosticText').waitFor();
  const diagnostic=await q('#diagnosticText').inputValue();
  assert.match(diagnostic,/find reader_account/);
  assert.doesNotMatch(diagnostic,/test|UCabc|PLreader|[a-f0-9]{24,}|가상 노래|http/i);
  console.log('PASS distinct account error, diagnostics contain only versions and allowed codes');
  await q('#dismiss').click();
  const disconnected=await context.newPage();
  await disconnected.goto(base+'/disconnected');
  await music.waitForTimeout(1900);
  const live=await request('state');
  assert.ok(!live.reloadNeeded && live.scope===confirmed.scope);
  await music.close();
  await until(s=>s.reloadNeeded&&s.library);
  await q('#playHelp').filter({hasText:'화면을 확인'}).waitFor();
  await q('#source').click();await q('#report').filter({hasText:'화면을 확인'}).waitFor();
  await q('#dismiss').click();await q('#openSearch').click();
  await q('#query').fill('demo');await q('#submitQuery').click();
  await q('#matches').filter({hasText:'화면을 확인'}).waitFor();
  await disconnected.goto(base+'/watch?v='+video);
  await until(s=>!s.reloadNeeded && s.scope===confirmed.scope);
  console.log('PASS unresponsive tab fallback, single touch prompt on home, connection and search, automatic recovery');
}
