// Firestore rules and client contract for users/{uid}/devices/** (그뚠 stage 1).
// Run against an isolated emulator only:
//   FIRESTORE_EMULATOR_HOST=127.0.0.1:8191 node scripts/verify-device-registry-emulator.mjs
// Optional: GEUTTUN_DEVICE_WINDOWS_PAYLOAD=<file> also replays the 그뚠뎃 REST commits written by
//   dotnet run --project apps/habit-windows/checks/WidgetChecks.csproj -c Release -- --device-registry-payload <file>
// The live 그뚠뎃 uploader against the same emulator:
//   dotnet run --project apps/habit-windows/checks/WidgetChecks.csproj -c Release -- --device-registry-emulator 127.0.0.1:8191 demo-propig-devices
import assert from 'node:assert/strict';
import { randomUUID } from 'node:crypto';
import { readFile } from 'node:fs/promises';
import { createMockUserToken } from '@firebase/util';
import { deleteApp, initializeApp } from 'firebase/app';
import * as firestore from 'firebase/firestore';
import ts from 'typescript';

const emulator = '127.0.0.1:8191';
assert.equal(process.env.FIRESTORE_EMULATOR_HOST, emulator, 'An isolated localhost:8191 emulator is required');

const projectId = 'demo-propig-devices';
const databaseId = 'pppp';
const origin = 'http://' + emulator;
const uid = 'device-owner-' + randomUUID();
const otherUid = 'device-other-' + randomUUID();
const apps = [];
const claimsFor = (sub) => ({ sub, admin: false, role: 'user' });
firestore.setLogLevel('silent');
const { serverTimestamp, doc, setDoc, updateDoc, getDoc, deleteDoc, collection, addDoc, getDocs } = firestore;

// Transpiles a src/lib module; relative imports (.ts and .json) load the same way.
async function loadModule(path, modules, loaded = new Map()) {
  const url = new URL(path, import.meta.url);
  if (loaded.has(url.href)) return loaded.get(url.href);
  const source = await readFile(url, 'utf8');
  if (url.pathname.endsWith('.json')) {
    const value = JSON.parse(source);
    loaded.set(url.href, value);
    return value;
  }
  const { outputText } = ts.transpileModule(source, {
    compilerOptions: { module: ts.ModuleKind.CommonJS, target: ts.ScriptTarget.ES2022, esModuleInterop: true },
  });
  const local = {};
  for (const [, name] of outputText.matchAll(/require\("(\.{1,2}\/[^"]+)"\)/g)) {
    const target = new URL(name.endsWith('.json') ? name : name + '.ts', url);
    local[name] = await loadModule(target.href, modules, loaded);
  }
  const exports = {};
  loaded.set(url.href, exports);
  new Function('require', 'exports', outputText)((name) => {
    if (name in local) return local[name];
    if (name in modules) return modules[name];
    throw new Error('Unexpected import ' + name);
  }, exports);
  return exports;
}

function createClient(accountUid, claims = claimsFor(accountUid)) {
  const app = initializeApp({ projectId, apiKey: 'demo-key', appId: 'demo-app' }, randomUUID());
  const db = firestore.getFirestore(app, databaseId);
  apps.push({ app, db });
  firestore.connectFirestoreEmulator(db, '127.0.0.1', 8191, { mockUserToken: claims });
  return db;
}

const hexId = () => randomUUID().replaceAll('-', '');

function device(overrides = {}) {
  return {
    schemaVersion: 1,
    kind: 'windows',
    reportedName: 'DESKTOP-FIXTURE',
    appVersion: '1.4.4.0',
    osVersion: 'Windows 10.0.26100',
    capabilities: ['widget-layout', 'pc-share'],
    widgetCount: 1,
    lastSeenAt: serverTimestamp(),
    createdAt: serverTimestamp(),
    ...overrides,
  };
}

function widget(overrides = {}) {
  return {
    schemaVersion: 1,
    kind: 'clock',
    monitor: 'DISPLAY1',
    x: 24,
    y: 48.5,
    width: 320,
    height: 180,
    layer: 'desktop',
    locked: false,
    opacity: 90,
    scale: 100,
    items: ['date', 'weather'],
    themeOverride: {},
    version: 1,
    updatedAt: serverTimestamp(),
    ...overrides,
  };
}

const allowed = (promise, label) => assert.doesNotReject(promise, label);
const denied = (promise, label) => assert.rejects(promise, /PERMISSION_DENIED|permission/i, label);

try {
  const owner = createClient(uid);
  const other = createClient(otherUid);
  const deviceId = hexId();
  const deviceRef = doc(owner, 'users', uid, 'devices', deviceId);

  // --- Device documents ---------------------------------------------------
  await denied(setDoc(doc(owner, 'users', uid, 'devices', 'NOT-A-DEVICE-ID'), device()), 'device id format');
  for (const [field, value] of [
    ['refreshToken', 'secret'], ['idToken', 'secret'], ['filePath', 'C:/Users/me/file.txt'],
    ['keyUrl', 'https://example.com'], ['serialNumber', 'ABC123'], ['memoBody', '메모 본문'], ['alias', 'x'],
  ]) {
    await denied(setDoc(deviceRef, device({ [field]: value })), 'forbidden device field ' + field);
  }
  await denied(setDoc(deviceRef, device({ reportedName: 'https://example.com/pc' })), 'URL as device name');
  await denied(setDoc(deviceRef, device({ reportedName: 'C:\\Users\\me' })), 'path as device name');
  await denied(setDoc(deviceRef, device({ reportedName: '\\\\server\\share' })), 'UNC path as device name');
  await denied(setDoc(deviceRef, device({ kind: 'ios' })), 'unknown kind');
  await denied(setDoc(deviceRef, device({ capabilities: ['https://x.y'] })), 'URL capability');
  await denied(setDoc(deviceRef, device({ lastSeenAt: new Date(0) })), 'client lastSeenAt on create');
  await denied(setDoc(doc(other, 'users', uid, 'devices', deviceId), device()), 'another account creates');

  await allowed(setDoc(deviceRef, device()), 'owner creates device');
  await denied(getDoc(doc(other, 'users', uid, 'devices', deviceId)), 'another account reads');
  await denied(getDocs(collection(other, 'users', uid, 'devices')), 'another account lists');
  await denied(updateDoc(doc(other, 'users', uid, 'devices', deviceId), { displayName: 'stolen' }), 'another account renames');
  await denied(deleteDoc(doc(other, 'users', uid, 'devices', deviceId)), 'another account deletes');

  // Heartbeat and web rename.
  await allowed(updateDoc(deviceRef, { lastSeenAt: serverTimestamp(), appVersion: '1.4.5.0' }), 'heartbeat');
  await denied(updateDoc(deviceRef, { lastSeenAt: new Date(0) }), 'client clock heartbeat');
  await denied(updateDoc(deviceRef, { createdAt: serverTimestamp() }), 'createdAt is immutable');
  await denied(updateDoc(deviceRef, { kind: 'android' }), 'kind is immutable');
  await denied(updateDoc(deviceRef, { refreshToken: 'secret' }), 'forbidden field on update');

  const devices = await loadModule('../src/lib/geuttunDevices.ts', { 'firebase/firestore': firestore });
  await allowed(devices.renameDevice(owner, uid, deviceId, '  거실 PC '), 'web rename');
  assert.equal((await getDoc(deviceRef)).data().displayName, '거실 PC');
  await assert.rejects(devices.renameDevice(owner, uid, deviceId, 'https://evil.example'), /주소/);
  await denied(updateDoc(deviceRef, { displayName: 'https://evil.example' }), 'URL display name bypassing the client');
  await allowed(devices.renameDevice(owner, uid, deviceId, ''), 'web clears display name');
  assert.equal('displayName' in (await getDoc(deviceRef)).data(), false);

  // --- Widget copies --------------------------------------------------------
  const widgetRef = doc(deviceRef, 'widgets', 'clock');
  await denied(setDoc(doc(deviceRef, 'widgets', 'Bad/Id'.replace('/', '_')), widget()), 'widget id format');
  for (const [field, value] of [
    ['memoBody', '본문'], ['path', 'C:/x'], ['url', 'https://x'], ['token', 'secret'], ['serial', 'S1'],
  ]) {
    await denied(setDoc(widgetRef, widget({ [field]: value })), 'forbidden widget field ' + field);
  }
  await denied(setDoc(widgetRef, widget({ items: ['https://example.com'] })), 'URL as display item');
  await denied(setDoc(widgetRef, widget({ items: ['C:\\notes'] })), 'path as display item');
  await denied(setDoc(widgetRef, widget({ monitor: '\\\\.\\DISPLAY1' })), 'raw device path as monitor');
  await denied(setDoc(widgetRef, widget({ themeOverride: { accent: '#ff0000' } })), 'theme override accent must be a preset id');
  await denied(setDoc(widgetRef, widget({ themeOverride: { font: 'Gulim' } })), 'theme override keys are allow-listed');
  await denied(setDoc(widgetRef, widget({ version: 2 })), 'new widget starts at version 1');
  await denied(setDoc(widgetRef, widget({ opacity: 5 })), 'opacity range');
  await denied(setDoc(widgetRef, widget({ layer: 'bottom' })), 'layer values');
  await denied(setDoc(doc(other, 'users', uid, 'devices', deviceId, 'widgets', 'clock'), widget()), 'another account writes widget');

  await allowed(setDoc(widgetRef, widget()), 'owner creates widget copy');
  await allowed(setDoc(doc(deviceRef, 'widgets', 'system'), widget({ kind: 'system', monitor: null, layer: 'topmost', locked: true })), 'second widget');
  await allowed(setDoc(widgetRef, widget({ x: 30, version: 2 })), 'next widget version');
  await denied(setDoc(widgetRef, widget({ x: 31, version: 2 })), 'stale widget version');
  await denied(setDoc(widgetRef, widget({ x: 31, version: 4 })), 'skipped widget version');
  await denied(getDocs(collection(other, 'users', uid, 'devices', deviceId, 'widgets')), 'another account lists widgets');

  const owned = [];
  const stopWidgets = devices.subscribeDeviceWidgets(owner, uid, deviceId, ({ value, fromCache }) => { if (!fromCache) owned.push(value); }, (error) => { throw error; });
  const stopDevices = devices.subscribeDevices(owner, uid, ({ value, fromCache }) => { if (!fromCache) owned.push(value); }, (error) => { throw error; });
  await new Promise((resolve) => setTimeout(resolve, 400));
  stopWidgets();
  stopDevices();
  const widgetRows = owned.find((rows) => rows[0]?.kind === 'clock' || rows[0]?.kind === 'system');
  assert.equal(widgetRows?.length, 2, 'subscribeDeviceWidgets returns both copies');
  assert.ok(owned.some((rows) => rows[0]?.id === deviceId && devices.isDeviceConnected(rows[0].lastSeenAt)), 'device is connected after heartbeat');

  // --- Change requests: stage 1 (v1) documents are no longer created -------
  // The v2 contract is covered by scripts/verify-geuttun-change-requests-emulator.mjs.
  const requests = collection(deviceRef, 'changeRequests');
  const changeRequests = await loadModule('../src/lib/geuttunChangeRequests.ts', { 'firebase/firestore': firestore });
  const request = { schemaVersion: 1, widgetId: 'clock', baseVersion: 2, changes: { x: 40, locked: true }, status: 'pending', requestedAt: serverTimestamp() };
  await denied(addDoc(requests, request), 'v1 requests can no longer be created');
  const widgetRequest = { target: 'widget', widgetId: 'clock', baseVersion: 2, changes: { x: 40, locked: true } };
  await denied(changeRequests.submitChangeRequest(other, uid, deviceId, widgetRequest), 'another account requests');
  const { requestId: createdId } = await changeRequests.submitChangeRequest(owner, uid, deviceId, widgetRequest);
  const created = doc(requests, createdId);
  await denied(updateDoc(created, { changes: { x: 1 } }), 'request body is immutable');
  await allowed(changeRequests.rejectChangeRequest(owner, uid, deviceId, createdId, 'invalid', '위치가 화면 밖입니다.'), 'device rejects');
  await denied(updateDoc(created, { status: 'applying', startedAt: serverTimestamp() }), 'resolved requests are final');

  // --- Android registration (그뚠앱 web code) -------------------------------
  const android = await loadModule('../src/lib/geuttunAndroidDevice.ts', {
    'firebase/firestore': firestore,
    '@/app/propig/_lib/mobileDashboardWidget': { getDashboardPlatform: () => 'android' },
  });
  const report = android.readAndroidReport('Mozilla/5.0 (Linux; Android 14; SM-S918N Build/UP1A.231005.007; wv) AppleWebKit/537.36 Chrome/131.0 Mobile Safari/537.36');
  assert.deepEqual(report, { reportedName: 'SM-S918N', osVersion: 'Android 14', appVersion: 'web' });
  assert.equal(android.readAndroidReport('Mozilla/5.0 (Linux; Android 10; K) AppleWebKit').reportedName, 'Android 기기');
  const store = new Map();
  const storage = { getItem: (key) => store.get(key) ?? null, setItem: (key, value) => store.set(key, value) };
  const androidId = android.androidDeviceId(uid, storage);
  assert.match(androidId, /^[a-f0-9]{32}$/);
  assert.equal(android.androidDeviceId(uid, storage), androidId, 'the install keeps its id per account');
  assert.notEqual(android.androidDeviceId(otherUid, storage), androidId, 'each account gets its own id');
  await allowed(android.reportAndroidDevice(owner, uid, androidId, report), 'android registers');
  await allowed(android.reportAndroidDevice(owner, uid, androidId, report), 'android heartbeat');
  const androidDoc = (await getDoc(doc(owner, 'users', uid, 'devices', androidId))).data();
  assert.equal(androidDoc.kind, 'android');
  assert.equal(androidDoc.widgetCount, 0);
  await denied(android.reportAndroidDevice(other, uid, androidId, report), 'android write into another account');

  // --- Optional: replay the 그뚠뎃 REST commit ----------------------------
  if (process.env.GEUTTUN_DEVICE_WINDOWS_PAYLOAD) {
    const payload = JSON.parse(await readFile(process.env.GEUTTUN_DEVICE_WINDOWS_PAYLOAD, 'utf8'));
    const commitUrl = new URL(`/v1/projects/${projectId}/databases/${databaseId}/documents:commit`, origin);
    const base = `projects/${projectId}/databases/${databaseId}/documents/users/`;
    const send = (tokenAccount, body, pathAccount = tokenAccount) => fetch(commitUrl, {
      method: 'POST',
      headers: { Authorization: 'Bearer ' + createMockUserToken(claimsFor(tokenAccount), projectId), 'Content-Type': 'application/json' },
      body: JSON.stringify(body).replaceAll(base + payload.account + '/', base + pathAccount + '/'),
    });
    for (const [index, commit] of payload.commits.entries()) {
      const response = await send(uid, commit);
      assert.equal(response.status, 200, `Windows commit ${index}: ${await response.text()}`);
    }
    const windowsDevice = (await getDoc(doc(owner, 'users', uid, 'devices', payload.deviceId))).data();
    assert.equal(windowsDevice.kind, 'windows');
    const windowsWidgets = await getDocs(collection(owner, 'users', uid, 'devices', payload.deviceId, 'widgets'));
    assert.deepEqual(windowsWidgets.docs.map((entry) => entry.id).sort(), payload.expectedWidgets.slice().sort());
    const foreign = await send(otherUid, payload.commits[1], uid);
    assert.equal(foreign.status, 403, 'another account cannot write this device');

    // Regression: removing from the web leaves no widget copies behind, and a re-registration
    // with fewer widgets shows only the current ones.
    const windowsRef = doc(owner, 'users', uid, 'devices', payload.deviceId);
    await denied(deleteDoc(doc(other, 'users', uid, 'devices', payload.deviceId, 'widgets', payload.expectedWidgets[0])), 'another account deletes a widget copy');
    await denied(devices.removeDevice(other, uid, payload.deviceId), 'another account removes the device');
    assert.equal((await getDocs(collection(windowsRef, 'widgets'))).size, payload.expectedWidgets.length);
    await changeRequests.submitChangeRequest(owner, uid, payload.deviceId, { ...widgetRequest, widgetId: payload.expectedWidgets[0] });
    await allowed(devices.removeDevice(owner, uid, payload.deviceId), 'owner removes the Windows device');
    assert.equal((await getDoc(windowsRef)).exists(), false);
    assert.equal((await getDocs(collection(windowsRef, 'widgets'))).size, 0, 'no widget copies remain after removal');
    assert.equal((await getDocs(collection(windowsRef, 'changeRequests'))).size, 0, 'no change requests remain after removal');
    assert.equal((await getDocs(collection(windowsRef, 'changeSlots'))).size, 0, 'no request slots remain after removal');
    const again = await send(uid, payload.reregister);
    assert.equal(again.status, 200, 'Windows re-registers after removal: ' + await again.text());
    const current = await getDocs(collection(windowsRef, 'widgets'));
    assert.deepEqual(current.docs.map((entry) => entry.id).sort(), payload.reregisterWidgets.slice().sort(), 'only the current widgets reappear');
    assert.ok(current.docs.every((entry) => entry.data().version === 1), 're-registered copies start at version 1');
    assert.equal((await getDoc(windowsRef)).data().widgetCount, payload.reregisterWidgets.length);
    // Removed again while the app keeps running: a plain heartbeat (no layout change) restores device and widgets.
    await allowed(devices.removeDevice(owner, uid, payload.deviceId), 'owner removes the Windows device again');
    const heartbeat = await send(uid, payload.heartbeatAfterRemoval);
    assert.equal(heartbeat.status, 200, 'heartbeat after removal: ' + await heartbeat.text());
    assert.equal((await getDoc(windowsRef)).exists(), true, 'the heartbeat recreates the device');
    assert.deepEqual((await getDocs(collection(windowsRef, 'widgets'))).docs.map((entry) => entry.id).sort(),
      payload.reregisterWidgets.slice().sort(), 'the heartbeat restores every current widget copy');
    console.log(`PASS Windows REST commits (${payload.commits.length}) create, update and prune widget copies; removal leaves 0 children, re-registration shows only current widgets, a heartbeat after removal restores them`);
  }

  // --- Removal from the web --------------------------------------------------
  await allowed(devices.removeDevice(owner, uid, deviceId), 'web removes device');
  assert.equal((await getDoc(deviceRef)).exists(), false);
  assert.equal((await getDocs(collection(deviceRef, 'widgets'))).size, 0, 'widget copies are removed');
  assert.equal((await getDocs(requests)).size, 0, 'change requests are removed');
  await allowed(setDoc(deviceRef, device()), 'device reappears when it reconnects');

  // --- Operations admin: read and delete for support and account cleanup, never create or update ---
  const admin = createClient('device-admin-' + randomUUID(), { sub: 'device-admin', admin: true, role: 'admin' });
  const adminDevice = hexId();
  const adminDeviceRef = doc(owner, 'users', uid, 'devices', adminDevice);
  await allowed(setDoc(adminDeviceRef, device()), 'owner creates a device for the admin checks');
  await allowed(setDoc(doc(adminDeviceRef, 'widgets', 'clock'), widget()), 'owner creates a widget for the admin checks');
  const pendingRequest = { id: (await changeRequests.submitChangeRequest(owner, uid, adminDevice, widgetRequest)).requestId };
  const asAdmin = (...path) => doc(admin, 'users', uid, 'devices', adminDevice, ...path);
  await allowed(getDoc(asAdmin()), 'admin reads a device');
  await allowed(getDocs(collection(admin, 'users', uid, 'devices')), 'admin lists devices');
  await allowed(getDocs(collection(asAdmin(), 'widgets')), 'admin lists widget copies');
  await allowed(getDocs(collection(asAdmin(), 'changeRequests')), 'admin lists change requests');
  await denied(setDoc(doc(admin, 'users', uid, 'devices', hexId()), device()), 'admin cannot create a device');
  await denied(updateDoc(asAdmin(), { displayName: '관리자 변경' }), 'admin cannot rename a device');
  await denied(updateDoc(asAdmin(), { lastSeenAt: serverTimestamp() }), 'admin cannot refresh a device');
  await denied(setDoc(asAdmin('widgets', 'system'), widget({ kind: 'system' })), 'admin cannot create a widget copy');
  await denied(setDoc(asAdmin('widgets', 'clock'), widget({ x: 99, version: 2 })), 'admin cannot update a widget copy');
  await denied(changeRequests.submitChangeRequest(admin, uid, adminDevice, widgetRequest), 'admin cannot create a change request');
  await denied(updateDoc(asAdmin('changeRequests', pendingRequest.id), { status: 'applying', startedAt: serverTimestamp() }), 'admin cannot start a change request');
  await allowed(getDocs(collection(asAdmin(), 'changeSlots')), 'admin lists request slots');
  await denied(getDocs(collection(other, 'users', uid, 'devices', adminDevice, 'changeRequests')), 'another account lists change requests');
  await denied(deleteDoc(doc(other, 'users', uid, 'devices', adminDevice, 'changeRequests', pendingRequest.id)), 'another account deletes a change request');
  await allowed(devices.removeDevice(admin, uid, adminDevice), 'admin removes a device with its children');
  assert.equal((await getDoc(adminDeviceRef)).exists(), false);
  assert.equal((await getDocs(collection(adminDeviceRef, 'widgets'))).size, 0);
  assert.equal((await getDocs(collection(adminDeviceRef, 'changeRequests'))).size, 0);

  // Existing user collections keep their behaviour.
  await allowed(setDoc(doc(owner, 'users', uid, 'habitTracker', 'workspace'), { records: {} }), 'other user collections still work');
  await denied(setDoc(doc(other, 'users', uid, 'habitTracker', 'workspace'), { records: {} }), 'other user collections stay private');

  console.log('PASS Firestore emulator: device registry owner access, admin read/delete only, cross-account denial, forbidden fields, widget versions, change requests, Android registration and removal');
} finally {
  await Promise.all(apps.map(async ({ app, db }) => {
    await firestore.terminate(db);
    await deleteApp(app);
  }));
}
