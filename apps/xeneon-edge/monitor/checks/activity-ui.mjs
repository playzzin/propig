// Browser-only touch regressions. No windows, user sessions or providers are accessed.
import { createRequire } from 'node:module';
import { readFileSync } from 'node:fs';
import assert from 'node:assert/strict';
const { chromium }=createRequire(import.meta.url)('playwright-core');
const source=readFileSync(new URL('../activity.html',import.meta.url),'utf8');
const browser=await chromium.launch({executablePath:process.env.EDGE_TEST_CHROMIUM,headless:true});
const now=Date.UTC(2026,11,12,9,15,0);
const task=(state,project,title,phase='',since=now-137000,at=now)=>({state,project,title,phase,since,at});
const row=(state,...tasks)=>({status:{state},tasks});
const first=task('working','demo','제논엣지 실시간 작업 현황판','edit');
const second=task('working','design','위젯 테두리 확인','test',now-360000);
const data={now,codex:row('working',first,second),claude:row('idle',task('idle','planner','할 일 목록 표시 개선','','',now-86400000)),
 gemini:row('idle',task('idle','examples','','','',now-5000),task('idle','prototype','작업 공간 레이아웃 점검','','',now-185000000))};
const errors=[];
try{
 const page=await browser.newPage({viewport:{width:822,height:720},hasTouch:true});
 page.setDefaultTimeout(4000);
 await page.clock.setFixedTime(new Date(now));
 page.on('pageerror',e=>errors.push(e.message));
 const url='http://127.0.0.1:17835/activity';
 await page.route('**/*',route=>{
  if(route.request().url()===url)return route.fulfill({contentType:'text/html; charset=utf-8',body:source});
  assert.equal(route.request().url(),url+'/tasks');
  assert.equal(route.request().headers()['x-edge-widget'],'tasks');
  return route.fulfill({json:data});
 });
 await page.addInitScript(()=>{
  const events=new EventTarget();
  window.commands=[];
  window.reply=data=>events.dispatchEvent(new MessageEvent('message',{data}));
  events.postMessage=m=>{
   if(m.action==='probe'){
    window.reply({type:'windows',apps:[{app:'codex',count:1},{app:'claude',count:2},{app:'gemini',count:0,canOpen:true}]});
   }else window.commands.push(m);
  };
  window.chrome=window.chrome||{};
  window.chrome.webview=events;
 });
 const codex=page.locator('[data-provider=codex]'),claude=page.locator('[data-provider=claude]'),ide=page.locator('[data-provider=gemini]');
 const fits=async()=>{
  const bad=await page.locator('.card:visible,.jump:visible,.top:visible,.meta:visible,.task:visible,header:visible,footer:visible').evaluateAll(nodes=>
   nodes.filter(n=>n.scrollWidth>n.clientWidth+2||n.scrollHeight>n.clientHeight+2).map(n=>[n.className,n.clientWidth,n.scrollWidth,n.clientHeight,n.scrollHeight]));
  assert.deepEqual(bad,[]);
  assert.equal(await page.locator('.jump:visible').evaluateAll(nodes=>nodes.every(n=>{
   const more=n.nextElementSibling.getBoundingClientRect(),action=n.querySelector('.action').getBoundingClientRect();
   return more.left>=action.right&&more.top>=n.querySelector('.name').getBoundingClientRect().bottom-2;
  })),true);
 };
 const respond=status=>page.evaluate(status=>window.reply({type:'result',status}),status);
 const command=()=>page.evaluate(()=>window.commands.at(-1));
 await page.goto(url);
 await codex.getByText(first.title).waitFor();
 assert.match(await codex.innerText(),/코드 수정 중/);
 assert.match(await ide.innerText(),/최근/);
 assert.match(await ide.innerText(),/앱 열기/);
 assert.match(await ide.innerText(),/레이아웃/);
 assert.match(await codex.innerText(),/02:17/);
 if(process.env.EDGE_ACTIVITY_PREVIEW)await page.screenshot({path:process.env.EDGE_ACTIVITY_PREVIEW});
 for(const [width,height] of [[822,720],[688,602],[415,366],[1024,720]]){
  await page.setViewportSize({width,height});
  await fits();
 }
 await page.setViewportSize({width:822,height:720});
 await codex.locator('.jump').evaluate(n=>n.click());
 assert.equal(await command(),undefined);
 await codex.locator('.jump').tap();
 assert.equal((await command()).app,'codex');
 assert.equal((await command()).action,'focus');
 await respond('focused');
 assert.match(await page.locator('#toast').innerText(),/이동했어요/);
 await codex.locator('.more').tap();
 await fits();
 assert.equal(await page.locator('.task').count(),2);
 await page.locator('.task').last().tap();
 assert.equal((await command()).project,'design');
 await respond('focused');
 await claude.locator('.jump').tap();
 await page.evaluate(()=>window.reply({type:'choices',app:'claude',options:[{key:'a',index:1},{key:'b',index:2,minimized:true}]}));
 await page.locator('.task').last().tap();
 assert.equal((await command()).choice,'b');
 await respond('changed');
 await page.locator('#back').tap();
 await ide.locator('.jump').tap();
 assert.equal((await command()).app,'gemini');
 assert.equal((await command()).action,'open');
 await respond('unconfirmed');
 assert.match(await page.locator('#toast').innerText(),/확인하지 못했어요/);
 const one={...first,chatKey:'A'.repeat(32)},two={...first,chatKey:'B'.repeat(32)};
 const replace=async items=>page.evaluate(d=>{window.receive(d);window.render()},items);
 await replace({...data,codex:row('working',one,two)});
 await codex.locator('.jump').tap();
 assert.deepEqual(await command(),{action:'conversation',app:'codex',chatKey:one.chatKey});
 await respond('routed');
 await codex.locator('.more').tap();
 await fits();
 const tasks=page.locator('.task');
 for(const [index,item] of [[1,two],[0,one],[1,two]]){
  await tasks.nth(index).tap();
  assert.deepEqual(await command(),{action:'conversation',app:'codex',chatKey:item.chatKey});
  await respond('routed');
  assert.equal(await tasks.nth(index).getAttribute('data-picked'),'true');
  assert.equal(await page.locator('.task[data-picked=true]').count(),1);
 }
 // Identical visible metadata, different order on a poll.
 await replace({...data,codex:row('working',two,one)});
 await tasks.first().tap();
 assert.equal((await command()).chatKey,two.chatKey);
 await respond('expired');
 assert.match(await page.locator('#toast').innerText(),/만료/);
 assert.equal(await tasks.count(),2);
 await page.locator('#back').tap();
 await replace({...data,claude:row('idle',{...one,state:'idle'})});
 await claude.locator('.jump').tap();
 assert.deepEqual(await command(),{action:'conversation',app:'claude',chatKey:one.chatKey});
 await respond('routed');
 await replace(data);
 data.codex=row('approval',task('approval','sample'.repeat(6),'A'.repeat(48)),task('done','demo',first.title));
 data.claude=row('input',task('input','demo','<img src=x onerror=alert()>'));
 data.gemini=row('working',task('working','prototype','screen','analysis',now-37640000));
 await page.evaluate(d=>{window.receive(d);window.render()},data);
 await fits();
 assert.equal(await page.locator('img').count(),0);
 assert.match(await codex.innerText(),/승인 대기/);
 assert.match(await ide.innerText(),/분석 중/);
 assert.match(await page.locator('#toast').innerText(),/완료/);
 data.codex=row('idle');
 data.claude={...row('idle',task('idle','old','past project')),openProject:'not-a-unique-window'};
 data.codex.openProject='workspace';
 await page.evaluate(d=>{window.receive(d);window.render()},data);
 assert.match(await codex.innerText(),/최근 작업 없음/);
 assert.match(await codex.innerText(),/열린 폴더 · workspace/);
 assert.doesNotMatch(await claude.innerText(),/not-a-unique-window/);
 await page.clock.setFixedTime(new Date(now+20000));
 await page.evaluate(()=>window.render());
 assert.match(await codex.innerText(),/연결 대기/);
 assert.doesNotMatch(await ide.innerText(),/screen/);
 assert.deepEqual(errors,[]);
 console.log('PASS activity layout, touch, selection, focus results, safety, stale and empty states');
}finally{await browser.close()}
