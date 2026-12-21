// Offline surface test. No accounts, profiles, HA access or real TV commands.
import { createRequire } from 'node:module';
import { readFileSync } from 'node:fs';
import assert from 'node:assert/strict';
import { curtainView, smartHomeConfig, integratedConsole, mediaSearchOption } from '../apps/xeneon-edge/dashboard/smart-home-config.mjs';
assert.throws(()=>mediaSearchOption('remote.tv\nremote.pc'));
assert.throws(()=>mediaSearchOption('switch.tv'));
const searchOption=mediaSearchOption('remote.tv');
assert.equal(searchOption.conditions[1].state,'on');
assert.match(searchOption.conditions[0].value_template,/media_search/);
const [branch]=searchOption.sequence;
const [wake,launch]=branch.then;
assert.equal(wake.then[0].data.command,'HOME');
assert.equal(wake.then[1].continue_on_timeout,false);
assert.deepEqual([wake.then[0],launch,branch.else[1]].map(s=>s.target.entity_id),Array(3).fill('remote.tv'));
assert.match(launch.data.activity,/urlencode/);
assert.match(launch.data.activity,/netflix:\/\/search/);
assert.match(branch.else[0].value_template,/current_activity/);
assert.match(branch.else[1].data.command,/text:/);
assert.doesNotMatch(JSON.stringify(searchOption),/webhook|toggle|turn_off/);
assert.throws(()=>curtainView('cover.left','cover.left'));
assert.throws(()=>curtainView('cover.left','switch.right'));
const covers=['cover.left','cover.right'];
const curtains=curtainView(...covers).cards[0].cards;
const decodeArt=image=>Buffer.from(image.split(',')[1],'base64').toString('utf8');
assert.equal(curtains.length,2);
for(const [index,side] of curtains.entries()){
  const [surface,history]=side.cards,[label,conditional]=surface.elements;
  const name=index===0?'왼쪽 커튼':'오른쪽 커튼';
  assert.equal(surface.type,'picture-elements');
  assert.equal(label.entity,covers[index]);
  assert.equal(history.hours_to_show,6);
  assert.deepEqual(history.entities,[{entity:covers[index],name}]);
  assert.ok(!JSON.stringify(side).includes(covers[1-index]));
  const base=decodeArt(surface.image);
  for(const word of [name,'연결 대기','열기','정지','닫기'])assert.ok(base.includes('>'+word+'</text>'));
  assert.doesNotMatch(base,/href=|<script|on(click|load)=/);
  assert.equal(conditional.type,'conditional');
  assert.deepEqual(conditional.conditions,[{condition:'state',entity:covers[index],state:['open','closed','opening','closing']}]);
  assert.equal(conditional.elements.length,5);
  assert.equal(conditional.elements[4].attribute,'current_position');
  assert.equal(conditional.elements[4].suffix,'%');
  assert.equal(conditional.elements[3].tap_action.action,'none');
  assert.ok(decodeArt(conditional.elements[3].image).includes('>연결됨</text>'));
  for(const [i,b] of conditional.elements.slice(0,3).entries()){
    assert.equal(b.title,name+' '+['열기','정지','닫기'][i]);
    assert.equal(b.tap_action.action,'perform-action');
    assert.deepEqual(b.tap_action.target,{entity_id:covers[index]});
    assert.equal(b.tap_action.perform_action,'cover.'+['open','stop','close'][i]+'_cover');
    assert.equal(b.tap_action.confirmation,undefined);
    assert.equal(b.hold_action.action,'none');assert.equal(b.double_tap_action.action,'none');
  }
}
// Exercise the generated state gates with the sides changing independently.
const states=['closed','open','closing','opening','unknown','unavailable',undefined];
for(const left of states)for(const right of states){
  const current={'cover.left':left,'cover.right':right};
  const actions=curtains.flatMap(({cards})=>cards[0].elements.flatMap(element=>{
    if(element.type!=='conditional')return [element];
    return element.conditions.every(c=>c.state.includes(current[c.entity]))?element.elements:[];
  })).filter(e=>e.tap_action.action==='perform-action');
  const live=covers.filter(id=>['open','closed','opening','closing'].includes(current[id]));
  assert.deepEqual(actions.map(e=>e.tap_action.target.entity_id),live.flatMap(id=>[id,id,id]));
}
const sample=['sensor.temp','sensor.rh','binary_sensor.pir','input_boolean.away','방'];
assert.throws(()=>integratedConsole(...sample,'cover.left','cover.left'));
const compact=integratedConsole(...sample,...covers).cards[0];
const groups=compact.elements.filter(e=>e.elements?.some(k=>k.tap_action?.perform_action?.startsWith('cover.')));
assert.equal(groups.length,3);
for(const left of states)for(const right of states){
  const current={'cover.left':left,'cover.right':right};
  const enabled=groups.filter(g=>g.conditions.every(c=>c.state.includes(current[c.entity])));
  const ids=covers.filter(id=>['open','closed','opening','closing'].includes(current[id]));
  const targets=ids.length===2?[ids,...ids]:ids;
  assert.deepEqual(enabled.map(g=>g.elements[0].tap_action.target.entity_id),targets);
  for(const [i,g] of enabled.entries()){
    for(const [j,action] of ['open','stop','close'].entries()){
      const key=g.elements[j];
      assert.deepEqual(key.tap_action,{action:'perform-action',perform_action:'cover.'+action+'_cover',
        target:{entity_id:targets[i]}});
      assert.equal(key.hold_action.action,'none');assert.equal(key.double_tap_action.action,'none');
    }
  }
  assert.deepEqual(enabled.flatMap(g=>g.elements).filter(e=>e.attribute==='current_position'&&e.suffix==='%').map(e=>e.entity),ids);
}
assert.ok(compact.elements.some(e=>e.elements?.some(b=>b.tap_action?.confirmation)));
console.log('PASS dual and individual covers, direct dispatch, position, away protection, 49 availability combinations');
const {view,automation,console:panel}=smartHomeConfig(...sample);
assert.throws(()=>smartHomeConfig(...sample.slice(0,4),'{{ now() }}'));
assert.throws(()=>smartHomeConfig('media_player.tv',...sample.slice(1)));
assert.equal(view.subview,true);
const [sensors,,controls]=view.cards[0].cards;
assert.deepEqual(sensors.cards.slice(0,2).map(c=>c.hours_to_show),[24,24]);
assert.equal(sensors.cards[2].cards[1].hours_to_show,6);
assert.ok(controls.cards[1].card.tap_action.confirmation);
assert.equal(controls.cards[2].card.tap_action.perform_action,'input_boolean.turn_off');
assert.equal(panel.path,'console');
assert.equal(panel.subview,true);
const elements=panel.cards[0].elements;
assert.deepEqual(elements.slice(0,4).map(c=>c.elements[0].entity),[sample[0],sample[0],sample[1],sample[1]]);
assert.deepEqual(elements.slice(4,6).map(c=>c.entity),sample.slice(2,4));
for(const i of [0,1]){
  assert.deepEqual(elements[6+i].conditions,controls.cards[1+i].conditions);
  assert.deepEqual(elements[6+i].elements[0].tap_action,controls.cards[1+i].card.tap_action);
  assert.equal(elements[6+i].elements[0].hold_action.action,'none');
}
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
  const live={type:'iot',state:'attached',tvEnabled:true,configured:true,canPower:true,skydive:true,watch:true,
    qr:'data:image/svg+xml,<svg xmlns="http://www.w3.org/2000/svg"/>',
    tv:{status:'on',muted:false,volume:'0.16',updated:'2026-01-01T12:00:00Z'}};
  const key=k=>page.locator('[data-act="'+k+'"]');
  const tab=name=>page.locator('#smart .pageTabs [data-page="'+name+'"]');
  const sampleWater={cold:'정상',hot:'정상',ice:'보통 · 생성 중',nozzle:'01시간 30분',chamber:'02시간 53분',observed:new Date().toISOString()};
  const withWater={...live,water:{state:'live',sample:sampleWater},search:true};
  const checkHeader=async()=>{
    const covered=await page.evaluate(()=>{
      const top=document.querySelector('#smart .space').getBoundingClientRect().top;
      const items=document.querySelectorAll('#smart header :is(.portrait,strong,button)');
      return [...items].filter(e=>{
        const b=e.getBoundingClientRect();
        if(!b.width||!b.height)return false;
        return b.top<0||b.bottom>top||b.left<0||b.right>innerWidth||
          (e.matches('button')&&!e.contains(document.elementFromPoint(b.x+b.width/2,b.y+b.height/2)));
      }).map(e=>e.textContent||e.className);
    });
    assert.deepEqual(covered,[],'header clipped or touch intercepted');
    assert.equal(await page.locator('#smart .space > :visible').count(),0,'loading text behind sensors');
  };
  await select(10);
  await page.waitForFunction(()=>window.calls.includes('shown:1:10'));
  await send({type:'iot',configured:false,tvEnabled:false});
  assert.equal(await key('remote').isDisabled(),true);
  assert.equal(await key('refresh').isDisabled(),true);
  await send(live);
  assert.equal(await page.locator('.meter strong').innerText(),'16%');
  assert.equal(await page.locator('.controls button').count(),16);
  for(const size of [[2560,720],[2048,576],[1707,480],[1280,360]]){
    await page.setViewportSize({width:size[0],height:size[1]});
    const layout=await page.evaluate(()=>{
      const b=document.querySelector('#smart .space').getBoundingClientRect();
      return {bounds:[b.left,b.top,b.right,b.bottom].map(x=>Math.round(100*x/innerHeight)),
        overflow:[...document.querySelectorAll('#smart,#smart section,#smart button,#smart .line,#smart .controls,#smart header')]
          .filter(e=>e.scrollWidth>e.clientWidth+1||e.scrollHeight>e.clientHeight+1).map(e=>e.className||e.textContent)};
    });
    assert.deepEqual(layout.bounds,[16,16,132,97]);
    assert.deepEqual(layout.overflow,[]);
    await checkHeader();
    const fill=await page.evaluate(()=>{
      const rect=s=>document.querySelector('#smart '+s).getBoundingClientRect();
      return [rect('.controls').width/rect('.tv').width,rect('.pad button').height/innerHeight];
    });
    assert.ok(fill[0]>.99&&fill[1]>.16,'the direction pad must fill its column at '+size[0]);
    for(const tv of [null,{status:'unknown'},{status:'off'}]){
      await send({...live,googleHome:true,tvRoute:true,tv});
      assert.equal(await key('tv-check').isVisible(),true);
      assert.equal(await key('tv-check').isEnabled(),true);
      assert.equal(await key('quieter').isEnabled(),false);
      const retryOverlap=await page.locator('.tv .line').evaluate(el=>[el,...el.querySelectorAll('button:not([hidden]),.meter div')].some(node=>{
        const b=node.getBoundingClientRect();
        return node.scrollWidth>node.clientWidth+2||node.tagName==='BUTTON'&&!node.contains(document.elementFromPoint(b.x+b.width/2,b.y+b.height/2));
      }));
      assert.equal(retryOverlap,false,'TV reconnect hit target '+size[0]);
    }
    const stamp=new Date().toISOString();
    await send({...withWater,googleHome:true,vacuum:{enabled:true,state:'live',activity:'스테이션 복귀 중',
      battery:100,replace:true,observed:stamp,source:'ha'}});
    await checkHeader();
    assert.ok(await key('quick-pause').isVisible());
    assert.equal(await page.locator('[data-x1=battery]').innerText(),'100%');
    assert.equal(await page.locator('[data-x1=filter]').innerText(),'교체 필요');
    const overlap=await page.locator('#smart .tv :is(.x1,.line,button,label,output,.x1-info,.controls):visible').evaluateAll(nodes=>
      nodes.filter(e=>{
        const r=e.getBoundingClientRect();
        return e.scrollHeight>e.clientHeight+2||e.scrollWidth>e.clientWidth+2||r.bottom>innerHeight+1||
          r.left<innerHeight*1.32||r.right>innerWidth||e.matches('button')&&(
          r.height<innerHeight*.075||!e.contains(document.elementFromPoint(r.x+r.width/2,r.y+r.height/2)));
      }).map(e=>e.dataset.act||e.className||e.tagName));
    assert.deepEqual(overlap,[],'X1 + TV '+size[0]);
    await send(withWater);
    await tab('water').tap();await send(withWater);
    assert.equal(await page.locator('[data-water="nozzle"]').innerText(),sampleWater.nozzle);
    const cropped=await page.locator('#smart .water, #smart .water :is(div,span,strong,button,p)').evaluateAll(nodes=>
        nodes.filter(e=>e.scrollHeight>e.clientHeight+2||e.scrollWidth>e.clientWidth+2||e.getBoundingClientRect().bottom>innerHeight+1).map(e=>e.className||e.tagName));
    assert.deepEqual(cropped,[],'water '+size[0]);
    await send({...withWater,water:{...withWater.water,pc:true}});
    assert.equal(await page.locator('.water .live').innerText(),'PC 연결됨');
    assert.equal(await key('water-open').innerText(),'PC 앱 보기');
    assert.doesNotMatch(await page.locator('.water').innerText(),/갤럭시/);
    assert.deepEqual(await page.locator('.water,.water :is(button,p,strong,span)').evaluateAll(nodes=>
      nodes.filter(e=>e.scrollWidth>e.clientWidth+2||e.scrollHeight>e.clientHeight+2).map(e=>e.tagName)),[]);
    for(const name of ['devices','assistant','robot']){
      await tab(name).tap();
      const overflow=await page.locator('#smart .tools:not([hidden]) :is(article,button)').evaluateAll(nodes=>
        nodes.filter(e=>e.scrollHeight>e.clientHeight+2||e.scrollWidth>e.clientWidth+2||e.getBoundingClientRect().bottom>innerHeight).map(e=>e.tagName));
      assert.deepEqual(overflow,[],name+' '+size[0]);
    }
    const google={...withWater,googleHome:true,water:{...withWater.water,pc:true}};
    await send(google);
    assert.equal(await key('google-routines').isVisible(),true);
    assert.deepEqual(await page.locator('#smart [data-pane=robot] :is(article,button):visible').evaluateAll(nodes=>
      nodes.filter(e=>e.scrollHeight>e.clientHeight+2||e.scrollWidth>e.clientWidth+2||e.getBoundingClientRect().bottom>innerHeight)
        .map(e=>e.tagName)),[],'Google Home '+size[0]);
    for(const googleDevices of [true,false]){
      await send({...google,history:true,vacuumView:true,googleView:true,googleDevices});
      await checkHeader();
      assert.equal(await key('google-switch').innerText(),googleDevices?'X1 조작':'기기 상태');
      assert.equal(await key('x1-start').isVisible(),!googleDevices);
      if(!googleDevices){
        assert.ok(await key('x1-start').isDisabled());
        const bounds=await page.locator('#smart .vacuum-tools :is(button,output):visible').evaluateAll(nodes=>nodes.map(n=>{
          const box=n.getBoundingClientRect();
          return box.top>=.16*innerHeight-1&&box.bottom<=.34*innerHeight&&box.left>=0&&box.right<=innerWidth&&
            n.scrollWidth<=n.clientWidth+1&&n.scrollHeight<=n.clientHeight+1;
        }));
        assert.deepEqual(bounds,[true,true,true,true],'direct controls '+size[0]);
        assert.ok(Math.abs((await page.locator('#smart .space').boundingBox()).y-size[1]*.34)<1);
        await send({...google,history:true,vacuumView:true,googleView:true,vacuumPhone:true,robot:{state:'ready',ready:true}});
        await checkHeader();
        assert.equal(await key('x1-phone').innerText(),'앱 원위치');
        assert.ok((await page.locator('#smart .space').boundingBox()).width<size[0]-.63*size[1]);
        assert.deepEqual(await page.locator('.vacuum-tools :is(button,output)').evaluateAll(nodes=>nodes
          .filter(n=>n.scrollWidth>n.clientWidth+1||n.scrollHeight>n.clientHeight+1).map(n=>n.tagName)),[]);
      }
    }
    await send(google);
    await tab('devices').tap();
    assert.equal(await key('water-client').isVisible(),true);
    assert.equal(await key('phone').isVisible(),false);
    await send({...live,curtains:true});
    const card=page.locator('#smart [data-pane=devices] article').first();
    assert.ok(await card.locator('.device-note').isVisible());
    assert.ok(await card.evaluate(e=>e.scrollHeight<=e.clientHeight+1));
    const curtainState={...live,curtains:true,history:true,curtainView:true};
    await send(curtainState);
    assert.equal(await key('frame').isVisible(),false);
    assert.equal(await key('records').isVisible(),false);
    assert.equal(await key('refresh').innerText(),'화면 새로고침');
    const wide=await page.evaluate(()=>{
      const b=document.querySelector('#smart .space').getBoundingClientRect();
      const h=document.querySelector('#smart header');
      return {bounds:[b.left,b.top,innerWidth-b.right,b.bottom].map(v=>Math.round(v*1000/innerHeight)),
        overflow:h.scrollWidth>h.clientWidth+1||h.getBoundingClientRect().bottom>b.top};
    });
    assert.deepEqual(wide,{bounds:[160,160,34,970],overflow:false});
    await send({...curtainState,compact:true});
    const positions=await page.evaluate(()=>{
      const get=s=>document.querySelector('#smart '+s).getBoundingClientRect();
      const b=get('.space'),l=get('[data-act=records]'),r=get('[data-act=curtain-status]');
      return [b.bottom<l.top,l.left===b.left,r.right===b.right,Math.abs(l.width-r.width)<1,
        l.bottom<=innerHeight,l.right<r.left,l.height>.2*innerHeight,
        Math.abs(b.height-(b.width-8)/6+2)<3];
    });
    assert.ok(positions.every(Boolean),'curtain panel overlap at '+size[0]+': '+positions);
    await send({...curtainState,fullFrame:true});
    assert.equal(await key('frame').innerText(),'패널 맞춤');
    await checkHeader();
    await send({...curtainState,compact:true});
    await checkHeader();
    assert.equal(await key('records').isVisible(),true);
    assert.equal(await key('frame').isVisible(),false);
    await send(live);
    assert.equal(await key('frame').isVisible(),false);
    await tab('tv').tap();
  }
  await page.setViewportSize({width:2560,height:720});
  const keys=['back','up','home','left','ok','right','prev','down','next','quieter','louder','mute','play','youtube','ytmusic','netflix'];
  const calls=()=>page.evaluate(()=>window.calls.filter(c=>c.startsWith('iot:')));
  for(const k of keys){
    await key(k).tap();assert.equal(await current(),'iot:'+k);
  }
  assert.deepEqual(await calls(),keys.map(k=>'iot:'+k));
  const sentBeforeRetry=(await calls()).length;
  await send({...live,tvRoute:true,tv:null,tvChecking:true});
  assert.equal(await key('tv-check').isDisabled(),true);
  await send({...live,tvRoute:true,tv:{status:'unknown'}});
  await key('tv-check').evaluate(b=>b.click());
  assert.equal((await calls()).length,sentBeforeRetry);
  await key('tv-check').tap();
  await send({...live,tvRoute:true,tvChecking:true,tv:{status:'unknown'}});
  await send({...live,tvRoute:true});
  assert.deepEqual((await calls()).slice(sentBeforeRetry),['iot:tv-check'],'status only, no TV action');
  assert.equal(await key('tv-check').isVisible(),false);
  assert.equal(await key('quieter').isEnabled(),true);
  // A successful window attach must not hide a disconnected server.
  for(const [server,label] of [['checking','확인 중…'],['offline','다시 찾기'],['moved','새 주소 연결']]){
    await send({...withWater,server,tvRoute:false,tv:null});
    assert.equal(await page.locator('.space b').isVisible(),true);
    assert.equal(await key('refresh').innerText(),label);
    assert.equal(await key('refresh').isEnabled(),server!=='checking');
    assert.equal(await tab('water').isEnabled(),true);
    assert.equal(await key('power').isDisabled(),true);
    assert.equal(await key('tv-check').isVisible(),false);
    if(server!=='checking'){
      await key('refresh').tap();assert.equal(await current(),'iot:refresh');
    }
  }
  await send({...withWater,server:'offline',history:true,googleHome:true,googleView:true,vacuumView:true});
  assert.equal(await key('refresh').innerText(),'화면 새로고침');
  assert.equal(await page.locator('.space b').isVisible(),false);
  await send({...withWater,server:'online'});
  assert.equal(await page.locator('.space b').isVisible(),false);
  const search=page.locator('.find input');
  for(const service of ['netflix','ytmusic','youtube']){
    await page.locator('.find select').selectOption(service);
    await search.fill('   서울 & Busan: 봄   ');
    for(const dest of ['tv','type','web']){
      await page.locator('[data-find='+dest+']').tap();
      assert.equal(await current(),'iot:find:'+dest+':'+service+':서울 & Busan: 봄');
    }
  }
  const before=(await calls()).length;
  await search.fill('   ');await page.locator('[data-find=tv]').tap();assert.equal((await calls()).length,before);
  await send({...withWater,tv:null});
  assert.ok(await page.locator('[data-find=tv]').isDisabled());
  assert.ok(await page.locator('[data-find=web]').isEnabled());
  await tab('water').tap();
  for(const k of ['water-open','water-controls','water-stats','water-poll']){
    await key(k).tap();assert.equal(await current(),'iot:'+k);
  }
  await send({...live,water:{state:'locked',sample:sampleWater}});
  assert.match(await page.locator('.water p').innerText(),/잠금/);
  assert.match(await page.locator('.water time').innerText(),/최근 확인/);
  assert.equal(await page.locator('.water .live').count(),0);
  await send({...live,water:{state:'live',sample:{...sampleWater,observed:'2020-01-01T00:00:00Z'}}});
  assert.equal(await page.locator('[data-water="cold"]').innerText(),'—');
  for(const state of ['closed','offline','locked','open','setup','boot','loading','retry','binding','detail','stalled']){
    await send({...live,water:{pc:true,state,sample:sampleWater}});
    if(state==='boot'||state==='loading')assert.equal(await page.locator('.water .line span').innerText(),state==='boot'?'시작 중':'연결 중');
    if(state==='stalled')assert.match(await page.locator('.water p').innerText(),/응답하지 않아요/);
    assert.equal(await page.locator('.water .live').count(),0);
    assert.match(await page.locator('.water p').innerText(),/마지막 확인/);
    assert.doesNotMatch(await page.locator('.water').innerText(),/갤럭시/);
  }
  await send({...live,water:{pc:true,state:'open'}});
  assert.equal(await page.locator('[data-water="cold"]').innerText(),'—');
  assert.equal(await key('water-controls').isVisible(),false);
  assert.match(await page.locator('.water p').innerText(),/네이버 로그인/);
  await send({...live,water:{pc:true,state:'live',sample:{...sampleWater,observed:new Date(Date.now()-50000).toISOString()}}});
  assert.equal(await page.locator('.water .live').count(),0);
  await tab('devices').tap();
  await key('water-client').tap();
  assert.equal(await current(),'iot:water-client');
  console.log('PASS TV search ×3, web fallback, SK status, offline and stale checks');
  await tab('robot').tap();await send({...live,configured:false});
  assert.ok(await key('vacuum').isDisabled()&&await key('ecovacs').isDisabled());
  assert.equal(await key('google-routines').isVisible(),false);
  const linked={...live,googleHome:true};
  const googleView={...linked,history:true,vacuumView:true,googleView:true};
  await tab('tv').tap();
  assert.ok(!await key('quick-start').isVisible());
  const stamp=new Date().toISOString();
  const reading={enabled:true,state:'live',source:'ha',activity:'충전 중',battery:0,filter:0,observed:stamp};
  await send({...linked,vacuum:reading});
  for(const metric of ['battery','filter'])assert.equal(await page.locator('[data-x1='+metric+']').innerText(),'0%');
  const countBeforeInfo=(await calls()).length;
  await key('vacuum-pc').tap();
  assert.ok(!await key('vacuum-link').isVisible());
  await key('vacuum-dismiss').tap();
  const cache={...reading,state:'link',source:'app',filter:null,hours:19,used:81,replace:true};
  await send({...linked,vacuum:cache});
  assert.equal(await page.locator('[data-x1=filter]').innerText(),'19시간');
  assert.match(await page.locator('.x1-info').innerText(),/마지막 기록/);
  await key('vacuum-pc').tap();
  assert.match(await page.locator('.robot-info .care').innerText(),/약 19%/);
  await key('vacuum-dismiss').tap();
  assert.equal((await calls()).length,countBeforeInfo);
  await key('vacuum-pc').tap();await key('vacuum-link').tap();assert.equal(await current(),'iot:vacuum-link');
  await send({...linked,vacuum:{...reading,state:'offline'}});
  assert.match(await page.locator('.x1-info').innerText(),/마지막 기록/);
  for(const update of [{source:null},{observed:'2000-01-01T01:01:00Z'},{battery:123,filter:-1}]){
    await send({...linked,vacuum:{...reading,...update}});
    for(const metric of ['battery','filter'])assert.equal(await page.locator('[data-x1='+metric+']').innerText(),'—');
  }
  for(const keyName of ['quick-start','quick-pause','quick-dock']){
    await send(linked);
    const before=(await calls()).length;
    await key(keyName).evaluate(b=>b.click());assert.equal((await calls()).length,before);
    await key(keyName).tap();assert.equal(await current(),'iot:'+keyName);
    assert.ok(await key('quick-start').isDisabled()&&await key('quick-dock').isDisabled());
    await send({...googleView,state:'opening',pending:'iot:x1-'+keyName.slice(6)});
    assert.ok(await key('x1-pause').isDisabled());
    await key('quick-cancel').tap();assert.equal(await current(),'iot:quick-cancel');
    assert.equal((await calls()).length,before+2,'one gesture and one cancellation only');
  }
  await send(live);
  await tab('robot').tap();
  console.log('PASS X1 main card + TV at 4 sizes, trusted input, cancellation, stale and zero readings');
  const beforeGoogle=await calls();
  await send({...linked,state:'opening'});
  assert.ok(await key('google-devices').isDisabled()&&await key('google-routines').isDisabled());
  await send(linked);
  assert.ok(await key('vacuum').isVisible()&&await key('ecovacs').isVisible());
  assert.deepEqual(await calls(),beforeGoogle,'selecting the pane cannot activate a routine');
  await key('google-routines').tap();await send(googleView);
  await key('google-switch').tap();await send({...googleView,googleDevices:true});
  assert.match(await page.locator('#smart .viewtitle').innerText(),/타일을 누르면 작동/);
  await key('google-switch').tap();await send(googleView);
  await key('history').tap();await send(linked);
  await key('google-devices').tap();await send({...googleView,googleDevices:true});
  await key('history').tap();await send(live);
  assert.deepEqual((await calls()).slice(beforeGoogle.length),['iot:google-routines','iot:google-devices','iot:google-routines',
    'iot:history','iot:google-devices','iot:history']);
  assert.equal(await key('google-devices').isVisible(),false);
  await send(linked);
  await tab('robot').tap();assert.equal(await current(),'iot:google-routines');
  const quick={...googleView,robot:{state:'ready',ready:true}};
  await send(quick);
  await key('x1-phone').tap();assert.equal(await current(),'iot:x1-phone');
  await send({...quick,phoneCheck:'open'});
  assert.match(await page.locator('.vacuum-tools output small').innerText(),/ECOVACS HOME/);
  for(const command of ['x1-start','x1-pause','x1-dock']){
    await send(quick);
    const count=(await calls()).length;
    await key(command).evaluate(e=>e.click());
    assert.equal((await calls()).length,count,'scripted input ignored');
    await key(command).tap();
    assert.equal(await current(),'iot:'+command);
    assert.ok(await key(command).isDisabled());
    await send({...googleView,robot:{state:'sending',busy:true,ready:true}});
    assert.ok(await key('x1-start').isDisabled());
    await send({...googleView,robot:{state:'sent',ready:true,action:'iot:'+command}});
    assert.match(await page.locator('#smart .vacuum-tools output b').innerText(),/요청을 보냈어요/);
    assert.equal((await calls()).length,count+1);
  }
  await send({...googleView,robot:{state:'names'}});
  assert.ok(await key('x1-start').isDisabled());
  await send({...quick,state:'closed'});
  assert.ok(await key('x1-dock').isDisabled());
  assert.match(await page.locator('.vacuum-tools output b').innerText(),/닫혔어요/);
  await send(live);
  console.log('PASS Google Home touch, untrusted input, duplicate guards, 4 scales and HA fallback');
  await send({...live,history:true,vacuumView:true});
  assert.equal(await key('google-switch').isVisible(),false);
  assert.equal(await page.locator('#smart .viewtitle').innerText(),'로봇청소기');
  assert.ok(!await key('curtain-status').isVisible()&&!await key('frame').isVisible());
  await key('history').tap();assert.equal(await current(),'iot:history');
  await send({...live,watch:false});
  await tab('assistant').tap();assert.ok(!await key('watch').isVisible());
  await send({...live,skydive:false});
  assert.ok(await key('skydive').isDisabled());
  assert.match(await page.locator('[data-assist]').innerText(),/앱 실행 별칭/);
  await send(live);
  assert.match(await page.locator('[data-assist]').innerText(),/듣기/);
  for(const [name,actions] of [['robot',['ecovacs','vacuum']],['assistant',['watch','house','television','skydive']],['devices',['tuya','covers','phone']]]){
    await tab(name).tap();await send(live);
    for(const k of actions){await key(k).tap();assert.equal(await current(),'iot:'+k)}
  }
  await key('purifier').tap();assert.equal(await page.locator('dialog.purifier img').isVisible(),true);
  assert.equal(await current(),'iot:phone');
  await key('dismiss').tap();
  assert.equal(await key('curtains').isVisible(),false);
  await send({...live,curtains:true});
  assert.equal(await key('tuya').isVisible(),false);
  await key('curtains').tap();assert.equal(await current(),'iot:curtains');
  await send({...live,curtains:true,history:true,curtainView:true,compact:true});
  await key('curtain-status').tap();assert.equal(await current(),'iot:curtain-status');
  await key('records').tap();assert.equal(await current(),'iot:records');
  await send({...live,curtains:true,history:true,curtainView:true,fullFrame:true});
  await key('frame').tap();assert.equal(await current(),'iot:frame');
  await send({...live,curtains:true});
  await send(live);
  await tab('tv').tap();
  await key('power').tap();assert.equal(await current(),'iot:power');
  assert.equal(await page.locator('.tv dialog').isVisible(),true);
  await key('cancel').tap();assert.equal(await current(),'iot:cancel');
  assert.equal((await calls()).includes('iot:confirm-power'),false);
  await key('power').tap();await key('confirm-power').tap();assert.equal(await current(),'iot:confirm-power');
  await key('qr').tap();assert.equal(await page.locator('.tv dialog img').isVisible(),true);
  await key('cancel').tap();assert.equal(await current(),'iot:confirm-power');
  await send({...live,tv:{status:'cast',volume:'0.3',muted:true}});
  assert.equal(await key('mute').getAttribute('aria-pressed'),'true');
  for(const k of keys)assert.equal(await key(k).isEnabled(),['quieter','louder','mute'].includes(k));
  assert.equal(await key('power').isEnabled(),false);
  await send({...live,canPower:false});
  assert.equal(await key('power').isVisible(),false);
  await key('remote').tap();assert.equal(await current(),'iot:remote');
  await key('history').tap();assert.equal(await current(),'iot:history');
  await send({...live,history:true});assert.equal(await key('ok').isVisible(),false);
  await key('history').tap();await send(live);assert.equal(await key('ok').isVisible(),true);
  for(const k of ['refresh','clock']){await key(k).tap();assert.equal(await current(),'iot:'+k)}
  await send({...live,clock:true});
  assert.equal(await page.locator('.city').count(),3);
  await page.locator('.iot-back').tap();
  assert.equal(await current(),'iot:panel');
  await send(live);
  await send({...live,tv:null,state:'closed'});
  assert.match(await page.locator('.status').innerText(),/확인 필요/);
  assert.equal(await page.locator('.meter strong').innerText(),'—');
  for(const k of [...keys,'power'])assert.equal(await key(k).isDisabled(),true);
  assert.match(await page.locator('.space b').innerText(),/닫혔/);
  for(let i=0;i<20;i++){
    await select(9);await send(live);
    assert.equal(await page.locator('#smart').count(),0);
    await select(10);await send(live);
    assert.equal(await page.locator('#smart').count(),1);
  }
  const remote=await browser.newPage({viewport:{width:422,height:940}});
  remote.on('pageerror',e=>errors.push(e.message));
  remote.setDefaultTimeout(2000);
  await remote.route('**/*',r=>r.abort());
  await remote.evaluate(()=>{
    window.chrome??={};window.calls=[];
    window.chrome.webview={postMessage:v=>window.calls.push(v),addEventListener:(_,f)=>window.emit=data=>f({data})};
  });
  await remote.setContent(read('TvRemote.html'));
  const post=data=>remote.evaluate(d=>window.emit(d),data);
  const messages=()=>remote.evaluate(()=>window.calls);
  const room={type:'remote',status:'on',search:true,cast:true,volume:.13,muted:false};
  const choice={type:'choice',video:{id:'AbcDE_f-012',title:'<img src=x>제주 바다'}};
  assert.deepEqual(await messages(),['ready']);
  await post(room);
  assert.equal(await remote.locator('#muteState').innerText(),'음소거 해제됨');
  assert.equal(await remote.locator('#sound').innerText(),'음량 13%');
  await remote.fill('#query','제주 바다: 산책');
  await remote.press('#query','Enter');
  assert.deepEqual(await messages(),['ready','pick:youtube:제주 바다: 산책']);
  await post(choice);
  assert.equal(await remote.locator('#selected').innerText(),choice.video.title);
  assert.equal(await remote.locator('img').count(),0);
  await post({...room,busy:true});
  assert.ok(await remote.isDisabled('#cast'));
  await post({...room,muted:true});
  assert.equal(await remote.locator('#muteState').innerText(),'음소거 중');
  await remote.evaluate(()=>document.querySelector('#cast').click());
  assert.equal((await messages()).length,2);
  await remote.click('#cast');
  assert.equal((await messages()).at(-1),'play:'+choice.video.id);
  assert.ok(await remote.isDisabled('#cast'));
  await post({...room,status:null});
  assert.ok(await remote.isDisabled('#cast')&&await remote.isDisabled('[data-key=play]'));
  await post({...room,status:'cast'});
  assert.ok(await remote.isDisabled('#cast')&&!await remote.isDisabled('[data-key=quieter]'));
  await post(room);
  await remote.selectOption('select','netflix');
  await remote.fill('#query','다큐');await remote.click('#find');
  assert.equal((await messages()).at(-1),'tv:netflix:다큐');
  assert.ok(await remote.isDisabled('#cast'));
  await remote.selectOption('select','ytmusic');await remote.fill('#query','재즈');await remote.click('#find');
  assert.equal((await messages()).at(-1),'pick:ytmusic:재즈');
  await remote.click('#screen');assert.equal((await messages()).at(-1),'menu');
  await post({type:'menu',show:true});
  assert.match(await remote.innerText('#screen'),/화면 닫기/);
  await remote.click('#find');
  assert.equal((await messages()).at(-1),'tv:ytmusic:재즈');
  assert.ok(!await remote.isVisible('#cast'));
  for(const [width,height] of [[448,940],[400,720]]){
    await remote.setViewportSize({width,height});
    assert.ok(await remote.locator('[data-key=play]').evaluate(e=>e.getBoundingClientRect().bottom<=innerHeight),'play visible with TV menu');
  }
  await remote.click('#screen');assert.equal((await messages()).at(-1),'menu');
  await post({type:'menu',show:false});
  assert.equal(await remote.innerText('#screen'),'TV 화면 보기');
  assert.equal(await remote.locator('[data-key=power]').count(),0);
  for(const s of [[422,940],[400,720],[355,600]]){
    await remote.setViewportSize({width:s[0],height:s[1]});
    assert.ok(await remote.evaluate(()=>document.documentElement.scrollWidth<=innerWidth),'remote overflow '+s);
  }
  const viewer=await browser.newPage();
  await viewer.route('**/*',r=>r.fulfill({contentType:'text/html; charset=utf-8',body:'<ytd-video-renderer><a href="/watch?v=AbcDE_f-012" id="thumbnail">사진</a><a id="video-title" href="/watch?v=AbcDE_f-012">제주 바다</a></ytd-video-renderer>'}));
  await viewer.addInitScript(()=>{window.chrome??={};window.calls=[];window.chrome.webview={postMessage:v=>window.calls.push(v)}});
  await viewer.addInitScript({content:read('TvResults.js')});
  await viewer.goto('https://www.youtube.com/results?search_query=test');
  await viewer.click('#thumbnail');
  assert.deepEqual(await viewer.evaluate(()=>window.calls),[{link:'https://www.youtube.com/watch?v=AbcDE_f-012',title:'제주 바다'}]);
  assert.equal(new URL(viewer.url()).pathname,'/results');
  console.log('PASS Ecovacs setup/view/back, Skydive selection, explicit cast only, volume/mute and offline gates');
  assert.deepEqual(errors,[]);
  console.log('PASS 10 ↔ 9 ×20, 4 scales, 17 TV keys, confirmation/cancel, QR, audio-only, stale, history, clock, curtains, SK and Skydive');
}finally{await browser.close()}
