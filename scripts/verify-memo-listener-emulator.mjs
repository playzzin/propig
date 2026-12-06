#!/usr/bin/env node
// The memo list's listener with the real web SDK on a local Firestore emulator (docs/memo-performance.md 0.1). Project
// demo-propig-memo-listener, database pppp, the checked-in firestore.rules; nothing reaches a real Firebase project.
//
//   JAVA_HOME=<JRE 21> node scripts/verify-memo-listener-emulator.mjs
//
// FIRESTORE_EMULATOR_JAR picks the jar (default: the Firebase CLI's cached one), MEMO_LISTENER_PORT the port (18541).
// The app's hook (src/hooks/useStickyNotes.ts) runs over the app's Firestore wrapper and the real SDK (memory cache:
// Node has no IndexedDB); only Auth and browser storage are stand-ins.
// - after a reset this browser applied, the server's first answer has the same documents as the cache: the SDK only
//   changes fromCache. The list shows and the server answer is recorded for that generation (Codex review of 508c632).
// - two tabs: one signs out normally while the other has an edit waiting offline. The waiting edit reaches the server
//   when its tab is back online (logout touches no Firestore cache).
import { spawn } from 'node:child_process';
import { createRequire } from 'node:module';
import { existsSync, mkdtempSync, readdirSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import assert from 'node:assert/strict';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const here = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
// PROPIG_ROOT=<another checkout> runs that checkout's hook with this script (packages always from this checkout).
const root = path.resolve(process.env.PROPIG_ROOT || here);
const project = 'demo-propig-memo-listener';
const port = Number(process.env.MEMO_LISTENER_PORT || 18541);
const require = createRequire(path.join(here, 'package.json'));
const React = require('react');
const { act, create } = require('react-test-renderer');
const { build } = require('esbuild');
const { initializeApp, deleteApp } = require('@firebase/app');
const sdk = require('@firebase/firestore');
globalThis.IS_REACT_ACT_ENVIRONMENT = true;

function emulatorJar() {
  if (process.env.FIRESTORE_EMULATOR_JAR) return process.env.FIRESTORE_EMULATOR_JAR;
  const dir = path.join(os.homedir(), '.cache', 'firebase', 'emulators');
  const jars = existsSync(dir) ? readdirSync(dir).filter(name => /^cloud-firestore-emulator-v[\d.]+\.jar$/.test(name)).sort() : [];
  if (!jars.length) throw new Error('No Firestore emulator jar: set FIRESTORE_EMULATOR_JAR.');
  return path.join(dir, jars.at(-1));
}
const java = process.env.JAVA_HOME ? path.join(process.env.JAVA_HOME, 'bin', 'java') : 'java';
const emulator = spawn(java, ['-Duser.language=en', '-Duser.country=US', '-jar', emulatorJar(), '--host', '127.0.0.1', '--port', String(port),
  '--project_id', project, '--single_project_mode', 'true'], { stdio: 'ignore' });
console.log(`emulator pid ${emulator.pid} on 127.0.0.1:${port}`);
const work = mkdtempSync(path.join(os.tmpdir(), 'propig-memo-listener-'));
const apps = [];
try {
  for (let attempt = 0; ; attempt += 1) {
    try { if ((await fetch(`http://127.0.0.1:${port}/`)).ok) break; } catch { /* starting */ }
    if (attempt > 120 || emulator.exitCode !== null) throw new Error('emulator did not start');
    await new Promise(resolve => setTimeout(resolve, 500));
  }
  const rules = await fetch(`http://127.0.0.1:${port}/emulator/v1/projects/${project}/databases/pppp:securityRules`, {
    method: 'PUT', headers: { 'content-type': 'application/json' },
    body: JSON.stringify({ rules: { files: [{ name: 'firestore.rules', content: readFileSync(path.join(here, 'firestore.rules'), 'utf8') }] } }),
  });
  assert.equal(rules.status, 200);

  // ------------------------------------------------------------ stand-ins and the app's hook
  const storage = new Map();
  globalThis.window = globalThis;
  globalThis.localStorage = { getItem: k => storage.get(k) ?? null, setItem: (k, v) => storage.set(k, String(v)), removeItem: k => storage.delete(k) };
  const bench = { db: null, user: null };
  globalThis.__memoListener = bench;
  const bundle = path.join(work, 'hook.cjs');
  // The hook and the reset guard in one bundle: one page's module state (what a reset in this tab notifies).
  const entry = path.join(work, 'entry.ts');
  writeFileSync(entry, [
    `export * from ${JSON.stringify(path.join(root, 'src/hooks/useStickyNotes.ts').replace(/\\/g, '/'))};`,
    `import * as guard from ${JSON.stringify(path.join(root, 'src/app/propig/_lib/geuttunWriteGuard.ts').replace(/\\/g, '/'))};`,
    'export { guard };',
  ].join('\n'));
  await build({
    entryPoints: [entry], outfile: bundle, bundle: true, platform: 'node', format: 'cjs',
    nodePaths: [path.join(here, 'node_modules')], logLevel: 'error',
    plugins: [{ name: 'stand-ins', setup(b) {
      b.onResolve({ filter: /^(react|@firebase\/firestore|@firebase\/app)$/ }, a => ({ path: require.resolve(a.path), external: true }));
      // The memo hook's Firestore calls go through the app's wrapper, with two hooks a check can set: another device acting
      // right before the hook's next transaction, or right before its next write of a matching path.
      b.onResolve({ filter: /^firebase\/firestore$/ }, a => /useStickyNotes\.ts$/.test(a.importer)
        ? { path: 'firestore-with-hooks', namespace: 'stand-in' } : { path: path.join(root, 'src/lib/geuttunFirestore.ts') });
      b.onResolve({ filter: /^(@\/firebase\/config|@\/contexts\/AuthContext)$/ }, a => ({ path: a.path, namespace: 'stand-in' }));
      b.onLoad({ filter: /^firestore-with-hooks$/, namespace: 'stand-in' }, () => {
        const wrapper = JSON.stringify(path.join(root, 'src/lib/geuttunFirestore.ts').replace(/\\/g, '/'));
        return { loader: 'js', resolveDir: root, contents: [
          `export * from ${wrapper};`,
          `import { runTransaction as run, setDoc as set } from ${wrapper};`,
          'const b = globalThis.__memoListener;',
          'export const runTransaction = async (...args) => { const hook = b.beforeTransaction; if (hook) { b.beforeTransaction = null; await hook(); } return run(...args); };',
          'export const setDoc = async (...args) => { const hook = b.beforeSetDoc; if (hook && hook.match(args[0].path)) { b.beforeSetDoc = null; await hook.run(); } return set(...args); };',
        ].join("\n") };
      });
      b.onLoad({ filter: /.*/, namespace: 'stand-in' }, a => ({ loader: 'js', contents: a.path === '@/firebase/config'
        ? 'const b=globalThis.__memoListener; export const db=b.db; export const auth={get currentUser(){return b.user;}}; export const ensureFirestorePersistence=()=>b.failPersistence>0?(b.failPersistence-=1,Promise.reject(new Error("set-up failed"))):Promise.resolve();'
        : 'const b=globalThis.__memoListener; export const useAuth=()=>({currentUser:b.user,loading:false});' }));
      b.onResolve({ filter: /^@\// }, a => {
        const base = path.join(root, 'src', a.path.slice(2));
        return { path: ['.ts', '.tsx'].map(ext => base + ext).find(existsSync) ?? base };
      });
    } }],
  });
  let nextApp = 0;
  function device(uid) {
    const app = initializeApp({ projectId: project, apiKey: 'demo-key', appId: 'demo-app' }, `memo-listener-${nextApp += 1}`);
    apps.push(app);
    const db = sdk.getFirestore(app, 'pppp');
    sdk.connectFirestoreEmulator(db, '127.0.0.1', port, { mockUserToken: { sub: uid, user_id: uid } });
    return db;
  }
  /** A tab: a new page of the hook module bound to [db]. */
  async function openTab(db) {
    bench.db = db;
    delete require.cache[bundle];
    const { useStickyNotes } = require(bundle);
    const tab = { api: null, shown: [] };
    function Page() { tab.api = useStickyNotes(); tab.shown.push(JSON.stringify(tab.api.notes)); return null; }
    await act(async () => { tab.renderer = create(React.createElement(Page)); });
    tab.close = () => act(async () => { tab.renderer.unmount(); });
    return tab;
  }
  async function until(check, label, timeout = 20_000) {
    const started = Date.now();
    while (!check()) {
      if (Date.now() - started > timeout) throw new Error('timed out: ' + label);
      await act(async () => { await new Promise(resolve => setTimeout(resolve, 20)); });
    }
  }
  const GEN = 1_800_000_000_000;
  const seenKey = uid => `geuttun-reset-seen:v1:${encodeURIComponent(uid)}`;
  const memo = (content, at, gen = 0) => ({ content, x: 120, y: 120, w: 280, h: 240, zIndex: 1, color: 'sun', tags: [], isPinned: false,
    isArchived: false, createdAt: at, updatedAt: at, geuttunGen: gen, geuttunGenAt: sdk.serverTimestamp() });
  const storageListeners = new Set();
  globalThis.addEventListener = (type, listener) => { if (type === 'storage') storageListeners.add(listener); };
  globalThis.removeEventListener = (type, listener) => { if (type === 'storage') storageListeners.delete(listener); };
  /** Another tab of this browser wrote [key]. */
  const otherTabWrote = key => act(async () => { for (const listener of [...storageListeners]) listener({ key }); });
  const write = (db, uid, id, value) => sdk.setDoc(sdk.doc(db, 'users', uid, 'stickyNotes', id), value);
  /**
   * The web memo screen keeps develop's auto import and writes (#198): a check of what the follow-up (docs/memo-performance.md
   * 4.7, an outbox) is to fix runs here and reports instead of failing. [label] names it; a report that it now holds is
   * printed too. Hooks a failed check may leave set are cleared.
   */
  async function known(label, check) {
    try {
      await check();
      console.log(`KNOWN now holds: ${label}`);
    } catch (error) {
      console.log(`KNOWN (develop's behaviour, 4.7): ${label}: ${String(error.message).split('\n')[0].slice(0, 160)}`);
    } finally {
      bench.beforeTransaction = null; bench.beforeSetDoc = null; bench.failPersistence = 0;
    }
  }
  let knownLabel = '';
  const knownAssert = new Proxy(assert, { get: (target, key) => (...args) => {
    try { target[key](...args); } catch (error) { console.log(`KNOWN (develop's behaviour, 4.7): ${knownLabel}: ${String(error.message).split('\n')[0]}`); }
  } });
  /** Polls the server (another device's read) until [id] matches [ready]; returns its data. */
  async function onServer(uid, id, ready, timeout = 30_000) {
    const reader = device(uid);
    const started = Date.now();
    for (;;) {
      const snapshot = await sdk.getDocFromServer(sdk.doc(reader, 'users', uid, 'stickyNotes', id)).catch(() => null);
      if (snapshot?.exists() && ready(snapshot.data())) return snapshot.data();
      if (Date.now() - started > timeout) throw new Error(`timed out waiting for ${id} on the server: ${JSON.stringify(snapshot?.data())}`);
      await act(async () => { await new Promise(resolve => setTimeout(resolve, 200)); });
    }
  }
  const everShown = (tab, uid, text) => tab.shown.some(list => list.includes(text)) || (storage.get(`sticky_notes:v1:${uid}`) ?? '').includes(text);

  // ------------------------------------------------------------ an open query's view from before the reset
  {
    const uid = 'listener-a';
    storage.clear();
    const db = device(uid);
    bench.user = { uid };
    await write(db, uid, 'n0', memo('리셋 전 메모', 1));
    // Another listener of this page keeps the query open and online with its view of the memo.
    let view = null;
    const keep = sdk.onSnapshot(sdk.collection(db, 'users', uid, 'stickyNotes'), { includeMetadataChanges: true }, snapshot => { view = snapshot; });
    await until(() => view && !view.metadata.fromCache, 'the query is open and synced');
    // This browser applied a reset; the server's deletes have not reached the open query yet.
    storage.set(seenKey(uid), String(GEN));
    const tab = await openTab(db); // the SDK hands the new listener the open query's view (fromCache false)
    await write(db, uid, 'n9', memo('리셋 뒤 메모', 9, GEN));
    await until(() => tab.api.notes.some(note => note.id === 'n9'), 'a memo of the generation shows');
    assert.ok(!everShown(tab, uid, '리셋 전 메모'), 'the open query\'s view from before the reset never shows or gets stored');
    keep();
    await tab.close();
    console.log('PASS real SDK: an already open query\'s view from before the reset never shows or gets stored');
  }

  // ------------------------------------------------------------ offline after the reset
  {
    const uid = 'listener-c';
    storage.clear();
    storage.set(seenKey(uid), String(GEN));
    const db = device(uid);
    bench.user = { uid };
    await write(db, uid, 'n9', memo('리셋 뒤 메모', 9, GEN));
    let view = null;
    const keep = sdk.onSnapshot(sdk.collection(db, 'users', uid, 'stickyNotes'), { includeMetadataChanges: true }, snapshot => { view = snapshot; });
    await until(() => view && !view.metadata.fromCache, 'cached');
    await sdk.disableNetwork(db);
    const tab = await openTab(db);
    await until(() => tab.api.notes.length === 1, 'the cache\'s memo of the generation shows offline');
    assert.equal(tab.api.notes[0].content, '리셋 뒤 메모');
    await sdk.enableNetwork(db);
    keep();
    await tab.close();
    console.log('PASS real SDK: offline after a reset, the cached memos of the generation show without the server');
  }

  // ------------------------------------------------------------ another tab applies the reset
  {
    const uid = 'listener-e';
    storage.clear();
    const firstDb = device(uid);
    const secondDb = device(uid);
    bench.user = { uid };
    await write(firstDb, uid, 'n0', memo('리셋 전 메모', 1));
    const first = await openTab(firstDb);
    const second = await openTab(secondDb);
    await until(() => first.api.notes.length === 1 && second.api.notes.length === 1, 'both tabs show the memo');
    storage.delete(`sticky_notes:v1:${uid}`);   // the reset held the memo store
    storage.set(seenKey(uid), String(GEN));      // and recorded the generation in a third tab
    first.shown.length = 0; second.shown.length = 0;
    await otherTabWrote(seenKey(uid));
    assert.deepEqual(first.api.notes, [], 'the first tab drops the older memos at once');
    assert.deepEqual(second.api.notes, [], 'so does the second');
    await write(firstDb, uid, 'n9', memo('리셋 뒤 메모', 9, GEN));
    await until(() => first.api.notes.length === 1 && second.api.notes.length === 1, 'both refill from the new generation');
    assert.ok(!everShown(first, uid, '리셋 전 메모') && !everShown(second, uid, '리셋 전 메모'), 'the older memo never comes back');
    await first.close(); await second.close();
    console.log('PASS real SDK: another tab\'s applied reset empties both open tabs at once; they refill from the new generation');
  }

  // ------------------------------------------------------------ the memo store keeps server memos and loads them again
  {
    const uid = 'listener-d';
    storage.clear();
    const db = device(uid);
    bench.user = { uid };
    await write(db, uid, 'n1', memo('서버에서 받은 메모', 3));
    const tab = await openTab(db);
    await until(() => tab.api.notes.length === 1, 'the memo arrives');
    await tab.close();
    const again = device(uid);
    await sdk.disableNetwork(again); // a new page, offline: only the memo store can answer
    const reopened = await openTab(again);
    await until(() => reopened.api.notes.length === 1, 'the memo store shows the memo');
    assert.equal(reopened.api.storageError, null, 'without the recovery path');
    await reopened.close();
    console.log('PASS real SDK: the memo store keeps server memos (geuttunGen, geuttunGenAt) and loads them again without recovery');
  }

  // ------------------------------------------------------------ an older list written back during the hold (Codex review of 7be51b3)
  {
    const uid = 'listener-f';
    storage.clear();
    storage.set(seenKey(uid), String(GEN));
    // Another tab wrote its list from before the reset back into the memo store while the reset was being held.
    storage.set(`sticky_notes:v1:${uid}`, JSON.stringify({ version: 1, notes: [
      { id: 'n0', content: '다른 탭이 다시 쓴 리셋 전 메모', x: 1, y: 1, w: 1, h: 1, zIndex: 1, color: 'sun', tags: [], isPinned: false, isArchived: false, createdAt: 1, updatedAt: 1, geuttunGen: 0 },
    ] }));
    const db = device(uid);
    bench.user = { uid };
    const tab = await openTab(db);
    await until(() => tab.shown.length > 1, 'rendered');
    await new Promise(resolve => setTimeout(resolve, 1000)); // the server's (empty) answer and any import
    assert.ok(!everShown(tab, uid, '다른 탭이 다시 쓴'), 'the older memo never shows or stays in the memo store');
    assert.ok([...storage.keys()].some(key => key.startsWith('geuttun-held:v2:')), 'it is held, not deleted');
    const onServer = await sdk.getDocsFromServer(sdk.collection(device(uid), 'users', uid, 'stickyNotes'));
    assert.equal(onServer.size, 0, 'and never imported to the server');
    await tab.close();
    console.log('PASS real SDK: an older list written back during the hold is held, never shown or imported');
  }

  // ------------------------------------------------------------ no import on an empty device cache answer
  await known("an empty device cache answer starts no import", async () => {
    const uid = 'listener-g';
    storage.clear();
    storage.set(`sticky_notes:v1:${uid}`, JSON.stringify({ version: 1, notes: [
      { id: 'local1', content: '이 기기의 메모', x: 1, y: 1, w: 1, h: 1, zIndex: 1, color: 'sun', tags: [], isPinned: false, isArchived: false, createdAt: 1, updatedAt: 1 },
    ] }));
    const writer = device(uid);
    await write(writer, uid, 's1', memo('서버의 메모', 5));
    const db = device(uid);
    await sdk.disableNetwork(db); // a new page offline: the device cache answers with an empty list
    bench.user = { uid };
    const tab = await openTab(db);
    await new Promise(resolve => setTimeout(resolve, 500));
    await sdk.enableNetwork(db);
    await until(() => tab.api.notes.some(note => note.id === 's1'), 'the server list arrives');
    await new Promise(resolve => setTimeout(resolve, 500));
    const onServer = await sdk.getDocsFromServer(sdk.collection(writer, 'users', uid, 'stickyNotes'));
    assert.deepEqual(onServer.docs.map(item => item.id), ['s1'], 'the empty cache answer imported nothing');
    await tab.close();
    console.log('PASS real SDK: an empty device cache answer never starts the one-time import');
  });

  // ------------------------------------------------------------ desktop widget subscription and reset notices
  for (const how of ['this tab', 'another tab']) {
    const uid = how === 'this tab' ? 'listener-h' : 'listener-i';
    storage.clear();
    const db = device(uid);
    bench.user = { uid };
    await write(db, uid, 'n0', memo('리셋 전 메모', 1));
    bench.db = db;
    delete require.cache[bundle];
    const page = require(bundle);
    const lists = [];
    const stop = page.subscribeStickyNotes(uid, notes => { lists.push(notes.map(note => note.content)); }, () => {});
    await until(() => lists.length && lists.at(-1).length === 1, 'the widget shows the memo');
    await sdk.disableNetwork(db); // the connection is gone: no new answer will come
    storage.set(seenKey(uid), String(GEN));
    if (how === 'this tab') page.guard.noteResetApplied?.(uid);
    else await otherTabWrote(seenKey(uid));
    assert.deepEqual(lists.at(-1), [], `the widget drops the older memo at once (${how}, offline)`);
    stop();
    await sdk.enableNetwork(db);
  }
  console.log('PASS real SDK: the desktop widget subscription drops older memos at once on a reset applied here or in another tab, offline');

  // ------------------------------------------------------------ another tab saves while this page holds and rewrites (02f3ce8 review)
  {
    const uid = 'listener-j';
    storage.clear();
    storage.set(seenKey(uid), String(GEN));
    const row = (id, content, gen) => ({ id, content, x: 1, y: 1, w: 1, h: 1, zIndex: 1, color: 'sun', tags: [], isPinned: false, isArchived: false, createdAt: 1, updatedAt: 1, geuttunGen: gen });
    storage.set(`sticky_notes:v1:${uid}`, JSON.stringify({ version: 1, notes: [row('n0', '리셋 전 메모', 0), row('n9', '리셋 뒤 메모', GEN)] }));
    const otherTabsSave = JSON.stringify({ version: 1, notes: [row('n9', '다른 탭의 새 편집', GEN)] });
    const db = device(uid);
    await write(db, uid, 'n9', memo('리셋 뒤 메모', 9, GEN));
    bench.user = { uid };
    const setItem = globalThis.localStorage.setItem;
    let raced = false;
    const storeWrites = [];
    globalThis.localStorage.setItem = (key, value) => {
      setItem(key, value);
      if (key === `sticky_notes:v1:${uid}`) storeWrites.push(JSON.parse(value).notes);
      if (!raced && key.startsWith('geuttun-held:v2:')) { raced = true; storage.set(`sticky_notes:v1:${uid}`, otherTabsSave); }
    };
    await sdk.disableNetwork(db); // no server answer while the page loads
    const tab = await openTab(db);
    await until(() => raced, 'the other tab saved during the hold');
    await new Promise(resolve => setTimeout(resolve, 300));
    globalThis.localStorage.setItem = setItem;
    // The rewrite never writes this page's stale copy (updatedAt 1) over the other tab's save. (Later, the SDK's own
    // answer with the server's version replaces it as any sync does.)
    assert.ok(!storeWrites.some(notes => notes.some(note => note.id === 'n9' && note.updatedAt === 1)),
      'the hold and rewrite never write the stale copy over the other tab\'s save');
    await sdk.enableNetwork(db);
    await tab.close();
    console.log('PASS real SDK: another tab\'s save during the hold and rewrite stays');
  }

  // ------------------------------------------------------------ a memo only in the memo store, edited before the first answer (4809ff1 review)
  for (const others of [false, true]) {
    const uid = others ? 'listener-l' : 'listener-k';
    storage.clear();
    const row = { id: 'n7', content: '이 기기에만 있는 메모', x: 30, y: 40, w: 300, h: 200, zIndex: 3, color: 'sky', tags: ['일'], isPinned: true, isArchived: false, createdAt: 5, updatedAt: 5 };
    // On the empty server, a second memo only this browser has, never edited (2f1cdd0 review: it dropped out).
    const untouched = { ...row, id: 'n3', content: '고치지 않은 메모', color: 'lime', x: 66, isPinned: false };
    storage.set(`sticky_notes:v1:${uid}`, JSON.stringify({ version: 1, notes: others ? [row] : [row, untouched] }));
    const db = device(uid);
    if (others) await write(db, uid, 's1', memo('서버의 다른 메모', 2));
    bench.user = { uid };
    await sdk.disableNetwork(db); // the edit is made before the server answers
    const tab = await openTab(db);
    await until(() => tab.api.notes.some(note => note.id === 'n7'), 'the memo store\'s memo shows');
    await act(async () => { tab.api.updateNote('n7', { content: '첫 답 전 편집' }); });
    await act(async () => { await new Promise(resolve => setTimeout(resolve, 600)); }); // its write is queued
    await sdk.enableNetwork(db);
    // The server answered (the import, if any, ran) and every queued write is acknowledged.
    await until(() => tab.api.notes.some(note => note.id === 'n7' && note.content === '첫 답 전 편집'), 'the edit stays');
    knownLabel = 'a server with other memos: the edited memo only this browser had is whole';
    await onServer(uid, 'n7', data => data.content === '첫 답 전 편집' && (others || data.createdAt !== undefined));
    if (!others) {
      const second = await onServer(uid, 'n3', data => data.createdAt !== undefined, 15_000);
      assert.deepEqual([second.content, second.color, second.x, second.isPinned], ['고치지 않은 메모', 'lime', 66, false], 'an empty server: the unedited memo goes up whole');
      assert.ok(tab.api.notes.some(note => note.id === 'n3'), 'an empty server: the unedited memo stays on the screen');
      assert.ok((storage.get(`sticky_notes:v1:${uid}`) ?? '').includes('고치지 않은 메모'), 'and in the memo store');
    }
    await tab.close();
    if (!others) {
      const reopened = await openTab(db);
      await until(() => reopened.api.notes.some(note => note.id === 'n3') && reopened.api.notes.some(note => note.id === 'n7'), 'both memos after reopening');
      await reopened.close();
    }
    const check = device(uid);
    const docs = await sdk.getDocsFromServer(sdk.collection(check, 'users', uid, 'stickyNotes'));
    const where = others ? 'a server with other memos' : 'an empty server';
    const stored = docs.docs.find(item => item.id === 'n7')?.data();
    assert.ok(stored, `${where}: the memo is on the server under its own ID`);
    for (const [field, value] of Object.entries({ x: 30, y: 40, w: 300, h: 200, zIndex: 3, color: 'sky', isPinned: true, isArchived: false, content: '첫 답 전 편집' })) {
      (others && field !== 'content' ? knownAssert : assert).deepEqual(stored[field], value, `${where}: ${field} on the server`);
    }
    (others ? knownAssert : assert).deepEqual(stored.tags, ['일'], `${where}: tags on the server`);
    (others ? knownAssert : assert).ok(stored.createdAt !== undefined, `${where}: createdAt on the server`);
    assert.equal(docs.docs.filter(item => item.data().content === '첫 답 전 편집').length, 1, `${where}: one document`);
    console.log(`PASS real SDK: a memo only in the memo store, edited before the first answer, reaches ${where} once under its own ID${others ? '' : ', whole; the unedited one goes up whole and both are there after reopening'}`);
  }

  // ------------------------------------------------------------ the first write of a memo the listener has not seen (42733a6 review)
  // Another device saved a newer colour, tags and position: this browser's body edit, made before the first answer from
  // a cold cache, changes only the body.
  await known("an edit from a cold cache keeps another device's colour, tags and position (the empty cache answer imports the older copy first)", async () => {
    const uid = 'listener-m';
    storage.clear();
    const otherDevice = device(uid);
    await write(otherDevice, uid, 'n5', { ...memo('다른 기기의 본문', 7), color: 'sky', tags: ['다른 기기'], x: 300, y: 310 });
    const stale = { id: 'n5', content: '이 기기의 옛 본문', x: 120, y: 120, w: 280, h: 240, zIndex: 1, color: 'sun', tags: [], isPinned: false, isArchived: false, createdAt: 1, updatedAt: 1 };
    storage.set(`sticky_notes:v1:${uid}`, JSON.stringify({ version: 1, notes: [stale] }));
    const db = device(uid); // no cache: the listener has not seen n5
    bench.user = { uid };
    await sdk.disableNetwork(db);
    const tab = await openTab(db);
    await until(() => tab.api.notes.some(note => note.id === 'n5'), 'the memo store\'s copy shows');
    await act(async () => { tab.api.updateNote('n5', { content: '이 창에서 고친 본문' }); });
    await act(async () => { await new Promise(resolve => setTimeout(resolve, 600)); }); // its write is queued
    await sdk.enableNetwork(db);
    const saved = await onServer(uid, 'n5', data => data.content === '이 창에서 고친 본문');
    await tab.close();
    assert.deepEqual([saved.color, saved.tags, saved.x, saved.y], ['sky', ['다른 기기'], 300, 310],
      'the other device\'s colour, tags and position stay');
    console.log('PASS real SDK: a body edit of a memo the listener has not seen keeps another device\'s colour, tags and position');
  });

  // The first write fails (here: Firestore set-up fails once); the edit stays queued and the memo the server does not
  // have is created whole once the write goes again, never from the changed fields alone.
  await known("after a failed first write the memo reaches the server whole", async () => {
    const uid = 'listener-n';
    storage.clear();
    const row = { id: 'n8', content: '이 기기에만 있는 메모', x: 44, y: 55, w: 300, h: 200, zIndex: 2, color: 'rose', tags: ['일'], isPinned: false, isArchived: false, createdAt: 5, updatedAt: 5 };
    storage.set(`sticky_notes:v1:${uid}`, JSON.stringify({ version: 1, notes: [row] }));
    const db = device(uid);
    await write(db, uid, 's1', memo('서버의 다른 메모', 2));
    bench.user = { uid };
    await sdk.disableNetwork(db);
    const tab = await openTab(db);
    await until(() => tab.api.notes.some(note => note.id === 'n8'), 'the memo store\'s memo shows');
    bench.failPersistence = 1;
    await act(async () => { tab.api.updateNote('n8', { content: '첫 쓰기가 실패한 편집' }); });
    await act(async () => { await new Promise(resolve => setTimeout(resolve, 600)); });
    assert.equal(bench.failPersistence, 0, 'the first write failed');
    await act(async () => { tab.api.updateNote('n8', { content: '실패 뒤 다시 고친 편집' }); });
    await act(async () => { await new Promise(resolve => setTimeout(resolve, 600)); });
    await sdk.enableNetwork(db);
    const saved = await onServer(uid, 'n8', data => data.content === '실패 뒤 다시 고친 편집' && data.createdAt !== undefined);
    assert.ok(tab.api.notes.some(note => note.id === 'n8' && note.content === '실패 뒤 다시 고친 편집'), 'the edit stayed on the screen');
    await tab.close();
    for (const [field, value] of Object.entries({ x: 44, y: 55, w: 300, h: 200, zIndex: 2, color: 'rose', isPinned: false, isArchived: false })) {
      assert.deepEqual(saved[field], value, `${field} on the server after the failed first write`);
    }
    assert.deepEqual(saved.tags, ['일']);
    console.log('PASS real SDK: after a failed first write, the newest edit reaches the server whole and stays on the screen');
  });

  // ------------------------------------------------------------ an edit made while the server does not answer, then a reload (38c1128 review)
  {
    const uid = 'listener-o';
    storage.clear();
    const row = { id: 'n6', content: '이 기기에만 있는 메모', x: 77, y: 88, w: 300, h: 200, zIndex: 4, color: 'lime', tags: ['보관'], isPinned: true, isArchived: false, createdAt: 5, updatedAt: 5 };
    const untouched = { ...row, id: 'n4', content: '고치지 않은 다른 메모', color: 'sky', x: 12 };
    storage.set(`sticky_notes:v1:${uid}`, JSON.stringify({ version: 1, notes: [row, untouched] }));
    const db = device(uid);
    bench.user = { uid };
    await sdk.disableNetwork(db); // the server does not answer
    const first = await openTab(db);
    await until(() => first.api.notes.some(note => note.id === 'n6'), 'the memo store\'s memo shows');
    await act(async () => { first.api.updateNote('n6', { content: '답 없는 동안 고친 메모' }); });
    await act(async () => { await new Promise(resolve => setTimeout(resolve, 1500)); });
    assert.ok(first.api.notes.some(note => note.content === '답 없는 동안 고친 메모'), 'the edit stays on the screen without an answer');
    assert.ok((storage.get(`sticky_notes:v1:${uid}`) ?? '').includes('답 없는 동안 고친 메모'), 'and in the memo store');
    await first.close(); // closed before any answer
    await sdk.enableNetwork(db);
    const second = await openTab(db); // the page opened again; the SDK still holds the edit's write
    const saved = await onServer(uid, 'n6', data => data.content === '답 없는 동안 고친 메모' && data.createdAt !== undefined);
    await until(() => second.api.notes.some(note => note.id === 'n6' && note.content === '답 없는 동안 고친 메모'), 'the reopened page shows the edit');
    // The other memo only this browser had goes up whole too (the list held only this browser's own unsent write).
    const other = await onServer(uid, 'n4', data => data.createdAt !== undefined, 15_000);
    assert.deepEqual([other.content, other.color, other.x], ['고치지 않은 다른 메모', 'sky', 12], 'the unedited memo after the reload');
    assert.ok(second.api.notes.some(note => note.id === 'n4'), 'and it stays on the reopened screen');
    await second.close();
    for (const [field, value] of Object.entries({ x: 77, y: 88, w: 300, h: 200, zIndex: 4, color: 'lime', isPinned: true, isArchived: false })) {
      assert.deepEqual(saved[field], value, `${field} on the server after the reload`);
    }
    assert.deepEqual(saved.tags, ['보관']);
    console.log('PASS real SDK: an edit made while the server does not answer stays; after a reload the memo reaches the server whole');
  }

  // ------------------------------------------------------------ completing a partial document: another device deletes it (b329f35 review)
  // A document made by an edit alone (no createdAt) is listed; its completion is scheduled; another device deletes the
  // memo right before the completion's transaction. The memo is not brought back.
  await known("a memo another device deletes is not brought back by a later import of this browser's copy", async () => {
    const uid = 'listener-p';
    storage.clear();
    const other = device(uid);
    await write(other, uid, 'n7', { content: '편집만 닿은 본문', updatedAt: sdk.serverTimestamp(), geuttunGen: 0, geuttunGenAt: sdk.serverTimestamp() });
    const row = { id: 'n7', content: '편집만 닿은 본문', x: 44, y: 55, w: 300, h: 200, zIndex: 2, color: 'rose', tags: ['일'], isPinned: true, isArchived: false, createdAt: 5, updatedAt: 5 };
    storage.set(`sticky_notes:v1:${uid}`, JSON.stringify({ version: 1, notes: [row] }));
    let deleted = false;
    bench.beforeTransaction = async () => { await sdk.deleteDoc(sdk.doc(other, 'users', uid, 'stickyNotes', 'n7')); deleted = true; };
    const db = device(uid);
    bench.user = { uid };
    const tab = await openTab(db);
    await until(() => deleted, 'the other device deleted the memo before the completion ran');
    await until(() => !tab.api.notes.some(note => note.id === 'n7'), 'the deletion reaches the list');
    await act(async () => { await new Promise(resolve => setTimeout(resolve, 1500)); });
    await tab.close();
    bench.beforeTransaction = null;
    const after = await sdk.getDocFromServer(sdk.doc(device(uid), 'users', uid, 'stickyNotes', 'n7'));
    assert.equal(after.exists(), false, 'the memo deleted on another device is not brought back');
    console.log('PASS real SDK: a memo another device deletes while its completion is scheduled is not brought back');
  });

  // ------------------------------------------------------------ completing a partial document: other copies, a later create (b329f35 review)
  // The server lists only a partial document. It is completed; no other copy of the memo store goes up; another device
  // that creates a memo under such a copy's ID meanwhile keeps its value.
  {
    const uid = 'listener-q';
    storage.clear();
    const other = device(uid);
    await write(other, uid, 'n7', { content: '편집만 닿은 본문', updatedAt: sdk.serverTimestamp(), geuttunGen: 0, geuttunGenAt: sdk.serverTimestamp() });
    const row = (id, content) => ({ id, content, x: 44, y: 55, w: 300, h: 200, zIndex: 2, color: 'rose', tags: ['일'], isPinned: true, isArchived: false, createdAt: 5, updatedAt: 5 });
    storage.set(`sticky_notes:v1:${uid}`, JSON.stringify({ version: 1, notes: [row('n7', '편집만 닿은 본문'), row('n2', '이 기기의 다른 사본')] }));
    let created = false;
    const createOnOther = async () => {
      if (created) return;
      created = true;
      await write(other, uid, 'n2', { ...memo('다른 기기가 늦게 만든 메모', 11), color: 'sky' });
    };
    bench.beforeSetDoc = { match: p => p.endsWith('/n2'), run: createOnOther }; // the other device's create lands first
    const db = device(uid);
    bench.user = { uid };
    const tab = await openTab(db);
    await until(() => tab.api.notes.some(note => note.id === 'n7'), 'the partial document is listed');
    await known('a partial document only this browser has a full copy of is completed', async () => {
      const completed = await onServer(uid, 'n7', data => data.createdAt !== undefined, 5_000);
      assert.deepEqual([completed.content, completed.color, completed.x, completed.isPinned], ['편집만 닿은 본문', 'rose', 44, true]);
    });
    bench.beforeSetDoc = { match: p => p.endsWith('/n2'), run: createOnOther };
    await act(async () => { await new Promise(resolve => setTimeout(resolve, 1500)); });
    const uploaded = await sdk.getDocFromServer(sdk.doc(device(uid), 'users', uid, 'stickyNotes', 'n2'));
    assert.equal(uploaded.exists(), false, 'no other copy of the memo store goes up');
    await createOnOther(); // the other device's create, now (if this page never wrote n2)
    await act(async () => { await new Promise(resolve => setTimeout(resolve, 1500)); });
    await tab.close();
    bench.beforeSetDoc = null;
    const late = await sdk.getDocFromServer(sdk.doc(device(uid), 'users', uid, 'stickyNotes', 'n2'));
    assert.deepEqual([late.data().content, late.data().color], ['다른 기기가 늦게 만든 메모', 'sky'], 'the later server value under that ID stays');
    console.log('PASS real SDK: a list with only a partial document uploads no other copy and keeps a later create (as in develop)');
  }

  // ------------------------------------------------------------ two tabs, one signs out normally
  {
    const uid = 'listener-b';
    storage.clear();
    const firstDb = device(uid);
    const secondDb = device(uid);
    bench.user = { uid };
    await sdk.setDoc(sdk.doc(firstDb, 'users', uid, 'stickyNotes', 'n1'), memo('처음', 1));
    const first = await openTab(firstDb);
    const second = await openTab(secondDb);
    await until(() => second.api.notes.length === 1 && first.api.notes.length === 1, 'both tabs show the memo');
    await sdk.disableNetwork(secondDb); // the second tab goes offline and edits
    await act(async () => { second.api.updateNote('n1', { content: '오프라인 편집' }); });
    const waiting = second.api.flushNote('n1').catch(() => undefined);
    // The first tab signs out normally: as on develop, nothing clears the SDK's cache or its queue.
    await first.close();
    await sdk.enableNetwork(secondDb);
    await waiting;
    const check = device(uid);
    const saved = await sdk.getDocFromServer(sdk.doc(check, 'users', uid, 'stickyNotes', 'n1'));
    assert.equal(saved.get('content'), '오프라인 편집', 'the other tab\'s waiting edit reaches the server');
    await second.close();
    console.log('PASS real SDK: a normal sign-out in one tab keeps the other tab\'s waiting edit, which reaches the server');
  }
  console.log('memo listener emulator checks PASS (KNOWN lines: develop\'s behaviour, docs/memo-performance.md 4.7); real hook, wrapper and web SDK, local emulator only.');
} finally {
  await Promise.all(apps.map(app => deleteApp(app).catch(() => {})));
  emulator.kill();
  rmSync(work, { recursive: true, force: true });
}
process.exit(0);
