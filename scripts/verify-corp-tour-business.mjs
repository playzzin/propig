// Imported by verify-corp-tour.mjs --business. No discovery fixtures, client
// account or mail app. Only boolean checks leave the disposable browser context.
import assert from 'node:assert/strict';

export async function compareBusiness({ page, go, act, first, found, walk, checks }) {
  const drawer = first('dialog[open][aria-labelledby="package-drawer-title"]');
  const jobs = { rookie: 'operations', career: 'creative', tech: 'product', girlfriend: 'open' };
  const skip = page.getByRole('button', { name: /바로 지원서 쓰기/ });
  const draftKey = 'propig-career-application-draft-v2:tech';
  const readDraft = () => page.evaluate(key => JSON.parse(localStorage.getItem(key)), draftKey);
  const form = first('form:visible');
  const photo = page.locator('[aria-label="공고 사진 넘기기"] button');
  const read = async total => {
    const normalized = await drawer.locator('footer strong').innerText();
    assert.equal(normalized.replace(/\s/g, ''), total + '부터');
    return normalized;
  };

  async function inspect(n) {
    await go('05');
    assert.equal((await found()).length, n);
    const snapshot = { packages: [], mail: [], jobs: [] };
    for (const [id, index, base, sum] of [
      ['pkg-iot-starter', 0, '39만원', '44만원'],
      ['pkg-iot-allinone', 2, '149만원', '149만원+월5만원'],
    ]) {
      const item = first('button[data-product-id="' + id + '"]');
      await act(item);
      await drawer.waitFor({ state: 'visible' });
      const options = drawer.locator('button[aria-pressed]');
      const selected = drawer.locator('button[aria-pressed="true"]');
      assert.equal(await selected.count(), 0);
      await read(base);
      await act(options.nth(index));
      const amount = await read(sum);
      assert.equal(await selected.count(), 1);
      const option = await selected.innerText();
      const quote = await drawer.locator('a[href^="mailto:"]').getAttribute('href');
      const inquiry = drawer.getByRole('link', { name: '구매 상담 신청', exact: true });
      const href = await inquiry.getAttribute('href');
      const name = await drawer.locator('h2').innerText();
      const text = new URL(quote).searchParams.get('body');
      assert(text.includes(id) && text.includes(name) && href.includes(id));
      if (index === 2) assert(text.includes('월 관리 플랜') && !text.includes('터치모니터 구매 대행'));
      snapshot.packages.push({ id, name, amount, option, quote, href });
      if (index === 0) {
        await page.keyboard.press('Escape');
        await drawer.waitFor({ state: 'hidden' });
        // PackageDrawer restores focus on the next frame after it disappears.
        await first('button[data-product-id="' + id + '"]:focus').waitFor({ timeout: 1500 });
        assert(await item.evaluate(el => el === document.activeElement));
      } else await act(inquiry);
    }

    const product = snapshot.packages[1];
    const board = first('#partnership-board');
    await first('[data-partnership-hub][aria-busy=false]:visible').waitFor();
    for (const id of ['business', 'advertising', 'investment', 'sponsorship', 'business']) {
      const poster = board.locator('[data-partner-id="' + id + '"]');
      await act(poster);
      await board.locator('[data-partner-id="' + id + '"][aria-pressed=true]').waitFor();
      const url = new URL(page.url());
      assert.equal(url.pathname, '/corp/partnership/' + id);
      assert.equal(url.searchParams.get('product'), product.id);
      const href = await board.locator('#partnership-sheet a[href^="mailto:"]').getAttribute('href');
      assert(new URL(href).searchParams.get('body').includes(product.name));
      snapshot.mail.push(href);
    }
    assert.equal(new Set(snapshot.mail).size, 4);
    await go('10');
    async function openPoster(id) {
      await act('#poster-' + id);
      await first('[data-tour-hero="10"][data-job="' + id + '"]').waitFor();
      // The board moves focus to the job title on the next animation frame.
      // Check that handoff before interacting with the gallery or apply link.
      await first('#job-sheet-title:focus').waitFor();
    }
    for (const [id, track] of Object.entries(jobs)) {
      await openPoster(id);
      await act(photo.nth(3));
      await act('[data-apply-sheet]');
      await page.waitForURL('**/corp/careers/apply?job=' + id);
      await first(id === 'girlfriend' ? '[data-step="interview"]' : '[data-step="covenant"]').waitFor();
      const label = await first('[data-tour-hero="11"] strong').innerText();
      await act(skip);
      await form.waitFor();
      const input = form.locator('#career-name');
      assert.equal(await input.inputValue(), '');
      assert(!await form.locator('#career-consent').isChecked());
      await input.fill('가상 초안');
      const saved = await page.evaluate(key => JSON.parse(localStorage.getItem(key))?.trackId,
        'propig-career-application-draft-v2:' + id);
      assert.equal(saved, track);
      snapshot.jobs.push({ id, label, track });
      await page.goBack();
      await first('[data-tour-hero="10"][data-job="' + id + '"]').waitFor();
      await page.waitForFunction(() => document.querySelectorAll('[aria-label="공고 사진 넘기기"] button')[3]
        ?.getAttribute('aria-pressed') === 'true');
    }
    await openPoster('tech');
    await act('[data-apply-sheet]');
    await first('[data-step="covenant"]').waitFor();
    await act(skip);
    await form.waitFor();
    assert.equal(await form.locator('#career-name').inputValue(), '가상 초안');
    for (const [field, value] of Object.entries({
      email: 'demo@example.invalid',
      introduction: '실제 지원자가 없는 로컬 입력 보존 확인용 문장입니다.',
      portfolio: 'https://example.invalid/portfolio',
      motivation: '선택한 직군과 무관한 연습 장면이 실제 지원 입력란에 영향을 주지 않아야 합니다.',
    })) {
      const input = form.locator('#career-' + field);
      await input.fill(value);
      await page.waitForTimeout(150);
      assert(await input.evaluate(el => el === document.activeElement), 'Input focus lost');
    }
    const consent = form.locator('#career-consent');
    assert(!await consent.isChecked());
    await consent.check();
    const draft = await readDraft();
    assert.equal(draft.trackId, 'product');
    assert(!('consent' in draft));
    assert.equal(await form.locator('[data-tour-egg]').count(), 0);
    await act('[data-tour-hero="11"] summary');
    if (n === 22) {
      for (const id of ['11A', '11B']) {
        await act('[data-tour-egg="' + id + '"]');
        await first('[data-tour-mark="again"]').waitFor();
        await page.keyboard.press('Escape');
        await first('[data-tour-short]').waitFor({ state: 'hidden' });
        assert(await consent.isChecked());
        assert(JSON.stringify(await readDraft()) === JSON.stringify(draft), 'A replay changed the draft');
      }
    }
    snapshot.consent = await consent.isChecked();
    snapshot.draft = draft;
    await page.reload({ waitUntil: 'domcontentloaded' });
    await first('[data-step="covenant"]').waitFor();
    await act(skip);
    await form.waitFor();
    for (const key of ['name', 'email', 'motivation', 'portfolio', 'introduction']) {
      assert(await form.locator('#career-' + key).inputValue() === draft[key], 'Restored draft field mismatch');
    }
    assert(!await consent.isChecked(), 'Consent must never be restored with a draft');
    assert.equal((await found()).length, n);
    // Only remove the synthetic job fixtures created on this isolated test origin.
    await page.evaluate(ids => {
      for (const id of ids) localStorage.removeItem('propig-career-application-draft-v2:' + id);
      localStorage.removeItem('propig-career-apply-job-v1');
    }, Object.keys(jobs));
    console.log('PASS', n, 'scenes, 2 products, 4 mail drafts, 4 job tracks, form and consent');
    return snapshot;
  }

  const empty = await inspect(0);
  await walk();
  const full = await inspect(22);
  for (const key of Object.keys(empty)) {
    assert(JSON.stringify(empty[key]) === JSON.stringify(full[key]), key + ' differs with a full passport');
  }
  checks.push('0-vs-22-products-options-totals','0-vs-22-inquiries','0-vs-22-jobs-drafts-consent');
}
