// 그뚠 4단계-C 왕복의 웹 쪽: #153 공용 코드(src/lib/geuttunChangeRequests.ts)로 Android 기기에 요청을 만들고,
// 그뚠앱(GeuttunSettingsApplyTest)이 적용한 결과를 Firestore에서 확인한다. 격리 에뮬레이터(프로젝트
// demo-propig-android-apply, DB pppp)만 쓴다. scripts/check-android-settings-apply.sh가 단계마다 부른다:
//   node scripts/verify-geuttun-android-apply-emulator.mjs <phase> <state.json>
// FIRESTORE_EMULATOR_HOST=127.0.0.1:8198, FIREBASE_AUTH_EMULATOR_HOST=127.0.0.1:9198 (firebase emulators:exec가 설정).
import assert from 'node:assert/strict';
import { randomUUID } from 'node:crypto';
import { readFile, writeFile } from 'node:fs/promises';
import { deleteApp as deleteAdminApp, initializeApp as initializeAdminApp } from 'firebase-admin/app';
import { getFirestore as getAdminFirestore, Timestamp as AdminTimestamp } from 'firebase-admin/firestore';
import { deleteApp, initializeApp } from 'firebase/app';
import * as firestore from 'firebase/firestore';
import ts from 'typescript';

const projectId = 'demo-propig-android-apply';
const firestoreHost = '127.0.0.1:8198';
const authHost = '127.0.0.1:9198';
assert.equal(process.env.FIRESTORE_EMULATOR_HOST, firestoreHost, 'An isolated 127.0.0.1:8198 Firestore emulator is required');
assert.equal(process.env.FIREBASE_AUTH_EMULATOR_HOST, authHost, 'An isolated 127.0.0.1:9198 Auth emulator is required');
const [phase, statePath] = process.argv.slice(2);
assert.ok(phase && statePath, 'usage: <phase> <state.json>');
firestore.setLogLevel('silent');

// Transpiles a src/lib module; relative imports (.ts and .json) load the same way (as the control tower check).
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

const shared = await loadModule('../src/lib/geuttunChangeRequests.ts', { 'firebase/firestore': firestore });
const state = phase === 'seed' ? {} : JSON.parse(await readFile(statePath, 'utf8'));
const save = () => writeFile(statePath, JSON.stringify(state, null, 2));

const adminApp = initializeAdminApp({ projectId }, 'android-apply-admin-' + randomUUID());
const admin = getAdminFirestore(adminApp, 'pppp');
let webApp;
function web() {
  if (!webApp) {
    webApp = initializeApp({ projectId, apiKey: 'demo-key', appId: 'demo-app' }, randomUUID());
    const db = firestore.getFirestore(webApp, 'pppp');
    firestore.connectFirestoreEmulator(db, '127.0.0.1', 8198, { mockUserToken: { sub: state.uid } });
  }
  return firestore.getFirestore(webApp, 'pppp');
}

const devicePath = () => `users/${state.uid}/devices/${state.deviceId}`;
const request = async (id) => (await admin.doc(`${devicePath()}/changeRequests/${id}`).get()).data();
const copy = async (widgetId) => (await admin.doc(`${devicePath()}/widgets/${widgetId}`).get()).data();
const device = async () => (await admin.doc(devicePath()).get()).data();
const widgetIdOf = (kind) => state.widgets[kind];

/** Creates a request exactly as the control tower does, at the version the web sees now (or [base]). */
async function submit(target, changes, base) {
  const input = target === 'device'
    ? { target: 'device', baseVersion: base ?? ((await device()).settingsVersion ?? 0), changes }
    : { target: 'widget', widgetId: widgetIdOf(target), baseVersion: base ?? (await copy(widgetIdOf(target))).version, changes };
  const { requestId } = await shared.submitChangeRequest(web(), state.uid, state.deviceId, input);
  return { id: requestId, base: input.baseVersion, target, changes };
}

/** The shared web check and the app agree on what Android rejects. */
function predicted(target, changes) {
  if (target === 'device') return null;
  return shared.androidWidgetChangeProblem(target, changes)?.reason ?? null;
}

async function expectApplied(entry, label) {
  const result = await request(entry.id);
  assert.equal(result.status, 'applied', `${label}: ${JSON.stringify(result)}`);
  assert.equal(result.appliedVersion, entry.base + 1, `${label}: appliedVersion = baseVersion + 1`);
  assert.ok(result.startedAt && result.resolvedAt, `${label}: server times`);
  if (entry.target === 'device') {
    assert.equal((await device()).settingsVersion, entry.base + 1, `${label}: settingsVersion moved with the result`);
  } else {
    const stored = await copy(widgetIdOf(entry.target));
    assert.equal(stored.version, entry.base + 1, `${label}: copy version moved with the result`);
    assert.equal(stored.schemaVersion, 2);
    for (const [key, value] of Object.entries(entry.changes)) {
      if (key === 'themeOverride') continue;
      assert.deepEqual(stored[key], value, `${label}: ${key} in the copy`);
    }
  }
  assert.equal(predicted(entry.target, entry.changes), null, `${label}: the web helper agrees it is applicable`);
}

async function expectRejected(entry, reason, label, detail) {
  const result = await request(entry.id);
  assert.equal(result.status, reason === 'expired' ? 'expired' : 'rejected', `${label}: ${JSON.stringify(result)}`);
  assert.equal(result.reason, reason, label);
  if (detail) assert.equal(result.reasonDetail, detail, label);
  if (result.reasonDetail) assert.ok(!/[a-z]+:\/\/|[A-Za-z]:[\\/]/.test(result.reasonDetail), `${label}: no URL or path`);
  if (['unsupported', 'invalid'].includes(reason) && entry.target !== 'device' && !entry.skipPrediction) {
    assert.equal(predicted(entry.target, entry.changes), reason, `${label}: the web helper predicts ${reason}`);
  }
  if (entry.target !== 'device') assert.equal((await copy(widgetIdOf(entry.target))).version, entry.base, `${label}: copy untouched`);
}

const phases = {
  async seed() {
    const email = `android-apply-${randomUUID()}@example.test`;
    const password = 'pw-' + randomUUID();
    const response = await fetch(`http://${authHost}/identitytoolkit.googleapis.com/v1/accounts:signUp?key=demo-key`, {
      method: 'POST', headers: { 'content-type': 'application/json' }, body: JSON.stringify({ email, password, returnSecureToken: true }),
    });
    const body = await response.json();
    assert.ok(body.localId, 'auth emulator user');
    Object.assign(state, { email, password, uid: body.localId, requests: {} });
    await save();
    console.log(`seed: ${state.uid}`);
  },

  // After `register`: the device and its two widget copies exist with the stage-4 shape.
  async round1() {
    const devices = await admin.collection(`users/${state.uid}/devices`).get();
    assert.equal(devices.size, 1, 'one registered device');
    state.deviceId = devices.docs[0].id;
    const registered = devices.docs[0].data();
    assert.equal(registered.kind, 'android');
    assert.ok(registered.capabilities.includes('widget-theme'), 'reports widget-theme');
    const widgets = await admin.collection(`${devicePath()}/widgets`).get();
    state.widgets = Object.fromEntries(widgets.docs.map(entry => [entry.data().kind, entry.id]));
    assert.deepEqual(Object.keys(state.widgets).sort(), ['clock', 'summary']);
    for (const entry of widgets.docs) {
      assert.equal(entry.data().schemaVersion, 2, 'theme-aware copy');
      assert.deepEqual(entry.data().items, shared.androidWidgetItems(entry.data().kind), 'all sections shown by default');
      assert.deepEqual(entry.data().themeOverride, {});
    }
    state.requests.clock = await submit('clock', { opacity: 70, items: ['date', 'weather'], themeOverride: { theme: 'calm', accent: 'sky' } });
    state.requests.device = await submit('device', { theme: 'calm', accent: 'violet' });
    state.requests.position = await submit('summary', { x: 10, width: 300 });
    await save();
  },
  async verify1() {
    await expectApplied(state.requests.clock, 'widget options');
    assert.deepEqual((await copy(widgetIdOf('clock'))).themeOverride, { theme: 'calm', accent: 'sky' });
    await expectApplied(state.requests.device, 'device theme');
    const stored = await device();
    assert.deepEqual([stored.theme, stored.accent], ['calm', 'violet']);
    await expectRejected(state.requests.position, 'unsupported', 'position and size');
    console.log('PASS round 1: widget opacity·items·theme applied with the copy at base+1, device theme at settingsVersion 1, position/size unsupported');
  },

  async round2() {
    state.requests.faint = await submit('clock', { opacity: 20 });
    state.requests.token = await submit('summary', { items: ['size-4x2'] });
    state.requests.accent = await submit('device', { theme: 'paper', accent: 'mint' });
    await save();
  },
  async verify2() {
    await expectRejected(state.requests.faint, 'invalid', 'opacity below 40', shared.ANDROID_OPACITY_REJECT_DETAIL);
    await expectRejected(state.requests.token, 'invalid', 'item outside the vocabulary');
    await expectRejected(state.requests.accent, 'invalid', 'accent the theme does not allow');
    assert.equal((await device()).settingsVersion, 1, 'rejected device request leaves settingsVersion');
    console.log('PASS round 2: opacity 20 invalid (Android 위젯은 40~100%), unknown item invalid, incompatible accent invalid');
  },

  async round3() {
    const current = (await copy(widgetIdOf('clock'))).version;
    state.requests.stale = await submit('clock', { opacity: 90 }, current - 1);
    state.requests.old = await submit('summary', { opacity: 50 });
    // 8 days old: only the Admin SDK can write a past server time.
    await admin.doc(`${devicePath()}/changeRequests/${state.requests.old.id}`).update({
      requestedAt: AdminTimestamp.fromMillis(Date.now() - 8 * 24 * 3_600_000),
    });
    // Presets are Windows only: the rules refuse a preset request for an Android device at creation.
    await assert.rejects(submit('device', { presetId: 'p1', presetGeneration: 'g'.repeat(16), presetVersion: 1 }),
      (error) => error?.code === 'permission-denied', 'preset request for Android');
    await save();
  },
  async verify3() {
    const stale = await request(state.requests.stale.id);
    assert.deepEqual([stale.status, stale.reason], ['rejected', 'conflict']);
    await expectRejected(state.requests.old, 'expired', 'pending for 8 days');
    console.log('PASS round 3: stale baseVersion conflict, 8-day pending expired, preset request refused for Android');
  },

  // Web replacement and device start at the same moment: whichever wins, one open request per target.
  async raceA() {
    state.requests.raceA = await submit('clock', { opacity: 50 });
    await save();
  },
  async raceB() {
    try {
      state.requests.raceB = await submit('clock', { opacity: 60 });
      state.raceB = 'created';
    } catch (error) {
      assert.equal(error.name, 'ChangeRequestBusyError', String(error));
      state.raceB = 'busy';
    }
    await save();
  },
  async verifyRace() {
    const a = await request(state.requests.raceA.id);
    const b = state.requests.raceB ? await request(state.requests.raceB.id) : null;
    const open = (await admin.collection(`${devicePath()}/changeRequests`).where('status', 'in', ['pending', 'applying']).get()).size;
    assert.equal(open, 0, 'every request finished');
    const outcome = `${a.status}/${state.raceB}${b ? '/' + b.status : ''}`;
    assert.ok([
      'applied/busy', // the device started A first: the web was told the device is busy
      'replaced/created/applied', // the web replaced A before the device started it
      'applied/created/applied', 'applied/created/rejected', // B was created after A finished (B applied, or stale -> conflict)
    ].includes(outcome), outcome);
    if (b?.status === 'rejected') assert.equal(b.reason, 'conflict');
    const applied = [a, b].filter(entry => entry?.status === 'applied').map(entry => entry.appliedVersion);
    assert.equal(new Set(applied).size, applied.length, 'one applied request per version');
    assert.equal((await copy(widgetIdOf('clock'))).version, Math.max(...applied), 'the copy is at the last applied version');
    console.log(`PASS race: web replacement vs device start ended ${outcome}, never two open requests`);
  },

  async lose() {
    state.requests.lose = await submit('clock', { opacity: 55 });
    await save();
  },
  async verifyLoseCommitted() {
    await expectApplied(state.requests.lose, 'commit whose reply was lost');
  },
  async verifyLoseSettled() {
    await expectApplied(state.requests.lose, 'resend after restart');
    console.log('PASS lost reply: committed once at base+1, the restart settles it without applying twice');
  },

  async drop() {
    state.requests.drop = await submit('clock', { opacity: 65 });
    await save();
  },
  async verifyDropOpen() {
    const open = await request(state.requests.drop.id);
    assert.equal(open.status, 'applying', 'started, result not sent');
    assert.equal((await copy(widgetIdOf('clock'))).version, state.requests.drop.base, 'target untouched');
    await assert.rejects(submit('clock', { opacity: 99 }), (error) => error?.name === 'ChangeRequestBusyError', 'web sees the device busy');
  },
  async verifyDropSettled() {
    await expectApplied(state.requests.drop, 'result sent after the reconnect');
    console.log('PASS dropped connection: applying kept the slot (web Busy), the restarted app sent the saved result');
  },

  async relogin() {
    state.requests.relogin = await submit('clock', { opacity: 75 });
    await save();
  },
  async verifyReloginOpen() {
    assert.equal((await request(state.requests.relogin.id)).status, 'applying', 'the old sign-in reports nothing');
    assert.equal((await copy(widgetIdOf('clock'))).version, state.requests.relogin.base);
  },
  async verifyReloginSettled() {
    await expectApplied(state.requests.relogin, 'same account after signing in again');
    console.log('PASS same-uid sign-in: the request started by the old session is applied by the new one');
  },

  // Review P1 (Codex, b25b010): a local edit whose upload fails must not be overwritten by an older request.
  async uploadFails() {
    state.requests.uploadFails = await submit('clock', { opacity: 55 });
    await save();
  },
  async verifyUploadFailsPending() {
    assert.equal((await request(state.requests.uploadFails.id)).status, 'pending', 'left pending while the upload fails');
    assert.equal((await copy(widgetIdOf('clock'))).version, state.requests.uploadFails.base, 'copy untouched');
  },
  async verifyUploadFailsConflict() {
    const result = await request(state.requests.uploadFails.id);
    assert.deepEqual([result.status, result.reason], ['rejected', 'conflict'], 'the request predates the local edit');
    const stored = await copy(widgetIdOf('clock'));
    assert.equal(stored.version, state.requests.uploadFails.base + 1, 'the local edit went up first');
    assert.equal(stored.opacity, 90, 'the local 90% is what the copy shows');
    console.log('PASS failed upload: the older request stayed pending, then ended as conflict after the 90% went up');
  },

  // Review P1: a lost reply, then the same account signs in again; the forced upload must not undo the result.
  async lostThenSignIn() {
    state.requests.lostThenSignIn = await submit('clock', { opacity: 45 });
    await save();
  },
  async verifyLostThenSignIn() {
    const entry = state.requests.lostThenSignIn;
    await expectApplied(entry, 'applied before the lost reply');
    const stored = await copy(widgetIdOf('clock'));
    assert.deepEqual([stored.version, stored.opacity], [entry.base + 1, 45], 'the forced upload kept the applied result');
    console.log('PASS lost reply then same-uid sign-in: the saved result was settled before the forced upload (appliedVersion matches the copy)');
  },

  // Review P2: an edit made while the result is sent survives the conflict.
  async editDuringSend() {
    state.requests.editDuringSend = await submit('clock', { opacity: 50 });
    await save();
  },
  async verifyEditDuringSend() {
    const result = await request(state.requests.editDuringSend.id);
    assert.deepEqual([result.status, result.reason], ['rejected', 'conflict']);
    console.log('PASS edit while sending: the result ended as conflict and the device kept its newer 85% (checked on the device)');
  },

  // Re-review P1 (Codex, ce4676d): a device result whose reply was lost, then the same account signs in again while
  // the web asks for the next device change at the server's latest version.
  async deviceLost() {
    state.requests.deviceLost = await submit('device', { theme: 'paper', accent: 'ocean' });
    await save();
  },
  async deviceNext() {
    await expectApplied(state.requests.deviceLost, 'device result before the lost reply');
    state.requests.deviceNext = await submit('device', { accent: 'plum' });
    state.expectDeviceVersion = state.requests.deviceNext.base + 1;
    await save();
  },
  async verifyDeviceNext() {
    await expectApplied(state.requests.deviceNext, 'next device request after signing in again');
    const stored = await device();
    assert.deepEqual([stored.settingsVersion, stored.theme, stored.accent], [state.expectDeviceVersion, 'paper', 'plum']);
    console.log('PASS device result lost then same-uid sign-in: settled, mirrored the server version and applied paper/plum at base+1 in one run');
  },

  // Re-review P2: the server moves on while the device result is sent and the same account signs in again.
  async deviceLate() {
    state.requests.deviceLate = await submit('device', { theme: 'paper', accent: 'ocean' });
    await save();
  },
  async verifyDeviceLate() {
    const result = await request(state.requests.deviceLate.id);
    assert.deepEqual([result.status, result.reason], ['rejected', 'conflict']);
    const stored = await device();
    assert.deepEqual([stored.settingsVersion, stored.theme, stored.accent], [state.requests.deviceLate.base + 1, 'minimal', undefined]);
    console.log('PASS late conflict of an earlier session: the new session settled it and kept the server minimal theme (checked on the device)');
  },

  async draw1() {
    state.requests.draw1 = await submit('clock', { opacity: 60, items: ['date'] });
    await save();
  },
  async verifyDraw1() { await expectApplied(state.requests.draw1, 'hide the weather section'); },
  async draw2() {
    state.requests.draw2 = await submit('clock', { opacity: 80, items: ['date', 'weather'] });
    await save();
  },
  async verifyDraw2() {
    await expectApplied(state.requests.draw2, 'show the weather section');
    console.log('PASS redraw: requests for opacity and sections applied (the device checked the drawn widget)');
  },
};

try {
  assert.ok(phases[phase], `unknown phase ${phase}`);
  await phases[phase]();
} finally {
  if (webApp) await deleteApp(webApp);
  await deleteAdminApp(adminApp);
}
