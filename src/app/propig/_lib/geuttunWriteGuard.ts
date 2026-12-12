// Page generation fence for 그뚠 writes (docs/account-deletion-device-contract.md 2.2 and 4.2, web and the Android app's
// screens). Everything a page holds in memory for an account was loaded under the reset generation this page had when
// that account signed in here (the page generation). Once a newer 그뚠 reset is known to this browser (this tab applied
// it, another tab recorded it in localStorage, or the marker listener saw it), the page is stale for that account:
// - every write to 그뚠 server data from this page is refused (src/lib/geuttunFirestore.ts checks each write's path);
// - every edit queued from this page is pinned to the old page generation, so it is never uploaded (journals);
// - local copies only this device keeps are written to their held keys instead (geuttunLocalData.setDeviceLocal).
// A reload starts a fresh page that pins the new generation. The fence is on only where the device account watch runs
// (not the Windows desktop documents, whose journals pin each edit themselves).
//
// No imports from the reset guard or the local data module: both import this one.

const seenKey = (uid: string) => `geuttun-reset-seen:v1:${encodeURIComponent(uid)}`;
/** The localStorage key of the reset generation this browser applied for [uid]: other tabs see its storage event. */
export const resetSeenKey = seenKey;

/** A newer reset than this browser (or this page) applied: the write that found it must not happen. */
export class GeuttunResetPending extends Error {
  constructor(public readonly resetAt: number) {
    super('그뚠 데이터가 지워져 이전 작업을 보내지 않습니다.');
    this.name = 'GeuttunResetPending';
  }
}

/** The reset generation this browser applied for [uid] (localStorage, shared by tabs), or null. */
export function readSeen(uid: string): number | null {
  try {
    const value = Number(localStorage.getItem(seenKey(uid)));
    return Number.isFinite(value) && value > 0 ? value : null;
  } catch {
    return null;
  }
}

let fenceOn = false;
const pins = new Map<string, number | null>();
const known = new Map<string, number>();
const listeners = new Set<(uid: string) => void>();

/** Turns the fence on for this page (deviceAccountWatch, once per page). */
export function enablePageFence() {
  fenceOn = true;
}

export const pageFenceEnabled = () => fenceOn;

/** Pins [uid]'s page generation now, if not pinned yet (at the account's first auth state in this page). */
export function pinPage(uid: string) {
  if (!pins.has(uid)) pins.set(uid, readSeen(uid));
}

/** The generation this page's data of [uid] was loaded under (pinned on first use). */
export function pageGeneration(uid: string): number | null {
  pinPage(uid);
  return pins.get(uid) ?? null;
}

/** A reset this page learnt about (marker listener, a reset check, a refused write). */
export function noteKnownReset(uid: string, resetAt: number) {
  if (!(resetAt > 0) || resetAt <= (known.get(uid) ?? 0)) return;
  known.set(uid, resetAt);
  for (const listener of listeners) listener(uid);
}

const appliedListeners = new Set<(uid: string) => void>();

/**
 * This tab finished applying a reset of [uid]: its copies are sorted and the applied generation is recorded (or its
 * record failed and only this page knows it). Screens drop what they show from before it (useStickyNotes). Other tabs
 * learn it from the storage event of [resetSeenKey].
 */
export function noteResetApplied(uid: string) {
  for (const listener of appliedListeners) listener(uid);
}

export function onResetApplied(listener: (uid: string) => void) {
  appliedListeners.add(listener);
  return () => { appliedListeners.delete(listener); };
}

export function onKnownReset(listener: (uid: string) => void) {
  listeners.add(listener);
  return () => { listeners.delete(listener); };
}

/** The newest reset of [uid] this page knows (its own knowledge or what another tab applied), or null. */
export function newestKnownReset(uid: string): number | null {
  const newest = Math.max(known.get(uid) ?? 0, readSeen(uid) ?? 0);
  return newest > 0 ? newest : null;
}

/** Whether this page's data of [uid] predates a reset it knows about. Always false while the fence is off. */
export function pageIsStale(uid: string): boolean {
  if (!fenceOn) return false;
  const newest = newestKnownReset(uid);
  const pinned = pageGeneration(uid);
  return newest !== null && (pinned === null || newest > pinned);
}

/** Throws GeuttunResetPending when this page is stale for [uid]. */
export function assertFreshPage(uid: string) {
  if (pageIsStale(uid)) throw new GeuttunResetPending(newestKnownReset(uid)!);
}

/**
 * The 그뚠 collections under `users/{uid}` (functions/src/shared/accountDeletionCatalog.ts GEUTTUN_USER_COLLECTIONS;
 * scripts/verify-geuttun-write-guard.mjs checks the two lists match).
 */
export const GEUTTUN_COLLECTIONS = new Set([
  'habitTracker', 'todoListTasks', 'todoListCategories', 'todoWidgetSync', 'stickyNotes', 'memoNotifications', 'devices',
  'geuttunPresets', 'geuttunSettings', 'pushTargets', 'geuttunWidgetReceipts', 'pcWidgetSettings', 'pcWidgetDevices',
  'bucketListItems', 'bucketListCategories', 'propigStore', 'propigCalculator', 'marketAccount',
]);
/** 그뚠 fields on the `users/{uid}` document itself (GEUTTUN_USER_ROOT_FIELDS). */
export const GEUTTUN_USER_FIELDS = ['stickyNotesTagColors', 'memoCategoryNames', 'geuttunGen', 'geuttunGenAt'];

/**
 * The 그뚠 collections whose creates and updates firestore.rules checks against the account's reset generation
 * (geuttunGenCurrent: the `geuttunUserCollections()` list, `geuttunSettings` and `geuttunPresets`;
 * scripts/verify-geuttun-write-guard.mjs checks the lists match). Every such write carries [GENERATION_FIELD] and
 * [GENERATION_AT_FIELD] (src/lib/geuttunFirestore.ts). Not here: `devices`, `pushTargets` (a live device's own
 * registration), `memoNotifications` (server-made, only `readAt` is written), `marketAccount` (server only).
 */
export const GEUTTUN_GENERATION_COLLECTIONS = new Set([
  'habitTracker', 'todoListTasks', 'todoListCategories', 'todoWidgetSync', 'stickyNotes', 'geuttunWidgetReceipts',
  'pcWidgetSettings', 'pcWidgetDevices', 'bucketListItems', 'bucketListCategories', 'propigStore', 'propigCalculator',
  'geuttunSettings', 'geuttunPresets',
]);
export const GENERATION_FIELD = 'geuttunGen';
export const GENERATION_AT_FIELD = 'geuttunGenAt';
/** The 그뚠 user fields whose writes carry the generation (the generation fields themselves are in GEUTTUN_USER_FIELDS). */
const GENERATION_USER_FIELDS = ['stickyNotesTagColors', 'memoCategoryNames'];

const rootField = (field: unknown) => (typeof field === 'string' ? field.split('.')[0] : null);

/**
 * The account whose reset generation a write to the document [path] must carry, or null. [fields] are the written
 * field names (object keys, or the field paths of an update's argument list); on `users/{uid}` only a write of a 그뚠
 * field counts.
 */
export function generationOwner(path: string, fields: readonly unknown[]): string | null {
  const parts = path.split('/');
  if (parts[0] !== 'users' || !parts[1]) return null;
  if (parts.length >= 3) return GEUTTUN_GENERATION_COLLECTIONS.has(parts[2]) ? parts[1] : null;
  return fields.some(field => GENERATION_USER_FIELDS.includes(rootField(field) ?? '')) ? parts[1] : null;
}

/**
 * The generation this page's (or, with the fence off, this browser's) writes of [uid] are made under: the reset its data
 * was loaded after, in milliseconds, or 0 before any reset. The server refuses a write whose generation is not the
 * account's current one (firestore.rules geuttunGenCurrent).
 */
export function writeGeneration(uid: string): number {
  return (fenceOn ? pageGeneration(uid) : readSeen(uid)) ?? 0;
}

const GENERATION_SUFFIX = /_r\d+$/;
const MAX_ID = 128;

/**
 * [id] moved into reset generation [generation] (> 0): `<id without an earlier _r<n>>_r<generation>`, at most 128
 * characters of `A–Z a–z 0–9 _ -` when [id] is (the memo IDs 그뚠뎃 accepts, `MemoWindowTarget.IsValidId`). An ID that
 * ends with `_r<G>` is only ever made in generation G, so it can never be an ID from before that reset.
 */
export function generationId(id: string, generation: number): string {
  if (!(generation > 0)) return id;
  const suffix = `_r${generation}`;
  const base = id.replace(GENERATION_SUFFIX, '');
  return base.slice(0, MAX_ID - suffix.length) + suffix;
}

/**
 * The ID a document of [uid] gets when this page writes it again from a copy (a memo's undo or import). A delete carries
 * no generation (contract 4.2 '서버의 세대 확인'), so a delete queued before a reset would remove a document that is
 * written again under its old ID after the reset. [from] is the generation the copy was taken in (a memo deleted in this
 * page), or undefined when unknown (a copy kept in this browser). In the same generation the ID stays (an undo keeps the
 * memo other devices know); a copy from another or an unknown generation moves into this one ([generationId]: two tabs
 * importing the same copy write one document). Before any reset the ID stays as it is.
 */
export function rewriteId(uid: string, id: string, from?: number): string {
  const generation = writeGeneration(uid);
  if (!(generation > 0) || from === generation) return id;
  return generationId(id, generation);
}

/**
 * The account a write to [path] (a document or collection path) is 그뚠 data of, or null. A write to the `users/{uid}`
 * document counts only when [data] sets a 그뚠 field.
 */
export function geuttunPathOwner(path: string, data?: unknown): string | null {
  const parts = path.split('/');
  if (parts[0] !== 'users' || !parts[1]) return null;
  if (parts.length >= 3) return GEUTTUN_COLLECTIONS.has(parts[2]) ? parts[1] : null;
  if (!data || typeof data !== 'object') return null;
  return Object.keys(data as object).some(key => GEUTTUN_USER_FIELDS.some(field => key === field || key.startsWith(field + '.')))
    ? parts[1] : null;
}

/** Test seam: forgets pins and known resets (a new page). */
export function resetPageFenceForTests() {
  pins.clear();
  known.clear();
  fenceOn = false;
}

/**
 * Inside a transaction: [markerResetAt] is the account's reset marker read in that transaction. A newer reset than this
 * page's generation refuses the transaction (and is remembered). No-op while the fence is off.
 */
export function assertMarkerForPage(uid: string, markerResetAt: unknown) {
  if (!fenceOn) return;
  const candidate = markerResetAt as { toMillis?: () => number } | null | undefined;
  const resetAt = typeof candidate?.toMillis === 'function' ? candidate.toMillis() : NaN;
  if (Number.isFinite(resetAt) && resetAt > 0) noteKnownReset(uid, resetAt);
  assertFreshPage(uid);
}
