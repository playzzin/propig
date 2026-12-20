// Exercise the dashboard's own navigation and touch handlers without launching a real shortcut.
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { createRequire } from 'node:module';

const { chromium } = createRequire(import.meta.url)('playwright-core');
const html = readFileSync(new URL('./Dashboard.html', import.meta.url), 'utf8')
  .replace('<!-- ALBUM -->',()=>readFileSync(new URL('./Album.html',import.meta.url),'utf8'));
const browser = await chromium.launch({executablePath:process.env.EDGE_TEST_CHROMIUM,headless:true});
try {
  const view = await browser.newPage({viewport:{width:2560,height:720},hasTouch:true});
  view.setDefaultTimeout(3000);
  const errors = [];
  view.on('pageerror', e => errors.push(e.message));
  await view.route('**/*', route => route.fulfill({contentType:'text/html',body:'<!doctype html>'}));
  const tiles=readFileSync(new URL('../monitor/tiles.html',import.meta.url),'utf8');
  let degrees=null;
  await view.route('http://127.0.0.1:17835/?view=compact',r=>r.fulfill({contentType:'text/html',body:tiles}));
  await view.route('http://127.0.0.1:17835/data',r=>r.fulfill({
    json:{time:Date.now(),cpu:33,gpu:22,cpuTemp:degrees,gpuTemp:51}
  }));
  await view.evaluate(() => {
    window.mountBriefing = () => ({dispose(){}});
    window.chrome ??= {};
    window.sent = [];
    window.chrome.webview = {
      postMessage: value => window.sent.push(value),
      addEventListener: (_, handler) => window.send = data => handler({data})
    };
  });
  await view.setContent(html);
  const send = data => view.evaluate(value => window.send(value), data);
  const buttons = view.locator('nav [data-num]');
  assert.deepEqual(await buttons.allTextContents(), Array.from({length:10}, (_,i)=>String(i+1)));
  let id = 0;
  async function select(page, title) {
    const tab = buttons.nth(page-1);
    assert.ok((await tab.getAttribute('title')).includes(title));
    await tab.tap();
    assert.equal(await view.evaluate(()=>window.sent.at(-1)), String(page));
    await send({type:'page',page,id:++id});
    await view.waitForFunction(value => window.sent.includes(value), 'shown:'+id+':'+page);
    assert.equal(await view.locator('nav [aria-current=true]').textContent(), String(page));
  }
  const frames = () => view.locator('main iframe').evaluateAll(items =>
    items.map(f=>new URL(f.src).pathname+new URL(f.src).search));
  const icons = {type:'icons',page:5,list:[7,8,9].map((unit,i)=>({
    unit,slot:i*2,ver:17,columns:5,rows:4,icons:{},labels:{},titles:{0:'Test '+unit},count:1
  }))};
  for (let pass=0; pass<2; pass++) {
    await select(2,'PC');
    assert.deepEqual(await frames(), ['/?view=compact','/network','/mixer']);
    const frame=view.frameLocator('main iframe').first();
    const rescue=frame.locator('.recover'),temp=frame.locator('.temp b').first();
    if(!pass){
      await rescue.waitFor({state:'visible',timeout:9000});
      assert.equal(await frame.locator('.temp b').nth(1).innerText(),'51');
      await rescue.evaluate(b=>b.click());
      assert.ok(!await view.evaluate(()=>window.sent.includes('cpu:temperature')));
      await rescue.tap();
      await view.waitForFunction(()=>window.sent.includes('cpu:temperature'));
      degrees=56.7;
      await rescue.waitFor({state:'hidden'});
      assert.equal(await temp.innerText(),'56.7');
      degrees=102.2;
    }else{
      await frame.getByText('102.2',{exact:true}).waitFor();
      assert.ok(await temp.evaluate(t=>t.closest('.temp').scrollWidth<=t.closest('.temp').clientWidth+1));
    }
    await select(3,'AI');
    assert.deepEqual(await frames(), ['/activity','/usage','/approvals']);
    await select(5,'웹앱');
    await send(icons);
    assert.equal(await view.locator('.pad').count(),3);
    assert.equal(await view.locator('.pad button').count(),60);
    for (const unit of [7,8,9]) {
      await view.getByRole('button',{name:'Test '+unit}).tap();
      assert.equal(await view.evaluate(()=>window.sent.at(-1)), 'key:'+unit+':0:17');
    }
    await select(6,'채팅');
    await send(icons);
    await send({...icons,page:2});
    assert.equal(await view.locator('main.chat').count(),1);
    assert.equal(await view.locator('main button, main iframe, main .pad').count(),0);
  }
  await select(7,'사진 앨범');
  assert.ok(await view.evaluate(()=>window.sent.includes('album:open')));
  const sources={type:'album',action:'sources',labels:['Wallpapers','카메라 전체'],googleIndex:0,index:0,total:9};
  const image=await view.evaluate(()=>document.createElement('canvas').toDataURL());
  const frame={type:'album',action:'frame',serial:1,pictures:[image,image]};
  await send(sources);await send(frame);
  await view.waitForFunction(()=>window.sent.includes('album:shown:1:2'));
  assert.equal(await view.locator('.ph-label b').innerText(),'Google 드라이브');
  assert.equal(await view.locator('.ph-label small').innerText(),'Wallpapers · 9장');
  assert.equal(await view.locator('.ph-mode').innerText(),'30초 간격');
  await view.locator('.ph-source').tap();
  await view.getByRole('button',{name:'OneDrive · 카메라 전체'}).tap();
  assert.equal(await view.evaluate(()=>window.sent.at(-1)),'album:pick:1');
  assert.equal(await view.locator('.ph-scene').count(),0);
  await send({...sources,index:1,total:0});
  assert.equal(await view.locator('.ph-label b').innerText(),'OneDrive 사진');
  await view.locator('.ph-source').tap();
  await view.getByRole('button',{name:'Google 드라이브 · Wallpapers'}).tap();
  assert.equal(await view.evaluate(()=>window.sent.at(-1)),'album:pick:0');
  await send({...sources,total:0});
  await send({...frame,serial:2,pictures:[],error:'folder'});
  assert.match(await view.locator('.ph-info').innerText(),/Google 드라이브/);
  await view.locator('.ph-retry').tap();
  assert.equal(await view.evaluate(()=>window.sent.at(-1)),'album:retry');
  await send(sources);await send({...frame,serial:3});
  await view.waitForFunction(()=>window.sent.includes('album:shown:3:2'));
  const loop='data:image/webp;base64,UklGRiwBAABXRUJQVlA4WAoAAAACAAAA/wkAzwIAQU5JTQYAAAD/////AABBTk1GegAAAAAAAAAAAP8JAM8CAGQAAAJWUDhMYgAAAC//ybMABxAR/Q8ISJL+7w+M6H/Gf/7zn//85z//+c9//vOf//znP//5z3/+85///Oc///nPf/7zn//85z//+c9//vOf//znP//5z3/+85///Oc///nPf/7zn//85z//+b8NQU5NRn4AAAAAAAAAAAD/CQDPAgBkAAAAVlA4TGUAAAAv/8mzAAdQ5CIXuf8BAUnS//2BEf3P+M9//vOf//znP//5z3/+85///Oc///nPf/7zn//85z//+c9//vOf//znP//5z3/+85///Oc///nPf/7zn//85z//+c9//vOf//znP/+3AQA=';
  await send({...frame,serial:4,pictures:[loop,loop]});
  await view.waitForFunction(()=>window.sent.includes('album:shown:4:2'));
  const clip=view.locator('.ph-motion img');
  assert.equal(await clip.count(),2);
  assert.equal(await view.locator('.ph-motion canvas.ph-mat').count(),2);
  assert.equal(await clip.first().evaluate(n=>n.naturalWidth===2560&&n.naturalHeight===720&&getComputedStyle(n).objectFit==='contain'),true);
  await view.locator('.ph-stage').tap();
  assert.equal(await view.locator('.ph-mode').innerText(),'현재 사진 반복');
  await view.locator('.ph-stage').tap();
  assert.equal(await view.locator('.ph-mode').innerText(),'30초 간격');
  await select(2,'PC');
  assert.equal(await view.locator('#photos').count(),0);
  console.log('PASS page 7 Google Drive, slideshow, album selection, reconnect and cleanup');
  assert.deepEqual(errors,[]);
  console.log('PASS PC 2, AI 3, web app taps 5, chat 6, no legacy keys or stale panels');
} finally {
  await browser.close();
}
