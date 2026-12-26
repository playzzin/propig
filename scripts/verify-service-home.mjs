// Public navigation only. Never signs in, submits a proposal or writes to an album.
import assert from 'node:assert/strict';
import { chromium } from 'playwright-core';

const baseURL = process.env.SERVICE_HOME_URL || 'http://127.0.0.1:3177';
const browser = await chromium.launch({ executablePath: process.env.CHROME_PATH, headless: true });
try {
  for (const width of [1440, 390, 320]) {
    const context = await browser.newContext({
      baseURL, locale: 'ko-KR', viewport: { width, height: width === 320 ? 670 : 900 },
      hasTouch: width < 600, isMobile: width < 600,
    });
    const page = await context.newPage();
    page.setDefaultTimeout(12000);
    const exceptions = [];
    page.on('pageerror', error => exceptions.push(error.message));
    const open = async path => {
      const response = await page.goto(path, { waitUntil: 'domcontentloaded', timeout: 60000 });
      assert.equal(response.status(), 200, path);
    };
    await open('/');
    await page.waitForLoadState('load');
    await page.waitForFunction(() => document.fonts.status === 'loaded');
    await page.waitForTimeout(1100); // Let the client attach handlers to the exported HTML.
    const services = page.locator('main [data-service]');
    await services.first().waitFor();
    assert.deepEqual(await services.locator('h2').allTextContents(), ['그뚠엔터', '그뚠스토리', '그뚠웹']);
    assert.deepEqual(await services.evaluateAll(cards => cards.map(c => c.querySelector('a').pathname)), ['/corp', '/blog', '/propig']);
    assert.equal(await page.locator('main a[href^="/admin/"]').count(), 0);
    assert.ok(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth));
    assert.ok(await services.last().evaluate(c => c.getBoundingClientRect().bottom <= innerHeight));
    const search = page.getByRole('button', { name: '통합 검색', exact: true });
    await search.click();
    const dialog = page.locator('dialog:modal');
    const input = dialog.locator('input[type=search]');
    for (const [query, path] of [
      ['그뚠웹', '/propig'], ['그뚠엔터', '/corp'], ['그뚠스토리', '/blog'],
      ['그뚠앱', '/propig/about'], ['그뚠뎃', '/propig/about'], ['입사지원', '/corp/careers/apply'],
    ]) {
      await input.fill(query);
      await dialog.locator('[role=option]').first().waitFor();
      assert.equal(await dialog.locator('[role=option]').first().getAttribute('href'), path, query);
    }
    await input.fill('국내 증시');
    await dialog.getByText('검색 결과 없음').waitFor();
    await page.keyboard.press('Escape');
    await dialog.waitFor({ state: 'detached' });
    assert.ok(await search.evaluate(button => document.activeElement === button));
    await page.getByRole('button', { name: '로그인', exact: true }).click();
    await page.locator('[role=dialog]').first().waitFor();
    assert.equal(new URL(page.url()).pathname, '/');
    await page.keyboard.press('Escape');
    await page.locator('[role=dialog]').first().waitFor({ state: 'hidden' });

    await page.keyboard.press('Control+k');
    await input.fill('제휴');
    const investment = dialog.locator('a[href="/corp/partnership/investment"]');
    if (width === 1440) {
      await input.dispatchEvent('keydown', { key: 'Enter', isComposing: true, keyCode: 229 });
      assert.ok(await dialog.isVisible(), 'IME confirmation must not navigate');
      await input.press('Shift+Tab');
      assert.ok(await dialog.getByRole('button', { name: '검색 닫기' }).evaluate(el => el === document.activeElement));
      await page.keyboard.press('Enter');
      await dialog.waitFor({ state: 'detached' });
      assert.equal(new URL(page.url()).pathname, '/');
      await page.keyboard.press('Control+k');
      await input.fill('제휴');
      const filter = dialog.getByRole('button', { name: '콘텐츠', exact: true });
      await filter.press('Enter');
      assert.equal(await filter.getAttribute('aria-pressed'), 'true');
      await dialog.getByRole('button', { name: '전체', exact: true }).press('Enter');
      await investment.press('Enter');
    } else {
      await investment.tap();
    }
    await page.waitForURL('**/corp/partnership/investment', { timeout: 60000 });
    await page.getByRole('heading', { name: /한 줄이면/ }).first().waitFor();

    await open('/blog');
    const gallery = page.getByRole('link', { name: /그뚠이 그림 모음/ });
    await gallery.waitFor();
    assert.equal(await gallery.getAttribute('href'), '/blog/characters#emoticons');
    assert.equal(await page.locator('a[href="/admin/photos"]').count(), 0);
    await open('/admin/photos');
    await page.getByRole('heading', { name: '사진첩 관리 권한이 필요해요' }).waitFor();
    assert.equal(await page.locator('input[type=file]').count(), 0);
    await open('/workspace');
    await page.getByRole('heading', { name: /판단하는 ERP 홈/ }).waitFor();
    assert.equal(await page.locator('main a[href^="/admin/"]').count(), 0);
    assert.deepEqual(exceptions, []);
    console.log('PASS', width, 'service links, login, keyboard, search, partnership, album gate, ERP');
    await context.close();
  }
} finally {
  await browser.close();
}
