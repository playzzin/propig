#!/usr/bin/env node
// Two devices on isolated emulators (docs/account-deletion-device-contract.md, web and Android rows). Device A runs
// the real accountDeletion function; device B is another browser of the same account that still holds its copies
// and its signed-in session. B uses the app's own modules (accountGoneSignal, deletedAccounts, accountDeletionClient,
// geuttunResetGuard, geuttunLocalData) against the Auth and Firestore emulators:
// - whole account: B's ended session is checked with Auth, the deletion is found, uploads stop, the question is
//   recorded, and after [지우기] only that account's copies are gone (a bystander's copies stay);
// - 그뚠 only: B, still signed in, reads the reset marker at start and its old 그뚠 copies stop showing, while
//   another product's draft of the same account and the session stay.
//
//   npm run build --prefix functions
//   node scripts/run-account-deletion-emulator.mjs scripts/verify-account-deletion-other-device-emulator.mjs
import assert from 'node:assert/strict';
import { randomBytes, randomUUID } from 'node:crypto';
import { readFile } from 'node:fs/promises';
import { createRequire } from 'node:module';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { deleteApp, initializeApp as initializeClientApp } from 'firebase/app';
import * as client from 'firebase/firestore';
import ts from 'typescript';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const project = process.env.ACCOUNT_DELETION_PROJECT;
const functionsOrigin = process.env.ACCOUNT_DELETION_FUNCTIONS_ORIGIN;
const firestorePort = Number(process.env.ACCOUNT_DELETION_FIRESTORE_PORT);
const authHost = process.env.FIREBASE_AUTH_EMULATOR_HOST;
assert.match(project ?? '', /^demo-/, 'A demo-* emulator project is required');
assert.match(authHost ?? '', /^(127\.0\.0\.1|localhost):\d+$/, 'Auth must be the local emulator');
assert.match(functionsOrigin ?? '', /^http:\/\/127\.0\.0\.1:\d+$/);

const functionsRequire = createRequire(path.join(root, 'functions/package.json'));
const { initializeApp } = functionsRequire('firebase-admin/app');
const { getFirestore } = functionsRequire('firebase-admin/firestore');
const { getAuth } = functionsRequire('firebase-admin/auth');
const catalog = functionsRequire(path.join(root, 'functions/lib/shared/accountDeletionCatalog.js'));
const admin = initializeApp({ projectId: project }, 'other-device');
const db = getFirestore(admin, 'pppp');
const auth = getAuth(admin);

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
globalThis.sessionStorage = new MemoryStorage();

// Device B's Firestore client, signed in as [uid] on the emulator (the rules decide what it may read).
const clientApps = [];
let deviceUid = null;
function deviceDb() {
  const app = initializeClientApp({ projectId: project, apiKey: 'demo-key', appId: 'demo-app' }, randomUUID());
  const store = client.getFirestore(app, 'pppp');
  client.connectFirestoreEmulator(store, '127.0.0.1', firestorePort, { mockUserToken: { sub: deviceUid } });
  clientApps.push(app);
  return store;
}

const signal = await load('src/app/propig/_lib/accountGoneSignal.ts');
const records = await load('src/app/propig/_lib/deletedAccounts.ts', { './accountGoneSignal': signal });
// The page generation fence (geuttunWriteGuard) is shared by the local data module and the reset guard.
const writeGuard = await load('src/app/propig/_lib/geuttunWriteGuard.ts');
const local = await load('src/app/propig/_lib/geuttunLocalData.ts', { './geuttunWriteGuard': writeGuard });
const guard = await load('src/app/propig/_lib/geuttunResetGuard.ts', {
  './geuttunWriteGuard': writeGuard,
  './geuttunLocalData': local, './deletedAccounts': records,
  '@/firebase/config': { get db() { return deviceDb(); } },
  'firebase/firestore': { doc: client.doc, getDocFromServer: client.getDocFromServer },
});
const deletionClient = await load('src/app/propig/account-deletion/accountDeletionClient.ts', {
  './accountDeletionCatalog': { DELETION_CONFIRMATION: catalog.DELETION_CONFIRMATION },
  '../_lib/mobileDashboardWidget': { getDashboardPlatform: () => 'web' }, '../_lib/geuttunLocalData': local,
});

async function createUser(label) {
  const email = `${label}-${randomBytes(4).toString('hex')}@example.test`;
  const password = `Synthetic-${randomBytes(6).toString('hex')}`;
  const user = await auth.createUser({ email, password });
  await db.doc(`users/${user.uid}/todoTasks/t1`).set({ title: 'synthetic task' });
  return { uid: user.uid, email, password };
}

/** A device's sign-in: the session the SDK would keep (ID token, refresh token, expiry). */
async function signIn(user) {
  const response = await fetch(`http://${authHost}/identitytoolkit.googleapis.com/v1/accounts:signInWithPassword?key=demo-key`, {
    method: 'POST', headers: { 'content-type': 'application/json' }, body: JSON.stringify({ email: user.email, password: user.password, returnSecureToken: true }),
  });
  const body = await response.json();
  assert.equal(response.status, 200, JSON.stringify(body));
  return { uid: user.uid, email: user.email, idToken: body.idToken, refreshToken: body.refreshToken, idTokenExpiresAt: Date.now() + Number(body.expiresIn) * 1000 };
}

async function deleteOnDeviceA(session, scope) {
  const requestId = randomBytes(16).toString('hex');
  for (let attempt = 0; attempt < 30; attempt += 1) {
    const response = await fetch(`${functionsOrigin}/${project}/asia-northeast3/accountDeletion`, {
      method: 'POST', headers: { 'content-type': 'application/json', authorization: `Bearer ${session.idToken}` },
      body: JSON.stringify({ data: { op: 'start', scope, requestId, confirmation: catalog.DELETION_CONFIRMATION, expectedUid: session.uid } }),
    });
    const body = await response.json();
    const status = body.result?.status;
    if (status === 'completed') return;
    assert.ok(status === 'running' || status === 'waiting', JSON.stringify(body));
    await new Promise((resolve) => setTimeout(resolve, 1000));
  }
  throw new Error('deletion did not finish');
}

const enc = encodeURIComponent;
const copiesOf = (uid) => [`sticky_notes:v1:${uid}`, `geuttun-todo:v1:${enc(uid)}:tasks`, `propig:calculator:${uid}:v1`];
let failures = 0;
async function group(name, run) {
  try {
    await run();
    console.log('PASS ' + name);
  } catch (error) {
    failures += 1;
    console.error('FAIL ' + name);
    console.error(error);
  }
}

try {
  client.setLogLevel('silent');
  const endpoints = signal.probeEndpoints('demo-key', `http://${authHost}`);

  await group('whole account on device A: device B finds the deletion, stops uploads, asks once and clears only that account', async () => {
    const owner = await createUser('owner');
    const bystander = await createUser('bystander');
    const deviceB = new MemoryStorage();
    globalThis.localStorage = deviceB;
    for (const key of [...copiesOf(owner.uid), ...copiesOf(bystander.uid), 'propig:widget-layout:v1']) deviceB.setItem(key, 'copy');
    const sessionB = await signIn(owner); // device B's signed-in session
    const sessionA = await signIn(owner);
    const active = await signal.probeAccount(sessionB, { fetch, endpoints, now: () => Date.now() });
    assert.equal(active, 'active', 'before the deletion the account exists');

    await deleteOnDeviceA(sessionA, 'account');

    const stopped = [], shown = [];
    const deps = { endpoints, fetch, now: () => Date.now(), currentUid: () => null, stopUploads: async (uid) => { stopped.push(uid); }, onDeleted: (uid) => shown.push(uid) };
    const [first, second] = await Promise.all([records.checkEndedSession(sessionB, deps), records.checkEndedSession(sessionB, deps)]);
    assert.deepEqual([first, second, stopped, shown], ['deleted', 'deleted', [owner.uid], [owner.uid]], 'found once, uploads stopped before asking');
    assert.deepEqual(records.dueQuestions(records.readDeletedAccounts(), Date.now()).map((entry) => [entry.uid, entry.email]), [[owner.uid, owner.email]]);
    assert.equal(await local.hasLocalAccountData(owner.uid), true, 'nothing removed before the answer');

    // The bystander's session on B is untouched by the check.
    const bystanderSession = await signIn(bystander);
    assert.equal(await signal.probeAccount(bystanderSession, { fetch, endpoints, now: () => Date.now() }), 'active');

    const cleared = await deletionClient.clearDeletedAccountData({
      uid: owner.uid, android: false, currentUid: () => null, forgetMobile: async () => true, clearLocal: local.clearLocalAccountData,
    });
    records.forgetDeletedAccount(owner.uid);
    assert.deepEqual(cleared.failed, []);
    assert.equal(await local.hasLocalAccountData(owner.uid), false);
    assert.deepEqual(deviceB.keys().filter((key) => key !== records.DELETED_ACCOUNTS_KEY), [...copiesOf(bystander.uid), 'propig:widget-layout:v1'].sort(), 'the bystander and shared settings stay');
    assert.deepEqual(records.readDeletedAccounts(), []);
  });

  await group('whole account, offline device B: an unreachable Auth is never a deletion', async () => {
    const owner = await createUser('offline');
    const session = await signIn(owner);
    globalThis.localStorage = new MemoryStorage();
    const offline = async () => { throw new TypeError('fetch failed'); };
    const verdict = await records.checkEndedSession(session, { endpoints, fetch: offline, now: () => Date.now(), currentUid: () => null, stopUploads: async () => {}, onDeleted: () => {} });
    assert.equal(verdict, 'unknown');
    assert.deepEqual(records.readDeletedAccounts(), []);
  });

  await group('그뚠 only on device A: device B, still signed in, replaces its server copies at start, holds what only it has, asks, and keeps everything else', async () => {
    const owner = await createUser('reset');
    const deviceB = new MemoryStorage();
    globalThis.localStorage = deviceB;
    for (const key of copiesOf(owner.uid)) deviceB.setItem(key, 'copy from before');
    deviceB.setItem(`propig:storyboard-planning-presets:v1:${enc(owner.uid)}`, 'another product');
    deviceUid = owner.uid;
    assert.equal(await guard.applyGeuttunResetOnOpen(owner.uid), null, 'no reset yet: nothing changes');
    assert.equal(await local.hasLocalAccountData(owner.uid), true);
    const sessionA = await signIn(owner);

    await deleteOnDeviceA(sessionA, 'geuttun');

    const applied = await guard.applyGeuttunResetOnOpen(owner.uid);
    // geuttun-todo is a server copy (replaced); the sticky memo store (it would re-import) and the calculator copy the
    // account never confirmed are held.
    assert.deepEqual(applied, { resetAt: applied?.resetAt, removed: 1, held: 2 }, JSON.stringify(applied));
    for (const key of copiesOf(owner.uid)) assert.equal(deviceB.getItem(key), null, key);
    assert.equal(local.readHeldLocal(owner.uid).find((entry) => entry.key === `sticky_notes:v1:${owner.uid}` && entry.resetAt === applied.resetAt)?.value, 'copy from before', 'held, not deleted');
    assert.deepEqual(records.readDeletedAccounts().map((entry) => [entry.uid, entry.scope]), [[owner.uid, 'geuttun']], 'the 그뚠 question is recorded');
    const cleared = await deletionClient.clearHeldGeuttunData({ uid: owner.uid, upTo: applied.resetAt, clearHeld: local.clearHeld, clearMobileHeld: async () => true });
    assert.deepEqual(cleared.failed, []);
    assert.equal(await local.heldCount(owner.uid), 0, 'after the agreement nothing is held');
    assert.equal(deviceB.getItem(`propig:storyboard-planning-presets:v1:${enc(owner.uid)}`), 'another product');
    // The account still exists: B's session is fine and later copies stay.
    const sessionB = await signIn(owner);
    assert.equal(await signal.probeAccount(sessionB, { fetch, endpoints, now: () => Date.now() }), 'active');
    deviceB.setItem(`sticky_notes:v1:${owner.uid}`, 'new after the reset');
    assert.equal(await guard.applyGeuttunResetOnOpen(owner.uid), null);
    assert.equal(deviceB.getItem(`sticky_notes:v1:${owner.uid}`), 'new after the reset');
  });
} finally {
  await Promise.all(clientApps.map((app) => deleteApp(app).catch(() => undefined)));
}

if (failures) {
  console.error(`${failures} group(s) failed`);
  process.exit(1);
}
console.log('All other-device groups passed');
process.exit(0);
