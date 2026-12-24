#!/usr/bin/env node
// Checks the targeted function list in .github/workflows/firebase-deploy.yml against the Functions exports.
//
// 1. Every `--only functions:<name>` in the workflow is a function exported by functions/src/index.ts.
//    A name that is not exported fails `firebase deploy`, after earlier steps may already have deployed.
// 2. Every export of the modules in REQUIRED_MODULES (그뚠 widget push triggers and the schedule, account deletion) is deployed.
//    The workflow deploys named functions only (docs/release-safety-boundaries.md), so a new trigger that is
//    not listed would silently never reach production.
// 3. Every name in REQUIRED_FUNCTIONS is deployed. Hosting sends /api/** to hostingApi, so releasing Hosting without
//    it leaves new pages on an older API. The others refuse work for an account being deleted
//    (docs/account-deletion.md), so they must be released together with accountDeletion.
//
// Static mode (default) reads the TypeScript sources and needs no dependencies.
// `--built` additionally loads functions/lib/index.js (after `npm run build --prefix functions`) and checks
// that every listed name is a real Cloud Function (has `__endpoint`), not a constant such as
// HOSTING_API_ROUTE_PATTERNS.
import { readFile } from 'node:fs/promises';
import { createRequire } from 'node:module';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const WORKFLOW = '.github/workflows/firebase-deploy.yml';
const INDEX = 'functions/src/index.ts';
const REQUIRED_MODULES = ['./triggers/geuttunWidgetPush', './accountDeletionFunctions'];
const REQUIRED_FUNCTIONS = [
  'hostingApi',
  'adminStorage', 'analyzeBookmark', 'analyzeYoutubeVideo', 'extractBookmarkMetadata', 'extractBatchMetadata',
  'setMemoReminder', 'dispatchMemoReminders', 'onVideoStudioJobQueued', 'onVideoStudioJobRequeued',
];

const read = file => readFile(path.join(root, file), 'utf8');
const failures = [];

function namesIn(block) {
  return block
    .split(',')
    .map(part => part.replace(/\/\/.*$/gm, '').trim())
    .filter(Boolean)
    .map(part => {
      const alias = part.match(/^(?:type\s+)?([A-Za-z_$][\w$]*)(?:\s+as\s+([A-Za-z_$][\w$]*))?$/);
      if (!alias) throw new Error(`Cannot read export specifier "${part}"`);
      return part.startsWith('type ') ? null : alias[2] ?? alias[1];
    })
    .filter(Boolean);
}

async function moduleSource(specifier) {
  const base = path.join('functions/src', specifier);
  for (const candidate of [`${base}.ts`, path.join(base, 'index.ts')]) {
    try {
      return await read(candidate);
    } catch {
      // try next
    }
  }
  throw new Error(`Cannot resolve ${specifier} from ${INDEX}`);
}

/** Names a module declares with `export const|function|class` or `export { … }` without `from`. */
function declaredExports(source) {
  const names = new Set();
  for (const match of source.matchAll(/^export\s+(?:async\s+)?(?:const|let|var|function|class)\s+([A-Za-z_$][\w$]*)/gm)) {
    names.add(match[1]);
  }
  for (const match of source.matchAll(/^export\s*\{([^}]*)\}\s*;/gm)) {
    for (const name of namesIn(match[1])) names.add(name);
  }
  return names;
}

/** Exports of functions/src/index.ts, and for each re-exported module the names it contributes. */
async function indexExports() {
  const source = await read(INDEX);
  const all = new Set(declaredExports(source));
  const byModule = new Map();
  const add = (specifier, names) => {
    const set = byModule.get(specifier) ?? new Set();
    for (const name of names) {
      set.add(name);
      all.add(name);
    }
    byModule.set(specifier, set);
  };
  for (const match of source.matchAll(/^export\s*\{([^}]*)\}\s*from\s*['"]([^'"]+)['"]/gm)) {
    add(match[2], namesIn(match[1]));
  }
  for (const match of source.matchAll(/^export\s*\*\s*from\s*['"]([^'"]+)['"]/gm)) {
    add(match[1], declaredExports(await moduleSource(match[1])));
  }
  // `import { a } from './x'; export { a };` — attribute imported names to their module.
  for (const match of source.matchAll(/^import\s*\{([^}]*)\}\s*from\s*['"]([^'"]+)['"]/gm)) {
    const exported = namesIn(match[1]).filter(name => all.has(name));
    if (exported.length) add(match[2], exported);
  }
  return { all, byModule };
}

function deployedNames(workflow) {
  const names = [];
  for (const match of workflow.matchAll(/--only\s+([^\s\\]+)/g)) {
    for (const target of match[1].split(',')) {
      if (target.startsWith('functions:')) names.push(target.slice('functions:'.length));
    }
  }
  return names;
}

const workflow = await read(WORKFLOW);
const deployed = deployedNames(workflow);
const { all, byModule } = await indexExports();

if (deployed.length === 0) failures.push(`${WORKFLOW} has no targeted functions.`);
const duplicates = deployed.filter((name, index) => deployed.indexOf(name) !== index);
if (duplicates.length) failures.push(`Listed more than once: ${[...new Set(duplicates)].join(', ')}`);

for (const name of deployed) {
  if (!all.has(name)) failures.push(`${name} is deployed by ${WORKFLOW} but not exported by ${INDEX}.`);
}

for (const name of REQUIRED_FUNCTIONS) {
  if (!deployed.includes(name)) failures.push(`${name} must be deployed by ${WORKFLOW}.`);
}

for (const specifier of REQUIRED_MODULES) {
  const names = byModule.get(specifier);
  if (!names || names.size === 0) {
    failures.push(`${INDEX} no longer re-exports ${specifier}; update REQUIRED_MODULES.`);
    continue;
  }
  for (const name of names) {
    if (!deployed.includes(name)) failures.push(`${name} (${specifier}) is exported but missing from ${WORKFLOW}.`);
  }
}

if (process.argv.includes('--built')) {
  const require = createRequire(import.meta.url);
  const built = require(path.join(root, 'functions/lib/index.js'));
  for (const name of deployed) {
    const value = built[name];
    if (typeof value !== 'function' || !value.__endpoint) {
      failures.push(`${name} is not a Cloud Function in functions/lib/index.js.`);
    }
  }
}

if (failures.length) {
  for (const failure of failures) console.error(`FAIL ${failure}`);
  process.exit(1);
}

const required = REQUIRED_MODULES.flatMap(specifier => [...(byModule.get(specifier) ?? [])]);
console.log(`PASS ${deployed.length} targeted functions are exported${process.argv.includes('--built') ? ' Cloud Functions' : ''}.`);
console.log(`PASS every export of ${REQUIRED_MODULES.join(', ')} is deployed: ${required.join(', ')}`);
console.log(`PASS required functions are deployed: ${REQUIRED_FUNCTIONS.join(', ')}`);
