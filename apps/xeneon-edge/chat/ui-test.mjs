// Offline renderer. No actual site, account, dashboard or notification is opened.
import { createRequire } from 'node:module';
const { chromium } = createRequire(import.meta.url)('playwright-core');
import fs from 'node:fs';
import path from 'node:path';
import assert from 'node:assert/strict';
const read=f=>fs.readFileSync(path.join(import.meta.dirname,f),'utf8');
const html=read('Board.html');
const out=path.resolve('output/edge-chat-110');
fs.mkdirSync(out,{recursive:true});
const apps=['kakao','slack','telegram','pickle','muse','duet','dots','grok'].map((id,i)=>({
 id,name:['카카오톡','슬랙','텔레그램','피클','뮤즈','클로드 듀엣','닷츠','그록봇'][i],
 label:i<4?'PC 앱':i===7?'공식 사이트':'웹'
}));
(async()=>{
 const browser=await chromium.launch({executablePath:process.env.EDGE_TEST_CHROMIUM,headless:true});
 try{
   const p=await browser.newPage({viewport:{width:2468,height:720},hasTouch:true,locale:'ko-KR'});
   let bad=[];p.on('pageerror',e=>bad.push(e.message));p.on('request',r=>bad.push(r.url()));
   await p.route('**/*',r=>r.abort());
   await p.evaluate(()=>{
     const listeners=[];
     window.chrome=window.chrome||{};window.sent=[];
     window.chrome.webview={addEventListener:(n,f)=>listeners.push(f),postMessage:m=>window.sent.push(m)};
     window.emit=data=>listeners.forEach(fn=>fn({data}));
   });
   await p.setContent(html);
   const emit=data=>p.evaluate(data=>window.emit(data),data);
   const tap=sel=>p.locator(sel).tap();
   const sent=()=>p.evaluate(()=>window.sent.at(-1));
   const tile=id=>'.tile[data-id="'+id+'"]';
   const home=()=>emit({type:'home'});
   const screenshot=name=>p.screenshot({path:path.join(out,name+'.png')});
   const check=async name=>{
     const errors=await p.evaluate(()=>{
       const details=[];
       for(const el of document.querySelectorAll('button,input,section,h1,h2,.tile small')){
         const r=el.getBoundingClientRect();if(!r.width||el.closest('#feed')&&r.bottom>innerHeight)continue;
         if(r.top<0||r.bottom>innerHeight+.5||r.left<0||r.right>innerWidth+.5)details.push('outside '+(el.id||el.className));
         if(el.matches('button')&&r.height<64)details.push('short '+(el.id||el.className));
         if(!el.matches('input')&&(el.scrollHeight>el.clientHeight+2||el.scrollWidth>el.clientWidth+2))details.push('overflow '+(el.id||el.className));
       }
       return details;
     });
     assert.deepEqual(errors,[],name+': '+errors);
   };
   assert.equal((await sent()).action,'ready');
   await emit({type:'apps',apps,enabled:true});
   const notifications=Array.from({length:7},(_,i)=>({
     app:['duet','slack','pickle','telegram','kakao','slack','pickle'][i],handle:'fixture-'+i,
     when:new Date(Date.now()-(2+5*i)*60000).toISOString(),title:'테스트 대화',body:'<img onerror=alert()> '.repeat(6)
   }));
   const feed=(revealing,n=7)=>emit({type:'feed',enabled:true,list:notifications.slice(0,n),source:'Allowed',revealing});
   await feed(false,5);await check('board');await screenshot('overview');
   assert.equal(await p.locator('.note').count(),5);
   assert.ok(await p.locator('#feed').evaluate(el=>el.scrollHeight<=el.clientHeight+1),'five complete rows');
   assert.equal(await p.locator('#apps .badge,#side #source,#side #clear,#web,#draft,#keys,iframe').count(),0);
   await feed(false);assert.equal(await p.locator('.note').count(),7);
   assert.equal(await p.locator('#feed').textContent().then(s=>s.includes('테스트 대화')),false);
   await tap('#privacy');assert.equal((await sent()).action,'reveal');await feed(true);
   assert.equal(await p.locator('.note').count(),7);assert.equal(await p.locator('#feed img').count(),0);
   await p.locator('.note').first().tap();assert.deepEqual(await sent(),{action:'open',id:'duet',handle:'fixture-0'});
   await emit({type:'mask'});assert.ok(!(await p.locator('#feed').textContent()).includes('테스트 대화'));
   for(const s of apps){
     await tap(tile(s.id));
     assert.deepEqual(await sent(),{action:'open',id:s.id,handle:''});
     assert.ok(await p.locator('#main').isVisible());
   }
   await tap('#prefs');await check('settings');await screenshot('settings');
   await tap('#clear');assert.equal((await sent()).action,'clear');
   await tap('#sortOpen');await check('reorder');
   await p.locator('#sort button').nth(0).tap();await p.locator('#sort button').nth(7).tap();
   await tap('#saveOrder');assert.equal((await sent()).text,'grok,slack,telegram,pickle,muse,duet,dots,kakao');
   await home();
   await tap('#deck');assert.equal((await sent()).action,'deck');
   await emit({type:'feed',enabled:true,list:[],source:'Allowed',revealing:false});
   await check('empty');assert.ok(await p.locator('#privacy').isDisabled());
   assert.deepEqual(bad,[]);
   console.log('PASS 2468x720, 8 external-only targets, 5 full alerts, no grouping, hidden content, settings, ordering, deck, 0 network');
 }finally{await browser.close();}
})().catch(e=>{console.error(e.message);process.exitCode=1;});
