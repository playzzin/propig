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
import { existsSync, mkdtempSync, readdirSync, readFileSync, rmSync } from 'node:fs';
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
  await build({
    entryPoints: [path.join(root, 'src/hooks/useStickyNotes.ts')], outfile: bundle, bundle: true, platform: 'node', format: 'cjs',
    nodePaths: [path.join(here, 'node_modules')], logLevel: 'error',
    plugins: [{ name: 'stand-ins', setup(b) {
      b.onResolve({ filter: /^(react|@firebase\/firestore|@firebase\/app)$/ }, a => ({ path: require.resolve(a.path), external: true }));
      b.onResolve({ filter: /^firebase\/firestore$/ }, () => ({ path: path.join(root, 'src/lib/geuttunFirestore.ts') }));
      b.onResolve({ filter: /^(@\/firebase\/config|@\/contexts\/AuthContext)$/ }, a => ({ path: a.path, namespace: 'stand-in' }));
      b.onLoad({ filter: /.*/, namespace: 'stand-in' }, a => ({ loader: 'js', contents: a.path === '@/firebase/config'
        ? 'const b=globalThis.__memoListener; export const db=b.db; export const auth={get currentUser(){return b.user;}}; export const ensureFirestorePersistence=()=>Promise.resolve();'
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
    const tab = { api: null };
    function Page() { tab.api = useStickyNotes(); return null; }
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
  const memo = (content, at) => ({ content, x: 120, y: 120, w: 280, h: 240, zIndex: 1, color: 'sun', tags: [], isPinned: false,
    isArchived: false, createdAt: at, updatedAt: at, geuttunGen: 0, geuttunGenAt: sdk.serverTimestamp() });

  // ------------------------------------------------------------ the same documents from the server after a reset
  {
    const uid = 'listener-a';
    const db = device(uid);
    bench.user = { uid };
    await sdk.setDoc(sdk.doc(db, 'users', uid, 'stickyNotes', 'n1'), memo('리셋 뒤 메모', 1));
    // Another listener of this page keeps the list in the SDK's cache, then the connection drops.
    let view = null;
    const keep = sdk.onSnapshot(sdk.collection(db, 'users', uid, 'stickyNotes'), { includeMetadataChanges: true }, snapshot => { view = snapshot; });
    await until(() => view && !view.metadata.fromCache, 'the list is cached');
    await sdk.disableNetwork(db);
    const GEN = 1_800_000_000_000;
    storage.set(`geuttun-reset-seen:v1:${uid}`, String(GEN)); // this browser applied a reset; its memo store was held
    const tab = await openTab(db);
    await until(() => view.metadata.fromCache, 'offline');
    assert.equal(tab.api.notes.length, 0, 'the cached list is not used before the server answered under the reset');
    await sdk.enableNetwork(db); // the server answers with the same documents: only fromCache changes
    await until(() => tab.api.notes.length === 1, 'a metadata-only server answer shows the list');
    assert.equal(tab.api.notes[0].content, '리셋 뒤 메모');
    assert.equal(storage.get(`sticky_notes:server-after:v1:${uid}`), String(GEN), 'and records the answer for the generation');
    keep();
    await tab.close();
    console.log('PASS real SDK: after a reset, a server answer with the same documents (metadata only) shows the list and is recorded');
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
  console.log('2 memo listener emulator checks PASS; real hook, wrapper and web SDK, local emulator only.');
} finally {
  await Promise.all(apps.map(app => deleteApp(app).catch(() => {})));
  emulator.kill();
  rmSync(work, { recursive: true, force: true });
}
process.exit(0);
