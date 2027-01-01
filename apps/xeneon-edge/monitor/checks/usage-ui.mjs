// Headless checks only; all loopback responses are supplied by this test.
import { createRequire } from 'node:module';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
const { chromium } = createRequire(import.meta.url)('playwright-core');
const source=readFileSync(new URL('../usage.html',import.meta.url),'utf8');
const browser=await chromium.launch({executablePath:process.env.EDGE_TEST_CHROMIUM,headless:true});
const now=Date.UTC(2026,11,16,10,0,0);
const h=3600000;
const row=(id,used,reset=now+3*h)=>({id,used,reset});
const value=(...windows)=>({at:now,windows});
const live={now,checking:false,
  codex:value(row('7d',22,now+140*h),row('5h',99.8)),
  claude:value(row('5h',100),row('7d',53),row('7d_fable',77),row('7d_opus',40),row('7d_sonnet',2)),
  gemini:value(row('7d',0)),resets:{at:now,available:2,expirations:[now+200*h,now+240*h]},
  sources:Object.fromEntries(['codex','claude','gemini'].map(key=>[key,{status:'ok',checking:false,retryAt:now-1}]))
};
const requests=[],errors=[];
try{
  const page=await browser.newPage({viewport:{width:822,height:720},hasTouch:true});
  await page.clock.setFixedTime(new Date(now));
  page.on('pageerror',e=>errors.push(e.message));
  let payload=live;
  await page.route('**/*',async route=>{
    const {pathname,search,origin}=new URL(route.request().url());
    assert.equal(origin,'http://127.0.0.1:17835');
    if(pathname==='/usage')return route.fulfill({contentType:'text/html; charset=utf-8',body:source});
    assert.equal(pathname,'/usage/data');
    assert.equal(route.request().headers()['x-edge-widget'],'usage');
    requests.push(search);
    return route.fulfill({json:payload});
  });
  const url='http://127.0.0.1:17835/usage';
  const codex=page.locator('[data-provider="codex"]'),claude=page.locator('[data-provider="claude"]');
  const fits=async()=>{
    const overflow=await page.locator('.card:visible,.row:visible,header:visible,footer:visible').evaluateAll(nodes=>
      nodes.filter(n=>n.scrollWidth>n.clientWidth+1||n.scrollHeight>n.clientHeight+1).map(n=>[n.className,n.clientWidth,n.scrollWidth,n.clientHeight,n.scrollHeight]));
    assert.deepEqual(overflow,[]);
  };
  await page.goto(url);
  await page.getByText('초기화권 2장',{exact:true}).first().waitFor();
  assert.match(await codex.innerText(),/78%/);
  assert.match(await codex.innerText(),/<1%/);
  assert.match(await claude.innerText(),/5시간 소진\s*0%/);
  assert.match(await codex.innerText(),/5시간 주의/);
  assert.match(await page.locator('[data-provider="gemini"]').innerText(),/100%/);
  for(const [width,height] of [[822,720],[823,720],[540,480],[410,360],[840,560]]){
    await page.setViewportSize({width,height});
    await fits();
    await claude.tap();
    assert.equal(await page.locator('.measure').count(),5);
    await page.locator('.measure').last().scrollIntoViewIfNeeded();
    await fits();
    await page.locator('#back').tap();
    await codex.tap();
    await fits();
    assert.match(await page.locator('#tickets').innerText(),/만료/);
    await page.keyboard.press('Escape');
  }
  await codex.tap();
  await page.locator('#refresh').tap();
  await page.waitForLoadState('networkidle');
  assert.deepEqual(requests,['','?refresh=codex']);
  await page.locator('#back').tap();
  payload={...live,codex:null,claude:null,resets:null,sources:{codex:{status:'login'},claude:{status:'off'}}};
  await page.reload();
  await page.getByText('자동 확인이 꺼져 있어요').waitFor();
  assert.doesNotMatch(await codex.innerText(),/0%|0장/);
  await claude.tap();
  assert.match(await page.locator('#detail').innerText(),/상태줄/);
  await page.locator('#back').tap();
  payload={...live,codex:value(row('7d',80,now-1)),resets:{at:now,available:0,expirations:[]}};
  await page.reload();
  await page.getByText('초기화권 0장',{exact:true}).first().waitFor();
  assert.doesNotMatch(await codex.innerText(),/20%/);
  payload={...live,resets:{at:now,available:1,expirations:[now-1]}};
  await page.reload();
  await page.getByText('초기화권 미확인',{exact:true}).first().waitFor();
  assert.doesNotMatch(await codex.innerText(),/1장|0장/);
  assert.deepEqual(errors,[]);
  console.log('PASS 5 viewport sizes, provider details, secondary limits, refresh, offline states and reset credits');
}finally{await browser.close()}
