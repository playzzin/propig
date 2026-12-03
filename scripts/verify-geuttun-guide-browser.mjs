#!/usr/bin/env node
// 그뚠 시작하기 안내(/propig/about) 브라우저 검사. Chromium 1440px·390px에서 가로 넘침, 키보드 포커스(모든 링크와
// 도움말 펼치기에 보이는 윤곽), 도움말 Enter 펼치기, axe 색 대비(AA), 동작 줄이기, 깨진 이미지를 확인하고 스크린샷을 남긴다.
// 로그인하지 않은 공개 화면만 본다. 에뮬레이터·운영 Firebase로 가는 요청은 모두 막는다(다른 작업공간 보호).
//
//   GEUTTUN_QA_BASE_URL=http://127.0.0.1:<port> GEUTTUN_QA_OUT=<폴더> node scripts/verify-geuttun-guide-browser.mjs
// 개발 서버는 NEXT_PUBLIC_PROPIG_LOCAL_EMULATORS=true NEXT_PUBLIC_FIREBASE_PROJECT_ID=demo-propig-local next dev,
// 또는 정적 내보내기(.next-static-export)를 띄운 주소. Chromium은 CHROME_PATH(없으면 설치된 Chrome)를 쓴다.
import assert from 'node:assert/strict';
import { existsSync, readFileSync } from 'node:fs';
import { mkdir } from 'node:fs/promises';
import { createRequire } from 'node:module';
import { join } from 'node:path';
import { chromium } from 'playwright-core';

const require = createRequire(import.meta.url);
const baseUrl = (process.env.GEUTTUN_QA_BASE_URL ?? '').replace(/\/$/, '');
assert.ok(/^http:\/\/(127\.0\.0\.1|localhost):\d+$/.test(baseUrl), 'GEUTTUN_QA_BASE_URL must be a local server');
const out = process.env.GEUTTUN_QA_OUT ?? 'qa-output/geuttun-guide';
const chromePath = process.env.CHROME_PATH ?? ['C:/Program Files/Google/Chrome/Application/chrome.exe', '/usr/bin/chromium', '/usr/bin/google-chrome']
  .find(path => existsSync(path));
assert.ok(chromePath, 'Chrome or Chromium is required (CHROME_PATH)');
await mkdir(out, { recursive: true });
const axeSource = readFileSync(require.resolve('axe-core/axe.min.js'), 'utf8');

const browser = await chromium.launch({ executablePath: chromePath, headless: true });
const results = [];
const blocked = [];

async function run(width, height, reducedMotion) {
  const context = await browser.newContext({ viewport: { width, height }, reducedMotion: reducedMotion ? 'reduce' : 'no-preference' });
  await context.route(/^https?:\/\/(?!127\.0\.0\.1:\d+\/|localhost:\d+\/).*/, route => {
    blocked.push(route.request().url());
    return route.abort();
  });
  // Local emulator ports belong to other workspaces: never reach them.
  await context.route(/^http:\/\/(127\.0\.0\.1|localhost):(19099|18080|19150|19199|15001|8\d{3})\//, route => {
    blocked.push(route.request().url());
    return route.abort();
  });
  const page = await context.newPage();
  const errors = [];
  page.on('pageerror', error => errors.push(error.message));
  const response = await page.goto(`${baseUrl}/propig/about`, { waitUntil: 'networkidle', timeout: 180_000 });
  assert.equal(response?.status(), 200, 'page loads');
  await page.locator('#geuttun-title').waitFor();
  const label = `${width}px${reducedMotion ? ' reduced motion' : ''}`;

  // Horizontal overflow: the document and every element inside the guide stay within the viewport.
  const overflow = await page.evaluate(() => {
    const root = document.querySelector('[data-geuttun-theme]');
    const wide = [...root.querySelectorAll('*')].filter(node => {
      const rect = node.getBoundingClientRect();
      return rect.width > 0 && (rect.right > window.innerWidth + 1 || rect.left < -1);
    }).map(node => `${node.tagName}.${node.className}`);
    return { scroll: document.documentElement.scrollWidth - window.innerWidth, wide: wide.slice(0, 5) };
  });
  assert.ok(overflow.scroll <= 1, `${label}: page scrolls horizontally by ${overflow.scroll}px`);
  assert.deepEqual(overflow.wide, [], `${label}: elements overflow`);

  // The app shell scrolls only #content-area: the guide must be inside it and scroll with the wheel.
  await page.mouse.move(width / 2, height / 2);
  await page.mouse.wheel(0, 1200);
  await page.waitForTimeout(300);
  const scrolled = await page.evaluate(() => {
    const area = document.getElementById('content-area');
    return { inside: !!area?.querySelector('#geuttun-title'), top: area?.scrollTop ?? 0 };
  });
  assert.ok(scrolled.inside && scrolled.top > 0, `${label}: guide scrolls inside #content-area (${JSON.stringify(scrolled)})`);
  await page.evaluate(() => { document.getElementById('content-area').scrollTop = 0; });

  // Images decode (example widget captures).
  const images = await page.evaluate(async () => {
    const list = [...document.querySelectorAll('[data-geuttun-theme] img')];
    list.forEach(img => { img.loading = 'eager'; });
    await Promise.all(list.map(img => img.decode().catch(() => null)));
    return list.map(img => ({ src: img.getAttribute('src'), ok: img.naturalWidth > 0 }));
  });
  assert.equal(images.length, 3); // 그뚠앱 4×2: 할 일, 오늘 요약, 고정 메모 (오늘 습관은 은퇴)
  for (const image of images) assert.ok(image.ok, `${label}: image ${image.src} decodes`);

  // Keyboard: Tab through the guide. Every interactive element is reachable and shows a visible focus outline.
  const interactive = await page.locator('[data-geuttun-theme] a[href], [data-geuttun-theme] summary').count();
  const seen = new Set();
  await page.locator('#geuttun-title').click();
  for (let step = 0; step < interactive + 40 && seen.size < interactive; step += 1) {
    await page.keyboard.press('Tab');
    const focus = await page.evaluate(() => {
      const active = document.activeElement;
      if (!active || !active.closest('[data-geuttun-theme]')) return null;
      const style = getComputedStyle(active);
      const rect = active.getBoundingClientRect();
      return {
        key: `${active.tagName}:${active.getAttribute('href') ?? active.textContent.trim().slice(0, 30)}`,
        outline: style.outlineStyle !== 'none' && parseFloat(style.outlineWidth) >= 2,
        size: Math.min(rect.width, rect.height),
        target: active.tagName === 'SUMMARY' || active.closest('[class*="storeRow"], nav') ? Math.min(rect.width, rect.height) : null,
      };
    });
    if (!focus) continue;
    assert.ok(focus.outline, `${label}: focus outline on ${focus.key}`);
    if (focus.target !== null) assert.ok(focus.target >= 44, `${label}: ${focus.key} target ${focus.target}px`);
    seen.add(focus.key);
  }
  assert.equal(seen.size, interactive, `${label}: reached ${seen.size}/${interactive} interactive elements by Tab`);

  // Help items open with the keyboard.
  const firstHelp = page.locator('details summary').first();
  await firstHelp.focus();
  await page.keyboard.press('Enter');
  assert.equal(await page.locator('details').first().evaluate(node => node.open), true, `${label}: Enter opens help`);
  await page.locator('details').evaluateAll(nodes => nodes.forEach(node => { node.open = true; }));

  // Reduced motion: the disclosure marker does not animate.
  const transition = await page.locator('details summary').first().evaluate(node => getComputedStyle(node, '::before').transitionDuration);
  if (reducedMotion) assert.ok(/^0s(, 0s)*$/.test(transition), `${label}: no transition (${transition})`);

  // axe: colour contrast (WCAG AA) and the other WCAG A/AA rules, all help items open.
  await page.addScriptTag({ content: axeSource });
  const axe = await page.evaluate(async () => {
    const result = await window.axe.run(document.querySelector('[data-geuttun-theme]'), {
      runOnly: { type: 'tag', values: ['wcag2a', 'wcag2aa', 'wcag21aa'] },
    });
    return result.violations.map(violation => ({ id: violation.id, nodes: violation.nodes.slice(0, 3).map(node => node.target.join(' ')) }));
  });
  assert.deepEqual(axe, [], `${label}: axe violations ${JSON.stringify(axe)}`);
  assert.deepEqual(errors, [], `${label}: page errors`);

  const name = `guide-${width}${reducedMotion ? '-reduced' : ''}`;
  await page.locator('details').evaluateAll(nodes => nodes.forEach((node, index) => { node.open = index < 2; }));
  // The app shell scrolls an inner container, so grow the viewport to the guide's height for a whole-page shot.
  await page.evaluate(() => document.activeElement?.blur());
  const fullHeight = () => page.evaluate(() => {
    const area = document.getElementById('content-area');
    area.scrollTop = 0;
    return Math.ceil(area.getBoundingClientRect().top + area.scrollHeight);
  });
  for (let pass = 0; pass < 3; pass += 1) {
    const needed = Math.min(Math.max(await fullHeight(), height), 16_000);
    if (needed === page.viewportSize().height) break;
    await page.setViewportSize({ width, height: needed });
    await page.waitForTimeout(200);
  }
  await page.screenshot({ path: join(out, `${name}.png`), fullPage: true });
  results.push(`${label}: no overflow, ${images.length} images, ${seen.size} focus stops with outline, axe AA clean`);
  await context.close();
}

try {
  await run(1440, 900, false);
  await run(390, 844, false);
  await run(390, 844, true);
} finally {
  await browser.close();
}
for (const line of results) console.log(`PASS ${line}`);
console.log(`PASS external and emulator requests blocked: ${blocked.length}`);
