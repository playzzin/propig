import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import { mkdtemp, rm, writeFile } from 'node:fs/promises';
import { tmpdir } from 'node:os';
import { join, resolve } from 'node:path';

const project = 'demo-propig-windows-deletion';
const loopback = /^127\.0\.0\.1:(\d{1,5})$/;
const firestoreHost = process.env.FIRESTORE_EMULATOR_HOST;
const authHost = process.env.FIREBASE_AUTH_EMULATOR_HOST;
assert(loopback.test(firestoreHost) && loopback.test(authHost) && process.env.GCLOUD_PROJECT === project,
  'Run only under emulators:exec with the dedicated loopback demo project.');
const database = `http://${firestoreHost}/v1/projects/${project}/databases/pppp/documents`;
const auth = `http://${authHost}/identitytoolkit.googleapis.com/v1`;
const [dotnet, dll] = process.argv.slice(2);
assert(dotnet && dll, 'Pass the dotnet executable and compiled WidgetChecks.dll.');
const root = await mkdtemp(join(tmpdir(), 'propig-win-delete-'));
const device = '0123456789abcdef0123456789abcdef';
const key = 'synthetic-emulator';
const string = stringValue => ({ stringValue });
const integer = value => ({ integerValue: String(value) });
const map = fields => ({ mapValue: { fields } });
const array = values => ({ arrayValue: { values } });

async function request(url, method, json, token, expected = 200) {
  const response = await fetch(url, {
    method, headers: { 'content-type': 'application/json', ...(token ? { authorization: `Bearer ${token}` } : {}) },
    body: json === undefined ? undefined : JSON.stringify(json),
  });
  const content = await response.json();
  assert.equal(response.status, expected, content.error?.status ?? content.error?.message ?? url);
  return content;
}
function account(label) {
  return request(`${auth}/accounts:signUp?key=${key}`, 'POST', {
    email: `${label}@example.test`, password: 'synthetic-fixture-only', returnSecureToken: true,
  });
}
function phase(name) {
  const child = spawnSync(dotnet, [resolve(dll), '--windows-account-deletion', name, root], {
    stdio: 'inherit', windowsHide: true, timeout: 65_000,
  });
  if (child.error) throw child.error;
  assert.equal(child.status, 0, `Windows failed ${name}`);
}

try {
  const member = await account('windows-a');
  const other = await account('windows-b');
  const uid = member.localId;
  const user = `users/${uid}`;
  const read = (path, status) => request(`${database}/${user}/${path}`, 'GET', undefined, 'owner', status);
  async function stamped(path, generation) {
    const { fields } = await read(path);
    assert.equal(fields.geuttunGen?.integerValue, String(generation), path + ' has the edit generation');
    assert.ok(Number.isFinite(Date.parse(fields.geuttunGenAt?.timestampValue)), path + ' has a server timestamp');
    return fields;
  }
  const write = (path, fields) => request(`${database}/${path}`, 'PATCH', { fields }, 'owner');
  const remove = path => request(`${database}/${path}`, 'DELETE', undefined, 'owner');
  const workspace = `${user}/habitTracker/workspace`;
  const setupHabit = () => write(workspace, {
    userId: string(uid), categories: array([map({ id: string('fixture'), name: string('Fixture'), order: integer(1) })]),
    habits: array([map({ id: string('native-habit'), name: string('Native habit'), categoryId: string('fixture'),
      mode: string('check'), order: integer(1) })]),
  });
  await setupHabit();
  await writeFile(join(root, 'fixture.json'), JSON.stringify({
    Uid: uid, Refresh: member.refreshToken, OtherUid: other.localId, OtherRefresh: other.refreshToken,
    Project: project, AuthPort: Number(loopback.exec(authHost)[1]), FirestorePort: Number(loopback.exec(firestoreHost)[1]),
  }));
  phase('seed');
  assert.equal((await stamped('stickyNotes/native-memo', 0)).content.stringValue, 'Native memo');
  assert.equal((await stamped('todoListTasks/native-task', 0)).title.stringValue, 'native-task');
  assert.equal((await stamped('todoWidgetSync/native-check', 0)).sequence.integerValue, '1');
  const habitDays = (await stamped('habitTracker/workspace', 0)).records.mapValue.fields;
  assert.equal(Object.values(habitDays)[0].mapValue.fields['native-habit'].mapValue.fields.checked.booleanValue, true);
  assert.equal((await stamped('pcWidgetSettings/weather', 0)).station.stringValue, '47153');
  assert.equal((await read(`devices/${device}`)).fields.appVersion.stringValue, '1.4.5.0');
  const snapshot = await stamped(`pcWidgetDevices/${device}`, 0);
  assert.equal(JSON.parse(snapshot.sample.stringValue).system.cpu, 17);

  const lock = `accountDeletionLocks/${uid}`;
  await write(lock, { scope: string('geuttun') });
  phase('locked');
  await read('stickyNotes/locked-memo', 404);
  for (const doc of ['stickyNotes/native-memo', 'todoListTasks/native-task', 'todoWidgetSync/native-check',
    'habitTracker/workspace', 'pcWidgetSettings/weather', `devices/${device}`, `pcWidgetDevices/${device}`]) await remove(`${user}/${doc}`);
  await remove(lock);
  await setupHabit();
  phase('reset');
  await read('stickyNotes/old-memo', 404);
  await read('todoListTasks/old-task', 404);
  assert.equal((await read('habitTracker/workspace')).fields.records, undefined);
  phase('resume');
  const generation = Date.parse((await read('accountState/geuttunReset')).fields.resetAt.timestampValue);
  assert.equal((await stamped(`stickyNotes/new-memo_r${generation}`, generation)).content.stringValue, 'New generation, revised');
  const resumedTask = await stamped('todoListTasks/new-task', generation);
  assert.equal(resumedTask.title.stringValue, 'new-task');
  assert.deepEqual(resumedTask.completedDates.arrayValue.values, [resumedTask.startDate]);
  assert.equal((await stamped('todoListCategories/native-category', generation)).label.stringValue, 'Native category');
  assert.equal((await stamped('todoWidgetSync/native-category-check', generation)).sequence.integerValue, '1');
  const resumedHabits = (await stamped('habitTracker/workspace', generation)).records.mapValue.fields;
  assert.equal(Object.values(resumedHabits)[0].mapValue.fields['native-habit'].mapValue.fields.checked.booleanValue, true);
  const resumedWeather = await stamped('pcWidgetSettings/weather', generation);
  assert.equal(resumedWeather.station.stringValue, '47108');
  assert.equal(Object.keys(resumedWeather.windowsSelections.mapValue.fields).length, 2);
  assert.equal(JSON.parse((await stamped(`pcWidgetDevices/${device}`, generation)).sample.stringValue).system.cpu, 22);
  phase('switch');
  await write(`${user}/accountState/geuttunReset`, { resetAt: { timestampValue: new Date().toISOString() },
    requestId: string('02'.repeat(16)) });
  phase('consent-keep');
  phase('consent-geuttun');
  phase('cleanup-durability');
  await request(`${auth}/accounts:delete?key=${key}`, 'POST', { idToken: member.idToken });
  phase('deleted');
  phase('consent-account');
  assert.equal((await request(`${auth}/accounts:lookup?key=${key}`, 'POST',
    { idToken: other.idToken })).users[0].localId, other.localId);
  console.log('PASS checked Windows Firestore REST documents, deletion lock, legacy and new reset generations, and Auth isolation in the demo emulator.');
} finally {
  await rm(root, { recursive: true, force: true });
}
