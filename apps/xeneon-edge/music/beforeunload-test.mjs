// Reproduce Chrome's real beforeunload policy with an activated synthetic
// Music document. Never attach to the user's browser or answer a dialog.
import {createRequire} from 'node:module';
import {readFileSync} from 'node:fs';
import {execFileSync} from 'node:child_process';
import {setTimeout as wait} from 'node:timers/promises';
import assert from 'node:assert/strict';
const {chromium}=createRequire(import.meta.url)('playwright-core');
const previous=process.argv.includes('--previous');
const script=previous?execFileSync('git',['show','273cee5c:apps/xeneon-music/extension/albums.js'],
  {encoding:'utf8',windowsHide:true}):readFileSync(new URL('./extension/albums.js',import.meta.url),'utf8');
const browser=await chromium.launch({headless:true,executablePath:process.env.EDGE_TEST_CHROMIUM,args:['--mute-audio']});
const wav=Buffer.alloc(44+8000*30,128);
wav.write('RIFF');wav.writeUInt32LE(wav.length-8,4);wav.write('WAVEfmt ',8);wav.writeUInt32LE(16,16);
wav.writeUInt16LE(1,20);wav.writeUInt16LE(1,22);wav.writeUInt32LE(8000,24);wav.writeUInt32LE(8000,28);
wav.writeUInt16LE(1,32);wav.writeUInt16LE(8,34);wav.write('data',36);wav.writeUInt32LE(wav.length-44,40);
try{
  const page=await browser.newPage();
  const dialogs=[];
  page.on('dialog',d=>dialogs.push(d.type()));
  const src='http://127.0.0.1/watch?v=original001';
  await page.route('**/*',r=>r.fulfill({contentType:'text/html; charset=utf-8',body:`
    <button id="play">Play</button><video loop src="data:audio/wav;base64,${wav.toString('base64')}"></video>
    <a id="spa" href="/watch?v=spaMusic001">SPA</a>
    <a href="/watch?v=plainSong01">ordinary link</a>
    <a id="later" href="/watch?v=laterSong01">delayed redirect</a>
    <a href="/watch?v=twiceSong01">first</a><a href="/watch?v=twiceSong01">second</a>
    <ytmusic-player-queue-item><a class="song-title" href="/watch?v=queueSong01">queue</a></ytmusic-player-queue-item>
    <ytmusic-guide-entry-renderer><tp-yt-paper-item><span class="title">My list</span></tp-yt-paper-item></ytmusic-guide-entry-renderer>
    <script>
    const v=document.querySelector('video');
    window.unloads=0;
    document.querySelector('#play').onclick=()=>v.play();
    addEventListener('beforeunload',e=>{if(!v.paused){window.unloads++;e.preventDefault()}});
    document.querySelector('#spa').onclick=e=>{e.preventDefault();history.pushState({},'',e.currentTarget.href)};
    document.querySelector('#later').onclick=e=>{const to=e.currentTarget.href;setTimeout(()=>{location.href=to},110)};
    document.querySelector('.song-title').onclick=e=>{e.preventDefault();history.pushState({},'',e.currentTarget.href)};
    document.querySelector('tp-yt-paper-item').onclick=()=>{
      history.pushState({},'','/playlist?list=PLguide12345');
      const node=document.createElement('ytmusic-playlist-shelf-renderer');
      node.innerHTML='<ytmusic-responsive-list-item-renderer><a href="/watch?v=firstSong01&list=PLguide12345">first</a></ytmusic-responsive-list-item-renderer>';
      document.body.append(node);
      node.querySelector('a').onclick=e=>{e.preventDefault();history.pushState({},'',e.currentTarget.href)};
    };
    </script>`}));
  await page.goto(src);
  await page.evaluate(()=>{
    const handlers=[];
    chrome.runtime={id:'local',onMessage:{addListener:fn=>handlers.push(fn)}};
    window.ask=data=>new Promise(resolve=>{
      for(const fn of handlers)fn(data,{id:'local'},resolve);
    });
  });
  await page.addScriptTag({content:script});
  if(!previous)await page.addScriptTag({content:readFileSync(new URL('./extension/surface.js',import.meta.url),'utf8')});
  await page.locator('#play').click();
  await page.waitForFunction(()=>navigator.userActivation.hasBeenActive && document.querySelector('video').currentTime>.1);
  const navigate=data=>page.evaluate(payload=>ask({type:'albumNavigate',expires:Date.now()+4000,...payload}),data);
  const before=await page.evaluate(()=>ask({type:'libraryIdentity',detail:true}));
  const absent=await navigate({video:'absent00001'});
  await wait(750);
  if(previous){
    assert.deepEqual(dialogs,['beforeunload']);
    console.log('1.6.4 activated playing document triggered beforeunload, dialog left unanswered');
  }else{
    assert.equal(absent.error,'manualPlay');
    for(const video of ['plainSong01','laterSong01','twiceSong01']){
      const response=await Promise.race([navigate({video}),wait(3000).then(()=>({error:'timeout'}))]);
      assert.deepEqual(dialogs,[]);
      assert.equal(response.error,'manualPlay');
      assert.equal(page.url(),src);
    }
    assert.equal((await navigate({video:'spaMusic001'})).ok,true);
    assert.ok(page.url().endsWith('v=spaMusic001'));
    assert.equal((await navigate({video:'queueSong01'})).ok,true);
    assert.ok(page.url().endsWith('v=queueSong01'));
    const list=async id=>navigate({album:id,list:id,direct:true,title:'My list'});
    assert.equal((await list('PLwrong12345')).error,'manualPlay');
    assert.ok(page.url().endsWith('/playlist?list=PLguide12345'));
    assert.equal((await list('PLguide12345')).ok,true);
    assert.ok(page.url().endsWith('/watch?v=firstSong01&list=PLguide12345'));
    const after=await page.evaluate(()=>ask({type:'libraryIdentity',detail:true}));
    assert.equal(before.document,after.document);
    assert.equal(await page.evaluate(()=>window.unloads),0);
    assert.ok(await page.evaluate(()=>!document.querySelector('video').paused && document.querySelector('video').currentTime>1));
    assert.deepEqual(dialogs,[]);
    console.log('PASS no document replacement, SPA, queue, guide and exact list ID, rejected missing, ordinary, delayed, duplicate and wrong list, zero dialogs');
  }
}finally{await browser.close();}
