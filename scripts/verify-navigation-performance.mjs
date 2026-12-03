import assert from 'node:assert/strict';
import { access } from 'node:fs/promises';
import { chromium } from 'playwright-core';

const baseUrl = process.env.NAVIGATION_PERF_URL || process.env.BASE_URL || 'http://127.0.0.1:3002';
const maxTransitionMs = Number(process.env.NAVIGATION_PERF_MAX_MS || 5_000);
const defaultRoutes = [
  '/corp/company/ceo-intro',
  '/corp/company/product-introduction',
  '/corp/company/staff-intro',
  '/corp/company/introduction',
];
const configuredRoutes = process.env.NAVIGATION_PERF_ROUTES
  ?.split(',')
  .map((route) => route.trim())
  .filter(Boolean);
const routes = configuredRoutes?.length ? configuredRoutes : defaultRoutes;
const initialRoute = process.env.NAVIGATION_PERF_START_ROUTE || '/corp/company/introduction';
const isDefaultCompanyCheck = !configuredRoutes?.length;

const executableCandidates = [
  process.env.CHROME_PATH,
  'C:\\Program Files\\Google\\Chrome\\Application\\chrome.exe',
  'C:\\Program Files (x86)\\Google\\Chrome\\Application\\chrome.exe',
  'C:\\Program Files\\Microsoft\\Edge\\Application\\msedge.exe',
  'C:\\Program Files (x86)\\Microsoft\\Edge\\Application\\msedge.exe',
].filter(Boolean);

async function resolveExecutablePath() {
  for (const candidate of executableCandidates) {
    try {
      await access(candidate);
      return candidate;
    } catch {
      // Try the next installed Chromium browser.
    }
  }

  throw new Error('Chrome or Edge was not found. Set CHROME_PATH before running this check.');
}

async function measureTransition(page, href) {
  const scope = isDefaultCompanyCheck ? await revealCompanyNavigation(page) : page;
  const link = scope.locator(`a[href="${href}"]`).first();
  await link.waitFor({ state: 'attached', timeout: 15_000 });

  const speculativeRequests = [];
  const recordSpeculativeRequest = (request) => {
    const requestUrl = new URL(request.url());
    if (requestUrl.pathname === href) {
      speculativeRequests.push(requestUrl.toString());
    }
  };

  page.on('request', recordSpeculativeRequest);
  await link.focus();
  await page.waitForTimeout(300);
  page.off('request', recordSpeculativeRequest);
  assert.deepEqual(
    speculativeRequests,
    [],
    `Focusing ${href} triggered an unnecessary route prefetch: ${speculativeRequests.join(', ')}`,
  );

  const startedAt = performance.now();
  // Playwright treats a client-side route as a document navigation and can wait
  // for unrelated Firestore retries. Dispatch the real anchor click directly,
  // then measure the pathname commit and next paint ourselves.
  await link.evaluate((element) => element.click());
  await page.waitForFunction((expectedPath) => window.location.pathname === expectedPath, href, {
    timeout: maxTransitionMs,
  });
  // A committed URL and interactive shell can still hide a suspended page.
  // Wait for content, including the delayed recovery state, before reporting success.
  await page.locator('[data-route-loading], [aria-label="페이지를 불러오는 중"]').waitFor({
    state: 'hidden', timeout: maxTransitionMs,
  });
  await page.locator('main').first().waitFor({ state: 'visible', timeout: maxTransitionMs });
  await page.evaluate(() => new Promise((resolve) => requestAnimationFrame(() => resolve())));

  return Math.round(performance.now() - startedAt);
}

async function revealCompanyNavigation(page) {
  const toggle = page.locator('#mobile-menu-toggle');
  if (await toggle.isVisible()) {
    if (await toggle.getAttribute('aria-expanded') !== 'true') await toggle.click();
    await page.locator('#sidebar.mobile-open').waitFor({ state: 'visible' });
  }

  const navigation = page.locator('#sidebar');
  const introduction = navigation.locator('a[href="/corp/company/introduction"]');
  if (!(await introduction.isVisible())) {
    const expand = navigation.getByRole('button', { name: '회사소개 하위 메뉴 펼치기', exact: true });
    if (await expand.count()) {
      await expand.click();
    } else {
      const group = navigation.getByRole('button', { name: '회사소개', exact: true });
      if (await group.getAttribute('aria-expanded') === 'false') await group.click();
    }
    await introduction.waitFor({ state: 'visible' });
  }
  return navigation;
}

async function runViewport(browser, viewport) {
  const context = await browser.newContext({ viewport });
  const page = await context.newPage();
  const pageErrors = [];
  page.on('pageerror', (error) => pageErrors.push(error.message));

  await page.goto(`${baseUrl}${initialRoute}`, {
    waitUntil: 'domcontentloaded',
    timeout: 30_000,
  });
  await page.waitForTimeout(800);

  const measurements = [];
  for (const href of routes) {
    const durationMs = await measureTransition(page, href);
    assert.ok(
      durationMs <= maxTransitionMs,
      `${viewport.width}px navigation to ${href} took ${durationMs}ms (limit ${maxTransitionMs}ms)`,
    );
    measurements.push({ href, durationMs });
  }

  if (isDefaultCompanyCheck) {
    // The personal timeline now belongs to CEO introduction. Check the current
    // company page's actual content instead of an obsolete generic section count.
    for (const [selector, text] of [
      ['#company-introduction-hero', '그뚠이의 하루'],
      ['#company-brands', '네 브랜드'],
      ['#dashboard2-operating', '일하는 방식'],
    ]) {
      const section = page.locator(`main ${selector}`);
      await section.waitFor({ state: 'attached', timeout: maxTransitionMs });
      assert.ok(
        (await section.textContent())?.includes(text),
        `${viewport.width}px company content did not finish rendering (${selector}: ${text})`,
      );
    }
  }

  if (isDefaultCompanyCheck) {
    const navigation = await revealCompanyNavigation(page);
    for (const href of routes) {
      assert.equal(
        await navigation.locator(`a[href="${href}"]`).count(),
        1,
        `${viewport.width}px company navigation is missing ${href}`,
      );
    }
    assert.equal(await page.locator('#sidebar').count(), 1, `${viewport.width}px company route lost the site navigation`);
    assert.equal(await page.locator('.site-mode-switcher-trigger').count(), 0, `${viewport.width}px site selection belongs in the login dialog`);
  }

  assert.deepEqual(pageErrors, [], `${viewport.width}px page errors: ${pageErrors.join(' | ')}`);
  await context.close();
  return measurements;
}

const browser = await chromium.launch({
  executablePath: await resolveExecutablePath(),
  headless: true,
});

try {
  for (const viewport of [
    { width: 1366, height: 860 },
    { width: 390, height: 844 },
  ]) {
    const measurements = await runViewport(browser, viewport);
    console.log(`${viewport.width}px`, measurements.map(({ href, durationMs }) => `${href}=${durationMs}ms`).join(' '));
  }
} finally {
  await browser.close();
}
