// Uses the same Firebase client SDK and stickyNotes document path as the web app.
import assert from 'node:assert/strict';
import { spawn, spawnSync } from 'node:child_process';
import { access, mkdtemp, rm, writeFile } from 'node:fs/promises';
import { tmpdir } from 'node:os';
import { join, resolve } from 'node:path';
import { setTimeout as delay } from 'node:timers/promises';
import { deleteApp, initializeApp } from 'firebase/app';
import { connectAuthEmulator, createUserWithEmailAndPassword, getAuth } from 'firebase/auth';
import {
  collection, connectFirestoreEmulator, deleteDoc, doc, getDocFromServer, getDocsFromServer,
  getFirestore, serverTimestamp, setDoc, terminate, updateDoc, writeBatch,
} from 'firebase/firestore';

const [dotnet, dll, project, authPort, firestorePort] = process.argv.slice(2);
assert(dotnet && dll && /^demo-[a-z0-9-]+$/.test(project) &&
  [authPort, firestorePort].every(port => /^\d{1,5}$/.test(port) && Number(port) > 0 && Number(port) <= 65535),
'Usage: node Verify-AccountMemoEmulator.mjs <dotnet> <WidgetChecks.dll> <demo-project> <auth-port> <firestore-port>');

const profile = await mkdtemp(join(tmpdir(), 'propig-account-memo-check-'));
const applications = [];

async function connect(label) {
  const app = initializeApp({ projectId: project, apiKey: 'isolated-memo-fixture' }, label);
  const auth = getAuth(app);
  connectAuthEmulator(auth, 'http://127.0.0.1:' + authPort, { disableWarnings: true });
  const db = getFirestore(app, 'pppp');
  connectFirestoreEmulator(db, '127.0.0.1', Number(firestorePort));
  applications.push({ app, db });
  const { user } = await createUserWithEmailAndPassword(auth, `${label}-${Date.now()}@example.test`, 'synthetic-fixture-only');
  return { db, user, notes: collection(db, 'users', user.uid, 'stickyNotes') };
}

async function windowsArguments(phase, user) {
  await writeFile(join(profile, 'memo-fixture.json'), JSON.stringify({
    Uid: user.uid, Origin: 'http://127.0.0.1:' + firestorePort, Project: project, Token: await user.getIdToken(),
  }));
  return [resolve(dll), '--widget-account-memo-emulator', phase, profile];
}

async function windows(phase, user) {
  const result = spawnSync(dotnet, await windowsArguments(phase, user), {
    stdio: 'inherit', windowsHide: true, timeout: 65_000,
  });
  if (result.error) throw result.error;
  assert.equal(result.status, 0, 'Windows failed phase ' + phase);
}

async function runWatch(phase, owner, exercise) {
  const child = spawn(dotnet, await windowsArguments(phase, owner.user), { stdio: 'inherit', windowsHide: true });
  const exited = new Promise((resolveExit, reject) => {
    child.once('error', reject);
    child.once('exit', resolveExit);
  });
  async function stage(name, seconds = 12) {
    const deadline = Date.now() + seconds * 1000;
    while (Date.now() < deadline && child.exitCode === null) {
      try { await access(join(profile, name)); return; }
      catch (error) { if (error.code !== 'ENOENT') throw error; }
      await delay(100);
    }
    throw new Error('Windows did not complete ' + name);
  }
  try {
    await exercise(stage);
    assert.equal(await exited, 0, 'Windows failed phase ' + phase);
  } finally {
    if (child.exitCode === null) await exited;
  }
}

async function watchWebEdits(owner) {
  const watched = doc(owner.notes, 'watched-web-note');
  const proof = doc(owner.notes, 'watch-revert-proof');
  await setDoc(watched, { content: 'Before web edit', updatedAt: 1000 });
  await runWatch('watch-web', owner, async stage => {
    await stage('watch-ready');
    const update = writeBatch(owner.db);
    update.update(watched, { content: 'Changed from web', updatedAt: 1000 });
    update.set(proof, { content: 'Delivered with the protected edit', updatedAt: serverTimestamp() });
    await update.commit();
    await stage('watch-updated');
    const remove = writeBatch(owner.db);
    remove.delete(watched);
    remove.delete(proof);
    await remove.commit();
    await stage('watch-disconnected', 48);
    await setDoc(doc(owner.notes, 'while-watch-offline'), { content: 'Saved while watch was offline', updatedAt: serverTimestamp() });
    await stage('watch-closed', 24);
    await setDoc(doc(owner.notes, 'after-last-close'), { content: 'Saved after last close', updatedAt: serverTimestamp() });
  });
  assert.equal((await getDocFromServer(doc(owner.notes, 'web-note_2026'))).data().content, 'Writes survive the last view');
}

try {
  const first = await connect('first');
  const other = await connect('other');
  const memo = doc(first.notes, 'web-note_2026');
  const checklist = doc(first.notes, 'web-checklist');
  const extra = { tags: ['web-tag'], color: 'sky', priority: 'high', x: 19, isPinned: true,
    isArchived: false, otherWebField: { preserved: 'this is fixture data' }, NeedsReview: 'a web extension field',
    UpdatedAt: 'a web extension field with the same spelling as the local journal property' };
  await setDoc(memo, { ...extra, content: 'Web created memo', createdAt: serverTimestamp(), updatedAt: serverTimestamp() });
  await setDoc(checklist, { content: 'Web checklist', memoType: 'checklist',
    checklistItems: [{ id: 'item', text: 'one', isChecked: true, comments: [] }],
    updatedAt: serverTimestamp() });
  await setDoc(doc(other.notes, 'other-account-only'), { content: 'Second account' });
  const denied = doc(other.db, 'users', first.user.uid, 'stickyNotes', memo.id);
  await assert.rejects(getDocFromServer(denied), { code: 'permission-denied' });
  await assert.rejects(setDoc(denied, { content: 'denied' }), { code: 'permission-denied' });

  await windows('online', first.user);
  let remote = (await getDocFromServer(memo)).data();
  for (const [key, value] of Object.entries(extra)) assert.deepEqual(remote[key], value);
  assert.equal(remote.content, 'Windows edit after lost receipt');
  assert.equal((await getDocsFromServer(first.notes)).size, 2);

  await windows('offline', first.user);
  assert.equal((await getDocFromServer(memo)).data().content, 'Windows edit after lost receipt');
  assert.equal((await getDocsFromServer(first.notes)).size, 2);
  await updateDoc(memo, { content: 'Web changed while Windows was offline', updatedAt: serverTimestamp() });

  const proof = doc(first.notes, 'conflict-watch-proof');
  await runWatch('reconnect', first, async stage => {
    await stage('conflict-protected', 30);
    const change = writeBatch(first.db);
    change.update(memo, { content: 'Web changed again while the conflict was open', updatedAt: serverTimestamp() });
    change.set(proof, { content: 'Received alongside protected change', updatedAt: serverTimestamp() });
    await change.commit();
  });
  await deleteDoc(proof);
  const notes = (await getDocsFromServer(first.notes)).docs.map(snapshot => ({ id: snapshot.id, ...snapshot.data() }));
  assert.equal(notes.length, 4);
  remote = notes.find(note => note.id === memo.id);
  assert.equal(remote.content, 'Web changed again while the conflict was open');
  for (const [key, value] of Object.entries(extra)) assert.deepEqual(remote[key], value);
  assert.deepEqual(notes.find(note => note.id === checklist.id).checklistItems, [{ id: 'item', text: 'one', isChecked: true, comments: [] }]);
  assert.equal(notes.find(note => note.id === 'offline-native-note').content, 'Offline created memo');
  const recovery = notes.filter(note => note.content === 'Offline changed existing memo');
  assert.equal(recovery.length, 1);
  assert.notEqual(recovery[0].id, memo.id);
  await windows('other-account', other.user);
  assert.equal((await getDocFromServer(doc(other.notes, 'other-account-only'))).data().content, 'Second account');
  await watchWebEdits(first);
  await runWatch('watch-generation', first, async stage => {
    await stage('watch-generation-replaced');
    await setDoc(doc(first.notes, 'new-generation-doc'), { content: 'Only for the new connection', updatedAt: serverTimestamp() });
  });
  console.log('PASS Firebase web SDK round trip across fresh WPF processes, field isolation, permissions and conflict copy.');
} finally {
  for (const { app, db } of applications) {
    await terminate(db);
    await deleteApp(app);
  }
  await rm(profile, { recursive: true, force: true, maxRetries: 20, retryDelay: 100 });
}
