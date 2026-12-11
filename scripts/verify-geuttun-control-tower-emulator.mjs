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
      // Android (4단계-C, same order as 그뚠앱): unsupported fields, then the version, then the vocabulary and opacity.
      const androidProblem = this.kind === 'android' ? requests.androidWidgetChangeProblem(widget.kind, request.changes) : null;
      if (androidProblem?.reason === 'unsupported') return reject('unsupported');
      if (widget.version !== request.baseVersion) return reject('conflict');
      if (androidProblem) return reject('invalid', androidProblem.field === 'opacity' ? requests.ANDROID_OPACITY_REJECT_DETAIL : undefined);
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
  const fixtureCopy = (id, x, items) => ({ ...pcWidgets[0], id, kind: id, x, items });
  const oldHabit = fixtureCopy('habit', 90, ['progress', 'habit-completed']);
  const tracker = fixtureCopy('habit-daily', 240, ['metadata']);
  const oldBucket = fixtureCopy('bucket', 480, ['dates']);
  for (const id of ['geuttun-n4', 'mirabox-n4']) {
    const deck = fixtureCopy(id, 480, ['page-name']);
    const alias = { ...deck, id: 'previous-deck-row' };
    assert.deepEqual(control.windowsWidgetCopies([oldHabit, tracker, deck, alias]), [tracker]);
    assert.deepEqual(control.presetWidgetsFromLayout(displays, [tracker, deck, alias]).widgets,
      control.presetWidgetsFromLayout(displays, [tracker]).widgets, 'a retired deck cannot enter a new desktop preset');
  }
  assert.deepEqual(control.windowsWidgetCopies([oldHabit, tracker, oldBucket]), [tracker]);
  assert.deepEqual(control.windowsWidgetCopies([oldHabit, oldBucket]), [oldHabit], 'keep the legacy tracker only for read-only display');
  const oldPreset = control.presetWidgetsFromLayout(displays, [oldHabit, oldBucket]);
  assert.deepEqual(oldPreset.widgets.map(({ type, options }) => [type, options.items]), [['habit-daily', undefined]]);
  const currentPreset = control.presetWidgetsFromLayout(displays, [oldHabit, oldBucket, tracker]);
  assert.equal(currentPreset.skipped, 2);
  assert.deepEqual(currentPreset.widgets, control.presetWidgetsFromLayout(displays, [tracker]).widgets);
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
  // Android items come from a fixed vocabulary per kind (오늘 할 일 has none) and opacity starts at 40.
  assert.deepEqual(requests.androidWidgetItems('todo'), []);
  assert.deepEqual(requests.androidWidgetChangeProblem('todo', { items: ['today'] }), { reason: 'invalid', field: 'items' });
  assert.deepEqual(requests.androidWidgetChangeProblem('clock', { items: ['date', 'forecast'], opacity: 40 }), null);
  const androidItems = await requests.submitChangeRequest(web, uid, phoneId, { target: 'widget', widgetId: 'todo', baseVersion: todo.version, changes: { items: ['today'] } });
  assert.equal(await phone.apply(androidItems.requestId), 'rejected:invalid');
  const androidFaint = await requests.submitChangeRequest(web, uid, phoneId, { target: 'widget', widgetId: 'todo', baseVersion: todo.version, changes: { opacity: 20 } });
  assert.equal(await phone.apply(androidFaint.requestId), 'rejected:invalid');
  assert.equal((await readRequest(web, phoneId, androidFaint.requestId)).reasonDetail, 'Android 위젯은 40~100%');
  const androidOptions = await requests.submitChangeRequest(web, uid, phoneId, { target: 'widget', widgetId: 'todo', baseVersion: todo.version,
    changes: { opacity: 80, items: [], themeOverride: { theme: 'paper', accent: 'ocean' } } });
  assert.equal(await phone.apply(androidOptions.requestId), 'applied');
  const todoAfter = await readWidget(web, phoneId, 'todo');
  assert.deepEqual([todoAfter.opacity, todoAfter.items, todoAfter.themeOverride], [80, [], { theme: 'paper', accent: 'ocean' }]);
  const androidPreset = await requests.submitChangeRequest(web, uid, phoneId, { target: 'device', baseVersion: 0, changes: { theme: 'calm' } });
  assert.equal(await phone.apply(androidPreset.requestId), 'applied', 'an Android device takes a device theme');
  console.log('PASS Android: placement unsupported, items outside the vocabulary and opacity below 40 invalid, items/theme/opacity applied');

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
  assert.deepEqual(scrubbed, { name: 'ok', link: control.BACKUP_REDACTED, nested: [{ note: control.BACKUP_REDACTED, keep: 1 }] }, 'secret-like keys dropped, unsafe text masked on export');
  assert.equal(control.backupFileName(new Date(2026, 11, 2, 9, 5)), 'geuttun-backup-20261202-0905.json');
  console.log('PASS backup: devices, copies, screens, presets, account theme; tokens/paths/URLs filtered');

  // --- 11. Codex review regressions (PR #153) ------------------------------------------------
  // The merge with the pending request happens in the slot transaction, from the real pending
  // request and its baseVersion, not from what a screen remembered.
  const pc2Id = hexId();
  const pc2 = new FakeDevice(pcDb, pc2Id, 'windows');
  await setDoc(pc2.ref, deviceDoc('windows', { theme: 'calm', accent: 'mint', settingsVersion: 0 }));
  await setDoc(doc(pc2.ref, 'widgets', 'clock'), widgetDoc());
  const pc2Device = async () => devices.readDevice(pc2Id, (await getDoc(doc(web, 'users', uid, 'devices', pc2Id))).data());
  const deviceOriginal = (record) => ({
    theme: record.theme.theme ?? null, accent: record.theme.accent ?? null,
    presetId: record.preset?.id ?? null, presetGeneration: record.preset?.generation ?? null, presetVersion: record.preset?.version ?? null,
  });
  const latestOpen = async (deviceId, target) => (await readRequests(web, deviceId)).find(request => request.target === target && request.status === 'pending');
  const presetB = doc(collection(web, 'users', uid, 'geuttunPresets')).id;
  const presetBv1 = await presets.savePreset(web, uid, presetB, { name: '저녁', widgets: built.widgets.slice(0, 1) }, null);
  const pin = { presetId: presetB, presetGeneration: presetBv1.generation, presetVersion: presetBv1.version };

  // 1. Two screens from the same state: theme+accent on one, preset on the other. Both orders and at once.
  for (const order of ['theme-first', 'preset-first', 'concurrent']) {
    const before = await pc2Device();
    const sendTheme = () => control.submitControlRequest(web, uid, pc2Id, { target: 'device', baseVersion: before.settingsVersion },
      { theme: 'minimal', accent: 'sky' }, deviceOriginal(before));
    const sendPreset = () => control.submitControlRequest(web2, uid, pc2Id, { target: 'device', baseVersion: before.settingsVersion },
      pin, deviceOriginal(before));
    if (order === 'theme-first') { await sendTheme(); await sendPreset(); }
    else if (order === 'preset-first') { await sendPreset(); await sendTheme(); }
    else await Promise.all([sendTheme(), sendPreset()]);
    const open = await latestOpen(pc2Id, 'device');
    assert.deepEqual(open.changes, { theme: 'minimal', accent: 'sky', ...pin }, `${order}: both screens' fields survive`);
    assert.equal((await readRequests(web, pc2Id)).filter(request => request.status === 'pending').length, 1);
  }
  assert.equal(await pc2.apply((await latestOpen(pc2Id, 'device')).id), 'applied', 'the merged request applies in one result');
  let pc2Now = await pc2Device();
  assert.deepEqual([pc2Now.theme, pc2Now.preset?.version, pc2Now.settingsVersion], [{ theme: 'minimal', accent: 'sky' }, 1, 1]);
  console.log('PASS review 1: concurrent device submits keep theme, accent and preset pin (both orders and at once)');

  // 2. Theme-only change keeps a pending accent the new theme allows.
  await control.submitControlRequest(web, uid, pc2Id, { target: 'device', baseVersion: 1 }, { theme: 'calm', accent: 'amber' }, deviceOriginal(pc2Now));
  await control.submitControlRequest(web2, uid, pc2Id, { target: 'device', baseVersion: 1 }, { theme: 'minimal' }, deviceOriginal(pc2Now));
  assert.deepEqual((await latestOpen(pc2Id, 'device')).changes, { accent: 'amber' },
    'theme back to the current minimal drops the theme field; the pending amber accent is kept');
  await control.submitControlRequest(web, uid, pc2Id, { target: 'device', baseVersion: 1 }, { theme: 'calm' }, deviceOriginal(pc2Now));
  assert.deepEqual((await latestOpen(pc2Id, 'device')).changes, { accent: 'amber', theme: 'calm' }, 'calm allows amber, so it stays');
  console.log('PASS review 2: a theme-only edit keeps the compatible pending accent');

  // 3. A pending pin made stale by a later preset save does not block a theme-only request.
  await control.submitControlRequest(web, uid, pc2Id, { target: 'device', baseVersion: 1 },
    { presetId: presetB, presetGeneration: presetBv1.generation, presetVersion: 1 }, deviceOriginal(pc2Now));
  assert.equal((await latestOpen(pc2Id, 'device')).changes.presetId, undefined, 'the pin equal to the applied preset is not a change');
  const presetBv1Full = await presets.loadPreset(web, uid, presetB, presetBv1);
  const presetBv2 = await presets.savePreset(web, uid, presetB, { name: '저녁 2', widgets: presetBv1Full.widgets }, presetBv1);
  // A fresh pin to v2 is pending, then the preset moves on to v3 before the theme edit.
  await control.submitControlRequest(web, uid, pc2Id, { target: 'device', baseVersion: 1 },
    { presetId: presetB, presetGeneration: presetBv2.generation, presetVersion: 2 }, deviceOriginal(pc2Now));
  await presets.savePreset(web, uid, presetB, { name: '저녁 3', widgets: presetBv1Full.widgets }, presetBv2);
  const themeOnly = await control.submitControlRequest(web2, uid, pc2Id, { target: 'device', baseVersion: 1 }, { theme: 'paper', accent: null }, deviceOriginal(pc2Now));
  assert.equal(themeOnly.droppedStalePreset, true, 'the stale pin is reported');
  assert.deepEqual(themeOnly.changes, { theme: 'paper', accent: null }, 'the theme request goes through without the stale pin');
  assert.equal(await pc2.apply(themeOnly.requestId), 'applied');
  pc2Now = await pc2Device();
  assert.deepEqual([pc2Now.theme, pc2Now.preset?.version], [{ theme: 'paper' }, 1]);
  console.log('PASS review 3: a stale pending preset pin is dropped (and reported) instead of blocking a theme request');

  // 4. Minimap: reverting part of a pending change reaches the device.
  const clock2 = await readWidget(web, pc2Id, 'clock');
  const minimapEdit = async (edits) => control.submitControlRequest(web, uid, pc2Id, { target: 'widget', widgetId: 'clock', baseVersion: clock2.version },
    edits, { monitor: clock2.monitor, x: clock2.x, y: clock2.y, width: clock2.width, height: clock2.height, layer: clock2.layer, locked: clock2.locked,
      opacity: clock2.opacity, scale: clock2.scale, items: clock2.items, themeOverride: clock2.themeOverride });
  await minimapEdit({ x: 60, height: 190 });
  // The screen shows the pending placement (x 60, height 190); the user shrinks back to 180 and moves right.
  const shown = control.requestedPlacement(clock2, (await latestOpen(pc2Id, 'widget')).changes);
  const moved2 = control.nudgePlacement(control.nudgePlacement(shown, 'ArrowUp', true, 10), 'ArrowRight', false, 10);
  const partial = await minimapEdit(control.placementChanges(shown, moved2));
  assert.deepEqual(partial.changes, { x: 70 }, 'height back at the copy value is dropped; the move stays');
  const back = await minimapEdit({ x: clock2.x });
  assert.deepEqual(back.changes, { x: clock2.x }, 'a full revert still replaces the pending request with the copy values');
  assert.equal(await pc2.apply(back.requestId), 'applied');
  assert.deepEqual(control.mergePendingChanges({ themeOverride: { accent: 'sky' }, opacity: 50 }, { themeOverride: { theme: 'calm' } }, { themeOverride: {}, opacity: 90 }),
    { themeOverride: { accent: 'sky', theme: 'calm' }, opacity: 50 }, 'widget theme override merges by inner key');
  console.log('PASS review 4: minimap partial revert is sent as shown');

  // 5. Backup: names keep what the user typed, minus paths, URLs, e-mail and phone numbers; only contract fields.
  await updateDoc(doc(web, 'users', uid, 'devices', pc2Id), { displayName: '작업실 /Users/kim/secret' });
  const backup2 = control.buildGeuttunBackup(await control.collectGeuttunBackup(web, uid, exportedAt));
  const pc2Backup = backup2.devices.find(entry => entry.id === pc2Id);
  assert.equal(pc2Backup.displayName, control.BACKUP_REDACTED, 'a name with a path is masked whole');
  assert.doesNotMatch(JSON.stringify(backup2), /\/Users\/|\/home\/|:\/\/|[A-Za-z]:\\\\/);
  const fixture = control.buildGeuttunBackup({
    exportedAt, accountTheme: { theme: 'calm', updatedAt: new Date(0), note: 'x' },
    devices: [{ id: 'a', data: { kind: 'windows', reportedName: 'PC ~/docs kim@example.com 010-1234-5678 C:\\Users\\kim \\\\srv\\share https://x.test', refreshToken: 'tok', extra: 'y', osVersion: 'Windows 10.0.26100' },
      widgets: [{ id: 'clock', data: { kind: 'clock', iconPath: 'C:\\a.png', x: 1 } }], displays: [] }],
    presets: [],
  });
  assert.deepEqual(fixture.devices[0], { id: 'a', kind: 'windows', reportedName: control.BACKUP_REDACTED, osVersion: 'Windows 10.0.26100',
    widgets: [{ id: 'clock', kind: 'clock', x: 1 }], displays: [] }, 'allow-listed fields only, unsafe text masked, versions kept');
  assert.deepEqual(fixture.accountTheme, { theme: 'calm', updatedAt: '1970-01-01T00:00:00.000Z' });
  console.log('PASS review 5: backup keeps contract fields only and masks paths, URLs, e-mail and phone numbers in names');

  // 6. "Last 7 days" failures use when the request failed.
  const at = (days) => new Date(Date.now() - days * DAY);
  const rec = (status, requested, resolved = null) => ({ status, requestedAt: at(requested), resolvedAt: resolved == null ? null : at(resolved) });
  assert.equal(control.countRequests([rec('pending', 30)]).failed, 0, 'a pending request submitted 30 days ago expired 23 days ago');
  assert.equal(control.countRequests([rec('pending', 8)]).failed, 1, 'one that expired a day ago counts');
  assert.equal(control.countRequests([rec('rejected', 12, 10)]).failed, 0, 'rejected 10 days ago does not count');
  assert.equal(control.countRequests([rec('rejected', 12, 2)]).failed, 1);
  assert.equal(control.countRequests([rec('expired', 20, 1)]).failed, 1, 'marked expired yesterday counts');
  console.log('PASS review 6: the 7-day failure count uses the failure time');

  // --- 12. Second Codex review (6144838630): field-level edits, version order, override reset ----
  const pc3Id = hexId();
  const pc3 = new FakeDevice(pcDb, pc3Id, 'windows');
  await setDoc(pc3.ref, deviceDoc('windows', { theme: 'calm', accent: 'mint', settingsVersion: 0 }));
  await setDoc(doc(pc3.ref, 'widgets', 'clock'), widgetDoc({ themeOverride: { accent: 'mint' } }));
  const pc3Device = async () => devices.readDevice(pc3Id, (await getDoc(doc(web, 'users', uid, 'devices', pc3Id))).data());
  const tabA = (record, edits) => control.submitControlRequest(web, uid, pc3Id, { target: 'device', baseVersion: record.settingsVersion }, edits, deviceOriginal(record));
  const tabB = (record, edits) => control.submitControlRequest(web2, uid, pc3Id, { target: 'device', baseVersion: record.settingsVersion }, edits, deviceOriginal(record));

  // 1. Both tabs opened at calm/mint. Tab B sends sky; tab A, which only picked minimal, sends the theme.
  let pc3Now = await pc3Device();
  await tabB(pc3Now, { accent: 'sky' });
  await tabA(pc3Now, { theme: 'minimal' });
  assert.deepEqual((await latestOpen(pc3Id, 'device')).changes, { accent: 'sky', theme: 'minimal' }, 'a theme-only submission keeps the accent another tab sent');
  await tabA(pc3Now, { theme: 'calm' });
  assert.deepEqual((await latestOpen(pc3Id, 'device')).changes, { accent: 'sky' }, 'reverting the theme leaves the other tab\'s accent');
  const keptOpen = await latestOpen(pc3Id, 'device');
  await assert.rejects(tabA(pc3Now, { theme: 'paper', accent: 'sky' }), (error) => error instanceof control.IncompatibleAccentError,
    'an accent the user sent that the theme does not allow is refused');
  assert.equal((await latestOpen(pc3Id, 'device')).id, keptOpen.id, 'the refused submission leaves the pending request');
  console.log('PASS review2 1: a theme-only submission keeps another tab\'s accent; a clashing pair the user sent is refused');

  // 3. Version order: the device moved to settingsVersion 1 and a new pending request is on 1.
  assert.equal(await pc3.apply(keptOpen.id), 'applied');
  const staleRecord = pc3Now;
  pc3Now = await pc3Device();
  assert.equal(pc3Now.settingsVersion, 1);
  const current = await tabB(pc3Now, { accent: 'amber' });
  await assert.rejects(tabA(staleRecord, { theme: 'minimal' }), (error) => error instanceof control.StaleEditError,
    'a submission from version 0 does not replace the version 1 request');
  const stillOpen = await latestOpen(pc3Id, 'device');
  assert.equal(stillOpen.id, current.requestId, 'the current pending request stays');
  assert.deepEqual(stillOpen.changes, { accent: 'amber' });
  console.log('PASS review2 3: an older-version submission is refused (StaleEditError) and the current request stays');

  // 2. Minimap: tab A starts editing x; tab B's height 190 arrives before Enter; only x is sent.
  const clock3 = await readWidget(web, pc3Id, 'clock');
  const widgetOriginal = (copy) => ({ monitor: copy.monitor, x: copy.x, y: copy.y, width: copy.width, height: copy.height, layer: copy.layer,
    locked: copy.locked, opacity: copy.opacity, scale: copy.scale, items: copy.items, themeOverride: copy.themeOverride });
  const widgetSubmit = (db, copy, edits) => control.submitControlRequest(db, uid, pc3Id, { target: 'widget', widgetId: 'clock', baseVersion: copy.version }, edits, widgetOriginal(copy));
  const sessionBase = control.placementOf(clock3);
  const draft = control.nudgePlacement(sessionBase, 'ArrowRight', false, 10);
  await widgetSubmit(web2, clock3, { height: 190 });
  const sentX = await widgetSubmit(web, clock3, control.placementChanges(sessionBase, draft));
  assert.deepEqual(sentX.changes, { height: 190, x: 50 }, 'the height received during the edit stays');
  console.log('PASS review2 2: a minimap edit of x keeps the height that arrived meanwhile');

  // 4. Widget override: the copy has accent mint. A theme-only pending change shows mint in the form;
  // a full reset followed by a theme-only change does not bring mint back.
  assert.deepEqual(control.overrideAfterChange({ accent: 'mint' }, { theme: 'calm' }), { theme: 'calm', accent: 'mint' }, 'the form shows what the device will keep');
  assert.deepEqual(control.overrideAfterChange({ accent: 'mint' }, null), {});
  await widgetSubmit(web, clock3, { themeOverride: null });
  assert.deepEqual((await latestOpen(pc3Id, 'widget')).changes.themeOverride, null, 'full reset is pending');
  const afterReset = await widgetSubmit(web2, clock3, { themeOverride: { theme: 'calm' } });
  assert.deepEqual(afterReset.changes.themeOverride, { theme: 'calm', accent: null }, 'the reset accent stays reset');
  assert.equal(await pc3.apply(afterReset.requestId), 'applied');
  assert.deepEqual((await readWidget(web, pc3Id, 'clock')).themeOverride, { theme: 'calm' }, 'the device does not revive mint');
  const clock3b = await readWidget(web, pc3Id, 'clock');
  await assert.rejects(widgetSubmit(web, clock3, { opacity: 50 }), (error) => error instanceof control.StaleEditError, 'an edit from the old copy version is stale');
  await widgetSubmit(web, clock3b, { themeOverride: { accent: 'rose' } });
  await assert.rejects(widgetSubmit(web2, clock3b, { themeOverride: { theme: 'paper', accent: 'rose' } }), (error) => error instanceof control.IncompatibleAccentError,
    'a widget theme with an accent the user sent that it does not allow is refused');
  const themeOnlyPaper = await widgetSubmit(web2, clock3b, { themeOverride: { theme: 'paper' } });
  assert.deepEqual(themeOnlyPaper.changes.themeOverride, { theme: 'paper' },
    'a theme-only change returns the latest pending accent (rose) to inherit only because paper does not allow it');
  console.log('PASS review2 4: a cleared override stays cleared under a later theme-only change; forms show what devices keep');

  // 5. Backup: whole names with spaced paths or phone numbers are masked; other text keeps the rest.
  await updateDoc(doc(web, 'users', uid, 'devices', pc3Id), { displayName: '작업실 "/Users/kim/My Documents"' });
  await updateDoc(pc3.ref, { reportedName: 'PC 010.1234.5678' });
  const presetC = doc(collection(web, 'users', uid, 'geuttunPresets')).id;
  await presets.savePreset(web, uid, presetC, { name: '연락 +82 10 1234 5678', widgets: [] }, null);
  const backup3 = control.buildGeuttunBackup(await control.collectGeuttunBackup(web, uid, exportedAt));
  const pc3Backup = backup3.devices.find(entry => entry.id === pc3Id);
  assert.equal(pc3Backup.displayName, control.BACKUP_REDACTED);
  assert.equal(pc3Backup.reportedName, control.BACKUP_REDACTED);
  assert.equal(backup3.presets.find(entry => entry.id === presetC).name, control.BACKUP_REDACTED);
  const json3 = JSON.stringify(backup3);
  for (const leak of ['My Documents', '/Users/', '1234.5678', '1234 5678', 'kim']) assert.ok(!json3.includes(leak), 'backup leaks ' + leak);
  const free = control.buildGeuttunBackup({
    exportedAt, accountTheme: null, presets: [],
    devices: [{ id: 'b', data: { kind: 'windows', reportedName: '업무용 PC', osVersion: 'Windows 10.0.26100 "C:\\Program Files\\My App" (+1 (555) 123-4567)' }, widgets: [], displays: [] }],
  }).devices[0];
  assert.equal(free.reportedName, '업무용 PC', 'a safe name is kept as typed');
  assert.ok(free.osVersion.startsWith('Windows 10.0.26100 '), 'version numbers are not mistaken for phone numbers: ' + free.osVersion);
  assert.ok(!/Program Files|My App|555|4567/.test(free.osVersion), 'spaced quoted path and international number are masked: ' + free.osVersion);
  for (const unsafe of ['PC 02-123-4567', 'PC (031) 123 4567', 'PC +1 (555) 123-4567', "PC '~/My Files'", 'C:\\Users\\kim', 'PC %USERPROFILE%\\x', 'a@b.co', 'PC 01012345678']) {
    assert.ok(control.isUnsafeName(unsafe), 'unsafe name: ' + unsafe);
  }
  for (const safe of ['DESKTOP-STUDIO', '업무용 PC 2', 'Galaxy S25', 'OLD-LAPTOP']) assert.ok(!control.isUnsafeName(safe), 'safe name: ' + safe);
  console.log('PASS review2 5: names with spaced paths or phone numbers are masked whole; free text masks quoted paths and international numbers');

  // --- 13. Third Codex review (6145120536) ----------------------------------------------------
  // 1. calm/violet. Tab A sends mint (allowed by calm and neon-glass); tab B changed only the theme to
  // neon-glass. The accent is judged on the latest value in the transaction: mint stays.
  const pc4Id = hexId();
  const pc4 = new FakeDevice(pcDb, pc4Id, 'windows');
  await setDoc(pc4.ref, deviceDoc('windows', { theme: 'calm', accent: 'violet', settingsVersion: 0 }));
  await setDoc(doc(pc4.ref, 'widgets', 'clock'), widgetDoc({ themeOverride: { theme: 'calm', accent: 'violet' } }));
  const pc4Device = async () => devices.readDevice(pc4Id, (await getDoc(doc(web, 'users', uid, 'devices', pc4Id))).data());
  const pc4Submit = (db, record, edits) => control.submitControlRequest(db, uid, pc4Id, { target: 'device', baseVersion: record.settingsVersion }, edits, deviceOriginal(record));
  const pc4Start = await pc4Device();
  assert.equal(theme.isAccentAllowed('neon-glass', 'violet'), false);
  assert.equal(theme.isAccentAllowed('neon-glass', 'mint'), true);
  await pc4Submit(web, pc4Start, { accent: 'mint' });
  const themeOnly4 = await pc4Submit(web2, pc4Start, { theme: 'neon-glass' });
  assert.deepEqual(themeOnly4.changes, { accent: 'mint', theme: 'neon-glass' }, 'the other tab\'s compatible mint is kept');
  await assert.rejects(pc4Submit(web, pc4Start, { accent: 'violet' }), (error) => error instanceof control.IncompatibleAccentError,
    'explicitly choosing violet under the pending neon-glass is refused');
  assert.equal(await pc4.apply(themeOnly4.requestId), 'applied');
  assert.deepEqual((await pc4Device()).theme, { theme: 'neon-glass', accent: 'mint' }, 'the device stores neon-glass with mint');
  // Without another tab: the stored violet is not allowed by neon-glass, so it returns to inherit.
  const pc5Id = hexId();
  const pc5 = new FakeDevice(pcDb, pc5Id, 'windows');
  await setDoc(pc5.ref, deviceDoc('windows', { theme: 'calm', accent: 'violet', settingsVersion: 0 }));
  const pc5Start = devices.readDevice(pc5Id, (await getDoc(doc(web, 'users', uid, 'devices', pc5Id))).data());
  const pc5Reset = await control.submitControlRequest(web, uid, pc5Id, { target: 'device', baseVersion: 0 }, { theme: 'neon-glass' }, deviceOriginal(pc5Start));
  assert.deepEqual(pc5Reset.changes, { theme: 'neon-glass', accent: null }, 'a stored accent the new theme does not allow returns to inherit');
  assert.equal(await pc5.apply(pc5Reset.requestId), 'applied');
  // Widget override: same rule.
  const clock4 = await readWidget(web, pc4Id, 'clock');
  const widget4 = (db, copy, edits) => control.submitControlRequest(db, uid, pc4Id, { target: 'widget', widgetId: 'clock', baseVersion: copy.version }, edits,
    { monitor: copy.monitor, x: copy.x, y: copy.y, width: copy.width, height: copy.height, layer: copy.layer, locked: copy.locked,
      opacity: copy.opacity, scale: copy.scale, items: copy.items, themeOverride: copy.themeOverride });
  await widget4(web, clock4, { themeOverride: { accent: 'mint' } });
  const widgetThemeOnly = await widget4(web2, clock4, { themeOverride: { theme: 'neon-glass' } });
  assert.deepEqual(widgetThemeOnly.changes.themeOverride, { accent: 'mint', theme: 'neon-glass' }, 'widget: the other tab\'s mint is kept');
  assert.equal(await pc4.apply(widgetThemeOnly.requestId), 'applied');
  assert.deepEqual((await readWidget(web, pc4Id, 'clock')).themeOverride, { theme: 'neon-glass', accent: 'mint' });
  console.log('PASS review3 1: a theme-only change keeps another tab\'s compatible accent (device and widget); only a clashing latest accent returns to inherit');

  // 2. Minimap: tab B edited x; tab A's height 190 arrives; B presses Shift+Up once from the shown 190.
  const clock5 = await readWidget(web, pc4Id, 'clock'); // 40, 40, 320 x 180
  const copyPlacement = control.placementOf(clock5);
  const valuesB = { x: 50 }; // B's session so far
  await widget4(web, clock5, { height: 190 });
  const pendingPlacement = control.requestedPlacement(clock5, (await latestOpen(pc4Id, 'widget')).changes);
  const shownB = { ...pendingPlacement, ...valuesB };
  assert.equal(shownB.height, 190, 'B shows the height that arrived');
  const nextB = control.nudgePlacement(shownB, 'ArrowUp', true, 10);
  assert.equal(nextB.height, 180, 'the step starts from the shown 190');
  const changedB = Object.fromEntries(Object.keys(control.placementChanges(shownB, nextB)).map(key => [key, nextB[key]]));
  const sentB = await widget4(web2, clock5, { ...valuesB, ...changedB });
  assert.deepEqual(sentB.changes, { x: 50 }, 'height set back to the copy value replaces the pending 190 and is then dropped');
  assert.equal(await pc4.apply(sentB.requestId), 'applied');
  const clock5After = await readWidget(web, pc4Id, 'clock');
  assert.deepEqual([clock5After.x, clock5After.height], [50, copyPlacement.height], 'stored height is 180, not 170 or 190');
  console.log('PASS review3 2: keyboard resize starts from the shown height and a revert to the copy value is kept as an edit');

  // 3. Backup: quotes mixed inside a quoted path; the whole quoted span is masked.
  await updateDoc(pc4.ref, { osVersion: 'OS "/home/qa/John\'s Private Folder/pay.txt" 1.0' });
  const backup4 = control.buildGeuttunBackup(await control.collectGeuttunBackup(web, uid, exportedAt));
  assert.equal(backup4.devices.find(entry => entry.id === pc4Id).osVersion, 'OS ' + control.BACKUP_REDACTED + ' 1.0');
  assert.ok(!JSON.stringify(backup4).includes('Private Folder'), 'no part of the quoted path remains');
  const cases = [
    ['OS "/home/qa/John\'s Private Folder/pay.txt" 1.0', 'OS [제외됨] 1.0'],
    ["a 'C:\\My \"x\" dir\\f.txt' b", 'a [제외됨] b'],
    ['\u201c~/내 문서/x\'s y\u201d 끝', '[제외됨] 끝'],
    ['\u300cC:\\a b\u300d z', '[제외됨] z'],
    ['x `\\\\srv\\share\\a "b" c` y', 'x [제외됨] y'],
    ['see /Users/kim/a b c', 'see [제외됨]'],
    ['"unclosed /home/x y', '[제외됨]'],
    ['John\'s PC "/home/a b" ok', 'John\'s PC [제외됨] ok'],
    ['go https://x.test/a?b now', 'go [제외됨] now'],
    ['Windows 10.0.26100', 'Windows 10.0.26100'],
  ];
  for (const [input, expected] of cases) assert.equal(control.redactBackupText(input), expected, 'redact ' + input);
  console.log('PASS review3 3: quoted paths are masked to their matching closing quote, mixed and nested quotes included; unclosed ones to the end');

  // --- 14. Fourth Codex review (6145421936): an escaped quote is not a boundary ----------------
  const escaped = 'OS "/home/qa/Name\\"B Private Folder/pay.txt" 1.0';
  assert.ok(escaped.includes('\\"'), 'the fixture holds a backslash-escaped quote');
  await updateDoc(pc4.ref, { osVersion: escaped });
  const backup5 = control.buildGeuttunBackup(await control.collectGeuttunBackup(web, uid, exportedAt));
  assert.equal(backup5.devices.find(entry => entry.id === pc4Id).osVersion, control.BACKUP_REDACTED, 'an ambiguous string is masked whole');
  const json5 = JSON.stringify(backup5);
  for (const leak of ['Private Folder', 'pay.txt', 'Name\\"B', '/home/qa']) assert.ok(!json5.includes(leak), 'backup leaks ' + leak);
  for (const input of [
    escaped,
    "OS '/home/qa/it\\'s secret/a.txt' 1.0",
    'run "C:\\Users\\kim\\" then "D:\\x y\\z.txt"',
    'x \u201c~/a\\\u201d b c\u201d y',
  ]) assert.equal(control.redactBackupText(input), control.BACKUP_REDACTED, 'masked whole: ' + input);
  assert.equal(control.redactBackupText('PC "ok\\"name" 1.0'), 'PC "ok\\"name" 1.0', 'an escaped quote without a path is left alone');
  console.log('PASS review4 2: a string with a path and an escaped quote is masked whole (real document and download path)');

  // --- 15. PR #175 review (4824d5f): a move does not join a pending lock -------------------
  // A screen that has not received the lock yet sends x from the same copy version. Merging it would
  // write {locked:true, x} and let a device that has not locked the window apply both at once.
  const clockLock = await readWidget(web, pc3Id, 'clock');
  await widgetSubmit(web, clockLock, { locked: true });
  const lockPending = await latestOpen(pc3Id, 'widget');
  assert.equal(lockPending.changes.locked, true, 'the lock is pending');
  await assert.rejects(widgetSubmit(web2, clockLock, { x: 70 }), (error) => error instanceof control.PendingLockError,
    'a placement change is refused while the pending request locks the widget');
  const stillLock = await latestOpen(pc3Id, 'widget');
  assert.equal(stillLock.id, lockPending.id, 'the pending lock request stays');
  assert.ok(!('x' in stillLock.changes), 'no move was merged into the lock');
  await assert.rejects(widgetSubmit(web2, clockLock, { width: 400, monitor: 'DISPLAY1' }), (error) => error instanceof control.PendingLockError);
  const optionWithLock = await widgetSubmit(web2, clockLock, { opacity: 70 });
  assert.equal(optionWithLock.changes.locked, true, 'options still merge with the pending lock');
  const unlockAndMove = await widgetSubmit(web, clockLock, { locked: false, x: 70 });
  assert.equal(unlockAndMove.changes.x, 70, 'unlocking in the same request may move');
  assert.notEqual(unlockAndMove.changes.locked, true);
  // The caller's adjust runs on the merged changes inside the transaction (the minimap fits placement there).
  const adjusted = await control.submitControlRequest(web, uid, pc3Id, { target: 'widget', widgetId: 'clock', baseVersion: clockLock.version },
    { y: 33 }, widgetOriginal(clockLock), (merged) => ({ ...merged, x: 64 }));
  assert.equal(adjusted.changes.x, 64, 'adjust sees and changes the merged changes');
  assert.equal(adjusted.changes.y, 33);
  console.log('PASS review 175: a placement change does not merge into a pending lock; adjust runs on the merged changes');

  // Change summaries used by the history list.
  assert.equal(control.describeChanges({ monitor: 'DISPLAY3', x: 1, width: 2 }), '위치·크기');
  assert.equal(control.describeChanges({ theme: null }), '테마 상속');
  assert.equal(control.describeChanges({ presetId: 'a', presetGeneration: 'g', presetVersion: 3 }), '조합 v3');

  console.log('PASS 그뚠웹 관제탑 왕복 검사 (웹 요청 -> 가짜 기기 적용 -> 적용됨/거절/만료/교체)');
} finally {
  await Promise.all(apps.map(app => deleteApp(app)));
  await deleteAdminApp(adminApp);
}
