// Uses the same Firebase client SDK and stickyNotes document path as the web app.
import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import { mkdtemp, rm, writeFile } from 'node:fs/promises';
import { tmpdir } from 'node:os';
import { join, resolve } from 'node:path';
import { deleteApp, initializeApp } from 'firebase/app';
import { connectAuthEmulator, createUserWithEmailAndPassword, getAuth } from 'firebase/auth';
import {
  collection, connectFirestoreEmulator, doc, getDocFromServer, getDocsFromServer,
  getFirestore, serverTimestamp, setDoc, terminate, updateDoc,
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

async function windows(phase, user) {
  await writeFile(join(profile, 'memo-fixture.json'), JSON.stringify({
    Uid: user.uid, Origin: 'http://127.0.0.1:' + firestorePort, Project: project, Token: await user.getIdToken(),
  }));
  const result = spawnSync(dotnet, [resolve(dll), '--widget-account-memo-emulator', phase, profile], {
    stdio: 'inherit', windowsHide: true, timeout: 65_000,
  });
  if (result.error) throw result.error;
  assert.equal(result.status, 0, 'Windows failed phase ' + phase);
}

try {
  const first = await connect('first');
  const other = await connect('other');
  const memo = doc(first.notes, 'web-note_2026');
  const checklist = doc(first.notes, 'web-checklist');
  const extra = { tags: ['web-tag'], color: 'sky', priority: 'high', x: 19, isPinned: true,
    isArchived: false, otherWebField: { preserved: 'this is fixture data' } };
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

  await windows('reconnect', first.user);
  const notes = (await getDocsFromServer(first.notes)).docs.map(snapshot => ({ id: snapshot.id, ...snapshot.data() }));
  assert.equal(notes.length, 4);
  remote = notes.find(note => note.id === memo.id);
  assert.equal(remote.content, 'Web changed while Windows was offline');
  for (const [key, value] of Object.entries(extra)) assert.deepEqual(remote[key], value);
  assert.deepEqual(notes.find(note => note.id === checklist.id).checklistItems, [{ id: 'item', text: 'one', isChecked: true, comments: [] }]);
  assert.equal(notes.find(note => note.id === 'offline-native-note').content, 'Offline created memo');
  const recovery = notes.filter(note => note.content === 'Offline changed existing memo');
  assert.equal(recovery.length, 1);
  assert.notEqual(recovery[0].id, memo.id);
  await windows('other-account', other.user);
  console.log('PASS Firebase web SDK round trip across fresh WPF processes, field isolation, permissions and conflict copy.');
} finally {
  for (const { app, db } of applications) {
    await terminate(db);
    await deleteApp(app);
  }
  await rm(profile, { recursive: true, force: true, maxRetries: 20, retryDelay: 100 });
}
