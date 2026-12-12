#!/usr/bin/env node
// Server check of the 그뚠 reset generation (docs/account-deletion-device-contract.md 4.2 '서버의 세대 확인') on the
// isolated emulators of scripts/run-account-deletion-emulator.mjs (demo-* project, database pppp):
//   node scripts/run-account-deletion-emulator.mjs scripts/verify-geuttun-reset-generation-emulator.mjs
// scripts/verify-account-deletion-emulator.mjs runs it too (CI).
// - Rules matrix: every path whose creates and updates the rules check, × create / update / delete, × the current
//   generation, an older one, no fields, the deletion lock; with the web SDK, the REST API and the Admin SDK.
// - The checked-in strict rules (release checklist A1), the earlier compatibility mode, and the rules before the
//   generation check, which must let the older generation through: the matrix fails there.
// - The web SDK's own offline queue: writes queued by the app's real wrapper (src/lib/geuttunFirestore.ts) before a reset
//   made on another device (the real 그뚠-only deletion function) are refused when the browser comes back online; a page
//   loaded after the reset writes.
// The rules are swapped through the emulator's own rules endpoint and put back at the end.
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
assert.match(project ?? '', /^demo-/, 'A demo-* emulator project is required');
for (const name of ['FIRESTORE_EMULATOR_HOST', 'FIREBASE_AUTH_EMULATOR_HOST']) {
  assert.match(process.env[name] ?? '', /^(127\.0\.0\.1|localhost):\d+$/, `${name} must point at a local emulator`);
}
assert.match(functionsOrigin ?? '', /^http:\/\/127\.0\.0\.1:\d+$/);
process.env.GCLOUD_PROJECT ||= project;

const functionsRequire = createRequire(path.join(root, 'functions/package.json'));
const { initializeApp, getApps } = functionsRequire('firebase-admin/app');
const { getFirestore, Timestamp, FieldValue } = functionsRequire('firebase-admin/firestore');
const { getAuth } = functionsRequire('firebase-admin/auth');
const catalog = functionsRequire(path.join(root, 'functions/lib/shared/accountDeletionCatalog.js'));

const app = getApps().find((one) => one.name === 'reset-generation') ?? initializeApp({ projectId: project }, 'reset-generation');
const db = getFirestore(app, 'pppp');
const auth = getAuth(app);
const firestoreOrigin = `http://${process.env.FIRESTORE_EMULATOR_HOST}`;
const documents = `projects/${project}/databases/pppp/documents`;
const results = [];
const clients = [];

async function group(label, body) {
  try {
    await body();
    results.push({ label, ok: true });
    console.log('PASS ' + label);
  } catch (error) {
    results.push({ label, ok: false });
    console.log('FAIL ' + label + '\n     ' + String(error?.message ?? error).split('\n').slice(0, 8).join('\n     '));
  }
}

// ---------------------------------------------------------------- rules variants
const rulesText = await readFile(path.join(root, 'firestore.rules'), 'utf8');
const requiredMarker = /function geuttunGenRequired\(\) \{\s*return true;\s*\}/;
assert.match(rulesText, requiredMarker, 'firestore.rules requires generation fields after a reset');
const optionalRules = rulesText.replace(requiredMarker, 'function geuttunGenRequired() {\n      return false;\n    }');
const currentBody = /function geuttunGenCurrent\(uid, data\) \{[\s\S]*?\n    \}/;
assert.match(rulesText, currentBody);
// The rules before this change: no generation check (the lock check stays).
const beforeRules = rulesText.replace(currentBody, 'function geuttunGenCurrent(uid, data) {\n      return true;\n    }');

// Rules of the named database pppp (the project-level endpoint sets the default database's rules only).
async function useRules(content) {
  const response = await fetch(`${firestoreOrigin}/emulator/v1/projects/${project}/databases/pppp:securityRules`, {
    method: 'PUT', headers: { 'content-type': 'application/json' },
    body: JSON.stringify({ rules: { files: [{ name: 'firestore.rules', content }] } }),
  });
  assert.equal(response.status, 200, 'rules loaded: ' + await response.text());
}

// ---------------------------------------------------------------- helpers
async function createUser(label) {
  const email = `${label}-${randomUUID().slice(0, 8)}@example.test`;
  const password = 'Synthetic-' + randomUUID();
  const user = await auth.createUser({ email, password });
  return { uid: user.uid, email, password };
}

async function signIn(user) {
  const response = await fetch(`http://${process.env.FIREBASE_AUTH_EMULATOR_HOST}/identitytoolkit.googleapis.com/v1/accounts:signInWithPassword?key=demo-key`, {
    method: 'POST', headers: { 'content-type': 'application/json' },
    body: JSON.stringify({ email: user.email, password: user.password, returnSecureToken: true }),
  });
  const body = await response.json();
  assert.equal(response.status, 200, JSON.stringify(body));
  return body.idToken;
}

function clientDb(uid) {
  const clientApp = initializeClientApp({ projectId: project, apiKey: 'demo-key', appId: 'demo-app' }, randomUUID());
  const store = client.getFirestore(clientApp, 'pppp');
  client.connectFirestoreEmulator(store, '127.0.0.1', firestorePort, { mockUserToken: { sub: uid } });
  clients.push(clientApp);
  return store;
}

const R0 = Date.UTC(2026, 10, 1);
async function setMarker(uid, resetAt) {
  await db.doc(`users/${uid}/accountState/geuttunReset`).set({ resetAt: Timestamp.fromMillis(resetAt), requestId: randomBytes(16).toString('hex') });
}
const lock = (uid) => db.collection('accountDeletionLocks').doc(uid);
async function setLock(uid) {
  await lock(uid).set({ scope: 'geuttun', uidHash: 'x', requestId: 'x', startedAt: Timestamp.now(), expireAt: Timestamp.fromMillis(Date.now() + 3_600_000) });
}

const outcome = (promise) => promise.then(() => 'ok', (error) => {
  if (error?.code === 'permission-denied') return 'denied';
  throw error;
});

const presetGeneration = 'genAbcdefghijklmnop';
/**
 * Every path whose creates and updates the rules check. [create]/[update] give the data without generation fields;
 * [stamp] adds them. `batch` targets write a parent in the same commit (preset widgets).
 */
const targets = [
  ...catalog.GEUTTUN_USER_COLLECTIONS.filter((name) => !['memoNotifications', 'devices', 'geuttunPresets', 'geuttunSettings', 'pushTargets', 'marketAccount'].includes(name))
    .map((name) => ({ name, path: (uid) => ['users', uid, name, 'gen-doc'], create: () => ({ value: 1 }), update: () => ({ value: 2 }) })),
  { name: 'users/{uid} tag colours', path: (uid) => ['users', uid], create: () => ({ stickyNotesTagColors: { work: 'sun' } }),
    update: () => ({ stickyNotesTagColors: { work: 'mint' } }), root: true },
  { name: 'users/{uid} memo category names', path: (uid) => ['users', uid], create: () => ({ memoCategoryNames: { sky: '업무' } }),
    update: () => ({ memoCategoryNames: { sky: '팀' } }), root: true },
  { name: 'geuttunSettings/theme', path: (uid) => ['users', uid, 'geuttunSettings', 'theme'],
    create: () => ({ theme: 'paper', updatedAt: client.serverTimestamp() }), update: () => ({ theme: 'calm', updatedAt: client.serverTimestamp() }) },
  { name: 'geuttunPresets/{id}', path: (uid) => ['users', uid, 'geuttunPresets', 'preset1'],
    create: () => ({ name: 'p', kind: 'windows', generation: presetGeneration, version: 1, widgetCount: 0, updatedAt: client.serverTimestamp() }),
    update: (previous) => ({ name: 'p', kind: 'windows', generation: presetGeneration, version: previous + 1, widgetCount: 0, updatedAt: client.serverTimestamp() }),
    versioned: true },
];
const stamp = (data, generation) => (generation === undefined ? data
  : { ...data, geuttunGen: generation, geuttunGenAt: client.serverTimestamp() });

/**
 * One account per run: [marker] (or none), the documents created with the current generation first; then each case.
 * Returns { '<target> <op> <case>': 'ok' | 'denied' }.
 */
async function matrix(label, { marker = true } = {}) {
  const user = await createUser(label);
  const uid = user.uid;
  const store = clientDb(uid);
  const current = marker ? R0 + 7_000 : 0;
  if (marker) await setMarker(uid, current);
  const answers = {};
  const versions = new Map();
  const ref = (target) => client.doc(store, ...target.path(uid));
  const setValue = (target, generation, op) => {
    const data = op === 'create' ? target.create() : target.update(versions.get(target.name) ?? 1);
    return stamp(data, generation);
  };
  const write = async (target, op, generation) => {
    const data = setValue(target, generation, op);
    const result = await outcome(target.root ? client.setDoc(ref(target), data, { merge: true }) : client.setDoc(ref(target), data, op === 'update' && !target.versioned ? { merge: true } : undefined));
    if (result === 'ok' && target.versioned) versions.set(target.name, data.version);
    return result;
  };
  const cases = { current, older: current - 3_000, zero: 0, none: undefined };
  for (const target of targets) {
    // create
    for (const [name, generation] of Object.entries(cases)) {
      if (target.root) await db.doc(`users/${uid}`).set({ displayName: 'x' });
      else await db.doc(target.path(uid).join('/')).delete();
      versions.delete(target.name);
      answers[`${target.name} create ${name}`] = await write(target, 'create', generation);
    }
    // update of a document written with the current generation (a partial update without the fields inherits them)
    for (const [name, generation] of Object.entries(cases)) {
      await db.doc(target.path(uid).join('/')).set({ ...(target.create()), ...(target.versioned ? { updatedAt: Timestamp.now() } : {}),
        ...(target.name === 'geuttunSettings/theme' ? { updatedAt: Timestamp.now() } : {}), geuttunGen: current, geuttunGenAt: Timestamp.now() });
      versions.set(target.name, 1);
      answers[`${target.name} update ${name}`] = await write(target, 'update', generation);
    }
    // delete
    if (!target.root) {
      await db.doc(target.path(uid).join('/')).set({ value: 3, geuttunGen: current });
      answers[`${target.name} delete`] = await outcome(client.deleteDoc(ref(target)));
    }
    // the deletion lock closes every write, the current generation included
    await setLock(uid);
    if (target.root) await db.doc(`users/${uid}`).set({ displayName: 'x' });
    else await db.doc(target.path(uid).join('/')).delete();
    versions.delete(target.name);
    answers[`${target.name} create current+lock`] = await write(target, 'create', current);
    if (!target.root) {
      await db.doc(target.path(uid).join('/')).set({ value: 4 });
      answers[`${target.name} delete+lock`] = await outcome(client.deleteDoc(ref(target)));
    }
    await lock(uid).delete();
  }
  // Preset widgets: the preset and its widget in one commit; only the widget's generation varies.
  for (const [name, generation] of Object.entries(cases)) {
    await db.recursiveDelete(db.doc(`users/${uid}/geuttunPresets/presetW`));
    const batch = client.writeBatch(store);
    batch.set(client.doc(store, 'users', uid, 'geuttunPresets', 'presetW'),
      stamp({ name: 'w', kind: 'windows', generation: presetGeneration, version: 1, widgetCount: 1, updatedAt: client.serverTimestamp() }, current));
    batch.set(client.doc(store, 'users', uid, 'geuttunPresets', 'presetW', 'widgets', '0'),
      stamp({ type: 'clock', monitorSlot: 0, rect: { x: 0, y: 0, width: 0.5, height: 0.5 }, presetVersion: 1 }, generation));
    answers[`preset widget create ${name}`] = await outcome(batch.commit());
  }
  return { uid, user, answers, current };
}

const targetNames = [...targets.map((target) => target.name), 'preset widget'];
/** What the contract says, for an account with a marker ([strict]: geuttunGenRequired on). */
function expected(strict) {
  const answers = {};
  for (const name of targetNames) {
    const ops = name === 'preset widget' ? ['create'] : ['create', 'update'];
    for (const op of ops) {
      answers[`${name} ${op} current`] = 'ok';
      answers[`${name} ${op} older`] = 'denied';
      answers[`${name} ${op} zero`] = 'denied';
      answers[`${name} ${op} none`] = strict ? 'denied' : 'ok';
    }
    if (name === 'preset widget') continue;
    answers[`${name} create current+lock`] = 'denied';
    // users/{uid} itself is never deleted from a device, so root fields have no delete cells.
    if (!targets.some((target) => target.root && target.name === name)) {
      answers[`${name} delete`] = 'ok';
      answers[`${name} delete+lock`] = 'denied';
    }
  }
  return answers;
}
const differences = (actual, wanted) => Object.keys(wanted).filter((key) => actual[key] !== wanted[key])
  .map((key) => `${key}: ${actual[key]} (expected ${wanted[key]})`);

/** REST commit as 그뚠뎃 would send it (update + updateTransforms REQUEST_TIME), with an emulator ID token. */
async function restCommit(token, writes) {
  const response = await fetch(`${firestoreOrigin}/v1/${documents}:commit`, {
    method: 'POST', headers: { 'content-type': 'application/json', authorization: `Bearer ${token}` }, body: JSON.stringify({ writes }),
  });
  if (response.status === 403) return 'denied';
  assert.equal(response.status, 200, await response.text());
  return 'ok';
}
const restWrite = (uid, docPath, fields, generation, mask) => {
  const values = Object.fromEntries(Object.entries(fields).map(([key, value]) => [key, typeof value === 'number' ? { integerValue: String(value) } : { stringValue: value }]));
  if (generation !== undefined) values.geuttunGen = { integerValue: String(generation) };
  const write = { update: { name: `${documents}/users/${uid}/${docPath}`, fields: values } };
  if (mask) write.updateMask = { fieldPaths: [...Object.keys(fields), ...(generation !== undefined ? ['geuttunGen'] : [])] };
  if (generation !== undefined) write.updateTransforms = [{ fieldPath: 'geuttunGenAt', setToServerValue: 'REQUEST_TIME' }];
  return write;
};

// ---------------------------------------------------------------- the app's wrapper with the real SDK
async function loadModule(file, modules) {
  const { outputText } = ts.transpileModule(await readFile(path.join(root, file), 'utf8'),
    { compilerOptions: { module: ts.ModuleKind.CommonJS, target: ts.ScriptTarget.ES2022 } });
  const exports = {};
  new Function('require', 'exports', outputText)((name) => {
    if (name in modules) return modules[name];
    throw new Error('Unexpected import ' + name);
  }, exports);
  return exports;
}
class MemoryStorage {
  map = new Map();
  getItem(key) { return this.map.get(key) ?? null; }
  setItem(key, value) { this.map.set(key, String(value)); }
  removeItem(key) { this.map.delete(key); }
}

async function call(token, data) {
  const response = await fetch(`${functionsOrigin}/${project}/asia-northeast3/accountDeletion`, {
    method: 'POST', headers: { 'content-type': 'application/json', authorization: `Bearer ${token}` }, body: JSON.stringify({ data }),
  });
  return (await response.json()).result;
}

try {
  client.setLogLevel('silent');

  await group('rules matrix (previous compatible mode): current passes; older, 0 and the lock are refused; no fields pass and inherit; deletes keep the lock check', async () => {
    await useRules(optionalRules);
    const { answers } = await matrix('gen-optional');
    assert.deepEqual(differences(answers, expected(false)), []);
  });

  await group('rules matrix for the checked-in strict rules: writes without the fields are refused too, a partial update cannot inherit', async () => {
    await useRules(rulesText);
    const { answers } = await matrix('gen-strict');
    assert.deepEqual(differences(answers, expected(true)), []);
  });

  await group('no reset yet (no marker): every write passes with generation 0 or without fields, in both modes', async () => {
    for (const rules of [optionalRules, rulesText]) {
      await useRules(rules);
      const { answers } = await matrix('gen-none', { marker: false });
      const wrong = Object.entries(answers).filter(([key, value]) => value !== (key.includes('+lock') ? 'denied' : key.includes(' older') ? 'denied' : 'ok'));
      // "older" than 0 is negative: no client sends it, the rules refuse it only when a marker exists; ignore it here.
      assert.deepEqual(wrong.filter(([key]) => !key.includes(' older')), []);
    }
  });

  await group('negative control: the rules before this change let the older generation through (the matrix fails there)', async () => {
    await useRules(beforeRules);
    const { answers } = await matrix('gen-before');
    const missed = differences(answers, expected(false));
    assert.ok(missed.length > 0 && missed.every((line) => / (older|zero): ok/.test(line)), missed.join('\n'));
    assert.ok(missed.some((line) => line.startsWith('todoListTasks create older')), 'an older create passes before the change');
  });

  await group('REST (그뚠뎃 commits with updateTransforms REQUEST_TIME): current passes, older refused, strict mode requires the fields; Admin SDK writes are the server\'s own and bypass the rules', async () => {
    for (const [rules, strict] of [[optionalRules, false], [rulesText, true]]) {
      await useRules(rules);
      const user = await createUser('gen-rest');
      const token = await signIn(user);
      await setMarker(user.uid, R0 + 9_000);
      const R = R0 + 9_000;
      const answers = {
        'create current': await restCommit(token, [restWrite(user.uid, 'todoListTasks/rest1', { title: 'a' }, R)]),
        'create older': await restCommit(token, [restWrite(user.uid, 'todoListTasks/rest2', { title: 'a' }, R - 1)]),
        'create none': await restCommit(token, [restWrite(user.uid, 'todoListTasks/rest3', { title: 'a' })]),
        'update current': await restCommit(token, [restWrite(user.uid, 'todoListTasks/rest1', { title: 'b' }, R, true)]),
        'update older': await restCommit(token, [restWrite(user.uid, 'todoListTasks/rest1', { title: 'c' }, R - 1, true)]),
        'update none (inherits)': await restCommit(token, [restWrite(user.uid, 'todoListTasks/rest1', { title: 'd' }, undefined, true)]),
        'habit field update current': await restCommit(token, [restWrite(user.uid, 'habitTracker/workspace', { note: 'x' }, R, true)]),
        'delete': await restCommit(token, [{ delete: `${documents}/users/${user.uid}/todoListTasks/rest1` }]),
      };
      assert.deepEqual(answers, {
        'create current': 'ok', 'create older': 'denied', 'create none': strict ? 'denied' : 'ok',
        'update current': 'ok', 'update older': 'denied', 'update none (inherits)': strict ? 'denied' : 'ok',
        'habit field update current': 'ok', 'delete': 'ok',
      });
      await db.doc(`users/${user.uid}/todoListTasks/admin`).set({ title: 'server', geuttunGen: 1 });
      assert.equal((await db.doc(`users/${user.uid}/todoListTasks/admin`).get()).get('title'), 'server', 'Admin SDK write');
    }
  });

  for (const [rules, label] of [[rulesText, 'this change'], [beforeRules, 'before this change']]) {
    await group(`offline queue (${label}): the app's wrapper queues writes offline, another device resets 그뚠 data, the browser comes back online`, async () => {
      await useRules(rules);
      globalThis.localStorage = new MemoryStorage();
      const guard = await loadModule('src/app/propig/_lib/geuttunWriteGuard.ts', {});
      const wrapper = await loadModule('src/lib/geuttunFirestore.ts', { '@firebase/firestore': client, '@/app/propig/_lib/geuttunWriteGuard': guard });
      const user = await createUser('gen-offline');
      const token = await signIn(user);
      const uid = user.uid;
      const store = clientDb(uid);
      guard.enablePageFence();
      guard.pinPage(uid);
      // Online before the reset: written with generation 0.
      await wrapper.setDoc(client.doc(store, 'users', uid, 'todoListTasks', 'kept'), { title: 'before' });
      await wrapper.setDoc(client.doc(store, 'users', uid, 'propigCalculator', 'workspace'), { expression: '1+1' });
      assert.equal((await db.doc(`users/${uid}/todoListTasks/kept`).get()).get('geuttunGen'), 0);
      // Offline: the SDK queues these (memory cache, the page stays open).
      await client.disableNetwork(store);
      const queued = {
        'setDoc stickyNotes': wrapper.setDoc(client.doc(store, 'users', uid, 'stickyNotes', 'offline'), { content: 'typed offline before the reset' }),
        'addDoc todoListTasks': wrapper.addDoc(client.collection(store, 'users', uid, 'todoListTasks'), { title: 'added offline' }),
        'updateDoc calculator (fixed id)': wrapper.updateDoc(client.doc(store, 'users', uid, 'propigCalculator', 'workspace'), { expression: 'offline' }),
        'merge setDoc theme': wrapper.setDoc(client.doc(store, 'users', uid, 'geuttunSettings', 'theme'), { theme: 'paper', updatedAt: client.serverTimestamp() }),
        'tag colours': wrapper.setDoc(client.doc(store, 'users', uid), { stickyNotesTagColors: { work: 'sun' } }, { merge: true }),
      };
      const settled = Object.fromEntries(Object.entries(queued).map(([key, promise]) => [key, outcome(promise)]));
      // Another device: 그뚠 데이터만 지우기 (the real deletion function), then the calculator is used again there.
      const result = await call(token, { op: 'start', scope: 'geuttun', requestId: randomBytes(16).toString('hex'), confirmation: catalog.DELETION_CONFIRMATION, expectedUid: uid });
      assert.equal(result?.status, 'completed', JSON.stringify(result));
      const resetAt = (await db.doc(`users/${uid}/accountState/geuttunReset`).get()).get('resetAt').toMillis();
      await db.doc(`users/${uid}/propigCalculator/workspace`).set({ expression: 'after the reset', geuttunGen: resetAt, geuttunGenAt: FieldValue.serverTimestamp() });
      // Back online: the SDK sends its queue.
      await client.enableNetwork(store);
      const answers = {};
      for (const [key, promise] of Object.entries(settled)) answers[key] = await promise;
      const server = {
        sticky: (await db.doc(`users/${uid}/stickyNotes/offline`).get()).exists,
        added: (await db.collection(`users/${uid}/todoListTasks`).where('title', '==', 'added offline').get()).size,
        calculator: (await db.doc(`users/${uid}/propigCalculator/workspace`).get()).get('expression'),
        theme: (await db.doc(`users/${uid}/geuttunSettings/theme`).get()).exists,
        tags: (await db.doc(`users/${uid}`).get()).get('stickyNotesTagColors') ?? null,
      };
      if (label === 'this change') {
        assert.deepEqual(answers, Object.fromEntries(Object.keys(queued).map((key) => [key, 'denied'])), 'every queued write is refused');
        assert.deepEqual(server, { sticky: false, added: 0, calculator: 'after the reset', theme: false, tags: null }, 'nothing from before the reset reached the server');
        // A page loaded after the reset (this browser applied it) writes with the new generation.
        guard.resetPageFenceForTests();
        globalThis.localStorage.setItem(`geuttun-reset-seen:v1:${encodeURIComponent(uid)}`, String(resetAt));
        guard.enablePageFence();
        guard.pinPage(uid);
        await wrapper.setDoc(client.doc(store, 'users', uid, 'stickyNotes', 'after'), { content: 'new' });
        await wrapper.updateDoc(client.doc(store, 'users', uid, 'propigCalculator', 'workspace'), { expression: 'new page' });
        assert.equal((await db.doc(`users/${uid}/stickyNotes/after`).get()).get('geuttunGen'), resetAt);
        assert.equal((await db.doc(`users/${uid}/propigCalculator/workspace`).get()).get('expression'), 'new page');
      } else {
        // Before this change the queue replays: deleted data comes back and the other device's calculator is overwritten.
        assert.equal(answers['setDoc stickyNotes'], 'ok');
        assert.equal(server.sticky, true, 'the memo typed before the reset came back');
        assert.equal(server.calculator, 'offline', 'the newer calculator was overwritten');
      }
    });
  }

  await group('device removal (src/lib/geuttunDevices.ts through the app\'s wrapper): transactions that remove only the registration they read; an admin removes another account\'s device; a stale page removes nothing', async () => {
    await useRules(rulesText);
    globalThis.localStorage = new MemoryStorage();
    const guard = await loadModule('src/app/propig/_lib/geuttunWriteGuard.ts', {});
    const wrapper = await loadModule('src/lib/geuttunFirestore.ts', { '@firebase/firestore': client, '@/app/propig/_lib/geuttunWriteGuard': guard });
    const devices = await loadModule('src/lib/geuttunDevices.ts', { 'firebase/firestore': wrapper, './geuttunTheme': { readGeuttunThemeChoice: () => null } });
    const user = await createUser('gen-device');
    const uid = user.uid;
    const deviceId = 'a'.repeat(32);
    const devicePath = `users/${uid}/devices/${deviceId}`;
    const register = async (createdAt) => {
      await db.doc(devicePath).set({ kind: 'android', createdAt: Timestamp.fromMillis(createdAt), lastSeenAt: Timestamp.now() });
      await db.doc(`${devicePath}/widgets/android-1`).set({ version: 1, schemaVersion: 1 });
      await db.doc(`${devicePath}/displays/display-0001`).set({ x: 0 });
    };
    guard.enablePageFence();
    guard.pinPage(uid);
    const owner = clientDb(uid);
    await register(R0);
    await devices.removeDevice(owner, uid, deviceId);
    assert.equal((await db.doc(devicePath).get()).exists, false, 'the owner removed the device');
    assert.equal((await db.collection(`${devicePath}/widgets`).get()).size, 0, 'and its widget copies');
    // The device registers again between the removal's reads and its commit: the newer entry stays.
    await register(R0 + 1);
    const realGet = client.getDocFromServer;
    let raced = false;
    const racing = { ...wrapper, getDocFromServer: async (ref) => { const snapshot = await realGet(ref); if (!raced) { raced = true; await register(R0 + 2); } return snapshot; } };
    const racingDevices = await loadModule('src/lib/geuttunDevices.ts', { 'firebase/firestore': racing, './geuttunTheme': { readGeuttunThemeChoice: () => null } });
    await assert.rejects(racingDevices.removeDevice(owner, uid, deviceId), (error) => error.name === 'DeviceRegistrationChanged');
    assert.equal((await db.doc(devicePath).get()).get('createdAt').toMillis(), R0 + 2, 'the newer registration stays');
    assert.equal((await db.collection(`${devicePath}/widgets`).get()).size, 1, 'with its widget copy');
    // The widget list is read from the old registration and the device registers again right after (the new
    // registration has a copy with the same ID): the new registration and its copy stay.
    await register(R0 + 3);
    const realList = client.getDocsFromServer;
    let listed = false;
    const listRacing = { ...wrapper, getDocsFromServer: async (ref) => { const snapshot = await realList(ref); if (!listed && ref.path.endsWith('/widgets')) { listed = true; await register(R0 + 4); } return snapshot; } };
    const listRacingDevices = await loadModule('src/lib/geuttunDevices.ts', { 'firebase/firestore': listRacing, './geuttunTheme': { readGeuttunThemeChoice: () => null } });
    await assert.rejects(listRacingDevices.removeDevice(owner, uid, deviceId), (error) => error.name === 'DeviceRegistrationChanged');
    assert.equal((await db.doc(devicePath).get()).get('createdAt').toMillis(), R0 + 4, 'the registration made after the list read stays');
    assert.equal((await db.doc(`${devicePath}/widgets/android-1`).get()).exists, true, 'with its copy of the same ID');
    // The device screen showed an older registration: nothing is removed.
    await assert.rejects(devices.removeDevice(owner, uid, deviceId, new Date(R0 + 3)), (error) => error.name === 'DeviceRegistrationChanged');
    assert.equal((await db.doc(devicePath).get()).exists, true, 'a registration the user did not see stays');
    // An admin (who cannot read the account's reset marker) removes it.
    const admin = (() => {
      const clientApp = initializeClientApp({ projectId: project, apiKey: 'demo-key', appId: 'demo-app' }, randomUUID());
      const store = client.getFirestore(clientApp, 'pppp');
      client.connectFirestoreEmulator(store, '127.0.0.1', firestorePort, { mockUserToken: { sub: 'gen-admin-' + randomUUID(), admin: true, role: 'admin' } });
      clients.push(clientApp);
      return store;
    })();
    await setMarker(uid, R0 + 50);
    await devices.removeDevice(admin, uid, deviceId);
    assert.equal((await db.doc(devicePath).get()).exists, false, 'the admin removed the device');
    // A page loaded before that reset (pinned at no reset): the marker read in the transaction refuses the removal.
    await register(R0 + 60);
    await assert.rejects(devices.removeDevice(owner, uid, deviceId), (error) => error.name === 'GeuttunResetPending');
    assert.equal((await db.doc(devicePath).get()).exists, true, 'a stale page removed nothing');
  });
} finally {
  await useRules(rulesText).catch((error) => console.log('rules restore failed: ' + error.message));
  await Promise.all(clients.map((one) => deleteApp(one).catch(() => undefined)));
}

const failed = results.filter((one) => !one.ok);
console.log(`\n${failed.length ? 'FAIL' : 'PASS'} ${results.length - failed.length}/${results.length} 그뚠 reset generation groups on the emulators (${project}, pppp)`);
if (failed.length) process.exitCode = 1;
