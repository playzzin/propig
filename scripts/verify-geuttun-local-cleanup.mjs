#!/usr/bin/env node
// Browser side of account deletion and the 그뚠 reset, without a browser or Firebase:
// - clearLocalAccountData (src/app/propig/_lib/geuttunLocalData.ts) removes exactly the listed 그뚠 keys of one
//   account for "그뚠 데이터만 지우기", and for a whole-account deletion also that account's other keys. Other
//   products' drafts (emoticon studio, storyboard presets, career application), other accounts, guests and device
//   settings stay.
// - resetDecision (src/app/propig/_lib/geuttunResetGuard.ts) never lets work queued before a newer reset upload.
//   node scripts/verify-geuttun-local-cleanup.mjs
import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import ts from 'typescript';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');

async function load(file, modules = {}) {
  const source = await readFile(path.join(root, file), 'utf8');
  const { outputText } = ts.transpileModule(source, { compilerOptions: { module: ts.ModuleKind.CommonJS, target: ts.ScriptTarget.ES2022 } });
  const exports = {};
  new Function('require', 'exports', outputText)((name) => {
    if (name in modules) return modules[name];
    throw new Error('Unexpected import ' + name);
  }, exports);
  return exports;
}

class MemoryStorage {
  #map = new Map();
  get length() { return this.#map.size; }
  key(index) { return [...this.#map.keys()][index] ?? null; }
  getItem(key) { return this.#map.get(key) ?? null; }
  setItem(key, value) { this.#map.set(key, String(value)); }
  removeItem(key) { this.#map.delete(key); }
  keys() { return [...this.#map.keys()].sort(); }
}

const local = await load('src/app/propig/_lib/geuttunLocalData.ts');
const guard = await load('src/app/propig/_lib/geuttunResetGuard.ts', { './geuttunLocalData': local });

const uid = 'syntheticUidA0123456789abcd';
const other = 'syntheticUidB0123456789abcd';
const enc = encodeURIComponent;
const geuttunKeysOf = (owner) => [
  `propig:installed-apps:v1:user:${enc(owner)}`, `sticky_notes:v1:${owner}`, `sticky_notes:v1:${owner}:recovery`,
  `sticky_notes:tag_colors:v1:${owner}`, `propig:doodle-pad:${owner}:v1`, `propig:calculator:${owner}:v1`,
  `propig-smart-memo:v1:${owner}`, `geuttun.device.android.${owner}`, `geuttun-local-memo:v1:account:${enc(owner)}:memo1`,
  `geuttun-memo-draft:v1:${enc(owner)}:memo1`, `geuttun-todo:v1:${enc(owner)}:tasks`,
];
const otherProducts = [
  'propig:semi-auto-emoticon-studio:v1', 'propig:semi-auto-emoticon-studio:recovery:1700000000000', 'propig:emoticon-projects:v1',
  'propig-career-application-draft-v2', 'propig.pc-widgets.weather.station.v1', 'propig:widget-layout:v1', 'propig-memos:default-view',
  'todo-list:default-view', 'habit-tracker:daily-record-layout', 'sticky_notes:v1:anonymous', 'propig:calculator:guest:v1',
  'geuttun-local-memo:v1:guest:memo1', 'geuttun-reset-seen:v1:' + enc(uid),
];
const accountOwnedElsewhere = [`propig:storyboard-planning-presets:v1:${enc(uid)}`, `propig:emoticon-operations:v1:${uid}:project1`];

function fill() {
  const storage = new MemoryStorage();
  for (const key of [...geuttunKeysOf(uid), ...geuttunKeysOf(other), ...otherProducts, ...accountOwnedElsewhere,
    `propig:storyboard-planning-presets:v1:${enc(other)}`]) storage.setItem(key, '1');
  return storage;
}

globalThis.sessionStorage = new MemoryStorage();
// No IndexedDB here: records are skipped. The browser check covers them.
let storage = fill();
globalThis.localStorage = storage;
let result = await local.clearLocalAccountData('geuttun', uid);
assert.deepEqual(result.failed, []);
assert.equal(result.removedKeys, geuttunKeysOf(uid).length);
assert.deepEqual(storage.keys(), [...geuttunKeysOf(other), ...otherProducts, ...accountOwnedElsewhere,
  `propig:storyboard-planning-presets:v1:${enc(other)}`].sort(), '그뚠 only: just this account\'s 그뚠 keys');
console.log(`PASS 그뚠 only: ${result.removedKeys} listed keys of the account removed; emoticon drafts, storyboard presets, career draft, other accounts, guests and device settings kept`);

storage = fill();
globalThis.localStorage = storage;
result = await local.clearLocalAccountData('account', uid);
assert.deepEqual(result.failed, []);
assert.deepEqual(storage.keys(), [...geuttunKeysOf(other), ...otherProducts.filter((key) => !key.includes(enc(uid))),
  `propig:storyboard-planning-presets:v1:${enc(other)}`].sort(), 'whole account: every key of that account, nothing else');
console.log('PASS whole account: the account\'s 그뚠 keys and its other per-account keys removed; other accounts, shared drafts, guests and device settings kept');

globalThis.localStorage = { get length() { throw new Error('blocked'); } };
result = await local.clearLocalAccountData('geuttun', uid);
assert.deepEqual(result.failed, ['localStorage'], 'a storage that cannot be read is reported, not claimed as cleared');
console.log('PASS unreadable storage is reported as not cleared');

const { resetDecision } = guard;
assert.equal(resetDecision(null, null, true), 'none', 'never reset');
assert.equal(resetDecision(1000, 1000, true), 'none', 'already applied');
assert.equal(resetDecision(1000, 2000, true), 'none', 'older than the applied one');
assert.equal(resetDecision(2000, 1000, false), 'discard', 'newer reset: drop (nothing queued is still a newer generation)');
assert.equal(resetDecision(2000, 1000, true), 'discard', 'newer reset drops queued work');
assert.equal(resetDecision(2000, null, false), 'record', 'first sight with nothing queued only records');
assert.equal(resetDecision(2000, null, true), 'discard', 'first sight with queued work cannot tell old from new: drop');
console.log('PASS reset generation: work queued before a newer reset is never uploaded; an applied generation keeps new work');
