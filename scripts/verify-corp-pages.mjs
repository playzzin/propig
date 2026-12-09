import assert from 'node:assert/strict';
import { access, mkdir } from 'node:fs/promises';
import path from 'node:path';
import { chromium } from 'playwright-core';
import { captureVerifiedScreenshot, waitForAnimationFrame } from './screenshot-quality.mjs';

const baseUrl = process.env.CORP_PAGES_URL || process.env.ERP_HOME_URL || process.env.BASE_URL || 'http://localhost:3002/';
const screenshotDir = path.resolve(process.env.CORP_PAGES_SCREENSHOT_DIR || '.tmp-corp-pages');
const corruptedTextPattern =
  /[\u{fffd}\u{c3}\u{c2}\u{ec}\u{ed}\u{eb}\u{ea}\u{f0}\u{5360}\u{5a9b}\u{6d39}\u{be18}\u{afa9}\u{317c}\u{bfc9}\u{c495}\u{c208}\u{c88e}\u{317b}\u{317d}\u{be2f}\u{b497}\u{f9cf}\u{b76f}\u{bac1}\u{7b4c}\u{7515}\u{63f6}\u{91ab}]/u;

const viewports = [
  { name: 'desktop', width: 1366, height: 860, isMobile: false },
  { name: 'mobile', width: 390, height: 844, isMobile: true },
];

const pageSpecs = [
  {
    slug: 'corp-home',
    path: '/corp',
    requiredTexts: ['기업 사이트 홈', '기업 운영 메뉴', '사업제휴', '제휴하기'],
    targets: [
      { label: 'hero heading', selector: 'main#content-area h1', text: '기업 사이트 홈', minWidth: 140, minHeight: 18 },
      { label: 'operations menu', selector: 'h2,section,div', text: '기업 운영 메뉴', minWidth: 180, minHeight: 28 },
      { label: 'partnership entry', selector: '#content-area a,#content-area article,#content-area button', text: '사업제휴', minWidth: 90, minHeight: 38 },
    ],
  },
  {
    slug: 'company-introduction',
    path: '/corp/company/introduction',
    requiredTexts: ['방구석에서,', '세계로!', '네 브랜드', '일하는 방식'],
    screenshotProbe: { label: 'global introduction heading', selector: '#company-introduction-title' },
    targets: [
      { label: 'global introduction heading', selector: '#company-introduction-title', text: '세계로!', minWidth: 140, minHeight: 30 },
      { label: 'brands section', selector: '#company-brands', text: '네 브랜드', minWidth: 150, minHeight: 28 },
    ],
  },
  {
    slug: 'product-introduction',
    path: '/corp/company/product-introduction',
    requiredTexts: ['제품소개', 'PRODUCT CATALOG', '데스크테리어 IoT 구축', '웹·앱 개발', '크리에디터'],
    screenshotProbe: { label: 'business panorama', selector: '#product-business-panorama', minWidth: 280, minHeight: 180 },
    visualReadySelector: '#product-film-title',
    targets: [
      { label: 'product heading', selector: '#product-catalog-title', text: '제품소개', minWidth: 90, minHeight: 18 },
      { label: 'product catalog', selector: 'h1,h2,section,div,span,strong', text: 'PRODUCT CATALOG', minWidth: 120, minHeight: 18 },
      { label: 'purchase consultation', selector: 'a', text: '구매 상담 신청', minWidth: 110, minHeight: 36 },
    ],
  },
  {
    slug: 'staff-intro',
    path: '/corp/company/staff-intro',
    requiredTexts: ['한 사람의 방향, 함께 움직이는 조직.', '총괄본부장', 'CEO 중심 협업 네트워크', '사업확장부', '전략적 지원 조직'],
    visualReadySelector: '#staff-intro-title',
    interaction: 'staff-drawer',
    targets: [
      { label: 'staff heading', selector: '#staff-intro-title', text: '한 사람의 방향, 함께 움직이는 조직.', minWidth: 200, minHeight: 28 },
      { label: 'division network', selector: 'span', text: 'CEO 중심 협업 네트워크', minWidth: 100, minHeight: 14 },
      { label: 'organization counts', selector: '[aria-label="조직 구성"]', text: '전문 부서', minWidth: 220, minHeight: 28 },
    ],
    performanceTargets: [
      { label: 'staff org nodes', selector: '[data-performance-region="staff-org-node"]', expectedCount: 10, contentVisibility: 'visible' },
      { label: 'staff support profiles', selector: '[data-performance-region="staff-flow-step"]', expectedCount: 5, contentVisibility: 'visible' },
    ],
  },
  {
    slug: 'ceo-intro',
    path: '/corp/company/ceo-intro',
    requiredTexts: ['대표인사말', '그뚠이 원맨쇼', '대표이력서', '창업배경', '대표통계', '연혁도'],
    screenshotProbe: { label: 'ceo greeting character', selector: 'img[alt="금색 재킷을 입고 마이크를 든 그뚠이 대표"]', minLuminanceRange: 20, minContrastPixelRatio: 0.002 },
    targets: [
      { label: 'ceo show stage', selector: '[data-act="opening"]', text: '그뚠이 원맨쇼', minWidth: 160, minHeight: 100 },
      { label: 'ceo greeting tab', selector: 'button', text: '대표인사말', minWidth: 100, minHeight: 34 },
      { label: 'ceo resume tab', selector: 'button', text: '대표이력서', minWidth: 100, minHeight: 34 },
    ],
  },
];

const executableCandidates = [
  process.env.CHROME_PATH,
  'C:\\Program Files\\Google\\Chrome\\Application\\chrome.exe',
  'C:\\Program Files (x86)\\Google\\Chrome\\Application\\chrome.exe',
  'C:\\Program Files\\Microsoft\\Edge\\Application\\msedge.exe',
  'C:\\Program Files (x86)\\Microsoft\\Edge\\Application\\msedge.exe',
  '/Applications/Google Chrome.app/Contents/MacOS/Google Chrome',
  '/Applications/Microsoft Edge.app/Contents/MacOS/Microsoft Edge',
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
      // Try the next local browser candidate.
    }
  }

  throw new Error('Chrome or Edge executable was not found. Set CHROME_PATH to a local Chromium-compatible browser.');
}

async function assertServerAvailable(url) {
  let response;

  try {
    response = await fetch(url, { signal: AbortSignal.timeout(5_000) });
  } catch (error) {
    throw new Error(`Corporate page is not reachable at ${url}. Start the app with "npm run dev". ${error}`);
  }

  assert.ok(response.ok, `Corporate page returned HTTP ${response.status} at ${url}`);
}

async function waitForRequiredText(page, spec) {
  await page.waitForLoadState('load', { timeout: 30_000 }).catch(() => {});
  await page.getByText(spec.requiredTexts[0]).first().waitFor({ state: 'attached', timeout: 20_000 });

  try {
    await page.waitForFunction(
      (requiredTexts) => {
        const bodyText = document.body?.textContent || '';
        return requiredTexts.every((text) => bodyText.includes(text));
      },
      spec.requiredTexts,
      { timeout: 20_000 },
    );
  } catch (error) {
    const bodyText = await page.evaluate(() => document.body?.textContent || '').catch(() => '');
    const missingTexts = spec.requiredTexts.filter((text) => !bodyText.includes(text));
    throw new Error(`${spec.slug} did not render required text: ${missingTexts.join(', ') || String(error)}`);
  }
}

async function scrollPageToTop(page) {
  let lastError;

  for (let attempt = 0; attempt < 4; attempt += 1) {
    try {
      await page.evaluate(() => {
        window.scrollTo(0, 0);
        document.documentElement.scrollTop = 0;
        document.body.scrollTop = 0;

        for (const element of Array.from(document.querySelectorAll('*'))) {
          if (element instanceof HTMLElement && element.scrollTop > 0) {
            element.scrollTop = 0;
          }
        }
      });
      return;
    } catch (error) {
      lastError = error;
      if (!String(error).includes('Execution context was destroyed')) throw error;
      await page.waitForLoadState('domcontentloaded', { timeout: 5_000 }).catch(() => {});
      await page.waitForTimeout(300);
    }
  }

  throw lastError;
}

async function waitForVisualReady(page, spec) {
  if (spec.slug === 'staff-intro') {
    await page.waitForFunction(() => document.querySelectorAll('#staff-intro-title').length === 1);
  }
  const imageSelector = spec.screenshotProbe?.selector;
  if (imageSelector?.startsWith('img')) {
    await page.waitForFunction((selector) => {
      const image = document.querySelector(selector);
      return image instanceof HTMLImageElement && image.complete && image.naturalWidth > 0;
    }, imageSelector, { timeout: 30_000 });
  }
  if (spec.visualReadySelector) {
    let lastError;
    let isReady = false;

    for (let attempt = 0; attempt < 4; attempt += 1) {
      try {
        await page.waitForFunction(
          (selector) => {
            const element = document.querySelector(selector);
            if (!(element instanceof HTMLElement)) return false;

            const style = window.getComputedStyle(element);
            const opacity = Number.parseFloat(style.opacity || '1');

            return style.display !== 'none' && style.visibility !== 'hidden' && opacity >= 0.98;
          },
          spec.visualReadySelector,
          { timeout: 15_000 },
        );
        isReady = true;
        break;
      } catch (error) {
        lastError = error;
        if (!String(error).includes('Execution context was destroyed')) throw error;
        await page.waitForLoadState('domcontentloaded', { timeout: 5_000 }).catch(() => {});
        await page.waitForTimeout(300);
      }
    }

    if (!isReady) {
      throw lastError;
    }
  }

  await waitForAnimationFrame(page);
}

async function waitForStaffDrawerVisualReady(page) {
  await page.waitForFunction(
    () => {
      const dialog = document.querySelector('[role="dialog"][aria-modal="false"][aria-labelledby="profile-drawer-title"]');
      if (!(dialog instanceof HTMLElement)) return false;

      const rect = dialog.getBoundingClientRect();
      const rightGap = window.innerWidth - rect.right;
      return rect.width > 280 && rightGap >= 0 && rightGap <= 32;
    },
    undefined,
    { timeout: 10_000 },
  );
  await waitForAnimationFrame(page);
}

async function evaluateCorporatePage(page, spec) {
  let lastError;

  for (let attempt = 0; attempt < 4; attempt += 1) {
    try {
      const evidence = await page.evaluate((currentSpec) => {
        const root = document.documentElement;
        const bodyText = document.body?.innerText || '';
        const requiredBodyText = document.body?.textContent || '';
        const missingLayout = [];
        const items = [];
        const performanceItems = [];

        const hasVisibleOpacity = (element) => {
          let current = element;

          while (current instanceof HTMLElement) {
            const opacity = Number.parseFloat(window.getComputedStyle(current).opacity || '1');
            if (opacity < 0.05) return false;
            current = current.parentElement;
          }

          return true;
        };

        const hasLayoutBox = (element) => {
          if (!(element instanceof HTMLElement)) return false;
          const style = window.getComputedStyle(element);
          const rect = element.getBoundingClientRect();
          return (
            style.display !== 'none' &&
            style.visibility !== 'hidden' &&
            rect.width > 0 &&
            rect.height > 0
          );
        };

        const isVisible = (element) => hasLayoutBox(element) && hasVisibleOpacity(element);
        const intersectsHorizontalViewport = (element) => {
          const rect = element.getBoundingClientRect();
          return rect.right >= -1 && rect.left <= window.innerWidth + 1;
        };

        const findByText = (selector, text) =>
          Array.from(document.querySelectorAll(selector)).find(
            (element) => element.textContent?.includes(text) && isVisible(element) && intersectsHorizontalViewport(element),
          );

        for (const target of currentSpec.targets) {
          const element = findByText(target.selector, target.text);
          if (!(element instanceof HTMLElement)) {
            missingLayout.push(target.label);
            continue;
          }

          const rect = element.getBoundingClientRect();
          items.push({
            ...target,
            left: rect.left,
            right: rect.right,
            top: rect.top,
            bottom: rect.bottom,
            width: rect.width,
            height: rect.height,
          });
        }

        for (const target of currentSpec.performanceTargets ?? []) {
          const elements = Array.from(document.querySelectorAll(target.selector)).filter(hasLayoutBox);
          performanceItems.push({
            ...target,
            count: elements.length,
            styles: elements.slice(0, 4).map((element) => {
              const style = window.getComputedStyle(element);
              return {
                contentVisibility: style.contentVisibility,
                containIntrinsicSize: style.containIntrinsicSize,
              };
            }),
          });
        }

        return {
          bodyText,
          headerNavLabels: Array.from(document.querySelectorAll('.corp-header-link'))
            .filter(isVisible)
            .map((element) => element.textContent?.trim())
            .filter(Boolean),
          companySectionNavLabels: Array.from(document.querySelectorAll('nav a'))
            .filter((element) => element.textContent && isVisible(element))
            .map((element) => element.textContent.replace(/\s+/g, ' ').trim())
            .filter(Boolean),
          scrollWidth: root.scrollWidth,
          viewportWidth: root.clientWidth,
          contentHeight: root.scrollHeight,
          missingTexts: currentSpec.requiredTexts.filter((text) => !requiredBodyText.includes(text)),
          missingLayout,
          items,
          performanceItems,
        };
      }, spec);

      if ((evidence.missingTexts.length > 0 || evidence.missingLayout.length > 0) && attempt < 3) {
        await page.waitForTimeout(350);
        await waitForAnimationFrame(page);
        continue;
      }

      return evidence;
    } catch (error) {
      lastError = error;
      if (!String(error).includes('Execution context was destroyed')) throw error;
      await page.waitForLoadState('domcontentloaded', { timeout: 5_000 }).catch(() => {});
      await page.waitForTimeout(300);
    }
  }

  throw lastError;
}

function assertCorporatePage(evidence, viewportName, spec) {
  assert.deepEqual(evidence.missingTexts, [], `${viewportName} ${spec.slug} is missing required copy`);
  assert.equal(corruptedTextPattern.test(evidence.bodyText), false, `${viewportName} ${spec.slug} contains corrupted Korean text`);
  assert.ok(evidence.scrollWidth <= evidence.viewportWidth + 1, `${viewportName} ${spec.slug} has horizontal overflow`);
  assert.ok(evidence.contentHeight >= 420, `${viewportName} ${spec.slug} did not render enough content`);

  assert.deepEqual(
    evidence.missingLayout,
    [],
    `${viewportName} ${spec.slug} missing layout evidence for: ${evidence.missingLayout.join(', ')}`,
  );

  for (const item of evidence.items) {
    assert.ok(item.width >= item.minWidth, `${viewportName} ${spec.slug} ${item.label} is too narrow: ${item.width}px`);
    assert.ok(item.height >= item.minHeight, `${viewportName} ${spec.slug} ${item.label} is too short: ${item.height}px`);
    assert.ok(item.left >= -1, `${viewportName} ${spec.slug} ${item.label} extends past the left viewport edge`);
    assert.ok(item.right <= evidence.viewportWidth + 1, `${viewportName} ${spec.slug} ${item.label} extends past the right viewport edge`);
  }

  for (const item of evidence.performanceItems ?? []) {
    assert.equal(item.count, item.expectedCount, `${viewportName} ${spec.slug} rendered an incomplete ${item.label} group`);
    for (const style of item.styles) {
      assert.equal(
        style.contentVisibility,
        item.contentVisibility,
        `${viewportName} ${spec.slug} ${item.label} must remain fully rendered for the compact organization board`,
      );
    }
  }
}

async function verifyStaffOverview(page, viewportName) {
  const board = page.locator('[data-staff-overview]');
  assert.equal(await board.locator('[data-team-profile]').count(), 100, `${viewportName} must expose all 100 teams`);
  assert.equal(await board.getByRole('button', { name: /상세 프로필 열기$/ }).count(), 125, `${viewportName} must expose every staff profile`);
  const stage = page.locator('#staff-collaboration');
  await stage.scrollIntoViewIfNeeded();
  await page.waitForFunction(() => document.querySelector('#staff-collaboration')?.getAttribute('data-running') === 'true');
  await stage.getByRole('button', { name: '대화 일시정지', exact: true }).click();
  await page.waitForFunction(() => document.querySelector('[data-staff-overview]')?.getAttribute('data-motion-running') === 'false');
  assert.equal(await board.evaluate(element => element.getAnimations({ subtree: true })
    .filter(animation => animation.effect?.getTiming().iterations === Infinity && animation.playState === 'running').length), 0,
  `${viewportName} pausing must stop continuous organization animations`);
  const step = Number(await stage.getAttribute('data-step'));
  await stage.getByRole('button', { name: '다음 대화', exact: true }).click();
  assert.equal(Number(await stage.getAttribute('data-step')), (step + 1) % 7, `${viewportName} paused conversation must support manual navigation`);
  await page.emulateMedia({ reducedMotion: 'reduce' });
  await page.waitForFunction(() => document.querySelector('#staff-collaboration button[aria-label="동작 줄임 설정으로 자동 재생 꺼짐"]')?.disabled === true);
  assert.equal(await board.evaluate(element => element.getAnimations({ subtree: true })
    .filter(animation => animation.effect?.getTiming().iterations === Infinity).length), 0,
  `${viewportName} reduced motion must remove continuous organization animations`);
  await page.emulateMedia({ reducedMotion: 'no-preference' });
}

async function verifyStaffDrawerAccessibility(page, viewportName, screenshotPath) {
  const profileTrigger = page.locator('button[aria-label$="상세 프로필 열기"]').first();
  await profileTrigger.waitFor({ state: 'visible', timeout: 10_000 });
  await profileTrigger.scrollIntoViewIfNeeded();
  await profileTrigger.focus();
  const triggerLabel = await profileTrigger.getAttribute('aria-label');
  await profileTrigger.click();

  const dialog = page.locator('[role="dialog"][aria-modal="false"][aria-labelledby="profile-drawer-title"]').first();
  await dialog.waitFor({ state: 'visible', timeout: 10_000 });
  assert.equal(
    await page.locator('[role="dialog"][aria-modal="true"][aria-labelledby="profile-drawer-title"]').count(),
    0,
    `${viewportName} staff profile must remain non-modal`,
  );

  const closeButton = dialog.locator('button[aria-label="프로필 닫기"]').first();
  await closeButton.waitFor({ state: 'visible', timeout: 5_000 });
  await page.waitForFunction(() => document.activeElement?.getAttribute('aria-label') === '프로필 닫기', undefined, {
    timeout: 5_000,
  });

  await waitForStaffDrawerVisualReady(page);
  await captureVerifiedScreenshot(page, {
    screenshotPath,
    minSize: viewportName === 'mobile' ? 8_000 : 12_000,
    viewportName,
    slug: 'staff drawer',
    probe: { label: 'staff drawer title', selector: '#profile-drawer-title', minLuminanceRange: 55 },
  });

  await page.keyboard.press('Tab');
  await page.keyboard.press('Shift+Tab');
  await page.waitForFunction(() => document.activeElement?.getAttribute('aria-label') === '프로필 닫기', undefined, {
    timeout: 5_000,
  });

  await page.keyboard.press('Escape');
  await dialog.waitFor({ state: 'hidden', timeout: 5_000 });
  await page.waitForFunction(
    (expectedLabel) => document.activeElement?.getAttribute('aria-label') === expectedLabel,
    triggerLabel,
    { timeout: 5_000 },
  );
}

async function verifyCeoProfileSwitch(page, viewportName) {
  await page.emulateMedia({ reducedMotion: 'no-preference' });
  await page.reload({ waitUntil: 'domcontentloaded' });
  const tabs = page.getByRole('tablist', { name: '대표소개서 탭 선택' });
  assert.deepEqual(await tabs.getByRole('tab').evaluateAll((items) => items.map((item) => item.querySelector('strong')?.textContent)),
    ['대표인사말', '대표이력서', '창업배경', '대표통계', '연혁도'], `${viewportName} CEO tab order changed`);
  assert.equal(await tabs.getByRole('tab', { name: /대표인사말/ }).getAttribute('aria-selected'), 'true');
  const greeting = page.locator('section[aria-label="대표인사말"]');
  const stage = greeting.locator('[data-act]');
  await stage.scrollIntoViewIfNeeded();
  await greeting.locator('[data-act="opening"][data-playing="true"]').waitFor();
  const star = stage.getByRole('img', { name: '금색 재킷을 입고 마이크를 든 그뚠이 대표' });
  await star.evaluate(image => image.decode());
  await greeting.getByRole('button', { name: '일시정지', exact: true }).click();
  assert.equal(await stage.getAttribute('data-playing'), 'false');
  await stage.focus();
  await page.keyboard.press('ArrowRight');
  assert.equal(await stage.getAttribute('data-act'), 'roles');

  await page.emulateMedia({ reducedMotion: 'reduce' });
  await greeting.locator('[data-act][data-reduced="true"]').waitFor();
  await greeting.getByRole('button', { name: /엔딩/ }).click();
  assert.equal(await stage.getAttribute('data-act'), 'ending');
  await stage.locator('img[src="/images/corp/ceo-show/ceo-rooftop.webp"]').evaluate(image => image.decode());
  await stage.getByRole('button', { name: '진지한 인사말 읽기' }).click();
  assert.equal(await greeting.locator('#ceo-greeting-title').isVisible(), true);
  const signature = greeting.getByRole('img', { name: '그뚠이 손글씨 사인' });
  await signature.scrollIntoViewIfNeeded();
  await page.waitForFunction(() => {
    const image = document.querySelector('img[alt="그뚠이 손글씨 사인"]');
    return image?.complete && image.naturalWidth > 0;
  });
  await page.emulateMedia({ reducedMotion: null });
  await tabs.getByRole('tab', { name: /대표이력서/ }).click();
  assert.equal(await page.locator('#dashboard2-intro .ceo-hero-badge, #dashboard2-intro .ceo-hero-title, #dashboard2-intro .ceo-hero-description').count(), 0,
    `${viewportName} CEO resume should have no promotional header`);
  assert.equal(await page.locator('[data-ceo-hero-accordion-trigger]').count(), 4);
  const profileTrigger = page.locator('[data-ceo-hero-profile-trigger]');
  assert.equal(await profileTrigger.count(), 1, `${viewportName} CEO profile trigger must be unique`);

  await profileTrigger.scrollIntoViewIfNeeded();
  await profileTrigger.click();
  await page.waitForFunction(
    () => {
      const trigger = document.querySelector('[data-ceo-hero-profile-trigger="1"]');
      const image = trigger?.querySelector('img');
      const source = image?.getAttribute('src') ?? '';
      const matchesProfile = source.includes('upload_1780878139007') || source === '/images/corp/founder-story/vision-stage-2.png';
      return matchesProfile && image?.complete && image.naturalWidth > 0;
    },
    undefined,
    { timeout: 10_000 },
  );
}

async function verifyCeoHistoryTab(page, viewportName) {
  const tabs = page.getByRole('tablist', { name: '대표소개서 탭 선택' });
  const historyTab = tabs.getByRole('tab', { name: /연혁도/ });
  await historyTab.click();
  await page.getByRole('heading', { name: '그뚠이 연혁', exact: true }).waitFor();
  assert.equal(await historyTab.getAttribute('aria-selected'), 'true');
  assert.equal(await page.getByRole('tabpanel').getAttribute('aria-labelledby'), 'ceo-document-tab-history');
  const milestones = page.locator('#ceo-company-history [data-history-item]');
  assert.deepEqual(await milestones.evaluateAll((items) => items.map((item) => [
    item.getAttribute('data-history-phase'), item.getAttribute('data-history-year'), item.getAttribute('data-history-age'),
  ])), [
    ['탄생 · 유년기', '1983', '1–9세'], ['10대 초반', '1992', '10–14세'], ['10대 후반', '1997', '15–19세'],
    ['20대 초반', '2002', '20–24세'], ['20대 후반', '2007', '25–29세'],
    ['30대 초반', '2012', '30–34세'], ['30대 후반', '2017', '35–39세'],
    ['40대 초반', '2022', '40–44세'], ['45세 · 다음 장', '2027', '45세'],
  ], `${viewportName} history must group the story by life stage and end in 2027 at age 45`);
  assert.ok((await milestones.last().innerText()).includes('45세 · 예정'));
  assert.equal(await milestones.locator('h3').count(), 9);
  assert.equal(await milestones.locator('blockquote').count(), 9);
  assert.deepEqual(await page.locator('.history-chart-years span').allTextContents(), ['탄생', '10대', '20대', '30대', '40대']);
  assert.equal(await page.getByText('PIG Timeline', { exact: true }).count(), 1);
  const chapterNavigation = page.getByRole('navigation', { name: '시기별 이야기 바로가기' });
  assert.equal(await chapterNavigation.getByRole('button').count(), 9);
  await chapterNavigation.getByRole('button', { name: /30대 후반/ }).focus();
  await page.keyboard.press('Enter');
  await page.waitForFunction(() => document.querySelector('#history-chapter-thirties-late .history-milestone-button')?.getAttribute('aria-pressed') === 'true');
  assert.equal(await page.locator('#history-chapter-thirties-late .history-milestone-button').evaluate((button) => button === document.activeElement), true);
  assert.equal(await page.locator('#history-chapter-thirties-late').getAttribute('data-history-revealed'), 'true');
  assert.equal(await milestones.evaluateAll((items) => items.every((item) => getComputedStyle(item).filter === 'none')), true,
    `${viewportName} story text must stay sharp while scrolling`);
  const historySection = page.locator('#ceo-company-history');
  await historySection.scrollIntoViewIfNeeded();
  const waitForHistoryHead = (insideTimeline = false) => page.waitForFunction(
    (inside) => {
      if (window.matchMedia('(prefers-reduced-motion: reduce)').matches) return true;

      const main = document.querySelector('main#content-area');
      const rail = document.querySelector('#ceo-company-history .history-rail');
      const head = document.querySelector('#ceo-company-history .history-rail-head');
      if (!(main instanceof HTMLElement) || !(rail instanceof HTMLElement) || !(head instanceof HTMLElement)) return false;

      const mainRect = main.getBoundingClientRect();
      const railRect = rail.getBoundingClientRect();
      const headRect = head.getBoundingClientRect();
      const railCenterX = railRect.left + railRect.width / 2;
      const headCenterX = headRect.left + headRect.width / 2;
      const headCenterY = headRect.top + headRect.height / 2;

      const mainStyle = window.getComputedStyle(main);
      const mainIsScrollRoot = /(auto|scroll|overlay)/.test(mainStyle.overflowY)
        && main.scrollHeight > main.clientHeight + 1;
      const viewportCenterY = mainIsScrollRoot
        ? mainRect.top + main.clientHeight / 2
        : window.innerHeight / 2;
      const expectedCenterY = Math.min(railRect.bottom, Math.max(railRect.top, viewportCenterY));
      if (inside && (viewportCenterY <= railRect.top || viewportCenterY >= railRect.bottom)) return false;

      return Math.abs(railCenterX - headCenterX) <= 1 && Math.abs(expectedCenterY - headCenterY) <= 3;
    },
    insideTimeline,
    { timeout: 10_000 },
  );
  await waitForHistoryHead();
  await historySection.locator('[data-history-item]').nth(3).evaluate((element) =>
    element.scrollIntoView({ block: 'center', behavior: 'instant' }));
  await waitForHistoryHead(true);

  const historyScreenshot = path.join(screenshotDir, `ceo-history-${viewportName}.png`);
  await historySection.locator('#company-history-title').scrollIntoViewIfNeeded();
  await captureVerifiedScreenshot(page, {
    screenshotPath: historyScreenshot,
    minSize: 8_000,
    viewportName,
    slug: 'ceo-history',
    probe: { label: 'history timeline heading', selector: '#company-history-title', minWidth: 150, minHeight: 28 },
  });
  assert.equal(await page.evaluate(() => document.documentElement.scrollWidth > window.innerWidth + 1), false,
    `${viewportName} history tab must not cause horizontal overflow`);

  await page.emulateMedia({ reducedMotion: 'reduce' });
  await chapterNavigation.getByRole('button', { name: /45세/ }).click();
  assert.equal(await milestones.evaluateAll((items) => items.every((item) => {
    const style = getComputedStyle(item);
    return style.opacity === '1' && style.transform === 'none';
  })), true, `${viewportName} reduced motion must expose every chapter immediately`);
  assert.equal(await milestones.last().locator('.history-milestone-button').getAttribute('aria-pressed'), 'true');
  await page.emulateMedia({ reducedMotion: 'no-preference' });

  await historyTab.focus();
  await page.keyboard.press('ArrowRight');
  assert.equal(await tabs.getByRole('tab', { name: /대표인사말/ }).getAttribute('aria-selected'), 'true');
  assert.equal(await historySection.count(), 0, `${viewportName} history unmounts when leaving the tab`);
  await page.keyboard.press('End');
  await page.getByRole('heading', { name: '그뚠이 연혁', exact: true }).waitFor();
  await page.waitForFunction(() => document.activeElement?.id === 'ceo-document-tab-history');
  await page.keyboard.press('ArrowLeft');
  assert.equal(await tabs.getByRole('tab', { name: /대표통계/ }).getAttribute('aria-selected'), 'true');
  await page.keyboard.press('Home');
  assert.equal(await tabs.getByRole('tab', { name: /대표인사말/ }).getAttribute('aria-selected'), 'true');
}

async function verifyCompanyIntroduction(page, viewportName) {
  const main = page.locator('main#content-area');
  const expectedBrands = ['CYENG 청연 ERP', '전국시스템', '그뚠앱', '그뚠스토리'];
  const cards = main.locator('#company-brands button[aria-controls="company-brand-detail"]');
  await cards.last().waitFor();
  const structure = await main.evaluate(element => ({
    sections: Array.from(element.children, section => section.id),
    overflow: element.scrollWidth > element.clientWidth + 1,
    videos: element.querySelectorAll('video').length,
    oldSections: element.querySelectorAll('[data-company-statistics], #company-next-step-title, iframe').length,
  }));
  assert.deepEqual(structure, {
    sections: ['company-introduction-hero', 'company-brands', 'dashboard2-operating'],
    overflow: false,
    videos: 0,
    oldSections: 0,
  });
  assert.doesNotMatch(await main.innerText(), /START WITH THE RIGHT SIGNAL|회사통계|SIMPLYPIG 회사소개|그뚠이의 하루/);
  assert.deepEqual(await cards.locator('strong').allTextContents(), expectedBrands);
  const renderedCards = await cards.evaluateAll(elements => elements.map(card => {
    return { top: card.offsetTop, left: card.offsetLeft };
  }));
  const expectedRows = viewportName === 'mobile' ? 2 : 1;
  assert.equal(new Set(renderedCards.map(rect => rect.top)).size, expectedRows, `${viewportName} brand rows`);
  assert.equal(new Set(renderedCards.map(rect => rect.left)).size, 4 / expectedRows, `${viewportName} brand columns`);
  for (const image of await cards.locator('img').all()) {
    await image.scrollIntoViewIfNeeded();
    assert.ok(await image.evaluate(async logo => { await logo.decode(); return logo.naturalWidth > 0; }));
  }

  const brandDetail = main.locator('#company-brand-detail');
  await brandDetail.locator('[aria-label="청연 ERP 소개 모션그래픽"]').waitFor();
  await cards.nth(1).click();
  await brandDetail.locator('[aria-label="전국시스템 플랫폼 소개 모션그래픽"]').waitFor();

  const dashboardBrand = cards.nth(2);
  await dashboardBrand.click();
  assert.equal(await dashboardBrand.getAttribute('aria-expanded'), 'true');
  assert.ok(await brandDetail.getByRole('link', { name: '그뚠앱 열기' }).isVisible());
  await dashboardBrand.click();
  assert.equal(await dashboardBrand.getAttribute('aria-expanded'), 'false');
  assert.ok(await brandDetail.isHidden());

  const hero = main.locator('#company-introduction-hero');
  const map = hero.locator('svg[data-global-intro-map]');
  const scene = hero.locator('#company-global-scene');
  const regionIds = {
    korea: ['chungcheong', 'gangwon', 'gyeongsang', 'jeju', 'jeolla', 'metro', 'seoul'],
    world: ['africa', 'asia', 'europe', 'north-america', 'oceania', 'origin', 'south-america'],
  };
  const mapSources = {
    korea: 'https://www.mapchart.net/asia-detailed.html',
    world: 'https://www.mapchart.net/world.html',
  };

  async function assertMapScope(scope) {
    await hero.locator(`svg[data-global-intro-map][data-map-scope="${scope}"]`).waitFor({ state: 'visible' });
    const pressed = hero.locator('button[data-map-select][aria-pressed="true"]');
    assert.equal(await pressed.count(), 1, `${viewportName} must have one selected map`);
    assert.equal(await pressed.getAttribute('data-map-select'), scope);
    assert.ok(await hero.locator(`a[href="${mapSources[scope]}"]`).isVisible(), `${viewportName} ${scope} map source is missing`);
  }

  async function assertMapRegions(scope) {
    for (const [root, attribute] of [[map, 'data-map-region'], [map, 'data-map-destination'], [hero, 'data-region-select']]) {
      const ids = await root.locator(`[${attribute}]`).evaluateAll((elements, key) =>
        elements.map(element => element.getAttribute(key)).sort(), attribute);
      assert.deepEqual(ids, regionIds[scope], `${viewportName} ${scope} map has incomplete ${attribute} choices`);
    }
  }

  async function assertSelectedRegion(region) {
    await hero.locator(`#company-global-scene[data-region="${region}"]`).waitFor({ state: 'visible' });
    const pressed = hero.locator('button[data-region-select][aria-pressed="true"]');
    assert.equal(await pressed.count(), 1, `${viewportName} must have one selected region`);
    assert.equal(await pressed.getAttribute('data-region-select'), region);
    const copy = (await scene.innerText()).trim();
    assert.ok(copy, `${viewportName} region ${region} must have scene copy`);
    assert.ok(await hero.locator('[data-scene-art]').isVisible(), `${viewportName} region ${region} must show character artwork`);
    return copy;
  }

  const chapterMotion = {
    room: { cue: 'unfold', file: 'unfold.webp' },
    korea: { cue: 'power', file: 'plug.webp' },
    world: { cue: 'orbit', file: 'flight.webp', image: 'img[data-flight-art]' },
    contract: { cue: 'deal', file: 'handshake.webp' },
    cash: { cue: 'windfall', file: 'sweep.webp' },
    wake: { cue: 'wake' },
  };
  const chapters = Object.keys(chapterMotion);
  const chapterButtons = hero.locator('button[data-chapter-select]');
  const stage = hero.locator('#company-global-stage');
  assert.deepEqual(await chapterButtons.evaluateAll(buttons =>
    buttons.map(button => button.getAttribute('data-chapter-select'))), chapters);

  function chapterState(chapter) {
    return main.locator(`#company-introduction-hero[data-intro-chapter="${chapter}"]`);
  }

  async function readDecodedArtwork(art) {
    const source = await art.evaluate(async image => {
      await image.decode();
      return image.naturalWidth > 0 ? image.currentSrc : null;
    });
    assert.ok(source, `${viewportName} intro artwork did not decode`);
    return source;
  }

  function assertArtworkFile(source, file) {
    assert.ok(source?.endsWith(`/${file}`), `${viewportName} expected artwork ${file}, got ${source}`);
  }

  async function assertChapterMotion(chapter, reducedMotion) {
    const { cue, file, image = 'picture[data-action-frame] img' } = chapterMotion[chapter];
    const cueLayer = stage.locator(`[data-motion-cue="${cue}"]`);
    if (reducedMotion) {
      assert.ok(await cueLayer.isHidden(), `${viewportName} reduced motion should hide the ${cue} cue`);
      return;
    }

    await cueLayer.waitFor({ state: 'attached', timeout: 5_000 });
    assert.equal(await cueLayer.getAttribute('aria-hidden'), 'true', `${viewportName} ${cue} cue must be decorative`);
    if (!file) return;

    const motionArt = stage.locator(image);
    assertArtworkFile(await readDecodedArtwork(motionArt), `story/action/${file}`);
    assert.ok(await motionArt.evaluate(art => art.alt === '' || art.closest('[aria-hidden="true"]') !== null),
      `${viewportName} ${file} motion artwork must be decorative`);
  }

  async function assertSelectedChapter(chapter, reducedMotion = false) {
    await chapterState(chapter).waitFor({ state: 'visible', timeout: 5_000 });
    const pressed = chapterButtons.and(hero.locator('[aria-pressed="true"]'));
    assert.equal(await pressed.count(), 1, `${viewportName} must have one selected intro chapter`);
    assert.equal(await pressed.getAttribute('data-chapter-select'), chapter);
    await assertChapterMotion(chapter, reducedMotion);
    return readDecodedArtwork(hero.locator('img[data-scene-art]'));
  }

  async function assertNoRunningMotion(message) {
    const hasRunningMotion = await hero.evaluate(element => element.getAnimations({ subtree: true })
      .some(animation => !(animation instanceof CSSTransition) && animation.playState === 'running'));
    assert.equal(hasRunningMotion, false, `${viewportName} ${message}`);
  }

  async function assertKoreaRoutes() {
    const destinations = await map.locator('[data-route-destination]').evaluateAll(routes =>
      routes.map(route => route.getAttribute('data-route-destination')).sort());
    assert.deepEqual(destinations, regionIds.korea.filter(region => region !== 'seoul'), `${viewportName} routes from Seoul`);
    assert.ok(await map.locator('[data-route-origin="seoul"]').count(), `${viewportName} Seoul route origin is missing`);
    await assertMapPlugs(['seoul', 'metro', 'gangwon', 'chungcheong', 'gyeongsang', 'jeolla', 'jeju']);

    const delays = await map.evaluate(element => {
      const seoulPlug = element.querySelector('[data-plug-moment="seoul"]');
      const firstRoute = element.querySelector('[data-route-destination]');
      return {
        seoul: Number.parseFloat(getComputedStyle(seoulPlug).getPropertyValue('--plug-delay')),
        firstRoute: Number.parseFloat(getComputedStyle(firstRoute).getPropertyValue('--route-delay')),
      };
    });
    assert.ok(delays.seoul >= 0 && delays.firstRoute > delays.seoul,
      `${viewportName} Seoul must connect before the first route shoots across the map`);
  }

  async function assertMapPlugs(expected) {
    const plugs = await map.locator('[data-plug-moment]').evaluateAll(elements =>
      elements.map(element => element.getAttribute('data-plug-moment')));
    assert.deepEqual(plugs, expected, `${viewportName} ${await map.getAttribute('data-map-scope')} plug sequence`);
  }

  async function assertStageEffect(effect) {
    const stageEffect = main.locator(`#company-introduction-hero[data-stage-effect="${effect}"], #company-introduction-hero [data-stage-effect="${effect}"]`);
    assert.ok(await stageEffect.count(), `${viewportName} missing ${effect} stage effect`);
  }

  async function selectMapMarker(region) {
    const marker = map.locator(`[data-map-destination="${region}"]`);
    if (viewportName === 'mobile') await marker.tap();
    else await marker.click();
    const copy = await assertSelectedRegion(region);
    assert.equal(await hero.getAttribute('data-intro-chapter'), null);
    return copy;
  }

  await page.emulateMedia({ reducedMotion: 'no-preference' });
  await hero.locator('button[data-chapter-select="room"]').press('Enter');
  await assertMapScope('korea');
  await assertMapRegions('korea');
  const originCopy = await assertSelectedRegion('seoul');
  const roomArt = await assertSelectedChapter('room');
  assertArtworkFile(roomArt, 'story/room.webp');
  assert.equal(await map.locator('[data-plug-moment]').count(), 0, `${viewportName} room chapter should precede the plug sequence`);

  const tour = hero.locator('#company-global-tour');
  assert.equal((await tour.innerText()).trim(), '인트로 재생');
  await tour.click();
  const pause = hero.getByRole('button', { name: '일시정지', exact: true });
  const resume = hero.getByRole('button', { name: '계속 재생', exact: true });
  await pause.waitFor();
  await chapterState('korea').waitFor({ state: 'visible', timeout: 3_000 });
  await pause.click();
  await resume.waitFor();
  const koreaArt = await assertSelectedChapter('korea');
  assertArtworkFile(koreaArt, 'story/nationwide.webp');
  await assertMapScope('korea');
  await assertKoreaRoutes();
  await waitForAnimationFrame(page);
  await assertNoRunningMotion('paused intro still animates');
  const koreaDurationMs = await hero.locator('button[data-chapter-select="korea"] [aria-hidden="true"][style*="animation-duration"]')
    .evaluate(progress => {
      const duration = progress.style.animationDuration;
      const value = Number.parseFloat(duration);
      return duration.endsWith('ms') ? value : value * 1000;
    });
  assert.ok(Number.isFinite(koreaDurationMs) && koreaDurationMs > 0, `${viewportName} Korea chapter progress has no duration`);
  await page.waitForTimeout(koreaDurationMs + 200);
  await waitForAnimationFrame(page);
  assert.equal(await hero.getAttribute('data-intro-chapter'), 'korea', `${viewportName} paused intro advanced`);
  await resume.click();
  await pause.waitFor();
  assert.equal(await hero.getAttribute('data-intro-chapter'), 'korea', `${viewportName} resume restarted the intro`);

  async function selectChapter(chapter, reducedMotion = false) {
    await hero.locator(`button[data-chapter-select="${chapter}"]`).press('Enter');
    return assertSelectedChapter(chapter, reducedMotion);
  }

  const chapterArt = new Set([roomArt, koreaArt]);
  assertArtworkFile(await selectChapter('korea'), 'story/nationwide.webp');
  await assertMapScope('korea');
  await assertKoreaRoutes();

  const worldArt = await selectChapter('world');
  assertArtworkFile(worldArt, 'story/world.webp');
  chapterArt.add(worldArt);
  await assertMapScope('world');
  await assertMapRegions('world');
  await assertMapPlugs(['asia', 'europe', 'north-america']);
  for (const effect of ['contract', 'cash']) {
    const art = await selectChapter(effect);
    assertArtworkFile(art, `story/${effect}.webp`);
    chapterArt.add(art);
    await assertMapScope('world');
    await assertStageEffect(effect);
    assert.equal(await map.locator(`[data-map-effect="${effect}"]`).count(), 1);
  }

  const sleepLayer = hero.locator('[data-desk-sleep]');
  const smoke = hero.locator('[data-wake-smoke]');
  const punchline = hero.locator('#company-intro-punchline');
  await hero.locator('button[data-chapter-select="wake"]').press('Enter');
  await sleepLayer.waitFor({ state: 'attached' });
  const firstFrame = await hero.evaluate(element => {
    const sleep = element.querySelector('[data-desk-sleep]');
    const endingText = element.querySelector('#company-intro-punchline');
    return {
      sleepOpacity: Number(getComputedStyle(sleep).opacity),
      endingTextOpacity: endingText ? Number(getComputedStyle(endingText).opacity) : 0,
    };
  });
  assert.ok(firstFrame.sleepOpacity >= 0.95, `${viewportName} ending must first show the sleeping desk artwork`);
  assert.ok(firstFrame.endingTextOpacity < 0.05, `${viewportName} ending text appeared before the wake transition`);

  const sleepArt = sleepLayer.locator('img');
  assertArtworkFile(await readDecodedArtwork(sleepArt), 'story/sleep.webp');
  assert.ok(await sleepArt.evaluate(image => image.alt === '' || image.closest('[aria-hidden="true"]') !== null),
    `${viewportName} sleeping artwork must be decorative`);
  const wakeArt = await assertSelectedChapter('wake');
  chapterArt.add(wakeArt);
  assertArtworkFile(wakeArt, 'story/wake.webp');
  assert.equal(chapterArt.size, chapters.length, `${viewportName} each intro chapter needs its own character artwork`);
  await assertStageEffect('wake');
  await page.waitForFunction(() => {
    const sleep = document.querySelector('#company-introduction-hero [data-desk-sleep]');
    const endingText = document.querySelector('#company-intro-punchline');
    return sleep && endingText && Number(getComputedStyle(sleep).opacity) < 0.05
      && Number(getComputedStyle(endingText).opacity) >= 0.95;
  }, undefined, { timeout: 6_000 });
  assert.ok(await punchline.isVisible());
  assert.equal((await punchline.innerText()).replace(/\s+/g, ' ').trim(), '잘되면 세계로~ 안되면 지하로...');
  await assertMapScope('korea');
  await assertSelectedRegion('seoul');

  const worldButton = hero.locator('button[data-map-select="world"]');
  await worldButton.press('Enter');
  await assertMapScope('world');

  const europe = hero.getByRole('button', { name: '유럽', exact: true });
  await europe.press('Enter');
  const europeCopy = await assertSelectedRegion('europe');
  assert.notEqual(europeCopy, originCopy, `${viewportName} Europe needs its own scene copy`);
  assert.equal(await hero.getAttribute('data-intro-chapter'), null);
  assert.equal(await map.locator('[data-map-effect="contract"]').count(), 1);
  await assertStageEffect('contract');

  await hero.locator('button[data-region-select="north-america"]').press('Enter');
  await assertSelectedRegion('north-america');
  assert.equal(await map.locator('[data-map-effect="cash"]').count(), 1);
  await assertStageEffect('cash');

  const asiaCopy = await selectMapMarker('asia');
  assert.notEqual(asiaCopy, europeCopy, `${viewportName} Asia needs its own scene copy`);
  assert.equal(await map.locator('[data-plug-moment="asia"]').count(), 1);

  const koreaButton = hero.locator('button[data-map-select="korea"]');
  await koreaButton.press('Space');
  await assertMapScope('korea');
  const jejuCopy = await selectMapMarker('jeju');
  assert.notEqual(jejuCopy, await selectMapMarker('seoul'), `${viewportName} domestic regions need distinct scenes`);

  await page.emulateMedia({ reducedMotion: 'reduce' });
  try {
    await hero.locator('button[data-region-select="jeju"]').press('Space');
    await assertSelectedRegion('jeju');
    assert.equal(await hero.getAttribute('data-intro-chapter'), null);
    for (const chapter of ['room', 'korea', 'contract', 'cash']) {
      await selectChapter(chapter, true);
    }
    await selectChapter('world', true);
    await assertMapScope('world');
    await assertNoRunningMotion('reduced-motion scene still animates');
    assertArtworkFile(await selectChapter('wake', true), 'story/wake.webp');
    assert.ok(await hero.locator('img[data-scene-art]').isVisible());
    for (const [overlay, name] of [[sleepLayer, 'sleeping desk artwork'], [smoke, 'smoke']]) {
      const hidden = await overlay.isHidden() || await overlay.evaluate(element => Number(getComputedStyle(element).opacity) < 0.05);
      assert.ok(hidden, `${viewportName} reduced motion should hide ${name}`);
    }
    assert.ok(await punchline.isVisible());
    assert.ok(await punchline.evaluate(element => Number(getComputedStyle(element).opacity) >= 0.95),
      `${viewportName} reduced motion should show the ending text immediately`);
    await assertNoRunningMotion('reduced-motion ending still animates');
  } finally {
    await page.emulateMedia({ reducedMotion: null });
  }
}

async function verifyProductShowcase(page, viewportName) {
  await page.locator('#product-film-title').waitFor();
  const structure = await page.locator('main#content-area').evaluate(main => ({
    sections: Array.from(main.children).filter(n => n.tagName === 'SECTION' || n.hasAttribute('data-product-catalog')).map(n => n.id || 'catalog'),
    overflow: main.scrollWidth > main.clientWidth + 1,
    nestedMain: main.querySelectorAll('main').length,
  }));
  assert.deepEqual(structure.sections, ['product-business-panorama', 'company-introduction-execution', 'catalog']);
  assert.equal(structure.overflow, false, `${viewportName} product introduction overflow`);
  assert.equal(structure.nestedMain, 0);
  const reel = page.locator('#product-business-panorama');
  const chapterButtons = reel.locator('button[data-chapter-index]');
  assert.deepEqual(await chapterButtons.evaluateAll(buttons => buttons.map(button => button.querySelector('strong')?.textContent)),
    ['데스크테리어 IoT', '업무자동화', '웹·앱 개발', '생성형 콘텐츠', '크리에디터']);
  await page.emulateMedia({ reducedMotion: 'reduce' });
  try {
    await page.locator('#product-business-panorama[data-reduced-motion="true"]').waitFor();
    await chapterButtons.nth(0).click();
    await reel.locator('[data-iot-scene="iot-morning"]').waitFor();
    await chapterButtons.nth(2).click();
    const comic = reel.getByRole('figure', { name: /^에러 지옥:/ });
    assert.equal(await comic.locator('[data-slot]').count(), 4);
    await comic.locator('img[src="/images/corp/products/dev-toon/s1-p1.webp"]').evaluate(image => image.decode());
    await reel.getByRole('button', { name: '완성작 공개', exact: true }).click();
    const portfolio = reel.getByRole('figure', { name: /^완성작 공개:/ });
    await portfolio.locator('[data-device="laptop"]').first().waitFor();
    await chapterButtons.nth(1).click();
    assert.equal(await reel.locator('[data-product-motion-artwork]').count(), 1);
  } finally {
    await page.emulateMedia({ reducedMotion: null });
  }
  const automationTab = page.locator('#company-execution-tab-automation');
  await automationTab.scrollIntoViewIfNeeded();
  await automationTab.click();
  const panel = page.locator('#company-execution-panel');
  assert.equal(await panel.getAttribute('aria-labelledby'), 'company-execution-tab-automation');
  assert.equal(await panel.locator('[data-execution-stage]').count(), 5);
  assert.ok((await panel.textContent()).includes('업무 흐름 측정'));
  assert.ok((await panel.textContent()).includes('안정화와 확장'));

  const main = page.locator('#content-area');
  await main.evaluate(element => { element.scrollTop = 0; });
  const catalogLink = page.getByRole('link', { name: '제품 목록', exact: true });
  const inFirstViewport = await catalogLink.evaluate(element => {
    const box = element.getBoundingClientRect();
    return box.y >= 0 && box.bottom <= window.innerHeight && box.height >= 44;
  });
  assert.equal(inFirstViewport, true, 'The catalog link is usable in the first viewport.');
  if (viewportName === 'mobile') await catalogLink.tap();
  else {
    await catalogLink.focus();
    await page.keyboard.press('Enter');
  }
  await page.waitForFunction(() => location.hash === '#product-catalog' && document.activeElement?.id === 'product-catalog');
  await page.keyboard.press('Tab');
  assert.equal(await page.locator('#product-category-tab-iot').evaluate(tab => document.activeElement === tab), true);
  await page.locator('#product-category-tab-web-app').click();

  const cyCards = page.locator('[data-product-id^="cy-"][data-product-accordion]');
  assert.equal(await cyCards.locator('img').count(), 0, 'Closed CY cards do not mount images.');
  const cyCard = cyCards.filter({ has: page.getByText('CY 모바일 현장일보 웹앱', { exact: true }) });
  assert.equal(await cyCard.getByText('CY 실제 구동', { exact: true }).isVisible(), true);
  await cyCard.getByRole('button').click();
  const quote = cyCard.getByRole('link', { name: 'CY 상품 견적 요청', exact: true });
  const primaryImage = cyCard.locator('figure img').first();
  const imageFollowsQuote = await cyCard.evaluate(card => {
    const link = card.querySelector('a[href^="mailto:"]');
    const image = card.querySelector('figure img');
    return Boolean(link && image && (link.compareDocumentPosition(image) & Node.DOCUMENT_POSITION_FOLLOWING));
  });
  assert.equal(imageFollowsQuote, true, 'CY scope and quote precede the screenshots in reading order.');
  assert.match(await quote.getAttribute('href'), /^mailto:support@propig\.com\?/);
  await primaryImage.scrollIntoViewIfNeeded();
  await primaryImage.evaluate(image => image.decode());
  assert.equal(await primaryImage.getAttribute('loading'), 'lazy');
  await cyCard.getByRole('button').click();
  assert.equal(await cyCards.locator('img').count(), 0, 'Closing a card removes its lazy images.');
}

async function verifyCompanyRouteNavigation(context, viewport) {
  const page = await context.newPage();
  const runtimeErrors = [];
  const routeSpecs = [
    { path: '/corp/company/ceo-intro', text: '그뚠이 원맨쇼' },
    { path: '/corp/company/staff-intro', text: 'CEO 중심 협업 네트워크' },
    { path: '/corp/company/product-introduction', text: 'PRODUCT CATALOG' },
    { path: '/corp/company/introduction', text: 'SIMPLYPIG' },
  ];
  const removedPaths = [
    '/corp/project',
    '/corp/portfolio',
    '/corp/company/history',
    '/corp/company/founding-background',
    '/corp/company/vision',
    '/corp/company/vision-mission',
    '/corp/company/company-values',
    '/corp/company/social-contribution',
    '/corp/company/technology',
    '/corp/company/location',
  ];

  page.on('pageerror', (error) => {
    runtimeErrors.push(error.message);
  });
  page.on('console', (message) => {
    if (message.type() === 'error' && message.text().includes('removeChild')) {
      runtimeErrors.push(message.text());
    }
  });

  try {
    await page.goto(new URL('/corp/company/introduction', baseUrl).toString(), {
      waitUntil: 'domcontentloaded',
      timeout: 30_000,
    });
    await waitForRequiredText(page, {
      slug: 'company navigation start',
      requiredTexts: ['SIMPLYPIG'],
    });

    assert.equal(await page.locator('#sidebar').count(), 1, `${viewport.name} company routes must preserve the site navigation`);
    await page.getByRole('button', { name: '로그인', exact: true }).waitFor({ state: 'visible', timeout: 15_000 });
    assert.equal(await page.locator('#sidebar').getByText('프로젝트', { exact: true }).count(), 0, 'Removed project menu must not return');
    assert.equal(await page.locator('#sidebar').getByText('포트폴리오', { exact: true }).count(), 0, 'Removed portfolio menu must not return');
    assert.equal(await page.locator('.site-mode-switcher-trigger').count(), 0, `${viewport.name} site selection belongs in the login dialog`);

    for (const path of removedPaths) {
      const response = await context.request.get(new URL(path, baseUrl).toString());
      assert.equal(
        response.status(),
        404,
        `${viewport.name} removed company route must return 404: ${path}`,
      );
    }

    for (const route of routeSpecs) {
      const targetUrl = new URL(route.path, baseUrl).toString();
      const response = await page.goto(targetUrl, { waitUntil: 'domcontentloaded', timeout: 30_000 });
      assert.equal(response?.status(), 200, `${viewport.name} company route did not return 200: ${route.path}`);
      await waitForRequiredText(page, {
        slug: `company navigation ${route.path}`,
        requiredTexts: [route.text],
      });
      assert.equal(await page.locator('#sidebar').count(), 1, `${viewport.name} company route lost site navigation: ${route.path}`);
    }

    assert.deepEqual(runtimeErrors, [], `${viewport.name} company submenu navigation emitted runtime errors`);
  } finally {
    await page.close();
  }
}

await mkdir(screenshotDir, { recursive: true });
await assertServerAvailable(new URL('/corp', baseUrl).toString());

const executablePath = await resolveExecutablePath();
const browser = await chromium.launch({
  executablePath,
  headless: true,
});

try {
  for (const viewport of viewports) {
    const context = await browser.newContext({
      viewport: { width: viewport.width, height: viewport.height },
      deviceScaleFactor: 1,
      isMobile: viewport.isMobile,
      hasTouch: viewport.isMobile,
    });

    for (const spec of pageSpecs) {
      const page = await context.newPage();
      if (spec.slug === 'ceo-intro') await page.emulateMedia({ reducedMotion: 'reduce' });
      const pageUrl = new URL(spec.path, baseUrl);
      await page.goto(pageUrl.toString(), { waitUntil: 'domcontentloaded', timeout: 30_000 });
      await waitForRequiredText(page, spec);
      await waitForVisualReady(page, spec);

      const evidence = await evaluateCorporatePage(page, spec);
      assertCorporatePage(evidence, viewport.name, spec);

      await scrollPageToTop(page);
      await waitForVisualReady(page, spec);
      const screenshotPath = path.join(screenshotDir, `${spec.slug}-${viewport.name}.png`);
      await captureVerifiedScreenshot(page, {
        screenshotPath,
        minSize: viewport.isMobile ? 8_000 : 12_000,
        viewportName: viewport.name,
        slug: spec.slug,
        probe: spec.screenshotProbe ?? spec.targets[0],
      });

      if (spec.interaction === 'staff-drawer') {
        const interactionScreenshotPath = path.join(screenshotDir, `${spec.slug}-drawer-${viewport.name}.png`);
        await verifyStaffDrawerAccessibility(page, viewport.name, interactionScreenshotPath);
        await verifyStaffOverview(page, viewport.name);
      }

      if (spec.slug === 'ceo-intro') {
        await verifyCeoProfileSwitch(page, viewport.name);
        await verifyCeoHistoryTab(page, viewport.name);
      }

      if (spec.slug === 'company-introduction') {
        await verifyCompanyIntroduction(page, viewport.name);
      }
      if (spec.slug === 'product-introduction') {
        await verifyProductShowcase(page, viewport.name);
      }

      await page.close();
    }

    await verifyCompanyRouteNavigation(context, viewport);
    await context.close();
    console.log(`${viewport.name} corporate page verification passed for ${pageSpecs.length} pages`);
  }
} finally {
  await browser.close();
}
