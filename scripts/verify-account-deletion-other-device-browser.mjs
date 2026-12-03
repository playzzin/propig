#!/usr/bin/env node
// Two Chromium profiles of the same account (two browsers; docs/account-deletion-device-contract.md, web row):
// profile B is signed in and keeps copies, the account is deleted elsewhere (profile A's request), then B opens the
// app again. Whole account: B is signed out, asks once (1440px and 390px, axe WCAG 2.1 A/AA), [남겨 두기] keeps the
// copies and is not asked again on the next start, the agreed clearing removes only that account's copies.
// IndexedDB only: the deleted account's copies live only in IndexedDB; B still asks, again after a reload, and clears.
// 그뚠 only: B stays signed in; server copies are replaced at start; a draft and the market key are held (never shown
// or uploaded) and asked about with scope 그뚠; with nothing held, the replaced copies are reported once.
//
// Runs inside scripts/run-account-deletion-emulator.mjs with ACCOUNT_DELETION_PROJECT=demo-propig-local, against a
// dev server started with NEXT_PUBLIC_PROPIG_LOCAL_EMULATORS=true (see scripts/verify-account-deletion-browser.mjs):
//   GEUTTUN_QA_BASE_URL=http://127.0.0.1:<port> ACCOUNT_DELETION_PROJECT=demo-propig-local \
//     node scripts/run-account-deletion-emulator.mjs scripts/verify-account-deletion-other-device-browser.mjs
// Emulator addresses are rewritten to the isolated emulators and every other request is aborted.
import assert from 'node:assert/strict';
import { randomUUID } from 'node:crypto';
import { existsSync, readFileSync } from 'node:fs';
import { mkdir } from 'node:fs/promises';
import { createRequire } from 'node:module';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { chromium } from 'playwright-core';

const require = createRequire(import.meta.url);
const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const baseUrl = (process.env.GEUTTUN_QA_BASE_URL ?? '').replace(/\/$/, '');
assert.match(baseUrl, /^http:\/\/(127\.0\.0\.1|localhost):\d+$/, 'GEUTTUN_QA_BASE_URL must be a local server');
assert.equal(process.env.ACCOUNT_DELETION_PROJECT, 'demo-propig-local', 'The dev build signs in to demo-propig-local');
const out = process.env.GEUTTUN_QA_OUT ?? 'qa-output/account-deletion-other-device';
const chromePath = process.env.CHROME_PATH ?? ['C:/Program Files/Google/Chrome/Application/chrome.exe', '/usr/bin/chromium', '/usr/bin/google-chrome']
  .find(candidate => existsSync(candidate));
assert.ok(chromePath, 'Chrome or Chromium is required (CHROME_PATH)');
await mkdir(out, { recursive: true });
const axeSource = readFileSync(require.resolve('axe-core/axe.min.js'), 'utf8');

const ports = {
  auth: process.env.ACCOUNT_DELETION_AUTH_PORT, firestore: process.env.ACCOUNT_DELETION_FIRESTORE_PORT,
  storage: process.env.ACCOUNT_DELETION_STORAGE_PORT, functions: process.env.ACCOUNT_DELETION_FUNCTIONS_PORT,
};
const swaps = {};
for (const host of ['127.0.0.1', 'localhost']) {
  Object.assign(swaps, {
    [`${host}:19099`]: `127.0.0.1:${ports.auth}`, [`${host}:18080`]: `127.0.0.1:${ports.firestore}`,
    [`${host}:19199`]: `127.0.0.1:${ports.storage}`, [`${host}:15001`]: `127.0.0.1:${ports.functions}`,
  });
}
const origin = new URL(baseUrl);
const allowedHostPorts = new Set([`${origin.hostname}:${origin.port}`, ...Object.values(ports).map(port => `127.0.0.1:${port}`)]);
const hostPort = url => `${url.hostname}:${url.port || (url.protocol === 'https:' ? '443' : '80')}`;

const functionsRequire = createRequire(path.join(root, 'functions/package.json'));
const { initializeApp } = functionsRequire('firebase-admin/app');
const { getAuth } = functionsRequire('firebase-admin/auth');
const { getFirestore } = functionsRequire('firebase-admin/firestore');
const app = initializeApp({ projectId: 'demo-propig-local' }, 'account-deletion-other-device-browser');
const auth = getAuth(app);
const db = getFirestore(app, 'pppp');

async function syntheticUser(label) {
  const email = `${label}-${randomUUID().slice(0, 8)}@example.test`;
  const password = 'Synthetic-' + randomUUID().slice(0, 12);
  const { uid } = await auth.createUser({ email, password });
  await db.collection('users').doc(uid).set({ email, role: 'user' });
  await db.collection('users').doc(uid).collection('stickyNotes').doc('n1').set({ content: 'synthetic memo' });
  return { uid, email, password };
}

/** Profile A: the deletion runs on another device (the account deletion function, as its screen calls it). */
async function deleteElsewhere(user, scope) {
  const signIn = await fetch(`http://127.0.0.1:${ports.auth}/identitytoolkit.googleapis.com/v1/accounts:signInWithPassword?key=demo-key`, {
    method: 'POST', headers: { 'content-type': 'application/json' }, body: JSON.stringify({ email: user.email, password: user.password, returnSecureToken: true }),
  }).then(response => response.json());
  const requestId = randomUUID().replaceAll('-', '');
  for (let attempt = 0; attempt < 30; attempt += 1) {
    const answer = await fetch(`http://127.0.0.1:${ports.functions}/demo-propig-local/asia-northeast3/accountDeletion`, {
      method: 'POST', headers: { 'content-type': 'application/json', authorization: `Bearer ${signIn.idToken}` },
      body: JSON.stringify({ data: { op: 'start', scope, requestId, confirmation: '삭제', expectedUid: user.uid } }),
    }).then(response => response.json());
    if (answer.result?.status === 'completed') return;
    assert.ok(['running', 'waiting'].includes(answer.result?.status), JSON.stringify(answer));
    await new Promise(resolve => setTimeout(resolve, 1000));
  }
  throw new Error('deletion did not finish');
}

const browser = await chromium.launch({ executablePath: chromePath, headless: true });

/** A separate browser profile (its own storage, IndexedDB and session). */
async function profile(width, height) {
  const context = await browser.newContext({ viewport: { width, height }, locale: 'ko-KR', serviceWorkers: 'block' });
  await context.route('**/*', route => {
    const raw = route.request().url();
    if (raw.startsWith('data:') || raw.startsWith('blob:')) return route.fallback();
    const url = new URL(raw);
    return allowedHostPorts.has(hostPort(url)) && /^https?:$/.test(url.protocol) ? route.fallback() : route.abort('blockedbyclient');
  });
  await context.routeWebSocket(/.*/, socket => {
    const url = new URL(socket.url());
    if (allowedHostPorts.has(hostPort(url))) socket.connectToServer(); else socket.close();
  });
  await context.addInitScript(map => {
    const swap = value => { let text = String(value); for (const [from, to] of Object.entries(map)) text = text.split(from).join(to); return text; };
    const open = XMLHttpRequest.prototype.open;
    XMLHttpRequest.prototype.open = function (method, url, ...rest) { return open.call(this, method, swap(url), ...rest); };
    const nativeFetch = window.fetch;
    window.fetch = (input, init) => {
      if (input instanceof Request) {
        const bodyless = input.method === 'GET' || input.method === 'HEAD';
        return (bodyless ? Promise.resolve(undefined) : input.arrayBuffer()).then(body => nativeFetch(swap(input.url), {
          method: input.method, headers: input.headers, body, credentials: input.credentials, signal: input.signal, ...init }));
      }
      return nativeFetch(swap(input), init);
    };
  }, swaps);
  const page = await context.newPage();
  const errors = [];
  page.on('pageerror', error => errors.push(error.message));
  if (process.env.QA_DEBUG) {
    page.on('console', message => console.log('[page]', message.type(), message.text().slice(0, 300)));
    page.on('request', request => { if (/securetoken|accounts:lookup/.test(request.url())) console.log('[req]', request.url().slice(0, 120)); });
  }
  return { context, page, errors };
}

async function open(page) {
  const response = await page.goto(`${baseUrl}/propig/account-deletion`, { waitUntil: 'domcontentloaded', timeout: 180_000 });
  assert.equal(response?.status(), 200);
  await page.locator('#deletion-title').waitFor({ timeout: 120_000 });
  // The SDK's emulator-only banner sits over the bottom of the page, where the notices are.
  await page.addStyleTag({ content: '.firebase-emulator-warning { display: none !important; }' });
}

async function signIn(page, user) {
  await page.locator('#content-area').getByRole('button', { name: '로그인', exact: true }).click();
  await page.locator('#email').fill(user.email);
  await page.locator('#password').fill(user.password);
  await page.locator('form.auth-form button[type="submit"]').click();
  await page.locator('form.auth-form').waitFor({ state: 'detached', timeout: 60_000 }).catch(() => undefined);
  const close = page.getByRole('button', { name: '닫기' });
  if (await close.isVisible().catch(() => false)) await close.click({ timeout: 5000 }).catch(() => undefined);
  await open(page);
  await page.getByRole('group', { name: '삭제 방식' }).waitFor({ timeout: 60_000 });
}

async function audit(page, label) {
  const overflow = await page.evaluate(() => document.documentElement.scrollWidth - window.innerWidth);
  assert.ok(overflow <= 1, `${label}: page scrolls horizontally by ${overflow}px`);
  const card = page.locator('[aria-labelledby="deleted-account-title"], [role="status"]').first();
  const box = await card.boundingBox();
  const viewport = page.viewportSize();
  assert.ok(box && box.x >= 0 && box.x + box.width <= viewport.width + 1, `${label}: the card fits the screen`);
  await page.addScriptTag({ content: axeSource });
  const axe = await page.evaluate(async () => {
    const dock = [...document.querySelectorAll('[data-geuttun-theme]')].find(node => node.querySelector('section'));
    const result = await window.axe.run(dock, { runOnly: { type: 'tag', values: ['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa'] } });
    return result.violations.map(item => ({ id: item.id, nodes: item.nodes.slice(0, 3).map(node => node.target.join(' ')) }));
  });
  assert.deepEqual(axe, [], `${label}: axe violations ${JSON.stringify(axe)}`);
  await page.screenshot({ path: path.join(out, `${label}.png`) });
}

const enc = encodeURIComponent;
const copiesOf = uid => [`sticky_notes:v1:${uid}`, `geuttun-todo:v1:${enc(uid)}:tasks`, `propig:storyboard-planning-presets:v1:${enc(uid)}`];
const present = (page, keys) => page.evaluate(list => list.filter(key => localStorage.getItem(key) !== null), keys);

/** In the page: writes [database, store, key, value] records, creating the database (version 1) as the app does. */
async function putRecords(records) {
  for (const [database, store, key, value] of records) {
    await new Promise((resolve, reject) => {
      const request = indexedDB.open(database, 1);
      request.onupgradeneeded = () => { if (!request.result.objectStoreNames.contains(store)) request.result.createObjectStore(store); };
      request.onerror = () => reject(request.error);
      request.onsuccess = () => {
        const tx = request.result.transaction(store, 'readwrite');
        tx.objectStore(store).put(value, key);
        tx.oncomplete = () => { request.result.close(); resolve(); };
        tx.onerror = () => reject(tx.error);
      };
    });
  }
}

/** In the page: the sorted keys of each [database, store] (empty when it does not exist). */
async function listRecords(stores) {
  const lists = [];
  for (const [database, store] of stores) {
    lists.push(await new Promise(resolve => {
      const request = indexedDB.open(database);
      request.onupgradeneeded = () => request.transaction?.abort();
      request.onerror = () => resolve([]);
      request.onsuccess = () => {
        if (!request.result.objectStoreNames.contains(store)) { request.result.close(); resolve([]); return; }
        const keys = request.result.transaction(store).objectStore(store).getAllKeys();
        keys.onsuccess = () => { request.result.close(); resolve(keys.result.map(String).sort()); };
      };
    }));
  }
  return lists;
}

try {
  for (const [width, height] of [[1440, 900], [390, 844]]) {
    const owner = await syntheticUser(`other-whole-${width}`);
    const bystander = 'sticky_notes:v1:someone-else';
    const { context, page, errors } = await profile(width, height);
    await open(page);
    await signIn(page, owner);
    await page.evaluate(keys => { for (const key of keys) localStorage.setItem(key, 'synthetic'); }, [...copiesOf(owner.uid), bystander]);

    await deleteElsewhere(owner, 'account');
    await open(page); // profile B starts again: the SDK drops the deleted session, the app asks Auth why

    const question = page.getByRole('region', { name: '삭제된 계정의 데이터가 이 브라우저에 남아 있습니다' });
    await question.waitFor({ timeout: 60_000 }).catch(async (error) => {
      await page.screenshot({ path: path.join(out, `missing-question-${width}.png`), fullPage: true });
      console.error('storage', JSON.stringify(await page.evaluate(() => Object.keys(localStorage))));
      throw error;
    });
    assert.ok(await question.getByText(owner.email).isVisible(), 'names the account');
    assert.ok(await question.getByText('지우는 것').isVisible() && await question.getByText('남는 것').isVisible());
    await page.locator('#content-area').getByRole('button', { name: '로그인', exact: true }).waitFor({ timeout: 30_000 });
    assert.deepEqual((await present(page, copiesOf(owner.uid))).length, 3, 'nothing removed before the answer');
    await audit(page, `question-${width}`);

    if (width === 1440) {
      await question.getByRole('button', { name: '남겨 두기' }).click();
      await question.waitFor({ state: 'detached', timeout: 10_000 });
      await open(page);
      await page.waitForTimeout(4000);
      assert.equal(await page.getByRole('region', { name: /삭제된 계정의 데이터/ }).count(), 0, '[남겨 두기]: not asked again at the next start');
      assert.equal((await present(page, copiesOf(owner.uid))).length, 3, 'kept');
    } else {
      await question.getByRole('button', { name: '이 브라우저에서 지우기' }).click();
      await page.getByText('삭제된 계정의 데이터를 이 브라우저에서 지웠습니다.').waitFor({ timeout: 30_000 });
      await audit(page, `cleared-${width}`);
      assert.deepEqual(await present(page, [...copiesOf(owner.uid), bystander]), [bystander], "only the deleted account's copies went");
      await open(page);
      await page.waitForTimeout(4000);
      assert.equal(await page.getByRole('region', { name: /삭제된 계정의 데이터/ }).count(), 0, 'answered: not asked again');
    }
    assert.deepEqual(errors, []);
    await context.close();
  }
  console.log('PASS whole account deleted elsewhere: profile B finds it at its next start, signs out, asks once (1440px and 390px, axe clean); [남겨 두기] keeps and does not ask again; [지우기] removes only that account');

  // Codex recheck of 7996509 (item 3): a browser that keeps the deleted account only in IndexedDB (todo journal and
  // market connection, no localStorage key) still asks, keeps asking after a reload, and clears both on [지우기].
  const idbOnly = await syntheticUser('other-idb-only');
  {
    const { context, page, errors } = await profile(1440, 900);
    await open(page);
    await signIn(page, idbOnly);
    await page.evaluate(uid => {
      for (const key of Object.keys(localStorage)) if (key.includes(uid) || key.includes(encodeURIComponent(uid))) localStorage.removeItem(key);
    }, idbOnly.uid);
    await page.evaluate(putRecords, [
      ['geuttun-desktop-todos', 'owners', `account:${idbOnly.uid}`, { version: 1, pending: [{ sequence: 1 }], conflicts: [] }],
      ['geuttun-market', 'connections', `user:${idbOnly.uid}`, { pending: 'synthetic' }],
      ['geuttun-market', 'connections', 'user:someone-else', { pending: 'synthetic' }],
    ]);

    await deleteElsewhere(idbOnly, 'account');
    await open(page);
    const question = page.getByRole('region', { name: '삭제된 계정의 데이터가 이 브라우저에 남아 있습니다' });
    await question.waitFor({ timeout: 60_000 });
    await open(page); // not answered: asked again at the next start
    await question.waitFor({ timeout: 60_000 });
    await question.getByRole('button', { name: '이 브라우저에서 지우기' }).click();
    await page.getByText('삭제된 계정의 데이터를 이 브라우저에서 지웠습니다.').waitFor({ timeout: 30_000 });
    assert.deepEqual(await page.evaluate(listRecords, [['geuttun-desktop-todos', 'owners'], ['geuttun-market', 'connections']]),
      [[], ['user:someone-else']], 'only the deleted account\'s records went');
    assert.deepEqual(errors, []);
    await context.close();
  }
  console.log('PASS IndexedDB only: a deleted account kept only in IndexedDB is asked about, again after a reload, and cleared on agreement');

  // 그뚠 only, something only this browser has: held (never shown or uploaded) and asked about with scope 그뚠.
  const owner = await syntheticUser('other-geuttun');
  const other = await syntheticUser('other-geuttun-bystander');
  {
    const { context, page, errors } = await profile(1440, 900);
    await open(page);
    await signIn(page, owner);
    const keep = [`propig:storyboard-planning-presets:v1:${enc(owner.uid)}`, ...copiesOf(other.uid).slice(0, 2), `propig:doodle-pad:${owner.uid}:v1`];
    const draft = `geuttun-memo-draft:v1:${enc(owner.uid)}:m1`;
    const cache = `geuttun-todo:v1:${enc(owner.uid)}:tasks`;
    await page.waitForTimeout(3000); // the start check (no reset yet) has run
    await page.evaluate(keys => { for (const key of keys) localStorage.setItem(key, 'synthetic'); }, [draft, cache, ...keep]);
    await page.evaluate(putRecords, [['geuttun-market', 'connections', `user:${owner.uid}`, { pending: 'synthetic' }]]);

    await deleteElsewhere(owner, 'geuttun');
    await open(page);

    const question = page.getByRole('region', { name: '그뚠 데이터를 지우기 전의 기록이 이 브라우저에 남아 있습니다' });
    await question.waitFor({ timeout: 60_000 });
    await audit(page, 'geuttun-held-1440');
    assert.deepEqual(await present(page, [draft, cache]), [], 'out of every screen: the draft is held, the server copy replaced');
    const held = await page.evaluate(uid => Object.entries(localStorage).filter(([key]) => key.startsWith('geuttun-held:')).map(([, raw]) => { try { return JSON.parse(raw); } catch { return null; } }).filter((entry) => entry && entry.uid === uid).map((entry) => entry.key), owner.uid);
    // The app's own memo store of this account (written after sign-in) is held too.
    assert.ok(held.includes(draft), `the draft is held, not deleted: ${JSON.stringify(held)}`);
    // Held as a v2 record that names its owner in fields (never in the key): the original is gone, one held copy is there.
    const marketKeys = (await page.evaluate(listRecords, [['geuttun-market', 'connections']]))[0];
    assert.ok(!marketKeys.includes(`user:${owner.uid}`) && marketKeys.filter(key => key.startsWith('held:v2:')).length === 1,
      `the market key is held: ${JSON.stringify(marketKeys)}`);
    assert.deepEqual((await present(page, keep)).sort(), [...keep].sort(), 'another product, another account and the doodle pad stay');
    assert.ok(await page.locator('.auth-profile-btn').isVisible(), 'still signed in');

    await question.getByRole('button', { name: '남겨 두기' }).click();
    await question.waitFor({ state: 'detached', timeout: 10_000 });
    await open(page);
    await page.waitForTimeout(4000);
    assert.equal(await page.getByRole('region', { name: /그뚠 데이터를 지우기 전의 기록/ }).count(), 0, '[남겨 두기]: not asked again at the next start');
    assert.equal(await page.evaluate(uid => Object.entries(localStorage).filter(([key]) => key.startsWith('geuttun-held:')).map(([, raw]) => { try { return JSON.parse(raw); } catch { return null; } }).filter((entry) => entry && entry.uid === uid).length, owner.uid), held.length, 'kept');
    assert.ok(await auth.getUser(owner.uid), 'account kept');
    assert.deepEqual(errors, []);
    await context.close();
  }
  console.log('PASS 그뚠 only, held: the server copy is replaced, the draft and market key are held and asked about (scope 그뚠, axe clean); [남겨 두기] keeps them and does not ask again; still signed in');

  // 그뚠 only, nothing only this browser has: server copies are replaced and that is said once (no question).
  const cachesOnly = await syntheticUser('other-geuttun-caches');
  await db.collection('users').doc(cachesOnly.uid).collection('stickyNotes').doc('n1').delete(); // no memos: an empty memo store is a cache
  {
    const { context, page, errors } = await profile(390, 844);
    await open(page);
    await signIn(page, cachesOnly);
    const caches = [`geuttun-todo:v1:${enc(cachesOnly.uid)}:tasks`, `propig:calculator:${cachesOnly.uid}:v1`];
    await page.waitForTimeout(3000);
    // Server copies only: the to-do cache and a calculator copy the account confirmed.
    await page.evaluate(([todo, calculator]) => {
      localStorage.setItem(todo, 'synthetic');
      localStorage.setItem(calculator, JSON.stringify({ expression: '1+1', geuttunConfirmed: true }));
    }, caches);

    await deleteElsewhere(cachesOnly, 'geuttun');
    // No reload: the open page's live marker subscription finds the reset (geuttunWriteGuard, deviceAccountWatch).

    const notice = page.getByRole('status').filter({ hasText: '그뚠 사본 새로 고침' });
    await notice.waitFor({ timeout: 60_000 }).catch(async (error) => {
      console.error('storage', JSON.stringify(await page.evaluate(() => Object.keys(localStorage))));
      console.error('cards', JSON.stringify(await page.locator('[data-geuttun-theme] section').allInnerTexts()));
      throw error;
    });
    await audit(page, 'geuttun-caches-390');
    assert.deepEqual(await present(page, caches), [], 'server copies replaced');
    assert.equal(await page.getByRole('region', { name: /그뚠 데이터를 지우기 전의 기록/ }).count(), 0, 'nothing held: no question');
    await notice.getByRole('button', { name: '닫기' }).click();
    await open(page);
    await page.waitForTimeout(4000);
    assert.equal(await page.getByRole('status').filter({ hasText: '그뚠 사본 새로 고침' }).count(), 0, 'said once');
    assert.deepEqual(errors, []);
    await context.close();
  }
  console.log('PASS 그뚠 only, caches only: server copies are replaced without asking and that is said once (390px, axe clean)');

  // Codex recheck of cfe87bc (item 2): two tabs of one browser. Tab 2 has the calculator open with the account's records;
  // the reset happens elsewhere and tab 1 applies it first. Tab 2's next (delayed) save must not write the deleted
  // records back, and its offline-only copy is held, not dropped.
  const calc = await syntheticUser('other-calculator');
  await db.collection('users').doc(calc.uid).collection('propigCalculator').doc('workspace')
    .set({ version: 1, expression: '12+30', savedRecords: [] });
  {
    const { context, page, errors } = await profile(1440, 900);
    await open(page);
    await signIn(page, calc);
    const tab2 = await context.newPage();
    tab2.on('pageerror', error => errors.push(error.message));
    await tab2.goto(`${baseUrl}/propig/calculator`, { waitUntil: 'domcontentloaded', timeout: 180_000 });
    const expression = tab2.getByLabel('계산식');
    await expression.waitFor({ timeout: 120_000 });
    await tab2.waitForFunction(() => document.querySelector('[aria-label="계산식"]')?.value === '12+30', null, { timeout: 60_000 });
    // A third tab with the calculator open too (Codex recheck of 16732e9, item 2: two stale tabs, two different copies).
    const tab3 = await context.newPage();
    tab3.on('pageerror', error => errors.push(error.message));
    await tab3.goto(`${baseUrl}/propig/calculator`, { waitUntil: 'domcontentloaded', timeout: 180_000 });
    await tab3.waitForFunction(() => document.querySelector('[aria-label="계산식"]')?.value === '12+30', null, { timeout: 120_000 });
    // An offline calculation this browser never confirmed to the account.
    await tab2.evaluate(uid => localStorage.setItem(`propig:calculator:${uid}:v1`, JSON.stringify({ expression: 'OFFLINE-ONLY', geuttunConfirmed: false })), calc.uid);

    await deleteElsewhere(calc, 'geuttun');
    await open(page); // tab 1 starts again and applies the reset
    await page.waitForFunction(uid => localStorage.getItem(`geuttun-reset-seen:v1:${encodeURIComponent(uid)}`) !== null, calc.uid, { timeout: 60_000 });
    const held = await page.evaluate(uid => Object.entries(localStorage).filter(([key]) => key.startsWith('geuttun-held:')).map(([, raw]) => { try { return JSON.parse(raw); } catch { return null; } }).filter((entry) => entry && entry.uid === uid)
      .filter((entry) => entry.key.startsWith('propig:calculator:')).map((entry) => entry.value), calc.uid);
    assert.ok(held.some(value => value.includes('OFFLINE-ONLY')), `the unconfirmed calculator copy is held: ${JSON.stringify(held)}`);

    // Tab 2 still shows the old records and edits them: the save is refused, nothing reaches the account.
    await expression.fill('12+30+1');
    await tab3.getByLabel('계산식').fill('12+30+2');
    await tab2.waitForTimeout(5_000);
    // Both stale tabs' copies are held side by side; neither overwrote the other.
    const staleCopies = await page.evaluate(uid => Object.entries(localStorage).filter(([key]) => key.startsWith('geuttun-held:')).map(([, raw]) => { try { return JSON.parse(raw); } catch { return null; } }).filter((entry) => entry && entry.uid === uid)
      .filter((entry) => entry.key.startsWith('propig:calculator:')).map((entry) => entry.value), calc.uid);
    assert.ok(staleCopies.some(value => value.includes('12+30+1')) && staleCopies.some(value => value.includes('12+30+2')),
      `both stale tabs' copies are held: ${JSON.stringify(staleCopies)}`);
    const doc = await db.collection('users').doc(calc.uid).collection('propigCalculator').doc('workspace').get();
    assert.equal(doc.exists, false, `the deleted calculator records stay deleted: ${JSON.stringify(doc.data())}`);
    assert.ok(await tab2.getByText('새로 고침', { exact: false }).first().isVisible().catch(() => false)
      || await tab2.getByText('저장하지 않았습니다', { exact: false }).first().isVisible().catch(() => false), 'tab 2 says it must be refreshed');
    assert.deepEqual(errors, []);
    await context.close();
  }
  console.log('PASS 그뚠 only, open tabs: calculator tabs opened before the reset cannot write the deleted records back (refused before and inside the transaction); the unconfirmed offline copy and the different copies of both stale tabs are held, none overwritten');
} finally {
  await browser.close();
}
