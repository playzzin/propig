// 그뚠웹 관제탑(4단계-B) 왕복 검사: 웹이 공용 코드로 요청을 만들고, 계약대로 요청을 적용하는
// 가짜 기기가 결과를 쓰면, 웹이 '적용됨'·거절 사유·만료를 올바르게 보여 주는지 확인한다.
// Run against an isolated emulator only (no production data):
//   FIRESTORE_EMULATOR_HOST=127.0.0.1:8196 node scripts/verify-geuttun-control-tower-emulator.mjs
// Contract: docs/geuttun-3device-widget-plan.md (4단계). Screen helpers: src/lib/geuttunControl.ts.
import assert from 'node:assert/strict';
import { randomUUID } from 'node:crypto';
import { readFile } from 'node:fs/promises';
import { deleteApp as deleteAdminApp, initializeApp as initializeAdminApp } from 'firebase-admin/app';
import { getFirestore as getAdminFirestore, Timestamp as AdminTimestamp } from 'firebase-admin/firestore';
import { deleteApp, initializeApp } from 'firebase/app';
import * as firestore from 'firebase/firestore';
import ts from 'typescript';

const emulator = '127.0.0.1:8196';
assert.equal(process.env.FIRESTORE_EMULATOR_HOST, emulator, 'An isolated localhost:8196 emulator is required');

const projectId = 'demo-propig-console';
const databaseId = 'pppp';
const uid = 'console-owner-' + randomUUID();
const apps = [];
firestore.setLogLevel('silent');
const { serverTimestamp, doc, setDoc, getDoc, getDocs, collection, writeBatch, runTransaction, updateDoc } = firestore;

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

function createClient(sub) {
  const app = initializeApp({ projectId, apiKey: 'demo-key', appId: 'demo-app' }, randomUUID());
  const db = firestore.getFirestore(app, databaseId);
  apps.push(app);
  firestore.connectFirestoreEmulator(db, '127.0.0.1', 8196, { mockUserToken: { sub, admin: false, role: 'user' } });
  return db;
}

const hexId = () => randomUUID().replaceAll('-', '');
const DAY = 24 * 60 * 60 * 1000;
const modules = { 'firebase/firestore': firestore };
const requests = await loadModule('../src/lib/geuttunChangeRequests.ts', modules);
const presets = await loadModule('../src/lib/geuttunPresets.ts', modules);
const devices = await loadModule('../src/lib/geuttunDevices.ts', modules);
const theme = await loadModule('../src/lib/geuttunTheme.ts', modules);
const control = await loadModule('../src/lib/geuttunControl.ts', modules);

// --- Fake device: applies requests the way the contract says a device must -----------------
// 1. claim pending -> applying (startChangeRequest), 2. compare baseVersion, lock, support and
// values, 3. write the applied copy and `applied` in one commit, 4. presets load the pinned
// generation and version.
class FakeDevice {
  constructor(db, deviceId, kind) {
    this.db = db;
    this.deviceId = deviceId;
    this.kind = kind;
    this.ref = doc(db, 'users', uid, 'devices', deviceId);
    this.editing = false;
  }

  async openRequests() {
    const snapshot = await getDocs(collection(this.ref, 'changeRequests'));
    return snapshot.docs.map(entry => requests.readChangeRequest(entry.id, entry.data()))
      .filter(request => requests.OPEN_CHANGE_REQUEST_STATUSES.includes(request.status));
  }

  /** Processes every open request (heartbeat). Returns { requestId: outcome }. */
  async sync(now = Date.now()) {
    const outcomes = {};
    for (const open of await this.openRequests()) outcomes[open.id] = await this.apply(open.id, now);
    return outcomes;
  }

  async apply(requestId, now = Date.now()) {
    const started = await requests.startChangeRequest(this.db, uid, this.deviceId, requestId, now);
    if (started.state !== 'started') return started.state === 'closed' ? started.status : started.state;
    const request = started.request;
    const reject = async (reason, detail) => {
      await requests.rejectChangeRequest(this.db, uid, this.deviceId, requestId, reason, detail);
      return 'rejected:' + reason;
    };
    const requestRef = requests.changeRequestRef(this.db, uid, this.deviceId, requestId);

    if (request.target === 'widget') {
      const widgetRef = doc(this.ref, 'widgets', request.widgetId);
      const current = await getDoc(widgetRef);
      if (!current.exists()) return reject('invalid', '없는 위젯');
      const widget = current.data();
      if (this.kind === 'android' && requests.unsupportedOnAndroid(request.changes).length) return reject('unsupported');
      if (widget.version !== request.baseVersion) return reject('conflict');
      const placement = ['monitor', 'x', 'y', 'width', 'height'].some(key => key in request.changes);
      if (this.editing || (widget.locked && placement && request.changes.locked !== false)) return reject('locked');
      const changes = { ...request.changes };
      const next = { ...widget, ...changes, schemaVersion: 2, version: request.baseVersion + 1, updatedAt: serverTimestamp() };
      if ('themeOverride' in changes) next.themeOverride = theme.applyGeuttunThemeChange(widget.themeOverride, changes.themeOverride);
      const batch = writeBatch(this.db);
      batch.set(widgetRef, next);
      requests.markChangeRequestApplied(batch, requestRef, request);
      await batch.commit();
      return 'applied';
    }

    const device = (await getDoc(this.ref)).data();
    if ((device.settingsVersion ?? 0) !== request.baseVersion) return reject('conflict');
    const changes = request.changes;
    const update = { settingsVersion: request.baseVersion + 1, lastSeenAt: serverTimestamp() };
    for (const key of ['theme', 'accent']) {
      if (key in changes) update[key] = changes[key] ?? firestore.deleteField();
    }
    if ('presetId' in changes) {
      if (this.kind !== 'windows') return reject('unsupported');
      if (changes.presetId === null) {
        Object.assign(update, { presetId: firestore.deleteField(), presetGeneration: firestore.deleteField(), presetVersion: firestore.deleteField() });
      } else {
        const preset = await presets.loadPreset(this.db, uid, changes.presetId, { generation: changes.presetGeneration, version: changes.presetVersion });
        if (!preset) return reject('conflict', '조합이 바뀌었거나 지워졌습니다');
        this.appliedPreset = preset;
        Object.assign(update, { presetId: changes.presetId, presetGeneration: changes.presetGeneration, presetVersion: changes.presetVersion });
      }
    }
    const nextTheme = update.theme === undefined ? device.theme : typeof update.theme === 'string' ? update.theme : null;
    const nextAccent = update.accent === undefined ? device.accent : typeof update.accent === 'string' ? update.accent : null;
    if (nextTheme && nextAccent && !theme.isAccentAllowed(nextTheme, nextAccent)) return reject('invalid', '테마가 허용하지 않는 강조색');
    const batch = writeBatch(this.db);
    batch.update(this.ref, update);
    requests.markChangeRequestApplied(batch, requestRef, request);
    await batch.commit();
    return 'applied';
  }
}

const adminApp = initializeAdminApp({ projectId }, 'console-admin-' + randomUUID());
const adminDb = getAdminFirestore(adminApp, databaseId);

function deviceDoc(kind, overrides = {}) {
  return {
    schemaVersion: 1, kind, reportedName: kind === 'windows' ? 'DESKTOP-CONSOLE' : 'Pixel 9', appVersion: '1.6.0',
    osVersion: kind === 'windows' ? 'Windows 10.0.26100' : 'Android 15', capabilities: kind === 'windows' ? ['widget-layout', 'widget-theme'] : ['widget-theme'],
    widgetCount: 3, lastSeenAt: serverTimestamp(), createdAt: serverTimestamp(), ...overrides,
  };
}

function widgetDoc(overrides = {}) {
  return {
    schemaVersion: 2, kind: 'clock', monitor: 'DISPLAY1', x: 40, y: 40, width: 320, height: 180, layer: 'desktop', locked: false,
    opacity: 90, scale: 100, items: ['date'], themeOverride: {}, version: 1, updatedAt: serverTimestamp(), ...overrides,
  };
}

const screens = [
  { id: 'scr-primary-0001', name: 'DISPLAY1', primary: true, bounds: { x: 0, y: 0, width: 3840, height: 2160 }, workArea: { x: 0, y: 0, width: 3840, height: 2088 }, scale: 1.5 },
  { id: 'scr-left-0000002', name: 'DISPLAY2', primary: false, bounds: { x: -1920, y: 0, width: 1920, height: 1080 }, workArea: { x: -1920, y: 0, width: 1920, height: 1040 }, scale: 1 },
  { id: 'scr-right-000003', name: 'DISPLAY3', primary: false, bounds: { x: 3840, y: 0, width: 2560, height: 1440 }, workArea: { x: 3840, y: 0, width: 2560, height: 1392 }, scale: 1.25 },
];

const readRequests = async (db, deviceId) => (await getDocs(collection(db, 'users', uid, 'devices', deviceId, 'changeRequests'))).docs
  .map(entry => requests.readChangeRequest(entry.id, entry.data()))
  .sort((a, b) => (b.requestedAt?.getTime() ?? 0) - (a.requestedAt?.getTime() ?? 0));
const readRequest = async (db, deviceId, id) => requests.readChangeRequest(id, (await getDoc(requests.changeRequestRef(db, uid, deviceId, id))).data());
const readWidget = async (db, deviceId, id) => devices.readDeviceWidget(id, (await getDoc(doc(db, 'users', uid, 'devices', deviceId, 'widgets', id))).data());

try {
  const web = createClient(uid);
  const web2 = createClient(uid); // a second browser tab
  const pcDb = createClient(uid);
  const phoneDb = createClient(uid);

  // --- Setup: a Windows PC with 3 screens and 3 widgets, an Android phone ---------------------
  const pcId = hexId();
  const pc = new FakeDevice(pcDb, pcId, 'windows');
  {
    const batch = writeBatch(pcDb);
    batch.set(pc.ref, deviceDoc('windows', { displayCount: screens.length }));
    screens.forEach(({ id, ...screen }) => batch.set(doc(pc.ref, 'displays', id), { schemaVersion: 1, ...screen, updatedAt: serverTimestamp() }));
    batch.set(doc(pc.ref, 'widgets', 'clock'), widgetDoc());
    batch.set(doc(pc.ref, 'widgets', 'system'), widgetDoc({ kind: 'system', monitor: 'DISPLAY2', x: 100, y: 80, width: 300, height: 220 }));
    batch.set(doc(pc.ref, 'widgets', 'memo'), widgetDoc({ kind: 'memo', locked: true, x: 900, y: 500 }));
    await batch.commit();
  }
  const phoneId = hexId();
  const phone = new FakeDevice(phoneDb, phoneId, 'android');
  await setDoc(phone.ref, deviceDoc('android', { widgetCount: 1 }));
  await setDoc(doc(phone.ref, 'widgets', 'todo'), widgetDoc({ kind: 'todo', monitor: null, x: 0, y: 0 }));

  // --- 1. Minimap drag: DISPLAY1 -> DISPLAY3, request, device applies, web shows 적용됨 ---------
  const displays = (await getDocs(collection(web, 'users', uid, 'devices', pcId, 'displays'))).docs
    .map(entry => devices.readDeviceDisplay(entry.id, entry.data()));
  let clock = await readWidget(web, pcId, 'clock');
  const layout = control.buildMinimapLayout(displays, [control.placementOf(clock)]);
  assert.equal(layout.mode, 'displays');
  assert.deepEqual(layout.displays.map(entry => entry.display.name), ['DISPLAY1', 'DISPLAY2', 'DISPLAY3'], 'minimap screens in preset slot order');
  assert.deepEqual(layout.world, { x: -1920, y: 0, width: 3840 + 1920 + 2560, height: 2160 }, 'minimap world is the union of screen bounds');
  const start = control.placementRect(control.placementOf(clock), layout);
  assert.deepEqual(start, { x: 60, y: 60, width: 480, height: 270 }, 'DIP x 150% on the primary screen');
  const dropped = control.rectToPlacement({ ...start, x: 3840 + 250, y: 125 }, control.placementOf(clock), layout);
  assert.deepEqual(dropped, { monitor: 'DISPLAY3', x: 200, y: 100, width: 384, height: 216 }, 'drop on DISPLAY3 becomes DIP of that work area at 125%');
  const moveChanges = control.placementChanges(control.placementOf(clock), dropped);
  const moved = await requests.submitChangeRequest(web, uid, pcId, { target: 'widget', widgetId: 'clock', baseVersion: clock.version, changes: moveChanges });
  let latest = control.latestRequestByWidget(await readRequests(web, pcId)).get('clock');
  assert.equal(control.displayStatus(latest), 'pending');
  assert.equal(control.REQUEST_STATUS_LABELS.pending, '기기 대기 중');
  assert.deepEqual(control.requestedPlacement(clock, latest.changes), dropped, 'the minimap draws the requested placement');
  assert.equal((await pc.sync())[moved.requestId], 'applied');
  latest = await readRequest(web, pcId, moved.requestId);
  assert.equal(control.REQUEST_STATUS_LABELS[control.displayStatus(latest)], '적용됨', 'web shows 적용됨 after the device applies');
  assert.equal(latest.appliedVersion, 2);
  clock = await readWidget(web, pcId, 'clock');
  assert.deepEqual(control.placementOf(clock), dropped, 'the copy is at the requested placement');
  console.log('PASS minimap drag -> widget request -> device applies -> 적용됨');

  // Keyboard: arrows move by 10 DIP, Shift+arrows resize, minimum size holds.
  assert.deepEqual(control.nudgePlacement(dropped, 'ArrowRight', false, 10), { ...dropped, x: 210 });
  assert.deepEqual(control.nudgePlacement(dropped, 'ArrowUp', true, 10), { ...dropped, height: 206 });
  assert.equal(control.nudgePlacement({ ...dropped, width: 45 }, 'ArrowLeft', true, 10).width, control.WIDGET_MIN_DIP);
  assert.equal(control.nudgePlacement(dropped, 'Tab', false, 10), null);

  // --- 2. Two tabs edit the same widget: the first becomes replaced -----------------------------
  const system = await readWidget(web, pcId, 'system');
  const first = await requests.submitChangeRequest(web, uid, pcId, { target: 'widget', widgetId: 'system', baseVersion: system.version, changes: { x: 150 } });
  const second = await requests.submitChangeRequest(web2, uid, pcId, { target: 'widget', widgetId: 'system', baseVersion: system.version, changes: { x: 150, opacity: 70 } });
  assert.equal(second.replacedRequestId, first.requestId, 'the second tab replaces the pending request');
  const replaced = await readRequest(web, pcId, first.requestId);
  assert.equal(replaced.status, 'replaced');
  assert.equal(replaced.replacedBy, second.requestId);
  assert.equal(control.REQUEST_STATUS_LABELS.replaced, '새 요청으로 바뀜');
  // Racing tabs: both submit at once, exactly one stays open.
  const raced = await Promise.all([
    requests.submitChangeRequest(web, uid, pcId, { target: 'widget', widgetId: 'system', baseVersion: system.version, changes: { y: 90 } }),
    requests.submitChangeRequest(web2, uid, pcId, { target: 'widget', widgetId: 'system', baseVersion: system.version, changes: { y: 95 } }),
  ]);
  const systemOpen = (await readRequests(web, pcId)).filter(request => request.widgetId === 'system' && request.status === 'pending');
  assert.equal(systemOpen.length, 1, 'concurrent web edits leave one open request');
  assert.ok(raced.some(result => result.requestId === systemOpen[0].id));
  const outcomes = await pc.sync();
  assert.equal(outcomes[systemOpen[0].id], 'applied', 'the device applies only the newest request');
  assert.equal(control.latestRequestByWidget(await readRequests(web, pcId)).get('system').status, 'applied');
  console.log('PASS concurrent web edits -> replaced, one open request, device applies the newest');

  // Busy: the device has started a request, the web must wait.
  const busy = await requests.submitChangeRequest(web, uid, pcId, { target: 'widget', widgetId: 'system', baseVersion: 2, changes: { opacity: 60 } });
  assert.equal((await requests.startChangeRequest(pcDb, uid, pcId, busy.requestId)).state, 'started');
  await assert.rejects(requests.submitChangeRequest(web, uid, pcId, { target: 'widget', widgetId: 'system', baseVersion: 2, changes: { opacity: 50 } }),
    (error) => error instanceof requests.ChangeRequestBusyError);
  assert.equal(control.displayStatus(await readRequest(web, pcId, busy.requestId)), 'applying');
  assert.equal(control.REQUEST_STATUS_LABELS.applying, '기기가 적용 중');
  assert.equal(await pc.apply(busy.requestId), 'applied', 'an applying request resumes and finishes');
  console.log('PASS applying request blocks web edits (Busy) and resumes');

  // --- 3. Conflict: the device moved the widget locally before it saw the request -----------
  clock = await readWidget(web, pcId, 'clock');
  const stale = await requests.submitChangeRequest(web, uid, pcId, { target: 'widget', widgetId: 'clock', baseVersion: clock.version, changes: { x: 10 } });
  const { id: _clockId, updatedAt: _clockAt, ...clockFields } = clock;
  await setDoc(doc(pc.ref, 'widgets', 'clock'), widgetDoc({ ...clockFields, x: 333, version: clock.version + 1 }));
  assert.equal(await pc.apply(stale.requestId), 'rejected:conflict');
  const conflicted = await readRequest(web, pcId, stale.requestId);
  assert.equal(control.displayStatus(conflicted), 'rejected');
  assert.match(control.requestReasonText(conflicted), /먼저 바뀌었습니다/, 'conflict is explained in plain words');
  assert.equal((await readWidget(web, pcId, 'clock')).x, 333, 'a rejected request leaves the local layout');

  // --- 4. Locked: placement on a locked widget is rejected; unlocking is allowed ------------------
  const memo = await readWidget(web, pcId, 'memo');
  assert.equal(memo.locked, true);
  const memoLayout = control.buildMinimapLayout(displays, [control.placementOf(memo)]);
  assert.ok(memoLayout.mode === 'displays');
  const lockedMove = await requests.submitChangeRequest(web, uid, pcId, { target: 'widget', widgetId: 'memo', baseVersion: memo.version, changes: { x: 10 } });
  assert.equal(await pc.apply(lockedMove.requestId), 'rejected:locked');
  assert.match(control.requestReasonText(await readRequest(web, pcId, lockedMove.requestId)), /잠겨/, 'locked is explained');
  const unlock = await requests.submitChangeRequest(web, uid, pcId, { target: 'widget', widgetId: 'memo', baseVersion: memo.version, changes: { locked: false } });
  assert.equal(await pc.apply(unlock.requestId), 'applied');
  assert.equal((await readWidget(web, pcId, 'memo')).locked, false);
  // A device editing its layout rejects with locked too.
  pc.editing = true;
  const whileEditing = await requests.submitChangeRequest(web, uid, pcId, { target: 'widget', widgetId: 'memo', baseVersion: memo.version + 1, changes: { opacity: 40 } });
  assert.equal(await pc.apply(whileEditing.requestId), 'rejected:locked');
  pc.editing = false;
  console.log('PASS conflict and locked rejections with plain-language reasons');

  // --- 5. 7-day expiry ---------------------------------------------------------------------
  const memoNow = await readWidget(web, pcId, 'memo');
  const old = await requests.submitChangeRequest(web, uid, pcId, { target: 'widget', widgetId: 'memo', baseVersion: memoNow.version, changes: { opacity: 55 } });
  await adminDb.doc(`users/${uid}/devices/${pcId}/changeRequests/${old.requestId}`).update({ requestedAt: AdminTimestamp.fromMillis(Date.now() - 8 * DAY) });
  let oldRecord = await readRequest(web, pcId, old.requestId);
  assert.equal(oldRecord.status, 'pending');
  assert.equal(control.displayStatus(oldRecord), 'expired', 'web shows 만료됨 before the device marks it');
  assert.match(control.requestReasonText(oldRecord), /7일/);
  assert.equal(control.countRequests([oldRecord]).failed, 1, 'an expired request counts as failed');
  // Near expiry: 6.5 days old, inside the 24-hour warning.
  const soon = await requests.submitChangeRequest(web, uid, pcId, { target: 'widget', widgetId: 'clock', baseVersion: (await readWidget(web, pcId, 'clock')).version, changes: { opacity: 75 } });
  await adminDb.doc(`users/${uid}/devices/${pcId}/changeRequests/${soon.requestId}`).update({ requestedAt: AdminTimestamp.fromMillis(Date.now() - 6.5 * DAY) });
  const near = control.requestsNearExpiry(await readRequests(web, pcId));
  assert.deepEqual(near.map(entry => entry.request.id), [soon.requestId], 'diagnostics lists the request about to expire');
  assert.ok(near[0].expiresAt.getTime() - Date.now() < DAY);
  assert.equal(await pc.apply(old.requestId), 'expired', 'the device marks the old request expired instead of applying it');
  oldRecord = await readRequest(web, pcId, old.requestId);
  assert.equal(oldRecord.status, 'expired');
  assert.equal(oldRecord.reason, 'expired');
  assert.equal((await readWidget(web, pcId, 'memo')).opacity, memoNow.opacity, 'an expired request is not applied');
  assert.equal(await pc.apply(soon.requestId), 'applied', 'a request inside 7 days still applies');
  console.log('PASS 7-day expiry: shown expired before the device marks it, near-expiry warning, device marks expired');

  // --- 6. Presets: create from layout, pin generation+version, later edits conflict ----------
  const pcWidgets = (await getDocs(collection(web, 'users', uid, 'devices', pcId, 'widgets'))).docs.map(entry => devices.readDeviceWidget(entry.id, entry.data()));
  const built = control.presetWidgetsFromLayout(displays, pcWidgets);
  assert.equal(built.widgets.length, 3);
  assert.equal(built.skipped, 0);
  const clockPreset = built.widgets.find(widget => widget.type === 'clock');
  assert.equal(clockPreset.monitorSlot, 2, 'the clock on DISPLAY3 is preset slot 2');
  const systemPreset = built.widgets.find(widget => widget.type === 'system');
  assert.equal(systemPreset.monitorSlot, 1);
  const systemNow = pcWidgets.find(widget => widget.id === 'system');
  const r4 = (value) => Math.round(value * 10000) / 10000;
  assert.deepEqual(systemPreset.rect, { x: r4(systemNow.x / 1920), y: r4(systemNow.y / 1040), width: r4(300 / 1920), height: r4(220 / 1040) },
    'ratios of the DISPLAY2 work area (scale 1)');
  assert.equal(presets.presetProblem({ name: '업무 3화면', widgets: built.widgets }), null);
  const presetId = doc(collection(web, 'users', uid, 'geuttunPresets')).id;
  const v1 = await presets.savePreset(web, uid, presetId, { name: '업무 3화면', widgets: built.widgets }, null);
  assert.equal(v1.version, 1);
  const pcDevice = devices.readDevice(pcId, (await getDoc(pc.ref)).data());
  const pinned = await requests.submitChangeRequest(web, uid, pcId, { target: 'device', baseVersion: pcDevice.settingsVersion,
    changes: { presetId, presetGeneration: v1.generation, presetVersion: v1.version } });
  // The preset is renamed (saved as v2) before the device sees the request.
  const loaded = await presets.loadPreset(web, uid, presetId, v1);
  const v2 = await presets.savePreset(web, uid, presetId, { name: '업무 3화면 (새 이름)', widgets: loaded.widgets }, v1);
  assert.equal(v2.version, 2);
  await assert.rejects(presets.savePreset(web2, uid, presetId, { name: '다른 탭', widgets: loaded.widgets }, v1),
    (error) => error instanceof presets.PresetConflictError, 'a stale editor gets PresetConflictError');
  assert.equal(await pc.apply(pinned.requestId), 'rejected:conflict', 'the device rejects a request pinned to an older version');
  assert.match(control.requestReasonText(await readRequest(web, pcId, pinned.requestId)), /최신 상태/);
  // A request for an outdated version is refused at creation by the rules.
  await assert.rejects(requests.submitChangeRequest(web, uid, pcId, { target: 'device', baseVersion: pcDevice.settingsVersion,
    changes: { presetId, presetGeneration: v1.generation, presetVersion: 1 } }), /permission/i);
  // Sending the latest version applies.
  const resent = await requests.submitChangeRequest(web, uid, pcId, { target: 'device', baseVersion: pcDevice.settingsVersion,
    changes: { presetId, presetGeneration: v2.generation, presetVersion: v2.version } });
  assert.equal(await pc.apply(resent.requestId), 'applied');
  const afterPreset = devices.readDevice(pcId, (await getDoc(doc(web, 'users', uid, 'devices', pcId))).data());
  assert.deepEqual(afterPreset.preset, { id: presetId, generation: v2.generation, version: 2 });
  assert.equal(afterPreset.settingsVersion, pcDevice.settingsVersion + 1);
  assert.equal(pc.appliedPreset.widgets.length, 3);
  // Deleted and recreated under the same id: version 1 again but a new generation.
  const pinnedV2 = await requests.submitChangeRequest(web, uid, pcId, { target: 'device', baseVersion: afterPreset.settingsVersion,
    changes: { presetId, presetGeneration: v2.generation, presetVersion: v2.version } });
  await presets.deletePreset(web, uid, presetId, v2);
  const recreated = await presets.savePreset(web, uid, presetId, { name: '업무 3화면', widgets: built.widgets }, null);
  assert.notEqual(recreated.generation, v2.generation);
  assert.equal(await pc.apply(pinnedV2.requestId), 'rejected:conflict', 'a recreated preset (new generation) is a conflict');
  console.log('PASS presets: built from screens, generation/version pinned, rename/delete/recreate -> conflict, latest re-send applies');

  // --- 7. Android: placement is unsupported, options apply ------------------------------------
  const todo = await readWidget(web, phoneId, 'todo');
  assert.deepEqual(requests.unsupportedOnAndroid({ x: 1, opacity: 50 }), ['x']);
  const androidMove = await requests.submitChangeRequest(web, uid, phoneId, { target: 'widget', widgetId: 'todo', baseVersion: todo.version, changes: { x: 20, opacity: 80 } });
  assert.equal(await phone.apply(androidMove.requestId), 'rejected:unsupported');
  assert.match(control.requestReasonText(await readRequest(web, phoneId, androidMove.requestId)), /Android/);
  const androidOptions = await requests.submitChangeRequest(web, uid, phoneId, { target: 'widget', widgetId: 'todo', baseVersion: todo.version,
    changes: { opacity: 80, items: ['today', 'overdue'], themeOverride: { theme: 'paper', accent: 'ocean' } } });
  assert.equal(await phone.apply(androidOptions.requestId), 'applied');
  const todoAfter = await readWidget(web, phoneId, 'todo');
  assert.deepEqual([todoAfter.opacity, todoAfter.items, todoAfter.themeOverride], [80, ['today', 'overdue'], { theme: 'paper', accent: 'ocean' }]);
  const androidPreset = await requests.submitChangeRequest(web, uid, phoneId, { target: 'device', baseVersion: 0, changes: { theme: 'calm' } });
  assert.equal(await phone.apply(androidPreset.requestId), 'applied', 'an Android device takes a device theme');
  console.log('PASS Android: placement unsupported, items/theme/opacity applied');

  // --- 8. Widget theme capability, device theme inherit ---------------------------------------
  assert.equal(requests.canRequestWidgetTheme(['widget-layout']), false, 'stage-1 그뚠뎃 gets no widget theme requests');
  const inherit = await requests.submitChangeRequest(web, uid, phoneId, { target: 'device', baseVersion: 1, changes: { theme: null, accent: null } });
  assert.equal(await phone.apply(inherit.requestId), 'applied');
  const phoneAfter = devices.readDevice(phoneId, (await getDoc(doc(web, 'users', uid, 'devices', phoneId))).data());
  assert.deepEqual(phoneAfter.theme, {}, 'null returns the device to the account default');
  await theme.saveAccountTheme(web, uid, { theme: 'paper', accent: 'plum' });
  assert.deepEqual(theme.resolveGeuttunTheme({ device: phoneAfter.theme, account: { theme: 'paper', accent: 'plum' } }),
    { theme: 'paper', accent: 'plum', themeSource: 'account', accentSource: 'account' });
  const badAccent = await requests.submitChangeRequest(web, uid, phoneId, { target: 'device', baseVersion: 2, changes: { theme: 'paper', accent: 'rose' } });
  assert.equal(await phone.apply(badAccent.requestId), 'rejected:invalid');
  assert.match(control.requestReasonText(await readRequest(web, phoneId, badAccent.requestId)), /강조색/);
  console.log('PASS widget theme capability, device theme inherit (null), invalid accent rejected');

  // --- 9. Overview counts and diagnostics ----------------------------------------------------
  const pending = await requests.submitChangeRequest(web, uid, pcId, { target: 'widget', widgetId: 'clock', baseVersion: (await readWidget(web, pcId, 'clock')).version, changes: { opacity: 65 } });
  const counts = control.countRequests(await readRequests(web, pcId));
  assert.equal(counts.pending, 1);
  assert.equal(counts.applying, 0);
  assert.ok(counts.failed >= 4, 'conflict, locked x2, preset conflicts and expired count as failed');
  assert.equal(control.deviceHealth(new Date()), 'connected');
  assert.equal(control.deviceHealth(new Date(Date.now() - 10 * 60 * 1000)), 'late');
  assert.equal(control.deviceHealth(new Date(Date.now() - 4 * DAY)), 'stale');
  const issues = control.widgetCopyIssues({ kind: 'windows', lastSeenAt: new Date(Date.now() - 4 * DAY), widgetCount: 2 },
    [...pcWidgets, { ...pcWidgets[0], id: 'ghost', monitor: 'DISPLAY9' }], displays);
  assert.deepEqual(issues.map(issue => issue.kind), ['device-stale', 'count-mismatch', 'unknown-monitor']);
  assert.equal(await pc.apply(pending.requestId), 'applied');
  console.log('PASS overview counts and diagnostics (heartbeat, stale copies, unknown screen)');

  // --- 10. Backup: everything the account holds, nothing unsafe --------------------------------
  const exportedAt = new Date('2026-12-02T09:41:00Z');
  const input = await control.collectGeuttunBackup(web, uid, exportedAt);
  const backup = control.buildGeuttunBackup(input);
  assert.equal(backup.format, control.BACKUP_FORMAT);
  assert.equal(backup.devices.length, 2);
  const pcBackup = backup.devices.find(entry => entry.id === pcId);
  assert.equal(pcBackup.widgets.length, 3);
  assert.equal(pcBackup.displays.length, 3);
  assert.equal(backup.presets.length, 1);
  assert.equal(backup.presets[0].widgets.length, 3);
  assert.deepEqual(backup.accountTheme.theme, 'paper');
  assert.equal(typeof pcBackup.lastSeenAt, 'string', 'timestamps become ISO strings');
  const json = JSON.stringify(backup);
  assert.doesNotMatch(json, /changeRequests|:\/\/|[A-Za-z]:\\\\/, 'no requests, URLs or drive paths in the backup');
  const scrubbed = control.scrubBackupValue({ name: 'ok', refreshToken: 'x', iconPath: 'C:\\a.png', link: 'https://x.test', nested: [{ note: '\\\\server\\share', keep: 1 }] });
  assert.deepEqual(scrubbed, { name: 'ok', nested: [{ keep: 1 }] }, 'secret-like keys and unsafe values are filtered on export');
  assert.equal(control.backupFileName(new Date(2026, 11, 2, 9, 5)), 'geuttun-backup-20261202-0905.json');
  console.log('PASS backup: devices, copies, screens, presets, account theme; tokens/paths/URLs filtered');

  // Change summaries used by the history list.
  assert.equal(control.describeChanges({ monitor: 'DISPLAY3', x: 1, width: 2 }), '위치·크기');
  assert.equal(control.describeChanges({ theme: null }), '테마 상속');
  assert.equal(control.describeChanges({ presetId: 'a', presetGeneration: 'g', presetVersion: 3 }), '조합 v3');

  console.log('PASS 그뚠웹 관제탑 왕복 검사 (웹 요청 -> 가짜 기기 적용 -> 적용됨/거절/만료/교체)');
} finally {
  await Promise.all(apps.map(app => deleteApp(app)));
  await deleteAdminApp(adminApp);
}
