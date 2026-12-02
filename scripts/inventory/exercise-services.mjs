#!/usr/bin/env node
// Runs real client service modules (src/services) as one synthetic user against an isolated Firestore
// emulator, so the account data inventory can see the paths they actually write. Emulator only.
//
//   FIRESTORE_EMULATOR_HOST=127.0.0.1:8197 node scripts/inventory/exercise-services.mjs <uid>
//
// The user signs in with a mock token that also carries the admin claim, so admin-only shared content
// (corpProjectBoards) records the same uid and its author fields show up in the dump.
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { createRequire } from 'node:module';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import vm from 'node:vm';

const host = process.env.FIRESTORE_EMULATOR_HOST ?? '';
assert.match(host, /^127\.0\.0\.1:\d+$/, 'An isolated local Firestore emulator is required');
const uid = process.argv[2];
assert.ok(uid && /^[A-Za-z0-9_-]{8,64}$/.test(uid), 'Pass the synthetic uid');
const projectId = 'demo-propig-inventory';
const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '../..');
const require = createRequire(path.join(root, 'package.json'));
const ts = require('typescript');
const { initializeApp, deleteApp } = require('firebase/app');
const firestore = require('firebase/firestore');

const app = initializeApp({ projectId, apiKey: 'demo-key', appId: 'demo-app' }, 'inventory');
const db = firestore.getFirestore(app, 'pppp');
const [hostname, port] = host.split(':');
firestore.connectFirestoreEmulator(db, hostname, Number(port), {
  mockUserToken: { sub: uid, user_id: uid, email: `${uid}@example.test`, admin: true },
});

function load(file, replacements = {}) {
  const filename = path.join(root, file);
  const { outputText } = ts.transpileModule(readFileSync(filename, 'utf8'), {
    fileName: filename,
    compilerOptions: { target: ts.ScriptTarget.ES2022, module: ts.ModuleKind.CommonJS, esModuleInterop: true },
  });
  const module = { exports: {} };
  const fixture = id => {
    if (Object.hasOwn(replacements, id)) return replacements[id];
    if (id === '@/firebase/config') return { db, auth: { currentUser: { uid } } };
    return require(id);
  };
  vm.compileFunction(outputText, ['exports', 'require', 'module'], { filename })(module.exports, fixture, module);
  return module.exports;
}

const ran = [];
async function step(name, action) {
  try {
    await action();
    ran.push(`ok   ${name}`);
  } catch (error) {
    ran.push(`fail ${name}: ${error.code ?? ''} ${String(error.message).slice(0, 160)}`);
  }
}

const today = new Date().toISOString().slice(0, 10);
const { todoListService } = load('src/services/todoListService.ts');
await step('todo: default categories', () => todoListService.ensureDefaultCategories(uid));
await step('todo: create and complete', async () => {
  await todoListService.create(uid, {
    title: 'inventory task', note: '', categoryId: 'personal', startDate: today, time: '',
    recurrenceMode: 'once', weekdays: [], monthDays: [], dates: [],
  });
});
await step('todo: custom category', () => todoListService.createCategory(uid, 'inventory', '#2563eb'));

const { bucketListService } = load('src/services/bucketListService.ts');
await step('bucket: default categories', () => bucketListService.ensureDefaultCategories(uid));
await step('bucket: create', () => bucketListService.create(uid, {
  title: 'inventory goal', note: '', category: 'travel', priority: 'medium', targetDate: today,
}));

const { projectBoardService } = load('src/services/projectBoardService.ts');
await step('corp project board (admin shared content)', () => projectBoardService.saveBoard('project', {
  categories: [], items: [],
}, { uid, email: `${uid}@example.test` }));

await firestore.terminate(db);
await deleteApp(app);
for (const line of ran) console.log(line);
