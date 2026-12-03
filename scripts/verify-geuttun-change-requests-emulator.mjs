// Firestore rules and client contract for 그뚠 stage 4: change requests v2 with target slots,
// device settings (theme, preset), per-screen display documents, the account theme default,
// Windows presets and the boundary with stage-1 Windows writers.
// Run against an isolated emulator only (no production data):
//   FIRESTORE_EMULATOR_HOST=127.0.0.1:8194 node scripts/verify-geuttun-change-requests-emulator.mjs
// Contract: docs/geuttun-3device-widget-plan.md.
import assert from 'node:assert/strict';
import { randomUUID } from 'node:crypto';
import { readFile } from 'node:fs/promises';
import { deleteApp as deleteAdminApp, initializeApp as initializeAdminApp } from 'firebase-admin/app';
import { getFirestore as getAdminFirestore, Timestamp as AdminTimestamp } from 'firebase-admin/firestore';
import { createMockUserToken } from '@firebase/util';
import { deleteApp, initializeApp } from 'firebase/app';
import * as firestore from 'firebase/firestore';
import ts from 'typescript';

const emulator = '127.0.0.1:8194';
assert.equal(process.env.FIRESTORE_EMULATOR_HOST, emulator, 'An isolated localhost:8194 emulator is required');

const projectId = 'demo-propig-control';
const databaseId = 'pppp';
const uid = 'control-owner-' + randomUUID();
const otherUid = 'control-other-' + randomUUID();
const apps = [];
firestore.setLogLevel('silent');
const { serverTimestamp, doc, setDoc, updateDoc, getDoc, deleteDoc, collection, getDocs, writeBatch, deleteField } = firestore;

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

function createClient(sub, claims = { admin: false, role: 'user' }) {
  const app = initializeApp({ projectId, apiKey: 'demo-key', appId: 'demo-app' }, randomUUID());
  const db = firestore.getFirestore(app, databaseId);
  apps.push({ app, db });
  firestore.connectFirestoreEmulator(db, '127.0.0.1', 8194, { mockUserToken: { sub, ...claims } });
  return db;
}

const hexId = () => randomUUID().replaceAll('-', '');
const allowed = (promise, label) => { if (process.env.TRACE) console.log('ALLOW', label); return assert.doesNotReject(promise, label); };
const denied = (promise, label) => { if (process.env.TRACE) console.log('DENY', label); return assert.rejects(promise, /PERMISSION_DENIED|permission/i, label); };
const DAY = 24 * 60 * 60 * 1000;

function device(overrides = {}) {
  return {
    schemaVersion: 1,
    kind: 'windows',
    reportedName: 'DESKTOP-CONTROL',
    appVersion: '1.5.0.0',
    osVersion: 'Windows 10.0.26100',
    capabilities: ['widget-layout'],
    widgetCount: 1,
    lastSeenAt: serverTimestamp(),
    createdAt: serverTimestamp(),
    ...overrides,
  };
}

function widget(overrides = {}) {
  return {
    schemaVersion: 1, kind: 'clock', monitor: 'DISPLAY1', x: 24, y: 48, width: 320, height: 180,
    layer: 'desktop', locked: false, opacity: 90, scale: 100, items: ['date'], themeOverride: {},
    version: 1, updatedAt: serverTimestamp(), ...overrides,
  };
}

// Five screens in one virtual desktop (physical pixels): mixed DPI, one left of and one above the primary.
const screens = [
  { id: 'scr-primary-0001', name: 'DISPLAY1', primary: true, bounds: { x: 0, y: 0, width: 3840, height: 2160 }, workArea: { x: 0, y: 0, width: 3840, height: 2088 }, scale: 1.5 },
  { id: 'scr-left-0000002', name: 'DISPLAY2', primary: false, bounds: { x: -1920, y: 0, width: 1920, height: 1080 }, workArea: { x: -1920, y: 0, width: 1920, height: 1040 }, scale: 1 },
  { id: 'scr-right-000003', name: 'DISPLAY3', primary: false, bounds: { x: 3840, y: 0, width: 2560, height: 1440 }, workArea: { x: 3840, y: 0, width: 2560, height: 1392 }, scale: 1.25 },
  { id: 'scr-top-00000004', name: 'DISPLAY4', primary: false, bounds: { x: 0, y: -1440, width: 2560, height: 1440 }, workArea: { x: 0, y: -1440, width: 2560, height: 1440 }, scale: 1.25 },
  { id: 'scr-far-00000005', name: 'DISPLAY5', primary: false, bounds: { x: 6400, y: 0, width: 1080, height: 1920 }, workArea: { x: 6400, y: 0, width: 1080, height: 1872 }, scale: 1 },
];
const displayDoc = ({ id, ...rest }, overrides = {}) => ({ schemaVersion: 1, ...rest, updatedAt: serverTimestamp(), ...overrides });

// A stage-1 그뚠뎃 upload: device fields with an update mask, widget copies replaced whole
// (schemaVersion 1, empty themeOverride). Mirrors apps/habit-windows/DeviceRegistry.cs.
async function legacyWindowsCommit(accountUid, path, widgetVersion) {
  const base = `projects/${projectId}/databases/${databaseId}/documents/users/${accountUid}/devices/${path}`;
  const text = (value) => ({ stringValue: value });
  const body = { writes: [
    {
      update: { name: base, fields: {
        schemaVersion: { integerValue: '1' }, kind: text('windows'), reportedName: text('DESKTOP-OLD'),
        appVersion: text('1.4.4.0'), osVersion: text('Windows 10.0.26100'), capabilities: { arrayValue: { values: [text('widget-layout')] } },
        widgetCount: { integerValue: '1' },
      } },
      updateMask: { fieldPaths: ['schemaVersion', 'kind', 'reportedName', 'appVersion', 'osVersion', 'capabilities', 'widgetCount'] },
      currentDocument: { exists: true },
      updateTransforms: [{ fieldPath: 'lastSeenAt', setToServerValue: 'REQUEST_TIME' }],
    },
    {
      update: { name: `${base}/widgets/clock`, fields: {
        schemaVersion: { integerValue: '1' }, kind: text('clock'), monitor: text('DISPLAY1'), x: { doubleValue: 24 }, y: { doubleValue: 48 },
        width: { doubleValue: 320 }, height: { doubleValue: 180 }, layer: text('desktop'), locked: { booleanValue: false },
        opacity: { integerValue: '90' }, scale: { integerValue: '100' }, items: { arrayValue: { values: [text('date')] } },
        themeOverride: { mapValue: { fields: {} } }, version: { integerValue: String(widgetVersion) },
      } },
      currentDocument: { exists: true },
      updateTransforms: [{ fieldPath: 'updatedAt', setToServerValue: 'REQUEST_TIME' }],
    },
  ] };
  return fetch(`http://${emulator}/v1/projects/${projectId}/databases/${databaseId}/documents:commit`, {
    method: 'POST',
    headers: { Authorization: 'Bearer ' + createMockUserToken({ sub: accountUid, admin: false, role: 'user' }, projectId), 'Content-Type': 'application/json' },
    body: JSON.stringify(body),
  });
}

const presetWidget = (index) => ({
  type: index % 2 ? 'system' : 'clock',
  monitorSlot: index % 3,
  rect: { x: 0.05 * (index % 10), y: 0.5, width: 0.2, height: 0.25 },
  options: { layer: 'desktop', locked: false, opacity: 80, scale: 100, items: ['date'], themeOverride: { theme: 'calm', accent: 'sky' } },
});

const adminApp = initializeAdminApp({ projectId }, 'control-admin-' + randomUUID());
const adminDb = getAdminFirestore(adminApp, databaseId);

try {
  const theme = await loadModule('../src/lib/geuttunTheme.ts', { 'firebase/firestore': firestore });
  const requests = await loadModule('../src/lib/geuttunChangeRequests.ts', { 'firebase/firestore': firestore });
  const presets = await loadModule('../src/lib/geuttunPresets.ts', { 'firebase/firestore': firestore });
  const devices = await loadModule('../src/lib/geuttunDevices.ts', { 'firebase/firestore': firestore });

  // --- Theme selection (pure) ------------------------------------------------------------
  assert.deepEqual(theme.resolveGeuttunTheme({}), { theme: 'neon-glass', accent: null, themeSource: 'default', accentSource: 'default' });
  assert.deepEqual(
    theme.resolveGeuttunTheme({ widget: { theme: 'calm' }, device: { theme: 'paper', accent: 'ocean' }, account: { theme: 'minimal', accent: 'sky' } }),
    { theme: 'calm', accent: 'sky', themeSource: 'widget', accentSource: 'account' },
    'widget theme wins; device accent ocean is not allowed for calm, so the account accent applies',
  );
  assert.deepEqual(
    theme.resolveGeuttunTheme({ widget: { accent: 'rose' }, device: { theme: 'paper' }, account: { theme: 'calm' } }),
    { theme: 'paper', accent: null, themeSource: 'device', accentSource: 'default' },
    'paper does not allow rose, so the theme accent is used',
  );
  assert.deepEqual(theme.resolveGeuttunTheme({ device: { theme: 'bogus' }, account: { theme: 'minimal', accent: 'amber' } }),
    { theme: 'minimal', accent: 'amber', themeSource: 'account', accentSource: 'account' });
  assert.deepEqual(theme.applyGeuttunThemeChange({ theme: 'calm', accent: 'sky' }, { accent: null }), { theme: 'calm' }, 'null inherits');
  assert.deepEqual(theme.applyGeuttunThemeChange({ theme: 'calm' }, { accent: 'rose' }), { theme: 'calm', accent: 'rose' }, 'omitted keeps');
  assert.deepEqual(theme.applyGeuttunThemeChange({ theme: 'calm' }, null), {}, 'null override clears');
  assert.equal(requests.changeSlotId({ target: 'device' }), 'device');
  assert.equal(requests.changeSlotId({ target: 'widget', widgetId: 'clock' }), 'widget-clock');
  assert.deepEqual(requests.unsupportedOnAndroid({ x: 1, opacity: 50, items: [] }), ['x']);
  assert.equal(requests.canRequestWidgetTheme(['widget-layout']), false, 'stage-1 그뚠뎃 does not take widget theme requests');
  assert.equal(requests.canRequestWidgetTheme(['widget-layout', 'widget-theme']), true);
  assert.equal(theme.isAccentAllowed('neon-glass', 'violet'), false, 'neon-glass + violet fails the WPF rowSelected pair (4.48:1)');
  assert.equal(theme.isAccentAllowed('calm', 'violet'), true);
  assert.deepEqual(theme.resolveGeuttunTheme({ device: { theme: 'neon-glass', accent: 'violet' }, account: { accent: 'sky' } }),
    { theme: 'neon-glass', accent: 'sky', themeSource: 'device', accentSource: 'account' }, 'a disallowed accent falls through to the next layer');
  assert.equal(requests.changeRequestInputProblem({ target: 'device', baseVersion: 0, changes: { presetId: 'a' } }), 'presetVersion');
  assert.equal(requests.isChangeRequestExpired({ status: 'pending', requestedAt: new Date(Date.now() - 8 * DAY) }), true);
  assert.equal(requests.isChangeRequestExpired({ status: 'applied', requestedAt: new Date(Date.now() - 8 * DAY) }), false);

  const owner = createClient(uid);
  const other = createClient(otherUid);
  const admin = createClient('control-admin', { admin: true, role: 'admin' });

  const deviceId = hexId();
  const deviceRef = doc(owner, 'users', uid, 'devices', deviceId);
  const widgetRef = doc(deviceRef, 'widgets', 'clock');
  const requestsRef = collection(deviceRef, 'changeRequests');
  const slotRef = (slotId) => doc(deviceRef, 'changeSlots', slotId);
  await allowed(setDoc(deviceRef, device()), 'owner registers device');
  await allowed(setDoc(widgetRef, widget()), 'owner uploads widget copy');

  // --- Screens: one document per display, shared virtual-desktop pixels -------------------
  const displaysRef = collection(deviceRef, 'displays');
  const registerScreens = (list) => {
    const batch = writeBatch(owner);
    list.forEach((screen) => batch.set(doc(displaysRef, screen.id), displayDoc(screen)));
    batch.update(deviceRef, { displayCount: list.length, lastSeenAt: serverTimestamp() });
    return batch.commit();
  };
  await allowed(registerScreens(screens), 'device registers 5 screens with its heartbeat');
  await allowed(registerScreens(screens), 'device refreshes 5 screens');
  const sixteen = Array.from({ length: 16 }, (_, index) => ({
    ...screens[index % 5], id: 'scr-many-' + String(index).padStart(7, '0'), name: 'DISPLAY' + (index + 1),
    bounds: { x: index * 1920, y: 0, width: 1920, height: 1080 }, workArea: { x: index * 1920, y: 0, width: 1920, height: 1040 }, primary: index === 0,
  }));
  await allowed(registerScreens(sixteen), 'device registers 16 screens');
  await denied(updateDoc(deviceRef, { displayCount: 17 }), 'displayCount is at most 16');
  await allowed((() => {
    const batch = writeBatch(owner);
    sixteen.filter((screen) => !screens.some((kept) => kept.id === screen.id)).forEach((screen) => batch.delete(doc(displaysRef, screen.id)));
    screens.forEach((screen) => batch.set(doc(displaysRef, screen.id), displayDoc(screen)));
    batch.update(deviceRef, { displayCount: screens.length, lastSeenAt: serverTimestamp() });
    return batch.commit();
  })(), 'device detaches screens it no longer has');
  assert.equal((await getDocs(displaysRef)).size, 5);
  await allowed(updateDoc(deviceRef, { lastSeenAt: serverTimestamp() }), 'heartbeat with 5 screens');
  await denied(updateDoc(deviceRef, { displays: [screens[0]] }), 'screens are not a list on the device document');
  await denied(setDoc(doc(displaysRef, 'short'), displayDoc(screens[0])), 'display id format');
  await denied(setDoc(doc(displaysRef, screens[0].id), displayDoc(screens[0], { serial: 'ABC123' })), 'display fields are allow-listed');
  await denied(setDoc(doc(displaysRef, screens[0].id), displayDoc(screens[0], { name: '\\\\.\\DISPLAY1' })), 'raw device path as display name');
  await denied(setDoc(doc(displaysRef, screens[0].id), displayDoc(screens[0], { scale: 0 })), 'display scale range');
  await denied(setDoc(doc(displaysRef, screens[0].id), displayDoc(screens[0], { bounds: { x: 0.5, y: 0, width: 10, height: 10 } })), 'pixel coordinates are integers');
  await denied(setDoc(doc(displaysRef, screens[0].id), displayDoc(screens[0], { workArea: { x: 0, y: 0, width: 0, height: 10 } })), 'empty work area');
  await denied(setDoc(doc(displaysRef, screens[0].id), displayDoc(screens[0], { updatedAt: new Date() })), 'display updatedAt is server time');
  await denied(setDoc(doc(other, 'users', uid, 'devices', deviceId, 'displays', screens[0].id), displayDoc(screens[0])), 'another account writes a screen');
  await denied(setDoc(doc(admin, 'users', uid, 'devices', deviceId, 'displays', screens[0].id), displayDoc(screens[0])), 'admin cannot write a screen');
  await allowed(getDocs(collection(admin, 'users', uid, 'devices', deviceId, 'displays')), 'admin lists screens');
  await denied(getDocs(collection(other, 'users', uid, 'devices', deviceId, 'displays')), 'another account lists screens');
  const shown = (await getDocs(displaysRef)).docs.map((entry) => devices.readDeviceDisplay(entry.id, entry.data()));
  const ordered = devices.orderDisplaysForPresetSlots(shown);
  assert.deepEqual(ordered.map((screen) => screen.name), ['DISPLAY1', 'DISPLAY2', 'DISPLAY4', 'DISPLAY3', 'DISPLAY5'], 'preset slots: primary, then left to right');
  assert.deepEqual(devices.widgetRectInPixels({ x: 100, y: 40, width: 320, height: 180 }, shown.find((screen) => screen.name === 'DISPLAY3')),
    { x: 3965, y: 50, width: 400, height: 225 }, 'widget DIP on a 125% screen to shared pixels');
  assert.deepEqual(devices.ratioRectInPixels({ x: 0.5, y: 0.25, width: 0.25, height: 0.5 }, shown.find((screen) => screen.name === 'DISPLAY2')),
    { x: -960, y: 260, width: 480, height: 520 }, 'preset ratio on a screen left of the primary');

  // --- Device settings: theme, preset, settingsVersion --------------------------------------
  await denied(updateDoc(deviceRef, { theme: 'calm' }), 'device theme change must bump settingsVersion');
  await denied(updateDoc(deviceRef, { theme: 'calm', settingsVersion: 2 }), 'settingsVersion moves by one');
  await denied(updateDoc(deviceRef, { theme: 'sepia', settingsVersion: 1 }), 'unknown theme');
  await denied(updateDoc(deviceRef, { accent: '#ff0000', settingsVersion: 1 }), 'accent is a preset id');
  await denied(updateDoc(deviceRef, { presetId: 'evening', settingsVersion: 1 }), 'presetId needs presetVersion');
  await allowed(updateDoc(deviceRef, { theme: 'calm', accent: 'sky', settingsVersion: 1 }), 'device applies its own theme');
  await allowed(updateDoc(deviceRef, { lastSeenAt: serverTimestamp() }), 'heartbeat keeps settingsVersion');
  await denied(updateDoc(deviceRef, { settingsVersion: 0 }), 'settingsVersion never goes back');
  await allowed(updateDoc(deviceRef, { accent: deleteField(), settingsVersion: 2 }), 'device returns accent to inherit');
  const androidId = hexId();
  const androidRef = doc(owner, 'users', uid, 'devices', androidId);
  await denied(setDoc(androidRef, device({ kind: 'android', displayCount: 1 })), 'screens are Windows only');
  await denied(setDoc(androidRef, device({ kind: 'android', presetId: 'evening', presetGeneration: 'GenerationFixture01', presetVersion: 1 })), 'presets are Windows only');
  await denied(updateDoc(deviceRef, { presetId: 'evening', presetVersion: 1, settingsVersion: 1 }), 'device preset needs its generation');
  await allowed(setDoc(androidRef, device({ kind: 'android', theme: 'paper', accent: 'ocean' })), 'android stores a theme override');
  await allowed(setDoc(doc(androidRef, 'widgets', 'todo'), widget({ kind: 'todo', monitor: null })), 'android widget copy');
  await denied(setDoc(doc(androidRef, 'displays', screens[0].id), displayDoc(screens[0])), 'android has no screen documents');
  const read = devices.readDevice(deviceId, (await getDoc(deviceRef)).data());
  assert.equal(read.settingsVersion, 2);
  assert.deepEqual(read.theme, { theme: 'calm' });
  assert.equal(read.displayCount, 5);

  // --- Widget copy theme override ---------------------------------------------------------
  await denied(setDoc(widgetRef, widget({ themeOverride: { theme: 'minimal' }, version: 2 })), 'schemaVersion 1 copies carry no override');
  await allowed(setDoc(widgetRef, widget({ schemaVersion: 2, themeOverride: { theme: 'minimal', accent: 'amber' }, version: 2 })), 'schemaVersion 2 copy stores an override');
  await denied(setDoc(widgetRef, widget({ schemaVersion: 2, themeOverride: { font: 'x' }, version: 3 })), 'override keys are theme and accent');
  await denied(setDoc(widgetRef, widget({ schemaVersion: 2, themeOverride: { theme: null }, version: 3 })), 'stored overrides omit inherited keys');

  // --- Stage-1 그뚠뎃 against new fields --------------------------------------------------------
  // The legacy device write uses an update mask, so device theme fields survive; its whole-document
  // widget write (schemaVersion 1, empty override) may not replace a schemaVersion 2 copy.
  const legacyId = hexId();
  const legacyRef = doc(owner, 'users', uid, 'devices', legacyId);
  await allowed(setDoc(legacyRef, device({ theme: 'paper', accent: 'plum', settingsVersion: 4 })), 'device with settings');
  await allowed(setDoc(doc(legacyRef, 'widgets', 'clock'), widget()), 'legacy widget copy');
  let legacyUpload = await legacyWindowsCommit(uid, legacyId, 2);
  assert.equal(legacyUpload.status, 200, 'stage-1 upload over a stage-1 copy: ' + await legacyUpload.text());
  const legacyDevice = (await getDoc(legacyRef)).data();
  assert.deepEqual([legacyDevice.theme, legacyDevice.accent, legacyDevice.settingsVersion, legacyDevice.reportedName], ['paper', 'plum', 4, 'DESKTOP-OLD'],
    'the masked device write keeps theme, accent and settingsVersion');
  await allowed(setDoc(doc(legacyRef, 'widgets', 'clock'), widget({ schemaVersion: 2, themeOverride: { theme: 'calm' }, version: 3 })), 'new 그뚠뎃 writes an override');
  legacyUpload = await legacyWindowsCommit(uid, legacyId, 4);
  assert.equal(legacyUpload.status, 403, 'stage-1 upload cannot clear a schemaVersion 2 copy');
  assert.deepEqual((await getDoc(doc(legacyRef, 'widgets', 'clock'))).data().themeOverride, { theme: 'calm' }, 'the override survives');
  await allowed(setDoc(doc(legacyRef, 'widgets', 'clock'), widget({ schemaVersion: 2, themeOverride: {}, version: 4 })), 'new 그뚠뎃 can clear its own override');

  // Stage-1 그뚠뎃 returns with the same device id and prunes widgets it does not know: plain deletes.
  await allowed(setDoc(doc(legacyRef, 'widgets', 'notes'), widget({ kind: 'memo', schemaVersion: 2, themeOverride: { theme: 'paper' } })), 'a theme-aware copy');
  await allowed(setDoc(doc(legacyRef, 'widgets', 'old'), widget({ kind: 'system' })), 'a stage-1 copy');
  const legacyPrune = (widgetIds) => {
    const batch = writeBatch(owner);
    batch.update(legacyRef, { reportedName: 'DESKTOP-OLD', lastSeenAt: serverTimestamp() });
    widgetIds.forEach((id) => batch.delete(doc(legacyRef, 'widgets', id)));
    return batch.commit();
  };
  await denied(legacyPrune(['notes']), 'stage-1 prune cannot delete a schemaVersion 2 copy');
  await denied(deleteDoc(doc(legacyRef, 'widgets', 'notes')), 'a lone delete cannot remove a schemaVersion 2 copy');
  assert.deepEqual((await getDoc(doc(legacyRef, 'widgets', 'notes'))).data().themeOverride, { theme: 'paper' }, 'the themed copy survives the stage-1 prune');
  await allowed(legacyPrune(['old']), 'stage-1 prune still removes stage-1 copies');
  // A theme-aware client closing a widget stamps widgetSyncAt in the same commit.
  await allowed((() => {
    const batch = writeBatch(owner);
    batch.update(legacyRef, { widgetSyncAt: serverTimestamp(), lastSeenAt: serverTimestamp() });
    batch.delete(doc(legacyRef, 'widgets', 'notes'));
    return batch.commit();
  })(), 'a theme-aware client deletes its closed widget');
  await allowed(setDoc(doc(legacyRef, 'widgets', 'notes'), widget({ kind: 'memo', schemaVersion: 2, themeOverride: { theme: 'paper' } })), 'the copy again');
  // A fixed value one hour before the time the server recorded in the commit above: never equal to request.time,
  // whatever the clocks do (a client "now" could land on the same millisecond as the server time and pass).
  const recordedSyncAt = (await getDoc(legacyRef)).get('widgetSyncAt');
  assert.ok(recordedSyncAt instanceof firestore.Timestamp, 'the server recorded widgetSyncAt');
  const backdated = firestore.Timestamp.fromMillis(recordedSyncAt.toMillis() - 60 * 60 * 1000);
  await denied(updateDoc(legacyRef, { widgetSyncAt: backdated }), 'widgetSyncAt is a timestamp the client cannot backdate to pass');
  await allowed(deleteDoc(doc(admin, 'users', uid, 'devices', legacyId, 'widgets', 'notes')), 'admin deletes a schemaVersion 2 copy for support');
  await allowed(setDoc(doc(legacyRef, 'widgets', 'notes'), widget({ kind: 'memo', schemaVersion: 2, themeOverride: { theme: 'paper' } })), 'the copy once more');
  await allowed(devices.removeDevice(owner, uid, legacyId), 'explicit device removal deletes schemaVersion 2 copies');
  assert.equal((await getDocs(collection(legacyRef, 'widgets'))).size, 0);

  // --- Account theme default --------------------------------------------------------------
  const accountTheme = doc(owner, 'users', uid, 'geuttunSettings', 'theme');
  await denied(setDoc(accountTheme, { theme: 'sepia', updatedAt: serverTimestamp() }), 'unknown account theme');
  await denied(setDoc(accountTheme, { theme: 'calm', updatedAt: new Date() }), 'account theme needs server time');
  await denied(setDoc(accountTheme, { theme: 'calm', accent: 'https://x', updatedAt: serverTimestamp() }), 'accent format');
  await denied(setDoc(accountTheme, { theme: 'calm', token: 'secret', updatedAt: serverTimestamp() }), 'account theme fields are allow-listed');
  await denied(setDoc(doc(owner, 'users', uid, 'geuttunSettings', 'other'), { theme: 'calm', updatedAt: serverTimestamp() }), 'only the theme document');
  await denied(setDoc(doc(other, 'users', uid, 'geuttunSettings', 'theme'), { theme: 'calm', updatedAt: serverTimestamp() }), 'another account writes the theme');
  await assert.rejects(theme.saveAccountTheme(owner, uid, { theme: 'paper', accent: 'mint' }), /강조색/);
  await allowed(theme.saveAccountTheme(owner, uid, { theme: 'paper', accent: 'plum' }), 'owner saves the account theme');
  assert.deepEqual(theme.readGeuttunThemeChoice((await getDoc(accountTheme)).data()), { theme: 'paper', accent: 'plum' });
  await denied(getDoc(doc(other, 'users', uid, 'geuttunSettings', 'theme')), 'another account reads the theme');
  await allowed(getDoc(doc(admin, 'users', uid, 'geuttunSettings', 'theme')), 'admin reads the theme');
  await denied(setDoc(doc(admin, 'users', uid, 'geuttunSettings', 'theme'), { theme: 'calm', updatedAt: serverTimestamp() }), 'admin cannot write the theme');

  // --- Presets: preset document + one document per widget, written in one commit ----------
  const presetRef = doc(owner, 'users', uid, 'geuttunPresets', 'evening');
  const GENERATION = 'GenerationFixture01';
  const presetDoc = (overrides = {}) => ({ name: '저녁 배치', kind: 'windows', generation: GENERATION, version: 1, widgetCount: 1, updatedAt: serverTimestamp(), ...overrides });
  const presetWidgetDoc = (index, overrides = {}) => ({ ...presetWidget(index), presetVersion: 1, ...overrides });
  const savePresetRaw = (db, preset, widgets, id = 'evening') => {
    const batch = writeBatch(db);
    const ref = doc(db, 'users', uid, 'geuttunPresets', id);
    batch.set(ref, preset);
    widgets.forEach((entry, index) => batch.set(doc(ref, 'widgets', String(index)), entry));
    return batch.commit();
  };
  await denied(savePresetRaw(owner, presetDoc({ version: 2 }), [presetWidgetDoc(0, { presetVersion: 2 })]), 'new preset starts at version 1');
  const { generation: _omitted, ...withoutGeneration } = presetDoc();
  await denied(savePresetRaw(owner, withoutGeneration, [presetWidgetDoc(0)]), 'a preset has a generation');
  await denied(savePresetRaw(owner, presetDoc({ generation: 'short' }), [presetWidgetDoc(0)]), 'generation format');
  await denied(savePresetRaw(owner, presetDoc({ kind: 'android' }), [presetWidgetDoc(0)]), 'presets are Windows');
  await denied(savePresetRaw(owner, presetDoc({ name: 'C:\\layouts\\evening' }), [presetWidgetDoc(0)]), 'path as preset name');
  await denied(savePresetRaw(owner, presetDoc({ widgetCount: 33 }), []), 'at most 32 widgets');
  await denied(savePresetRaw(owner, presetDoc({ widgets: [] }), []), 'preset fields are allow-listed');
  await denied(savePresetRaw(owner, presetDoc(), [presetWidgetDoc(0, { rect: { x: 0, y: 0, width: 1.5, height: 0.2 } })]), 'rect is a 0..1 ratio');
  await denied(savePresetRaw(owner, presetDoc(), [presetWidgetDoc(0, { monitorSlot: 8 })]), 'monitor slot range');
  await denied(savePresetRaw(owner, presetDoc(), [presetWidgetDoc(0, { options: { memoBody: '본문' } })]), 'preset options are allow-listed');
  await denied(savePresetRaw(owner, presetDoc(), [presetWidgetDoc(0, { filePath: 'C:/x' })]), 'preset widget fields are allow-listed');
  await denied(savePresetRaw(owner, presetDoc(), [presetWidgetDoc(0, { presetVersion: 2 })]), 'widget carries the saved version');
  await denied(savePresetRaw(owner, presetDoc(), [presetWidgetDoc(0), presetWidgetDoc(1)]), 'widgets stay below widgetCount');
  await denied(savePresetRaw(other, presetDoc(), [presetWidgetDoc(0)]), 'another account writes a preset');
  await denied(savePresetRaw(admin, presetDoc(), [presetWidgetDoc(0)]), 'admin cannot write a preset');
  const fullPreset = Array.from({ length: 32 }, (_, index) => presetWidget(index));
  const v1 = await presets.savePreset(owner, uid, 'evening', { name: '저녁 배치', widgets: fullPreset }, null);
  assert.equal(v1.version, 1, 'owner saves a full 32-widget preset');
  assert.match(v1.generation, /^[A-Za-z0-9_-]{16,64}$/, 'a new preset gets a generation');
  await assert.rejects(presets.savePreset(owner, uid, 'evening', { name: '새 조합', widgets: [] }, null), (error) => error.name === 'PresetConflictError',
    'creating over an existing preset is a conflict');
  assert.equal((await presets.loadPreset(owner, uid, 'evening')).widgets.length, 32);
  await denied(setDoc(doc(presetRef, 'widgets', '0'), presetWidgetDoc(0, { rect: { x: 0.9, y: 0, width: 0.1, height: 0.1 } })),
    'a widget cannot change outside a preset save');
  const v2 = await presets.savePreset(owner, uid, 'evening', { name: '저녁 배치 2', widgets: [presetWidget(1), presetWidget(2)] }, v1);
  assert.deepEqual(v2, { generation: v1.generation, version: 2 }, 'saving again bumps the version and keeps the generation');
  const loaded = await presets.loadPreset(owner, uid, 'evening');
  assert.equal(loaded.version, 2);
  assert.equal(loaded.widgets.length, 2);
  assert.equal((await getDocs(collection(presetRef, 'widgets'))).size, 2, 'widgets beyond the new count are removed');
  await denied(updateDoc(presetRef, { version: 4, updatedAt: serverTimestamp() }), 'preset versions do not skip');
  await denied(updateDoc(presetRef, { version: 3, generation: 'AnotherGeneration1', updatedAt: serverTimestamp() }), 'the generation never changes on save');
  await denied(deleteDoc(doc(presetRef, 'widgets', '0')), 'a current widget cannot be deleted on its own');
  await allowed(getDocs(collection(admin, 'users', uid, 'geuttunPresets')), 'admin lists presets');
  await allowed(getDocs(collection(admin, 'users', uid, 'geuttunPresets', 'evening', 'widgets')), 'admin lists preset widgets');
  await denied(getDocs(collection(other, 'users', uid, 'geuttunPresets')), 'another account lists presets');
  await denied(getDocs(collection(other, 'users', uid, 'geuttunPresets', 'evening', 'widgets')), 'another account lists preset widgets');
  assert.equal(await presets.loadPreset(owner, uid, 'evening', v1), null, 'a pinned old version no longer loads');
  assert.equal((await presets.loadPreset(owner, uid, 'evening', v2)).widgets.length, 2, 'the pinned current version loads complete');

  // Two editors who both loaded version 2: one saves, the other gets a conflict, not a raw permission error.
  const editors = await Promise.allSettled([
    presets.savePreset(createClient(uid), uid, 'evening', { name: '편집 A', widgets: [presetWidget(3)] }, v2),
    presets.savePreset(createClient(uid), uid, 'evening', { name: '편집 B', widgets: [presetWidget(4), presetWidget(5), presetWidget(6)] }, v2),
  ]);
  assert.equal(editors.filter((entry) => entry.status === 'fulfilled').length, 1, 'exactly one concurrent editor wins');
  const loser = editors.find((entry) => entry.status === 'rejected');
  assert.equal(loser.reason.name, 'PresetConflictError', 'the other editor sees a conflict: ' + loser.reason);
  const v3 = editors.find((entry) => entry.status === 'fulfilled').value;
  const afterEditors = await presets.loadPreset(owner, uid, 'evening');
  assert.equal(afterEditors.version, 3);
  assert.equal((await getDocs(collection(presetRef, 'widgets'))).size, afterEditors.widgetCount, 'no widget left from the losing editor');

  // Another tab expands the preset, then this tab (holding the newer version) shrinks it: nothing stale remains.
  const expanded = await presets.savePreset(createClient(uid), uid, 'evening', { name: '확장', widgets: Array.from({ length: 10 }, (_, index) => presetWidget(index)) }, v3);
  await assert.rejects(presets.savePreset(owner, uid, 'evening', { name: '오래된 탭', widgets: [presetWidget(0)] }, v3),
    (error) => error.name === 'PresetConflictError', 'a tab holding the old version cannot shrink it');
  const shrunk = await presets.savePreset(owner, uid, 'evening', { name: '축소', widgets: [presetWidget(0)] }, expanded);
  assert.equal(shrunk.version, expanded.version + 1, 'shrink after reload');
  assert.equal((await getDocs(collection(presetRef, 'widgets'))).size, 1, 'shrinking removes every widget beyond the new count');

  const scratch = await presets.savePreset(owner, uid, 'scratch', { name: '임시', widgets: [presetWidget(0), presetWidget(1), presetWidget(2)] }, null);
  await assert.rejects(presets.deletePreset(owner, uid, 'scratch', { ...scratch, version: 7 }), (error) => error.name === 'PresetConflictError', 'delete checks the loaded version');
  await allowed(presets.deletePreset(owner, uid, 'scratch', scratch), 'owner deletes a preset with its widgets');
  assert.equal((await getDoc(doc(owner, 'users', uid, 'geuttunPresets', 'scratch'))).exists(), false);
  assert.equal((await getDocs(collection(owner, 'users', uid, 'geuttunPresets', 'scratch', 'widgets'))).size, 0, 'no widget remains after delete');
  const evening = await presets.savePreset(owner, uid, 'evening', { name: '저녁 배치 2', widgets: [presetWidget(1), presetWidget(2)] }, shrunk);
  const eveningVersion = evening.version;
  const eveningGeneration = evening.generation;

  // A request pinned to a deleted preset must not match a new preset created under the same id.
  const reuseA = await presets.savePreset(owner, uid, 'reuse', { name: '재사용 A', widgets: [presetWidget(0)] }, null);
  const pinned = await requests.submitChangeRequest(owner, uid, deviceId,
    { target: 'device', baseVersion: 2, changes: { presetId: 'reuse', presetGeneration: reuseA.generation, presetVersion: reuseA.version } });
  await allowed(presets.deletePreset(owner, uid, 'reuse', reuseA), 'delete the pinned preset');
  const reuseB = await presets.savePreset(owner, uid, 'reuse', { name: '재사용 B', widgets: [presetWidget(5), presetWidget(6)] }, null);
  assert.equal(reuseB.version, reuseA.version, 'the recreated preset starts at the same version');
  assert.notEqual(reuseB.generation, reuseA.generation, 'but with a new generation');
  assert.equal(await presets.loadPreset(owner, uid, 'reuse', reuseA), null, 'the old pinned request does not read the recreated preset');
  assert.equal((await presets.loadPreset(owner, uid, 'reuse', reuseB)).widgets.length, 2);
  assert.equal((await requests.startChangeRequest(owner, uid, deviceId, pinned.requestId)).state, 'started');
  assert.equal(await requests.rejectChangeRequest(owner, uid, deviceId, pinned.requestId, 'conflict', '조합이 다시 만들어졌습니다.'), true,
    'the device rejects the old pinned request as conflict');
  await denied(requests.submitChangeRequest(owner, uid, deviceId,
    { target: 'device', baseVersion: 2, changes: { presetId: 'reuse', presetGeneration: reuseA.generation, presetVersion: reuseA.version } }),
  'a new request cannot pin the deleted generation');
  await presets.deletePreset(owner, uid, 'reuse', reuseB);

  // --- Request creation -------------------------------------------------------------------
  const submit = (input, db = owner, target = deviceId) => requests.submitChangeRequest(db, uid, target, input);
  const widgetInput = { target: 'widget', widgetId: 'clock', baseVersion: 2, changes: { x: 40, locked: true } };
  const raw = (id, data, slot = 'widget-clock', db = owner) => {
    const batch = writeBatch(db);
    batch.set(doc(db, 'users', uid, 'devices', deviceId, 'changeRequests', id), data);
    batch.set(doc(db, 'users', uid, 'devices', deviceId, 'changeSlots', slot),
      { schemaVersion: 1, target: data.target, ...(data.widgetId ? { widgetId: data.widgetId } : {}), requestId: id, updatedAt: serverTimestamp() });
    return batch.commit();
  };
  const base = { schemaVersion: 2, target: 'widget', widgetId: 'clock', baseVersion: 2, changes: { x: 40 }, status: 'pending', requestedAt: serverTimestamp() };
  await allowed(raw('raw-valid', base), 'a hand-built valid request and slot pass');
  await denied(setDoc(doc(requestsRef, 'no-slot'), base), 'a request without its slot');
  await denied(setDoc(slotRef('widget-clock'), { schemaVersion: 1, target: 'widget', widgetId: 'clock', requestId: 'missing', updatedAt: serverTimestamp() }),
    'a slot without its request');
  await denied(raw('second-open', base), 'a second open request for the same target without replacing the first');
  await allowed(deleteDoc(doc(requestsRef, 'raw-valid')), 'owner deletes the hand-built request');
  for (const [label, input, slot] of [
    ['v1 schema', { ...base, schemaVersion: 1 }],
    ['starts pending', { ...base, status: 'applying' }],
    ['server requestedAt', { ...base, requestedAt: new Date() }],
    ['unknown target', { ...base, target: 'monitor' }],
    ['widget id format', { ...base, widgetId: 'Bad Id' }, 'widget-Bad Id'],
    ['widget needs widgetId', { ...base, widgetId: undefined }],
    ['device target has no widgetId', { ...base, target: 'device', changes: { theme: 'calm' } }, 'device'],
    ['baseVersion is an int', { ...base, baseVersion: 1.5 }],
    ['baseVersion not negative', { ...base, baseVersion: -1 }],
    ['empty changes', { ...base, changes: {} }],
    ['unknown change key', { ...base, changes: { url: 'https://x' } }],
    ['memo body change', { ...base, changes: { memoBody: '본문' } }],
    ['device key on a widget', { ...base, changes: { presetId: 'evening' } }],
    ['opacity range', { ...base, changes: { opacity: 5 } }],
    ['item token', { ...base, changes: { items: ['C:\\notes'] } }],
    ['override keys', { ...base, changes: { themeOverride: { font: 'Gulim' } } }],
    ['empty override map', { ...base, changes: { themeOverride: {} } }],
    ['no resolution fields at create', { ...base, resolvedAt: serverTimestamp() }],
    ['no startedAt at create', { ...base, startedAt: serverTimestamp() }],
    ['forbidden top-level field', { ...base, token: 'secret' }],
  ]) {
    const data = Object.fromEntries(Object.entries(input).filter(([, value]) => value !== undefined));
    await denied(raw('bad-' + randomUUID().slice(0, 8), data, slot), 'create: ' + label);
  }
  const deviceBase = { schemaVersion: 2, target: 'device', baseVersion: 2, changes: { theme: 'paper' }, status: 'pending', requestedAt: serverTimestamp() };
  for (const [label, changes] of [
    ['unknown theme', { theme: 'sepia' }],
    ['widget key on the device', { x: 1 }],
    ['presetId without version', { presetId: 'evening' }],
    ['preset without generation', { presetId: 'evening', presetVersion: eveningVersion }],
    ['stale preset version', { presetId: 'evening', presetGeneration: eveningGeneration, presetVersion: 1 }],
    ['other preset generation', { presetId: 'evening', presetGeneration: 'AnotherGeneration1', presetVersion: eveningVersion }],
    ['missing preset', { presetId: 'nope', presetGeneration: eveningGeneration, presetVersion: 1 }],
  ]) {
    await denied(raw('dev-' + randomUUID().slice(0, 8), { ...deviceBase, changes }, 'device'), 'device create: ' + label);
  }
  await denied(raw('bad-slot', base, 'widget-system'), 'slot id must match the target');
  await denied(submit(widgetInput, other), 'another account creates a request');
  await denied(submit(widgetInput, admin), 'admin creates a request');
  await denied(submit(widgetInput, owner, hexId()), 'requests need a registered device');
  await assert.rejects(submit({ ...widgetInput, changes: { x: 'far' } }), /x/, 'client validation');

  // --- Transitions: widget target ---------------------------------------------------------
  const first = await submit(widgetInput);
  assert.equal(first.replacedRequestId, null);
  const firstRef = doc(requestsRef, first.requestId);
  assert.equal((await getDoc(slotRef('widget-clock'))).data().requestId, first.requestId);
  await denied(updateDoc(firstRef, { status: 'applied', appliedVersion: 3, resolvedAt: serverTimestamp() }), 'pending never jumps to applied');
  await denied(updateDoc(firstRef, { status: 'expired', reason: 'expired', resolvedAt: serverTimestamp() }), 'a fresh request cannot expire');
  await denied(updateDoc(firstRef, { status: 'replaced', replacedBy: 'someone', resolvedAt: serverTimestamp() }), 'replaced needs the slot to move');
  await denied(updateDoc(firstRef, { status: 'applying', startedAt: new Date() }), 'startedAt is server time');
  await denied(updateDoc(firstRef, { status: 'applying', startedAt: serverTimestamp(), changes: { x: 1 } }), 'the body is immutable');

  const second = await submit({ ...widgetInput, changes: { x: 60 } });
  assert.equal(second.replacedRequestId, first.requestId, 'a new request replaces the pending one');
  const firstAfter = requests.readChangeRequest(first.requestId, (await getDoc(firstRef)).data());
  assert.equal(firstAfter.status, 'replaced');
  assert.equal(firstAfter.replacedBy, second.requestId);
  await denied(updateDoc(firstRef, { status: 'applying', startedAt: serverTimestamp() }), 'replaced is final');

  const started = await requests.startChangeRequest(owner, uid, deviceId, second.requestId);
  assert.equal(started.state, 'started');
  assert.equal((await requests.startChangeRequest(owner, uid, deviceId, second.requestId)).state, 'started', 'a restarted device resumes applying');
  await assert.rejects(submit({ ...widgetInput, changes: { x: 80 } }), (error) => error.name === 'ChangeRequestBusyError', 'applying blocks a new request');
  await denied(raw('bypass', { ...base, changes: { x: 90 } }), 'rules also block a second request while applying');
  const secondRef = doc(requestsRef, second.requestId);
  await denied(updateDoc(secondRef, { status: 'replaced', replacedBy: 'x', resolvedAt: serverTimestamp() }), 'applying cannot be replaced');
  await denied(updateDoc(secondRef, { status: 'applied', appliedVersion: 3, resolvedAt: serverTimestamp() }), 'applied needs the widget copy in the same commit');
  await denied((() => {
    const batch = writeBatch(owner);
    batch.set(widgetRef, widget({ schemaVersion: 2, x: 60, version: 3, themeOverride: { theme: 'minimal', accent: 'amber' } }));
    batch.update(secondRef, { status: 'applied', appliedVersion: 4, resolvedAt: serverTimestamp() });
    return batch.commit();
  })(), 'appliedVersion must be baseVersion + 1 and the written widget version');
  await allowed((() => {
    const batch = writeBatch(owner);
    batch.set(widgetRef, widget({ schemaVersion: 2, x: 60, version: 3, themeOverride: { theme: 'minimal', accent: 'amber' } }));
    assert.equal(requests.markChangeRequestApplied(batch, secondRef, started.request), 3);
    return batch.commit();
  })(), 'device applies the copy and status in one commit');
  await denied(updateDoc(secondRef, { status: 'rejected', reason: 'conflict', resolvedAt: serverTimestamp() }), 'applied is final');
  const applied = requests.readChangeRequest(second.requestId, (await getDoc(secondRef)).data());
  assert.equal(applied.status, 'applied');
  assert.equal(applied.appliedVersion, 3);

  // pending -> rejected, applying -> rejected, reason codes.
  const third = await submit({ ...widgetInput, baseVersion: 2 });
  assert.equal(third.replacedRequestId, null, 'a finished request does not need replacing');
  const thirdRef = doc(requestsRef, third.requestId);
  await denied(updateDoc(thirdRef, { status: 'rejected', reason: 'because', resolvedAt: serverTimestamp() }), 'reason is a code');
  await denied(updateDoc(thirdRef, { status: 'rejected', reason: 'conflict', reasonDetail: 'https://x', resolvedAt: serverTimestamp() }), 'detail cannot carry a URL');
  await denied(updateDoc(thirdRef, { status: 'rejected', reason: 'conflict', reasonDetail: 'x'.repeat(201), resolvedAt: serverTimestamp() }), 'detail length');
  await denied(updateDoc(thirdRef, { status: 'rejected', reason: 'expired', resolvedAt: serverTimestamp() }), 'expired is its own status');
  assert.equal(await requests.rejectChangeRequest(owner, uid, deviceId, third.requestId, 'conflict', '위젯 버전이 3입니다.'), true, 'pending -> rejected');
  assert.equal(await requests.rejectChangeRequest(owner, uid, deviceId, third.requestId, 'locked'), false, 'rejected is final');
  const fourth = await submit({ ...widgetInput, baseVersion: 3, changes: { width: 400 } });
  await requests.startChangeRequest(owner, uid, deviceId, fourth.requestId);
  assert.equal(await requests.rejectChangeRequest(owner, uid, deviceId, fourth.requestId, 'locked'), true, 'applying -> rejected');

  // baseVersion is bound to the target's version before the applied commit.
  const fifth = await submit({ ...widgetInput, baseVersion: 3, changes: { width: 380 } });
  const fifthStart = await requests.startChangeRequest(owner, uid, deviceId, fifth.requestId);
  await allowed(setDoc(widgetRef, widget({ schemaVersion: 2, x: 61, version: 4 })), 'the device uploads a local edit meanwhile');
  const fifthRef = doc(requestsRef, fifth.requestId);
  await denied((() => {
    const batch = writeBatch(owner);
    batch.set(widgetRef, widget({ schemaVersion: 2, width: 380, version: 5 }));
    batch.update(fifthRef, { status: 'applied', appliedVersion: 5, resolvedAt: serverTimestamp() });
    return batch.commit();
  })(), 'applied cannot skip over a version the request did not see');
  await denied((() => {
    const batch = writeBatch(owner);
    batch.set(widgetRef, widget({ schemaVersion: 2, width: 380, version: 5 }));
    requests.markChangeRequestApplied(batch, fifthRef, fifthStart.request);
    return batch.commit();
  })(), 'applied with baseVersion + 1 fails once the target moved');
  assert.equal(await requests.rejectChangeRequest(owner, uid, deviceId, fifth.requestId, 'conflict'), true, 'the device rejects the stale request as conflict');

  // Android: themeOverride null and opacity are valid requests; position is rejected by the device.
  const androidRequest = await requests.submitChangeRequest(owner, uid, androidId,
    { target: 'widget', widgetId: 'todo', baseVersion: 1, changes: { themeOverride: null, opacity: 70 } });
  assert.ok(androidRequest.requestId);
  const androidMove = await requests.submitChangeRequest(owner, uid, androidId,
    { target: 'widget', widgetId: 'todo', baseVersion: 1, changes: { x: 10 } });
  assert.equal(androidMove.replacedRequestId, androidRequest.requestId);
  assert.equal(await requests.rejectChangeRequest(owner, uid, androidId, androidMove.requestId, 'unsupported'), true);

  // --- Transitions: device target ---------------------------------------------------------
  const deviceRequest = await submit({ target: 'device', baseVersion: 2, changes: { theme: 'paper', accent: null, presetId: 'evening', presetGeneration: eveningGeneration, presetVersion: eveningVersion } });
  assert.equal((await getDoc(slotRef('device'))).data().requestId, deviceRequest.requestId);
  await denied(raw('second-device', { ...deviceBase, changes: { presetId: 'evening', presetGeneration: eveningGeneration, presetVersion: eveningVersion } }, 'device'), 'second open device request');
  await denied(requests.submitChangeRequest(owner, uid, androidId, { target: 'device', baseVersion: 0, changes: { presetId: 'evening', presetGeneration: eveningGeneration, presetVersion: eveningVersion } }),
    'android cannot take a preset');
  await allowed(requests.submitChangeRequest(owner, uid, androidId, { target: 'device', baseVersion: 0, changes: { theme: null } }),
    'android device theme back to inherit');
  await requests.startChangeRequest(owner, uid, deviceId, deviceRequest.requestId);
  const deviceRequestRef = doc(requestsRef, deviceRequest.requestId);
  await denied((() => {
    const batch = writeBatch(owner);
    batch.update(deviceRef, { theme: 'paper', presetId: 'evening', presetGeneration: eveningGeneration, presetVersion: eveningVersion, settingsVersion: 3 });
    requests.markChangeRequestApplied(batch, deviceRequestRef, { baseVersion: 2 });
    return batch.commit();
  })(), 'device applied commit must carry a heartbeat');
  await allowed((() => {
    const batch = writeBatch(owner);
    batch.update(deviceRef, { theme: 'paper', presetId: 'evening', presetGeneration: eveningGeneration, presetVersion: eveningVersion, settingsVersion: 3, lastSeenAt: serverTimestamp() });
    requests.markChangeRequestApplied(batch, deviceRequestRef, { baseVersion: 2 });
    return batch.commit();
  })(), 'device applies settings and status in one commit');
  assert.equal((await getDoc(deviceRef)).data().settingsVersion, 3);

  // --- Race: web replacement against device start -------------------------------------------
  const outcomes = { started: 0, replaced: 0 };
  for (let round = 0; round < 6; round += 1) {
    const widgetId = 'race-' + round;
    const pending = await submit({ target: 'widget', widgetId, baseVersion: 1, changes: { opacity: 50 } });
    const web = owner;
    const deviceClient = createClient(uid);
    const [webResult, deviceResult] = await Promise.allSettled([
      requests.submitChangeRequest(web, uid, deviceId, { target: 'widget', widgetId, baseVersion: 1, changes: { opacity: 60 } }),
      requests.startChangeRequest(deviceClient, uid, deviceId, pending.requestId),
    ]);
    assert.equal(deviceResult.status, 'fulfilled', 'device start settles: ' + deviceResult.reason);
    const final = (await getDoc(doc(requestsRef, pending.requestId))).data();
    const open = (await getDocs(requestsRef)).docs.filter((entry) => entry.data().widgetId === widgetId && ['pending', 'applying'].includes(entry.data().status));
    assert.equal(open.length, 1, 'exactly one open request per target after the race');
    if (deviceResult.value.state === 'started') {
      assert.equal(final.status, 'applying');
      assert.equal(webResult.status, 'rejected');
      assert.equal(webResult.reason.name, 'ChangeRequestBusyError', 'web sees the started request');
      outcomes.started += 1;
    } else {
      assert.equal(deviceResult.value.state, 'closed');
      assert.equal(final.status, 'replaced');
      assert.equal(webResult.status, 'fulfilled');
      assert.equal(final.replacedBy, webResult.value.requestId);
      outcomes.replaced += 1;
    }
  }
  // Two web tabs replacing at once still leave one pending request.
  const tabs = await Promise.allSettled([1, 2, 3].map((index) =>
    requests.submitChangeRequest(createClient(uid), uid, deviceId, { target: 'widget', widgetId: 'tabs', baseVersion: 1, changes: { opacity: 50 + index } })));
  assert.ok(tabs.every((entry) => entry.status === 'fulfilled'), 'concurrent web requests all commit in turn');
  const tabOpen = (await getDocs(requestsRef)).docs.filter((entry) => entry.data().widgetId === 'tabs' && entry.data().status === 'pending');
  assert.equal(tabOpen.length, 1, 'one pending request after concurrent web requests');
  assert.equal((await getDoc(slotRef('widget-tabs'))).data().requestId, tabOpen[0].id);

  // --- Expiry (7 days from server requestedAt) ----------------------------------------------
  const old = AdminTimestamp.fromMillis(Date.now() - 7 * DAY - 60_000);
  const seedOld = async (id, widgetId, status) => {
    await adminDb.doc(`users/${uid}/devices/${deviceId}/changeRequests/${id}`).set({
      schemaVersion: 2, target: 'widget', widgetId, baseVersion: 1, changes: { opacity: 40 }, status, requestedAt: old,
      ...(status === 'applying' ? { startedAt: old } : {}),
    });
    await adminDb.doc(`users/${uid}/devices/${deviceId}/changeSlots/widget-${widgetId}`).set({
      schemaVersion: 1, target: 'widget', widgetId, requestId: id, updatedAt: old,
    });
  };
  await seedOld('old-pending', 'old-a', 'pending');
  await denied(updateDoc(doc(requestsRef, 'old-pending'), { status: 'applying', startedAt: serverTimestamp() }), 'an expired request cannot start');
  assert.equal((await requests.startChangeRequest(owner, uid, deviceId, 'old-pending')).state, 'expired', 'device marks it expired on reconnect');
  const expired = requests.readChangeRequest('old-pending', (await getDoc(doc(requestsRef, 'old-pending'))).data());
  assert.equal(expired.status, 'expired');
  assert.equal(expired.reason, 'expired');
  // A request started before a long outage: the device restarts after 7 days and reports its saved result.
  await allowed(setDoc(doc(deviceRef, 'widgets', 'old-b'), widget({ kind: 'clock' })), 'target of the old started request');
  await seedOld('old-applying', 'old-b', 'applying');
  await denied(updateDoc(doc(requestsRef, 'old-applying'), { status: 'expired', reason: 'expired', resolvedAt: serverTimestamp() }), 'a started request does not expire');
  const resumed = await requests.startChangeRequest(owner, uid, deviceId, 'old-applying');
  assert.equal(resumed.state, 'started', 'the restarted device resumes the started request');
  assert.equal(requests.isChangeRequestExpired(resumed.request), false, 'the web does not show a started request as expired');
  await assert.rejects(submit({ target: 'widget', widgetId: 'old-b', baseVersion: 1, changes: { opacity: 30 } }),
    (error) => error.name === 'ChangeRequestBusyError', 'the slot stays held until the device reports');
  await allowed((() => {
    const batch = writeBatch(owner);
    batch.set(doc(deviceRef, 'widgets', 'old-b'), widget({ kind: 'clock', opacity: 40, version: 2 }));
    requests.markChangeRequestApplied(batch, doc(requestsRef, 'old-applying'), resumed.request);
    return batch.commit();
  })(), 'the saved result is reported after the restart');
  await seedOld('old-lost', 'old-d', 'applying');
  assert.equal(await requests.rejectChangeRequest(owner, uid, deviceId, 'old-lost', 'invalid', '저장된 적용 결과가 없습니다.'), true,
    'a device without a saved result rejects the started request');
  await seedOld('old-web', 'old-c', 'pending');
  assert.equal(requests.isChangeRequestExpired(requests.readChangeRequest('old-web', (await getDoc(doc(requestsRef, 'old-web'))).data())), true,
    'the web shows an unmarked old request as expired');
  const afterOld = await submit({ target: 'widget', widgetId: 'old-c', baseVersion: 1, changes: { opacity: 45 } });
  assert.equal(afterOld.replacedRequestId, 'old-web', 'a new request replaces an expired-but-unmarked one');

  // --- v1 documents stay readable -------------------------------------------------------------
  await adminDb.doc(`users/${uid}/devices/${deviceId}/changeRequests/legacy-v1`).set({
    schemaVersion: 1, widgetId: 'clock', baseVersion: 1, changes: { x: 1 }, status: 'pending', requestedAt: old,
  });
  const legacy = requests.readChangeRequest('legacy-v1', (await getDoc(doc(requestsRef, 'legacy-v1'))).data());
  assert.equal(legacy.schemaVersion, 1);
  await denied(updateDoc(doc(requestsRef, 'legacy-v1'), { status: 'applying', startedAt: serverTimestamp() }), 'v1 requests are read-only');
  assert.equal((await requests.startChangeRequest(owner, uid, deviceId, 'legacy-v1')).state, 'closed');

  // --- Admin and other accounts ---------------------------------------------------------------
  const asAdmin = (...path) => doc(admin, 'users', uid, 'devices', deviceId, ...path);
  await allowed(getDocs(collection(asAdmin(), 'changeRequests')), 'admin lists requests');
  await allowed(getDocs(collection(asAdmin(), 'changeSlots')), 'admin lists slots');
  await denied(updateDoc(asAdmin('changeRequests', tabOpen[0].id), { status: 'applying', startedAt: serverTimestamp() }), 'admin cannot start');
  await denied(setDoc(asAdmin('changeSlots', 'widget-tabs'), { schemaVersion: 1, target: 'widget', widgetId: 'tabs', requestId: 'x', updatedAt: serverTimestamp() }),
    'admin cannot move a slot');
  await denied(getDocs(collection(other, 'users', uid, 'devices', deviceId, 'changeSlots')), 'another account lists slots');
  await denied(getDoc(doc(other, 'users', uid, 'devices', deviceId, 'changeRequests', tabOpen[0].id)), 'another account reads a request');
  await denied(updateDoc(doc(other, 'users', uid, 'devices', deviceId, 'changeRequests', tabOpen[0].id), { status: 'applying', startedAt: serverTimestamp() }),
    'another account starts a request');
  await denied(deleteDoc(doc(other, 'users', uid, 'devices', deviceId, 'changeSlots', 'widget-tabs')), 'another account deletes a slot');
  await allowed(deleteDoc(asAdmin('changeSlots', 'widget-tabs')), 'admin deletes a slot');
  await allowed(deleteDoc(asAdmin('changeRequests', tabOpen[0].id)), 'admin deletes a request');
  await allowed(deleteDoc(doc(admin, 'users', uid, 'geuttunPresets', 'evening', 'widgets', '0')), 'admin deletes a preset widget');
  await allowed(deleteDoc(doc(admin, 'users', uid, 'geuttunPresets', 'evening')), 'admin deletes a preset');
  await allowed(deleteDoc(doc(admin, 'users', uid, 'geuttunSettings', 'theme')), 'admin deletes the theme');

  // --- Large removals: requests/slots/screens first, every widget copy with the device last ----
  // Seeded with the Admin SDK so the fixture is not limited by the rules; removal runs as a client.
  const seedLargeDevice = async ({ requestCount, slotCount, displayCount, widgetCount }) => {
    const id = hexId();
    const base = `users/${uid}/devices/${id}`;
    const now = AdminTimestamp.now();
    const writes = [[base, {
      schemaVersion: 1, kind: 'windows', reportedName: 'DESKTOP-LARGE', appVersion: '1.6.0.0', osVersion: 'Windows 10.0.26100',
      capabilities: ['widget-layout', 'widget-theme'], widgetCount: Math.min(widgetCount, 64), lastSeenAt: now, createdAt: now,
    }]];
    for (let index = 0; index < requestCount; index += 1) {
      writes.push([`${base}/changeRequests/req-${index}`, {
        schemaVersion: 2, target: 'widget', widgetId: 'w-' + (index % 12), baseVersion: 1, changes: { opacity: 50 }, status: 'rejected',
        reason: 'conflict', requestedAt: now, resolvedAt: now,
      }]);
    }
    for (let index = 0; index < slotCount; index += 1) {
      writes.push([`${base}/changeSlots/widget-w-${index}`, { schemaVersion: 1, target: 'widget', widgetId: 'w-' + index, requestId: 'req-' + index, updatedAt: now }]);
    }
    for (let index = 0; index < displayCount; index += 1) {
      const { id: screenId, ...screen } = screens[index % screens.length];
      writes.push([`${base}/displays/${screenId}-${index}`, { schemaVersion: 1, ...screen, updatedAt: now }]);
    }
    for (let index = 0; index < widgetCount; index += 1) {
      writes.push([`${base}/widgets/w-${index}`, {
        schemaVersion: 2, kind: 'clock', monitor: 'DISPLAY1', x: 10, y: 10, width: 200, height: 100, layer: 'desktop', locked: false,
        opacity: 90, scale: 100, items: ['date'], themeOverride: { theme: 'calm' }, version: 1, updatedAt: now,
      }]);
    }
    for (let start = 0; start < writes.length; start += 500) {
      const batch = adminDb.batch();
      writes.slice(start, start + 500).forEach(([path, data]) => batch.set(adminDb.doc(path), data));
      await batch.commit();
    }
    return id;
  };
  const remaining = async (db, id) => {
    const ref = doc(db, 'users', uid, 'devices', id);
    const sizes = await Promise.all(['widgets', 'changeRequests', 'changeSlots', 'displays'].map(async (name) => (await getDocs(collection(ref, name))).size));
    return { device: (await getDoc(ref)).exists(), widgets: sizes[0], changeRequests: sizes[1], changeSlots: sizes[2], displays: sizes[3] };
  };
  const nothingLeft = { device: false, widgets: 0, changeRequests: 0, changeSlots: 0, displays: 0 };

  // The case from review: 486 requests + 12 slots fill the first 498 places of a 499 chunk.
  const reviewCase = await seedLargeDevice({ requestCount: 486, slotCount: 12, displayCount: 0, widgetCount: 12 });
  await denied((() => {
    const batch = writeBatch(owner);
    const ref = doc(owner, 'users', uid, 'devices', reviewCase);
    for (let index = 0; index < 486; index += 1) batch.delete(doc(ref, 'changeRequests', 'req-' + index));
    for (let index = 0; index < 12; index += 1) batch.delete(doc(ref, 'changeSlots', 'widget-w-' + index));
    batch.delete(doc(ref, 'widgets', 'w-0'));
    return batch.commit();
  })(), 'a chunk that carries a schemaVersion 2 copy without the device is refused');
  await allowed(devices.removeDevice(owner, uid, reviewCase), 'owner removes a device with 486 requests, 12 slots and 12 themed copies');
  assert.deepEqual(await remaining(owner, reviewCase), nothingLeft, 'nothing remains after the large removal');

  const adminCase = await seedLargeDevice({ requestCount: 486, slotCount: 12, displayCount: 5, widgetCount: 12 });
  await allowed(devices.removeDevice(admin, uid, adminCase), 'admin removes the same large device');
  assert.deepEqual(await remaining(owner, adminCase), nothingLeft);

  // More copies than fit next to the device delete: the overflow goes first with a widgetSyncAt stamp.
  const overflowCase = await seedLargeDevice({ requestCount: 520, slotCount: 3, displayCount: 2, widgetCount: 510 });
  await allowed(devices.removeDevice(owner, uid, overflowCase), 'owner removes a device with 510 themed copies');
  assert.deepEqual(await remaining(owner, overflowCase), nothingLeft);
  const adminOverflow = await seedLargeDevice({ requestCount: 0, slotCount: 0, displayCount: 0, widgetCount: 510 });
  await allowed(devices.removeDevice(admin, uid, adminOverflow), 'admin removes a device with 510 themed copies without the stamp');
  assert.deepEqual(await remaining(owner, adminOverflow), nothingLeft);

  // --- Removal clears requests, slots and screens -----------------------------------------------
  await allowed(devices.removeDevice(owner, uid, deviceId), 'owner removes the device');
  assert.equal((await getDocs(requestsRef)).size, 0);
  assert.equal((await getDocs(collection(deviceRef, 'changeSlots'))).size, 0);
  assert.equal((await getDocs(displaysRef)).size, 0, 'screen documents are removed with the device');

  console.log(`PASS Firestore emulator: change requests v2 (creation checks, every transition, slots, applied bound to baseVersion, pending-only expiry, restart recovery, v1 read-only), race web replace vs device start (${outcomes.started} started, ${outcomes.replaced} replaced), concurrent web tabs, 5 and 16 screens with detach, device settings/settingsVersion, stage-1 Windows boundary, account theme, presets (concurrent editors, shrink, delete, pinned versions, id reuse gets a new generation), stage-1 prune cannot delete schemaVersion 2 copies, large removals (486 requests + 12 slots + 12 themed copies, 510-copy overflow, owner and admin), admin read/delete only, cross-account denial, forbidden fields`);
} finally {
  await Promise.all(apps.map(async ({ app, db }) => {
    await firestore.terminate(db);
    await deleteApp(app);
  }));
  await deleteAdminApp(adminApp);
}
