// Isolated 10th page, never launch a real application or touch a household device.
import assert from 'node:assert/strict';
import {createRequire} from 'node:module';
import {readFileSync} from 'node:fs';
const {chromium}=createRequire(import.meta.url)('playwright-core');
const read=name=>readFileSync(new URL('../apps/xeneon-edge/dashboard/'+name,import.meta.url),'utf8');
const html=read('Dashboard.html').replace('<!-- SMART HOME -->',()=>read('SmartHome.html')+read('RoomDeck.html'));
const zones=['window','water','desk','bath','vacuum','tv'].map(key=>({key,title:key,items:[{name:'<button>unsafe</button>',info:'Local',status:'OK'}]}));
const pins=zones.map(({key},i)=>({key,x:25+i*9,y:28+i*8}));
const plan=process.env.LOCAL_ROOM_PLAN?JSON.parse(readFileSync(process.env.LOCAL_ROOM_PLAN,'utf8')):{
  name:'우리 집',zones,furniture:[],images:Array(4).fill('data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jRZkAAAAASUVORK5CYII='),
  views:Array.from({length:4},()=>({pins}))};
const edge=await chromium.launch({executablePath:process.env.EDGE_TEST_CHROMIUM,headless:true});
try{
 const page=await edge.newPage({viewport:{width:2560,height:720},hasTouch:true});
 const errors=[];page.on('pageerror',e=>errors.push(e.message));
 page.setDefaultTimeout(2500);await page.route('**/*',r=>r.abort());
 await page.evaluate(()=>{
    window.mountBriefing=()=>({dispose(){}});
    window.chrome??={};window.calls=[];
    window.chrome.webview={postMessage:v=>window.calls.push(v),addEventListener:(_,f)=>window.panel=data=>f({data})};
 });
 await page.setContent(html);
 const send=data=>page.evaluate(v=>window.panel(v),data);
 const last=()=>page.evaluate(()=>window.calls.at(-1));
 const btn=k=>page.locator('[data-r="'+k+'"]'),pick=k=>page.locator('.r-pin[data-zone="'+k+'"]');
 const data={type:'iot',tvEnabled:true,skydive:true,voicePanel:true,configured:true,curtains:true,googleHome:true,watch:true,
    mapped:true,state:'closed',floor:{state:'link',available:true}};
 await send({type:'page',page:10,id:1});await send({...data,plan});
 await page.locator('.rd').waitFor();
 assert.equal(await page.locator('.r-pin').count(),6);
 await page.waitForFunction(()=>window.calls.includes('shown:1:10'));
 const prev=await last();
 await btn('flat').tap();assert.equal(await btn('flat').getAttribute('aria-pressed'),'true');
 await btn('next').tap();await btn('reset').tap();await btn('list').tap();
 assert.equal(await page.locator('.r-list button').count(),0);
 await btn('list').tap();
 const layout=()=>page.evaluate(()=>[...document.querySelectorAll('.rd button:not(.r-dot),.rd .r-data dd,.rd .r-head,.rd .r-tools')].filter(n=>{
   const b=n.getBoundingClientRect(),hit=document.elementFromPoint(b.x+b.width/2,b.y+b.height/2);
   return b.width>0&&b.height>0&&(b.left<0||b.right>innerWidth+1||b.bottom>innerHeight+1||
     n.scrollWidth>n.clientWidth+3||n.scrollHeight>n.clientHeight+3||n.tagName==='BUTTON'&&(!n.contains(hit)||b.height<38));
 }).map(n=>[n.className,n.textContent.slice(0,25),n.scrollWidth,n.clientWidth,n.clientHeight,n.scrollHeight]));
 for(const [width,height] of [[2560,720],[1920,540],[1280,640],[1050,561]]){
   await page.setViewportSize({width,height});
   for(const z of plan.zones){
     await pick(z.key).tap();
     const bad=await layout();assert.deepEqual(bad,[],JSON.stringify({width,z:z.key,bad}));
   }
 }
 await page.setViewportSize({width:2560,height:720});await pick('window').tap();
 if(process.env.ROOM_SCREEN)await page.screenshot({path:process.env.ROOM_SCREEN});
 assert.equal(await last(),prev);
 await page.locator('.rd [data-op="curtains"]').tap();assert.equal(await last(),'iot:curtains');
 await send({...data,floor:{state:'live',updated:new Date().toISOString(),sample:{temp:22.5,humidity:62,left:0,right:100,motion:'off'}}});
 assert.deepEqual(await page.locator('.r-data dd').allTextContents(),['0%','100%']);
 for(const [server,label] of [['checking','센서 연결'],['offline','다시 찾기'],['moved','새 주소 연결']]){
   await send({...data,server,floor:{state:'live',available:true,updated:new Date().toISOString(),sample:{left:0,right:100}}});
   assert.deepEqual(await page.locator('.r-data dd').allTextContents(),['—','—']);
   assert.equal(await btn('link').innerText(),label);
   assert.equal(await btn('link').isDisabled(),server==='checking');
   assert.deepEqual(await layout(),[]);
   if(server!=='checking'){await btn('link').tap();assert.equal(await last(),'iot:map-link')}
 }
 await send({...data,floor:{state:'live',updated:new Date(Date.now()-35000).toISOString(),sample:{left:0,right:100}}});
 assert.deepEqual(await page.locator('.r-data dd').allTextContents(),['—','—']);
 await pick('desk').tap();await page.locator('.rd [data-op="skydive"]').tap();assert.equal(await last(),'iot:skydive');
 await page.locator('.rd [data-op="voice-panel"]').tap();assert.equal(await last(),'iot:voice-panel');
 await pick('vacuum').tap();await page.locator('.rd [data-op="quick-pause"]').tap();assert.equal(await last(),'iot:quick-pause');
 await btn('return').tap();assert.equal(await last(),'iot:classic');await send({...data,mapped:false});
 await page.locator('[data-act="map"]').tap();assert.equal(await last(),'iot:map');
 await send(data);assert.equal(await page.locator('.rd:visible').count(),1);
 await send({type:'page',page:1,id:2});assert.equal(await page.locator('.rd').count(),0);
 assert.deepEqual(errors,[]);
 console.log('PASS 24 room layouts, projections, stale readings, opt-in commands and page lifecycle');
}finally{await edge.close()}
