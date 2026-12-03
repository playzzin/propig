import type { ChangeRequestRecord } from '@/lib/geuttunChangeRequests';
import { isLegacyWindowsHabitWidget, windowsWidgetCopies } from '@/lib/geuttunControl';
import type { DeviceKind, DeviceWidgetRecord } from '@/lib/geuttunDevices';

/**
 * One boundary for widgets 그뚠뎃 retired, used by every manage screen (list, overview, detail,
 * diagnostics) so counts and histories agree:
 * - 버킷리스트 copies (ID `bucket`, or any ID whose kind is `bucket`) and requests sent to them are
 *   not shown or counted.
 * - Older habit windows (habit, habit-stats/manage/manual) collapse into the one habit tracker:
 *   shown read-only when the device has no current tracker copy, never editable, and their
 *   request history stays under the tracker's name.
 * Android reports its own catalog and is shown as it is.
 */

const isRetiredCopy = (widget: Pick<DeviceWidgetRecord, 'id' | 'kind'>) => widget.id === 'bucket' || widget.kind === 'bucket';

/** Copies the screens show and count (Windows: the current catalog plus a read-only older tracker). */
export function shownCopies(kind: DeviceKind, widgets: readonly DeviceWidgetRecord[]): DeviceWidgetRecord[] {
  return kind === 'windows' ? windowsWidgetCopies(widgets) : [...widgets];
}

/** Copies that can be edited (Windows: without the read-only older tracker). */
export function editableCopies(kind: DeviceKind, widgets: readonly DeviceWidgetRecord[]): DeviceWidgetRecord[] {
  const shown = shownCopies(kind, widgets);
  return kind === 'windows' ? shown.filter(widget => !isLegacyWindowsHabitWidget(widget)) : shown;
}

/** "2개" or "2개 · 읽기 전용 1개": the same count text on the device list and the device page. */
export function copyCountText(kind: DeviceKind, widgets: readonly DeviceWidgetRecord[]): string {
  const editable = editableCopies(kind, widgets).length;
  const readOnly = shownCopies(kind, widgets).length - editable;
  return `${editable}개${readOnly ? ` · 읽기 전용 ${readOnly}개` : ''}`;
}

/** Requests the screens show and count: without requests to retired 버킷리스트 copies. */
export function shownRequests(kind: DeviceKind, requests: readonly ChangeRequestRecord[], widgets: readonly DeviceWidgetRecord[] | null): ChangeRequestRecord[] {
  if (kind !== 'windows') return [...requests];
  const retired = new Set(['bucket', ...(widgets ?? []).filter(isRetiredCopy).map(widget => widget.id)]);
  return requests.filter(request => !(request.target === 'widget' && request.widgetId && retired.has(request.widgetId)));
}

/** widgetId → kind for naming requests; older habit windows read as the habit tracker. */
export function requestWidgetKinds(kind: DeviceKind, widgets: readonly DeviceWidgetRecord[]): Record<string, string> {
  return Object.fromEntries(widgets.map(widget => [
    widget.id, kind === 'windows' && isLegacyWindowsHabitWidget(widget) ? 'habit-daily' : widget.kind,
  ]));
}
