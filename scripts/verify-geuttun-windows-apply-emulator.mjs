// Local Windows Auth/Firestore only. Build WidgetChecks Release first.
// FIRESTORE_EMULATOR_HOST=127.0.0.1:8191 FIREBASE_AUTH_EMULATOR_HOST=127.0.0.1:19174
// GEUTTUN_WINDOWS_FIXTURE_DLL=.../ProPig.WidgetChecks.dll GEUTTUN_WINDOWS_QA_OUT=<isolated-dir>
// node scripts/verify-geuttun-windows-apply-emulator.mjs
import assert from 'node:assert/strict';
import { spawn } from 'node:child_process';
import { randomUUID } from 'node:crypto';
import { mkdir, mkdtemp, readFile, rm, writeFile, rename } from 'node:fs/promises';
import { join, resolve } from 'node:path';
import { setTimeout as pause } from 'node:timers/promises';
import { initializeApp, deleteApp } from 'firebase/app';
import * as firestore from 'firebase/firestore';
import ts from 'typescript';

assert.equal(process.platform, 'win32');
assert.equal(process.env.FIRESTORE_EMULATOR_HOST, '127.0.0.1:8191');
assert.equal(process.env.FIREBASE_AUTH_EMULATOR_HOST, '127.0.0.1:19174');
assert.ok(process.env.GEUTTUN_WINDOWS_FIXTURE_DLL && process.env.GEUTTUN_WINDOWS_QA_OUT);
const dll = resolve(process.env.GEUTTUN_WINDOWS_FIXTURE_DLL);
const output = resolve(process.env.GEUTTUN_WINDOWS_QA_OUT);
await mkdir(output, { recursive: true });
const temporary = await mkdtemp(join(output, 'session-'));
const projectId = 'demo-propig-devices';
const databaseId = 'pppp';
const auth = 'http://127.0.0.1:19174';
const deviceId = randomUUID().replaceAll('-', '');
const dotnet = process.env.GEUTTUN_WINDOWS_DOTNET || 'dotnet';
const { doc, getDocFromServer, getDocsFromServer, collection, deleteDoc, setDoc, serverTimestamp } = firestore;
const response = await fetch(auth + '/identitytoolkit.googleapis.com/v1/accounts:signUp?key=demo-key', {
  method: 'POST',
  headers: {'content-type': 'application/json'},
  body: JSON.stringify({ email: randomUUID() + '@example.test', password: 'Fixture-only-password!', returnSecureToken: true }),
});
assert.equal(response.status, 200);
const { localId: uid, refreshToken, idToken } = await response.json();
const app = initializeApp({ projectId, apiKey: 'demo-key', appId: 'demo-windows-control' }, randomUUID());
const db = firestore.getFirestore(app, databaseId);
firestore.connectFirestoreEmulator(db, '127.0.0.1', 8191, { mockUserToken: idToken });
const device = doc(db, 'users', uid, 'devices', deviceId);
const widget = doc(device, 'widgets', 'calendar');
const evidence = { projectId, databaseId, syntheticUid: uid, deviceId, cases: {} };

const modules = new Map();
async function load(path) {
  const url = new URL(path, import.meta.url);
  if (modules.has(url.href)) return modules.get(url.href);
  const source = await readFile(url, 'utf8');
  if (url.pathname.endsWith('.json')) return JSON.parse(source);
  const { outputText } = ts.transpileModule(source, {
    compilerOptions: { module: ts.ModuleKind.CommonJS, target: ts.ScriptTarget.ES2022, esModuleInterop: true },
  });
  const imports = { 'firebase/firestore': firestore };
  for (const [, name] of outputText.matchAll(/require\("(\.{1,2}\/[^"]+)"\)/g)) {
    imports[name] = await load(new URL(name.endsWith('.json') ? name : name + '.ts', url));
  }
  const exports = {};
  new Function('require', 'exports', outputText)(name => {
    if (name in imports) return imports[name];
    throw new Error('Unexpected import ' + name);
  }, exports);
  modules.set(url.href, exports);
  return exports;
}

let processRun;
let sequence = 0;
let processLog = '';
try {
  const control = await load('../src/lib/geuttunControl.ts');
  const requests = await load('../src/lib/geuttunChangeRequests.ts');
  const presets = await load('../src/lib/geuttunPresets.ts');
  await start();
  await step();
  const initial = await read(widget);
  const startDevice = await read(device);
  assert.equal(initial.schemaVersion, 2);
  assert.equal(startDevice.theme,'minimal');
  assert.equal(startDevice.accent,'rose');
  const screens = (await getDocsFromServer(collection(device, 'displays'))).docs.map(row => ({ id: row.id, ...row.data() }));
  assert.ok(screens.length >= 1 && screens.some(screen => screen.name === initial.monitor), 'real WPF desktop reported its screen');
  const originalDisplay = screens.find(screen => screen.name === initial.monitor);
  const destination = screens.find(screen => screen.name !== initial.monitor && screen.bounds.x < 0) ?? originalDisplay;

  await step(); // Allow the initial registration and any restored-window changes to settle.
  const beforeHeartbeat = await read(device);
  const idle = await step();
  assert.deepEqual(idle.reads, { calls: 3, widgetLists: 0, displayLists: 0 });
  assert.ok((await read(device)).lastSeenAt.toMillis() > beforeHeartbeat.lastSeenAt.toMillis());
  assert.equal((await read(widget)).version, initial.version);

  // Replacing a screen can preserve its name, resolution, work area and scale.
  const replacedDisplay = await step('sync', undefined, originalDisplay.name);
  assert.equal(replacedDisplay.reads.displayLists, 1);
  const replaced = await getDocsFromServer(collection(device, 'displays'));
  assert.equal(replaced.size, screens.length);
  assert.ok(!replaced.docs.some(row => row.id === originalDisplay.id));
  assert.deepEqual((await step('sync', undefined, originalDisplay.name)).reads, idle.reads);
  await step();
  const restoredDisplays = await getDocsFromServer(collection(device, 'displays'));
  assert.ok(restoredDisplays.docs.some(row => row.id === originalDisplay.id));
  const resumedIdle = await step();
  assert.deepEqual(resumedIdle.reads, idle.reads);
  assert.equal((await read(widget)).version, initial.version);
  evidence.cases.idleHeartbeat = { idle: idle.reads, replacement: replacedDisplay.reads, resumed: resumedIdle.reads };
  console.log('PASS idle heartbeat uses three reads and no snapshot lists; same-count display replacement reconciles');

  const displayCollection = collection(device, 'displays');
  await Promise.all(restoredDisplays.docs.map(row => deleteDoc(row.ref)));
  assert.equal((await getDocsFromServer(displayCollection)).size, 0);
  assert.equal((await read(device)).displayCount, screens.length);
  assert.deepEqual((await step()).reads, idle.reads);
  assert.equal((await getDocsFromServer(displayCollection)).size, 0);

  const repaired = await step('repair-drift');
  assert.equal(repaired.reads.widgetLists, 1);
  assert.equal(repaired.reads.displayLists, 1);
  const repairedDisplays = await getDocsFromServer(displayCollection);
  assert.deepEqual(repairedDisplays.docs.map(row => row.id).sort(), screens.map(screen => screen.id).sort());
  assert.deepEqual((await step()).reads, idle.reads);
  assert.equal((await read(widget)).version, initial.version);
  evidence.cases.periodicReconciliation = { reads: repaired.reads, restoredDisplays: repairedDisplays.size };
  console.log('PASS periodic reconciliation restores deleted displays with an unchanged device count');
  await setDoc(doc(db, 'users', uid, 'geuttunSettings', 'theme'), { theme: 'calm', accent: 'sky', updatedAt: serverTimestamp() });
  const draft = await sendWidget({ opacity: 25, scale: 120, items: ['weekends'], themeOverride: { theme: 'paper', accent: 'ocean' } });
  const combined = await sendWidget({ monitor: destination.name, x: 52, y: 58, width: 350, layer: 'topmost' });
  assert.equal(combined.replacedRequestId, draft.requestId);
  assert.equal((await request(draft.requestId)).status, 'replaced');
  const applied = await step();
  await appliedWidget(combined, applied, 'widget');
  assert.equal(applied.opacity, 25);
  assert.equal(applied.alpha, 64);
  assert.equal(applied.topmost, true);
  assert.equal(applied.dark, false);
  assert.equal(applied.accountTheme.Theme, 'calm');
  assert.equal(applied.copy.Scale, 120);
  assert.deepEqual(applied.copy.Items, ['weekends']);
  assert.notDeepEqual(applied.pixels, evidence.initial.pixels);
  assert.ok(Math.abs(applied.pixels[0] - (destination.workArea.x + applied.copy.X * destination.scale)) <= 1);
  assert.ok(Math.abs(applied.pixels[1] - (destination.workArea.y + applied.copy.Y * destination.scale)) <= 1);
  evidence.displays = screens;

  if (!destination.primary) {
    const unplug = await sendWidget({monitor: destination.name, x: 94, opacity: 40});
    const unavailable = await step('sync',destination.name);
    const result = await request(unplug.requestId);
    assert.equal(result.reason,'invalid');
    assert.equal(unavailable.opacity,25);
    assert.equal((await getDocsFromServer(collection(device,'displays'))).size,screens.length - 1);
    await step();
    assert.equal((await getDocsFromServer(collection(device,'displays'))).size,screens.length);
    evidence.cases.display = { id: unplug.requestId, result, unavailable };
  }

  const badPart = await sendWidget({ opacity: 90, items: ['not-a-calendar-part'] });
  await reject(badPart, 'invalid');
  const lock = await sendWidget({ locked: true });
  assert.equal((await step()).locked, true);
  assert.equal((await request(lock.requestId)).status, 'applied');
  const locked = await sendWidget({ x: 82, opacity: 45 });
  await reject(locked, 'locked');
  const unlock = await sendWidget({ locked: false });
  await step();
  assert.equal((await request(unlock.requestId)).status, 'applied');
  const stale = await sendWidget({ opacity: 60 });
  await reject(stale, 'conflict', 'edit');

  const presetId = 'test-preset';
  const rows = [{ type:'calendar',monitorSlot:7,rect:{x:0.2,y:0.16,width:0.32,height:0.5},
    options:{ opacity: 35, items: ['adjacent-dates'], themeOverride: {theme:'minimal'} } }];
  const preset = await presets.savePreset(db, uid, presetId, {name:'Test desktop',widgets:rows}, null);
  const pins = revision => ({ presetId,presetGeneration:revision.generation,presetVersion:revision.version });
  const badPreset = await sendDevice({ theme:'paper',accent:'plum',...pins(preset) });
  const edited = await presets.savePreset(db, uid, presetId, {name:'Test desktop updated',widgets:rows}, preset);
  const previousTheme = (await read(device)).theme;
  await reject(badPreset, 'conflict');
  assert.equal((await read(device)).theme, previousTheme);
  const currentPin = await sendDevice(pins(edited));
  const combinedDevice = await sendDevice({ theme:'paper',accent:'plum' });
  assert.equal(combinedDevice.replacedRequestId,currentPin.requestId);
  assert.equal((await request(currentPin.requestId)).status,'replaced');
  const deviceLive = await step();
  const completedDevice = await request(combinedDevice.requestId);
  const deviceCopy = await read(device);
  const presetCopy = await read(widget);
  assert.equal(completedDevice.status,'applied',JSON.stringify(completedDevice));
  assert.equal(completedDevice.appliedVersion,deviceCopy.settingsVersion);
  assert.ok(completedDevice.resolvedAt.isEqual(deviceCopy.lastSeenAt));
  assert.ok(completedDevice.resolvedAt.isEqual(presetCopy.updatedAt));
  assert.equal(deviceCopy.presetVersion,edited.version);
  assert.equal(deviceLive.opacity,35);
  assert.equal(deviceLive.deviceTheme.Theme,'paper');
  assert.equal(deviceLive.theme.Theme,'minimal');
  assert.deepEqual(deviceLive.copy.Items,['adjacent-dates']);
  assert.equal(deviceLive.copy.Monitor, screens.find(screen => screen.primary).name);
  evidence.cases.device = { result: completedDevice, copy: deviceCopy, widget: presetCopy, window: deviceLive };

  const clear = await sendDevice({ theme:null,accent:null,presetId:null,presetGeneration:null,presetVersion:null });
  const clearLive = await step();
  assert.equal((await request(clear.requestId)).status,'applied');
  assert.equal((await read(device)).presetId,undefined);
  assert.equal(clearLive.calendarOpen,true);
  const inherit = await sendWidget({themeOverride:null});
  const inherited = await step();
  await appliedWidget(inherit,inherited,'inherited-account-theme');
  assert.equal(inherited.theme,null);
  assert.equal(inherited.accent,'#FF7CC4FF');

  const offline = await sendWidget({ opacity:58 });
  assert.equal((await step('offline')).opacity,35);
  assert.equal((await request(offline.requestId)).status,'pending');
  const acknowledged = await step('lose');
  assert.equal(acknowledged.pending,offline.requestId);
  assert.equal(acknowledged.opacity,35);
  assert.equal((await request(offline.requestId)).status,'applied');
  const firstResult = await request(offline.requestId);
  const afterLoss = await sendWidget({ opacity:65 });
  await shutDown();
  await start();
  const restored = await step();
  await appliedWidget(afterLoss,restored,'restart-followup');
  assert.equal(restored.opacity,65);
  assert.equal(restored.pending,null);
  assert.equal((await request(offline.requestId)).appliedVersion,firstResult.appliedVersion);
  evidence.cases.lost = { request: firstResult, staged: acknowledged };

  const earlier = await sendWidget({ opacity:72 });
  const delayed = await step('relogin');
  assert.equal(delayed.pending,earlier.requestId);
  assert.equal(delayed.opacity,65);
  assert.equal((await request(earlier.requestId)).status,'applied');
  const latest = await sendWidget({ opacity:77 });
  const final = await step();
  await appliedWidget(latest,final,'same-uid-followup');
  assert.equal(final.opacity,77);
  const uncommitted = await sendWidget({opacity:82});
  const beforeCommit = await step('before-commit');
  assert.equal(beforeCommit.pending,uncommitted.requestId);
  assert.equal(beforeCommit.opacity,77);
  assert.equal((await request(uncommitted.requestId)).status,'applying');
  await assert.rejects(() => sendWidget({opacity:84}), requests.ChangeRequestBusyError);
  await shutDown();
  await start();
  await appliedWidget(uncommitted,await step(),'restart-before-commit');
  const versions = (await read(widget)).version;
  await step();
  assert.equal((await read(widget)).version,versions);
  await shutDown();
  await writeFile(join(output, 'web-windows-roundtrip.json'), JSON.stringify(evidence,null,2) + '\n');
  console.log('PASS same-ID web → Firestore → Windows WPF → Firestore result, v2 CAS, presets, held edits, loss and recovery.');

  async function sendWidget(edits) {
    const copy = await read(widget);
    return control.submitControlRequest(db,uid,deviceId,{target:'widget',widgetId:'calendar',baseVersion:copy.version},edits,copy);
  }

  async function sendDevice(edits) {
    const copy = await read(device);
    return control.submitControlRequest(db,uid,deviceId,{target:'device',baseVersion:copy.settingsVersion ?? 0},edits,copy);
  }

  async function request(id) {
    return read(requests.changeRequestRef(db,uid,deviceId,id));
  }

  async function appliedWidget(entry, window, label) {
    const result = await request(entry.requestId);
    const copy = await read(widget);
    assert.equal(result.status,'applied',JSON.stringify(result));
    assert.equal(result.baseVersion + 1,result.appliedVersion);
    assert.equal(copy.version,result.appliedVersion);
    assert.ok(result.resolvedAt.isEqual(copy.updatedAt));
    assert.equal(copy.opacity,window.opacity);
    evidence.cases[label] = { id: entry.requestId, result, copy, window };
  }

  async function reject(entry, reason, mode) {
    const window = await step(mode);
    const rejected = await request(entry.requestId);
    assert.equal(rejected.status,'rejected',entry.requestId + ': ' + JSON.stringify(rejected));
    assert.equal(rejected.reason,reason);
    evidence.cases[reason] = { result:rejected, window };
  }
} finally {
  if (processRun && processRun.child.exitCode == null && processRun.child.signalCode == null) {
    try { await shutDown(); }
    catch { processRun.child.kill(); await processRun.exited; }
  }
  await writeFile(join(output, 'windows-wpf-fixture.log'), processLog);
  await rm(join(temporary,'session.fixture.json'), {force:true});
  await rm(join(temporary,'profile','session.bin'), {force:true});
  await deleteApp(app);
}

async function read(ref) {
  const snapshot = await getDocFromServer(ref);
  assert.ok(snapshot.exists(), ref.path);
  return snapshot.data();
}

async function start() {
  await writeFile(join(temporary,'session.fixture.json'), JSON.stringify({ uid, device:deviceId, refresh:refreshToken, sequence:String(sequence) }));
  const child = spawn(dotnet,[dll,'--windows-control-fixture',temporary],{windowsHide:true});
  child.stdout.on('data',data => { processLog += data; });
  child.stderr.on('data',data => { processLog += data; });
  processRun = { child, exited: new Promise((resolve,reject) => { child.once('error',reject); child.once('close',resolve); }) };
  const ready = await waitFor('ready-' + sequence);
  evidence.initial ??= ready;
}

async function shutDown() {
  if (!processRun || processRun.child.exitCode != null) return;
  await step('stop');
  assert.equal(await processRun.exited,0,processLog);
  processRun = null;
}

async function step(mode = 'sync', detached, replacement) {
  const id = sequence++;
  const path = join(temporary,'command-' + id + '.json');
  await writeFile(path + '.tmp',JSON.stringify({mode,detached,replacement}));
  await rename(path + '.tmp',path);
  return waitFor('result-' + id);
}

async function waitFor(name) {
  for (let tries = 0; tries < 900; tries++) {
    try { return JSON.parse(await readFile(join(temporary,name + '.json'),'utf8')); }
    catch (error) { if (error.code !== 'ENOENT') throw error; }
    if (processRun.child.exitCode != null || processRun.child.signalCode != null) throw new Error(processLog || 'WPF exited.');
    await pause(40);
  }
  throw new Error('Waiting for ' + name + '\n' + processLog);
}
