import assert from 'node:assert/strict';
import { access, mkdir } from 'node:fs/promises';
import { createRequire } from 'node:module';
import path from 'node:path';

const require = createRequire(process.env.PROPIG_TEST_RUNTIME
  ? path.resolve(process.env.PROPIG_TEST_RUNTIME, 'package.json')
  : import.meta.url);
const { chromium } = require('playwright-core');

const baseUrl = process.env.PARTNERSHIP_URL || process.env.BASE_URL || 'http://127.0.0.1:3002';
const partnershipPath = '/corp/partnership/business';
const catalogProductIds = {
  iot: ['iot-deskterior-setup', 'iot-smart-dashboard', 'iot-routine-automation', 'iot-energy-security'],
  'web-app': [
    'web-product-starter', 'web-mobile-app', 'web-iot-sensor', 'web-data-pipeline',
    'web-operations-dashboard', 'web-customer-portal', 'web-ai-assistant',
    'cy-field-report', 'cy-workforce-database', 'cy-dashboard-starter', 'cy-integrated-suite',
  ],
  automation: [
    'automation-document', 'automation-approval', 'automation-data-sync', 'automation-ai-workflow',
    'cy-payroll-settlement', 'cy-tax-invoice', 'cy-monthly-closing', 'cy-progress-board',
  ],
  media: ['media-product-film', 'media-short-form', 'media-education', 'media-brand-campaign'],
  partner: ['partner-onboarding', 'partner-portal', 'partner-co-selling', 'partner-performance'],
};
const creEditorNames = {
  'partner-onboarding': '생성형 콘텐츠 판매 패키지',
  'partner-portal': '광고형 상품 콘텐츠',
  'partner-co-selling': '채널·상품 링크 운영',
  'partner-performance': '콘텐츠·판매 성과 대시보드',
};
const executableCandidates = [
  process.env.CHROME_PATH,
  process.env.PLAYWRIGHT_CHROMIUM_EXECUTABLE_PATH,
  chromium.executablePath(),
  '/home/hermes/.cache/ms-playwright/chromium-1228/chrome-linux64/chrome',
  '/usr/bin/google-chrome',
  '/usr/bin/google-chrome-stable',
  '/usr/bin/chromium',
  '/usr/bin/chromium-browser',
].filter(Boolean);

async function resolveExecutablePath() {
  for (const candidate of executableCandidates) {
    try {
      await access(candidate);
      return candidate;
    } catch {
      // Try the next local Chromium executable.
    }
  }
  throw new Error('Chromium executable was not found. Set CHROME_PATH.');
}

async function readSupportMail(link) {
  const href = await link.getAttribute('href');
  assert.ok(href?.startsWith('mailto:support@propig.com?'), 'Inquiry CTA must target the support email.');
  return new URL(href).searchParams;
}

async function verifyProductContext(page, inquiryPath, productName) {
  const response = await page.goto(new URL(inquiryPath, baseUrl).href, { waitUntil: 'domcontentloaded' });
  assert.equal(response?.status(), 200, inquiryPath);
  const contact = page.getByRole('link', { name: `${productName} 문의`, exact: true });
  const mail = await readSupportMail(contact);
  assert.equal(mail.get('subject'), `[PRO PIG 제휴] ${productName} 문의`);
  assert.ok(mail.get('body')?.includes(`관심 제품·서비스: ${productName}`));
  return contact;
}

async function verifyCatalogRoutes(catalogPage, inquiryPage, mobile) {
  const response = await catalogPage.goto(new URL('/corp/company/product-introduction#product-catalog', baseUrl).href, { waitUntil: 'domcontentloaded' });
  assert.equal(response?.status(), 200);
  await catalogPage.waitForFunction(() => window.history.state?.__NA === true);
  const catalog = catalogPage.locator('#product-catalog:visible');
  const activate = control => mobile ? control.tap() : control.click();
  const routes = [];

  for (const [category, products] of Object.entries(catalogProductIds)) {
    const tab = catalog.locator(`#product-category-tab-${category}`);
    await activate(tab);
    const panel = catalog.locator(`#product-category-panel-${category}`);
    const triggers = panel.locator('button[data-product-id][role="tab"]');
    await triggers.first().waitFor();
    assert.deepEqual(await triggers.evaluateAll(buttons => buttons.map(button => button.dataset.productId)), products);

    for (const [index, id] of products.entries()) {
      const trigger = triggers.nth(index);
      if (await trigger.getAttribute('aria-selected') !== 'true') await activate(trigger);
      const detail = panel.locator('#product-purchase-detail');
      const catalogName = (await trigger.locator('span').first().innerText()).trim();
      const productName = creEditorNames[id] ?? catalogName;
      assert.equal(catalogName, productName);
      await detail.getByRole('heading', { name: productName, exact: true }).waitFor();
      assert.equal(await detail.getAttribute('aria-labelledby'), 'product-tab-' + id);
      if (id.startsWith('cy-')) {
        const link = detail.getByRole('link', { name: 'CY 상품 견적 요청', exact: true });
        const mail = await readSupportMail(link);
        assert.equal(mail.get('subject'), `[PRO PIG 웹개발 견적] ${productName}`);
        assert.ok(mail.get('body')?.includes(`관심 상품: ${productName}`));
        assert.match(mail.get('body') ?? '', /예상 구축 기간: \S/);
        routes.push({ id, name: productName, route: 'cy-quote' });
      } else {
        const link = detail.getByRole('link', { name: '구매 상담 신청', exact: true });
        const href = await link.getAttribute('href');
        assert.equal(href, `${partnershipPath}?product=${id}`);
        await verifyProductContext(inquiryPage, href, productName);
        routes.push({ id, name: productName, route: 'partnership' });
      }
    }
  }

  return routes;
}

async function verifyViewport(browser, viewport) {
  const mobile = viewport.width === 390;
  const context = await browser.newContext({ viewport, isMobile: mobile, hasTouch: mobile, reducedMotion: 'reduce' });
  const page = await context.newPage();
  const errors = [];
  page.on('pageerror', (error) => errors.push(`pageerror: ${error.message}`));
  page.on('console', (message) => {
    if (message.type() === 'error' && !message.text().includes('Firestore') && !message.text().includes('ERR_BLOCKED_BY_CLIENT')) {
      errors.push(`console: ${message.text()}`);
    }
  });

  const productId = 'partner-onboarding';
  const contact = await verifyProductContext(page, `${partnershipPath}?product=${productId}`, creEditorNames[productId]);
  assert.equal(await page.getByRole('link', { name: '제휴 구함 게시판으로 건너뛰기' }).getAttribute('href'), '#partnership-board');
  assert.equal(await page.locator('#partnership-inquiry').count(), 0);
  const board = page.locator('#partnership-board');
  const chapters = ['business', 'advertising', 'investment', 'sponsorship'];
  const posters = board.locator('button[data-partner-id]');
  assert.deepEqual(await posters.evaluateAll(buttons => buttons.map(button => button.dataset.partnerId)), chapters);
  await page.getByRole('button', { name: '제휴 구함 게시판 보기', exact: true }).first().click();
  await page.waitForFunction(() => document.activeElement?.id === 'partnership-board');

  const sheet = board.locator('#partnership-sheet');
  for (const chapter of chapters) {
    const poster = posters.and(page.locator(`[data-partner-id="${chapter}"]`));
    if (mobile) await poster.tap();
    else await poster.press('Enter');
    await poster.and(page.locator('[aria-pressed="true"]')).waitFor();
    assert.equal(await posters.and(page.locator('[aria-pressed="true"]')).count(), 1);
    assert.equal(await poster.getAttribute('aria-controls'), 'partnership-sheet');
    await sheet.getByRole('heading', { level: 3 }).waitFor();
    assert.equal(new URL(page.url()).pathname, `/corp/partnership/${chapter}`);
    assert.equal(new URL(page.url()).searchParams.get('product'), productId);
    const sheetMail = await readSupportMail(sheet.locator('a[href^="mailto:"]'));
    assert.ok(sheetMail.get('body')?.includes(`관심 제품·서비스: ${creEditorNames[productId]}`));
  }
  const sponsorshipMail = await readSupportMail(contact);
  assert.match(sponsorshipMail.get('body') ?? '', /관심 있는 제휴: 후원/);
  const sponsorPoster = posters.and(page.locator('[data-partner-id="sponsorship"]'));
  await sponsorPoster.locator('img').evaluate(image => image.decode());
  const tear = board.getByRole('button', { name: '연락처 쪽지 1 뜯기' }).last();
  await tear.click();
  assert.ok(await tear.isDisabled());

  const mou = board.locator('[data-game="mou"]');
  for (const clause of await mou.getByRole('checkbox').all()) await clause.check();
  await mou.getByRole('button', { name: '을 도장 쾅!' }).click();
  await mou.getByRole('status').getByText('MOU 체결 (농담)').waitFor();
  const negotiatedMail = await readSupportMail(mou.getByRole('link', { name: /진짜 제안 보내기/ }));
  assert.match(negotiatedMail.get('body') ?? '', /농담 MOU: 5개 조항 모두 동의/);
  await verifyProductContext(page, `/corp/partnership/sponsorship?product=${productId}`, creEditorNames[productId]);
  await page.getByRole('img', { name: /후원금 사용 비율: 식대 90%/ }).waitFor();
  const dimensions = await page.evaluate(() => ({
    viewport: window.innerWidth,
    documentWidth: document.documentElement.scrollWidth,
    bodyWidth: document.body.scrollWidth,
    mainScrollable: (() => {
      const main = document.querySelector('main');
      return main instanceof HTMLElement && main.scrollHeight > main.clientHeight;
    })(),
    siteModeVisible: Boolean([...document.querySelectorAll('summary,button')].find((element) => element.textContent?.includes('사이트 모드'))),
  }));
  assert.ok(dimensions.documentWidth <= dimensions.viewport + 1, `Document overflows: ${JSON.stringify(dimensions)}`);
  assert.ok(dimensions.bodyWidth <= dimensions.viewport + 1, `Body overflows: ${JSON.stringify(dimensions)}`);
  assert.equal(dimensions.mainScrollable, true, 'Partnership page must retain its explicit scroll owner.');
  assert.equal(dimensions.siteModeVisible, false, 'Site selection belongs in the login dialog.');

  if (process.env.PARTNERSHIP_SCREENSHOT_DIR) {
    const screenshotDirectory = path.resolve(process.env.PARTNERSHIP_SCREENSHOT_DIR);
    await mkdir(screenshotDirectory, { recursive: true });
    await board.scrollIntoViewIfNeeded();
    await page.screenshot({
      path: path.join(screenshotDirectory, `partnership-inquiry-${viewport.width}.png`),
      fullPage: false,
    });
  }

  const catalogPage = await context.newPage();
  const productRoutes = await verifyCatalogRoutes(catalogPage, page, mobile);
  assert.deepEqual(errors, [], `Browser errors: ${errors.join('\n')}`);
  await context.close();
  return { viewport, productRoutes, productContext: true, posterBoard: true, overflow: false };
}

const response = await fetch(new URL(partnershipPath, baseUrl), { signal: AbortSignal.timeout(10_000) });
assert.equal(response.ok, true, `Partnership page is unavailable: ${response.status}`);
const browser = await chromium.launch({ executablePath: await resolveExecutablePath(), headless: true });
try {
  const results = [];
  results.push(await verifyViewport(browser, { width: 1440, height: 1100 }));
  results.push(await verifyViewport(browser, { width: 390, height: 844 }));
  console.log(JSON.stringify({ route: partnershipPath, results }));
} finally {
  await browser.close();
}
