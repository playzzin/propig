// Pure worker contracts with a controlled clock. No browser or network is started.
import { readFileSync } from 'node:fs';
import { runInNewContext } from 'node:vm';
import assert from 'node:assert/strict';
import { randomUUID } from 'node:crypto';
const event={addListener(){}};
let now=10;
const safe='a'.repeat(64),other='b'.repeat(64),temp='temp-'+randomUUID();
const sandbox={
  setTimeout, crypto:{randomUUID}, Date:{now:()=>now}, URL,
  chrome:{tabs:{onActivated:event,onRemoved:event},runtime:{onMessage:event,onInstalled:event,onStartup:event}}
};
const source=readFileSync(new URL('./extension/worker.js',import.meta.url),'utf8');
const api=runInNewContext(source+'\n({observeAccount,read:()=>({account,uncertainAt,revision}),verified,libraryPath,mapAlbum,'+
  'list:id=>extra.mappings.get(id),switchAccount,quickPicks,checkPair,bindPlayer,readers,checking,libraryRequest})',sandbox);
await api.observeAccount(1,safe);
const version=api.read().revision;
await api.observeAccount(1,temp);
assert.equal(api.read().account,safe);
assert.equal(await api.verified({id:1},version),false);
now+=1500;
await api.observeAccount(1,safe);
assert.equal(api.read().revision,version);
assert.equal(api.read().uncertainAt,0);
await api.observeAccount(1,temp);
now+=7999;
await api.observeAccount(1,undefined);
assert.equal(api.read().account,safe);
now++;
await api.observeAccount(1,temp);
assert.equal(api.read().account,temp);
await api.observeAccount(1,safe);
await api.observeAccount(1,temp);
await api.observeAccount(1,other);
assert.equal(api.read().account,other);
await api.observeAccount(1,temp);
await api.observeAccount(1,'out');
assert.equal(api.read().account,'out');
await api.observeAccount(1,safe);
await api.observeAccount(2,temp);
assert.equal(api.read().account,temp);
await api.observeAccount(2,safe);
// A stable temporary player is never sufficient to authorize a reader or an edit.
const fixed='temp-'+randomUUID(), changed='temp-'+randomUUID();
let reported=fixed;
sandbox.chrome.tabs.sendMessage=async(_id,payload)=>payload.type==='libraryIdentity'?reported:undefined;
await api.observeAccount(2,fixed);
now+=7999;
await api.observeAccount(2,fixed);
assert.equal(await api.verified({id:2},api.read().revision),false);
now++;
await api.observeAccount(2,fixed);
assert.equal(await api.verified({id:2},api.read().revision),false);
assert.equal(await api.verified({id:3},api.read().revision),false);
assert.equal((await api.libraryRequest({action:'keep',expires:now+4000},{id:2})).error,'retired');
reported=changed;
assert.equal(await api.verified({id:2},api.read().revision),false);
await api.observeAccount(2,changed);
assert.equal(api.checking(),true);
now+=8100;
assert.equal(await api.verified({id:2},api.read().revision),false);
await api.observeAccount(2,'out');
assert.equal(await api.verified({id:2},api.read().revision),false);
await api.observeAccount(2,safe);
const album={id:'MPREabcde'};
api.mapAlbum(album,{rows:[{list:'OLAK5uy_sample1'},{list:'OLAK5uy_sample2'}]});
assert.equal(api.list(album.id),undefined);
api.mapAlbum(album,{rows:[{list:'OLAK5uy_sample1'},{list:'OLAK5uy_sample1'}]});
assert.equal(api.list(album.id),'OLAK5uy_sample1');
await api.observeAccount(2,other);
assert.equal(api.list(album.id),undefined);
for (const invalid of ['https://example.invalid','PLexample&next=1','PLabc12345#play','/watch?list=LM','OLAK5uy/../../']) {
  assert.equal(api.libraryPath(invalid),null);
}
const normal=id=>({id,incognito:false,windowId:77,url:'https://music.youtube.com/',active:id===2,audible:false});
const player=normal(2),reader=normal(3);
api.readers.add(3);
sandbox.chrome.tabs.get=async id=>id===2?player:reader;
let playerId=other,readerId=fixed;
sandbox.chrome.tabs.sendMessage=async id=>id===2?playerId:readerId;
const ctx=api.bindPlayer({...player});
const check=()=>api.checkPair(ctx,3,href=>href===reader.url);
assert.equal(await check(),undefined);
for (const [tab,field,value] of [[reader,'incognito',true],[reader,'windowId',33],[player,'incognito',true],
  [player,'windowId',33],[reader,'active',true],[reader,'audible',true],[reader,'pendingUrl','about:blank']]){
  const previous=tab[field];tab[field]=value;
  assert.equal((await check()).side,tab===reader?'reader':'player');
  tab[field]=previous;
}
for(const [who,error] of [['out','login'],[safe,'account'],[undefined,'checking'],['temp-bad','checking']]){
  readerId=who;
  const issue=await check();
  assert.equal(issue.error,error);assert.equal(issue.side,'reader');
}
readerId=other;assert.equal(await check(),undefined);
for(const id of [undefined,temp,'out',safe]){
  playerId=id;
  assert.equal((await check()).side,'player');
}
playerId=other;
await api.observeAccount(5,other);
assert.equal((await check()).side,'player');
console.log('PASS grace 1.5s / 7.999s / 8s, temp player blocked, hidden temp reader, different window, private mode, tab replacement, absent reply, album mapping');

// Isolate the real worker for tab lifecycle and extension update events.
// No profile or API outside the synthetic tabs is used.
function lifecycle(){
  const handlers={}, tabs=new Map(), reloaded=[], closed=[];
  const on=name=>({addListener:fn=>{handlers[name]=fn;}});
  let next=40;
  const put=(id,change={})=>{
    const tab={...normal(id),status:'complete',info:{scope:safe,document:fixed,hidden:true},...change};
    tabs.set(id,tab);return tab;
  };
  const chrome={
    windows:{get:async id=>({type:id===90?'app':'normal',incognito:false})},
    tabs:{
      onUpdated:on('updated'),onActivated:on('active'),onRemoved:on('removed'),onDetached:on('detached'),
      query:async()=>[...tabs.values()].map(tab=>({...tab})),
      get:async id=>tabs.get(id),
      create:async fields=>put(++next,fields),
      reload:async id=>reloaded.push(id),
      remove:async id=>{closed.push(id);tabs.delete(id);},
      sendMessage:async(id,msg)=>{
        const tab=tabs.get(id);
        if(!tab?.info)throw Error('Detached script');
        if(msg.type==='libraryIdentity')return msg.detail?tab.info:tab.info.scope;
        if(msg.type==='snapshot' && tab.disconnected)throw Error('Missing snapshot listener');
        if(msg.type==='snapshot')return tab.song||null;
      }
    },
    runtime:{id:'test',onMessage:on('message'),onStartup:on('start'),onInstalled:on('installed')}
  };
  const worker=runInNewContext(source+'\n({choosePlayer,chooseForDisplay,routeFor,albumRoute,readSerial,readers,observeAccount,'+
    'libraryRequest,playerProblem,bindPlayer,queued:typeof queuedEdit,runner:typeof serveOperation,state:()=>({account,inherited}),setPreferred:id=>{preferred=id;}})',{...sandbox,chrome});
  return {worker,put,handlers,tabs,reloaded,closed,chrome};
}
{
  const {worker,put,handlers,tabs,reloaded,closed,chrome}=lifecycle();
  assert.doesNotMatch(source,/chrome\.tabs\.reload\(/);
  const base='https://music.youtube.com';
  const accepts=worker.routeFor(base+'/search?q=a%20b%2Bc%26d');
  assert.ok(accepts(base+'/search?extra=1&q=a+b%2Bc%26d&more=1'));
  for(const path of ['/search?q=a+b+c%26d','/search?q=a+b%2Bc%26d&q=d','/searchX?q=a+b%2Bc%26d','/search?query=a+b%2Bc%26d'])
    assert.ok(!accepts(base+path));
  assert.ok(!accepts('https://example.invalid/search?q=a+b%2Bc%26d'));
  const target=base+'/playlist?list=PLabc12345';
  const playlist=worker.routeFor(target);
  assert.ok(playlist(target+'&t=30'));
  for(const href of [target+'x',target+'&list=PLabc12345',base+'/playlist',base+'/watch?list=PLabc12345'])assert.ok(!playlist(href));
  const stale=put(1,{info:null}),live=put(2),audible=put(3,{audible:true,info:null});
  put(4,{incognito:true});put(5,{windowId:90});put(6,{pendingUrl:base+'/search'});
  worker.setPreferred(1);
  live.song={id:'silentSong1',playing:false};
  assert.equal((await worker.choosePlayer([stale,live])).tab.id,2);
  const blocked=await worker.choosePlayer([stale,live,audible]);
  assert.equal(blocked.tab.id,3,'do not replace an unanswered audible player with a paused one');
  assert.equal(blocked.audibleReload,true);
  assert.ok(!blocked.player);
  const inspect=await worker.chooseForDisplay([stale,live,audible]);
  assert.equal(inspect.tab.id,3);
  assert.ok(inspect.inspect && inspect.audibleReload);
  live.song.playing=true;
  assert.equal((await worker.chooseForDisplay([stale,live,audible])).tab.id,2);
  assert.equal((await worker.choosePlayer([stale,live,audible])).tab.id,2);
  live.song.playing=false;
  audible.info=live.info;audible.disconnected=true;
  assert.ok((await worker.choosePlayer([live,audible])).audibleReload);
  audible.disconnected=false;
  const ad=await worker.choosePlayer([live,audible]);
  assert.ok(!ad.audibleReload && ad.tab.id===3 && !ad.player);
  audible.song={id:'playingSong',playing:true};
  assert.equal((await worker.chooseForDisplay([stale,live,audible])).player.state.id,'playingSong');
  audible.info=null;
  assert.equal((await worker.choosePlayer([stale,audible])).info,undefined);
  chrome.tabs.query=async()=>[];
  handlers.installed({reason:'update'});
  await new Promise(done=>setTimeout(done,60));
  assert.deepEqual(reloaded,[]);
  await handlers.start();
  assert.deepEqual(reloaded,[]);
  const previous=put(7,{url:target});
  for(const action of ['redirect','active','audible','playing','detached']){
    const id=await worker.readSerial(async open=>{
      const id=await open(target,77,playlist);
      const page=tabs.get(id);
      page.url=base+'/search?q=other';
      if(action==='active')handlers.active({tabId:id});
      if(action==='audible')handlers.updated(id,{audible:true});
      if(action==='detached')handlers.detached(id);
      if(action==='playing')handlers.message({type:'player',playing:true},{id:'test',frameId:0,tab:page,url:page.url},()=>{});
      return id;
    });
    assert.equal(tabs.has(id),action!=='redirect');
    assert.ok(!worker.readers.has(id));
  }
  assert.equal(closed.length,1);assert.equal(tabs.get(7),previous);
  console.log('PASS decoded route boundaries, zero player reloads, audible blocker, live playback priority, redirect cleanup and retained user/old tabs');
}
{
  const {worker,put}=lifecycle();
  const observe=page=>worker.observeAccount(page.id,page.info.scope,page,page.info);
  const page=put(8), query=async action=>worker.libraryRequest({action,offset:0,expires:now+5000},page);
  await observe(page);
  page.info={document:fixed,scope:fixed,hidden:true};
  await observe(page);
  assert.equal((await query('home')).error,'checking','same document is not a navigation');
  page.info={document:changed,scope:changed,hidden:true};
  now+=10000;await observe(page);
  assert.equal((await query('home')).items[0].id,'LM');
  for(const action of ['delete','create','rename','add','remove','keep','unkeep','dislike','queueLast','forget'])
    assert.equal((await query(action)).error,['dislike','queueLast','forget'].includes(action)?'checking':'retired');
  page.active=true;
  await observe(page);
  assert.equal((await query('home')).items[0].id,'LM','active tab in hidden window');
  page.info.hidden=false;
  assert.equal((await query('home')).error,'checking','visible before next observation');
  await observe(page);
  assert.ok(!worker.state().inherited);
  assert.equal((await query('home')).error,'checking');
  page.info={document:fixed,scope:safe,hidden:false};
  await observe(page);
  page.info={document:changed,scope:changed,hidden:true};
  await observe(page);
  const fresh=lifecycle();
  const restarted=fresh.put(8,{info:page.info});
  await fresh.worker.observeAccount(8,changed,restarted,restarted.info);
  assert.equal(fresh.worker.state().account,changed);
  assert.ok(!fresh.worker.state().inherited);
  page.info={document:changed,scope:other,hidden:true};await observe(page);
  assert.equal(worker.state().account,other);assert.ok(!worker.state().inherited);
  page.info={document:temp,scope:temp,hidden:true};await observe(page);
  assert.ok(worker.state().inherited);
  page.info.scope='out';await observe(page);
  assert.equal(worker.state().account,'out');assert.ok(!worker.state().inherited);
  page.info={document:changed,scope:safe,hidden:true};await observe(page);
  const another=put(9,{info:{document:temp,scope:temp,hidden:true}});
  await observe(another);assert.equal(worker.state().account,temp);assert.ok(!worker.state().inherited);
  console.log('PASS new hidden document reads only, same document, other tab, sign-out, identity change and cold worker boundaries');
}
{
  const {worker,put,closed}=lifecycle();
  const page=put(5,{active:true});
  await worker.observeAccount(5,page.info.scope,page,page.info);
  assert.equal(worker.queued,'undefined');
  assert.equal(worker.runner,'undefined');
  for(const action of ['add','create','delete','rename','remove','keep','unkeep','manage','top','bottom'])
    assert.equal((await worker.libraryRequest({action,expires:now+2000},page)).error,'retired');
  assert.equal(closed.length,0);
  console.log('PASS no hidden editor entry point even for a known account');
}
