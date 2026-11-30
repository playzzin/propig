import assert from 'node:assert/strict';
import { access, mkdir, writeFile } from 'node:fs/promises';
import { setTimeout as sleep } from 'node:timers/promises';
import path from 'node:path';
import { chromium } from 'playwright-core';
import axe from 'axe-core';

const base = process.env.BASE_URL || 'http://localhost:3002';
const output = path.resolve(process.env.OUTPUT_DIR ? path.join(process.env.OUTPUT_DIR, 'sequence') : '.tmp-product-motion-v7');
const productPath = '/corp/company/product-introduction';
const resellerLinkName = '그뚠이 광고 4편 보기';
const resellerAds = [
  { id: 'naver', image: 'chair', dialogue: '자, 앉아 보겠습니다.' },
  { id: 'coupang', image: 'shirt', dialogue: '다음 방송은 좀 차려입고.' },
  { id: 'aliexpress', image: 'television', dialogue: '이번 단추는 전원입니다.' },
  { id: 'temu', image: 'vacuum', dialogue: '뒷정리는 얘가 맡습니다.' },
];
const resellerEntryPath = id => `${productPath}?ad=${id}#reseller-film`;
// This independent expectation describes the requested public journey, rather
// than importing the implementation's sequence and testing it against itself.
const steps = [
  { id: 'project-web', label: '웹 개발', chapter: 0, variant: 0, duration: 4_500 },
  { id: 'project-app', label: '앱 개발', chapter: 0, variant: 1, duration: 4_500 },
  { id: 'project-iot', label: 'IoT 센서', chapter: 0, variant: 2, duration: 4_500 },
  { id: 'project-erp', label: 'ERP 개발', chapter: 0, variant: 3, duration: 4_500 },
  { id: 'project-data', label: '데이터 개발', chapter: 0, variant: 4, duration: 4_500 },
  { id: 'project-error', label: '연쇄 오류', chapter: 0, variant: 5, duration: 4_500 },
  { id: 'project-crash', label: '와장창', chapter: 0, variant: 6, duration: 4_500 },
  { id: 'project-analog', label: '아날로그 복귀', chapter: 0, variant: 7, duration: 4_500 },
  { id: 'payroll-documents', label: '급여·거래', chapter: 1, variant: 1 },
  { id: 'contract-documents', label: '계약·발주', chapter: 1, variant: 2 },
  { id: 'report-documents', label: '보고·증명', chapter: 1, variant: 3 },
  { id: 'tax-invoice', label: '세금계산서 발행', chapter: 1, variant: 4, flow: 'tax-invoice' },
  { id: 'payroll-transfer', label: '급여이체', chapter: 1, variant: 5, flow: 'payroll' },
  { id: 'kakao', label: '카카오톡 발송', chapter: 1, variant: 6, flow: 'kakao' },
  { id: 'pg-payment', label: 'PG 결제 연결', chapter: 1, variant: 7, flow: 'pg-payment' },
  { id: 'browser-agent', label: '브라우저 자동화', chapter: 1, variant: 8, flow: 'browser' },
  { id: 'task-agent', label: '에이전트 봇', chapter: 1, variant: 9, flow: 'agent' },
  { id: 'youtube', label: 'YouTube 영상', chapter: 2, channel: 'youtube', duration: 24_000 },
  { id: 'tiktok', label: 'TikTok 영상', chapter: 2, channel: 'tiktok', duration: 15_000 },
  { id: 'blog', label: '블로그 콘텐츠', chapter: 2, channel: 'blog', duration: 24_000 },
  { id: 'instagram', label: 'Instagram 웹툰', chapter: 2, channel: 'instagram', duration: 48_000 },
  { id: 'content-sales', label: '생성형 콘텐츠 판매', chapter: 3, variant: 0 },
  { id: 'naver', label: '네이버스토어', chapter: 3, variant: 1, platform: 'naver' },
  { id: 'coupang', label: '쿠팡파트너스', chapter: 3, variant: 1, platform: 'coupang' },
  { id: 'aliexpress', label: '알리익스프레스', chapter: 3, variant: 1, platform: 'aliexpress' },
  { id: 'temu', label: '테무', chapter: 3, variant: 1, platform: 'temu' },
];
const indexFor = id => steps.findIndex(step => step.id === id);
assert.equal(steps.reduce((sum, step) => sum + (step.duration || 12_000), 0), 315_000);
const candidates = [process.env.CHROME_PATH, 'C:/Program Files/Google/Chrome/Application/chrome.exe', 'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe', '/usr/bin/chromium'].filter(Boolean);
let executablePath;
for (const candidate of candidates) {
  try { await access(candidate); executablePath = candidate; break; } catch { /* Try an installed browser. */ }
}
assert.ok(executablePath, 'Set CHROME_PATH to an installed Chromium browser.');
await mkdir(output, { recursive: true });
const browser = await chromium.launch({ executablePath, headless: true });
const results = [];

function captureErrors(page) {
  const errors = [];
  page.on('pageerror', error => errors.push(error.message));
  page.on('console', message => {
    if (message.type() === 'error' && /hydration|hydrated|server rendered|Minified React|did not match|route-error/i.test(message.text())) errors.push(message.text());
  });
  return errors;
}

// Node's clock remains real while the page clock is paused. This also allows
// React's MessageChannel work to commit between deterministic RAF boundaries.
async function attribute(locator, name, expected) {
  let state;
  for (let attempt = 0; attempt < 50; attempt++) {
    // Streaming may briefly keep an additional hidden server tree until hydration completes.
    state = await locator.evaluateAll((elements, attributeName) => ({
      count: elements.length,
      value: elements.length === 1 ? elements[0].getAttribute(attributeName) : null,
    }), name);
    if (state.count === 1 && state.value === String(expected)) return;
    await sleep(80);
  }
  assert.equal(state.count, 1, 'Hydration leaves exactly one active showcase.');
  assert.equal(state.value, String(expected), `${name} reaches ${expected}.`);
}

async function playback(showcase, playing) {
  const button = showcase.getByRole('button', { name: playing ? '쇼릴 재생' : '쇼릴 일시정지', exact: true });
  if (await button.count()) await button.click();
}

async function assertStep(showcase, index) {
  const expected = steps[index];
  const duration = expected.duration ?? 12_000;
  await attribute(showcase, 'data-step', index);
  assert.equal(await showcase.getAttribute('data-step-id'), expected.id);
  assert.equal(await showcase.getAttribute('data-chapter'), String(expected.chapter));
  assert.equal((await showcase.locator('[data-current-step-label]').innerText()).trim(), expected.label);
  assert.equal((await showcase.locator('[data-next-step-label]').innerText()).trim(), steps[(index + 1) % steps.length].label);
  const sceneSeconds = String(Math.floor(duration / 1000)).padStart(2, '0');
  assert.equal(await showcase.locator('[data-product-header]').getByText(new RegExp(`^\\d{2}:\\d{2} / 00:${sceneSeconds}$`)).count(), 1, `${expected.id} displays its scene duration.`);
  if (expected.chapter === 2) {
    const studio = showcase.locator('[data-content-studio]');
    assert.equal(await studio.getAttribute('data-content-channel'), expected.channel);
    assert.equal(await studio.getByRole('tab', { selected: true }).count(), 1);
  } else {
    const explorer = showcase.locator('[data-service-explorer]');
    assert.equal(await explorer.getAttribute('data-service-variant'), String(expected.variant));
    if (expected.chapter === 1) {
      assert.equal(await explorer.getAttribute('data-automation-category'), expected.variant < 4 ? 'documents' : expected.variant < 8 ? 'integrations' : 'agents');
      if (expected.flow) assert.equal(await explorer.locator(`[data-automation-flow="${expected.flow}"]`).count(), 1);
      else assert.equal(await explorer.locator('[data-document-title]').evaluateAll(items => new Set(items.map(item => item.dataset.documentTitle)).size), 6);
    }
    if (expected.platform) {
      assert.equal(await explorer.locator(`[data-commerce-option="${expected.platform}"]`).getAttribute('aria-pressed'), 'true');
      assert.equal(await explorer.locator('[data-commerce-platform]').getAttribute('data-commerce-platform'), expected.platform);
    }
  }
  return { index, ...expected, duration };
}

async function tick(page, milliseconds) {
  await page.clock.fastForward(milliseconds);
  await page.clock.runFor(32);
  await sleep(80);
}

async function waitForProductAnchor(page, target) {
  await page.waitForFunction(id => {
    const main = document.querySelector('main#content-area');
    const section = document.getElementById(id);
    if (!main?.contains(section)) return false;
    const bounds = section.getBoundingClientRect();
    const offset = bounds.top - main.getBoundingClientRect().top;
    return bounds.height > 0 && offset >= -2 && offset <= 48;
  }, target);
}

async function verifyPublicAnchors(page, mobile) {
  const activate = link => mobile ? link.tap() : link.click();
  // The server renders links before Next hydrates its route history.
  const waitForRouter = () => page.waitForFunction(() => window.history.state?.__NA === true);
  const home = await page.goto(new URL('/corp', base).href, { waitUntil: 'domcontentloaded' });
  assert.equal(home?.status(), 200);
  await waitForRouter();
  await activate(page.locator(`main#content-area:visible a[href="${productPath}"]:visible`));
  await page.waitForURL(new URL(productPath, base).href);
  await waitForProductAnchor(page, 'product-business-panorama');

  const company = await page.goto(new URL('/corp/company/introduction', base).href, { waitUntil: 'domcontentloaded' });
  assert.equal(company?.status(), 200);
  await waitForRouter();
  const executionPath = `${productPath}#company-introduction-execution`;
  await activate(page.locator(`main#content-area:visible a[href="${executionPath}"]:visible`));
  await page.waitForURL(new URL(executionPath, base).href);
  await waitForProductAnchor(page, 'company-introduction-execution');
  await page.reload({ waitUntil: 'domcontentloaded' });
  await waitForRouter();
  await waitForProductAnchor(page, 'company-introduction-execution');

  await page.goto(new URL(`${productPath}#product-business-panorama`, base).href, { waitUntil: 'domcontentloaded' });
  await waitForProductAnchor(page, 'product-business-panorama');

  const automationUrl = new URL(`${productPath}#automation`, base).href;
  // Load the direct category URL as a document. The preceding fragment-only
  // navigation can still be committing Next's history state in development.
  await page.goto('about:blank');
  const automation = await page.goto(automationUrl, { waitUntil: 'domcontentloaded' });
  assert.equal(automation?.status(), 200);
  const currentTab = page.locator('#product-category-tab-automation[aria-selected="true"]:visible');
  await currentTab.waitFor();
  await waitForProductAnchor(page, 'product-catalog');
  await activate(page.locator('#product-category-tab-partner:visible'));
  await page.waitForURL(new URL(`${productPath}#partner`, base).href);
  await page.goBack();
  await page.waitForURL(automationUrl);
  await currentTab.waitFor();
  await waitForProductAnchor(page, 'product-catalog');

  return ['product-business-panorama', 'company-introduction-execution', 'automation'];
}

async function firstViewport(page, selectors) {
  const snapshot = await page.waitForFunction(selectors => {
    const bounds = [];
    for (const selector of selectors) {
      const element = document.querySelector(selector);
      const main = element?.closest('main#content-area');
      if (!main || !element.checkVisibility()) return false;
      const box = element.getBoundingClientRect();
      const area = main.getBoundingClientRect();
      if (box.width <= 0 || box.height <= 0 || box.left < Math.max(0, area.left) - 2 || box.top < Math.max(0, area.top) - 2
        || box.right > Math.min(innerWidth, area.right) + 2 || box.bottom > Math.min(innerHeight, area.bottom) + 2) return false;
      bounds.push({ top: Math.round(box.top), bottom: Math.round(box.bottom), width: Math.round(box.width) });
    }
    return bounds;
  }, selectors, { timeout: 10_000 });
  try { return await snapshot.jsonValue(); } finally { await snapshot.dispose(); }
}

async function firstResellerFrame(page, ad, reducedMotion = false) {
  const player = page.locator(`#product-business-panorama[data-step-id="${ad.id}"]:visible`);
  const film = player.locator(`#reseller-film [data-commerce-platform="${ad.id}"]`);
  const figure = `#reseller-film [data-commerce-platform="${ad.id}"]`;
  await film.waitFor();
  // Observe the untouched viewport. The test must not scroll the film or caption into view.
  const [image, dialogue] = await firstViewport(page, [`${figure} [data-reseller-viewport]`, `${figure} [data-reseller-dialogue]`]);
  assert.equal(await player.locator('#reseller-film [data-reseller-shot="0"]').getAttribute('aria-pressed'), 'true');
  assert.equal((await film.locator('[data-reseller-dialogue]').innerText()).trim(), ad.dialogue);
  if (reducedMotion) {
    const frame = film.locator('img[data-reseller-frame="0"]');
    assert.equal(await frame.evaluate(async image => {
      await image.decode();
      return new URL(image.currentSrc).pathname;
    }), `/images/corp/products/commerce/reel-${ad.image}.webp`);
    assert.equal(await film.locator('video:visible').count(), 0);
    assert.equal(await player.getAttribute('data-running'), 'false');
    return { image, dialogue };
  }
  const video = film.locator(`video[data-reseller-video="${ad.id}"]`);
  await video.waitFor();
  const playing = await page.waitForFunction(id => {
    const video = document.querySelector(`video[data-reseller-video="${id}"]`);
    if (!video || video.paused || video.readyState < 2 || !video.videoWidth || getComputedStyle(video).opacity !== '1') return false;
    return { source: new URL(video.currentSrc).pathname, elapsed: video.currentTime, duration: video.duration };
  }, ad.id);
  const { source, elapsed, duration } = await playing.jsonValue();
  await playing.dispose();
  assert.equal(source, `/videos/corp/reseller-${ad.image}-motion.mp4`);
  assert.ok(elapsed < 3 && Math.abs(duration - 12) < .5, 'The ad starts with its first shot and decodes as a full episode.');
  const progressing = await page.waitForFunction(({ id, elapsed }) => {
    const video = document.querySelector(`video[data-reseller-video="${id}"]`);
    return video && !video.paused && getComputedStyle(video).opacity === '1' && video.currentTime > elapsed + 0.2 && video.currentTime;
  }, { id: ad.id, elapsed });
  const advancedTo = await progressing.jsonValue();
  await progressing.dispose();
  return { image, dialogue, elapsed, advancedTo };
}

async function verifyResellerEntry(browser, viewport, mobile) {
  const options = { viewport, isMobile: mobile, hasTouch: mobile };
  const cold = {};
  for (const ad of resellerAds) {
    const page = await browser.newPage(options);
    const errors = captureErrors(page);
    try {
      const response = await page.goto(new URL(resellerEntryPath(ad.id), base).href, { waitUntil: 'domcontentloaded' });
      assert.equal(response?.status(), 200);
      const opened = await firstResellerFrame(page, ad);
      const reload = await page.reload({ waitUntil: 'domcontentloaded' });
      assert.equal(reload?.status(), 200);
      const reloaded = await firstResellerFrame(page, ad);
      cold[ad.id] = { opened, reloaded };
      await page.screenshot({ path: path.join(output, `reseller-${ad.id}-${viewport.width}.png`) });
      assert.deepEqual(errors, []);
    } catch (error) {
      await page.screenshot({ path: path.join(output, `reseller-${ad.id}-failure-${viewport.width}.png`) }).catch(() => {});
      throw error;
    } finally { await page.close(); }
  }

  const page = await browser.newPage(options);
  const errors = captureErrors(page);
  try {
    const firstAd = resellerAds[0];
    const defaultUrl = new URL(`${productPath}#product-business-panorama`, base).href;
    const firstAdPath = resellerEntryPath(firstAd.id);
    const entryUrl = new URL(firstAdPath, base).href;
    const original = await page.goto(defaultUrl, { waitUntil: 'domcontentloaded' });
    assert.equal(original?.status(), 200);
    const showcase = page.locator('#product-business-panorama:visible');
    await attribute(showcase, 'data-step-id', 'project-web');
    assert.equal(await showcase.locator('#reseller-film').count(), 0);
    const entryLink = showcase.getByRole('link', { name: resellerLinkName, exact: true });
    assert.equal(await entryLink.getAttribute('href'), firstAdPath);
    await firstViewport(page, [`#product-business-panorama a[href="${firstAdPath}"]`]);
    await page.waitForFunction(() => window.history.state?.__NA === true);
    const documentTimeOrigin = await page.evaluate(() => performance.timeOrigin);
    if (mobile) await entryLink.tap(); else await entryLink.click();
    await page.waitForURL(entryUrl);
    const linked = await firstResellerFrame(page, firstAd);
    assert.equal(await page.evaluate(() => performance.timeOrigin), documentTimeOrigin, 'The link starts the ad in the existing document.');
    await page.goBack();
    await page.waitForURL(defaultUrl);
    await attribute(showcase, 'data-step-id', 'project-web');
    assert.equal(await showcase.locator('#reseller-film').count(), 0);
    await firstViewport(page, [`#product-business-panorama a[href="${firstAdPath}"]`]);
    if (mobile) await entryLink.tap(); else await entryLink.click();
    await firstResellerFrame(page, firstAd);

    const platforms = [];
    for (const ad of [...resellerAds.slice(1), firstAd]) {
      await playback(showcase, false);
      await showcase.getByRole('button', { name: '쇼릴 재생', exact: true }).waitFor();
      await page.waitForFunction(() => document.querySelector('#reseller-film video')?.paused === true);
      const platform = showcase.locator(`[data-commerce-option="${ad.id}"]`);
      if (mobile) await platform.tap();
      else if (ad.id === 'coupang') {
        await platform.focus();
        await page.keyboard.press('Enter');
        assert.equal(await platform.evaluate(element => document.activeElement === element), true);
      } else await platform.click();
      await page.waitForURL(new URL(resellerEntryPath(ad.id), base).href);
      platforms.push({ id: ad.id, ...await firstResellerFrame(page, ad) });
      assert.equal(await page.evaluate(() => performance.timeOrigin), documentTimeOrigin, 'Platform controls use the existing document.');
    }
    const historyLength = await page.evaluate(() => history.length);
    await page.waitForFunction(() => {
      const video = document.querySelector('video[data-reseller-video="naver"]');
      return video && !video.paused && video.currentTime >= 10;
    }, undefined, { timeout: 14_000 });
    await page.waitForFunction(() => document.querySelector('#product-business-panorama')?.getAttribute('data-step-id') === 'coupang', undefined, { timeout: 15_000 });
    await firstResellerFrame(page, resellerAds[1]);
    assert.equal(page.url(), entryUrl, 'Automatic playback keeps the manually selected share URL.');
    assert.equal(await page.evaluate(() => history.length), historyLength);

    await page.emulateMedia({ reducedMotion: 'reduce' });
    await page.reload({ waitUntil: 'domcontentloaded' });
    await attribute(showcase, 'data-reduced-motion', true);
    await firstResellerFrame(page, firstAd, true);
    const cut = showcase.locator('[data-reseller-shot="2"]');
    if (mobile) await cut.tap();
    else {
      await cut.focus();
      await page.keyboard.press('Enter');
      assert.equal(await cut.evaluate(element => document.activeElement === element), true);
    }
    await showcase.locator('img[data-reseller-frame="2"]').waitFor();
    assert.equal(await cut.getAttribute('aria-pressed'), 'true');
    assert.equal(await showcase.getAttribute('data-running'), 'false');
    assert.equal(await showcase.locator('#reseller-film').evaluate(element => element.getAnimations({ subtree: true }).length), 0);
    assert.deepEqual(errors, []);
    return { cold, linked, platforms, automaticNext: 'coupang', reducedMotionCut: mobile ? 'touch' : 'keyboard', backRestores: 'project-web' };
  } catch (error) {
    await page.screenshot({ path: path.join(output, `reseller-entry-failure-${viewport.width}.png`) }).catch(() => {});
    throw error;
  } finally { await page.close(); }
}

try {
  const viewports = process.env.SHOWREEL_REAL_TIME_ONLY === '1' ? [] : [{ width: 1440, height: 1100 }, { width: 390, height: 844 }];
  for (const viewport of viewports) {
    const mobile = viewport.width === 390;
    const context = await browser.newContext({ viewport, isMobile: mobile, hasTouch: mobile, reducedMotion: 'no-preference' });
    const page = await context.newPage();
    const errors = captureErrors(page);
    const requestedPoses = new Set();
    page.on('request', request => {
      const pathname = new URL(request.url()).pathname;
      if (/\/products\/automation\/geudduni-(pc|phone|voice)\.webp$/.test(pathname)) requestedPoses.add(pathname);
    });
    const result = { viewport, orderedSteps: [], clockScope: 'Accelerated RAF verifies routing and state only. CSS and native media use real-clock regression tests.' };
    try {
      await page.clock.install();
      const response = await page.goto(`${base}/corp/company/product-introduction`, { waitUntil: 'domcontentloaded' });
      assert.equal(response.status(), 200);
      const showcase = page.locator('#product-business-panorama');
      await attribute(showcase, 'data-running', true);
      // Allow the browser protocol round trip before seeking on the paused clock.
      await page.clock.pauseAt(await page.evaluate(() => Date.now() + 1000));
      await showcase.locator('[data-project-cut="7"]').click();
      await assertStep(showcase, indexFor('project-analog'));
      await playback(showcase, true);
      await showcase.locator('[data-product-canvas]').scrollIntoViewIfNeeded();
      await page.clock.runFor(64);
      await tick(page, 1_000);
      assert.equal(requestedPoses.size, 0, 'Automation poses stay unfetched until the next scene is near.');
      await tick(page, 1_300);
      await assertStep(showcase, indexFor('project-analog'));
      for (let attempt = 0; requestedPoses.size < 3 && attempt < 20; attempt++) await sleep(50);
      assert.equal(requestedPoses.size, 3, 'The next scene starts fetching its poses before it mounts.');
      assert.equal(await showcase.locator('[data-automation-director]').count(), 0);
      result.nextScenePreload = 'pass';

      await showcase.locator('#product-film-chapter-0').click();
      await showcase.locator('[data-product-canvas]').scrollIntoViewIfNeeded();
      await page.clock.runFor(64);
      assert.equal(await showcase.getAttribute('data-playback-mode'), 'tour');
      assert.equal(await showcase.locator('[aria-label^="전체 315초"]').count(), 1, 'Elapsed time includes the 24-second YouTube and 15-second TikTok scenes.');
      const initialTourCycle = Number(await showcase.getAttribute('data-tour-cycle'));
      let cycle = Number(await showcase.getAttribute('data-cycle'));

      for (let index = 0; index < steps.length; index++) {
        const step = steps[index];
        result.orderedSteps.push(await assertStep(showcase, index));
        assert.equal(await showcase.getAttribute('data-running'), 'true');
        if (step.id === 'payroll-documents') {
          const director = showcase.locator('[data-automation-director]');
          assert.equal(await director.getAttribute('data-command-mode'), 'pc');
          await tick(page, 4000);
          assert.equal(await director.getAttribute('data-command-mode'), 'phone');
          await tick(page, 4000);
          assert.equal(await director.getAttribute('data-command-mode'), 'voice');
          const poses = await director.locator('img').evaluateAll(images => images.map(image => ({ loaded: image.complete && image.naturalWidth > 0, src: image.getAttribute('src') })));
          assert.equal(poses.length, 3);
          assert.ok(poses.every(pose => pose.loaded), 'All three command poses load without a blank transition.');
          result.automationCommandModes = ['pc', 'phone', 'voice'];
          await tick(page, 4100);
        } else if (step.id === 'blog') {
          await tick(page, 12_000);
          await assertStep(showcase, indexFor('blog'));
          await tick(page, 12_100);
        } else if (step.id === 'instagram') {
          const panels = [Number(await showcase.locator('[data-comic-panel]').getAttribute('data-comic-panel'))];
          for (let panel = 2; panel <= 12; panel++) {
            await page.clock.runFor(4000);
            await sleep(50);
            panels.push(Number(await showcase.locator('[data-comic-panel]').getAttribute('data-comic-panel')));
          }
          assert.deepEqual(panels, Array.from({ length: 12 }, (_, panel) => panel + 1), 'Every webtoon panel is shown before the next product begins.');
          result.webtoonPanels = panels;
          await tick(page, 4100);
        } else await tick(page, (step.duration || 12_000) + 100);
        await attribute(showcase, 'data-step', (index + 1) % steps.length);
        const nextCycle = Number(await showcase.getAttribute('data-cycle'));
        assert.equal(nextCycle, cycle + 1, 'Each ordered boundary restarts the artwork exactly once.');
        cycle = nextCycle;
      }
      await assertStep(showcase, 0);
      assert.equal(Number(await showcase.getAttribute('data-tour-cycle')), initialTourCycle + 1, 'The final commerce platform returns to the first project panel.');
      result.fullOrderedLoop = 'pass';

      await tick(page, 60_000);
      await assertStep(showcase, 1);
      assert.equal(Number(await showcase.getAttribute('data-cycle')), cycle + 1, 'A delayed foreground frame advances only one scene, so no menu demonstration is skipped.');
      result.delayedFramePreservesEveryScene = 'pass';

      await showcase.locator('#product-film-chapter-1').click();
      await assertStep(showcase, indexFor('payroll-documents'));
      await showcase.locator('[data-service-option="2"]').click();
      await assertStep(showcase, indexFor('contract-documents'));
      assert.equal(await showcase.getAttribute('data-playback-mode'), 'tour', 'Manual selection seeks without trapping the tour.');
      await page.clock.runFor(64);
      await tick(page, 12_100);
      await assertStep(showcase, indexFor('report-documents'));
      await showcase.getByRole('button', { name: '다음 장면', exact: true }).click();
      await assertStep(showcase, indexFor('tax-invoice'));
      await showcase.getByRole('button', { name: '이전 장면', exact: true }).click();
      await assertStep(showcase, indexFor('report-documents'));
      const chapterButtons = showcase.locator('[id^="product-film-chapter-"]');
      await chapterButtons.nth(1).focus();
      await page.keyboard.press('ArrowRight');
      await assertStep(showcase, indexFor('youtube'));
      assert.equal(await showcase.getAttribute('data-playback-mode'), 'tour');
      assert.equal(await chapterButtons.nth(2).evaluate(element => document.activeElement === element), true);
      await page.keyboard.press('End');
      await assertStep(showcase, indexFor('content-sales'));
      await page.keyboard.press('Home');
      await assertStep(showcase, 0);
      result.manualSelectionAndKeyboard = 'pass';

      await showcase.locator('#product-film-chapter-3').click();
      await showcase.getByRole('button', { name: '광고형 리셀러', exact: true }).click();
      await showcase.locator('[data-commerce-option="temu"]').click();
      assert.equal(await showcase.getByRole('button', { name: '현재 장면 반복', exact: true }).count(), 0);
      await playback(showcase, true);
      await showcase.locator('[data-product-canvas]').scrollIntoViewIfNeeded();
      await page.clock.runFor(64);
      const cycleBeforeWrap = Number(await showcase.getAttribute('data-cycle'));
      const tourBeforeWrap = Number(await showcase.getAttribute('data-tour-cycle'));
      await tick(page, 12_100);
      await assertStep(showcase, 0);
      assert.equal(await showcase.getAttribute('data-playback-mode'), 'tour');
      assert.equal(Number(await showcase.getAttribute('data-cycle')), cycleBeforeWrap + 1);
      assert.equal(Number(await showcase.getAttribute('data-tour-cycle')), tourBeforeWrap + 1);
      result.automaticTourWrap = 'pass';

      await playback(showcase, false);
      const pausedCycle = await showcase.getAttribute('data-cycle');
      await tick(page, 30_000);
      assert.equal(await showcase.getAttribute('data-cycle'), pausedCycle);
      await assertStep(showcase, 0);
      await playback(showcase, true);
      await page.clock.runFor(64);
      await page.locator('#product-catalog').scrollIntoViewIfNeeded();
      await attribute(showcase, 'data-running', false);
      await tick(page, 30_000);
      assert.equal(await showcase.getAttribute('data-cycle'), pausedCycle);
      await showcase.locator('[data-product-canvas]').scrollIntoViewIfNeeded();
      await attribute(showcase, 'data-running', true);
      await page.clock.runFor(64);
      await assertStep(showcase, 0);
      await tick(page, 4_600);
      await assertStep(showcase, 1);
      result.pauseOffscreenResume = 'pass';

      await page.emulateMedia({ reducedMotion: 'reduce' });
      await attribute(showcase, 'data-running', false);
      const reducedCycle = await showcase.getAttribute('data-cycle');
      await tick(page, 60_000);
      assert.equal(await showcase.getAttribute('data-cycle'), reducedCycle);
      await showcase.getByRole('button', { name: '다음 장면', exact: true }).click();
      await assertStep(showcase, 2);
      assert.equal(await showcase.getAttribute('data-running'), 'false');
      assert.equal(await showcase.locator('[data-product-motion-artwork]').evaluate(element => element.getAnimations({ subtree: true }).length), 0);
      assert.equal(await page.locator('#content-area').evaluate(element => element.scrollWidth > element.clientWidth + 1), false);
      result.reducedMotion = 'pass';
      await page.screenshot({ path: path.join(output, `sequence-${viewport.width}.png`) });
      // Axe needs its own timers. Resume the clock while reduced motion safely
      // keeps the displayed scene static.
      await page.clock.resume();
      await page.addScriptTag({ content: axe.source });
      const violations = await page.evaluate(async () => (await window.axe.run('#product-business-panorama', { runOnly: { type: 'tag', values: ['wcag2a', 'wcag2aa', 'wcag21aa'] } })).violations.map(({ id, nodes }) => ({ id, nodes: nodes.map(node => node.target) })));
      assert.deepEqual(violations, []);
      assert.deepEqual(errors, []);
      const anchorPage = await context.newPage();
      const anchorErrors = captureErrors(anchorPage);
      await anchorPage.emulateMedia({ reducedMotion: 'reduce' });
      result.publicAnchors = await verifyPublicAnchors(anchorPage, mobile);
      assert.deepEqual(anchorErrors, []);
      result.resellerEntry = await verifyResellerEntry(browser, viewport, mobile);
      result.errors = errors;
      results.push(result);
      console.log(`PASS ordered 26-scene journey ${viewport.width}x${viewport.height}`);
    } catch (error) {
      await page.screenshot({ path: path.join(output, `sequence-failure-${viewport.width}.png`) }).catch(() => {});
      throw error;
    } finally { await context.close(); }
  }

  // No fake clock here: prove that native RAF and CSS really progress through
  // All eight project panels continue into payroll without a timer shim.
  const context = await browser.newContext({ viewport: { width: 1440, height: 1100 }, reducedMotion: 'no-preference' });
  const page = await context.newPage();
  const errors = captureErrors(page);
  try {
    await page.goto(`${base}/corp/company/product-introduction`, { waitUntil: 'domcontentloaded' });
    const showcase = page.locator('#product-business-panorama');
    await attribute(showcase, 'data-running', true);
    const started = Date.now();
    await showcase.locator('#product-film-chapter-0').click();
    await showcase.locator('[data-product-canvas]').scrollIntoViewIfNeeded();
    const observed = [{ index: 0, elapsed: 0 }];
    for (let index = 1; index <= 8; index++) {
      await page.waitForFunction(expected => document.querySelector('#product-business-panorama')?.getAttribute('data-step') === String(expected), index, { timeout: 16_000 });
      const elapsed = Date.now() - started;
      console.log(`Real-time scene ${index}: ${elapsed}ms`);
      assert.ok(elapsed >= index * 4_300 && elapsed < index * 4_500 + 8_000, `Real-time scenes complete their 4.5-second presentation: ${JSON.stringify({ index, elapsed })}`);
      await assertStep(showcase, index);
      observed.push({ index, elapsed });
    }
    assert.deepEqual(errors, []);
    await page.screenshot({ path: path.join(output, 'sequence-real-time.png') });
    results.push({ realTimeFirst36Seconds: observed, errors });
    console.log('PASS real-time eight project comic scenes → payroll (36 seconds)');
  } finally { await context.close(); }
  await writeFile(path.join(output, process.env.SHOWREEL_REAL_TIME_ONLY === '1' ? 'showreel-real-time-results.json' : 'showreel-sequence-results.json'), JSON.stringify(results, null, 2));
} finally { await browser.close(); }
