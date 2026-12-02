import assert from 'node:assert/strict';
import { spawn } from 'node:child_process';
import { access, mkdtemp, rm, writeFile } from 'node:fs/promises';
import { tmpdir } from 'node:os';
import { basename, join, resolve } from 'node:path';
import { setTimeout as delay } from 'node:timers/promises';
import { deleteApp, initializeApp } from 'firebase/app';
import { connectAuthEmulator, createUserWithEmailAndPassword, getAuth } from 'firebase/auth';
import { collection, connectFirestoreEmulator, deleteDoc, doc, getDocFromServer, getDocsFromServer, getFirestore,
  serverTimestamp, setDoc, terminate, writeBatch } from 'firebase/firestore';

const [dotnet, dll, authPort, firestorePort] = process.argv.slice(2);
assert(dotnet && dll && [authPort, firestorePort].every(port => /^\d{1,5}$/.test(port) && Number(port) > 0 && Number(port) <= 65535),
  'Usage: node Verify-BucketEmulator.mjs <dotnet> <WidgetChecks.dll> <auth-port> <firestore-port>');
const project = 'demo-propig-bucket';
const profile = await mkdtemp(join(tmpdir(), 'propig-bucket-check-'));
await writeFile(join(profile, '.bucket-fixture'), basename(profile));
const clients = [];

async function account(label) {
  const app = initializeApp({ projectId: project, apiKey: 'synthetic-bucket-fixture' }, label);
  const auth = getAuth(app);
  connectAuthEmulator(auth, `http://127.0.0.1:${authPort}`, { disableWarnings: true });
  const db = getFirestore(app, 'pppp');
  connectFirestoreEmulator(db, '127.0.0.1', Number(firestorePort));
  clients.push({ app, db });
  const { user } = await createUserWithEmailAndPassword(auth, `${label}-${Date.now()}@example.test`, 'synthetic-fixture-only');
  return { user, db, items: collection(db, 'users', user.uid, 'bucketListItems'),
    categories: collection(db, 'users', user.uid, 'bucketListCategories') };
}

async function windows(phase, user, interact, sender = user) {
  await writeFile(join(profile, 'bucket-fixture.json'), JSON.stringify({
    Uid: user.uid, Origin: `http://127.0.0.1:${firestorePort}`, Token: await sender.getIdToken(),
  }));
  const child = spawn(dotnet, [resolve(dll), '--widget-bucket-on-desktop', phase, profile], { stdio: 'inherit', windowsHide: true });
  const exited = new Promise((resolve, reject) => { child.once('error', reject); child.once('exit', resolve); });
  async function stage(name) {
    for (let attempt = 0; attempt < 300 && child.exitCode === null; attempt++) {
      try { await access(join(profile, `bucket-${name}`)); return; }
      catch (error) { if (error.code !== 'ENOENT') throw error; }
      await delay(100);
    }
    throw new Error(`Windows did not complete ${name}`);
  }
  try {
    if (interact) await interact(stage);
    assert.equal(await exited, 0, `Windows bucket fixture failed in ${phase}`);
  } finally {
    if (child.exitCode === null) await exited;
  }
}

function item(title, fields = {}) {
  return { title, note: '웹의 메모 필드', category: 'web-category', status: 'progress', priority: 'high',
    targetDate: '2027-08-01', createdAt: serverTimestamp(), updatedAt: serverTimestamp(), ...fields };
}

try {
  const first = await account('first');
  const other = await account('other');
  const goal = doc(first.items, 'web-item');
  const category = doc(first.categories, 'web-category');
  const final = doc(first.items, 'after-reconnect');
  const untitled = doc(first.items, 'legacy-untitled');
  const originalFields = { previousClient: true, text: '웹에서만 사용하는 필드' };
  await setDoc(category, { label: '웹 분류', color: '#0891b2', createdAt: serverTimestamp(), updatedAt: serverTimestamp() });
  await setDoc(goal, item('처음 웹 목표', { extraWebField: originalFields }));
  await setDoc(untitled, item('  ', { status: 'planned' }));
  await setDoc(doc(other.items, 'other-item'), item('두 번째 계정 목표', { createdAt: '2024-02-29T12:00:00Z' }));
  await assert.rejects(getDocFromServer(doc(other.db, goal.path)), { code: 'permission-denied' });
  await windows('cloud', first.user, async stage => {
    await stage('ready');
    const batch = writeBatch(first.db);
    batch.update(goal, { title: '수정된 웹 목표', status: 'done', completedAt: serverTimestamp(), updatedAt: serverTimestamp() });
    batch.update(category, { label: '바뀐 웹 분류', updatedAt: serverTimestamp() });
    await batch.commit();
    await stage('disconnected');
    assert.deepEqual((await getDocFromServer(goal)).data().extraWebField, originalFields);
    await deleteDoc(goal);
    await deleteDoc(untitled);
    await setDoc(final, item('웹 재연결 목표', { extraWebField: originalFields, status: 'planned' }));
    await writeFile(join(profile, 'bucket-continue'), 'ready');
  });
  await windows('offline', first.user);
  await windows('other', other.user);
  await windows('denied', first.user, null, other.user);
  assert.deepEqual((await getDocsFromServer(first.items)).docs.map(doc => doc.id), ['after-reconnect']);
  assert.deepEqual((await getDocFromServer(final)).data().extraWebField, originalFields);
  assert.equal((await getDocFromServer(category)).data().label, '바뀐 웹 분류');
  assert.equal((await getDocFromServer(final)).data().status, 'planned');
  console.log('PASS web SDK verifies the same account documents, fields and IDs after the read-only Windows views.');
} finally {
  await Promise.all(clients.map(async ({ app, db }) => { await terminate(db); await deleteApp(app); }));
  await rm(profile, { recursive: true, force: true, maxRetries: 8 });
}
