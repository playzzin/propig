// 그뚠 4단계 마지막 왕복(수동 실행): 웹 관제탑(/propig/manage) 화면에서 요청을 보내고, 실제 그뚠뎃 WPF(WidgetChecks
// --windows-control-fixture, 격리 데스크톱·격리 프로필)가 같은 요청 ID를 적용해 웹이 '적용됨'으로, 로컬 편집과 충돌한
// 요청은 '거절됨'과 이유로 바뀌는지 Chromium에서 확인한다. 로컬 Auth·Firestore 에뮬레이터와 합성 계정만 쓴다.
//
// 준비(Windows):
//   1. Auth 에뮬레이터 127.0.0.1:19174, Firestore 에뮬레이터 127.0.0.1:8191 (프로젝트 demo-propig-local, DB pppp,
//      저장소 firestore.rules). WPF 검사기가 이 두 포트만 허용하므로 포트는 고정이다.
//   2. 개발 서버: NEXT_PUBLIC_PROPIG_LOCAL_EMULATORS=true NEXT_PUBLIC_FIREBASE_PROJECT_ID=demo-propig-local
//      NEXT_PUBLIC_FIREBASE_API_KEY=demo-key next dev -H 127.0.0.1 -p <port>
//      (브라우저 안에서 기본 에뮬레이터 포트 19099/18080 요청을 19174/8191로 옮긴다.)
// 경계: 브라우저를 열기 전에 Node가 개발 서버의 HTML과 정적 청크만 받아 demo-propig-local과 에뮬레이터 스위치·
//   호스트·포트가 컴파일돼 있는지 확인하고, 아니면 계정도 만들지 않고 멈춘다. 브라우저는 개발 서버와 19174·8191만
//   허용하고, 그 밖의 주소(루프백이 아닌 모든 주소, 18080·19099)는 보내기 전에 끊는다. 레이아웃의 CDN 스타일시트
//   두 개만 끊긴 채 기록하고, 그 밖에 끊긴 요청이 있으면 실패한다. 브라우저 프록시는 닫힌 루프백 포트이고
//   (<-loopback>으로 암시적 루프백 우회를 끈 뒤) 허용한 세 host:port만 우회하므로, 라우팅 밖의 리디렉션·소켓은
//   다른 루프백 포트로도 닿지 않는다. 서비스 워커는 막는다. 웹 포트가 18080·19099이면 첫 요청 전에 멈춘다.
//   리디렉션 경계 자체 검사(합성 서버 두 개, 앱·에뮬레이터 불필요):
//     node scripts/verify-geuttun-browser-windows-roundtrip.mjs --boundary-selftest
//   실패 스크린샷도 PC·사용자 이름 점검을 통과한 화면만 남긴다.
//   3. dotnet build apps/habit-windows/checks/WidgetChecks.csproj -c Release
//   4. GEUTTUN_QA_BASE_URL=http://127.0.0.1:<port> GEUTTUN_WINDOWS_FIXTURE_DLL=<ProPig.WidgetChecks.dll>
//      GEUTTUN_QA_OUT=<빈 폴더> node scripts/verify-geuttun-browser-windows-roundtrip.mjs
// 결과: <out>/roundtrip.json(요청 ID·사본 버전 전후), pending/applied/rejected 스크린샷, windows-wpf-fixture.log.
// 스크린샷의 기기 이름은 합성 별칭(QA Windows PC)이고 계정은 example.test 합성 계정이다.
import assert from 'node:assert/strict';
import { spawn } from 'node:child_process';
import { randomUUID } from 'node:crypto';
import { existsSync } from 'node:fs';
import { createServer } from 'node:http';
import { mkdir, mkdtemp, readFile, rename, rm, writeFile } from 'node:fs/promises';
import { hostname, userInfo } from 'node:os';
import { join, resolve } from 'node:path';
import { setTimeout as pause } from 'node:timers/promises';
import { deleteApp, initializeApp } from 'firebase/app';
import * as firestore from 'firebase/firestore';
import { chromium } from 'playwright-core';

const chromePath = process.env.CHROME_PATH ?? ['C:/Program Files/Google/Chrome/Application/chrome.exe', 'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe']
  .find(path => existsSync(path));
assert.ok(chromePath, 'Chrome or Chromium is required (CHROME_PATH)');
const defaultEmulatorPorts = new Set(['18080', '19099']);

// Network boundary for the browser: only the dev server and the two fixture emulators, decided before each
// request is sent. Everything else (any non-loopback address, any other loopback port, and the default
// emulator ports 18080/19099 that another workspace may own) is aborted unsent by the route handlers. The
// browser's proxy is a closed loopback port that only these three host:port pairs bypass (<-loopback> turns
// off Chromium's implicit loopback bypass, so other loopback ports go to the proxy): a redirect that the route handler
// does not see, or a socket, to any other address or loopback port fails without reaching it. Service
// workers are blocked so that every request goes through the same route handler.
// One allowlist entry: scheme, hostname and effective port. WHATWG URLs drop a default port (http 80, https 443),
// so url.host would turn http://127.0.0.1:80 into a bare-host bypass for every port; the port is always explicit.
// WebSocket schemes map to their HTTP pair; any other scheme is refused.
function endpoint(raw) {
  const url = new URL(raw);
  const scheme = { 'http:': 'http', 'https:': 'https', 'ws:': 'http', 'wss:': 'https' }[url.protocol];
  if (!scheme) throw new Error('Unsupported scheme in the network allowlist: ' + url.protocol);
  const port = url.port || (scheme === 'https' ? '443' : '80');
  return { scheme, hostPort: `${url.hostname}:${port}`, key: `${scheme}://${url.hostname}:${port}` };
}

function proxyBypassList(origins) {
  for (const origin of origins) {
    if (!/^https?:$/.test(new URL(origin).protocol)) throw new Error('Allowed origins must be http or https: ' + origin);
  }
  // '<-loopback>' first: Chromium then bypasses only the listed host:port pairs (Playwright does not add its own).
  return ['<-loopback>', ...new Set(origins.map(origin => endpoint(origin).hostPort))].join(',');
}

async function openBoundedBrowser({ webOrigin, allowed }) {
  const origins = [webOrigin, ...allowed];
  const allowedKeys = new Set(origins.map(origin => endpoint(origin).key));
  const bypass = proxyBypassList(origins);
  const browser = await chromium.launch({ executablePath: chromePath, headless: true, proxy: { server: 'http://127.0.0.1:1', bypass } });
  const context = await browser.newContext({ viewport: { width: 1280, height: 900 }, deviceScaleFactor: 1, locale: 'ko-KR', serviceWorkers: 'block' });
  // The root layout links two CDN stylesheets (icon font, Pretendard). They are aborted like everything else;
  // only these stylesheet loads are recorded instead of failing the run.
  const cdnStylesheetHosts = new Set(['cdnjs.cloudflare.com', 'cdn.jsdelivr.net']);
  const blocked = [];
  const blockedStylesheets = new Set();
  const allowedUrl = (raw) => {
    if (raw.startsWith('data:') || raw.startsWith('blob:')) return true;
    const url = new URL(raw);
    if (defaultEmulatorPorts.has(url.port)) return false;
    try { return allowedKeys.has(endpoint(raw).key); } catch { return false; }
  };
  await context.route('**/*', route => {
    const url = route.request().url();
    if (allowedUrl(url)) return route.fallback();
    if (route.request().resourceType() === 'stylesheet' && cdnStylesheetHosts.has(new URL(url).host)) blockedStylesheets.add(url.slice(0, 200));
    else blocked.push(url.slice(0, 200));
    return route.abort('blockedbyclient');
  });
  await context.routeWebSocket(/.*/, socket => {
    if (allowedUrl(socket.url())) { socket.connectToServer(); return; }
    blocked.push(socket.url().slice(0, 200));
    socket.close();
  });
  return { browser, context, blocked, blockedStylesheets, bypass };
}

// Self-test of the redirect boundary with two synthetic loopback servers (no app, no emulators, and no
// request to 18080/19099): the allowed server answers 302 to a loopback port outside the allowlist, and that
// port must receive nothing. A control browser with the old blanket loopback bypass shows the test is live.
//   node scripts/verify-geuttun-browser-windows-roundtrip.mjs --boundary-selftest
if (process.argv[2] === '--boundary-selftest') {
  // String-level regression (no server on port 80): every bypass entry is host:port, never a bare host.
  const bypassCases = [
    ['http://127.0.0.1:80', '127.0.0.1:80'], ['http://localhost:80', 'localhost:80'], ['http://127.0.0.1', '127.0.0.1:80'],
    ['https://127.0.0.1', '127.0.0.1:443'], ['https://localhost:443', 'localhost:443'], ['http://127.0.0.1:3127', '127.0.0.1:3127'],
  ];
  for (const [origin, expected] of bypassCases) {
    const entries = proxyBypassList([origin, 'http://127.0.0.1:19174', 'http://127.0.0.1:8191']).split(',');
    assert.deepEqual(entries, ['<-loopback>', expected, '127.0.0.1:19174', '127.0.0.1:8191'], origin);
    assert.ok(entries.slice(1).every(entry => /^[^:]+:\d+$/.test(entry)), origin + ': bare host in ' + entries);
  }
  for (const origin of ['ftp://127.0.0.1:21', 'ws://127.0.0.1:3127', 'file:///C:/']) {
    assert.throws(() => proxyBypassList([origin]), /must be http or https/, origin);
  }
  assert.equal(endpoint('ws://127.0.0.1:3127/_next/hmr').key, 'http://127.0.0.1:3127');
  assert.equal(endpoint('http://127.0.0.1/x').key, 'http://127.0.0.1:80');
  assert.notEqual(endpoint('http://127.0.0.1:8080/').key, endpoint('http://127.0.0.1/').key);
  console.log('PASS bypass entries: default ports 80/443 stay explicit host:port; non-http(s) origins refused');
  const listen = (handler) => new Promise(done => { const server = createServer(handler); server.listen(0, '127.0.0.1', () => done(server)); });
  let targetHits = 0;
  const target = await listen((request, response) => { targetHits++; response.end('reached'); });
  const targetOrigin = `http://127.0.0.1:${target.address().port}`;
  let redirects = 0;
  const allowedServer = await listen((request, response) => {
    if (request.url.startsWith('/redirect')) { redirects++; response.writeHead(302, { Location: targetOrigin + '/landed' }); response.end(); return; }
    response.writeHead(200, { 'Content-Type': 'text/html' }); response.end('<!doctype html><title>allowed</title>');
  });
  const allowedOrigin = `http://127.0.0.1:${allowedServer.address().port}`;
  const attempt = async (page) => {
    await page.goto(allowedOrigin + '/', { waitUntil: 'domcontentloaded' });
    const subresource = await page.evaluate(() => fetch('/redirect-fetch').then(response => 'status ' + response.status, error => 'error ' + error.name));
    const navigation = await page.goto(allowedOrigin + '/redirect-navigation')
      .then(response => 'status ' + response?.status(), error => 'error ' + error.message.split('\n')[0]);
    return { subresource, navigation };
  };
  try {
    const bounded = await openBoundedBrowser({ webOrigin: allowedOrigin, allowed: [] });
    const guarded = await attempt(await bounded.context.newPage());
    await bounded.browser.close();
    const guardedHits = targetHits;
    console.log('bounded browser', JSON.stringify({ bypass: bounded.bypass, ...guarded, redirectsServed: redirects, targetHits: guardedHits }));
    assert.ok(redirects >= 2, 'the allowed server answered both redirects');
    assert.equal(guardedHits, 0, 'the loopback port outside the allowlist received a request');

    const control = await chromium.launch({ executablePath: chromePath, headless: true, proxy: { server: 'http://127.0.0.1:1', bypass: '127.0.0.1,localhost' } });
    const controlContext = await control.newContext();
    await controlContext.route('**/*', route => (new URL(route.request().url()).origin === allowedOrigin ? route.fallback() : route.abort('blockedbyclient')));
    const unguarded = await attempt(await controlContext.newPage());
    await control.close();
    console.log('control browser (old 127.0.0.1,localhost bypass)', JSON.stringify({ ...unguarded, targetHits }));
    assert.ok(targetHits > 0, 'control: the redirect should reach the target without the port-scoped bypass');
    console.log(`PASS boundary self-test: 302 from the allowed port to another loopback port sent 0 requests (control without the fix: ${targetHits})`);
  } finally {
    allowedServer.close();
    target.close();
  }
  process.exit(0);
}

assert.equal(process.platform, 'win32', 'The real WPF fixture runs on Windows');
const baseUrl = (process.env.GEUTTUN_QA_BASE_URL ?? '').replace(/\/$/, '');
assert.ok(/^http:\/\/(127\.0\.0\.1|localhost):\d+$/.test(baseUrl), 'GEUTTUN_QA_BASE_URL must be a local dev server');
assert.ok(process.env.GEUTTUN_WINDOWS_FIXTURE_DLL && process.env.GEUTTUN_QA_OUT, 'GEUTTUN_WINDOWS_FIXTURE_DLL and GEUTTUN_QA_OUT are required');
const dll = resolve(process.env.GEUTTUN_WINDOWS_FIXTURE_DLL);
const out = resolve(process.env.GEUTTUN_QA_OUT);
const dotnet = process.env.GEUTTUN_WINDOWS_DOTNET || 'dotnet';
const projectId = 'demo-propig-local';
const authPort = 19174;
const firestorePort = 8191;
const alias = 'QA Windows PC';
const webOrigin = new URL(baseUrl).origin;
assert.ok(!defaultEmulatorPorts.has(new URL(baseUrl).port), 'GEUTTUN_QA_BASE_URL must not use the default emulator ports 18080/19099');

// Preflight, before the browser opens anything: the dev server's client bundles must carry the demo project
// and the local emulator switch. This only downloads HTML and static chunks from Node, so no client code runs.
// A server started without the emulator variables (or for another project) stops the run here.
async function preflight() {
  const page = await fetch(`${baseUrl}/propig/manage`, { redirect: 'error' });
  assert.equal(page.status, 200, `preflight: /propig/manage returned ${page.status}`);
  const html = await page.text();
  const chunks = [...new Set(html.match(/\/_next\/static\/chunks\/[^"'\s<>]+\.js/g) ?? [])];
  assert.ok(chunks.length > 0, 'preflight: no client chunks');
  const projects = new Set();
  let emulatorSwitch = false;
  let emulatorPorts = false;
  for (const path of chunks) {
    const response = await fetch(webOrigin + path, { redirect: 'error' });
    if (!response.ok) continue;
    const source = await response.text();
    for (const [, value] of source.matchAll(/projectId:\s*\("TURBOPACK compile-time value",\s*"([^"]*)"\)/g)) projects.add(value);
    for (const [, value] of source.matchAll(/projectId:\s*"([^"]*)"\s*,\s*\n?\s*storageBucket/g)) projects.add(value);
    if (/const localFirebase = (\("TURBOPACK compile-time truthy", 1\)|"true" === 'true') \?/.test(source)) emulatorSwitch = true;
    if (/host: '127\.0\.0\.1',\s*authPort: 19099,\s*firestorePort: 18080/.test(source)) emulatorPorts = true;
  }
  assert.deepEqual([...projects], [projectId], `preflight: the dev server must use only ${projectId} (found ${JSON.stringify([...projects])})`);
  assert.ok(emulatorSwitch, 'preflight: NEXT_PUBLIC_PROPIG_LOCAL_EMULATORS=true is not compiled into the client');
  assert.ok(emulatorPorts, 'preflight: the client does not target the local emulator host and ports');
  return { chunks: chunks.length, projects: [...projects] };
}
const preflightResult = await preflight();
console.log('PASS preflight: dev server uses', projectId, 'with local emulators');
await mkdir(out, { recursive: true });
const temporary = await mkdtemp(join(out, 'wpf-'));

firestore.setLogLevel('silent');
const { doc, getDocFromServer } = firestore;
const email = `qa-${randomUUID().slice(0, 8)}@example.test`;
const password = 'Fixture-only-' + randomUUID().slice(0, 8);
const deviceId = randomUUID().replaceAll('-', '');
const authUrl = `http://127.0.0.1:${authPort}/identitytoolkit.googleapis.com/v1`;
const signUp = await fetch(`${authUrl}/accounts:signUp?key=demo-key`, {
  method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ email, password, returnSecureToken: true }), redirect: 'error',
});
assert.equal(signUp.status, 200, 'auth emulator sign-up');
const { localId: uid, refreshToken } = await signUp.json();
const session = await (await fetch(`${authUrl}/accounts:signInWithPassword?key=demo-key`, {
  method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ email, password, returnSecureToken: true }), redirect: 'error',
})).json();
assert.ok(session.idToken, 'auth emulator sign-in');

const app = initializeApp({ projectId, apiKey: 'demo-key', appId: 'demo-roundtrip' }, randomUUID());
const db = firestore.getFirestore(app, 'pppp');
firestore.connectFirestoreEmulator(db, '127.0.0.1', firestorePort, { mockUserToken: { sub: uid } });
const deviceRef = doc(db, 'users', uid, 'devices', deviceId);
const calendarRef = doc(deviceRef, 'widgets', 'calendar');
const requestRef = (id) => doc(deviceRef, 'changeRequests', id);
const slotRef = (id) => doc(deviceRef, 'changeSlots', id);
const evidence = {
  projectId, databaseId: 'pppp', ports: { auth: authPort, firestore: firestorePort, web: Number(new URL(baseUrl).port) },
  syntheticUid: uid, deviceId, preflight: preflightResult, cases: {},
};
const secrets = [hostname(), userInfo().username].filter(value => value && value.length >= 3);

// --- Real WPF (WidgetChecks hosts the product HabitApp on an isolated desktop) -----------------------
let processRun = null;
let sequence = 0;
let processLog = '';

async function startWindows() {
  await writeFile(join(temporary, 'session.fixture.json'), JSON.stringify({ uid, device: deviceId, refresh: refreshToken, sequence: String(sequence), project: projectId, alias }));
  const child = spawn(dotnet, [dll, '--windows-control-fixture', temporary], { windowsHide: true });
  child.stdout.on('data', data => { processLog += data; });
  child.stderr.on('data', data => { processLog += data; });
  processRun = { child, exited: new Promise((done, fail) => { child.once('error', fail); child.once('close', done); }) };
  evidence.wpfPids = [...(evidence.wpfPids ?? []), child.pid];
  return waitFor('ready-' + sequence);
}

async function stopWindows() {
  if (!processRun || processRun.child.exitCode != null) return;
  await step('stop');
  assert.equal(await processRun.exited, 0, processLog);
  processRun = null;
}

async function step(mode = 'sync') {
  const id = sequence++;
  const path = join(temporary, 'command-' + id + '.json');
  await writeFile(path + '.tmp', JSON.stringify({ mode }));
  await rename(path + '.tmp', path);
  return waitFor('result-' + id);
}

async function waitFor(name) {
  for (let tries = 0; tries < 1500; tries++) {
    try { return JSON.parse(await readFile(join(temporary, name + '.json'), 'utf8')); }
    catch (error) { if (error.code !== 'ENOENT') throw error; }
    if (processRun.child.exitCode != null || processRun.child.signalCode != null) throw new Error(processLog || 'WPF exited.');
    await pause(40);
  }
  throw new Error('Waiting for ' + name + '\n' + processLog);
}

async function read(ref) {
  const snapshot = await getDocFromServer(ref);
  assert.ok(snapshot.exists(), ref.path);
  return snapshot.data();
}

async function openRequest(slot) {
  for (let tries = 0; tries < 100; tries++) {
    const snapshot = await getDocFromServer(slotRef(slot));
    if (snapshot.exists() && snapshot.data().requestId) return snapshot.data().requestId;
    await pause(100);
  }
  throw new Error('No request in slot ' + slot);
}

const summary = (record) => ({
  status: record.status, reason: record.reason ?? null, target: record.target, widgetId: record.widgetId ?? null,
  baseVersion: record.baseVersion, appliedVersion: record.appliedVersion ?? null, changes: record.changes,
  requestedAt: record.requestedAt?.toDate().toISOString(), resolvedAt: record.resolvedAt?.toDate().toISOString() ?? null,
});

// --- Browser ------------------------------------------------------------------------------------
const { browser, context, blocked, blockedStylesheets, bypass } = await openBoundedBrowser({
  webOrigin, allowed: [`http://127.0.0.1:${authPort}`, `http://127.0.0.1:${firestorePort}`],
});
evidence.browser = { name: 'chromium', version: browser.version(), proxyBypass: bypass, serviceWorkers: 'block' };
// The dev server's emulator defaults (19099/18080) are moved to the fixture ports inside the page.
await context.addInitScript(({ auth, store }) => {
  const swap = (url) => typeof url === 'string'
    ? url.replace('127.0.0.1:19099', `127.0.0.1:${auth}`).replace('127.0.0.1:18080', `127.0.0.1:${store}`)
    : url;
  const open = XMLHttpRequest.prototype.open;
  XMLHttpRequest.prototype.open = function (method, url, ...rest) { return open.call(this, method, swap(String(url)), ...rest); };
  const nativeFetch = window.fetch;
  window.fetch = (input, init) => {
    if (input instanceof Request) {
      const bodyless = input.method === 'GET' || input.method === 'HEAD';
      return (bodyless ? Promise.resolve(undefined) : input.arrayBuffer()).then(body => nativeFetch(swap(input.url), {
        method: input.method, headers: input.headers, body, credentials: input.credentials, signal: input.signal, ...init,
      }));
    }
    return nativeFetch(swap(String(input)), init);
  };
}, { auth: authPort, store: firestorePort });
const assertNoBlocked = (label) => assert.deepEqual(blocked, [], `${label}: blocked requests outside the loopback allowlist`);
const page = await context.newPage();
const pageErrors = [];
page.on('pageerror', error => pageErrors.push(error.message));

async function signIn() {
  await page.goto(`${baseUrl}/robots.txt`, { waitUntil: 'domcontentloaded' }).catch(() => {});
  await page.evaluate(async ({ userId, userEmail, tokens }) => {
    const user = {
      uid: userId, email: userEmail, emailVerified: false, isAnonymous: false,
      providerData: [{ providerId: 'password', uid: userEmail, displayName: null, email: userEmail, phoneNumber: null, photoURL: null }],
      stsTokenManager: { refreshToken: tokens.refreshToken, accessToken: tokens.idToken, expirationTime: Date.now() + 50 * 60 * 1000 },
      createdAt: String(Date.now()), lastLoginAt: String(Date.now()), apiKey: 'demo-key', appName: '[DEFAULT]',
    };
    await new Promise((done, fail) => {
      const open = indexedDB.open('firebaseLocalStorageDb', 1);
      open.onupgradeneeded = () => open.result.createObjectStore('firebaseLocalStorage', { keyPath: 'fbase_key' });
      open.onerror = () => fail(open.error);
      open.onsuccess = () => {
        const tx = open.result.transaction('firebaseLocalStorage', 'readwrite');
        tx.objectStore('firebaseLocalStorage').put({ fbase_key: 'firebase:authUser:demo-key:[DEFAULT]', value: user });
        tx.oncomplete = () => { open.result.close(); done(); };
        tx.onerror = () => fail(tx.error);
      };
    });
  }, { userId: uid, userEmail: email, tokens: session });
}

async function shot(name, focus) {
  await focus.evaluate(element => element.scrollIntoView({ block: 'center' }));
  await page.waitForTimeout(200);
  const text = await page.locator('body').innerText();
  for (const secret of secrets) assert.ok(!text.toLowerCase().includes(secret.toLowerCase()), `${name}: page shows a local machine or user name`);
  assertNoBlocked(name);
  const path = join(out, name);
  await page.screenshot({ path, fullPage: false });
  (evidence.screenshots ??= []).push(name);
}

const detail = `${baseUrl}/propig/manage/devices/detail?id=${deviceId}`;
const themeSection = () => page.locator('section', { has: page.getByRole('heading', { name: '기기 테마' }) });
const calendarForm = () => page.locator('form', { has: page.getByRole('heading', { name: '달력 옵션' }) });

try {
  await signIn();
  // Prove the boundary on this page: both probes must be aborted before they are sent.
  await page.evaluate(() => Promise.all(['http://127.0.0.1:18080/qa-boundary-probe.png', 'https://firestore.googleapis.com/qa-boundary-probe.png']
    .map(src => new Promise(done => { const image = new Image(); image.onload = image.onerror = done; image.src = src; }))));
  assert.deepEqual(blocked.map(url => new URL(url).host).sort(), ['127.0.0.1:18080', 'firestore.googleapis.com'], 'boundary probes');
  evidence.boundaryProbes = blocked.splice(0);
  console.log('PASS browser boundary: default emulator port and external address aborted before sending');
  // Compile the dev routes before the WPF fixture's two-minute command window starts.
  await page.goto(`${baseUrl}/propig/manage`, { waitUntil: 'domcontentloaded' });
  await page.getByText('연결된 기기').first().waitFor({ timeout: 180_000 });
  await page.goto(detail, { waitUntil: 'domcontentloaded' });
  await page.waitForLoadState('networkidle', { timeout: 180_000 }).catch(() => {});

  // ---- Success: device theme + accent ------------------------------------------------------------
  const ready = await startWindows();
  await step(); // Registration and restored windows settle.
  const startDevice = await read(deviceRef);
  assert.equal(startDevice.kind, 'windows');
  assert.equal(startDevice.reportedName, alias);
  assert.equal(startDevice.theme, 'minimal');
  evidence.wpfReady = { pending: ready.pending, deviceTheme: ready.deviceTheme, calendarOpen: ready.calendarOpen };

  await page.goto(`${baseUrl}/propig/manage`, { waitUntil: 'domcontentloaded' });
  await page.getByText(/1 \/ 1/).first().waitFor({ timeout: 60_000 });
  await page.getByRole('link', { name: /내 기기/ }).first().click();
  await page.getByText(alias).first().waitFor({ timeout: 60_000 });
  await shot('01-manage-device-list.png', page.getByText(alias).first());
  await page.getByText(alias).first().click();
  await page.waitForURL(/\/propig\/manage\/devices\/detail\?id=/, { timeout: 30_000 }).catch(async () => { await page.goto(detail, { waitUntil: 'domcontentloaded' }); });
  assert.ok(page.url().includes(deviceId), 'the Windows device detail is open');
  await themeSection().getByRole('combobox', { name: '기기 테마' }).waitFor({ timeout: 60_000 });

  const baseSettings = startDevice.settingsVersion ?? 0;
  await themeSection().getByRole('combobox', { name: '기기 테마' }).selectOption('paper');
  await themeSection().getByRole('combobox', { name: '강조색' }).selectOption('plum');
  await themeSection().getByRole('button', { name: '기기 테마 요청 보내기' }).click();
  await page.getByText(/기기 테마 요청을 보냈습니다/).waitFor({ timeout: 15_000 });
  const themeId = await openRequest('device');
  const themePending = await read(requestRef(themeId));
  assert.equal(themePending.status, 'pending');
  assert.equal(themePending.baseVersion, baseSettings);
  await themeSection().getByText('기기 대기 중').waitFor({ timeout: 15_000 });
  await shot('02-device-theme-pending.png', themeSection().getByText('기기 대기 중'));

  const applied = await step();
  const themeDone = await read(requestRef(themeId));
  const afterDevice = await read(deviceRef);
  assert.equal(themeDone.status, 'applied', JSON.stringify(themeDone));
  assert.equal(themeDone.appliedVersion, baseSettings + 1);
  assert.equal(afterDevice.settingsVersion, baseSettings + 1);
  assert.equal(afterDevice.theme, 'paper');
  assert.equal(afterDevice.accent, 'plum');
  assert.ok(themeDone.resolvedAt.isEqual(afterDevice.lastSeenAt), 'applied and the device copy share one commit');
  assert.equal(applied.deviceTheme?.Theme, 'paper', 'the WPF host holds the requested device theme');
  assert.equal(applied.pending, null, 'no request staged on the device after applying');
  await themeSection().getByText('적용됨').waitFor({ timeout: 20_000 });
  await shot('03-device-theme-applied.png', themeSection().getByText('적용됨'));
  const idle = await step();
  const settled = await read(deviceRef);
  assert.equal(settled.settingsVersion, baseSettings + 1, 'a later heartbeat does not raise the version again');
  assert.equal((await read(requestRef(themeId))).appliedVersion, baseSettings + 1);
  evidence.cases.success = {
    requestId: themeId, request: summary(themeDone),
    settingsVersion: { before: baseSettings, afterApply: afterDevice.settingsVersion, afterNextHeartbeat: settled.settingsVersion },
    device: { theme: afterDevice.theme, accent: afterDevice.accent },
    wpf: { deviceTheme: applied.deviceTheme, pending: applied.pending, nextHeartbeatReads: idle.reads },
  };
  console.log(`PASS web device theme ${themeId}: pending → WPF applied → 적용됨; settingsVersion ${baseSettings} → ${baseSettings + 1} once`);
  await stopWindows();

  // ---- Rejection: the calendar moved on the PC after the web read its copy ----------------------
  await startWindows();
  await step();
  const calendarBefore = await read(calendarRef);
  await page.reload({ waitUntil: 'domcontentloaded' });
  await page.locator('ul[aria-label="위젯과 요청 상태"] button', { hasText: '달력' }).first().click({ timeout: 60_000 });
  await calendarForm().locator('input[type="range"]').fill('60');
  await calendarForm().getByRole('button', { name: '옵션 요청 보내기' }).click();
  await page.getByText(/달력 옵션 요청을 보냈습니다/).waitFor({ timeout: 15_000 });
  const rejectId = await openRequest('widget-calendar');
  assert.notEqual(rejectId, themeId);
  const rejectPending = await read(requestRef(rejectId));
  assert.equal(rejectPending.status, 'pending');
  assert.equal(rejectPending.baseVersion, calendarBefore.version);
  await calendarForm().getByText('기기 대기 중').waitFor({ timeout: 15_000 });
  await shot('04-calendar-options-pending.png', calendarForm().getByText('기기 대기 중'));

  const edited = await step('edit'); // The user drags the calendar on the PC before this request arrives.
  const rejected = await read(requestRef(rejectId));
  const calendarAfter = await read(calendarRef);
  assert.equal(rejected.status, 'rejected', JSON.stringify(rejected));
  assert.equal(rejected.reason, 'conflict');
  assert.equal(calendarAfter.version, calendarBefore.version + 1, 'only the local edit raised the copy');
  assert.notEqual(calendarAfter.opacity, 60, 'the rejected opacity was not applied');
  await calendarForm().getByText('거절됨').waitFor({ timeout: 20_000 });
  await calendarForm().getByText(/먼저 바뀌었습니다/).waitFor({ timeout: 5_000 });
  await shot('05-calendar-options-rejected.png', calendarForm().getByText('거절됨'));
  evidence.cases.rejected = {
    requestId: rejectId, request: summary(rejected),
    widgetVersion: { base: calendarBefore.version, afterLocalEdit: calendarAfter.version },
    wpf: { opacity: edited.opacity, pending: edited.pending },
  };
  console.log(`PASS web calendar options ${rejectId}: local WPF edit first → 거절됨 (conflict) with the reason shown`);
  await stopWindows();

  assertNoBlocked('round trip');
  evidence.blockedCdnStylesheets = [...blockedStylesheets];
  assert.deepEqual(pageErrors, [], 'page errors');
  await writeFile(join(out, 'roundtrip.json'), JSON.stringify(evidence, null, 2) + '\n');
  console.log('PASS browser → Firestore → real Windows WPF → Firestore → browser (applied and rejected)');
} catch (error) {
  let text = await page.locator('body').innerText().catch(() => null);
  // A failure screenshot is kept only when the page passes the same local-name check as the evidence shots.
  if (text != null && !secrets.some(secret => text.toLowerCase().includes(secret.toLowerCase()))) {
    await page.screenshot({ path: join(out, 'failure.png') }).catch(() => {});
  } else {
    console.error('failure.png skipped: the page text was unreadable or showed a local machine or user name');
  }
  text ??= '';
  for (const secret of secrets) text = text.replaceAll(secret, '<redacted>');
  console.error('Page at failure:', page.url());
  console.error(text.slice(0, 3000));
  throw error;
} finally {
  if (processRun && processRun.child.exitCode == null && processRun.child.signalCode == null) {
    try { await stopWindows(); } catch { processRun.child.kill(); await processRun.exited.catch(() => {}); }
  }
  let log = processLog;
  for (const secret of secrets) log = log.replaceAll(secret, '<redacted>');
  await writeFile(join(out, 'windows-wpf-fixture.log'), log);
  await rm(temporary, { recursive: true, force: true });
  await browser.close();
  await deleteApp(app);
}
