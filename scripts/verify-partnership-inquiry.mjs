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
const packageRoutes = {
  '데스크테리어 IoT': [
    ['pkg-iot-starter', '데스크테리어 IoT 스타터'],
    ['pkg-iot-allinone', '스마트홈 올인원'],
  ],
  업무자동화: [['pkg-auto-starter', '서류 자동화 패키지']],
  '웹·앱 개발': [
    ['pkg-cy-erp', 'CY 현장관리 ERP'],
    ['pkg-web-launch', '웹·앱 런칭'],
    ['pkg-web-ai', 'AI 업무 도우미'],
  ],
  '영상 제작·편집': [
    ['pkg-media-shorts', '숏폼 콘텐츠 월 패키지'],
    ['pkg-media-film', '제품 소개 영상'],
  ],
  크리에디터: [['pkg-partner-creator', '크리에이터 판매 패키지']],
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
  assert.ok(href?.startsWith('mailto:playzzin@gmail.com?'), 'Inquiry CTA must target the support email.');
  return new URL(href).searchParams;
}

async function verifyProductContext(page, inquiryPath, productName) {
  const response = await page.goto(new URL(inquiryPath, baseUrl).href, { waitUntil: 'domcontentloaded' });
  assert.equal(response?.status(), 200, inquiryPath);
  // Wait for the interactive board before Playwright touches the server-rendered inputs.
  await page.locator('[data-partnership-hub][aria-busy="false"]').waitFor();
  const contact = page.locator('[data-partnership-hub][aria-busy="false"] #partnership-brief:visible')
    .getByRole('link', { name: '바로 이메일', exact: true });
  await page.locator('[data-partnership-hub][aria-busy=false] [data-ticket-product]:visible').filter({ hasText: productName }).waitFor();
  const mail = await readSupportMail(contact);
  const category = inquiryPath.includes('/sponsorship') ? '후원' : '사업';
  assert.equal(mail.get('subject'), `[제휴-${category}] ${productName} 문의`);
  assert.ok(mail.get('body')?.includes(`관심 제품·서비스: ${productName}`));
  assert.ok(mail.get('body')?.includes(`제품 ID: ${new URL(inquiryPath, baseUrl).searchParams.get('product')}`));
  return contact;
}

async function verifyCatalogRoutes(catalogPage, inquiryPage, mobile) {
  const response = await catalogPage.goto(new URL('/corp/company/product-introduction#product-catalog', baseUrl).href, { waitUntil: 'domcontentloaded' });
  assert.equal(response?.status(), 200);
  await catalogPage.waitForFunction(() => window.history.state?.__NA === true);
  const catalog = catalogPage.locator('#product-catalog:visible');
  const activate = control => mobile ? control.tap() : control.click();
  const routes = [];

  const filters = catalog.getByRole('group', { name: '패키지 분류' });
  const triggers = catalog.locator('button[data-product-id][aria-haspopup="dialog"]');
  for (const [category, packages] of Object.entries(packageRoutes)) {
    const filter = filters.getByRole('button').filter({ has: catalogPage.getByText(category, { exact: true }) });
    await activate(filter);
    assert.equal(await filter.getAttribute('aria-pressed'), 'true');
    assert.deepEqual(await triggers.evaluateAll(buttons => buttons.map(button => button.dataset.productId)),
      packages.map(([id]) => id));

    for (const [id, productName] of packages) {
      const trigger = catalog.locator(`button[data-product-id="${id}"]`);
      await trigger.getByText(productName, { exact: true }).waitFor();
      await activate(trigger);
      const detail = catalogPage.getByRole('dialog', { name: productName, exact: true });
      await detail.waitFor();
      const quote = await readSupportMail(detail.getByRole('link', { name: '견적서 메일로 받기', exact: true }));
      assert.equal(quote.get('subject'), `[그뚠엔터 패키지 구매 상담] ${productName}`);
      assert.ok(quote.get('body')?.includes(`패키지: ${productName}`));
      assert.ok(quote.get('body')?.includes(`제품 ID: ${id}`));
      const href = await detail.getByRole('link', { name: '구매 상담 신청', exact: true }).getAttribute('href');
      assert.equal(href, `${partnershipPath}?product=${id}`);
      await verifyProductContext(inquiryPage, href, productName);
      routes.push({ id, name: productName, route: 'partnership' });
      await activate(detail.getByRole('button', { name: '닫기', exact: true }));
      await detail.waitFor({ state: 'detached' });
    }
  }

  return routes;
}

async function verifyTicket(page, productId) {
  const ticket = page.locator('[data-partnership-hub][aria-busy=false] #partnership-brief:visible');
  const button = (name) => ticket.getByRole('button', { name, exact: true });
  const field = ticket.locator('#proposal-line');
  const pick = async (id) => {
    const type = ticket.locator(`[data-ticket-type="${id}"]`);
    await type.press('Enter');
    await ticket.and(page.locator(`[data-topic="${id}"]`)).waitFor();
    assert.equal(await type.getAttribute('aria-pressed'), 'true');
    assert.equal(new URL(page.url()).searchParams.get('product'), productId);
  };
  const crops = await ticket.locator('[data-ticket-type] img').evaluateAll(async images => {
    await Promise.all(images.map(image => image.decode()));
    return images.map(image => {
      const icon = image.parentElement.getBoundingClientRect();
      const sheet = image.getBoundingClientRect();
      if (Math.abs(sheet.width / icon.width - 3) > .01 || Math.abs(sheet.height / icon.height - 3) > .01) return -1;
      return Math.round((icon.left - sheet.left) / icon.width) + Math.round((icon.top - sheet.top) / icon.height) * 3;
    });
  });
  assert.deepEqual(crops, [0, 1, 2, 3, 4]);
  const examples = new Set();
  const line = '공동 기획 A&B + 20% 할인 #1? 방식을 제안합니다.';
  for (const [id, subject] of Object.entries({
    business: '사업', advertising: '광고', investment: '투자', sponsorship: '후원', unsure: '기타',
  })) {
    await pick(id);
    assert.equal(await ticket.locator('#ticket-offer dt').count(), 4);
    assert.equal(await ticket.locator('#ticket-offer li').count(), 3);
    await button('한 줄 제안 쓰기').press('Enter');
    await field.waitFor();
    await button('요약 확인').click();
    assert.equal(await field.getAttribute('aria-invalid'), 'true');
    assert.ok(await field.evaluate(el => el === document.activeElement));
    await button('예시 넣기').click();
    examples.add(await field.inputValue());
    if (id === 'business') {
      await field.fill(line);
      await button('예시 넣기').click();
      await button('취소').click();
      await ticket.locator('#proposal-budget').fill('약 30만 원');
      await ticket.locator('#proposal-schedule').fill('다음 달');
    }
    await button('요약 확인').click();
    const link = ticket.locator('[data-ticket-mail]');
    await link.waitFor();
    const mail = await readSupportMail(link);
    const body = mail.get('body');
    assert.ok(mail.get('subject').startsWith(`[제휴-${subject}]`));
    assert.ok(body.includes(`제품 ID: ${productId}`));
    assert.ok(body.includes('한 줄 제안: '));
    assert.equal(body.includes('예산: 약 30만 원'), id === 'business');
    assert.equal(body.includes('일정: 다음 달'), id === 'business');
    assert.equal(body.includes(line), id === 'business');
    assert.equal(await link.getAttribute('href'), await ticket.locator('[data-direct-mail]').getAttribute('href'));
    await ticket.getByText('메일 앱에서 직접 보내야 전달돼요.', { exact: true }).waitFor();
    if (id === 'business') {
      // This ephemeral test page never opens a mail app or writes the system clipboard.
      await page.evaluate(() => {
        document.querySelector('[data-ticket-mail]').addEventListener('click', e => e.preventDefault());
        Object.defineProperty(navigator, 'clipboard', { configurable: true, value: {
          writeText: async value => { window.ticketCopy = value; },
        } });
      });
      await link.click();
      await ticket.getByText(/^아직 발송되지 않았어요/).waitFor();
      await button('주소 복사').click();
      assert.equal(await page.evaluate(() => window.ticketCopy), 'playzzin@gmail.com');
      await button('문의 내용 복사').click();
      assert.equal(await page.evaluate(() => window.ticketCopy), mail.get('subject') + '\n\n' + body);
      await page.evaluate(() => { navigator.clipboard.writeText = async () => { throw Error('denied'); }; });
      await button('문의 내용 복사').click();
      const manual = ticket.getByLabel('직접 복사할 내용');
      await manual.waitFor();
      assert.ok((await manual.inputValue()).includes(line));
    }
    await button('수정').click();
    assert.equal(await field.inputValue(), id === 'business' ? line : [...examples].at(-1));
    await button('이전').click();
  }
  assert.equal(examples.size, 5);
  await pick('business');
  await button('한 줄 제안 쓰기').click();
  assert.equal(await field.inputValue(), line);
  await button('이전').click();
  await button('텍스트 보기').click();
  assert.equal(await ticket.locator('img:visible').count(), 0);
  await button('그림 보기').click();
  assert.ok(await button('움직임 줄임').isDisabled());
  assert.equal(await ticket.evaluate(el => el.scrollWidth - el.clientWidth), 0);
  return examples.size;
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
  const ticketTypes = await verifyTicket(page, productId);
  assert.equal(await page.getByRole('link', { name: '제휴 구함 게시판으로 건너뛰기' }).getAttribute('href'), '#partnership-board');
  assert.equal(await page.locator('#partnership-inquiry').count(), 0);
  // While React replaces the server fallback, only the interactive board owns the controls.
  const board = page.locator('[data-partnership-hub][aria-busy="false"] #partnership-board:visible');
  assert.match(await page.locator('[data-story-chapter]:visible header').first().textContent(), /그뚠엔터 제휴극장/);
  assert.match(await board.locator('[data-game="mou"]').textContent(), /그뚠엔터 제휴 양해각서/);
  const chapters = ['business', 'advertising', 'investment', 'sponsorship'];
  const posters = board.locator('button[data-partner-id]');
  assert.deepEqual(await posters.evaluateAll(buttons => buttons.map(button => button.dataset.partnerId)), chapters);
  await page.getByRole('button', { name: '제휴 구함 게시판 보기', exact: true }).first().click();
  await page.waitForFunction(() => document.activeElement?.id === 'partnership-board');

  const sheet = board.locator('#partnership-sheet');
  const partnerLabels = { business: '사업 제휴', advertising: '광고 제휴', investment: '투자 제휴', sponsorship: '후원' };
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
    assert.equal(await page.locator('[data-story-chapter]:visible').count(), 1);
    assert.equal(await page.locator('[data-ledger]:visible').count(), 1);
    const sheetMail = await readSupportMail(sheet.locator('a[href^="mailto:"]'));
    const current = await readSupportMail(contact);
    const ledger = page.locator(`[data-partnership-hub][aria-busy="false"] [data-ledger="${chapter}"]:visible`);
    await ledger.waitFor();
    assert.equal(await ledger.locator('[data-entry]').count(), 6);
    const player = ledger.locator('#partnership-ledger');
    const cuts = player.getByRole('group', { name: '장면 선택' }).getByRole('button');
    assert.equal(await cuts.count(), chapter === 'sponsorship' ? 17 : 16);
    assert.equal(await player.getAttribute('data-story-status'), 'manual');
    assert.equal(await ledger.locator('details').getAttribute('open'), null);
    assert.equal(await ledger.locator('table').isVisible(), false);
    assert.equal(await ledger.locator('img[src*="/reality/"]').count(), 0);
    await ledger.locator('summary').click();
    await ledger.locator('table').waitFor();
    await ledger.locator('summary').click();
    await cuts.nth(2).click();
    await player.locator('[data-current][src$="-hope.webp"]').waitFor();
    await player.press('ArrowRight');
    await player.locator('[data-current][src$="-real.webp"]').waitFor();
    const actual = await player.locator('[data-amount]').textContent();
    assert.equal(actual, await ledger.locator('tbody').first().locator('td').nth(1).textContent());
    await player.press('End');
    assert.equal(await player.getAttribute('data-kind'), chapter === 'sponsorship' ? 'receipt' : 'end');
    await player.press('Home');
    assert.equal(await player.getAttribute('data-step'), '0');
    assert.ok(await ledger.getByText(/실제 실적·수익률이 아닙니다/).isVisible());
    for (const draft of [sheetMail, current]) {
      assert.ok(draft.get('subject')?.startsWith(`[제휴-${partnerLabels[chapter].split(' ')[0]}]`));
      assert.ok(draft.get('body')?.includes('그뚠엔터 제휴 게시판'));
      assert.ok(draft.get('body')?.includes(`관심 있는 제휴: ${partnerLabels[chapter]}`));
      assert.ok(draft.get('body')?.includes(`제품 ID: ${productId}`));
    }
    await sheet.getByRole('button', { name: '주소 복사', exact: true }).waitFor();
    await sheet.getByRole('button', { name: '문의 내용 복사', exact: true }).waitFor();
    assert.ok(sheetMail.get('body')?.includes(`관심 제품·서비스: ${creEditorNames[productId]}`));
    assert.equal(await sheet.getByText('playzzin@gmail.com', { exact: true }).count(), 1);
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
  const film = page.locator('[data-ledger="sponsorship"]:visible');
  await film.locator('#partnership-ledger').press('End');
  await film.locator('#sponsor-ending').getByText('식대 90%').waitFor();
  await film.getByRole('img', { name: /영수증 더미/ }).waitFor();
  await film.locator('summary').click();
  const ending = film.locator('details[open]');
  for (const item of ['AI 도구 구독', 'OTT 구독', '클라우드 저장공간']) {
    await ending.getByText(item, { exact: true }).waitFor();
  }
  const receipt = await ending.locator('dl dd').allTextContents();
  const amounts = receipt.map(value => Number(value.replace(/\D/g, '')));
  const total = amounts.reduce((sum, amount) => sum + amount, 0);
  assert.equal(total, 1000000);
  assert.equal(amounts.slice(0, 4).reduce((sum, amount) => sum + amount, 0), total * .9);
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
  return { viewport, ticketTypes, productRoutes, productContext: true, posterBoard: true, overflow: false };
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
