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

const firestore = new Map();
const storage = new Map();
const add = (map, template, file) => {
  if (!template || template.includes('{?}/') && !/^users\//.test(template)) {
    // keep partially resolved paths only when they start from a known collection
  }
  const set = map.get(template) ?? new Set();
  set.add(file);
  map.set(template, set);
};

for (const file of roots.flatMap(dir => files(path.join(root, dir)))) {
  const rel = path.relative(root, file).replaceAll('\\', '/');
  const source = readFileSync(file, 'utf8');
  const consts = constants(source);

  // Modular SDK: collection(db, 'a', x, 'b') / doc(db, 'a', x) / collectionGroup(db, 'a')
  for (const match of source.matchAll(/\b(collection|doc|collectionGroup)\(\s*/g)) {
    const args = callArgs(source, match.index + match[0].length);
    if (!args || args.length < 2) continue;
    const segments = args.slice(1).map(arg => segmentOf(arg, consts));
    if (segments[0] === '{?}' || segments[0] === '{uid}') continue;
    if (match[1] === 'collectionGroup') { add(firestore, `**/${segments[0]}`, rel); continue; }
    add(firestore, normalize(segments), rel);
  }

  // Admin SDK / Android chains: .collection('a').doc(x).collection('b') (also Kotlin .document(x))
  for (const match of source.matchAll(/\.collection\(\s*([^)]+)\)((?:\s*\.(?:doc|document)\([^)]*\)\s*\.collection\([^)]+\))*)/g)) {
    const names = [match[1], ...[...match[2].matchAll(/\.collection\(\s*([^)]+)\)/g)].map(item => item[1])]
      .map(arg => segmentOf(arg.trim(), consts));
    if (names[0] === '{?}') continue;
    const docs = [...match[2].matchAll(/\.(?:doc|document)\(\s*([^)]*)\)/g)].map(item => segmentOf(item[1].trim(), consts));
    const segments = [];
    names.forEach((name, index) => {
      segments.push(name);
      if (index < docs.length) segments.push(docs[index] === '{uid}' ? '{uid}' : '{id}');
    });
    add(firestore, normalize(segments), rel);
  }

  // String paths: `users/${uid}/x/${id}`, $"users/{uid}/x", "users/" + uid + "/x"
  for (const match of source.matchAll(/["'`]\$?(?:@)?((?:users|devices|pushTargets|geuttun\w*|video_studio\w*|ai_generations|drive|images|corp|marketAccount\w*)\/[^"'`\s]*)["'`]/g)) {
    const raw = match[1].replace(/\$\{([^}]+)\}|\{([^}]+)\}/g, (_, a, b) => (userish.test((a ?? b).trim()) ? '{uid}' : '{id}'));
    const parts = raw.split('/').filter(Boolean);
    if (parts.some(part => /[^\w{}.-]/.test(part))) continue;
    const isStorage = /^(video_studio|ai_generations|drive|images|corp)$/.test(parts[0]) || /\.(png|jpe?g|webp|mp4|json|gz)$/.test(raw);
    if (isStorage) add(storage, parts.join('/'), rel);
    else add(firestore, normalize(parts.map(part => (part === '{uid}' ? '{uid}' : part.startsWith('{') ? '{id}' : part))), rel);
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
// 그뚠뎃 builds REST names that the patterns above miss; windows-paths.mjs traces them with file:line.
console.log(JSON.stringify({ firestore: out(firestore), storage: out(storage), windows: traceWindowsPaths(root) }, null, 1));
