// 대시보드 '배치 초기화'가 보호할 위젯의 자리와 숨김을 지키는지 확인한다.
// 실제 dashboardPreferences.ts를 React 렌더러로 실행하고, 게스트(localStorage)와 계정(Firestore 트랜잭션) 두 경로를 본다.
//   node scripts/verify-dashboard-layout-reset.mjs
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import vm from 'node:vm';
import { createRequire } from 'node:module';

const require = createRequire(path.resolve(process.env.PROPIG_TEST_RUNTIME || process.cwd(), 'package.json'));
const React = require('react'), { act, create } = require('react-test-renderer'), ts = require('typescript');
globalThis.IS_REACT_ACT_ENVIRONMENT = true;
const source = fs.readFileSync('src/app/propig/_lib/dashboardPreferences.ts', 'utf8');
const code = ts.transpileModule(source, { compilerOptions: { module: ts.ModuleKind.CommonJS, target: ts.ScriptTarget.ES2020, jsx: ts.JsxEmit.React } }).outputText;
const WIDGETS = ['memo', 'habit', 'todo'];
const layoutKey = 'propig:widget-layout:v1';
const plain = value => JSON.parse(JSON.stringify(value)); // values from the vm realm

function load(uid) {
  const storage = new Map(), listeners = new Map(), writes = [];
  let remote = null, snapshotHandler = null;
  const window = {
    localStorage: { getItem: k => storage.get(k) ?? null, setItem: (k, v) => storage.set(k, v) },
    navigator: {},
    addEventListener: (k, f) => { if (!listeners.has(k)) listeners.set(k, new Set()); listeners.get(k).add(f); },
    removeEventListener: (k, f) => listeners.get(k)?.delete(f),
    dispatchEvent: e => { for (const f of listeners.get(e.type) || []) f(e); },
  };
  const firestore = {
    doc: (_, ...parts) => parts.join('/'),
    onSnapshot: (ref, options, ok) => { snapshotHandler = ok; return () => { snapshotHandler = null; }; },
    runTransaction: async (_, callback) => callback({
      get: async () => ({ exists: () => remote != null, data: () => remote }),
      set: (ref, data, options) => { writes.push({ ref, data, options }); remote = { ...remote, ...data }; },
    }),
  };
  const modules = {
    react: React, 'firebase/firestore': firestore,
    '@/constants/propigStore': { PROPIG_WIDGET_IDS: WIDGETS },
    '@/firebase/config': { auth: { currentUser: uid ? { uid } : null }, db: {} },
    './mobileDashboardWidget': { getDashboardPlatform: () => 'web' },
  };
  const exports = {};
  vm.runInNewContext(code, { exports, require: name => modules[name] ?? (() => { throw new Error('unexpected import ' + name); })(),
    window, CustomEvent: class { constructor(type, init) { this.type = type; this.detail = init?.detail; } }, console });
  return { exports, storage, writes, setRemote: value => { remote = value; },
    deliver: async () => act(async () => snapshotHandler({ metadata: { fromCache: false, hasPendingWrites: false }, exists: () => remote != null, data: () => remote })) };
}

async function render(env, uid) {
  let out, root;
  function Probe() { out = env.exports.useDashboardLayout(uid); return null; }
  await act(async () => { root = create(React.createElement(Probe)); });
  return { get out() { return out; }, close: () => act(async () => root.unmount()) };
}

const saved = { order: ['habit', 'todo', 'memo'], hidden: ['habit', 'todo'] };
const expected = { order: ['habit', 'memo', 'todo'], hidden: ['habit'] };

// An old layout must keep the remaining order and visibility without rewriting storage on load.
{
  const env = load(null);
  const previous = JSON.stringify({ order: ['market', ...saved.order], hidden: ['market', ...saved.hidden] });
  env.storage.set(layoutKey, previous);
  const view = await render(env, null);
  assert.deepEqual(plain({ order: view.out.order, hidden: view.out.hidden }), saved);
  assert.equal(env.storage.get(layoutKey), previous);
  await view.close();
  console.log('PASS legacy layouts ignore discontinued widgets without modifying stored data');
}

// Guest (localStorage).
{
  const env = load(null);
  env.storage.set(layoutKey, JSON.stringify(saved));
  const view = await render(env, null);
  assert.deepEqual(plain({ order: view.out.order, hidden: view.out.hidden }), saved);
  await act(async () => view.out.reset(['habit']));
  assert.deepEqual(JSON.parse(env.storage.get(layoutKey)), expected, 'guest reset moved or unhid the web-retired widget');
  await act(async () => view.out.reset());
  assert.deepEqual(JSON.parse(env.storage.get(layoutKey)), { order: WIDGETS, hidden: [] }, 'plain reset is the default layout');
  await view.close();
  console.log('PASS guest reset keeps the protected widget in place and hidden; a plain reset is still the default');
}

// Account (shared layout document, transaction against the latest server copy).
{
  const env = load('owner');
  env.setRemote(saved);
  const view = await render(env, 'owner');
  await env.deliver();
  // Another device moved habit after this view's snapshot; the reset keeps the latest position.
  env.setRemote({ order: ['todo', 'habit', 'memo'], hidden: ['habit', 'todo'] });
  await act(async () => { view.out.reset(['habit']); await new Promise(resolve => setTimeout(resolve, 20)); });
  assert.equal(env.writes.length, 1, 'one account write');
  assert.equal(env.writes[0].ref, 'users/owner/propigStore/dashboardLayout');
  assert.deepEqual(plain({ order: env.writes[0].data.order, hidden: env.writes[0].data.hidden }),
    { order: ['memo', 'habit', 'todo'], hidden: ['habit'] }, 'account reset moved or unhid the web-retired widget');
  await view.close();
  console.log('PASS account reset writes the shared layout from the latest document and keeps habit in place and hidden');
}

// The web dashboard passes the widgets it does not show.
const dashboard = fs.readFileSync('src/components/propig/PropigDashboard.tsx', 'utf8');
assert.match(dashboard, /onClick=\{\(\) => resetWidgetLayout\(webRetiredWidgetIds\)\}/, 'reset button keeps web-retired widgets');
assert.match(dashboard, /plainWeb \? PROPIG_STORE_APPS\.filter\(\(app\) => !isPropigStoreAppOn\(app, 'web'\)\)/, 'only an ordinary browser keeps retired widgets out of the reset');
console.log('PASS dashboard reset button passes the web-retired widgets (ordinary browser only)');
