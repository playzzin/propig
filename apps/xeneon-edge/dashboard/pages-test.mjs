// Exercise the dashboard's own navigation and touch handlers without launching a real shortcut.
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { createRequire } from 'node:module';

const { chromium } = createRequire(import.meta.url)('playwright-core');
const html = readFileSync(new URL('./Dashboard.html', import.meta.url), 'utf8');
const browser = await chromium.launch({executablePath:process.env.EDGE_TEST_CHROMIUM,headless:true});
try {
  const view = await browser.newPage({viewport:{width:2560,height:720},hasTouch:true});
  view.setDefaultTimeout(3000);
  const errors = [];
  view.on('pageerror', e => errors.push(e.message));
  await view.route('**/*', route => route.fulfill({contentType:'text/html',body:'<!doctype html>'}));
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
  assert.deepEqual(errors,[]);
  console.log('PASS PC 2, AI 3, web app taps 5, chat 6, no legacy keys or stale panels');
} finally {
  await browser.close();
}
