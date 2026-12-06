#!/usr/bin/env node
// Static scan of Firestore and Storage paths in src/, functions/src/, apps/ and android/.
// Prints JSON: { firestore: [{ template, files }], storage: [{ template, files }] }.
// Templates keep collection names and turn ids into {id} (or {uid} when the variable looks like a user id).
// It is a heuristic: paths built entirely at runtime are not found. The inventory comparison marks
// those as runtime-only, and paths found here but never written in the emulator run as code-only.
import { readdirSync, readFileSync, statSync } from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { traceWindowsPaths } from './windows-paths.mjs';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '../..');
const roots = ['src', 'functions/src', 'apps/habit-windows', 'android/app/src/main', 'android/habit-store/src'];
const exts = new Set(['.ts', '.tsx', '.mjs', '.js', '.cs', '.kt', '.java']);
const skip = /(^|\/)(node_modules|bin|obj|build|checks|__tests__|test|tests)(\/|$)|\.test\.|\.spec\./;

function files(dir) {
  const out = [];
  let entries;
  try { entries = readdirSync(dir); } catch { return out; }
  for (const name of entries) {
    const full = path.join(dir, name);
    const rel = path.relative(root, full).replaceAll('\\', '/');
    if (skip.test(rel)) continue;
    const stat = statSync(full);
    if (stat.isDirectory()) out.push(...files(full));
    else if (exts.has(path.extname(name))) out.push(full);
  }
  return out;
}

const userish = /^(uid|userId|user_id|ownerId|owner|actorUid|currentUser\.uid|user\.uid|auth\.uid|request\.auth\.uid|session\.uid|job\.userId|params\.userId|input\.uid|decoded\.uid|targetUid|account|Uid|userUid|accountUid)$/i;

function normalize(segments) {
  return segments.map((segment, index) => {
    if (index % 2 === 0) return segment;
    if (segment === '{uid}') return '{uid}';
    return '{id}';
  }).join('/');
}

/** Splits the top-level arguments of a call starting right after "(". */
function callArgs(text, start) {
  const args = [];
  let depth = 0, current = '', quote = null;
  for (let i = start; i < text.length; i += 1) {
    const ch = text[i];
    if (quote) {
      current += ch;
      if (ch === '\\') { current += text[++i]; continue; }
      if (ch === quote) quote = null;
      continue;
    }
    if (ch === '"' || ch === "'" || ch === '`') { quote = ch; current += ch; continue; }
    if (ch === '(' || ch === '[' || ch === '{') depth += 1;
    if (ch === ')' || ch === ']' || ch === '}') {
      if (depth === 0) { args.push(current.trim()); return args; }
      depth -= 1;
    }
    if (ch === ',' && depth === 0) { args.push(current.trim()); current = ''; continue; }
    current += ch;
    if (current.length > 400) return null;
  }
  return null;
}

function constants(source) {
  const map = new Map();
  for (const match of source.matchAll(/(?:const|let|var|static readonly string|const string|val)\s+([A-Za-z_][\w]*)\s*(?::\s*\w+\s*)?=\s*['"]([A-Za-z_][\w-]*)['"]/g)) {
    map.set(match[1], match[2]);
  }
  return map;
}

function segmentOf(arg, consts) {
  const literal = /^['"]([A-Za-z_][\w-]*)['"]$/.exec(arg);
  if (literal) return literal[1];
  if (consts.has(arg)) return consts.get(arg);
  if (userish.test(arg)) return '{uid}';
  return '{?}';
}

// Firestore entries are keyed by database and path. Every client in this repo uses the named `pppp` database
// (web src/firebase/config.ts EXPECTED_FIRESTORE_DATABASE_ID, Next server src/lib/firebase-admin.ts, Functions
// functions/src/firestore.ts, Android FirestoreWidgetSource.DATABASE, 그뚠뎃 REST URLs) except the agent
// experiments in src/agents, which call admin.firestore() and so use `(default)`.
const databaseFor = rel => (rel.startsWith('src/agents/') ? '(default)' : 'pppp');
const firestore = new Map();
const storage = new Map();
const add = (map, template, file) => {
  const set = map.get(template) ?? new Set();
  set.add(file);
  map.set(template, set);
};
const addFirestore = (database, template, file) => add(firestore, `${database}|${template}`, file);

// A first argument that is a Firestore instance (the path starts at the root).
const databaseArg = /^(db|firestore|adminDb|database|store|this\.db|getFirestore\([^)]*\)|\w*[dD]b)$/;

/** Path helpers that return a literal array: const devicesPath = (uid) => ['users', uid, 'devices'] as const; */
function pathHelpers(source, consts) {
  const helpers = new Map();
  const patterns = [
    /(?:const|let)\s+(\w+)\s*=\s*\([^)]*\)\s*(?::[^=]+)?=>\s*\[([^\]]*)\](?:\s*as\s+const)?/g,
    /function\s+(\w+)\s*\([^)]*\)[^{]*\{\s*return\s+\[([^\]]*)\](?:\s*as\s+const)?\s*;?\s*\}/g,
  ];
  for (const pattern of patterns) {
    for (const match of source.matchAll(pattern)) {
      const items = match[2].split(',').map(item => item.trim()).filter(Boolean);
      helpers.set(match[1], items.map(item => segmentOf(item, consts)));
    }
  }
  return helpers;
}

/** Expands `...helper(args)` and plain arguments into path segments. Returns null when an argument is opaque. */
function expand(args, consts, helpers) {
  const segments = [];
  for (const arg of args) {
    const spread = /^\.\.\.\s*(\w+)\s*\(/.exec(arg);
    if (spread) {
      if (!helpers.has(spread[1])) return null;
      segments.push(...helpers.get(spread[1]));
    } else if (arg.startsWith('...')) {
      return null;
    } else {
      segments.push(segmentOf(arg, consts));
    }
  }
  return segments;
}

for (const file of roots.flatMap(dir => files(path.join(root, dir)))) {
  const rel = path.relative(root, file).replaceAll('\\', '/');
  const source = readFileSync(file, 'utf8');
  const consts = constants(source);
  const helpers = pathHelpers(source, consts);
  const database = databaseFor(rel);

  // Modular SDK: collection(db, 'a', x, 'b') / doc(db, ...helper(uid), id) / collectionGroup(db, 'a').
  // A call whose first argument is a reference variable resolves through that variable
  // (const device = doc(db, ...devicesPath(uid), deviceId); collection(device, 'displays')).
  // A call relative to a reference the scan cannot resolve (snapshot.ref, a parameter) is not emitted.
  const refs = new Map();
  const calls = [];
  for (const match of source.matchAll(/\b(collection|doc|collectionGroup)\(\s*/g)) {
    const args = callArgs(source, match.index + match[0].length);
    if (!args || args.length < 2) continue;
    const assigned = /(?:const|let|var)\s+(\w+)\s*=\s*(?:await\s+)?$/.exec(source.slice(Math.max(0, match.index - 80), match.index));
    calls.push({ kind: match[1], args, assigned: assigned?.[1] ?? null });
  }
  for (let pass = 0; pass < 3; pass += 1) {
    for (const call of calls) {
      const base = databaseArg.test(call.args[0]) ? [] : refs.get(call.args[0]);
      if (!base) continue;
      const rest = expand(call.args.slice(1), consts, helpers);
      if (!rest) continue;
      const segments = [...base, ...rest];
      if (call.assigned) refs.set(call.assigned, segments);
    }
  }
  for (const call of calls) {
    const base = databaseArg.test(call.args[0]) ? [] : refs.get(call.args[0]);
    if (!base) continue;
    const rest = expand(call.args.slice(1), consts, helpers);
    if (!rest) continue;
    const segments = [...base, ...rest];
    if (segments[0] === '{?}' || segments[0] === '{uid}' || segments.length === 0) continue;
    if (call.kind === 'collectionGroup') { addFirestore(database, `**/${segments[0]}`, rel); continue; }
    addFirestore(database, normalize(segments), rel);
  }

  // Admin SDK / Android chains from the root: db.collection('a').doc(x).collection('b') (also Kotlin .document(x)).
  // Chains that start from a document reference variable are not emitted (their parent is unknown here).
  for (const match of source.matchAll(/(\b[\w.]+|\))\s*\.collection\(\s*([^)]+)\)((?:\s*\.(?:doc|document)\([^)]*\)\s*\.collection\([^)]+\))*)/g)) {
    const receiver = match[1];
    if (receiver === ')') {
      // Only a Firestore instance getter: getFirestore(...), FirebaseFirestore.getInstance(...), admin.firestore().
      let depth = 0, open = match.index;
      for (; open >= 0; open -= 1) {
        if (source[open] === ')') depth += 1;
        if (source[open] === '(') { depth -= 1; if (depth === 0) break; }
      }
      if (!/(getFirestore|getInstance|\.firestore)\s*$/.test(source.slice(Math.max(0, open - 40), open))) continue;
    } else if (!/(^|\.)(db|firestore|adminDb|store|database|this\.db)$/i.test(receiver) && !/[dD]b$/.test(receiver)) {
      continue;
    }
    const names = [match[2], ...[...match[3].matchAll(/\.collection\(\s*([^)]+)\)/g)].map(item => item[1])]
      .map(arg => segmentOf(arg.trim(), consts));
    if (names[0] === '{?}') continue;
    const docs = [...match[3].matchAll(/\.(?:doc|document)\(\s*([^)]*)\)/g)].map(item => segmentOf(item[1].trim(), consts));
    const segments = [];
    names.forEach((name, index) => {
      segments.push(name);
      if (index < docs.length) segments.push(docs[index] === '{uid}' ? '{uid}' : '{id}');
    });
    addFirestore(database, normalize(segments), rel);
  }

  // String paths: `users/${uid}/x/${id}`, $"users/{uid}/x", "users/" + uid + "/x"
  for (const match of source.matchAll(/["'`]\$?(?:@)?((?:users|devices|pushTargets|geuttun\w*|video_studio\w*|ai_generations|drive|images|corp|marketAccount\w*)\/[^"'`\s]*)["'`]/g)) {
    const raw = match[1].replace(/\$\{([^}]+)\}|\{([^}]+)\}/g, (_, a, b) => (userish.test((a ?? b).trim()) ? '{uid}' : '{id}'));
    const parts = raw.split('/').filter(Boolean);
    if (parts.some(part => /[^\w{}.-]/.test(part))) continue;
    const isStorage = /^(video_studio|ai_generations|drive|images|corp)$/.test(parts[0]) || /\.(png|jpe?g|webp|mp4|json|gz)$/.test(raw);
    if (isStorage) add(storage, parts.join('/'), rel);
    // A string is a Firestore path only when it starts at the root collection `users/`; relative strings
    // (cache keys, comments, `devices/${uid}`) have no known parent and are not emitted.
    else if (parts[0] === 'users') addFirestore(databaseFor(rel), normalize(parts.map(part => (part === '{uid}' ? '{uid}' : part.startsWith('{') ? '{id}' : part))), rel);
  }

  // Storage: ref(storage, `...`), bucket().file(`...`)
  for (const match of source.matchAll(/(?:ref\(\s*storage\s*,|\.file\()\s*`([^`]+)`/g)) {
    const raw = match[1].replace(/\$\{([^}]+)\}/g, (_, expr) => (userish.test(expr.trim()) ? '{uid}' : '{id}'));
    add(storage, raw, rel);
  }
}

// Storage rules declare the namespaces even where the code builds the path at runtime.
const rules = readFileSync(path.join(root, 'storage.rules'), 'utf8');
for (const match of rules.matchAll(/match\s+\/([^\s{][^\s]*)\s*\{/g)) {
  if (match[1].startsWith('b/')) continue;
  add(storage, match[1].replace(/\{userId\}/g, '{uid}').replace(/\{(\w+)(=\*\*)?\}/g, (_, name, rest) => (rest ? '**' : '{id}')), 'storage.rules');
}

const out = map => [...map].map(([template, set]) => ({ template, files: [...set].sort() })).sort((a, b) => a.template.localeCompare(b.template));
const firestoreOut = [...firestore].map(([key, set]) => {
  const [database, template] = key.split('|');
  return { database, template, files: [...set].sort() };
}).sort((a, b) => a.template.localeCompare(b.template) || a.database.localeCompare(b.database));
// 그뚠뎃 builds REST names that the patterns above miss; windows-paths.mjs traces them with file:line.
console.log(JSON.stringify({ firestore: firestoreOut, storage: out(storage), windows: traceWindowsPaths(root) }, null, 1));
