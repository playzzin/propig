import assert from 'node:assert/strict';
import { access, mkdir, writeFile } from 'node:fs/promises';
import path from 'node:path';
import { chromium } from 'playwright-core';
import axe from 'axe-core';

const url = new URL('/corp/company/staff-intro', process.env.BASE_URL || 'http://localhost:3002').href;
const output = path.resolve(process.env.STAFF_VERIFY_OUTPUT || '.tmp-staff-motion/ceo-network');
const candidates = [process.env.CHROME_PATH, 'C:/Program Files/Google/Chrome/Application/chrome.exe', 'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe', '/usr/bin/chromium', '/usr/bin/google-chrome'].filter(Boolean);
let executablePath;
for (const candidate of candidates) {
  try { await access(candidate); executablePath = candidate; break; } catch { /* next installed browser */ }
}
assert.ok(executablePath, 'Set CHROME_PATH to an installed Chromium browser.');
await mkdir(output, { recursive: true });
const browser = await chromium.launch({ executablePath, headless: true });
const results = [];

async function waitForStaffPage(page) {
  // Wait for the streamed route to settle into a single visible staff page.
  await page.waitForFunction(() => {
    const titles = document.querySelectorAll('#staff-hero-title');
    return titles.length === 1 && titles[0].getBoundingClientRect().height > 0;
  });
  assert.match(await page.locator('#staff-hero').innerText(), /그뚠엔터 인사팀/);
}

async function verifyDirectory(page) {
  const profiles = page.getByRole('list', { name: '직원 명단' }).getByRole('button');
  const filters = page.getByRole('group', { name: '부서 필터' }).getByRole('button');
  assert.equal(await profiles.count(), 100);
  assert.equal(await filters.count(), 11, 'All departments and ten individual departments');
  await filters.nth(1).click();
  await page.locator('ul[aria-label="직원 명단"][data-filtered]').waitFor();
  const count = await profiles.count();
  assert.ok(count > 0 && count < 100);
  const trigger = profiles.first();
  const name = await trigger.locator('b').innerText();
  await trigger.press('Enter');
  const dialog = page.getByRole('dialog', { name, exact: true });
  await dialog.waitFor();
  await page.keyboard.press('Escape');
  await dialog.waitFor({ state: 'hidden' });
  assert.ok(await trigger.evaluate(button => document.activeElement === button), 'Closing a profile restores focus');
  await filters.first().click();
  assert.equal(await profiles.count(), 100);
}

async function verifyBusinessCard(page) {
  const board = page.locator('#staff-orbit');
  const ceo = board.getByRole('button', { name: /그뚠엔터\s*CEO · 사람/ });
  const card = board.getByRole('heading', { name: '그뚠엔터', exact: true });
  assert.equal(await ceo.count(), 1);
  await board.locator('[data-executive]').first().press('Enter');
  await card.waitFor({ state: 'hidden' });
  assert.equal(await ceo.getAttribute('aria-pressed'), 'false');
  await ceo.press('Enter');
  await card.waitFor();
  assert.equal(await ceo.getAttribute('aria-pressed'), 'true');
}

async function verifyOfficeDay(page, reduced) {
  const day = page.locator('#staff-day');
  const tabs = day.getByRole('tablist', { name: '그뚠엔터 시간대' }).getByRole('tab');
  const stage = day.locator('[data-scene]');
  await stage.scrollIntoViewIfNeeded();
  assert.equal(await tabs.count(), 4);
  if (!reduced) {
    await day.locator('[data-scene]:not([data-motion-paused])').waitFor();
    await page.waitForFunction(() => document.querySelector('#staff-day [data-scene]')?.getAnimations({ subtree: true })
      .some(animation => animation.playState === 'running'));
    await day.getByRole('button', { name: '일시정지' }).click();
  }
  await day.locator('[data-scene][data-motion-paused]').waitFor();
  assert.ok(await day.getByRole('button', { name: '자동 재생' }).isVisible());
  await tabs.first().press('Home');
  for (const scene of ['meeting', 'lunch', 'approve', 'night']) {
    await day.locator(`[data-scene="${scene}"]`).waitFor();
    assert.equal(await day.getByRole('tabpanel').getAttribute('aria-labelledby'), `office-tab-${scene}`);
    await day.getByRole('tab', { selected: true }).press('ArrowRight');
  }
  await day.locator('[data-scene="meeting"][data-still]').waitFor();
  // Let transient focus styles finish before checking the paused scene.
  await page.waitForFunction(() => document.querySelector('#staff-day [data-scene]')?.getAnimations({ subtree: true })
    .every(animation => animation.playState !== 'running'), undefined, { timeout: 2500 });
}

try {
  for (const viewport of [{ width: 1440, height: 900 }, { width: 1366, height: 860 }, { width: 390, height: 844 }]) {
    const context = await browser.newContext({ viewport, reducedMotion: 'no-preference' });
    const page = await context.newPage();
    const errors = [];
    page.on('pageerror', error => errors.push(error.message));
    await page.goto(url, { waitUntil: 'domcontentloaded' });
    await waitForStaffPage(page);
    await verifyDirectory(page);
    await verifyBusinessCard(page);
    await page.locator('#staff-orbit').scrollIntoViewIfNeeded();
    await page.screenshot({ path: path.join(output, `overview-${viewport.width}.png`) });
    await verifyOfficeDay(page, false);
    await page.screenshot({ path: path.join(output, `office-${viewport.width}.png`) });
    const layout = await page.locator('main#content-area').evaluate(main => ({
      pageOverflow: document.documentElement.scrollWidth > innerWidth,
      staffOverflow: main.scrollWidth > main.clientWidth,
    }));
    assert.deepEqual(layout, { pageOverflow: false, staffOverflow: false });

    await page.addScriptTag({ content: axe.source });
    const accessibility = await page.evaluate(async () => window.axe.run(document.querySelector('main#content-area'), { runOnly: { type: 'tag', values: ['wcag2a', 'wcag2aa', 'wcag21aa'] } }));
    const violations = accessibility.violations.map(item => ({ id: item.id, impact: item.impact, nodes: item.nodes.map(node => ({ target: node.target, summary: node.failureSummary })) }));
    assert.deepEqual(errors, [], 'No browser runtime errors.');
    assert.deepEqual(violations, [], 'No WCAG A/AA violations in staff page.');

    await page.emulateMedia({ reducedMotion: 'reduce' });
    await page.reload({ waitUntil: 'domcontentloaded' });
    await waitForStaffPage(page);
    await verifyOfficeDay(page, true);
    assert.deepEqual(errors, [], 'No hydration or runtime errors, including reduced-motion reload.');
    results.push({ viewport, layout, errors: [...errors], violations });
    await writeFile(path.join(output, 'results.json'), JSON.stringify(results, null, 2));
    console.log(`PASS ${viewport.width}px: staff directory, 그뚠엔터 CEO, 4 office scenes, keyboard/focus, pause, reduced motion, overflow, axe`);
    await context.close();
  }
} finally {
  await browser.close();
}
