#!/usr/bin/env node
// Memo load/save timing (docs/memo-performance.md) on a local Firestore emulator behind a latency proxy. Nothing here
// reaches a real Firebase project: the project is demo-*, every client connects to 127.0.0.1, and the emulator runs from
// the Firebase CLI's cached jar with the checked-in firestore.rules (database pppp, the app's).
//
//   JAVA_HOME=<JRE 21> node scripts/measure-memo-speed.mjs [--rtt 0,100,300] [--runs 5] [--notes 60] [--json out.json]
//
// PROPIG_ROOT=<another checkout> measures that checkout's web code with this script (before/after comparisons); the
// packages always come from this checkout's node_modules. FIRESTORE_EMULATOR_JAR picks the jar, MEMO_SPEED_PORT the
// emulator port (the proxy uses the next two).
//
// Web rows run the app's real code: src/hooks/useStickyNotes.ts (a React hook, rendered with react-test-renderer) and
// saveStickyNoteText, over the app's write-fenced Firestore wrapper (src/lib/geuttunFirestore.ts) and the real web SDK.
// Only Firebase Auth is a stand-in: its start-up reload (accounts:lookup, which the web SDK awaits before the first
// onAuthStateChanged) is one HTTP request on a new connection through the same proxy (2 RTT; real HTTPS adds TLS and,
// with an expired ID token, a token refresh). Android rows replay the RPC order of the Kotlin widget code
// (FirestoreWidgetSource, WidgetRepository) with the web SDK: the same reads, transactions and commits, one after the
// other where the Kotlin code waits for each. WorkManager start-up and Glance redraw time are not included.
import { spawn } from 'node:child_process';
import { createRequire } from 'node:module';
import { existsSync, mkdtempSync, readdirSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import http from 'node:http';
import net from 'node:net';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { performance } from 'node:perf_hooks';

const here = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const root = path.resolve(process.env.PROPIG_ROOT || here);
const args = process.argv.slice(2);
const option = (name, fallback) => {
  const index = args.indexOf(`--${name}`);
  return index >= 0 ? args[index + 1] : fallback;
};
const rtts = option('rtt', '0,100,300').split(',').map(Number);
const runs = Number(option('runs', '5'));
const noteCount = Number(option('notes', '60'));
const jsonOut = option('json', null);
const project = 'demo-propig-memo-speed';
const port = Number(process.env.MEMO_SPEED_PORT || 18531);
const proxyPort = port + 1;
const authProxyPort = port + 2;

const require = createRequire(path.join(here, 'package.json'));
const React = require('react');
const { create } = require('react-test-renderer');
const { build } = require('esbuild');
const { initializeApp, deleteApp } = require('@firebase/app');
const sdk = require('@firebase/firestore');

// ------------------------------------------------------------------------------------------------ emulator

function emulatorJar() {
  if (process.env.FIRESTORE_EMULATOR_JAR) return process.env.FIRESTORE_EMULATOR_JAR;
  const dir = path.join(os.homedir(), '.cache', 'firebase', 'emulators');
  const jars = existsSync(dir) ? readdirSync(dir).filter(name => /^cloud-firestore-emulator-v[\d.]+\.jar$/.test(name)).sort() : [];
  if (!jars.length) throw new Error('No Firestore emulator jar: run the Firebase CLI emulator once or set FIRESTORE_EMULATOR_JAR.');
  return path.join(dir, jars.at(-1));
}

async function startEmulator() {
  const java = process.env.JAVA_HOME ? path.join(process.env.JAVA_HOME, 'bin', 'java') : 'java';
  const child = spawn(java, ['-Duser.language=en', '-Duser.country=US', '-jar', emulatorJar(), '--host', '127.0.0.1', '--port', String(port), '--project_id', project,
    '--single_project_mode', 'true'], { stdio: ['ignore', 'pipe', 'pipe'] });
  console.log(`emulator pid ${child.pid} on 127.0.0.1:${port}`);
  let log = '';
  child.stdout.on('data', data => { log += data; });
  child.stderr.on("data", data => { log += data; if (process.env.MEMO_SPEED_DEBUG) process.stderr.write(data); });
  for (let attempt = 0; attempt < 120; attempt += 1) {
    if (child.exitCode !== null) throw new Error('Emulator exited:\n' + log);
    try {
      const response = await fetch(`http://127.0.0.1:${port}/`);
      if (response.ok) break;
    } catch { /* not up yet */ }
    await new Promise(resolve => setTimeout(resolve, 500));
  }
  const rules = readFileSync(path.join(here, 'firestore.rules'), 'utf8');
  const response = await fetch(`http://127.0.0.1:${port}/emulator/v1/projects/${project}/databases/pppp:securityRules`, {
    method: 'PUT', headers: { 'content-type': 'application/json' },
    body: JSON.stringify({ rules: { files: [{ name: 'firestore.rules', content: rules }] } }),
  });
  if (response.status !== 200) throw new Error('Rules not loaded: ' + await response.text());
  return child;
}

// ------------------------------------------------------------------------------------------------ latency proxy

let rtt = 0;
/**
 * TCP proxy: a new connection's first bytes leave after one RTT (the handshake), every chunk then takes RTT/2 each way,
 * in order. Bandwidth is not limited.
 */
function startProxy(listenPort, targetPort) {
  const sockets = new Set();
  const server = net.createServer(client => {
    const upstream = net.connect(targetPort, '127.0.0.1');
    sockets.add(client); sockets.add(upstream);
    const opened = performance.now();
    // One queue and one timer per direction: separate timers can fire out of order (Node groups them by delay), which
    // would corrupt the stream.
    const pipe = (from, to, readyAt) => {
      const queue = [];
      let timer = null;
      let ended = false;
      const drain = () => {
        timer = null;
        while (queue.length && queue[0].due <= performance.now()) {
          const { chunk } = queue.shift();
          if (!to.destroyed) to.write(chunk);
        }
        if (queue.length) timer = setTimeout(drain, Math.max(0, queue[0].due - performance.now()));
        else if (ended && !to.destroyed) to.end();
      };
      from.on('data', chunk => {
        const last = queue.length ? queue.at(-1).due : 0;
        queue.push({ chunk, due: Math.max(performance.now() + rtt / 2, readyAt + rtt / 2, last) });
        if (timer === null) timer = setTimeout(drain, Math.max(0, queue[0].due - performance.now()));
      });
      from.on('end', () => {
        ended = true;
        if (timer === null) drain();
      });
      from.on('error', () => to.destroy());
      from.on('close', () => sockets.delete(from));
    };
    pipe(client, upstream, opened + rtt);
    pipe(upstream, client, 0);
  });
  server.listen(listenPort, '127.0.0.1');
  return { close: () => { for (const socket of sockets) socket.destroy(); server.close(); } };
}

// Firebase Auth start-up stand-in: one request on a new connection, answered at once.
const authServer = http.createServer((_, response) => { response.writeHead(200); response.end('{}'); });
const authLookup = () => new Promise((resolve, reject) => {
  const request = http.request({ host: '127.0.0.1', port: authProxyPort, path: '/accounts:lookup', method: 'POST', agent: false }, response => {
    response.resume();
    response.on('end', resolve);
  });
  request.on('error', reject);
  request.end('{}');
});

// ------------------------------------------------------------------------------------------------ data

const documents = `projects/${project}/databases/pppp/documents`;
function memoContent(index) {
  return `메모 ${index}\n` + '오늘 할 일과 생각을 적어 둔 메모입니다. '.repeat(6);
}
function firestoreNote(index, now) {
  return {
    content: { stringValue: memoContent(index) }, x: { integerValue: 120 }, y: { integerValue: 120 }, w: { integerValue: 280 },
    h: { integerValue: 240 }, zIndex: { integerValue: index + 1 }, color: { stringValue: 'sun' }, tags: { arrayValue: {} },
    isPinned: { booleanValue: false }, isArchived: { booleanValue: false },
    createdAt: { timestampValue: new Date(now - index * 1000).toISOString() }, updatedAt: { timestampValue: new Date(now - index * 1000).toISOString() },
    geuttunGen: { integerValue: 0 },
  };
}
function localNote(index, now) {
  return { id: `note-${index}`, content: memoContent(index), x: 120, y: 120, w: 280, h: 240, zIndex: index + 1, color: 'sun', tags: [],
    isPinned: false, isArchived: false, createdAt: now - index * 1000, updatedAt: now - index * 1000 };
}

/** Seeds [count] memos of [uid] straight into the emulator (owner access, no proxy). */
async function seed(uid, count) {
  const now = Date.now();
  const writes = [];
  for (let index = 0; index < count; index += 1) {
    writes.push({ update: { name: `${documents}/users/${uid}/stickyNotes/note-${index}`, fields: firestoreNote(index, now) } });
  }
  const response = await fetch(`http://127.0.0.1:${port}/v1/${documents}:commit`, {
    method: 'POST', headers: { 'content-type': 'application/json', authorization: 'Bearer owner' }, body: JSON.stringify({ writes }),
  });
  if (!response.ok) throw new Error('Seed failed: ' + await response.text());
  return Array.from({ length: count }, (_, index) => localNote(index, now));
}

let nextDevice = 0;
const devices = [];
/** A new device: its own app, Firestore instance and connection through the proxy. */
function device(uid) {
  const app = initializeApp({ projectId: project, apiKey: 'demo-key', appId: 'demo-app' }, `memo-speed-${nextDevice += 1}`);
  const db = sdk.getFirestore(app, 'pppp');
  sdk.connectFirestoreEmulator(db, '127.0.0.1', proxyPort, { mockUserToken: { sub: uid, user_id: uid } });
  devices.push(app);
  return db;
}
const uid = (label) => `${label}-${Math.random().toString(36).slice(2, 10)}`;

// ------------------------------------------------------------------------------------------------ the app's web code

const storage = new Map();
const localStorageStub = {
  getItem: key => storage.get(key) ?? null, setItem: (key, value) => { storage.set(key, String(value)); },
  removeItem: key => { storage.delete(key); }, key: index => [...storage.keys()][index] ?? null, get length() { return storage.size; },
};
globalThis.window = globalThis;
globalThis.localStorage = localStorageStub;
globalThis.IS_REACT_ACT_ENVIRONMENT = false;

// What the mocked '@/firebase/config' and '@/contexts/AuthContext' read: the run's database and the stand-in account.
const bench = { db: null, user: null, loading: true, listeners: new Set() };
globalThis.__memoBench = bench;
const setAuth = (user, loading) => {
  bench.user = user; bench.loading = loading;
  for (const listener of bench.listeners) listener();
};

const work = mkdtempSync(path.join(os.tmpdir(), 'propig-memo-speed-'));
const bundle = path.join(work, 'memo.cjs');
await build({
  entryPoints: [path.join(root, 'src/hooks/useStickyNotes.ts')], outfile: bundle, bundle: true, platform: 'node', format: 'cjs',
  nodePaths: [path.join(here, 'node_modules')], logLevel: 'error',
  plugins: [{
    name: 'memo-speed', setup(b) {
      b.onResolve({ filter: /^(react|@firebase\/firestore|@firebase\/app)$/ }, a => ({ path: require.resolve(a.path), external: true }));
      b.onResolve({ filter: /^firebase\/firestore$/ }, () => ({ path: path.join(root, 'src/lib/geuttunFirestore.ts') }));
      b.onResolve({ filter: /^(@\/firebase\/config|@\/contexts\/AuthContext)$/ }, a => ({ path: a.path, namespace: 'bench' }));
      b.onLoad({ filter: /.*/, namespace: 'bench' }, a => ({
        loader: 'js',
        contents: a.path === '@/firebase/config'
          ? `const b = globalThis.__memoBench;
             export const db = b.db;
             export const auth = { get currentUser() { return b.loading ? null : b.user; } };
             export const ensureFirestorePersistence = () => Promise.resolve();`
          : `import { useSyncExternalStore } from 'react';
             const b = globalThis.__memoBench;
             const subscribe = listener => { b.listeners.add(listener); return () => b.listeners.delete(listener); };
             export function useAuth() {
               const user = useSyncExternalStore(subscribe, () => (b.loading ? null : b.user));
               const loading = useSyncExternalStore(subscribe, () => b.loading);
               return { currentUser: user, loading };
             }`,
      }));
      b.onResolve({ filter: /^@\// }, a => {
        const base = path.join(root, 'src', a.path.slice(2));
        const file = ['.ts', '.tsx', '/index.ts'].map(ext => base + ext).find(existsSync);
        return { path: file ?? base };
      });
    },
  }],
});

/** The hook module for a new page (its module state, like a page load), bound to [db]. */
function loadHookModule(db) {
  bench.db = db;
  delete require.cache[bundle];
  return require(bundle);
}

const wait = ms => new Promise(resolve => setTimeout(resolve, ms));
async function until(check, label, timeout = 30_000) {
  const started = performance.now();
  while (!check()) {
    if (performance.now() - started > timeout) throw new Error('timed out: ' + (typeof label === 'function' ? label() : label));
    await wait(2);
  }
  return performance.now();
}

/**
 * Opens the memo list on a new page of a new device: [cached] memos already in this browser (warm) or none (cold).
 * Returns when the list shows all memos, with the page to keep using.
 */
async function openList(account, memos, cached) {
  storage.clear();
  if (cached) {
    storage.set(`sticky_notes:v1:${account}`, JSON.stringify({ version: 1, notes: memos }));
    // What the app left from the last sign-in on this device (src/utils/lastAccountHint.ts in the version that has it).
    storage.set('propig-last-account:v1', account);
  }
  const db = device(account);
  const { useStickyNotes } = loadHookModule(db);
  let api = null;
  let firstShown = null;
  const started = performance.now();
  function Page() {
    // 49ac6cd passed the remembered account here to show its copy before Auth answered (withdrawn: Codex review);
    // later versions ignore the option and show memos only once Auth confirmed the session.
    api = useStickyNotes({ previewOwner: bench.loading ? storage.get('propig-last-account:v1') ?? null : null });
    if (firstShown === null && api.notes.length >= memos.length) firstShown = performance.now();
    return null;
  }
  setAuth(null, true);
  const page = create(React.createElement(Page));
  void authLookup().then(() => setAuth({ uid: account }, false));
  await until(() => firstShown !== null, 'list shown');
  return { get api() { return api; }, page, db, shownAfter: firstShown - started };
}

async function webCold(account, memos) {
  const opened = await openList(account, memos, false);
  opened.page.unmount();
  return opened.shownAfter;
}

async function webWarm(account, memos) {
  const opened = await openList(account, memos, true);
  opened.page.unmount();
  return opened.shownAfter;
}

/** Typing into one memo: shown on this page, then seen by another device that is listening (the 450 ms batch included). */
async function webTyping(account, memos) {
  const opened = await openList(account, memos, true);
  await until(() => opened.api.previewing !== true && !bench.loading, 'signed in');
  await wait(300 + rtt * 3); // the first server snapshot has landed
  const other = device(account);
  const text = `다른 기기 확인 ${Math.random()}`;
  let seenAt = null;
  const stop = sdk.onSnapshot(sdk.doc(other, 'users', account, 'stickyNotes', memos[0].id), snapshot => {
    if (seenAt === null && snapshot.get('content') === text && !snapshot.metadata.fromCache) seenAt = performance.now();
  });
  await wait(300 + rtt * 3); // the other device's listener is live
  const started = performance.now();
  opened.api.updateNote(memos[0].id, { content: text });
  const shown = await until(() => opened.api.notes.find(note => note.id === memos[0].id)?.content === text, 'typing shown');
  await until(() => seenAt !== null, () => 'other device; page error: ' + opened.api.storageError);
  // An explicit save (reminder flush): the write's server answer.
  const flushStarted = performance.now();
  await opened.api.flushNote(memos[0].id);
  const confirmed = performance.now() - flushStarted;
  stop();
  opened.page.unmount();
  return { shown: shown - started, otherDevice: seenAt - started, confirmed };
}

/** The text save of src/hooks/useStickyNotes.ts saveStickyNoteText (the desktop memo editor's save). */
async function webTextSave(account, memos) {
  const db = device(account);
  const { saveStickyNoteText } = loadHookModule(db);
  setAuth({ uid: account }, false);
  const before = memos[1].content;
  // Warm the connection the way an open editor has it: the listener of the desktop widget.
  const stop = sdk.onSnapshot(sdk.doc(db, 'users', account, 'stickyNotes', memos[1].id), () => {});
  await wait(300 + rtt * 3);
  const started = performance.now();
  await saveStickyNoteText(account, { id: memos[1].id, content: before + '\n추가 한 줄', previousContent: before });
  const elapsed = performance.now() - started;
  stop();
  return elapsed;
}

// ------------------------------------------------------------------------------------------------ Android RPC order

const marker = (db, account) => sdk.doc(db, 'users', account, 'accountState', 'geuttunReset');
const scopeReads = (db, account) => [
  () => sdk.getDocsFromServer(sdk.collection(db, 'users', account, 'todoListTasks')),
  () => sdk.getDocFromServer(sdk.doc(db, 'users', account, 'habitTracker', 'workspace')),
  () => sdk.getDocsFromServer(sdk.collection(db, 'users', account, 'stickyNotes')),
];

async function warmDevice(account) {
  const db = device(account);
  await sdk.getDocFromServer(marker(db, account)); // the app process already has its channel
  return db;
}

/** WidgetRepository.refresh of todo, habit and memo: the reset check, then each scope (develop: one after another). */
async function androidRefresh(account, version) {
  const db = await warmDevice(account);
  const started = performance.now();
  if (version === 'before') {
    await sdk.getDocFromServer(marker(db, account));
    for (const read of scopeReads(db, account)) await read();
  } else {
    await Promise.all([sdk.getDocFromServer(marker(db, account)), ...scopeReads(db, account).map(read => read())]);
  }
  return performance.now() - started;
}

/** WidgetRepository.flush of one memo line (FirestoreWidgetSource.appendMemoLine), then the refresh of the memo scope. */
async function androidAppend(account, memos, version) {
  const db = await warmDevice(account);
  const memo = sdk.doc(db, 'users', account, 'stickyNotes', memos[2].id);
  const receipt = sdk.doc(db, 'users', account, 'geuttunWidgetReceipts', `action-${Math.random().toString(36).slice(2)}`);
  const started = performance.now();
  await sdk.getDocFromServer(marker(db, account)); // the queue's reset check
  if (version === 'before') await sdk.getDocFromServer(marker(db, account)); // the same check again for the action
  await sdk.runTransaction(db, async transaction => {
    await transaction.get(marker(db, account)); // guardReset
    if ((await transaction.get(receipt)).exists()) return;
    const snapshot = await transaction.get(memo);
    transaction.update(memo, { content: snapshot.get('content') + '\n위젯 한 줄', updatedAt: sdk.serverTimestamp(), geuttunGen: 0, geuttunGenAt: sdk.serverTimestamp() });
    transaction.set(receipt, { kind: 'memo-append', at: sdk.serverTimestamp(), geuttunGen: 0, geuttunGenAt: sdk.serverTimestamp() });
  });
  const committed = performance.now() - started;
  if (version === 'before') {
    await sdk.getDocFromServer(marker(db, account));
    await sdk.getDocsFromServer(sdk.collection(db, 'users', account, 'stickyNotes'));
  } else {
    await Promise.all([sdk.getDocFromServer(marker(db, account)), sdk.getDocsFromServer(sdk.collection(db, 'users', account, 'stickyNotes'))]);
  }
  return { committed, redrawn: performance.now() - started };
}

// ------------------------------------------------------------------------------------------------ run

const median = values => {
  const sorted = [...values].sort((a, b) => a - b);
  return sorted[Math.floor(sorted.length / 2)];
};

const emulator = await startEmulator();
const proxy = startProxy(proxyPort, port);
authServer.listen(0, '127.0.0.1');
await new Promise(resolve => authServer.once('listening', resolve));
const authProxy = startProxy(authProxyPort, authServer.address().port);
const results = [];
try {
  for (const value of rtts) {
    rtt = value;
    const samples = {};
    const add = (name, ms) => { (samples[name] ??= []).push(ms); };
    for (let run = 0; run < runs; run += 1) {
      const account = uid('memo');
      const memos = await seed(account, noteCount);
      add('web.cold.list', await webCold(account, memos));
      add('web.warm.list', await webWarm(account, memos));
      const typing = await webTyping(account, memos);
      add('web.typing.shown', typing.shown);
      add('web.typing.otherDevice', typing.otherDevice);
      add('web.flush.confirmed', typing.confirmed);
      add('web.textSave', await webTextSave(account, memos));
      for (const version of ['before', 'after']) {
        add(`android.refresh.${version}`, await androidRefresh(account, version));
        const append = await androidAppend(account, memos, version);
        add(`android.append.committed.${version}`, append.committed);
        add(`android.append.redrawn.${version}`, append.redrawn);
      }
      await Promise.all(devices.splice(0).map(app => deleteApp(app).catch(() => {})));
    }
    const row = Object.fromEntries(Object.entries(samples).map(([name, values]) => [name, Math.round(median(values))]));
    results.push({ rtt: value, ...row });
    console.log(`RTT ${value} ms: ` + JSON.stringify(row));
  }
} finally {
  proxy.close();
  authProxy.close();
  authServer.close();
  emulator.kill();
  rmSync(work, { recursive: true, force: true });
}

const names = Object.keys(results[0]).filter(name => name !== 'rtt');
console.log('\n| 항목 | ' + results.map(row => `RTT ${row.rtt} ms`).join(' | ') + ' |');
console.log('|---|' + results.map(() => '---:').join('|') + '|');
for (const name of names) console.log(`| ${name} | ` + results.map(row => row[name]).join(' | ') + ' |');
console.log(`\nsource: ${root}  runs: ${runs}  memos: ${noteCount}  (median ms)`);
if (jsonOut) writeFileSync(jsonOut, JSON.stringify({ source: root, runs, notes: noteCount, results }, null, 2));
process.exit(0);
