#!/usr/bin/env node
// Failure injection for the browser side of a 그뚠 reset and a deletion found elsewhere (Codex recheck of cfe87bc,
// docs/account-deletion-device-contract.md 4.2). A clean run of the scenario counts every localStorage and IndexedDB
// write; then, for each of them, a run fails exactly that write once (a full disk, a blocked database, a tab killed
// in the middle) and goes on the way the app does: the step is retried by the next start (reset check, question
// settling). After every step that finished, and at the end, the invariants hold:
//   1. nothing held, or older than the applied reset, is where a screen or an uploader reads it;
//   2. nothing only this device has disappears without the user's agreement;
//   3. while held copies are unanswered, a question for them is shown again after a start;
//   4. [지우기] applies only to what the reset shown in the question (or an earlier one) held;
//   5. a retry neither duplicates nor drops anything;
//   6. distinct copies held under one reset and key never overwrite each other.
//   node scripts/verify-geuttun-hold-faults.mjs        (SOURCE_ROOT=<older checkout> to run the same matrix on older code)
import assert from 'node:assert/strict';
import { existsSync } from 'node:fs';
import { readFile } from 'node:fs/promises';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import ts from 'typescript';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');

async function load(file, modules = {}) {
  const other = process.env.SOURCE_ROOT ? path.join(process.env.SOURCE_ROOT, file) : null;
  const source = await readFile(other && existsSync(other) ? other : path.join(root, file), 'utf8');
  const { outputText } = ts.transpileModule(source, { compilerOptions: { module: ts.ModuleKind.CommonJS, target: ts.ScriptTarget.ES2022 } });
  const exports = {};
  new Function('require', 'exports', outputText)((name) => {
    if (name in modules) return modules[name];
    throw new Error('Unexpected import ' + name);
  }, exports);
  return exports;
}

// ---- faults -------------------------------------------------------------------------------------------------------

const fault = { writes: 0, failAt: 0 };
class InjectedFault extends Error {}
/** Counts a write; throws on the chosen one. */
function write(label) {
  fault.writes += 1;
  if (fault.writes === fault.failAt) throw new InjectedFault('injected failure at write ' + fault.writes + ' (' + label + ')');
}

class FaultyStorage {
  map = new Map();
  get length() { return this.map.size; }
  key(index) { return [...this.map.keys()][index] ?? null; }
  getItem(key) { return this.map.has(key) ? this.map.get(key) : null; }
  setItem(key, value) { write('localStorage.setItem ' + key); this.map.set(key, String(value)); }
  removeItem(key) { write('localStorage.removeItem ' + key); this.map.delete(key); }
}

/** The small part of IndexedDB the app's stores use; a transaction applies all of its writes or none. */
class FakeIndexedDb {
  databases = new Map(); // name -> Map(store -> Map(key -> value))
  open(name, version) {
    const request = {};
    queueMicrotask(() => {
      let data = this.databases.get(name);
      let aborted = false;
      if (!data) {
        data = new Map();
        const upgrade = { result: this.handle(data), transaction: { abort: () => { aborted = true; } } };
        request.result = upgrade.result;
        request.transaction = upgrade.transaction;
        request.onupgradeneeded?.();
        if (aborted) { request.onerror?.(); return; }
        this.databases.set(name, data);
      }
      request.result = this.handle(data);
      request.onsuccess?.();
    });
    void version;
    return request;
  }
  handle(data) {
    return {
      objectStoreNames: { contains: (store) => data.has(store) },
      createObjectStore: (store) => { data.set(store, new Map()); },
      close: () => {},
      transaction: (store, mode) => {
        const staged = new Map(data.get(store));
        const tx = { failed: null };
        const requestFor = (run) => {
          const request = {};
          queueMicrotask(() => {
            if (tx.failed) return;
            try {
              request.result = run();
              request.onsuccess?.();
            } catch (error) {
              tx.failed = error;
            }
          });
          return request;
        };
        tx.objectStore = () => ({
          get: (key) => requestFor(() => staged.get(key)),
          getAllKeys: () => requestFor(() => [...staged.keys()]),
          getAll: () => requestFor(() => [...staged.values()]),
          put: (value, key) => requestFor(() => { write('idb.put ' + key); staged.set(key, value); }),
          delete: (key) => requestFor(() => { write('idb.delete ' + key); staged.delete(key); }),
        });
        tx.abort = () => { tx.failed = new Error('aborted'); };
        // Commit after the requests of this tick (and the ones they start) settle.
        const settle = (rounds) => setTimeout(() => {
          if (rounds > 0) return settle(rounds - 1);
          if (tx.failed) { tx.error = tx.failed; tx.onabort?.(); return; }
          if (mode === 'readwrite') data.set(store, staged);
          tx.oncomplete?.();
        }, 0);
        settle(3);
        return tx;
      },
    };
  }
  /** Every value of every store (for the invariants). */
  values() {
    const out = [];
    for (const [, stores] of this.databases) for (const [, entries] of stores) for (const [key, value] of entries) out.push([key, value]);
    return out;
  }
  seed(name, store, key, value) {
    if (!this.databases.has(name)) this.databases.set(name, new Map());
    const stores = this.databases.get(name);
    if (!stores.has(store)) stores.set(store, new Map());
    stores.get(store).set(key, value);
  }
}

// ---- the app's modules ----------------------------------------------------------------------------------------------

const server = { resetAt: null };
const timestamp = (ms) => ({ toMillis: () => ms });
const writeGuard = await load('src/app/propig/_lib/geuttunWriteGuard.ts');
const local = await load('src/app/propig/_lib/geuttunLocalData.ts', { './geuttunWriteGuard': writeGuard });
const signal = await load('src/app/propig/_lib/accountGoneSignal.ts');
const questions = await load('src/app/propig/_lib/deletedAccounts.ts', { './accountGoneSignal': signal });
const guard = await load('src/app/propig/_lib/geuttunResetGuard.ts', {
  './geuttunLocalData': local, './deletedAccounts': questions, './geuttunWriteGuard': writeGuard, '@/firebase/config': { db: {} },
  'firebase/firestore': {
    doc: (_db, ...parts) => parts.join('/'),
    async getDocFromServer() {
      const resetAt = server.resetAt;
      return { exists: () => resetAt !== null, get: () => (resetAt === null ? undefined : timestamp(resetAt)) };
    },
  },
});
const client = await load('src/app/propig/account-deletion/accountDeletionClient.ts', {
  './accountDeletionCatalog': { DELETION_CONFIRMATION: '삭제' }, '../_lib/mobileDashboardWidget': { getDashboardPlatform: () => 'web' },
  '../_lib/geuttunLocalData': local,
});

const uid = 'syntheticUidF0123456789abcd';
const enc = encodeURIComponent(uid);
const R1 = Date.parse('2026-12-04T00:00:00Z');
const R2 = R1 + 60_000;

/** One start of the app: the reset check (retried by the next start when it fails) and the question settling. */
async function start() {
  try { await guard.applyGeuttunResetOnOpen(uid); } catch { /* the next start tries again */ }
  return settle();
}

async function settle() {
  if (typeof questions.settleQuestions === 'function') {
    return questions.settleQuestions({
      now: Date.now(), android: false,
      inventory: local.heldInventory ?? (async () => new Map()),
      phoneHeld: async () => [],
      hasData: local.hasLocalAccountData,
      heldHere: local.heldCount,
    }).catch(() => []);
  }
  return questions.pickQuestions({ now: Date.now(), android: false, hasData: local.hasLocalAccountData, heldCount: local.heldCount }).catch(() => []);
}

/** Every stored value, localStorage keys and IndexedDB records. */
function everything() {
  const out = [...globalThis.localStorage.map.entries()];
  for (const [key, value] of globalThis.indexedDB.values()) out.push([String(key), JSON.stringify(value)]);
  return out;
}
const where = (marker) => everything().filter(([, value]) => String(value).includes(marker)).map(([key]) => key);
const readable = (key) => !key.startsWith('geuttun-held:') && !key.startsWith('held:');

function seed() {
  fault.writes = 0;
  fault.failAt = 0;
  globalThis.localStorage = new FaultyStorage();
  globalThis.sessionStorage = new FaultyStorage();
  globalThis.indexedDB = new FakeIndexedDb();
  writeGuard.resetPageFenceForTests?.();
  server.resetAt = null;
  const storage = globalThis.localStorage;
  storage.map.set(`sticky_notes:v1:${uid}`, JSON.stringify({ version: 1, notes: [{ id: 'n', content: 'OLD-sticky' }] }));
  storage.map.set(`geuttun-memo-draft:v1:${enc}:m1`, 'OLD-draft');
  storage.map.set(`geuttun-local-memo:v1:account:${enc}:m2`, JSON.stringify({ pending: true, resetGen: null, note: 'OLD-memo-edit' }));
  if (!without.has('OLD-calc')) storage.map.set(`propig:calculator:${uid}:v1`, JSON.stringify({ expression: 'OLD-calc', geuttunConfirmed: false }));
  storage.map.set(`geuttun-todo:v1:${enc}:tasks`, 'server copy');
  globalThis.indexedDB.seed('geuttun-desktop-todos', 'owners', `account:${uid}`, { pending: [{ change: 'OLD-todo' }], conflicts: [] });
  globalThis.indexedDB.seed('geuttun-market', 'connections', `user:${uid}`, { sealed: 'OLD-market-key' });
}

// FAULTS_WITHOUT=OLD-calc leaves an item out (to see the other failures of older code behind the first one).
const without = new Set((process.env.FAULTS_WITHOUT ?? '').split(',').filter(Boolean));
const OLD = ['OLD-sticky', 'OLD-draft', 'OLD-memo-edit', 'OLD-calc', 'OLD-todo', 'OLD-market-key'].filter((marker) => !without.has(marker));
const NEW = ['NEW-draft'];

/** Runs [step] until it finishes, as the app would by starting again; checks nothing was lost meanwhile. */
async function retried(label, step, done, betweenAttempts) {
  for (let attempt = 0; attempt < 4; attempt += 1) {
    try { await step(); } catch (error) { if (!(error instanceof InjectedFault) && !/injected|aborted|정리하지/.test(String(error?.message))) throw error; }
    if (await done()) return;
    // The app keeps running between a failed pass and the next start (it may write new copies meanwhile).
    await betweenAttempts?.();
    await start();
    if (await done()) return;
  }
  assert.fail(`${label} did not finish after the disk recovered`);
}

function checkKept(label, markers) {
  for (const marker of markers) {
    const found = where(marker);
    assert.ok(found.length >= 1, `${label}: ${marker} was lost (2): ${JSON.stringify(everything().map(([k]) => k))}`);
    assert.equal(found.length, 1, `${label}: ${marker} is stored ${found.length} times (5): ${JSON.stringify(found)}`);
  }
}

function checkUnreadable(label, markers) {
  for (const marker of markers) {
    const open = where(marker).filter(readable);
    assert.deepEqual(open, [], `${label}: ${marker} is still where a screen or an uploader reads it (1)`);
  }
}

async function checkAsked(label, resetAt) {
  const shown = await settle();
  const question = shown.find((entry) => entry.uid === uid && entry.scope === 'geuttun');
  assert.ok(question, `${label}: no question for the held copies after a start (3)`);
  if (resetAt) assert.equal(question.resetAt, resetAt, `${label}: the question shows the newest reset`);
  return question;
}

async function scenario(failAt) {
  seed();
  fault.failAt = failAt;
  const tag = `(write ${failAt || 'none'} fails)`;

  // The first reset: found at start. When a pass fails (for example its generation write), the app writes a new to-do
  // journal and a new draft before the next start, which holds them under the same reset: Codex recheck of 16732e9
  // (item 1) — distinct copies held under one reset and key must all stay (invariant 6).
  server.resetAt = R1;
  const firstHeld = [...OLD];
  await retried('first reset ' + tag, () => guard.applyGeuttunResetOnOpen(uid), async () => guard.readSeen(uid) === R1, async () => {
    // Only where the original was already moved (the app writes a new journal or draft, it does not replace one).
    const todos = globalThis.indexedDB.databases.get('geuttun-desktop-todos')?.get('owners');
    if (!firstHeld.includes('LATE-todo') && todos && !todos.has(`account:${uid}`)) {
      globalThis.indexedDB.seed('geuttun-desktop-todos', 'owners', `account:${uid}`, { pending: [{ change: 'LATE-todo' }], conflicts: [] });
      firstHeld.push('LATE-todo');
    }
    const draft = `geuttun-memo-draft:v1:${enc}:m1`;
    if (!firstHeld.includes('LATE-draft') && globalThis.localStorage.getItem(draft) === null) {
      globalThis.localStorage.map.set(draft, 'LATE-draft');
      firstHeld.push('LATE-draft');
    }
  });
  checkUnreadable('first reset ' + tag, firstHeld);
  checkKept('first reset ' + tag, firstHeld);
  assert.equal(globalThis.localStorage.getItem(`geuttun-todo:v1:${enc}:tasks`), null, 'the server copy is replaced');
  const first = await checkAsked('first reset ' + tag, R1);

  // A draft written after the first reset, then a second reset before the user answered the first question.
  globalThis.localStorage.map.set(`geuttun-memo-draft:v1:${enc}:m9`, 'NEW-draft');
  server.resetAt = R2;
  await retried('second reset ' + tag, () => guard.applyGeuttunResetOnOpen(uid), async () => guard.readSeen(uid) === R2);
  checkUnreadable('second reset ' + tag, [...firstHeld, ...NEW]);
  checkKept('second reset ' + tag, [...firstHeld, ...NEW]);
  await checkAsked('second reset ' + tag, R2);

  // [지우기] on the question that was on screen (the first reset): only the first reset's copies go.
  await retried('[지우기] of the first question ' + tag, async () => {
    const result = await client.clearHeldGeuttunData({
      uid, upTo: first.resetAt, clearHeld: local.clearHeld, clearMobileHeld: async () => true,
    });
    if (result.failed.length) throw new InjectedFault('clear failed');
    questions.forgetDeletedAccount(uid, 'geuttun', undefined, first);
  }, async () => firstHeld.every((marker) => where(marker).length === 0));
  checkKept('after [지우기] ' + tag, NEW);
  checkUnreadable('after [지우기] ' + tag, NEW);
  const left = await checkAsked('after [지우기] ' + tag, R2);

  // [남겨 두기] on the second question: kept, not asked again until 30 days.
  // A failed save of the answer leaves the question shown (asked again), never lost; the user answers again.
  let shown = left;
  await retried('[남겨 두기] ' + tag, async () => {
    questions.keepDeletedAccount(uid, Date.now(), 'geuttun', undefined, shown);
  }, async () => {
    const now = await settle();
    shown = now.find((entry) => entry.uid === uid && entry.scope === 'geuttun') ?? shown;
    return !now.some((entry) => entry.uid === uid && entry.scope === 'geuttun');
  });
  checkKept('kept ' + tag, NEW);
}

// Count the writes of a clean run, then fail each one once.
const results = [];
try {
  await scenario(0);
  results.push([0, 'ok']);
} catch (error) {
  results.push([0, error.message.split('\n')[0]]);
}
const total = Math.max(fault.writes, 1);
for (let failAt = 1; failAt <= total; failAt += 1) {
  try {
    await scenario(failAt);
    results.push([failAt, 'ok']);
  } catch (error) {
    results.push([failAt, error.message.split('\n')[0]]);
  }
}
const failures = results.filter(([, outcome]) => outcome !== 'ok');
console.log(`Fault matrix: a clean run and ${total} runs that each fail one write; ${results.length - failures.length} of ${results.length} kept every invariant`);
for (const [failAt, outcome] of failures) console.error(`FAIL write ${failAt}: ${outcome}`);
if (!failures.length) console.log('PASS 그뚠 hold under failure: held and older copies never readable, nothing lost or duplicated, questions come back, [지우기] limited to the shown reset, [남겨 두기] renewed only by a newer reset');

// ---- Codex recheck of 16732e9: distinct held copies are never overwritten ------------------------------------------
let distinctFailed = false;
async function check(name, run) {
  try {
    await run();
    console.log('PASS ' + name);
  } catch (error) {
    distinctFailed = true;
    console.error('FAIL ' + name + ': ' + String(error.message).split(String.fromCharCode(10))[0]);
  }
}

await check('IndexedDB: a later to-do journal held under the same reset and key keeps the earlier one; holding again adds nothing; [지우기] clears both', async () => {
  seed();
  server.resetAt = R1;
  // The generation write of the first pass failed, so the real reset function runs again over a newer journal.
  await local.holdForReset(uid, R1);
  globalThis.indexedDB.seed('geuttun-desktop-todos', 'owners', `account:${uid}`, { pending: [{ change: 'LATE-todo' }], conflicts: [] });
  await local.holdForReset(uid, R1);
  for (const marker of ['OLD-todo', 'LATE-todo']) assert.equal(where(marker).filter((key) => !readable(key)).length, 1, `${marker} held once`);
  await local.holdForReset(uid, R1);
  assert.equal(where('OLD-todo').length + where('LATE-todo').length, 2, 'no duplicate');
  assert.ok((await local.heldInventory()).get(uid).count >= OLD.length + 1, 'every held copy is counted');
  assert.deepEqual((await local.clearHeld(uid, R1)).failed, []);
  for (const marker of ['OLD-todo', 'LATE-todo', ...OLD]) assert.equal(where(marker).length, 0, `${marker} cleared`);
});

await check('stale tabs: different calculator copies of two tabs both stay; the same copy written again is stored once; [지우기] clears them', async () => {
  seed();
  writeGuard.resetPageFenceForTests();
  writeGuard.enablePageFence();
  writeGuard.pinPage(uid);
  globalThis.localStorage.map.set(`geuttun-reset-seen:v1:${enc}`, String(R1));
  try {
    local.setDeviceLocal(uid, `propig:calculator:${uid}:v1`, 'TAB-ONE');
    local.setDeviceLocal(uid, `propig:calculator:${uid}:v1`, 'TAB-TWO');
    local.setDeviceLocal(uid, `propig:calculator:${uid}:v1`, 'TAB-ONE');
    for (const marker of ['TAB-ONE', 'TAB-TWO']) assert.deepEqual(where(marker).filter(readable), [], `${marker} not readable`);
    assert.equal(where('TAB-ONE').length, 1, 'the same copy written again is stored once');
    assert.equal(where('TAB-TWO').length, 1, 'a different copy is kept, not overwritten');
    assert.ok((await local.heldInventory()).get(uid).count >= 2, 'both copies are counted');
    assert.deepEqual((await local.clearHeld(uid, R1)).failed, []);
    for (const marker of ['TAB-ONE', 'TAB-TWO']) assert.equal(where(marker).length, 0, `${marker} cleared`);
  } finally {
    writeGuard.resetPageFenceForTests();
  }
});

// ---- Codex recheck of b71e954: account boundaries of held copies -----------------------------------------------------
// Firebase allows uids that end like a copy number (`abc~1`), contain separators (`a:b`, `x/y.z`) or start with
// another uid (`a`, `abc`). Each account's held copies are counted, asked about, cleared and kept only for it.
await check('uid boundaries: abc, abc~1, a, a:b and x/y.z each count, ask, clear and keep only their own held copies (v2 entries only)', async () => {
  seed();
  const uids = ['abc', 'abc~1', 'a', 'a:b', 'x/y.z'];
  globalThis.localStorage = new FaultyStorage();
  globalThis.indexedDB = new FakeIndexedDb();
  for (const owner of uids) {
    const encoded = encodeURIComponent(owner);
    globalThis.localStorage.map.set(`sticky_notes:v1:${owner}`, JSON.stringify({ version: 1, notes: [{ id: 'n', content: `STICKY[${owner}]` }] }));
    globalThis.localStorage.map.set(`geuttun-memo-draft:v1:${encoded}:m1`, `DRAFT[${owner}]`);
    globalThis.indexedDB.seed('geuttun-desktop-todos', 'owners', `account:${owner}`, { pending: [{ change: `TODO[${owner}]` }], conflicts: [] });
    globalThis.indexedDB.seed('geuttun-market', 'connections', `user:${owner}`, { sealed: `MARKET[${owner}]` });
    const result = await local.holdForReset(owner, R1);
    assert.deepEqual(result.failed, [], owner);
    assert.equal(result.held, 4, `${owner}: four copies held`);
  }
  // A second hold of abc under the same reset (a later journal): a second copy of abc, never one of abc~1.
  globalThis.indexedDB.seed('geuttun-desktop-todos', 'owners', 'account:abc', { pending: [{ change: 'TODO2[abc]' }], conflicts: [] });
  await local.holdForReset('abc', R1);
  // Entries an unreleased build of this change wrote (v1 keys): left alone, never counted (checked below).
  globalThis.localStorage.map.set(`geuttun-held:v1:${encodeURIComponent('abc~1')}:${R1}:geuttun-memo-draft:v1:abc~1:old`, 'V1DRAFTabc~1');
  globalThis.indexedDB.seed('geuttun-market', 'connections', `held:v1:${R1}:user:abc~1`, { sealed: 'V1MARKETabc~1' });
  const expected = { abc: 5, 'abc~1': 4, a: 4, 'a:b': 4, 'x/y.z': 4 };
  for (const owner of uids) assert.equal(await local.heldCount(owner), expected[owner], `${owner}: held count`);
  const inventory = await local.heldInventory();
  for (const owner of uids) assert.equal(inventory.get(owner)?.count, expected[owner], `${owner}: inventory`);
  assert.deepEqual([...inventory.keys()].sort(), [...uids].sort(), 'no copy is attributed to an account that does not own it');

  // Questions: one per account, each with its own copies.
  const store = new FaultyStorage();
  const settle = () => questions.settleQuestions({
    now: Date.now(), android: false, inventory: local.heldInventory, phoneHeld: async () => [],
    hasData: local.hasLocalAccountData, heldHere: local.heldCount,
  }, store);
  const shown = await settle();
  assert.deepEqual(shown.map((entry) => entry.uid).sort(), [...uids].sort(), 'one question per account');

  // [지우기] for abc clears abc only; [남겨 두기] for abc~1 hides abc~1 only.
  assert.deepEqual((await local.clearHeld('abc', R1)).failed, []);
  questions.forgetDeletedAccount('abc', 'geuttun', store, shown.find((entry) => entry.uid === 'abc'));
  questions.keepDeletedAccount('abc~1', Date.now(), 'geuttun', store, shown.find((entry) => entry.uid === 'abc~1'));
  assert.equal(await local.heldCount('abc'), 0, 'abc cleared');
  for (const owner of ['abc~1', 'a', 'a:b', 'x/y.z']) assert.equal(await local.heldCount(owner), expected[owner], `${owner} untouched by abc's [지우기]`);
  for (const marker of ['STICKY[abc~1]', 'DRAFT[abc~1]', 'TODO[abc~1]', 'MARKET[abc~1]', 'V1DRAFTabc~1', 'V1MARKETabc~1']) {
    assert.equal(where(marker).length, 1, `${marker} kept`);
  }
  const after = await settle();
  assert.deepEqual(after.map((entry) => entry.uid).sort(), ['a', 'a:b', 'x/y.z'], 'abc answered (cleared), abc~1 kept; the others still asked');

  // A whole-account cleanup of a removes a's copies, never those of a:b or of other accounts.
  assert.deepEqual((await local.clearLocalAccountData('account', 'a')).failed, []);
  assert.equal(await local.heldCount('a'), 0);
  for (const owner of ['abc~1', 'a:b', 'x/y.z']) assert.equal(await local.heldCount(owner), expected[owner], `${owner} untouched by a's cleanup`);
  assert.equal(await local.hasLocalAccountData('a'), false, 'nothing of a left');
  assert.equal(await local.hasLocalAccountData('a:b'), true);
});

// ---- Codex recheck of 512de31: v1 entries of unreleased builds are never anyone's -----------------------------------
// v1 held keys existed only on this branch (first in ef37168, never on develop or main). An earlier build's copy 2 of
// `abc` (`held:v1:<reset>:account:abc~2`) has the key and value of the first copy of an account `abc~2`, so no owner can
// be read from it. Both histories are put together; v2 copies of abc and abc~2 sit next to them.
await check('v1 entries of unreleased builds: abc\'s two copies and abc~2\'s first copy are never counted, asked about or deleted by abc or abc~2', async () => {
  seed();
  globalThis.localStorage = new FaultyStorage();
  globalThis.indexedDB = new FakeIndexedDb();
  // The earlier build's histories (the same key holds either abc's copy 2 or abc~2's copy 1).
  globalThis.indexedDB.seed('geuttun-desktop-todos', 'owners', `held:v1:${R1}:account:abc`, { pending: [{ change: 'V1COPY1-abc' }], conflicts: [] });
  globalThis.indexedDB.seed('geuttun-desktop-todos', 'owners', `held:v1:${R1}:account:abc~2`, { pending: [{ change: 'V1AMBIGUOUS' }], conflicts: [] });
  globalThis.localStorage.map.set(`geuttun-held:v1:abc:${R1}:geuttun-memo-draft:v1:abc:m1`, 'V1LOCAL[abc]');
  globalThis.localStorage.map.set(`geuttun-held:v1:abc~2:${R1}:geuttun-memo-draft:v1:abc~2:m1`, 'V1LOCAL[abc~2]');
  // Copies held by this build (v2) for both accounts.
  for (const owner of ['abc', 'abc~2']) {
    globalThis.localStorage.map.set(`geuttun-memo-draft:v1:${encodeURIComponent(owner)}:m2`, `V2DRAFT|${owner}`);
    globalThis.indexedDB.seed('geuttun-desktop-todos', 'owners', `account:${owner}`, { pending: [{ change: `V2TODO|${owner}` }], conflicts: [] });
    assert.deepEqual((await local.holdForReset(owner, R1)).failed, []);
  }
  const v1 = ['V1COPY1-abc', 'V1AMBIGUOUS', 'V1LOCAL[abc]', 'V1LOCAL[abc~2]'];
  const untouched = (label) => { for (const marker of v1) assert.equal(where(marker).length, 1, `${label}: ${marker} left as it is`); };
  for (const owner of ['abc', 'abc~2']) assert.equal(await local.heldCount(owner), 2, `${owner}: only its own v2 copies count`);
  const inventory = await local.heldInventory();
  assert.deepEqual([...inventory.entries()].map(([owner, entry]) => [owner, entry.count]).sort(), [['abc', 2], ['abc~2', 2]], 'v1 entries give no account a question');
  // [지우기] and the account cleanup of abc~2 leave every v1 entry (and abc's copies) alone; then the same for abc.
  assert.deepEqual((await local.clearHeld('abc~2', R1)).failed, []);
  untouched('[지우기] of abc~2');
  assert.equal(await local.heldCount('abc'), 2, "abc's copies stay");
  assert.deepEqual((await local.clearLocalAccountData('account', 'abc~2')).failed, []);
  untouched('account cleanup of abc~2');
  assert.equal(where('V2DRAFT|abc').length + where('V2TODO|abc').length, 2, "abc's copies stay after abc~2's cleanup");
  assert.deepEqual((await local.clearHeld('abc', R1)).failed, []);
  assert.deepEqual((await local.clearLocalAccountData('account', 'abc')).failed, []);
  untouched('[지우기] and account cleanup of abc');
  assert.equal(await local.hasLocalAccountData('abc~2'), false, 'a v1 entry is no data of abc~2');
});

if (failures.length || distinctFailed) process.exit(1);
