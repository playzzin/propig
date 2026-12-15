import assert from 'node:assert/strict';
import { access } from 'node:fs/promises';
import { chromium } from 'playwright-core';

const baseUrl = (process.env.CAREERS_EXPERIENCE_URL || process.env.BASE_URL || 'http://127.0.0.1:3002').replace(/\/$/, '');
const executableCandidates = [
  process.env.CHROME_PATH,
  'C:\\Program Files\\Google\\Chrome\\Application\\chrome.exe',
  'C:\\Program Files (x86)\\Google\\Chrome\\Application\\chrome.exe',
  'C:\\Program Files\\Microsoft\\Edge\\Application\\msedge.exe',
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
      // Try the next installed Chromium-compatible browser.
    }
  }
  throw new Error('Chrome or Edge was not found. Set CHROME_PATH before running this check.');
}

function observe(page) {
  const pageErrors = [];
  page.on('pageerror', (error) => pageErrors.push(error.message));
  page.on('console', (entry) => {
    if (entry.type() === 'error' && entry.text().includes('Encountered two children with the same key')) {
      pageErrors.push('Duplicate React key');
    }
  });
  return { pageErrors };
}

async function inspectJobs(browser, viewport) {
  const context = await browser.newContext({ viewport, reducedMotion: 'reduce' });
  const page = await context.newPage();
  const observed = observe(page);
  const response = await page.goto(`${baseUrl}/corp/careers/jobs`, {
    waitUntil: 'domcontentloaded',
    timeout: 30_000,
  });
  assert.equal(response?.status(), 200);
  const main = page.locator('main#content-area:visible');
  await main.getByRole('heading', { name: '신입직 모집', exact: true }).waitFor();
  await page.waitForFunction(() => document.querySelectorAll('#content-area').length === 1);

  const posters = main.getByRole('button', { name: /공고 자세히 보기/ });
  const jobs = [
    { id: 'rookie', title: '신입직' },
    { id: 'career', title: '경력직' },
    { id: 'tech', title: '기술직' },
    { id: 'girlfriend', title: '여자친구' },
  ];
  assert.equal(await posters.count(), jobs.length);
  for (const { id, title } of jobs) {
    const poster = posters.filter({ has: page.getByText(title, { exact: true }) });
    await poster.press('Enter');
    await main.getByRole('heading', { name: `${title} 모집`, exact: true }).waitFor();
    assert.equal(await poster.getAttribute('aria-pressed'), 'true');
    const photos = main.getByRole('group', { name: '공고 사진 넘기기' }).getByRole('button');
    assert.equal(await photos.count(), 4);
    for (let i = 0; i < 4; i += 1) {
      await photos.nth(i).click();
      await photos.nth(i).and(page.locator('[aria-pressed="true"]')).waitFor();
      const active = main.getByRole('img', { name: new RegExp(`${title} 그뚠이:`) });
      await active.evaluate(image => image.decode());
      assert.equal(await active.getAttribute('src'), `/images/corp/careers/gddooni/${id}-${i + 1}.webp`);
    }
    assert.ok(await main.locator(`a[href="/corp/careers/apply?job=${id}"]`).first().isVisible());
    const activePhoto = main.getByRole('img', { name: new RegExp(`${title} 그뚠이:`) });
    assert.equal(await activePhoto.getAttribute('src'), `/images/corp/careers/gddooni/${id}-4.webp`);
    assert.ok(await activePhoto.evaluate(async image => { await image.decode(); return image.naturalWidth > 0; }));
  }

  const apply = main.locator('a[href="/corp/careers/apply?job=girlfriend"]').first();
  await apply.waitFor();
  assert.ok(await apply.isVisible());

  const evidence = await page.evaluate(() => {
    const tooSmall = Array.from(document.querySelector('#content-area').querySelectorAll('a[href],button,summary,input,select,textarea'))
      .filter((element) => element instanceof HTMLElement && element.offsetParent !== null
        && !element.matches(':disabled, [aria-disabled="true"]'))
      .map((element) => {
        const label = element instanceof HTMLInputElement ? element.labels?.[0] : null;
        const rect = (label ?? element).getBoundingClientRect();
        return { text: element.textContent?.trim() || element.getAttribute('aria-label') || '', width: rect.width, height: rect.height };
      })
      .filter((item) => item.width < 40 || item.height < 40);
    return {
      mainCount: document.querySelectorAll('main').length,
      overflow: document.documentElement.scrollWidth - document.documentElement.clientWidth,
      hasLegacyExamCopy: document.body.innerText.includes('채용 전 모의시험'),
      hasSidebar: document.querySelector('#sidebar') !== null,
      hasSiteModeSwitcher: document.querySelector('.site-mode-switcher-trigger') !== null,
      scrollMax: Math.max(0, (document.querySelector('#content-area')?.scrollHeight || 0) - (document.querySelector('#content-area')?.clientHeight || 0)),
      tooSmall,
    };
  });

  assert.equal(evidence.mainCount, 1, 'careers jobs must render one main landmark');
  assert.equal(evidence.overflow, 0, `${viewport.width}px careers jobs overflowed horizontally`);
  assert.equal(evidence.hasLegacyExamCopy, false, 'legacy mock-exam copy leaked into careers jobs');
  assert.equal(evidence.hasSidebar, true, 'careers jobs must preserve the site navigation');
  assert.equal(evidence.hasSiteModeSwitcher, false, 'site selection belongs in the login dialog');
  assert.ok(evidence.scrollMax > 100, 'careers jobs must expose a scrollable content area');
  assert.deepEqual(evidence.tooSmall, [], `${viewport.width}px careers jobs has undersized controls`);
  await apply.click();
  await page.waitForURL('**/corp/careers/apply?job=girlfriend');
  await page.locator('[data-step="interview"] > header').getByText(/^여자친구 ·/).waitFor();
  await page.reload({ waitUntil: 'domcontentloaded' });
  await page.locator('[data-step="interview"] > header').getByText(/^여자친구 ·/).waitFor();
  await page.goBack();
  await main.locator('#poster-girlfriend[aria-pressed="true"]').waitFor();
  await main.getByRole('group', { name: '공고 사진 넘기기' })
    .getByRole('button').last().and(page.locator('[aria-pressed="true"]')).waitFor();
  assert.deepEqual(observed.pageErrors, [], 'careers jobs emitted page errors');
  await context.close();
  return evidence;
}

async function openApplicationForm(main, playSlot) {
  const wizard = main.locator('#apply-wizard');
  const next = wizard.getByRole('button', { name: /^다음 ·/ });
  const skip = wizard.getByRole('button', { name: '건너뛰기', exact: true });
  await main.locator('[data-step="job"]').waitFor();
  await next.click();
  await main.locator('[data-step="covenant"]').waitFor();
  await next.click();
  await main.locator('[data-step="slot"]').waitFor();
  assert.ok(await next.isDisabled(), 'The salary game must gate its next button until completed');
  if (playSlot) {
    await wizard.getByRole('button', { name: '연봉 슬롯 레버 당기기' }).click();
    await next.click();
  } else {
    await skip.click();
  }
  for (const step of ['gacha', 'roulette', 'pledge']) {
    await main.locator(`[data-step="${step}"]`).waitFor();
    await skip.click();
  }
  await main.locator('[data-step="form"]').waitFor();
}

async function inspectApply(browser, viewport) {
  const context = await browser.newContext({ viewport, reducedMotion: 'reduce' });
  const page = await context.newPage();
  const observed = observe(page);
  await page.addInitScript(() => {
    const click = HTMLAnchorElement.prototype.click;
    HTMLAnchorElement.prototype.click = function () {
      if (this.protocol !== 'mailto:') return click.call(this);
      const mail = new URL(this.href);
      // Keep only the result, never the applicant's draft.
      window.validCareerMail = mail.pathname === 'support@propig.com'
        && mail.searchParams.get('subject')?.startsWith('[그뚠상사 지원] 경력직 · ')
        && mail.searchParams.get('body')?.includes('지원 공고: 경력직');
    };
  });
  const response = await page.goto(`${baseUrl}/corp/careers/apply?track=creative`, {
    waitUntil: 'domcontentloaded',
    timeout: 30_000,
  });
  assert.equal(response?.status(), 200);
  // The static React stream can retain a hidden copy while the route hydrates.
  const main = page.locator('main:visible');
  await main.locator('input[name="job"][value="career"]:checked').waitFor();
  await openApplicationForm(main, true);
  const form = main.locator('form:visible');
  const nameInput = form.locator('#career-name');
  const applicantName = '회귀 검증 지원자';
  await form.waitFor({ state: 'visible' });
  assert.equal(await form.count(), 1, 'exactly one application form must be active');
  assert.equal(await nameInput.count(), 1, 'the active form must have one name input');

  const openEmailDraft = form.getByRole('button', { name: '도장 쾅! 이메일 앱 열기' });
  await openEmailDraft.click();
  assert.equal(await nameInput.evaluate((input) => input === document.activeElement), true, 'invalid submission must focus the name field');
  await form.locator('#career-name-error').waitFor({ state: 'visible' });
  assert.equal(await nameInput.getAttribute('aria-invalid'), 'true');

  await nameInput.fill(applicantName);
  assert.equal(await nameInput.getAttribute('aria-invalid'), 'false');
  await form.locator('#career-email').fill('qa@example.com');
  await form.locator('#career-introduction').fill('작은 문제를 끝까지 정리하고, 변경 이유와 검증 결과를 함께 남깁니다.');
  await form.locator('#career-portfolio').fill('https://example.com/portfolio');
  await form.locator('#career-motivation').fill('사용자의 실제 문제를 작은 단위로 해결하고 오래 유지되는 제품 흐름을 함께 만들고 싶습니다.');
  await form.locator('#career-consent').check();
  await form.getByText('초안이 이 브라우저에 저장됐습니다.').waitFor();

  const progressLabel = await main.locator('[aria-label^="그뚠이 감동 게이지"]:visible').getAttribute('aria-label');
  assert.equal(progressLabel, '그뚠이 감동 게이지 100%', 'completed application draft must report 100% progress');
  await openEmailDraft.click();
  await form.getByRole('status').filter({ hasText: '이메일 앱 열기를 요청했습니다. 아직 접수되지 않았습니다.' }).waitFor();
  assert.equal(await page.evaluate(() => window.validCareerMail), true, 'The application must prepare the selected role for the correct recipient');

  const overflow = await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);
  assert.equal(overflow, 0, `${viewport.width}px careers apply overflowed horizontally`);

  assert.deepEqual(observed.pageErrors, [], 'careers apply emitted page errors');

  const otherJob = await context.newPage();
  await otherJob.goto(`${baseUrl}/corp/careers/apply?job=tech`, { waitUntil: 'domcontentloaded' });
  const tech = otherJob.locator('main:visible input[name="job"][value="tech"]:checked');
  await tech.waitFor({ state: 'attached' });
  await otherJob.locator('[data-step="covenant"] header').getByText(/^기술직 ·/).waitFor();
  await otherJob.getByRole('button', { name: '← 이전', exact: true }).click();
  await openApplicationForm(otherJob.locator('main:visible'), false);
  assert.equal(await otherJob.locator('form:visible #career-name').inputValue(), '', 'An unrelated role must not adopt another draft');
  await otherJob.close();
  const restoredResponse = await page.goto(`${baseUrl}/corp/careers/apply`, {
    waitUntil: 'domcontentloaded',
    timeout: 30_000,
  });
  assert.equal(restoredResponse?.status(), 200);
  await main.locator('input[name="job"][value="career"]:checked').waitFor();
  await openApplicationForm(main, false);
  await form.waitFor({ state: 'visible' });
  assert.equal(await form.count(), 1, 'exactly one application form must be active after navigation');
  assert.equal(await nameInput.count(), 1, 'the restored form must have one name input');
  await nameInput.and(form.locator(`input[value="${applicantName}"]`)).waitFor();
  assert.equal(await nameInput.inputValue(), applicantName, 'saved name must be restored');
  assert.deepEqual(observed.pageErrors, [], 'restored application emitted page errors');
  await context.close();
  return { overflow, progress: 100 };
}

const browser = await chromium.launch({ executablePath: await resolveExecutablePath(), headless: true });
try {
  const results = {};
  for (const viewport of [
    { width: 1366, height: 860 },
    { width: 390, height: 844 },
  ]) {
    results[`${viewport.width}px`] = {
      jobs: await inspectJobs(browser, viewport),
      apply: await inspectApply(browser, viewport),
    };
  }
  console.log(JSON.stringify(results, null, 2));
} finally {
  await browser.close();
}
