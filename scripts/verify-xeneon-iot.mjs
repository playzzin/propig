// Offline surface test. No accounts, profiles, HA access or real TV commands.
import { createRequire } from 'node:module';
import { readFileSync } from 'node:fs';
import assert from 'node:assert/strict';
import { smartHomeConfig } from '../apps/xeneon-edge/dashboard/smart-home-config.mjs';
const sample=['sensor.temp','sensor.rh','binary_sensor.pir','input_boolean.away','방'];
const {view,automation}=smartHomeConfig(...sample);
assert.throws(()=>smartHomeConfig(...sample.slice(0,4),'{{ now() }}'));
assert.throws(()=>smartHomeConfig('media_player.tv',...sample.slice(1)));
assert.equal(view.subview,true);
const [sensors,,controls]=view.cards[0].cards;
assert.deepEqual(sensors.cards.slice(0,2).map(c=>c.hours_to_show),[24,24]);
assert.equal(sensors.cards[2].cards[1].hours_to_show,6);
assert.ok(controls.cards[1].card.tap_action.confirmation);
assert.equal(controls.cards[2].card.tap_action.perform_action,'input_boolean.turn_off');
assert.equal(automation.mode,'restart');
assert.deepEqual(automation.triggers.map(t=>t.id),['leave','return','disconnect','start','reload']);
const rule=automation.actions[0], [grace, watch]=rule.choose[0].sequence;
assert.equal(grace.delay,'00:01:00');
assert.equal(rule.default[1].action,'input_boolean.turn_off');
const [clear,edge,guard,notice,cooldown]=watch.repeat.sequence;
assert.ok(clear.wait_template.includes("'off'"));
assert.deepEqual(edge.wait_for_trigger,[{trigger:'state',entity_id:sample[2],from:'off',to:'on'}]);
assert.equal(guard.entity_id,sample[3]);
assert.equal(notice.action,'persistent_notification.create');
assert.equal(cooldown.delay,'00:05:00');
console.log('PASS HA configuration, entity validation, grace, new motion, local alert, cooldown and return');
const {chromium} = createRequire(import.meta.url)('playwright-core');
const read=name=>readFileSync(new URL('../apps/xeneon-edge/dashboard/'+name,import.meta.url),'utf8');
const html=read('Dashboard.html')
  .replace('<!-- SMART HOME -->',()=>read('SmartHome.html'))
  .replace('<!-- EXTRAS -->',()=>read('Extras.html').replaceAll('{{city}}','서울'));
const browser=await chromium.launch({executablePath:process.env.EDGE_TEST_CHROMIUM,headless:true});
try{
  const page=await browser.newPage({viewport:{width:2560,height:720},hasTouch:true});
  const errors=[];
  page.on('pageerror',e=>errors.push(e.message));
  page.setDefaultTimeout(2800);
  await page.route('**/*',r=>r.abort());
  await page.evaluate(()=>{
    window.mountBriefing=()=>({dispose(){}});
    window.chrome??={};
    window.calls=[];
    window.chrome.webview={postMessage:v=>window.calls.push(v),addEventListener:(_,f)=>window.dispatchPanel=data=>f({data})};
  });
  await page.setContent(html);
  const send=data=>page.evaluate(v=>window.dispatchPanel(v),data);
  const current=()=>page.evaluate(()=>window.calls.at(-1));
  let id=0;
  const select=n=>send({type:'page',page:n,id:++id});
  const live={type:'iot',state:'attached',tvEnabled:true,configured:true,tv:{status:'on',muted:false,volume:'0.16'}};
  const key=k=>page.locator('[data-act="'+k+'"]');
  await select(10);
  await page.waitForFunction(()=>window.calls.includes('shown:1:10'));
  await send({type:'iot',configured:false,tvEnabled:false});
  assert.equal(await key('remote').isDisabled(),true);
  assert.equal(await key('refresh').isDisabled(),true);
  await send(live);
  assert.match(await page.locator('.bar span').innerText(),/16%/);
  for(const size of [[2560,720],[2048,576],[1707,480],[1280,360]]){
    await page.setViewportSize({width:size[0],height:size[1]});
    const layout=await page.evaluate(()=>{
      const b=document.querySelector('#smart .space').getBoundingClientRect();
      return {bounds:[b.left,b.top,b.right,b.bottom].map(x=>Math.round(100*x/innerHeight)),
        overflow:[...document.querySelectorAll('#smart,#smart aside,#smart button,#smart .tv,#smart header')]
          .filter(e=>e.scrollWidth>e.clientWidth+1||e.scrollHeight>e.clientHeight+1).map(e=>e.className||e.textContent)};
    });
    assert.deepEqual(layout.bounds.slice(0,3),[16,16,240]);
    assert.ok([96,97].includes(layout.bounds[3]));
    assert.deepEqual(layout.overflow,[]);
  }
  await page.setViewportSize({width:2560,height:720});
  for(const k of ['quieter','louder','mute','play','ytmusic','netflix','remote','refresh','clock']){
    await key(k).tap();assert.equal(await current(),'iot:'+k);
  }
  await send({...live,clock:true});
  assert.equal(await page.locator('.city').count(),3);
  await page.locator('.iot-back').tap();
  assert.equal(await current(),'iot:panel');
  await send(live);
  await send({...live,tv:null,state:'closed'});
  assert.match(await page.locator('.bar span').innerText(),/확인 필요/);
  assert.match(await page.locator('.space b').innerText(),/닫혔/);
  for(let i=0;i<20;i++){
    await select(9);await send(live);
    assert.equal(await page.locator('#smart').count(),0);
    await select(10);await send(live);
    assert.equal(await page.locator('#smart').count(),1);
  }
  assert.deepEqual(errors,[]);
  console.log('PASS 10 ↔ 9 ×20, sensor bounds at 4 scales, 9 controls, TV freshness, unavailable states, clock and return');
}finally{await browser.close()}
