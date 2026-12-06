import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import path from 'node:path';

const root = process.cwd();

const requiredIndexes = [
  {
    collectionGroup: 'ai_generations',
    queryScope: 'COLLECTION',
    fields: [
      { fieldPath: 'userId', order: 'ASCENDING' },
      { fieldPath: 'createdAt', order: 'DESCENDING' },
    ],
  },
];

function normalizeField(field) {
  return {
    fieldPath: field.fieldPath,
    order: field.order,
    arrayConfig: field.arrayConfig,
  };
}

function hasRequiredIndex(indexes, required) {
  return indexes.some((index) => {
    assert.equal(typeof index.collectionGroup, 'string', 'Firestore index collectionGroup must be a string.');
    assert.equal(typeof index.queryScope, 'string', `Firestore index ${index.collectionGroup} queryScope must be a string.`);
    assert.equal(Array.isArray(index.fields), true, `Firestore index ${index.collectionGroup} fields must be an array.`);

    return (
      index.collectionGroup === required.collectionGroup &&
      index.queryScope === required.queryScope &&
      JSON.stringify(index.fields.map(normalizeField)) === JSON.stringify(required.fields.map(normalizeField))
    );
  });
}

const indexConfig = JSON.parse(await readFile(path.join(root, 'firestore.indexes.json'), 'utf8'));
const indexes = indexConfig.indexes ?? [];
const firebaseConfig = JSON.parse(await readFile(path.join(root, 'firebase.json'), 'utf8'));
const clientFirebaseConfig = await readFile(path.join(root, 'src/firebase/config.ts'), 'utf8');
const functionsFirestoreConfig = await readFile(path.join(root, 'functions/src/firestore.ts'), 'utf8');
const videoStudioService = await readFile(path.join(root, 'src/services/videoStudioService.ts'), 'utf8');

assert.equal(
  firebaseConfig.firestore?.database,
  'pppp',
  'Firestore rules and indexes must target the named database used by the app and Functions.',
);

assert.match(
  clientFirebaseConfig,
  /EXPECTED_FIRESTORE_DATABASE_ID = 'pppp'/,
  'The browser client must use the same named Firestore database as Firebase deployment config.',
);
assert.doesNotMatch(
  clientFirebaseConfig,
  /NEXT_PUBLIC_FIREBASE_DATABASE_ID\s*\|\|\s*['"]\(default\)['"]/,
  'The browser client must never silently fall back to the default Firestore database.',
);
assert.match(
  functionsFirestoreConfig,
  /EXPECTED_FIRESTORE_DATABASE_ID = 'pppp'[\s\S]*configuredDatabaseId !== EXPECTED_FIRESTORE_DATABASE_ID/,
  'Cloud Functions must default to the same named Firestore database.',
);

for (const required of requiredIndexes) {
  assert.equal(
    hasRequiredIndex(indexes, required),
    true,
    `Missing Firestore composite index for ${required.collectionGroup}: ${required.fields
      .map((field) => `${field.fieldPath} ${field.order}`)
      .join(', ')}`,
  );
}

const rules = await readFile(path.join(root, 'firestore.rules'), 'utf8');

assert.match(
  rules,
  /match \/ai_generations\/\{imageId\}\s*\{\s*allow read: if isAdmin\(\) \|\| ownsExistingUserId\(\);\s*allow delete: if \(isAdmin\(\) \|\| ownsExistingUserId\(\)\) && ownerWritable\(resource\.data, 'userId'\);\s*allow update: if \(isAdmin\(\) \|\| \(ownsExistingUserId\(\) && ownsIncomingUserId\(\)\)\) &&\s*ownerWritable\(resource\.data, 'userId'\) && ownerWritable\(request\.resource\.data, 'userId'\);\s*allow create: if \(isAdmin\(\) \|\| ownsIncomingUserId\(\)\) && ownerWritable\(request\.resource\.data, 'userId'\);/s,
  'ai_generations reads and deletes must stay owner-scoped and updates must preserve ownership.',
);

for (const collectionName of ['video_studio_projects', 'video_studio_clips', 'ai_generations', 'bookmarks', 'categories']) {
  assert.match(
    rules,
    new RegExp(`match \\/${collectionName}\\/\\{[^}]+\\}\\s*\\{[\\s\\S]*?allow update: if \\(isAdmin\\(\\) \\|\\| \\(ownsExistingUserId\\(\\) && ownsIncomingUserId\\(\\)\\)\\) &&\\s*ownerWritable\\(resource\\.data, 'userId'\\)`),
    `${collectionName} updates must not transfer documents into another user's namespace.`,
  );
}
assert.match(
  rules,
  /match \/driveItems\/\{itemId\}[\s\S]*request\.resource\.data\.ownerId == resource\.data\.ownerId/,
  'driveItems updates must preserve ownerId.',
);

assert.doesNotMatch(
  rules,
  /match \/ai_generations\/\{imageId\}\s*\{\s*allow read: if signedIn\(\);/s,
  'ai_generations must not allow every signed-in user to read every generation document.',
);

assert.match(
  rules,
  /match \/video_studio_jobs\/\{jobId\}\s*\{\s*allow read: if isAdmin\(\) \|\| ownsExistingUserId\(\);\s*(?:\/\/[^\n]*\s*)*allow create: if isAdmin\(\) && ownerWritable\(request\.resource\.data, 'userId'\);\s*allow update: if isAdmin\(\) && [^;]*;\s*allow delete: if isAdmin\(\) && ownerWritable\(resource\.data, 'userId'\);/,
  'Paid video jobs must be readable by their owner but writable only through privileged server routes.',
);
assert.doesNotMatch(
  videoStudioService,
  /async (createJob|updateJob)\(/,
  'The browser service must not expose direct Firestore writes for paid video jobs.',
);

for (const collectionName of ['managedArtifacts', 'managedArtifactContents', 'managedArtifactPaths']) {
  assert.match(
    rules,
    new RegExp(`match \\/${collectionName}\\/\\{[^}]+\\}`),
    `Missing explicit Firestore rules for ${collectionName}.`,
  );
  assert.equal(
    rules.includes(`collection != '${collectionName}'`),
    true,
    `The broad admin write fallback must exclude ${collectionName} so its validation rules remain effective.`,
  );
}

// Account deletion jobs, records and emulator fault switches are written only by Functions (docs/account-deletion.md).
const broadCollectionRule = rules.slice(rules.indexOf('match /{collection}/{document=**}'));
for (const collectionName of ['accountDeletions', 'accountDeletionRecords', 'accountDeletionTestFaults', 'accountDeletionLocks']) {
  assert.match(
    rules,
    new RegExp(`match \\/${collectionName}\\/\\{document=\\*\\*\\}\\s*\\{\\s*allow read, write: if false;`),
    `${collectionName} must be closed to every client, including admins.`,
  );
  assert.equal(
    (broadCollectionRule.match(new RegExp(`collection != '${collectionName}'`, 'g')) || []).length,
    2,
    `The broad admin read and write fallbacks must both exclude ${collectionName}.`,
  );
}
assert.match(
  rules,
  /match \/aiCostLedger\/\{document=\*\*\}\s*\{\s*allow read: if isAdmin\(\);\s*allow write: if false;/,
  'The anonymized AI cost ledger is written only by Functions and read only by admins.',
);
assert.ok(broadCollectionRule.includes("collection != 'aiCostLedger'"), 'The broad admin write fallback must exclude aiCostLedger.');
// Account deletion write lock: every client write of a user's data checks it (functions/src/accountDeletionLock.ts).
const usersBlock = rules.slice(rules.indexOf('match /users/{userId} {'), rules.indexOf('match /driveItems/{itemId} {'));
// Deletes in the devices subtree are exempt (firestore.rules: a delete cannot bring data back; device removal batches).
const devicesBegin = usersBlock.indexOf('match /devices/{deviceId} {');
const devicesEnd = usersBlock.indexOf('// Account theme default for 그뚠 widgets.');
for (const match of usersBlock.matchAll(/allow [^:]*\b(?:write|create|update|delete)\b[^:]*:[^;]*;/g)) {
  const statement = match[0];
  if (/:\s*if false;$/.test(statement)) continue;
  if (/^allow delete:/.test(statement) && match.index > devicesBegin && match.index < devicesEnd) continue;
  assert.match(statement, /geuttunWritable\(userId\)|accountWritable\(userId\)/, 'Every users/{uid} write checks the deletion lock: ' + statement.slice(0, 120));
}
for (const name of ['driveItems', 'video_studio_projects', 'video_studio_clips', 'video_studio_jobs', 'ai_generations', 'bookmarks', 'categories']) {
  const begin = rules.indexOf(`match /${name}/{`);
  const block = rules.slice(begin, rules.indexOf('\n    }', begin));
  const writes = block.match(/allow [^:]*\b(?:create|update|delete)\b[^:]*:[^;]*;/g) ?? [];
  assert.ok(writes.length > 0, `${name} has write rules`);
  // The owner's lock, so an admin cannot write into an account being deleted either.
  for (const statement of writes) assert.match(statement, /ownerWritable\((?:request\.)?resource\.data, '(?:userId|ownerId)'\)/, `${name} writes check the owner's deletion lock`);
  assert.ok(broadCollectionRule.includes(`collection != '${name}'`), `The broad admin write fallback must exclude ${name} so its lock applies to admins.`);
}
// The 그뚠 fields of the user document are closed during a 그뚠-only deletion, the rest of the document is not; their
// writes also name the current 그뚠 reset generation (docs/account-deletion-device-contract.md 4.2).
assert.match(rules, /allow update: if \(isOwner\(userId\) \|\| isAdmin\(\)\) && accountWritable\(userId\) &&\s*\(!request\.resource\.data\.diff\(resource\.data\)\.affectedKeys\(\)\.hasAny\(geuttunUserFields\(\)\) \|\|\s*\(geuttunWritable\(userId\) && geuttunGenCurrent\(userId, request\.resource\.data\)\)\);/,
  'users/{uid} updates of 그뚠 fields check the 그뚠 lock and the reset generation.');
assert.match(rules, /allow create: if \(isOwner\(userId\) \|\| isAdmin\(\)\) && accountWritable\(userId\) &&\s*\(!request\.resource\.data\.keys\(\)\.hasAny\(geuttunUserFields\(\)\) \|\|\s*\(geuttunWritable\(userId\) && geuttunGenCurrent\(userId, request\.resource\.data\)\)\);/,
  'users/{uid} creates with 그뚠 fields check the 그뚠 lock and the reset generation.');

assert.match(
  rules,
  /match \/accountState\/\{stateId\}\s*\{\s*allow read: if isOwner\(userId\);\s*allow write: if false;/,
  'users/{uid}/accountState is written only by the deletion function and read only by its owner.',
);

for (const collectionName of ['users', 'openrouter_usage']) {
  assert.equal(
    rules.includes(`collection != '${collectionName}'`),
    true,
    `The broad admin write fallback must exclude ${collectionName}.`,
  );
}

assert.doesNotMatch(
  rules,
  /match \/\{document=\*\*\}\s*\{\s*allow read: if isAdmin\(\);\s*allow write: if isAdmin\(\);/s,
  'An unconditional recursive admin write fallback would bypass managed artifact validation.',
);

const broadUserSubcollectionRule = rules.match(
  /match \/\{collectionId\}\/\{document=\*\*\}\s*\{([\s\S]*?)\n\s*\}/,
)?.[1];

assert.ok(
  broadUserSubcollectionRule,
  'The broad user subcollection rule must remain explicit and auditable.',
);
assert.match(
  broadUserSubcollectionRule,
  /collectionId\s*!=\s*'storyboardArtifactCleanupCandidates'/,
  'The broad user subcollection rule must exclude server-owned storyboard cleanup candidates.',
);
assert.match(
  rules,
  /function isRetiredUserProgramCollection\(collectionId\)[\s\S]*!isRetiredUserProgramCollection\(collectionId\)/,
  'Retired user program collections must not fall through to broad owner writes.',
);
assert.match(
  rules,
  /function isRetiredServerProgramCollection\(collection\)[\s\S]*!isRetiredServerProgramCollection\(collection\)/,
  'Retired server program collections must not fall through to broad admin writes.',
);

console.log(`Firestore boundary verification passed (${requiredIndexes.length} composite indexes and managed artifact rules checked)`);
