import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';

const readSource = (relativePath) =>
  readFile(new URL(`../${relativePath}`, import.meta.url), 'utf8');

const [
  accessHook,
  nextAdminCheck,
  functionsAdminCheck,
  stickyNotes,
  systemContext,
  systemSettingsPage,
  sidebar,
  generateVideo,
  generateProjectBoard,
] = await Promise.all([
  readSource('src/hooks/useCurrentUserAccess.ts'),
  readSource('src/app/api/admin/check/route.ts'),
  readSource('functions/src/api/adminCheck.ts'),
  readSource('src/hooks/useStickyNotes.ts'),
  readSource('src/contexts/SystemContext.tsx'),
  readSource('src/app/admin/system-settings/page.tsx'),
  readSource('src/components/Sidebar.tsx'),
  readSource('src/app/api/generate-video/route.ts'),
  readSource('src/app/api/generate-project-board-content/route.ts'),
]);

assert.match(
  accessHook,
  /const role = hasAdminAuthority\s*\? 'admin'\s*:\s*normalizeRole\(/,
  'Client access resolution must not let stale stored roles downgrade administrators.',
);
assert.match(nextAdminCheck, /const role = authResult\.role;/);
assert.match(nextAdminCheck, /const permissions = authResult\.permissions;/);
assert.match(nextAdminCheck, /canWriteFirestore: true/);
assert.match(functionsAdminCheck, /const role: ManagedUserRole = 'admin';/);
assert.match(functionsAdminCheck, /const permissions = allPermissions\(\);/);
assert.match(functionsAdminCheck, /canWriteFirestore: true/);
assert.doesNotMatch(functionsAdminCheck, /Invalid auth token\. Detail:/);

assert.doesNotMatch(stickyNotes, /withConverter\(stickyNoteConverter\)/);
assert.doesNotMatch(stickyNotes, /throw new Error\(["']Invalid Note Data["']\)/);
assert.match(stickyNotes, /parseFirestoreStickyNote[\s\S]*return null;/);
// The memo store is validated when it loads; the one-time import reads this account's store then and uploads only rows
// that pass the memo schema one by one (readStoredNotes) and belong to the generation (Codex review of 4809ff1).
assert.match(stickyNotes, /StickyNotesLocalStateV1Schema\.safeParse\(parsedJson\)/);
assert.match(stickyNotes, /const storedNotes = \(\) => stored \?\?= readStoredNotes\(window\.localStorage\.getItem\(getStorageKey\(uid\)\)\)\s*\.filter\(note => inGeneration\(note, generation\)\)/);
assert.match(stickyNotes, /const importable = ownPartialsOnly \? storedNotes\(\)\.filter\(note => !partial\.has\(note\.id\)\) : \[\];/);
// Last safety net: a memo of the generation the server never listed goes to the recovery copy before it leaves the list.
assert.match(stickyNotes, /keepUnsentCopy\(uid, getStorageKey\(uid\), unsent\);/);
assert.match(stickyNotes, /const note = StickyNoteSchema\.safeParse\(row\);/);
// Invalid documents are skipped and valid ones kept; documents of another 그뚠 reset generation are left out too
// (inGeneration, docs/memo-performance.md 0.1).
assert.match(stickyNotes, /function readStickyNotes\(snapshot: QuerySnapshot, generation: number \| null\)[\s\S]*?if \(note && inGeneration\(note, generation\)\) notes\.push\(note\);[\s\S]*?return notes;/);
assert.equal(
  [...stickyNotes.matchAll(/readStickyNotes\(snapshot, /g)].length,
  2,
  'Web and desktop memo subscriptions must both skip invalid documents while retaining valid ones.',
);

assert.match(systemContext, /onSnapshot\([\s\S]*Subscription failed[\s\S]*setLoading\(false\)/);
assert.match(systemContext, /retry: \(\) => void/);
assert.match(systemSettingsPage, /useCurrentUserAccess\(\)/);
assert.match(systemSettingsPage, /if \(!currentUser\)/);
assert.match(systemSettingsPage, /if \(access\.role !== 'admin'\)/);
assert.match(systemSettingsPage, /<AccessCard role="status" aria-live="polite">/);
assert.match(
  sidebar,
  /\{hasSub && !usesPopover && isOpen && \(/,
  'Only an expanded inline submenu may add links to the keyboard tab order.',
);
assert.match(
  sidebar,
  /\{isDesktopTop && isPopoverOpen && menuPopover\}/,
  'Only the open top submenu may add links to the keyboard tab order.',
);

for (const source of [generateVideo, generateProjectBoard]) {
  assert.match(source, /req\.json\(\)\.catch\(\(\) => null\)/);
}
assert.doesNotMatch(generateVideo, /details:\s*rawMessage/);
assert.doesNotMatch(
  generateProjectBoard,
  /error:\s*error instanceof Error \? error\.message/,
);

console.log('Access and data resilience contracts verified.');
