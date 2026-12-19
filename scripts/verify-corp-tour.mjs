// Run against a local export only. No fixture discovery IDs or real account data.
// BASE_URL=http://127.0.0.1:3117 TOUR_VIDEO=1 node scripts/verify-corp-tour.mjs [--touch|--keyboard|--edges]
// Add --business to the full walk to compare the same products and drafts at 0 and 22.
import assert from 'node:assert/strict';
import { mkdir, writeFile } from 'node:fs/promises';
import path from 'node:path';
import { chromium } from 'playwright-core';

const base = new URL(process.env.BASE_URL || 'http://127.0.0.1:3117');
assert(['127.0.0.1', 'localhost', '[::1]'].includes(base.hostname) && base.protocol === 'http:', 'Local QA only');
const keyboard = process.argv.includes('--keyboard');
const touch = process.argv.includes('--touch');
const business = process.argv.includes('--business');
const record = !business && process.env.TOUR_VIDEO === '1';
const viewport = touch ? { width: 390, height: 844 } : { width: 1440, height: 900 };
const edgeMode = process.argv.includes('--edges');
const mode = edgeMode ? 'edges' : keyboard ? 'keyboard' : touch ? 'touch' : 'mouse';
const out = path.resolve(process.env.TOUR_OUTPUT || '.tmp-corp-pages/tour', mode);
await mkdir(out, { recursive: true });
const storage = 'propig.corp.tour.v1';
const urls = ['','company/introduction','company/ceo-intro','company/staff-intro','company/product-introduction',
  'partnership/business','partnership/advertising','partnership/investment','partnership/sponsorship','careers/jobs','careers/apply']
  .map(page => '/corp' + (page ? '/' + page : ''));

const scenes = {
  '01A': ['로비 안내 데스크의 노란 종', '돌려드릴 내선이 저밖에 없네요'],
  '01B': ['기분 미터에서 졸림과 울음 → 의자 옆 꼬리', '저 자리는 분명 공석인데'],
  '02A': ['지도 아래 국자 모양 바늘', '면은 아직 덜 익었습니다'],
  '02B': ['네 브랜드 상세 열기 → 명함 클립', '청연 ERP는 현장 정산'],
  '03A': ['원맨쇼 무대 손바닥', '이제 무대로 돌아오세요'],
  '03B': ['대표이력서 → 기술정보 → 용 이야기 결말 → 연필', '공동 출연'],
  '04A': ['점심시간 → 예약 번호표', '콘센트 쪽으로요'],
  '04B': ['23시 → 책상 아래 리모컨', '누굴 보고 웃는 거지'],
  '05A': ['상자 송장의 접힌 귀퉁이', /화면|채널|조명|기획|정보로/],
  '05B': ['다른 분야 두 개 직접 시연 → 빗자루', '박스 접기는 다음 업데이트에'],
  '06A': ['사업 제휴 빈 그릇', '요구사항이 이렇게 명확한 고객은 처음'],
  '06B': ['연습용 사전 → 시너지 세 번', '회의록에 동사가 생겼다'],
  '07A': ['몸통 광고판의 세탁 라벨', '한쪽은 저희가 씁니다'],
  '07B': ['웹툰과 세로 영상 선택 → 자막 말풍선', '녹음실까지 걸어서 3초'],
  '08A': ['계획서의 빈 탭', '장표는 줄이고 질문을 받겠습니다'],
  '08B': ['마지막 정산 장면 → 저금통 아래 날개', '아직 모른다고 써 주세요'],
  '09A': ['금고의 컵라면 뚜껑', '내일의 제가 숨겨 놨네요'],
  '09B': ['결산표 펼치기 → 영수증 보관함 클립', '무한 경비 처리 직전에 멈췄습니다'],
  '10A': ['신입 공고 → 빈 의자 방석', '인수인계를 털로 남겼네요'],
  '10B': ['같은 공고의 서로 다른 사진 두 장 → 연습 거울', /신입|함께|업무|기획|개발/],
  '11A': ['지원 단계 안내의 넥타이', '면접 보는 쪽은 나였나'],
  '11B': ['지원서 밖 연습용 종이 두 번', '실제 지원은 메일 앱에서 직접 보내세요'],
};
const browser = await chromium.launch({ executablePath: process.env.CHROME_PATH, headless: true, args: ['--mute-audio'] });
const context = await browser.newContext({
  viewport, hasTouch: touch, isMobile: touch, reducedMotion: keyboard ? 'reduce' : 'no-preference',
  locale: 'ko-KR', deviceScaleFactor: 1, serviceWorkers: 'block',
  recordVideo: record ? { dir: out, size: viewport } : undefined,
});
await context.route('**/*', route => {
  const req = route.request();
  const url = new URL(req.url());
  if (process.env.TOUR_STATIC_FONTS === '1' && req.method() === 'GET' && !url.search &&
    ['font','stylesheet'].includes(req.resourceType()) && /\.(css|woff2?)$/.test(url.pathname) &&
    ['https://cdnjs.cloudflare.com/ajax/libs/font-awesome/6.4.0/', 'https://cdn.jsdelivr.net/gh/orioncactus/pretendard@v1.3.9/']
      .some(prefix => url.href.startsWith(prefix))) {
    return route.continue({ headers: { ...req.headers(), referer: undefined, cookie: undefined } });
  }
  return url.origin === base.origin && ['GET','HEAD'].includes(req.method()) && !url.pathname.startsWith('/api/')
    ? route.continue() : route.abort('blockedbyclient');
});
const page = await context.newPage();
page.setDefaultTimeout(12_000);
const video = page.video();
const output = { mode, viewport, discoveries: [], roofs: [], checks: [], errors: [] };
const { errors, checks } = output;
page.on('pageerror', e => errors.push(e.message));
page.on('console', msg => {
  if (msg.type() === 'error' && /hydration|Minified React|not match|removeChild|Unhandled|duplicate key/i.test(msg.text())) errors.push(msg.text());
});
page.on('response', response => {
  if (response.status() >= 400 && response.request().resourceType() === 'image') errors.push(new URL(response.url()).pathname);
});
const start = Date.now();
const at = () => (Date.now() - start) / 1000;
const wait = ms => page.waitForTimeout(ms);
const first = selector => page.locator(selector).first();
const button = name => page.getByRole('button', { name, exact: true }).first();
const cue = id => first(`[data-tour-egg="${id}"]:visible`);
const snap = name => page.screenshot({ path: path.join(out, name + '.png'), timeout: 6000 });
const found = () => page.evaluate(key => JSON.parse(sessionStorage.getItem(key) || '{}').found ?? [], storage);
const visited = ids => new Set(ids.map(id => id.slice(0, 2))).size;
const center = async el => {
  await el.waitFor({ state: 'visible' });
  await el.evaluate(node => node.scrollIntoView({ block: 'center', behavior: 'instant' }));
};
async function act(el, key = 'Enter') {
  if (typeof el === 'string') el = first(el);
  await center(el);
  if (keyboard) {
    await el.focus();
    assert(await el.evaluate(node => node === document.activeElement), 'Unfocusable control');
    await page.keyboard.press(key);
  } else if (touch) await el.tap();
  else await el.click();
}
async function close() {
  if (keyboard) await page.keyboard.press('Escape');
  else await act(first('dialog button[aria-label="닫기"]'));
  await first('dialog[open]').waitFor({ state: 'detached' });
}
async function go(code) {
  const url = new URL(urls[Number(code) - 1], base);
  const res = await page.goto(url.href, { waitUntil: 'domcontentloaded', timeout: 45000 });
  assert.equal(res.status(), 200);
  await first('main#content-area:visible').waitFor();
  if (+code >= 6 && +code <= 9) await first('[data-partnership-hub][aria-busy=false]:visible').waitFor();
  if (code === '01') await first('section[data-open]').waitFor();
  if (code === '10') await act('#poster-rookie:enabled');
  await first(`[data-tour-hero="${code}"]:visible`).waitFor();
  await page.evaluate(() => document.fonts.ready);
  await wait(350);
  assert(await first('main#content-area').evaluate(m => m.scrollWidth <= m.clientWidth + 1), code + ' page overflow');
}
async function prepare(id) {
  switch (id) {
    case '01B': {
      const group = first('[aria-label="기분 고르기"]');
      await act(group.getByText('졸림'));
      await act(group.getByText('졸림'));
      assert.equal(await cue(id).count(), 0);
      await act(group.getByText('울음'));
      break;
    }
    case '02B': {
      const brands = page.locator('#company-brands button[aria-controls="company-brand-detail"]');
      for (const i of [1,2,3,0]) {
        await act(brands.nth(i));
        await wait(keyboard ? 70 : 340);
      }
      break;
    }
    case '03B': {
      await act('#ceo-document-tab-resume');
      await act(page.getByRole('button', { name: /기술정보/ }).first());
      await act(first('[data-dragon-skill]').getByRole('button',{ name: '결말로 건너뛰기' }));
      break;
    }
    case '04A': await act('#office-tab-lunch'); break;
    case '04B': await act('#office-tab-night'); break;
    case '05B': {
      for (const index of [1,1,2]) {
        await act(`button[data-chapter-index="${index}"]:visible`);
        if (index === 1) assert.equal(await cue(id).count(), 0);
        await wait(keyboard ? 90 : 460);
      }
      break;
    }
    case '06B': {
      await act('[data-synergy-bookmark]');
      for (let i = 0; i < 2; i++) await act(button('시너지 견본'));
      break;
    }
    case '07B':
      await act('[data-ad-example="comic"]');
      await act('[data-ad-example="comic"]');
      assert.equal(await cue(id).count(), 0);
      await act('[data-ad-example="short"]');
      break;
    case '08B': {
      const screen = first('#partnership-ledger');
      if (keyboard) await screen.press('End');
      else await act(screen.getByRole('group',{ name: '장면 선택' }).locator('button').last());
      break;
    }
    case '09B': await act('[data-ledger="sponsorship"] summary'); break;
    case '10B': {
      const frames = page.locator('[aria-label="공고 사진 넘기기"] button');
      for (const i of [0,0,1]) {
        await act(frames.nth(i));
        if (i === 0) assert.equal(await cue(id).count(), 0);
        await wait(keyboard ? 100 : 330);
      }
      break;
    }
    case '11B': await act('[data-tour-paper] button'); break;
  }
}

async function seeRoof(ids) {
  const count = visited(ids);
  const phase = count >= 11 ? 3 : count >= 7 ? 2 : count >= 3 ? 1 : 0;
  const entry = { count, scenes: ids.length, phase, time: at() };
  if (ids.length) {
    await act('[data-tour-open-book]');
    await first(`[data-tour-visits="${count}"]`).waitFor();
    assert.equal(await first('[data-tour-scenes]').getAttribute('data-tour-scenes'), String(ids.length));
    assert.equal(await page.locator('[data-imprint="2"]').count(), ids.length - count);
    const book = `book-${count}-${ids.length}`;
    if (record) { await wait(210); await snap(book); }
    await act('[data-tour-to-roof]');
  } else await act('[data-tour-roof]');
  const print = first(`[data-tour-ending="${phase}"]`);
  await print.locator('canvas[data-tour-crowd="100"]').waitFor();
  await print.locator('button').first().waitFor();
  const finish = async (root, last, title) => {
    if (keyboard) {
      for (let i = 1; i <= last; i++) {
        await act(button('다음 컷'));
        await first(`[data-tour-ending][data-beat="${i}"]`).waitFor();
      }
    }
    await page.waitForFunction(n => document.querySelector('[data-tour-ending]')?.getAttribute('data-beat') === String(n), last);
    if (!keyboard) await wait(850);
    assert.equal(await root.locator('[data-tour-person="1"]').count(), 1);
    assert.equal(await root.locator('[data-tour-crowd="100"]').count(), 1);
    assert(await root.locator('canvas').evaluate(el => {
      const pixels = el.getContext('2d').getImageData(0,0,el.width,el.height).data;
      let visible = 0;
      for (let i = 3; i < pixels.length; i += 400) if (pixels[i] > 32) visible++;
      return visible > 1000;
    }), 'No portraits in this photo');
    assert((await root.locator('[data-tour-caption]').innerText()).includes(title), title);
  };
  if (phase === 2) {
    const frames = [];
    for (let step = 0; step < 3; step++) {
      if (step > 0) await act(button('한 컷 더'));
      await first(`[data-tour-outtake="${step}"]`).waitFor();
      await wait(keyboard ? 70 : 920);
      frames.push(await print.locator('[data-tour-caption]').innerText());
      await snap(`outtake-${step}`);
    }
    assert.equal(new Set(frames).size, 3);
  } else {
    await finish(print, [1,3,0,3][phase], ['셔터는 누가 눌렀지', '사장님만 다시 찍을게요', '', '전속 사진사였습니다'][phase]);
  }
  if (ids.includes('01B')) assert.equal(await print.locator('[data-tour-lens]').count(), 1);
  if (phase === 3) await print.locator('[data-cat="nap"]').waitFor();
  await snap(`roof-${count}-${ids.length}`);
  assert.equal(await page.locator('[data-tour-cookie]').count(), ids.length === 22 ? 1 : 0);
  if (ids.length === 22) {
    entry.cookie = at();
    await act('[data-tour-cookie]');
    const cookie = first('[data-tour-ending="4"]');
    await cookie.locator('canvas[data-tour-crowd]').waitFor();
    if (!keyboard) {
      await cookie.locator('[data-cat="sit"]').waitFor();
      await snap('cookie-together');
    }
    await finish(cookie, 4, '이제야 다 찍혔다');
    await cookie.locator('[data-cat="nose"]').waitFor();
    await snap('cookie-final');
    if (record) await wait(480);
    await act(button('다시 보기'));
    await first('[data-tour-ending="4"][data-beat="0"]').waitFor();
    checks.push('cookie-replay');
    await act(button('첫 인화'));
    await first('[data-tour-ending="1"]').waitFor();
    checks.push('earlier-endings');
  }
  output.roofs.push(entry);
  assert.deepEqual(await found(), ids);
  await close();
}
async function checkResumeFrame(prop) {
  const visible = await prop.evaluate(el => {
    const resume = el.closest('#dashboard2-intro');
    const stage = el.closest('[data-dragon-skill]');
    if (!resume || !stage) return false;
    const panel = resume.getBoundingClientRect();
    const frame = stage.getBoundingClientRect();
    return resume.scrollLeft === 0 && frame.left >= panel.left - 1 && frame.right <= panel.right + 1;
  });
  assert(visible, '03B focusing the pencil must keep the whole dragon scene inside the résumé');
}

async function scene(id, list) {
  const [how, expected] = scenes[id];
  const before = [...list];
  const duplicate = before.includes(id);
  const readyTime = at();
  if (!duplicate) await prepare(id);
  const prop = cue(id);
  await center(prop);
  await wait(keyboard ? 115 : 580);
  if (id === '10A') {
    // A visible hit area alone is insufficient. Wait for the chair to roll in and its cushion to settle.
    await page.waitForFunction(() => {
      const chair = document.querySelector('[data-tour-egg="10A"] svg');
      return chair && getComputedStyle(chair).opacity === '1' &&
        chair.getAnimations({ subtree: true }).every(animation =>
          animation.effect?.getTiming().iterations === Infinity || animation.playState === 'finished');
    }, undefined, { timeout: 5000 });
    checks.push('10A-visible-chair');
  }
  if (record && id === '03B') await wait(2350);
  if (record && id === '08A') await wait(850);
  assert.deepEqual(await found(), before, id + ' unlocked by passive motion');
  const rect = await prop.boundingBox();
  if (id === '03B') await checkResumeFrame(prop);
  assert(rect.width >= 43.9 && rect.height >= 43.9, id + ' touch area ' + JSON.stringify(rect));
  const activeName = await prop.getAttribute('aria-label');
  assert(activeName, id + ' must be named');
  const media = { id, how, path: new URL(page.url()).pathname, before: before.length, activeName, readyTime };
  if (!duplicate && record) await snap(id + '-clue');
  media.start = at();
  await act(prop, id.endsWith('B') ? 'Space' : 'Enter');
  const player = first(`[data-tour-short="${id}"]`);
  await player.locator('[data-tour-art]').waitFor();
  const mark = duplicate ? 'again' : before.some(x => x.slice(0,2) === id.slice(0,2)) ? 'star' : 'stamp';
  await player.locator(`[data-tour-mark="${mark}"]`).waitFor();
  if (!duplicate) list.push(id);
  assert.deepEqual(await found(), list, id + ' first frame');
  assert(await page.evaluate(() => document.activeElement.closest('dialog') !== null), 'Focus should enter player');
  if (duplicate) {
    await act(button('마지막 컷으로 건너뛰기'));
    await first('[data-tour-short][data-beat="3"]').waitFor();
    assert.deepEqual(await found(), list);
    await close();
    checks.push('first-repeat');
    return;
  }
  const actual = [];
  const timing = [];
  let top;
  for (let beat = 0; beat <= 3; beat++) {
    if (beat && keyboard) await act(button('다음 컷'), beat === 2 ? 'Space' : 'Enter');
    await page.waitForFunction(number => document.querySelector('[data-tour-short]')?.getAttribute('data-beat') === String(number), beat);
    timing.push(at());
    await wait(keyboard ? 45 : [280,510,650,990][beat]);
    assert.equal(await player.getAttribute('data-beat'), String(beat), id + ' frame capture ran late');
    const caption = (await player.locator('[data-tour-caption]').innerText()).trim();
    assert(caption, id + ' caption ' + beat);
    actual.push(caption);
    const controls = await player.getByRole('group', { name: '장면 재생' }).boundingBox();
    top ??= controls.y;
    assert(Math.abs(top - controls.y) < 2, id + ' controls shifted during the cut');
    if (keyboard && beat) assert(await player.evaluate(el => el.contains(document.activeElement)), id + ' playback lost focus');
    assert(await player.evaluate(node => node.scrollWidth <= node.clientWidth + 1), id + ' player overflow');
    assert(await player.evaluate(node => [...node.querySelectorAll('img')].every(el => el.complete && el.naturalWidth)), id + ' unresolved illustration');
    if (record || beat === 3) await snap(id + '-' + beat);
  }
  assert.equal(new Set(actual).size, 4, id + ' distinct beats');
  if (expected instanceof RegExp) assert.match(actual[3], expected);
  else assert(actual[3].includes(expected), id + ' ending: ' + actual[3]);
  if (id === '09A' || id === '07B') {
    const label = id === '09A' ? '감독님 식대는 따로요' : '자막 감수 · 용';
    assert(actual[3].includes(label));
    assert.equal(await player.locator(`[data-tour-bonus="${id}"]`).count(), 1);
    checks.push(id + '-bonus');
  }
  Object.assign(media, { mark, expected: String(expected), actual, timing, end: at(), image: id + '-3.png' });
  output.discoveries.push(media);
  if (['02B', '03A', '06B', '07A', '10B', '11A', '11B'].includes(id)) await seeRoof(list);
  else await close();
  await wait(75);
  assert(await prop.evaluate(el => document.activeElement === el), id + ' focus return');
  if (id === '03B') {
    await checkResumeFrame(prop);
    checks.push('03B-resume-keeps-frame');
  }
  assert.deepEqual(await found(), list);
  console.log('PASS', mode, id, mark, visited(list), '/', list.length);
}
// Deliberately take routes in a different order, never seeding a discovery.
// The only fixture below is a non-tour sentinel used to prove reset isolation.
async function edges() {
  const dialog = first('dialog[open]');
  const book = first('[data-tour-book]');
  const openShort = async (id, input = true) => {
    if (input) await act(cue(id));
    await first(`[data-tour-short="${id}"] [data-tour-mark]`).waitFor();
    await act(button('마지막 컷으로 건너뛰기'));
    await first(`[data-tour-short="${id}"][data-beat="3"]`).waitFor();
  };
  const reset = async () => {
    await act(book);
    await act(button('수첩 초기화'));
    await act(button('취소'));
    await act(button('수첩 초기화'));
    await act(button('견학 기록만 지우기'));
    await dialog.waitFor({ state: 'detached' });
    assert(!(await found()).length);
    assert.equal(await book.count(), 0);
  };
  const coffee = async cancel => {
    await go('01');
    const cup = page.getByRole('button',{ name: /한 잔 더/ });
    for (let i = 0; i < 3; i++) await act(cup);
    await page.getByText('6잔째', { exact: true }).waitFor();
    if (cancel) await act(button('디카페인 선언'));
    const read = () => page.evaluate(key => JSON.parse(sessionStorage.getItem(key)).coffee, storage);
    assert.equal(await read(), cancel ? 'idle' : 'pending');
    const seal = first('section[aria-label="대표인사말"] article footer');
    const printed = first('[data-tour-coffee]');
    await go('03');
    assert.equal(await printed.count(), 0);
    await openShort('03A');
    assert.equal(await read(), cancel ? 'idle' : 'pending');
    await close();
    await center(seal);
    await wait(1800);
    assert.equal(await printed.count(), cancel ? 0 : 1);
    assert.equal(await read(), cancel ? 'idle' : 'spent');
    await snap(cancel ? 'decaf' : 'coffee');
    await go('03');
    await center(seal);
    await wait(1650);
    assert.equal(await printed.count(), 0);
    await reset();
    checks.push(cancel ? 'coffee-cancel' : 'coffee-once');
  };

  await go('01');
  await page.evaluate(() => sessionStorage.setItem('tour-check-sentinel', 'keep'));
  await openShort('01A');
  await close();
  await openShort('01A');
  await close();
  assert.deepEqual(await found(), ['01A']);
  await prepare('01B');
  await openShort('01B');
  await close();
  await go('02');
  await openShort('02A');
  await close();
  await go('03');
  await openShort('03A');
  await act('[data-tour-open-book]');
  await first('[data-tour-visits="3"]').waitFor();
  assert.equal(await first('[data-tour-scenes]').getAttribute('data-tour-scenes'), '4');
  await act('[data-hint="07B"]');
  assert((await dialog.innerText()).includes('웹툰과 세로 영상'));
  await act('[data-replay="01B"]');
  await page.waitForURL(base.origin + '/corp');
  await openShort('01B', false);
  assert.equal(await first('[data-tour-mark]').getAttribute('data-tour-mark'), 'again');
  await close();
  await page.goBack();
  await first('[data-tour-hero="03"]').waitFor();
  assert.deepEqual(await found(), ['01A','01B','02A','03A']);
  await reset();
  assert.equal(await page.evaluate(() => sessionStorage.getItem('tour-check-sentinel')), 'keep');
  checks.push('counts-3-4', 'cross-route-replay', 'back', 'reset-cancel-confirm');
  await coffee(false);
  await coffee(true);

  for (const [before, cause] of [['09A','06A'],['07B','03B']]) {
    const bonus = first(`[data-tour-bonus="${before}"]`);
    await go(before.slice(0, 2));
    await prepare(before);
    await openShort(before);
    assert.equal(await bonus.count(), 0);
    await snap(before + '-plain');
    await close();
    await go(cause.slice(0, 2));
    await prepare(cause);
    await openShort(cause);
    await act('[data-tour-open-book]');
    await act(`[data-replay="${before}"]`);
    await openShort(before, false);
    await bonus.waitFor();
    await snap(before + '-bonus');
    assert.deepEqual(await found(), [before,cause]);
    await close();
    await reset();
    checks.push(before + '-reverse');
  }
  for (const chapter of ['business','advertising','investment','sponsorship']) {
    const index = ['business','advertising','investment','sponsorship'].indexOf(chapter);
    const id = '0' + (index + 6) + 'A';
    if (!index) await go('06');
    await act('#partnership-board button[data-partner-id="' + chapter + '"]');
    await openShort(id);
    await close();
    assert.equal((await found()).length, index + 1);
  }
  for (const id of ['09A','07A','08A','06A']) {
    await go(id.slice(0,2));
    await openShort(id);
    await close();
  }
  assert.deepEqual(await found(), ['06A','07A','08A','09A']);
  await reset();
  checks.push('board-vs-direct');

  await page.addInitScript(({ storage }) => {
    for (const method of ['getItem','setItem','removeItem']) {
      const original = Storage.prototype[method];
      Storage.prototype[method] = function (key, ...args) {
        if (key === storage) throw new DOMException('Storage disabled','SecurityError');
        return original.call(this,key,...args);
      };
    }
  }, { storage });
  await go('01');
  await openShort('01A');
  await close();
  await act(first('section[aria-labelledby="corp-home-title"] a[href="/corp/partnership/business"]'));
  await first('[data-tour-hero="06"]').waitFor();
  await act(book);
  assert.equal(await first('[data-tour-visits]').getAttribute('data-tour-visits'), '1');
  await close();
  await openShort('06A');
  await act('[data-tour-open-book]');
  assert.equal(await first('[data-tour-visits]').getAttribute('data-tour-visits'), '2');
  await close();
  await act(book);
  await act(button('수첩 초기화'));
  await act(button('견학 기록만 지우기'));
  await book.waitFor({ state: 'detached' });
  checks.push('storage-denied-internal-navigation');
}

async function walk() {
  const list = [];
  for (let i = 1; i <= urls.length; i++) {
    const code = String(i).padStart(2, '0');
    await go(code);
    assert.deepEqual(await found(), list);
    if (i === 1) {
      assert.equal(await page.locator('[data-tour-book],dialog[open]').count(), 0);
      await seeRoof([]);
    }
    await scene(code + 'A', list);
    if (i === 1) await scene('01A', list);
    await scene(code + 'B', list);
    if (i === 1) {
      await page.reload({ waitUntil: 'domcontentloaded' });
      await cue('01B').waitFor();
      assert.deepEqual(await found(), list);
      checks.push('refresh');
    }
  }
  assert.equal(visited(list), 11);
  assert.equal(new Set(list).size, 22);
}

try {
  if (edgeMode) await edges();
  else if (business) {
    const { compareBusiness } = await import('./verify-corp-tour-business.mjs');
    await compareBusiness({ page, go, act, first, found, walk, checks });
  }
  else await walk();
  assert.deepEqual(errors, []);
  output.passed = true;
} catch (error) {
  if (!business) await snap('failure').catch(() => {});
  output.failure = String(error).slice(0, 750);
  throw error;
} finally {
  output.duration = at();
  await context.close();
  if (video) {
    await video.saveAs(path.join(out, 'tour.webm'));
    await video.delete();
  }
  await writeFile(path.join(out, 'tour.json'), JSON.stringify(output, null, 2));
  await browser.close();
}
