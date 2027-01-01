import test from 'node:test';
import assert from 'node:assert/strict';
import { once } from 'node:events';
import { runInNewContext } from 'node:vm';
import { createRecovery } from './recovery.mjs';
import { createSleep } from './sleep.mjs';
import { createSurface } from './edge-window.mjs';
import { createBridge } from './bridge.mjs';
import { parseLrc, lookup } from './lyrics.mjs';
import { createProfiles } from './profiles.mjs';
import { mkdtempSync, readFileSync, rmSync } from 'node:fs';
import { join } from 'node:path';
import { tmpdir } from 'node:os';
const extensionVersion=JSON.parse(readFileSync(new URL('./extension/manifest.json',import.meta.url),'utf8')).version;

test('automatic navigation only follows recent trusted visible input, including delayed actions',()=>{
  const handlers={},reports=[];
  let now=0;
  const on=(type,listener)=>{handlers[type]=listener;};
  const document={querySelectorAll:()=>[],visibilityState:'visible',hidden:false,dispatchEvent(){},addEventListener:on};
  const context={document,window:{navigation:{addEventListener:on},addEventListener:on},
    chrome:{runtime:{id:'fixture',getManifest:()=>({version:'1.9.2'}),
      onMessage:{addListener(){}},sendMessage:async event=>reports.push(event)}},
    AbortController,Event,setInterval:()=>0,clearInterval(){},performance:{now:()=>now},
    location:{origin:'https://music.youtube.com'},URL};
  runInNewContext(readFileSync(new URL('./extension/lifecycle.js',import.meta.url),'utf8'),context);
  context.edgeLife.hasSong=()=>true;
  const input=(trusted=true,overlay=false)=>handlers.click({isTrusted:trusted,composedPath:()=>[{hasAttribute:()=>overlay}]});
  function blocked(options={}){
    let canceled=false;
    handlers.navigate({navigationType:'reload',userInitiated:false,cancelable:true,
      destination:{sameDocument:false,url:'https://music.youtube.com/watch?v=notlogged'},
      preventDefault(){canceled=true;},...options});
    assert.equal(reports.at(-1).blocked,canceled);
    return canceled;
  }
  input(false);input(true,true);
  assert.ok(blocked());
  input();now=4999;assert.ok(!blocked());
  now=5000;assert.ok(blocked());
  input();document.visibilityState='hidden';document.hidden=true;
  assert.ok(blocked());
  handlers.visibilitychange();input();
  document.visibilityState='visible';document.hidden=false;
  assert.ok(blocked());
  assert.ok(!blocked({userInitiated:true}));
  assert.ok(!blocked({cancelable:false}));
  assert.ok(!blocked({navigationType:'push',destination:{sameDocument:true}}));
  context.edgeLife.hasSong=()=>false;
  assert.ok(!blocked());
  assert.ok(!JSON.stringify(reports).includes('notlogged'));
});

test('automatic update permits are bounded, session independent state is redacted',()=>{
  let clock=50000;
  const recovery=createRecovery(undefined,()=>clock),want=recovery.manifest();
  assert.equal(want,extensionVersion);
  const data={version:'1.6.5',want,session:'one'};
  assert.equal(recovery.offer(data,true),undefined);
  data.autoUpdate=true;
  assert.equal(recovery.offer(data,false),undefined);
  assert.equal(recovery.offer(data,true),want);
  assert.equal(recovery.apply({...data,want:'0.0.1'},true),false);
  assert.equal(recovery.apply(data,false),false);
  assert.equal(recovery.status(),'');
  assert.equal(recovery.offer(data,true),want);
  assert.ok(recovery.apply(data,true));
  assert.equal(recovery.apply(data,true),false);
  clock+=3500;
  assert.equal(recovery.apply(data,true),false);
  data.session='two';
  assert.equal(recovery.offer(data,true),want);
  assert.ok(recovery.apply(data,true));
  assert.equal(recovery.status(),'pending');
  clock+=12001;
  assert.equal(recovery.status(),'unreturned');
  assert.equal(recovery.apply(data,true),false);
  assert.equal(recovery.offer(data,true),undefined);
  recovery.offer({...data,version:want},true);
  assert.equal(recovery.status(),'');
  for(let i=0;i<24;i++)recovery.trace([{kind:'navigate',mode:'reload',user:false,path:'/search?q=SECRET',query:'SECRET',at:clock++}]);
  recovery.trace([{kind:'beforeunload',url:'SECRET'},{kind:'pending',path:'/watch'},{kind:'dialog',action:'cancelled'}]);
  assert.equal(recovery.events.length,20);
  assert.equal(recovery.events.at(-2).path,'/watch');
  assert.doesNotMatch(JSON.stringify(recovery.events),/SECRET/);
});

test('a slow document never queues injection, a missing or persistently broken receiver still recovers',async()=>{
  const page={id:4,incognito:false,windowId:2,status:'complete',url:'https://music.youtube.com/'};
  let mode='timeout',injections=0;
  const chrome={tabs:{onUpdated:{addListener(){}}},runtime:{getManifest:()=>({content_scripts:[{js:['script.js']}]})},
    scripting:{executeScript:async()=>{injections++;mode='ready';return [{documentId:'test'}];}}};
  const env={chrome};
  runInNewContext(readFileSync(new URL('./extension/recovery.js',import.meta.url),'utf8'),env);
  const guard=env.createRecovery({readers:new Set(),catalog:{},tabById:async()=>page,
    origin:'https://music.youtube.com',popup:()=>null,version:extensionVersion,
    sleep:()=>new Promise(resolve=>setTimeout(resolve,10)),
    tell:async()=>{
      if(mode==='timeout')return new Promise(()=>{});
      if(mode==='missing')throw Error('missing receiver');
      return {version:extensionVersion,ready:true,engaged:mode==='engaged'};
    }});
  for(let i=0;i<4;i++)assert.equal(await guard.attach(page,true),false);
  mode='ready';
  await guard.attach(page,true);
  guard.healthy(page.id);
  await guard.attach(page,true);
  mode='engaged';
  await guard.attach(page,true);
  assert.equal(injections,0);
  mode='ready';
  assert.equal(await guard.attach(page,true),true);
  assert.equal(injections,1);
  guard.healthy(page.id);
  mode='missing';
  assert.equal(await guard.attach(page,true),true);
  assert.equal(injections,2);
});

test('a missing worker stops automatic application for this target, even across a bridge restart',t=>{
  const folder=mkdtempSync(join(tmpdir(),'edge-recovery-'));
  t.after(()=>rmSync(folder,{force:true,recursive:true}));
  let now=50000;
  const start=()=>createRecovery(undefined,()=>now,folder);
  const data={version:'1.8.0',want:extensionVersion,autoUpdate:true,session:'first'};
  const first=start();
  assert.equal(first.offer(data,true),data.want);
  assert.equal(first.apply(data,true),true);
  now+=12500;
  for(const bridge of [first,start()]){
    assert.equal(bridge.status(),'unreturned');
    assert.equal(bridge.offer({...data,session:'another'},true),undefined);
    assert.equal(bridge.apply(data,true),false);
  }
  start().offer({...data,version:data.want},true);
  assert.equal(start().status(),'');
});

const state = {
  id: 'track-one', title: '가상의 노래', album: '테스트', artist: '테스트 가수', duration: 191.1,
  playing: true, position: 10, volume: .7, art: 'https://example.invalid/wrong.png',
  capabilities: ['like', 'next', 'seek', 'queue', 'volume', 'other'],
  queue: [{ title: '다음', id: 'track-two', artist: '가수' }]
};
const widgetKey = 'a'.repeat(64);
const playerKey = 'b'.repeat(64);

async function start(t, lyrics, launch, now, display) {
  const server = createBridge({ widgetKey, playerKey }, lyrics, undefined, launch, now, undefined, display);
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

test('one lost paused sample: 2708ms to restoration without a dialog or replay of interrupted taps',async t=>{
  let clock=90000;
  const post=await start(t,undefined,undefined,()=>clock);
  const paused={...state,playing:false,position:158.8,duration:281,
    capabilities:['playPause','previous','next','seek','volume','queue']};
  const scope='c'.repeat(64);
  const sync=more=>post('sync',{session:'pulse',version:extensionVersion,scoped:true,scope,library:true,
    playerGuard:true,state:paused,...more},playerKey).then(r=>r.json());
  const view=async()=>(await post('state')).json();
  await sync();
  const before=(await view()).state;
  assert.equal(before.position,158.8);
  const missing=sync({state:null,reconnecting:true,checking:true,playerIssue:'both'});
  const gap=await view();
  assert.equal(gap.state,null);
  assert.equal(gap.recovery,'pending');
  assert.equal(gap.reloadNeeded,false);
  assert.deepEqual(gap.diagnostics.playerRecovery,{at:90000,status:'pending',samples:1,issue:'both',ms:0});
  for(const [action,value] of [['playPause'],['previous'],['next'],['seek',27],['volume',.2],['queue',paused.queue[0].id]]){
    const result=await post('command',{id:paused.id,action,value});
    assert.equal(result.status,409);
    assert.equal((await result.json()).error,'offline');
  }
  assert.deepEqual(await missing,{});
  clock+=2708;
  assert.deepEqual(await sync(),{});
  const after=await view();
  assert.equal(after.recovery,'');
  assert.equal(after.reloadNeeded,false);
  assert.deepEqual(after.state,{...before,sampled:clock});
  assert.deepEqual(after.diagnostics.playerRecovery,{at:90000,status:'restored',samples:1,issue:'both',ms:2708});
  assert.deepEqual(after.diagnostics.navigation,[]);
  assert.deepEqual(after.diagnostics.queueRecent,[]);
});

test('updates are held during touch, opening, return and a restored popup, with bounded stale reports',async t=>{
  let at=100000;
  const post=await start(t,undefined,undefined,()=>at);
  const request={version:'1.8.4',session:'worker',autoUpdate:true,library:true};
  const sync=extra=>post('sync',{...request,...extra},playerKey).then(r=>r.json());
  const report=async()=>((await (await post('state')).json()).diagnostics.screen);
  const screen=phase=>({phase,popup:'fullscreen',lastReturn:'private',secret:'private'});
  const permit=extra=>post('apply-update',{...request,want:extensionVersion,...extra},playerKey).then(r=>r.json());
  assert.equal((await sync({page:{visible:true,isActive:true}})).applyVersion,undefined);
  assert.equal((await report()).hold,'interaction');
  at+=2600;
  for(const phase of ['opening','active','returning','returnOnly']){
    assert.equal((await sync({screen:screen(phase)})).applyVersion,undefined);
    const s=await report();
    assert.equal(s.hold,'surface');assert.equal(s.worker,phase);
    assert.equal(s.displayed,phase!=='opening');
    assert.doesNotMatch(JSON.stringify(s),/private/);
  }
  at+=5001;assert.equal((await report()).hold,'');
  assert.equal((await sync({screen:screen('idle')})).applyVersion,extensionVersion);
  assert.equal((await permit({screen:{...screen('idle'),recent:true}})).ok,false);
  at+=2600;
  assert.equal((await permit({screen:screen('returnOnly')})).ok,false);
  assert.equal((await (await post('state')).json()).recovery,'');
  assert.equal((await sync({screen:{phase:'idle',popup:'minimized'}})).applyVersion,extensionVersion);
  assert.equal((await permit({screen:{phase:'idle',popup:'minimized'}})).ok,true);
  const embedded={widgetHost:'icue',widgetVersion:'1.9.3',widgetInstance:'6'.repeat(16)};
  assert.equal((await (await post('state',{...embedded,widgetVisible:false})).json()).diagnostics.screen.widget,'hidden');
  assert.equal((await report()).widget,'hidden');
  assert.equal((await (await post('state',{...embedded,widgetVisible:true})).json()).diagnostics.screen.widget,'visible');
  at+=5001;
  assert.equal((await report()).widget,'unknown');
});

test('widget presence distinguishes WebView2, Qt, browser and untyped clients without leaking identifiers',async t=>{
  let at=20000;
  const post=await start(t,undefined,undefined,()=>at);
  const report=async data=>(await (await post('state',data)).json()).diagnostics.screen;
  const send=(host,id,visible,version='1.9.3')=>({widgetInstance:id.repeat(16),widgetVisible:visible,widgetHost:host,widgetVersion:version});
  assert.equal((await report()).widget,'unknown');
  assert.equal((await report({widgetVisible:true})).widget,'unknown');
  const hidden=send('webview2','a',false);
  assert.deepEqual(await (await post('state',{...hidden,heartbeat:true})).json(),{idle:true});
  const browser=await report(send('browser','b',true));
  assert.equal(browser.widget,'hidden');
  assert.deepEqual(browser.widgets.webview2,{hidden:1,visible:0,version:'1.9.3'});
  assert.equal(browser.widgets.browser.visible,1);
  assert.equal(browser.widgets.legacy.visible,1);
  await report(send('webview2','a',true));
  await report(send('webview2','c',false,'1.9.2'));
  const both=await report(send('icue','d',false));
  assert.deepEqual(both.widgets.webview2,{hidden:1,visible:1,version:'mixed'});
  assert.equal(both.widgets.icue.hidden,1);
  assert.equal(both.widget,'visible');
  assert.doesNotMatch(JSON.stringify(both),/aaaaaaaaaaaa|bbbbbbbbbbbb/);
  at+=5000;
  const invalid=await report({...send('webview2','a',true,'PRIVATE'),url:'SECRET'});
  assert.equal(invalid.widget,'unknown');
  assert.doesNotMatch(JSON.stringify(invalid),/SECRET|PRIVATE|aaaaaaaaaaaa/);
  at+=5000;
  assert.deepEqual((await report()).widgets,{});
});

test('a suspended WebView2 client expires independently of an active Qt document and can return',async t=>{
  let at=50000;
  const post=await start(t,undefined,undefined,()=>at);
  const view={widgetHost:'webview2',widgetVersion:'1.9.6',widgetInstance:'1'.repeat(16),widgetVisible:true};
  const qt={...view,widgetHost:'icue',widgetInstance:'2'.repeat(16)};
  const report=async data=>(await (await post('state',data)).json()).diagnostics.screen;
  await report(view);
  await post('state',{...view,widgetVisible:false,heartbeat:true});
  assert.equal((await report(qt)).widgets.webview2.hidden,1);
  at+=8000;
  const gap=await report(qt);
  assert.equal(gap.widget,'visible');
  assert.equal(gap.widgets.webview2,undefined);
  const after=await report(view);
  assert.equal(after.widgets.webview2.visible,1);
  assert.equal(after.widgets.icue.visible,1);
});

test('temporary player loss drops authority, preserves one lyric result and distinguishes an unsafe probe',async t=>{
  let at=120000,requests=0;
  const post=await start(t,async(song,_,signal,report)=>{
    requests++;report('exact');return {lines:[{at:1,text:'private'}],plain:''};
  },undefined,()=>at);
  const scope='c'.repeat(64),session='fixture-session';
  const sync=extra=>post('sync',{scope,scoped:true,session,version:extensionVersion,library:true,
    playerGuard:true,state,...extra},playerKey);
  const read=async()=>(await (await post('state')).json());
  const missing={state:null,reconnecting:true,playerIssue:'both',checking:true};
  await sync();
  await post('profiles',{scope,action:'preferences',allowLyrics:true});
  await post('lyrics',{id:state.id});
  assert.equal((await read()).diagnostics.lyricStats.timed,1);
  await sync(missing);
  const gap=await read();
  assert.equal(gap.state,null);
  assert.equal(gap.recovery,'pending');
  assert.equal((await post('command',{action:'next',id:state.id})).status,409);
  at+=3000;
  await post('dialog',{session,id:3},playerKey);
  await sync({...missing,reloadNeeded:true});
  at+=2000;
  await sync();
  const result=await read(),d=result.diagnostics;
  assert.equal(result.recovery,'');
  assert.deepEqual(d.playerRecovery,{issue:'both',ms:5000,at:120000,samples:2,status:'restored'});
  assert.deepEqual(d.navigation.at(-1),{kind:'dialog',step:'check',lease:'idle',action:'unsafe',at:123000});
  assert.equal(d.lyrics,'exact');
  await post('lyrics',{id:state.id});
  assert.equal((await read()).diagnostics.lyricStats.total,1);
  assert.equal(requests,1);
  assert.doesNotMatch(JSON.stringify(d),/private|fixture|track-one|가상의 노래/);
  await sync({...missing,playerIssue:'snapshot'});
  await sync({...missing,playerIssue:'identity',reconnecting:false,reloadNeeded:true});
  assert.equal((await read()).diagnostics.playerRecovery.status,'attention');
  await sync({state:{...state,id:'other'}});
  assert.equal((await read()).diagnostics.lyrics,undefined);
  await sync({playerIssue:'private'});
  assert.doesNotMatch(JSON.stringify((await read()).diagnostics),/private/);
  await sync(missing);
  await sync({scope:'d'.repeat(64)});
  const changed=await read();
  assert.equal(changed.diagnostics.playerRecovery,undefined);
  assert.equal(changed.diagnostics.lyricStats,undefined);
  assert.equal(changed.diagnostics.lyrics,undefined);
});

test('only the five first-play result codes survive a helper replacement',t=>{
  const dir=mkdtempSync(join(tmpdir(),'edge-results-'));
  t.after(()=>rmSync(dir,{recursive:true,force:true}));
  const first=createRecovery(undefined,Date.now,dir);
  for(const code of ['direct','touch','blocked','direct','private','touch'])first.firstResult(code);
  assert.equal(readFileSync(join(dir,'first-play.json'),'utf8'),'["touch","blocked","direct","blocked","touch"]');
  const second=createRecovery(undefined,Date.now,dir);
  assert.deepEqual(second.firstPlay,first.firstPlay);
  assert.deepEqual(second.events,[]);
});

test('a restored dedicated fullscreen popup keeps a return control, never grabs focus or touches a different tab',async()=>{
  const listeners={},calls=[],actions=[];
  const hook=name=>({addListener:f=>{listeners[name]=f;}});
  const owner={id:10,win:42},tab={windowId:42,id:10,active:true,incognito:false,url:'https://music.youtube.com/watch'};
  let role=owner,tabs=[tab],doc='doc',ticket,fail=false;
  const win={id:42,state:'fullscreen',type:'popup',incognito:false};
  const chrome={runtime:{id:'extension',onMessage:hook('back'),getManifest:()=>({version:'test'})},
    windows:{get:async id=>{assert.equal(id,42);return win;},onBoundsChanged:hook('bounds'),
      update:async(id,delta)=>{actions.push([id,JSON.stringify(delta)]);if(!fail)Object.assign(win,delta);return win;}},
    tabs:{get:async()=>tab,query:async()=>tabs,onActivated:hook('activate'),onDetached:hook('detach'),onRemoved:hook('remove')}};
  let at=100;
  const ctx={chrome,crypto,Date:{now:()=>at},setInterval:()=>0,clearInterval:()=>{}};
  runInNewContext(readFileSync(new URL('./extension/edge.js',import.meta.url),'utf8'),ctx);
  const api=ctx.edgeDisplay({restore:()=>role,musicOrigin:'https://music.youtube.com',
    sleep:n=>{if(n===35){at+=n;return Promise.resolve();}return new Promise(()=>{});},
    exchange:()=>new Promise(()=>{}),tell:async(id,m)=>{
      calls.push(m.type);assert.equal(id,10);
      if(m.type==='surfaceStart'){assert.equal(m.returnOnly,true);ticket=m.ticket;}
      return {doc,live:true};
    }});
  const back=async(sender=tab)=>{
    listeners.back({type:'surfaceBack',ticket},{id:'extension',frameId:0,tab:sender},()=>{});
    await new Promise(resolve=>setImmediate(resolve));
  };
  for(let i=0;i<20;i++){
    win.state='fullscreen';await api.audit();await api.audit();
    assert.equal(api.snapshot().phase,'returnOnly');
    await back({...tab,id:11});assert.equal(actions.length,i);
    await back();assert.equal(api.snapshot().lastReturn,'recovered');
    assert.equal(win.state,'minimized');assert.equal(api.snapshot().phase,'idle');
  }
  assert.equal(calls.filter(s=>s==='surfaceStart').length,20);
  assert.equal(actions.length,20);
  assert.ok(actions.every(([id,args])=>id===42 && args==='{"state":"minimized"}'));
  win.state='fullscreen';fail=true;await api.audit();await back();
  assert.equal(api.snapshot().lastReturn,'unconfirmed');
  assert.equal(api.snapshot().phase,'returnOnly');
  fail=false;doc='changed';await back();assert.equal(actions.length,21);
  tabs=[tab,{id:11}];await api.audit();assert.equal(api.snapshot().phase,'idle');
  tabs=[tab];win.type='normal';await api.audit();assert.equal(api.snapshot().phase,'idle');
  win.type='popup';role=null;await api.audit();assert.equal(api.snapshot().phase,'idle');
  assert.equal(actions.length,21);
});

test('sleep uses the bridge clock, pauses once even on repeats, and never toggles playback',()=>{
  let now=10000;
  const timer=createSleep(()=>now);
  for (const minutes of [15,30,60]) {
    assert.ok(timer.set(minutes,state));
    now+=minutes*60000-1;
    assert.equal(timer.sample(state),undefined);
    now++;
    assert.equal(timer.sample(state),state.id);
    timer.sample({...state,playing:false});
    assert.equal(timer.view(),undefined);
  }
  assert.ok(timer.set('end',state));
  assert.equal(timer.sample({...state,duration:0,position:0}),undefined);
  assert.ok(timer.view());
  assert.equal(timer.sample({...state,position:191}),state.id);
  timer.set('end',{...state,position:190});
  assert.equal(timer.sample({...state,id:'other',position:.3}),'other');
  timer.set('end',state);
  assert.equal(timer.sample({...state,id:'manual-skip'}),undefined);
  assert.equal(timer.view(),undefined);
  assert.equal(timer.set(2,state),false);
  timer.set(30,state); timer.set('cancel');
  assert.equal(timer.view(),undefined);
});

test('first play records only the five latest outcomes associated with actual commands',async t=>{
  const post=await start(t);
  const sync=ack=>post('sync',{session:'firstplay',library:true,version:'1.9.2',touchRequired:true,ack,
    state:{...state,playing:false,capabilities:['playPause']}},playerKey).then(r=>r.json());
  let waiting=sync();
  const results=['direct','touch','untrusted title','touch','direct','touch','blocked'];
  for(const result of results){
    const request=post('command',{action:'playPause',id:state.id});
    const {command}=await waiting;
    assert.ok(command.touch);
    waiting=sync({nonce:command.nonce,ok:result!=='blocked',firstPlay:result});
    await request;
  }
  const sample=await (await post('state')).json();
  assert.deepEqual(sample.diagnostics.firstPlay,['blocked','touch','direct','touch','blocked']);
  assert.doesNotMatch(JSON.stringify(sample.diagnostics),/untrusted title|track-one/);
  await waiting;
});

test('page checks expose only counts, flags and a version and are dropped on disconnect',async t=>{
  const post=await start(t);
  const sync=page=>post('sync',{library:true,session:'monitor',state,page},playerKey);
  const inspect=async()=>((await (await post('state')).json()).diagnostics.page);
  await sync({contentVersion:'1.9.2',playerBar:true,progressBar:true,slider:true,ariaValueMax:true,
    play:1,next:-5,guidePlaylists:2,queueRows:'fixture',queueFallback:'private',legacyRemnants:true,
    visible:'yes',title:'sensitive title',url:'https://example.invalid',account:'sensitive account'});
  const result=await inspect();
  assert.deepEqual(result,{contentVersion:'1.9.2',playerBar:true,progressBar:true,slider:true,ariaValueMax:true,
    play:1,previous:0,next:0,guideEntries:0,guidePlaylists:2,libraryPlaylists:0,libraryRead:false,libraryPartial:false,
    queueRows:0,queueFallback:false,queueVisible:0,queueShown:0,queueUpcoming:0,queueNextShown:0,hasBeenActive:false,isActive:false,
    visible:false,legacyRemnants:true,legacyRemoved:false});
  await sync({contentVersion:'sensitive title'});
  assert.equal(await inspect(),undefined);
  await sync({contentVersion:'1.9.2'});
  assert.ok(await inspect());
  await post('gone',{session:'monitor'},playerKey);
  assert.equal(await inspect(),undefined);
});

test('inherited reads use the previous verified scope but never authorize edits, likes or unknown stages',async t=>{
  const post=await start(t),scope='d'.repeat(64),session='one';
  const sync=options=>post('sync',{scope,session,scoped:true,library:true,playlists:true,discover:true,
    playerGuard:true,operations:true,playlistGuard:true,editGate:true,state,...options},playerKey);
  const json=async response=>(await response).json();
  await sync({readOnly:true});
  const view=await json(post('state'));
  assert.ok(view.readOnly && view.checking);
  for(const method of ['library','operations']){
    assert.equal((await json(post(method,{scope,action:'create',name:'private',confirm:true,songs:[]}))).error,'retired');
  }
  assert.equal((await post('command',{action:'like',id:state.id})).status,409);
  assert.equal((await post('operation-ready',{scope,session,nonce:'fake'},playerKey)).status,410);
  const ask=post('library',{scope,action:'find',name:'private query'});
  const task=await json(sync({readOnly:true}));
  assert.equal(task.library.action,'find');
  await post('library-result',{session,nonce:task.library.nonce,items:[{id:'S-abc123DEF45',title:'fixture',kind:'song'}]},playerKey);
  assert.equal((await json(ask)).items[0].title,'fixture');
  await sync({reloadNeeded:true});
  assert.equal((await json(post('library',{scope,action:'find',name:'example'}))).error,'reload');
  await sync({});
  assert.equal((await post('library',{scope,action:'create',name:'private',confirm:true})).status,410);
  const diagnostics=(await json(post('state'))).diagnostics;
  assert.equal(diagnostics.createStage,undefined);
  assert.doesNotMatch(JSON.stringify(diagnostics),/private|fixture|query/);
});

test('uncertain identity blocks collection edits, allows exact likes and reads, and keeps timed sleep',async t=>{
  const post=await start(t);
  const scope='d'.repeat(64);
  const sync=checking=>post('sync',{session:'one',scope,scoped:true,discover:true,checking,library:true,playlists:true,state},playerKey);
  await sync(false);
  const read=async()=> (await post('state')).json();
  assert.ok((await (await post('sleep',{value:30,scope,id:state.id})).json()).ok);
  const until=(await read()).sleep.until;
  assert.ok(until>Date.now());
  await sync(true);
  assert.equal((await read()).sleep.until,until);
  assert.equal((await read()).checking,true);
  for (const input of [{action:'add',confirm:true,current:'abcdefghijk',album:'PLabcdefghijk'},{action:'unkeep',album:'MPREb0011',confirm:true},
    {action:'queueLast',source:'search',song:'x'},{action:'dislike',current:'abcdefghijk'}])
    assert.equal((await (await post('library',{scope,...input})).json()).error,['add','unkeep'].includes(input.action)?'retired':'checking');
  assert.equal((await post('library',{action:'unkeep',scope,album:'MPREb0011'})).status,410);
  assert.equal((await post('library',{action:'find',name:' ',scope})).status,400);
  assert.equal((await post('command',{action:'like',id:'another-song'})).status,409);
  const like = post('command',{action:'like',id:state.id});
  const {command} = await (await sync(true)).json();
  assert.equal(command.action,'like');
  const ack = post('sync',{session:'one',scope,scoped:true,discover:true,checking:true,library:true,playlists:true,state,
    ack:{nonce:command.nonce,ok:true}},playerKey);
  assert.ok((await (await like).json()).ok);
  const history = post('library',{scope,action:'history'});
  const {library} = await (await ack).json();
  assert.equal(library.action,'history');
  await post('library-result',{session:'one',nonce:library.nonce,history:['곡']},playerKey);
  assert.deepEqual(await (await history).json(),{history:['곡']});
  assert.equal((await post('gone',{session:'one'})).status,403);
  assert.equal((await post('gone',{session:'stale'},playerKey)).status,409);
  await post('gone',{session:'one'},playerKey);
  const result=await read();
  assert.equal(result.noTab,true);assert.equal(result.state,null);
  assert.equal(result.sleep.until,until);assert.equal(result.library,false);
});
test('first playlist view supplies offline covers until recommendations arrive, scoped by account',async t=>{
  const post=await start(t),session='fixture',scope='c'.repeat(64);
  const sync=account=>post('sync',{session,scope:account,scoped:true,discover:true,surface:true,library:true,playlists:true,state},playerKey);
  const covers=async()=> (await (await post('state')).json()).covers;
  const read=async(action,id)=>{
    const waiting=sync(scope);
    const request=post('library',{action,scope});
    const {library}=await (await waiting).json();
    assert.equal(library.action,action);
    await post('library-result',{session,nonce:library.nonce,items:[{id,title:'예시',artist:'가수'}]},playerKey);
    assert.equal((await request).status,200);
    await post('gone',{session},playerKey);
    return covers();
  };
  const first=await read('lists','PLexample001');
  assert.deepEqual(first.items,[{id:'PLexample001',title:'예시',art:''}]);
  const recent=await read('home','PLexample002');
  assert.equal(recent.items[0].id,'PLexample002');
  assert.deepEqual(await read('lists','PLexample003'),recent);
  await sync('d'.repeat(64));
  await post('gone',{session},playerKey);
  assert.equal(await covers(),undefined);
});
test('timed sleep follows the account across worker restarts, page changes, disconnects and late reconnection',async t=>{
  let clock=Date.now();
  const post=await start(t,undefined,undefined,()=>clock);
  const first='e'.repeat(64),second='f'.repeat(64);
  const temp='temp-11111111-2222-3333-4444-555555555555';
  let session='old';
  const observe=(scope,s=state)=>post('sync',{session,scope,scoped:true,discover:true,library:true,playlists:true,state:s},playerKey);
  const snapshot=async()=> (await post('state')).json();
  const set=async scope=>{
    const result=await (await post('sleep',{value:60,scope,id:state.id})).json();
    assert.ok(result.ok);
    return result.sleep.until;
  };
  await observe(first);
  const until=await set(first);
  clock+=9000;
  session='new';
  await observe(temp);
  await observe(temp.replace('1111','2222'));
  await observe(first,null);
  assert.equal((await snapshot()).sleep.until,until);
  clock=until+119999;
  assert.equal((await snapshot()).library,false);
  assert.equal((await (await observe(first)).json()).pause,state.id);
  await observe(first,{...state,playing:false});
  assert.equal((await snapshot()).sleepNotice.reason,'paused');
  await set(first);
  await observe(temp);
  await observe(second);
  assert.equal((await snapshot()).sleepNotice.reason,'account');
  assert.ok(!(await snapshot()).sleep);
  clock=await set(second)+120001;
  assert.ok(!(await snapshot()).sleep);
  assert.equal((await snapshot()).sleepNotice.reason,'expired');
  assert.equal((await (await observe(second)).json()).pause,undefined);
  await set(second);
  await observe('out',null);
  assert.equal((await snapshot()).sleepNotice.reason,'logout');
});
test('one widget press grants a single ordered, authenticated display lease', async t => {
  const sent=[];
  const display=createSurface({connect:()=>({ready:Promise.resolve('ok'),send:async name=>{sent.push(name);return 'ok';},close(){}})});
  const post=await start(t,undefined,undefined,Date.now,display);
  for(const route of ['open-music','surface']){
    for(const input of [{url:'https://unrelated.invalid/'},{view:'music',command:'calc'},{view:'music',args:[]},
      {view:'playlist',album:'PLabc&v=123'}, {view:'search',query:'a\nb'},[],null]){
      assert.equal((await post(route,input)).status,400);
    }
    assert.equal((await post(route,{},playerKey)).status,403);
    assert.equal((await post(route,{},widgetKey,{Origin:'http://unrelated.invalid'})).status,403);
  }
  for(const route of ['edge-next','edge-window'])assert.equal((await post(route)).status,403);
  assert.deepEqual(sent,[]);
  const session=crypto.randomUUID();
  assert.equal((await (await post('edge-next',{session,version:'1.6.2'},playerKey)).json()).error,'old');
  const waiting=post('edge-next',{session,version:'1.9.2'},playerKey);
  const job=post('surface',{view:'music'});
  const {ticket,marker,route}=await (await waiting).json();
  assert.ok(ticket && marker && ticket!==marker);
  assert.deepEqual(route,{view:'music'});
  assert.equal((await (await post('surface',{view:'music'})).json()).error,'busy');
  const step=async (step,other)=> (await post('edge-window',{session,ticket,step,...other},playerKey)).json();
  assert.equal((await step('show')).error,'closed');
  assert.equal((await step('bind',{ticket:marker})).error,'closed');
  assert.equal((await step('bind',{session:crypto.randomUUID()})).error,'closed');
  assert.equal((await step('bind')).error,'closed');
  for(const action of ['accept','bind','prepare','check','show','beat','hide'])assert.ok((await step(action)).ok);
  assert.deepEqual(await (await job).json(),{ok:true});
  assert.equal((await step('beat')).error,'closed');
  assert.deepEqual(sent,['probe','bind '+marker,'prepare','check','show','beat','hide']);
  const implementation=readFileSync(new URL('./launcher.mjs',import.meta.url),'utf8');
  assert.ok(implementation.includes("spawn(file, ['--no-startup-window'], { shell: false"));
});

test('lost display poll, simultaneous return, mixed tabs and canceled presses cannot consume the next open',async t=>{
  const back=Promise.withResolvers(), sent=[];
  const display=createSurface({connect:()=>({ready:Promise.resolve('ok'),send:async command=>{
    sent.push(command);return command==='hide'?back.promise:'ok';
  },close(){}})});
  t.after(()=>display.close());
  const session=crypto.randomUUID(),route={view:'music'};
  const poll=new AbortController();
  const dead=display.next(session,null,poll.signal);
  poll.abort();
  assert.deepEqual(await dead,{});
  const press=display.request(route);
  const item=await display.next(session);
  const step=(ticket,step)=>display.signal({session,ticket,step});
  for(const s of ['accept','bind','prepare','check','show'])assert.ok((await step(item.ticket,s)).ok);
  assert.ok((await press).ok);
  const hiding=step(item.ticket,'hide');
  assert.equal((await display.request(route)).error,'returning');
  back.resolve('ok');
  assert.ok((await hiding).ok);
  const second=display.request(route);
  const reuse=await display.next(session);
  assert.ok(reuse.reuse);
  assert.ok((await step(reuse.ticket,'accept')).ok);
  await step(reuse.ticket,'detach');
  assert.equal((await second).error,'tabs');
  const cancel=new AbortController();
  const request=display.request(route,cancel.signal);
  const third=await display.next(session);
  assert.ok(!third.reuse);
  cancel.abort();
  assert.equal((await request).error,'closed');
  assert.equal((await step(third.ticket,'accept')).error,'closed');
  assert.equal(sent.filter(command=>command==='show').length,1);
});
test('a dropped offer expires as a worker failure without an automatic second window',async t=>{
  const sent=[];
  const display=createSurface({connect:()=>({ready:Promise.resolve('ok'),send:async name=>{sent.push(name);return 'ok';},close(){}})});
  t.after(()=>display.close());
  const session=crypto.randomUUID();
  const request=display.request({view:'music'});
  const {ticket}=await display.next(session);
  assert.equal((await request).error,'worker');
  assert.equal((await display.signal({session,ticket,step:'accept'})).error,'closed');
  assert.deepEqual(sent,['probe']);
});
test('playlist display requires a strict ID and only accepts an optional rendered title, with the current worker',async t=>{
  const routes=[];
  const display={connected:()=>true,displayed:()=>false,close(){},lost(){},
    request:async route=>{routes.push(route);return {ok:true};}};
  const post=await start(t,undefined,undefined,Date.now,display);
  const request={view:'playlist',album:'PLfixture001',title:'노래 & "[여름]" #1'};
  const sync=version=>post('sync',{session:'display-test',library:true,version,state},playerKey);
  for(const patch of [{album:'PLabcdefgh&list=other'},{album:'PLabcdefgh?id=1'},{album:'PLabc'},
    {album:['PLexample001']},{title:{}},{title:'x'.repeat(241)},{title:'  '},{title:'t\nX'},
    {url:'file:///x'},{query:'x'},{args:['test']},{view:'lists'},{view:'music'}]){
    assert.equal((await post('surface',{...request,...patch})).status,400);
  }
  await sync('1.6.0');
  assert.equal((await (await post('surface',request)).json()).error,'old');
  assert.deepEqual(routes,[]);
  await sync('1.6.1');
  assert.equal((await (await post('surface',request)).json()).error,'old');
  await post('sync',{session:'display-test',library:true,version:'1.6.2',state,playerGuard:true,audibleReload:true},playerKey);
  const blocked=await (await post('state')).json();
  assert.ok(blocked.audibleReload && blocked.reloadNeeded && !blocked.state);
  for(const [route,data] of [['surface',request],['open-music',{}],['library',{action:'focus'}]])
    assert.equal((await (await post(route,data)).json()).error,'audibleReload');
  assert.deepEqual(routes,[]);
  await sync('1.6.2');
  assert.equal((await (await post('surface',request)).json()).error,'old');
  await sync('1.6.4');
  assert.equal((await (await post('surface',request)).json()).error,'old');
  await sync('1.9.2');
  assert.ok((await (await post('surface',request)).json()).ok);
  assert.ok((await (await post('surface',{view:'playlist',album:'LM'})).json()).ok);
  assert.deepEqual(routes,[request,{view:'playlist',album:'LM'}]);
  await post('sync',{session:'display-test',library:true,version:'1.9.2',playerGuard:true,reloadNeeded:true},playerKey);
  assert.ok((await (await post('surface',request)).json()).ok);
  assert.deepEqual(routes.at(-1),{view:'music'},'do not navigate a blocked tab');
});

test('active player blocks another launch, account change clears scoped profiles and unfinished reads', async t => {
  const post = await start(t, undefined, () => { throw Error('should not open'); });
  const scope = 'c'.repeat(64);
  const sync = id => post('sync', { session:'scope', library:true, playlists:true, scoped:true,
    version:'1.3.0', scope:id }, playerKey).then(r => r.json());
  const poll = sync(scope);
  for (let i=0; i<30 && !(await (await post('state')).json()).scope; i++) {
    await new Promise(resolve => setTimeout(resolve, 10));
  }
  assert.equal((await (await post('open-music')).json()).reused,true);
  const get = data => post('profiles',data).then(r=>r.json());
  assert.equal((await get({action:'list'})).error,'account');
  assert.ok((await get({action:'save',scope,id:'PLexample123456',version:'',pinned:true,photo:''})).items.length);
  const pending = post('library',{action:'lists',scope}).then(r=>r.json());
  assert.equal((await poll).library.action,'lists');
  const change = sync('out');
  assert.equal((await pending).error,'account');
  assert.equal((await get({action:'list',scope})).error,'account');
  assert.equal((await (await post('library',{action:'albums',scope})).json()).error,'login');
  await change;
});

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
  assert.equal((await post('lyrics', { id: state.id })).status,403);
  assert.equal(calls,0);
  await post('profiles',{action:'preferences',allowLyrics:true});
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

test('previous and next serialize rapid taps and bind each one to the new song', async t => {
  const post = await start(t);
  const track = id => ({ ...state, id, capabilities: ['previous', 'next', 'like'] });
  const sync = (id, ack) => post('sync', { session: 'one', state: track(id), library: true, ack }, playerKey).then(r => r.json());
  const ack = cmd => ({ ok: true, nonce: cmd.nonce });
  const tap = (id, action) => post('command', { id, action }).then(r => r.json());
  let poll = sync('original');
  for (let i = 0; i < 30 && !(await (await post('state')).json()).state; i++) {
    await new Promise(resolve => setTimeout(resolve, 10));
  }
  const first = tap('original', 'next');
  const a = (await poll).command;
  assert.equal(a.id, 'original');
  await new Promise(resolve => setTimeout(resolve, 200));
  const second = tap('original', 'previous');
  await new Promise(resolve => setTimeout(resolve, 25));
  poll = sync('original', ack(a));
  assert.ok((await first).ok);
  assert.deepEqual(await poll, {});
  const b = (await sync('track-2')).command;
  assert.equal(b.action, 'previous');
  assert.equal(b.id, 'track-2');
  assert.notEqual(a.nonce, b.nonce);
  poll = sync('track-3', ack(b));
  assert.ok((await second).ok);
  assert.equal((await tap('track-2', 'like')).error, 'stale');
  await new Promise(resolve => setTimeout(resolve, 700));
  await poll;
  poll = sync('track-3');
  const third = tap('track-2', 'next');
  const c = (await poll).command;
  assert.equal(c.id, 'track-3');
  assert.equal(c.action, 'next');
  assert.deepEqual(await sync('track-4', ack(c)), {});
  assert.ok((await third).ok);
});

test('queue selection needs one dispatch, the requested recording and playing state, never just a click',async t=>{
  const post=await start(t);
  const item={id:'abcdefghijk',title:'같은 제목',artist:'가상 가수'};
  const source={...state,id:'original001',queue:[item,{...item,id:'blocked0001',disabled:true}],capabilities:['queue']};
  const sync=(song,ack)=>post('sync',{session:'queue',library:true,state:song,ack},playerKey).then(r=>r.json());
  const send=value=>post('command',{action:'queue',id:source.id,value});
  const first=sync(source);
  const sample=await (await post('state')).json();
  assert.equal(sample.state.queue[1].disabled,true);
  assert.equal((await send('blocked0001')).status,400);
  assert.equal((await send('stale000001')).status,400);
  let finished=false;
  const result=send(item.id).then(r=>{finished=true;return r.json();});
  const {command}=await first;
  const target={...source,...item,history:[{...item,current:true}],queue:[]};
  assert.deepEqual(await sync(source,{nonce:command.nonce,ok:true}),{});
  assert.equal(finished,false);
  assert.deepEqual(await sync({...target,id:'wrong000001'}),{});
  assert.deepEqual(await sync({...target,playing:false}),{});
  assert.equal(finished,false);
  const last=sync(target);
  assert.deepEqual(await result,{ok:true});
  const report=(await (await post('state')).json()).diagnostics;
  assert.equal(report.queue,'ok');
  assert.equal(report.queueRecent.length,1);
  assert.equal(report.queueRecent[0].direction,'upcoming');
  assert.equal(report.queueRecent[0].result,'ok');
  assert.doesNotMatch(JSON.stringify(report),/같은 제목|abcdefghijk/);
  assert.deepEqual(await last,{});
});

test('repeated songs require the selected occurrence and a restarted clock, not equal labels',async t=>{
  const post=await start(t);
  const repeated=id=>({id:'row-private-'+id,artist:state.artist,title:state.title,duration:state.duration,repeated:true});
  const first=repeated(1),middle=repeated(2),last=repeated(3);
  const sync=(song,ack,scope='a'.repeat(64))=>post('sync',{session:'repeat',library:true,scoped:true,scope,state:song,ack},playerKey).then(r=>r.json());
  const initial={...state,position:87,history:[first,middle,{...last,current:true}],queue:[]};
  const waiting=sync(initial);
  await post('state');
  let done=false;
  const result=post('command',{action:'queue',id:state.id,value:first.id}).then(r=>{done=true;return r.json();});
  const {command}=await waiting;
  const at=(row,position)=>({...initial,position,history:[{...row,current:true}]});
  await sync(at(middle,0),{nonce:command.nonce,ok:true});
  await sync(at(first,88));
  await sync({...at(first,0),timingPending:true});
  await sync({...at(first,0),playing:false});
  assert.equal(done,false);
  const final=sync(at(first,.3));
  assert.deepEqual(await result,{ok:true});
  const read=async()=>(await (await post('state')).json()).diagnostics;
  const log=(await read()).queueRecent;
  assert.equal(log.length,1);
  assert.deepEqual(Object.keys(log[0]).sort(),['at','direction','ms','repeated','result']);
  assert.equal(log[0].direction,'past');
  assert.equal(log[0].repeated,true);
  assert.equal(log[0].result,'ok');
  assert.doesNotMatch(JSON.stringify(log),/private|가상|테스트/);
  await final;
  await sync(state,undefined,'b'.repeat(64));
  assert.deepEqual((await read()).queueRecent,[]);
  assert.equal((await read()).queueProof,undefined);
});

test('post-click redraw needs the exact slot, ordered context, a playing match and an advancing restart',async t=>{
  const post=await start(t);
  const item={id:'row-chosen',artist:state.artist,title:state.title,duration:191,repeated:true};
  const other={...item,id:'row-neighbor'};
  const anchor=n=>({...item,id:'row-'+n,title:'Private anchor '+n,repeated:false});
  const rows=[anchor(0),item,other,anchor(3),anchor(4),anchor(5)];
  const view=(index,all,extra={})=>({...state,position:.1,queueTotal:all.length,upcomingTotal:all.length-index-1,
    history:all.slice(0,index+1).map((r,i)=>({...r,current:i===index})),queue:all.slice(index+1),...extra});
  const initial=view(4,rows,{title:rows[4].title,id:'old',position:78});
  const sync=(s,ack)=>post('sync',{session:'redraw',library:true,state:s,ack},playerKey).then(r=>r.json());
  const waiting=sync(initial);
  await post('state');
  let done=false;
  const result=post('command',{action:'queue',id:initial.id,value:item.id}).then(r=>{done=true;return r.json();});
  const {command}=await waiting;
  const copy=rows.map((r,i)=>({...r,id:'row-redrawn-'+i}));
  const wrongOrder=copy.slice();[wrongOrder[3],wrongOrder[5]]=[copy[5],copy[3]];
  let ack={nonce:command.nonce,ok:true};
  for(const s of [view(2,copy),view(2,copy,{position:.35}),view(1,wrongOrder),view(1,wrongOrder,{position:.42}),
    view(1,[copy[0],copy[1],item,...copy.slice(3)]),view(1,copy,{queueTotal:8}),
    view(1,copy,{artist:'other'}),view(1,copy,{duration:165}),view(1,copy,{position:70}),
    view(1,copy,{timingPending:true}),view(1,copy,{playing:false}),view(1,copy),view(1,copy)]){
    assert.deepEqual(await sync(s,ack),{});
    ack=undefined;
    assert.equal(done,false);
  }
  const last=sync(view(1,copy,{position:.55}));
  assert.deepEqual(await result,{ok:true});
  const d=(await (await post('state')).json()).diagnostics;
  assert.equal(d.queueProof,'sequence');
  assert.deepEqual(d.queueRecent.map(r=>[r.result,r.proof]),[['ok','sequence']]);
  assert.doesNotMatch(JSON.stringify(d),/row-|anchor|가상/);
  await last;
});

test('LM accepts reading and playback only', async t => {
  const post = await start(t);
  for (const action of ['rename','remove','add','delete','top','bottom','manage']) {
    assert.equal((await post('library', { action, album: 'LM', name: 'new', confirm: true, song: 's' })).status, 410);
  }
  assert.equal((await post('library', { action: 'cover', album: 'LM' })).status, 400);
  for (const action of ['play','tracks']) {
    assert.equal((await (await post('library', { action, album: 'LM', song: 's' })).json()).error, 'offline');
  }
});

test('no widget version can enqueue hidden writes, even when the old worker advertises support',async t=>{
  const post=await start(t);
  const scope='c'.repeat(64);
  await post('sync',{scope,session:'old',version:'1.5.5',library:true,operations:true,playlistGuard:true,editGate:true,state},playerKey);
  for(const action of ['add','create','rename','delete','remove','top','bottom','keep','unkeep','manage']){
    const body={action,scope,album:'PLexample123456',confirm:true,song:'track-one',name:'example'};
    for(const path of ['library','operations'])assert.equal((await post(path,body)).status,410);
    for(const path of ['operation-ready','operation-result'])assert.equal((await post(path,body,playerKey)).status,410);
  }
  assert.equal((await (await post('state')).json()).operations,false);
  assert.equal((await (await post('surface',{view:'music'})).json()).error,'old');
});

test('local profiles survive restarts, reject URLs and use version checks', t => {
  const dir = mkdtempSync(join(tmpdir(), 'edge-profile-'));
  t.after(() => rmSync(dir, { recursive: true, force: true }));
  const profiles = createProfiles(dir);
  assert.equal(profiles({ action: 'preferences' }).allowLyrics, false);
  profiles({ action: 'preferences', allowLyrics: true, recent: 'PLexample123456' });
  assert.deepEqual(createProfiles(dir)({ action: 'preferences' }), { allowLyrics: true, recent: 'PLexample123456' });
  profiles({ action: 'preferences', allowLyrics: false });
  assert.equal(createProfiles(dir)({ action: 'preferences' }).allowLyrics, false);
  const save = { action: 'save', id: 'PLexample123456', pinned: true, photo: '', version: '' };
  for (const photo of ['https://example.invalid', 'data:image/svg+xml,<svg>', 'x'.repeat(150000)]) {
    assert.equal(profiles({ ...save, photo }).error, 'invalid');
  }
  assert.equal(profiles({ ...save, id: '../bad' }).error, 'invalid');
  const { items } = profiles({ ...save, title: 'No music metadata here' });
  assert.equal(items[0].pinned, true);
  assert.equal(items[0].photo, undefined);
  assert.equal(profiles(save).error, 'conflict');
  const fresh = createProfiles(dir);
  const row = fresh({ action: 'get', id: save.id });
  assert.equal(row.pinned, true);
  assert.ok(!readFileSync(join(dir, 'profiles.json'), 'utf8').includes('No music metadata'));
  assert.deepEqual(fresh({ ...save, version: row.version, pinned: false }).items, []);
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

test('the previous worker may read but cannot use the first-button editor',async t=>{
  const post=await start(t),scope='e'.repeat(64);
  const waiting=post('sync',{session:'old',scope,scoped:true,library:true,playlists:true,version:'1.5.2',
    discover:true,editGate:true,operations:true,playerGuard:true,state},playerKey);
  const read=post('library',{action:'lists',scope});
  const {library}=await (await waiting).json();
  assert.equal(library.action,'lists');
  await post('library-result',{session:'old',nonce:library.nonce,items:[]},playerKey);
  assert.ok((await (await read).json()).items);
  const data={scope,action:'add',album:'PLsample00001',song:'r1',source:'search',confirm:true};
  for(const path of ['operations','library'])assert.equal((await (await post(path,data)).json()).error,'retired');
  assert.equal((await (await post('library',{...data,action:'queueNext'})).json()).error,'update');
});


test('lyrics 1.7 matches duet names and credit edits with a hard four-call budget',async()=>{
  const song={title:'모르시나요(PROD.로코베리)',artist:'이영현 및 박민혜',duration:192,album:'예시 음반'};
  const sample={trackName:song.title,artistName:song.artist,duration:192,syncedLyrics:'[00:01]일치'};
  const check=async(track,answers,expected,paths)=>{
    const urls=[];
    const result=await lookup(track,async(url,{signal})=>{
      assert.ok(signal instanceof AbortSignal);
      const u=new URL(url);
      urls.push(u);
      const next=answers[urls.length-1];
      return next===404 ? new Response('',{status:404}):Response.json(next??[]);
    });
    assert.equal(result.lines[0]?.text||result.plain,expected);
    assert.equal(urls.length,paths.length);
    assert.ok(urls.length<=4);
    assert.deepEqual(urls.map(u=>u.pathname.split('/').pop()),paths);
    return urls;
  };
  const get=await check(song,[sample],'일치',['get']);
  assert.equal(get[0].searchParams.get('album_name'),song.album);
  assert.equal(get[0].searchParams.get('duration'),'192');
  await check(song,[404,[sample]],'일치',['get','search']);
  await check(song,[404,[{...sample,duration:195}]],'일치',['get','search']);
  await check(song,[404,[{...sample,duration:195.5}]],'일치',['get','search','search','search']);
  for (const separator of [' 및 ', ', ', ' & ', ' x ', ' feat. ']) {
    const source={...song,title:'모르시나요',artist:'이영현'+separator+'박민혜'};
    const urls=await check(source,[404,[],[{...sample,trackName:source.title,artistName:'이영현',duration:195}]],
      '일치',['get','search','search']);
    assert.equal(urls.at(-1).searchParams.get('artist_name'),'이영현');
  }
  const clean={...sample,artistName:'이영현',trackName:'모르시나요'};
  const urls=await check(song,[404,[],[clean]],'일치',['get','search','search']);
  assert.equal(urls[2].searchParams.get('track_name'),clean.trackName);
  assert.equal(urls[2].searchParams.get('artist_name'),'이영현');
  const q=await check({...song,title:'[MV] 모르시나요 (feat. 박민혜)'},[404,[],[],[clean]],'일치',['get','search','search','search']);
  assert.equal(q[3].searchParams.get('track_name'),'모르시나요');
  assert.equal(q[3].searchParams.has('artist_name'),false);
  for(const wrong of [{duration:195.1},{duration:0},{duration:undefined},{trackName:'전혀 다른 노래'}]){
    const miss={...clean,...wrong};
    await check(song,[404,[miss],[miss],[miss]],'',['get','search','search','search']);
  }
  await check({...song,duration:0},[[clean]],'',['search']);
  await check({...song,duration:0},[[sample]],'일치',['search']);
  await check({...song,album:''},[[],[],[],[clean]],'일치',['search','search','search','search']);
});

test('Korean title only fallback is last, within two seconds and reports a route without track metadata',async t=>{
  const song={...state,title:'밤편지',artist:'아이유',album:'가상 앨범',duration:192};
  const row={trackName:song.title,artistName:'IU',plainLyrics:'가상 응답',duration:192};
  const answers=async (final,expected,method)=>{
    let calls=0,route;
    const result=await lookup(song,async url=>{
      calls++;
      const params=new URL(url).searchParams;
      if(calls===4){
        assert.deepEqual([...params],[['track_name',song.title]]);
        return Response.json(final);
      }
      // Even a title and length match with IU is invalid before this step.
      return Response.json(calls===1?{...row,plainLyrics:'오류'}:[{...row,plainLyrics:'오류'}]);
    },undefined,value=>{route=value;});
    assert.equal(calls,4);assert.equal(route,method);
    assert.equal(result.plain,expected);
  };
  await answers([row],'가상 응답','titleOnly');
  await answers([{...row,duration:194}],'가상 응답','titleOnly');
  for(const duration of [197,194.01,0,null])await answers([{...row,duration}],'','missing');
  await answers([{...row,trackName:'밤편지 (Live)'}],'','missing');
  await answers([{...row,duration:190,syncedLyrics:'[00:00]먼 곡'},{...row,duration:192.4}],'가상 응답','titleOnly');
  const post=await start(t,(track,_,signal,report)=>lookup(track,async url=>{
    const params=new URL(url).searchParams;
    return Response.json(params.size===1 && params.has('track_name')?[row]:[]);
  },signal,report));
  await post('sync',{session:'lyrics',state:song,page:{contentVersion:'1.9.2',play:1,title:'PRIVATE',url:'PRIVATE',account:'PRIVATE',next:'PRIVATE'}},playerKey);
  await post('profiles',{action:'preferences',allowLyrics:true});
  for(let n=0;n<2;n++){
    assert.equal((await (await post('lyrics',{id:song.id})).json()).plain,'가상 응답');
    const d=(await (await post('state')).json()).diagnostics;
    assert.equal(d.lyrics,'titleOnly');assert.equal(d.page.play,1);
    assert.doesNotMatch(JSON.stringify(d),/밤편지|아이유|PRIVATE|IU/);
  }
  await post('profiles',{action:'preferences',allowLyrics:false});
  assert.ok(!(await (await post('state')).json()).diagnostics.lyrics);
});

// These are only catalogue labels supplied by the reviewer. The lyrics,
// requests and responses are synthetic and never leave this process.
const night={title:'밤편지',artist:'아이유',duration:259,album:'가상 음반',id:'not-for-catalogue'};
const nightRow={trackName:'Through the Night (밤편지)',artistName:'IU',duration:254,syncedLyrics:'[00:03]첫 줄\n[00:08]둘째 줄'};
async function fixtureLyrics(song, response) {
  const calls=[],routes=[];
  let deadline;
  const result=await lookup(song,async(url,options)=>{
    const {origin,pathname,searchParams:params}=new URL(url);
    assert.equal(origin,'https://lrclib.net');
    assert.ok(['/api/get','/api/search'].includes(pathname));
    assert.ok([...params.keys()].every(k=>['track_name','artist_name','album_name','duration','q'].includes(k)));
    assert.doesNotMatch(url,/not-for-catalogue/);
    assert.equal(options.redirect,'error');
    deadline??=options.signal;
    assert.equal(options.signal,deadline);
    calls.push(params);
    return Response.json(response(params,pathname));
  },undefined,r=>routes.push(r));
  assert.ok(calls.length<=4);
  assert.equal(routes.length,1);
  return {result,route:routes[0],calls};
}

test('Korean video edits choose one artist, remove all timing and label the alternate recording',async()=>{
  const rows=[{...nightRow,duration:253,plainLyrics:'253초 판'},nightRow,
    {...nightRow,artistName:'IU (아이유)',duration:283,plainLyrics:'283초 판'}];
  for(const [duration,plain,artist] of [[259,'첫 줄\n둘째 줄','IU'],[274,'283초 판','IU (아이유)']]){
    const {result,route,calls}=await fixtureLyrics({...night,duration},p=>
      p.size===1 && p.get('track_name')==='밤편지'?rows:[]);
    assert.equal(calls.length,4);
    assert.equal(route,'aliasPlain');
    assert.deepEqual(result,{lines:[],plain,catalog:{title:nightRow.trackName,artist}});
  }
  const day={...night,title:'좋은 날',duration:256};
  const other=['이승환','멜로망스'].map(artistName=>({...nightRow,trackName:day.title,artistName,duration:256}));
  const record={...nightRow,trackName:'Good day (좋은 날)',duration:236};
  const {result,route,calls}=await fixtureLyrics(day,p=>p.get('track_name')==='(좋은 날)'?[record]:other);
  assert.equal(calls.length,4);
  assert.equal(route,'aliasPlain');
  assert.deepEqual(result,{lines:[],plain:'첫 줄\n둘째 줄',catalog:{title:record.trackName,artist:'IU'}});
  assert.equal((await fixtureLyrics(day,()=>other)).route,'missing');
});

test('aliases match both ways, require complete labels and never synchronize uncertain durations',async()=>{
  const row={...nightRow,artistName:'IU (아이유)',duration:262};
  for(const [song,candidate] of [
    [night,row],[night,{...nightRow,duration:259}],
    [{...night,title:'Through the Night (밤편지)',artist:'IU (아이유)'},{...row,trackName:'밤편지',artistName:'아이유'}],
    [{...night,title:'Through the Night'},row],
    [{...night,title:'[MV] 밤편지 (PROD.예시)'},{...row,trackName:'Through the Night （밤 편지）'}],
    [night,{...row,trackName:'밤편지'}]
  ]){
    const {result,route}=await fixtureLyrics(song,p=>p.has('artist_name')?[]:[candidate]);
    assert.equal(route,'alias');
    assert.equal(result.lines[1].at,8);
    assert.equal(result.catalog,undefined);
  }
  for(const [song,candidate] of [
    [night,{...row,duration:262.01}],[night,{...row,duration:null}],
    [{...night,duration:0},row],[night,{...row,trackName:'밤편지',artistName:'아이유',duration:290}]
  ]){
    const {result,route}=await fixtureLyrics(song,()=>[candidate]);
    assert.equal(route,'aliasPlain');assert.deepEqual(result.lines,[]);assert.ok(result.plain);
  }
  const improved=await fixtureLyrics(night,p=>p.has('artist_name')?[nightRow]:[row]);
  assert.equal(improved.route,'alias');
  assert.ok(improved.result.lines.length);
});

test('no cross-artist guessing, version qualifiers, partial titles or ambiguous aliases',async()=>{
  const row={...nightRow,duration:259};
  const cases=[
    [night,[{...row,artistName:'이승환'}]],
    [{...night,artist:'아이유 및 A'},[{...row,artistName:'아이유 및 B'}]],
    [night,[{...row,trackName:'밤편지',artistName:'아이유'},{...row,artistName:'Someone Else'}]],
    [night,[{...row,artistName:'IU (이승환)'}]],
    [{...night,artist:'IU'},[{...row,artistName:'Someone Else'}]],
    [night,[{...row,trackName:'Through the Night (나의 밤편지)'}]],
    [night,[{...row,trackName:'밤편지 (Inst.)',artistName:'아이유'}]],
    [night,[{...row,trackName:'밤편지 (Live)'}]],
    [{...night,title:'밤편지 (Live)'},[row]],
    [{...night,title:'Live'},[{...row,trackName:'다른 곡 (Live)'}]],
    [night,[{...row,instrumental:true}]],
    [night,[{...row,duration:undefined}]],
    [night,[row,{...row,artistName:'Other Band',duration:260}]],
    [night,[{...row,trackName:'밤편지'},{...row,trackName:'밤편지',artistName:'Other Band'}]]
  ];
  for(const [song,rows] of cases){
    const {result,route}=await fixtureLyrics(song,()=>rows);
    assert.equal(route,'missing',JSON.stringify([song.title,rows.map(r=>r.artistName)]));
    assert.deepEqual(result,{lines:[],plain:''});
  }
  const split=await fixtureLyrics(night,p=>p.get('track_name')==='밤편지'?[row]:[{...row,artistName:'Other Band'}]);
  assert.equal(split.route,'missing');
});

test('the Korean catalogue query uses an attested artist spelling without relaxing the match',async()=>{
  const day={...night,title:'좋은 날',duration:256};
  const row={...nightRow,artistName:'IU',trackName:'Good day (좋은 날)',duration:236};
  const find=async candidate=>fixtureLyrics(day,p=>
    p.get('track_name')==='(좋은 날)' && p.get('artist_name')==='IU'?[candidate]:[]);
  const hit=await find(row);
  assert.equal(hit.route,'aliasPlain');assert.equal(hit.calls.length,4);
  assert.ok(hit.result.plain);assert.deepEqual(hit.result.lines,[]);
  assert.equal((await find({...row,artistName:'이승환'})).route,'missing');
  assert.equal((await find({...row,trackName:'Different'})).route,'missing');
});

test('one stable video can change language without dropping a hit or launching a second search chain',async t=>{
  let time=20000;
  const calls=[];
  const post=await start(t,(song,_,signal,report,budget)=>lookup(song,async url=>{
    const args=new URL(url).searchParams;
    assert.ok([...args.keys()].every(k=>['track_name','artist_name','album_name','duration','q'].includes(k)));
    assert.doesNotMatch(url,/fixture|track-one/);
    const title=args.get('track_name');calls.push(title);
    const korean=title==='오늘도 빛나는 너에게',english=title==='Successful';
    return Response.json(korean || english?[{trackName:title,artistName:korean?'이영현':'Artist',
      duration:283,syncedLyrics:'[00:02]테스트'}]:[]);
  },signal,report,budget),undefined,()=>time);
  const english={title:'To You My Light',artist:'Lee Young Hyun 및 PARK MIN HYE'};
  const korean={title:'오늘도 빛나는 너에게',artist:'이영현 및 박민혜'};
  const get=async(id,labels,seconds=283,scope='c',localized=true)=>{
    await post('sync',{session:'labels',scoped:true,library:true,scope:scope.repeat(64),
      state:{...state,...labels,id,duration:seconds,hasVideo:true,localized}},playerKey);
    return (await post('lyrics',{id})).json();
  };
  const id='fixture0001';
  await get(id,english);assert.equal(calls.length,0);
  assert.equal((await (await post('profiles',{action:'preferences',scope:'c'.repeat(64),allowLyrics:true})).json()).allowLyrics,true);
  assert.equal((await get(id,english)).lines.length,0);
  assert.equal(calls.length,3);
  time+=40000;
  assert.equal((await get(id,korean)).lines[0].at,2);
  assert.equal(calls.length,4);assert.equal(calls.at(-1),korean.title);
  const diagnostics=(await (await post('state')).json()).diagnostics;
  assert.equal(diagnostics.lyrics,'localized');assert.doesNotMatch(JSON.stringify(diagnostics),/Young|이영현|빛나는/);
  const second='fixture0002';
  const matching={title:'Successful',artist:'Artist'};
  assert.equal((await get(second,matching)).lines.length,1);
  const before=calls.length;
  time+=10000;
  const translated={title:'한글 표기',artist:'예시 가수'};
  assert.equal((await get(second,translated)).lines.length,1);
  assert.equal(calls.length,before);
  assert.equal((await get(second,translated,220)).lines.length,0);
  assert.equal((await get('fixture0003',translated)).lines.length,0);
  assert.equal((await get('fixture0004',matching)).lines.length,1);
  time+=10000;
  assert.equal((await get('fixture0004',translated,283,'c',false)).lines.length,0);
  assert.equal((await get(second,translated,283,'d')).lines,undefined);
});

test('a late lyrics panel can use only a verified prior label of this continuous video, with no background lookups',async t=>{
  let time=100000;
  const requests=[];
  const post=await start(t,(song,_,signal,report,budget)=>lookup(song,async url=>{
    const p=new URL(url).searchParams;
    assert.ok([...p.keys()].every(k=>['q','track_name','artist_name','album_name','duration'].includes(k)));
    assert.doesNotMatch(url,/fixture|private|attacker/);
    requests.push(p);
    return Response.json(p.get('q')==='Example Original'?
      [{trackName:'EXAMPLE ORIGINAL',artistName:'Example Artist',duration:228,syncedLyrics:'[00:04]fixture'}]:[]);
  },signal,report,budget),undefined,()=>time);
  const english={title:'Example Original',artist:'Example Artist'};
  const korean={title:'시험 원곡',artist:'가상 가수',localized:true};
  const sync=(id,labels,scope='c',checking=false)=>post('sync',{session:'live',scoped:true,library:true,
    scope:scope.repeat(64),checking,state:{...state,id,hasVideo:true,duration:228,...labels}},playerKey);
  const permit=async(allowLyrics,scope='c')=>{
    const preferences=await post('profiles',{action:'preferences',scope:scope.repeat(64),allowLyrics});
    assert.equal((await preferences.json()).allowLyrics,allowLyrics);
  };
  const read=async id=>(await post('lyrics',{id,alternate:{title:'attacker',artist:'attacker'}})).json();
  const diagnostics=async()=>(await (await post('state')).json()).diagnostics;
  const one='fixture0100';
  await sync(one,english);
  assert.equal((await post('lyrics',{id:one})).status,403);
  await permit(true);
  time+=3000;
  await sync(one,korean);
  assert.equal((await read(one)).lines.length,0,'no pre-consent metadata');
  const before=requests.length;
  await sync('fixture0101',korean);
  await sync(one,english);
  time+=3000;
  await sync(one,korean);
  assert.equal(requests.length,before,'observing labels never starts a lookup');
  const recovered=await read(one);
  assert.equal(recovered.lines[0]?.at,4,'new confirmed labels can repair a prior cached miss');
  const after=requests.length;
  assert.ok(after-before<=4);
  assert.equal(requests.at(-1).get('q'),english.title);
  assert.equal((await diagnostics()).lyrics,'observed');
  assert.doesNotMatch(JSON.stringify(await diagnostics()),/Example|가상|원곡|fixture|attacker/);
  assert.deepEqual(await read(one),recovered);
  assert.equal(requests.length,after);
  let number=110;
  for(const [elapsed,old,current,checking] of [
    [3000,{}, {localized:false}],[1000,{},{}],[5500,{},{}],[3000,{hasVideo:false},{}],
    [3000,{duration:220},{}],[3000,{}, {duration:0}],[3000,{}, {},true],
    [3000,{title:'Example Original (Live)'},{}],[3000,{artist:'Example Artist, Guest'},{}],
    [3000,{}, {title:'시험 원곡 Part.2'}],[3000,{id:'fixture9999'},{}]
  ]){
    const id='fixture0'+number++;
    const count=requests.length;
    await sync(id,{...english,...old},'c',checking);
    time+=elapsed;
    await sync(id,{...korean,...current});
    assert.equal((await read(id)).lines.length,0);
    assert.ok(requests.length-count<=4);
    assert.ok(!requests.slice(count).some(p=>p.get('q')===english.title));
  }
  const last='fixture0200';
  await sync(last,english);
  time+=3000;await sync(last,korean);
  await permit(false);await permit(true);
  assert.equal((await read(last)).lines.length,0);
  await sync('fixture0201',english);
  time+=3000;await sync('fixture0201',korean,'d');await permit(true,'d');
  assert.equal((await read('fixture0201')).lines.length,0);
  assert.equal(requests.filter(p=>p.get('q')===english.title).length,1);
});

test('Korean credits and edition years are metadata, not alternate song names',async()=>{
  const duet={...night,title:'오늘도 빛나는 너에게',artist:'이영현 및 박민혜',duration:283};
  const record={trackName:duet.title,artistName:'이영현, 박민혜',duration:283,syncedLyrics:'[00:02]예시'};
  for(const separator of [', ',' & ',' x ',' 및 ']){
    const hit=await fixtureLyrics(duet,()=>[{...record,artistName:'이영현'+separator+'박민혜'}]);
    assert.equal(hit.result.lines[0].at,2);
  }
  assert.equal((await fixtureLyrics(duet,()=>[{...record,artistName:'이영현 & 다른 가수'}])).route,'missing');
  const star={...night,title:'밤 하늘의 별을(2020)',artist:'경서',duration:218};
  const item={...record,trackName:'밤하늘의 별을',artistName:'경서',duration:219};
  const find=row=>fixtureLyrics(star,p=>p.get('track_name')==='밤 하늘의 별을' && p.get('artist_name')==='경서'?[row]:[]);
  const hit=await find(item);
  assert.equal(hit.route,'stripped');assert.equal(hit.result.lines.length,1);
  assert.ok(!hit.calls.some(p=>p.get('track_name')==='2020'));
  for(const trackName of ['다른 곡 (2020)','밤하늘의 별을 (2019)','밤하늘의 별을 (MR)','밤하늘의 별을 (Live)']){
    assert.equal((await fixtureLyrics(star,()=>[{...item,trackName}])).route,'missing');
  }
  assert.equal((await fixtureLyrics({...star,title:'밤하늘의 별을 (MR)'},()=>[item])).route,'missing');
});

test('a provisional lyric miss and the final duration share four requests',async t=>{
  const calls=[];
  const normal={...state,id:'fixture0002',title:'그녀를 사랑해줘요',artist:'하동균',album:'',duration:0};
  const post=await start(t,(song,_,signal,report,budget)=>lookup(song,async url=>{
    const args=new URL(url).searchParams;calls.push(args);
    assert.ok([...args.keys()].every(k=>['track_name','artist_name','album_name','duration','q'].includes(k)));
    return Response.json(args.size===1 && args.get('track_name')===normal.title?
      [{trackName:normal.title,artistName:normal.artist,duration:231,syncedLyrics:'[00:04]예시'}]:[]);
  },signal,report,budget));
  const read=async()=>await (await post('lyrics',{id:normal.id})).json();
  await post('sync',{session:'clock',state:normal},playerKey);
  await post('profiles',{action:'preferences',allowLyrics:true});
  assert.equal((await read()).plain,'');
  assert.equal(calls.length,1);
  await post('sync',{session:'clock',state:{...normal,duration:231,album:'예시 앨범'}},playerKey);
  assert.equal((await read()).lines[0].at,4);
  assert.equal((await read()).lines[0].at,4);
  assert.ok(calls.length<=4);
});

test('lyric lookups use a single eight-second deadline and never continue after cancellation',async t=>{
  const abort=new AbortController();
  let calls=0;
  const timeout=t.mock.method(AbortSignal,'timeout',ms=>{
    assert.equal(ms,8000);
    return abort.signal;
  });
  await assert.rejects(lookup(night,async (url,options)=>{
    assert.equal(options.signal,abort.signal);
    if(++calls===2)abort.abort();
    return Response.json([]);
  }),{name:'AbortError'});
  assert.equal(calls,2);assert.equal(timeout.mock.callCount(),1);
});

test('alias diagnostics and cache keep catalogue labels out of state, and disabled lyrics make no requests',async t=>{
  let calls=0;
  const post=await start(t,(song,_,signal,report)=>lookup(song,async url=>{
    calls++;
    return Response.json(new URL(url).searchParams.size===1?[nightRow]:[]);
  },signal,report));
  for(const [seconds,expected] of [[259,'aliasPlain'],[254,'alias']]){
    const id='fixture-'+seconds;
    await post('sync',{session:'fixture',state:{...state,...night,id,duration:seconds}},playerKey);
    if(!calls){
      assert.equal((await post('lyrics',{id})).status,403);assert.equal(calls,0);
      await post('profiles',{action:'preferences',allowLyrics:true});
    }
    const before=calls;
    const result=await (await post('lyrics',{id})).json();
    assert.equal(!!result.catalog,expected==='aliasPlain');
    assert.deepEqual(await (await post('lyrics',{id})).json(),result);
    assert.equal(calls-before,4);
    const snapshot=await (await post('state')).json();
    assert.equal(snapshot.diagnostics.lyrics,expected);
    assert.doesNotMatch(JSON.stringify(snapshot.diagnostics),/아이유|IU|밤편지|Through|첫 줄/);
    assert.doesNotMatch(JSON.stringify(snapshot),/Through|첫 줄/);
  }
});

test('lyric coverage counts played requests once across labels, retries and pause, then clears on consent or account change',async t=>{
  let now=30000, calls=0, found=false;
  const post=await start(t,(song,_,signal,report,budget)=>{
    if(song.title==='Offline')throw new Error('simulated failure');
    return lookup(song,async url=>{
      calls++;
      if(new URL(url).searchParams.get('q')==='To You My Light')
        return Response.json([{trackName:'To You My Light',artistName:'Lee Young Hyun, Park Min Hye',duration:282,syncedLyrics:'[00:01]test'}]);
      return Response.json(found?[{trackName:song.title,artistName:song.artist,duration:song.duration,plainLyrics:'test'}]:[]);
    },signal,report,budget);
  },undefined,()=>now);
  const diag=async()=> (await (await post('state')).json()).diagnostics;
  const sync=(song,account='c')=>post('sync',{session:'stats',library:true,scoped:true,scope:account.repeat(64),
    state:{...state,album:'',duration:283,localized:true,hasVideo:true,...song}},playerKey);
  const consent=async allowLyrics=>{
    const response=await post('profiles',{action:'preferences',scope:'c'.repeat(64),allowLyrics});
    assert.equal((await response.json()).allowLyrics,allowLyrics);
  };
  const english={id:'fixture0001',artist:'Lee Young Hyun 및 PARK MIN HYE',title:'To You My Light'};
  const korean={id:english.id,artist:'이영현 및 박민혜',title:'오늘도 빛나는 너에게'};
  await sync({...english,playing:false});
  await consent(true);
  const get=(song,retry=false)=>post('lyrics',{id:song.id,retry});
  assert.equal((await get(english)).status,200);
  assert.equal((await diag()).lyricStats,undefined);
  const before=calls;
  await sync(english);await get(english);
  now+=40000;
  await sync(korean);await get(korean);
  assert.equal(calls,before);
  assert.equal((await diag()).lyrics,'localized');
  const first={total:1,timed:1,plain:0,missing:0,error:0};
  assert.deepEqual((await diag()).lyricStats,first);
  const another={...korean,id:'fixture0002'};
  await sync(another);await get(another);
  const d=await diag();
  assert.equal(d.lyrics,'bilingual');
  assert.deepEqual(d.lyricStats,{...first,total:2,timed:2});
  assert.doesNotMatch(JSON.stringify(d),/빛나는|fixture|이영현|Young|Light/);
  await sync(state);await get(state);
  assert.deepEqual((await diag()).lyricStats,{...first,total:3,timed:2,missing:1});
  found=true;
  await get(state,true);
  assert.deepEqual((await diag()).lyricStats,{...first,total:3,timed:2,plain:1});
  const error={title:'Offline',id:'fixture0003'};
  await sync(error);assert.equal((await get(error)).status,502);
  assert.deepEqual((await diag()).lyricStats,{...first,total:4,timed:2,plain:1,error:1});
  await consent(false);assert.equal((await diag()).lyricStats,undefined);
  await consent(true);await sync(state);await get(state);
  assert.deepEqual((await diag()).lyricStats,{...first,timed:0,plain:1});
  await sync(state,'d');assert.equal((await diag()).lyricStats,undefined);
});

test('disabled lyrics never fetch, results including misses use a 50-song LRU with consent boundaries', async t=>{
  let calls=0;
  const post=await start(t,async song=>{
    calls++;
    return {lines:[],plain:song.id==='track-1'?'가사':''};
  });
  const pending=[];
  const select=async(index,options={})=>{
    const id='track-'+index;
    pending.push(post('sync',{session:'cache',state:{...state,id,list:'PLexample001',...options}},playerKey));
    for(let step=0;step<100;step++){
      const snapshot=await (await post('state')).json();
      if(snapshot.state?.id===id && snapshot.state.timingPending===!!options.timingPending){
        assert.equal(snapshot.state.list,'PLexample001');
        assert.equal(snapshot.bridgeVersion,'1.9.6');
        return id;
      }
      await new Promise(r=>setTimeout(r,10));
    }
    assert.fail('sample did not arrive');
  };
  const get=async(index,retry=false)=>(await post('lyrics',{id:await select(index),retry})).json();
  const id=await select(0);
  assert.equal((await post('lyrics',{id})).status,403);
  assert.equal(calls,0);
  // This server has in-memory test preferences and no storage directory.
  await post('profiles',{action:'preferences',allowLyrics:true});
  await post('lyrics',{id:await select(1,{timingPending:true})});
  assert.equal(calls,0);
  for(let i=0;i<50;i++)await get(i);
  await get(0);assert.equal((await get(1)).plain,'가사');
  assert.equal(calls,50);
  await get(50);await get(0);await get(2);
  assert.equal(calls,52);
  await get(2,true);
  assert.equal(calls,53);
  assert.deepEqual((await (await post('state')).json()).diagnostics.lyricStats,{total:50,timed:0,plain:1,missing:49,error:0});
  await post('profiles',{action:'preferences',allowLyrics:false});
  assert.equal((await post('lyrics',{id:'track-2'})).status,403);
  assert.equal(calls,53);
  await Promise.all(pending);
});
