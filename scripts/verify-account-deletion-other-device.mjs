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
import { readFile } from 'node:fs/promises';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import ts from 'typescript';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');

async function load(file, modules = {}) {
  const source = await readFile(path.join(root, file), 'utf8');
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
const local = await load('src/app/propig/_lib/geuttunLocalData.ts');
const server = { marker: null, fail: false };
const guard = await load('src/app/propig/_lib/geuttunResetGuard.ts', {
  './geuttunLocalData': local, '@/firebase/config': { db: {} },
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
{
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
}

// ---- question records and detection -------------------------------------------------------------------------------
{
  const store = new MemoryStorage();
  records.recordDeletedAccount(uidA, null, NOW, store);
  records.recordDeletedAccount(uidA, 'a@example.test', NOW + 5, store);
  assert.deepEqual(records.readDeletedAccounts(store), [{ uid: uidA, email: 'a@example.test', detectedAt: NOW, keptAt: null }], 'idempotent, learns the email');
  records.keepDeletedAccount(uidA, NOW, store);
  assert.deepEqual(records.dueQuestions(records.readDeletedAccounts(store), NOW + 86_400_000), [], '[남겨 두기]: not asked the next day');
  assert.equal(records.dueQuestions(records.readDeletedAccounts(store), NOW + records.ASK_AGAIN_MS).length, 1, 'asked again after 30 days');
  records.recordDeletedAccount(uidA, null, NOW + 7, store);
  assert.equal(records.readDeletedAccounts(store)[0].keptAt, NOW, 'a repeated detection does not undo [남겨 두기]');
  store.setItem(records.DELETED_ACCOUNTS_KEY, JSON.stringify({ [uidB]: { detectedAt: NOW }, broken: 'x', '': { detectedAt: 1 } }));
  assert.deepEqual(records.readDeletedAccounts(store), [{ uid: uidB, email: null, detectedAt: NOW, keptAt: null }], 'fields missing or broken entries are tolerated');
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
}

// ---- clearing after the user agreed -------------------------------------------------------------------------------
{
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
  assert.equal(local.hasLocalAccountData(uidA), true);
  let current = null;
  const phone = [];
  let result = await client.clearDeletedAccountData({
    uid: uidA, android: true, currentUid: () => current,
    forgetMobile: async (uid) => { phone.push(uid); return true; }, clearLocal: local.clearLocalAccountData,
  });
  assert.deepEqual([result.failed, result.phoneCleared, phone], [[], true, [uidA]]);
  assert.equal(local.hasLocalAccountData(uidA), false, 'nothing of A left');
  assert.deepEqual(globalThis.localStorage.keys(), [`geuttun-todo:v1:${enc(uidB)}:tasks`, `propig:storyboard-planning-presets:v1:${enc(uidB)}`, 'propig:widget-layout:v1', `sticky_notes:v1:${uidB}`].sort(), 'B and shared settings stay; no agreement record left');

  globalThis.localStorage = fill();
  globalThis.localStorage.removeItem(`sticky_notes:v1:${uidA}`);
  globalThis.localStorage.removeItem(`geuttun-todo:v1:${enc(uidA)}:tasks`);
  globalThis.localStorage.removeItem(`propig:storyboard-planning-presets:v1:${enc(uidA)}`);
  assert.equal(local.hasLocalAccountData(uidA), false, 'the applied reset generation alone is not data worth asking about');

  globalThis.localStorage = fill();
  current = uidA;
  result = await client.clearDeletedAccountData({ uid: uidA, android: false, currentUid: () => current, forgetMobile: async () => true, clearLocal: local.clearLocalAccountData });
  assert.equal(result.skipped, 'account-changed', 'A is signed in: it was not deleted, nothing is cleared');
  assert.equal(local.hasLocalAccountData(uidA), true);

  // The phone part fails (an older app, the app killed): the agreement stays and the next start finishes it.
  current = null;
  result = await client.clearDeletedAccountData({ uid: uidA, android: true, currentUid: () => current, forgetMobile: async () => false, clearLocal: local.clearLocalAccountData });
  assert.equal(result.phoneCleared, false);
  const resumed = await client.resumeLocalCleanup({ forgetMobile: async () => true, clearLocal: local.clearLocalAccountData });
  assert.deepEqual(resumed.map(({ uid, scope }) => [uid, scope]), [[uidA, 'account']]);
  assert.deepEqual(await client.resumeLocalCleanup({ forgetMobile: async () => true, clearLocal: local.clearLocalAccountData }), [], 'done once');
  console.log("PASS clearing: only the deleted account's copies go (phone and browser); refused while that account is signed in; an unfinished clearing resumes at the next start");
}

// ---- 그뚠 reset at app start --------------------------------------------------------------------------------------
{
  const enc = encodeURIComponent;
  const timestamp = (ms) => ({ toMillis: () => ms });
  globalThis.localStorage = new MemoryStorage();
  globalThis.localStorage.setItem(`sticky_notes:v1:${uidA}`, 'cached before the reset');
  globalThis.localStorage.setItem(`sticky_notes:v1:${uidB}`, 'other account');
  server.marker = { resetAt: timestamp(NOW) };
  const applied = await guard.applyGeuttunResetOnOpen(uidA);
  assert.deepEqual(applied, { resetAt: NOW, removed: 1 }, 'first sight with nothing queued: the copies still go');
  assert.equal(globalThis.localStorage.getItem(`sticky_notes:v1:${uidA}`), null);
  assert.equal(globalThis.localStorage.getItem(`sticky_notes:v1:${uidB}`), 'other account');
  assert.equal(guard.readSeen(uidA), NOW);

  globalThis.localStorage.setItem(`sticky_notes:v1:${uidA}`, 'written after the reset');
  assert.equal(await guard.applyGeuttunResetOnOpen(uidA), null, 'applied already: newer copies stay');
  assert.equal(globalThis.localStorage.getItem(`sticky_notes:v1:${uidA}`), 'written after the reset');

  server.marker = { resetAt: timestamp(NOW + 1000) };
  server.fail = true;
  await assert.rejects(guard.applyGeuttunResetOnOpen(uidA), 'unreadable marker: nothing assumed');
  assert.equal(globalThis.localStorage.getItem(`sticky_notes:v1:${uidA}`), 'written after the reset');
  server.fail = false;
  const [open, journal] = await Promise.all([guard.applyGeuttunResetOnOpen(uidA), guard.applyGeuttunReset(uidA, () => false)]);
  assert.deepEqual([open?.resetAt, journal], [NOW + 1000, true], 'a journal waiting on the start check learns its queue was dropped');
  assert.equal(globalThis.localStorage.getItem(`geuttun-reset-seen:v1:${enc(uidA)}`), String(NOW + 1000));
  console.log('PASS 그뚠 reset at start: copies from before a reset stop showing even on first sight; later copies, other accounts and an unreadable marker change nothing');
}
