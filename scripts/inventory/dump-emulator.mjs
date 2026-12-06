#!/usr/bin/env node
// Dumps every document an emulator run left behind and reports where synthetic user ids appear.
// Emulator only: refuses any host that is not 127.0.0.1/localhost. Prints no field values, only
// document paths, field names and which fields hold a user id. Output: one JSON file per run.
//
//   node scripts/inventory/dump-emulator.mjs --project <id> --firestore 127.0.0.1:<port> \
//     [--require <database> ...] [--auth 127.0.0.1:<port>] [--storage 127.0.0.1:<port> --bucket <name>] //     --label <run> --out <file.json>
//
// Fails closed: an HTTP error from either database, an Auth/Storage error, or a required database
// (default `pppp`) with no documents exits non-zero after writing the report.
//
// A "user id" is any document id directly under `users/`, any Auth emulator account, and any value
// passed with --uid. Every document whose path or fields contain one of them is reported.
import { mkdir, writeFile } from 'node:fs/promises';
import { dirname } from 'node:path';

const args = Object.fromEntries(process.argv.slice(2).reduce((pairs, value, index, all) => {
  if (value.startsWith('--')) pairs.push([value.slice(2), all[index + 1]?.startsWith('--') ? true : all[index + 1]]);
  return pairs;
}, []));
const extraUids = process.argv.slice(2).flatMap((value, index, all) => (value === '--uid' ? [all[index + 1]] : []));
const requiredArgs = process.argv.slice(2).flatMap((value, index, all) => (value === '--require' ? [all[index + 1]] : []));
// `default` stands for the `(default)` database so the name survives shell quoting.
const required = (requiredArgs.length ? requiredArgs : ['pppp']).map(name => (name === 'default' ? '(default)' : name));
const problems = [];
const local = host => typeof host === 'string' && /^(127\.0\.0\.1|localhost):\d+$/.test(host);
for (const key of ['firestore', 'auth', 'storage']) {
  if (args[key] && !local(args[key])) throw new Error(`--${key} must be a local emulator host`);
}
if (!args.project?.startsWith('demo-')) throw new Error('--project must be a demo- emulator project');
if (!args.out || !args.label) throw new Error('--out and --label are required');

const owner = { Authorization: 'Bearer owner', 'Content-Type': 'application/json' };
async function call(url, init = {}) {
  const response = await fetch(url, { ...init, headers: { ...owner, ...(init.headers ?? {}) } });
  if (!response.ok) throw new Error(`${init.method ?? 'GET'} ${url.replace(/\?.*/, '')} -> HTTP ${response.status}`);
  return response.json();
}

// --- Firestore -------------------------------------------------------------------------------------
async function databases() {
  // The emulator has no database listing; check the two this project uses.
  return ['pppp', '(default)'];
}

async function collectionIds(base, parent) {
  const ids = [];
  let pageToken;
  do {
    const body = JSON.stringify({ pageSize: 300, ...(pageToken ? { pageToken } : {}) });
    const data = await call(`${base}/${parent}:listCollectionIds`, { method: 'POST', body });
    ids.push(...(data.collectionIds ?? []));
    pageToken = data.nextPageToken;
  } while (pageToken);
  return ids;
}

async function documentsIn(base, parent, collection) {
  const docs = [];
  let pageToken;
  do {
    const query = new URLSearchParams({ pageSize: '300', showMissing: 'true' });
    if (pageToken) query.set('pageToken', pageToken);
    const prefix = parent.endsWith('/documents') ? parent : parent;
    const data = await call(`${base}/${prefix}/${collection}?${query}`);
    docs.push(...(data.documents ?? []));
    pageToken = data.nextPageToken;
  } while (pageToken);
  return docs;
}

async function walk(base, root, parent, out) {
  for (const collection of await collectionIds(base, parent)) {
    for (const document of await documentsIn(base, parent, collection)) {
      const relative = document.name.slice(document.name.indexOf('/documents/') + '/documents/'.length);
      out.push({ path: relative, fields: document.fields ?? null, missing: !document.fields && !document.createTime });
      await walk(base, root, `${root}/${relative}`, out);
    }
  }
}

/** Flattens Firestore REST values into [fieldPath, string] pairs (strings only; ids are strings). */
function strings(fields, prefix = '') {
  const pairs = [];
  for (const [key, value] of Object.entries(fields ?? {})) {
    const path = prefix ? `${prefix}.${key}` : key;
    if ('stringValue' in value) pairs.push([path, value.stringValue]);
    else if ('referenceValue' in value) pairs.push([path, value.referenceValue]);
    else if (value.mapValue) pairs.push(...strings(value.mapValue.fields, path));
    else if (value.arrayValue) {
      for (const item of value.arrayValue.values ?? []) {
        if ('stringValue' in item) pairs.push([`${path}[]`, item.stringValue]);
        else if (item.mapValue) pairs.push(...strings(item.mapValue.fields, `${path}[]`));
      }
    }
  }
  return pairs;
}

function topFields(fields) {
  return Object.keys(fields ?? {}).sort();
}

// --- Auth ------------------------------------------------------------------------------------------
async function authAccounts() {
  if (!args.auth) return [];
  const data = await call(`http://${args.auth}/identitytoolkit.googleapis.com/v1/projects/${args.project}/accounts:batchGet?maxResults=1000`);
  return (data.users ?? []).map(user => ({
    uid: user.localId,
    providers: (user.providerUserInfo ?? []).map(info => info.providerId).sort(),
    hasEmail: Boolean(user.email), hasDisplayName: Boolean(user.displayName), hasPhoto: Boolean(user.photoUrl),
    customClaims: user.customAttributes ? Object.keys(JSON.parse(user.customAttributes)).sort() : [],
  }));
}

// --- Storage ---------------------------------------------------------------------------------------
async function storageObjects() {
  if (!args.storage || !args.bucket) return [];
  const names = [];
  let pageToken;
  do {
    const query = new URLSearchParams({ maxResults: '1000' });
    if (pageToken) query.set('pageToken', pageToken);
    const data = await call(`http://${args.storage}/v0/b/${encodeURIComponent(args.bucket)}/o?${query}`);
    names.push(...(data.items ?? []).map(item => item.name));
    pageToken = data.nextPageToken;
  } while (pageToken);
  return names;
}

const accounts = await authAccounts().catch(error => {
  problems.push(`auth: ${error.message}`);
  return [];
});
const documents = [];
const perDatabase = {};
if (args.firestore) {
  for (const database of await databases()) {
    const root = `projects/${args.project}/databases/${database}/documents`;
    const base = `http://${args.firestore}/v1`;
    const found = [];
    try {
      await walk(base, root, root, found);
    } catch (error) {
      perDatabase[database] = `error: ${error.message}`;
      problems.push(`${database}: ${error.message}`);
      continue;
    }
    perDatabase[database] = found.length;
    if (required.includes(database) && found.length === 0) problems.push(`${database}: required database has no documents`);
    documents.push(...found.map(item => ({ ...item, database })));
  }
}
const objects = await storageObjects().catch(error => {
  problems.push(`storage: ${error.message}`);
  return [];
});
if (!args.firestore) problems.push('no --firestore host given');

const uids = new Set([...extraUids, ...accounts.map(account => account.uid)]);
for (const { path } of documents) {
  const match = /^users\/([^/]+)/.exec(path);
  if (match) uids.add(match[1]);
}
const ids = [...uids].filter(uid => uid && uid.length >= 3);
const mentions = text => ids.filter(uid => text.includes(uid));

/** Replaces user ids with {uid} and other document ids with {id}, keeping collection names. */
function template(path) {
  return path.split('/').map((segment, index) => {
    if (index % 2 === 0) return segment;
    if (ids.some(uid => segment === uid)) return '{uid}';
    if (ids.some(uid => segment.includes(uid))) return '{contains-uid}';
    return '{id}';
  }).join('/');
}

const linked = [];
for (const item of documents) {
  const inPath = mentions(item.path).length > 0;
  const uidFields = strings(item.fields).filter(([, value]) => mentions(value).length > 0).map(([field]) => field);
  if (!inPath && uidFields.length === 0) continue;
  linked.push({
    database: item.database,
    template: template(item.path),
    uidInPath: inPath,
    uidFields: [...new Set(uidFields)].sort(),
    fields: topFields(item.fields),
    missingParent: item.missing,
  });
}
const storageLinked = objects.filter(name => mentions(name).length > 0).map(name => name.split('/').map(part => (
  ids.some(uid => part === uid) ? '{uid}' : part
)).join('/'));

const report = {
  label: args.label,
  project: args.project,
  databases: perDatabase,
  totalDocuments: documents.length,
  userIdCount: ids.length,
  auth: accounts.map(({ uid, ...rest }) => ({ ...rest, uidIsSynthetic: ids.includes(uid) })),
  linkedDocuments: linked,
  allTemplates: [...new Set(documents.map(item => `${item.database}:${template(item.path)}`))].sort(),
  storageObjects: objects.length,
  storageLinked: [...new Set(storageLinked)].sort(),
  required,
  problems,
};
await mkdir(dirname(args.out), { recursive: true });
await writeFile(args.out, JSON.stringify(report, null, 1));
console.log(`[${args.label}] ${documents.length} documents (${JSON.stringify(perDatabase)}), ${ids.length} user ids, ` +
  `${linked.length} user-linked documents, ${objects.length} storage objects, ${accounts.length} auth accounts`);
if (problems.length) {
  for (const problem of problems) console.error(`[${args.label}] FAIL ${problem}`);
  process.exitCode = 1;
}
