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
const markers = new Map();
const ref = (pathText) => ({ path: pathText, firestore: 'db' });
const fake = {
  setDoc: async (target) => { sent.push('set ' + target.path); },
  updateDoc: async (target) => { sent.push('update ' + target.path); },
  addDoc: async (target) => { sent.push('add ' + target.path); },
  deleteDoc: async (target) => { sent.push('delete ' + target.path); },
  doc: (_db, ...parts) => ref(parts.join('/')),
  writeBatch: () => {
    const batch = {
      set(target) { sent.push('batch set ' + target.path); return batch; },
      update(target) { sent.push('batch update ' + target.path); return batch; },
      delete(target) { sent.push('batch delete ' + target.path); return batch; },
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
      set(target) { sent.push('tx set ' + target.path); return transaction; },
      update(target) { sent.push('tx update ' + target.path); return transaction; },
      delete(target) { sent.push('tx delete ' + target.path); return transaction; },
    };
    return update(transaction);
  },
};
const wrapped = await load(wrapperFile, { '@firebase/firestore': fake, '@/app/propig/_lib/geuttunWriteGuard': guard });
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
