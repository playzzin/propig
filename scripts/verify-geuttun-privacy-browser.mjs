#!/usr/bin/env node
// 개인정보처리방침(/propig/privacy) 브라우저 검사. Chromium 1440px·390px에서 초안 표시(운영자 값이 빌 때만), 가로 넘침,
// #content-area 스크롤, 키보드 포커스 윤곽, axe WCAG 2.1 A/AA(대비 포함)를 확인하고 전체 화면을 찍는다.
// 외부·에뮬레이터 요청은 모두 막는다.
//
//   GEUTTUN_QA_BASE_URL=http://127.0.0.1:<port> GEUTTUN_QA_OUT=<폴더> node scripts/verify-geuttun-privacy-browser.mjs
// 정적 내보내기(.next-static-export)를 띄운 주소 또는 개발 서버. Chromium은 CHROME_PATH(없으면 설치된 Chrome).
import assert from 'node:assert/strict';
import { existsSync, readFileSync } from 'node:fs';
import { mkdir } from 'node:fs/promises';
import { createRequire } from 'node:module';
import { join } from 'node:path';
import { chromium } from 'playwright-core';

const require = createRequire(import.meta.url);
const baseUrl = (process.env.GEUTTUN_QA_BASE_URL ?? '').replace(/\/$/, '');
assert.ok(/^http:\/\/(127\.0\.0\.1|localhost):\d+$/.test(baseUrl), 'GEUTTUN_QA_BASE_URL must be a local server');
const out = process.env.GEUTTUN_QA_OUT ?? 'qa-output/geuttun-privacy';
const chromePath = process.env.CHROME_PATH ?? ['C:/Program Files/Google/Chrome/Application/chrome.exe', '/usr/bin/chromium', '/usr/bin/google-chrome']
  .find(path => existsSync(path));
assert.ok(chromePath, 'Chrome or Chromium is required (CHROME_PATH)');
await mkdir(out, { recursive: true });
const axeSource = readFileSync(require.resolve('axe-core/axe.min.js'), 'utf8');
const origin = new URL(baseUrl).origin;

const browser = await chromium.launch({ executablePath: chromePath, headless: true });
const results = [];
try {
  for (const [width, height] of [[1440, 900], [390, 844]]) {
    const context = await browser.newContext({ viewport: { width, height } });
    await context.route(url => url.origin !== origin, route => route.abort());
    await context.route(/:(19099|18080|19150|19199|15001)\//, route => route.abort());
    const page = await context.newPage();
    const errors = [];
    page.on('pageerror', error => errors.push(error.message));
    const response = await page.goto(`${baseUrl}/propig/privacy`, { waitUntil: 'networkidle', timeout: 180_000 });
    assert.equal(response?.status(), 200);
    await page.locator('#privacy-title').waitFor();
    const label = `${width}px`;

    // 운영자 값이 비어 있을 때(‘[오너 입력]’)만 초안이다. 초안이면 제목 위에 표시하고, 다 채우면 표시도 대괄호도 없어야 한다.
    const draft = page.locator('[data-privacy-draft="true"]');
    const article = await page.locator('article').innerText();
    const isDraft = article.includes('[오너 입력]');
    if (isDraft) {
      assert.ok(await draft.isVisible(), `${label}: draft notice visible`);
      assert.match(await draft.innerText(), /초안 — 공개 전 오너 검토 필요/);
      assert.ok(await draft.evaluate(node => {
        const title = document.getElementById('privacy-title');
        return node.getBoundingClientRect().top < title.getBoundingClientRect().top;
      }), `${label}: draft notice is above the title`);
    } else {
      assert.equal(await draft.count(), 0, `${label}: no draft notice once owner values are filled`);
      assert.doesNotMatch(article, /\[[^\]]*(오너|확인)[^\]]*\]/, `${label}: no owner brackets left`);
    }

    const overflow = await page.evaluate(() => document.documentElement.scrollWidth - window.innerWidth);
    assert.ok(overflow <= 1, `${label}: page scrolls horizontally by ${overflow}px`);

    await page.mouse.move(width / 2, height / 2);
    await page.mouse.wheel(0, 800);
    await page.waitForTimeout(300);
    assert.ok(await page.evaluate(() => document.getElementById('content-area').scrollTop > 0), `${label}: scrolls`);

    const stops = await page.locator('[data-geuttun-theme] a[href], [data-geuttun-theme] [tabindex="0"]').count();
    const seen = new Set();
    await page.locator('#privacy-title').click();
    for (let step = 0; step < stops + 40 && seen.size < stops; step += 1) {
      await page.keyboard.press('Tab');
      const focus = await page.evaluate(() => {
        const active = document.activeElement;
        if (!active?.closest('[data-geuttun-theme]')) return null;
        const style = getComputedStyle(active);
        return { key: active.getAttribute('href') ?? active.getAttribute('aria-label'), outline: style.outlineStyle !== 'none' && parseFloat(style.outlineWidth) >= 2 };
      });
      if (!focus) continue;
      assert.ok(focus.outline, `${label}: focus outline on ${focus.key}`);
      seen.add(focus.key);
    }
    assert.equal(seen.size, stops, `${label}: reached ${seen.size}/${stops} focus stops`);

    await page.addScriptTag({ content: axeSource });
    const axe = await page.evaluate(async () => {
      const result = await window.axe.run(document.querySelector('[data-geuttun-theme]'), { runOnly: { type: 'tag', values: ['wcag2a', 'wcag2aa', 'wcag21aa'] } });
      return result.violations.map(violation => ({ id: violation.id, nodes: violation.nodes.slice(0, 3).map(node => node.target.join(' ')) }));
    });
    assert.deepEqual(axe, [], `${label}: axe ${JSON.stringify(axe)}`);
    assert.deepEqual(errors, [], `${label}: page errors`);

    await page.evaluate(() => { document.activeElement?.blur(); document.getElementById('content-area').scrollTop = 0; });
    const full = await page.evaluate(() => {
      const area = document.getElementById('content-area');
      return Math.ceil(area.getBoundingClientRect().top + area.scrollHeight);
    });
    await page.setViewportSize({ width, height: Math.min(Math.max(full, height), 16_000) });
    await page.waitForTimeout(200);
    await page.screenshot({ path: join(out, `privacy-${width}.png`), fullPage: true });
    results.push(`${label}: ${isDraft ? 'draft notice on top' : 'final, no owner brackets'}, no overflow, scrolls, ${seen.size} focus stops with outline, axe AA clean`);
    await context.close();
  }
} finally {
  await browser.close();
}
for (const line of results) console.log(`PASS ${line}`);
