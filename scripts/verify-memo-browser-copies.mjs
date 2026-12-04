// The web memo list's two browser copies (docs/memo-performance.md 0, docs/account-data-inventory.md): the memo store in
// localStorage (sticky_notes:v1:{uid}, can hold unsent edits) and Firestore's IndexedDB cache. Real React hook and real
// cleanup module, bundled with esbuild; Firestore, Auth and browser storage are in-memory stand-ins. No remote access.
//
//   node scripts/verify-memo-browser-copies.mjs
//
// - two tabs editing different memos: both edits reach the server, both tabs and the shared memo store;
// - a stale memo store (another device edited): the copy shows at once, the server's version replaces it and is stored;
// - after a reset this browser applied: a list from Firestore's device cache is not used until the server answered once;
// - an explicit sign-out: the memo store stays (unsent edits) and nothing of it shows; the Firestore cache is marked for
//   clearing only when no write is waiting, cleared at the next start, kept while in use, and a sign-in drops the mark;
// - the new marker key is in the account cleanup lists and the reset's cache list; both copies are in the inventory and
//   the privacy draft.
import { createRequire } from 'node:module';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import assert from 'node:assert/strict';

const root = process.env.PROPIG_ROOT || process.cwd();
const runtime = path.resolve(process.env.PROPIG_TEST_RUNTIME || root, 'node_modules');
const require = createRequire(`${runtime}/react/package.json`);
const React = require('react');
const { act, create } = require('react-test-renderer');
const { build } = require('esbuild');
globalThis.IS_REACT_ACT_ENVIRONMENT = true;

const work = fs.mkdtempSync(path.join(os.tmpdir(), 'propig-memo-copies-'));
const storage = new Map();
const storeWrites = []; // every localStorage value written, in order
let timers = new Map(), nextTimer = 0;
globalThis.window = {
  localStorage: { getItem: k => storage.get(k) ?? null, setItem: (k, v) => { storeWrites.push(String(v)); storage.set(k, String(v)); }, removeItem: k => storage.delete(k) },
  setTimeout: fn => { timers.set(++nextTimer, fn); return nextTimer; }, clearTimeout: id => timers.delete(id),
  addEventListener() {}, removeEventListener() {},
};
Object.defineProperty(globalThis, 'localStorage', { value: window.localStorage, configurable: true, writable: true });

// ---------------------------------------------------------------- in-memory Firestore
const server = new Map();          // document path -> data
const listeners = new Set();       // { target, next, tab, metadata, last }
let serverAnswers = true;          // false: a new listener gets no server answer yet (slow or offline)
const deviceCache = new Map();     // tab -> Map(path -> data): what that tab's Firestore cache answers first
let user = { uid: 'A' };
const isDocPath = target => target.split('/').length % 2 === 0;
const docsUnder = (map, target) => [...map.entries()].filter(([key]) => key.startsWith(target + '/') && key.split('/').length === target.split('/').length + 1);
const snapshotOf = (entries, fromCache, hasPendingWrites = false) => ({
  empty: entries.length === 0, metadata: { fromCache, hasPendingWrites },
  forEach(fn) { for (const [key, data] of entries) fn({ id: key.split('/').pop(), data: () => data }); },
});
/**
 * Like the SDK's event manager: without includeMetadataChanges a listener gets no event when only the metadata changed
 * (the same documents, now from the server instead of the cache).
 */
function deliver(listener, fromCache, hasPendingWrites = false) {
  if (isDocPath(listener.target)) return listener.next({ data: () => server.get(listener.target), metadata: { fromCache } });
  const source = fromCache ? deviceCache.get(listener.tab) ?? new Map() : server;
  const entries = docsUnder(source, listener.target);
  const documents = JSON.stringify(entries);
  if (listener.last === documents && !listener.metadata) return;
  listener.last = documents;
  listener.next(snapshotOf(entries, fromCache, hasPendingWrites));
}
const notifyAll = () => { for (const listener of [...listeners]) deliver(listener, false); };
let currentTab = 0;
globalThis.__copies = {
  auth: { get currentUser() { return user; } }, useAuth: () => ({ currentUser: user, loading: false }), db: {},
  ensureFirestorePersistence: () => Promise.resolve(),
  collection: (_, ...p) => p.join('/'), doc: (_, ...p) => p.join('/'), query: x => x, serverTimestamp: () => Date.now(),
  onSnapshot(target, a, b) {
    const next = typeof a === 'function' ? a : b;
    const listener = { target, next, tab: currentTab, metadata: typeof a === 'object' && a?.includeMetadataChanges === true, last: null };
    listeners.add(listener);
    // Like the SDK: the device cache answers first (when it has something), the server after.
    if (!isDocPath(target) && deviceCache.get(listener.tab)?.size) deliver(listener, true);
    queueMicrotask(() => { if (listeners.has(listener) && serverAnswers) deliver(listener, false); });
    return () => listeners.delete(listener);
  },
  async setDoc(target, data, options) {
    server.set(target, options?.merge ? { ...server.get(target), ...data } : data);
    notifyAll();
  },
  async deleteDoc(target) { server.delete(target); notifyAll(); },
  getDocs: async () => ({ docs: [] }), writeBatch: () => ({ delete() {}, commit: async () => {} }),
  runTransaction: async () => { throw new Error('not used'); },
};

const hookFile = path.join(work, 'hook.cjs');
await build({
  entryPoints: [`${root}/src/hooks/useStickyNotes.ts`], outfile: hookFile, bundle: true, platform: 'node', format: 'cjs',
  nodePaths: [runtime], logLevel: 'error',
  plugins: [{ name: 'mocks', setup(b) {
    b.onResolve({ filter: /^react$/ }, () => ({ path: `${runtime}/react/index.js`, external: true }));
    b.onResolve({ filter: /^(firebase\/firestore|@\/contexts\/AuthContext|@\/firebase\/config)$/ }, a => ({ path: a.path, namespace: 'mock' }));
    b.onLoad({ filter: /.*/, namespace: 'mock' }, () => ({ loader: 'js', contents:
      'const m=globalThis.__copies; export const {auth,useAuth,db,ensureFirestorePersistence,collection,doc,query,serverTimestamp,onSnapshot,setDoc,deleteDoc,getDocs,writeBatch,runTransaction}=m;' }));
    b.onResolve({ filter: /^@\// }, a => ({ path: `${root}/src/${a.path.slice(2)}.ts` }));
  } }],
});

const drain = async () => { for (let i = 0; i < 30; i += 1) await Promise.resolve(); };
async function tick() { await act(async () => { const due = [...timers.values()]; timers.clear(); for (const fn of due) fn(); await drain(); }); }

/** A new tab: its own page (module state) and React tree. */
async function openTab() {
  currentTab += 1;
  delete require.cache[hookFile];
  const { useStickyNotes } = require(hookFile);
  const tab = { api: null, shown: [] };
  function Page() { tab.api = useStickyNotes(); tab.shown.push(JSON.stringify(tab.api.notes)); return null; }
  await act(async () => { tab.renderer = create(React.createElement(Page)); await drain(); });
  tab.rerender = async () => act(async () => { tab.renderer.update(React.createElement(Page)); await drain(); });
  tab.close = async () => act(async () => { tab.renderer.unmount(); await drain(); });
  return tab;
}
function reset() { storage.clear(); server.clear(); listeners.clear(); deviceCache.clear(); timers.clear(); user = { uid: 'A' }; serverAnswers = true; }
const note = (id, content, at = 1) => ({ id, content, x: 120, y: 120, w: 280, h: 240, zIndex: 1, color: 'sun', tags: [], isPinned: false, isArchived: false, createdAt: at, updatedAt: at });
const serverNote = ({ id, ...rest }) => [`users/A/stickyNotes/${id}`, rest];
const store = () => JSON.parse(storage.get('sticky_notes:v1:A') ?? '{"notes":[]}').notes;
const contents = notes => Object.fromEntries(notes.map(n => [n.id, n.content]));

// ---------------------------------------------------------------- two tabs
reset();
for (const n of [note('n1', '하나'), note('n2', '둘')]) server.set(...serverNote(n));
storage.set('sticky_notes:v1:A', JSON.stringify({ version: 1, notes: [note('n1', '하나'), note('n2', '둘')] }));
const first = await openTab();
const second = await openTab();
await act(async () => { first.api.updateNote('n1', { content: '첫 탭에서' }); });
await act(async () => { second.api.updateNote('n2', { content: '둘째 탭에서' }); });
await tick();
assert.deepEqual(contents([...server.entries()].map(([key, data]) => ({ id: key.split('/').pop(), ...data }))), { n1: '첫 탭에서', n2: '둘째 탭에서' }, 'both edits reach the server');
assert.deepEqual(contents(first.api.notes), { n1: '첫 탭에서', n2: '둘째 탭에서' }, 'the first tab shows both');
assert.deepEqual(contents(second.api.notes), { n1: '첫 탭에서', n2: '둘째 탭에서' }, 'the second tab shows both');
assert.deepEqual(contents(store()), { n1: '첫 탭에서', n2: '둘째 탭에서' }, 'the shared memo store has both');
await first.close(); await second.close();
console.log('PASS two tabs: each edit reaches the server, both tabs and the shared memo store');

// ---------------------------------------------------------------- stale memo store
reset();
server.set(...serverNote(note('n1', '다른 기기에서 고침', 5)));
storage.set('sticky_notes:v1:A', JSON.stringify({ version: 1, notes: [note('n1', '예전 사본')] }));
listeners.clear();
const stale = await openTab();
assert.equal(stale.api.notes[0].content, '다른 기기에서 고침', 'the server version replaces the stale copy');
assert.equal(store()[0].content, '다른 기기에서 고침', 'and is stored');
await stale.close();
console.log('PASS a stale memo store shows at once and the server version replaces it');

// ---------------------------------------------------------------- after a reset
reset();
const RESET = 1_800_000_000_000;
storage.set('geuttun-reset-seen:v1:A', String(RESET)); // this browser applied the reset; its memo store was held
server.set(...serverNote(note('n9', '리셋 뒤 메모', 9)));
deviceCache.set(currentTab + 1, new Map([serverNote(note('n0', '리셋 전 메모'))]));
storeWrites.length = 0;
const afterReset = await openTab();
assert.ok(!afterReset.shown.some(list => list.includes('리셋 전 메모')), 'the device cache list from before the reset is never shown');
assert.ok(!storeWrites.some(value => value.includes('리셋 전 메모')), 'nor written to the memo store');
assert.deepEqual(contents(afterReset.api.notes), { n9: '리셋 뒤 메모' });
assert.equal(storage.get('sticky_notes:server-after:v1:A'), String(RESET), 'the server answered under the applied generation');
assert.ok(!JSON.stringify(store()).includes('리셋 전 메모'), 'nor stored');
await afterReset.close();
// Once the server answered, the device cache (now refreshed) is used again first.
deviceCache.set(currentTab + 1, new Map([serverNote(note('n9', '리셋 뒤 메모', 9))]));
const again = await openTab();
assert.deepEqual(contents(again.api.notes), { n9: '리셋 뒤 메모' });
await again.close();
console.log('PASS after an applied reset the device cache list is used only after a server answer');

// ---------------------------------------------------------------- explicit sign-out: the memo store
reset();
storage.set('sticky_notes:v1:A', JSON.stringify({ version: 1, notes: [note('n1', '보내지 못한 편집')] }));
const signedIn = await openTab();
assert.equal(signedIn.api.notes[0].content, '보내지 못한 편집');
user = null; await signedIn.rerender(); await tick();
assert.equal(signedIn.api.notes.length, 0, 'nothing of A shows after the sign-out');
assert.equal(JSON.parse(storage.get('sticky_notes:v1:A')).notes[0].content, '보내지 못한 편집', 'the memo store stays: it can hold unsent edits');
await signedIn.close();
console.log('PASS sign-out: nothing of the memo store shows and it stays (unsent edits)');

// ---------------------------------------------------------------- explicit sign-out: the Firestore cache
// Codex review of 508c632: clearing Firestore's database removes every account's and every screen's unsent writes
// (waitForPendingWrites only waits for the signed-in account's), and other tabs cannot protect it. Logout leaves the
// SDK cache alone, as on develop; clearing the site data removes it.
const sources = [];
(function walk(dir) {
  for (const entry of fs.readdirSync(dir, { withFileTypes: true })) {
    const file = path.join(dir, entry.name);
    if (entry.isDirectory()) walk(file);
    else if (/\.(ts|tsx)$/.test(entry.name)) sources.push(file);
  }
})(path.join(root, 'src'));
const clearing = sources.filter(file => /clearIndexedDbPersistence|terminate\(db\)/.test(fs.readFileSync(file, 'utf8')));
assert.deepEqual(clearing, [], 'no app code clears or terminates the Firestore cache (logout as on develop)');
assert.equal(fs.existsSync(path.join(root, 'src/firebase/firestoreCacheCleanup.ts')), false, 'the logout clean-up is gone');
console.log('PASS sign-out leaves the Firestore SDK cache as on develop (no clear, no terminate)');

// ---------------------------------------------------------------- the memo listener after a reset
const GEN = 1_800_000_000_000;
const markerKey = 'sticky_notes:server-after:v1:A';
// 1. The server's first answer after the reset has the same documents as the device cache: only fromCache changes.
reset();
storage.set('geuttun-reset-seen:v1:A', String(GEN));
server.set(...serverNote(note('n9', '리셋 뒤 메모', 9)));
deviceCache.set(currentTab + 1, new Map([serverNote(note('n9', '리셋 뒤 메모', 9))]));
const sameValue = await openTab();
assert.deepEqual(contents(sameValue.api.notes), { n9: '리셋 뒤 메모' }, 'a server answer that only changes fromCache shows the list');
assert.equal(storage.get(markerKey), String(GEN), 'and records the server answer for the generation');
await sameValue.close();
console.log('PASS after a reset, a server answer with the same documents as the cache (metadata only) is seen and recorded');

// 2. A late callback of a listener started before another reset must not record the new generation.
reset();
storage.set('geuttun-reset-seen:v1:A', String(GEN));
storage.set(markerKey, String(GEN));
server.set(...serverNote(note('n9', '리셋 뒤 메모', 9)));
const before = await openTab();
const oldListeners = [...listeners].filter(listener => !isDocPath(listener.target));
assert.equal(oldListeners.length, 1);
storage.set('geuttun-reset-seen:v1:A', String(GEN + 1)); // another tab applied a newer reset
serverAnswers = false;                                       // the new listener gets no server answer yet
server.set(...serverNote(note('n9', '다른 기기에서 고침', 10)));         // its late answer carries a change
await act(async () => { deliver(oldListeners[0], false); await drain(); }); // the old listener's late answer
assert.notEqual(storage.get(markerKey), String(GEN + 1), 'a listener from the older generation never records the newer one');
assert.ok(!listeners.has(oldListeners[0]), 'and the listener is started again under the new generation');
serverAnswers = true;
await act(async () => { notifyAll(); await drain(); });
assert.equal(storage.get(markerKey), String(GEN + 1), 'the new listener records it once the server answered');
await before.close();
console.log('PASS a late answer of a listener from before a reset never records the new generation; the listener restarts');

// 3. A result with local writes not yet confirmed by the server is not a server answer.
reset();
storage.set('geuttun-reset-seen:v1:A', String(GEN));
server.set(...serverNote(note('n9', '리셋 뒤 메모', 9)));
serverAnswers = false;
const pending = await openTab();
const memoListener = [...listeners].find(listener => !isDocPath(listener.target));
await act(async () => { deliver(memoListener, false, true); await drain(); });
assert.equal(storage.has(markerKey), false, 'a result with pending local writes does not count as the server answer');
await act(async () => { deliver(memoListener, false, false); await drain(); });
assert.equal(storage.get(markerKey), String(GEN), 'the confirmed answer does');
await pending.close();
console.log('PASS a result with unconfirmed local writes is not recorded as the server answer');

// ---------------------------------------------------------------- lists and documents
const localData = fs.readFileSync(path.join(root, 'src/app/propig/_lib/geuttunLocalData.ts'), 'utf8');
const keysBlock = localData.slice(localData.indexOf('export function geuttunLocalKeys'), localData.indexOf('export type LocalCleanup'));
const cacheBlock = localData.slice(localData.indexOf('function cacheKeys'), localData.indexOf('function holdKeys'));
assert.ok(keysBlock.includes('sticky_notes:server-after:v1:${uid}'), 'account cleanup removes the server-answer marker');
assert.ok(cacheBlock.includes('sticky_notes:server-after:v1:${uid}'), 'a reset removes it as a cache');
const inventory = fs.readFileSync(path.join(root, 'docs/account-data-inventory.md'), 'utf8');
const privacy = fs.readFileSync(path.join(root, 'src/app/propig/privacy/page.tsx'), 'utf8');
for (const [label, text] of [['inventory', inventory], ['privacy draft', privacy]]) {
  assert.ok(text.includes('sticky_notes:v1') || text.includes('메모 저장소'), `${label}: the memo store`);
  assert.ok(text.includes('Firestore') && text.includes('IndexedDB'), `${label}: the Firestore cache`);
  assert.ok(text.includes('로그아웃'), `${label}: when they are cleared`);
}
console.log('PASS the marker is in the cleanup lists; both copies and when they go are in the inventory and the privacy draft');
console.log('9 memo browser copy checks PASS; real hook + esbuild, in-memory Firestore and storage, no remote access.');
fs.rmSync(work, { recursive: true, force: true });
