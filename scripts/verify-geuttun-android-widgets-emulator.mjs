// Firestore rules for what the 그뚠앱 Android widgets (stage 3-A) write natively:
// the push target, the device entry with its widget copies, and the dashboard heartbeat that follows.
// Payloads mirror PushRegistration.fields, DeviceRegistry.documentFields and WidgetInstance.fields
// (android/app/src/main/java/com/propig/app/widget/DeviceRegistry.kt). Isolated emulator only:
//   FIRESTORE_EMULATOR_HOST=127.0.0.1:8194 node scripts/verify-geuttun-android-widgets-emulator.mjs
import assert from 'node:assert/strict';
import { randomUUID } from 'node:crypto';
import { readFile } from 'node:fs/promises';
import { deleteApp, initializeApp } from 'firebase/app';
import * as firestore from 'firebase/firestore';
import ts from 'typescript';

const emulator = '127.0.0.1:8194';
assert.equal(process.env.FIRESTORE_EMULATOR_HOST, emulator, 'An isolated localhost:8194 emulator is required');

const projectId = 'demo-propig-android-widgets';
const databaseId = 'pppp';
const uid = 'android-owner-' + randomUUID();
const otherUid = 'android-other-' + randomUUID();
const apps = [];
firestore.setLogLevel('silent');
const { serverTimestamp, doc, setDoc, updateDoc, getDoc, deleteDoc, writeBatch, Timestamp } = firestore;

function client(account) {
  const app = initializeApp({ projectId, apiKey: 'demo-key', appId: 'demo-app' }, randomUUID());
  const db = firestore.getFirestore(app, databaseId);
  apps.push(app);
  firestore.connectFirestoreEmulator(db, '127.0.0.1', 8194, { mockUserToken: { sub: account, admin: false, role: 'user' } });
  return db;
}

async function allowed(promise, label) {
  try { await promise; } catch (error) { throw new Error(`${label} should be allowed: ${error.code ?? error.message}`); }
}
async function denied(promise, label) {
  await assert.rejects(promise, (error) => error.code === 'permission-denied', `${label} should be denied`);
}

const hexId = () => randomUUID().replaceAll('-', '');
const fcmToken = 'f'.repeat(30) + ':APA91b' + 'x'.repeat(120);

// PushRegistration.fields
const pushTarget = (overrides = {}) => ({ platform: 'android', token: fcmToken, appVersion: '1.2.0', updatedAt: serverTimestamp(), ...overrides });
// DeviceRegistry.documentFields
const device = (count) => ({
  schemaVersion: 1, kind: 'android', reportedName: 'sdk_gphone64_x86_64', appVersion: '1.2.0', osVersion: 'Android 11',
  capabilities: ['dashboard', 'home-widgets', 'push', 'widget-theme'], widgetCount: count, lastSeenAt: serverTimestamp(),
});
// WidgetInstance.fields (stage 4: schemaVersion 2, items = shown sections, the web's theme override)
const SECTIONS = { summary: ['todo', 'habit'], clock: ['date', 'weather', 'forecast'] };
const widget = (kind, version, overrides = {}) => ({
  schemaVersion: 2, kind, monitor: null, x: 0, y: 0, width: 250, height: 110, layer: 'desktop', locked: false,
  opacity: 80, scale: 100, items: SECTIONS[kind] ?? [], themeOverride: {}, version, updatedAt: serverTimestamp(),
  ...overrides,
});

async function loadAndroidDevice() {
  const source = await readFile(new URL('../src/lib/geuttunAndroidDevice.ts', import.meta.url), 'utf8');
  const { outputText } = ts.transpileModule(source, { compilerOptions: { module: ts.ModuleKind.CommonJS, target: ts.ScriptTarget.ES2022 } });
  const exports = {};
  new Function('require', 'exports', outputText)((name) => {
    if (name === 'firebase/firestore') return firestore;
    if (name === '@/app/propig/_lib/mobileDashboardWidget') return { getDashboardPlatform: () => 'android', readNativeAndroidDevice: async () => null };
    throw new Error('Unexpected import ' + name);
  }, exports);
  return exports;
}

try {
  const mine = client(uid);
  const other = client(otherUid);
  const deviceId = hexId();

  // Push target: exactly four fields, server time, owner only, removed at sign-out.
  const target = doc(mine, 'users', uid, 'pushTargets', deviceId);
  await allowed(setDoc(target, pushTarget()), 'native push target');
  await allowed(setDoc(target, pushTarget({ token: fcmToken + 'rotated' })), 'token rotation');
  await denied(setDoc(target, pushTarget({ deviceName: 'x' })), 'extra push target field');
  await denied(setDoc(target, pushTarget({ updatedAt: Timestamp.fromMillis(1) })), 'client clock for updatedAt');
  await denied(setDoc(doc(other, 'users', uid, 'pushTargets', deviceId), pushTarget()), 'push target in another account');
  await denied(setDoc(doc(mine, 'users', uid, 'pushTargets', 'not-a-device'), pushTarget()), 'push target with a bad device id');
  await allowed(deleteDoc(target), 'sign-out removes the push target');
  assert.equal((await getDoc(target)).exists(), false);

  // First native registration: device entry and widget copies in one batch (DeviceRegistry.upload).
  const deviceRef = doc(mine, 'users', uid, 'devices', deviceId);
  const kinds = ['todo', 'habit', 'memo', 'summary', 'clock'];
  const first = writeBatch(mine);
  first.set(deviceRef, { ...device(kinds.length), createdAt: serverTimestamp() });
  kinds.forEach((kind, index) => first.set(doc(deviceRef, 'widgets', 'android-' + (index + 10)), widget(kind, 1)));
  await allowed(first.commit(), 'native device and widget copies');

  // A changed widget bumps its version; removed widgets are deleted; the device update keeps createdAt.
  // schemaVersion 2 copies are removed only in a commit that stamps widgetSyncAt (stage-1 prune protection).
  const unstamped = writeBatch(mine);
  unstamped.update(deviceRef, device(kinds.length - 1));
  unstamped.delete(doc(deviceRef, 'widgets', 'android-14'));
  await denied(unstamped.commit(), 'v2 copy removed without widgetSyncAt');
  const second = writeBatch(mine);
  second.update(deviceRef, { ...device(kinds.length - 1), widgetSyncAt: serverTimestamp() });
  second.set(doc(deviceRef, 'widgets', 'android-10'), widget('todo', 2, { width: 110 }));
  second.set(doc(deviceRef, 'widgets', 'android-13'), widget('summary', 2, { items: ['habit'], themeOverride: { theme: 'calm', accent: 'sky' } }));
  second.delete(doc(deviceRef, 'widgets', 'android-14'));
  await allowed(second.commit(), 'resync');
  await denied(setDoc(doc(deviceRef, 'widgets', 'android-11'), widget('habit', 1)), 'unchanged version on update');
  await denied(setDoc(doc(deviceRef, 'widgets', 'android-15'), widget('memo', 1, { memoId: 'note-1' })), 'memo id in a widget copy');
  await denied(setDoc(doc(deviceRef, 'widgets', 'android-16'), widget('memo', 1, { items: ['https://example.com'] })), 'URL in items');

  // The dashboard heartbeat with the native ID and version must not reset the native widget count.
  const android = await loadAndroidDevice();
  await allowed(android.reportAndroidDevice(mine, uid, deviceId,
    { reportedName: 'sdk_gphone64_x86_64', osVersion: 'Android 11', appVersion: '1.2.0' }, true), 'dashboard heartbeat');
  const saved = (await getDoc(deviceRef)).data();
  assert.equal(saved.widgetCount, kinds.length - 1, 'heartbeat keeps the native widget count');
  assert.equal(saved.appVersion, '1.2.0', 'native APK version, not "web"');
  assert.deepEqual(saved.capabilities, ['dashboard', 'home-widgets', 'push', 'widget-theme']);

  // An older APK (no native bridge) still registers with the WebView fallback.
  const legacyId = hexId();
  await allowed(android.reportAndroidDevice(mine, uid, legacyId, android.readAndroidReport('Mozilla/5.0 (Linux; Android 14; Pixel 8 Build/AP1A) Chrome')), 'legacy heartbeat');
  assert.equal((await getDoc(doc(mine, 'users', uid, 'devices', legacyId))).get('appVersion'), 'web');

  await denied(updateDoc(deviceRef, { kind: 'windows' }), 'kind stays android');

  // Memo appends commit a receipt keyed by the queue entry (FirestoreWidgetSource.appendMemoLine).
  const memo = doc(mine, 'users', uid, 'stickyNotes', 'memo-1');
  await allowed(setDoc(memo, { content: '장보기', isPinned: true, createdAt: serverTimestamp(), updatedAt: serverTimestamp() }), 'memo fixture');
  const receipt = doc(mine, 'users', uid, 'geuttunWidgetReceipts', hexId());
  await allowed(firestore.runTransaction(mine, async (tx) => {
    assert.equal((await tx.get(receipt)).exists(), false);
    const note = await tx.get(memo);
    tx.update(memo, { content: note.get('content') + '\n우유', updatedAt: serverTimestamp() });
    tx.set(receipt, { kind: 'memo-append', at: serverTimestamp() });
  }), 'memo line with its receipt');
  assert.equal((await getDoc(receipt)).exists(), true);
  await denied(setDoc(doc(other, 'users', uid, 'geuttunWidgetReceipts', hexId()), { kind: 'memo-append', at: serverTimestamp() }), 'receipt in another account');
  console.log('그뚠앱 Android widget payloads: all checks passed');
} finally {
  await Promise.all(apps.map((app) => deleteApp(app)));
}
