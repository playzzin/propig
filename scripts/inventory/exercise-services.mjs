#!/usr/bin/env node
// Runs real client service modules (src/services) as one synthetic user against an isolated Firestore
// emulator, so the account data inventory can see the paths they actually write. Emulator only.
//
//   FIRESTORE_EMULATOR_HOST=127.0.0.1:8197 node scripts/inventory/exercise-services.mjs <uid>
//
// Any failed step makes the script exit non-zero. INVENTORY_INJECT=service-throw forces one step to throw
// (used to prove the workflow fails closed).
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
// The todo replay reads the 그뚠 reset marker in its transaction (src/app/propig/_lib/geuttunResetGuard.ts).
const resetGuard = load('src/app/propig/_lib/geuttunResetGuard.ts', { './geuttunLocalData': load('src/app/propig/_lib/geuttunLocalData.ts') });
const { todoListService } = load('src/services/todoListService.ts', { '@/app/propig/_lib/geuttunResetGuard': resetGuard });
await step('todo: default categories', () => todoListService.ensureDefaultCategories(uid));
await step('todo: create and complete', async () => {
  await todoListService.create(uid, {
    title: 'inventory task', note: '', categoryId: 'personal', startDate: today, time: '',
    recurrenceMode: 'once', weekdays: [], monthDays: [], dates: [],
  });
});
await step('todo: custom category', () => todoListService.createCategory(uid, 'inventory', '#2563eb'));
// The same users/{uid}/todoWidgetSync/{client} receipt path the 그뚠뎃 REST replay writes (FirebaseHabits.Todos.cs).
await step('todo: desktop change replay receipt', async () => {
  const result = await todoListService.replayDesktopChange(uid, 'inventoryclient01', 1, {
    type: 'category',
    category: { id: 'inventory-replay', label: 'inventory replay', color: '#2563eb', createdAt: new Date().toISOString() },
  }, () => true);
  assert.equal(result, 'applied');
});

const { bucketListService } = load('src/services/bucketListService.ts');
await step('bucket: default categories', () => bucketListService.ensureDefaultCategories(uid));
await step('bucket: create', () => bucketListService.create(uid, {
  title: 'inventory goal', note: '', category: 'travel', priority: 'medium', targetDate: today,
}));

const { projectBoardService } = load('src/services/projectBoardService.ts');
if (process.env.INVENTORY_INJECT === 'service-throw') {
  await step('injected failure', async () => { throw new Error('INVENTORY_INJECT=service-throw'); });
}
await step('corp project board (admin shared content)', () => projectBoardService.saveBoard('project', {
  categories: [], items: [],
}, { uid, email: `${uid}@example.test` }));

await firestore.terminate(db);
await deleteApp(app);
for (const line of ran) console.log(line);
const failed = ran.filter(line => line.startsWith('fail'));
if (failed.length) {
  console.error(`${failed.length} service step(s) failed`);
  process.exitCode = 1;
}
