#!/usr/bin/env node
// A deletion made on another device, seen from this browser or the Android app's screens
// (docs/account-deletion-device-contract.md, web and Android rows), without a browser or Firebase:
// - accountGoneSignal: only Auth's USER_NOT_FOUND (directly, or through accounts:lookup after TOKEN_EXPIRED /
//   INVALID_REFRESH_TOKEN with a still valid ID token) is a deletion; offline, server errors and other answers are not.
// - deletedAccounts: the question is recorded once per account, survives a reload, waits 30 days after [남겨 두기],
//   is never recorded for an account that is signed in again, and an unknown answer is retried.
// - clearDeletedAccountData: only that account's copies go, under the same agreement record #177 resumes.
// - applyGeuttunResetOnOpen: copies read before a reset stop showing at the next start, also on first sight.
//   node scripts/verify-account-deletion-other-device.mjs
import assert from 'node:assert/strict';
import { existsSync } from 'node:fs';
import { readFile } from 'node:fs/promises';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import ts from 'typescript';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');

async function load(file, modules = {}) {
  // "Before" runs of a fix: SOURCE_ROOT reads every module that exists there from another checkout (a worktree of the
  // reviewed commit); modules it does not have come from this checkout.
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

class MemoryStorage {
  #map = new Map();
  get length() { return this.#map.size; }
  key(index) { return [...this.#map.keys()][index] ?? null; }
  getItem(key) { return this.#map.get(key) ?? null; }
  setItem(key, value) { this.#map.set(key, String(value)); }
  removeItem(key) { this.#map.delete(key); }
  keys() { return [...this.#map.keys()].sort(); }
}
globalThis.localStorage = new MemoryStorage();
globalThis.sessionStorage = new MemoryStorage();

const signal = await load('src/app/propig/_lib/accountGoneSignal.ts');
const records = await load('src/app/propig/_lib/deletedAccounts.ts', { './accountGoneSignal': signal });
// The page generation fence (geuttunWriteGuard) is shared by the local data module and the reset guard.
const writeGuard = await load('src/app/propig/_lib/geuttunWriteGuard.ts');
const local = await load('src/app/propig/_lib/geuttunLocalData.ts', { './geuttunWriteGuard': writeGuard });
const local_ = local;
const server = { marker: null, fail: false };
const guard = await load('src/app/propig/_lib/geuttunResetGuard.ts', {
  './geuttunWriteGuard': writeGuard,
  './geuttunLocalData': local, './deletedAccounts': records, '@/firebase/config': { db: {} },
  'firebase/firestore': {
    doc: (_db, ...parts) => parts.join('/'),
    async getDocFromServer() {
      if (server.fail) throw new Error('unavailable');
      const marker = server.marker;
      return { exists: () => marker !== null, get: (field) => (marker ?? {})[field] };
    },
  },
});
const client = await load('src/app/propig/account-deletion/accountDeletionClient.ts', {
  './accountDeletionCatalog': { DELETION_CONFIRMATION: '삭제' }, '../_lib/mobileDashboardWidget': { getDashboardPlatform: () => 'web' },
  '../_lib/geuttunLocalData': local,
});

let failures = 0;
/** Runs one section; a failure is reported and the next section still runs (so a run on older code shows each fix). */
async function group(name, run) {
  try {
    await run();
  } catch (error) {
    failures += 1;
    console.error('FAIL ' + name);
    console.error(error?.message ?? error);
  }
}

const NOW = Date.parse('2026-12-03T00:00:00Z');
const uidA = 'syntheticUidA0123456789abcd';
const uidB = 'syntheticUidB0123456789abcd';
const endpoints = signal.probeEndpoints('demo-key', null);
const credentials = (overrides = {}) => ({ uid: uidA, email: 'a@example.test', refreshToken: 'synthetic-refresh', idToken: 'synthetic-id', idTokenExpiresAt: NOW + 3_600_000, ...overrides });

/** Answers in order; each is [status, message] or an Error (a dropped connection). */
function scripted(...answers) {
  const calls = [];
  const fetch = async (url) => {
    calls.push(url.includes('/v1/token') ? 'refresh' : 'lookup');
    const next = answers.shift();
    if (!next) throw new Error('unexpected call');
    if (next instanceof Error) throw next;
    const [status, message] = next;
    return { status, json: async () => (status === 200 ? {} : { error: { code: status, message } }) };
  };
  return { fetch, calls };
}

// ---- signals ------------------------------------------------------------------------------------------------------
await group("signals", async () => {
  assert.equal(signal.classifyRefresh(400, 'USER_NOT_FOUND'), 'deleted');
  assert.equal(signal.classifyRefresh(400, 'USER_NOT_FOUND : the user may have been deleted'), 'deleted', 'detail after the code');
  assert.equal(signal.classifyRefresh(400, 'USER_DISABLED'), 'disabled');
  assert.equal(signal.classifyRefresh(400, 'TOKEN_EXPIRED'), 'confirm');
  assert.equal(signal.classifyRefresh(400, 'INVALID_REFRESH_TOKEN'), 'confirm');
  assert.equal(signal.classifyRefresh(400, 'INVALID_GRANT_TYPE'), 'unknown', 'other 400s are not a deletion');
  assert.equal(signal.classifyRefresh(503, 'USER_NOT_FOUND'), 'unknown', 'only a 400 decides');
  assert.equal(signal.classifyRefresh(200, undefined), 'active');
  assert.equal(signal.classifyLookup(400, 'USER_NOT_FOUND'), 'deleted');
  assert.equal(signal.classifyLookup(400, 'INVALID_ID_TOKEN'), 'signed-out');
  assert.equal(signal.classifyLookup(200, undefined), 'signed-out');
  assert.equal(signal.classifyLookup(500, 'USER_NOT_FOUND'), 'unknown');
  assert.deepEqual(signal.probeEndpoints('k', 'http://127.0.0.1:9099'), {
    token: 'http://127.0.0.1:9099/securetoken.googleapis.com/v1/token?key=k',
    lookup: 'http://127.0.0.1:9099/identitytoolkit.googleapis.com/v1/accounts:lookup?key=k',
  });

  const probe = async (creds, ...answers) => {
    const fake = scripted(...answers);
    return { verdict: await signal.probeAccount(creds, { fetch: fake.fetch, endpoints, now: () => NOW }), calls: fake.calls };
  };
  assert.deepEqual(await probe(credentials(), [400, 'USER_NOT_FOUND']), { verdict: 'deleted', calls: ['refresh'] });
  assert.deepEqual(await probe(credentials(), [400, 'INVALID_REFRESH_TOKEN'], [400, 'USER_NOT_FOUND']), { verdict: 'deleted', calls: ['refresh', 'lookup'] }, 'emulator style: confirmed by lookup');
  assert.deepEqual(await probe(credentials(), [400, 'TOKEN_EXPIRED'], [200]), { verdict: 'signed-out', calls: ['refresh', 'lookup'] }, 'password change: the account exists');
  assert.deepEqual(await probe(credentials({ idTokenExpiresAt: NOW + 10_000 }), [400, 'INVALID_REFRESH_TOKEN']), { verdict: 'signed-out', calls: ['refresh'] }, 'no valid ID token: no lookup, no deletion');
  assert.deepEqual(await probe(credentials({ idToken: null }), [400, 'TOKEN_EXPIRED']), { verdict: 'signed-out', calls: ['refresh'] });
  assert.deepEqual(await probe(credentials(), new Error('offline')), { verdict: 'unknown', calls: ['refresh'] }, 'offline is never a deletion');
  assert.deepEqual(await probe(credentials(), [400, 'INVALID_REFRESH_TOKEN'], new Error('offline')), { verdict: 'unknown', calls: ['refresh', 'lookup'] });
  assert.deepEqual(await probe(credentials(), [503, 'BACKEND_ERROR']), { verdict: 'unknown', calls: ['refresh'] });
  assert.deepEqual(await probe(credentials(), [400, 'USER_DISABLED']), { verdict: 'disabled', calls: ['refresh'] });
  assert.deepEqual(await probe(credentials(), [200]), { verdict: 'active', calls: ['refresh'] }, 'a deliberate sign-out in another tab');
  console.log('PASS signals: only USER_NOT_FOUND (refresh, or lookup after an emulator-style refusal) is a deletion; offline, server errors, disabled and expired sessions are not');

  const user = { uid: uidA, email: 'a@example.test', stsTokenManager: { refreshToken: 'r', accessToken: 'i', expirationTime: NOW } };
  assert.deepEqual(signal.credentialsOf(user), { uid: uidA, email: 'a@example.test', refreshToken: 'r', idToken: 'i', idTokenExpiresAt: NOW });
  assert.equal(signal.credentialsOf({ uid: uidA, stsTokenManager: {} }), null, 'no refresh token: nothing to ask with');
  assert.equal(signal.credentialsOf(null), null);
  assert.equal(signal.credentialsOf({ uid: uidA, stsTokenManager: { refreshToken: 'r' } }).idTokenExpiresAt, null, 'an older record without expiry');
  console.log('PASS credentials: read from the User and the persisted record; unexpected shapes are skipped');
});

// ---- question records and detection -------------------------------------------------------------------------------
await group("question records and detection", async () => {
  const store = new MemoryStorage();
  records.recordDeletedAccount(uidA, null, NOW, store);
  records.recordDeletedAccount(uidA, 'a@example.test', NOW + 5, store);
  assert.deepEqual(records.readDeletedAccounts(store), [{ uid: uidA, scope: 'account', email: 'a@example.test', detectedAt: NOW, keptAt: null, resetAt: null }], 'idempotent, learns the email');
  records.keepDeletedAccount(uidA, NOW, 'account', store);
  assert.deepEqual(records.dueQuestions(records.readDeletedAccounts(store), NOW + 86_400_000), [], '[남겨 두기]: not asked the next day');
  assert.equal(records.dueQuestions(records.readDeletedAccounts(store), NOW + records.ASK_AGAIN_MS).length, 1, 'asked again after 30 days');
  records.recordDeletedAccount(uidA, null, NOW + 7, store);
  assert.equal(records.readDeletedAccounts(store)[0].keptAt, NOW, 'a repeated detection does not undo [남겨 두기]');
  store.setItem(records.DELETED_ACCOUNTS_KEY, JSON.stringify({ [uidB]: { detectedAt: NOW }, broken: 'x', '': { detectedAt: 1 } }));
  assert.deepEqual(records.readDeletedAccounts(store), [{ uid: uidB, scope: 'account', email: null, detectedAt: NOW, keptAt: null, resetAt: null }], 'fields missing or broken entries are tolerated');
  store.setItem(records.DELETED_ACCOUNTS_KEY, '{not json');
  assert.deepEqual(records.readDeletedAccounts(store), []);
  console.log('PASS question records: once per account, email learnt later, [남겨 두기] waits 30 days, broken records tolerated');

  const run = async ({ answers, current = () => null, store: target = new MemoryStorage() }) => {
    const fake = scripted(...answers);
    const stopped = [], shown = [];
    const verdict = await records.checkEndedSession(credentials(), {
      endpoints, fetch: fake.fetch, now: () => NOW, currentUid: current,
      stopUploads: async (uid) => { stopped.push(uid); }, onDeleted: (uid) => shown.push(uid),
    }, target);
    return { verdict, stopped, shown, entries: records.readDeletedAccounts(target), calls: fake.calls };
  };
  let result = await run({ answers: [[400, 'USER_NOT_FOUND']] });
  assert.deepEqual([result.verdict, result.stopped, result.shown, result.entries.map((e) => e.uid)], ['deleted', [uidA], [uidA], [uidA]], 'uploads stop before the question');
  result = await run({ answers: [[400, 'USER_NOT_FOUND']], current: () => uidA });
  assert.deepEqual([result.verdict, result.stopped, result.entries], ['active', [], []], 'the same account signed in again: not deleted');
  result = await run({ answers: [new Error('offline')] });
  assert.deepEqual([result.verdict, result.stopped, result.entries], ['unknown', [], []]);
  result = await run({ answers: [[400, 'USER_DISABLED']] });
  assert.deepEqual([result.verdict, result.entries], ['disabled', []], 'disabled: nothing local changes');

  // Two tabs or two listeners at once: one request, one record.
  const fake = scripted([400, 'USER_NOT_FOUND']);
  const target = new MemoryStorage();
  const deps = { endpoints, fetch: fake.fetch, now: () => NOW, currentUid: () => null, stopUploads: async () => {}, onDeleted: () => {} };
  const both = await Promise.all([records.checkEndedSession(credentials(), deps, target), records.checkEndedSession(credentials(), deps, target)]);
  assert.deepEqual([both, fake.calls], [['deleted', 'deleted'], ['refresh']], 'concurrent checks share one answer');

  // Offline first, then online: retried until it decides.
  const timers = [];
  let online = null;
  const retry = scripted(new Error('offline'), [503, 'BACKEND_ERROR'], [400, 'USER_NOT_FOUND']);
  const retryStore = new MemoryStorage();
  const shown = [];
  records.watchEndedSession(credentials(), {
    endpoints, fetch: retry.fetch, now: () => NOW, currentUid: () => null, stopUploads: async () => {}, onDeleted: (uid) => shown.push(uid),
    delays: [10, 20], schedule: (fn, ms) => { timers.push([fn, ms]); return () => {}; }, onOnline: (fn) => { online = fn; return () => { online = null; }; },
  }, retryStore);
  await new Promise((resolve) => setTimeout(resolve, 0));
  assert.deepEqual(timers.map(([, ms]) => ms), [10], 'retry scheduled after the offline answer');
  online();
  await new Promise((resolve) => setTimeout(resolve, 0));
  timers.at(-1)[0]();
  await new Promise((resolve) => setTimeout(resolve, 0));
  assert.deepEqual([shown, retry.calls.length, online], [[uidA], 3, null], 'decided on the third answer, then the watch stops');
  console.log('PASS detection: a deletion stops uploads first and asks once; a session that comes back, offline, server errors and disabled accounts never ask; retried while unknown');
});

// ---- clearing after the user agreed -------------------------------------------------------------------------------
await group("clearing after the user agreed", async () => {
  const enc = encodeURIComponent;
  const fill = () => {
    const storage = new MemoryStorage();
    for (const owner of [uidA, uidB]) {
      for (const key of [`sticky_notes:v1:${owner}`, `geuttun-todo:v1:${enc(owner)}:tasks`, `propig:storyboard-planning-presets:v1:${enc(owner)}`]) storage.setItem(key, '1');
    }
    storage.setItem('propig:widget-layout:v1', 'shared');
    storage.setItem(`geuttun-reset-seen:v1:${enc(uidA)}`, String(NOW));
    return storage;
  };
  globalThis.localStorage = fill();
  assert.equal(await local.hasLocalAccountData(uidA), true);
  let current = null;
  const phone = [];
  let result = await client.clearDeletedAccountData({
    uid: uidA, android: true, currentUid: () => current,
    forgetMobile: async (uid) => { phone.push(uid); return true; }, clearLocal: local.clearLocalAccountData,
  });
  assert.deepEqual([result.failed, result.phoneCleared, phone], [[], true, [uidA]]);
  assert.equal(await local.hasLocalAccountData(uidA), false, 'nothing of A left');
  assert.deepEqual(globalThis.localStorage.keys(), [`geuttun-todo:v1:${enc(uidB)}:tasks`, `propig:storyboard-planning-presets:v1:${enc(uidB)}`, 'propig:widget-layout:v1', `sticky_notes:v1:${uidB}`].sort(), 'B and shared settings stay; no agreement record left');

  globalThis.localStorage = fill();
  globalThis.localStorage.removeItem(`sticky_notes:v1:${uidA}`);
  globalThis.localStorage.removeItem(`geuttun-todo:v1:${enc(uidA)}:tasks`);
  globalThis.localStorage.removeItem(`propig:storyboard-planning-presets:v1:${enc(uidA)}`);
  assert.equal(await local.hasLocalAccountData(uidA), false, 'the applied reset generation alone is not data worth asking about');

  globalThis.localStorage = fill();
  current = uidA;
  result = await client.clearDeletedAccountData({ uid: uidA, android: false, currentUid: () => current, forgetMobile: async () => true, clearLocal: local.clearLocalAccountData });
  assert.equal(result.skipped, 'account-changed', 'A is signed in: it was not deleted, nothing is cleared');
  assert.equal(await local.hasLocalAccountData(uidA), true);

  // The phone part fails (an older app, the app killed): the agreement stays and the next start finishes it.
  current = null;
  result = await client.clearDeletedAccountData({ uid: uidA, android: true, currentUid: () => current, forgetMobile: async () => false, clearLocal: local.clearLocalAccountData });
  assert.equal(result.phoneCleared, false);
  const resumed = await client.resumeLocalCleanup({ forgetMobile: async () => true, clearLocal: local.clearLocalAccountData });
  assert.deepEqual(resumed.map(({ uid, scope }) => [uid, scope]), [[uidA, 'account']]);
  assert.deepEqual(await client.resumeLocalCleanup({ forgetMobile: async () => true, clearLocal: local.clearLocalAccountData }), [], 'done once');
  console.log("PASS clearing: only the deleted account's copies go (phone and browser); refused while that account is signed in; an unfinished clearing resumes at the next start");
});

// ---- 그뚠 reset at app start --------------------------------------------------------------------------------------
await group("그뚠 reset at app start", async () => {
  const enc = encodeURIComponent;
  const timestamp = (ms) => ({ toMillis: () => ms });
  // A held copy is found by its owner fields (geuttunLocalData.readHeldLocal), never by its key text.
  const heldValue = (uid, at, key) => local_.readHeldLocal(uid).find((entry) => entry.resetAt === at && entry.key === key)?.value ?? null;
  const store = new MemoryStorage();
  globalThis.localStorage = store;
  // Server caches, things only this browser has, things kept in place, and another account.
  const caches = [`geuttun-todo:v1:${enc(uidA)}:tasks`, `propig:installed-apps:v1:user:${enc(uidA)}`, `sticky_notes:tag_colors:v1:${uidA}`];
  // The calculator copy is a cache only once the account confirmed it (Codex recheck of cfe87bc, item 2).
  const confirmedCalculator = `propig:calculator:${uidA}:v1`;
  const local = {
    [`sticky_notes:v1:${uidA}`]: 'memo store (feeds an import into an empty server)',
    [`sticky_notes:v1:${uidA}:recovery`]: 'recovery copy',
    [`geuttun-memo-draft:v1:${enc(uidA)}:m1`]: 'draft',
    [`geuttun-local-memo:v1:account:${enc(uidA)}:m2`]: JSON.stringify({ pending: true, resetGen: null }),
    [`geuttun-local-memo:v1:account:${enc(uidA)}:m3`]: JSON.stringify({ pending: false, conflict: true }),
  };
  const syncedRow = `geuttun-local-memo:v1:account:${enc(uidA)}:m4`;
  const inPlace = [`propig:doodle-pad:${uidA}:v1`, `propig-smart-memo:v1:${uidA}`, `geuttun.device.android.${uidA}`];
  for (const key of caches) store.setItem(key, 'server copy');
  store.setItem(confirmedCalculator, JSON.stringify({ expression: '1+1', geuttunConfirmed: true }));
  for (const [key, value] of Object.entries(local)) store.setItem(key, value);
  store.setItem(syncedRow, JSON.stringify({ pending: false, conflict: false }));
  for (const key of inPlace) store.setItem(key, 'device only');
  store.setItem(`sticky_notes:v1:${uidB}`, 'other account');
  server.marker = { resetAt: timestamp(NOW) };

  const applied = await guard.applyGeuttunResetOnOpen(uidA);
  assert.deepEqual(applied, { resetAt: NOW, removed: caches.length + 2, held: Object.keys(local).length }, 'first sight with nothing queued: caches go, the rest is held');
  for (const key of [...caches, syncedRow, confirmedCalculator]) assert.equal(store.getItem(key), null, `${key}: a server copy is replaced without asking`);
  for (const [key, value] of Object.entries(local)) {
    assert.equal(store.getItem(key), null, `${key}: out of every screen and uploader`);
    assert.equal(heldValue(uidA, NOW, key), value, `${key}: held, not deleted`);
  }
  for (const key of inPlace) assert.equal(store.getItem(key), 'device only', `${key}: never server data, stays`);
  assert.equal(store.getItem(`sticky_notes:v1:${uidB}`), 'other account');
  assert.equal(guard.readSeen(uidA), NOW);
  const questions = records.readDeletedAccounts();
  assert.deepEqual(questions.map(({ uid, scope, resetAt }) => [uid, scope, resetAt]), [[uidA, 'geuttun', NOW]], 'held copies ask (scope 그뚠)');
  assert.equal(await local_.heldCount(uidA), Object.keys(local).length);

  store.setItem(`sticky_notes:v1:${uidA}`, 'written after the reset');
  assert.equal(await guard.applyGeuttunResetOnOpen(uidA), null, 'applied already: newer copies stay');
  assert.equal(store.getItem(`sticky_notes:v1:${uidA}`), 'written after the reset');

  server.marker = { resetAt: timestamp(NOW + 1000) };
  server.fail = true;
  await assert.rejects(guard.applyGeuttunResetOnOpen(uidA), 'unreadable marker: nothing assumed');
  assert.equal(store.getItem(`sticky_notes:v1:${uidA}`), 'written after the reset');
  server.fail = false;
  const [open, journal] = await Promise.all([guard.applyGeuttunResetOnOpen(uidA), guard.applyGeuttunReset(uidA, () => false)]);
  assert.deepEqual([open?.resetAt, journal], [NOW + 1000, true], 'a journal waiting on the start check learns its queue was taken out');
  assert.equal(store.getItem(`geuttun-reset-seen:v1:${enc(uidA)}`), String(NOW + 1000));
  assert.equal(heldValue(uidA, NOW + 1000, `sticky_notes:v1:${uidA}`), 'written after the reset', 'held under the newer reset');

  // [지우기] for the 그뚠 question: only held copies go; kept-in-place and new copies stay.
  store.setItem(`geuttun-todo:v1:${enc(uidA)}:tasks`, 'new server copy');
  const cleared = await client.clearHeldGeuttunData({ uid: uidA, upTo: NOW + 1000, clearHeld: local_.clearHeld, clearMobileHeld: async () => true });
  assert.deepEqual([cleared.failed, cleared.phoneCleared], [[], true]);
  assert.equal(await local_.heldCount(uidA), 0);
  for (const key of inPlace) assert.equal(store.getItem(key), 'device only');
  assert.equal(store.getItem(`geuttun-todo:v1:${enc(uidA)}:tasks`), 'new server copy');
  const failedPhone = await client.clearHeldGeuttunData({ uid: uidA, upTo: NOW + 1000, clearHeld: local_.clearHeld, clearMobileHeld: async () => false });
  assert.equal(failedPhone.phoneCleared, false, 'a phone that could not clear is reported (the question stays)');
  console.log('PASS 그뚠 reset at start: server caches are replaced without asking; unsent edits, conflict and recovery copies, drafts and the memo store are held (never shown or uploaded) and asked about; device-only things, later copies and other accounts stay; [지우기] removes only what was held');
});

// ---- which questions are shown (Codex recheck of 7996509, item 3) --------------------------------------------------
await group("which questions are shown (Codex recheck of 7996509, item 3)", async () => {
  const store = new MemoryStorage();
  records.recordDeletedAccount(uidA, null, NOW, store);
  records.recordDeletedAccount(uidB, null, NOW, store);
  records.recordGeuttunHeld('uidC', NOW, NOW, store);
  records.recordGeuttunHeld(uidA, NOW, NOW, store);
  const answers = { [uidA]: true, [uidB]: null, uidC: 0 };
  const shown = await records.pickQuestions({
    now: NOW, android: false,
    hasData: async (uid) => (uid === uidA ? true : answers[uid]),
    heldCount: async (uid) => answers[uid],
  }, store);
  assert.deepEqual(shown.map(({ uid, scope }) => [uid, scope]), [[uidA, 'account'], [uidB, 'account']],
    'data left (A), a store that could not be read (B) keep the question; a deleted account replaces its 그뚠 question');
  assert.deepEqual(records.readDeletedAccounts(store).map(({ uid, scope }) => `${scope}:${uid}`).sort(),
    [`account:${uidA}`, `account:${uidB}`, `geuttun:${uidA}`].sort(), 'only the 그뚠 question with nothing held is forgotten');
  const phone = await records.pickQuestions({ now: NOW, android: true, hasData: async () => false, heldCount: async () => 0 }, store);
  assert.deepEqual(phone.map(({ uid }) => uid), [uidA, uidB], 'the phone always asks about a deleted account');
  records.forgetDeletedAccount(uidA, 'account', store);
  assert.deepEqual(records.readDeletedAccounts(store).map(({ uid }) => uid), [uidB], 'a whole-account answer also settles the 그뚠 question');
  console.log('PASS questions: kept while data is left or a store cannot be read; forgotten only when nothing is left; a deleted account replaces its 그뚠 question');
});

await group('question records keep accounts apart (Codex recheck of b71e954)', async () => {
  const store = new MemoryStorage();
  // An account named like another account's 그뚠 question, uids with separators and a copy-number-like ending.
  for (const owner of ['geuttun:x', 'a:b', 'abc~1', 'abc']) records.recordDeletedAccount(owner, null, NOW, store);
  for (const owner of ['x', 'abc']) records.recordGeuttunHeld(owner, NOW, NOW, store);
  const all = records.readDeletedAccounts(store).map(({ uid, scope }) => `${scope}|${uid}`).sort();
  assert.deepEqual(all, ['account|a:b', 'account|abc', 'account|abc~1', 'account|geuttun:x', 'geuttun|abc', 'geuttun|x'], 'every question is kept apart');
  records.keepDeletedAccount('abc', NOW + 1, 'account', store);
  records.forgetDeletedAccount('x', 'geuttun', store);
  const after = records.readDeletedAccounts(store);
  assert.equal(after.find((entry) => entry.uid === 'abc~1').keptAt, null, '[남겨 두기] of abc is not abc~1\'s');
  assert.ok(after.some((entry) => entry.uid === 'geuttun:x' && entry.scope === 'account'), 'the account geuttun:x stays when the 그뚠 question of x is answered');
  // A record of an earlier build (bare uid key, no fields) is still read once.
  store.setItem(records.DELETED_ACCOUNTS_KEY, JSON.stringify({ legacyUid: { detectedAt: NOW }, 'account:legacyUid': { uid: 'legacyUid', scope: 'account', detectedAt: NOW } }));
  assert.equal(records.readDeletedAccounts(store).length, 1, 'the old and the new key of one question are one question');
  console.log('PASS question records: an account named geuttun:x, uids with separators and a copy-number-like ending keep their own questions and answers; an older record is read once');
});

await group('question versions and settling (Codex recheck of cfe87bc, items 1 and 4)', async () => {
  const store = new MemoryStorage();
  // A late empty read of an older version never removes a question renewed meanwhile (compare and delete).
  records.recordGeuttunHeld(uidA, NOW, NOW, store);
  const stale = records.readDeletedAccounts(store)[0];
  records.recordGeuttunHeld(uidA, NOW + 5_000, NOW + 1, store);
  records.forgetDeletedAccount(uidA, 'geuttun', store, stale);
  assert.equal(records.readDeletedAccounts(store)[0]?.resetAt, NOW + 5_000, 'the newer question stays');
  // [남겨 두기] binds to the shown version; a newer reset renews the question.
  const shown = records.readDeletedAccounts(store)[0];
  records.keepDeletedAccount(uidA, NOW + 2, 'geuttun', store, stale);
  assert.equal(records.readDeletedAccounts(store)[0].keptAt, null, 'an answer to an older version does not apply');
  records.keepDeletedAccount(uidA, NOW + 2, 'geuttun', store, shown);
  assert.equal(records.readDeletedAccounts(store)[0].keptAt, NOW + 2);
  records.recordGeuttunHeld(uidA, NOW + 9_000, NOW + 3, store);
  assert.equal(records.readDeletedAccounts(store)[0].keptAt, null, 'a newer reset asks again');
  // Settling restores a lost question from what is held, and keeps questions while the phone cannot be read.
  const empty = new MemoryStorage();
  const settled = await records.settleQuestions({
    now: NOW, android: true,
    inventory: async () => new Map([[uidB, { count: 2, newest: NOW }]]),
    phoneHeld: async () => null,
    hasData: async () => null,
    heldHere: async () => 0,
  }, empty);
  assert.deepEqual(settled.map(({ uid, scope }) => [uid, scope]), [[uidB, 'geuttun']], 'recorded from the inventory, kept although the phone did not answer');
  const unreadable = await records.settleQuestions({
    now: NOW, android: false, inventory: async () => null, phoneHeld: async () => [], hasData: async () => null, heldHere: async () => null,
  }, empty);
  assert.equal(unreadable.length, 1, 'an unreadable store concludes nothing');
  console.log('PASS question versions: a late empty read or an older answer never removes or hides a newer question; a newer reset asks again; settling restores a lost question and keeps questions the phone or a store could not answer');
});

await group('stale page writes (Codex recheck of cfe87bc, item 2)', async () => {
  globalThis.localStorage = new MemoryStorage();
  writeGuard.resetPageFenceForTests();
  writeGuard.enablePageFence();
  writeGuard.pinPage(uidA); // this page loaded its data before any reset
  local_.setDeviceLocal(uidA, `propig:calculator:${uidA}:v1`, 'fresh page value');
  assert.equal(globalThis.localStorage.getItem(`propig:calculator:${uidA}:v1`), 'fresh page value');
  globalThis.localStorage.setItem(`geuttun-reset-seen:v1:${encodeURIComponent(uidA)}`, String(NOW)); // another tab applied a reset
  assert.equal(writeGuard.pageIsStale(uidA), true);
  assert.equal(guard.queuedResetGeneration(uidA), null, 'an edit queued from this page keeps the old generation (never uploaded)');
  local_.setDeviceLocal(uidA, `propig:calculator:${uidA}:v1`, 'stale page value');
  assert.equal(globalThis.localStorage.getItem(`propig:calculator:${uidA}:v1`), 'fresh page value', 'not written where a screen reads it');
  // Held under a key with the value's hash (two stale tabs never overwrite each other).
  assert.deepEqual(local_.readHeldLocal(uidA).map(({ key, resetAt, value }) => [key, resetAt, value]), [[`propig:calculator:${uidA}:v1`, NOW, 'stale page value']], 'held instead');
  assert.equal((await local_.heldInventory()).get(uidA).newest, NOW, 'and found by the question settling');
  writeGuard.resetPageFenceForTests();
  console.log('PASS stale page: after another tab applied a reset, this page queues edits under its old generation and writes device-only copies to held keys');
});

if (failures) {
  console.error(failures + ' section(s) failed');
  process.exit(1);
}
