// Screen helpers for the 그뚠웹 control tower (/propig/manage, stage 4-B). Pure functions only:
// minimap geometry, request status wording, presets built from a device layout, diagnostics and the
// settings backup. Requests themselves go through geuttunChangeRequests.ts (contract owner).
// Contract: docs/geuttun-3device-widget-plan.md.
import { collection, doc, getDoc, getDocs, type Firestore } from 'firebase/firestore';
import {
  CHANGE_REQUEST_TTL_MS,
  changeRequestExpiresAt,
  isChangeRequestExpired,
  submitChangeRequest,
  type ChangeRequestInput,
  type ChangeRequestReason,
  type ChangeRequestRecord,
  type ChangeRequestStatus,
  type WidgetChanges,
} from './geuttunChangeRequests';
import {
  DEVICE_CONNECTED_WINDOW_MS,
  orderDisplaysForPresetSlots,
  widgetRectInPixels,
  type DeviceDisplay,
  type DeviceRecord,
  type DeviceRect,
  type DeviceWidgetRecord,
} from './geuttunDevices';
import { PRESET_MONITOR_SLOTS, PRESET_WIDGETS_MAX, type PresetWidget, type PresetWidgetOptions } from './geuttunPresets';
import {
  applyGeuttunThemeChange,
  isAccentAllowed,
  isGeuttunThemeId,
  readGeuttunThemeChoice,
  type GeuttunThemeChoice,
  type GeuttunThemeId,
} from './geuttunTheme';

const LEGACY_WINDOWS_HABIT_IDS = ['habit', 'habit-stats', 'habit-manage', 'habit-manual'];
const RETIRED_WINDOWS_WIDGET_IDS = ['bucket', 'calendar', 'dock', 'todo', 'memo', 'geuttun-n4', 'mirabox-n4'];
const HABIT_TRACKER_ID = 'habit-daily';

export function isRetiredWidget(id: string, windows: boolean): boolean {
  return id === 'market' || (windows ? RETIRED_WINDOWS_WIDGET_IDS.includes(id) : id === 'dock');
}

export function isLegacyWindowsHabitWidget(widget: Pick<DeviceWidgetRecord, 'id' | 'kind'>): boolean {
  return LEGACY_WINDOWS_HABIT_IDS.includes(widget.id) || LEGACY_WINDOWS_HABIT_IDS.includes(widget.kind);
}

function compareHabitCopies(a: DeviceWidgetRecord, b: DeviceWidgetRecord) {
  const rank = (widget: DeviceWidgetRecord) => LEGACY_WINDOWS_HABIT_IDS.indexOf(widget.kind);
  return rank(a) - rank(b);
}

/** The current Windows catalog, with a read-only fallback for an older tracker copy. */
export function windowsWidgetCopies(widgets: readonly DeviceWidgetRecord[]): DeviceWidgetRecord[] {
  const supported = widgets.filter(widget => !isRetiredWidget(widget.id, true) && !isRetiredWidget(widget.kind, true));
  const current = supported.filter(widget => !isLegacyWindowsHabitWidget(widget));
  if (!current.some(widget => widget.kind === HABIT_TRACKER_ID)) {
    const legacy = supported.filter(isLegacyWindowsHabitWidget).sort(compareHabitCopies)[0];
    if (legacy) current.push(legacy);
  }
  return current;
}

// --- Request status ---------------------------------------------------------------------

export const REQUEST_STATUS_LABELS: Record<ChangeRequestStatus, string> = {
  pending: '기기 대기 중',
  applying: '기기가 적용 중',
  applied: '적용됨',
  rejected: '거절됨',
  expired: '만료됨',
  replaced: '새 요청으로 바뀜',
};

/** Plain-language explanation of a reason code. */
export const REQUEST_REASON_TEXT: Record<ChangeRequestReason, string> = {
  conflict: '요청을 만든 뒤 기기에서 배치나 조합이 먼저 바뀌었습니다. 최신 상태를 보고 다시 요청해 주세요.',
  locked: '위젯이 잠겨 있거나 기기에서 배치를 편집하고 있어 바꾸지 않았습니다. 기기에서 잠금을 풀거나 편집을 마친 뒤 다시 요청해 주세요.',
  unsupported: '이 기기가 지원하지 않는 변경입니다. Android 위젯의 위치·크기는 홈 화면에서 직접 바꿔 주세요.',
  invalid: '기기가 이 값을 쓸 수 없었습니다(예: 테마가 허용하지 않는 강조색, 없는 위젯, 불완전한 조합).',
  expired: '기기가 7일 안에 요청을 받지 못해 만료되었습니다. 필요하면 다시 요청해 주세요.',
};

/** The status the web shows: a pending request past its 7 days reads as expired before the device marks it. */
export function displayStatus(record: Pick<ChangeRequestRecord, 'status' | 'requestedAt'>, now = Date.now()): ChangeRequestStatus {
  return record.status === 'pending' && isChangeRequestExpired(record, now) ? 'expired' : record.status;
}

export function requestReasonText(record: Pick<ChangeRequestRecord, 'status' | 'reason' | 'requestedAt'>, now = Date.now()): string | null {
  const status = displayStatus(record, now);
  if (status === 'expired') return REQUEST_REASON_TEXT.expired;
  if (status !== 'rejected') return null;
  return record.reason ? REQUEST_REASON_TEXT[record.reason] : '기기가 이유를 알리지 않고 거절했습니다.';
}

export type StatusTone = 'neutral' | 'progress' | 'success' | 'danger';

export function statusTone(status: ChangeRequestStatus): StatusTone {
  if (status === 'applied') return 'success';
  if (status === 'rejected' || status === 'expired') return 'danger';
  if (status === 'pending' || status === 'applying') return 'progress';
  return 'neutral';
}

/** Newest request per widget (input sorted newest first, as subscribeChangeRequests returns). */
export function latestRequestByWidget(requests: readonly ChangeRequestRecord[]): Map<string, ChangeRequestRecord> {
  const latest = new Map<string, ChangeRequestRecord>();
  for (const request of requests) {
    if (request.target === 'widget' && request.widgetId && !latest.has(request.widgetId)) latest.set(request.widgetId, request);
  }
  return latest;
}

export function latestDeviceRequest(requests: readonly ChangeRequestRecord[]): ChangeRequestRecord | null {
  return requests.find(request => request.target === 'device') ?? null;
}

const CHANGE_LABELS: Record<string, string> = {
  monitor: '화면', x: '가로 위치', y: '세로 위치', width: '너비', height: '높이', layer: '층', locked: '잠금',
  opacity: '불투명도', scale: '배율', items: '표시 항목', themeOverride: '위젯 테마', theme: '테마', accent: '강조색',
  presetId: '조합', presetGeneration: '조합 세대', presetVersion: '조합 버전',
};

/** Short Korean summary of a request's changes, e.g. "위치·크기, 불투명도 80%". */
export function describeChanges(changes: Record<string, unknown>): string {
  const parts: string[] = [];
  const keys = Object.keys(changes);
  const placement = ['monitor', 'x', 'y', 'width', 'height'].filter(key => keys.includes(key));
  if (placement.length) {
    const moved = placement.some(key => key === 'x' || key === 'y' || key === 'monitor');
    const sized = placement.some(key => key === 'width' || key === 'height');
    parts.push(moved && sized ? '위치·크기' : moved ? '위치' : '크기');
  }
  for (const key of keys) {
    if (placement.includes(key) || key === 'presetGeneration' || key === 'presetVersion') continue;
    const value = changes[key];
    if (key === 'opacity') parts.push(`불투명도 ${value}%`);
    else if (key === 'layer') parts.push(value === 'topmost' ? '항상 위' : '바탕화면 층');
    else if (key === 'locked') parts.push(value ? '잠금' : '잠금 해제');
    else if (key === 'scale') parts.push(`배율 ${value}%`);
    else if (key === 'items') parts.push(`표시 항목 ${Array.isArray(value) ? value.length : 0}개`);
    else if (key === 'themeOverride' || key === 'theme' || key === 'accent') {
      parts.push(value === null ? `${CHANGE_LABELS[key]} 상속` : `${CHANGE_LABELS[key]} ${typeof value === 'object' ? themeChoiceText(value as Record<string, unknown>) : String(value)}`);
    } else if (key === 'presetId') {
      parts.push(value === null ? '조합 해제' : `조합 v${String(changes.presetVersion ?? '?')}`);
    } else parts.push(CHANGE_LABELS[key] ?? key);
  }
  return parts.join(', ') || '변경 없음';
}

function themeChoiceText(choice: Record<string, unknown>): string {
  const parts = ['theme', 'accent'].filter(key => key in choice).map(key => `${key === 'theme' ? '테마' : '강조색'} ${choice[key] ?? '상속'}`);
  return parts.join(' · ') || '상속';
}

// --- Merging with the pending request ---------------------------------------------------
//
// Screens send only the fields the user changed since editing started (field-level tracking).
// submitControlRequest merges them inside the slot transaction with the pending request it reads
// there, after checking that the submission is not older than the target or the pending request.

const isPlainObject = (value: unknown): value is Record<string, unknown> =>
  value != null && typeof value === 'object' && !Array.isArray(value);

/** Field equality where a missing value and null both mean "not set / inherit". */
export function sameFieldValue(a: unknown, b: unknown): boolean {
  if (a == null || b == null) return a == null && b == null;
  if (Array.isArray(a) || Array.isArray(b)) return JSON.stringify(a) === JSON.stringify(b);
  if (isPlainObject(a) && isPlainObject(b)) {
    const keys = new Set([...Object.keys(a), ...Object.keys(b)]);
    return [...keys].every(key => sameFieldValue(a[key], b[key]));
  }
  return a === b;
}

const PRESET_KEYS = ['presetId', 'presetGeneration', 'presetVersion'] as const;
const THEME_KEYS = ['theme', 'accent'] as const;

/**
 * A widget themeOverride change as explicit keys: null (clear the whole override) becomes both
 * keys null, so merging a later partial change on top cannot bring an older value back.
 */
function explicitOverride(value: unknown): Record<string, unknown> | undefined {
  if (value === undefined) return undefined;
  if (value === null) return { theme: null, accent: null };
  return isPlainObject(value) ? { ...value } : undefined;
}

/**
 * The widget override the device will hold after applying `change` to the copy's override, the
 * same way devices apply it (applyGeuttunThemeChange). Forms start from this value.
 */
export function overrideAfterChange(copy: GeuttunThemeChoice, change: unknown): GeuttunThemeChoice {
  if (change === undefined) return copy;
  return applyGeuttunThemeChange(copy, change === null ? null : explicitOverride(change) as GeuttunThemeChoice);
}

/**
 * Merges a submission into the pending request of the same target and version.
 * - `pending`: the pending request's changes (null when there is none to merge with).
 * - `edits`: only the fields the user changed. Only these replace pending values; every other
 *   pending field stays. A themeOverride merges by key, and a cleared override (null) clears both
 *   keys. A theme-only edit never clears an accent.
 * - `original`: the target's values at baseVersion (the copy, or the device settings).
 * Afterwards a field equal to the original is dropped, so reverting part of a pending change
 * reaches the device. When everything is back at the original, the edits are sent as they are and
 * replace the pending request with the original values.
 */
export function mergePendingChanges(
  pending: Record<string, unknown> | null,
  edits: Record<string, unknown>,
  original: Record<string, unknown>,
): Record<string, unknown> {
  const merged: Record<string, unknown> = { ...(pending ?? {}) };
  if ('themeOverride' in merged) merged.themeOverride = explicitOverride(merged.themeOverride);
  for (const [key, value] of Object.entries(edits)) {
    if (value === undefined) continue;
    if (key === 'themeOverride') {
      const next = explicitOverride(value) ?? {};
      merged.themeOverride = { ...(isPlainObject(merged.themeOverride) ? merged.themeOverride : {}), ...next };
    } else {
      merged[key] = value;
    }
  }

  const presetSame = PRESET_KEYS.every(key => sameFieldValue(merged[key], original[key]));
  for (const key of Object.keys(merged)) {
    if (key === 'themeOverride') {
      const base = isPlainObject(original.themeOverride) ? original.themeOverride : {};
      const inner = Object.fromEntries(Object.entries(merged.themeOverride as Record<string, unknown>)
        .filter(([name, entry]) => !sameFieldValue(entry, base[name])));
      if (Object.keys(inner).length === 0) delete merged.themeOverride;
      // Clearing every key the copy has is the same as clearing the override.
      else if (THEME_KEYS.every(name => inner[name] === null || (!(name in inner) && base[name] == null))) merged.themeOverride = null;
      else merged.themeOverride = inner;
      continue;
    }
    if ((PRESET_KEYS as readonly string[]).includes(key)) {
      if (presetSame) delete merged[key];
      continue;
    }
    if (sameFieldValue(merged[key], original[key])) delete merged[key];
  }
  if (Object.keys(merged).length > 0) return merged;
  return Object.fromEntries(Object.entries(edits).filter(([, value]) => value !== undefined));
}

/**
 * Theme and accent after the merged request is applied: the merged value, else the stored one.
 * Returns the accent that the theme does not allow, or null. Null themes (inherit) are not checked
 * because the account default decides them later and the resolver skips a disallowed accent.
 */
export function incompatibleAccent(merged: Record<string, unknown>, original: Record<string, unknown>): { theme: GeuttunThemeId; accent: string } | null {
  const pick = (key: 'theme' | 'accent') => (key in merged ? merged[key] : original[key]) ?? null;
  const theme = pick('theme');
  const accent = pick('accent');
  if (!isGeuttunThemeId(theme) || typeof accent !== 'string') return null;
  return isAccentAllowed(theme, accent) ? null : { theme, accent };
}

export class NoChangeError extends Error {
  constructor() {
    super('기기 사본이나 대기 중인 요청과 달라진 값이 없습니다.');
    this.name = 'NoChangeError';
  }
}

/** The submission was made against an older version than the target or its pending request. */
export class StaleEditError extends Error {
  readonly code = 'conflict';
  constructor() {
    super('다른 곳에서 먼저 바뀌었습니다. 화면이 최신 상태로 바뀐 뒤 다시 보내 주세요. 대기 중인 요청은 그대로 둡니다.');
    this.name = 'StaleEditError';
  }
}

/**
 * A placement change while the latest pending request for the widget locks it. Merging the two would
 * let a device that has not locked the window yet apply the lock and the move together.
 */
export class PendingLockError extends Error {
  readonly code = 'conflict';
  constructor() {
    super('잠금 요청이 기기에서 대기 중이라 위치·크기를 바꾸지 않았습니다. 기기가 잠금을 적용하거나 잠금 요청을 바꾼 뒤 다시 보내 주세요.');
    this.name = 'PendingLockError';
  }
}

const PLACEMENT_KEYS = ['monitor', 'x', 'y', 'width', 'height'] as const;

/** The merged request would pair a theme with an accent the theme does not allow. */
export class IncompatibleAccentError extends Error {
  constructor(readonly theme: GeuttunThemeId, readonly accent: string) {
    super(`대기 중이거나 저장된 강조색(${accent})은 이 테마(${theme})에서 쓸 수 없습니다. 강조색을 함께 골라 다시 보내 주세요.`);
    this.name = 'IncompatibleAccentError';
  }
}

export interface ControlRequestResult {
  requestId: string;
  replacedRequestId: string | null;
  changes: Record<string, unknown>;
  /** A pending preset pin was left out because the preset changed (or was deleted) since. */
  droppedStalePreset: boolean;
}

/**
 * Web: sends the user's edits as a change request. Inside the slot transaction it
 * 1. reads the target (widget copy version or device settingsVersion) and refuses a submission
 *    whose baseVersion is not current (StaleEditError, the pending request stays),
 * 2. refuses one older than the pending request's baseVersion the same way,
 * 3. merges with the pending request of the same baseVersion (mergePendingChanges), dropping a
 *    pending preset pin that no longer matches the preset (reported, the screen asks to choose
 *    the preset again), and
 * 4. checks the theme against the latest accent: an accent the user sent that the theme does not
 *    allow is refused (IncompatibleAccentError); one the user did not send returns to inherit,
 * 5. refuses a placement change while the pending request it would merge with locks the widget
 *    (PendingLockError), unless the same submission unlocks it, and
 * 6. lets the caller adjust the merged widget changes (`adjust`), for example to the placement the
 *    device will apply once the pending axes are known.
 */
export async function submitControlRequest(
  db: Firestore,
  uid: string,
  deviceId: string,
  input: { target: 'widget'; widgetId: string; baseVersion: number } | { target: 'device'; baseVersion: number },
  edits: Record<string, unknown>,
  original: Record<string, unknown>,
  adjust?: (merged: Record<string, unknown>, original: Record<string, unknown>) => Record<string, unknown>,
): Promise<ControlRequestResult> {
  const definedEdits = Object.fromEntries(Object.entries(edits).filter(([, value]) => value !== undefined));
  if (Object.keys(definedEdits).length === 0) throw new NoChangeError();
  let droppedStalePreset = false;
  const deviceRef = doc(db, 'users', uid, 'devices', deviceId);
  const result = await submitChangeRequest(db, uid, deviceId, { ...input, changes: definedEdits } as ChangeRequestInput, async ({ previous, transaction }) => {
    droppedStalePreset = false;
    const target = await transaction.get(input.target === 'widget' ? doc(deviceRef, 'widgets', input.widgetId) : deviceRef);
    const data = target.exists() ? target.data() : null;
    const currentVersion = input.target === 'widget'
      ? (Number.isInteger(data?.version) ? data!.version as number : null)
      : (Number.isInteger(data?.settingsVersion) ? data!.settingsVersion as number : 0);
    if (currentVersion !== input.baseVersion) throw new StaleEditError();

    const live = previous && previous.status === 'pending' && !isChangeRequestExpired(previous) && previous.schemaVersion === 2;
    if (live && previous.baseVersion > input.baseVersion) throw new StaleEditError();
    const pending = live && previous.baseVersion === input.baseVersion ? { ...previous.changes } : null;
    if (input.target === 'widget' && pending?.locked === true && definedEdits.locked !== false
      && PLACEMENT_KEYS.some(key => key in definedEdits)) throw new PendingLockError();
    if (pending && typeof pending.presetId === 'string' && !('presetId' in definedEdits)) {
      const preset = await transaction.get(doc(db, 'users', uid, 'geuttunPresets', pending.presetId));
      const presetData = preset.exists() ? preset.data() : null;
      if (!presetData || presetData.generation !== pending.presetGeneration || presetData.version !== pending.presetVersion) {
        PRESET_KEYS.forEach(key => delete pending[key]);
        droppedStalePreset = true;
      }
    }
    let merged = mergePendingChanges(pending, definedEdits, original);
    // Compatibility is judged on the latest accent read here (pending or stored), not on what the
    // screen showed. An accent the user sent that the theme does not allow is refused; an accent the
    // user did not send (another tab's, or the stored one) is returned to inherit only when the new
    // theme does not allow it. A compatible accent is always kept.
    if (input.target === 'device') {
      const clash = incompatibleAccent(merged, original);
      if (clash) {
        if ('accent' in definedEdits) throw new IncompatibleAccentError(clash.theme, clash.accent);
        merged = mergePendingChanges(merged, { accent: null }, original);
      }
    } else if ('themeOverride' in merged) {
      const copyOverride = readGeuttunThemeChoice(original.themeOverride as Record<string, unknown>);
      const clash = incompatibleAccent(overrideAfterChange(copyOverride, merged.themeOverride) as Record<string, unknown>, {});
      if (clash) {
        const sentAccent = isPlainObject(definedEdits.themeOverride) && 'accent' in definedEdits.themeOverride;
        if (sentAccent) throw new IncompatibleAccentError(clash.theme, clash.accent);
        merged = mergePendingChanges(merged, { themeOverride: { accent: null } }, original);
      }
    }
    if (adjust && input.target === 'widget') merged = adjust(merged, original);
    return merged;
  });
  return { ...result, droppedStalePreset };
}

// --- Minimap geometry -------------------------------------------------------------------

/** Placement fields of a widget copy, in DIP of its monitor's work area. */
export interface WidgetPlacement {
  monitor: string | null;
  x: number;
  y: number;
  width: number;
  height: number;
}

export const WIDGET_MIN_DIP = 40;

export interface MinimapLayout {
  /** 'displays' draws screen documents; 'widgets' draws widget coordinates when no screens were reported. */
  mode: 'displays' | 'widgets';
  world: DeviceRect;
  displays: Array<{ display: DeviceDisplay; slot: number }>;
}

export function unionRect(rects: readonly DeviceRect[]): DeviceRect | null {
  if (rects.length === 0) return null;
  const left = Math.min(...rects.map(rect => rect.x));
  const top = Math.min(...rects.map(rect => rect.y));
  const right = Math.max(...rects.map(rect => rect.x + rect.width));
  const bottom = Math.max(...rects.map(rect => rect.y + rect.height));
  return { x: left, y: top, width: right - left, height: bottom - top };
}

function primaryOf(displays: readonly DeviceDisplay[]): DeviceDisplay | null {
  return displays.find(display => display.primary) ?? displays[0] ?? null;
}

/**
 * Where a placement sits on the minimap. With screens: the shared physical-pixel space
 * (`widgetRectInPixels`); a null monitor is virtual-desktop DIP at the primary scale. Without
 * screens: the widget DIP values as they are.
 */
export function placementRect(placement: WidgetPlacement, layout: Pick<MinimapLayout, 'mode' | 'displays'>): DeviceRect {
  if (layout.mode === 'widgets') return { x: placement.x, y: placement.y, width: placement.width, height: placement.height };
  const displays = layout.displays.map(entry => entry.display);
  const display = placement.monitor ? displays.find(entry => entry.name === placement.monitor) : null;
  if (display) return widgetRectInPixels(placement, display);
  const scale = primaryOf(displays)?.scale ?? 1;
  return { x: placement.x * scale, y: placement.y * scale, width: placement.width * scale, height: placement.height * scale };
}

export function buildMinimapLayout(displays: readonly DeviceDisplay[], widgets: readonly WidgetPlacement[]): MinimapLayout {
  if (displays.length > 0) {
    const ordered = orderDisplaysForPresetSlots([...displays]);
    const layout = { mode: 'displays' as const, displays: ordered.map((display, slot) => ({ display, slot })) };
    const world = unionRect([...ordered.map(display => display.bounds), ...widgets.map(widget => placementRect(widget, layout))])!;
    return { ...layout, world };
  }
  const union = unionRect(widgets.map(widget => ({ x: widget.x, y: widget.y, width: widget.width, height: widget.height })));
  const base = union ?? { x: 0, y: 0, width: 1920, height: 1080 };
  const pad = Math.max(base.width, base.height) * 0.08 + 20;
  const world = { x: Math.min(0, base.x - pad), y: Math.min(0, base.y - pad), width: 0, height: 0 };
  world.width = Math.max(base.x + base.width + pad, 640) - world.x;
  world.height = Math.max(base.y + base.height + pad, 360) - world.y;
  return { mode: 'widgets', world, displays: [] };
}

const round1 = (value: number) => Math.round(value * 10) / 10;

/**
 * Turns a rectangle drawn on the minimap back into widget placement. With screens, the screen that
 * holds the rectangle's centre becomes the monitor (falling back to the widget's own screen), and
 * the pixels become DIP of that screen's work area. A widget without a monitor stays absolute.
 */
export function rectToPlacement(rect: DeviceRect, current: WidgetPlacement, layout: Pick<MinimapLayout, 'mode' | 'displays'>): WidgetPlacement {
  if (layout.mode === 'widgets') {
    return { monitor: current.monitor, x: round1(rect.x), y: round1(rect.y), width: round1(Math.max(WIDGET_MIN_DIP, rect.width)), height: round1(Math.max(WIDGET_MIN_DIP, rect.height)) };
  }
  const displays = layout.displays.map(entry => entry.display);
  if (current.monitor == null) {
    // Absolute virtual-desktop DIP at the primary scale stays absolute.
    const scale = primaryOf(displays)?.scale ?? 1;
    return { monitor: null, x: round1(rect.x / scale), y: round1(rect.y / scale), width: round1(Math.max(WIDGET_MIN_DIP, rect.width / scale)), height: round1(Math.max(WIDGET_MIN_DIP, rect.height / scale)) };
  }
  // A copy on a screen the device no longer reports cannot be converted; the minimap does not edit it.
  if (!displays.some(display => display.name === current.monitor)) return { ...current };
  const cx = rect.x + rect.width / 2;
  const cy = rect.y + rect.height / 2;
  const contains = (area: DeviceRect) => cx >= area.x && cx < area.x + area.width && cy >= area.y && cy < area.y + area.height;
  const target = displays.find(display => contains(display.bounds)) ?? displays.find(display => display.name === current.monitor)!;
  const scale = target.scale || 1;
  return {
    monitor: target.name,
    x: round1((rect.x - target.workArea.x) / scale),
    y: round1((rect.y - target.workArea.y) / scale),
    width: round1(Math.max(WIDGET_MIN_DIP, rect.width / scale)),
    height: round1(Math.max(WIDGET_MIN_DIP, rect.height / scale)),
  };
}

/** Only the placement fields that differ, ready for a widget change request. */
export function placementChanges(before: WidgetPlacement, after: WidgetPlacement): WidgetChanges {
  const changes: WidgetChanges = {};
  if (before.monitor !== after.monitor) changes.monitor = after.monitor;
  for (const key of ['x', 'y', 'width', 'height'] as const) {
    if (Math.abs(before[key] - after[key]) >= 0.05) changes[key] = after[key];
  }
  return changes;
}

/** Keyboard editing: arrows move by `step` DIP, Shift+arrows resize. Returns null for other keys. */
export function nudgePlacement(placement: WidgetPlacement, key: string, shift: boolean, step: number): WidgetPlacement | null {
  const delta = { ArrowLeft: [-step, 0], ArrowRight: [step, 0], ArrowUp: [0, -step], ArrowDown: [0, step] }[key];
  if (!delta) return null;
  const [dx, dy] = delta;
  if (shift) {
    return {
      ...placement,
      width: Math.max(WIDGET_MIN_DIP, round1(placement.width + dx)),
      height: Math.max(WIDGET_MIN_DIP, round1(placement.height + dy)),
    };
  }
  return { ...placement, x: round1(placement.x + dx), y: round1(placement.y + dy) };
}

export function placementOf(widget: DeviceWidgetRecord): WidgetPlacement {
  return { monitor: widget.monitor, x: widget.x, y: widget.y, width: widget.width, height: widget.height };
}

/** Applies a request's placement changes to the copy, to draw where the widget is asked to go. */
export function requestedPlacement(widget: DeviceWidgetRecord, changes: Record<string, unknown>): WidgetPlacement | null {
  const keys = ['monitor', 'x', 'y', 'width', 'height'];
  if (!keys.some(key => key in changes)) return null;
  const base = placementOf(widget);
  return {
    monitor: 'monitor' in changes ? (changes.monitor as string | null) : base.monitor,
    x: typeof changes.x === 'number' ? changes.x : base.x,
    y: typeof changes.y === 'number' ? changes.y : base.y,
    width: typeof changes.width === 'number' ? changes.width : base.width,
    height: typeof changes.height === 'number' ? changes.height : base.height,
  };
}

// --- Presets from a device layout -------------------------------------------------------

const clamp01 = (value: number) => Math.min(1, Math.max(0, value));
const round4 = (value: number) => Math.round(value * 10000) / 10000;

/**
 * Builds preset widgets from a Windows device's current layout using its screen documents:
 * monitorSlot is the screen's preset order, rect is the 0..1 ratio of that screen's work area.
 * Widgets on an unknown screen use the primary screen; a null monitor is measured against the
 * primary work area. At most 32 widgets are kept.
 */
export function presetWidgetsFromLayout(
  displays: readonly DeviceDisplay[],
  widgets: readonly DeviceWidgetRecord[],
): { widgets: PresetWidget[]; skipped: number } {
  const ordered = orderDisplaysForPresetSlots([...displays]);
  if (ordered.length === 0) return { widgets: [], skipped: widgets.length };
  const result: PresetWidget[] = [];
  const selected = windowsWidgetCopies(widgets);
  let skipped = widgets.length - selected.length;
  for (const widget of selected) {
    if (result.length >= PRESET_WIDGETS_MAX || !/^[a-z0-9][a-z0-9-]{0,47}$/.test(widget.kind)) { skipped += 1; continue; }
    let slot = widget.monitor ? ordered.findIndex(display => display.name === widget.monitor) : -1;
    if (slot < 0 || slot >= PRESET_MONITOR_SLOTS) slot = 0;
    const display = ordered[slot];
    const pixels = widget.monitor === display.name
      ? widgetRectInPixels(widget, display)
      : { x: widget.x * display.scale, y: widget.y * display.scale, width: widget.width * display.scale, height: widget.height * display.scale };
    const area = display.workArea;
    const x = clamp01((pixels.x - area.x) / area.width);
    const y = clamp01((pixels.y - area.y) / area.height);
    const width = Math.max(0.0001, Math.min(1 - x, pixels.width / area.width));
    const height = Math.max(0.0001, Math.min(1 - y, pixels.height / area.height));
    const options: PresetWidgetOptions = {
      layer: widget.layer,
      locked: widget.locked,
      opacity: Math.round(Math.min(100, Math.max(10, widget.opacity))),
      scale: Math.round(Math.min(400, Math.max(25, widget.scale))),
      items: widget.items.filter(item => /^[a-z0-9][a-z0-9._-]{0,63}$/.test(item)).slice(0, 32),
      ...(Object.keys(widget.themeOverride).length ? { themeOverride: widget.themeOverride } : {}),
    };
    const legacyHabit = isLegacyWindowsHabitWidget(widget);
    if (legacyHabit) delete options.items;
    result.push({ type: legacyHabit ? HABIT_TRACKER_ID : widget.kind, monitorSlot: slot, rect: { x: round4(x), y: round4(y), width: round4(Math.max(0.0001, width)), height: round4(Math.max(0.0001, height)) }, options });
  }
  return { widgets: result, skipped };
}

// --- Diagnostics ------------------------------------------------------------------------

export const DEVICE_STALE_MS = 3 * 24 * 60 * 60 * 1000;
export const REQUEST_EXPIRY_WARNING_MS = 24 * 60 * 60 * 1000;

export type DeviceHealth = 'connected' | 'late' | 'stale';

/** connected: heartbeat within 2 minutes; late: within 3 days; stale: older or never. */
export function deviceHealth(lastSeenAt: Date | null, now = Date.now()): DeviceHealth {
  if (!lastSeenAt) return 'stale';
  const age = now - lastSeenAt.getTime();
  if (age <= DEVICE_CONNECTED_WINDOW_MS) return 'connected';
  return age <= DEVICE_STALE_MS ? 'late' : 'stale';
}

export interface RequestCounts {
  pending: number;
  applying: number;
  /** Rejected or expired within the last 7 days (by the time it failed). Older ones are listed in diagnostics. */
  failed: number;
}

/**
 * When a request failed: the device's resolvedAt, or for a pending request the web shows as
 * expired, the moment it expired (requestedAt + 7 days). Null when unknown.
 */
export function failedAt(request: Pick<ChangeRequestRecord, 'status' | 'requestedAt' | 'resolvedAt'>): number | null {
  if (request.resolvedAt) return request.resolvedAt.getTime();
  if (request.status === 'pending' && request.requestedAt) return changeRequestExpiresAt(request.requestedAt).getTime();
  return null;
}

export function countRequests(requests: readonly ChangeRequestRecord[], now = Date.now()): RequestCounts {
  const counts: RequestCounts = { pending: 0, applying: 0, failed: 0 };
  for (const request of requests) {
    const status = displayStatus(request, now);
    if (status === 'pending') counts.pending += 1;
    else if (status === 'applying') counts.applying += 1;
    else if (status === 'rejected' || status === 'expired') {
      const at = failedAt(request);
      if (at != null && now - at <= CHANGE_REQUEST_TTL_MS) counts.failed += 1;
    }
  }
  return counts;
}

/** Pending requests that expire within `within` (default 24 hours), soonest first. */
export function requestsNearExpiry(requests: readonly ChangeRequestRecord[], now = Date.now(), within = REQUEST_EXPIRY_WARNING_MS) {
  return requests
    .filter(request => request.status === 'pending' && request.requestedAt && !isChangeRequestExpired(request, now))
    .map(request => ({ request, expiresAt: changeRequestExpiresAt(request.requestedAt!) }))
    .filter(entry => entry.expiresAt.getTime() - now <= within)
    .sort((a, b) => a.expiresAt.getTime() - b.expiresAt.getTime());
}

export type WidgetCopyIssue =
  | { kind: 'device-stale'; count: number }
  | { kind: 'count-mismatch'; reported: number; copies: number }
  | { kind: 'unknown-monitor'; widgetId: string; monitor: string };

/**
 * Why the widget copies of a device may not match the device: it has not reported for 3 days,
 * the widget count it reported differs from the copies, or a copy names a screen it no longer has.
 */
export function widgetCopyIssues(
  device: Pick<DeviceRecord, 'kind' | 'lastSeenAt' | 'widgetCount'>,
  widgets: readonly DeviceWidgetRecord[],
  displays: readonly DeviceDisplay[] | null,
  now = Date.now(),
): WidgetCopyIssue[] {
  const issues: WidgetCopyIssue[] = [];
  if (widgets.length > 0 && deviceHealth(device.lastSeenAt, now) === 'stale') issues.push({ kind: 'device-stale', count: widgets.length });
  if (device.widgetCount != null && device.widgetCount !== widgets.length) issues.push({ kind: 'count-mismatch', reported: device.widgetCount, copies: widgets.length });
  if (device.kind === 'windows' && displays && displays.length > 0) {
    for (const widget of widgets) {
      if (widget.monitor && !displays.some(display => display.name === widget.monitor)) {
        issues.push({ kind: 'unknown-monitor', widgetId: widget.id, monitor: widget.monitor });
      }
    }
  }
  return issues;
}

// --- Backup -----------------------------------------------------------------------------

export const BACKUP_FORMAT = 'geuttun-settings-backup';
export const BACKUP_VERSION = 1;

// Text that must never leave in a backup. A path may contain spaces and quote characters, so its
// end is found by pairing quotes (findPathEnd), not by a pattern. Phone numbers cover Korean
// domestic and international forms with spaces, dots, dashes and parentheses.
const PATH_START = /[A-Za-z][A-Za-z0-9+.-]*:\/\/|\b[A-Za-z]:[\\/]|\\\\|(?:~|%[A-Za-z_]+%|\$(?:HOME|USERPROFILE|\{HOME\}))[\\/]|\/(?:Users|home|root|var|etc|tmp|mnt|data|opt|private|Volumes|media|srv)\//g;
const CONTACT_PATTERNS: RegExp[] = [
  /[^\s@]+@[^\s@]+\.[^\s@]+/g,
  PHONE_PATTERN(),
];
const REDACT_PATTERNS: RegExp[] = [PATH_START, ...CONTACT_PATTERNS];

/** Opening quote -> closing quote. Straight quotes close themselves. */
const QUOTE_PAIRS: Record<string, string> = { '"': '"', "'": "'", '`': '`', '\u201c': '\u201d', '\u2018': '\u2019', '\u00ab': '\u00bb', '\u300c': '\u300d', '\u300e': '\u300f' };
/** Quotes that open a quoted span inside text; apostrophes inside words are not openers. */
const DOUBLE_OPENERS = new Set(['"', '`', '\u201c', '\u00ab', '\u300c', '\u300e']);

/**
 * The quoted span a path at `start` sits in, as [open index, close quote]. A double-type quote
 * (", “, «, 「, 『, `) opened earlier and not yet closed encloses the path even when other quotes,
 * such as an apostrophe in a folder name, appear inside it. A single quote counts only when it is
 * right before the path.
 */
function enclosingQuote(text: string, start: number): [number, string] | null {
  const open: Array<[number, string]> = [];
  for (let index = 0; index < start; index += 1) {
    const char = text[index];
    const top = open[open.length - 1];
    if (top && char === top[1]) { open.pop(); continue; }
    if (DOUBLE_OPENERS.has(char)) open.push([index, QUOTE_PAIRS[char]]);
  }
  if (open.length) return open[open.length - 1];
  const before = text[start - 1];
  if (before === "'" || before === '\u2018') return [start - 1, QUOTE_PAIRS[before]];
  return null;
}

/** A quote preceded by a backslash: written as an escape, so it cannot be trusted as a boundary. */
const ESCAPED_QUOTE = /\\["'`“”‘’«»「」『』]/;

/**
 * Masks every path or URL: from its opening quote to the matching closing quote, or, when it is
 * not quoted or the quote never closes, to the end of the text (the boundary cannot be known).
 * A text that holds a path and an escaped quote (\") has no reliable boundary at all: a backslash
 * may end a Windows folder or escape the quote. Such a text is masked whole.
 */
export function redactPaths(text: string): string {
  PATH_START.lastIndex = 0;
  if (ESCAPED_QUOTE.test(text) && PATH_START.test(text)) return BACKUP_REDACTED;
  let result = '';
  let cursor = 0;
  PATH_START.lastIndex = 0;
  for (let match = PATH_START.exec(text); match; match = PATH_START.exec(text)) {
    const start = match.index;
    if (start < cursor) continue;
    const quote = enclosingQuote(text, start);
    let from = start;
    let to = text.length;
    if (quote) {
      const close = text.indexOf(quote[1], start + match[0].length);
      from = Math.max(cursor, quote[0]);
      if (close >= 0) to = close + 1;
    } else if (/^[A-Za-z][A-Za-z0-9+.-]*:\/\//.test(match[0])) {
      // An unquoted URL ends at the first space.
      const space = text.slice(start).search(/\s/);
      to = space < 0 ? text.length : start + space;
    }
    result += text.slice(cursor, from) + BACKUP_REDACTED;
    cursor = to;
    PATH_START.lastIndex = Math.max(to, start + 1);
  }
  return result + text.slice(cursor);
}

/** Domestic (0XX-XXXX-XXXX, 0X.XXX.XXXX, 0XXXXXXXXXX) and international (+82 10 1234 5678, +1 (555) 123-4567) numbers. */
function PHONE_PATTERN(): RegExp {
  return /(?:\+\d{1,3}[\s.\-]?(?:\(\d{1,4}\)|\d{1,4})(?:[\s.\-]?\d{2,4}){2,3}|\(?\b0\d{1,2}\)?[\s.\-]?\d{3,4}[\s.\-]\d{4}\b|\b0\d{9,10}\b)/g;
}

/**
 * Names the user typed (device and preset names). If one contains anything that looks like a path,
 * URL, e-mail address or phone number, the whole name is masked: a path with spaces or a number
 * written in an unusual way cannot be cut out of free text reliably.
 */
const NAME_FIELDS = new Set(['reportedName', 'displayName', 'name']);
const UNSAFE_NAME = /[\\/]|:\/\/|@|~|%[A-Za-z_]+%|\$[A-Za-z_{]|(?:\+?\d[\s.\-()]*){7,}/;

export function isUnsafeName(value: string): boolean {
  return UNSAFE_NAME.test(value) || REDACT_PATTERNS.some(pattern => { pattern.lastIndex = 0; return pattern.test(value); });
}

export const BACKUP_REDACTED = '[제외됨]';
const UNSAFE_KEY = /token|secret|password|passwd|credential|cookie|session|path|url|uri|serial|apikey|api_key|email|phone/i;

/** Masks URLs, paths, e-mail addresses and phone numbers inside a string. */
export function redactBackupText(value: string): string {
  return CONTACT_PATTERNS.reduce((text, pattern) => text.replace(pattern, BACKUP_REDACTED), redactPaths(value));
}

/**
 * Cleans a value for the backup: drops keys that look like secrets, paths or URLs, masks unsafe
 * text inside strings and turns timestamps into ISO strings. These are never stored in the first
 * place; the export checks again so a damaged document cannot leak one.
 */
export function scrubBackupValue(value: unknown): unknown {
  if (value === null || value === undefined) return value ?? null;
  if (value instanceof Date) return value.toISOString();
  if (typeof value === 'string') return redactBackupText(value);
  if (typeof value === 'number' || typeof value === 'boolean') return value;
  if (Array.isArray(value)) return value.map(scrubBackupValue).filter(entry => entry !== undefined);
  if (typeof value === 'object') {
    if (typeof (value as { toDate?: unknown }).toDate === 'function') return scrubBackupValue((value as { toDate: () => Date }).toDate());
    const result: Record<string, unknown> = {};
    for (const [key, entry] of Object.entries(value as Record<string, unknown>)) {
      if (UNSAFE_KEY.test(key)) continue;
      const clean = scrubBackupValue(entry);
      if (clean !== undefined) result[key] = clean;
    }
    return result;
  }
  return undefined;
}

/** Fields each backed-up document may carry (the contract's allow-lists). Anything else is left out. */
export const BACKUP_FIELDS = {
  device: ['schemaVersion', 'kind', 'reportedName', 'displayName', 'appVersion', 'osVersion', 'lastSeenAt', 'createdAt', 'capabilities',
    'widgetCount', 'settingsVersion', 'theme', 'accent', 'presetId', 'presetGeneration', 'presetVersion', 'displayCount', 'widgetSyncAt'],
  widget: ['schemaVersion', 'kind', 'monitor', 'x', 'y', 'width', 'height', 'layer', 'locked', 'opacity', 'scale', 'items', 'themeOverride', 'version', 'updatedAt'],
  display: ['schemaVersion', 'name', 'primary', 'bounds', 'workArea', 'scale', 'updatedAt'],
  preset: ['name', 'kind', 'generation', 'version', 'widgetCount', 'updatedAt'],
  presetWidget: ['type', 'monitorSlot', 'rect', 'options', 'presetVersion'],
  accountTheme: ['theme', 'accent', 'updatedAt'],
} as const;

function pickBackupFields(data: unknown, fields: readonly string[]): Record<string, unknown> {
  if (!isPlainObject(data)) return {};
  const picked = Object.fromEntries(fields.filter(field => field in data).map(field => {
    const value = data[field];
    // User-entered names are kept whole or masked whole.
    if (NAME_FIELDS.has(field) && typeof value === 'string' && isUnsafeName(value)) return [field, BACKUP_REDACTED];
    return [field, value];
  }));
  return scrubBackupValue(picked) as Record<string, unknown>;
}

export interface GeuttunBackupInput {
  exportedAt: Date;
  accountTheme: unknown;
  devices: Array<{ id: string; data: unknown; widgets: Array<{ id: string; data: unknown }>; displays: Array<{ id: string; data: unknown }> }>;
  presets: Array<{ id: string; data: unknown; widgets: Array<{ id: string; data: unknown }> }>;
}

/**
 * The backup keeps only each document's contract fields. User-entered names (device display name,
 * preset name) are included as typed, with URLs, paths, e-mail addresses and phone numbers masked.
 */
export function buildGeuttunBackup(input: GeuttunBackupInput) {
  const entries = (list: Array<{ id: string; data: unknown }>, fields: readonly string[]) =>
    list.map(entry => ({ id: redactBackupText(entry.id), ...pickBackupFields(entry.data, fields) }));
  return {
    format: BACKUP_FORMAT,
    version: BACKUP_VERSION,
    exportedAt: input.exportedAt.toISOString(),
    accountTheme: input.accountTheme == null ? null : pickBackupFields(input.accountTheme, BACKUP_FIELDS.accountTheme),
    devices: input.devices.map(device => ({
      id: device.id,
      ...pickBackupFields(device.data, BACKUP_FIELDS.device),
      widgets: entries(device.widgets, BACKUP_FIELDS.widget),
      displays: entries(device.displays, BACKUP_FIELDS.display),
    })),
    presets: input.presets.map(preset => ({
      id: preset.id,
      ...pickBackupFields(preset.data, BACKUP_FIELDS.preset),
      widgets: entries(preset.widgets, BACKUP_FIELDS.presetWidget),
    })),
  };
}

export function backupFileName(now: Date): string {
  const pad = (value: number) => String(value).padStart(2, '0');
  return `geuttun-backup-${now.getFullYear()}${pad(now.getMonth() + 1)}${pad(now.getDate())}-${pad(now.getHours())}${pad(now.getMinutes())}.json`;
}

/** Reads the 그뚠 settings of one account: devices with widget copies and screens, presets, account theme. */
export async function collectGeuttunBackup(firestore: Firestore, uid: string, exportedAt = new Date()): Promise<GeuttunBackupInput> {
  const user = ['users', uid] as const;
  const [devices, presets, theme] = await Promise.all([
    getDocs(collection(firestore, ...user, 'devices')),
    getDocs(collection(firestore, ...user, 'geuttunPresets')),
    getDoc(doc(firestore, ...user, 'geuttunSettings', 'theme')),
  ]);
  const deviceEntries = await Promise.all(devices.docs.map(async device => {
    const [widgets, displays] = await Promise.all([getDocs(collection(device.ref, 'widgets')), getDocs(collection(device.ref, 'displays'))]);
    return {
      id: device.id,
      data: device.data(),
      widgets: widgets.docs.map(entry => ({ id: entry.id, data: entry.data() })),
      displays: displays.docs.map(entry => ({ id: entry.id, data: entry.data() })),
    };
  }));
  const presetEntries = await Promise.all(presets.docs.map(async preset => {
    const widgets = await getDocs(collection(preset.ref, 'widgets'));
    const count = Number.isInteger(preset.data().widgetCount) ? preset.data().widgetCount as number : 0;
    return {
      id: preset.id,
      data: preset.data(),
      // Only widgets of the current version (index < widgetCount), in index order.
      widgets: widgets.docs
        .filter(entry => Number(entry.id) < count && entry.data().presetVersion === preset.data().version)
        .sort((a, b) => Number(a.id) - Number(b.id))
        .map(entry => ({ id: entry.id, data: entry.data() })),
    };
  }));
  return { exportedAt, accountTheme: theme.exists() ? theme.data() : null, devices: deviceEntries, presets: presetEntries };
}
