#!/usr/bin/env node
// Account deletion screen (/propig/account-deletion) in Chromium at 1440px and 390px with axe WCAG 2.1 A/AA:
// signed out (Play "delete outside the app" link), signed in (form for both scopes), and two deletions through
// the screen with synthetic emulator users (그뚠 only at 1440px, whole account at 390px).
//
// Runs inside scripts/run-account-deletion-emulator.mjs with ACCOUNT_DELETION_PROJECT=demo-propig-local, against a
// dev server started with NEXT_PUBLIC_PROPIG_LOCAL_EMULATORS=true:
//   GEUTTUN_QA_BASE_URL=http://127.0.0.1:<port> GEUTTUN_QA_OUT=<folder> \
//     ACCOUNT_DELETION_PROJECT=demo-propig-local node scripts/run-account-deletion-emulator.mjs scripts/verify-account-deletion-browser.mjs
// The dev build talks to the default local emulator ports (src/firebase/browserDefaults.ts); this check rewrites
// them to the isolated emulators and aborts every other request, so nothing reaches a real Firebase project.
import assert from 'node:assert/strict';
import { createHash, randomUUID } from 'node:crypto';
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
const out = process.env.GEUTTUN_QA_OUT ?? 'qa-output/account-deletion';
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
const app = initializeApp({ projectId: 'demo-propig-local' }, 'account-deletion-browser');
const auth = getAuth(app);
const db = getFirestore(app, 'pppp');

/** Starts a whole-account request outside the browser and stops it at the storage stage (emulator fault switch). */
async function pendingDeletion(user) {
  const signIn = await fetch(`http://127.0.0.1:${ports.auth}/identitytoolkit.googleapis.com/v1/accounts:signInWithPassword?key=demo-key`, {
    method: 'POST', headers: { 'content-type': 'application/json' }, body: JSON.stringify({ email: user.email, password: user.password, returnSecureToken: true }),
  }).then(response => response.json());
  const uidHash = createHash('sha256').update('propig-account-deletion:v1\0' + user.uid).digest('hex');
  await db.collection('accountDeletionTestFaults').doc(uidHash).set({ stage: 'storage' });
  const started = await fetch(`http://127.0.0.1:${ports.functions}/demo-propig-local/asia-northeast3/accountDeletion`, {
    method: 'POST', headers: { 'content-type': 'application/json', authorization: `Bearer ${signIn.idToken}` },
    body: JSON.stringify({ data: { op: 'start', scope: 'account', requestId: randomUUID().replaceAll('-', ''), confirmation: '삭제', expectedUid: user.uid } }),
  }).then(response => response.json());
  assert.equal(started.result?.status, 'failed', JSON.stringify(started));
  await db.collection('accountDeletionTestFaults').doc(uidHash).delete();
}

async function syntheticUser(label) {
  const email = `${label}-${randomUUID().slice(0, 8)}@example.test`;
  const password = 'Synthetic-' + randomUUID().slice(0, 12);
  const { uid } = await auth.createUser({ email, password });
  const user = db.collection('users').doc(uid);
  await Promise.all([
    user.set({ email, role: 'user' }),
    user.collection('stickyNotes').doc('n1').set({ content: 'synthetic memo' }),
    user.collection('habitTracker').doc('workspace').set({ userId: uid, habits: [] }),
    user.collection('storyboards').doc('s1').set({ title: 'synthetic storyboard' }),
  ]);
  return { uid, email, password };
}

const browser = await chromium.launch({ executablePath: chromePath, headless: true });
const results = [];

async function newPage(width, height) {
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
  return { context, page, errors };
}

async function audit(page, label) {
  const overflow = await page.evaluate(() => document.documentElement.scrollWidth - window.innerWidth);
  assert.ok(overflow <= 1, `${label}: page scrolls horizontally by ${overflow}px`);
  // Text cut off inside a box (the page itself scrolls in #content-area, so check every element's right edge).
  const clipped = await page.evaluate(() => {
    const limit = document.querySelector('[data-geuttun-theme] article').getBoundingClientRect().right + 1;
    return [...document.querySelectorAll('[data-geuttun-theme] article *')]
      .filter(node => !node.closest('[role="region"]') && node.getBoundingClientRect().right > limit)
      .slice(0, 5).map(node => node.tagName + ':' + (node.textContent || '').trim().slice(0, 30));
  });
  assert.deepEqual(clipped, [], `${label}: content wider than the page`);
  await page.addScriptTag({ content: axeSource });
  const axe = await page.evaluate(async () => {
    const result = await window.axe.run(document.querySelector('[data-geuttun-theme]'), {
      runOnly: { type: 'tag', values: ['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa'] },
    });
    return result.violations.map(item => ({ id: item.id, impact: item.impact, nodes: item.nodes.slice(0, 3).map(node => node.target.join(' ')) }));
  });
  assert.deepEqual(axe, [], `${label}: axe violations ${JSON.stringify(axe)}`);
  await page.screenshot({ path: path.join(out, `${label}.png`), fullPage: true });
  results.push({ label, overflow, axe: 0 });
}

async function open(page) {
  const response = await page.goto(`${baseUrl}/propig/account-deletion`, { waitUntil: 'domcontentloaded', timeout: 180_000 });
  assert.equal(response?.status(), 200);
  await page.locator('#deletion-title').waitFor({ timeout: 120_000 });
}

async function signIn(page, user) {
  // The page's own button (the header's icon button is hidden at 390px).
  await page.locator('#content-area').getByRole('button', { name: '로그인', exact: true }).click();
  await page.locator('#email').fill(user.email);
  await page.locator('#password').fill(user.password);
  await page.locator('form.auth-form button[type="submit"]').click();
  await page.locator('form.auth-form').waitFor({ state: 'detached', timeout: 60_000 }).catch(() => undefined);
  const close = page.getByRole('button', { name: '닫기' });
  // The site picker may stay open after a sign-in; the reload below leaves it either way.
  if (await close.isVisible().catch(() => false)) await close.click({ timeout: 5000 }).catch(() => undefined);
  await open(page);
  await page.getByRole('group', { name: '삭제 방식' }).waitFor({ timeout: 60_000 });
}

try {
  for (const [width, height] of [[1440, 900], [390, 844]]) {
    const { context, page, errors } = await newPage(width, height);
    await open(page);
    await page.getByRole('heading', { name: '삭제 방식과 범위' }).waitFor({ timeout: 60_000 });
    for (const text of ['그뚠 데이터만 지우기', '계정 전체 삭제', '익명화해서 남는 것', '1년 뒤 자동 삭제', '5년 뒤 자동 삭제', '3년 뒤 자동 삭제', '모든 ProPig 사이트에 미치는 영향']) {
      assert.ok(await page.getByText(text).first().isVisible(), `${width}px signed out shows ${text}`);
    }
    assert.ok(await page.locator('#content-area').getByRole('button', { name: '로그인', exact: true }).isVisible());
    await audit(page, `signed-out-${width}`);
    assert.deepEqual(errors, [], `${width}px page errors`);
    await context.close();
  }
  console.log('PASS signed out at 1440px and 390px: both scopes, retention 1/3/5 years, login prompt, no overflow, axe clean');

  // 그뚠 only, 1440px
  const geuttun = await syntheticUser('browser-geuttun');
  {
    const { context, page, errors } = await newPage(1440, 900);
    await open(page);
    await signIn(page, geuttun);
    await audit(page, 'signed-in-geuttun-1440');
    await page.getByLabel('계정 전체 삭제').check();
    assert.ok(await page.getByText('모든 ProPig 사이트에 미치는 영향').isVisible());
    await audit(page, 'signed-in-account-1440');
    await page.getByLabel('그뚠 데이터만 지우기').check();
    // Local copies: this account's 그뚠 keys and market record, plus things the cleanup must leave alone.
    const enc = encodeURIComponent;
    const mine = [`propig:installed-apps:v1:user:${enc(geuttun.uid)}`, `sticky_notes:v1:${geuttun.uid}`, `geuttun-todo:v1:${enc(geuttun.uid)}:tasks`];
    const keep = ['propig:semi-auto-emoticon-studio:v1', 'propig:emoticon-projects:v1', 'propig-career-application-draft-v2',
      `propig:storyboard-planning-presets:v1:${enc(geuttun.uid)}`, 'sticky_notes:v1:someone-else', 'propig.pc-widgets.weather.station.v1'];
    await page.evaluate(async ({ keys, uid }) => {
      for (const key of keys) localStorage.setItem(key, 'synthetic');
      await new Promise((resolve, reject) => {
        const request = indexedDB.open('geuttun-market', 1);
        request.onupgradeneeded = () => { if (!request.result.objectStoreNames.contains('connections')) request.result.createObjectStore('connections'); };
        request.onerror = () => reject(request.error);
        request.onsuccess = () => {
          const tx = request.result.transaction('connections', 'readwrite');
          tx.objectStore('connections').put('synthetic', 'user:' + uid);
          tx.objectStore('connections').put('synthetic', 'user:someone-else');
          tx.oncomplete = () => { request.result.close(); resolve(); };
        };
      });
    }, { keys: [...mine, ...keep], uid: geuttun.uid });
    const submit = page.getByRole('button', { name: '그뚠 데이터 지우기' });
    assert.ok(await submit.isDisabled(), 'disabled until the confirmation is typed');
    await page.getByLabel(/의 비밀번호$/).fill(geuttun.password);
    await page.getByLabel(/확인을 위해/).fill('삭제');
    await submit.click();
    await page.getByRole('heading', { name: '그뚠 데이터를 지웠습니다' }).waitFor({ timeout: 120_000 });
    await audit(page, 'done-geuttun-1440');
    await page.getByRole('button', { name: '이 기기에서 지우기' }).click();
    await page.getByText('이 기기의 데이터를 지웠습니다.').waitFor({ timeout: 30_000 });
    const left = await page.evaluate(async ({ keys }) => {
      const present = keys.filter(key => localStorage.getItem(key) !== null);
      const records = await new Promise(resolve => {
        const request = indexedDB.open('geuttun-market');
        request.onsuccess = () => {
          const get = request.result.transaction('connections').objectStore('connections').getAllKeys();
          get.onsuccess = () => { request.result.close(); resolve(get.result); };
        };
      });
      return { present, records };
    }, { keys: [...mine, ...keep] });
    assert.deepEqual(left.present.sort(), [...keep].sort(), 'only this account\'s 그뚠 keys are removed');
    assert.deepEqual(left.records, ['user:someone-else'], 'only this account\'s market record is removed');
    const user = db.collection('users').doc(geuttun.uid);
    assert.equal((await user.collection('stickyNotes').count().get()).data().count, 0);
    assert.equal((await user.collection('habitTracker').count().get()).data().count, 0);
    assert.equal((await user.collection('storyboards').count().get()).data().count, 1, 'other site data kept');
    assert.ok(await auth.getUser(geuttun.uid), 'account kept');
    assert.deepEqual(errors, []);
    await context.close();
  }
  console.log('PASS 그뚠 only at 1440px: signed-in form for both scopes axe clean, re-auth with password + typed confirmation, completed, local cleanup removed only this account\'s 그뚠 keys and record (emoticon, storyboard, career drafts and other accounts kept), server data checked');

  // Account switch, 1440px: an open request of account A is never shown to or continued by account B.
  const first = await syntheticUser('browser-switch-a');
  const second = await syntheticUser('browser-switch-b');
  await pendingDeletion(first);
  {
    const { context, page, errors } = await newPage(1440, 900);
    await open(page);
    await signIn(page, first);
    await page.getByRole('button', { name: '이어서 진행' }).waitFor({ timeout: 60_000 });
    await page.locator('.auth-profile-btn').click();
    await page.getByRole('menuitem', { name: '로그아웃' }).click();
    await page.locator('#content-area').getByRole('button', { name: '로그인', exact: true }).waitFor({ timeout: 60_000 });
    await signIn(page, second);
    await page.waitForTimeout(3000); // the status call for the new account has answered
    assert.equal(await page.getByRole('button', { name: '이어서 진행' }).count(), 0, 'B never sees A\'s request');
    assert.ok(await auth.getUser(second.uid), 'B untouched');
    assert.equal((await db.collection('users').doc(second.uid).collection('stickyNotes').count().get()).data().count, 1);
    assert.deepEqual(errors, []);
    await context.close();
  }
  console.log('PASS account switch at 1440px: after signing out of A and into B the open request of A is gone from the screen and B is untouched');

  // Two tabs, 1440px: tab 1 finishes a whole-account deletion of C; before its device cleanup runs, tab 2 signs in D.
  // Tab 1 drops the finished state bound to C, never signs D out and never clears D's copies.
  const tabsDeleted = await syntheticUser('browser-tabs-c');
  const tabsNext = await syntheticUser('browser-tabs-d');
  {
    const { context, page, errors } = await newPage(1440, 900);
    await open(page);
    await signIn(page, tabsDeleted);
    const enc = encodeURIComponent;
    const keysOf = owner => [`sticky_notes:v1:${owner}`, `geuttun-todo:v1:${enc(owner)}:tasks`, `propig:storyboard-planning-presets:v1:${enc(owner)}`];
    await page.evaluate(keys => { for (const key of keys) localStorage.setItem(key, 'synthetic'); }, [...keysOf(tabsDeleted.uid), ...keysOf(tabsNext.uid)]);
    await page.getByLabel('계정 전체 삭제').check();
    await page.getByLabel(/의 비밀번호$/).fill(tabsDeleted.password);
    await page.getByLabel(/확인을 위해/).fill('삭제');
    await page.getByRole('button', { name: '계정 전체 삭제' }).click();
    await page.getByRole('heading', { name: '계정을 삭제했습니다' }).waitFor({ timeout: 120_000 });
    const second = await context.newPage();
    second.on('pageerror', error => errors.push(error.message));
    await open(second);
    if (await second.locator('.auth-profile-btn').isVisible().catch(() => false)) {
      await second.locator('.auth-profile-btn').click();
      await second.getByRole('menuitem', { name: '로그아웃' }).click();
    }
    await second.locator('#content-area').getByRole('button', { name: '로그인', exact: true }).waitFor({ timeout: 60_000 });
    await signIn(second, tabsNext);
    // Tab 1 learns about D through the shared session and drops what was bound to C.
    await page.getByText('로그인한 계정이 바뀌어 진행 상태를 지웠습니다.', { exact: false }).waitFor({ timeout: 60_000 });
    assert.equal(await page.getByRole('button', { name: '이 기기에서 지우기' }).count(), 0, 'no cleanup offered for C under D');
    assert.equal(await page.getByRole('button', { name: '이어서 진행' }).count(), 0, 'no request of C offered to D');
    await page.waitForTimeout(2000);
    await open(second);
    await second.getByRole('group', { name: '삭제 방식' }).waitFor({ timeout: 60_000 });
    const signedIn = await second.locator('.auth-profile-btn').waitFor({ timeout: 30_000 }).then(() => true, () => false);
    if (!signedIn) await second.screenshot({ path: path.join(out, 'two-tabs-signed-out.png'), fullPage: true });
    assert.ok(signedIn, 'D is still signed in');
    assert.equal(await second.getByRole('heading', { name: '로그인이 필요합니다' }).count(), 0, 'D is still signed in');
    const present = await second.evaluate(keys => keys.filter(key => localStorage.getItem(key) !== null), keysOf(tabsNext.uid));
    assert.deepEqual(present, keysOf(tabsNext.uid), "D's copies kept");
    assert.ok(await auth.getUser(tabsNext.uid), 'D untouched');
    await assert.rejects(auth.getUser(tabsDeleted.uid), error => error.code === 'auth/user-not-found');
    assert.deepEqual(errors, []);
    await context.close();
  }
  console.log('PASS two tabs at 1440px: a whole-account deletion of C finished in tab 1, D signed in from tab 2 before the device cleanup; tab 1 drops the state bound to C, D stays signed in with its copies');

  // Whole account, 390px
  const whole = await syntheticUser('browser-whole');
  {
    const { context, page, errors } = await newPage(390, 844);
    await open(page);
    await signIn(page, whole);
    await page.getByLabel('계정 전체 삭제').check();
    await audit(page, 'signed-in-account-390');
    await page.getByLabel(/의 비밀번호$/).fill('wrong-password');
    await page.getByLabel(/확인을 위해/).fill('삭제');
    await page.getByRole('button', { name: '계정 전체 삭제' }).click();
    await page.getByText('비밀번호가 맞지 않습니다.').waitFor({ timeout: 30_000 });
    assert.ok(await auth.getUser(whole.uid), 'wrong password deletes nothing');
    await page.getByLabel(/의 비밀번호$/).fill(whole.password);
    await page.getByRole('button', { name: '계정 전체 삭제' }).click();
    await page.getByRole('heading', { name: '계정을 삭제했습니다' }).waitFor({ timeout: 120_000 });
    await audit(page, 'done-account-390');
    await page.getByRole('button', { name: '남겨 두기' }).click();
    await page.getByText('이 기기의 데이터는 남겨 두었습니다.', { exact: false }).waitFor({ timeout: 30_000 });
    await assert.rejects(auth.getUser(whole.uid), error => error.code === 'auth/user-not-found');
    assert.equal((await db.collection('users').doc(whole.uid).collection('storyboards').count().get()).data().count, 0);
    const uidHash = createHash('sha256').update('propig-account-deletion:v1\0' + whole.uid).digest('hex');
    assert.equal((await db.collection('accountDeletionRecords').where('uidHash', '==', uidHash).count().get()).data().count, 1);
    await open(page);
    await page.getByRole('heading', { name: '로그인이 필요합니다' }).waitFor({ timeout: 60_000 });
    assert.deepEqual(errors, []);
    await context.close();
  }
  console.log('PASS whole account at 390px: wrong password refused, deletion completed through the screen, signed out afterwards, Auth user and data gone, one record');
  console.log(JSON.stringify(results));
} finally {
  await browser.close();
}
