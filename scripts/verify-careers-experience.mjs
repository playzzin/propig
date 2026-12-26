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
  await inspectInterview(main);
  await page.goBack();
  await main.locator('#poster-girlfriend[aria-pressed="true"]').waitFor();
  await main.getByRole('group', { name: '공고 사진 넘기기' })
    .getByRole('button').last().and(page.locator('[aria-pressed="true"]')).waitFor();
  assert.deepEqual(observed.pageErrors, [], 'careers jobs emitted page errors');
  await context.close();
  return evidence;
}

async function inspectProposal(browser, viewport) {
  const context = await browser.newContext({ viewport, reducedMotion: 'no-preference' });
  const page = await context.newPage();
  const observed = observe(page);
  await page.addInitScript(() => {
    const click = HTMLAnchorElement.prototype.click;
    HTMLAnchorElement.prototype.click = function () {
      if (this.protocol !== 'mailto:') return click.call(this);
      const mail = new URL(this.href);
      const body = mail.searchParams.get('body') || '';
      window.validProposal = mail.searchParams.get('subject')?.startsWith('[새 역할 제안]')
        && body.includes('[제안하는 역할과 첫 작업]') && !/여자친구|운명 뽑기|지원 공고/.test(body);
    };
  });
  const main = page.locator('main#content-area:visible');
  const form = main.locator('form:visible');
  const name = form.locator('#career-name');
  const applicant = '새 역할 검증용';
  await page.goto(`${baseUrl}/corp/careers/jobs`, { waitUntil: 'domcontentloaded' });
  await main.getByRole('button', { name: '새 역할', exact: true }).click();
  const link = main.getByRole('link', { name: /새 역할 제안하기/ });
  assert.equal(await link.getAttribute('href'), '/corp/careers/apply?track=open');
  await link.click();
  await main.getByRole('heading', { name: '새 역할 제안서', exact: true }).waitFor();
  assert.equal(await main.locator('[data-step="interview"], [data-covenant], [data-fate]').count(), 0);
  assert.doesNotMatch(await main.innerText(), /여자친구|그뚠이 연애법/);
  await name.fill(applicant);
  await form.locator('#career-email').fill('qa@example.com');
  await form.locator('#career-introduction').fill('전문가 인터뷰에서 반복되는 요청을 기록하고 서비스 개선 후보를 정리했습니다.');
  await form.locator('#career-motivation').fill('첫 방문자가 궁금해하는 내용을 모아 한눈에 읽을 수 있는 사용 안내서를 만들겠습니다.');
  await form.locator('#career-consent').check();
  await form.getByRole('button', { name: '도장 쾅! 이메일 앱 열기' }).click();
  assert.equal(await page.evaluate(() => window.validProposal), true);
  assert.equal(await page.evaluate(() => document.documentElement.scrollWidth - innerWidth), 0);

  await page.goto(`${baseUrl}/corp/careers/apply?job=girlfriend`, { waitUntil: 'domcontentloaded' });
  await main.locator('[data-step="interview"]').waitFor();
  await page.waitForFunction(() => !!document.querySelector('main [data-page-trail][data-talking]'), null, { timeout: 15000 });
  const clearance = await main.evaluate((element) => {
    const title = element.querySelector('nav[aria-label="지원 단계"] p').getBoundingClientRect();
    const bubble = element.querySelector('[data-trail-line]').getBoundingClientRect();
    const actor = element.querySelector('[data-trail-body]').getBoundingClientRect();
    return title.top - Math.max(bubble.bottom, actor.bottom);
  });
  assert.ok(clearance >= 0, `${viewport.width}px mascot covered the application step by ${-clearance}px`);
  await main.getByRole('button', { name: /바로 지원서 쓰기/ }).click();
  assert.equal(await name.inputValue(), '', 'parody form must not adopt the open proposal');
  await name.fill('패러디 검증용');
  await page.goto(`${baseUrl}/corp/careers/apply`, { waitUntil: 'domcontentloaded' });
  await main.getByRole('button', { name: /새 역할 제안서 이어 쓰기/ }).click();
  await main.getByRole('heading', { name: '새 역할 제안서', exact: true }).waitFor();
  assert.equal(await name.inputValue(), applicant);
  assert.equal(await form.locator('#career-consent').isChecked(), false);
  assert.deepEqual(observed.pageErrors, [], 'new role proposal emitted page errors');
  await context.close();
  return { independentDraft: true, stepClearance: clearance };
}

async function inspectInterview(main) {
  const steps = main.getByRole('navigation', { name: '지원 단계', exact: true });
  assert.equal(await steps.locator('li').count(), 7);
  const next = main.getByRole('button', { name: /^다음 ·/ });
  assert.ok(await next.isDisabled());
  await main.getByRole('button', { name: /^아니요/ }).click();
  await next.click();
  const docs = main.locator('[data-step="docs"]');
  const individual = docs.getByRole('button', { name: '제출하기', exact: true });
  assert.equal(await individual.count(), 20);
  assert.equal(await docs.locator('input[type="file"]:visible').count(), 0);
  await individual.first().click();
  await docs.getByText('제출 1 / 20', { exact: true }).waitFor();
  assert.ok(await next.isDisabled());
  await docs.getByRole('button', { name: /한 번에 다 제출/ }).click();
  await docs.getByText('제출 20 / 20', { exact: true }).waitFor();
  assert.equal(await docs.getByRole('button', { name: '제출 완료', exact: true }).count(), 20);
  await next.click();
  const law = main.locator('[data-covenant="girlfriend"]');
  await law.getByText('전 7장 · 33조 · 부칙').waitFor();
  await law.getByRole('button', { name: /전 조항 해당/ }).click();
  assert.equal(await law.getAttribute('data-done'), 'true');
  await law.locator('[data-epilogue]').click();
  await law.locator('blockquote').waitFor();
  await main.getByRole('button', { name: '← 이전' }).click();
  await docs.getByText('제출 20 / 20', { exact: true }).waitFor();
  await main.getByRole('button', { name: '← 이전' }).click();
  await main.getByRole('button', { name: /^네, 이쁩니다/ }).click();
  await main.locator('input[type="file"]').setInputFiles('public/images/corp/careers/fate/cheer.webp');
  await main.getByRole('button', { name: /확실히 이쁩니다/ }).click();
  await main.getByRole('button', { name: /^프리패스 ·/ }).click();
  await main.locator('[data-step="form"]').waitFor();
  assert.equal(await steps.locator('[data-exempt]').count(), 4);
  assert.equal(await main.locator('form input[type="file"]').count(), 0);
  await main.getByRole('button', { name: '← 이전' }).click();
  await main.locator('[data-step="interview"]').waitFor();
}

async function openApplicationForm(main, play) {
  const wizard = main.locator('#apply-wizard');
  await main.locator('[data-step="job"]').waitFor();
  assert.equal(await main.getByRole('navigation', { name: '지원 단계', exact: true }).locator('li').count(), 5);
  if (play) {
    await wizard.getByRole('button', { name: /^다음 ·/ }).click();
    const book = main.locator('[data-covenant="career"]');
    await book.getByText('경력 눈치 서약서', { exact: true }).waitFor();
    await book.locator('ol button').first().click();
    assert.equal(await book.locator('ol [data-on]').count(), 1);
    await book.getByRole('button', { name: '다시 읽기' }).click();
    assert.equal(await book.locator('ol [data-on]').count(), 0);
    await book.getByRole('button', { name: /전 조항 서약/ }).click();
    assert.equal(await book.getAttribute('data-done'), 'true');
    await wizard.getByRole('button', { name: /다음 · .*입사 운명 뽑기/ }).click();
    await main.locator('[data-step="fate"]').waitFor();
    const game = main.locator('[data-fate="career"]');
    assert.equal(await game.locator('[data-machine]').count(), 3);
    const lever = game.getByRole('button', { name: '운명 한 번에 돌리기' });
    await lever.click();
    const card = game.locator('[data-contract]');
    await card.getByText('경력 처우 협의서(풍자)').waitFor();
    const fixed = game.locator('[data-machine="pay"] [data-verdict], [data-machine="path"] [data-verdict]');
    const initial = await fixed.allTextContents();
    await game.getByRole('button', { name: /팀장 복지 뽑기 다시/ }).click();
    await card.waitFor();
    assert.deepEqual(await fixed.allTextContents(), initial);
    const reels = game.locator('[data-machine="pay"] [data-filled=true]');
    const landed = await reels.evaluateAll(strips => strips.map(strip => {
      const slot = strip.parentElement.getBoundingClientRect();
      const image = Array.from(strip.children).find(img => {
        const y = img.getBoundingClientRect().top + img.clientHeight / 2;
        return y > slot.top && y < slot.bottom;
      });
      return image?.getAttribute('src');
    }));
    assert.equal(landed.length, 3);
    assert.ok(landed[0] && landed.every(src => src === landed[0]), 'fixed reels must retain matching symbols');
    await card.getByText(/위 조건은 그뚠이식 풍자예요/).waitFor();
    await game.getByRole('button', { name: /이 조건으로 지원하기/ }).click();
    const checklist = main.locator('[data-step="pledge"]');
    await checklist.waitFor();
    const marks = checklist.getByRole('checkbox');
    assert.equal(await marks.count(), 5);
    await marks.first().check();
    await checklist.getByText('각오 지수 20%', { exact: true }).waitFor();
    await checklist.getByRole('button', { name: /한 번에 다 체크하기/ }).click();
    await checklist.getByRole('button', { name: /다음 · .*지원서 작성/ }).click();
    const line = main.locator('#career-fate');
    assert.match(await line.inputValue(), /경력 연봉 슬롯.*팀장 복지 뽑기.*승진 커리어 룰렛/);
    const pledge = main.getByRole('group', { name: /그뚠이 사장 각서/ });
    for (const mark of await pledge.getByRole('checkbox').all()) await mark.check();
    await pledge.getByText(/도장 쾅/).waitFor();
    assert.equal(await main.locator('#career-consent').isChecked(), false);
  } else {
    await main.getByRole('button', { name: /바로 지원서 쓰기/ }).click();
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
      window.validCareerMail = mail.pathname === 'playzzin@gmail.com'
        && mail.searchParams.get('subject')?.startsWith('[지원-경력직] 그뚠상사 · ')
        && mail.searchParams.get('body')?.includes('지원 공고: 경력직');
      window.careerMailHasFate = mail.searchParams.get('body')?.includes('[입사 운명 뽑기 · 풍자]');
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

  assert.equal(await page.evaluate(() => window.careerMailHasFate), true, 'selected results should appear in the email');
  await form.getByRole('button', { name: '결과 지우기' }).click();
  assert.equal(await form.locator('#career-fate').inputValue(), '');
  await openEmailDraft.click();
  assert.equal(await page.evaluate(() => window.validCareerMail), true);
  assert.equal(await page.evaluate(() => window.careerMailHasFate), false, 'cleared result should be omitted');
  const overflow = await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);
  assert.equal(overflow, 0, `${viewport.width}px careers apply overflowed horizontally`);

  assert.deepEqual(observed.pageErrors, [], 'careers apply emitted page errors');

  const otherJob = await context.newPage();
  await otherJob.goto(`${baseUrl}/corp/careers/apply?job=tech`, { waitUntil: 'domcontentloaded' });
  const tech = otherJob.locator('main:visible input[name="job"][value="tech"]:checked');
  await tech.waitFor({ state: 'attached' });
  await otherJob.locator('[data-step="covenant"] header').getByText(/^기술직 ·/).waitFor();
  await otherJob.evaluate(() => { window.location.hash = 'fate'; });
  await otherJob.locator('[data-step="fate"]').waitFor();
  await otherJob.evaluate(() => { window.location.hash = 'covenant'; });
  await otherJob.locator('[data-covenant="tech"]').waitFor();
  await otherJob.getByRole('button', { name: /다음 · .*입사 운명 뽑기/ }).click();
  await otherJob.locator('[data-step="fate"] header').getByText(/^기술직 ·/).waitFor();
  for (const [job, title, sheet] of [
    ['tech', '기술직', '기술직 업무 명세서(풍자)'],
    ['girlfriend', '여자친구', '연애 계약서(풍자)'],
    ['rookie', '신입직', '신입 근로계약서(풍자)'],
  ]) {
    const switcher = otherJob.getByRole('group', { name: '뽑기 공고 변경' });
    await switcher.getByRole('button', { name: new RegExp(title) }).click();
    const game = otherJob.locator(`[data-fate="${job}"]`);
    await game.waitFor();
    assert.equal(await game.locator('[data-verdict]').count(), 0);
    assert.equal(await game.locator('[data-contract]').count(), 0);
    await game.getByRole('button', { name: '운명 한 번에 돌리기' }).click();
    await game.getByText(sheet, { exact: true }).waitFor();
    assert.equal(await game.locator('[data-verdict]').count(), 3);
  }
  await otherJob.getByRole('group', { name: '뽑기 공고 변경' }).getByRole('button', { name: /기술직/ }).click();
  await otherJob.getByRole('button', { name: '← 이전', exact: true }).click();
  await otherJob.locator('[data-covenant="tech"]').waitFor();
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
      proposal: await inspectProposal(browser, viewport),
      apply: await inspectApply(browser, viewport),
    };
  }
  console.log(JSON.stringify(results, null, 2));
} finally {
  await browser.close();
}
