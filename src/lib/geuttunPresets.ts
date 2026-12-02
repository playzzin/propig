// Windows widget presets (조합): users/{uid}/geuttunPresets/{presetId} with one document per widget
// in widgets/{index}. Each save writes the preset (version + 1) and all its widgets in one commit.
// Rectangles are 0..1 ratios of the target monitor's work area, so a preset survives a different
// resolution or DPI. A device applies a preset through a device change request that pins
// presetId, generation and presetVersion. Contract: docs/geuttun-3device-widget-plan.md (조합).
import {
  collection,
  doc,
  onSnapshot,
  runTransaction,
  serverTimestamp,
  type DocumentData,
  type Firestore,
} from 'firebase/firestore';
import { isGeuttunAccentId, isGeuttunThemeId, type GeuttunThemeChoice } from './geuttunTheme';

export const PRESET_WIDGETS_MAX = 32;
export const PRESET_NAME_MAX = 40;
export const PRESET_MONITOR_SLOTS = 8;

export interface PresetRect {
  x: number;
  y: number;
  width: number;
  height: number;
}

export interface PresetWidgetOptions {
  layer?: 'desktop' | 'topmost';
  locked?: boolean;
  opacity?: number;
  scale?: number;
  items?: string[];
  themeOverride?: GeuttunThemeChoice;
}

export interface PresetWidget {
  type: string;
  /** 0 is the primary monitor; others follow the device's left-to-right, top-to-bottom order. */
  monitorSlot: number;
  rect: PresetRect;
  options?: PresetWidgetOptions;
}

export interface GeuttunPresetSummary {
  id: string;
  name: string;
  kind: 'windows';
  /** Random id set when the preset is created and kept across saves; a recreated preset gets a new one. */
  generation: string;
  version: number;
  widgetCount: number;
  updatedAt: Date | null;
}

/** What an editor loaded or a request pinned: the preset generation and its version. */
export interface PresetRevision {
  generation: string;
  version: number;
}

export interface GeuttunPreset extends GeuttunPresetSummary {
  widgets: PresetWidget[];
}

const PRESET_ID = /^[A-Za-z0-9_-]{1,64}$/;
const WIDGET_TYPE = /^[a-z0-9][a-z0-9-]{0,47}$/;
const TOKEN = /^[a-z0-9][a-z0-9._-]{0,63}$/;
const UNSAFE_TEXT = /[A-Za-z][A-Za-z0-9+.-]*:\/\/|[A-Za-z]:[\\/]|\\\\/;

export function isPresetId(value: unknown): value is string {
  return typeof value === 'string' && PRESET_ID.test(value);
}

const ratio = (value: unknown, allowZero: boolean) =>
  typeof value === 'number' && Number.isFinite(value) && value <= 1 && (allowZero ? value >= 0 : value > 0);

function optionsProblem(options: PresetWidgetOptions): string | null {
  for (const [key, value] of Object.entries(options)) {
    if (value === undefined) continue;
    if (key === 'layer' && (value === 'desktop' || value === 'topmost')) continue;
    if (key === 'locked' && typeof value === 'boolean') continue;
    if (key === 'opacity' && Number.isInteger(value) && value >= 10 && value <= 100) continue;
    if (key === 'scale' && Number.isInteger(value) && value >= 25 && value <= 400) continue;
    if (key === 'items' && Array.isArray(value) && value.length <= 32 && value.every(item => typeof item === 'string' && TOKEN.test(item))) continue;
    if (key === 'themeOverride' && value && typeof value === 'object' &&
      Object.entries(value).every(([name, entry]) =>
        (name === 'theme' && isGeuttunThemeId(entry)) || (name === 'accent' && isGeuttunAccentId(entry)))) continue;
    return key;
  }
  return null;
}

/** Mirrors validGeuttunPreset in firestore.rules. Returns the first offending field, or null. */
export function presetProblem(preset: Pick<GeuttunPreset, 'name' | 'widgets'>): string | null {
  const name = preset.name.trim();
  if (!name || name.length > PRESET_NAME_MAX || UNSAFE_TEXT.test(name)) return 'name';
  if (!Array.isArray(preset.widgets) || preset.widgets.length > PRESET_WIDGETS_MAX) return 'widgets';
  for (const [index, widget] of preset.widgets.entries()) {
    if (!WIDGET_TYPE.test(widget.type)) return `widgets[${index}].type`;
    if (!Number.isInteger(widget.monitorSlot) || widget.monitorSlot < 0 || widget.monitorSlot >= PRESET_MONITOR_SLOTS) {
      return `widgets[${index}].monitorSlot`;
    }
    const { x, y, width, height } = widget.rect;
    if (!ratio(x, true) || !ratio(y, true) || !ratio(width, false) || !ratio(height, false)) return `widgets[${index}].rect`;
    const option = widget.options ? optionsProblem(widget.options) : null;
    if (option) return `widgets[${index}].options.${option}`;
  }
  return null;
}

export function readPresetSummary(id: string, data: DocumentData): GeuttunPresetSummary | null {
  if (data.kind !== 'windows' || !Number.isInteger(data.version) || !Number.isInteger(data.widgetCount) ||
    typeof data.generation !== 'string') return null;
  return {
    id,
    name: typeof data.name === 'string' ? data.name : id,
    kind: 'windows',
    generation: data.generation,
    version: data.version,
    widgetCount: data.widgetCount,
    updatedAt: data.updatedAt && typeof data.updatedAt.toDate === 'function' ? data.updatedAt.toDate() : null,
  };
}

const presetsPath = (uid: string) => ['users', uid, 'geuttunPresets'] as const;

export function subscribePresets(
  db: Firestore,
  uid: string,
  next: (presets: GeuttunPresetSummary[]) => void,
  fail: (error: Error) => void,
): () => void {
  return onSnapshot(
    collection(db, ...presetsPath(uid)),
    snapshot => next(snapshot.docs
      .map(entry => readPresetSummary(entry.id, entry.data()))
      .filter((entry): entry is GeuttunPresetSummary => entry != null)
      .sort((a, b) => a.name.localeCompare(b.name, 'ko'))),
    fail,
  );
}

export class PresetConflictError extends Error {
  constructor(readonly expectedVersion: number | null, readonly currentVersion: number | null) {
    super(currentVersion == null
      ? '조합이 이미 삭제되었습니다. 목록을 새로 고친 뒤 다시 시도해 주세요.'
      : '다른 곳에서 조합을 먼저 저장했습니다. 최신 조합을 불러온 뒤 다시 저장해 주세요.');
    this.name = 'PresetConflictError';
  }
}

/**
 * A save racing another save is checked by the rules against the winner's version and fails with
 * permission-denied. Running the transaction again reads the new version, which then surfaces as
 * PresetConflictError instead of a raw permission error.
 */
async function retryAfterRace<T>(run: () => Promise<T>, attempts = 3): Promise<T> {
  for (let attempt = 1; ; attempt += 1) {
    try {
      return await run();
    } catch (error) {
      if ((error as { code?: string }).code !== 'permission-denied' || attempt >= attempts) throw error;
    }
  }
}

const revisionOf = (data: DocumentData | undefined): PresetRevision | null =>
  data && Number.isInteger(data.version) && typeof data.generation === 'string'
    ? { generation: data.generation, version: data.version }
    : null;

const sameRevision = (a: PresetRevision | null | undefined, b: PresetRevision | null) =>
  a == null ? b == null : b != null && a.generation === b.generation && a.version === b.version;

/**
 * Loads one consistent preset version: widgets 0..widgetCount-1, each stamped with that version.
 * Returns null when the preset is missing, is not at `expected` (generation and version, when
 * given), or a widget of this version is missing. A device applying a request passes the pinned
 * presetGeneration and presetVersion and rejects with `conflict` on null.
 */
export async function loadPreset(
  db: Firestore,
  uid: string,
  presetId: string,
  expected?: PresetRevision,
): Promise<GeuttunPreset | null> {
  const ref = doc(db, ...presetsPath(uid), presetId);
  return runTransaction(db, async transaction => {
    const snapshot = await transaction.get(ref);
    const summary = snapshot.exists() ? readPresetSummary(snapshot.id, snapshot.data()) : null;
    if (!summary || (expected !== undefined && !sameRevision(expected, summary))) return null;
    const widgets: PresetWidget[] = [];
    for (let index = 0; index < summary.widgetCount; index += 1) {
      const entry = await transaction.get(doc(ref, 'widgets', String(index)));
      const data = entry.exists() ? entry.data() : null;
      if (!data || data.presetVersion !== summary.version) return null;
      widgets.push({
        type: data.type,
        monitorSlot: data.monitorSlot,
        rect: data.rect,
        ...(data.options ? { options: data.options } : {}),
      });
    }
    return { ...summary, widgets };
  });
}

/**
 * Creates a preset (`expected` null, with a new random generation) or saves the next version of the
 * one the editor loaded (`expected` = the generation and version it read). The preset and every widget go in one transaction that
 * also deletes every index from the new count up to the maximum, so a shrinking save leaves no
 * stale widget. If someone else saved or deleted it first, PresetConflictError is thrown.
 * Device requests pin the version; a device rejects a request whose pinned version is no longer
 * current. Returns the saved version.
 */
export async function savePreset(
  db: Firestore,
  uid: string,
  presetId: string,
  preset: Pick<GeuttunPreset, 'name' | 'widgets'>,
  expected: PresetRevision | null,
): Promise<PresetRevision> {
  if (!isPresetId(presetId)) throw new Error('조합 ID가 올바르지 않습니다.');
  const problem = presetProblem(preset);
  if (problem) throw new Error(`조합 형식이 올바르지 않습니다: ${problem}`);
  const ref = doc(db, ...presetsPath(uid), presetId);
  return retryAfterRace(() => runTransaction(db, async transaction => {
    const current = await transaction.get(ref);
    const currentRevision = current.exists() ? revisionOf(current.data()) : null;
    if (!sameRevision(expected, currentRevision)) {
      throw new PresetConflictError(expected?.version ?? null, currentRevision?.version ?? null);
    }
    const version = (currentRevision?.version ?? 0) + 1;
    const generation = currentRevision?.generation ?? doc(collection(db, ...presetsPath(uid))).id;
    transaction.set(ref, {
      name: preset.name.trim(),
      kind: 'windows',
      generation,
      version,
      widgetCount: preset.widgets.length,
      updatedAt: serverTimestamp(),
    });
    preset.widgets.forEach((widget, index) => {
      transaction.set(doc(ref, 'widgets', String(index)), {
        type: widget.type,
        monitorSlot: widget.monitorSlot,
        rect: widget.rect,
        ...(widget.options ? { options: widget.options } : {}),
        presetVersion: version,
      });
    });
    for (let index = preset.widgets.length; index < PRESET_WIDGETS_MAX; index += 1) {
      transaction.delete(doc(ref, 'widgets', String(index)));
    }
    return { generation, version };
  }));
}

/**
 * Deletes the preset with every widget index in one transaction. With `expected`, a preset someone
 * saved or recreated since it was loaded is not deleted (PresetConflictError). Requests that pinned
 * the deleted preset are rejected by the device with `conflict`, also after the id is reused,
 * because a recreated preset has a new generation.
 */
export async function deletePreset(db: Firestore, uid: string, presetId: string, expected?: PresetRevision): Promise<void> {
  const ref = doc(db, ...presetsPath(uid), presetId);
  await retryAfterRace(() => runTransaction(db, async transaction => {
    const current = await transaction.get(ref);
    const currentRevision = current.exists() ? revisionOf(current.data()) : null;
    if (expected !== undefined && !sameRevision(expected, currentRevision)) {
      throw new PresetConflictError(expected.version, currentRevision?.version ?? null);
    }
    transaction.delete(ref);
    for (let index = 0; index < PRESET_WIDGETS_MAX; index += 1) transaction.delete(doc(ref, 'widgets', String(index)));
  }));
}
