// Run with node scripts/verify-desktop-local-todo.cjs and an installed Chromium (or CHROME_PATH).
// The real page, WebView handshake, todo service, IndexedDB and browser locks run on an isolated origin.
const assert = require('node:assert/strict');
const path = require('node:path');
const { createRequire } = require('node:module');

const repo = path.resolve(__dirname, '..');
const runtime = createRequire(path.join(process.env.PROPIG_TEST_RUNTIME || repo, 'package.json'));
const origin = 'https://local-todo-fixture.invalid';
const pageUrl = origin + '/propig/desktop/todo';
const account = 'fixture-account-A';
const taskPath = '/todoListTasks/';

const fixtures = {
  '@/firebase/config': `
    export const auth = {currentUser: null}, db = {};
    export const ensureFirestorePersistence = async () => {};
  `,
  '@/contexts/AuthContext': `
    import {auth} from '@/firebase/config';
    export const useAuth = () => ({currentUser: auth.currentUser, loading: false});
  `,
  'firebase/auth': `
    export const inMemoryPersistence = {}, setPersistence = async () => {};
    export async function signInWithCustomToken(auth, token) {
      const uid = token.split('.')[0];
      window.fixture.signIns.push(uid);
      return {user: auth.currentUser = {uid}};
    }
    export async function signOut(auth) { auth.currentUser = null; }
  `,
  'firebase/firestore': `
    export const doc = (_, ...parts) => ({path: parts.join('/'), withConverter() { return this; }});
    export const collection = doc, query = ref => ref, orderBy = () => {};
    export const Timestamp = {fromDate: date => date.toISOString()};
    export const serverTimestamp = () => new Date().toISOString();
    export const arrayUnion = add => ({add}), arrayRemove = remove => ({remove});

    // 그뚠 reset generation (users/{uid}/accountState/geuttunReset), read before replaying queued changes.
    export async function getDocFromServer(ref) {
      const documents = window.fixture.documents();
      return {exists: () => Object.hasOwn(documents, ref.path), get: field => documents[ref.path]?.[field]};
    }

    export function onSnapshot(ref, options, next, error) {
      const feed = {next, error};
      window.fixture.feeds[ref.path] = feed;
      return () => { if (window.fixture.feeds[ref.path] === feed) delete window.fixture.feeds[ref.path]; };
    }

    export function runTransaction(db, body) {
      return navigator.locks.request('simulated-firestore-transaction', async () => {
        const documents = window.fixture.documents();
        const transaction = {
          get: async ref => ({exists: () => Object.hasOwn(documents, ref.path), data: () => documents[ref.path]}),
          set: (ref, data) => { documents[ref.path] = data; },
          update: (ref, patch) => {
            const document = documents[ref.path], change = patch.completedDates;
            const dates = new Set(document.completedDates);
            if ('add' in change) dates.add(change.add); else dates.delete(change.remove);
            Object.assign(document, patch, {completedDates: [...dates]});
          },
        };
        const result = await body(transaction);
        window.fixture.store(documents);
        if (window.fixture.loseReply) {
          window.fixture.loseReply = false;
          throw new Error('Connection lost after successful commit');
        }
        return result;
      });
    }
    export const addDoc = unexpected, getDocs = unexpected, deleteDoc = unexpected, updateDoc = unexpected, writeBatch = unexpected;
    function unexpected() { throw new Error('Unexpected cloud write or read outside the desktop sync transport'); }
  `,
};

async function buildPage() {
  const { outputFiles } = await runtime('esbuild').build({
    absWorkingDir: repo, bundle: true, write: false, outfile: 'todo-fixture.js', jsx: 'automatic',
    define: { 'process.env.NODE_ENV': '"production"' },
    plugins: [{ name: 'isolated-firebase', setup(build) {
      build.onResolve({ filter: /^(?:firebase\/|@\/)/ }, ({ path }) =>
        Object.hasOwn(fixtures, path) ? { path, namespace: 'fixture' } : undefined);
      build.onLoad({ filter: /.*/, namespace: 'fixture' }, ({ path }) => ({ contents: fixtures[path], resolveDir: repo }));
    } }],
    stdin: { resolveDir: repo, loader: 'tsx', contents: `
      import {createRoot} from 'react-dom/client';
      import PropigDesktopTodoPage from './src/app/propig/desktop/todo/page';
      createRoot(document.getElementById('root')).render(<PropigDesktopTodoPage />);
    ` },
  });
  return {
    css: outputFiles.find(file => file.path.endsWith('.css')).text,
    js: outputFiles.find(file => file.path.endsWith('.js')).text,
  };
}

function installHost() {
  const bridge = new EventTarget();
  const fixture = window.fixture = {
    messages: [], signIns: [], feeds: {}, loseReply: false,
    documents: () => JSON.parse(localStorage.getItem('fixture-documents') || '{}'),
    store: documents => localStorage.setItem('fixture-documents', JSON.stringify(documents)),
    send: message => bridge.dispatchEvent(new MessageEvent('message', { data: message })),
    publish(path, metadata) {
      const prefix = path + '/';
      const docs = Object.entries(fixture.documents()).filter(([key]) => key.startsWith(prefix))
        .map(([key, row]) => ({ id: key.slice(prefix.length), data: () => row }));
      fixture.feeds[path].next({ docs, metadata: { fromCache: false, hasPendingWrites: false, ...metadata } });
    },
  };
  bridge.postMessage = message => { fixture.messages.push(message); };
  (window.chrome ||= {}).webview = bridge;
}

const title = page => page.getByRole('textbox', { name: '할 일 제목' });
const synced = page => page.getByRole('status').filter({ hasText: '동기화됨' });
const stored = page => page.evaluate(() => window.fixture.documents());
const completed = page => page.locator('summary').filter({ hasText: '완료한 할 일' });

async function openWidget(page, bundle, uid) {
  await page.goto(pageUrl);
  await page.addStyleTag({ content: bundle.css });
  await page.addScriptTag({ content: bundle.js });
  const ready = await page.waitForFunction(() => window.fixture.messages.find(message => message.type === 'workspace-ready'));
  const { requestId, localWorkspace } = await ready.jsonValue();
  assert.equal(localWorkspace, true);
  await page.evaluate(({ requestId, uid }) => {
    window.fixture.send({ type: 'workspace-local', version: 1, requestId: requestId + '-stale', uid: 'wrong-owner' });
    window.fixture.send({ type: 'workspace-local', version: 1, requestId, uid });
  }, { requestId, uid });
}

async function addTask(page, text) {
  await title(page).fill(text);
  await title(page).press('Enter');
  await page.getByText(text, { exact: true }).waitFor();
}

async function sendSession(page, uid) {
  await page.evaluate(uid => {
    const { requestId } = window.fixture.messages.find(message => message.type === 'workspace-ready');
    window.fixture.send({ type: 'workspace-session', version: 1, requestId, uid, customToken: uid + '.fixture.token' });
  }, uid);
}

async function waitForFeeds(page, uid) {
  await page.waitForFunction(uid => ['todoListTasks', 'todoListCategories'].every(list =>
    Object.hasOwn(window.fixture.feeds, 'users/' + uid + '/' + list)), uid);
}

async function publish(page, uid, list, metadata = {}) {
  await page.evaluate(({ uid, list, metadata }) => window.fixture.publish('users/' + uid + '/' + list, metadata),
    { uid, list, metadata });
}

async function connect(page, uid) {
  await sendSession(page, uid);
  await waitForFeeds(page, uid);
  await publish(page, uid, 'todoListTasks');
  await publish(page, uid, 'todoListCategories');
}

async function verifyGuest(context, page, bundle) {
  await openWidget(page, bundle, null);
  const peer = await context.newPage();
  try {
    await openWidget(peer, bundle, null);
    await Promise.all([addTask(page, '게스트 하나'), addTask(peer, '게스트 둘')]);
    await peer.getByText('게스트 하나', { exact: true }).waitFor();
    await page.getByText('게스트 둘', { exact: true }).waitFor();
    await sendSession(page, account);
    assert.deepEqual(await page.evaluate(() => window.fixture.signIns), []);
    assert.deepEqual(await stored(page), {});
    await page.getByRole('checkbox', { name: '게스트 하나' }).click();
    await completed(page).waitFor();
    await openWidget(page, bundle, null);
    await completed(page).click();
    assert(await page.getByRole('checkbox', { name: '게스트 하나' }).isChecked());

    await page.evaluate(() => {
      const put = IDBObjectStore.prototype.put;
      IDBObjectStore.prototype.put = function (...args) {
        if (window.fixture.full) throw new DOMException('Local quota exhausted', 'QuotaExceededError');
        return put.apply(this, args);
      };
      window.fixture.full = true;
    });
    await title(page).fill('저장 재시도');
    await title(page).press('Enter');
    const error = page.getByRole('alert').filter({ hasText: '추가하지 못했습니다' });
    await error.waitFor();
    assert.equal(await title(page).inputValue(), '저장 재시도');
    await page.evaluate(() => { window.fixture.full = false; });
    await error.getByRole('button', { name: '다시 시도' }).click();
    await peer.getByText('저장 재시도', { exact: true }).waitFor();
  } finally { await peer.close(); }
  console.log('PASS guest concurrent windows, cold reopen, durable-save failure and retry, account handshake isolation.');
}

async function verifyAccount(context, page, bundle) {
  await openWidget(page, bundle, account);
  await title(page).waitFor();
  assert.equal(await page.getByText('게스트 둘', { exact: true }).count(), 0);
  await addTask(page, '계정 첫 일정');
  await page.locator('summary').filter({ hasText: '시간·분류' }).click();
  await page.getByRole('textbox', { name: '분류 이름' }).fill('개인');
  await page.getByRole('button', { name: '분류 추가' }).click();
  await page.getByRole('combobox').selectOption({ label: '개인' });
  await addTask(page, '분류 일정');
  await openWidget(page, bundle, 'fixture-account-B');
  await title(page).waitFor();
  assert.equal(await page.getByText('계정 첫 일정', { exact: true }).count(), 0);
  assert.deepEqual(await stored(page), {});
  await openWidget(page, bundle, account);
  await page.getByText('분류 일정', { exact: true }).waitFor();
  await sendSession(page, 'fixture-account-B');
  assert.deepEqual(await page.evaluate(() => window.fixture.signIns), []);

  // Upgrade the same open editor and lose the very first committed transaction's reply.
  await title(page).fill('입력 중인 다음 초안');
  await page.evaluate(() => { window.fixture.loseReply = true; });
  await connect(page, account);
  await page.getByRole('button', { name: '동기화 다시 시도' }).waitFor();
  assert.equal(await title(page).inputValue(), '입력 중인 다음 초안');
  const firstDoc = Object.keys(await stored(page)).find(key => key.includes(taskPath));
  assert(firstDoc);
  await page.evaluate(key => {
    const docs = window.fixture.documents();
    docs[key].note = 'another device edited this note after the commit';
    window.fixture.store(docs);
  }, firstDoc);

  await openWidget(page, bundle, account);
  await connect(page, account);
  await synced(page).waitFor();
  await publish(page, account, 'todoListCategories');
  await page.getByText('분류 일정', { exact: true }).waitFor();
  const docs = await stored(page);
  const remoteTasks = Object.entries(docs).filter(([key]) => key.includes(taskPath));
  assert.equal(remoteTasks.length, 2);
  assert.equal(docs[firstDoc].note, 'another device edited this note after the commit');
  const categoryId = Object.keys(docs).find(key => key.includes('/todoListCategories/')).split('/').pop();
  assert.equal(remoteTasks.find(([, row]) => row.title === '분류 일정')[1].categoryId, categoryId);
  assert(!JSON.stringify(docs).includes('게스트'));

  // The other window edits the same owner. Only the active leader subscribes and replays.
  const peer = await context.newPage();
  try {
    await openWidget(peer, bundle, account);
    await sendSession(peer, account);
    await peer.waitForFunction(() => window.fixture.messages.some(message => message.type === 'workspace-connected'));
    assert.deepEqual(await peer.evaluate(() => Object.keys(window.fixture.feeds)), []);
    await addTask(peer, '다른 창 일정');
    await page.waitForFunction(() => Object.values(window.fixture.documents()).some(row => row.title === '다른 창 일정'));
    await page.getByText('다른 창 일정', { exact: true }).waitFor();
  } finally { await peer.close(); }

  await publish(page, account, 'todoListTasks');
  await page.evaluate(() => { window.fixture.loseReply = true; });
  await page.getByRole('checkbox', { name: '다른 창 일정' }).click();
  await page.getByRole('button', { name: '동기화 다시 시도' }).waitFor();
  await page.evaluate(() => {
    const docs = window.fixture.documents();
    const task = Object.values(docs).find(row => row.title === '다른 창 일정');
    if (task.completedDates.length !== 1) throw new Error('Expected first completion to reach the server');
    task.completedDates = [];
    window.fixture.store(docs);
  });
  await openWidget(page, bundle, account);
  await connect(page, account);
  await synced(page).waitFor();
  assert.equal(await page.getByRole('checkbox', { name: '다른 창 일정' }).isChecked(), false,
    'A recovered receipt must preserve the later remote change in the desktop UI');
  console.log('PASS cold account queue, identity switch, unchanged editor on sign-in, idempotent replay and cross-window leader.');
  return firstDoc;
}

async function verifyConflictAndRevocation(page, bundle, firstDoc) {
  await openWidget(page, bundle, account);
  await page.getByRole('checkbox', { name: '계정 첫 일정' }).click();
  await completed(page).click();
  await page.getByRole('checkbox', { name: '계정 첫 일정' }).click();
  await completed(page).waitFor({ state: 'detached' });
  await page.getByRole('checkbox', { name: '계정 첫 일정' }).click();
  await completed(page).waitFor();
  await page.evaluate(key => {
    const docs = window.fixture.documents();
    delete docs[key];
    window.fixture.store(docs);
  }, firstDoc);
  await connect(page, account);
  const recover = page.getByRole('button', { name: '새 항목으로 복구' });
  await recover.waitFor();
  assert.equal(await recover.count(), 1, 'All local occurrence toggles should recover together');
  assert.equal(Object.hasOwn(await stored(page), firstDoc), false);
  await openWidget(page, bundle, account);
  await recover.click();
  await connect(page, account);
  await synced(page).waitFor();
  const restored = Object.entries(await stored(page)).find(([key, row]) => key.includes(taskPath) && row.title === '계정 첫 일정');
  assert(restored && restored[0] !== firstDoc);
  assert.equal(restored[1].completedDates.length, 1);

  await page.evaluate(uid => {
    window.fixture.feeds['users/' + uid + '/todoListTasks'].error(Object.assign(new Error('Access revoked'), { code: 'permission-denied' }));
  }, account);
  const denied = page.getByText('접근 확인 필요', { exact: true });
  await denied.waitFor();
  await openWidget(page, bundle, account);
  await denied.waitFor();
  assert.equal(await title(page).count(), 0);
  assert.equal(await page.getByText('분류 일정', { exact: true }).count(), 0);
  await sendSession(page, account);
  await waitForFeeds(page, account);
  await publish(page, account, 'todoListTasks');
  await publish(page, account, 'todoListCategories', { fromCache: true });
  await publish(page, account, 'todoListCategories', { hasPendingWrites: true });
  assert(await denied.isVisible());
  assert.equal(await title(page).count(), 0);
  await publish(page, account, 'todoListCategories');
  await page.getByText('분류 일정', { exact: true }).waitFor();
  await openWidget(page, bundle, null);
  await page.getByText('게스트 둘', { exact: true }).waitFor();
  assert.equal(await page.getByText('분류 일정', { exact: true }).count(), 0);
  console.log('PASS remote delete conflict, explicit local copy after restart, persisted revocation and two-feed reauthorization.');
}

async function verifyCategoryConflict(page, bundle) {
  const uid = 'fixture-account-C';
  await openWidget(page, bundle, uid);
  await page.locator('summary').filter({ hasText: '시간·분류' }).click();
  await page.getByRole('textbox', { name: '분류 이름' }).fill('현장');
  await page.getByRole('button', { name: '분류 추가' }).click();
  const category = page.getByRole('combobox');
  await category.selectOption({ label: '현장' });
  const oldId = await category.inputValue();
  await addTask(page, '현장 일정');
  await page.getByRole('checkbox', { name: '현장 일정' }).click();
  await completed(page).waitFor();
  const categoryPrefix = 'users/' + uid + '/todoListCategories/';
  await page.evaluate(path => {
    const docs = window.fixture.documents(), stamp = new Date().toISOString();
    docs[path] = { label: '다른 분류', color: '#111111', createdAt: stamp, updatedAt: stamp };
    window.fixture.store(docs);
  }, categoryPrefix + oldId);
  await connect(page, uid);
  await page.getByText('연결된 할 일 1개는 선택한 분류에 저장합니다.').waitFor();
  assert.equal(Object.values(await stored(page)).some(row => row.title === '현장 일정'), false);
  await page.getByRole('button', { name: '새 항목으로 복구' }).click();
  await synced(page).waitFor();
  const docs = await stored(page), task = Object.values(docs).find(row => row.title === '현장 일정');
  assert.notEqual(task.categoryId, oldId);
  assert.equal(docs[categoryPrefix + oldId].label, '다른 분류');
  assert.equal(docs[categoryPrefix + task.categoryId].label, '현장');
  assert.equal(task.completedDates.length, 1);
  console.log('PASS category collision keeps the unrelated remote category intact and recovers dependent local tasks together.');
}

async function main() {
  const bundle = await buildPage();
  const { chromium } = runtime('playwright-core');
  const browser = await chromium.launch({ executablePath: process.env.CHROME_PATH || chromium.executablePath() });
  try {
    const context = await browser.newContext({ viewport: { width: 400, height: 580 }, timezoneId: 'Asia/Seoul' });
    context.setDefaultTimeout(8_000);
    const unexpected = [];
    await context.route('**/*', route => {
      if (route.request().url() === pageUrl) {
        return route.fulfill({ body: '<!doctype html><html lang="ko"><div id="root"></div></html>', contentType: 'text/html' });
      }
      unexpected.push(route.request().url());
      return route.abort();
    });
    await context.addInitScript(installHost);
    await context.clock.setFixedTime(new Date('2026-06-14T03:00:00Z'));
    const page = await context.newPage();
    await verifyGuest(context, page, bundle);
    const first = await verifyAccount(context, page, bundle);
    await verifyConflictAndRevocation(page, bundle, first);
    await verifyCategoryConflict(page, bundle);
    assert.deepEqual(unexpected, [], 'Widget tried to leave the isolated fixture origin');
  } finally { await browser.close(); }
}

main().catch(error => { console.error(error); process.exitCode = 1; });
