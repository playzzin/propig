// Real, isolated Node processes. Port, keys, user folder, playback and exit
// sentinel are local to this test. No production process management is used.
import assert from 'node:assert/strict';
import {createRequire} from 'node:module';
import {createServer} from 'node:net';
import {once} from 'node:events';
import {spawn} from 'node:child_process';
import {randomBytes,randomUUID} from 'node:crypto';
import {mkdtempSync,readFileSync,writeFileSync,rmSync,renameSync,readdirSync} from 'node:fs';
import {join} from 'node:path';
import {fileURLToPath} from 'node:url';
import {tmpdir} from 'node:os';
import {setTimeout as wait} from 'node:timers/promises';
const {chromium}=createRequire(import.meta.url)('playwright-core');
const root=mkdtempSync(join(tmpdir(),'edge-handoff-')),file=join(root,'bridge.mjs');
const source=fileURLToPath(new URL('.',import.meta.url));
const key=()=>randomBytes(32).toString('hex');
const keys={playerKey:key(),widgetKey:key()};
const portFinder=createServer();
portFinder.listen(0,'127.0.0.1');await once(portFinder,'listening');
const {port}=portFinder.address();
await new Promise(done=>portFinder.close(done));
const raw=f=>readFileSync(join(source,f),'utf8');
writeFileSync(join(root,'pair.json'),JSON.stringify(keys));
const service=raw('bridge-service.mjs').replace('port=17832','port='+port);
for(const name of readdirSync(source).filter(x=>x.endsWith('.mjs') && !x.includes('test') && x!=='bridge.mjs'))
  writeFileSync(join(root,name),name==='bridge-service.mjs'?service:raw(name));
const fixture=raw('bridge.mjs').replace('  try{\n    await runInstalled',`  const fs=await import('node:fs');
  const heartbeat=setInterval(()=>{if(fs.existsSync('done'))process.exit(0);},90);
  heartbeat.unref();
  fs.appendFileSync('runs',serviceVersion+' '+process.pid+'\\n');
  process.on('exit',()=>fs.appendFileSync('exits',String(process.pid)+'\\n'));
  try{
    await runInstalled`);
assert.ok(fixture.includes('heartbeat.unref()'));
function publish(version){
  writeFileSync(file+'.next',fixture.replace(/const serviceVersion='[^']+';/,"const serviceVersion='"+version+"';"));
  renameSync(file+'.next',file);
}
const until=async (fn,label,ms=8500)=>{
  const end=Date.now()+ms;
  while(Date.now()<end){if(await fn())return;await wait(70);}
  throw Error('Timed out waiting for '+label);
};
const fetchLocal=(route,data={},credential=keys.widgetKey)=>fetch('http://127.0.0.1:'+port+'/'+route,{
  method:'POST',redirect:'error',headers:{'Content-Type':'application/json','X-Edge-Key':credential},body:JSON.stringify(data),signal:AbortSignal.timeout(2600)});
const post=async(...args)=>{
  const res=await fetchLocal(...args);
  if(!res.ok)throw Error('loopback '+res.status);
  return res.json();
};
const lines=name=>{try{return readFileSync(join(root,name),'utf8').trim().split(/\r?\n/);}catch{return [];}};
let browser,running=true,poll,worker,lastState,held,ack,hold=true;
const samples=[],scope='c'.repeat(64),session=randomUUID();
const gaps=[];
try{
  browser=await chromium.launch({headless:true,executablePath:process.env.EDGE_TEST_CHROMIUM,args:['--mute-audio']});
  const page=await browser.newPage();
  const wave=Buffer.alloc(44+8000*125,128);
  wave.write('RIFF');wave.writeUInt32LE(wave.length-8,4);wave.write('WAVEfmt ',8);
  wave.writeUInt32LE(16,16);wave.writeUInt16LE(1,20);wave.writeUInt16LE(1,22);
  wave.writeUInt32LE(8000,24);wave.writeUInt32LE(8000,28);wave.writeUInt16LE(1,32);
  wave.writeUInt16LE(8,34);wave.write('data',36);wave.writeUInt32LE(wave.length-44,40);
  await page.setContent('<audio src="data:audio/wav;base64,'+wave.toString('base64')+'"></audio><button>play</button>'+
    '<script>const a=document.querySelector("audio");window.stops=0;window.gap=0;let last;'+
    'a.onpause=a.onwaiting=a.onemptied=()=>{if(last)stops++};document.querySelector("button").onclick=()=>a.play();'+
    'a.ontimeupdate=()=>{if(last)gap=Math.max(gap,performance.now()-last);last=performance.now()}</script>');
  await page.click('button');
  publish('1.8.1');
  const original=spawn(process.execPath,[file],{cwd:root,env:{...process.env,LOCALAPPDATA:root},windowsHide:true,stdio:'ignore'});
  await until(()=>post('state').then(s=>s.bridgeVersion==='1.8.1',()=>false),'first listener');
  assert.equal((await fetchLocal('bridge-handoff',{kind:'take',target:'1.8.2',proof:'0'.repeat(64)},keys.playerKey)).status,403);
  let interacting=false;
  const started=performance.now();
  let last=started;
  poll=(async()=>{
    while(running){
      try{
        const s=await post('state');
        if(s.state?.playing){
          const now=performance.now();gaps.push(now-last);last=now;
          samples.push({v:s.bridgeVersion,position:s.state.position,recent:s.preferences.recent,lyrics:s.preferences.allowLyrics});
          lastState=s;
        }
      }catch{ /* A bind gap counts toward the measured interval. */ }
      await wait(55);
    }
  })();
  worker=(async()=>{
    while(running){
      if(held && hold){await wait(35);continue;}
      try{
        const position=await page.evaluate(()=>document.querySelector('audio').currentTime);
        const result=await post('sync',{session,version:'1.8.1',scoped:true,scope,library:true,ack,
          page:{visible:true,isActive:interacting},
          state:{id:'fixture0001',title:'Offline',playing:true,capabilities:['volume'],position,duration:125}},keys.playerKey);
        if(result.command){held=result.command;ack={nonce:held.nonce,ok:true};}
      }catch{await wait(40);}
    }
  })();
  await until(()=>!!lastState,'player heartbeat');
  const recent='PLfixture12345';
  await post('profiles',{action:'preferences',scope,recent});
  await until(()=>lastState?.preferences.recent===recent,'saved preferences');
  const command=post('command',{action:'volume',value:.7,id:'fixture0001'});
  await until(()=>held,'held command');
  publish('1.8.2');
  await wait(1900);
  assert.equal(lines('runs').length,1);
  interacting=true;
  hold=false;assert.ok((await command).ok);
  await until(()=>lastState.diagnostics.screen.hold==='interaction','recent input');
  await wait(2150);
  assert.equal(lines('runs').length,1,'replacement during visible user interaction');
  interacting=false;
  const seen=new Set([original.pid]);
  for(const next of ['1.8.2','1.8.4','1.9.0']){
    if(next!=='1.8.2')publish(next);
    await until(()=>lastState?.bridgeVersion===next,'next '+next);
    assert.equal(lastState.preferences.recent,recent);
    assert.equal(lastState.preferences.allowLyrics,false);
    await until(()=>[...seen].every(pid=>lines('exits').includes(String(pid))),'retired predecessor');
    const pid=Number(lines('runs').at(-1).split(' ')[1]);assert.ok(pid && !seen.has(pid));seen.add(pid);
  }
  assert.deepEqual(JSON.parse(readFileSync(join(root,'pair.json'))),keys);
  assert.equal(lines('runs').length,4);
  assert.ok(samples.at(-1).position>samples[0].position+4);
  assert.ok(Math.max(...gaps)<5000);
  const media=await page.evaluate(()=>({stops,gap:Math.round(gap),playing:!a.paused}));
  assert.ok(media.playing && media.stops===0 && media.gap<1000);
  console.log('PASS 3 authenticated handoffs, command drained, interaction deferred, prior PIDs exited, settings and keys preserved. Max state gap (ms)',Math.ceil(Math.max(...gaps)),media);
  // The successor exits voluntarily between permit and bind. The predecessor
  // must still answer with its own version and the same preferences.
  writeFileSync(join(root,'bridge-service.mjs'),service.replace('const until=Date.now()+1150;', 'throw Error("fixture bind failure");'));
  const oldPosition=lastState.state.position;
  publish('1.9.1');
  await until(()=>lines('runs').length===5 && lines('exits').length===4,'failed successor');
  await until(()=>lastState?.state?.position>oldPosition+3.5 && lastState.bridgeVersion==='1.9.0','rollback',4800);
  assert.equal(lastState.preferences.recent,recent);
  assert.ok(Math.max(...gaps)<5000);
  assert.equal(await page.evaluate(()=>stops),0);
  console.log('PASS failed bind, live predecessor resumed, max gap (ms)',Math.ceil(Math.max(...gaps)));
}finally{
  running=false;
  writeFileSync(join(root,'done'),'');
  await Promise.allSettled([poll,worker]);
  await browser?.close();
  await until(()=>lines('runs').length===lines('exits').length,'private test shutdown',3500);
  rmSync(root,{recursive:true,force:true,maxRetries:5});
}
