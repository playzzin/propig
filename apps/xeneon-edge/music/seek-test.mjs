// Run the real content listener in a new, loopback-only Chromium profile.
// No debugger is attached, so Windows minimization really hides the page.
import assert from 'node:assert/strict';
import {spawn,execFileSync} from 'node:child_process';
import {createServer} from 'node:http';
import {once} from 'node:events';
import {readFileSync,writeFileSync,mkdirSync,mkdtempSync,rmSync} from 'node:fs';
import {join} from 'node:path';
import {tmpdir} from 'node:os';

const previous=process.argv.includes('--previous');
const script=previous?execFileSync('git',['show','acdc7986:apps/xeneon-music/extension/youtube.js'],
  {encoding:'utf8',windowsHide:true}):readFileSync(new URL('./extension/youtube.js',import.meta.url),'utf8');
const root=mkdtempSync(join(tmpdir(),'edge-seek-')),ext=join(root,'fixture');
const done=Promise.withResolvers();
const server=createServer(async(req,res)=>{
  if(req.url==='/report'){
    let data='';
    for await(const chunk of req)data+=chunk;
    res.end();done.resolve(JSON.parse(data));return;
  }
  res.setHeader('Content-Type','text/html');
  res.end('<div id="movie_player"><video></video></div><ytmusic-player-bar><div class="title">A</div>'+
    '<div id="progress-bar"><div id="sliderBar" style="width:1600px;height:8px;margin:15px"></div></div></ytmusic-player-bar>');
});
server.listen(0,'127.0.0.1');await once(server,'listening');
const base='http://127.0.0.1:'+server.address().port;
function fixture(){
  const bar=document.querySelector('#progress-bar'),slider=document.querySelector('#sliderBar');
  let offset,raw,max,mode,events,direct,resets,attempts;
  const replace=()=>{
    const video=document.createElement('video');
    document.querySelector('video').replaceWith(video);
    Object.defineProperties(video,{
      currentTime:{get:()=>raw,set:value=>{
        direct++;
        // MSE has already appended the next song. Jumping off-buffer
        // directly tears down the video even on the very first track.
        if(value<offset+274 || value>offset+316){
          resets++;raw=0;max=NaN;replace();
        }else raw=value;
      }},
      duration:{get:()=>offset+max+30},paused:{value:false},
      buffered:{get:()=>({length:1,start:()=>offset+274,end:()=>offset+316})}
    });
  };
  const reset=options=>{
    mode=options.mode;offset=options.offset;max=297;raw=offset;
    events=[];direct=resets=attempts=0;
    history.replaceState(null,'','/watch?v=aaaaaaaaaaa');
    bar.setAttribute('aria-valuemax',max);bar.setAttribute('aria-valuenow',0);
    slider.style.display=mode==='broken'?'none':'block';
    replace();
  };
  reset({offset:0});
  for(const type of ['mousedown','mouseup','click'])slider.addEventListener(type,event=>{
    const box=slider.getBoundingClientRect();
    if(!event.bubbles || !event.composed || Math.abs(event.clientY-box.top-box.height/2)>1)return;
    events.push(type);
    if(type!=='click')return;
    attempts++;
    if(mode==='ignore' || (mode==='retry' && attempts===1))return;
    if(mode==='switch'){
      history.replaceState(null,'','/watch?v=bbbbbbbbbbb');return;
    }
    const target=Math.round((event.clientX-box.left)*max/box.width);
    const commit=()=>{
      if(mode==='replace' || mode==='reset'){offset=mode==='reset'?-target:0;replace();}
      raw=offset+target;
      bar.setAttribute('aria-valuenow',target);
    };
    if(mode==='reset'){
      bar.removeAttribute('aria-valuenow');
      setTimeout(commit,180);
    }else if(mode==='late')setTimeout(commit,220);
    else commit();
  });
  chrome.runtime.onMessage.addListener((request,sender,reply)=>{
    if(request.type==='reset'){reset(request);reply(true);}
    if(request.type==='advance'){raw=offset+281;bar.setAttribute('aria-valuenow',281);reply(true);}
    if(request.type==='observe')reply({events,direct,resets,attempts,hidden:document.hidden,raw,position:+bar.getAttribute('aria-valuenow')});
  });
}
async function scenario(origin,old){
  const sleep=ms=>new Promise(resolve=>setTimeout(resolve,ms));
  try{
    const win=await chrome.windows.create({type:'popup',url:origin+'/watch?v=aaaaaaaaaaa',width:940,height:570});
    const id=win.tabs[0].id,ask=(type,data={})=>chrome.tabs.sendMessage(id,{type,...data});
    await sleep(750);
    const results=[];
    for(const state of ['normal','minimized']){
      await chrome.windows.update(win.id,{state});
      await sleep(450);
      let cases=[[0,135],[283,100],[580,120],[283,150]];
      if(!old)cases=cases.concat([[283,110,'replace'],[283,120,'reset'],[0,30,'late'],[283,60,'retry'],[0,90,'ignore'],
        [283,30,'switch'],[0,90,'broken']]);
      for(const [offset,value,mode='plain'] of cases){
        await ask('reset',{offset,mode});
        await ask('snapshot');
        await ask('advance');
        const before=await ask('snapshot');
        const result=await ask('command',{action:'seek',id:before.id,value,expires:Date.now()+4200});
        const after=await ask('snapshot');
        results.push({state,offset,value,mode,ok:result.ok,clock:after?.position,duration:after?.duration,...await ask('observe')});
      }
    }
    await fetch(origin+'/report',{method:'POST',body:JSON.stringify({results})});
  }catch(e){await fetch(origin+'/report',{method:'POST',body:JSON.stringify({error:e.message})});}
}
let child,timer;
try{
  mkdirSync(ext);
  const matches=['http://127.0.0.1/*'];
  writeFileSync(join(ext,'manifest.json'),JSON.stringify({manifest_version:3,name:'Edge slider test',version:'1.0',
    host_permissions:matches,background:{service_worker:'scenario.js'},content_scripts:[{matches,js:['fixture.js','youtube.js']}]}));
  writeFileSync(join(ext,'youtube.js'),script);
  writeFileSync(join(ext,'fixture.js'),'('+fixture+')();');
  writeFileSync(join(ext,'scenario.js'),'chrome.runtime.onInstalled.addListener(()=>('+scenario+')('+JSON.stringify(base)+','+previous+'));');
  child=spawn(process.env.EDGE_TEST_CHROMIUM,['--user-data-dir='+join(root,'profile'),'--no-first-run','--disable-background-networking',
    '--no-proxy-server','--host-resolver-rules=MAP * ~NOTFOUND, EXCLUDE 127.0.0.1','--disable-extensions-except='+ext,
    '--load-extension='+ext,'about:blank'],{windowsHide:true,stdio:'ignore'});
  child.once('error',done.reject);
  timer=setTimeout(()=>done.reject(Error('isolated seek test timed out')),32000);
  const {results,error}=await done.promise;
  assert.ok(!error,error);
  for(const item of results){
    const {mode,state,events,attempts,direct,resets,value,ok,clock,duration,position,hidden}=item;
    const describe=JSON.stringify(item);
    if(state==='minimized')assert.equal(hidden,true,describe);
    if(previous){assert.ok(ok && direct===1 && resets===1 && position!==value,describe);continue;}
    assert.equal(resets+direct,0,describe);
    const failure=['switch','ignore','broken'].includes(mode);
    assert.equal(ok,!failure,describe);
    assert.equal(attempts,mode==='broken'?0:['retry','ignore'].includes(mode)?2:1,describe);
    assert.deepEqual(events,Array.from({length:attempts},()=>['mousedown','mouseup','click']).flat(),describe);
    if(!failure)assert.ok(Math.abs(clock-value)<=1.5 && duration===297 && Math.abs(position-value)<=1.5,describe);
  }
  console.log(previous?'1.6.2 reproduced resets':'1.6.5 PASS slider only, no direct writes',results.length,
    'normal + minimized, hidden samples',results.filter(r=>r.hidden).length);
}finally{
  clearTimeout(timer);
  if(child?.pid && child.exitCode===null){const exited=once(child,'exit');child.kill();await exited;}
  server.close();server.closeAllConnections();
  rmSync(root,{recursive:true,force:true,maxRetries:6,retryDelay:250});
}
