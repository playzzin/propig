#!/usr/bin/env node
// Account deletion on isolated emulators with synthetic users only (no production project, data or secrets).
// Started by scripts/run-account-deletion-emulator.mjs inside `firebase emulators:exec`.
//
// Checks: whole-account and 그뚠-only deletion through the deployed callable, refusal without a recent
// re-authentication, a failure in the middle and the rerun that finishes it, the same request twice (also in
// parallel), the anonymized records and their retention fields, other users' data left as it was, author fields of
// admin content, the post-deletion sweep and the retention purge, and the Firestore rules for the new collections.
import assert from 'node:assert/strict';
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

const functionsRequire = createRequire(path.join(root, 'functions/package.json'));
const { initializeApp } = functionsRequire('firebase-admin/app');
const { getFirestore, Timestamp } = functionsRequire('firebase-admin/firestore');
const { getAuth } = functionsRequire('firebase-admin/auth');
const { getStorage } = functionsRequire('firebase-admin/storage');
const engine = functionsRequire(path.join(root, 'functions/lib/accountDeletion.js'));
const catalog = functionsRequire(path.join(root, 'functions/lib/shared/accountDeletionCatalog.js'));

const bucketName = `${project}.appspot.com`;
const app = initializeApp({ projectId: project, storageBucket: bucketName }, 'account-deletion-check');
const db = getFirestore(app, 'pppp');
const auth = getAuth(app);
const bucket = getStorage(app).bucket(bucketName);
const DAY = 86_400_000;
const passed = [];
const pass = (label) => { passed.push(label); console.log('PASS ' + label); };

// ---------------------------------------------------------------- helpers
const requestId = () => randomBytes(16).toString('hex');
const uidHash = (uid) => engine.deletionUidHash(uid);

async function signIn(email, password) {
  const response = await fetch(`http://${process.env.FIREBASE_AUTH_EMULATOR_HOST}/identitytoolkit.googleapis.com/v1/accounts:signInWithPassword?key=demo-key`, {
    method: 'POST', headers: { 'content-type': 'application/json' }, body: JSON.stringify({ email, password, returnSecureToken: true }),
  });
  const body = await response.json();
  assert.equal(response.status, 200, JSON.stringify(body));
  refreshTokens.set(body.idToken, body.refreshToken);
  return body.idToken;
}
const refreshTokens = new Map();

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

const start = (token, scope, id) => call(token, { op: 'start', scope, requestId: id, confirmation: catalog.DELETION_CONFIRMATION });

async function count(query) {
  return (await query.count().get()).data().count;
}
const exists = async (ref) => (await ref.get()).exists;
const fileExists = async (name) => (await bucket.file(name).exists())[0];
const near = (timestamp, expectedMs, label) => {
  assert.ok(timestamp instanceof Timestamp, `${label}: expireAt is a Timestamp`);
  assert.ok(Math.abs(timestamp.toMillis() - expectedMs) < 10 * 60_000, `${label}: expireAt ${timestamp.toDate().toISOString()} near ${new Date(expectedMs).toISOString()}`);
};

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
  const geuttunOnly = await createUser('geuttun');
  const whole = await createUser('whole');
  const parallel = await createUser('parallel');
  for (const user of [bystander, geuttunOnly, whole, parallel]) await seed(user);
  const bystanderBefore = await snapshotOf(bystander.uid);
  assert.ok(Object.values(bystanderBefore).every((value) => value > 0), 'bystander has data everywhere: ' + JSON.stringify(bystanderBefore));

  // ------------------------------------------------------------ refusals
  const wholeToken = await signIn(whole.email, whole.password);
  const now = Math.floor(Date.now() / 1000);
  let response = await call(null, { op: 'status' });
  assert.equal(response.error?.status, 'UNAUTHENTICATED', 'signed out');
  response = await start(withAuthTime(wholeToken, now - 3600), 'account', requestId());
  assert.equal(response.error?.status, 'UNAUTHENTICATED', 'stale sign-in: ' + JSON.stringify(response));
  assert.equal(response.error?.details?.reason, 'reauth-required');
  response = await call(wholeToken, { op: 'start', scope: 'account', requestId: requestId(), confirmation: '삭 제' });
  assert.equal(response.error?.status, 'INVALID_ARGUMENT', 'wrong confirmation');
  response = await call(wholeToken, { op: 'start', scope: 'everything', requestId: requestId(), confirmation: '삭제' });
  assert.equal(response.error?.status, 'INVALID_ARGUMENT', 'unknown scope');
  assert.deepEqual(await snapshotOf(whole.uid), bystanderBefore, 'nothing was deleted by refused requests');
  assert.equal(await exists(db.collection(engine.DELETION_JOBS).doc(uidHash(whole.uid))), false, 'no job for refused requests');
  pass('refused: signed out, sign-in older than 5 minutes (reauth-required), wrong confirmation, unknown scope; nothing changed');

  // ------------------------------------------------------------ 그뚠 데이터만 지우기
  const geuttunToken = await signIn(geuttunOnly.email, geuttunOnly.password);
  const geuttunRequest = requestId();
  response = await start(geuttunToken, 'geuttun', geuttunRequest);
  assert.equal(response.result?.status, 'completed', JSON.stringify(response));
  assert.deepEqual(response.result.stagesDone, ['drain', 'documents', 'storage']);
  assert.equal(await geuttunRemaining(geuttunOnly.uid), 0, '그뚠 data removed');
  const kept = await snapshotOf(geuttunOnly.uid);
  assert.deepEqual({ storyboards: kept.storyboards, preferences: kept.preferences, user: kept.user, bookmarks: kept.bookmarks, drive: kept.drive, logs: kept.logs, budgets: kept.budgets, files: kept.files, auth: kept.auth },
    { storyboards: 1, preferences: 1, user: 1, bookmarks: 1, drive: 1, logs: 1, budgets: 1, files: 2, auth: 1 }, '그뚠-only keeps the account and other sites');
  const reset = await db.doc(`users/${geuttunOnly.uid}/accountState/geuttunReset`).get();
  assert.ok(reset.exists && reset.get('resetAt') instanceof Timestamp && reset.get('requestId') === geuttunRequest, 'reset marker for devices');
  const geuttunRecord = await db.collection(engine.DELETION_RECORDS).doc(engine.deletionRecordId(uidHash(geuttunOnly.uid), geuttunRequest)).get();
  assert.ok(geuttunRecord.exists);
  assert.deepEqual(Object.keys(geuttunRecord.data()).sort(), ['completedAt', 'expireAt', 'requestedAt', 'uidHash']);
  assert.equal(geuttunRecord.get('uidHash'), uidHash(geuttunOnly.uid));
  assert.ok(!JSON.stringify(geuttunRecord.data()).includes(geuttunOnly.uid), 'record holds no uid');
  near(geuttunRecord.get('expireAt'), geuttunRecord.get('completedAt').toMillis() + 3 * 365 * DAY, 'deletion record (3 years)');
  assert.equal(await exists(db.collection(engine.DELETION_JOBS).doc(uidHash(geuttunOnly.uid))), false, 'job removed');
  response = await start(geuttunToken, 'geuttun', geuttunRequest);
  assert.equal(response.result?.status, 'completed', 'same request again answers completed');
  assert.equal(await count(db.collection(engine.DELETION_RECORDS).where('uidHash', '==', uidHash(geuttunOnly.uid))), 1, 'one record');
  pass('그뚠-only: every 그뚠 path removed, account/other sites/files kept, reset marker, record = uid hash + times (3 years), same request twice is a no-op');

  // ------------------------------------------------------------ parallel duplicate
  const parallelToken = await signIn(parallel.email, parallel.password);
  const parallelRequest = requestId();
  const both = await Promise.all([start(parallelToken, 'geuttun', parallelRequest), start(parallelToken, 'geuttun', parallelRequest)]);
  for (const one of both) assert.ok(['completed', 'running'].includes(one.result?.status), JSON.stringify(one));
  let settled = both.some((one) => one.result.status === 'completed');
  for (let attempt = 0; !settled && attempt < 20; attempt += 1) {
    await new Promise((resolve) => setTimeout(resolve, 1000));
    settled = (await start(parallelToken, 'geuttun', parallelRequest)).result?.status === 'completed';
  }
  assert.ok(settled, 'parallel request settles');
  assert.equal(await geuttunRemaining(parallel.uid), 0);
  assert.equal(await count(db.collection(engine.DELETION_RECORDS).where('uidHash', '==', uidHash(parallel.uid))), 1, 'one record for two parallel calls');
  pass('the same request sent twice in parallel: one run (lease), the other answers running then completed; one record');

  // ------------------------------------------------------------ whole account: admin content and ledgers
  const other = bystander.uid;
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
    action: 'role', actor: { uid: 'synthetic-operator', email: 'operator@example.test' }, target: { type: 'user', id: whole.uid, label: whole.email, path: `/admin/users/${whole.uid}` },
  });
  const policyKey = createHash('sha256').update(whole.uid).digest('hex');
  seedAdmin.set(db.collection('aiBudgetPolicies').doc(policyKey), { uid: whole.uid, dailyLimitUsd: 5, updatedBy: other });
  seedAdmin.set(db.collection('aiBudgetPolicies').doc(policyKey).collection('audit').doc('a1'), { uid: whole.uid, actor: other, operation: 'image-budget-policy-update' });
  const otherPolicy = createHash('sha256').update(other).digest('hex');
  seedAdmin.set(db.collection('aiBudgetPolicies').doc(otherPolicy), { uid: other, dailyLimitUsd: 3, updatedBy: whole.uid });
  seedAdmin.set(db.collection('aiBudgetPolicies').doc(otherPolicy).collection('audit').doc('a2'), { uid: other, actor: whole.uid });
  const reservation = db.collection('aiOperationReservations').doc(`op-${whole.uid}`);
  seedAdmin.set(reservation, {
    uid: whole.uid, operation: 'image-generation', status: 'completed', reservedUsd: 0.04, budgetSettled: true,
    result: { success: true, images: [{ url: 'data:synthetic' }] }, resultStoragePath: `ai-operation-results/${whole.uid}.json.gz`, resultSha256: 'f'.repeat(64),
    updatedAt: Timestamp.fromMillis(Date.now() - DAY),
  });
  seedAdmin.set(reservation.collection('resultChunks').doc('000'), { index: 0, data: 'AAAA' });
  // In flight: a video job a worker holds, so the first call waits for it.
  seedAdmin.set(db.collection('video_studio_jobs').doc(`job-running-${whole.uid}`), { userId: whole.uid, status: 'running', leaseExpiresAt: Timestamp.fromMillis(Date.now() + 10 * 60_000) });
  seedAdmin.set(db.collection('video_studio_jobs').doc(`job-queued-${whole.uid}`), { userId: whole.uid, status: 'queued' });
  await seedAdmin.commit();
  await bucket.file(`ai-operation-results/${whole.uid}.json.gz`).save(Buffer.from('synthetic'), { resumable: false });

  const wholeRequest = requestId();
  response = await start(wholeToken, 'account', wholeRequest);
  assert.equal(response.result?.status, 'waiting', JSON.stringify(response));
  assert.equal(response.result.stage, 'drain');
  assert.ok(response.result.retryAfterSeconds > 0);
  const runningJob = await db.collection('video_studio_jobs').doc(`job-running-${whole.uid}`).get();
  assert.ok(runningJob.get('cancelRequestedAt'), 'running job asked to stop');
  assert.equal((await db.collection('video_studio_jobs').doc(`job-queued-${whole.uid}`).get()).get('status'), 'canceled', 'queued job canceled');
  assert.equal(await count(db.collection('users').doc(whole.uid).collection('stickyNotes')), 1, 'nothing deleted while waiting');
  response = await call(wholeToken, { op: 'status' });
  assert.equal(response.result?.job?.status, 'waiting');
  assert.equal(response.result.job.requestId, wholeRequest, 'status lets the screen continue after a reload');
  pass('in-flight work: queued video job canceled, running job asked to stop, deletion waits (status waiting, retryAfter) before deleting anything');

  // The worker stops; now fail on purpose after the documents stage.
  await db.collection('video_studio_jobs').doc(`job-running-${whole.uid}`).update({ status: 'canceled' });
  await db.collection(engine.DELETION_TEST_FAULTS).doc(uidHash(whole.uid)).set({ stage: 'storage' });
  response = await start(wholeToken, 'account', requestId());
  assert.equal(response.error?.details?.reason, 'another-request', 'a second request while one is open is refused');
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
  assert.equal(failedJob.get('failedStage'), 'storage');
  assert.ok(!JSON.stringify(failedJob.data()).includes(whole.uid), 'job holds the uid hash only');
  pass('failure in the middle: stopped at storage with drain+documents recorded, files and Auth user untouched, job holds no uid; another request or another scope refused');

  // A stale token cannot continue; the same sign-in can.
  response = await start(withAuthTime(wholeToken, now - 3600), 'account', wholeRequest);
  assert.equal(response.error?.details?.reason, 'reauth-required', 'continuing needs the sign-in that started it');
  await db.collection(engine.DELETION_TEST_FAULTS).doc(uidHash(whole.uid)).delete();
  response = await start(wholeToken, 'account', wholeRequest);
  assert.equal(response.result?.status, 'completed', JSON.stringify(response));
  assert.deepEqual(response.result.stagesDone, ['drain', 'documents', 'storage', 'auth']);
  pass('rerun of the same request continues from storage and completes (older sign-in refused)');

  // Removed
  await assert.rejects(auth.getUser(whole.uid), (error) => error.code === 'auth/user-not-found', 'Auth user deleted');
  const refreshed = await refresh(wholeToken);
  assert.equal(refreshed.status, 400);
  // Production answers USER_NOT_FOUND; the Auth emulator drops the refresh token with the user (INVALID_REFRESH_TOKEN).
  assert.match(refreshed.body.error?.message ?? '', /^(USER_NOT_FOUND|INVALID_REFRESH_TOKEN)/, 'the token refresh fails');
  const looked = await lookup(wholeToken);
  assert.equal(looked.status, 400);
  assert.match(looked.body.error?.message ?? '', /^USER_NOT_FOUND/, 'the lookup confirms the deletion');
  assert.equal((await lookup(geuttunToken)).status, 200, '그뚠-only account still found');
  assert.equal((await refresh(geuttunToken)).status, 200, '그뚠-only keeps the session');
  assert.equal(await exists(db.collection('users').doc(whole.uid)), false);
  assert.equal(await geuttunRemaining(whole.uid), 0);
  for (const [collection, field] of [['bookmarks', 'userId'], ['driveItems', 'ownerId'], ['ai_generations', 'userId'], ['video_studio_jobs', 'userId'], ['serverRateLimits', 'uid'], ['memoReminderJobs', 'userId']]) {
    assert.equal(await count(db.collection(collection).where(field, '==', whole.uid)), 0, `${collection} removed`);
  }
  assert.equal(await exists(db.collection('admins').doc(whole.uid)), false);
  assert.equal(await exists(db.collection('userAccess').doc(whole.uid)), false);
  assert.equal(await exists(db.collection('onboardingInvitations').doc('received')), false, 'received invitation removed');
  for (const name of [`users/${whole.uid}/storyboards/s1/images/a.png`, `drive/${whole.uid}/doc.txt`, `ai_generations/${whole.uid}/g.png`, `video_studio/${whole.uid}/p1/clip.mp4`, `ai-operation-results/${whole.uid}.json.gz`]) {
    assert.equal(await fileExists(name), false, `${name} deleted`);
  }
  pass('device signal: after the whole-account deletion the token refresh fails and accounts:lookup answers USER_NOT_FOUND; both still work after 그뚠-only');
  pass('whole account: Auth user, users/{uid} tree, top-level owned documents, invitations to them, admin/access entries, rate limits, all Storage folders and the stored AI result file deleted');

  // Anonymized and kept, with retention
  const completedAt = Date.now();
  const log = await db.collection('activityLogs').doc(`log-${whole.uid}`).get();
  assert.equal(log.get('actor.uid'), catalog.DELETED_USER);
  assert.equal(log.get('actor.email'), null);
  assert.equal(log.get('userAgent'), null);
  assert.equal(log.get('action'), 'update', 'log content kept');
  near(log.get('expireAt'), completedAt + 365 * DAY, 'activity log (1 year)');
  const about = await db.collection('activityLogs').doc('about-whole').get();
  assert.deepEqual([about.get('target.id'), about.get('target.label'), about.get('target.path')], [catalog.DELETED_USER, null, null]);
  assert.equal(about.get('actor.uid'), 'synthetic-operator', 'the acting admin stays');
  const budget = await db.collection('aiDailyBudgets').doc(`budget-${whole.uid}`).get();
  assert.equal(budget.get('uid'), catalog.DELETED_USER);
  assert.equal(budget.get('spentUsd'), 0.12, 'amount kept');
  near(budget.get('expireAt'), completedAt + 5 * 365 * DAY, 'AI daily budget (5 years)');
  const op = await reservation.get();
  assert.equal(op.get('uid'), catalog.DELETED_USER);
  assert.equal(op.get('reservedUsd'), 0.04);
  for (const field of ['result', 'resultStoragePath', 'resultSha256', 'accountDeletionFiles']) assert.equal(op.get(field), undefined, `${field} removed`);
  assert.equal(await count(reservation.collection('resultChunks')), 0, 'result chunks removed');
  near(op.get('expireAt'), completedAt + 5 * 365 * DAY, 'AI reservation (5 years)');
  const policy = await db.collection('aiBudgetPolicies').doc(policyKey).get();
  assert.equal(policy.get('uid'), catalog.DELETED_USER);
  near(policy.get('expireAt'), completedAt + 5 * 365 * DAY, 'budget policy (5 years)');
  assert.equal((await policy.ref.collection('audit').doc('a1').get()).get('uid'), catalog.DELETED_USER);
  pass('kept and anonymized: activity log uid→deleted-user, email/userAgent null, expireAt +1y; logs about them anonymized; AI daily budget, reservation (result, chunks, file removed) and budget policy+audit uid→deleted-user, amounts kept, expireAt +5y');

  // Author fields (inventory 3-1)
  const board = await db.collection('corpProjectBoards').doc('corp').get();
  assert.deepEqual([board.get('updatedBy'), board.get('updatedByEmail')], [catalog.DELETED_USER, null]);
  const artifact = await db.collection('managedArtifacts').doc('art1').get();
  assert.deepEqual(artifact.get('createdBy'), { uid: catalog.DELETED_USER, email: null, displayName: null });
  assert.equal(artifact.get('updatedBy.uid'), other, 'another author stays');
  assert.equal((await db.collection('menuSettings').doc('sites').get()).get('updatedBy'), catalog.DELETED_USER);
  assert.equal((await db.collection('system_settings').doc('ai').get()).get('updatedBy'), catalog.DELETED_USER, 'email-string author replaced');
  assert.equal((await db.collection('userAccess').doc(other).get()).get('updatedBy'), catalog.DELETED_USER);
  assert.equal((await db.collection('onboardingInvitations').doc('sent').get()).get('createdBy'), catalog.DELETED_USER);
  const otherPolicySnapshot = await db.collection('aiBudgetPolicies').doc(otherPolicy).get();
  assert.equal(otherPolicySnapshot.get('updatedBy'), catalog.DELETED_USER);
  assert.equal(otherPolicySnapshot.get('uid'), other, "the other user's policy stays theirs");
  assert.equal(otherPolicySnapshot.get('expireAt'), undefined, "the other user's policy does not expire");
  assert.equal((await otherPolicySnapshot.ref.collection('audit').doc('a2').get()).get('actor'), catalog.DELETED_USER);
  pass('admin content kept with author anonymized: project board (uid+email), managed artifact {uid,email,displayName}, menu, AI settings (email string), user access, sent invitation, budget policy and audit on other accounts');

  // Record and idempotency after the Auth user is gone
  const record = await db.collection(engine.DELETION_RECORDS).doc(engine.deletionRecordId(uidHash(whole.uid), wholeRequest)).get();
  assert.deepEqual(Object.keys(record.data()).sort(), ['completedAt', 'expireAt', 'requestedAt', 'uidHash']);
  near(record.get('expireAt'), record.get('completedAt').toMillis() + 3 * 365 * DAY, 'deletion record (3 years)');
  response = await start(wholeToken, 'account', wholeRequest);
  assert.equal(response.result?.status, 'completed', 'the same request after the deletion answers completed');
  response = await start(wholeToken, 'account', requestId());
  assert.equal(response.error?.status, 'NOT_FOUND', 'a new request for a deleted account is refused');
  assert.equal(await count(db.collection(engine.DELETION_RECORDS).where('uidHash', '==', uidHash(whole.uid))), 1);
  pass('record = uid hash + times, expireAt +3y; the same request after Auth deletion answers completed, a new one is refused');

  // Bystander untouched
  assert.deepEqual(await snapshotOf(bystander.uid), bystanderBefore, 'bystander unchanged');
  const bystanderLog = await db.collection('activityLogs').doc(`log-${bystander.uid}`).get();
  assert.equal(bystanderLog.get('actor.email'), bystander.email);
  assert.equal(bystanderLog.get('expireAt'), undefined);
  pass("other users' data, files, logs, budgets and Auth unchanged");

  // ------------------------------------------------------------ sweep and retention purge (scheduled function logic)
  const late = db.collection('users').doc(whole.uid).collection('devices').doc('f'.repeat(32));
  await late.set({ name: 'late heartbeat' }); // a device whose ID token was still valid
  const job = await db.collection(engine.DELETION_JOBS).doc(uidHash(whole.uid)).get();
  assert.equal(job.get('phase'), 'sweep');
  const storage = { bucket: () => bucket };
  const early = engine.createAccountDeletion({ db, auth, ...storage, now: () => Date.now() + 10 * 60_000 });
  assert.equal(await early.sweepDeletedAccounts(), 0, 'not before the token lifetime has passed');
  const later = engine.createAccountDeletion({ db, auth, ...storage, now: () => Date.now() + 2 * 3_600_000 });
  assert.equal(await later.sweepDeletedAccounts(), 1);
  assert.equal(await exists(late), false, 'late device write removed');
  assert.equal(await exists(job.ref), false, 'job with the uid forgotten after the sweep');
  pass('hourly sweep: after the 65-minute token window removes a late device write, then deletes the job holding the uid');

  const purgeAt = (years) => engine.createAccountDeletion({ db, auth, ...storage, now: () => Date.now() + years * 365 * DAY + DAY });
  await purgeAt(1).purgeExpired();
  assert.equal(await exists(db.collection('activityLogs').doc(`log-${whole.uid}`)), false, 'activity log purged after 1 year');
  assert.equal(await exists(db.collection('aiDailyBudgets').doc(`budget-${whole.uid}`)), true, 'ledger kept after 1 year');
  assert.equal(await exists(record.ref), true, 'record kept after 1 year');
  await purgeAt(3).purgeExpired();
  assert.equal(await exists(record.ref), false, 'deletion record purged after 3 years');
  assert.equal(await exists(db.collection('aiDailyBudgets').doc(`budget-${whole.uid}`)), true, 'ledger kept after 3 years');
  await purgeAt(5).purgeExpired();
  assert.equal(await exists(db.collection('aiDailyBudgets').doc(`budget-${whole.uid}`)), false, 'ledger purged after 5 years');
  assert.equal(await exists(reservation), false);
  assert.equal(await exists(db.collection('aiBudgetPolicies').doc(policyKey)), false);
  assert.equal(await count(db.collection('aiBudgetPolicies').doc(policyKey).collection('audit')), 0, 'policy audit purged with it');
  assert.equal(await exists(db.collection('activityLogs').doc(`log-${bystander.uid}`)), true, 'records without expireAt stay');
  assert.equal(await exists(db.collection('aiBudgetPolicies').doc(otherPolicy)), true);
  pass('retention purge: activity log after 1 year, deletion record after 3 years, AI ledger (with subcollections) after 5 years; records without expireAt stay');

  // ------------------------------------------------------------ rules
  const owner = clientDb(geuttunOnly.uid);
  const admin = clientDb('rules-admin-' + randomUUID(), { admin: true, role: 'admin' });
  const hash = uidHash(geuttunOnly.uid);
  for (const [store, label] of [[owner, 'owner'], [admin, 'admin']]) {
    await denied(client.getDoc(client.doc(store, engine.DELETION_JOBS, hash)), `${label} cannot read jobs`);
    await denied(client.setDoc(client.doc(store, engine.DELETION_JOBS, hash), { status: 'completed' }), `${label} cannot write jobs`);
    await denied(client.getDocs(client.collection(store, engine.DELETION_RECORDS)), `${label} cannot list records`);
    await denied(client.setDoc(client.doc(store, engine.DELETION_RECORDS, 'x'), { uidHash: hash }), `${label} cannot write records`);
    await denied(client.setDoc(client.doc(store, engine.DELETION_TEST_FAULTS, hash), { stage: 'auth' }), `${label} cannot write fault switches`);
  }
  const marker = client.doc(owner, 'users', geuttunOnly.uid, 'accountState', 'geuttunReset');
  assert.ok((await client.getDoc(marker)).exists(), 'owner reads the reset marker');
  await denied(client.setDoc(marker, { resetAt: 0 }), 'owner cannot write the marker');
  await denied(client.deleteDoc(marker), 'owner cannot delete the marker');
  await denied(client.getDoc(client.doc(admin, 'users', geuttunOnly.uid, 'accountState', 'geuttunReset')), 'admin cannot read the marker');
  pass('rules: deletion jobs, records and fault switches closed to owner and admin; reset marker read-only for its owner');

  console.log(`\nPASS ${passed.length} account deletion groups on Auth/Firestore/Storage/Functions emulators (${project}, pppp)`);
} finally {
  await Promise.all(clients.map((one) => deleteApp(one).catch(() => undefined)));
}
