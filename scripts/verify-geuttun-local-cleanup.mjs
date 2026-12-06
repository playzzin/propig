#!/usr/bin/env node
// Browser side of account deletion and the 그뚠 reset, without a browser or Firebase:
// - clearLocalAccountData (src/app/propig/_lib/geuttunLocalData.ts) removes exactly the listed 그뚠 keys of one
//   account for "그뚠 데이터만 지우기", and for a whole-account deletion also that account's other keys. Other
//   products' drafts (emoticon studio, storyboard presets, career application), other accounts, guests and device
//   settings stay.
// - resetDecision (src/app/propig/_lib/geuttunResetGuard.ts) never lets work queued before a newer reset upload.
//   node scripts/verify-geuttun-local-cleanup.mjs
import assert from 'node:assert/strict';
import { existsSync } from 'node:fs';
import { readFile } from 'node:fs/promises';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import ts from 'typescript';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');

async function load(file, modules = {}) {
  // "Before" runs of a fix: GUARD_SOURCE replaces the guard; SOURCE_ROOT reads every module that exists there from
  // another checkout (for example a worktree of the reviewed commit).
  const other = process.env.SOURCE_ROOT ? path.join(process.env.SOURCE_ROOT, file) : null;
  const source = file.endsWith('geuttunResetGuard.ts') && process.env.GUARD_SOURCE
    ? await readFile(process.env.GUARD_SOURCE, 'utf8')
    : await readFile(other && existsSync(other) ? other : path.join(root, file), 'utf8');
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

// The page generation fence (geuttunWriteGuard) is shared by the local data module and the reset guard.
const writeGuard = await load('src/app/propig/_lib/geuttunWriteGuard.ts');
const local = await load('src/app/propig/_lib/geuttunLocalData.ts', { './geuttunWriteGuard': writeGuard });
// The server marker as the guard reads it (getDocFromServer). Counts reads.
const server = { marker: null, reads: 0 };
const firestoreStub = {
  doc: (_db, ...parts) => parts.join('/'),
  async getDocFromServer() {
    server.reads += 1;
    await new Promise((resolve) => setTimeout(resolve, 5));
    const marker = server.marker;
    return { exists: () => marker !== null, get: (field) => (marker ?? {})[field] };
  },
};
// The 그뚠 question records held copies (deletedAccounts, which reads accountGoneSignal).
const questions = await load('src/app/propig/_lib/deletedAccounts.ts', {
  './accountGoneSignal': await load('src/app/propig/_lib/accountGoneSignal.ts'),
});
const guard = await load('src/app/propig/_lib/geuttunResetGuard.ts', {
  './geuttunWriteGuard': writeGuard,
  './geuttunLocalData': local, './deletedAccounts': questions, '@/firebase/config': { db: {} }, 'firebase/firestore': firestoreStub,
});

const uid = 'syntheticUidA0123456789abcd';
const other = 'syntheticUidB0123456789abcd';
const enc = encodeURIComponent;
const geuttunKeysOf = (owner) => [
  `propig:installed-apps:v1:user:${enc(owner)}`, `sticky_notes:v1:${owner}`, `sticky_notes:v1:${owner}:recovery`,
  `sticky_notes:tag_colors:v1:${owner}`, `propig:doodle-pad:${owner}:v1`, `propig:calculator:${owner}:v1`,
  `propig-smart-memo:v1:${owner}`, `geuttun.device.android.${owner}`, `geuttun-local-memo:v1:account:${enc(owner)}:memo1`,
  `geuttun-memo-draft:v1:${enc(owner)}:memo1`, `geuttun-todo:v1:${enc(owner)}:tasks`,
];
const otherProducts = [
  'propig:semi-auto-emoticon-studio:v1', 'propig:semi-auto-emoticon-studio:recovery:1700000000000', 'propig:emoticon-projects:v1',
  'propig-career-application-draft-v2', 'propig.pc-widgets.weather.station.v1', 'propig:widget-layout:v1', 'propig-memos:default-view',
  'todo-list:default-view', 'habit-tracker:daily-record-layout', 'sticky_notes:v1:anonymous', 'propig:calculator:guest:v1',
  'geuttun-local-memo:v1:guest:memo1', 'geuttun-reset-seen:v1:' + enc(uid),
];
const accountOwnedElsewhere = [`propig:storyboard-planning-presets:v1:${enc(uid)}`, `propig:emoticon-operations:v1:${uid}:project1`];

function fill() {
  const storage = new MemoryStorage();
  for (const key of [...geuttunKeysOf(uid), ...geuttunKeysOf(other), ...otherProducts, ...accountOwnedElsewhere,
    `propig:storyboard-planning-presets:v1:${enc(other)}`]) storage.setItem(key, '1');
  return storage;
}

globalThis.sessionStorage = new MemoryStorage();
// No IndexedDB here: records are skipped. The browser check covers them.
let storage = fill();
globalThis.localStorage = storage;
let result = await local.clearLocalAccountData('geuttun', uid);
assert.deepEqual(result.failed, []);
assert.equal(result.removedKeys, geuttunKeysOf(uid).length);
assert.deepEqual(storage.keys(), [...geuttunKeysOf(other), ...otherProducts, ...accountOwnedElsewhere,
  `propig:storyboard-planning-presets:v1:${enc(other)}`].sort(), '그뚠 only: just this account\'s 그뚠 keys');
console.log(`PASS 그뚠 only: ${result.removedKeys} listed keys of the account removed; emoticon drafts, storyboard presets, career draft, other accounts, guests and device settings kept`);

storage = fill();
globalThis.localStorage = storage;
result = await local.clearLocalAccountData('account', uid);
assert.deepEqual(result.failed, []);
assert.deepEqual(storage.keys(), [...geuttunKeysOf(other), ...otherProducts.filter((key) => !key.includes(enc(uid))),
  `propig:storyboard-planning-presets:v1:${enc(other)}`].sort(), 'whole account: every key of that account, nothing else');
console.log('PASS whole account: the account\'s 그뚠 keys and its other per-account keys removed; other accounts, shared drafts, guests and device settings kept');

globalThis.localStorage = { get length() { throw new Error('blocked'); } };
result = await local.clearLocalAccountData('geuttun', uid);
assert.deepEqual(result.failed, ['localStorage'], 'a storage that cannot be read is reported, not claimed as cleared');
console.log('PASS unreadable storage is reported as not cleared');

const { resetDecision } = guard;
assert.equal(resetDecision(null, null, true), 'none', 'never reset');
assert.equal(resetDecision(1000, 1000, true), 'none', 'already applied');
assert.equal(resetDecision(1000, 2000, true), 'none', 'older than the applied one');
assert.equal(resetDecision(2000, 1000, false), 'discard', 'newer reset: drop (nothing queued is still a newer generation)');
assert.equal(resetDecision(2000, 1000, true), 'discard', 'newer reset drops queued work');
assert.equal(resetDecision(2000, null, false), 'record', 'first sight with nothing queued only records');
assert.equal(resetDecision(2000, null, true), 'discard', 'first sight with queued work cannot tell old from new: drop');
console.log('PASS reset generation: work queued before a newer reset is never uploaded; an applied generation keeps new work');

// ---- reset guard against a changing server (Codex recheck of 0e6e816) --------------------------------------------
{
  const userC = 'syntheticUidC0123456789abcd';
  const timestamp = (ms) => ({ toMillis: () => ms });
  globalThis.localStorage = fill();
  globalThis.localStorage.setItem(`geuttun-local-memo:v1:account:${enc(userC)}:m1`, 'queued');
  server.marker = null;
  assert.equal(await guard.applyGeuttunReset(userC, () => true), false, 'no reset yet');
  server.marker = { resetAt: timestamp(Date.now()) };
  assert.equal(await guard.applyGeuttunReset(userC, () => true), true, 'a reset right after the previous check is not hidden by a cache');
  assert.equal(globalThis.localStorage.getItem(`geuttun-local-memo:v1:account:${enc(userC)}:m1`), null, 'queued memo dropped');
  console.log('PASS late reset: a reset made after the previous check is found by the next upload pass (no time cache)');

  const userD = 'syntheticUidD0123456789abcd';
  server.marker = { resetAt: timestamp(Date.now()) };
  const both = await Promise.all([guard.applyGeuttunReset(userD, () => true), guard.applyGeuttunReset(userD, () => true)]);
  assert.deepEqual(both, [true, true], 'every caller waiting on the same check learns that work was discarded');
  console.log('PASS concurrent callers: both callers that waited on one check get its discard result');

  if (typeof guard.assertNoNewerReset === 'function') {
    const userE = 'syntheticUidE0123456789abcd';
    server.marker = null;
    await guard.applyGeuttunReset(userE, () => false);
    assert.doesNotThrow(() => guard.assertNoNewerReset(userE, undefined), 'no marker at write time');
    assert.throws(() => guard.assertNoNewerReset(userE, timestamp(Date.now() + 1000)), (error) => error.name === 'GeuttunResetPending', 'a reset newer than the applied one aborts the write');
    console.log('PASS write-time check: a reset read inside the write transaction aborts a write the pass already approved');
  } else {
    assert.fail('write-time check (assertNoNewerReset) is missing');
  }
}

// ---- account-bound end of the deletion screen ---------------------------------------------------------------------
{
  const client = await load('src/app/propig/account-deletion/accountDeletionClient.ts', {
    './accountDeletionCatalog': { DELETION_CONFIRMATION: '삭제' }, '../_lib/mobileDashboardWidget': { getDashboardPlatform: () => 'web' },
    '../_lib/geuttunLocalData': local,
  });
  assert.ok(client.boundJobFor && client.finishDeviceCleanup, 'account-bound helpers exist');
  const job = { status: 'failed', scope: 'account', requestId: 'r', stage: 'storage', stagesDone: [] };
  assert.equal(client.boundJobFor({ uid: 'A', job }, 'A'), job);
  assert.equal(client.boundJobFor({ uid: 'A', job }, 'B'), null, 'a request read for A is never offered to B');
  let current = 'A';
  const calls = [];
  const switched = await client.finishDeviceCleanup({
    scope: 'account', uid: 'A', clear: true, android: true, currentUid: () => current,
    forgetMobile: async (target) => { calls.push('forget:' + target); current = 'B'; return true; }, // B signs in meanwhile
    logout: async () => { calls.push('logout:' + current); },
    clearLocal: async (scope, target) => { calls.push('clear:' + target); return { failed: [] }; },
  });
  assert.deepEqual(calls, ['forget:A', 'clear:A'], "no sign-out of B, only A's copies cleared");
  assert.deepEqual([switched.signedOut, switched.skipped], [false, 'account-changed']);
  current = 'A'; calls.length = 0;
  const normal = await client.finishDeviceCleanup({
    scope: 'account', uid: 'A', clear: false, android: false, currentUid: () => current,
    forgetMobile: async () => true, logout: async () => { calls.push('logout'); current = null; return true; }, clearLocal: async () => ({ failed: [] }),
  });
  assert.deepEqual([calls, normal.signedOut], [['logout'], true], 'A still signed in: A is signed out');
  current = 'B'; calls.length = 0;
  const geuttun = await client.finishDeviceCleanup({
    scope: 'geuttun', uid: 'A', clear: true, android: true, currentUid: () => current,
    forgetMobile: async () => { calls.push('forget'); return true; }, logout: async () => calls.push('logout'), clearLocal: async () => { calls.push('clear'); return { failed: [] }; },
  });
  assert.deepEqual([calls, geuttun.skipped], [[], 'account-changed'], '그뚠 only: nothing runs for another account');
  console.log('PASS account binding: a restored request stays with its account; a switch during the phone cleanup never signs out or clears the new account');
}

// ---- sign-out bound to the deleted session (Codex recheck of b61f6e5, item 3) -------------------------------------
{
  const client = await load('src/app/propig/account-deletion/accountDeletionClient.ts', {
    './accountDeletionCatalog': { DELETION_CONFIRMATION: '삭제' }, '../_lib/mobileDashboardWidget': { getDashboardPlatform: () => 'web' },
    '../_lib/geuttunLocalData': local,
  });
  const { signOutBoundSession } = await load('src/app/propig/_lib/boundSignOut.ts');
  // A browser session: Firebase user objects. A signs in; B replaces A while the native sign-out step of A's logout
  // is still running (another tab or the native app).
  const userA = { uid: 'A' }, userB = { uid: 'B' };
  let signedIn = userA;
  const log = [];
  const steps = [
    async () => { log.push('push-target'); },
    async () => { log.push('native'); signedIn = userB; },
  ];
  const webSignOut = async () => { log.push('signOut:' + signedIn?.uid); signedIn = null; };
  // AuthContext: logoutAccount(uid) is session-bound; the general logout() runs every step and always signs out.
  const logout = async (uid) => uid === undefined
    ? (await steps.reduce((done, step) => done.then(step), Promise.resolve()), await webSignOut(), undefined)
    : signOutBoundSession(signedIn?.uid === uid ? signedIn : null, () => signedIn, steps, webSignOut);
  const result = await client.finishDeviceCleanup({
    scope: 'account', uid: 'A', clear: true, android: false, currentUid: () => signedIn?.uid ?? null,
    forgetMobile: async () => true, logout, clearLocal: async () => ({ failed: [] }),
  });
  assert.equal(signedIn, userB, 'B, who signed in during the native step, stays signed in');
  assert.deepEqual(log, ['push-target', 'native'], 'the web sign-out never ran for B');
  assert.deepEqual([result.signedOut, result.skipped], [false, 'account-changed']);
  signedIn = userA; log.length = 0;
  const calm = await signOutBoundSession(userA, () => signedIn, [async () => log.push('step')], webSignOut);
  assert.deepEqual([calm, signedIn, log], [true, null, ['step', 'signOut:A']], 'no switch: A is signed out');
  console.log('PASS bound sign-out: an account that signs in while the native sign-out of the deleted one runs keeps its web session');

  // Whole-account local cleanup: keys owned exactly by the uid, never keys whose owner merely contains it.
  const short = 'user1', longer = 'user12';
  globalThis.localStorage = new MemoryStorage();
  const ownedShort = [`propig:storyboard-planning-presets:v1:${short}`, `propig:emoticon-operations:v1:${short}:p1`, `sticky_notes:v1:${short}`];
  const ownedLonger = [`propig:storyboard-planning-presets:v1:${longer}`, `propig:emoticon-operations:v1:${longer}:p1`, `sticky_notes:v1:${longer}`, `note-${short}-draft`];
  for (const key of [...ownedShort, ...ownedLonger]) globalThis.localStorage.setItem(key, '1');
  const cleared = await local.clearLocalAccountData('account', short);
  assert.deepEqual(cleared.failed, []);
  assert.deepEqual(globalThis.localStorage.keys(), [...ownedLonger].sort(), 'only keys owned by user1 go; user12 keys stay');
  console.log('PASS exact owner keys: a whole-account cleanup of one uid leaves keys of a uid that contains it');
}

// ---- generation pinned when the edit was queued (Codex recheck of b61f6e5, item 1) --------------------------------
{
  const uidF = 'syntheticUidF0123456789abcd';
  const timestamp = (ms) => ({ toMillis: () => ms });
  globalThis.localStorage = new MemoryStorage();
  assert.equal(typeof guard.assertQueuedGeneration, 'function', 'write check against the generation pinned on the edit');
  const queuedUnder = guard.queuedResetGeneration(uidF); // null: no reset applied when the edit was queued
  const resetAt = Date.now();
  // Another tab applies the reset meanwhile: the shared "applied" value is now the new generation.
  globalThis.localStorage.setItem('geuttun-reset-seen:v1:' + encodeURIComponent(uidF), String(resetAt));
  assert.doesNotThrow(() => guard.assertNoNewerReset(uidF, timestamp(resetAt)), 'the shared value alone no longer sees the reset');
  assert.throws(() => guard.assertQueuedGeneration(uidF, timestamp(resetAt), queuedUnder), (error) => error.name === 'GeuttunResetPending',
    'the edit queued before it is still refused');
  assert.doesNotThrow(() => guard.assertQueuedGeneration(uidF, timestamp(resetAt), guard.queuedResetGeneration(uidF)), 'an edit queued after it goes');
  console.log('PASS pinned generation: an edit queued before a reset another tab applied is refused at write time; one queued after it goes');
}

// ---- old rows and an already applied reset (Codex recheck of c43f3c7, item 1) -------------------------------------
{
  const uidG = 'syntheticUidG0123456789abcd';
  const timestamp = (ms) => ({ toMillis: () => ms });
  globalThis.localStorage = fill();
  const resetAt = Date.now();
  globalThis.localStorage.setItem('geuttun-reset-seen:v1:' + encodeURIComponent(uidG), String(resetAt)); // another tab applied it
  assert.throws(() => guard.assertQueuedGeneration(uidG, timestamp(resetAt), undefined), (error) => error.name === 'GeuttunResetPending',
    'an edit from an older version (no generation) is the oldest, not judged by the shared applied value');
  // Refusing it must not touch what was queued after the reset: only the stale edits leave the queue (held).
  const newer = `geuttun-local-memo:v1:account:${enc(uidG)}:after-reset`;
  globalThis.localStorage.setItem(newer, 'queued after the reset');
  let heldAt = null;
  await guard.holdForResetGuard(uidG, resetAt, async (at) => { heldAt = at; return 0; });
  assert.equal(heldAt, resetAt, 'already applied: only the stale entries are held');
  assert.equal(globalThis.localStorage.getItem(newer), 'queued after the reset', 'a newer edit stays');
  // Not applied yet: the copies are sorted; an unsent row is held (never deleted unasked), not left in the journal.
  await guard.holdForResetGuard(uidG, resetAt + 1000, async () => assert.fail('not applied yet: everything is sorted'));
  assert.equal(globalThis.localStorage.getItem(newer), null, 'out of the journal');
  assert.equal(local.readHeldLocal(uidG).find((entry) => entry.key === newer && entry.resetAt === resetAt + 1000)?.value, 'queued after the reset', 'held');
  console.log('PASS old rows and applied resets: an edit without a generation is the oldest; refusing it after another tab applied the reset keeps newer edits');
}

// ---- device cleanup that did not finish (Codex recheck of c43f3c7: process killed) ---------------------------------
{
  const client = await load('src/app/propig/account-deletion/accountDeletionClient.ts', {
    './accountDeletionCatalog': { DELETION_CONFIRMATION: '삭제' }, '../_lib/mobileDashboardWidget': { getDashboardPlatform: () => 'android' },
    '../_lib/geuttunLocalData': local,
  });
  assert.equal(typeof client.resumeLocalCleanup, 'function', 'an unfinished device cleanup can be resumed');
  // The agreements a resume ran, as "scope:uid" (an earlier build returned one record or null).
  const ran = (result) => (Array.isArray(result) ? result : result ? [result] : []).map((entry) => (entry.scope ?? '?') + ':' + entry.uid);
  globalThis.localStorage = new MemoryStorage();
  // The deleted account's cleanup dies half way (tab closed, app killed) after the user agreed.
  await assert.rejects(client.finishDeviceCleanup({
    scope: 'account', uid: 'A', clear: true, android: true, currentUid: () => null,
    forgetMobile: async () => true, logout: async () => true,
    clearLocal: async () => { throw new Error('killed (synthetic)'); },
  }), /killed/);
  const calls = [];
  const resumed = await client.resumeLocalCleanup({
    forgetMobile: async (uid) => { calls.push('phone:' + uid); return true; },
    clearLocal: async (scope, uid) => { calls.push(scope + ':' + uid); return { failed: [] }; },
  });
  assert.deepEqual([ran(resumed).map((entry) => entry.split(':')[1]), calls], [['A'], ['phone:A', 'account:A']], 'the next start clears the recorded account again, phone included');
  assert.deepEqual(ran(await client.resumeLocalCleanup({ forgetMobile: async () => assert.fail('done'), clearLocal: async () => assert.fail('done') })), [],
    'nothing left after it succeeded');
  // A finished cleanup leaves nothing to resume; a failed storage keeps the record for the next start.
  await client.finishDeviceCleanup({ scope: 'account', uid: 'A', clear: true, android: false, currentUid: () => null,
    forgetMobile: async () => true, logout: async () => true, clearLocal: async () => ({ failed: [] }) });
  assert.deepEqual(ran(await client.resumeLocalCleanup({ forgetMobile: async () => true, clearLocal: async () => assert.fail('nothing to resume') })), []);
  await client.finishDeviceCleanup({ scope: 'account', uid: 'A', clear: true, android: false, currentUid: () => null,
    forgetMobile: async () => true, logout: async () => true, clearLocal: async () => ({ failed: ['localStorage'] }) });
  assert.deepEqual(ran(await client.resumeLocalCleanup({ forgetMobile: async () => true, clearLocal: async () => ({ failed: [] }) })).map((entry) => entry.split(':')[1]), ['A']);

  // Codex recheck of 72dadc3 (1): two accounts agree on this browser and both cleanups stop. Both are finished.
  globalThis.localStorage = new MemoryStorage();
  const interrupted = (scope, uid) => client.finishDeviceCleanup({
    scope, uid, clear: true, android: false, currentUid: () => uid,
    forgetMobile: async () => true, logout: async () => true,
    clearLocal: async () => { throw new Error('killed (synthetic)'); },
  }).catch(() => undefined);
  await interrupted('account', 'A');
  await interrupted('account', 'B');
  const both = [];
  await client.resumeLocalCleanup({ forgetMobile: async () => true, clearLocal: async (scope, uid) => { both.push(scope + ':' + uid); return { failed: [] }; } });
  assert.deepEqual(both.sort(), ['account:A', 'account:B'], "the second agreement does not replace the first one's record");

  // Codex recheck of 72dadc3 (2): the same account, a 그뚠-only cleanup still running while a whole-account cleanup
  // records its agreement and stops. The 그뚠-only one finishing must not remove the wider record.
  globalThis.localStorage = new MemoryStorage();
  let releaseGeuttun;
  const geuttunRunning = client.finishDeviceCleanup({
    scope: 'geuttun', uid: 'C', clear: true, android: false, currentUid: () => 'C',
    forgetMobile: async () => true, logout: async () => true,
    clearLocal: () => new Promise((resolve) => { releaseGeuttun = () => resolve({ failed: [] }); }),
  });
  await new Promise((resolve) => setTimeout(resolve, 0));
  await interrupted('account', 'C');
  releaseGeuttun();
  await geuttunRunning;
  const wider = [];
  await client.resumeLocalCleanup({ forgetMobile: async () => true, clearLocal: async (scope, uid) => { wider.push(scope + ':' + uid); return { failed: [] }; } });
  assert.deepEqual(wider, ['account:C'], 'the finished 그뚠-only cleanup removed only its own record; the whole-account one is resumed');
  console.log('PASS cleanup records per agreement: two accounts that both stop are both finished; a narrower cleanup that ends first keeps the wider record of the same account');
  console.log('PASS unfinished device cleanup: a cleanup the user agreed to and that was interrupted or failed is finished on the next start, then forgotten');
}

// ---- native sign-out bridge errors (Codex recheck of 72dadc3, note) ------------------------------------------------
{
  const bridge = await load('src/app/propig/_lib/mobileDashboardWidget.ts', {
    '@/lib/desktopWorkspaceRoute': { isWindowsDashboard: () => false, isWindowsMenuWidget: () => false },
  });
  assert.equal(bridge.isMissingNativeMethod({ code: 'UNIMPLEMENTED', message: 'x' }), true, 'an app without the method: older-app path');
  assert.equal(bridge.isMissingNativeMethod(new Error('"signOutAccount" not implemented on android')), true);
  assert.equal(bridge.isMissingNativeMethod(new Error('FirebaseAuth internal error')), false, 'a failing new method skips the native sign-out');
  // Codex recheck of 1b0094c: an error code decides first; code-less wording counts only when it says "not implemented".
  assert.equal(bridge.isMissingNativeMethod(Object.assign(new Error('Native bridge not available right now'), { code: 'UNAVAILABLE' })), false,
    'UNAVAILABLE from a supported bridge is an outage, not an older app, whatever the message says');
  assert.equal(bridge.isMissingNativeMethod(Object.assign(new Error('signOutAccount is not available'), { code: 'UNIMPLEMENTED' })), true,
    'UNIMPLEMENTED keeps the older-app fallback');
  assert.equal(bridge.isMissingNativeMethod({ message: 'Method signOutAccount not implemented' }), true, 'code-less "not implemented": older app');
  assert.equal(bridge.isMissingNativeMethod(new Error('DashboardWidget.signOutAccount() is unimplemented on android')), true);
  assert.equal(bridge.isMissingNativeMethod(new Error('Firebase Auth is not available')), false, 'code-less "not available" is not proof of a missing method');
  console.log('PASS native sign-out bridge: only a missing method falls back to the older lookup; other failures skip the native sign-out');
}
