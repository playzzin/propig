#!/usr/bin/env node
// Account deletion on isolated emulators with synthetic users only (no production project, data or secrets).
// Started by scripts/run-account-deletion-emulator.mjs inside `firebase emulators:exec`.
//
// Each group runs on its own users and reports PASS or FAIL; the script exits 1 when any group fails. Groups:
// refusals and account binding, 그뚠-only, orphaned device documents, parallel duplicates, the write lock during a
// deletion (rules and server), claim versus drain for video jobs, late AI results, the whole-account flow (in-flight
// work, a failure in the middle and the rerun, device signals, scope, anonymized records and retention, admin
// authors, the completion record, other users), Auth deleted before the last save (maintenance finishes it), lease
// ownership, the post-deletion sweep over the full list (with a failing job), the retention purge and the rules.
import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import { createHash, randomBytes, randomUUID } from 'node:crypto';
import { createRequire } from 'node:module';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { deleteApp, initializeApp as initializeClientApp } from 'firebase/app';
import * as client from 'firebase/firestore';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const project = process.env.ACCOUNT_DELETION_PROJECT;
const functionsOrigin = process.env.ACCOUNT_DELETION_FUNCTIONS_ORIGIN;
const firestorePort = Number(process.env.ACCOUNT_DELETION_FIRESTORE_PORT);
assert.match(project ?? '', /^demo-/, 'A demo-* emulator project is required');
for (const name of ['FIRESTORE_EMULATOR_HOST', 'FIREBASE_AUTH_EMULATOR_HOST', 'FIREBASE_STORAGE_EMULATOR_HOST']) {
  assert.match(process.env[name] ?? '', /^(127\.0\.0\.1|localhost):\d+$/, `${name} must point at a local emulator`);
}
assert.match(functionsOrigin ?? '', /^http:\/\/127\.0\.0\.1:\d+$/);
// functions/lib modules that use the default Admin app (../firestore) need the emulator project.
process.env.GCLOUD_PROJECT ||= project;

const functionsRequire = createRequire(path.join(root, 'functions/package.json'));
const { initializeApp } = functionsRequire('firebase-admin/app');
const { getFirestore, Timestamp } = functionsRequire('firebase-admin/firestore');
const { getAuth } = functionsRequire('firebase-admin/auth');
const { getStorage } = functionsRequire('firebase-admin/storage');
const engine = functionsRequire(path.join(root, 'functions/lib/accountDeletion.js'));
const catalog = functionsRequire(path.join(root, 'functions/lib/shared/accountDeletionCatalog.js'));
const lockModule = (() => { try { return functionsRequire(path.join(root, 'functions/lib/accountDeletionLock.js')); } catch { return null; } })();

const bucketName = `${project}.appspot.com`;
// The default app: functions/lib modules loaded below (../firestore) use it too.
const app = initializeApp({ projectId: project, storageBucket: bucketName });
const db = getFirestore(app, 'pppp');
const auth = getAuth(app);
const bucket = getStorage(app).bucket(bucketName);
const storage = { bucket: () => bucket };
const DAY = 86_400_000;
const LEDGER = catalog.AI_COST_LEDGER ?? 'aiCostLedger';
const LOCKS = 'accountDeletionLocks';
const results = [];

async function group(label, body) {
  try {
    await body();
    results.push({ label, ok: true });
    console.log('PASS ' + label);
  } catch (error) {
    results.push({ label, ok: false });
    console.log('FAIL ' + label + '\n     ' + String(error?.message ?? error).split('\n').slice(0, 6).join('\n     '));
  }
}

// ---------------------------------------------------------------- helpers
const requestId = () => randomBytes(16).toString('hex');
const uidHash = (uid) => engine.deletionUidHash(uid);
const recordId = (uid, id, scope) => engine.deletionRecordId(uidHash(uid), id, scope);
const tokenUid = (token) => JSON.parse(Buffer.from(token.split('.')[1], 'base64url').toString('utf8')).user_id;
const nowSeconds = () => Math.floor(Date.now() / 1000);
const refreshTokens = new Map();

async function signIn(email, password) {
  const response = await fetch(`http://${process.env.FIREBASE_AUTH_EMULATOR_HOST}/identitytoolkit.googleapis.com/v1/accounts:signInWithPassword?key=demo-key`, {
    method: 'POST', headers: { 'content-type': 'application/json' }, body: JSON.stringify({ email, password, returnSecureToken: true }),
  });
  const body = await response.json();
  assert.equal(response.status, 200, JSON.stringify(body));
  refreshTokens.set(body.idToken, body.refreshToken);
  return body.idToken;
}

/** What 그뚠뎃 does with its stored refresh token (docs/account-deletion-device-contract.md 2.1). */
async function refresh(idToken) {
  const response = await fetch(`http://${process.env.FIREBASE_AUTH_EMULATOR_HOST}/securetoken.googleapis.com/v1/token?key=demo-key`, {
    method: 'POST', headers: { 'content-type': 'application/x-www-form-urlencoded' },
    body: new URLSearchParams({ grant_type: 'refresh_token', refresh_token: refreshTokens.get(idToken) }),
  });
  return { status: response.status, body: await response.json() };
}

/** The confirmation step of the contract: look the account up with the last ID token. */
async function lookup(idToken) {
  const response = await fetch(`http://${process.env.FIREBASE_AUTH_EMULATOR_HOST}/identitytoolkit.googleapis.com/v1/accounts:lookup?key=demo-key`, {
    method: 'POST', headers: { 'content-type': 'application/json' }, body: JSON.stringify({ idToken }),
  });
  return { status: response.status, body: await response.json() };
}

/** The same emulator token with another auth_time (the emulator does not check signatures). */
function withAuthTime(token, authTime) {
  const [header, payload] = token.split('.');
  const claims = JSON.parse(Buffer.from(payload, 'base64url').toString('utf8'));
  claims.auth_time = authTime;
  return [header, Buffer.from(JSON.stringify(claims)).toString('base64url'), ''].join('.');
}

async function call(token, data) {
  const response = await fetch(`${functionsOrigin}/${project}/asia-northeast3/accountDeletion`, {
    method: 'POST',
    headers: { 'content-type': 'application/json', ...(token ? { authorization: `Bearer ${token}` } : {}) },
    body: JSON.stringify({ data }),
  });
  const body = await response.json();
  return { http: response.status, result: body.result, error: body.error };
}

/** The screen sends the uid it confirmed; by default the token's own. */
const start = (token, scope, id, expectedUid = tokenUid(token)) =>
  call(token, { op: 'start', scope, requestId: id, confirmation: catalog.DELETION_CONFIRMATION, expectedUid });
const status = (token, expectedUid = tokenUid(token)) => call(token, { op: 'status', expectedUid });

async function count(query) {
  return (await query.count().get()).data().count;
}
const exists = async (ref) => (await ref.get()).exists;
const fileExists = async (name) => (await bucket.file(name).exists())[0];
const near = (timestamp, expectedMs, label) => {
  assert.ok(timestamp instanceof Timestamp, `${label}: expireAt is a Timestamp`);
  assert.ok(Math.abs(timestamp.toMillis() - expectedMs) < 10 * 60_000, `${label}: expireAt ${timestamp.toDate().toISOString()} near ${new Date(expectedMs).toISOString()}`);
};
const fault = (uid, point) => db.collection(engine.DELETION_TEST_FAULTS).doc(uidHash(uid)).set({ stage: point });
const clearFault = (uid) => db.collection(engine.DELETION_TEST_FAULTS).doc(uidHash(uid)).delete();

async function createUser(label) {
  const email = `${label}-${randomUUID().slice(0, 8)}@example.test`;
  const password = 'Synthetic-' + randomUUID();
  const user = await auth.createUser({ email, password, displayName: `Synthetic ${label}` });
  return { uid: user.uid, email, password };
}

/** 그뚠 data (both scopes remove it) plus data only the whole-account deletion removes. */
async function seed(user) {
  const { uid, email } = user;
  const u = db.collection('users').doc(uid);
  const batch = db.batch();
  batch.set(u, { email, displayName: 'Synthetic', role: 'user' });
  batch.set(u.collection('habitTracker').doc('workspace'), { userId: uid, habits: [] });
  batch.set(u.collection('todoListTasks').doc('t1'), { title: 'synthetic task' });
  batch.set(u.collection('todoListCategories').doc('c1'), { label: 'work' });
  batch.set(u.collection('todoWidgetSync').doc('pc'), { at: 1 });
  batch.set(u.collection('stickyNotes').doc('n1'), { content: 'synthetic memo' });
  batch.set(u.collection('memoNotifications').doc('m1'), { at: 1 });
  batch.set(u.collection('devices').doc('d'.repeat(32)), { name: 'PC' });
  batch.set(u.collection('devices').doc('d'.repeat(32)).collection('widgets').doc('w1'), { kind: 'todo' });
  batch.set(u.collection('devices').doc('d'.repeat(32)).collection('displays').doc('x1'), { width: 1 });
  batch.set(u.collection('devices').doc('d'.repeat(32)).collection('changeRequests').doc('r1'), { status: 'pending' });
  batch.set(u.collection('devices').doc('d'.repeat(32)).collection('changeSlots').doc('s1'), { at: 1 });
  batch.set(u.collection('geuttunPresets').doc('p1'), { name: 'preset' });
  batch.set(u.collection('geuttunPresets').doc('p1').collection('widgets').doc('0'), { kind: 'memo' });
  batch.set(u.collection('geuttunSettings').doc('theme'), { theme: 'calm' });
  batch.set(u.collection('pushTargets').doc('e'.repeat(32)), { token: 'synthetic' });
  batch.set(u.collection('geuttunWidgetReceipts').doc('x'), { at: 1 });
  batch.set(u.collection('pcWidgetSettings').doc('weather'), { station: 'seoul' });
  batch.set(u.collection('pcWidgetDevices').doc('pc1'), { cpu: 1 });
  batch.set(u.collection('bucketListItems').doc('b1'), { title: 'synthetic goal' });
  batch.set(u.collection('bucketListCategories').doc('bc1'), { label: 'travel' });
  batch.set(u.collection('propigStore').doc('marketView'), { watchlist: ['005930'] });
  batch.set(u.collection('propigCalculator').doc('state'), { value: 1 });
  batch.set(u.collection('marketAccount').doc('status'), { connected: true });
  batch.set(db.collection('marketAccountCredentials').doc(uid), { version: 1 });
  batch.set(db.collection('geuttunWidgetPushQueue').doc(uid), { dueAt: 1 });
  batch.set(db.collection('memoReminderJobs').doc(`job-${uid}`), { userId: uid });
  const desktop = db.collection('onboardingInvitations').doc('habitDesktopAuth');
  batch.set(desktop.collection('accounts').doc(createHash('sha256').update(uid).digest('base64url')), { at: 1 });
  batch.set(desktop.collection('grants').doc(`grant-${uid}`), { uid });
  // Not 그뚠 data:
  batch.set(u.collection('storyboards').doc('s1'), { title: 'synthetic storyboard' });
  batch.set(u.collection('preferences').doc('erpHome'), { updatedBy: { uid, email } });
  batch.set(db.collection('bookmarks').doc(`bm-${uid}`), { userId: uid, url: 'https://example.test' });
  batch.set(db.collection('driveItems').doc(`drive-${uid}`), { ownerId: uid });
  batch.set(db.collection('ai_generations').doc(`gen-${uid}`), { userId: uid });
  batch.set(db.collection('activityLogs').doc(`log-${uid}`), {
    action: 'update', actor: { uid, email, role: 'admin', isAdmin: true }, target: { type: 'menu', id: 'sites', path: null, label: null },
    summary: `${email} changed the menu`, metadata: { note: email }, route: `/admin/users/${uid}`,
    userAgent: 'Synthetic Browser', createdAt: Timestamp.now(),
  });
  batch.set(db.collection('aiDailyBudgets').doc(`budget-${uid}`), { uid, date: '2026-12-03', spentUsd: 0.12, reservedUsd: 0 });
  batch.set(db.collection('serverRateLimits').doc(Buffer.from(`account-market-status:${uid}`).toString('base64url')), { uid, count: 1 });
  await batch.commit();
  for (const name of [`users/${uid}/storyboards/s1/images/a.png`, `drive/${uid}/doc.txt`, `ai_generations/${uid}/g.png`, `video_studio/${uid}/p1/clip.mp4`]) {
    await bucket.file(name).save(Buffer.from('synthetic'), { resumable: false });
  }
}

/** Everything [seed] wrote that the 그뚠 scope removes. */
async function geuttunRemaining(uid) {
  const u = db.collection('users').doc(uid);
  let total = 0;
  for (const name of catalog.GEUTTUN_USER_COLLECTIONS) total += await count(u.collection(name));
  // Nested documents outlive a parent delete in Firestore, so check them by path.
  total += (await exists(u.collection('devices').doc('d'.repeat(32)).collection('widgets').doc('w1'))) ? 1 : 0;
  total += (await exists(u.collection('devices').doc('d'.repeat(32)).collection('changeRequests').doc('r1'))) ? 1 : 0;
  total += (await exists(u.collection('geuttunPresets').doc('p1').collection('widgets').doc('0'))) ? 1 : 0;
  total += (await exists(db.collection('marketAccountCredentials').doc(uid))) ? 1 : 0;
  total += (await exists(db.collection('geuttunWidgetPushQueue').doc(uid))) ? 1 : 0;
  total += await count(db.collection('memoReminderJobs').where('userId', '==', uid));
  const desktop = db.collection('onboardingInvitations').doc('habitDesktopAuth');
  total += await count(desktop.collection('grants').where('uid', '==', uid));
  total += (await exists(desktop.collection('accounts').doc(createHash('sha256').update(uid).digest('base64url')))) ? 1 : 0;
  return total;
}

async function snapshotOf(uid) {
  const u = db.collection('users').doc(uid);
  const counts = {};
  for (const name of [...catalog.GEUTTUN_USER_COLLECTIONS, 'storyboards', 'preferences']) counts[name] = await count(u.collection(name));
  counts.user = (await exists(u)) ? 1 : 0;
  counts.bookmarks = await count(db.collection('bookmarks').where('userId', '==', uid));
  counts.drive = await count(db.collection('driveItems').where('ownerId', '==', uid));
  counts.logs = await count(db.collection('activityLogs').where('actor.uid', '==', uid));
  counts.budgets = await count(db.collection('aiDailyBudgets').where('uid', '==', uid));
  counts.files = (await bucket.getFiles({ prefix: `users/${uid}/` }))[0].length + (await bucket.getFiles({ prefix: `drive/${uid}/` }))[0].length;
  counts.auth = await auth.getUser(uid).then(() => 1, () => 0);
  return counts;
}

/** Runs a request to the end, following `running`/`waiting` like the screen does. */
async function runToEnd(token, scope, id) {
  for (let attempt = 0; attempt < 30; attempt += 1) {
    const response = await start(token, scope, id);
    if (response.result?.status !== 'running' && response.result?.status !== 'waiting') return response;
    await new Promise((resolve) => setTimeout(resolve, 1000));
  }
  throw new Error('request did not settle');
}

const clients = [];
function clientDb(sub, claims = {}) {
  const clientApp = initializeClientApp({ projectId: project, apiKey: 'demo-key', appId: 'demo-app' }, randomUUID());
  const store = client.getFirestore(clientApp, 'pppp');
  client.connectFirestoreEmulator(store, '127.0.0.1', firestorePort, { mockUserToken: { sub, ...claims } });
  clients.push(clientApp);
  return store;
}
const denied = (promise, label) => assert.rejects(promise, (error) => error?.code === 'permission-denied', label);

try {
  client.setLogLevel('silent');
  const bystander = await createUser('bystander');
  await seed(bystander);
  const bystanderBefore = await snapshotOf(bystander.uid);
  assert.ok(Object.values(bystanderBefore).every((value) => value > 0), 'bystander has data everywhere: ' + JSON.stringify(bystanderBefore));

  // ------------------------------------------------------------ refusals and account binding
  await group('refused: signed out, sign-in older than 5 minutes, wrong confirmation, unknown scope; nothing changed', async () => {
    const user = await createUser('refused');
    await seed(user);
    const before = await snapshotOf(user.uid);
    const token = await signIn(user.email, user.password);
    let response = await call(null, { op: 'status', expectedUid: user.uid });
    assert.equal(response.error?.status, 'UNAUTHENTICATED', 'signed out');
    response = await start(withAuthTime(token, nowSeconds() - 3600), 'account', requestId());
    assert.equal(response.error?.details?.reason, 'reauth-required', 'stale sign-in: ' + JSON.stringify(response));
    response = await call(token, { op: 'start', scope: 'account', requestId: requestId(), confirmation: '삭 제', expectedUid: user.uid });
    assert.equal(response.error?.status, 'INVALID_ARGUMENT', 'wrong confirmation');
    response = await call(token, { op: 'start', scope: 'everything', requestId: requestId(), confirmation: '삭제', expectedUid: user.uid });
    assert.equal(response.error?.status, 'INVALID_ARGUMENT', 'unknown scope');
    assert.deepEqual(await snapshotOf(user.uid), before, 'nothing was deleted');
    assert.equal(await exists(db.collection(engine.DELETION_JOBS).doc(uidHash(user.uid))), false, 'no job');
  });

  await group('account switch: a request or status for another uid than the signed-in one is refused (account-changed)', async () => {
    const user = await createUser('switch');
    await seed(user);
    const token = await signIn(user.email, user.password);
    let response = await start(token, 'account', requestId(), bystander.uid);
    assert.equal(response.error?.details?.reason, 'account-changed', JSON.stringify(response));
    response = await status(token, bystander.uid);
    assert.equal(response.error?.details?.reason, 'account-changed', JSON.stringify(response));
    assert.equal(await auth.getUser(user.uid).then(() => true), true);
    assert.equal(await count(db.collection('users').doc(user.uid).collection('stickyNotes')), 1, 'nothing deleted');
    assert.deepEqual(await snapshotOf(bystander.uid), bystanderBefore, 'the other account untouched');
  });

  // ------------------------------------------------------------ 그뚠 데이터만 지우기
  await group('그뚠-only: every 그뚠 path removed, account/other sites/files kept, lock released, reset marker, record = uid hash + times, same request twice is a no-op', async () => {
    const user = await createUser('geuttun');
    await seed(user);
    const token = await signIn(user.email, user.password);
    const id = requestId();
    let response = await start(token, 'geuttun', id);
    assert.equal(response.result?.status, 'completed', JSON.stringify(response));
    assert.deepEqual(response.result.stagesDone, ['drain', 'documents', 'storage']);
    assert.equal(await geuttunRemaining(user.uid), 0, '그뚠 data removed');
    const kept = await snapshotOf(user.uid);
    assert.deepEqual({ storyboards: kept.storyboards, preferences: kept.preferences, user: kept.user, bookmarks: kept.bookmarks, drive: kept.drive, logs: kept.logs, budgets: kept.budgets, files: kept.files, auth: kept.auth },
      { storyboards: 1, preferences: 1, user: 1, bookmarks: 1, drive: 1, logs: 1, budgets: 1, files: 2, auth: 1 }, '그뚠-only keeps the account and other sites');
    const reset = await db.doc(`users/${user.uid}/accountState/geuttunReset`).get();
    assert.ok(reset.exists && reset.get('resetAt') instanceof Timestamp && reset.get('requestId') === id, 'reset marker for devices');
    assert.equal(await exists(db.collection(LOCKS).doc(user.uid)), false, 'lock released');
    const record = await db.collection(engine.DELETION_RECORDS).doc(recordId(user.uid, id, 'geuttun')).get();
    assert.ok(record.exists, 'record');
    assert.deepEqual(Object.keys(record.data()).sort(), ['completedAt', 'expireAt', 'requestedAt', 'uidHash']);
    assert.ok(!JSON.stringify(record.data()).includes(user.uid), 'record holds no uid');
    near(record.get('expireAt'), record.get('completedAt').toMillis() + 3 * 365 * DAY, 'deletion record (3 years)');
    assert.equal(await exists(db.collection(engine.DELETION_JOBS).doc(uidHash(user.uid))), false, 'job removed');
    response = await start(token, 'geuttun', id);
    assert.equal(response.result?.status, 'completed', 'same request again answers completed');
    assert.equal(await count(db.collection(engine.DELETION_RECORDS).where('uidHash', '==', uidHash(user.uid))), 1, 'one record');
  });

  await group('그뚠-only: device documents whose parent device is gone are removed too', async () => {
    const user = await createUser('orphan');
    const devices = db.collection('users').doc(user.uid).collection('devices');
    await devices.doc('a'.repeat(32)).collection('widgets').doc('w9').set({ kind: 'memo' }); // no parent document
    await devices.doc('b'.repeat(32)).collection('changeRequests').doc('r9').set({ status: 'pending' });
    const token = await signIn(user.email, user.password);
    const response = await start(token, 'geuttun', requestId());
    assert.equal(response.result?.status, 'completed', JSON.stringify(response));
    assert.equal(await exists(devices.doc('a'.repeat(32)).collection('widgets').doc('w9')), false, 'orphan widget removed');
    assert.equal(await exists(devices.doc('b'.repeat(32)).collection('changeRequests').doc('r9')), false, 'orphan request removed');
  });

  await group('the same request sent twice in parallel: one run (lease), the other answers running then completed; one record', async () => {
    const user = await createUser('parallel');
    await seed(user);
    const token = await signIn(user.email, user.password);
    const id = requestId();
    const both = await Promise.all([start(token, 'geuttun', id), start(token, 'geuttun', id)]);
    for (const one of both) assert.ok(['completed', 'running'].includes(one.result?.status), JSON.stringify(one));
    const settled = both.some((one) => one.result.status === 'completed') || (await runToEnd(token, 'geuttun', id)).result?.status === 'completed';
    assert.ok(settled, 'parallel request settles');
    assert.equal(await geuttunRemaining(user.uid), 0);
    assert.equal(await count(db.collection(engine.DELETION_RECORDS).where('uidHash', '==', uidHash(user.uid))), 1, 'one record');
  });

  // ------------------------------------------------------------ write lock during a deletion
  await group('write lock: while a whole-account deletion is open the owner cannot write anywhere (rules) and server paths see the lock', async () => {
    const user = await createUser('locked');
    await seed(user);
    const token = await signIn(user.email, user.password);
    await fault(user.uid, 'storage');
    const id = requestId();
    const response = await start(token, 'account', id);
    assert.equal(response.result?.status, 'failed', JSON.stringify(response));
    const owner = clientDb(user.uid);
    await denied(client.setDoc(client.doc(owner, 'bookmarks', `late-${user.uid}`), { userId: user.uid, url: 'https://late.example.test' }), 'bookmark create');
    await denied(client.setDoc(client.doc(owner, 'users', user.uid, 'stickyNotes', 'late'), { content: 'late' }), 'memo write');
    await denied(client.setDoc(client.doc(owner, 'users', user.uid, 'storyboards', 'late'), { title: 'late' }), 'other-site write');
    await denied(client.setDoc(client.doc(owner, 'users', user.uid), { email: user.email }), 'user document');
    await denied(client.setDoc(client.doc(owner, 'driveItems', `late-${user.uid}`), { ownerId: user.uid }), 'drive item');
    assert.ok(lockModule, 'functions/lib/accountDeletionLock.js exists');
    assert.equal(await lockModule.readDeletionLock(db, user.uid), 'account', 'server paths read the lock');
    await assert.rejects(lockModule.assertNotDeleting(db, user.uid), /계정 삭제가 진행 중/, 'server paths refuse');
    await clearFault(user.uid);
    assert.equal((await runToEnd(token, 'account', id)).result?.status, 'completed');
  });

  await group('write lock: a 그뚠-only deletion closes 그뚠 paths only', async () => {
    const user = await createUser('locked-geuttun');
    await seed(user);
    const token = await signIn(user.email, user.password);
    await fault(user.uid, 'storage');
    const id = requestId();
    assert.equal((await start(token, 'geuttun', id)).result?.status, 'failed');
    const owner = clientDb(user.uid);
    await denied(client.setDoc(client.doc(owner, 'users', user.uid, 'stickyNotes', 'late'), { content: 'late' }), '그뚠 memo');
    await denied(client.setDoc(client.doc(owner, 'users', user.uid, 'habitTracker', 'workspace'), { userId: user.uid }), '그뚠 habits');
    await client.setDoc(client.doc(owner, 'users', user.uid, 'storyboards', 'still'), { title: 'other site keeps working' });
    await client.setDoc(client.doc(owner, 'bookmarks', `still-${user.uid}`), { userId: user.uid, url: 'https://still.example.test' });
    assert.equal(await lockModule.readDeletionLock(db, user.uid), 'geuttun');
    await clearFault(user.uid);
    assert.equal((await runToEnd(token, 'geuttun', id)).result?.status, 'completed');
    const marker = await client.getDocFromServer(client.doc(owner, 'users', user.uid, 'accountState', 'geuttunReset'));
    await client.setDoc(client.doc(owner, 'users', user.uid, 'stickyNotes', 'after'), {
      content: 'new work after the reset',
      geuttunGen: marker.get('resetAt').toMillis(),
      geuttunGenAt: client.serverTimestamp(),
    });
  });

  // ------------------------------------------------------------ in-flight work races
  await group('claim versus drain: once the deletion has started a queued video job cannot be claimed by the worker', async () => {
    const user = await createUser('claim');
    const project = db.collection('video_studio_projects').doc(`project-${user.uid}`);
    const job = db.collection('video_studio_jobs').doc(`job-${user.uid}`);
    await project.set({ userId: user.uid, title: 'synthetic' });
    await job.set({ userId: user.uid, projectId: project.id, status: 'queued', attemptCount: 0 });
    const token = await signIn(user.email, user.password);
    await fault(user.uid, 'drain'); // the request is claimed, nothing drained yet
    const id = requestId();
    assert.equal((await start(token, 'account', id)).result?.status, 'failed');
    const processor = functionsRequire(path.join(root, 'functions/lib/videoStudio/processor.js'));
    await assert.rejects(processor.processQueuedVideoStudioJob(job.id), (error) => error?.status === 409, 'the worker refuses the claim');
    assert.equal((await job.get()).get('status'), 'queued', 'never running');
    await clearFault(user.uid);
    assert.equal((await runToEnd(token, 'account', id)).result?.status, 'completed');
    assert.equal(await exists(job), false, 'job removed with the account');
  });

  await group('late AI result: a finisher arriving during the deletion settles the cost without the result; after the move to the ledger it writes nothing', async () => {
    const user = await createUser('late-image');
    const key = `late-op-${user.uid}`;
    const reservation = db.collection('aiOperationReservations').doc(key);
    await reservation.set({
      uid: user.uid, operation: 'image-generation', operationId: randomUUID(), requestFingerprint: 'f'.repeat(64), status: 'pending',
      budgetDate: '2026-12-03', reservedUsd: 0.04, budgetSettled: false, createdAt: Timestamp.fromMillis(Date.now() - 20 * 60_000),
      updatedAt: Timestamp.fromMillis(Date.now() - 20 * 60_000), // older than the in-flight window: not waited for
    });
    const token = await signIn(user.email, user.password);
    await fault(user.uid, 'documents');
    const id = requestId();
    assert.equal((await start(token, 'account', id)).result?.status, 'failed');
    const generation = functionsRequire(path.join(root, 'functions/lib/api/hostingGenerationRoutes.js')).accountDeletionTestHooks;
    const response = { success: true, images: [{ url: 'data:image/png;base64,AAAA' }], metadata: { costUsd: 0.05 } };
    await generation.finishImageOperation(key, 'completed', response);
    const settled = await reservation.get();
    assert.equal(settled.get('status'), 'completed');
    assert.equal(settled.get('chargedUsd'), 0.05, 'cost settled');
    assert.equal(settled.get('result'), undefined, 'no result stored for an account being deleted');
    assert.equal(await count(reservation.collection('resultChunks')), 0);
    await clearFault(user.uid);
    assert.equal((await runToEnd(token, 'account', id)).result?.status, 'completed');
    assert.equal(await exists(reservation), false, 'moved to the ledger');
    await generation.finishImageOperation(key, 'completed', response);
    assert.equal(await exists(reservation), false, 'a later finisher does not recreate it');
  });

  // ------------------------------------------------------------ round 2 (Codex item 53 recheck of 0e6e816)
  await group('그뚠-only: the memo tag colours on the user document go, the profile stays; during the lock only that field is closed', async () => {
    const user = await createUser('tag-colors');
    const owner = clientDb(user.uid);
    await client.setDoc(client.doc(owner, 'users', user.uid), { displayName: 'Synthetic', stickyNotesTagColors: { work: 'sun' } });
    await client.setDoc(client.doc(owner, 'users', user.uid, 'stickyNotes', 'n1'), { content: 'memo' });
    await client.setDoc(client.doc(owner, 'users', user.uid, 'storyboards', 's1'), { title: 'storyboard' });
    const token = await signIn(user.email, user.password);
    await fault(user.uid, 'storage');
    const id = requestId();
    assert.equal((await start(token, 'geuttun', id)).result?.status, 'failed');
    await denied(client.updateDoc(client.doc(owner, 'users', user.uid), { stickyNotesTagColors: { work: 'mint' } }), 'tag colours closed during the 그뚠 lock');
    await client.updateDoc(client.doc(owner, 'users', user.uid), { displayName: 'Still editable' });
    await clearFault(user.uid);
    assert.equal((await runToEnd(token, 'geuttun', id)).result?.status, 'completed');
    const profile = (await db.collection('users').doc(user.uid).get()).data();
    assert.equal(profile.stickyNotesTagColors, undefined, 'tag colours removed');
    assert.equal(profile.displayName, 'Still editable', 'profile kept');
    assert.equal(await count(db.collection('users').doc(user.uid).collection('storyboards')), 1, 'other site kept');
    const again = await start(token, 'account', id);
    assert.equal(again.error?.details?.reason, 'scope-mismatch', 'a finished 그뚠 request ID is not reused for a whole-account deletion: ' + JSON.stringify(again));
  });

  await group('admin writes: an admin cannot write documents owned by an account being deleted (the broad admin rule no longer bypasses the lock)', async () => {
    const user = await createUser('admin-locked');
    await seed(user);
    const token = await signIn(user.email, user.password);
    await fault(user.uid, 'storage');
    const id = requestId();
    assert.equal((await start(token, 'account', id)).result?.status, 'failed');
    const admin = clientDb('lock-admin-' + randomUUID(), { admin: true, role: 'admin' });
    await denied(client.setDoc(client.doc(admin, 'bookmarks', `admin-${user.uid}`), { userId: user.uid, url: 'https://x.example.test' }), 'admin bookmark for the locked account');
    await denied(client.setDoc(client.doc(admin, 'driveItems', `admin-${user.uid}`), { ownerId: user.uid }), 'admin drive item for the locked account');
    await denied(client.setDoc(client.doc(admin, 'video_studio_jobs', `admin-${user.uid}`), { userId: user.uid, status: 'queued' }), 'admin video job for the locked account');
    await client.setDoc(client.doc(admin, 'bookmarks', `admin-${bystander.uid}`), { userId: bystander.uid, url: 'https://y.example.test' });
    await db.collection('bookmarks').doc(`admin-${bystander.uid}`).delete();
    await clearFault(user.uid);
    assert.equal((await runToEnd(token, 'account', id)).result?.status, 'completed');
  });

  await group('widget push queue: no queue while an account is locked, none for changes made before the 그뚠 reset (the deletion\'s own trigger events)', async () => {
    const push = functionsRequire(path.join(root, 'functions/lib/geuttunWidgetPush.js'));
    const sender = { async sendEach(messages) { return { responses: messages.map(() => ({ success: true, messageId: 'm' })) }; } };
    const user = await createUser('push-queue');
    await seed(user);
    const token = await signIn(user.email, user.password);
    await fault(user.uid, 'storage');
    const id = requestId();
    assert.equal((await start(token, 'geuttun', id)).result?.status, 'failed');
    await db.collection('geuttunWidgetPushQueue').doc(user.uid).delete();
    const during = await push.handleWidgetSourceWrite(db, sender, 'todo', user.uid, { title: 'a' }, undefined, () => Date.now());
    assert.equal(during, 'skipped', 'locked account');
    assert.equal(await exists(db.collection('geuttunWidgetPushQueue').doc(user.uid)), false, 'no queue while locked');
    await clearFault(user.uid);
    assert.equal((await runToEnd(token, 'geuttun', id)).result?.status, 'completed');
    const resetAt = (await db.doc(`users/${user.uid}/accountState/geuttunReset`).get()).get('resetAt').toMillis();
    const late = await push.handleWidgetSourceWrite(db, sender, 'todo', user.uid, { title: 'a' }, undefined, () => Date.now(), resetAt - 1);
    assert.equal(late, 'skipped', 'an event for a write before the reset arriving after it');
    assert.equal(await exists(db.collection('geuttunWidgetPushQueue').doc(user.uid)), false, 'the queue is not recreated');
    const fresh = await push.handleWidgetSourceWrite(db, sender, 'todo', user.uid, undefined, { title: 'new' }, () => Date.now(), resetAt + 1000);
    assert.notEqual(fresh, 'skipped', 'new work after the reset pushes as usual');
  });

  await group('AI reservations: no new reservation once the deletion started; a lock that lands after the finisher\'s first check removes the chunks it wrote; no uid-less daily budget; a late charge after the move settles the ledger entry once', async () => {
    const hooks = functionsRequire(path.join(root, 'functions/lib/api/hostingGenerationRoutes.js')).accountDeletionTestHooks;
    assert.ok(hooks?.reserveImageOperation, 'reserve hook');
    const payload = () => ({ operationId: randomUUID(), prompt: 'synthetic', numberOfImages: 1 });
    // a) reservation refused under the lock
    const lockedUser = await createUser('reserve-locked');
    await db.collection(LOCKS).doc(lockedUser.uid).set({ scope: 'account' });
    await assert.rejects(hooks.reserveImageOperation(lockedUser.uid, payload()), (error) => error?.status === 423, 'reserve refused');
    await db.collection(LOCKS).doc(lockedUser.uid).delete();
    // b) lock after the first check: chunks written by this finisher are removed, the cost stays on the reservation,
    //    the daily budget is not touched.
    const user = await createUser('late-chunks');
    const first = payload();
    const { key } = await hooks.reserveImageOperation(user.uid, first);
    const date = new Date().toISOString().slice(0, 10);
    const budgetRef = db.collection('aiDailyBudgets').doc(createHash('sha256').update(`${user.uid}:image-generation-budget:${date}`).digest('hex'));
    const budgetBefore = (await budgetRef.get()).data();
    const large = { success: true, images: [{ url: 'data:image/png;base64,' + 'A'.repeat(750_000) }], metadata: { costUsd: 0.07 } };
    await hooks.finishImageOperation(key, 'completed', large, { afterPrecheck: async () => {
      await db.collection(LOCKS).doc(user.uid).set({ scope: 'account' });
    } });
    const reservation = db.collection('aiOperationReservations').doc(key);
    assert.equal(await count(reservation.collection('resultChunks')), 0, 'chunks removed');
    const settled = (await reservation.get()).data();
    assert.equal(settled.result, undefined);
    assert.equal(settled.resultChunkCount, undefined);
    assert.equal(settled.chargedUsd, 0.07, 'cost kept on the reservation');
    assert.deepEqual((await budgetRef.get()).data(), budgetBefore, 'daily budget untouched during the deletion (no uid-less rewrite)');
    // c) a reservation moved to the ledger, then the finisher: the ledger entry is settled once
    const moved = await createUser('late-ledger');
    const second = payload();
    const reserved = await hooks.reserveImageOperation(moved.uid, second);
    const token = await signIn(moved.email, moved.password);
    const pendingRef = db.collection('aiOperationReservations').doc(reserved.key);
    await pendingRef.update({ updatedAt: Timestamp.fromMillis(Date.now() - 20 * 60_000) }); // not waited for
    assert.equal((await runToEnd(token, 'account', requestId())).result?.status, 'completed');
    assert.equal(await exists(pendingRef), false, 'moved');
    const ledgerRef = db.collection(LEDGER).doc(createHash('sha256').update('propig-ai-cost-ledger:v1\0' + pendingRef.path).digest('hex'));
    assert.equal((await ledgerRef.get()).get('budgetSettled'), false, 'moved unsettled');
    await hooks.finishImageOperation(reserved.key, 'completed', { success: true, images: [{ url: 'x' }], metadata: { costUsd: 0.09 } });
    const entry = (await ledgerRef.get()).data();
    assert.deepEqual([entry.chargedUsd, entry.budgetSettled, entry.status], [0.09, true, 'completed'], 'late charge in the ledger');
    await hooks.finishImageOperation(reserved.key, 'completed', { success: true, images: [{ url: 'x' }], metadata: { costUsd: 5 } });
    assert.equal((await ledgerRef.get()).get('chargedUsd'), 0.09, 'settled once');
    assert.equal(await exists(pendingRef), false, 'never recreated');
    await db.collection(LOCKS).doc(user.uid).delete();
  });

  await group('desktop sign-in and market/memo server writes read the deletion lock inside their commit (source check)', async () => {
    const { readFile } = await import('node:fs/promises');
    const desktop = await readFile(path.join(root, 'functions/src/habitDesktopAuth.ts'), 'utf8');
    assert.equal((desktop.match(/await refuseDuringDeletion\(transaction,/g) ?? []).length, 3, 'grant, code exchange and workspace session transactions');
    assert.equal((desktop.match(/await refuseDeletingAccount\([^)]*\{ geuttun: true \}\)/g) ?? []).length, 3, 'entry check and both token mints');
    const market = await readFile(path.join(root, 'functions/src/marketAccount.ts'), 'utf8');
    assert.match(market, /runTransaction\(async tx => \{\s*if \(\(await tx\.get\(db\.collection\('accountDeletionLocks'\)/, 'market connect commit');
    const memo = await readFile(path.join(root, 'functions/src/memoReminders.ts'), 'utf8');
    assert.equal((memo.match(/tx\.get\(db\.doc\(`accountDeletionLocks\//g) ?? []).length, 2, 'reminder save and delivery commits');
  });

  // ------------------------------------------------------------ round 3 (Codex recheck of b61f6e5)
  await group('push generation: an entry queued before a 그뚠 reset is dropped by the scheduled flush and by a retry; a change after the reset pushes', async () => {
    const push = functionsRequire(path.join(root, 'functions/lib/geuttunWidgetPush.js'));
    const user = await createUser('push-generation');
    const token = 'synthetic-token-' + user.uid;
    await db.doc(`users/${user.uid}/pushTargets/t1`).set({ platform: 'android', token, updatedAt: Timestamp.now() });
    const sent = [];
    const sender = { async sendEach(messages) { sent.push(...messages); return { responses: messages.map(() => ({ success: true })) }; } };
    const mine = () => sent.filter(message => message.token === token);
    const queue = db.collection('geuttunWidgetPushQueue').doc(user.uid);
    const t0 = Date.now();
    assert.equal(await push.handleWidgetSourceWrite(db, sender, 'todo', user.uid, undefined, { title: 'a' }, () => t0, t0), 'sent');
    assert.equal(await push.handleWidgetSourceWrite(db, sender, 'todo', user.uid, undefined, { title: 'b' }, () => t0 + 1000, t0 + 1000), 'queued');
    // The 그뚠 reset finishes after the change was queued (the queue removal of the deletion raced with this entry).
    await db.doc(`users/${user.uid}/accountState/geuttunReset`).set({ resetAt: Timestamp.fromMillis(t0 + 2000), requestId: 'r'.repeat(32) });
    sent.length = 0;
    await push.flushDueWidgetRefreshes(db, () => t0 + 31_000, sender);
    assert.deepEqual(mine(), [], 'scheduled flush: nothing queued before the reset is sent');
    assert.equal(await exists(queue), false, 'the stale entry is dropped');
    // A delivery whose first change came before the reset failed: its retry is dropped, the queue is not recreated.
    const retry = await push.rescheduleWidgetRefresh(db, user.uid, { scopes: ['todo', 'summary'], settingsDevices: [], resetGen: 0 }, 0, t0 + 32_000);
    assert.equal(retry, 'dropped', 'retry pinned to the old generation');
    assert.equal(await exists(queue), false);
    assert.equal(await push.handleWidgetSourceWrite(db, sender, 'todo', user.uid, undefined, { title: 'c' }, () => t0 + 40_000, t0 + 40_000), 'sent');
    assert.equal(mine().length, 1, 'a change after the reset pushes');
    assert.equal((await queue.get()).get('resetGen'), t0 + 2000, 'pinned to the current generation');
    const again = await push.rescheduleWidgetRefresh(db, user.uid, { scopes: ['todo'], settingsDevices: [], resetGen: t0 + 2000 }, 0, t0 + 41_000);
    assert.equal(again, 'retry', 'a delivery of the current generation is retried');
  });

  await group('ledger move: a cost the finisher settles after the deletion queried the reservation is in the ledger entry (the move re-reads it in its transaction)', async () => {
    const hooks = functionsRequire(path.join(root, 'functions/lib/api/hostingGenerationRoutes.js')).accountDeletionTestHooks;
    const user = await createUser('ledger-race');
    const payload = { operationId: randomUUID(), prompt: 'synthetic', numberOfImages: 1 };
    const { key } = await hooks.reserveImageOperation(user.uid, payload);
    const reservation = db.collection('aiOperationReservations').doc(key);
    await reservation.update({ updatedAt: Timestamp.fromMillis(Date.now() - 20 * 60_000) }); // not waited for
    // Between the deletion's query and its move it deletes the result file; the finisher settles right then.
    const watched = `ai-operation-results/${createHash('sha256').update(key).digest('hex')}.json.gz`;
    let settledInBetween = false;
    const racing = new Proxy(bucket, { get(target, prop) {
      if (prop === 'file') {
        return (name, ...rest) => {
          const file = target.file(name, ...rest);
          if (name !== watched) return file;
          return { delete: async (...args) => {
            if (!settledInBetween) {
              settledInBetween = true;
              await hooks.finishImageOperation(key, 'completed', { success: true, images: [{ url: 'x' }], metadata: { costUsd: 0.11 } });
            }
            return file.delete(...args);
          } };
        };
      }
      const value = target[prop];
      return typeof value === 'function' ? value.bind(target) : value;
    } });
    const run = engine.createAccountDeletion({ db, auth, bucket: () => racing });
    let outcome = await run.start(user.uid, { scope: 'account', requestId: requestId(), authTime: nowSeconds(), expectedUid: user.uid });
    for (let round = 0; outcome.status === 'running' && round < 10; round++) {
      outcome = await run.start(user.uid, { scope: 'account', requestId: outcome.requestId ?? '', authTime: nowSeconds(), expectedUid: user.uid });
    }
    assert.ok(settledInBetween, 'the finisher ran between the query and the move');
    assert.equal(await exists(reservation), false, 'moved');
    const entry = (await db.collection(LEDGER).doc(createHash('sha256').update('propig-ai-cost-ledger:v1\0' + reservation.path).digest('hex')).get()).data();
    assert.deepEqual([entry?.chargedUsd, entry?.budgetSettled, entry?.status], [0.11, true, 'completed'], 'the settled cost, not the query snapshot: ' + JSON.stringify(entry));
  });

  await group('result clean-up record: content left by a finisher that was killed before its final check, or during its own removal, is removed by maintenance; kept content leaves no record', async () => {
    const hooks = functionsRequire(path.join(root, 'functions/lib/api/hostingGenerationRoutes.js')).accountDeletionTestHooks;
    const cleanups = db.collection('aiResultCleanups');
    const recordFor = (reservation) => cleanups.doc(createHash('sha256').update('propig-ai-result-cleanup:v1\0' + reservation.path).digest('hex'));
    const large = (cost) => ({ success: true, images: [{ url: 'data:image/png;base64,' + 'A'.repeat(750_000) }], metadata: { costUsd: cost } });
    const huge = { success: true, images: [{ url: 'data:image/png;base64,' + 'B'.repeat(8_500_000) }], metadata: { costUsd: 0.2 } };
    const killed = () => { throw new Error('process killed (synthetic)'); };
    // a) killed after the chunks were written, before the final transaction; the deletion locks the account meanwhile
    const first = await createUser('killed-before');
    const a = await hooks.reserveImageOperation(first.uid, { operationId: randomUUID(), prompt: 'synthetic', numberOfImages: 1 });
    const reservationA = db.collection('aiOperationReservations').doc(a.key);
    await assert.rejects(hooks.finishImageOperation(a.key, 'completed', large(0.07), { afterContent: async () => {
      await db.collection(LOCKS).doc(first.uid).set({ scope: 'account' });
      killed();
    } }), /killed/);
    assert.ok(await count(reservationA.collection('resultChunks')) > 0, 'chunks were left behind');
    assert.ok(await exists(recordFor(reservationA)), 'a durable clean-up record exists');
    // b) the final transaction decided to discard, then the process died before removing the file
    const second = await createUser('killed-during');
    const b = await hooks.reserveImageOperation(second.uid, { operationId: randomUUID(), prompt: 'synthetic', numberOfImages: 1 });
    const reservationB = db.collection('aiOperationReservations').doc(b.key);
    const fileB = `ai-operation-results/${createHash('sha256').update(b.key).digest('hex')}.json.gz`;
    await assert.rejects(hooks.finishImageOperation(b.key, 'completed', huge, {
      afterPrecheck: async () => { await db.collection(LOCKS).doc(second.uid).set({ scope: 'account' }); },
      beforeDiscardCleanup: async () => killed(),
    }), /killed/);
    assert.ok(await fileExists(fileB), 'the result file was left behind');
    assert.ok(await exists(recordFor(reservationB)), 'its clean-up record is still there');
    // c) a normal finish keeps its chunks on the reservation and leaves no record
    const third = await createUser('kept');
    const c = await hooks.reserveImageOperation(third.uid, { operationId: randomUUID(), prompt: 'synthetic', numberOfImages: 1 });
    const reservationC = db.collection('aiOperationReservations').doc(c.key);
    await hooks.finishImageOperation(c.key, 'completed', large(0.05));
    assert.ok(await count(reservationC.collection('resultChunks')) > 0, 'kept chunks');
    assert.equal(await exists(recordFor(reservationC)), false, 'no record for kept content');
    // Maintenance: too early, nothing happens (a finisher may still be running); after 15 minutes the leftovers go.
    const early = await engine.createAccountDeletion({ db, auth, ...storage }).cleanupAbandonedResults();
    assert.ok(await exists(recordFor(reservationA)), 'a fresh record is left alone: ' + JSON.stringify(early));
    const later = await engine.createAccountDeletion({ db, auth, ...storage, now: () => Date.now() + 16 * 60_000 }).cleanupAbandonedResults();
    assert.ok(later.removed >= 2, JSON.stringify(later));
    assert.equal(await count(reservationA.collection('resultChunks')), 0, 'chunks of the killed finisher removed');
    assert.equal(await fileExists(fileB), false, 'file of the killed clean-up removed');
    assert.equal(await exists(recordFor(reservationA)), false);
    assert.equal(await exists(recordFor(reservationB)), false);
    assert.ok(await count(reservationC.collection('resultChunks')) > 0, 'kept content untouched');
    await Promise.all([first, second].map(u => db.collection(LOCKS).doc(u.uid).delete()));
  });

  // ------------------------------------------------------------ round 4 (Codex recheck of c43f3c7)
  await group('normal generation killed after storing its result: the content stays tracked until the reservation confirms it or the grace ends, then it is removed; a terminal reservation without it is cleaned at once', async () => {
    const hooks = functionsRequire(path.join(root, 'functions/lib/api/hostingGenerationRoutes.js')).accountDeletionTestHooks;
    const cleanups = db.collection('aiResultCleanups');
    const recordFor = (reservation) => cleanups.doc(createHash('sha256').update('propig-ai-result-cleanup:v1\0' + reservation.path).digest('hex'));
    const large = { success: true, images: [{ url: 'data:image/png;base64,' + 'C'.repeat(750_000) }], metadata: { costUsd: 0.03 } };
    const killed = () => { throw new Error('process killed (synthetic)'); };
    const user = await createUser('killed-normal');
    // a) no deletion anywhere: the finisher stores its chunks and dies before the final transaction
    const a = await hooks.reserveImageOperation(user.uid, { operationId: randomUUID(), prompt: 'synthetic', numberOfImages: 1 });
    const reservationA = db.collection('aiOperationReservations').doc(a.key);
    await assert.rejects(hooks.finishImageOperation(a.key, 'completed', large, { afterContent: async () => killed() }), /killed/);
    assert.equal((await reservationA.get()).get('status'), 'pending', 'the reservation stays pending');
    assert.equal((await reservationA.get()).get('resultChunkCount'), undefined, 'and does not reference the chunks');
    assert.ok(await count(reservationA.collection('resultChunks')) > 0);
    // b) the same, then the reservation ends without this content (here: settled as uncertain by an admin)
    const b = await hooks.reserveImageOperation(user.uid, { operationId: randomUUID(), prompt: 'synthetic', numberOfImages: 1 });
    const reservationB = db.collection('aiOperationReservations').doc(b.key);
    await assert.rejects(hooks.finishImageOperation(b.key, 'completed', large, { afterContent: async () => killed() }), /killed/);
    await reservationB.update({ status: 'uncertain', budgetSettled: true });
    const at = (minutes) => engine.createAccountDeletion({ db, auth, ...storage, now: () => Date.now() + minutes * 60_000 }).cleanupAbandonedResults();
    const soon = await at(16);
    assert.ok(await exists(recordFor(reservationA)), 'pending and recent: still tracked, not released: ' + JSON.stringify(soon));
    assert.ok(await count(reservationA.collection('resultChunks')) > 0, 'content left for a finisher that may still confirm it');
    assert.equal(await exists(recordFor(reservationB)), false, 'terminal without this content: cleaned at once');
    assert.equal(await count(reservationB.collection('resultChunks')), 0);
    const late = await at(3 * 60);
    assert.ok(late.removed >= 1, JSON.stringify(late));
    assert.equal(await count(reservationA.collection('resultChunks')), 0, 'past the grace: the unreferenced chunks are removed');
    assert.equal(await exists(recordFor(reservationA)), false);
    assert.ok(await exists(reservationA), 'the reservation itself stays (its settlement is a separate matter)');
  });

  await group('maintenance: a failing finishing/sweep job is postponed (it does not hold the batch) and its job and lock survive the retention purge', async () => {
    const brokenSweep = db.collection(engine.DELETION_JOBS).doc('round2-broken-sweep');
    await brokenSweep.set({ phase: 'sweep', uid: 'bad/uid', uidHash: 'round2-broken-sweep', sweepAfter: Date.now() - 1000, expireAt: Timestamp.fromMillis(Date.now() - 1000) });
    const brokenFinish = db.collection(engine.DELETION_JOBS).doc('round2-broken-finish');
    await brokenFinish.set({ phase: 'finishing', finishUid: 'bad/uid', scope: 'account', requestId: 'r'.repeat(32), finishAfter: Date.now() - 1000, leaseUntil: 0, expireAt: Timestamp.fromMillis(Date.now() - 1000) });
    const lock = db.collection(LOCKS).doc('round2-locked-uid');
    await lock.set({ scope: 'account', uidHash: 'round2-broken-sweep', expireAt: Timestamp.fromMillis(Date.now() - 1000) });
    const maintenance = engine.createAccountDeletion({ db, auth, ...storage });
    const swept = await maintenance.sweepDeletedAccounts();
    const finished = await maintenance.finishPendingDeletions();
    assert.ok(swept.failed >= 1 && finished.failed >= 1, JSON.stringify({ swept, finished }));
    const sweepJob = (await brokenSweep.get()).data();
    const finishJob = (await brokenFinish.get()).data();
    assert.ok(sweepJob.sweepAfter > Date.now() + 30 * 60_000 && sweepJob.failures === 1, 'sweep postponed: ' + JSON.stringify(sweepJob));
    assert.ok(finishJob.finishAfter > Date.now() + 30 * 60_000 && finishJob.failures === 1, 'finishing postponed');
    await engine.createAccountDeletion({ db, auth, ...storage, now: () => Date.now() + 400 * DAY }).purgeExpired();
    assert.ok(await exists(brokenSweep), 'unfinished sweep job kept');
    assert.ok(await exists(brokenFinish), 'unfinished finishing job kept');
    assert.ok(await exists(lock), 'lock of an unfinished job kept');
    await Promise.all([brokenSweep.delete(), brokenFinish.delete(), lock.delete()]);
  });

  // ------------------------------------------------------------ whole account: the main flow
  const whole = await createUser('whole');
  await seed(whole);
  const wholeToken = await signIn(whole.email, whole.password);
  const wholeRequest = requestId();
  const other = bystander.uid;
  const policyKey = createHash('sha256').update(whole.uid).digest('hex');
  const otherPolicy = createHash('sha256').update(other).digest('hex');
  const reservation = db.collection('aiOperationReservations').doc(`op-${whole.uid}`);
  const resultFile = `ai-operation-results/${createHash('sha256').update(reservation.id).digest('hex')}.json.gz`;
  let wholeCompleted = false;

  await group('in-flight work: queued video job canceled, running job asked to stop, deletion waits before deleting anything', async () => {
    const seedAdmin = db.batch();
    seedAdmin.set(db.collection('corpProjectBoards').doc('corp'), { updatedBy: whole.uid, updatedByEmail: whole.email, columns: [] });
    seedAdmin.set(db.collection('managedArtifacts').doc('art1'), {
      title: 'synthetic', createdBy: { uid: whole.uid, email: whole.email, displayName: 'Synthetic whole' },
      updatedBy: { uid: other, email: bystander.email, displayName: 'Synthetic bystander' },
    });
    seedAdmin.set(db.collection('menuSettings').doc('sites'), { updatedBy: whole.uid, sites: {} });
    seedAdmin.set(db.collection('system_settings').doc('ai'), { updatedBy: whole.email, model: 'synthetic' });
    seedAdmin.set(db.collection('userAccess').doc(other), { role: 'user', updatedBy: whole.uid });
    seedAdmin.set(db.collection('userAccess').doc(whole.uid), { role: 'admin', updatedBy: other });
    seedAdmin.set(db.collection('admins').doc(whole.uid), { at: 1 });
    seedAdmin.set(db.collection('onboardingInvitations').doc('sent'), { email: 'invitee@example.test', createdBy: whole.uid, acceptedBy: null });
    seedAdmin.set(db.collection('onboardingInvitations').doc('received'), { email: whole.email.toLowerCase(), createdBy: other, acceptedBy: whole.uid });
    seedAdmin.set(db.collection('activityLogs').doc('about-whole'), {
      action: 'admin.user.update', actor: { uid: 'synthetic-operator', email: 'operator@example.test', role: 'admin', isAdmin: true },
      target: { type: 'userAccess', id: whole.uid, label: whole.email, path: `/admin/users/${whole.uid}` },
      summary: `${whole.email} 계정 권한을 변경했습니다.`, metadata: { before: { email: whole.email } }, createdAt: Timestamp.now(),
    });
    seedAdmin.set(db.collection('aiBudgetPolicies').doc(policyKey), { uid: whole.uid, dailyLimitUsd: 5, updatedBy: other, revision: 'r'.repeat(16) });
    seedAdmin.set(db.collection('aiBudgetPolicies').doc(policyKey).collection('audit').doc('a1'), {
      uid: whole.uid, actor: other, operation: 'image-budget-policy-update', at: Timestamp.now(), previousDailyLimitUsd: null, dailyLimitUsd: 5,
    });
    seedAdmin.set(db.collection('aiBudgetPolicies').doc(otherPolicy), { uid: other, dailyLimitUsd: 3, updatedBy: whole.uid });
    seedAdmin.set(db.collection('aiBudgetPolicies').doc(otherPolicy).collection('audit').doc('a2'), { uid: other, actor: whole.uid });
    seedAdmin.set(reservation, {
      uid: whole.uid, operation: 'image-generation', operationId: randomUUID(), requestFingerprint: 'e'.repeat(64), status: 'completed',
      reservedUsd: 0.04, chargedUsd: 0.03, budgetSettled: true, budgetDate: '2026-12-03',
      result: { success: true, images: [{ url: 'data:synthetic' }] }, resultChunkCount: 1, resultSha256: 'f'.repeat(64),
      costReconciliation: { decision: 'charged', actualCostUsd: 0.03, previousAccounted: 0.04, note: `checked ${whole.email}`, actor: other },
      updatedAt: Timestamp.fromMillis(Date.now() - DAY),
    });
    seedAdmin.set(reservation.collection('resultChunks').doc('000'), { index: 0, data: 'AAAA' });
    seedAdmin.set(db.collection('serverRateLimits').doc(`onboarding_accept_${createHash('sha256').update(whole.uid).digest('hex')}`), { count: 1 });
    // In flight: a video job a worker holds, so the first call waits for it.
    seedAdmin.set(db.collection('video_studio_jobs').doc(`job-running-${whole.uid}`), { userId: whole.uid, status: 'running', leaseExpiresAt: Timestamp.fromMillis(Date.now() + 10 * 60_000) });
    seedAdmin.set(db.collection('video_studio_jobs').doc(`job-queued-${whole.uid}`), { userId: whole.uid, status: 'queued' });
    await seedAdmin.commit();
    await bucket.file(resultFile).save(Buffer.from('synthetic'), { resumable: false });

    let response = await start(wholeToken, 'account', wholeRequest);
    assert.equal(response.result?.status, 'waiting', JSON.stringify(response));
    assert.equal(response.result.stage, 'drain');
    assert.ok((await db.collection('video_studio_jobs').doc(`job-running-${whole.uid}`).get()).get('cancelRequestedAt'), 'running job asked to stop');
    assert.equal((await db.collection('video_studio_jobs').doc(`job-queued-${whole.uid}`).get()).get('status'), 'canceled', 'queued job canceled');
    assert.equal(await count(db.collection('users').doc(whole.uid).collection('stickyNotes')), 1, 'nothing deleted while waiting');
    response = await status(wholeToken);
    assert.equal(response.result?.job?.status, 'waiting');
    assert.equal(response.result.job.requestId, wholeRequest, 'status lets the screen continue after a reload');
  });

  await group('failure in the middle: stopped at storage with drain+documents recorded, files and Auth user untouched, job holds no uid; another request or scope refused', async () => {
    await db.collection('video_studio_jobs').doc(`job-running-${whole.uid}`).update({ status: 'canceled' });
    await fault(whole.uid, 'storage');
    let response = await start(wholeToken, 'account', requestId());
    assert.equal(response.error?.details?.reason, 'another-request');
    response = await start(wholeToken, 'geuttun', wholeRequest);
    assert.equal(response.error?.details?.reason, 'scope-mismatch');
    response = await start(wholeToken, 'account', wholeRequest);
    assert.equal(response.result?.status, 'failed', JSON.stringify(response));
    assert.equal(response.result.stage, 'storage');
    assert.deepEqual(response.result.stagesDone, ['drain', 'documents']);
    assert.equal(await exists(db.collection('users').doc(whole.uid)), false, 'documents stage ran');
    assert.ok(await fileExists(`drive/${whole.uid}/doc.txt`), 'storage not yet deleted');
    assert.equal(await auth.getUser(whole.uid).then(() => true), true, 'auth user still there');
    const failedJob = await db.collection(engine.DELETION_JOBS).doc(uidHash(whole.uid)).get();
    assert.equal(failedJob.get('status'), 'failed');
    assert.ok(!JSON.stringify(failedJob.data()).includes(whole.uid), 'job holds the uid hash only');
  });

  await group('rerun of the same request continues from storage and completes (older sign-in refused)', async () => {
    let response = await start(withAuthTime(wholeToken, nowSeconds() - 3600), 'account', wholeRequest);
    assert.equal(response.error?.details?.reason, 'reauth-required');
    await clearFault(whole.uid);
    response = await start(wholeToken, 'account', wholeRequest);
    assert.equal(response.result?.status, 'completed', JSON.stringify(response));
    assert.deepEqual(response.result.stagesDone, ['drain', 'documents', 'storage', 'auth']);
    wholeCompleted = true;
  });

  await group('device signal: after the whole-account deletion the token refresh fails and accounts:lookup answers USER_NOT_FOUND', async () => {
    assert.ok(wholeCompleted);
    const refreshed = await refresh(wholeToken);
    assert.equal(refreshed.status, 400);
    // Production answers USER_NOT_FOUND; the Auth emulator drops the refresh token with the user (INVALID_REFRESH_TOKEN).
    assert.match(refreshed.body.error?.message ?? '', /^(USER_NOT_FOUND|INVALID_REFRESH_TOKEN)/);
    const looked = await lookup(wholeToken);
    assert.equal(looked.status, 400);
    assert.match(looked.body.error?.message ?? '', /^USER_NOT_FOUND/);
    const bystanderToken = await signIn(bystander.email, bystander.password);
    assert.equal((await lookup(bystanderToken)).status, 200);
  });

  await group('whole account: Auth user, users/{uid} tree, owned documents, invitations, access entries, rate limits, Storage folders and the AI result file deleted', async () => {
    assert.ok(wholeCompleted);
    await assert.rejects(auth.getUser(whole.uid), (error) => error.code === 'auth/user-not-found');
    assert.equal(await exists(db.collection('users').doc(whole.uid)), false);
    assert.equal(await geuttunRemaining(whole.uid), 0);
    for (const [collection, field] of [['bookmarks', 'userId'], ['driveItems', 'ownerId'], ['ai_generations', 'userId'], ['video_studio_jobs', 'userId'], ['serverRateLimits', 'uid'], ['memoReminderJobs', 'userId']]) {
      assert.equal(await count(db.collection(collection).where(field, '==', whole.uid)), 0, `${collection} removed`);
    }
    assert.equal(await exists(db.collection('serverRateLimits').doc(`onboarding_accept_${createHash('sha256').update(whole.uid).digest('hex')}`)), false, 'hashed onboarding limit');
    assert.equal(await exists(db.collection('admins').doc(whole.uid)), false);
    assert.equal(await exists(db.collection('userAccess').doc(whole.uid)), false);
    assert.equal(await exists(db.collection('onboardingInvitations').doc('received')), false);
    for (const name of [`users/${whole.uid}/storyboards/s1/images/a.png`, `drive/${whole.uid}/doc.txt`, `ai_generations/${whole.uid}/g.png`, `video_studio/${whole.uid}/p1/clip.mp4`, resultFile]) {
      assert.equal(await fileExists(name), false, `${name} deleted`);
    }
  });

  await group('kept records are rewritten from an allow-list: logs keep action/type/time/role only (+1y, also logs about the person); AI cost moves to the ledger without keys, fingerprints, results or notes (+5y)', async () => {
    assert.ok(wholeCompleted);
    const completedAt = Date.now();
    const log = (await db.collection('activityLogs').doc(`log-${whole.uid}`).get()).data();
    assert.equal(log.actor.uid, catalog.DELETED_USER);
    assert.equal(log.actor.email, null);
    assert.equal(log.action, 'update');
    for (const field of ['summary', 'route', 'userAgent']) assert.equal(log[field], null, `${field} cleared`);
    assert.deepEqual(log.metadata, {}, 'metadata cleared');
    assert.ok(!JSON.stringify(log).includes(whole.email) && !JSON.stringify(log).includes(whole.uid), 'no email or uid left');
    near(log.expireAt, completedAt + 365 * DAY, 'activity log (1 year)');
    const about = (await db.collection('activityLogs').doc('about-whole').get()).data();
    assert.deepEqual(about.target, { type: 'userAccess', id: catalog.DELETED_USER, path: null, label: null });
    assert.equal(about.summary, null);
    assert.ok(!JSON.stringify(about).includes(whole.email), 'summary and metadata naming them removed');
    assert.equal(about.actor.uid, 'synthetic-operator', 'the acting admin stays');
    near(about.expireAt, completedAt + 365 * DAY, 'log about them (1 year)');

    assert.equal(await exists(db.collection('aiDailyBudgets').doc(`budget-${whole.uid}`)), false, 'daily budget moved');
    assert.equal(await exists(reservation), false, 'reservation moved');
    assert.equal(await exists(db.collection('aiBudgetPolicies').doc(policyKey)), false, 'policy moved');
    assert.equal(await count(db.collection('aiBudgetPolicies').doc(policyKey).collection('audit')), 0, 'audit moved');
    assert.equal(await count(reservation.collection('resultChunks')), 0, 'result chunks removed');
    const ledger = (await db.collection(LEDGER).where('anonymizedAt', '>=', Timestamp.fromMillis(completedAt - 30 * 60_000)).get()).docs.map((doc) => doc.data());
    const bySource = Object.fromEntries(['aiDailyBudget', 'aiOperationReservation', 'aiBudgetPolicy', 'aiBudgetPolicyAudit'].map((source) => [source, ledger.filter((entry) => entry.source === source)]));
    assert.equal(bySource.aiDailyBudget.find((entry) => entry.date === '2026-12-03' && entry.spentUsd === 0.12) !== undefined, true, 'daily amount kept');
    const op = bySource.aiOperationReservation.find((entry) => entry.reservedUsd === 0.04 && entry.chargedUsd === 0.03);
    assert.ok(op, 'reservation amounts kept');
    assert.deepEqual(op.reconciliation && { decision: op.reconciliation.decision, actualCostUsd: op.reconciliation.actualCostUsd }, { decision: 'charged', actualCostUsd: 0.03 });
    assert.ok(bySource.aiBudgetPolicy.some((entry) => entry.dailyLimitUsd === 5), 'limit kept');
    assert.ok(bySource.aiBudgetPolicyAudit.some((entry) => entry.dailyLimitUsd === 5), 'limit change kept');
    for (const entry of ledger) {
      assert.equal(entry.uid, catalog.DELETED_USER);
      for (const field of ['operationId', 'requestFingerprint', 'result', 'resultChunkCount', 'resultSha256', 'resultStoragePath', 'revision', 'updatedBy', 'actor']) {
        assert.equal(entry[field], undefined, `ledger ${entry.source} has no ${field}`);
      }
      assert.ok(!JSON.stringify(entry).includes(whole.email) && !JSON.stringify(entry).includes(whole.uid) && !JSON.stringify(entry).includes(other), 'no identity in the ledger');
      near(entry.expireAt, completedAt + 5 * 365 * DAY, `ledger ${entry.source} (5 years)`);
    }
  });

  await group('admin content kept with author anonymized: project board, managed artifact, menu, AI settings (email string), user access, sent invitation, policy and audit on other accounts', async () => {
    assert.ok(wholeCompleted);
    const board = await db.collection('corpProjectBoards').doc('corp').get();
    assert.deepEqual([board.get('updatedBy'), board.get('updatedByEmail')], [catalog.DELETED_USER, null]);
    const artifact = await db.collection('managedArtifacts').doc('art1').get();
    assert.deepEqual(artifact.get('createdBy'), { uid: catalog.DELETED_USER, email: null, displayName: null });
    assert.equal(artifact.get('updatedBy.uid'), other, 'another author stays');
    assert.equal((await db.collection('menuSettings').doc('sites').get()).get('updatedBy'), catalog.DELETED_USER);
    assert.equal((await db.collection('system_settings').doc('ai').get()).get('updatedBy'), catalog.DELETED_USER);
    assert.equal((await db.collection('userAccess').doc(other).get()).get('updatedBy'), catalog.DELETED_USER);
    assert.equal((await db.collection('onboardingInvitations').doc('sent').get()).get('createdBy'), catalog.DELETED_USER);
    const otherPolicySnapshot = await db.collection('aiBudgetPolicies').doc(otherPolicy).get();
    assert.equal(otherPolicySnapshot.get('updatedBy'), catalog.DELETED_USER);
    assert.equal(otherPolicySnapshot.get('uid'), other, "the other user's policy stays theirs");
    assert.equal(otherPolicySnapshot.get('expireAt'), undefined);
    assert.equal((await otherPolicySnapshot.ref.collection('audit').doc('a2').get()).get('actor'), catalog.DELETED_USER);
  });

  await group('record = uid hash + times (+3y); the same request answers completed, the same ID in the other scope or a new request is refused', async () => {
    assert.ok(wholeCompleted);
    const record = await db.collection(engine.DELETION_RECORDS).doc(recordId(whole.uid, wholeRequest, 'account')).get();
    assert.deepEqual(Object.keys(record.data()).sort(), ['completedAt', 'expireAt', 'requestedAt', 'uidHash']);
    near(record.get('expireAt'), record.get('completedAt').toMillis() + 3 * 365 * DAY, 'deletion record (3 years)');
    let response = await start(wholeToken, 'account', wholeRequest);
    assert.equal(response.result?.status, 'completed', 'same request after the deletion');
    response = await start(wholeToken, 'geuttun', wholeRequest);
    assert.equal(response.error?.details?.reason, 'scope-mismatch', 'the same ID with the other scope is refused, not reported as done: ' + JSON.stringify(response));
    response = await start(wholeToken, 'account', requestId());
    assert.equal(response.error?.status, 'NOT_FOUND', 'a new request for a deleted account');
    assert.equal(await count(db.collection(engine.DELETION_RECORDS).where('uidHash', '==', uidHash(whole.uid))), 1);
    assert.equal(await exists(db.collection(LOCKS).doc(whole.uid)), true, 'the lock stays until the sweep');
  });

  // ------------------------------------------------------------ server hand-over after the Auth step
  await group('Auth deleted, then the last save fails: the call reports failure, a retry reports running, the hourly maintenance finishes it', async () => {
    const user = await createUser('finish');
    await seed(user);
    const token = await signIn(user.email, user.password);
    await fault(user.uid, 'complete');
    const id = requestId();
    let response = await start(token, 'account', id);
    assert.equal(response.result?.status, 'failed', JSON.stringify(response));
    await assert.rejects(auth.getUser(user.uid), (error) => error.code === 'auth/user-not-found', 'Auth already gone');
    assert.equal(await exists(db.collection(engine.DELETION_RECORDS).doc(recordId(user.uid, id, 'account'))), false, 'no record yet');
    const job = await db.collection(engine.DELETION_JOBS).doc(uidHash(user.uid)).get();
    assert.equal(job.get('phase'), 'finishing', 'durable hand-over');
    response = await start(token, 'account', id);
    assert.equal(response.result?.status, 'running', 'the server owns it now: ' + JSON.stringify(response));
    await clearFault(user.uid);
    const maintenance = engine.createAccountDeletion({ db, auth, ...storage, now: () => Date.now() + 11 * 60_000 });
    const finished = await maintenance.finishPendingDeletions();
    assert.ok(finished.finished >= 1, JSON.stringify(finished));
    assert.ok(await exists(db.collection(engine.DELETION_RECORDS).doc(recordId(user.uid, id, 'account'))), 'record written by the maintenance');
    assert.equal((await db.collection(engine.DELETION_JOBS).doc(uidHash(user.uid)).get()).get('phase'), 'sweep');
    assert.equal((await start(token, 'account', id)).result?.status, 'completed');
  });

  await group('lease ownership: a run whose lease was taken over stops without overwriting the newer run', async () => {
    const user = await createUser('lease');
    await seed(user);
    const jobRef = db.collection(engine.DELETION_JOBS).doc(uidHash(user.uid));
    const takeover = engine.createAccountDeletion({
      db, auth, ...storage,
      fault: async (_hash, point) => { if (point === 'documents') await jobRef.update({ runId: 'newer-run' }); },
    });
    const outcome = await takeover.start(user.uid, { scope: 'geuttun', requestId: requestId(), authTime: nowSeconds(), expectedUid: user.uid });
    assert.equal(outcome.status, 'running', JSON.stringify(outcome));
    const job = await jobRef.get();
    assert.equal(job.get('runId'), 'newer-run', 'the newer run keeps the job');
    assert.ok(!(job.get('stagesDone') ?? []).includes('documents'), 'the older run did not record its stage');
  });

  // ------------------------------------------------------------ post-deletion sweep and retention purge
  await group('hourly sweep: after the token window it runs the full deletion list again (documents, kept-record rewrites, files), then drops lock and job; a failing job does not stop the others', async () => {
    assert.ok(wholeCompleted);
    const late = db.batch(); // writes that arrived through server paths or tokens issued before the deletion
    late.set(db.collection('users').doc(whole.uid).collection('devices').doc('f'.repeat(32)), { name: 'late heartbeat' });
    late.set(db.collection('bookmarks').doc(`late-bm-${whole.uid}`), { userId: whole.uid });
    late.set(db.collection('driveItems').doc(`late-drive-${whole.uid}`), { ownerId: whole.uid });
    late.set(db.collection('ai_generations').doc(`late-gen-${whole.uid}`), { userId: whole.uid });
    late.set(db.collection('video_studio_projects').doc(`late-project-${whole.uid}`), { userId: whole.uid });
    late.set(db.collection('activityLogs').doc(`late-log-${whole.uid}`), { action: 'late', actor: { uid: whole.uid, email: whole.email }, target: { type: 'x' }, summary: whole.email });
    late.set(db.collection('aiDailyBudgets').doc(`late-budget-${whole.uid}`), { uid: whole.uid, date: '2026-12-04', spentUsd: 0.01, reservedUsd: 0 });
    late.set(db.collection('aiOperationReservations').doc(`late-op-${whole.uid}`), { uid: whole.uid, status: 'completed', reservedUsd: 0.02, result: { success: true } });
    late.set(db.collection(engine.DELETION_JOBS).doc('broken-sweep'), { phase: 'sweep', uid: 'bad/uid', sweepAfter: Date.now() - 1000 });
    await late.commit();
    for (const name of [`users/${whole.uid}/late.png`, `drive/${whole.uid}/late.txt`, `video_studio/${whole.uid}/late/clip.mp4`]) {
      await bucket.file(name).save(Buffer.from('late'), { resumable: false });
    }
    const early = engine.createAccountDeletion({ db, auth, ...storage, now: () => Date.now() + 10 * 60_000 });
    const before = await early.sweepDeletedAccounts();
    assert.ok(await exists(db.collection(engine.DELETION_JOBS).doc(uidHash(whole.uid))), 'not before the token lifetime: ' + JSON.stringify(before));
    const later = engine.createAccountDeletion({ db, auth, ...storage, now: () => Date.now() + 2 * 3_600_000 });
    const swept = await later.sweepDeletedAccounts();
    assert.ok(swept.swept >= 1 && swept.failed >= 1, JSON.stringify(swept));
    assert.equal(await count(db.collection('users').doc(whole.uid).collection('devices')), 0, 'late device write removed');
    for (const [collection, field] of [['bookmarks', 'userId'], ['driveItems', 'ownerId'], ['ai_generations', 'userId'], ['video_studio_projects', 'userId'], ['aiDailyBudgets', 'uid'], ['aiOperationReservations', 'uid'], ['activityLogs', 'actor.uid']]) {
      assert.equal(await count(db.collection(collection).where(field, '==', whole.uid)), 0, `late ${collection} removed or rewritten`);
    }
    const lateLog = (await db.collection('activityLogs').doc(`late-log-${whole.uid}`).get()).data();
    assert.equal(lateLog.summary, null);
    for (const name of [`users/${whole.uid}/late.png`, `drive/${whole.uid}/late.txt`, `video_studio/${whole.uid}/late/clip.mp4`]) {
      assert.equal(await fileExists(name), false, `late file ${name} removed`);
    }
    assert.equal(await exists(db.collection(engine.DELETION_JOBS).doc(uidHash(whole.uid))), false, 'job with the uid forgotten');
    assert.equal(await exists(db.collection(LOCKS).doc(whole.uid)), false, 'lock released after the sweep');
    assert.ok(await exists(db.collection(engine.DELETION_JOBS).doc('broken-sweep')), 'the failing job stays for the next hour');
    await db.collection(engine.DELETION_JOBS).doc('broken-sweep').delete();
  });

  await group('retention purge: activity log after 1 year, deletion record after 3 years, AI ledger after 5 years; records without expireAt stay', async () => {
    assert.ok(wholeCompleted);
    const purgeAt = (years) => engine.createAccountDeletion({ db, auth, ...storage, now: () => Date.now() + years * 365 * DAY + DAY });
    const record = db.collection(engine.DELETION_RECORDS).doc(recordId(whole.uid, wholeRequest, 'account'));
    const ledgerCount = () => count(db.collection(LEDGER).where('uid', '==', catalog.DELETED_USER));
    assert.ok(await ledgerCount() > 0);
    await purgeAt(1).purgeExpired();
    assert.equal(await exists(db.collection('activityLogs').doc(`log-${whole.uid}`)), false, 'activity log purged after 1 year');
    assert.equal(await exists(db.collection('activityLogs').doc('about-whole')), false, 'log about them purged after 1 year');
    assert.equal(await exists(record), true, 'record kept after 1 year');
    assert.ok(await ledgerCount() > 0, 'ledger kept after 1 year');
    await purgeAt(3).purgeExpired();
    assert.equal(await exists(record), false, 'deletion record purged after 3 years');
    assert.ok(await ledgerCount() > 0, 'ledger kept after 3 years');
    await purgeAt(5).purgeExpired();
    assert.equal(await ledgerCount(), 0, 'ledger purged after 5 years');
    assert.equal(await exists(db.collection('activityLogs').doc(`log-${bystander.uid}`)), true, 'records without expireAt stay');
    assert.equal(await exists(db.collection('aiBudgetPolicies').doc(otherPolicy)), true);
  });

  await group("other users' data, files, logs, budgets and Auth unchanged", async () => {
    assert.deepEqual(await snapshotOf(bystander.uid), bystanderBefore);
    const bystanderLog = await db.collection('activityLogs').doc(`log-${bystander.uid}`).get();
    assert.equal(bystanderLog.get('actor.email'), bystander.email);
    assert.equal(bystanderLog.get('summary'), `${bystander.email} changed the menu`);
  });

  // ------------------------------------------------------------ rules
  await group('rules: jobs, records, locks and fault switches closed to owner and admin; cost ledger admin-read only; reset marker read-only for its owner', async () => {
    const user = await createUser('rules');
    const token = await signIn(user.email, user.password);
    assert.equal((await start(token, 'geuttun', requestId())).result?.status, 'completed');
    const owner = clientDb(user.uid);
    const admin = clientDb('rules-admin-' + randomUUID(), { admin: true, role: 'admin' });
    const hash = uidHash(user.uid);
    for (const [store, label] of [[owner, 'owner'], [admin, 'admin']]) {
      await denied(client.getDoc(client.doc(store, engine.DELETION_JOBS, hash)), `${label} cannot read jobs`);
      await denied(client.setDoc(client.doc(store, engine.DELETION_JOBS, hash), { status: 'completed' }), `${label} cannot write jobs`);
      await denied(client.getDocs(client.collection(store, engine.DELETION_RECORDS)), `${label} cannot list records`);
      await denied(client.setDoc(client.doc(store, engine.DELETION_RECORDS, 'x'), { uidHash: hash }), `${label} cannot write records`);
      await denied(client.setDoc(client.doc(store, engine.DELETION_TEST_FAULTS, hash), { stage: 'auth' }), `${label} cannot write fault switches`);
      await denied(client.getDoc(client.doc(store, LOCKS, user.uid)), `${label} cannot read locks`);
      await denied(client.deleteDoc(client.doc(store, LOCKS, user.uid)), `${label} cannot remove a lock`);
      await denied(client.setDoc(client.doc(store, LEDGER, 'x'), { uid: 'x' }), `${label} cannot write the ledger`);
    }
    await denied(client.getDocs(client.collection(owner, LEDGER)), 'owner cannot read the ledger');
    await client.getDocs(client.query(client.collection(admin, LEDGER), client.limit(1)));
    const marker = client.doc(owner, 'users', user.uid, 'accountState', 'geuttunReset');
    assert.ok((await client.getDoc(marker)).exists(), 'owner reads the reset marker');
    await denied(client.setDoc(marker, { resetAt: 0 }), 'owner cannot write the marker');
    await denied(client.deleteDoc(marker), 'owner cannot delete the marker');
    await denied(client.getDoc(client.doc(admin, 'users', user.uid, 'accountState', 'geuttunReset')), 'admin cannot read the marker');
  });

  // Last: it swaps the emulator's rules while it runs (and puts them back).
  await group('그뚠 reset generation: rules matrix (SDK, REST, Admin), A1 mode, rules before the change, the web SDK offline queue across a reset (scripts/verify-geuttun-reset-generation-emulator.mjs)', async () => {
    const run = spawnSync(process.execPath, [path.join(root, 'scripts/verify-geuttun-reset-generation-emulator.mjs')], { stdio: 'inherit', env: process.env });
    assert.equal(run.status, 0, 'see the groups above');
  });

  const failed = results.filter((one) => !one.ok);
  console.log(`\n${failed.length ? 'FAIL' : 'PASS'} ${results.length - failed.length}/${results.length} account deletion groups on Auth/Firestore/Storage/Functions emulators (${project}, pppp)`);
  if (failed.length) process.exitCode = 1;
} finally {
  await Promise.all(clients.map((one) => deleteApp(one).catch(() => undefined)));
}
