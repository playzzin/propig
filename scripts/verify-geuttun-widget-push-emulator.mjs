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

  const fixed = (n) => () => n;
  const queueDoc = (u) => db.doc(`geuttunWidgetPushQueue/${u}`);

  // First change after a quiet window sends at once. The flaky device fails transiently,
  // so the scopes are re-queued for one retry after the window.
  assert.equal(await push.handleWidgetSourceWrite(db, sender, 'todo', uid, undefined, todo, fixed(t0)), 'retry');
  assert.equal(sent.length, 4, 'one message per target');
  assert.deepEqual(new Set(sent.map(m => m.data.scopes)), new Set(['todo,summary']));
  assert.equal((await targetDoc(ids.dead).get()).exists, false, 'unregistered token removed');
  assert.equal((await targetDoc(ids.flaky).get()).exists, true, 'transient failure keeps the token');
  assert.equal((await targetDoc(ids.live).get()).exists, true);
  let state = (await queueDoc(uid).get()).data();
  assert.deepEqual([state.pendingScopes, state.dueAt, state.attempts], [['todo', 'summary'], t0 + 30_000, 1], 'device-level transient error re-queues');

  // A burst inside the window is merged with the retry, not sent.
  sent.length = 0;
  failNext = new Map();
  assert.equal(await push.handleWidgetSourceWrite(db, sender, 'memo', uid, undefined, memo, fixed(t0 + 1_000)), 'queued');
  assert.equal(await push.handleWidgetSourceWrite(db, sender, 'habit', uid, {}, { streak: 3 }, fixed(t0 + 2_000)), 'queued');
  assert.equal(await push.handleWidgetSourceWrite(db, sender, 'todo', uid, todo, undefined, fixed(t0 + 3_000)), 'queued');
  assert.equal(await push.handleWidgetSourceWrite(db, sender, 'memo', uid, { isPinned: false }, { isPinned: false }, fixed(t0 + 4_000)), 'ignored');
  await Promise.all(Array.from({ length: 8 }, (_, i) => push.handleWidgetSourceWrite(db, sender, 'weather', uid, {}, { region: '서울' }, fixed(t0 + 5_000 + i))));
  assert.equal(sent.length, 0, 'nothing sent inside the window');
  const queued = (await queueDoc(uid).get()).data();
  assert.equal(queued.dueAt, t0 + push.WIDGET_PUSH_WINDOW_MS);
  assert.deepEqual(queued.pendingScopes, ['todo', 'habit', 'memo', 'summary', 'weather']);

  // Not due yet: the sweep leaves it alone.
  assert.equal((await push.flushDueWidgetRefreshes(db, fixed(t0 + 29_000), sender)).claimed, 0);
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
    push.flushDueWidgetRefreshes(db, fixed(t0 + 31_000), rotatingSender),
    push.flushDueWidgetRefreshes(db, fixed(t0 + 31_000), rotatingSender),
  ]);
  assert.equal(sweeps.reduce((sum, r) => sum + r.claimed, 0), 1, 'one sweep claims the burst');
  assert.equal(sweeps.reduce((sum, r) => sum + r.sent, 0), 1);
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
  const after = (await queueDoc(uid).get()).data();
  assert.equal(after.lastSentAt, t0 + 31_000);
  assert.deepEqual(after.pendingScopes, []);
  assert.equal(after.attempts, 0);
  assert.equal('dueAt' in after, false);

  // A change after the window sends at once again; a user with no targets is a no-op.
  sent.length = 0;
  assert.equal(await push.handleWidgetSourceWrite(db, sender, 'market', uid, undefined, { instrument: {} }, fixed(t0 + 70_000)), 'sent');
  assert.deepEqual(sent.map(m => m.data.scopes), ['market', 'market', 'market']);
  sent.length = 0;
  assert.equal(await push.handleWidgetSourceWrite(db, sender, 'todo', 'push-none-' + randomUUID(), undefined, todo, fixed(t0)), 'sent');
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

  // --- Retries and sweep timing -------------------------------------------
  const okSent = [];
  const ok = { async sendEach(messages) { okSent.push(...messages); return { responses: messages.map(() => ({ success: true })) }; } };
  let throws = 0;
  const broken = { async sendEach() { throws++; throw Object.assign(new Error('unavailable'), { code: 'messaging/server-unavailable' }); } };
  const withTarget = async (prefix) => {
    const u = prefix + '-' + randomUUID();
    await db.doc(`users/${u}/pushTargets/${hexId()}`).set({ platform: 'android', token: token(prefix), appVersion: '1.5.0', updatedAt: at(1) });
    return u;
  };
  const T = 2_000_000_000_000;

  // Immediate send throws: the change is re-queued and the next sweep delivers it.
  const immediate = await withTarget('push-immediate');
  assert.equal(await push.handleWidgetSourceWrite(db, broken, 'todo', immediate, undefined, todo, fixed(T)), 'retry');
  state = (await queueDoc(immediate).get()).data();
  assert.deepEqual([state.pendingScopes, state.dueAt, state.attempts], [['todo', 'summary'], T + 30_000, 1]);
  let sweep = await push.flushDueWidgetRefreshes(db, fixed(T + 30_000), ok);
  assert.deepEqual([sweep.claimed, sweep.sent], [1, 1], 'next sweep processes the failed immediate send');
  assert.deepEqual(okSent.map(m => m.data.scopes), ['todo,summary']);

  // Scheduled send throws: the merged scopes go back to the queue with backoff.
  okSent.length = 0;
  const scheduled = await withTarget('push-scheduled');
  await push.handleWidgetSourceWrite(db, ok, 'memo', scheduled, undefined, { isPinned: true }, fixed(T));
  await push.handleWidgetSourceWrite(db, ok, 'weather', scheduled, {}, {}, fixed(T + 5_000));
  okSent.length = 0;
  sweep = await push.flushDueWidgetRefreshes(db, fixed(T + 30_000), broken);
  assert.deepEqual([sweep.claimed, sweep.retried], [1, 1]);
  state = (await queueDoc(scheduled).get()).data();
  assert.deepEqual([state.pendingScopes, state.dueAt, state.attempts], [['weather'], T + 60_000, 1], 'first retry waits 30s');
  // A change during the backoff joins the retry and keeps its due time.
  assert.equal(await push.handleWidgetSourceWrite(db, ok, 'market', scheduled, undefined, {}, fixed(T + 40_000)), 'queued');
  sweep = await push.flushDueWidgetRefreshes(db, fixed(T + 59_000), ok);
  assert.equal(sweep.claimed, 0, 'backoff is respected');
  sweep = await push.flushDueWidgetRefreshes(db, fixed(T + 60_000), ok);
  assert.deepEqual([sweep.claimed, sweep.sent], [1, 1], 'next sweep processes the failed scheduled send');
  assert.deepEqual(okSent.map(m => m.data.scopes), ['weather,market']);
  assert.equal((await queueDoc(scheduled).get()).data().attempts, 0);

  // Retry cap: an always-failing send is tried 1 + 3 times (30s, 60s, 120s), then dropped.
  throws = 0;
  const capUser = await withTarget('push-cap');
  assert.equal(await push.handleWidgetSourceWrite(db, broken, 'habit', capUser, {}, {}, fixed(T)), 'retry');
  const dueTimes = [];
  for (const clock of [T + 30_000, T + 90_000, T + 210_000]) {
    dueTimes.push((await queueDoc(capUser).get()).data().dueAt);
    sweep = await push.flushDueWidgetRefreshes(db, fixed(clock), broken);
    assert.equal(sweep.claimed, 1);
  }
  assert.deepEqual(dueTimes, [T + 30_000, T + 90_000, T + 210_000], 'exponential backoff');
  assert.equal(sweep.dropped, 1, 'dropped after the last retry');
  assert.equal(throws, 4);
  state = (await queueDoc(capUser).get()).data();
  assert.equal('dueAt' in state, false);
  assert.equal((await push.flushDueWidgetRefreshes(db, fixed(T + 10_000_000), broken)).claimed, 0, 'no further retries');
  assert.equal(throws, 4);

  // Device-level transient errors use the same cap.
  const flakyOnly = { async sendEach(messages) { return { responses: messages.map(() => ({ success: false, error: { code: 'messaging/internal-error' } })) }; } };
  const flakyUser = await withTarget('push-flaky');
  assert.equal(await push.handleWidgetSourceWrite(db, flakyOnly, 'todo', flakyUser, undefined, {}, fixed(T)), 'retry');
  const outcomes = [];
  for (const clock of [T + 30_000, T + 90_000, T + 210_000]) {
    const r = await push.flushDueWidgetRefreshes(db, fixed(clock), flakyOnly);
    outcomes.push(r.retried ? 'retry' : r.dropped ? 'dropped' : 'none');
  }
  assert.deepEqual(outcomes, ['retry', 'retry', 'dropped']);
  assert.equal((await db.collection(`users/${flakyUser}/pushTargets`).get()).size, 1, 'transient errors never delete the token');

  // Slow sweep: the first user's send takes 45s. The second user is stamped when it is
  // actually sent, so a change 1ms later waits a full window instead of sending at once.
  const T2 = 2_100_000_000_000;
  let now = T2;
  const clock = () => now;
  const slowUser = await withTarget('push-slow');
  const nextUser = await withTarget('push-next');
  const slowToken = (await db.collection(`users/${slowUser}/pushTargets`).get()).docs[0].get('token');
  await queueDoc(slowUser).set({ lastSentAt: T2 - 60_000, pendingScopes: ['todo'], dueAt: T2 - 2, attempts: 0 });
  await queueDoc(nextUser).set({ lastSentAt: T2 - 60_000, pendingScopes: ['habit'], dueAt: T2 - 1, attempts: 0 });
  okSent.length = 0;
  const slow = { async sendEach(messages) {
    if (messages.some(m => m.token === slowToken)) now += 45_000;
    return ok.sendEach(messages);
  } };
  sweep = await push.flushDueWidgetRefreshes(db, clock, slow);
  assert.deepEqual([sweep.claimed, sweep.sent], [2, 2]);
  assert.equal((await queueDoc(nextUser).get()).data().lastSentAt, T2 + 45_000, 'stamped at its real send time');
  assert.equal(okSent.find(m => m.data.scopes === 'habit').data.at, String(T2 + 45_000));
  now = T2 + 45_001;
  okSent.length = 0;
  assert.equal(await push.handleWidgetSourceWrite(db, ok, 'todo', nextUser, undefined, {}, clock), 'queued', '30s spacing kept');
  assert.equal(okSent.length, 0);
  assert.equal((await queueDoc(nextUser).get()).data().dueAt, T2 + 75_000);
  console.log('PASS retries: immediate throw, scheduled throw, device-level transient error re-queued and processed by the next sweep; 30s/60s/120s backoff then dropped; 45s slow sweep keeps 30s spacing per user');

  // --- Stage 4: `settings` push to the requested Android device only ------------------
  const T3 = 2_200_000_000_000;
  const settingsUser = 'push-settings-' + randomUUID();
  const phone = hexId(), tablet = hexId(), pc = hexId(), silent = hexId();
  const phoneToken = token('phone'), tabletToken = token('tablet');
  const deviceDoc = (id, kind) => db.doc(`users/${settingsUser}/devices/${id}`).set({ kind, schemaVersion: 1 });
  await Promise.all([deviceDoc(phone, 'android'), deviceDoc(tablet, 'android'), deviceDoc(pc, 'windows'), deviceDoc(silent, 'android')]);
  await db.doc(`users/${settingsUser}/pushTargets/${phone}`).set({ platform: 'android', token: phoneToken, appVersion: '1.3.0', updatedAt: at(1) });
  await db.doc(`users/${settingsUser}/pushTargets/${tablet}`).set({ platform: 'android', token: tabletToken, appVersion: '1.3.0', updatedAt: at(2) });
  const pending = { schemaVersion: 2, target: 'widget', widgetId: 'android-7', baseVersion: 3, changes: { opacity: 80, items: ['date'] }, status: 'pending', requestedAt: at(5) };
  const settingsPush = (deviceId, before, after, clockFn, s = ok) => push.handleChangeRequestWrite(db, s, settingsUser, deviceId, before, after, clockFn);

  okSent.length = 0;
  assert.equal(await settingsPush(phone, undefined, pending, fixed(T3)), 'sent', 'a new pending request pushes at once');
  assert.deepEqual(okSent.map(m => [m.token, m.data.scopes]), [[phoneToken, 'settings']], 'only the requested device, only settings');
  assert.deepEqual(Object.keys(okSent[0].data).sort(), ['at', 'kind', 'scopes']);
  assert.equal('notification' in okSent[0], false);
  for (const secret of ['android-7', 'opacity', 'date', settingsUser, phone]) assert.equal(JSON.stringify(okSent).includes(secret), false, 'no request content: ' + secret);

  // Transitions that do not newly wait for the device do not push; Windows devices never do.
  okSent.length = 0;
  for (const [label, before, after] of [
    ['applying', pending, { ...pending, status: 'applying' }],
    ['applied', { ...pending, status: 'applying' }, { ...pending, status: 'applied', appliedVersion: 4 }],
    ['replaced', pending, { ...pending, status: 'replaced', replacedBy: 'next' }],
    ['rejected', pending, { ...pending, status: 'rejected', reason: 'invalid' }],
    ['deleted', pending, undefined],
    ['pending edit', pending, { ...pending, baseVersion: 4 }],
  ]) assert.equal(await settingsPush(phone, before, after, fixed(T3 + 60_000)), 'ignored', label);
  assert.equal(await settingsPush(pc, undefined, pending, fixed(T3 + 60_000)), 'ignored', 'windows device polls instead');
  assert.equal(await push.handleChangeRequestWrite(db, ok, settingsUser, 'not-a-device', undefined, pending, fixed(T3 + 60_000)), 'ignored');
  assert.equal(okSent.length, 0);

  // Inside the window a data change and a settings request merge: the data scope reaches every
  // device, `settings` only the requested one.
  assert.equal(await settingsPush(tablet, undefined, pending, fixed(T3 + 5_000)), 'queued');
  assert.equal(await push.handleWidgetSourceWrite(db, ok, 'todo', settingsUser, undefined, todo, fixed(T3 + 6_000)), 'queued');
  state = (await queueDoc(settingsUser).get()).data();
  assert.deepEqual([state.pendingScopes, state.settingsDevices], [['todo', 'summary', 'settings'], [tablet]]);
  // Earlier users' leftover queue entries are due too; look at this user's messages only.
  const mineOnly = () => okSent.filter(m => m.token === phoneToken || m.token === tabletToken);
  await push.flushDueWidgetRefreshes(db, fixed(T3 + 30_000), ok);
  assert.deepEqual(Object.fromEntries(mineOnly().map(m => [m.token, m.data.scopes])), {
    [phoneToken]: 'todo,summary', [tabletToken]: 'todo,summary,settings',
  });
  state = (await queueDoc(settingsUser).get()).data();
  assert.deepEqual([state.pendingScopes, state.settingsDevices], [[], []]);

  // A transient failure keeps the device list for the retry.
  okSent.length = 0;
  const failTablet = { async sendEach(messages) {
    return { responses: messages.map(m => m.token === tabletToken ? { success: false, error: { code: 'messaging/internal-error' } } : { success: true }) };
  } };
  assert.equal(await settingsPush(tablet, undefined, pending, fixed(T3 + 100_000), failTablet), 'retry');
  state = (await queueDoc(settingsUser).get()).data();
  assert.deepEqual([state.pendingScopes, state.settingsDevices, state.attempts], [['settings'], [tablet], 1]);
  await push.flushDueWidgetRefreshes(db, fixed(T3 + 130_000), ok);
  assert.deepEqual(mineOnly().map(m => [m.token, m.data.scopes]), [[tabletToken, 'settings']], 'retry reaches the requested device only');

  // A dead token of the requested device is removed; a device without a target is a no-op.
  okSent.length = 0;
  const deadTablet = { async sendEach(messages) {
    return { responses: messages.map(() => ({ success: false, error: { code: 'messaging/registration-token-not-registered' } })) };
  } };
  assert.equal(await settingsPush(tablet, undefined, pending, fixed(T3 + 200_000), deadTablet), 'sent');
  assert.equal((await db.doc(`users/${settingsUser}/pushTargets/${tablet}`).get()).exists, false, 'unregistered token removed');
  assert.equal((await db.doc(`users/${settingsUser}/pushTargets/${phone}`).get()).exists, true, 'other device untouched');
  assert.equal(await settingsPush(silent, undefined, pending, fixed(T3 + 300_000)), 'sent');
  assert.equal(okSent.length, 0, 'no target, nothing sent');
  assert.deepEqual(push.normalizeSettingsDevices([phone, 'bad', phone, tablet, 7]), [phone, tablet]);
  assert.equal(push.encodeScopes(['settings', 'market', 'todo']), 'todo,market,settings');
  console.log('PASS settings: pending request pushes settings to its Android device only, other transitions and Windows ignored, merged with data scopes in the window, retry keeps the device, dead token removed, no request content');
} finally {
  await Promise.all(clients.map(app => deleteApp(app)));
  await admin.deleteApp(adminApp);
}
