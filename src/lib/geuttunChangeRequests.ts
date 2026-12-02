// Stage 4 change requests (schemaVersion 2): users/{uid}/devices/{deviceId}/changeRequests/{id}.
// The device owns its layout. The web only asks; the device applies and reports the result.
// Each target (the device, or one widget) has a slot document, changeSlots/{device|widget-<id>},
// naming its newest request so a target never has two open requests.
// Contract: docs/geuttun-3device-widget-plan.md. Rules: firestore.rules (match /changeRequests, /changeSlots).
import {
  collection,
  doc,
  onSnapshot,
  orderBy,
  query,
  runTransaction,
  serverTimestamp,
  type DocumentData,
  type DocumentReference,
  type Firestore,
  type Timestamp,
  type Transaction,
  type WriteBatch,
} from 'firebase/firestore';
import { isGeuttunAccentId, isGeuttunThemeId, type GeuttunThemeChoice, type GeuttunThemeId } from './geuttunTheme';

export const CHANGE_REQUEST_SCHEMA_VERSION = 2;
export const CHANGE_REQUEST_TTL_MS = 7 * 24 * 60 * 60 * 1000;
export const CHANGE_REQUEST_REASON_DETAIL_MAX = 200;

export type ChangeRequestTarget = 'widget' | 'device';
export type ChangeRequestStatus = 'pending' | 'applying' | 'applied' | 'rejected' | 'expired' | 'replaced';
export type ChangeRequestRejectReason = 'conflict' | 'locked' | 'unsupported' | 'invalid';
export type ChangeRequestReason = ChangeRequestRejectReason | 'expired';

/** Open requests hold their target's slot. */
export const OPEN_CHANGE_REQUEST_STATUSES: readonly ChangeRequestStatus[] = ['pending', 'applying'];

/** Widget placement and option fields a request may change. Android accepts only items, themeOverride and opacity. */
export interface WidgetChanges {
  monitor?: string | null;
  x?: number;
  y?: number;
  width?: number;
  height?: number;
  layer?: 'desktop' | 'topmost';
  locked?: boolean;
  opacity?: number;
  scale?: number;
  items?: string[];
  /** null clears the widget override; a null key inside returns that key to the inherited value. */
  themeOverride?: GeuttunThemeChoice | null;
}

export const ANDROID_WIDGET_CHANGE_KEYS: readonly (keyof WidgetChanges)[] = ['items', 'themeOverride', 'opacity'];

/**
 * Android widget `items`: the sections a widget shows, from a fixed vocabulary per widget kind.
 * Kinds not listed have no optional sections and accept only an empty list. 그뚠앱 reports and
 * applies exactly these tokens (`AndroidWidgetContract` in android/…/widget/RemoteSettings.kt);
 * any other token is rejected as `invalid`.
 */
export const ANDROID_WIDGET_ITEMS: Readonly<Record<string, readonly string[]>> = {
  summary: ['todo', 'habit'],
  clock: ['date', 'weather', 'forecast'],
};

/** Labels for the Android section tokens shown by the control tower. */
export const ANDROID_WIDGET_ITEM_LABELS: Readonly<Record<string, string>> = {
  todo: '할 일',
  habit: '습관',
  date: '날짜',
  weather: '날씨',
  forecast: '시간별 예보',
};

export function androidWidgetItems(kind: string): readonly string[] {
  return ANDROID_WIDGET_ITEMS[kind] ?? [];
}

/** Widget opacity each device kind can draw. The contract range is 10–100; Android widgets start at 40. */
export const WIDGET_OPACITY_RANGE: Readonly<Record<'windows' | 'android', { min: number; max: number }>> = {
  windows: { min: 10, max: 100 },
  android: { min: 40, max: 100 },
};

/** reasonDetail 그뚠앱 writes when it rejects an opacity below its range. */
export const ANDROID_OPACITY_REJECT_DETAIL = 'Android 위젯은 40~100%';

/**
 * Why 그뚠앱 would reject these widget changes, or null when it can apply them. Mirrors the app's
 * checks so the control tower and the checks agree: position and size are `unsupported`; an item
 * outside the kind's vocabulary or an opacity below 40 is `invalid`.
 */
export function androidWidgetChangeProblem(
  kind: string,
  changes: WidgetChanges,
): { reason: 'unsupported' | 'invalid'; field: string } | null {
  const unsupported = unsupportedOnAndroid(changes);
  if (unsupported.length) return { reason: 'unsupported', field: unsupported[0] };
  if (changes.items !== undefined) {
    const allowed = androidWidgetItems(kind);
    if (!changes.items.every(item => allowed.includes(item)) || new Set(changes.items).size !== changes.items.length) {
      return { reason: 'invalid', field: 'items' };
    }
  }
  if (changes.opacity !== undefined && (changes.opacity < WIDGET_OPACITY_RANGE.android.min || changes.opacity > WIDGET_OPACITY_RANGE.android.max)) {
    return { reason: 'invalid', field: 'opacity' };
  }
  return null;
}

/**
 * Capability a device reports once it stores widget theme overrides (schemaVersion 2 copies).
 * Stage-1 그뚠뎃 rewrites whole widget copies with an empty override, so the web sends
 * `themeOverride` requests only to devices that report this.
 */
export const WIDGET_THEME_CAPABILITY = 'widget-theme';

export function canRequestWidgetTheme(capabilities: readonly string[]): boolean {
  return capabilities.includes(WIDGET_THEME_CAPABILITY);
}

/**
 * Device-level settings. presetId, presetGeneration and presetVersion always travel together and
 * pin the exact preset the web showed (a preset recreated under the same id has a new generation);
 * all three null clear the preset.
 */
export interface DeviceChanges {
  theme?: GeuttunThemeId | null;
  accent?: string | null;
  presetId?: string | null;
  presetGeneration?: string | null;
  presetVersion?: number | null;
}

export type ChangeRequestInput =
  | { target: 'widget'; widgetId: string; baseVersion: number; changes: WidgetChanges }
  | { target: 'device'; baseVersion: number; changes: DeviceChanges };

export interface ChangeRequestRecord {
  id: string;
  schemaVersion: number;
  target: ChangeRequestTarget;
  widgetId: string | null;
  baseVersion: number;
  changes: Record<string, unknown>;
  status: ChangeRequestStatus;
  requestedAt: Date | null;
  startedAt: Date | null;
  resolvedAt: Date | null;
  reason: ChangeRequestReason | null;
  reasonDetail: string | null;
  appliedVersion: number | null;
  replacedBy: string | null;
}

const WIDGET_ID = /^[a-z0-9][a-z0-9-]{0,63}$/;
const REQUEST_ID = /^[A-Za-z0-9_-]{1,64}$/;
const PRESET_ID = /^[A-Za-z0-9_-]{1,64}$/;
const MONITOR = /^[A-Za-z0-9_.-]{1,64}$/;
const TOKEN = /^[a-z0-9][a-z0-9._-]{0,63}$/;
const WIDGET_KEYS = ['monitor', 'x', 'y', 'width', 'height', 'layer', 'locked', 'opacity', 'scale', 'items', 'themeOverride'];
const DEVICE_KEYS = ['theme', 'accent', 'presetId', 'presetGeneration', 'presetVersion'];
const PRESET_GENERATION = /^[A-Za-z0-9_-]{16,64}$/;
const STATUSES: readonly ChangeRequestStatus[] = ['pending', 'applying', 'applied', 'rejected', 'expired', 'replaced'];
const REASONS: readonly ChangeRequestReason[] = ['conflict', 'locked', 'unsupported', 'invalid', 'expired'];

export class ChangeRequestBusyError extends Error {
  constructor(readonly requestId: string) {
    super('기기가 이전 요청을 적용하고 있습니다. 끝난 뒤 다시 요청해 주세요.');
    this.name = 'ChangeRequestBusyError';
  }
}

/**
 * When the web and a device write the same request at once, the loser's commit is checked by the
 * rules against the winner's state and fails with permission-denied (rules run before the
 * transaction's read-version check). Running the transaction again reads the new state, so the
 * caller decides on what really happened. A denial that persists is a real rules rejection.
 */
async function retryAfterRace<T>(run: () => Promise<T>, attempts = 3): Promise<T> {
  for (let attempt = 1; ; attempt += 1) {
    try {
      return await run();
    } catch (error) {
      const code = (error as { code?: string }).code;
      if (code !== 'permission-denied' || attempt >= attempts) throw error;
    }
  }
}

export function changeSlotId(target: { target: 'device' } | { target: 'widget'; widgetId: string }): string {
  return target.target === 'device' ? 'device' : `widget-${target.widgetId}`;
}

const isFiniteNumber = (value: unknown): value is number => typeof value === 'number' && Number.isFinite(value);
const isInt = (value: unknown): value is number => Number.isInteger(value);
const inRange = (value: unknown, min: number, max: number) => isFiniteNumber(value) && value >= min && value <= max;

function themeChoiceProblem(value: unknown): string | null {
  if (value === null) return null;
  if (typeof value !== 'object' || Array.isArray(value)) return 'themeOverride';
  const entries = Object.entries(value as Record<string, unknown>);
  if (entries.length === 0) return 'themeOverride';
  for (const [key, entry] of entries) {
    if (key === 'theme' && (entry === null || isGeuttunThemeId(entry))) continue;
    if (key === 'accent' && (entry === null || isGeuttunAccentId(entry))) continue;
    return `themeOverride.${key}`;
  }
  return null;
}

function widgetChangeProblem(key: string, value: unknown): boolean {
  switch (key) {
    case 'monitor': return !(value === null || (typeof value === 'string' && MONITOR.test(value)));
    case 'x':
    case 'y': return !inRange(value, -100000, 100000);
    case 'width':
    case 'height': return !(inRange(value, 0, 20000) && (value as number) > 0);
    case 'layer': return value !== 'desktop' && value !== 'topmost';
    case 'locked': return typeof value !== 'boolean';
    case 'opacity': return !(isInt(value) && inRange(value, 10, 100));
    case 'scale': return !(isInt(value) && inRange(value, 25, 400));
    case 'items': return !(Array.isArray(value) && value.length <= 32 && value.every(item => typeof item === 'string' && TOKEN.test(item)));
    case 'themeOverride': return themeChoiceProblem(value) != null;
    default: return true;
  }
}

/**
 * Mirrors the create checks in firestore.rules (except the preset version, which the rules read
 * from geuttunPresets). Returns the first offending field, or null.
 */
export function changeRequestInputProblem(input: ChangeRequestInput): string | null {
  if (!isInt(input.baseVersion) || input.baseVersion < 0) return 'baseVersion';
  const changes = input.changes as Record<string, unknown>;
  const keys = Object.keys(changes).filter(key => changes[key] !== undefined);
  if (keys.length === 0) return 'changes';
  if (input.target === 'widget') {
    if (!WIDGET_ID.test(input.widgetId)) return 'widgetId';
    return keys.find(key => !WIDGET_KEYS.includes(key) || widgetChangeProblem(key, changes[key])) ?? null;
  }
  if (input.target !== 'device') return 'target';
  const unknown = keys.find(key => !DEVICE_KEYS.includes(key));
  if (unknown) return unknown;
  if ('theme' in changes && changes.theme !== undefined && changes.theme !== null && !isGeuttunThemeId(changes.theme)) return 'theme';
  if ('accent' in changes && changes.accent !== undefined && changes.accent !== null && !isGeuttunAccentId(changes.accent)) return 'accent';
  const hasPresetId = changes.presetId !== undefined;
  if (hasPresetId !== (changes.presetVersion !== undefined)) return 'presetVersion';
  if (hasPresetId !== (changes.presetGeneration !== undefined)) return 'presetGeneration';
  if (hasPresetId && !(changes.presetId === null && changes.presetVersion === null && changes.presetGeneration === null)) {
    if (typeof changes.presetId !== 'string' || !PRESET_ID.test(changes.presetId)) return 'presetId';
    if (typeof changes.presetGeneration !== 'string' || !PRESET_GENERATION.test(changes.presetGeneration)) return 'presetGeneration';
    if (!isInt(changes.presetVersion) || (changes.presetVersion as number) < 1) return 'presetVersion';
  }
  return null;
}

/** Android places its widgets through the launcher, so position and size requests are unsupported there. */
export function unsupportedOnAndroid(changes: WidgetChanges): string[] {
  return Object.keys(changes).filter(key => (changes as Record<string, unknown>)[key] !== undefined &&
    !(ANDROID_WIDGET_CHANGE_KEYS as readonly string[]).includes(key));
}

function toDate(value: unknown): Date | null {
  if (value && typeof value === 'object' && 'toDate' in value && typeof (value as Timestamp).toDate === 'function') {
    return (value as Timestamp).toDate();
  }
  return null;
}

/** The time a request stops being applicable (server requestedAt + 7 days). */
export function changeRequestExpiresAt(requestedAt: Date): Date {
  return new Date(requestedAt.getTime() + CHANGE_REQUEST_TTL_MS);
}

/**
 * True when a request is expired or is still pending past its 7 days. The web shows the latter as
 * expired before a device marks it. Only pending requests expire: a request the device already
 * started (`applying`) is finished by the device, even after a restart past 7 days.
 */
export function isChangeRequestExpired(record: Pick<ChangeRequestRecord, 'status' | 'requestedAt'>, now = Date.now()): boolean {
  if (record.status === 'expired') return true;
  if (record.status !== 'pending' || record.requestedAt == null) return false;
  return now >= changeRequestExpiresAt(record.requestedAt).getTime();
}

/** Reads a request document. v1 documents (stage 1) read as widget requests; unknown values become null. */
export function readChangeRequest(id: string, data: DocumentData): ChangeRequestRecord {
  const schemaVersion = isInt(data.schemaVersion) ? data.schemaVersion : 1;
  const status = STATUSES.includes(data.status) ? data.status as ChangeRequestStatus : 'rejected';
  const reasonCode = REASONS.includes(data.reason) ? data.reason as ChangeRequestReason : null;
  return {
    id,
    schemaVersion,
    target: data.target === 'device' ? 'device' : 'widget',
    widgetId: typeof data.widgetId === 'string' ? data.widgetId : null,
    baseVersion: isInt(data.baseVersion) ? data.baseVersion : 0,
    changes: data.changes && typeof data.changes === 'object' ? { ...data.changes } : {},
    status,
    requestedAt: toDate(data.requestedAt),
    startedAt: toDate(data.startedAt),
    resolvedAt: toDate(data.resolvedAt),
    reason: reasonCode,
    // v1 stored free text in `reason`.
    reasonDetail: typeof data.reasonDetail === 'string' ? data.reasonDetail
      : schemaVersion === 1 && typeof data.reason === 'string' ? data.reason : null,
    appliedVersion: isInt(data.appliedVersion) ? data.appliedVersion : null,
    replacedBy: typeof data.replacedBy === 'string' ? data.replacedBy : null,
  };
}

const devicePath = (uid: string, deviceId: string) => ['users', uid, 'devices', deviceId] as const;

export function changeRequestRef(db: Firestore, uid: string, deviceId: string, requestId: string): DocumentReference {
  return doc(db, ...devicePath(uid, deviceId), 'changeRequests', requestId);
}

export function changeSlotRef(db: Firestore, uid: string, deviceId: string, slotId: string): DocumentReference {
  return doc(db, ...devicePath(uid, deviceId), 'changeSlots', slotId);
}

export function subscribeChangeRequests(
  db: Firestore,
  uid: string,
  deviceId: string,
  next: (requests: ChangeRequestRecord[]) => void,
  fail: (error: Error) => void,
): () => void {
  return onSnapshot(
    query(collection(db, ...devicePath(uid, deviceId), 'changeRequests'), orderBy('requestedAt', 'desc')),
    snapshot => next(snapshot.docs.map(entry => readChangeRequest(entry.id, entry.data()))),
    fail,
  );
}

export interface SubmittedChangeRequest {
  requestId: string;
  /** The pending request this one replaced, if any. */
  replacedRequestId: string | null;
}

/**
 * Web: creates a request in one transaction with its target's slot. A pending request of the same
 * target becomes `replaced`; a request the device has started (`applying`) blocks the change with
 * ChangeRequestBusyError. If the device starts the old request while this runs, the transaction is
 * retried and then sees `applying`.
 */
/**
 * Optional web-side merge, run inside the slot transaction with the request the slot points at
 * (null when there is none). It returns the changes to store; the request format and the rules are
 * unchanged. The control tower uses it to carry a pending request's other fields into the new one.
 */
export type ChangeRequestMerge = (context: {
  previous: ChangeRequestRecord | null;
  transaction: Transaction;
}) => Promise<Record<string, unknown>> | Record<string, unknown>;

export async function submitChangeRequest(
  db: Firestore,
  uid: string,
  deviceId: string,
  input: ChangeRequestInput,
  merge?: ChangeRequestMerge,
): Promise<SubmittedChangeRequest & { changes: Record<string, unknown> }> {
  const problem = changeRequestInputProblem(input);
  if (problem) throw new Error(`요청 형식이 올바르지 않습니다: ${problem}`);
  const slotId = changeSlotId(input);
  const slotRef = changeSlotRef(db, uid, deviceId, slotId);
  const requestRef = doc(collection(db, ...devicePath(uid, deviceId), 'changeRequests'));
  const defined = (value: Record<string, unknown>) => Object.fromEntries(Object.entries(value).filter(([, entry]) => entry !== undefined));

  return retryAfterRace(() => runTransaction(db, async transaction => {
    let replacedRequestId: string | null = null;
    let previousRecord: ChangeRequestRecord | null = null;
    const slot = await transaction.get(slotRef);
    const previousId = slot.exists() ? slot.data().requestId : null;
    let previousRef: DocumentReference | null = null;
    if (typeof previousId === 'string' && REQUEST_ID.test(previousId)) {
      previousRef = changeRequestRef(db, uid, deviceId, previousId);
      const previous = await transaction.get(previousRef);
      const status = previous.exists() ? previous.data().status : null;
      if (status === 'applying') throw new ChangeRequestBusyError(previousId);
      if (previous.exists()) previousRecord = readChangeRequest(previous.id, previous.data());
    }
    // Reads for the merge happen before any write in this transaction.
    const changes = defined(merge ? await merge({ previous: previousRecord, transaction }) : input.changes as Record<string, unknown>);
    const mergedProblem = changeRequestInputProblem({ ...input, changes } as ChangeRequestInput);
    if (mergedProblem) throw new Error(`요청 형식이 올바르지 않습니다: ${mergedProblem}`);
    if (previousRef && previousRecord?.status === 'pending') {
      transaction.update(previousRef, { status: 'replaced', resolvedAt: serverTimestamp(), replacedBy: requestRef.id });
      replacedRequestId = previousRecord.id;
    }
    transaction.set(requestRef, {
      schemaVersion: CHANGE_REQUEST_SCHEMA_VERSION,
      target: input.target,
      ...(input.target === 'widget' ? { widgetId: input.widgetId } : {}),
      baseVersion: input.baseVersion,
      changes,
      status: 'pending',
      requestedAt: serverTimestamp(),
    });
    transaction.set(slotRef, {
      schemaVersion: 1,
      target: input.target,
      ...(input.target === 'widget' ? { widgetId: input.widgetId } : {}),
      requestId: requestRef.id,
      updatedAt: serverTimestamp(),
    });
    return { requestId: requestRef.id, replacedRequestId, changes };
  }));
}

// --- Device side ----------------------------------------------------------------------
// 그뚠뎃 implements the same steps over Firestore REST with update-time preconditions; these
// helpers are the reference and what 그뚠앱 and the emulator checks use.

export type StartChangeRequestResult =
  | { state: 'started'; request: ChangeRequestRecord }
  | { state: 'expired' }
  | { state: 'missing' }
  | { state: 'closed'; status: ChangeRequestStatus };

/**
 * Device: claims a pending request (pending -> applying) so the web can no longer replace it.
 * A pending request past 7 days is marked expired instead of being applied. An `applying` request
 * is returned as started again at any age, so a device that restarted resumes it: it commits the
 * saved result (applied with the copy) or rejects it when no saved result exists.
 */
export async function startChangeRequest(
  db: Firestore,
  uid: string,
  deviceId: string,
  requestId: string,
  now = Date.now(),
): Promise<StartChangeRequestResult> {
  const ref = changeRequestRef(db, uid, deviceId, requestId);
  return retryAfterRace(() => runTransaction(db, async transaction => {
    const snapshot = await transaction.get(ref);
    if (!snapshot.exists()) return { state: 'missing' } as const;
    const record = readChangeRequest(snapshot.id, snapshot.data());
    if (record.schemaVersion !== CHANGE_REQUEST_SCHEMA_VERSION) return { state: 'closed', status: record.status } as const;
    if (record.status === 'applying') return { state: 'started', request: record } as const;
    if (record.status !== 'pending') return { state: 'closed', status: record.status } as const;
    if (isChangeRequestExpired(record, now)) {
      transaction.update(ref, { status: 'expired', reason: 'expired', resolvedAt: serverTimestamp() });
      return { state: 'expired' } as const;
    }
    transaction.update(ref, { status: 'applying', startedAt: serverTimestamp() });
    return { state: 'started', request: { ...record, status: 'applying' } } as const;
  }));
}

/** Device: rejects a pending or applying request. The local layout must be unchanged. */
export async function rejectChangeRequest(
  db: Firestore,
  uid: string,
  deviceId: string,
  requestId: string,
  reason: ChangeRequestRejectReason,
  detail?: string,
): Promise<boolean> {
  const ref = changeRequestRef(db, uid, deviceId, requestId);
  const text = detail?.trim().slice(0, CHANGE_REQUEST_REASON_DETAIL_MAX);
  return retryAfterRace(() => runTransaction(db, async transaction => {
    const snapshot = await transaction.get(ref);
    if (!snapshot.exists() || !OPEN_CHANGE_REQUEST_STATUSES.includes(snapshot.data().status)) return false;
    transaction.update(ref, {
      status: 'rejected',
      reason,
      ...(text ? { reasonDetail: text } : {}),
      resolvedAt: serverTimestamp(),
    });
    return true;
  }));
}

/**
 * Device: adds the applied status to the commit that writes the applied copy. The target must be
 * at the request's baseVersion before the commit and at baseVersion + 1 after it. For a widget the
 * same commit writes the widget document (version = baseVersion + 1, updatedAt = server time); for
 * the device it writes the device document (settingsVersion = baseVersion + 1, lastSeenAt = server
 * time). If the target moved since the request, the device rejects with `conflict` instead.
 */
export function markChangeRequestApplied(
  writer: WriteBatch | Transaction,
  ref: DocumentReference,
  request: Pick<ChangeRequestRecord, 'baseVersion'>,
): number {
  const appliedVersion = request.baseVersion + 1;
  const fields = { status: 'applied', appliedVersion, resolvedAt: serverTimestamp() };
  if ('commit' in writer) writer.update(ref, fields);
  else writer.update(ref, fields);
  return appliedVersion;
}
