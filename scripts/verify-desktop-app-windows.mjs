// 그뚠웹·그뚠뎃 기능 분리: 상점 목록의 제공처(surfaces)와, 그뚠뎃 메인 창에서 자기 앱 창으로 여는 화면을 확인한다.
// - 앱 창 경로는 apps/habit-windows/WidgetManager.cs의 WidgetEntry.All MenuPath(습관 보기는 HabitViews)와 같아야
//   그뚠뎃이 창을 찾는다. 새 창이나 바뀐 창 ID·제목은 MiraBox 작업환경 복구(WindowLayoutLaunchTargets.WidgetIds)에 영향이 있다.
// - 실제 DesktopWindowLinks를 React 렌더러로 실행해 링크 클릭과 메뉴 이동이 메인 창 대신 앱 창을 여는지 본다.
//   node scripts/verify-desktop-app-windows.mjs
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import vm from 'node:vm';
import { createRequire } from 'node:module';

const require = createRequire(path.resolve(process.env.PROPIG_TEST_RUNTIME || process.cwd(), 'package.json'));
const React = require('react'), { act, create } = require('react-test-renderer'), ts = require('typescript');
globalThis.IS_REACT_ACT_ENVIRONMENT = true;
const plain = value => JSON.parse(JSON.stringify(value)); // values from the vm realm

function load(file, modules = {}, globals = {}) {
  const source = fs.readFileSync(file, 'utf8');
  const code = ts.transpileModule(source, { compilerOptions: {
    module: ts.ModuleKind.CommonJS, target: ts.ScriptTarget.ES2020, jsx: ts.JsxEmit.React,
  } }).outputText;
  const exports = {};
  vm.runInNewContext(code, { exports, URL, console, ...globals,
    require: name => modules[name] ?? (() => { throw new Error(`unexpected import ${name} in ${file}`); })() });
  return exports;
}

// 1. 남아 있는 프로그램은 세 플랫폼에서 모두 제공한다.
const store = load('src/constants/propigStore.ts');
for (const app of store.PROPIG_STORE_APPS) {
  assert(Array.isArray(app.surfaces) && app.surfaces.length > 0, `${app.id} names where it is offered`);
  assert(['window', 'main'].includes(app.desktopOpen), `${app.id} says how 그뚠뎃 opens it`);
  assert(store.isPropigStoreAppOn(app, 'app') && store.isPropigStoreAppOn(app, 'desktop'), `${app.id} stays in 그뚠앱 and 그뚠뎃`);
  assert.equal(store.isPropigStoreAppOnWeb(app.id), true, `${app.id} on 그뚠웹`);
}
assert(!store.PROPIG_STORE_APPS.some(app => app.id === 'market'));
assert.equal(store.isPropigStoreAppOnWeb('unknown'), false);
assert.deepEqual(plain(store.PROPIG_STORE_APPS.filter(app => app.desktopOpen === 'window').map(app => app.id)),
  ['memos', 'habit', 'todo', 'calculator']);
console.log('PASS store programs: no retired market widget; 메모장·습관·할일·계산기 open as 그뚠뎃 app windows');

// 2. 앱 창 경로는 그뚠뎃이 이미 가진 창의 MenuPath와 같다(새 창·새 제목 없음).
const windows = load('src/lib/desktopAppWindows.ts', { '@/constants/propigStore': store });
const expectedPaths = ['/propig/memos', '/habit-tracker', '/todo-list', '/propig/calculator', '/sticky-notes', '/bookmarks',
  '/habit-tracker/stats', '/habit-tracker/manage', '/habit-tracker/manual'];
assert.deepEqual([...windows.DESKTOP_APP_WINDOW_PATHS].sort(), [...expectedPaths].sort());

const manager = fs.readFileSync('apps/habit-windows/WidgetManager.cs', 'utf8');
const nativeWindows = new Map();
for (const [, id, label, menuPath] of manager.matchAll(/new\("([a-z-]+)", "([^"]+)", DesktopSurface\.\w+, "(\/[^"]*)"\)/g))
  nativeWindows.set(menuPath, { id, label });
for (const [, id, , menuPath] of manager.matchAll(/\("(habit-[a-z]+)", "([a-z]+)", "(\/habit-tracker\/[a-z]+)"\)/g))
  nativeWindows.set(menuPath, { id, label: '습관 트래커' });
assert(manager.includes('HabitTracker,'), 'the habit tracker window is in WidgetEntry.All');
for (const windowPath of windows.DESKTOP_APP_WINDOW_PATHS)
  assert(nativeWindows.has(windowPath), `그뚠뎃 has a window for ${windowPath} (WidgetEntry.All MenuPath or HabitViews)`);
// MiraBox 작업환경 복구가 쓰는 창 ID. 이 작업은 바꾸지 않는다.
for (const [windowPath, id] of [['/propig/memos', 'memo-workspace'], ['/todo-list', 'todo-planner'], ['/sticky-notes', 'sticky-notes'],
  ['/propig/calculator', 'calculator'], ['/bookmarks', 'bookmarks']])
  assert.equal(nativeWindows.get(windowPath)?.id, id, `${windowPath} keeps window ID ${id}`);
assert.match(manager, /HabitTracker = new\("habit-daily", "습관 트래커", DesktopSurface\.HabitDaily, "\/habit-tracker"\)/);
console.log(`PASS ${windows.DESKTOP_APP_WINDOW_PATHS.size} app window paths match existing 그뚠뎃 windows (no new window IDs)`);

const base = 'https://propig.example/propig?windows=dashboard';
const cases = [
  ['/propig/memos', '/propig/memos'], ['/propig/memos/', '/propig/memos'], ['https://propig.example/todo-list', '/todo-list'],
  ['/habit-tracker/stats', '/habit-tracker/stats'], ['/propig/market', null], ['/propig/pc-widgets', null], ['/propig', null],
  ['/propig/memos?memo=abc', null], ['/todo-list#today', null], ['https://other.example/propig/memos', null], ['http://[', null],
];
for (const [href, expected] of cases) assert.equal(windows.desktopAppWindowPath(href, base), expected, href);
console.log('PASS link addresses: same-site app paths open windows; PC 위젯·대시보드 and deep links stay in the main window');

// 3. 메인 창의 링크와 메뉴 이동.
class FakeEventTarget {
  listeners = new Map();
  addEventListener(type, listener, capture) { this.listeners.set(`${type}:${Boolean(capture)}`, listener); }
  removeEventListener(type, listener, capture) {
    if (this.listeners.get(`${type}:${Boolean(capture)}`) === listener) this.listeners.delete(`${type}:${Boolean(capture)}`);
  }
  fire(type, event, capture = false) { this.listeners.get(`${type}:${capture}`)?.(event); return event; }
}
class Element {
  constructor(link) { this.link = link; }
  closest(selector) { assert.equal(selector, 'a[href]'); return this.link; }
}
class CustomEvent {
  constructor(type, init) { this.type = type; this.detail = init?.detail; this.cancelable = Boolean(init?.cancelable); this.defaultPrevented = false; }
  preventDefault() { if (this.cancelable) this.defaultPrevented = true; }
}
const document = new FakeEventTarget(), window = new FakeEventTarget();
window.location = { href: base };
const links = load('src/components/desktop/DesktopWindowLinks.tsx', {
  react: React, '@/lib/desktopAppWindows': windows,
}, { document, window, Element, CustomEvent });

const opened = [];
let root;
await act(async () => { root = create(React.createElement(links.DesktopWindowLinks, { openTarget: target => opened.push(target) })); });
assert(document.listeners.has('click:true'), 'link clicks are seen in the capture phase, before Next.js navigates');

function click(href, init = {}) {
  const link = href == null ? null : { href, target: init.target ?? '', hasAttribute: name => name === 'download' && Boolean(init.download) };
  const event = { button: 0, metaKey: false, ctrlKey: false, shiftKey: false, altKey: false, defaultPrevented: false,
    stopped: false, target: new Element(link), ...init.event,
    preventDefault() { this.defaultPrevented = true; }, stopPropagation() { this.stopped = true; } };
  return document.fire('click', event, true);
}
let event = click('https://propig.example/propig/memos');
assert(event.defaultPrevented && event.stopped, 'the main window does not navigate to the memo page');
assert.deepEqual(opened, ['/propig/memos']);
event = click('https://propig.example/habit-tracker/manage');
assert.deepEqual(opened.at(-1), '/habit-tracker/manage');
for (const [href, init] of [
  ['https://propig.example/propig/market', {}], ['https://propig.example/propig/memos', { target: '_blank' }],
  ['https://propig.example/propig/memos', { download: true }], ['https://propig.example/todo-list', { event: { ctrlKey: true } }],
  ['https://propig.example/todo-list', { event: { button: 1 } }], ['https://propig.example/todo-list', { event: { defaultPrevented: true } }],
  [null, {}],
]) {
  const before = opened.length;
  event = click(href, init);
  assert.equal(opened.length, before, `${href} ${JSON.stringify(init)} is left alone`);
  assert.equal(event.stopped, false);
}

const navigate = href => window.fire('propig:before-navigation', new CustomEvent('propig:before-navigation', { cancelable: true, detail: { href } }));
event = navigate('/todo-list');
assert(event.defaultPrevented, 'the sidebar keeps the main window where it is');
assert.equal(opened.at(-1), '/todo-list');
event = navigate('/propig/pc-widgets');
assert.equal(event.defaultPrevented, false);
assert.equal(opened.at(-1), '/todo-list');
const before = opened.length;
window.fire('propig:before-navigation', new CustomEvent('propig:before-navigation', { cancelable: false, detail: { href: '/todo-list' } }));
assert.equal(opened.length, before, 'an announcement that cannot be cancelled does not also open a window');

await act(async () => root.unmount());
assert.equal(document.listeners.size + window.listeners.size, 0, 'listeners are removed with the main window session');
console.log('PASS main window: links and menu moves to app screens open their 그뚠뎃 window; other screens navigate as before');

// 4. 메인 창(그뚠뎃 대시보드)만 연결된 계정으로 이 동작을 켠다.
const providers = fs.readFileSync('src/app/providers.tsx', 'utf8');
assert.match(providers, /<DesktopSession fullPage>\s*\{\(\{ notifyHabitWrite, openTarget \}\) => \(/);
assert.match(providers, /<DesktopWindowLinks openTarget=\{openTarget\} \/>/);
console.log('PASS providers: only the signed-in 그뚠뎃 main window opens app windows from links');
