#!/usr/bin/env node
// Every client write to 그뚠 data passes the reset fence (docs/account-deletion-device-contract.md 4.2).
// Static: next.config.ts resolves `firebase/firestore` to src/lib/geuttunFirestore.ts for Turbopack and webpack; no other
// file imports the real SDK (`@firebase/firestore`), the lite SDK or the REST API, so a new write cannot bypass it; the
// wrapper replaces every write function; its list of 그뚠 collections and user fields equals the deletion catalog.
// Behaviour: with a fake SDK, a stale page's writes to 그뚠 paths are refused (single writes, batches, transactions),
// other paths pass, and a transaction that reads a 그뚠 document also reads the reset marker and refuses a newer one.
//   node scripts/verify-geuttun-write-guard.mjs
import assert from 'node:assert/strict';
import { readdir, readFile } from 'node:fs/promises';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import ts from 'typescript';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const wrapperFile = 'src/lib/geuttunFirestore.ts';

// ---- static ---------------------------------------------------------------------------------------------------------
const config = await readFile(path.join(root, 'next.config.ts'), 'utf8');
assert.match(config, /'firebase\/firestore':\s*geuttunFirestoreModule/, 'Turbopack aliases firebase/firestore to the wrapper');
assert.match(config, /'firebase\/firestore\$':\s*geuttunFirestoreModuleAbsolute/, 'webpack aliases firebase/firestore to the wrapper');
assert.match(config, /geuttunFirestoreModule = '\.\/src\/lib\/geuttunFirestore\.ts'/, 'the alias points at the wrapper');

async function files(dir) {
  const out = [];
  for (const entry of await readdir(dir, { withFileTypes: true })) {
    const full = path.join(dir, entry.name);
    if (entry.isDirectory()) out.push(...await files(full));
    else if (/\.(ts|tsx|js|jsx|mjs)$/.test(entry.name)) out.push(full);
  }
  return out;
}
const bypass = [];
for (const file of await files(path.join(root, 'src'))) {
  const relative = path.relative(root, file).split(path.sep).join('/');
  if (relative === wrapperFile) continue;
  const text = await readFile(file, 'utf8');
  if (/from\s+['"]@firebase\/firestore['"]|import\(\s*['"]@firebase\/firestore['"]\s*\)/.test(text)) bypass.push(relative + ': imports @firebase/firestore');
  if (/['"]firebase\/firestore\/lite['"]/.test(text)) bypass.push(relative + ': imports firebase/firestore/lite');
  if (/firestore\.googleapis\.com/.test(text)) bypass.push(relative + ': calls the Firestore REST API');
}
assert.deepEqual(bypass, [], 'no client write can bypass the fence');

const wrapper = await readFile(path.join(root, wrapperFile), 'utf8');
for (const name of ['setDoc', 'updateDoc', 'addDoc', 'deleteDoc', 'writeBatch', 'runTransaction']) {
  assert.match(wrapper, new RegExp(`export const ${name} = `), `the wrapper replaces ${name}`);
}
const catalog = await readFile(path.join(root, 'functions/src/shared/accountDeletionCatalog.ts'), 'utf8');
const listOf = (text, name) => [...(new RegExp(`${name}[^=]*=\\s*(?:new Set\\()?\\[([^\\]]*)\\]`).exec(text)?.[1] ?? '').matchAll(/'([^']+)'/g)].map((m) => m[1]).sort();
const guardSource = await readFile(path.join(root, 'src/app/propig/_lib/geuttunWriteGuard.ts'), 'utf8');
assert.deepEqual(listOf(guardSource, 'GEUTTUN_COLLECTIONS'), listOf(catalog, 'GEUTTUN_USER_COLLECTIONS'), 'the fence knows every 그뚠 collection');
assert.deepEqual(listOf(guardSource, 'GEUTTUN_USER_FIELDS'), listOf(catalog, 'GEUTTUN_USER_ROOT_FIELDS'), 'the fence knows every 그뚠 user field');
console.log('PASS static: firebase/firestore is the fenced wrapper in both bundlers, nothing imports the real SDK, the lite SDK or the REST API, and the 그뚠 lists match the catalog');

// ---- behaviour --------------------------------------------------------------------------------------------------------
async function load(file, modules) {
  const { outputText } = ts.transpileModule(await readFile(path.join(root, file), 'utf8'),
    { compilerOptions: { module: ts.ModuleKind.CommonJS, target: ts.ScriptTarget.ES2022 } });
  const exports = {};
  new Function('require', 'exports', outputText)((name) => {
    if (name in modules) return modules[name];
    throw new Error('Unexpected import ' + name);
  }, exports);
  return exports;
}
class MemoryStorage {
  map = new Map();
  getItem(key) { return this.map.get(key) ?? null; }
  setItem(key, value) { this.map.set(key, String(value)); }
}
globalThis.localStorage = new MemoryStorage();
const guard = await load('src/app/propig/_lib/geuttunWriteGuard.ts', {});
const sent = [];
// What reached the SDK, with the arguments: the generation stamp (geuttunGen, geuttunGenAt) is read from these.
const records = [];
const markers = new Map();
const SERVER_TIME = { serverTimestamp: true };
class FieldPath { constructor(...segments) { this.segments = segments; } }
const ref = (pathText, converter = null) => ({
  path: pathText, firestore: 'db', converter, withConverter: (next) => ref(pathText, next),
});
const record = (op, target, args) => { records.push({ op, path: target.path, converter: target.converter ?? null, args }); };
const fake = {
  FieldPath,
  serverTimestamp: () => SERVER_TIME,
  setDoc: async (target, ...args) => { sent.push('set ' + target.path); record('set', target, args); },
  updateDoc: async (target, ...args) => { sent.push('update ' + target.path); record('update', target, args); },
  addDoc: async (target, ...args) => { sent.push('add ' + target.path); record('add', target, args); },
  deleteDoc: async (target, ...args) => { sent.push('delete ' + target.path); record('delete', target, args); },
  doc: (_db, ...parts) => ref(parts.join('/')),
  writeBatch: () => {
    const batch = {
      set(target, ...args) { sent.push('batch set ' + target.path); record('set', target, args); return batch; },
      update(target, ...args) { sent.push('batch update ' + target.path); record('update', target, args); return batch; },
      delete(target, ...args) { sent.push('batch delete ' + target.path); record('delete', target, args); return batch; },
      commit: async () => {},
    };
    return batch;
  },
  runTransaction: async (_db, update) => {
    const transaction = {
      get: async (target) => {
        sent.push('read ' + target.path);
        const resetAt = markers.get(target.path);
        return { data: () => (resetAt ? { resetAt: { toMillis: () => resetAt } } : undefined) };
      },
      set(target, ...args) { sent.push('tx set ' + target.path); record('set', target, args); return transaction; },
      update(target, ...args) { sent.push('tx update ' + target.path); record('update', target, args); return transaction; },
      delete(target, ...args) { sent.push('tx delete ' + target.path); record('delete', target, args); return transaction; },
    };
    return update(transaction);
  },
};
let wrapped = await load(wrapperFile, { '@firebase/firestore': fake, '@/app/propig/_lib/geuttunWriteGuard': guard });
const uid = 'syntheticUidW0123456789abcd';
const seenKey = `geuttun-reset-seen:v1:${encodeURIComponent(uid)}`;
const memo = ref(`users/${uid}/stickyNotes/n1`);
const R1 = 1_800_000_000_000;

// Fresh page: everything passes; the transaction also read the marker.
guard.enablePageFence();
guard.pinPage(uid);
await wrapped.setDoc(memo, { content: 'a' });
await wrapped.runTransaction('db', async (tx) => { await tx.get(memo); tx.set(memo, { content: 'b' }); });
assert.deepEqual(sent, [`set users/${uid}/stickyNotes/n1`, `read users/${uid}/stickyNotes/n1`, `read users/${uid}/accountState/geuttunReset`, `tx set users/${uid}/stickyNotes/n1`]);

// A reset on another device, seen only by the server marker in the transaction: refused there, then known.
sent.length = 0;
markers.set(`users/${uid}/accountState/geuttunReset`, R1);
await assert.rejects(wrapped.runTransaction('db', async (tx) => { await tx.get(memo); tx.set(memo, { content: 'c' }); }),
  (error) => error.name === 'GeuttunResetPending');
assert.ok(!sent.some((line) => line.startsWith('tx set')), 'the transaction wrote nothing');

// Now the page knows: single writes, batches and transactions to 그뚠 paths are refused before reaching the SDK.
sent.length = 0;
await assert.rejects(wrapped.setDoc(memo, { content: 'd' }), (error) => error.name === 'GeuttunResetPending');
await assert.rejects(wrapped.updateDoc(memo, { content: 'd' }), (error) => error.name === 'GeuttunResetPending');
await assert.rejects(wrapped.addDoc(ref(`users/${uid}/todoListTasks`), { title: 'x' }), (error) => error.name === 'GeuttunResetPending');
await assert.rejects(wrapped.deleteDoc(ref(`users/${uid}/propigCalculator/workspace`)), (error) => error.name === 'GeuttunResetPending');
assert.throws(() => wrapped.writeBatch('db').set(memo, {}), (error) => error.name === 'GeuttunResetPending');
await assert.rejects(wrapped.setDoc(ref(`users/${uid}`), { stickyNotesTagColors: {} }, { merge: true }), (error) => error.name === 'GeuttunResetPending');
await assert.rejects(wrapped.setDoc(ref(`users/${uid}`), { memoCategoryNames: {} }, { merge: true }), (error) => error.name === 'GeuttunResetPending');
assert.deepEqual(sent, [], 'nothing reached the SDK');

// Other products, the user document's other fields and other accounts still pass.
await wrapped.setDoc(ref(`users/${uid}`), { displayName: 'x' }, { merge: true });
await wrapped.setDoc(ref(`users/${uid}/storyboards/s1`), { title: 'x' });
await wrapped.setDoc(ref(`users/otherUid/stickyNotes/n1`), { content: 'x' });
await wrapped.setDoc(ref('bookmarks/b1'), { url: 'x' });
assert.equal(sent.length, 4, 'non-그뚠 writes are untouched');

// Another tab applied the reset (localStorage): the same refusal; a reloaded page (new pin) writes again.
const other = 'syntheticUidX0123456789abcd';
guard.pinPage(other);
globalThis.localStorage.setItem(`geuttun-reset-seen:v1:${encodeURIComponent(other)}`, String(R1));
await assert.rejects(wrapped.setDoc(ref(`users/${other}/habitTracker/workspace`), {}), (error) => error.name === 'GeuttunResetPending');
guard.resetPageFenceForTests();
guard.enablePageFence();
globalThis.localStorage.setItem(seenKey, String(R1));
guard.pinPage(uid);
sent.length = 0;
await wrapped.setDoc(memo, { content: 'after reload' });
assert.deepEqual(sent, [`set users/${uid}/stickyNotes/n1`]);
// With the fence off (Windows desktop documents) the wrapper passes everything; their journals pin each edit.
guard.resetPageFenceForTests();
markers.set(`users/${uid}/accountState/geuttunReset`, R1 + 1);
await wrapped.setDoc(memo, { content: 'desktop' });
console.log('PASS behaviour: a stale page cannot write 그뚠 data (single writes, batches, transactions, the user document\'s 그뚠 field); the transaction reads the server marker and refuses a newer reset; other paths and a reloaded page write normally');

// ---- reset generation on every write the server checks (contract 4.2 '서버의 세대 확인') ------------------------------
// Static: the collections the wrapper stamps are exactly the ones whose creates and updates firestore.rules checks with
// geuttunGenCurrent, and every Android widget write to them carries the fields.
const rules = (await readFile(path.join(root, 'firestore.rules'), 'utf8')).replace(/\r/g, '');
const rulesCollections = [...(/function geuttunUserCollections\(\)\s*\{\s*return \[([^\]]*)\]/.exec(rules)?.[1] ?? '').matchAll(/'([^']+)'/g)]
  .map((m) => m[1]);
const blockOf = (name) => {
  const start = rules.indexOf(`match /${name}/{`);
  assert.ok(start > 0, `rules have a ${name} block`);
  return rules.slice(start, rules.indexOf('\n      }\n', start) + 1 || undefined);
};
const checkedBlocks = ['geuttunSettings', 'geuttunPresets'];
for (const name of checkedBlocks) {
  const block = blockOf(name).replace(/\r/g, '');
  const writes = block.split(/\n\s*allow /).filter((rule) => /^(create|update)/.test(rule));
  assert.ok(writes.length > 0 && writes.every((rule) => rule.includes('geuttunGenCurrent(userId, request.resource.data)')),
    `every create and update of ${name} checks the generation`);
}
assert.match(rules.replace(/\r/g, ''), /allow create, update: if \(isOwner\(userId\) \|\| isAdmin\(\)\) &&[\s\S]*?collectionId in geuttunUserCollections\(\) && geuttunWritable\(userId\) &&\s*geuttunGenCurrent\(userId, request\.resource\.data\)/,
  'the 그뚠 collections of the wildcard rule check the generation on create and update');
assert.deepEqual(listOf(guardSource, 'GEUTTUN_GENERATION_COLLECTIONS'), [...rulesCollections, ...checkedBlocks].sort(),
  'the wrapper stamps exactly the collections the rules check');
const rulesUserFields = [...(/function geuttunUserFields\(\)\s*\{\s*return \[([^\]]*)\]/.exec(rules)?.[1] ?? '').matchAll(/'([^']+)'/g)]
  .map((m) => m[1]).sort();
assert.deepEqual(rulesUserFields, listOf(catalog, 'GEUTTUN_USER_ROOT_FIELDS'),
  'the rules know every 그뚠 user field (the generation fields included)');

const android = await readFile(path.join(root, 'android/app/src/main/java/com/propig/app/widget/FirestoreWidgetSource.kt'), 'utf8');
const androidWrites = [];
for (const match of android.matchAll(/transaction\.(set|update)\(/g)) {
  let depth = 0;
  let end = match.index + match[0].length - 1;
  for (; end < android.length; end++) {
    if (android[end] === '(') depth++;
    else if (android[end] === ')' && --depth === 0) break;
  }
  androidWrites.push(android.slice(match.index, end + 1));
}
assert.ok(androidWrites.length >= 5, 'the Android widget writes were found: ' + androidWrites.length);
const unstamped = androidWrites.filter((write) => !/stamp\(pinned\)|GEN, generation\(pinned\), GEN_AT|FieldPath\.of\(GEN\), generation\(pinned\), FieldPath\.of\(GEN_AT\)/.test(write));
assert.deepEqual(unstamped, [], 'every Android widget write carries geuttunGen and geuttunGenAt');
assert.match(android, /const val GEN = "geuttunGen"/);
assert.match(android, /const val GEN_AT = "geuttunGenAt"/);
console.log(`PASS static generation: the wrapper stamps the ${rulesCollections.length + checkedBlocks.length} collections whose creates and updates the rules check, and all ${androidWrites.length} Android widget writes carry the fields`);

// Behaviour: every create and update the server checks carries the generation and this write's server time, whatever
// API wrote it; the generation is the page's (fence on) or the browser's (fence off); nothing else is stamped.
const genUid = 'syntheticUidG0123456789abcd';
const gen = (data) => [data?.geuttunGen, data?.geuttunGenAt === SERVER_TIME];
const lastArgs = () => records.at(-1).args;
async function stampedWrites(expected) {
  const missing = [];
  const expect = (label, data) => {
    const [value, time] = gen(data);
    if (value !== expected || !time) missing.push(`${label}: ${JSON.stringify({ geuttunGen: value, geuttunGenAt: time })}`);
  };
  records.length = 0;
  const memoRef = ref(`users/${genUid}/stickyNotes/n1`);
  await wrapped.setDoc(memoRef, { content: 'a' });
  expect('setDoc', lastArgs()[0]);
  await wrapped.setDoc(ref(`users/${genUid}/propigCalculator/workspace`), { value: 1 }, { merge: true });
  expect('setDoc merge', lastArgs()[0]);
  await wrapped.setDoc(ref(`users/${genUid}/propigStore/dashboard`), { order: [] }, { mergeFields: ['order'] });
  expect('setDoc mergeFields', lastArgs()[0]);
  const fields = lastArgs()[1].mergeFields;
  if (!fields.includes('geuttunGen') || !fields.includes('geuttunGenAt')) missing.push('setDoc mergeFields: names not merged ' + JSON.stringify(fields));
  await wrapped.updateDoc(memoRef, { content: 'b' });
  expect('updateDoc', lastArgs()[0]);
  await wrapped.updateDoc(ref(`users/${genUid}/habitTracker/workspace`), new FieldPath('records', 'd', 'h'), true, 'updatedAt', SERVER_TIME);
  const list = lastArgs();
  const at = list.indexOf('geuttunGen');
  if (at < 0 || list[at + 1] !== expected || list[list.indexOf('geuttunGenAt') + 1] !== SERVER_TIME) missing.push('updateDoc field list: ' + JSON.stringify(list.filter((v) => typeof v !== 'object')));
  await wrapped.addDoc(ref(`users/${genUid}/todoListTasks`), { title: 'x' });
  expect('addDoc', lastArgs()[0]);
  const converter = { toFirestore: (task) => ({ title: task.title }) };
  await wrapped.setDoc(ref(`users/${genUid}/todoListTasks/t1`, converter), { title: 'y', local: true });
  expect('setDoc with a converter', lastArgs()[0]);
  if (records.at(-1).converter !== null || 'local' in lastArgs()[0]) missing.push('setDoc with a converter: not converted before stamping');
  await wrapped.addDoc(ref(`users/${genUid}/todoListCategories`, converter), { title: 'z' });
  expect('addDoc with a converter', lastArgs()[0]);
  const batch = wrapped.writeBatch('db');
  batch.set(ref(`users/${genUid}/bucketListItems/b1`), { title: 'b' }).update(ref(`users/${genUid}/bucketListCategories/c1`), { name: 'c' });
  expect('batch.set', records.at(-2).args[0]);
  expect('batch.update', lastArgs()[0]);
  await wrapped.runTransaction('db', async (tx) => {
    await tx.get(memoRef);
    tx.set(ref(`users/${genUid}/geuttunPresets/p1`), { name: 'p' });
    tx.set(ref(`users/${genUid}/geuttunPresets/p1/widgets/0`), { type: 'clock' });
    tx.update(ref(`users/${genUid}/todoWidgetSync/cursor`), 'sequence', 2);
  });
  expect('transaction.set', records.at(-3).args[0]);
  expect('transaction.set (preset widget)', records.at(-2).args[0]);
  const txList = lastArgs();
  if (txList[txList.indexOf('geuttunGen') + 1] !== expected) missing.push('transaction.update field list');
  await wrapped.setDoc(ref(`users/${genUid}/geuttunSettings/theme`), { theme: 'paper' });
  expect('theme', lastArgs()[0]);
  for (const collection of ['pcWidgetSettings', 'pcWidgetDevices', 'geuttunWidgetReceipts']) {
    await wrapped.setDoc(ref(`users/${genUid}/${collection}/x`), { a: 1 });
    expect(collection, lastArgs()[0]);
  }
  await wrapped.setDoc(ref(`users/${genUid}`), { stickyNotesTagColors: { work: 'sun' } }, { merge: true });
  expect('the user document\'s tag colours', lastArgs()[0]);
  await wrapped.setDoc(ref(`users/${genUid}`), { memoCategoryNames: { sky: '업무' } }, { merge: true });
  expect('the user document\'s memo category names', lastArgs()[0]);
  return missing;
}
guard.resetPageFenceForTests();
globalThis.localStorage = new MemoryStorage();
guard.enablePageFence();
guard.pinPage(genUid);
assert.deepEqual(await stampedWrites(0), [], 'before any reset every checked write carries generation 0');
// Not stamped: the profile, devices, push tokens, notifications, other products; deletes carry no data.
records.length = 0;
await wrapped.setDoc(ref(`users/${genUid}`), { displayName: 'x' }, { merge: true });
await wrapped.updateDoc(ref(`users/${genUid}/devices/d1`), { displayName: 'x' });
await wrapped.setDoc(ref(`users/${genUid}/pushTargets/d1`), { token: 'x' });
await wrapped.updateDoc(ref(`users/${genUid}/memoNotifications/m1`), { readAt: SERVER_TIME });
await wrapped.setDoc(ref(`users/${genUid}/storyboards/s1`), { title: 'x' });
await wrapped.deleteDoc(ref(`users/${genUid}/stickyNotes/n1`));
assert.deepEqual(records.filter((one) => JSON.stringify(one.args).includes('geuttunGen')).map((one) => one.path), [],
  'writes the server does not check are sent as they were');
// A reloaded page after reset R1 stamps R1; with the fence off (Windows desktop documents) the browser's applied reset.
guard.resetPageFenceForTests();
globalThis.localStorage.setItem(`geuttun-reset-seen:v1:${encodeURIComponent(genUid)}`, String(R1));
guard.enablePageFence();
guard.pinPage(genUid);
assert.deepEqual(await stampedWrites(R1), [], 'a page loaded after reset R1 stamps R1');
guard.resetPageFenceForTests();
globalThis.localStorage.setItem(`geuttun-reset-seen:v1:${encodeURIComponent(genUid)}`, String(R1 + 5));
assert.deepEqual(await stampedWrites(R1 + 5), [], 'with the fence off the browser\'s applied reset is stamped');
// A missing field is caught: the same check against a wrapper that does not stamp reports every write.
const unstampedWrapper = await load(wrapperFile, { '@firebase/firestore': fake, '@/app/propig/_lib/geuttunWriteGuard': { ...guard, generationOwner: () => null } });
const saved = wrapped;
wrapped = unstampedWrapper;
const caught = await stampedWrites(R1 + 5);
wrapped = saved;
assert.ok(caught.length >= 15, 'a wrapper that drops the fields fails this check: ' + caught.length);
console.log(`PASS behaviour generation: setDoc (merge, mergeFields, converter), updateDoc (object, field list), addDoc, batches, transactions, the theme, presets, the tag colours and memo category names carry geuttunGen + geuttunGenAt; profile, devices, push tokens, notifications and deletes do not; an unstamped wrapper is caught (${caught.length} writes)`);

// A device removal (src/lib/geuttunDevices.ts removeDevice) deletes fixed IDs, and a delete carries no reset generation.
// It must never wait in the SDK's offline queue (offline before the reads, or the connection lost after them: a
// transaction runs only online, a batch would be queued and sent later), and on the server it deletes only the
// registration it read (a device that registered again meanwhile, e.g. after a 그뚠 reset, stays).
{
  const deviceWrites = [];
  let readsOnline = false;
  let commitOnline = false;
  let registeredAt = 1000;
  let registerAgainBeforeCommit = false;
  // The lists answer from the old registration, then the device registers again, then the device read answers (new).
  let registerAgainAfterListRead = false;
  const deviceRef = (pathText) => ({ path: pathText, id: pathText.split('/').at(-1) });
  const listed = (pathText) => ({ docs: ['a', 'b'].map((id) => ({ id, ref: deviceRef(`${pathText}/${id}`) })) });
  const deviceDoc = () => ({ exists: () => true, data: () => ({ createdAt: { toMillis: () => registeredAt } }) });
  const offline = () => Object.assign(new Error('offline'), { code: 'unavailable' });
  const deviceSdk = {
    collection: (parent, ...parts) => deviceRef([parent.path, ...parts].join('/')),
    doc: (_db, ...parts) => deviceRef(parts.join('/')),
    getDocs: async (ref) => listed(ref.path),
    getDocFromServer: async () => {
      if (!readsOnline) throw offline();
      for (let tick = 0; tick < 5; tick++) await Promise.resolve();
      return deviceDoc();
    },
    getDocsFromServer: async (ref) => {
      if (!readsOnline) throw offline();
      const list = listed(ref.path);
      if (registerAgainAfterListRead && ref.path.endsWith('/widgets')) { registerAgainAfterListRead = false; registeredAt += 1; }
      return list;
    },
    serverTimestamp: () => SERVER_TIME,
    // A batch commits locally and waits in the queue while offline (what the code before this check did).
    writeBatch: () => {
      const batch = {
        delete(ref) { deviceWrites.push('delete ' + ref.path); return batch; },
        update(ref) { deviceWrites.push('update ' + ref.path); return batch; },
        commit: async () => { deviceWrites.push(commitOnline ? 'commit' : 'queued'); },
      };
      return batch;
    },
    runTransaction: async (_db, update) => {
      if (!commitOnline) throw offline();
      if (registerAgainBeforeCommit) registeredAt += 1;
      const staged = [];
      const transaction = {
        get: async () => deviceDoc(),
        delete(ref) { staged.push('delete ' + ref.path); return transaction; },
        update(ref) { staged.push('update ' + ref.path); return transaction; },
      };
      await update(transaction);
      deviceWrites.push(...staged, 'commit');
    },
    deleteField: () => ({}), onSnapshot: () => () => {}, orderBy: () => ({}), query: (ref) => ref, updateDoc: async () => {},
  };
  const devices = await load('src/lib/geuttunDevices.ts', { 'firebase/firestore': deviceSdk, './geuttunTheme': { readGeuttunThemeChoice: () => null } });
  await assert.rejects(devices.removeDevice('db', genUid, 'device1'), (error) => error.code === 'unavailable', 'offline before the reads');
  assert.deepEqual(deviceWrites, [], 'offline before the reads: nothing queued');
  readsOnline = true;
  await assert.rejects(devices.removeDevice('db', genUid, 'device1'), (error) => error.code === 'unavailable', 'the connection is lost after the reads');
  assert.deepEqual(deviceWrites, [], 'the connection lost after the reads: nothing queued');
  commitOnline = true;
  registerAgainBeforeCommit = true;
  await assert.rejects(devices.removeDevice('db', genUid, 'device1'), (error) => error.name === 'DeviceRegistrationChanged', 'registered again');
  assert.deepEqual(deviceWrites, [], 'a device that registered again after the reads is not removed');
  registerAgainBeforeCommit = false;
  // The widget list comes from the old registration and the device read from the new one (both copies are named a, b):
  // the removal must not take the new registration's copies.
  registerAgainAfterListRead = true;
  await assert.rejects(devices.removeDevice('db', genUid, 'device1'), (error) => error.name === 'DeviceRegistrationChanged', 'lists from the old registration');
  assert.deepEqual(deviceWrites, [], 'nothing of the new registration is removed');
  // The registration the user saw on the device screen is no longer the server's: nothing is removed.
  await assert.rejects(devices.removeDevice('db', genUid, 'device1', new Date(registeredAt - 1)), (error) => error.name === 'DeviceRegistrationChanged', 'shown registration');
  assert.deepEqual(deviceWrites, [], 'a registration the user did not see is not removed');
  await devices.removeDevice('db', genUid, 'device1', new Date(registeredAt));
  assert.ok(deviceWrites.includes(`delete users/${genUid}/devices/device1`) && deviceWrites.includes('commit'), 'online it removes the device');
  assert.ok(!deviceWrites.includes('queued'));
  console.log('PASS device removal: offline before or after the reads nothing is queued; a device that registered again (after the reads, or between the list and device reads) stays; a registration other than the shown one stays; online the shown registration goes');
}
