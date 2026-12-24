// Run from source with a throwaway local host. No production installation,
// pairing, Chrome profile, player, dashboard or actual account is involved.
import assert from 'node:assert/strict';
import {createServer} from 'node:http';
import {once} from 'node:events';
import {createInterface} from 'node:readline';
import {basename,dirname,join,resolve} from 'node:path';
import {homedir,tmpdir} from 'node:os';
import {fileURLToPath} from 'node:url';
import {copyFileSync,cpSync,mkdtempSync,readFileSync,writeFileSync,rmSync,lstatSync} from 'node:fs';
import {execFileSync,spawn} from 'node:child_process';
import {setTimeout as wait} from 'node:timers/promises';

const baseline=process.argv.includes('--baseline');
const from193=process.argv.includes('--from193');
const here=dirname(fileURLToPath(import.meta.url));
const root=mkdtempSync(join(tmpdir(),'edge-view-fixture-'));
const folder=join(root,'html_widgets/com/playzzin/edgemusic');
const executable=join(root,'EdgeMusicFixture.exe');
const sdk=process.env.EDGE_WEBVIEW_SDK || join(homedir(),'.nuget/packages/microsoft.web.webview2/1.0.4370.26');
const song=n=>({title:'TEST-'+n,id:'row-'+n,artist:'Sample',duration:180});
let current=1,offline=false,profile='a',requested,misses=0,completed=0,hidden=0;
const commands=[],stray=[],reports=[];
const currentVersion=JSON.parse(readFileSync(join(here,'widget/manifest.json'),'utf8')).version;
const version=from193?'1.9.3':currentVersion;
const next=from193?currentVersion:version.split('.').map((n,i)=>Number(n)+(i===2?1:0)).join('.');
const later=next.split('.').map((n,i)=>Number(n)+(i===2?1:0)).join('.');
const server=createServer(async(req,res)=>{
  res.setHeader('Access-Control-Allow-Origin','*');
  res.setHeader('Access-Control-Allow-Methods','POST');
  res.setHeader('Access-Control-Allow-Headers','Content-Type, X-Edge-Key');
  res.setHeader('Access-Control-Allow-Private-Network','true');
  if(req.method==='OPTIONS')return res.writeHead(204).end();
  let text='';for await(const line of req)text+=line;
  const data=JSON.parse(text);
  const send=value=>res.writeHead(200,{'Content-Type':'application/json'}).end(JSON.stringify(value));
  if(req.url==='/state'){
    reports.push(data);
    if(offline){misses++;return res.writeHead(503).end();}
    if(data.heartbeat){hidden++;return send({idle:true});}
    const playing=song(current);
    return send({widgetTarget:requested,bridgeVersion:requested||version,library:true,playlists:true,
      state:{...playing,position:current*10,playing:false,sampled:Date.now(),volume:.6,capabilities:['queue','playPause'],
        history:[{...playing,current:true}],queue:[song(current+1)]},
      scope:profile.repeat(64),preferences:{allowLyrics:false},cacheAware:true});
  }
  if(req.url==='/command'){
    commands.push([data.action,data.id,data.value]);
    await wait(800);current++;completed++;
    return send({ok:true});
  }
  if(req.url==='/profiles')return send({items:[]});
  if(req.url==='/library' && ['lists','albums','home','suggest'].includes(data.action)){
    return send({items:[{id:'PLsample00001',title:'LIST-'+profile}],observed:Date.now()});
  }
  stray.push(req.url);
  return send({error:'disabled'});
});
let child;
try{
  const refs=['Core','WinForms'].map(d=>{
    const file='Microsoft.Web.WebView2.'+d+'.dll';
    copyFileSync(join(sdk,'lib/net462',file),join(root,file));
    return '/reference:'+join(root,file);
  });
  copyFileSync(join(sdk,'runtimes/win-x64/native/WebView2Loader.dll'),join(root,'WebView2Loader.dll'));
  execFileSync(join(process.env.SystemRoot,'Microsoft.NET/Framework64/v4.0.30319/csc.exe'),
    ['/nologo','/codepage:65001','/target:exe','/platform:x64','/out:'+executable,'/reference:System.Windows.Forms.dll',
      '/reference:System.Drawing.dll',...refs,join(here,'WebViewFixture.cs')],{windowsHide:true,stdio:'inherit'});
  server.listen(0,'127.0.0.1');await once(server,'listening');
  const port=server.address().port;
  cpSync(join(here,'widget'),folder,{recursive:true});
  const player=join(folder,'player.js');
  const currentFile=readFileSync(player,'utf8');
  const original=baseline||from193?execFileSync('git',['show',(baseline?'6cbcfbcf':'731f5a76')+':apps/xeneon-music/widget/player.js'],{cwd:here,encoding:'utf8'}):currentFile;
  assert.ok(original.includes('__WIDGET_KEY__') && original.includes('127.0.0.1:17832/'));
  function publish(ver){
    const updated=from193 && ver!==version;
    const source=updated?currentFile:original;
    writeFileSync(player,'window.fixtureRevision="'+ver+'";\n'+source.replaceAll('127.0.0.1:17832/','127.0.0.1:'+port+'/')
      .replace("widgetVersion='"+(updated?currentVersion:version)+"'","widgetVersion='"+ver+"'"));
  }
  publish(baseline?'1.9.2':version);
  child=spawn(executable,[String(port)],{cwd:root,windowsHide:true,stdio:['pipe','pipe','inherit']});
  const lines=createInterface({input:child.stdout})[Symbol.asyncIterator]();
  async function read(){
    let timer;
    try{
      const line=await Promise.race([lines.next(),new Promise((_,reject)=>{timer=setTimeout(()=>reject(Error('host timeout')),20000);})]);
      if(line.done || line.value.startsWith('ERROR'))throw Error(line.value||'fixture exited');
      return line.value;
    }finally{clearTimeout(timer);}
  }
  console.log(await read());
  async function run(cmd){
    child.stdin.write(cmd+'\n');
    const answer=await read();
    if(cmd!=='sample'){assert.equal(answer,'OK');return;}
    const [,loads,denied,raw]=answer.match(/^SAMPLE (\d+) (\d+) (.+)$/);
    return {loads:+loads,denied:+denied,...JSON.parse(raw)};
  }
  async function until(check,ms=5500){
    let last;
    const end=Date.now()+ms;
    do{last=await run('sample');if(check(last))return last;await wait(65);}while(Date.now()<end);
    throw Error('fixture timeout '+JSON.stringify({...last,count:reports.length,hidden,misses,commands,stray}));
  }
  const first=await until(v=>v.title==='TEST-1'&&v.track?.includes('TEST-2'));
  assert.equal(first.host,true);assert.equal(first.mode,'xl');assert.equal(first.hidden,false);
  const info=reports.at(-1);
  if(!baseline){
    assert.equal(info.widgetHost,'webview2');assert.equal(info.widgetVersion,version);
    assert.match(info.widgetInstance,/^[0-9a-f]{16}$/);
  }
  await run('list');await until(v=>v.queue==='queue');
  await run('select');await until(v=>v.ready==='true');
  await run('hide');await until(v=>v.hidden);
  await wait(2500);
  assert.equal(completed,1);
  assert.deepEqual(commands,[['queue','row-1','row-2']]);
  console.log('PASS isolated file host, WebView2 touch and hide during an outstanding command, no replay');
  profile='b';current=3;
  if(baseline){
    publish(next);requested=next;
    await run('show');await until(v=>v.title==='TEST-3');await wait(9300);
    assert.equal((await run('sample')).test,'1.9.2');
    assert.equal(hidden,0);assert.ok(!info.widgetHost);
    console.log('REPRO 1.9.2 no host identity, no idle heartbeat, old script retained');
  }else{
    assert.ok(hidden>=1);
    assert.equal((await run('sample')).title,'TEST-1');
    let time=Date.now();
    await run('show');
    let result=await until(v=>v.title==='TEST-3'&&!v.inactive && v.heading?.includes('LIST-b'));
    assert.equal(result.queue,'queue');assert.ok(!result.heading.includes('LIST-a'));
    console.log('PASS show, fresh account, track and queue in',Date.now()-time,'ms');
    await run('hide');await until(v=>v.hidden);
    offline=true;current=4;
    await run('show');await until(()=>misses>=2);
    offline=false;
    result=await until(v=>v.title==='TEST-4'&&!v.inactive);
    assert.equal(result.pos,'0:40');
    assert.equal(commands.length,1);
    console.log('PASS helper offline on resume, automatic recovery without playback');
    // A host can suspend a hidden renderer longer than the bridge's
    // five-second client lifetime. No timer can guarantee a heartbeat.
    await run('hide');await until(v=>v.hidden && v.inactive);
    await run('suspend');
    await wait(400);
    const asleep=reports.length;
    current=6;profile='c';
    await wait(8100);
    assert.equal(reports.length,asleep,'suspended view sent a request');
    time=Date.now();
    await run('resume');
    result=await until(v=>v.title==='TEST-6' && !v.inactive && v.heading?.includes('LIST-c'));
    assert.equal(result.queue,'queue');
    assert.equal(result.pos,'1:00');
    assert.ok(!result.heading.includes('LIST-b'));
    assert.equal(reports.at(-1).widgetVisible,true);
    assert.equal(result.loads,1);
    assert.equal(commands.length,1);
    console.log('PASS native WebView2 suspension >8s, same document, fresh state',Date.now()-time,'ms');
    current=4;
    await until(v=>v.title==='TEST-4');
    for(let i=0;i<6;i++){
      await run('hide');await until(v=>v.hidden&&v.inactive);
      await run('show');await until(v=>!v.hidden&&!v.inactive);
    }
    const startCount=reports.length;
    await wait(2000);
    assert.ok(reports.length-startCount<=4,'parallel polling loops');
    assert.equal(commands.length,1);
    console.log('PASS six rapid hide/show cycles, single poll loop and no repeated gesture');
    await run('status');await until(v=>v.status===false);
    publish(next);requested=next;await wait(8100);
    assert.equal((await run('sample')).loads,1);
    await run('dismiss');await until(v=>v.status===true);
    time=Date.now();
    result=await until(v=>v.test===next&&v.title==='TEST-4',13000);
    assert.equal(result.queue,'queue');
    assert.equal(result.loads,2);assert.equal(result.denied,0);
    assert.notEqual(reports.at(-1).widgetInstance,info.widgetInstance);
    assert.equal(reports.at(-1).widgetVersion,next);
    console.log('PASS deferred same-file update after interaction in',Date.now()-time,'ms, one navigation');
    requested=later;
    await until(v=>v.loads===3&&v.title==='TEST-4',14000);
    await wait(8700);
    assert.equal((await run('sample')).loads,3);
    requested=next;current=5;
    await run('restart');result=await until(v=>v.title==='TEST-5');
    assert.equal(result.test,next);assert.equal(result.denied,0);
    assert.equal(commands.length,1);
    console.log('PASS stale copy reload capped once and new view reconnected without commands');
  }
  assert.deepEqual(stray,[]);
}finally{
  if(child && child.exitCode===null){
    child.stdin.end('close\n');
    await once(child,'exit');
  }
  server.closeAllConnections();server.close();
  assert.ok(dirname(resolve(root))===resolve(tmpdir()) && /^edge-view-fixture-[a-zA-Z0-9]+$/.test(basename(root)) && !lstatSync(root).isSymbolicLink());
  try{rmSync(root,{recursive:true,force:true,maxRetries:6,retryDelay:250});}catch{console.warn('Test profile still releasing files',root);}
}
