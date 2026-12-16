import assert from 'node:assert/strict';
import { access } from 'node:fs/promises';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { chromium } from 'playwright-core';

// Run only against the newly built shell. Never starts/stops a server or writes user data.
const baseUrl = process.env.SIDEBAR_VERIFY_URL || process.env.BASE_URL || 'http://127.0.0.1:3002';
assert.ok(['127.0.0.1', 'localhost', '[::1]'].includes(new URL(baseUrl).hostname), 'Local QA only');
const candidates = [process.env.CHROME_PATH, process.env.PLAYWRIGHT_CHROMIUM_EXECUTABLE_PATH,
  '/usr/bin/chromium', '/usr/bin/google-chrome',
  'C:\\Program Files\\Google\\Chrome\\Application\\chrome.exe'].filter(Boolean);
let executablePath;
for (const candidate of candidates) {
  try { await access(candidate); executablePath = candidate; break; } catch { /* next */ }
}
assert.ok(executablePath, 'Set CHROME_PATH to installed Chromium');
const browser = await chromium.launch({ executablePath, headless: true, args: ['--no-sandbox'] });
const results = [];

async function seedCompanyMenu(context, menuPlacement) {
  await context.route('https://firestore.googleapis.com/**', (route) => route.abort());
  await context.addInitScript((placement) => {
    localStorage.setItem('advanced_menu_manager_data', JSON.stringify({
      corp: {
        name: '그냥돼지', icon: 'building', menuPlacement: placement, trash: [],
        menu: [
          { id: 'corp-company-intro', text: '회사소개', path: '/corp/company/introduction', type: 'folder', sub: [
            { id: 'company', text: '회사소개', path: '/corp/company/introduction', type: 'link' },
            { id: 'product', text: '제품소개', path: '/corp/company/product-introduction', type: 'link' },
            { id: 'internal', text: '내부 자료', path: '/admin/internal', roles: ['admin'], type: 'link' },
          ] },
          { id: 'corp-partnership', text: '사업 제휴', path: '/corp/partnership/business', type: 'link' },
        ],
      },
    }));
    localStorage.setItem('advanced_menu_manager_data_version', '46');
  }, menuPlacement);
}

try {
  for (const width of [1440, 390]) {
    const context = await browser.newContext({ viewport: { width, height: 900 } });
    await seedCompanyMenu(context, 'left');
    const page = await context.newPage();
    const errors = [];
    page.on('pageerror', (error) => errors.push(error.message));
    await page.goto(`${baseUrl}/corp/company/introduction`, { waitUntil: 'domcontentloaded' });
    await page.locator('.sidebar-brand[href="/corp"]').waitFor({ state: 'attached' });
    const sidebar = page.locator('#sidebar[data-menu-placement="left"]');
    await sidebar.waitFor({ state: 'attached' });
    const toggle = page.locator('.sidebar-collapse-toggle');
    // Wait for React's event props before the first interaction; SSR controls
    // can be visible while hydration is still pending.
    await page.waitForFunction(() => {
      const el = document.querySelector('.sidebar-collapse-toggle');
      if (!el) return false;
      const key = Object.keys(el).find(key => key.startsWith('__reactProps$'));
      return key && typeof el[key]?.onClick === 'function';
    });
    if (width < 821) {
      await page.locator('#mobile-menu-toggle').click();
      await page.waitForFunction(() => document.querySelector('#sidebar')?.classList.contains('mobile-open'));
    } else {
      const wasCollapsed = await sidebar.evaluate((el) => el.classList.contains('collapsed'));
      await toggle.click();
      await page.waitForFunction((previous) => document.querySelector('#sidebar')?.classList.contains('collapsed') !== previous, wasCollapsed);
      if (!wasCollapsed) await toggle.click();
      await page.waitForFunction(() => !document.querySelector('#sidebar')?.classList.contains('collapsed'));
    }
    const metrics = await sidebar.locator('.nav-btn').evaluateAll((elements) => elements.map((el) => ({
      height: el.getBoundingClientRect().height,
      font: getComputedStyle(el).fontSize,
      icon: getComputedStyle(el.querySelector('.nav-icon')).fontSize,
    })));
    assert.ok(metrics.length > 0, 'Menu rendered');
    for (const metric of metrics) {
      assert.equal(metric.font, '13px');
      assert.equal(metric.icon, '15px');
      assert.ok(width < 821 ? metric.height >= 44 : metric.height >= 36 && metric.height <= 38, JSON.stringify(metric));
    }
    assert.equal(await page.locator('.nav-list').evaluate((el) => getComputedStyle(el).gap), '2px');
    assert.equal(await page.locator('button button, a button, button a').count(), 0, 'No nested interactive controls');
    // Cancellation must retain the current route and the open drawer.
    await page.evaluate(() => {
      window.__sidebarGuard = (event) => { window.__sidebarGuardHref = event.detail.href; event.preventDefault(); };
      window.addEventListener('propig:before-navigation', window.__sidebarGuard);
    });
    await page.locator('.sidebar-brand').click();
    assert.equal(new URL(page.url()).pathname, '/corp/company/introduction');
    assert.equal(await page.evaluate(() => window.__sidebarGuardHref), '/corp');
    await page.evaluate(() => window.removeEventListener('propig:before-navigation', window.__sidebarGuard));
    if (width < 821) {
      await toggle.click();
      await page.waitForFunction(() => document.querySelector('#sidebar')?.hasAttribute('inert'));
      for (const selector of ['#mobile-menu-toggle', '.mobile-brand-link']) {
        const box = await page.locator(selector).boundingBox();
        assert.ok(box && box.width >= 44 && box.height >= 44, `${selector} touch target`);
      }
      await page.locator('.mobile-brand-link').click();
    } else {
      await toggle.click();
      await page.waitForFunction(() => Math.abs(document.querySelector('#sidebar').getBoundingClientRect().width - 56) < 0.1);
      const box = await sidebar.boundingBox();
      const toggleBox = await toggle.boundingBox();
      const logoBox = await page.locator('.sidebar-brand').boundingBox();
      assert.equal(box.width, 56, 'compact rail width');
      assert.ok(toggleBox.x < box.x + 14 && toggleBox.y < box.y + 20, 'top-left toggle');
      assert.ok(toggleBox.y + toggleBox.height <= logoBox.y, 'logo and toggle do not overlap');
      await page.screenshot({ path: join(tmpdir(), 'propig-sidebar-compact-final.png') });
      await page.locator('.sidebar-brand').click();
    }
    await page.waitForURL((url) => url.pathname === '/corp');
    assert.ok(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth + 1 && document.body.scrollWidth <= innerWidth + 1), 'No horizontal overflow');
    assert.deepEqual(errors, [], 'No uncaught page errors');
    results.push({ width, placement: 'left', rows: metrics.length, metrics, home: '/corp' });
    await context.close();
  }
  for (const width of [1440, 390]) {
    const context = await browser.newContext({ viewport: { width, height: 900 } });
    // The old company label upgrades without changing the default top placement.
    await seedCompanyMenu(context);
    const page = await context.newPage();
    const errors = [];
    page.on('pageerror', (error) => errors.push(error.message));
    await page.goto(`${baseUrl}/corp/company/introduction`, { waitUntil: 'domcontentloaded' });
    const sidebar = page.locator('#sidebar[data-menu-placement="top"]');
    await sidebar.locator('.sidebar-brand[aria-label="그뚠엔터 홈"]').waitFor({ state: 'attached' });
    const header = page.locator('#header');
    const mobileToggle = page.locator('#mobile-menu-toggle');
    if (width < 821) {
      assert.equal(await header.locator('.header-title-block').evaluate((element) => getComputedStyle(element).clipPath), 'inset(50%)');
      await mobileToggle.click();
      await sidebar.locator('a[href="/corp/company/product-introduction"]').waitFor({ state: 'visible' });
      assert.ok(await header.evaluate((element) => element.inert), 'the open drawer takes focus from the header');
      await sidebar.evaluate((element) => Promise.all(element.getAnimations().map((animation) => animation.finished)));
      const drawer = await sidebar.boundingBox();
      assert.ok(drawer && Math.abs(drawer.y) <= 1 && Math.abs(drawer.width - width) <= 1 && drawer.height < 850, 'mobile top drawer');
      await page.keyboard.press('Escape');
      await page.waitForFunction(() => document.activeElement?.id === 'mobile-menu-toggle');
      await mobileToggle.click();
    } else {
      assert.ok(await sidebar.locator('.sidebar-collapse-toggle').isHidden());
      const bar = await sidebar.boundingBox();
      const headerBox = await header.boundingBox();
      const main = await page.locator('.main-view').boundingBox();
      assert.ok(bar && headerBox && main, 'navigation, header and content are visible');
      assert.ok(Math.abs(bar.y - headerBox.y) <= 1 && Math.abs(bar.height - headerBox.height) <= 1, 'navigation and header share one row');
      assert.ok(Math.abs(bar.width + headerBox.width - width) <= 1 && main.y >= bar.y + bar.height - 1, 'content starts below the combined header');
      const title = await header.locator('.header-title-block .route-title').boundingBox();
      await page.locator('main h1#company-introduction-title:visible').waitFor();
      assert.equal(await page.locator('h1:visible').count(), 1, 'Only the page content has a visible primary heading');
      const login = await header.getByRole('button', { name: '로그인' }).boundingBox();
      assert.ok(title && login && Math.abs(title.y + title.height / 2 - login.y - login.height / 2) <= 2, 'title and login are on the same line');
      const group = sidebar.getByRole('button', { name: '회사소개', exact: true });
      await group.click();
      const dropdown = sidebar.locator('#site-navigation-submenu');
      await dropdown.waitFor({ state: 'visible' });
      assert.equal(await dropdown.locator('a[href="/corp/company/introduction"]').count(), 1, 'duplicate parent and child destinations appear once');
      await group.focus();
      await page.keyboard.press('Tab');
      assert.ok(await dropdown.evaluate((element) => element.contains(document.activeElement)), 'Tab enters submenu');
      await page.keyboard.press('Escape');
      await dropdown.waitFor({ state: 'hidden' });
      assert.equal(await group.getAttribute('aria-expanded'), 'false');
      assert.ok(await group.evaluate((element) => element === document.activeElement), 'Escape restores focus');
      await group.click();
    }
    assert.equal(await sidebar.getByText('내부 자료', { exact: true }).count(), 0, 'submenu uses access-filtered items');
    await sidebar.locator('a[href="/corp/company/product-introduction"]').click();
    await page.waitForURL((url) => url.pathname === '/corp/company/product-introduction');
    assert.equal(await sidebar.locator('.popover-card.active').count(), 0);
    assert.ok(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth + 1), 'No horizontal overflow');
    assert.deepEqual(errors, [], 'No uncaught page errors');
    results.push({ width, placement: 'top', destination: '/corp/company/product-introduction' });
    await context.close();
  }
  for (const [source, home] of [['/propig/memos', '/propig'], ['/blog', '/blog']]) {
    const page = await browser.newPage({ viewport: { width: 1440, height: 900 } });
    await page.goto(`${baseUrl}${source}`, { waitUntil: 'domcontentloaded' });
    const brand = page.locator(`.sidebar-brand[href="${home}"]`);
    await brand.waitFor({ state: 'visible' });
    await page.waitForFunction(() => {
      const el = document.querySelector('.sidebar-brand');
      const key = Object.keys(el).find(key => key.startsWith('__reactProps$'));
      return key && typeof el[key]?.onClick === 'function';
    });
    await brand.click();
    await page.waitForURL(url => url.pathname === home);
    assert.equal(await page.locator('#sidebar.collapsed').count(), 0, 'logo must not collapse navigation');
    results.push({ source, home });
    await page.close();
  }
  console.log(JSON.stringify({ passed: true, results }, null, 2));
} finally {
  await browser.close();
}
