#!/usr/bin/env node
// Two Chromium profiles of the same account (two browsers; docs/account-deletion-device-contract.md, web row):
// profile B is signed in and keeps copies, the account is deleted elsewhere (profile A's request), then B opens the
// app again. Whole account: B is signed out, asks once (1440px and 390px, axe WCAG 2.1 A/AA), [남겨 두기] keeps the
// copies and is not asked again on the next start, the agreed clearing removes only that account's copies.
// 그뚠 only: B stays signed in and its old 그뚠 copies are gone at start, with a notice.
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

  // Two profiles signed in as the same account; the second keeps the account while the first is deleted? No: the same
  // account in both. Profile C is a different account in the same browser profile as B: its copies stay.
  const owner = await syntheticUser('other-geuttun');
  const other = await syntheticUser('other-geuttun-bystander');
  {
    const { context, page, errors } = await profile(1440, 900);
    await open(page);
    await signIn(page, owner);
    const keep = [`propig:storyboard-planning-presets:v1:${enc(owner.uid)}`, ...copiesOf(other.uid).slice(0, 2)];
    const old = copiesOf(owner.uid).slice(0, 2);
    await page.waitForTimeout(3000); // the start check (no reset yet) has run
    await page.evaluate(keys => { for (const key of keys) localStorage.setItem(key, 'synthetic'); }, [...old, ...keep]);

    await deleteElsewhere(owner, 'geuttun');
    await open(page);

    const notice = page.getByRole('status').filter({ hasText: '그뚠 사본 지움' });
    await notice.waitFor({ timeout: 60_000 });
    await audit(page, 'geuttun-reset-1440');
    assert.deepEqual(await present(page, old), [], 'the old 그뚠 copies are gone');
    assert.deepEqual((await present(page, keep)).sort(), [...keep].sort(), 'another product and another account stay');
    assert.ok(await page.locator('.auth-profile-btn').isVisible(), 'still signed in');
    await notice.getByRole('button', { name: '닫기' }).click();
    await open(page);
    await page.waitForTimeout(4000);
    assert.equal(await page.getByRole('status').filter({ hasText: '그뚠 사본 지움' }).count(), 0, 'said once');
    assert.ok(await auth.getUser(owner.uid), 'account kept');
    assert.deepEqual(errors, []);
    await context.close();
  }
  console.log('PASS 그뚠 only deleted elsewhere: profile B stays signed in, drops its old 그뚠 copies at the next start and says so once; other products and accounts stay');
} finally {
  await browser.close();
}
