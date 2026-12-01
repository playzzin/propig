// Firestore rules and Functions logic for 그뚠앱 widget refresh push (stage 3-B).
// Run against an isolated Firestore emulator only (no production data, no real FCM):
//   FIRESTORE_EMULATOR_HOST=127.0.0.1:8193 node scripts/verify-geuttun-widget-push-emulator.mjs
// FCM is replaced by a recording sender; functions/node_modules must be installed.
import assert from 'node:assert/strict';
import { randomUUID } from 'node:crypto';
import { readFile } from 'node:fs/promises';
import { createRequire } from 'node:module';
import path from 'node:path';
import { deleteApp, initializeApp } from 'firebase/app';
import * as firestore from 'firebase/firestore';
import ts from 'typescript';

const emulator = '127.0.0.1:8193';
assert.equal(process.env.FIRESTORE_EMULATOR_HOST, emulator, 'An isolated localhost:8193 emulator is required');

const projectId = 'demo-propig-push';
const databaseId = 'pppp';
const root = process.cwd();
const functionsRequire = createRequire(path.join(root, 'functions/package.json'));
const admin = functionsRequire('firebase-admin/app');
const { getFirestore, Timestamp } = functionsRequire('firebase-admin/firestore');

async function loadPushModule() {
  const source = await readFile(path.join(root, 'functions/src/geuttunWidgetPush.ts'), 'utf8');
  const { outputText } = ts.transpileModule(source, {
    compilerOptions: { module: ts.ModuleKind.CommonJS, target: ts.ScriptTarget.ES2022 },
  });
  const exports = {};
  new Function('require', 'exports', outputText)((name) => { throw new Error('Unexpected runtime import ' + name); }, exports);
  return exports;
}

const push = await loadPushModule();
const adminApp = admin.initializeApp({ projectId }, 'push-admin-' + randomUUID());
const db = getFirestore(adminApp, databaseId);
firestore.setLogLevel('silent');
const { doc, setDoc, getDoc, getDocs, collection, deleteDoc, serverTimestamp } = firestore;

const clients = [];
function client(sub, claims = {}) {
  const app = initializeApp({ projectId, apiKey: 'demo-key', appId: 'demo-app' }, randomUUID());
  const store = firestore.getFirestore(app, databaseId);
  firestore.connectFirestoreEmulator(store, '127.0.0.1', 8193, { mockUserToken: { sub, ...claims } });
  clients.push(app);
  return store;
}
async function denied(promise, label) {
  await assert.rejects(promise, (error) => error?.code === 'permission-denied', label);
}

const hexId = () => randomUUID().replaceAll('-', '');
const token = (suffix = '') => 'fcm-' + randomUUID() + ':APA91b' + 'x'.repeat(120) + suffix;
const target = (overrides = {}) => ({ platform: 'android', token: token(), appVersion: '1.5.0', updatedAt: serverTimestamp(), ...overrides });

try {
  // --- Rules ---------------------------------------------------------------
  const owner = 'push-owner-' + randomUUID();
  const other = 'push-other-' + randomUUID();
  const operator = 'push-admin-' + randomUUID();
  const mine = client(owner);
  const theirs = client(other);
  const ops = client(operator, { admin: true, role: 'admin' });
  const deviceId = hexId();
  const ref = (store, uid = owner, id = deviceId) => doc(store, 'users', uid, 'pushTargets', id);

  await setDoc(ref(mine), target());
  assert.equal((await getDoc(ref(mine))).data().platform, 'android');
  await setDoc(ref(mine), target({ appVersion: '1.5.1' }));
  assert.equal((await getDocs(collection(mine, 'users', owner, 'pushTargets'))).size, 1);

  await denied(getDoc(ref(theirs)), 'another account cannot read');
  await denied(setDoc(ref(theirs), target()), 'another account cannot overwrite');
  await denied(setDoc(ref(theirs, owner, hexId()), target()), 'another account cannot create');
  await denied(deleteDoc(ref(theirs)), 'another account cannot delete');
  await denied(getDoc(ref(ops)), 'admin cannot read tokens');
  await denied(getDocs(collection(ops, 'users', owner, 'pushTargets')), 'admin cannot list tokens');
  await denied(setDoc(ref(ops), target()), 'admin cannot write tokens');
  await denied(deleteDoc(ref(ops)), 'admin cannot delete tokens');

  await denied(setDoc(ref(mine, owner, hexId()), target({ title: '할 일 제목' })), 'extra field rejected');
  await denied(setDoc(ref(mine, owner, hexId()), { platform: 'android', token: token(), updatedAt: serverTimestamp() }), 'missing appVersion');
  await denied(setDoc(ref(mine, owner, hexId()), target({ platform: 'ios' })), 'platform must be android');
  await denied(setDoc(ref(mine, owner, hexId()), target({ token: 'short' })), 'token too short');
  await denied(setDoc(ref(mine, owner, hexId()), target({ token: 'https://evil.example/' + 'x'.repeat(40) })), 'token format');
  await denied(setDoc(ref(mine, owner, hexId()), target({ appVersion: 'C:/app' })), 'appVersion format');
  await denied(setDoc(ref(mine, owner, hexId()), target({ updatedAt: firestore.Timestamp.fromMillis(1) })), 'updatedAt must be server time');
  await denied(setDoc(ref(mine, owner, 'NOT-A-DEVICE-ID'), target()), 'deviceId format');
  await denied(getDoc(doc(mine, 'geuttunWidgetPushQueue', owner)), 'queue is server only');
  await denied(getDoc(doc(ops, 'geuttunWidgetPushQueue', owner)), 'queue is server only for admins too');
  await denied(setDoc(doc(ops, 'geuttunWidgetPushQueue', owner), { dueAt: 0 }), 'admin cannot write the queue');
  await deleteDoc(ref(mine));
  assert.equal((await getDoc(ref(mine))).exists(), false, 'owner can delete on logout');
  console.log('PASS rules: owner read/write/delete, other account denied, admin read/list/write/delete denied, forbidden fields and formats denied, queue server-only');

  // --- Scopes --------------------------------------------------------------
  assert.deepEqual(push.scopesForChange('habit', undefined, { days: {} }), ['habit', 'summary']);
  assert.deepEqual(push.scopesForChange('todo', { title: 'a' }, undefined), ['todo', 'summary']);
  assert.deepEqual(push.scopesForChange('memo', { isPinned: false }, { isPinned: false, content: 'x' }), []);
  assert.deepEqual(push.scopesForChange('memo', { isPinned: true }, { isPinned: false }), ['memo']);
  assert.deepEqual(push.scopesForChange('memo', undefined, { isPinned: true }), ['memo']);
  assert.deepEqual(push.scopesForChange('market', undefined, {}), ['market']);
  assert.deepEqual(push.scopesForChange('weather', {}, {}), ['weather']);
  assert.deepEqual(push.scopesForChange('todo', undefined, undefined), []);
  assert.equal(push.encodeScopes(['weather', 'todo', 'summary', 'todo', 'bogus']), 'todo,summary,weather');
  console.log('PASS scopes: habit/todo add summary, only pinned memos push, canonical order and de-duplication');

  // --- Coalescing, delivery, dead-token cleanup ----------------------------
  const uid = 'push-user-' + randomUUID();
  const sent = [];
  let failNext = new Map(); // token -> error code
  const sender = {
    async sendEach(messages) {
      sent.push(...messages);
      return { responses: messages.map(m => failNext.has(m.token)
        ? { success: false, error: { code: failNext.get(m.token) } }
        : { success: true, messageId: 'm-' + randomUUID() }) };
    },
  };
  const live = token('live'), dead = token('dead'), flaky = token('flaky'), rotated = token('rotated');
  const targetDoc = (id) => db.doc(`users/${uid}/pushTargets/${id}`);
  const ids = { live: hexId(), dead: hexId(), flaky: hexId(), rotated: hexId() };
  const at = (n) => Timestamp.fromMillis(1_800_000_000_000 + n);
  await targetDoc(ids.live).set({ platform: 'android', token: live, appVersion: '1.5.0', updatedAt: at(1) });
  await targetDoc(ids.dead).set({ platform: 'android', token: dead, appVersion: '1.5.0', updatedAt: at(2) });
  await targetDoc(ids.flaky).set({ platform: 'android', token: flaky, appVersion: '1.5.0', updatedAt: at(3) });
  await targetDoc(ids.rotated).set({ platform: 'android', token: rotated, appVersion: '1.5.0', updatedAt: at(4) });

  const t0 = 1_900_000_000_000;
  const memo = { content: '비밀 메모 본문 개인정보', isPinned: true };
  const todo = { title: '병원 예약 할 일 제목' };
  failNext = new Map([[dead, 'messaging/registration-token-not-registered'], [flaky, 'messaging/internal-error']]);

  // First change after a quiet window sends at once.
  assert.equal(await push.handleWidgetSourceWrite(db, sender, 'todo', uid, undefined, todo, t0), 'sent');
  assert.equal(sent.length, 4, 'one message per target');
  assert.deepEqual(new Set(sent.map(m => m.data.scopes)), new Set(['todo,summary']));
  assert.equal((await targetDoc(ids.dead).get()).exists, false, 'unregistered token removed');
  assert.equal((await targetDoc(ids.flaky).get()).exists, true, 'transient failure keeps the token');
  assert.equal((await targetDoc(ids.live).get()).exists, true);

  // A burst inside the window is merged, not sent.
  sent.length = 0;
  failNext = new Map();
  assert.equal(await push.handleWidgetSourceWrite(db, sender, 'memo', uid, undefined, memo, t0 + 1_000), 'queued');
  assert.equal(await push.handleWidgetSourceWrite(db, sender, 'habit', uid, {}, { streak: 3 }, t0 + 2_000), 'queued');
  assert.equal(await push.handleWidgetSourceWrite(db, sender, 'todo', uid, todo, undefined, t0 + 3_000), 'queued');
  assert.equal(await push.handleWidgetSourceWrite(db, sender, 'memo', uid, { isPinned: false }, { isPinned: false }, t0 + 4_000), 'ignored');
  await Promise.all(Array.from({ length: 8 }, (_, i) => push.handleWidgetSourceWrite(db, sender, 'weather', uid, {}, { region: '서울' }, t0 + 5_000 + i)));
  assert.equal(sent.length, 0, 'nothing sent inside the window');
  const queued = (await db.doc(`geuttunWidgetPushQueue/${uid}`).get()).data();
  assert.equal(queued.dueAt, t0 + push.WIDGET_PUSH_WINDOW_MS);
  assert.deepEqual(queued.pendingScopes, ['todo', 'habit', 'memo', 'summary', 'weather']);

  // Not due yet: the sweep leaves it alone.
  const deliver = (now) => (u, scopes) => push.deliverWidgetRefresh(db, sender, u, scopes, now);
  assert.equal((await push.flushDueWidgetRefreshes(db, t0 + 29_000, deliver(t0 + 29_000))).claimed, 0);
  assert.equal(sent.length, 0);

  // Rotated token: the app rewrites the target between read and failure; it must survive.
  const rotatingSender = {
    async sendEach(messages) {
      await targetDoc(ids.rotated).set({ platform: 'android', token: token('fresh'), appVersion: '1.5.1', updatedAt: at(9) });
      return sender.sendEach(messages).then(result => ({
        responses: result.responses.map((r, i) => messages[i].token === rotated
          ? { success: false, error: { code: 'messaging/registration-token-not-registered' } } : r),
      }));
    },
  };
  // Concurrent sweeps claim the entry once.
  const sweeps = await Promise.all([
    push.flushDueWidgetRefreshes(db, t0 + 31_000, (u, s) => push.deliverWidgetRefresh(db, rotatingSender, u, s, t0 + 31_000)),
    push.flushDueWidgetRefreshes(db, t0 + 31_000, (u, s) => push.deliverWidgetRefresh(db, rotatingSender, u, s, t0 + 31_000)),
  ]);
  assert.equal(sweeps.reduce((sum, r) => sum + r.claimed, 0), 1, 'one sweep claims the burst');
  assert.equal(sent.length, 3, 'one merged push per remaining target');
  for (const message of sent) {
    assert.deepEqual(Object.keys(message.data).sort(), ['at', 'kind', 'scopes']);
    assert.equal(message.data.kind, 'geuttun-widget-refresh');
    assert.equal(message.data.scopes, 'todo,habit,memo,summary,weather');
    assert.equal(message.data.at, String(t0 + 31_000));
    assert.equal('notification' in message, false, 'data-only');
    assert.equal(message.android.priority, 'normal');
  }
  assert.equal((await targetDoc(ids.rotated).get()).exists, true, 'rewritten target is not deleted');
  const serialized = JSON.stringify(sent);
  for (const secret of ['비밀', '병원', '서울', 'content', 'title', uid]) assert.equal(serialized.includes(secret), false, 'no user content: ' + secret);
  const after = (await db.doc(`geuttunWidgetPushQueue/${uid}`).get()).data();
  assert.equal(after.lastSentAt, t0 + 31_000);
  assert.deepEqual(after.pendingScopes, []);
  assert.equal('dueAt' in after, false);

  // A change after the window sends at once again; a user with no targets is a no-op.
  sent.length = 0;
  assert.equal(await push.handleWidgetSourceWrite(db, sender, 'market', uid, undefined, { instrument: {} }, t0 + 70_000), 'sent');
  assert.deepEqual(sent.map(m => m.data.scopes), ['market', 'market', 'market']);
  sent.length = 0;
  assert.equal(await push.handleWidgetSourceWrite(db, sender, 'todo', 'push-none-' + randomUUID(), undefined, todo, t0), 'sent');
  assert.equal(sent.length, 0);

  // Non-android or malformed targets are skipped; more than the cap are not all messaged.
  const many = 'push-many-' + randomUUID();
  await db.doc(`users/${many}/pushTargets/${hexId()}`).set({ platform: 'ios', token: token(), appVersion: '1', updatedAt: at(1) });
  for (let i = 0; i < push.WIDGET_PUSH_MAX_TARGETS + 3; i++) {
    await db.doc(`users/${many}/pushTargets/${hexId()}`).set({ platform: 'android', token: token(String(i)), appVersion: '1', updatedAt: at(10 + i) });
  }
  const capped = await push.deliverWidgetRefresh(db, sender, many, ['todo'], t0);
  assert.equal(capped.sent, push.WIDGET_PUSH_MAX_TARGETS, 'newest targets up to the cap, ios skipped');
  assert.equal(sent.some(m => m.data.scopes !== 'todo'), false);
  console.log('PASS triggers: leading-edge send, 30s burst merged into one push, concurrent sweep claims once, scopes merged, unregistered token removed, rotated/transient tokens kept, data-only message without user content, target cap');
} finally {
  await Promise.all(clients.map(app => deleteApp(app)));
  await admin.deleteApp(adminApp);
}
