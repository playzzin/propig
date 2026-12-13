import assert from 'node:assert/strict';
import { spawn } from 'node:child_process';
import { createHash } from 'node:crypto';
import { access, mkdtemp, readFile, rm, writeFile } from 'node:fs/promises';
import { tmpdir } from 'node:os';
import { basename, join, resolve } from 'node:path';
import { setTimeout as delay } from 'node:timers/promises';
import { deleteApp, initializeApp } from 'firebase/app';
import { connectAuthEmulator, createUserWithEmailAndPassword, getAuth } from 'firebase/auth';
import { collection, connectFirestoreEmulator, deleteDoc, doc, getDocFromServer, getDocsFromServer, getFirestore,
  serverTimestamp, setDoc, terminate, updateDoc } from 'firebase/firestore';

const [dotnet, dll, authPort, firestorePort] = process.argv.slice(2);
assert(dotnet && dll && [authPort, firestorePort].every(value => /^\d{1,5}$/.test(value) && Number(value) > 0 && Number(value) <= 65535),
  'Usage: node Verify-TodoEmulator.mjs <dotnet> <WidgetChecks.dll> <auth-port> <firestore-port>');
const project = 'demo-propig-todo';
const profile = await mkdtemp(join(tmpdir(), 'propig-todo-check-'));
await writeFile(join(profile, '.todo-fixture'), basename(profile));
const clients = [];

async function account(label) {
  const app = initializeApp({ projectId: project, apiKey: 'synthetic-todo-fixture' }, label);
  const auth = getAuth(app);
  connectAuthEmulator(auth, `http://127.0.0.1:${authPort}`, { disableWarnings: true });
  const db = getFirestore(app, 'pppp');
  connectFirestoreEmulator(db, '127.0.0.1', Number(firestorePort));
  clients.push({ app, db });
  const { user } = await createUserWithEmailAndPassword(auth, `${label}-${Date.now()}@example.test`, 'synthetic-fixture-only');
  return { user, db, tasks: collection(db, 'users', user.uid, 'todoListTasks'), categories: collection(db, 'users', user.uid, 'todoListCategories') };
}

function task(title, fields = {}) {
  return { title, note: 'web-only detail', categoryId: '', startDate: '2026-04-01', time: '06:00',
    recurrence: { mode: 'daily', dates: [], weekdays: [], monthDays: [] }, completedDates: [],
    createdAt: serverTimestamp(), updatedAt: serverTimestamp(), ...fields };
}

async function windows(phase, user, exercise) {
  await writeFile(join(profile, 'todo-fixture.json'), JSON.stringify({
    Uid: user.uid, Origin: `http://127.0.0.1:${firestorePort}`, Project: project, Token: await user.getIdToken(),
  }));
  const child = spawn(dotnet, [resolve(dll), '--widget-todo-emulator', phase, profile], { stdio: 'inherit', windowsHide: true });
  const exited = new Promise((resolve, reject) => { child.once('error', reject); child.once('exit', resolve); });
  async function stage(name) {
    for (let index = 0; index < 600 && child.exitCode === null; index++) {
      try { await access(join(profile, `todo-${name}`)); return; }
      catch (error) { if (error.code !== 'ENOENT') throw error; }
      await delay(100);
    }
    throw new Error(`Windows did not complete ${name}`);
  }
  try {
    if (exercise) await exercise(stage);
    assert.equal(await exited, 0, `Windows failed phase ${phase}`);
  } finally {
    if (child.exitCode === null) await exited;
  }
}

let passed = false;
try {
  const first = await account('first');
  const other = await account('other');
  const damaged = await account('damaged');
  const remote = doc(first.tasks, 'fixture-web-task');
  const category = doc(first.categories, 'fixture-legacy-category');
  await setDoc(remote, task('서버 할 일', { arbitraryWebField: { preserve: true }, completedDates: ['2026-04-12'], updatedAt: 1000 }));
  await setDoc(category, { label: 'Existing web category', color: '#f59e0b', createdAt: serverTimestamp(), updatedAt: serverTimestamp() });
  await setDoc(doc(other.tasks, 'account-b-only'), task('별도 계정의 할 일'));
  await assert.rejects(getDocFromServer(doc(other.db, 'users', first.user.uid, 'todoListTasks', remote.id)), { code: 'permission-denied' });
  await windows('seed', first.user);
  await windows('offline', first.user);
  assert.deepEqual((await getDocFromServer(remote)).data().completedDates, ['2026-04-12']);
  await updateDoc(remote, { title: '오프라인 중 웹 이름 변경', time: '17:30' });
  await windows('reconnect', first.user);
  const view = (await getDocFromServer(remote)).data();
  assert.equal(view.title, '오프라인 중 웹 이름 변경');
  assert.equal(view.time, '17:30');
  assert.equal(view.note, 'web-only detail');
  assert.deepEqual(view.arbitraryWebField, { preserve: true });
  assert.deepEqual(view.completedDates.toSorted(), ['2026-04-11', '2026-04-12']);
  const after = (await getDocsFromServer(first.tasks)).docs.map(item => ({ id: item.id, ...item.data() }));
  assert.equal(after.length, 3);
  const recovered = after.find(item => item.title === '오프라인에서 작성한 이전 할 일');
  assert.ok(recovered && recovered.categoryId !== category.id && recovered.id === 'fixture-legacy-todo');
  assert.deepEqual(recovered.completedDates, ['2026-04-10']);
  assert.equal((await getDocFromServer(category)).data().label, 'Existing web category');
  assert.equal((await getDocsFromServer(first.categories)).size, 2);
  assert.equal((await getDocFromServer(doc(first.db, 'users', first.user.uid, 'todoWidgetSync', 'previous-web-client'))).data().sequence, 8);
  await windows('verify', first.user);
  await windows('other', other.user);
  await windows('refresh', other.user);
  assert.deepEqual((await getDocsFromServer(other.tasks)).docs.map(item => item.data().title).sort(),
    ['별도 계정의 할 일', '저장 중 새로고침', '새로고침도 실패', '저장 중 편집', '저장 중 추가한 할 일'].sort());
  const damagedReceipts = collection(damaged.db, 'users', damaged.user.uid, 'todoWidgetSync');
  const originalReceipt = doc(damagedReceipts, 'previous-web-client');
  const oldReceipt = { sequence: 3, result: 'conflict', source: 'previous web receipt', updatedAt: 1000 };
  await setDoc(originalReceipt, oldReceipt);
  await setDoc(doc(damaged.tasks, 'already-applied-task'), task('이미 처리한 이전 할 일'));
  await windows('seed-damaged', damaged.user);
  await windows('damaged', damaged.user);
  const heldPath = join(profile, 'NativeTodo', `account-${createHash('sha256').update(damaged.user.uid).digest('hex')}.json`);
  const heldBeforeUpdate = JSON.parse(await readFile(heldPath, 'utf8'));
  assert.ok(heldBeforeUpdate.LegacyPendingHeld && heldBeforeUpdate.Pending.length === 1);
  delete heldBeforeUpdate.LegacyResumeRequested;
  delete heldBeforeUpdate.ArchivedLegacyReceipt;
  for (const row of [...heldBeforeUpdate.Pending, ...heldBeforeUpdate.Conflicts]) delete row.LegacyCopy;
  await writeFile(heldPath, JSON.stringify(heldBeforeUpdate));
  await windows('damaged-reopen', damaged.user);
  assert.equal((await getDocsFromServer(damaged.tasks)).size, 1);
  assert.deepEqual((await getDocFromServer(originalReceipt)).data(), oldReceipt);
  await windows('damaged-resume', damaged.user);
  const interrupted = JSON.parse(await readFile(heldPath, 'utf8'));
  assert.ok(interrupted.Pending.length > 0 && interrupted.ClientId !== originalReceipt.id);
  await windows('damaged-final', damaged.user);
  await windows('verify-damaged', damaged.user);
  const resumed = (await getDocsFromServer(damaged.tasks)).docs.map(item => ({ id: item.id, ...item.data() }));
  assert.deepEqual(resumed.map(item => item.title).sort(), ['보류 중에도 이 PC에 저장', '오프라인에서 작성한 이전 할 일', '이미 처리한 이전 할 일', '재개 직후 편집'].sort());
  const [restoredCategory] = (await getDocsFromServer(damaged.categories)).docs;
  const restoredTask = resumed.find(item => item.title === '오프라인에서 작성한 이전 할 일');
  assert.notEqual(restoredCategory.id, 'fixture-legacy-category');
  assert.notEqual(restoredTask.id, 'fixture-legacy-todo');
  assert.equal(restoredTask.categoryId, restoredCategory.id);
  assert.equal(restoredCategory.data().label, '이전 오프라인 분류');
  assert.equal(restoredCategory.data().color, '#a78bfa');
  assert.deepEqual(restoredTask.completedDates, ['2026-04-10']);
  const receiptList = (await getDocsFromServer(damagedReceipts)).docs;
  assert.equal(receiptList.length, 2);
  assert.deepEqual(receiptList.find(item => item.id === originalReceipt.id).data(), oldReceipt);
  assert.ok(receiptList.find(item => item.id === interrupted.ClientId).data().sequence > 5);

  const watched = doc(first.tasks, 'watch-web');
  await setDoc(watched, task('웹에서 수정하기 전', { updatedAt: 1000 }));
  await windows('watch', first.user, async stage => {
    await stage('watch-ready');
    await updateDoc(watched, { title: '웹에서 수정한 할 일', updatedAt: 1000 });
    await stage('watch-updated');
    await deleteDoc(watched);
    await stage('watch-offline');
    await setDoc(doc(first.tasks, 'watch-reconnected'), task('다시 연결한 다음 웹 할 일'));
    await writeFile(join(profile, 'todo-watch-restore'), 'ready');
    await stage('watch-closed');
    await setDoc(doc(first.tasks, 'watch-after-close'), task('닫힌 다음 웹 할 일'));
    await writeFile(join(profile, 'todo-watch-after-close'), 'ready');
  });
  assert.equal((await getDocsFromServer(first.tasks)).docs.filter(item => item.data().title === '마지막 창을 닫기 전에 쓴 할 일').length, 1);
  await windows('generation', first.user, async stage => {
    await stage('generation-replaced');
    await setDoc(doc(first.tasks, 'new-generation-todo'), task('새 로그인에서 보이는 할 일'));
  });
  await windows('auth', first.user);
  assert.equal((await getDocsFromServer(first.tasks)).docs.filter(item => item.data().title === 'Token refresh after lost acknowledgement').length, 1);
  passed = true;
  console.log('PASS Firebase Auth/Firestore web SDK ↔ native Todo, preserving updates, receipt order, and account data boundaries.');
} finally {
  for (const { app, db } of clients) { await terminate(db); await deleteApp(app); }
  if (passed) await rm(profile, { recursive: true, force: true, maxRetries: 20, retryDelay: 100 });
  else console.error('Synthetic fixture retained for diagnosis at', profile);
}
