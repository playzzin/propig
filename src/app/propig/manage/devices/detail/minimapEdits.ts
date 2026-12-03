// What a minimap input changes: only the axes the user moved, before fitting. The minimap shows the
// fitted placement (windowsPlacement.ts); the request carries these axes, and the transaction fits
// them over the latest pending request. scripts/verify-geuttun-minimap-edits.mjs checks the
// combinations (input path × axis × same or another screen × scale × another writer's change).
// No React or Firebase imports beyond the geometry helpers, so the check can load it directly.
import {
  nudgePlacement,
  placementRect,
  rectToPlacement,
  type MinimapLayout,
  type WidgetPlacement,
} from '@/lib/geuttunControl';
import type { DeviceRect } from '@/lib/geuttunDevices';

export type PlacementEdit = Partial<WidgetPlacement>;

/** Physical pixels below this count as no movement on that axis. */
const STILL_PX = 0.5;

/** Arrow keys and the pad: one step on one axis (Shift resizes), from what the minimap shows. */
export function keyEdit(shown: WidgetPlacement, key: string, shift: boolean, step: number): PlacementEdit | null {
  const stepped = nudgePlacement(shown, key, shift, step);
  if (!stepped) return null;
  const axis: keyof WidgetPlacement = key === 'ArrowLeft' || key === 'ArrowRight' ? (shift ? 'width' : 'x') : (shift ? 'height' : 'y');
  return { [axis]: stepped[axis] };
}

/** The scale a placement's DIP use: its screen's, or the primary screen's for an absolute placement. */
function scaleOf(placement: WidgetPlacement, layout: Pick<MinimapLayout, 'mode' | 'displays'>): number {
  if (layout.mode !== 'displays') return 1;
  const displays = layout.displays.map(entry => entry.display);
  const screen = placement.monitor != null ? displays.find(display => display.name === placement.monitor) : null;
  return (screen ?? displays.find(display => display.primary) ?? displays[0])?.scale || 1;
}

/**
 * Dragging the widget. On the same screen only the axes that moved are set; a drop on another
 * screen sets the screen and both coordinates in that screen's work area (they are relative to it).
 * `start` is the placement shown when the drag began and `startRect` its rectangle on the minimap.
 */
export function moveEdit(start: WidgetPlacement, startRect: DeviceRect, dropped: DeviceRect, layout: Pick<MinimapLayout, 'mode' | 'displays'>): PlacementEdit {
  const target = rectToPlacement(dropped, start, layout);
  if (target.monitor !== start.monitor) return { monitor: target.monitor, x: target.x, y: target.y };
  const edit: PlacementEdit = {};
  if (Math.abs(dropped.x - startRect.x) >= STILL_PX) edit.x = target.x;
  if (Math.abs(dropped.y - startRect.y) >= STILL_PX) edit.y = target.y;
  return edit;
}

/**
 * Dragging the corner handle. The widget stays on its screen (the PC resizes it there), so the size
 * change is read with that screen's scale even if the rectangle now reaches another screen, and only
 * the sides that moved are set.
 */
export function resizeEdit(start: WidgetPlacement, startRect: DeviceRect, dropped: DeviceRect, layout: Pick<MinimapLayout, 'mode' | 'displays'>): PlacementEdit {
  const scale = scaleOf(start, layout);
  const edit: PlacementEdit = {};
  const round1 = (value: number) => Math.round(value * 10) / 10;
  if (Math.abs(dropped.width - startRect.width) >= STILL_PX) edit.width = round1(start.width + (dropped.width - startRect.width) / scale);
  if (Math.abs(dropped.height - startRect.height) >= STILL_PX) edit.height = round1(start.height + (dropped.height - startRect.height) / scale);
  return edit;
}

/** The rectangle the minimap draws for a placement (re-exported for the check). */
export { placementRect };
