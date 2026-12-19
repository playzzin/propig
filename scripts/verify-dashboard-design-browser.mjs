import assert from 'node:assert/strict';
import {readFile} from 'node:fs/promises';
import {tmpdir} from 'node:os';
import {join} from 'node:path';
import {chromium} from 'playwright-core';
import {createStaticExportServer} from './serve-static-export.mjs';
const apk = JSON.parse(await readFile('public/downloads/android/manifest.json', 'utf8')).shop;
const server=await createStaticExportServer('.next-static-export');
await new Promise(r=>server.listen(0,'127.0.0.1',r));
const base=`http://127.0.0.1:${server.address().port}`;
const browser=await chromium.launch({executablePath:process.env.CHROME_PATH,chromiumSandbox:process.platform === 'win32'});
const localOnly = route => new URL(route.request().url()).origin === base ? route.continue() : route.abort();
try{
 for(const width of [1440,390])for(const reducedMotion of ['no-preference','reduce']){
  const context=await browser.newContext({viewport:{width,height:1000},reducedMotion,serviceWorkers:'block'});
  await context.route('**/*', localOnly);
  await context.addInitScript(()=>{if(!localStorage.getItem('propig:installed-apps:v1'))localStorage.setItem('propig:installed-apps:v1',JSON.stringify(['memos','habit','todo','bucket']));});
  await context.addInitScript(()=>localStorage.setItem('propig:widget-layout:v1',JSON.stringify({order:['bucket','memo','habit','todo'],hidden:['bucket']})));
  const page=await context.newPage(),errors=[];page.on('pageerror',e=>errors.push(e.message));
  await page.goto(base+'/propig',{waitUntil:'domcontentloaded'});
  const shell=page.locator('[data-dashboard-design="calm"]:visible');await shell.waitFor();
  for (const name of ['메모장 숨기기','습관 트래커 숨기기','할일 일정표 숨기기']) {
    const hideButton = shell.getByRole('button',{name,exact:true});
    await hideButton.waitFor();
    assert.equal(await hideButton.count(),1);
  }
  assert.equal(await shell.getByText('버킷리스트',{exact:true}).count(),0);
  await page.waitForFunction(()=>document.querySelector('[data-dashboard-design="calm"]')?.getAnimations({subtree:true}).every(a=>a.effect?.getTiming().iterations===Infinity||a.playState==='finished'));
  assert.equal(await shell.getByRole('heading',{level:1}).textContent(),'그뚠웹');
  const title=await shell.getByRole('heading',{level:1}).boundingBox();assert(title.y<500,'main title must lead first viewport');
  assert(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth+1&&document.body.scrollWidth<=innerWidth+1));
  if(reducedMotion==='reduce')assert.equal(await shell.evaluate(el=>el.getAnimations({subtree:true}).filter(a=>a.playState==='running').length),0);
  await shell.getByRole('button',{name:'메모장 숨기기',exact:true}).click();
  await shell.getByRole('button',{name:'메모장',exact:true}).click();
  await shell.getByRole('button',{name:'메모장 숨기기',exact:true}).waitFor();
  await shell.evaluate(async el=>{await Promise.all(el.getAnimations({subtree:true}).filter(a=>a.effect?.getTiming().iterations!==Infinity).map(a=>a.finished.catch(()=>{})));});
  const dragHandle=shell.getByRole('button',{name:'메모장',exact:true});
  // Start with the active widget at the top of its scroll surface so the next
  // mobile widget is a visible keyboard target rather than an auto-scroll step.
  await dragHandle.evaluate(el=>el.scrollIntoView({block:'start',behavior:'instant'}));
  await dragHandle.focus();await page.keyboard.press('Space');
  await page.waitForFunction(()=>document.activeElement?.getAttribute('aria-pressed')==='true');
  // Tall mobile widgets may consume a keyboard step to scroll before moving.
  // Keep the destination and persisted-order assertions; allow bounded steps.
  let reachedNextWidget=false;
  for(let step=0;step<4&&!reachedNextWidget;step++){
    await page.keyboard.press(width===390?'ArrowDown':'ArrowRight');
    reachedNextWidget=await page.waitForFunction(()=>[...document.querySelectorAll('[role="status"]')].some(e=>e.textContent?.includes('droppable area habit')),undefined,{timeout:1500}).then(()=>true,()=>false);
  }
  assert(reachedNextWidget,'keyboard drag must reach the next widget');
  await page.keyboard.press('Space');
  await page.waitForFunction(()=>JSON.parse(localStorage.getItem('propig:widget-layout:v1')||'{}').order?.[0]!=='memo');
  assert(!await page.evaluate(()=>JSON.parse(localStorage.getItem('propig:widget-layout:v1')||'{}').order.includes('bucket')));
  await shell.getByRole('button',{name:'초기화',exact:true}).click();
  await page.waitForFunction(()=>JSON.parse(localStorage.getItem('propig:widget-layout:v1')||'{}').order?.[0]==='memo');
  const reset=shell.getByRole('button',{name:'초기화',exact:true});await page.keyboard.press('Tab');await reset.focus();
  assert(await reset.evaluate(el=>getComputedStyle(el).outlineStyle!=='none'),'visible keyboard focus');
  await shell.evaluate(el=>el.scrollTop=0);
  await page.screenshot({path:join(tmpdir(),`propig-calm-${width}-${reducedMotion}.png`)});
  const dashboardName = await shell.getByRole('heading', { level: 1 }).innerText();
  const apkLabel = dashboardName === '그뚠웹' ? apk.label : dashboardName;
  const download = shell.getByRole('link', { name: apkLabel + ' APK 다운로드', exact: true });
  await download.scrollIntoViewIfNeeded();assert(await download.isVisible());
  assert.equal(await download.getAttribute('href'), '/downloads/android/' + apk.file);
  assert.equal(await download.getAttribute('download'), apk.file);
  assert(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth+1));assert.deepEqual(errors,[]);
  console.log(`PASS ${width}/${reducedMotion}: retired layout row skipped, remaining widgets, hide/restore, focus, current theme, scroll to APK, no pageerror`);
  await context.close();
 }
 // The HTML can be days older than the browser, including in the Windows main window.
 // Exercise a different date without changing the clock of the machine running the build.
 for (const windows of [false, true]) {
  const context = await browser.newContext({
    timezoneId: 'Asia/Seoul', viewport: { width: windows ? 1120 : 390, height: 760 },
    serviceWorkers: 'block',
  });
  try {
    await context.route('**/*', localOnly);
    if (windows) {
      await context.addInitScript(() => {
        // Accept only the initial ready message. No account or token is supplied.
        const webview = new EventTarget();
        window.dashboardReadyCount = 0;
        webview.postMessage = message => {
          if (message?.type === 'workspace-ready' && message.version === 1 && message.requestId) window.dashboardReadyCount++;
        };
        Object.defineProperty(window.chrome ??= {}, 'webview', { value: webview });
      });
    }
    const page = await context.newPage();
    const errors = [];
    page.on('pageerror', error => errors.push(error.message));
    await page.clock.install({ time: new Date('2028-02-28T14:55:00Z') });
    await page.goto(base + '/propig' + (windows ? '?windows=dashboard' : ''), { waitUntil: 'domcontentloaded' });
    if (windows) {
      await page.getByText('그뚠뎃 계정을 확인하는 중', { exact: true }).waitFor();
      await page.waitForFunction(() => window.dashboardReadyCount > 0);
      assert.equal(await page.evaluate(() => window.dashboardReadyCount), 1);
    } else {
      const date = page.locator('[data-dashboard-design="calm"] [data-widget-part="date"]');
      await date.filter({ hasText: '2월 28일 월요일' }).waitFor();
      await page.clock.fastForward(6 * 60 * 1000);
      await date.filter({ hasText: '2월 29일 화요일' }).waitFor();
    }
    assert.deepEqual(errors, []);
    console.log('PASS dashboard date hydration and ' + (windows ? 'Windows session handshake' : 'KST midnight rollover'));
  } finally {
    await context.close();
  }
 }
}finally{await browser.close();server.closeAllConnections();await new Promise(r=>server.close(r));}
