// How 그뚠뎃 (apps/habit-windows) places a widget it receives in a change request, so the minimap
// previews and sends what the PC will actually apply. Values and rules come from the C# sources and
// scripts/verify-geuttun-windows-placement-parity.mjs fails when they drift apart:
// - WindowsControlPlan.Place: the plan minimum (240 × 230 DIP), FitSize, Fit into the work area,
//   and PixelDip (round to the monitor's physical pixel grid with Math.Round, half to even).
// - WidgetPresentation.FitSize: a size no larger than the work area; MiraBox decks scale down whole.
// - Window minimums: HabitApp.OpenWidget (240 × 230), HabitApp.Habits for the habit tracker (260 × 250).
// - The widget catalog (WidgetManager.WidgetEntry.All, PcWidgetWindows.Panels): the only IDs a
//   Windows device applies requests to, plus the older habit IDs it maps to the tracker.
// This file has no React or Firebase imports so the parity script can load it directly.

export interface Size { width: number; height: number }

/** A placement as the minimap edits it: DIP relative to the named screen's work area. */
export interface WindowsPlacement { monitor: string | null; x: number; y: number; width: number; height: number }

/** A screen as devices report it: physical pixels and the scale factor (1.25 for 125%). */
export interface WindowsScreen { name: string; scale: number; workArea: { x: number; y: number; width: number; height: number } }

/** WindowsControlPlan.Place: no request is placed smaller than this. */
export const WINDOWS_PLAN_MINIMUM: Size = { width: 240, height: 230 };

/** Window minimum sizes (MinWidth/MinHeight) that are larger than the plan minimum. */
export const WINDOWS_WINDOW_MINIMUMS: Readonly<Record<string, Size>> = {
  'habit-daily': { width: 260, height: 250 },
};

/** Widgets WidgetPresentation.FitSize scales down whole (PcMiraBoxModel.IsDeck). */
export const WINDOWS_DECK_IDS: readonly string[] = ['mirabox', 'mirabox-n4'];

/** WidgetEntry.All with PcWidgetWindows.Panels: the widget IDs a Windows device applies requests to. */
export const WINDOWS_WIDGET_IDS: readonly string[] = [
  'todo', 'memo', 'todo-planner', 'memo-workspace', 'sticky-notes', 'habit-daily',
  'system', 'clock', 'calendar', 'usage', 'mirabox', 'mirabox-n4', 'dock', 'market',
  'calculator', 'bookmarks', 'dashboard', 'store', 'guide',
];

/** Older habit window IDs (WidgetEntry.LegacyTodayHabitId and HabitViews) that resolve to the tracker. */
export const WINDOWS_LEGACY_HABIT_IDS: readonly string[] = ['habit', 'habit-stats', 'habit-manage', 'habit-manual'];

/** WidgetEntry.RetiredBucketId. */
export const WINDOWS_RETIRED_BUCKET_ID = 'bucket';

/** The smallest size the PC keeps for this widget: the plan minimum, raised by its window minimum. */
export function windowsMinimum(kind: string): Size {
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

/**
 * The placement the PC applies for `placement`, as WindowsControlPlan.Place computes it for a widget
 * on a named screen: minimum size, FitSize against the work area, Fit inside the work area, then the
 * monitor's physical pixel grid. Without the screen (older devices that report no screens, or a
 * placement on the virtual desktop) only the minimum size is known.
 */
export function fitWindowsPlacement(placement: WindowsPlacement, kind: string, screen: WindowsScreen | null): WindowsPlacement {
  const minimum = windowsMinimum(kind);
  const requested = { width: Math.max(minimum.width, placement.width), height: Math.max(minimum.height, placement.height) };
  if (!screen || placement.monitor == null || !(screen.scale > 0)) return { ...placement, ...requested };
  const scale = screen.scale;
  const work = { x: screen.workArea.x / scale, y: screen.workArea.y / scale, width: screen.workArea.width / scale, height: screen.workArea.height / scale };
  let size: Size;
  if (WINDOWS_DECK_IDS.includes(kind)) {
    const factor = Math.min(1, Math.min(work.width / requested.width, work.height / requested.height));
    size = { width: requested.width * factor, height: requested.height * factor };
  } else {
    size = { width: Math.min(requested.width, work.width), height: Math.min(requested.height, work.height) };
  }
  // WidgetMonitor.Fit on the absolute work area, then PixelDip on the absolute rectangle.
  const left = Math.min(Math.max(work.x + placement.x, work.x), Math.max(work.x, work.x + work.width - size.width));
  const top = Math.min(Math.max(work.y + placement.y, work.y), Math.max(work.y, work.y + work.height - size.height));
  const pixelDip = (value: number) => roundHalfEven(value * scale) / scale;
  return {
    monitor: placement.monitor,
    x: tidy(pixelDip(left) - work.x),
    y: tidy(pixelDip(top) - work.y),
    width: tidy(pixelDip(size.width)),
    height: tidy(pixelDip(size.height)),
  };
}

/** True when a Windows device can still apply a request to this widget ID (it is in its catalog). */
export function isWindowsWidgetId(id: string): boolean {
  return WINDOWS_WIDGET_IDS.includes(id) || WINDOWS_LEGACY_HABIT_IDS.includes(id);
}
