// How 그뚠뎃 (apps/habit-windows) places a widget it receives in a change request, so the minimap
// previews and sends what the PC will actually apply. Values and rules come from the C# sources and
// scripts/verify-geuttun-windows-placement-parity.mjs fails when they drift apart:
// - WindowsControlPlan.ApplyGeometry: a named screen's work area, or for an absolute placement the
//   screen that holds its centre, in primary-screen DIP.
// - WindowsControlPlan.Place: the plan minimum (half the base size for the launcher, otherwise
//   240 × 230 DIP), FitSize, invalid below the minimum,
//   Fit into the work area, and PixelDip (round to the physical pixel grid, half to even).
// - WidgetPresentation.FitSize: a size no larger than the work area; decks and launcher scale as a whole.
// - Window minimums: HabitApp.OpenWidget (240 × 230), HabitApp.Habits for the habit tracker (260 × 250).
// - WidgetManager.WidgetEntry.All and PcWidgetWindows.Panels identify requests in history,
//   even for older devices. A PC's current catalog may expose only a subset.
// This file has no React or Firebase imports so the parity script can load it directly.

export interface Size { width: number; height: number }

/** A placement as the minimap edits it: DIP relative to the named screen's work area. */
export interface WindowsPlacement { monitor: string | null; x: number; y: number; width: number; height: number }

/** A screen as devices report it: physical pixels and the scale factor (1.25 for 125%). */
export interface WindowsScreen {
  name: string;
  primary: boolean;
  scale: number;
  bounds: { x: number; y: number; width: number; height: number };
  workArea: { x: number; y: number; width: number; height: number };
}

type Rect = { x: number; y: number; width: number; height: number };

/** WindowsControlPlan.Place minimum for ordinary widgets. */
export const WINDOWS_PLAN_MINIMUM: Size = { width: 240, height: 230 };

/** Window minimum sizes (MinWidth/MinHeight) that are larger than the plan minimum. */
export const WINDOWS_WINDOW_MINIMUMS: Readonly<Record<string, Size>> = {
  'habit-daily': { width: 260, height: 250 },
};

/** Deck IDs from GeuttunDeckRoutes.IsDeck. */
export const WINDOWS_DECK_IDS: readonly string[] = ['geuttun-xl'];

// LauncherBaseSize(): vertical strip of four 34 DIP cells, three gaps and a 42 DIP rail.
export const LAUNCHER_ID = 'quick-launcher';
const LAUNCHER_BASE: Readonly<Size> = { width: 44, height: 187 };
const LAUNCHER_MINIMUM = { width: LAUNCHER_BASE.width / 2, height: LAUNCHER_BASE.height / 2 };

/** WidgetEntry.All with PcWidgetWindows.Panels, including IDs in older request histories. */
export const WINDOWS_WIDGET_IDS: readonly string[] = [
  'todo-planner', 'memo-workspace', 'sticky-notes', 'habit-daily', LAUNCHER_ID,
  'system', 'clock', 'usage', 'geuttun-xl', 'market',
  'calculator', 'bookmarks', 'dashboard', 'store', 'guide',
];

/** Older habit window IDs (WidgetEntry.LegacyTodayHabitId and HabitViews) that resolve to the tracker. */
export const WINDOWS_LEGACY_HABIT_IDS: readonly string[] = ['habit', 'habit-stats', 'habit-manage', 'habit-manual'];

/** WidgetEntry.RetiredBucketId. */
export const WINDOWS_RETIRED_BUCKET_ID = 'bucket';

/** The smallest size the PC keeps for this widget: the plan minimum, raised by its window minimum. */
export function windowsMinimum(kind: string): Size {
  if (kind === LAUNCHER_ID) return { ...LAUNCHER_MINIMUM };
  const window = WINDOWS_WINDOW_MINIMUMS[kind];
  return {
    width: Math.max(WINDOWS_PLAN_MINIMUM.width, window?.width ?? 0),
    height: Math.max(WINDOWS_PLAN_MINIMUM.height, window?.height ?? 0),
  };
}

/** .NET Math.Round(double): to the nearest integer, a half to the even neighbour. */
export function roundHalfEven(value: number): number {
  const floor = Math.floor(value);
  const fraction = value - floor;
  if (Math.abs(fraction - 0.5) < 1e-9) return floor % 2 === 0 ? floor : floor + 1;
  return Math.round(value);
}

const tidy = (value: number) => Math.round(value * 1e6) / 1e6;

/** WidgetPresentation.FitSize accepts presets close to the vertical strip's proportions. */
function launcherSize(requested: Size): Size {
  const w = requested.width / LAUNCHER_BASE.width;
  const h = requested.height / LAUNCHER_BASE.height;
  const preset = Number.isFinite(w) && Number.isFinite(h) && w >= 0.49 && w <= 3.01 && Math.abs(w - h) < 0.06;
  return preset ? requested : LAUNCHER_BASE;
}

/**
 * WindowsControlPlan.Place on one screen. `raw` is in that screen's DIP (absolute). Returns the
 * rectangle the PC stores, or null where Place throws ControlRejected("invalid"): the size after
 * FitSize is below the plan minimum for this widget.
 */
function place(raw: Rect, kind: string, screen: WindowsScreen): Rect | null {
  const scale = screen.scale;
  const work = { x: screen.workArea.x / scale, y: screen.workArea.y / scale, width: screen.workArea.width / scale, height: screen.workArea.height / scale };
  // The plan minimum, raised to the widget window's own minimum (the habit tracker's 260 × 250): the
  // window ends up at least that large, and FitSize still keeps it inside the work area.
  const minimum = windowsMinimum(kind);
  const requested = { width: Math.max(minimum.width, raw.width), height: Math.max(minimum.height, raw.height) };
  let size: Size;
  if (kind === LAUNCHER_ID || WINDOWS_DECK_IDS.includes(kind)) {
    const source = kind === LAUNCHER_ID ? launcherSize(requested) : requested;
    const factor = Math.min(1, work.width / source.width, work.height / source.height);
    size = { width: source.width * factor, height: source.height * factor };
  } else {
    size = { width: Math.min(requested.width, work.width), height: Math.min(requested.height, work.height) };
  }
  const planMinimum = kind === LAUNCHER_ID ? LAUNCHER_MINIMUM : WINDOWS_PLAN_MINIMUM;
  if (size.width < planMinimum.width || size.height < planMinimum.height) return null;
  // WidgetMonitor.Fit on the absolute work area, then PixelDip on every edge.
  const left = Math.min(Math.max(raw.x, work.x), Math.max(work.x, work.x + work.width - size.width));
  const top = Math.min(Math.max(raw.y, work.y), Math.max(work.y, work.y + work.height - size.height));
  const pixelDip = (value: number) => roundHalfEven(value * scale) / scale;
  return { x: pixelDip(left), y: pixelDip(top), width: pixelDip(size.width), height: pixelDip(size.height) };
}

function absoluteFrame(placement: WindowsPlacement, usable: readonly WindowsScreen[]) {
  const primary = usable.find(screen => screen.primary) ?? usable[0];
  const primaryScale = primary.scale;
  const pixels = { x: placement.x * primaryScale, y: placement.y * primaryScale, width: placement.width * primaryScale, height: placement.height * primaryScale };
  const center = { x: pixels.x + pixels.width / 2, y: pixels.y + pixels.height / 2 };
  const target = usable.find(screen => center.x >= screen.bounds.x && center.x <= screen.bounds.x + screen.bounds.width
    && center.y >= screen.bounds.y && center.y <= screen.bounds.y + screen.bounds.height) ?? primary;
  return { primaryScale, pixels, target };
}

/** Resize intent from the minimap. Keep the two sides together before Windows checks the preset. */
export function resizeLauncher(start: WindowsPlacement, axis: 'width' | 'height', value: number, screens: readonly WindowsScreen[]): Size {
  // Absolute sizes are in primary DIP, but Windows tests the preset in the target display's DIP.
  let ratio = 1;
  if (start.monitor == null && screens.length) {
    const { target, primaryScale } = absoluteFrame(start, screens);
    ratio = target.scale / primaryScale;
  }
  const zoom = Math.max(0.5 * ratio, Math.min(3 * ratio, value / LAUNCHER_BASE[axis]));
  return { width: LAUNCHER_BASE.width * zoom, height: LAUNCHER_BASE.height * zoom };
}

/**
 * The placement the PC applies for `placement` (WindowsControlPlan.ApplyGeometry + Place), or null
 * when the PC would reject it as invalid.
 * - On a named screen: DIP from that screen's work area origin.
 * - Without a screen name (an absolute placement): primary-screen DIP. The PC finds the screen whose
 *   physical bounds hold the centre (else the primary one), places it there and reports it back in
 *   primary DIP. ApplyGeometry takes displays[0] as the primary screen; the web uses the screen
 *   marked primary (devices list it first).
 * - Without screens (older devices) or on a screen the device no longer reports, the PC rejects the
 *   placement as invalid (ApplyGeometry), so this returns null as well.
 */
export function fitWindowsPlacement(placement: WindowsPlacement, kind: string, screens: readonly WindowsScreen[] | null): WindowsPlacement | null {
  const usable = (screens ?? []).filter(screen => screen.scale > 0);
  if (usable.length === 0) return null;
  if (placement.monitor != null) {
    const screen = usable.find(entry => entry.name === placement.monitor);
    if (!screen) return null;
    const work = { x: screen.workArea.x / screen.scale, y: screen.workArea.y / screen.scale };
    const rect = place({ x: work.x + placement.x, y: work.y + placement.y, width: placement.width, height: placement.height }, kind, screen);
    if (!rect) return null;
    return { monitor: placement.monitor, x: tidy(rect.x - work.x), y: tidy(rect.y - work.y), width: tidy(rect.width), height: tidy(rect.height) };
  }
  const { primaryScale, pixels, target } = absoluteFrame(placement, usable);
  const scale = target.scale;
  const rect = place({ x: pixels.x / scale, y: pixels.y / scale, width: pixels.width / scale, height: pixels.height / scale }, kind, target);
  if (!rect) return null;
  const ratio = scale / primaryScale;
  return { monitor: null, x: tidy(rect.x * ratio), y: tidy(rect.y * ratio), width: tidy(rect.width * ratio), height: tidy(rect.height * ratio) };
}

const AXES = ['x', 'y', 'width', 'height'] as const;

/**
 * For a widget request: the merged changes (the pending request's axes with the user's) moved to the
 * placement the PC applies. Axes that fitting changes are added. Null when the PC would reject the
 * placement. `copy` is the copy's placement at the request's base version.
 */
export function fitMergedPlacement(merged: Record<string, unknown>, copy: WindowsPlacement, kind: string, screens: readonly WindowsScreen[] | null): Record<string, unknown> | null {
  if (!['monitor', ...AXES].some(key => key in merged)) return merged;
  const placement: WindowsPlacement = {
    monitor: 'monitor' in merged ? (merged.monitor as string | null) : copy.monitor,
    x: typeof merged.x === 'number' ? merged.x : copy.x,
    y: typeof merged.y === 'number' ? merged.y : copy.y,
    width: typeof merged.width === 'number' ? merged.width : copy.width,
    height: typeof merged.height === 'number' ? merged.height : copy.height,
  };
  const fitted = fitWindowsPlacement(placement, kind, screens);
  if (!fitted) return null;
  const next = { ...merged };
  for (const axis of AXES) {
    // DeviceRegistry.Copy rounds to tenths (away from zero). A move or resize must not
    // acquire untouched axes just because the same pixel is reported as 186.7 vs 186.666667.
    if (kind === LAUNCHER_ID && !(axis in merged)
      && Math.sign(fitted[axis]) * Math.round(Math.abs(fitted[axis]) * 10) / 10 === copy[axis]) continue;
    if (axis in merged || Math.abs(fitted[axis] - placement[axis]) > 1e-6) next[axis] = fitted[axis];
    // Like the merge, an axis that ends at the copy's value is not a change.
    if (axis in next && Math.abs(fitted[axis] - copy[axis]) <= 1e-6) delete next[axis];
  }
  if ('monitor' in next && next.monitor === copy.monitor) delete next.monitor;
  // Like mergePendingChanges: when everything is back at the copy, the edit is an explicit revert that
  // replaces the pending request, so the placement axes stay at the copy's values.
  if (Object.keys(next).length === 0) {
    return Object.fromEntries(Object.keys(merged).filter(key => key === 'monitor' || (AXES as readonly string[]).includes(key))
      .map(key => [key, key === 'monitor' ? copy.monitor : fitted[key as (typeof AXES)[number]]]));
  }
  return next;
}

/**
 * Why 그뚠뎃 would reject a placement (fitWindowsPlacement returned null): the screen it names is not
 * among the screens the device reports now (or none are), or the size cannot fit there.
 */
export function placementRejectedText(name: string, monitor: string | null | undefined, screens: readonly WindowsScreen[] | null): string {
  return !screens?.length || (monitor != null && !screens.some(screen => screen.name === monitor))
    ? `${name} 위젯을 놓을 화면이 기기에 연결돼 있지 않아 그뚠뎃이 이 배치를 받지 않습니다.`
    : `그뚠뎃은 ${name} 위젯을 이 크기로 놓을 수 없습니다(화면에 맞추면 최소 크기보다 작아집니다). 다른 크기로 조절해 주세요.`;
}

/** Recognize Windows widget requests even when a current copy is missing. */
export function isWindowsWidgetId(id: string): boolean {
  return WINDOWS_WIDGET_IDS.includes(id) || WINDOWS_LEGACY_HABIT_IDS.includes(id);
}
