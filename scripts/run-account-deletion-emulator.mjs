#!/usr/bin/env node
// Runs scripts/verify-account-deletion-emulator.mjs against isolated Auth, Firestore, Storage and Functions
// emulators (project demo-propig-account-deletion, database pppp). Only the account deletion functions load: a
// temporary source folder re-exports functions/lib/accountDeletionFunctions.js, so no other trigger runs and
// nothing reaches a real Google service.
//
//   npm run build --prefix functions
//   FIREBASE_BIN=<firebase CLI> node scripts/run-account-deletion-emulator.mjs [check script]
//
// The check script defaults to scripts/verify-account-deletion-emulator.mjs. The browser check
// (scripts/verify-account-deletion-browser.mjs) runs here too, with ACCOUNT_DELETION_PROJECT=demo-propig-local so a
// dev server built with NEXT_PUBLIC_PROPIG_LOCAL_EMULATORS can sign in to these emulators.
//
// Needs Java 21 for the Firestore and Storage emulators (JAVA_HOME or PATH) and the Firebase CLI. Ports can be
// changed with ACCOUNT_DELETION_PORTS="auth,firestore,storage,functions,hub,logging,websocket".
import { spawn } from 'node:child_process';
import { existsSync, mkdtempSync, mkdirSync, rmdirSync, rmSync, symlinkSync, unlinkSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const project = process.env.ACCOUNT_DELETION_PROJECT || 'demo-propig-account-deletion';
if (!/^demo-[a-z0-9-]+$/.test(project)) throw new Error('Only demo-* emulator projects are allowed.');
const checkScript = path.resolve(root, process.argv[2] || 'scripts/verify-account-deletion-emulator.mjs');
const [auth, firestore, storage, functions, hub, logging, websocket] = (process.env.ACCOUNT_DELETION_PORTS
  ?? '19231,8231,19232,15231,14631,14731,19233').split(',').map(Number);
const built = path.join(root, 'functions/lib/accountDeletionFunctions.js');
if (!existsSync(built)) {
  console.error('Build the functions first: npm run build --prefix functions');
  process.exit(1);
}

const work = mkdtempSync(path.join(tmpdir(), 'propig-account-deletion-'));
const source = path.join(work, 'fn');
const modules = path.join(source, 'node_modules');
mkdirSync(source);
writeFileSync(path.join(source, 'package.json'), JSON.stringify({
  name: 'account-deletion-emulator', private: true, main: 'index.js', engines: { node: '22' },
}, null, 2));
writeFileSync(path.join(source, 'index.js'), `module.exports = require(${JSON.stringify(built)});\n`);
symlinkSync(path.join(root, 'functions/node_modules'), modules, process.platform === 'win32' ? 'junction' : 'dir');
const config = path.join(work, 'firebase.json');
writeFileSync(config, JSON.stringify({
  firestore: { database: 'pppp', rules: path.join(root, 'firestore.rules') },
  storage: { rules: path.join(root, 'storage.rules') },
  functions: { source: 'fn' },
  emulators: {
    auth: { host: '127.0.0.1', port: auth },
    firestore: { host: '127.0.0.1', port: firestore, websocketPort: websocket },
    storage: { host: '127.0.0.1', port: storage },
    functions: { host: '127.0.0.1', port: functions },
    // The Functions emulator also starts Eventarc and Cloud Tasks; pin them next to the others.
    eventarc: { host: '127.0.0.1', port: hub + 2 },
    tasks: { host: '127.0.0.1', port: hub + 3 },
    hub: { host: '127.0.0.1', port: hub },
    logging: { host: '127.0.0.1', port: logging },
    ui: { enabled: false },
    singleProjectMode: true,
  },
}, null, 2));

// One shell word: emulators:exec runs it through a shell. The repository path must not contain spaces.
const script = checkScript.split(path.sep).join('/');
if (/\s/.test(script) || /\s/.test(work)) throw new Error('Paths with spaces are not supported: ' + script);
const check = process.platform === 'win32' ? `"node ${script}"` : `node ${script}`;
const firebase = process.env.FIREBASE_BIN || 'firebase';
const child = spawn(firebase, [
  'emulators:exec', '--only', 'auth,firestore,storage,functions', '--project', project, '--config', config, check,
], {
  cwd: work, stdio: 'inherit', shell: process.platform === 'win32',
  env: {
    ...process.env,
    ACCOUNT_DELETION_PROJECT: project,
    ACCOUNT_DELETION_FUNCTIONS_ORIGIN: `http://127.0.0.1:${functions}`,
    ACCOUNT_DELETION_FIRESTORE_PORT: String(firestore),
    ACCOUNT_DELETION_AUTH_PORT: String(auth),
    ACCOUNT_DELETION_STORAGE_PORT: String(storage),
    ACCOUNT_DELETION_FUNCTIONS_PORT: String(functions),
  },
});
const code = await new Promise(resolve => child.on('exit', status => resolve(status ?? 1)));
// Remove the link itself, never the linked functions/node_modules. On Windows the emulators' child processes can hold
// files in the temporary folder for a moment after they exit (EBUSY/EPERM): retry, and never let the clean-up of a
// temporary folder turn the checks' result into a failure.
function removeLink() {
  try { unlinkSync(modules); } catch { rmdirSync(modules); }
}
for (const [label, remove] of [['link', removeLink], ['folder', () => rmSync(work, { recursive: true, force: true, maxRetries: 10, retryDelay: 500 })]]) {
  let error = null;
  for (let attempt = 0; attempt < 10; attempt += 1) {
    try {
      if (label === 'link' && !existsSync(modules)) break;
      remove();
      error = null;
      break;
    } catch (caught) {
      error = caught;
      if (!['EBUSY', 'EPERM', 'ENOTEMPTY'].includes(caught?.code)) break;
      await new Promise(resolve => setTimeout(resolve, 500));
    }
  }
  if (error) {
    console.warn(`Temporary ${label} not removed (${error.code ?? error.message}): ${label === 'link' ? modules : work}`);
    // Never remove the folder while the link to functions/node_modules may still be in it.
    if (label === 'link') break;
  }
}
process.exit(code);
