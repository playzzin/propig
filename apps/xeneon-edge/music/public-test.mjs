// Opt-in only. Real public pages, a new unsynced profile, muted audio.
// No installed helper, pairing keys, user data or authentication interfaces.
import {createRequire} from 'node:module';
import {readFileSync,writeFileSync,mkdtempSync,mkdirSync,copyFileSync,rmSync} from 'node:fs';
import {tmpdir} from 'node:os';
import {join} from 'node:path';
if(!process.argv.includes('--public'))throw Error('Explicit --public required');
const {chromium}=createRequire(import.meta.url)('playwright-core');
const root=mkdtempSync(join(tmpdir(),'edge-public-')),ext=join(root,'extension');
const manifest=JSON.parse(readFileSync(new URL('extension/manifest.json',import.meta.url),'utf8'));
mkdirSync(ext);
for(const f of manifest.content_scripts[0].js)copyFileSync(new URL((f==='keyboard.js'?'widget/':'extension/')+f,import.meta.url),join(ext,f));
manifest.host_permissions=['https://music.youtube.com/*'];
writeFileSync(join(ext,'manifest.json'),JSON.stringify(manifest));
writeFileSync(join(ext,'worker.js'),"chrome.runtime.onMessage.addListener(()=>{});");
const origin='https://music.youtube.com';
const playlist='PL4fGSI1pDJn7bK3y1Hx-qpHBqfr6cesNs',album='OLAK5uy_nZZjkBu_E4olFSb5Ey-fQ-4a0ZCqJICdQ';
const cases=[['playlist','/playlist?list='+playlist,playlist],['album','/playlist?list='+album,album],['recommendation','/','']];
let browser;
try{
  browser=await chromium.launchPersistentContext(join(root,'profile'),{
    executablePath:process.env.EDGE_TEST_CHROMIUM,headless:false,viewport:{width:2560,height:720},
    args:['--no-first-run','--disable-sync','--mute-audio','--window-position=-2800,-2400','--load-extension='+ext,'--disable-extensions-except='+ext]});
  await browser.route('https://accounts.google.com/**',r=>r.abort());
  const worker=browser.serviceWorkers()[0]||await browser.waitForEvent('serviceworker');
  for(const [category,path,id] of cases){
    const page=await browser.newPage();
    const result={category,attempts:1,music:0,play:0};
    try{
      await page.goto(origin+path,{waitUntil:'domcontentloaded',timeout:24000});
      await page.waitForTimeout(3200);
      const dest=new URL(page.url());
      if(dest.origin!==origin || !await page.locator('ytmusic-app').count()){
        result.blocked=dest.hostname==='www.youtube.com'&&dest.pathname==='/musicpremium'?'musicpremium':'no_music';
        continue;
      }
      result.music++;
      const tab=await worker.evaluate(async url=>(await chrome.tabs.query({url:'https://music.youtube.com/*'})).find(t=>t.url===url)?.id,page.url());
      if(!tab)continue;
      const send=data=>worker.evaluate(({tab,data})=>chrome.tabs.sendMessage(tab,data,{frameId:0}),{tab,data});
      const info=await send({type:'surfaceInfo'});
      result.touch=(await send({type:'libraryIdentity',detail:true}))?.touchRequired;
      await worker.evaluate(tab=>chrome.scripting.executeScript({target:{tabId:tab},files:chrome.runtime.getManifest().content_scripts[0].js}),tab);
      const next=await send({type:'surfaceInfo'});
      result.reconnected=!!next?.doc && next.doc!==info?.doc;
      const video=await page.evaluate(()=>[...document.querySelectorAll('ytmusic-carousel-shelf-renderer a[href*="watch"]')]
        .map(a=>new URL(a.href).searchParams.get('v')).find(v=>/^[\w-]{11}$/.test(v)));
      if(id || video){
        const r=await send({type:'albumNavigate',album:id,list:id,direct:!!id,video:id?undefined:video,expires:Date.now()+4500});
        await page.waitForTimeout(2000);
        const a=await send({type:'snapshot'});
        await page.waitForTimeout(1200);
        const b=await send({type:'snapshot'});
        const same=(await send({type:'surfaceInfo'})).doc===next.doc;
        if(r?.ok && same && b?.playing && a?.id===b.id && b.position>a.position && (id?b.list===id:b.id===video)){
          result.play=1;
          const seek=async s=>!!(await send({type:'command',action:'seek',id:b.id,value:s,expires:Date.now()+3900}))?.ok;
          result.seek=await seek(Math.floor(b.duration*.3));
          if(b.duration>45){
            await seek(b.duration-22);
            await page.waitForTimeout(6000);
            const joined=await page.evaluate(duration=>document.querySelector('video')?.duration>duration+5,b.duration);
            if(joined && (await send({type:'snapshot'}))?.id===b.id)result.joinedSeek=await seek(20);
          }
        }
      }
      // Hypothesis only. Changing the address is never counted as a route.
      if(!result.play && new URL(page.url()).origin===origin){
        const target=id===album?playlist:album;
        result.router=await page.evaluate(async target=>{
          const songs=()=>[...document.querySelectorAll('ytmusic-playlist-shelf-renderer a[href*="watch"]')].map(a=>a.href);
          const old=songs().join();
          history.pushState(null,'','/playlist?list='+target);
          dispatchEvent(new PopStateEvent('popstate',{state:null}));
          await new Promise(r=>setTimeout(r,3500));
          return songs().join()!==old && songs().some(h=>new URL(h).searchParams.get('list')===target);
        },target);
      }
    }catch(e){result.blocked=e.name==='TimeoutError'?'timeout':'unavailable';}
    finally{console.log(JSON.stringify(result));await page.close();}
  }
}finally{
  await browser?.close();
  rmSync(root,{recursive:true,force:true,maxRetries:4,retryDelay:300});
}
