// 그뚠웹 관제탑(4단계-B) 브라우저 검사: Chromium 1440px·390px에서 개요·미니맵·요청 상태·테마·조합·진단·백업을
// 확인하고, 키보드와 끌기로 만든 요청을 가짜 기기가 적용하면 화면이 '적용됨'으로 바뀌는지 본다.
// PR #175 검토 회귀(review 175-1~5): 빠른 잠금이 미전송 옵션을 지키는지, '확인 필요'가 거절 이유로 가는지,
// 크기 편집이 그뚠뎃 최소 크기(240 × 230)에서 멈추는지, 잠긴 위젯의 초안이 끝나는지, 은퇴한 위젯의 개수·기록이
// 목록·개요·상세·진단에서 같은지 본다. 재검토 회귀(review 175-6~9): 원래 값으로 되돌린 옵션이 다시 대기값을 따르는지,
// 미리보기와 보내는 값이 그뚠뎃 보정(작업 영역, 픽셀 격자, 위젯별 최소 크기)과 같은지, 초안이 선택·대기 잠금을
// 따르는지, 진단 무결성은 원본 사본 수로 보고 사본이 지워진 버킷리스트 요청도 계속 숨기는지 본다.
// review 175-13~14: 오른쪽 끝 위젯의 너비만 키보드나 모서리 손잡이로 늘리는 동안 다른 작성자가 x를 보내도, 사용자가 바꾼
// 너비만 보내고 최신 x를 지키는지 본다.
// review 175-15~19: 손잡이를 가로로만 끌면 높이를, 몸통을 가로로만 끌면 y를 기록하지 않아 다른 작성자의 값이 남는다.
// 대기 중인 이동을 사본 위치로 되돌리면 명시적 되돌리기 요청이 된다. 혼합 배율에서 손잡이는 원래 화면 배율로 읽고
// 미리보기와 저장 값이 같다. 보내는 사이 화면 보고가 사라지면 '연결돼 있지 않음'을 알리고 슬롯을 바꾸지 않는다.
// review 175-12: 다른 작성자의 높이가 격자에 맞춰 보인 뒤, 제출값 계산과 트랜잭션 사이에 그 작성자가 높이를 다시 바꿔도
// 사용자가 바꾼 축만 보내고 보정은 최신 대기 요청과 합친 결과에서 하는지 본다.
// review 175-10~11: 화면 이름 없는 절대 배치도 같은 보정을 따르는지, 다른 작성자의 대기 폭이 들어오면 초안과
// 보내는 x가 다시 보정되는지 본다(대기 잠금과 이동의 트랜잭션 경합은 관제탑 에뮬레이터 검사가 본다).
// 디자인 후속(design 1440·390): 기기 화면 머리글 한 줄, 접힌 안내, 확인 필요 주황과 다시 보내기, 말로 쓴 위치와
// ⋯ 메뉴, 이름으로 켜고 끄는 표시 항목, 밝은·어두운 전환, 휴대폰의 옵션 시트와 화면 하나씩 배치 편집, 기기 카드를 본다.
// 미니맵 값은 그뚠뎃이 실제로 적용하는 값이다. 125% 화면에서 50 DIP는 62.5px라 짝수로 반올림해 62px(49.6 DIP)가 된다.
// 로컬 에뮬레이터 전용(운영 데이터 없음). 준비:
//   1. Auth·Firestore 에뮬레이터(프로젝트 demo-propig-local, DB pppp). 기본 포트는 firebase.local.json(19099/18080).
//      다른 작업공간이 그 포트를 쓰면 다른 포트로 띄우고 GEUTTUN_QA_AUTH_PORT·GEUTTUN_QA_FIRESTORE_PORT를 준다.
//      검사 브라우저의 에뮬레이터 요청만 그 포트로 옮기고, 기본 포트로 가는 요청이 보이면 즉시 멈춘다.
//   2. 개발 서버: NEXT_PUBLIC_PROPIG_LOCAL_EMULATORS=true NEXT_PUBLIC_FIREBASE_PROJECT_ID=demo-propig-local next dev
//   3. GEUTTUN_QA_BASE_URL=http://127.0.0.1:<port> GEUTTUN_QA_OUT=<스크린샷 폴더> node scripts/verify-geuttun-control-tower-browser.mjs
// Chromium은 CHROME_PATH(없으면 설치된 Chrome)를 쓴다.
import assert from 'node:assert/strict';
import { randomUUID } from 'node:crypto';
import { existsSync } from 'node:fs';
import { mkdir, readFile } from 'node:fs/promises';
import { join } from 'node:path';
import { deleteApp, initializeApp } from 'firebase/app';
import * as firestore from 'firebase/firestore';
import { chromium } from 'playwright-core';

const baseUrl = (process.env.GEUTTUN_QA_BASE_URL ?? '').replace(/\/$/, '');
assert.ok(/^http:\/\/(127\.0\.0\.1|localhost):\d+$/.test(baseUrl), 'GEUTTUN_QA_BASE_URL must be a local dev server');
const out = process.env.GEUTTUN_QA_OUT ?? 'qa-output/geuttun-control-tower';
const authPort = Number(process.env.GEUTTUN_QA_AUTH_PORT ?? 19099);
const firestorePort = Number(process.env.GEUTTUN_QA_FIRESTORE_PORT ?? 18080);
const projectId = 'demo-propig-local';
const chromePath = process.env.CHROME_PATH ?? ['C:/Program Files/Google/Chrome/Application/chrome.exe', '/usr/bin/chromium', '/usr/bin/google-chrome']
  .find(path => existsSync(path));
assert.ok(chromePath, 'Chrome or Chromium is required (CHROME_PATH)');
await mkdir(out, { recursive: true });

firestore.setLogLevel('silent');
const { doc, setDoc, getDoc, getDocs, updateDoc, deleteDoc, collection, writeBatch, serverTimestamp, query, where } = firestore;
const hexId = () => randomUUID().replaceAll('-', '');
const DAY = 24 * 60 * 60 * 1000;
const email = `qa-${randomUUID().slice(0, 8)}@example.test`;
const password = 'qa-password-' + randomUUID().slice(0, 8);

// --- Account on the auth emulator, data through the owner's own client (rules apply) -------------
const signUp = await fetch(`http://127.0.0.1:${authPort}/identitytoolkit.googleapis.com/v1/accounts:signUp?key=demo-key`, {
  method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ email, password, returnSecureToken: true }),
});
assert.equal(signUp.status, 200, 'auth emulator sign-up');
const { localId: uid } = await signUp.json();

const apps = [];
function client(sub, claims = {}) {
  const app = initializeApp({ projectId, apiKey: 'demo-key', appId: 'demo-app' }, randomUUID());
  const db = firestore.getFirestore(app, 'pppp');
  firestore.connectFirestoreEmulator(db, '127.0.0.1', firestorePort, { mockUserToken: { sub, ...claims } });
  apps.push(app);
  return db;
}
const owner = client(uid);

const pcId = hexId();
const legacyId = hexId();
const phoneId = hexId();
const tabletId = hexId();
const slateId = hexId();
const pcRef = doc(owner, 'users', uid, 'devices', pcId);
const screens = [
  { id: 'scr-primary-0001', name: 'DISPLAY1', primary: true, bounds: { x: 0, y: 0, width: 2560, height: 1440 }, workArea: { x: 0, y: 0, width: 2560, height: 1392 }, scale: 1.25 },
  { id: 'scr-left-0000002', name: 'DISPLAY2', primary: false, bounds: { x: -1920, y: 0, width: 1920, height: 1080 }, workArea: { x: -1920, y: 0, width: 1920, height: 1040 }, scale: 1 },
  { id: 'scr-right-000003', name: 'DISPLAY3', primary: false, bounds: { x: 2560, y: -200, width: 1080, height: 1920 }, workArea: { x: 2560, y: -200, width: 1080, height: 1872 }, scale: 1 },
];
const widget = (overrides) => ({
  schemaVersion: 2, kind: 'clock', monitor: 'DISPLAY1', x: 40, y: 40, width: 320, height: 180, layer: 'desktop', locked: false,
  opacity: 90, scale: 100, items: ['date', 'weather'], themeOverride: {}, version: 1, updatedAt: serverTimestamp(), ...overrides,
});
const device = (kind, overrides) => ({
  schemaVersion: 1, kind, reportedName: kind === 'windows' ? 'DESKTOP-STUDIO' : 'Galaxy S25', appVersion: '1.6.0',
  osVersion: kind === 'windows' ? 'Windows 10.0.26100' : 'Android 15', capabilities: kind === 'windows' ? ['widget-layout', 'widget-theme'] : ['widget-theme'],
  widgetCount: 4, lastSeenAt: serverTimestamp(), createdAt: serverTimestamp(), ...overrides,
});

{
  const batch = writeBatch(owner);
  batch.set(pcRef, device('windows', { displayCount: 3 }));
  screens.forEach(({ id, ...screen }) => batch.set(doc(pcRef, 'displays', id), { schemaVersion: 1, ...screen, updatedAt: serverTimestamp() }));
  batch.set(doc(pcRef, 'widgets', 'clock'), widget({}));
  batch.set(doc(pcRef, 'widgets', 'system'), widget({ kind: 'system', monitor: 'DISPLAY2', x: 60, y: 60, width: 340, height: 260, items: ['cpu', 'gpu', 'ram'] }));
  batch.set(doc(pcRef, 'widgets', 'memo-workspace'), widget({ kind: 'memo-workspace', x: 1200, y: 640, width: 360, height: 300, locked: true, items: [] }));
  batch.set(doc(pcRef, 'widgets', 'bookmarks'), widget({ kind: 'bookmarks', monitor: 'DISPLAY3', x: 80, y: 900, width: 300, height: 320, layer: 'topmost' }));
  await batch.commit();
  // A stage-1 PC (no screens, no widget-theme capability). Its lastSeenAt is backdated to 5 days ago below.
  await setDoc(doc(owner, 'users', uid, 'devices', legacyId), device('windows', { reportedName: 'OLD-LAPTOP', capabilities: ['widget-layout'], widgetCount: 2 }));
  await setDoc(doc(owner, 'users', uid, 'devices', legacyId, 'widgets', 'todo-planner'), widget({ schemaVersion: 1, kind: 'todo-planner', monitor: null, x: 100, y: 120 }));
  await setDoc(doc(owner, 'users', uid, 'devices', phoneId), device('android', { widgetCount: 1 }));
  // Two-tab regression devices: calm/mint and calm/violet (violet is not allowed by neon-glass).
  await setDoc(doc(owner, 'users', uid, 'devices', slateId), device('android', { reportedName: 'Galaxy Tab S', widgetCount: 0, theme: 'calm', accent: 'violet', settingsVersion: 0 }));
  await setDoc(doc(owner, 'users', uid, 'devices', tabletId), device('android', { reportedName: 'Galaxy Tab', widgetCount: 0, theme: 'calm', accent: 'mint', settingsVersion: 0 }));
  await setDoc(doc(owner, 'users', uid, 'devices', phoneId, 'widgets', 'summary'), widget({ kind: 'summary', monitor: null, x: 0, y: 0, width: 250, height: 110, items: ['habit', 'todo'] }));
}

// Backdating server timestamps uses the emulator's own admin bearer (emulator only).
async function backdate(path, field, millis) {
  const name = `projects/${projectId}/databases/pppp/documents/${path}`;
  const response = await fetch(`http://127.0.0.1:${firestorePort}/v1/${name}?updateMask.fieldPaths=${field}`, {
    method: 'PATCH',
    headers: { Authorization: 'Bearer owner', 'Content-Type': 'application/json' },
    body: JSON.stringify({ fields: { [field]: { timestampValue: new Date(millis).toISOString() } } }),
  });
  assert.equal(response.status, 200, 'backdate ' + path + ': ' + await response.text());
}
await backdate(`users/${uid}/devices/${legacyId}`, 'lastSeenAt', Date.now() - 5 * DAY);

// Requests in every state, through the shared client code paths (the web and a fake device).
const { submitChangeRequest, startChangeRequest, rejectChangeRequest, markChangeRequestApplied, changeRequestRef } = await (async () => {
  const ts = (await import('typescript')).default;
  const load = async (file, cache = new Map()) => {
    const url = new URL(file, import.meta.url);
    if (cache.has(url.href)) return cache.get(url.href);
    const source = await readFile(url, 'utf8');
    if (url.pathname.endsWith('.json')) { const value = JSON.parse(source); cache.set(url.href, value); return value; }
    const { outputText } = ts.transpileModule(source, { compilerOptions: { module: ts.ModuleKind.CommonJS, target: ts.ScriptTarget.ES2022, esModuleInterop: true } });
    const local = {};
    for (const [, name] of outputText.matchAll(/require\("(\.{1,2}\/[^"]+)"\)/g)) local[name] = await load(new URL(name.endsWith('.json') ? name : name + '.ts', url).href, cache);
    const exports = {};
    cache.set(url.href, exports);
    new Function('require', 'exports', outputText)((name) => local[name] ?? (name === 'firebase/firestore' ? firestore : (() => { throw new Error(name); })()), exports);
    return exports;
  };
  return load('../src/lib/geuttunChangeRequests.ts');
})();

async function applyAsDevice(deviceId, requestId) {
  const started = await startChangeRequest(owner, uid, deviceId, requestId);
  assert.equal(started.state, 'started');
  const request = started.request;
  const widgetRef = doc(owner, 'users', uid, 'devices', deviceId, 'widgets', request.widgetId);
  const current = (await getDoc(widgetRef)).data();
  const batch = writeBatch(owner);
  batch.set(widgetRef, { ...current, ...request.changes, version: request.baseVersion + 1, updatedAt: serverTimestamp() });
  markChangeRequestApplied(batch, changeRequestRef(owner, uid, deviceId, requestId), request);
  await batch.commit();
}

const systemApplied = await submitChangeRequest(owner, uid, pcId, { target: 'widget', widgetId: 'system', baseVersion: 1, changes: { opacity: 80 } });
await applyAsDevice(pcId, systemApplied.requestId);
const bookmarksRejected = await submitChangeRequest(owner, uid, pcId, { target: 'widget', widgetId: 'bookmarks', baseVersion: 1, changes: { x: 10 } });
await startChangeRequest(owner, uid, pcId, bookmarksRejected.requestId);
await rejectChangeRequest(owner, uid, pcId, bookmarksRejected.requestId, 'conflict');
const memoLocked = await submitChangeRequest(owner, uid, pcId, { target: 'widget', widgetId: 'memo-workspace', baseVersion: 1, changes: { x: 100 } });
await rejectChangeRequest(owner, uid, pcId, memoLocked.requestId, 'locked');
const phoneUnsupported = await submitChangeRequest(owner, uid, phoneId, { target: 'widget', widgetId: 'summary', baseVersion: 1, changes: { x: 5 } });
await rejectChangeRequest(owner, uid, phoneId, phoneUnsupported.requestId, 'unsupported');
const legacyOld = await submitChangeRequest(owner, uid, legacyId, { target: 'widget', widgetId: 'todo-planner', baseVersion: 1, changes: { opacity: 50 } });
await backdate(`users/${uid}/devices/${legacyId}/changeRequests/${legacyOld.requestId}`, 'requestedAt', Date.now() - 8 * DAY);
const legacySoon = await submitChangeRequest(owner, uid, legacyId, { target: 'device', baseVersion: 0, changes: { theme: 'paper' } });
await backdate(`users/${uid}/devices/${legacyId}/changeRequests/${legacySoon.requestId}`, 'requestedAt', Date.now() - 6.6 * DAY);

// --- Browser ----------------------------------------------------------------------------------
const browser = await chromium.launch({ executablePath: chromePath, headless: true });
const results = [];
let currentPage = null;
const check = async (label, run) => {
  try {
    await run();
    results.push({ label, ok: true });
    console.log('PASS', label);
  } catch (error) {
    results.push({ label, ok: false, error: String(error?.message ?? error) });
    console.log('FAIL', label, '-', error?.message ?? error);
    await currentPage?.screenshot({ path: join(out, `fail-${results.length}.png`), fullPage: true }).catch(() => {});
  }
};

async function newPage(width, height, reducedMotion = 'no-preference') {
  const context = await browser.newContext({ viewport: { width, height }, deviceScaleFactor: 1, reducedMotion, acceptDownloads: true, locale: 'ko-KR' });
  // Emulator traffic for the default ports goes to the QA ports; nothing reaches another workspace's emulators.
  if (authPort !== 19099 || firestorePort !== 18080) {
    await context.addInitScript(({ auth, store }) => {
      const swap = (url) => typeof url === 'string'
        ? url.replace('127.0.0.1:19099', `127.0.0.1:${auth}`).replace('127.0.0.1:18080', `127.0.0.1:${store}`)
        : url;
      const open = XMLHttpRequest.prototype.open;
      XMLHttpRequest.prototype.open = function (method, url, ...rest) { return open.call(this, method, swap(String(url)), ...rest); };
      const nativeFetch = window.fetch;
      window.fetch = (input, init) => {
        // Rebuilding a Request would turn its body into a stream, which Chrome sends only over HTTP/2.
        if (input instanceof Request) {
          const bodyless = input.method === 'GET' || input.method === 'HEAD';
          return (bodyless ? Promise.resolve(undefined) : input.arrayBuffer()).then(body => nativeFetch(swap(input.url), {
            method: input.method, headers: input.headers, body, credentials: input.credentials, signal: input.signal, ...init,
          }));
        }
        return nativeFetch(swap(String(input)), init);
      };
      const NativeEventSource = window.EventSource;
      if (NativeEventSource) window.EventSource = class extends NativeEventSource { constructor(url, options) { super(swap(String(url)), options); } };
    }, { auth: authPort, store: firestorePort });
    // Route interception would break Firestore's streaming fetch, so a request that still reaches the
    // default ports stops the run instead.
    context.on('request', request => {
      if (/127\.0\.0\.1:(19099|18080)\//.test(request.url())) {
        console.error('Request to the default emulator ports:', request.url());
        process.exit(2);
      }
    });
  }
  // Test hook (off unless a check sets window.__holdTxn): holds the page's next Firestore batchGet, the
  // first read of a transaction, until the check calls window.__releaseTxn(). A check can then change
  // the data in between the moment the page computes what to send and the moment its transaction reads.
  await context.addInitScript(() => {
    window.__held = 0;
    const gate = () => new Promise(resolve => { window.__releaseTxn = resolve; });
    const holding = (url) => window.__holdTxn && /batchGet|BatchGetDocuments/.test(String(url));
    const send = XMLHttpRequest.prototype.send;
    XMLHttpRequest.prototype.open = new Proxy(XMLHttpRequest.prototype.open, {
      apply(target, self, args) { self.__url = args[1]; return Reflect.apply(target, self, args); },
    });
    XMLHttpRequest.prototype.send = function (...args) {
      if (!holding(this.__url)) return send.apply(this, args);
      window.__holdTxn = false;
      window.__held += 1;
      gate().then(() => send.apply(this, args));
    };
    const fetchBefore = window.fetch;
    window.fetch = (input, init) => {
      const url = input instanceof Request ? input.url : String(input);
      if (!holding(url)) return fetchBefore(input, init);
      window.__holdTxn = false;
      window.__held += 1;
      return gate().then(() => fetchBefore(input, init));
    };
  });
  // Test hook (off unless a check sets window.__holdBody before the page loads): holds the first Firestore
  // request whose body mentions that text, e.g. the listen that adds the `displays` query, until
  // window.__releaseBody(). The page then works without that data until the check lets it through.
  await context.addInitScript(() => {
    window.__bodyHeld = 0;
    const gate = () => new Promise(resolve => { window.__releaseBody = resolve; });
    const holding = (body) => window.__holdBody && typeof body === 'string' && body.includes(window.__holdBody) && (window.__holdText = window.__holdBody);
    const send = XMLHttpRequest.prototype.send;
    XMLHttpRequest.prototype.send = function (...args) {
      if (!holding(args[0])) return send.apply(this, args);
      window.__holdBody = null;
      window.__bodyHeld += 1;
      gate().then(() => send.apply(this, args));
    };
    const fetchBefore = window.fetch;
    window.fetch = async (input, init) => {
      // Firestore passes a Request with its body inside; read a copy of it.
      const body = init?.body ?? (window.__holdBody && input instanceof Request && input.method === 'POST' ? await input.clone().text() : undefined);
      if (!holding(body)) return fetchBefore(input, init);
      window.__holdBody = null;
      window.__bodyHeld += 1;
      // A listen request carries several messages (count, ofs, reqN___data__). The ones naming the held
      // text go out later as their own request, right after the others in message order, so only that
      // query (e.g. displays) is late; the queries batched with it start now.
      const params = new URLSearchParams(body);
      const count = Number(params.get('count'));
      const ofs = Number(params.get('ofs'));
      const messages = Array.from({ length: count }, (_, index) => params.get(`req${index}___data__`));
      const later = messages.filter(message => message.includes(window.__holdText));
      const now = messages.filter(message => !message.includes(window.__holdText));
      const encode = (list, start) => {
        const out = new URLSearchParams();
        out.set('count', String(list.length));
        out.set('ofs', String(start));
        list.forEach((message, index) => out.set(`req${index}___data__`, message));
        return out.toString();
      };
      const url = input instanceof Request ? input.url : String(input);
      const headers = input instanceof Request ? input.headers : init?.headers;
      gate().then(() => fetchBefore(url, { method: 'POST', headers, body: encode(later, ofs + now.length) }));
      if (now.length === 0) return new Response('', { status: 200 });
      return fetchBefore(url, { method: 'POST', headers, body: encode(now, ofs) });
    };
  });
  const page = await context.newPage();
  currentPage = page;
  const errors = [];
  page.on('console', message => { if (process.env.QA_TRACE && message.type() !== 'debug') console.log('[console]', message.text().slice(0, 300)); });
  page.on('pageerror', error => errors.push(error.message));
  return { context, page, errors };
}

// The login modal needs site menu data that an empty emulator does not have, so the test signs in
// with the auth emulator's REST API and stores the session where the Firebase Auth SDK keeps it
// (IndexedDB local persistence), as a real sign-in would.
const session = await (await fetch(`http://127.0.0.1:${authPort}/identitytoolkit.googleapis.com/v1/accounts:signInWithPassword?key=demo-key`, {
  method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ email, password, returnSecureToken: true }),
})).json();
assert.ok(session.idToken, 'auth emulator sign-in');

async function signIn(page, who = { uid, email, session }) {
  await page.goto(`${baseUrl}/robots.txt`, { waitUntil: 'domcontentloaded' }).catch(() => {}); await settled(page);
  await page.evaluate(async ({ uid: userId, email: userEmail, session: tokens }) => {
    const user = {
      uid: userId, email: userEmail, emailVerified: false, isAnonymous: false,
      providerData: [{ providerId: 'password', uid: userEmail, displayName: null, email: userEmail, phoneNumber: null, photoURL: null }],
      stsTokenManager: { refreshToken: tokens.refreshToken, accessToken: tokens.idToken, expirationTime: Date.now() + 50 * 60 * 1000 },
      createdAt: String(Date.now()), lastLoginAt: String(Date.now()), apiKey: 'demo-key', appName: '[DEFAULT]',
    };
    await new Promise((resolve, reject) => {
      const open = indexedDB.open('firebaseLocalStorageDb', 1);
      open.onupgradeneeded = () => open.result.createObjectStore('firebaseLocalStorage', { keyPath: 'fbase_key' });
      open.onerror = () => reject(open.error);
      open.onsuccess = () => {
        const tx = open.result.transaction('firebaseLocalStorage', 'readwrite');
        tx.objectStore('firebaseLocalStorage').put({ fbase_key: 'firebase:authUser:demo-key:[DEFAULT]', value: user });
        tx.oncomplete = () => { open.result.close(); resolve(); };
        tx.onerror = () => reject(tx.error);
      };
    });
  }, who);
}

async function noOverflow(page, label) {
  const overflow = await page.evaluate(() => {
    const root = document.scrollingElement;
    const area = document.querySelector('#content-area')?.parentElement ?? document.body;
    // Content inside a scroll container (the tab bar) may extend past the edge; the container may not.
    const clipped = (element) => {
      for (let parent = element.parentElement; parent && parent !== document.body; parent = parent.parentElement) {
        if (getComputedStyle(parent).overflowX !== 'visible' && parent.getBoundingClientRect().right <= window.innerWidth + 1) return true;
      }
      return false;
    };
    const wide = [...area.querySelectorAll('*')].filter(element => element.getBoundingClientRect().right > window.innerWidth + 1 && !clipped(element))
      .slice(0, 3).map(element => element.tagName + '.' + String(element.className).slice(0, 40));
    return { page: root.scrollWidth - root.clientWidth, wide };
  });
  assert.ok(overflow.page <= 1 && overflow.wide.length === 0, `${label}: horizontal overflow ${JSON.stringify(overflow)}`);
}

async function contrast(page, label) {
  // Measure the settled page: a sheet rising or a theme colour transition would be measured mid-way.
  await page.evaluate(() => Promise.all(document.getAnimations().map(animation => animation.finished.catch(() => {}))));
  const axeSource = await readFile(new URL('../node_modules/axe-core/axe.min.js', import.meta.url), 'utf8');
  await page.addScriptTag({ content: axeSource });
  const violations = await page.evaluate(async () => {
    const result = await window.axe.run(document.querySelector('#content-area') ?? document, { runOnly: ['color-contrast', 'button-name', 'label', 'aria-allowed-attr', 'aria-required-attr'] });
    return result.violations.map(entry => ({ id: entry.id, nodes: entry.nodes.slice(0, 3).map(node => node.target.join(' ')) }));
  });
  assert.deepEqual(violations, [], `${label}: axe ${JSON.stringify(violations)}`);
}

// The app scrolls an inner container, so the manage column is captured as an element (full height).
async function shot(page, name, theme = 'calm') {
  const viewport = page.viewportSize();
  const height = await page.locator(`div[data-geuttun-theme="${theme}"]`).first().evaluate(element => element.scrollHeight);
  await page.setViewportSize({ width: viewport.width, height: Math.min(8000, Math.max(viewport.height, height + 160)) });
  await page.waitForTimeout(300);
  await page.locator(`div[data-geuttun-theme="${theme}"]`).first().screenshot({ path: join(out, name) });
  await page.setViewportSize(viewport);
}
const detail = (id) => `${baseUrl}/propig/manage/devices/detail?id=${id}`;

/**
 * Waits for the development server's streamed manage segment to be revealed. React hydrates and renders
 * the segment while the streamed HTML still sits in a hidden #S:0 container; React's reveal ($RC, then
 * $RV on the next animation frame) removes that copy a few hundred milliseconds later. In between, two
 * #content-area elements exist (one hidden), and a check that reads #content-area right away fails.
 */
/** Opens the minimap's 정밀 조절 (move and size buttons, numbers) if it is folded. */
async function openPrecise(page) {
  const details = page.locator('details', { has: page.locator('summary', { hasText: '정밀 조절' }) });
  if (await details.getAttribute('open') === null) await details.locator('summary').click();
}

async function settled(page) {
  await page.waitForFunction(() => !document.getElementById('S:0'), null, { timeout: 15_000 }).catch(() => {});
}

try {
  for (const [width, height, tag] of [[1440, 1000, '1440'], [390, 844, '390']]) {
    const { context, page, errors } = await newPage(width, height);
    await signIn(page);

    await check(`${tag} overview cards and header title`, async () => {
      await page.goto(`${baseUrl}/propig/manage`, { waitUntil: 'domcontentloaded' }); await settled(page);
      await page.getByText('연결된 기기').first().waitFor({ timeout: 30_000 });
      await page.waitForFunction(() => !document.body.innerText.includes('…'), null, { timeout: 20_000 }).catch(() => {});
      const text = await page.locator('#content-area').innerText();
      assert.match(text, /연결된 기기\s*4 \/ 5/);
      assert.match(text, /오래 연결되지 않은 기기\s*1/);
      assert.match(text, /OLD-LAPTOP/);
      const header = await page.locator('#header').innerText();
      assert.ok(!header.includes('자기관리'), 'header must not say 자기관리');
      assert.match(header, /그뚠 관리/);
      await noOverflow(page, 'overview');
      await contrast(page, 'overview');
      await page.screenshot({ path: join(out, `overview-header-${tag}.png`) });
      await shot(page, `overview-${tag}.png`);
    });

    await check(`${tag} minimap, statuses and reasons`, async () => {
      await page.goto(detail(pcId), { waitUntil: 'domcontentloaded' }); await settled(page);
      if (tag === '390') await page.getByRole('button', { name: '배치 편집' }).click({ timeout: 30_000 });
      await page.locator('svg[role="group"]').waitFor({ timeout: 30_000 });
      const shapes = page.locator('svg[role="group"] g[role="button"]');
      if (tag === '1440') {
        assert.equal(await shapes.count(), 4);
        assert.equal(await page.locator('svg[role="group"] g[aria-disabled="true"]').count(), 1, 'the locked memo is not editable');
      } else {
        // Phones show one screen at a time and draw only that screen's widgets (review 181-3).
        const shown = await shapes.count();
        assert.ok(shown >= 1 && shown < 4, `only the shown screen's widgets (${shown})`);
      }
      const text = await page.locator('#content-area').innerText();
      assert.match(text, /화면 3대를 실제 비율로/);
      assert.match(text, /적용됨/);
      assert.match(text, /거절됨/);
      assert.match(text, /먼저 바뀌었습니다/, 'conflict reason in plain words');
      assert.match(text, /잠겨 있거나/, 'locked reason in plain words');
      await noOverflow(page, 'device detail');
      await contrast(page, 'device detail');
      await shot(page, `device-windows-${tag}.png`);
    });

    if (tag === '1440') {
      await check('keyboard edit sends a request; device applies; 적용됨', async () => {
        const clock = page.locator('svg[role="group"] g[aria-label^="시계·날씨·달력"]');
        await clock.focus();
        await page.keyboard.press('ArrowRight');
        await page.keyboard.press('ArrowRight');
        await page.keyboard.press('Shift+ArrowDown');
        await page.getByText(/초안: DISPLAY1 · 59, 40 · 320 × 240/).first().waitFor();
        await page.keyboard.press('Enter');
        await page.getByText(/위치·크기 요청을 보냈습니다/).waitFor({ timeout: 15_000 });
        const open = (await getDocs(query(collection(owner, 'users', uid, 'devices', pcId, 'changeRequests'), where('widgetId', '==', 'clock')))).docs
          .map(entry => ({ id: entry.id, ...entry.data() }));
        const pending = open.find(entry => entry.status === 'pending');
        assert.deepEqual(pending.changes, { x: 59.2, height: 240 });
        assert.equal(pending.baseVersion, 1);
        await page.locator('ul[aria-label="위젯과 요청 상태"] li', { hasText: '시계·날씨·달력' }).getByText('반영 중').waitFor();
        await applyAsDevice(pcId, pending.id);
        await page.locator('ul[aria-label="위젯과 요청 상태"] li', { hasText: '시계·날씨·달력' }).getByText('적용됨').waitFor({ timeout: 15_000 });
        await page.locator('ul[aria-label="위젯과 요청 상태"] li', { hasText: '시계·날씨·달력' }).getByText(/59, 40 · 320 × 240/).waitFor();
      });

      await check('review 4: minimap partial revert of a pending change is sent as shown', async () => {
        const pendingFor = async (widgetId) => (await getDocs(query(collection(owner, 'users', uid, 'devices', pcId, 'changeRequests'), where('widgetId', '==', widgetId)))).docs
          .map(entry => entry.data()).find(entry => entry.status === 'pending');
        const clock = page.locator('svg[role="group"] g[aria-label^="시계·날씨·달력"]');
        // The copy is now 59.2, 40 · 320 × 240. Ask for height 250 first (249.6 on the 125% pixel grid).
        await clock.focus();
        await page.keyboard.press('Shift+ArrowDown');
        await page.keyboard.press('Enter');
        await page.getByText(/시계·날씨·달력 위치·크기 요청을 보냈습니다/).waitFor({ timeout: 15_000 });
        assert.deepEqual((await pendingFor('clock')).changes, { height: 249.6 });
        // Back to the copy height and one step right: only x may remain.
        await page.locator('ul[aria-label="위젯과 요청 상태"] li', { hasText: '시계·날씨·달력' }).getByText('반영 중').waitFor();
        await clock.focus();
        await page.keyboard.press('Shift+ArrowUp');
        await page.keyboard.press('ArrowRight');
        await page.getByText(/초안: DISPLAY1 · 69, 40 · 320 × 240/).first().waitFor();
        await page.keyboard.press('Enter');
        await page.waitForFunction(() => document.body.innerText.includes('위치·크기 요청을 보냈습니다'));
        await new Promise(resolve => setTimeout(resolve, 1000));
        assert.deepEqual((await pendingFor('clock')).changes, { x: 68.8 }, 'the reverted height is not sent');
      });

      await check('drag moves a widget to another screen (request with monitor)', async () => {
        const rect = page.locator('svg[role="group"] g[aria-label^="시스템 정보"] rect').first();
        await rect.evaluate(element => element.scrollIntoView({ block: 'center' }));
        const box = await rect.boundingBox();
        const svgBox = await page.locator('svg[role="group"]').boundingBox();
        await page.mouse.move(box.x + box.width / 2, box.y + box.height / 2);
        await page.mouse.down();
        await page.mouse.move(box.x + box.width / 2 + svgBox.width * 0.4, box.y + box.height / 2 + 20, { steps: 8 });
        await page.mouse.up();
        await page.getByText(/시스템 정보 위치·크기 요청을 보냈습니다/).waitFor({ timeout: 15_000 });
        const requests = (await getDocs(query(collection(owner, 'users', uid, 'devices', pcId, 'changeRequests'), where('widgetId', '==', 'system')))).docs.map(entry => entry.data());
        const pending = requests.find(entry => entry.status === 'pending');
        assert.equal(pending.changes.monitor, 'DISPLAY1', 'dropped on the primary screen');
        assert.equal(pending.baseVersion, 2);
        await shot(page, 'device-windows-drag-pending-1440.png');
      });

      await check('locked widget cannot be dragged; keyboard explains', async () => {
        const memo = page.locator('svg[role="group"] g[aria-label^="메모장"]');
        await memo.focus();
        await page.keyboard.press('ArrowLeft');
        await page.getByText(/잠겨 있어 옮길 수 없습니다/).first().waitFor();
      });

      await check('widget options and device theme requests', async () => {
        await page.locator('ul[aria-label="위젯과 요청 상태"] button', { hasText: '스마트 북마크' }).click();
        const form = page.locator('form', { has: page.getByRole('heading', { name: '스마트 북마크 옵션' }) });
        await form.locator('input[type="range"]').fill('60');
        await form.getByRole('combobox', { name: '테마' }).selectOption('calm');
        await form.getByRole('combobox', { name: '강조색' }).selectOption('violet');
        await form.getByRole('button', { name: '옵션 요청 보내기' }).click();
        await page.getByText(/스마트 북마크 옵션 요청을 보냈습니다/).waitFor({ timeout: 15_000 });
        const bookmarks = (await getDocs(query(collection(owner, 'users', uid, 'devices', pcId, 'changeRequests'), where('widgetId', '==', 'bookmarks')))).docs
          .map(entry => entry.data()).find(entry => entry.status === 'pending');
        assert.deepEqual(bookmarks.changes, { opacity: 60, themeOverride: { theme: 'calm', accent: 'violet' } });
        const themeSection = page.locator('section', { has: page.getByRole('heading', { name: '기기 테마' }) });
        assert.match(await themeSection.innerText(), /덮어쓰기 없이 계정 기본값을 상속합니다/, 'inherit is visible');
        await themeSection.getByRole('combobox', { name: '기기 테마' }).selectOption('paper');
        await themeSection.getByRole('combobox', { name: '강조색' }).selectOption('ocean');
        await themeSection.getByRole('button', { name: '기기 테마 요청 보내기' }).click();
        await page.getByText(/기기 테마 요청을 보냈습니다/).waitFor({ timeout: 15_000 });
        const deviceRequests = (await getDocs(query(collection(owner, 'users', uid, 'devices', pcId, 'changeRequests'), where('target', '==', 'device')))).docs.map(entry => entry.data());
        assert.deepEqual(deviceRequests.find(entry => entry.status === 'pending').changes, { theme: 'paper', accent: 'ocean' });
      });
    }

    if (tag === '1440') {
      await check('review2 1: two tabs — theme-only in one tab keeps the accent the other tab sent', async () => {
        const second = await context.newPage();
        const pendingDevice = async () => (await getDocs(query(collection(owner, 'users', uid, 'devices', tabletId, 'changeRequests'), where('target', '==', 'device')))).docs
          .map(entry => entry.data()).find(entry => entry.status === 'pending');
        const themeSection = (tab) => tab.locator('section', { has: tab.getByRole('heading', { name: '기기 테마' }) });
        for (const tab of [page, second]) {
          await tab.goto(detail(tabletId), { waitUntil: 'domcontentloaded' });
          await themeSection(tab).getByRole('combobox', { name: '기기 테마' }).waitFor({ timeout: 30_000 });
        }
        await themeSection(page).getByRole('combobox', { name: '기기 테마' }).selectOption('minimal');
        await themeSection(second).getByRole('combobox', { name: '강조색' }).selectOption('sky');
        await themeSection(second).getByRole('button', { name: '기기 테마 요청 보내기' }).click();
        await second.getByText(/기기 테마 요청을 보냈습니다/).waitFor({ timeout: 15_000 });
        assert.deepEqual((await pendingDevice()).changes, { accent: 'sky' });
        await themeSection(page).getByRole('button', { name: '기기 테마 요청 보내기' }).click();
        await page.getByText(/기기 테마 요청을 보냈습니다/).waitFor({ timeout: 15_000 });
        await new Promise(resolve => setTimeout(resolve, 800));
        assert.deepEqual((await pendingDevice()).changes, { accent: 'sky', theme: 'minimal' }, 'the first tab did not clear the other tab\'s accent');
        await second.close();
      });

      await check('review2 2: two tabs — a minimap x edit keeps the height the other tab sent meanwhile', async () => {
        const second = await context.newPage();
        for (const tab of [page, second]) {
          await tab.goto(detail(pcId), { waitUntil: 'domcontentloaded' });
          await tab.locator('svg[role="group"]').waitFor({ timeout: 30_000 });
        }
        const bookmarksIn = (tab) => tab.locator('svg[role="group"] g[aria-label^="스마트 북마크"]');
        await bookmarksIn(page).focus();
        await page.keyboard.press('ArrowRight');
        await page.getByText(/스마트 북마크 초안: DISPLAY3 · 90, 900/).first().waitFor();
        await bookmarksIn(second).focus();
        await second.keyboard.press('Shift+ArrowDown');
        await second.keyboard.press('Enter');
        await second.getByText(/스마트 북마크 위치·크기 요청을 보냈습니다/).waitFor({ timeout: 15_000 });
        // The first tab's draft now shows the height that arrived, with its own x.
        await page.getByText(/스마트 북마크 초안: DISPLAY3 · 90, 900 · 300 × 330/).first().waitFor({ timeout: 15_000 });
        await bookmarksIn(page).focus();
        await page.keyboard.press('Enter');
        await page.getByText(/스마트 북마크 위치·크기 요청을 보냈습니다/).waitFor({ timeout: 15_000 });
        const pending = (await getDocs(query(collection(owner, 'users', uid, 'devices', pcId, 'changeRequests'), where('widgetId', '==', 'bookmarks')))).docs
          .map(entry => entry.data()).find(entry => entry.status === 'pending');
        assert.equal(pending.changes.x, 90, 'the first tab\'s x');
        assert.equal(pending.changes.height, 330, 'the second tab\'s height survives');
        assert.equal(pending.changes.opacity, 60, 'the earlier options stay');
        await second.close();
      });

      await check('review3 1: two tabs — a theme-only change keeps the compatible accent the other tab sent', async () => {
        const second = await context.newPage();
        const pendingDevice = async () => (await getDocs(query(collection(owner, 'users', uid, 'devices', slateId, 'changeRequests'), where('target', '==', 'device')))).docs
          .map(entry => entry.data()).find(entry => entry.status === 'pending');
        const themeSection = (tab) => tab.locator('section', { has: tab.getByRole('heading', { name: '기기 테마' }) });
        for (const tab of [page, second]) {
          await tab.goto(detail(slateId), { waitUntil: 'domcontentloaded' });
          await themeSection(tab).getByRole('combobox', { name: '기기 테마' }).waitFor({ timeout: 30_000 });
        }
        // Tab B changes only the theme: violet is hidden in its select, which is not a choice.
        await themeSection(second).getByRole('combobox', { name: '기기 테마' }).selectOption('neon-glass');
        await themeSection(second).getByText(/보라 강조색은 네온 글래스 테마에서 쓸 수 없습니다/).waitFor();
        // Tab A sends mint, allowed by both themes.
        await themeSection(page).getByRole('combobox', { name: '강조색' }).selectOption('mint');
        await themeSection(page).getByRole('button', { name: '기기 테마 요청 보내기' }).click();
        await page.getByText(/기기 테마 요청을 보냈습니다/).waitFor({ timeout: 15_000 });
        assert.deepEqual((await pendingDevice()).changes, { accent: 'mint' });
        await themeSection(second).getByRole('button', { name: '기기 테마 요청 보내기' }).click();
        await second.getByText(/기기 테마 요청을 보냈습니다/).waitFor({ timeout: 15_000 });
        await new Promise(resolve => setTimeout(resolve, 800));
        assert.deepEqual((await pendingDevice()).changes, { accent: 'mint', theme: 'neon-glass' }, 'mint is not reset to null');
        // review4 1: tab B now shows what the transaction stored (mint), so choosing 상속 is a real change.
        assert.equal(await themeSection(second).getByRole('combobox', { name: '강조색' }).inputValue(), 'mint', 'tab B shows the stored mint without a reload');
        await themeSection(second).getByRole('combobox', { name: '강조색' }).selectOption('');
        await themeSection(second).getByRole('button', { name: '기기 테마 요청 보내기' }).click();
        await second.waitForFunction(() => !document.body.innerText.includes('대기 중인 요청과 같습니다'), null, { timeout: 3000 }).catch(() => {});
        await new Promise(resolve => setTimeout(resolve, 1200));
        assert.ok(!(await second.locator('body').innerText()).includes('대기 중인 요청과 같습니다'), 'not reported as no change');
        assert.deepEqual((await pendingDevice()).changes, { theme: 'neon-glass', accent: null }, 'mint is cleared on the second submission');
        await second.close();
      });

      await check('review3 2: two tabs — Shift+Up starts from the height shown after the other tab\'s request', async () => {
        const second = await context.newPage();
        for (const tab of [page, second]) {
          await tab.goto(detail(pcId), { waitUntil: 'domcontentloaded' });
          await tab.locator('svg[role="group"]').waitFor({ timeout: 30_000 });
        }
        const clockIn = (tab) => tab.locator('svg[role="group"] g[aria-label^="시계·날씨·달력"]');
        const pendingClock = async () => (await getDocs(query(collection(owner, 'users', uid, 'devices', pcId, 'changeRequests'), where('widgetId', '==', 'clock')))).docs
          .map(entry => entry.data()).find(entry => entry.status === 'pending');
        const copyHeight = (await getDoc(doc(owner, 'users', uid, 'devices', pcId, 'widgets', 'clock'))).data().height;
        // Tab A starts editing y.
        await clockIn(page).focus();
        await page.keyboard.press('ArrowDown');
        // Tab B asks for the copy height + 10.
        await clockIn(second).focus();
        await second.keyboard.press('Shift+ArrowDown');
        await second.keyboard.press('Enter');
        await second.getByText(/시계·날씨·달력 위치·크기 요청을 보냈습니다/).waitFor({ timeout: 15_000 });
        await page.getByText(new RegExp(`시계·날씨·달력 초안: .* × ${copyHeight + 10}`)).first().waitFor({ timeout: 15_000 });
        // Tab A presses Shift+Up once: from the shown copy+10 back to the copy height.
        await clockIn(page).focus();
        await page.keyboard.press('Shift+ArrowUp');
        await page.getByText(new RegExp(`시계·날씨·달력 초안: .* × ${copyHeight}$`)).first().waitFor({ timeout: 15_000 }).catch(() => {});
        await page.keyboard.press('Enter');
        await page.waitForFunction(() => document.body.innerText.includes('위치·크기 요청을 보냈습니다'));
        await new Promise(resolve => setTimeout(resolve, 1200));
        const pending = await pendingClock();
        assert.equal(pending.changes.height, undefined, 'the height is back at the copy value (not copy - 10, not copy + 10)');
        assert.equal(pending.changes.y, 49.6, 'tab A\'s y edit is sent (50 DIP on the 125% pixel grid)');
        await second.close();
      });
    }

    await check(`${tag} stage-1 PC: widget coordinates fallback and no widget theme`, async () => {
      await page.goto(detail(legacyId), { waitUntil: 'domcontentloaded' }); await settled(page);
      if (tag === '390') await page.getByRole('button', { name: '배치 편집' }).click({ timeout: 30_000 });
      await page.getByText(/위젯 좌표만으로 그렸습니다/).waitFor({ timeout: 30_000 });
      // Phones: the options (with the widget theme note) open from the card as a sheet.
      if (tag === '390') await page.locator('ul[aria-label="위젯과 요청 상태"] button', { hasText: '할 일 일정표' }).first().click();
      await page.getByText(/위젯별 테마를 아직 지원하지 않습니다/).waitFor();
      assert.match(await page.locator('#content-area').innerText(), /만료됨/);
      await noOverflow(page, 'legacy detail');
    });

    await check(`${tag} Android: no placement editing`, async () => {
      await page.goto(detail(phoneId), { waitUntil: 'domcontentloaded' }); await settled(page);
      await page.getByText(/런처가 정하므로 여기서 바꿀 수 없습니다/).waitFor({ timeout: 30_000 });
      assert.equal(await page.locator('svg[role="group"]').count(), 0);
      assert.match(await page.locator('#content-area').innerText(), /지원하지 않는 변경/);
      // 4단계-C: an Android widget offers only its kind's sections (오늘 요약: 할 일·습관) and opacity from 40%.
      if (tag === '390') await page.locator('ul[aria-label="위젯과 요청 상태"] button', { hasText: '오늘 요약' }).first().click();
      const summaryOptions = page.locator('form').filter({ has: page.getByRole('heading', { name: '오늘 요약 옵션' }) });
      await summaryOptions.waitFor();
      assert.equal(await summaryOptions.getByRole('checkbox', { name: '할 일' }).isChecked(), true);
      assert.equal(await summaryOptions.getByRole('checkbox', { name: '습관' }).isChecked(), true);
      assert.equal(await summaryOptions.getByLabel('추가할 항목 키').count(), 0, 'no free-text item keys for Android');
      assert.equal(await summaryOptions.locator('input[type="range"]').getAttribute('min'), '40');
      await noOverflow(page, 'android detail');
      await contrast(page, 'android detail');
      await shot(page, `device-android-${tag}.png`);
    });

    if (tag === '1440') {
      await check('review 2: theme-only change keeps a compatible pending accent', async () => {
        const pendingDevice = async () => (await getDocs(query(collection(owner, 'users', uid, 'devices', phoneId, 'changeRequests'), where('target', '==', 'device')))).docs
          .map(entry => entry.data()).find(entry => entry.status === 'pending');
        await page.goto(detail(phoneId), { waitUntil: 'domcontentloaded' }); await settled(page);
        const section = page.locator('section', { has: page.getByRole('heading', { name: '기기 테마' }) });
        await section.getByRole('combobox', { name: '기기 테마' }).waitFor({ timeout: 30_000 });
        await section.getByRole('combobox', { name: '기기 테마' }).selectOption('calm');
        await section.getByRole('combobox', { name: '강조색' }).selectOption('sky');
        await section.getByRole('button', { name: '기기 테마 요청 보내기' }).click();
        await page.getByText(/기기 테마 요청을 보냈습니다/).waitFor({ timeout: 15_000 });
        assert.deepEqual((await pendingDevice()).changes, { theme: 'calm', accent: 'sky' });
        await page.reload({ waitUntil: 'domcontentloaded' });
        await section.getByRole('combobox', { name: '기기 테마' }).waitFor({ timeout: 30_000 });
        assert.equal(await section.getByRole('combobox', { name: '강조색' }).inputValue(), 'sky', 'the form starts from the pending request');
        await section.getByRole('combobox', { name: '기기 테마' }).selectOption('minimal');
        assert.equal(await section.getByRole('combobox', { name: '강조색' }).inputValue(), 'sky', 'minimal allows sky, so it stays selected');
        await section.getByRole('button', { name: '기기 테마 요청 보내기' }).click();
        await page.getByText(/기기 테마 요청을 보냈습니다/).waitFor({ timeout: 15_000 });
        await new Promise(resolve => setTimeout(resolve, 800));
        assert.deepEqual((await pendingDevice()).changes, { theme: 'minimal', accent: 'sky' }, 'the accent is not reset');
        await section.getByRole('combobox', { name: '기기 테마' }).selectOption('paper');
        await section.getByText(/하늘 강조색은 종이 테마에서 쓸 수 없습니다/).waitFor();
        await section.getByRole('button', { name: '기기 테마 요청 보내기' }).click();
        await new Promise(resolve => setTimeout(resolve, 1500));
        assert.deepEqual((await pendingDevice()).changes, { theme: 'paper' }, 'an accent paper does not allow returns to inherit');
      });
    }

    await check(`${tag} themes: account default with live preview`, async () => {
      await page.goto(`${baseUrl}/propig/manage/themes`, { waitUntil: 'domcontentloaded' }); await settled(page);
      await page.getByRole('heading', { name: '계정 기본 테마' }).waitFor({ timeout: 30_000 });
      await page.locator('label', { hasText: '종이' }).first().click();
      const accents = await page.locator('input[name="account-accent"]').evaluateAll(inputs => inputs.map(input => input.value));
      assert.deepEqual(accents, ['', 'ocean', 'plum'], 'paper allows only its manifest accents');
      await page.locator('label', { hasText: '자두' }).click();
      if (tag === '1440') {
        await page.getByRole('button', { name: '계정 기본 테마로 저장' }).click();
        await page.getByText(/계정 기본 테마를 저장했습니다/).waitFor({ timeout: 15_000 });
        const saved = (await getDoc(doc(owner, 'users', uid, 'geuttunSettings', 'theme'))).data();
        assert.deepEqual([saved.theme, saved.accent], ['paper', 'plum']);
      }
      assert.equal(await page.locator('section[data-geuttun-theme="paper"][data-geuttun-accent="plum"]').count(), 1, 'preview uses the chosen theme and accent');
      await noOverflow(page, 'themes');
      await shot(page, `themes-${tag}.png`);
    });

    await check(`${tag} presets: create, rename, delete`, async () => {
      await page.goto(`${baseUrl}/propig/manage/presets`, { waitUntil: 'domcontentloaded' }); await settled(page);
      await page.getByRole('heading', { name: /저장한 조합/ }).waitFor({ timeout: 30_000 });
      const name = `QA 조합 ${tag}`;
      await page.getByLabel('조합 이름').fill(name);
      await page.getByText(/현재 위젯 4개를 화면 3대/).waitFor({ timeout: 15_000 });
      await page.getByRole('button', { name: '현재 배치로 조합 만들기' }).click();
      await page.getByText(new RegExp(`‘${name}’ 조합을 만들었습니다`)).waitFor({ timeout: 15_000 });
      const item = page.locator('li', { has: page.getByRole('heading', { name }) });
      await item.waitFor();
      await item.getByRole('button', { name: '이름 바꾸기' }).click();
      await item.getByLabel('새 이름').fill(name + ' 2');
      await item.getByRole('button', { name: '저장' }).click();
      await page.getByRole('heading', { name: name + ' 2' }).waitFor({ timeout: 15_000 });
      await noOverflow(page, 'presets');
      await contrast(page, 'presets');
      await shot(page, `presets-${tag}.png`);
      if (tag === '390') {
        const renamed = page.locator('li', { has: page.getByRole('heading', { name: name + ' 2' }) });
        await renamed.getByRole('button', { name: '삭제' }).click();
        await renamed.getByRole('button', { name: /삭제$/ }).first().click();
        await page.getByRole('heading', { name: name + ' 2' }).waitFor({ state: 'detached', timeout: 15_000 });
      }
    });

    if (tag === '1440') {
      await check('preset deploy pins generation and version; later edit -> conflict guidance', async () => {
        await page.goto(detail(pcId), { waitUntil: 'domcontentloaded' }); await settled(page);
        const section = page.locator('section', { has: page.getByRole('heading', { name: '조합 보내기' }) });
        await section.getByLabel('보낼 조합').selectOption({ index: 1 });
        await section.getByRole('button', { name: '이 기기로 보내기' }).click();
        await page.getByText(/요청을 보냈습니다. 그뚠뎃이 받아/).waitFor({ timeout: 15_000 });
        const presetDocs = (await getDocs(collection(owner, 'users', uid, 'geuttunPresets'))).docs;
        const preset = presetDocs.find(entry => entry.data().name === 'QA 조합 1440 2');
        const request = (await getDocs(query(collection(owner, 'users', uid, 'devices', pcId, 'changeRequests'), where('target', '==', 'device')))).docs
          .map(entry => ({ id: entry.id, ...entry.data() })).find(entry => entry.status === 'pending');
        assert.deepEqual({ id: request.changes.presetId, g: request.changes.presetGeneration, v: request.changes.presetVersion },
          { id: preset.id, g: preset.data().generation, v: preset.data().version });
        assert.equal(request.changes.theme, 'paper', 'the pending device theme request is carried into the replacement');
        await startChangeRequest(owner, uid, pcId, request.id);
        await rejectChangeRequest(owner, uid, pcId, request.id, 'conflict');
        await section.getByText(/최신 버전\(v\d+\)으로 다시 보낼 수 있습니다/).waitFor({ timeout: 15_000 });
        await shot(page, 'device-windows-preset-conflict-1440.png');
      });

      await check('reduced motion: skeleton animation off', async () => {
        const { context: reduced, page: still } = await newPage(1440, 900, 'reduce');
        await still.goto(`${baseUrl}/propig/manage/backup`, { waitUntil: 'domcontentloaded' });
        const animation = await still.evaluate(() => {
          const probe = document.createElement('div');
          probe.className = [...document.styleSheets].flatMap(sheet => { try { return [...sheet.cssRules]; } catch { return []; } })
            .map(rule => rule.selectorText).find(selector => selector && /skeleton/.test(selector))?.replace(/^\./, '').split(/[ ,:]/)[0] ?? '';
          document.body.appendChild(probe);
          return getComputedStyle(probe).animationName;
        });
        assert.equal(animation, 'none');
        await reduced.close();
      });
    }

    await check(`${tag} diagnostics`, async () => {
      await page.goto(`${baseUrl}/propig/manage/diagnostics`, { waitUntil: 'domcontentloaded' }); await settled(page);
      await page.getByRole('heading', { name: /연결이 늦은 기기/ }).waitFor({ timeout: 30_000 });
      await page.getByRole('heading', { name: /7일 만료가 가까운 요청 \d+건/ }).waitFor({ timeout: 20_000 });
      const text = await page.locator('#content-area').innerText();
      assert.match(text, /OLD-LAPTOP/);
      assert.match(text, /3일 넘게 연결되지 않았습니다/);
      assert.match(text, /7일이 지나 만료되었습니다/);
      assert.match(text, /에 만료됩니다/);
      assert.match(text, /보고한 위젯 수\(2\)와 올라온 사본 수\(1\)/);
      await noOverflow(page, 'diagnostics');
      await contrast(page, 'diagnostics');
      await shot(page, `diagnostics-${tag}.png`);
    });

    await check(`${tag} backup download`, async () => {
      // review4 2: an OS string with a path and an escaped quote, through the real download.
      await updateDoc(doc(owner, 'users', uid, 'devices', legacyId), { osVersion: 'OS "/home/qa/Name\\"B Private Folder/pay.txt" 1.0' });
      await page.goto(`${baseUrl}/propig/manage/backup`, { waitUntil: 'domcontentloaded' }); await settled(page);
      const [download] = await Promise.all([
        page.waitForEvent('download', { timeout: 30_000 }),
        page.getByRole('button', { name: 'JSON 백업 내려받기' }).click(),
      ]);
      assert.match(download.suggestedFilename(), /^geuttun-backup-\d{8}-\d{4}\.json$/);
      const file = join(out, `backup-${tag}.json`);
      await download.saveAs(file);
      const backup = JSON.parse(await readFile(file, 'utf8'));
      assert.equal(backup.format, 'geuttun-settings-backup');
      assert.equal(backup.devices.length, 5);
      assert.equal(backup.devices.find(entry => entry.id === pcId).displays.length, 3);
      assert.doesNotMatch(JSON.stringify(backup), /:\/\/|token/i);
      assert.equal(backup.devices.find(entry => entry.id === legacyId).osVersion, '[제외됨]', 'the ambiguous OS string is masked whole');
      for (const leak of ['Private Folder', 'pay.txt', '/home/qa']) assert.ok(!JSON.stringify(backup).includes(leak), 'download leaks ' + leak);
      await page.getByText(/백업 파일을 만들었습니다/).waitFor();
      await noOverflow(page, 'backup');
      await shot(page, `backup-${tag}.png`);
    });

    await check(`${tag} keyboard focus visible on tabs`, async () => {
      await page.goto(`${baseUrl}/propig/manage`, { waitUntil: 'domcontentloaded' }); await settled(page);
      await page.getByRole('navigation', { name: '관리 메뉴' }).getByRole('link', { name: '조합' }).focus();
      await page.keyboard.press('Tab');
      await page.keyboard.press('Shift+Tab');
      const outline = await page.evaluate(() => getComputedStyle(document.activeElement).outlineStyle);
      assert.notEqual(outline, 'none');
    });

    await check(`${tag} no page errors`, async () => {
      assert.deepEqual(errors.filter(message => !/ResizeObserver|Failed to fetch|NetworkError/.test(message)), []);
    });
    await context.close();
  }

  // PR #175 review: five regressions. A second synthetic account keeps the counts checked above fixed.
  // QA-REVIEW-PC has one 150% screen, a bookmarks at the 그뚠뎃 minimum width, an older habit window
  // (read-only), retired 버킷리스트 copies under the standard ID and another ID, requests to them, an
  // applied habit request (history kept) and a device theme request rejected with conflict.
  {
    const authApi = `http://127.0.0.1:${authPort}/identitytoolkit.googleapis.com/v1`;
    const post = (path, body) => fetch(`${authApi}/${path}?key=demo-key`, {
      method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(body),
    }).then(response => response.json());
    const reviewEmail = `qa-${randomUUID().slice(0, 8)}@example.test`;
    const reviewPassword = 'qa-password-' + randomUUID().slice(0, 8);
    const { localId: reviewUid } = await post('accounts:signUp', { email: reviewEmail, password: reviewPassword, returnSecureToken: true });
    const reviewSession = await post('accounts:signInWithPassword', { email: reviewEmail, password: reviewPassword, returnSecureToken: true });
    assert.ok(reviewSession.idToken, 'review account sign-in');
    const reviewer = client(reviewUid);
    const rpcId = hexId();
    const rpcRef = doc(reviewer, 'users', reviewUid, 'devices', rpcId);
    const seed = writeBatch(reviewer);
    seed.set(rpcRef, device('windows', { reportedName: 'QA-REVIEW-PC', widgetCount: 8, displayCount: 1 }));
    seed.set(doc(rpcRef, 'displays', 'scr-hidpi-000001'), {
      schemaVersion: 1, name: 'DISPLAY1', primary: true, bounds: { x: 0, y: 0, width: 3840, height: 2160 },
      workArea: { x: 0, y: 0, width: 3840, height: 2100 }, scale: 1.5, updatedAt: serverTimestamp(),
    });
    seed.set(doc(rpcRef, 'widgets', 'clock'), widget({ x: 60, y: 60, width: 320, height: 240 }));
    seed.set(doc(rpcRef, 'widgets', 'bookmarks'), widget({ kind: 'bookmarks', x: 900, y: 300, width: 240, height: 260 }));
    seed.set(doc(rpcRef, 'widgets', 'habit'), widget({ kind: 'habit', x: 1600, y: 300, width: 300, height: 260, items: [] }));
    seed.set(doc(rpcRef, 'widgets', 'bucket'), widget({ kind: 'bucket', x: 600, y: 900, items: [] }));
    seed.set(doc(rpcRef, 'widgets', 'bucket-copy'), widget({ kind: 'bucket', x: 1200, y: 900, items: [] }));
    seed.set(doc(rpcRef, 'widgets', 'dock'), widget({ kind: 'dock', x: 0, y: 600, items: [] }));
    seed.set(doc(rpcRef, 'widgets', 'calendar'), widget({ kind: 'calendar', x: 400, y: 600, items: [] }));
    seed.set(doc(rpcRef, 'widgets', 'market'), widget({ kind: 'market', x: 800, y: 600, items: [] }));
    const edgeId = hexId();
    const edgeRef = doc(reviewer, 'users', reviewUid, 'devices', edgeId);
    seed.set(edgeRef, device('windows', { reportedName: 'QA-EDGE-PC', widgetCount: 8, displayCount: 2 }));
    seed.set(doc(edgeRef, 'displays', 'scr-edge-125-001'), {
      schemaVersion: 1, name: 'DISPLAY1', primary: true, bounds: { x: 0, y: 0, width: 1500, height: 1000 },
      workArea: { x: 0, y: 0, width: 1500, height: 960 }, scale: 1.25, updatedAt: serverTimestamp(),
    });
    seed.set(doc(edgeRef, 'displays', 'scr-edge-150-002'), {
      schemaVersion: 1, name: 'DISPLAY2', primary: false, bounds: { x: 1500, y: 0, width: 1500, height: 1050 },
      workArea: { x: 1500, y: 0, width: 1500, height: 1050 }, scale: 1.5, updatedAt: serverTimestamp(),
    });
    // DISPLAY1 work area is 1200 × 768 DIP; the usage widget touches its right edge.
    seed.set(doc(edgeRef, 'widgets', 'usage'), widget({ kind: 'usage', x: 880, y: 40, width: 320, height: 240, items: [] }));
    seed.set(doc(edgeRef, 'widgets', 'todo-planner'), widget({ kind: 'todo-planner', x: 40, y: 400, width: 300, height: 300, items: [] }));
    // An absolute placement (no screen name) in primary DIP, also at the right edge of DISPLAY1.
    seed.set(doc(edgeRef, 'widgets', 'bookmarks'), widget({ kind: 'bookmarks', monitor: null, x: 880, y: 300, width: 320, height: 240, items: [] }));
    seed.set(doc(edgeRef, 'widgets', 'system'), widget({ kind: 'system', x: 600, y: 150, width: 320, height: 240, items: [] }));
    seed.set(doc(edgeRef, 'widgets', 'memo-workspace'), widget({ kind: 'memo-workspace', x: 600, y: 160, width: 320, height: 240, items: [] }));
    // At the right edge of the 150% DISPLAY2 work area (1000 DIP), clear of the other widgets' outlines.
    seed.set(doc(edgeRef, 'widgets', 'calculator'), widget({ kind: 'calculator', monitor: 'DISPLAY2', x: 680, y: 400, width: 320, height: 240, items: [] }));
    // DISPLAY2 work area is 1000 × 700 DIP.
    seed.set(doc(edgeRef, 'widgets', 'clock'), widget({ monitor: 'DISPLAY2', x: 0, y: 0, width: 900, height: 300 }));
    seed.set(doc(edgeRef, 'widgets', 'habit-daily'), widget({ kind: 'habit-daily', monitor: 'DISPLAY2', x: 0, y: 400, width: 300, height: 280, items: [] }));
    await seed.commit();
    const applyFor = async (requestId) => {
      const started = await startChangeRequest(reviewer, reviewUid, rpcId, requestId);
      assert.equal(started.state, 'started');
      const request = started.request;
      const widgetRef = doc(rpcRef, 'widgets', request.widgetId);
      const current = (await getDoc(widgetRef)).data();
      const batch = writeBatch(reviewer);
      batch.set(widgetRef, { ...current, ...request.changes, version: request.baseVersion + 1, updatedAt: serverTimestamp() });
      markChangeRequestApplied(batch, changeRequestRef(reviewer, reviewUid, rpcId, requestId), request);
      await batch.commit();
    };
    const habitDone = await submitChangeRequest(reviewer, reviewUid, rpcId, { target: 'widget', widgetId: 'habit', baseVersion: 1, changes: { opacity: 70 } });
    await applyFor(habitDone.requestId);
    await submitChangeRequest(reviewer, reviewUid, rpcId, { target: 'widget', widgetId: 'bucket', baseVersion: 1, changes: { opacity: 60 } });
    await submitChangeRequest(reviewer, reviewUid, rpcId, { target: 'widget', widgetId: 'bucket-copy', baseVersion: 1, changes: { opacity: 60 } });
    const themeRejected = await submitChangeRequest(reviewer, reviewUid, rpcId, { target: 'device', baseVersion: 0, changes: { theme: 'paper' } });
    await startChangeRequest(reviewer, reviewUid, rpcId, themeRejected.requestId);
    await rejectChangeRequest(reviewer, reviewUid, rpcId, themeRejected.requestId, 'conflict');
    const requestsFor = async (widgetId) => (await getDocs(query(collection(rpcRef, 'changeRequests'), where('widgetId', '==', widgetId)))).docs.map(entry => entry.data());
    const pendingFor = async (widgetId) => (await requestsFor(widgetId)).find(entry => entry.status === 'pending');

    const { context, page, errors } = await newPage(1440, 1000);
    await signIn(page, { uid: reviewUid, email: reviewEmail, session: reviewSession });
    const shapes = page.locator('svg[role="group"] g[role="button"]');
    const openDetail = async () => {
      await page.goto(detail(rpcId), { waitUntil: 'domcontentloaded' }); await settled(page);
      await page.locator('svg[role="group"]').waitFor({ timeout: 30_000 });
    };

    await check('review 175-5: retired copies and their requests count the same on the list, overview, detail and diagnostics', async () => {
      await page.goto(`${baseUrl}/propig/manage/devices`, { waitUntil: 'domcontentloaded' }); await settled(page);
      const card = page.locator('a', { hasText: 'QA-REVIEW-PC' });
      await card.getByText('위젯 2개 · 읽기 전용 1개').waitFor({ timeout: 30_000 });
      await card.getByText('확인 필요 1건').waitFor({ timeout: 15_000 });
      assert.ok(!(await card.innerText()).includes('반영 중'), 'requests to 버킷리스트 copies are not counted as waiting');
      await page.goto(`${baseUrl}/propig/manage`, { waitUntil: 'domcontentloaded' }); await settled(page);
      await page.getByText('연결된 기기').first().waitFor({ timeout: 30_000 });
      await page.waitForFunction(() => !document.body.innerText.includes('…'), null, { timeout: 20_000 }).catch(() => {});
      assert.match(await page.locator('#content-area').innerText(), /대기 중 요청\s*0/, 'overview waiting count without 버킷리스트');
      await openDetail();
      const text = await page.locator('#content-area').innerText();
      assert.match(text, /위젯 배치 2개 · 읽기 전용 1개/);
      assert.ok(!text.includes('버킷리스트'), 'detail shows no 버킷리스트');
      assert.doesNotMatch(text, /국내 증시|market/i, 'no entry for the retired widget, even with a saved copy');
      assert.equal(await page.getByRole('button', { name: '달력', exact: true }).count(), 0);
      assert.equal(await page.getByRole('button', { name: '바로가기 독', exact: true }).count(), 0);
      assert.equal(await shapes.count(), 2, 'clock and bookmarks are editable; the older habit window is not');
      assert.match(await page.locator('#activity').innerText(), /습관 트래커/, 'the older habit request history stays');
      await page.goto(`${baseUrl}/propig/manage/diagnostics`, { waitUntil: 'domcontentloaded' }); await settled(page);
      await page.getByText('QA-REVIEW-PC — 요청 2건').waitFor({ timeout: 30_000 });
      assert.ok(!(await page.locator('#content-area').innerText()).includes('버킷리스트'), 'diagnostics shows no 버킷리스트');
    });

    await check('review 175-2: 확인 필요 opens the rejected device request and its reason', async () => {
      await openDetail();
      await page.getByRole('button', { name: /확인 필요 1건/ }).click();
      const activity = page.locator('#activity');
      await activity.getByRole('button', { name: /확인 필요/, pressed: true }).waitFor({ timeout: 5_000 });
      assert.equal(await activity.locator('ol > li').count(), 1, 'only the request the summary counted');
      assert.match(await activity.locator('ol').innerText(), /기기 설정[\s\S]*거절됨[\s\S]*먼저 바뀌었습니다/);
      assert.equal(await page.getByText('조건에 맞는 위젯이 없습니다').count(), 0, 'not an empty widget filter');
    });

    await check('review 175-1: a quick lock keeps the unsent option edits', async () => {
      await openDetail();
      await page.locator('ul[aria-label="위젯과 요청 상태"] button', { hasText: '시계·날씨·달력' }).first().click();
      const form = page.locator('form', { has: page.getByRole('heading', { name: '시계·날씨·달력 옵션' }) });
      await form.locator('input[type="range"]').fill('55');
      await page.getByRole('button', { name: '시계·날씨·달력 더 보기' }).click();
      await page.getByRole('menuitem', { name: '위치 잠금' }).click();
      await page.getByText('잠금을 요청했습니다.').waitFor({ timeout: 15_000 });
      await form.getByRole('checkbox', { name: /위치 잠금/ }).waitFor();
      await page.waitForFunction(() => document.querySelector('form input[type="checkbox"]:checked') !== null, null, { timeout: 5_000 }).catch(() => {});
      assert.deepEqual((await pendingFor('clock')).changes, { locked: true });
      assert.equal(await form.locator('input[type="range"]').inputValue(), '55', 'the unsent opacity stays');
      assert.equal(await form.getByRole('checkbox', { name: /위치 잠금/ }).isChecked(), true, 'the form shows the lock that was sent');
      await form.getByRole('button', { name: '옵션 요청 보내기' }).click();
      await page.getByText(/시계·날씨·달력 옵션 요청을 보냈습니다/).waitFor({ timeout: 15_000 });
      await new Promise(resolve => setTimeout(resolve, 800));
      assert.deepEqual((await pendingFor('clock')).changes, { locked: true, opacity: 55 });
    });

    await check('review 175-3: size edits stop at the 그뚠뎃 minimum (240 × 230) on a 150% screen', async () => {
      await openDetail();
      const bookmarks = page.locator('svg[role="group"] g[aria-label^="스마트 북마크"]');
      await bookmarks.focus();
      await openPrecise(page);
      await page.getByRole('button', { name: '너비 −' }).click();
      await page.getByText(/240 × 230보다 작게 만들 수 없/).first().waitFor({ timeout: 5_000 });
      assert.equal(await page.getByText(/스마트 북마크 초안/).count(), 0, 'no draft below the minimum width');
      await bookmarks.focus();
      await page.keyboard.press('Shift+ArrowLeft');
      assert.equal(await page.getByText(/스마트 북마크 초안/).count(), 0, 'the keyboard stops at the minimum width too');
      for (let step = 0; step < 4; step++) await page.keyboard.press('Shift+ArrowUp');
      await page.getByText(/스마트 북마크 초안: DISPLAY1 · 900, 300 · 240 × 230/).first().waitFor({ timeout: 5_000 });
      await page.keyboard.press('Enter');
      await page.getByText(/스마트 북마크 위치·크기 요청을 보냈습니다/).waitFor({ timeout: 15_000 });
      assert.deepEqual((await pendingFor('bookmarks')).changes, { height: 230 });
    });

    await check('review 175-4: a lock that arrives ends the open placement draft', async () => {
      const bookmarks = page.locator('svg[role="group"] g[aria-label^="스마트 북마크"]');
      await bookmarks.focus();
      await page.keyboard.press('ArrowRight');
      await page.getByText(/스마트 북마크 초안: DISPLAY1 · 910, 300/).first().waitFor({ timeout: 5_000 });
      const lock = await submitChangeRequest(reviewer, reviewUid, rpcId, { target: 'widget', widgetId: 'bookmarks', baseVersion: 1, changes: { locked: true } });
      await applyFor(lock.requestId);
      await page.getByText(/초안을 지웠습니다/).waitFor({ timeout: 15_000 });
      assert.equal(await page.getByRole('button', { name: '요청 보내기', exact: true }).count(), 0, 'no send button for the dropped draft');
      const before = (await requestsFor('bookmarks')).length;
      await bookmarks.focus();
      await page.keyboard.press('Enter');
      await new Promise(resolve => setTimeout(resolve, 1000));
      assert.equal((await requestsFor('bookmarks')).length, before, 'Enter sends nothing');
      assert.equal((await pendingFor('bookmarks')), undefined, 'no pending request after the lock');
    });

    const openEdge = async () => {
      await page.goto(detail(edgeId), { waitUntil: 'domcontentloaded' }); await settled(page);
      await page.locator('svg[role="group"]').waitFor({ timeout: 30_000 });
    };
    const edgeRequests = async (widgetId) => (await getDocs(query(collection(edgeRef, 'changeRequests'), where('widgetId', '==', widgetId)))).docs.map(entry => entry.data());
    const edgePending = async (widgetId) => (await edgeRequests(widgetId)).find(entry => entry.status === 'pending');

    await check('review 175-6: an option set back to its value follows the pending request again', async () => {
      await openEdge();
      await page.locator('ul[aria-label="위젯과 요청 상태"] button', { hasText: '할 일 일정표' }).first().click();
      const form = page.locator('form', { has: page.getByRole('heading', { name: '할 일 일정표 옵션' }) });
      const range = form.locator('input[type="range"]');
      await range.fill('55');
      await range.fill('90');
      // Another writer (a second tab) sends opacity 80 and always-on-top.
      await submitChangeRequest(reviewer, reviewUid, edgeId, { target: 'widget', widgetId: 'todo-planner', baseVersion: 1, changes: { opacity: 80, layer: 'topmost' } });
      await page.waitForFunction(() => {
        const form = [...document.querySelectorAll('form')].find(element => element.textContent?.includes('할 일 일정표 옵션'));
        return form?.querySelector('input[type="range"]')?.value === '80';
      }, null, { timeout: 15_000 });
      assert.equal(await form.getByRole('checkbox', { name: /항상 위/ }).isChecked(), true, 'the untouched layer follows too');
      await form.getByRole('button', { name: '옵션 요청 보내기' }).click();
      await page.getByText(/달라진 옵션이 없습니다/).waitFor({ timeout: 10_000 });
      assert.deepEqual((await edgePending('todo-planner')).changes, { opacity: 80, layer: 'topmost' }, 'the other writer\'s 80 is kept');
    });

    await check('review 175-7: previews and requests are what 그뚠뎃 applies (work area, pixel grid, widget minimum)', async () => {
      await openEdge();
      // 125%: the usage widget already touches the right edge of the 1200 DIP work area.
      const usage = page.locator('svg[role="group"] g[aria-label^="AI 사용량"]');
      await usage.focus();
      await page.keyboard.press('ArrowRight');
      await page.getByText(/작업 영역 끝에 있어 더 옮길 수 없습니다/).first().waitFor({ timeout: 5_000 });
      await openPrecise(page);
      await page.getByRole('button', { name: '오른쪽으로' }).click();
      assert.equal(await page.getByText(/AI 사용량 초안/).count(), 0, 'no draft past the work area (890 would be placed at 880)');
      assert.equal(await page.getByRole('button', { name: '요청 보내기', exact: true }).count(), 0);

      // 150%: dragging the clock's resize handle far right stops at the 1000 DIP work area width.
      const clock = page.locator('svg[role="group"] g[aria-label^="시계·날씨·달력"]');
      await clock.focus();
      const handle = clock.locator('rect[aria-hidden="true"]');
      await handle.waitFor();
      const box = await handle.boundingBox();
      await page.mouse.move(box.x + box.width / 2, box.y + box.height / 2);
      await page.mouse.down();
      await page.mouse.move(box.x + box.width / 2 + 120, box.y + box.height / 2, { steps: 8 });
      await page.mouse.up();
      await page.getByText(/시계·날씨·달력 위치·크기 요청을 보냈습니다/).waitFor({ timeout: 15_000 });
      assert.deepEqual((await edgePending('clock')).changes, { width: 1000 }, 'width stops at the 150% work area (not 1010 or more)');

      // The habit tracker window cannot be smaller than 260 × 250.
      const tracker = page.locator('svg[role="group"] g[aria-label^="습관 트래커"]');
      await tracker.focus();
      for (let step = 0; step < 6; step++) await page.keyboard.press('Shift+ArrowLeft');
      for (let step = 0; step < 5; step++) await page.keyboard.press('Shift+ArrowUp');
      await page.getByText(/습관 트래커 초안: DISPLAY2 · 0, 400 · 260 × 250/).first().waitFor({ timeout: 5_000 });
      await page.keyboard.press('Enter');
      await page.getByText(/습관 트래커 위치·크기 요청을 보냈습니다/).waitFor({ timeout: 15_000 });
      assert.deepEqual((await edgePending('habit-daily')).changes, { width: 260, height: 250 });
    });

    await check('review 175-8: a draft follows the selection and a pending lock', async () => {
      await openEdge();
      const clock = page.locator('svg[role="group"] g[aria-label^="시계·날씨·달력"]');
      await clock.focus();
      await page.keyboard.press('ArrowDown');
      await page.getByText(/시계·날씨·달력 초안: DISPLAY2 · 0, 10/).first().waitFor({ timeout: 5_000 });
      await page.locator('ul[aria-label="위젯과 요청 상태"] button', { hasText: '할 일 일정표' }).first().click();
      await page.getByText(/다른 위젯을 골라 시계·날씨·달력 초안을 지웠습니다/).waitFor({ timeout: 5_000 });
      assert.equal(await page.getByRole('button', { name: '요청 보내기', exact: true }).count(), 0, 'no send button for the clock draft');
      const before = (await edgeRequests('clock')).length;
      await clock.focus();
      await page.keyboard.press('Enter');
      await new Promise(resolve => setTimeout(resolve, 1000));
      assert.equal((await edgeRequests('clock')).length, before, 'Enter on the clock sends nothing');
      assert.deepEqual((await edgePending('clock')).changes, { width: 1000 });

      // A lock waiting in the pending request blocks placement edits before the device applies it.
      await page.getByRole('button', { name: '시계·날씨·달력 더 보기' }).click();
      await page.getByRole('menuitem', { name: '위치 잠금' }).click();
      await page.getByText('잠금을 요청했습니다.').waitFor({ timeout: 15_000 });
      await new Promise(resolve => setTimeout(resolve, 800));
      assert.deepEqual((await edgePending('clock')).changes, { width: 1000, locked: true });
      await clock.focus();
      await page.keyboard.press('ArrowDown');
      await page.getByText(/잠금 요청이 기기에서 대기 중이라 옮길 수 없습니다/).first().waitFor({ timeout: 5_000 });
      assert.equal(await page.getByText(/시계·날씨·달력 초안/).count(), 0, 'no draft under a pending lock');
      await page.keyboard.press('Enter');
      await new Promise(resolve => setTimeout(resolve, 1000));
      assert.deepEqual((await edgePending('clock')).changes, { width: 1000, locked: true }, 'the pending lock is not replaced by a lock and a move');
    });

    await check('review 175-10: an absolute placement (no screen name) follows the same 그뚠뎃 fit', async () => {
      await openEdge();
      const bookmarks = page.locator('svg[role="group"] g[aria-label^="스마트 북마크"]');
      await bookmarks.focus();
      await page.keyboard.press('ArrowRight');
      await page.getByText(/스마트 북마크 위젯이 화면 작업 영역 끝에 있어 더 옮길 수 없습니다/).first().waitFor({ timeout: 5_000 });
      assert.equal(await page.getByText(/스마트 북마크 초안/).count(), 0, 'no draft at x 890 (그뚠뎃 places it at 880)');
      assert.equal((await edgeRequests('bookmarks')).length, 0, 'nothing sent');
    });

    await check('review 175-11: a pending width from another writer fits the draft and the request again', async () => {
      await openEdge();
      const system = page.locator('svg[role="group"] g[aria-label^="시스템 정보"]');
      await system.focus();
      await page.keyboard.press('ArrowRight');
      await page.getByText(/시스템 정보 초안: DISPLAY1 · 610, 150 · 320 × 240/).first().waitFor({ timeout: 5_000 });
      // Another writer widens the system to 800 before this draft is sent. In the 1200 DIP work area x can be at most 400.
      await submitChangeRequest(reviewer, reviewUid, edgeId, { target: 'widget', widgetId: 'system', baseVersion: 1, changes: { width: 800 } });
      await page.getByText(/시스템 정보 초안: DISPLAY1 · 400, 150 · 800 × 240/).first().waitFor({ timeout: 15_000 });
      await system.focus();
      await page.keyboard.press('Enter');
      await page.getByText(/시스템 정보 위치·크기 요청을 보냈습니다/).waitFor({ timeout: 15_000 });
      const pending = await edgePending('system');
      assert.equal(pending.changes.width, 800, 'the other writer\'s width stays');
      assert.equal(pending.changes.x, 400, 'x is what 그뚠뎃 applies with that width (not 609.6)');
    });

    await check('review 175-12: only the axes the user changed are sent; fitting runs on the latest pending request', async () => {
      await openEdge();
      // Writer B's height 300.4 arrives; on the 125% grid the draft shows it as 300.8.
      await submitChangeRequest(reviewer, reviewUid, edgeId, { target: 'widget', widgetId: 'memo-workspace', baseVersion: 1, changes: { height: 300.4 } });
      const memo = page.locator('svg[role="group"] g[aria-label^="메모장"]');
      await memo.focus();
      await page.keyboard.press('ArrowRight');
      await page.getByText(/메모장 초안: DISPLAY1 · 610, 160 · 320 × 301/).first().waitFor({ timeout: 15_000 });
      // Writer A presses Enter; its transaction is held after A computed what to send. Writer B then
      // sends width 800 and height 500, and A's transaction reads that.
      await page.evaluate(() => { window.__holdTxn = true; });
      await memo.focus();
      await page.keyboard.press('Enter');
      await page.waitForFunction(() => window.__held > 0, null, { timeout: 10_000 });
      await submitChangeRequest(reviewer, reviewUid, edgeId, { target: 'widget', widgetId: 'memo-workspace', baseVersion: 1, changes: { width: 800, height: 500 } });
      await page.evaluate(() => window.__releaseTxn());
      await page.getByText(/메모장 위치·크기 요청을 보냈습니다/).waitFor({ timeout: 15_000 });
      assert.deepEqual((await edgePending('memo-workspace')).changes, { width: 800, height: 500, x: 400 },
        'B\'s height 500 stays (not the 300.8 A saw), and x is fitted to the 800 width (1200 − 800)');
    });

    // Width only, at the right edge of the 125% work area (x 880 · width 320 ends at 1200 DIP). The screen
    // shows the wider widget pulled left (x 870.4), but only the width is the user's; another writer's x
    // that lands before the transaction reads must stay.
    const widthRace = async (widgetId, widen, otherX = 600) => {
      await page.evaluate(() => { window.__holdTxn = true; });
      await widen();
      await page.waitForFunction(() => window.__held > 0, null, { timeout: 10_000 });
      await submitChangeRequest(reviewer, reviewUid, edgeId, { target: 'widget', widgetId, baseVersion: 1, changes: { x: otherX } });
      await page.evaluate(() => window.__releaseTxn());
      await page.getByText(new RegExp(`${widgetId === 'usage' ? 'AI 사용량' : '계산기'} 위치·크기 요청을 보냈습니다`)).waitFor({ timeout: 15_000 });
      return (await edgePending(widgetId)).changes;
    };

    await check('review 175-13: a keyboard width change keeps the x another writer sent before the read', async () => {
      await openEdge();
      const usage = page.locator('svg[role="group"] g[aria-label^="AI 사용량"]');
      await usage.focus();
      await page.keyboard.press('Shift+ArrowRight');
      await page.getByText(/AI 사용량 초안: DISPLAY1 · 870, 40 · 330 × 240/).first().waitFor({ timeout: 5_000 });
      const changes = await widthRace('usage', async () => { await usage.focus(); await page.keyboard.press('Enter'); });
      assert.deepEqual(changes, { x: 600, width: 329.6 }, 'x 600 from the other writer, the width the user set (330 on the 125% grid)');
    });

    await check('review 175-14: a corner-handle width change keeps the x another writer sent before the read', async () => {
      await openEdge();
      const calculator = page.locator('svg[role="group"] g[aria-label^="계산기"]');
      await calculator.focus();
      const handle = calculator.locator('rect[aria-hidden="true"]');
      await handle.evaluate(element => element.scrollIntoView({ block: 'center' }));
      const box = await handle.boundingBox();
      await page.mouse.move(box.x + box.width / 2, box.y + box.height / 2);
      await page.mouse.down();
      await page.mouse.move(box.x + box.width / 2 + 30, box.y + box.height / 2, { steps: 6 });
      const changes = await widthRace('calculator', () => page.mouse.up(), 500);
      assert.equal(changes.x, 500, 'x 500 from the other writer stays (not the x the preview pulled left)');
      assert.ok(changes.width > 320, `the user's wider width is sent (${changes.width})`);
      assert.equal(changes.height, undefined, 'the height was not changed');
    });

    await check('review 175-9: copy integrity uses the raw copies; a removed 버킷리스트 copy\'s request stays hidden', async () => {
      const diagnosticsSummary = async () => {
        await page.goto(`${baseUrl}/propig/manage/diagnostics`, { waitUntil: 'domcontentloaded' }); await settled(page);
        const summary = page.getByText(/^QA-REVIEW-PC — 요청 \d+건$/);
        await summary.waitFor({ timeout: 30_000 });
        await page.getByRole('heading', { name: /오래되었거나 맞지 않는 위젯 사본 \d+건/ }).waitFor({ timeout: 20_000 });
        return { summary: await summary.innerText(), text: await page.locator('#content-area').innerText() };
      };
      const before = await diagnosticsSummary();
      assert.ok(!/QA-REVIEW-PC · 기기가 보고한 위젯 수/.test(before.text), 'reported 8 and uploaded 8 copies are not a mismatch');
      // A normal sync removes the retired copy stored under another ID (emulator admin, as a device batch would).
      const name = `projects/${projectId}/databases/pppp/documents/users/${reviewUid}/devices/${rpcId}/widgets/bucket-copy`;
      const removed = await fetch(`http://127.0.0.1:${firestorePort}/v1/${name}`, { method: 'DELETE', headers: { Authorization: 'Bearer owner' } });
      assert.equal(removed.status, 200, 'remove the bucket-copy copy');
      await updateDoc(rpcRef, { widgetCount: 7 });
      const after = await diagnosticsSummary();
      assert.equal(after.summary, before.summary, 'the request to the removed copy does not come back in the history');
      assert.ok(!/QA-REVIEW-PC · 기기가 보고한 위젯 수/.test(after.text), 'reported 7 and uploaded 7 copies are not a mismatch');
      await page.goto(`${baseUrl}/propig/manage/devices`, { waitUntil: 'domcontentloaded' }); await settled(page);
      const card = page.locator('a', { hasText: 'QA-REVIEW-PC' });
      await card.getByText('위젯 2개 · 읽기 전용 1개').waitFor({ timeout: 30_000 });
      await card.getByText(/반영 중 \d+건/).waitFor({ timeout: 15_000 });
      assert.match(await card.innerText(), /반영 중 1건/, 'only the clock request waits; the bucket-copy request is not counted');
      await openDetail();
      assert.ok(!(await page.locator('#activity').innerText()).includes('닫힌 위젯'), 'no closed-widget entry for the retired copy');
    });

    // PR #175 review (3f4943c): pointer axes, an explicit revert, mixed DPI and screens that vanish.
    // QA-MIX-PC: DISPLAY1 at 125% (work area 1200 × 768 DIP) and DISPLAY2 at 150% to its right (1000 × 700 DIP).
    const mixId = hexId();
    const mixRef = doc(reviewer, 'users', reviewUid, 'devices', mixId);
    {
      const mix = writeBatch(reviewer);
      mix.set(mixRef, device('windows', { reportedName: 'QA-MIX-PC', widgetCount: 5, displayCount: 2 }));
      mix.set(doc(mixRef, 'displays', 'scr-mix-125-0001'), {
        schemaVersion: 1, name: 'DISPLAY1', primary: true, bounds: { x: 0, y: 0, width: 1500, height: 1000 },
        workArea: { x: 0, y: 0, width: 1500, height: 960 }, scale: 1.25, updatedAt: serverTimestamp(),
      });
      mix.set(doc(mixRef, 'displays', 'scr-mix-150-0002'), {
        schemaVersion: 1, name: 'DISPLAY2', primary: false, bounds: { x: 1500, y: 0, width: 1500, height: 1050 },
        workArea: { x: 1500, y: 0, width: 1500, height: 1050 }, scale: 1.5, updatedAt: serverTimestamp(),
      });
      mix.set(doc(mixRef, 'widgets', 'clock'), widget({ x: 100, y: 60, width: 320, height: 240 }));
      mix.set(doc(mixRef, 'widgets', 'todo-planner'), widget({ kind: 'todo-planner', x: 100, y: 420, width: 300, height: 300, items: [] }));
      mix.set(doc(mixRef, 'widgets', 'memo-workspace'), widget({ kind: 'memo-workspace', x: 600, y: 60, width: 320, height: 240, items: [] }));
      // At the right edge of DISPLAY1, so a wide handle drag reaches over the 150% DISPLAY2.
      mix.set(doc(mixRef, 'widgets', 'calculator'), widget({ kind: 'calculator', x: 880, y: 420, width: 320, height: 240, items: [] }));
      mix.set(doc(mixRef, 'widgets', 'usage'), widget({ kind: 'usage', monitor: 'DISPLAY2', x: 100, y: 100, width: 320, height: 240, items: [] }));
      await mix.commit();
    }
    // The memo's pending move to 609.6 (one step right on the 125% grid); the usage's pending opacity.
    await submitChangeRequest(reviewer, reviewUid, mixId, { target: 'widget', widgetId: 'memo-workspace', baseVersion: 1, changes: { x: 609.6 } });
    await submitChangeRequest(reviewer, reviewUid, mixId, { target: 'widget', widgetId: 'usage', baseVersion: 1, changes: { opacity: 80 } });
    const mixPending = async (widgetId) => (await getDocs(query(collection(mixRef, 'changeRequests'), where('widgetId', '==', widgetId))))
      .docs.map(entry => entry.data()).find(entry => entry.status === 'pending');
    const openMix = async () => {
      await page.goto(detail(mixId), { waitUntil: 'domcontentloaded' });
      await page.locator('svg[role="group"]').waitFor({ timeout: 30_000 });
    };
    const mixShape = (name) => page.locator(`svg[role="group"] g[aria-label^="${name}"]`);
    // Presses at the centre of `target` and moves by (dx, 0) in CSS pixels; the transaction is held from
    // the release until another writer's change lands.
    const horizontalRace = async (target, dx, widgetId, label, other) => {
      await target.evaluate(element => element.scrollIntoView({ block: 'center' }));
      const box = await target.boundingBox();
      await page.mouse.move(box.x + box.width / 2, box.y + box.height / 2);
      await page.mouse.down();
      await page.mouse.move(box.x + box.width / 2 + dx, box.y + box.height / 2, { steps: 6 });
      await page.evaluate(() => { window.__holdTxn = true; });
      await page.mouse.up();
      await page.waitForFunction(() => window.__held > 0, null, { timeout: 10_000 });
      await submitChangeRequest(reviewer, reviewUid, mixId, { target: 'widget', widgetId, baseVersion: 1, changes: other });
      await page.evaluate(() => window.__releaseTxn());
      await page.getByText(new RegExp(`${label} 위치·크기 요청을 보냈습니다`)).waitFor({ timeout: 15_000 });
      return (await mixPending(widgetId)).changes;
    };

    await check('review 175-15: a horizontal handle drag sends only the width; another writer\'s height stays', async () => {
      await openMix();
      const clock = mixShape('시계');
      await clock.focus();
      const handle = clock.locator('rect[aria-hidden="true"]');
      const width = (await clock.locator('rect').first().boundingBox()).width;
      const changes = await horizontalRace(handle, Math.round(width * 0.25), 'clock', '시계·날씨·달력', { height: 500 });
      assert.equal(changes.height, 500, `the other writer's height 500 stays (${JSON.stringify(changes)})`);
      assert.ok(changes.width > 320, `the user's wider width is sent (${changes.width})`);
      assert.equal(changes.x, undefined, 'x was not changed');
      assert.equal(changes.y, undefined, 'y was not changed');
    });

    await check('review 175-16: a horizontal body drag sends only x; another writer\'s y stays', async () => {
      await openMix();
      const todo = mixShape('할 일 일정표');
      await todo.focus();
      const body = todo.locator('rect').first();
      const changes = await horizontalRace(body, 40, 'todo-planner', '할 일 일정표', { y: 300 });
      assert.equal(changes.y, 300, `the other writer's y 300 stays (${JSON.stringify(changes)})`);
      assert.ok(changes.x > 100, `the user's x is sent (${changes.x})`);
      assert.equal(changes.width, undefined, 'the width was not changed');
      assert.equal(changes.height, undefined, 'the height was not changed');
    });

    await check('review 175-17: moving a pending move back to the copy sends an explicit revert', async () => {
      await openMix();
      const memo = mixShape('메모장');
      await memo.focus();
      await page.keyboard.press('ArrowLeft');
      await page.getByText(/메모장 초안: DISPLAY1 · 600, 60 · 320 × 240/).first().waitFor({ timeout: 15_000 });
      await memo.focus();
      await page.keyboard.press('Enter');
      await page.getByText(/메모장 위치·크기 요청을 보냈습니다/).waitFor({ timeout: 15_000 });
      assert.deepEqual((await mixPending('memo-workspace')).changes, { x: 600 }, 'the pending x 609.6 is replaced by the copy\'s 600');
    });

    await check('review 175-18: a handle drag over a 150% screen keeps the 125% screen; preview = stored, height kept', async () => {
      await openMix();
      const calculator = mixShape('계산기');
      await calculator.focus();
      const handle = calculator.locator('rect[aria-hidden="true"]');
      await handle.evaluate(element => element.scrollIntoView({ block: 'center' }));
      const width = (await calculator.locator('rect').first().boundingBox()).width;
      const box = await handle.boundingBox();
      await page.mouse.move(box.x + box.width / 2, box.y + box.height / 2);
      await page.mouse.down();
      // 1.2 × the widget's width: the rectangle's centre ends over DISPLAY2.
      await page.mouse.move(box.x + box.width / 2 + width * 1.2, box.y + box.height / 2, { steps: 8 });
      const preview = calculator.locator('rect[data-kind="draft"]');
      const shown = { width: Number(await preview.getAttribute('width')), height: Number(await preview.getAttribute('height')) };
      await page.mouse.up();
      await page.getByText(/계산기 위치·크기 요청을 보냈습니다/).waitFor({ timeout: 15_000 });
      const changes = (await mixPending('calculator')).changes;
      assert.equal(changes.monitor, undefined, `the widget stays on DISPLAY1 (${JSON.stringify(changes)})`);
      assert.equal(changes.height, undefined, 'the height (240) was not changed');
      assert.equal(shown.height, 300, 'the preview keeps 240 DIP at 125% (300 px)');
      assert.ok(Math.abs(changes.width * 1.25 - shown.width) < 0.01, `stored width ${changes.width} DIP at 125% = preview ${shown.width} px`);
      assert.ok(changes.width > 600, `the width is read at the original 125% scale (${changes.width})`);
    });

    await check('review 175-19: screens that vanish while sending leave the slot unchanged and say so', async () => {
      await openMix();
      const usage = mixShape('AI 사용량');
      await usage.focus();
      await page.keyboard.press('ArrowRight');
      await page.getByText(/AI 사용량 초안: DISPLAY2 · 110, 100/).first().waitFor({ timeout: 15_000 });
      await page.evaluate(() => { window.__holdTxn = true; });
      await usage.focus();
      await page.keyboard.press('Enter');
      await page.waitForFunction(() => window.__held > 0, null, { timeout: 10_000 });
      await deleteDoc(doc(mixRef, 'displays', 'scr-mix-125-0001'));
      await deleteDoc(doc(mixRef, 'displays', 'scr-mix-150-0002'));
      await page.locator('svg[role="group"] rect[class*="workArea"]').first().waitFor({ state: 'detached', timeout: 15_000 });
      await page.evaluate(() => window.__releaseTxn());
      await page.getByText(/AI 사용량 위젯을 놓을 화면이 기기에 연결돼 있지 않아/).first().waitFor({ timeout: 15_000 });
      assert.deepEqual((await mixPending('usage')).changes, { opacity: 80 }, 'the pending slot is unchanged');
    });

    await check('review 175 no page errors', async () => {
      assert.deepEqual(errors.filter(message => !/ResizeObserver|Failed to fetch|NetworkError/.test(message)), []);
    });
    await context.close();
  }

  // Design follow-up (공통 디자인 규칙): one-line device header and menu, folded intro, status colors with
  // 다시 보내기, positions in words, the ⋯ menu, named display-item switches, the light/dark toggle, and on
  // phones the options sheet and one-screen layout editing. A third synthetic account keeps counts above fixed.
  {
    const authApi = `http://127.0.0.1:${authPort}/identitytoolkit.googleapis.com/v1`;
    const post = (path, body) => fetch(`${authApi}/${path}?key=demo-key`, {
      method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(body),
    }).then(response => response.json());
    const designEmail = `qa-${randomUUID().slice(0, 8)}@example.test`;
    const designPassword = 'qa-password-' + randomUUID().slice(0, 8);
    const { localId: designUid } = await post('accounts:signUp', { email: designEmail, password: designPassword, returnSecureToken: true });
    const designSession = await post('accounts:signInWithPassword', { email: designEmail, password: designPassword, returnSecureToken: true });
    const designer = client(designUid);
    const pc = hexId();
    const pcDoc = doc(designer, 'users', designUid, 'devices', pc);
    const seed = writeBatch(designer);
    seed.set(pcDoc, device('windows', { reportedName: 'QA-DESIGN-PC', widgetCount: 2, displayCount: 2 }));
    seed.set(doc(pcDoc, 'displays', 'scr-design-main1'), {
      schemaVersion: 1, name: 'DISPLAY1', primary: true, bounds: { x: 0, y: 0, width: 1920, height: 1080 },
      workArea: { x: 0, y: 0, width: 1920, height: 1040 }, scale: 1, updatedAt: serverTimestamp(),
    });
    seed.set(doc(pcDoc, 'displays', 'scr-design-side2'), {
      schemaVersion: 1, name: 'DISPLAY2', primary: false, bounds: { x: 1920, y: 0, width: 1920, height: 1080 },
      workArea: { x: 1920, y: 0, width: 1920, height: 1040 }, scale: 1, updatedAt: serverTimestamp(),
    });
    seed.set(doc(pcDoc, 'widgets', 'clock'), widget({ x: 40, y: 40, width: 320, height: 240, items: ['date', 'weather'] }));
    seed.set(doc(pcDoc, 'widgets', 'memo-workspace'), widget({ kind: 'memo-workspace', monitor: 'DISPLAY2', x: 1500, y: 700, width: 360, height: 300, items: [] }));
    await seed.commit();
    const phone = hexId();
    await setDoc(doc(designer, 'users', designUid, 'devices', phone), device('android', { reportedName: 'QA Design Phone', widgetCount: 1 }));
    await setDoc(doc(designer, 'users', designUid, 'devices', phone, 'widgets', 'summary'), widget({ kind: 'summary', monitor: null, x: 0, y: 0, width: 250, height: 110, items: ['habit', 'todo'] }));
    const refused = await submitChangeRequest(designer, designUid, pc, { target: 'widget', widgetId: 'clock', baseVersion: 1, changes: { opacity: 50 } });
    await startChangeRequest(designer, designUid, pc, refused.requestId);
    await rejectChangeRequest(designer, designUid, pc, refused.requestId, 'conflict');
    const designRequests = async (widgetId) => (await getDocs(query(collection(pcDoc, 'changeRequests'), where('widgetId', '==', widgetId)))).docs.map(entry => entry.data());
    const designPending = async (widgetId) => (await designRequests(widgetId)).find(entry => entry.status === 'pending');
    const colorOf = (locator) => locator.evaluate(element => getComputedStyle(element).color);
    const varOf = (page, name) => page.evaluate(variable => {
      const probe = document.createElement('span');
      probe.style.color = `var(${variable})`;
      document.querySelector('#content-area').appendChild(probe);
      const value = getComputedStyle(probe).color;
      probe.remove();
      return value;
    }, name);

    for (const [width, height, tag] of [[1440, 1000, '1440'], [390, 844, '390']]) {
      const { context, page, errors } = await newPage(width, height);
      await signIn(page, { uid: designUid, email: designEmail, session: designSession });
      const open = async () => {
        await page.goto(detail(pc), { waitUntil: 'domcontentloaded' }); await settled(page);
        await page.getByRole('heading', { name: '기기 테마' }).waitFor({ timeout: 30_000 });
      };

      await check(`design ${tag}: device page header is one line (← 내 기기 and the section menu)`, async () => {
        await open();
        const manageNav = page.getByRole('navigation', { name: '관리 메뉴' });
        assert.equal(await manageNav.getByRole('link').count(), 1, 'only the way back');
        assert.match(await manageNav.innerText(), /내 기기/);
        const sections = page.getByRole('navigation', { name: '기기 상세 구역' });
        const box = await sections.boundingBox();
        assert.ok(box.height < 56, `the section menu is one line (${box.height}px)`);
        const overflows = await sections.evaluate(element => element.scrollWidth > element.clientWidth + 2);
        if (overflows) assert.notEqual(await sections.getAttribute('data-more-end'), null, 'a fading edge shows there is more to scroll');
        else assert.equal(await sections.getAttribute('data-more-end'), null, 'no fading edge when everything fits');
      });

      await check(`design ${tag}: the intro is one line; ⓘ opens the help, shown by itself only once`, async () => {
        await page.evaluate(() => localStorage.removeItem('geuttun-manage-intro-seen'));
        await open();
        const info = page.getByRole('button', { name: '어떻게 반영되나요?' });
        assert.equal(await info.getAttribute('aria-expanded'), 'true', 'first visit: open');
        await open();
        assert.equal(await info.getAttribute('aria-expanded'), 'false', 'next visit: folded');
        await info.click();
        await page.getByText(/7일 안에 받지 못한 요청은 만료되어/).waitFor();
        await info.click();
        assert.equal(await page.getByText(/7일 안에 받지 못한 요청은 만료되어/).count(), 0);
      });

      await check(`design ${tag}: 확인 필요 is orange with 다시 보내기; red stays for removing a device`, async () => {
        if (tag === '390') {
          // The wide run sent it again; refuse it once more for this run.
          const again = await submitChangeRequest(designer, designUid, pc, { target: 'widget', widgetId: 'clock', baseVersion: 1, changes: { opacity: 50 } });
          await startChangeRequest(designer, designUid, pc, again.requestId);
          await rejectChangeRequest(designer, designUid, pc, again.requestId, 'conflict');
        }
        await open();
        const card = page.locator('ul[aria-label="위젯과 요청 상태"] li', { hasText: '시계·날씨·달력' });
        const badge = card.locator('[data-status="rejected"]');
        await badge.waitFor();
        assert.match(await badge.innerText(), /확인 필요/);
        assert.equal(await colorOf(badge), await varOf(page, '--mg-attention'), 'the badge uses the 확인 필요 color');
        assert.notEqual(await colorOf(badge), await varOf(page, '--mg-error'), 'not the error color');
        const remove = page.getByRole('button', { name: '목록에서 빼기' });
        assert.equal(await colorOf(remove), await varOf(page, '--mg-error'), '목록에서 빼기 is red');
        if (tag === '1440') {
          await card.getByRole('button', { name: '시계·날씨·달력 다시 보내기' }).click();
          await card.getByText(/다시 보냈습니다/).waitFor({ timeout: 15_000 });
          assert.deepEqual((await designPending('clock')).changes, { opacity: 50 }, 'the refused change is sent again');
        }
      });

      await check(`design ${tag}: cards say where in words; numbers only on the selected card; ⋯ menu`, async () => {
        await open();
        const cards = page.locator('ul[aria-label="위젯과 요청 상태"]');
        const memo = cards.locator('li', { hasText: '메모장' });
        assert.match(await memo.innerText(), /보조 모니터 · 오른쪽 아래/);
        assert.match(await cards.locator('li', { hasText: '시계·날씨·달력' }).innerText(), /주 모니터 · 왼쪽 위/);
        assert.doesNotMatch(await memo.innerText(), /×/, 'no numbers on a card that is not selected');
        assert.doesNotMatch(await memo.innerText(), /DISPLAY2/, 'no screen codes on the card');
        if (tag === '1440') {
          await memo.locator('button', { hasText: '메모장' }).click();
          await memo.getByText(/DISPLAY2 · 1500, 700 · 360 × 300/).waitFor();
          const more = page.getByRole('button', { name: '메모장 더 보기' });
          await more.click();
          await page.getByRole('menu', { name: '메모장 동작' }).waitFor();
          await page.keyboard.press('Escape');
          assert.equal(await page.getByRole('menu').count(), 0, 'Escape closes the menu');
          assert.equal(await more.evaluate(element => element === document.activeElement), true, 'focus returns to ⋯');
          await more.click();
          await page.getByRole('menuitem', { name: '위치 잠금' }).click();
          await memo.getByText('잠금을 요청했습니다.').waitFor({ timeout: 15_000 });
          assert.deepEqual((await designPending('memo-workspace')).changes, { locked: true });
        }
      });

      await check(`design ${tag}: display items are named switches; no free-text keys`, async () => {
        await open();
        await page.locator('ul[aria-label="위젯과 요청 상태"] button', { hasText: '시계·날씨·달력' }).first().click();
        if (tag === '390') await page.getByRole('dialog', { name: '위젯 옵션' }).waitFor();
        const form = page.locator('form', { has: page.getByRole('heading', { name: '시계·날씨·달력 옵션' }) });
        await form.waitFor();
        for (const name of ['날짜', '현재 날씨', '7일 예보']) await form.getByRole('checkbox', { name, exact: true }).waitFor();
        assert.equal(await form.getByRole('checkbox', { name: '날짜', exact: true }).isChecked(), true);
        assert.equal(await form.getByRole('checkbox', { name: '7일 예보' }).isChecked(), false);
        assert.equal(await form.getByLabel('추가할 항목 키').count(), 0, 'no free-text keys: 그뚠뎃 rejects a request with a part it does not know');
        assert.doesNotMatch(await form.innerText(), /\bweather\b/, 'no internal keys on screen');
        if (tag === '1440') {
          await form.getByRole('checkbox', { name: '7일 예보' }).check();
          await form.getByRole('button', { name: '옵션 요청 보내기' }).click();
          await page.getByText(/시계·날씨·달력 옵션 요청을 보냈습니다/).waitFor({ timeout: 15_000 });
          await new Promise(resolve => setTimeout(resolve, 800));
          assert.deepEqual((await designPending('clock')).changes.items, ['date', 'weather', 'forecast'], 'items in 그뚠뎃 order');
        }
      });

      if (tag === '390') {
        await check('design 390: widgets first; options open as a bottom sheet that Escape closes', async () => {
          await open();
          const widgets = await page.locator('#widgets').boundingBox();
          const layout = await page.locator('#layout').boundingBox();
          assert.ok(widgets.y < layout.y, 'the widget list comes before the layout');
          await page.locator('ul[aria-label="위젯과 요청 상태"] button', { hasText: '메모장' }).first().click();
          const sheet = page.getByRole('dialog', { name: '위젯 옵션' });
          await sheet.waitFor();
          assert.equal(await sheet.getAttribute('aria-modal'), 'true');
          await sheet.getByRole('heading', { name: '메모장 옵션' }).waitFor();
          await page.waitForTimeout(400); // the sheet finishes rising before contrast is measured
          await noOverflow(page, 'options sheet');
          await contrast(page, 'options sheet');
          await page.keyboard.press('Escape');
          await sheet.waitFor({ state: 'detached' });
        });

        await check('design 390: 배치 편집 opens one screen at a time, large', async () => {
          await open();
          assert.equal(await page.locator('svg[role="group"]').count(), 0, 'the minimap waits for 배치 편집');
          await page.getByRole('button', { name: '배치 편집' }).click();
          const svg = page.locator('svg[role="group"]');
          await svg.waitFor();
          const picker = page.getByRole('group', { name: '화면 고르기' });
          const first = await svg.getAttribute('viewBox');
          await picker.getByRole('button', { name: '보조 모니터' }).click();
          await page.waitForFunction(before => document.querySelector('svg[role="group"]').getAttribute('viewBox') !== before, first);
          assert.equal(await picker.getByRole('button', { name: '보조 모니터' }).getAttribute('aria-pressed'), 'true');
          const box = await svg.boundingBox();
          assert.ok(box.width > 300, 'one screen fills the width');
          await page.getByRole('button', { name: '배치 편집 닫기' }).click();
          await svg.waitFor({ state: 'detached' });
        });
      }

      if (tag === '1440') {
        await check('design 1440: the minimap has drag and a corner handle; the pad and numbers fold into 정밀 조절', async () => {
          await open();
          const clock = page.locator('svg[role="group"] g[aria-label^="시계·날씨·달력"]');
          await clock.focus();
          await clock.locator('rect[aria-hidden="true"]').waitFor();
          assert.equal(await page.getByRole('button', { name: '너비 −' }).isVisible(), false, 'the pad is folded');
          await page.locator('summary', { hasText: '정밀 조절' }).click();
          await page.getByRole('button', { name: '너비 −' }).waitFor();
        });
      }

      await check(`design ${tag}: 밝은 화면 switches the manage screen to light and back, and is remembered`, async () => {
        await open();
        const frame = page.locator('div[data-geuttun-theme]').first();
        const toggle = page.getByRole('button', { name: '밝은 화면' });
        assert.equal(await frame.getAttribute('data-geuttun-theme'), 'calm');
        await toggle.click();
        assert.equal(await frame.getAttribute('data-geuttun-theme'), 'paper');
        assert.equal(await toggle.getAttribute('aria-pressed'), 'true');
        await page.waitForTimeout(400); // colour transitions finish before contrast is measured
        await contrast(page, 'light device detail');
        await open();
        assert.equal(await page.locator('div[data-geuttun-theme]').first().getAttribute('data-geuttun-theme'), 'paper', 'remembered after a reload');
        await shot(page, `design-device-light-${tag}.png`, 'paper');
        await page.getByRole('button', { name: '밝은 화면' }).click();
        assert.equal(await page.locator('div[data-geuttun-theme]').first().getAttribute('data-geuttun-theme'), 'calm');
        await shot(page, `design-device-dark-${tag}.png`);
      });

      await check(`design ${tag}: device cards show a layout preview, last connection, theme and the same request line`, async () => {
        await page.goto(`${baseUrl}/propig/manage/devices`, { waitUntil: 'domcontentloaded' }); await settled(page);
        const pcCard = page.locator('a', { hasText: 'QA-DESIGN-PC' });
        const phoneCard = page.locator('a', { hasText: 'QA Design Phone' });
        await pcCard.getByText(/마지막 연결/).waitFor({ timeout: 30_000 });
        for (const card of [pcCard, phoneCard]) {
          await card.locator('svg').first().waitFor();
          assert.match(await card.innerText(), /마지막 연결/);
          assert.match(await card.innerText(), /네온 글래스|차분|종이|미니멀/, 'theme name');
          await card.locator('p[class*="requestSummary"] span[class*="summaryChip"]', { hasNotText: '확인 중' }).first().waitFor({ timeout: 30_000 });
        }
        await phoneCard.getByText('처리 중인 요청 없음').waitFor({ timeout: 30_000 });
        await noOverflow(page, 'device list');
        await contrast(page, 'device list');
        await shot(page, `design-device-list-${tag}.png`);
      });

      await check(`design ${tag} no page errors`, async () => {
        assert.deepEqual(errors.filter(message => !/ResizeObserver|Failed to fetch|NetworkError/.test(message)), []);
      });
      await context.close();
    }
  }

  // PR #181 review (9105e2a): 다시 보내기 with screens that vanish, the options sheet's focus, 배치에서 보기
  // on one screen at a time, selection and focus drawn apart (also in forced colors), and 320px.
  // QA-R181-PC: three 100% screens side by side, the bookmarks on DISPLAY3 with a refused move.
  {
    const authApi = `http://127.0.0.1:${authPort}/identitytoolkit.googleapis.com/v1`;
    const post = (path, body) => fetch(`${authApi}/${path}?key=demo-key`, {
      method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(body),
    }).then(response => response.json());
    const rEmail = `qa-${randomUUID().slice(0, 8)}@example.test`;
    const rPassword = 'qa-password-' + randomUUID().slice(0, 8);
    const { localId: rUid } = await post('accounts:signUp', { email: rEmail, password: rPassword, returnSecureToken: true });
    const rSession = await post('accounts:signInWithPassword', { email: rEmail, password: rPassword, returnSecureToken: true });
    const owner3 = client(rUid);
    const rId = hexId();
    const rRef = doc(owner3, 'users', rUid, 'devices', rId);
    const seed = writeBatch(owner3);
    seed.set(rRef, device('windows', { reportedName: 'QA-R181-PC', widgetCount: 3, displayCount: 4 }));
    ['DISPLAY1', 'DISPLAY2', 'DISPLAY3'].forEach((name, index) => {
      seed.set(doc(rRef, 'displays', `scr-r181-0000${index + 1}`), {
        schemaVersion: 1, name, primary: index === 0, bounds: { x: 1920 * index, y: 0, width: 1920, height: 1080 },
        workArea: { x: 1920 * index, y: 0, width: 1920, height: 1040 }, scale: 1, updatedAt: serverTimestamp(),
      });
    });
    // A portrait screen at 150%, to the right: its caption must fit its narrow width.
    seed.set(doc(rRef, 'displays', 'scr-r181-00004'), {
      schemaVersion: 1, name: 'DISPLAY4', primary: false, bounds: { x: 5760, y: 0, width: 900, height: 1600 },
      workArea: { x: 5760, y: 0, width: 900, height: 1560 }, scale: 1.5, updatedAt: serverTimestamp(),
    });
    seed.set(doc(rRef, 'widgets', 'clock'), widget({ x: 40, y: 40, width: 320, height: 240 }));
    seed.set(doc(rRef, 'widgets', 'memo-workspace'), widget({ kind: 'memo-workspace', monitor: 'DISPLAY2', x: 100, y: 100, width: 360, height: 300, items: [] }));
    seed.set(doc(rRef, 'widgets', 'bookmarks'), widget({ kind: 'bookmarks', monitor: 'DISPLAY3', x: 40, y: 40, width: 320, height: 240, items: [] }));
    await seed.commit();
    const refusedMove = await submitChangeRequest(owner3, rUid, rId, { target: 'widget', widgetId: 'bookmarks', baseVersion: 1, changes: { x: 10 } });
    await startChangeRequest(owner3, rUid, rId, refusedMove.requestId);
    await rejectChangeRequest(owner3, rUid, rId, refusedMove.requestId, 'conflict');
    // A move to another screen, not yet applied (review 181-5).
    await submitChangeRequest(owner3, rUid, rId, { target: 'widget', widgetId: 'memo-workspace', baseVersion: 1, changes: { monitor: 'DISPLAY1', x: 500, y: 300 } });
    // Review 181-8: a pending move to x 1700 DIP on a 2560 px (125%) DISPLAY1, which then reports 1600 × 900;
    // DISPLAY3 to its right now starts at 1600. 그뚠뎃 would pull the move back to x 940 on DISPLAY1.
    const resId = hexId();
    const resRef = doc(owner3, 'users', rUid, 'devices', resId);
    {
      const res = writeBatch(owner3);
      res.set(resRef, device('windows', { reportedName: 'QA-RES-PC', widgetCount: 3, displayCount: 3 }));
      const screen = (id, name, primary, x, width, height, workHeight, scale) => res.set(doc(resRef, 'displays', id), {
        schemaVersion: 1, name, primary, bounds: { x, y: 0, width, height }, workArea: { x, y: 0, width, height: workHeight }, scale, updatedAt: serverTimestamp(),
      });
      screen('scr-res-left-01', 'DISPLAY2', false, -1920, 1920, 1080, 1040, 1);
      screen('scr-res-main-02', 'DISPLAY1', true, 0, 2560, 1440, 1392, 1.25);
      screen('scr-res-right-3', 'DISPLAY3', false, 2560, 1920, 1080, 1040, 1);
      res.set(doc(resRef, 'widgets', 'system'), widget({ kind: 'system', monitor: 'DISPLAY2', x: 60, y: 60, width: 340, height: 260, items: [] }));
      res.set(doc(resRef, 'widgets', 'clock'), widget({ monitor: 'DISPLAY3', x: 40, y: 40, width: 320, height: 240 }));
      // Review 181-9: a widget edited on the left screen.
      res.set(doc(resRef, 'widgets', 'todo-planner'), widget({ kind: 'todo-planner', monitor: 'DISPLAY2', x: 60, y: 400, width: 300, height: 300, items: [] }));
      await res.commit();
      await submitChangeRequest(owner3, rUid, resId, { target: 'widget', widgetId: 'system', baseVersion: 1, changes: { monitor: 'DISPLAY1', x: 1700, y: 100 } });
      // The resolution drops before the move is applied.
      const smaller = writeBatch(owner3);
      smaller.set(doc(resRef, 'displays', 'scr-res-main-02'), {
        schemaVersion: 1, name: 'DISPLAY1', primary: true, bounds: { x: 0, y: 0, width: 1600, height: 900 },
        workArea: { x: 0, y: 0, width: 1600, height: 860 }, scale: 1.25, updatedAt: serverTimestamp(),
      });
      smaller.set(doc(resRef, 'displays', 'scr-res-right-3'), {
        schemaVersion: 1, name: 'DISPLAY3', primary: false, bounds: { x: 1600, y: 0, width: 1920, height: 1080 },
        workArea: { x: 1600, y: 0, width: 1920, height: 1040 }, scale: 1, updatedAt: serverTimestamp(),
      });
      await smaller.commit();
    }
    // Codex's portrait-caption setup: left DISPLAY2 100%, centre DISPLAY1 2560×1440 at 125%, right portrait
    // DISPLAY3 at (2560, -200) 1080×1920 100%; work areas 1040, 1392 and 1872 px high.
    const capId = hexId();
    const capRef = doc(owner3, 'users', rUid, 'devices', capId);
    {
      const cap = writeBatch(owner3);
      cap.set(capRef, device('windows', { reportedName: 'QA-CAPTION-PC', widgetCount: 1, displayCount: 3 }));
      const screen = (id, name, primary, x, y, width, height, workHeight, scale) => cap.set(doc(capRef, 'displays', id), {
        schemaVersion: 1, name, primary, bounds: { x, y, width, height }, workArea: { x, y, width, height: workHeight }, scale, updatedAt: serverTimestamp(),
      });
      screen('scr-cap-left-01', 'DISPLAY2', false, -1920, 0, 1920, 1080, 1040, 1);
      screen('scr-cap-main-02', 'DISPLAY1', true, 0, 0, 2560, 1440, 1392, 1.25);
      screen('scr-cap-tall-03', 'DISPLAY3', false, 2560, -200, 1080, 1920, 1872, 1);
      cap.set(doc(capRef, 'widgets', 'clock'), widget({ x: 40, y: 40, width: 320, height: 240 }));
      await cap.commit();
    }
    const rRequests = async (widgetId) => (await getDocs(query(collection(rRef, 'changeRequests'), where('widgetId', '==', widgetId)))).docs.map(entry => entry.data());
    const cardButton = (page, name) => page.locator('ul[aria-label="위젯과 요청 상태"] button[aria-pressed]', { hasText: name }).first();
    const activeInfo = (page) => page.evaluate(() => {
      const active = document.activeElement;
      return {
        tag: active?.tagName ?? null, label: active?.getAttribute('aria-label') ?? null, card: active?.getAttribute('data-widget-card') ?? null,
        widget: active?.getAttribute('data-widget-id') ?? null, inDialog: Boolean(active?.closest('[role="dialog"]')),
      };
    });

    {
      const { context, page, errors } = await newPage(390, 844);
      await signIn(page, { uid: rUid, email: rEmail, session: rSession });
      const open = async () => {
        await page.goto(detail(rId), { waitUntil: 'domcontentloaded' }); await settled(page);
        await page.getByRole('heading', { name: '기기 테마' }).waitFor({ timeout: 30_000 });
      };

      await check('review 181-3: 배치에서 보기 opens the widget\'s screen; other screens\' widgets are out of the keyboard order', async () => {
        await open();
        await page.getByRole('button', { name: '배치 편집' }).click();
        const picker = page.getByRole('group', { name: '화면 고르기' });
        await picker.waitFor();
        const screens = picker.getByRole('button');
        assert.equal(await screens.count(), 4);
        await screens.nth(1).click();
        // DISPLAY2 holds only the memo's copy; the memo is edited where its pending move goes (DISPLAY1).
        await page.waitForFunction(() => document.querySelectorAll('svg[role="group"] g[data-widget-id]').length === 0
          && document.querySelector('svg[role="group"] g[data-copy-id="memo-workspace"]'));
        // The bookmarks (DISPLAY3) is not drawn while the middle screen is shown, so Tab cannot reach it.
        assert.equal(await page.locator('svg[role="group"] g[data-widget-id="bookmarks"]').count(), 0);
        await page.getByRole('button', { name: '스마트 북마크 더 보기' }).click();
        await page.getByRole('menuitem', { name: '배치에서 보기' }).click();
        await page.waitForFunction(() => document.activeElement?.getAttribute('data-widget-id') === 'bookmarks', null, { timeout: 5_000 });
        assert.equal(await screens.nth(2).getAttribute('aria-pressed'), 'true', 'DISPLAY3 is shown');
        assert.equal(await page.locator('svg[role="group"] g[data-widget-id]').count(), 1, 'only the widgets of the shown screen');
        const shape = await page.locator('svg[role="group"] g[data-widget-id="bookmarks"]').boundingBox();
        assert.ok(shape && shape.width > 20 && shape.y >= 0, 'the focused bookmarks is visible');
        await screens.nth(3).click();
        await page.locator('svg[role="group"]').evaluate(element => element.scrollIntoView({ block: 'center' }));
        await shot(page, 'r181-portrait-390.png');
      });

      await check('review 181-5: a pending move is edited on the screen it goes to; the copy is a picture', async () => {
        await open();
        await page.getByRole('button', { name: '배치 편집' }).click();
        const picker = page.getByRole('group', { name: '화면 고르기' });
        await picker.waitFor();
        const screens = picker.getByRole('button');
        const svg = page.locator('svg[role="group"]');
        // DISPLAY2 (departure): the memo's copy is a picture, not in the keyboard order.
        await screens.nth(1).click();
        await svg.locator('g[data-copy-id="memo-workspace"]').waitFor({ timeout: 10_000 });
        assert.equal(await svg.locator('g[data-widget-id="memo-workspace"]').count(), 0, 'no control on the departure screen');
        // DISPLAY1 (destination): the request outline is the control; Tab reaches it and the ring is around it.
        await screens.nth(0).click();
        const memo = svg.locator('g[data-widget-id="memo-workspace"]');
        const outline = memo.locator('rect[data-kind="pending"]');
        await outline.waitFor({ timeout: 10_000 });
        const frame = await svg.boundingBox();
        const box = await outline.boundingBox();
        assert.ok(box.x >= frame.x - 1 && box.x + box.width <= frame.x + frame.width + 1, 'the 요청 보낸 위치 outline is inside the minimap');
        for (let step = 0; step < 12 && (await activeInfo(page)).widget !== 'memo-workspace'; step++) await page.keyboard.press('Tab');
        assert.equal((await activeInfo(page)).widget, 'memo-workspace', 'Tab reaches the memo on DISPLAY1');
        assert.equal(await memo.evaluate(element => element.matches(':focus-visible')), true);
        const ring = memo.locator('rect[class*="focusRing"]');
        assert.notEqual(await ring.evaluate(element => getComputedStyle(element).display), 'none');
        const ringBox = await ring.boundingBox();
        assert.ok(ringBox.x <= box.x && ringBox.x + ringBox.width >= box.x + box.width && ringBox.x + ringBox.width <= frame.x + frame.width + 1,
          `the ring (${Math.round(ringBox.x)}–${Math.round(ringBox.x + ringBox.width)}) surrounds the outline inside the minimap`);
      });

      await check('review 181-7: drag, arrows and the handle move what is shown, and the slot is what is shown', async () => {
        await open();
        await page.getByRole('button', { name: '배치 편집' }).click();
        const picker = page.getByRole('group', { name: '화면 고르기' });
        await picker.waitFor();
        const screens = picker.getByRole('button');
        const svg = page.locator('svg[role="group"]');
        const pendingMemo = async () => (await rRequests('memo-workspace')).find(entry => entry.status === 'pending')?.changes;
        const before = await pendingMemo();
        // DISPLAY1 is at (0, 0) at 100%, so a placement's rectangle on the minimap is its own numbers.
        // The request is written after the outline moves; poll until the slot has it, then compare.
        const shownMatchesSlot = async (label, until = () => true) => {
          let changes = await pendingMemo();
          for (let tries = 0; tries < 40 && !until(changes); tries++) { await new Promise(resolve => setTimeout(resolve, 250)); changes = await pendingMemo(); }
          const outline = svg.locator('g[data-widget-id="memo-workspace"] rect[class*="targetRect"]');
          await outline.waitFor();
          const drawn = await outline.evaluate(element => ['x', 'y', 'width', 'height'].map(name => Number(element.getAttribute(name))));
          const slot = [changes.x, changes.y, changes.width ?? 360, changes.height ?? 300];
          assert.equal(changes.monitor, 'DISPLAY1', `${label}: the slot stays on DISPLAY1`);
          assert.ok(drawn.every((value, index) => Math.abs(value - slot[index]) < 0.6), `${label}: drawn ${drawn} = slot ${slot}`);
          return changes;
        };
        const dragBy = async (locator, dx) => {
          await locator.evaluate(element => element.scrollIntoView({ block: 'center' }));
          const box = await locator.boundingBox();
          await page.mouse.move(box.x + box.width / 2, box.y + box.height / 2);
          await page.mouse.down();
          await page.mouse.move(box.x + box.width / 2 + dx, box.y + box.height / 2, { steps: 6 });
          await page.mouse.up();
        };

        // Departure screen: dragging the copy moves nothing; it opens the destination screen.
        await screens.nth(1).click();
        // Whatever is drawn at the copy's place on this screen (a picture now; before, the control's copy rect).
        const copy = svg.locator('g[data-copy-id="memo-workspace"] rect, g[data-widget-id="memo-workspace"] rect[class*="widgetRect"]').first();
        await copy.waitFor();
        const copyAt = () => copy.evaluate(element => ['x', 'y', 'width', 'height'].map(name => element.getAttribute(name)).join(' '));
        const copyBefore = await copyAt();
        await dragBy(copy, 16);
        await new Promise(resolve => setTimeout(resolve, 1200));
        assert.deepEqual(await pendingMemo(), before, 'dragging the copy on the departure screen does not change the slot');
        assert.equal(await screens.nth(0).getAttribute('aria-pressed'), 'true', 'pressing the copy opens DISPLAY1');
        await screens.nth(1).click();
        await copy.waitFor();
        assert.equal(await copyAt(), copyBefore, 'the copy did not move');

        // Destination screen: drag the outline.
        await screens.nth(0).click();
        const outline = svg.locator('g[data-widget-id="memo-workspace"] rect[class*="targetRect"]');
        await dragBy(outline, 16);
        await page.getByText(/메모장 위치·크기 요청을 보냈습니다/).waitFor({ timeout: 15_000 });
        await page.waitForFunction(x => {
          const rect = document.querySelector('svg[role="group"] g[data-widget-id="memo-workspace"] rect[class*="targetRect"]');
          return rect && Number(rect.getAttribute('x')) > x;
        }, before.x, { timeout: 15_000 });
        const dragged = await shownMatchesSlot('drag', changes => changes.x > before.x);
        assert.ok(dragged.x > before.x, `the drag moved the outline right (${before.x} → ${dragged.x})`);

        // Arrows on the focused widget move the same outline.
        await svg.locator('g[data-widget-id="memo-workspace"]').focus();
        await page.keyboard.press('ArrowRight');
        await page.keyboard.press('Enter');
        await page.waitForFunction(x => {
          const rect = document.querySelector('svg[role="group"] g[data-widget-id="memo-workspace"] rect[class*="targetRect"]');
          return rect && Math.abs(Number(rect.getAttribute('x')) - x) < 0.6;
        }, dragged.x + 10, { timeout: 15_000 });
        const stepped = await shownMatchesSlot('arrow', changes => Math.abs(changes.x - (dragged.x + 10)) < 0.6);
        assert.ok(Math.abs(stepped.x - (dragged.x + 10)) < 0.6, `ArrowRight moved the outline 10 (${dragged.x} → ${stepped.x})`);

        // The corner handle resizes the same outline.
        const handle = svg.locator('g[data-widget-id="memo-workspace"] rect[aria-hidden="true"][class*="handle"]');
        await dragBy(handle, 20);
        await page.waitForFunction(() => {
          const rect = document.querySelector('svg[role="group"] g[data-widget-id="memo-workspace"] rect[class*="targetRect"]');
          return rect && Number(rect.getAttribute('width')) > 361;
        }, null, { timeout: 15_000 });
        const resized = await shownMatchesSlot('handle', changes => (changes.width ?? 360) > 360);
        assert.ok(resized.width > 360, `the handle widened the outline (${resized.width})`);
        assert.equal(resized.x, stepped.x, 'the handle did not move x');
      });

            await check('review 181-8: after a screen got smaller, 배치에서 보기 opens the screen the fitted request is drawn on and focuses it', async () => {
        await page.goto(detail(resId), { waitUntil: 'domcontentloaded' }); await settled(page);
        await page.getByRole('heading', { name: '기기 테마' }).waitFor({ timeout: 30_000 });
        await page.getByRole('button', { name: '배치 편집' }).click();
        const picker = page.getByRole('group', { name: '화면 고르기' });
        await picker.waitFor();
        // Named by position: 왼쪽 DISPLAY2, 가운데 DISPLAY1, 오른쪽 DISPLAY3.
        await picker.getByRole('button', { name: '왼쪽 모니터' }).click();
        await page.getByRole('button', { name: '시스템 정보 더 보기' }).click();
        await page.getByRole('menuitem', { name: '배치에서 보기' }).click();
        await page.waitForFunction(() => document.activeElement?.getAttribute('data-widget-id') === 'system', null, { timeout: 5_000 })
          .catch(() => {});
        assert.equal(await picker.getByRole('button', { name: '가운데 모니터' }).getAttribute('aria-pressed'), 'true', 'the centre screen (DISPLAY1, where the fitted request is) is shown');
        assert.equal((await activeInfo(page)).widget, 'system', 'focus is on the rendered system widget, not left on the ⋯ button');
        const svg = page.locator('svg[role="group"]');
        const outline = svg.locator('g[data-widget-id="system"] rect[class*="targetRect"]');
        const drawn = await outline.evaluate(element => Number(element.getAttribute('x')));
        // x 940 DIP at 125% on a screen starting at 0: 1175 physical px.
        assert.ok(Math.abs(drawn - 1175) < 1, `the request is drawn where 그뚠뎃 would put it (x ${drawn / 1.25} DIP)`);
        const frame = await svg.boundingBox();
        const box = await outline.boundingBox();
        assert.ok(box.x >= frame.x - 1 && box.x + box.width <= frame.x + frame.width + 1, 'the fitted request is inside the shown screen');
      });

      await check('review 181-9: with a late screen list, only the newest 배치에서 보기 moves focus, and a picked screen ends it', async () => {
        // A fresh page whose screen list (the displays listen) is held from the first load.
        const late = await newPage(390, 844);
        try {
          await signIn(late.page, { uid: rUid, email: rEmail, session: rSession });
          await late.page.addInitScript(() => { window.__holdBody = 'displays'; });
          await late.page.goto(detail(resId), { waitUntil: 'domcontentloaded' }); await settled(late.page);
          await late.page.waitForFunction(() => window.__bodyHeld > 0, null, { timeout: 30_000 });
          await late.page.getByRole('button', { name: '할 일 일정표 더 보기' }).waitFor({ timeout: 30_000 });
          // 배치에서 보기 for the todo (left screen), then for the clock (right screen), while screens are missing.
          await late.page.getByRole('button', { name: '할 일 일정표 더 보기' }).click();
          await late.page.getByRole('menuitem', { name: '배치에서 보기' }).click();
          await late.page.getByRole('button', { name: '시계·날씨·달력 더 보기' }).click();
          await late.page.getByRole('menuitem', { name: '배치에서 보기' }).click();
          assert.equal(await late.page.locator('svg[role="group"]').count(), 0, 'the minimap is still waiting for the screen list');
          await late.page.evaluate(() => window.__releaseBody());
          await late.page.waitForFunction(() => document.activeElement?.getAttribute('data-widget-id') === 'clock', null, { timeout: 15_000 });
          // The user picks the left screen: nothing from the earlier request may take focus or the selection.
          const picker = late.page.getByRole('group', { name: '화면 고르기' });
          await picker.getByRole('button', { name: '왼쪽 모니터' }).click();
          await late.page.locator('svg[role="group"] g[data-widget-id="todo-planner"]').waitFor();
          await new Promise(resolve => setTimeout(resolve, 500));
          const active = await activeInfo(late.page);
          assert.notEqual(active.widget, 'todo-planner', 'the earlier 배치에서 보기 (todo) does not take focus after the screen is picked');
          assert.equal(await late.page.locator('svg[role="group"] g[data-widget-id="todo-planner"]').getAttribute('aria-pressed'), 'false', 'nor the selection');
          await late.page.keyboard.press('ArrowRight');
          await new Promise(resolve => setTimeout(resolve, 300));
          assert.equal(await late.page.getByText(/할 일 일정표 초안/).count(), 0, 'an arrow key does not start a todo draft');
        } finally {
          await late.context.close();
          currentPage = page;
        }
      });

      await check('review 181-2: the options sheet keeps keyboard focus inside and returns it to the card or the ⋯ button', async () => {
        await open();
        await cardButton(page, '시계·날씨·달력').click();
        const sheet = page.getByRole('dialog', { name: '위젯 옵션' });
        await sheet.waitFor();
        for (let step = 0; step < 6; step++) {
          await page.keyboard.press('Shift+Tab');
          assert.ok((await activeInfo(page)).inDialog, `Shift+Tab ${step + 1} stays in the sheet`);
        }
        for (let step = 0; step < 40; step++) {
          await page.keyboard.press('Tab');
          assert.ok((await activeInfo(page)).inDialog, `Tab ${step + 1} stays in the sheet`);
        }
        await page.keyboard.press('Escape');
        await sheet.waitFor({ state: 'detached' });
        assert.equal((await activeInfo(page)).card, 'clock', 'focus returns to the card that opened the sheet');
        await page.getByRole('button', { name: '메모장 더 보기' }).click();
        await page.getByRole('menuitem', { name: '옵션·테마' }).click();
        await sheet.waitFor();
        await page.keyboard.press('Escape');
        await sheet.waitFor({ state: 'detached' });
        assert.equal((await activeInfo(page)).label, '메모장 더 보기', 'focus returns to the ⋯ button that was pressed');
      });

      await check('review 181 extra: no horizontal overflow at 320px', async () => {
        await page.setViewportSize({ width: 320, height: 700 });
        await open();
        await noOverflow(page, 'device detail 320');
        // Nothing is cut off on the right either (an ancestor's overflow can hide what noOverflow cannot see).
        const clipped = async () => page.evaluate(() => [...document.querySelectorAll('#content-area *')].filter(element => {
          const rect = element.getBoundingClientRect();
          const parent = element.parentElement?.getBoundingClientRect();
          return rect.width > 0 && rect.right > window.innerWidth + 0.5 && parent && parent.right <= window.innerWidth + 0.5
            && getComputedStyle(element).visibility !== 'hidden' && !(element.closest('svg') && element.tagName !== 'svg') && !element.closest('[class*="scrollRow"], [class*="filterChips"], [role="tablist"], nav');
        }).map(element => element.tagName + '.' + String(element.className.baseVal ?? element.className).replace(/[A-Za-z]+-module__\w+__/g, '').slice(0, 50) + ' right ' + Math.round(element.getBoundingClientRect().right)));
        assert.deepEqual(await clipped(), [], 'nothing past the right edge at 320px');
        await page.getByRole('button', { name: '배치 편집' }).click();
        await page.locator('svg[role="group"]').waitFor();
        await noOverflow(page, 'layout editing 320');
        assert.deepEqual(await clipped(), [], 'nothing past the right edge in layout editing at 320px');
        await shot(page, 'r181-device-320.png');
        await page.setViewportSize({ width: 390, height: 844 });
      });

      await check('review 181 (390) no page errors', async () => {
        assert.deepEqual(errors.filter(message => !/ResizeObserver|Failed to fetch|NetworkError/.test(message)), []);
      });
      await context.close();
    }

    {
      const { context, page, errors } = await newPage(1440, 1000);
      await signIn(page, { uid: rUid, email: rEmail, session: rSession });
      const open = async () => {
        await page.goto(detail(rId), { waitUntil: 'domcontentloaded' }); await settled(page);
        await page.locator('svg[role="group"]').waitFor({ timeout: 30_000 });
      };
      const strokeOf = (locator) => locator.evaluate(element => ({ stroke: getComputedStyle(element).stroke, width: getComputedStyle(element).strokeWidth, display: getComputedStyle(element).display }));
      const systemColor = (name) => page.evaluate(color => {
        const probe = document.createElement('span');
        probe.style.color = color;
        document.body.appendChild(probe);
        const value = getComputedStyle(probe).color;
        probe.remove();
        return value;
      }, name);

      await check('review 181-4: a selected widget with keyboard focus shows both the selection and a separate focus ring', async () => {
        await open();
        const clock = page.locator('svg[role="group"] g[data-widget-id="clock"]');
        await clock.focus();
        assert.equal(await clock.evaluate(element => element.matches(':focus-visible')), true);
        assert.equal(await clock.getAttribute('data-selected'), 'true', 'focus selects the widget');
        const body = await strokeOf(clock.locator('rect').first());
        const ring = await strokeOf(clock.locator('rect[class*="focusRing"]'));
        assert.notEqual(ring.display, 'none', 'the focus ring is drawn');
        assert.notEqual(ring.stroke, body.stroke, `focus (${ring.stroke}) and selection (${body.stroke}) differ`);
        await clock.locator('path[class*="selectedMark"]').waitFor();
        // Focus elsewhere: the selection stays, the ring goes.
        await page.locator('svg[role="group"] g[data-widget-id="memo-workspace"]').focus();
        assert.equal((await strokeOf(clock.locator('rect[class*="focusRing"]'))).display, 'none', 'no ring without focus');
        await page.emulateMedia({ forcedColors: 'active' });
        const memo = page.locator('svg[role="group"] g[data-widget-id="memo-workspace"]');
        const highlight = await systemColor('Highlight');
        const canvasText = await systemColor('CanvasText');
        const selected = await strokeOf(memo.locator('rect').first());
        const focusRing = await strokeOf(memo.locator('rect[class*="focusRing"]'));
        assert.equal(selected.stroke, highlight, 'forced colors: the selection uses Highlight');
        assert.equal(focusRing.stroke, canvasText, 'forced colors: the focus ring uses CanvasText');
        assert.equal(await page.locator('button[class*="primary"]').first().evaluate(element => getComputedStyle(element).borderTopWidth), '2px', 'forced colors: the primary button has a 2px edge');
        await page.emulateMedia({ forcedColors: 'none' });
      });

      await check('review 181 extra: every screen caption fits its screen, the portrait one too', async () => {
        await open();
        const fits = await page.evaluate(() => [...document.querySelectorAll('svg[role="group"] text[class*="screenLabel"]')].map(text => {
          const screen = text.parentElement.querySelector('rect[class*="screen"]');
          const box = text.getBBox();
          return { text: text.textContent, right: box.x + box.width, edge: screen.x.baseVal.value + screen.width.baseVal.value };
        }));
        assert.equal(fits.length, 4);
        for (const entry of fits) assert.ok(entry.right <= entry.edge, `${entry.text}: ends at ${Math.round(entry.right)}, the screen at ${entry.edge}`);
      });

      await check('review 181-6: the portrait screen caption ends inside its screen (Codex: 1440×1000, calm, sidebar open)', async () => {
        await page.goto(detail(capId), { waitUntil: 'domcontentloaded' }); await settled(page);
        await page.locator('svg[role="group"]').waitFor({ timeout: 30_000 });
        assert.equal(await page.locator('div[data-geuttun-theme]').first().getAttribute('data-geuttun-theme'), 'calm');
        assert.equal(await page.locator('details', { has: page.locator('summary', { hasText: '정밀 조절' }) }).getAttribute('open'), null, '정밀 조절 closed');
        const fits = await page.evaluate(() => [...document.querySelectorAll('svg[role="group"] text[class*="screenLabel"]')].map(text => {
          const screen = text.parentElement.querySelector('rect[class*="screen"]').getBoundingClientRect();
          const label = text.getBoundingClientRect();
          // The caption keeps the same inset on the right as on the left, whatever font the browser has.
          return { text: text.textContent, margin: Math.round((screen.right - label.right) * 100) / 100, inset: Math.round((label.left - screen.left) * 100) / 100 };
        }));
        assert.equal(fits.length, 3);
        console.log('  caption margins (CSS px):', fits.map(entry => `${entry.text} ${entry.margin} (inset ${entry.inset})`).join(', '));
        for (const entry of fits) assert.ok(entry.margin >= entry.inset - 0.5, `${entry.text}: ends ${entry.margin}px before its screen's right edge, less than the ${entry.inset}px left inset`);
      });

      await check('review 181-1: 다시 보내기 checks the latest screens; a vanished screen leaves the slot and says so', async () => {
        await open();
        const resend = page.getByRole('button', { name: '스마트 북마크 다시 보내기' });
        await resend.waitFor({ timeout: 15_000 });
        await page.evaluate(() => { window.__holdTxn = true; });
        await resend.click();
        await page.waitForFunction(() => window.__held > 0, null, { timeout: 10_000 });
        await deleteDoc(doc(rRef, 'displays', 'scr-r181-00003'));
        await page.waitForFunction(() => document.querySelectorAll('svg[role="group"] rect[class*="workArea"]').length === 3, null, { timeout: 15_000 });
        await page.evaluate(() => window.__releaseTxn());
        await page.getByText(/스마트 북마크 위젯을 놓을 화면이 기기에 연결돼 있지 않아/).first().waitFor({ timeout: 15_000 });
        assert.equal(await page.getByText(/다시 보냈습니다/).count(), 0, 'not reported as sent');
        const requests = await rRequests('bookmarks');
        assert.equal(requests.filter(entry => entry.status === 'pending').length, 0, 'nothing waits in the slot');
      });

      await check('review 181 (1440) no page errors', async () => {
        assert.deepEqual(errors.filter(message => !/ResizeObserver|Failed to fetch|NetworkError/.test(message)), []);
      });
      await context.close();
    }
  }

  // Signed-out state.
  await check('signed-out state', async () => {
    const { context, page } = await newPage(390, 844);
    await page.goto(`${baseUrl}/propig/manage/diagnostics`, { waitUntil: 'domcontentloaded' }); await settled(page);
    await page.getByText('로그인이 필요합니다').waitFor({ timeout: 30_000 });
    await shot(page, 'signed-out-390.png');
    await context.close();
  });
} finally {
  await browser.close();
  await Promise.all(apps.map(app => deleteApp(app)));
}

const failed = results.filter(result => !result.ok);
console.log(`${results.length - failed.length}/${results.length} browser checks passed. Screenshots: ${out}`);
if (failed.length) process.exitCode = 1;
