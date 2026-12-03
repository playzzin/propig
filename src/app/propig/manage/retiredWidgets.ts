import type { ChangeRequestRecord } from '@/lib/geuttunChangeRequests';
import { isLegacyWindowsHabitWidget, widgetCopyIssues, windowsWidgetCopies, type WidgetCopyIssue } from '@/lib/geuttunControl';
import type { DeviceDisplay, DeviceKind, DeviceRecord, DeviceWidgetRecord } from '@/lib/geuttunDevices';
import { WINDOWS_RETIRED_BUCKET_ID, isWindowsWidgetId } from './devices/detail/windowsPlacement';

/**
 * One boundary for widgets 그뚠뎃 retired, used by every manage screen (list, overview, detail,
 * diagnostics) so counts and histories agree:
 * - 버킷리스트 copies (ID `bucket`, or any ID whose kind is `bucket`) and requests sent to them are
 *   not shown or counted.
 * - Older habit windows (habit, habit-stats/manage/manual) collapse into the one habit tracker:
 *   shown read-only when the device has no current tracker copy, never editable, and their
 *   request history stays under the tracker's name.
 * Android reports its own catalog and is shown as it is.
 * Integrity checks (reported count, stale copies) use the raw copies; only what is shown follows
 * this boundary.
 */

const isRetiredCopy = (widget: Pick<DeviceWidgetRecord, 'id' | 'kind'>) => widget.id === WINDOWS_RETIRED_BUCKET_ID || widget.kind === WINDOWS_RETIRED_BUCKET_ID;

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

/**
 * Requests the screens show and count. On Windows a widget request is hidden when it names a
 * 버킷리스트 copy, or when no copy has its ID and the ID is not in the 그뚠뎃 catalog: a request has
 * no kind, and once a device's sync removes a retired copy under another ID, the ID alone tells
 * that no Windows device can apply it any more.
 *
 * Scope and limit: this also hides requests for any other ID outside the catalog that has no copy,
 * whether or not it was a retired widget (for example a hand-made "memo-note" or "carry-clock"
 * failure). 그뚠뎃's device registration only reports catalog IDs, and no path that reported other
 * IDs was found in its history, so this only affects data written outside the apps; requests for
 * catalog widgets (memo included) keep their history after the copy is gone.
 */
export function shownRequests(kind: DeviceKind, requests: readonly ChangeRequestRecord[], widgets: readonly DeviceWidgetRecord[] | null): ChangeRequestRecord[] {
  if (kind !== 'windows') return [...requests];
  const copies = new Map((widgets ?? []).map(widget => [widget.id, widget]));
  const retired = (id: string) => {
    if (id === WINDOWS_RETIRED_BUCKET_ID) return true;
    const copy = copies.get(id);
    return copy ? isRetiredCopy(copy) : !isWindowsWidgetId(id);
  };
  return requests.filter(request => !(request.target === 'widget' && request.widgetId && retired(request.widgetId)));
}

/**
 * Copy integrity for diagnostics: compared with the raw copies (what the device uploaded and
 * counts), with issues about copies the screens do not show left out.
 */
export function copyIntegrityIssues(
  device: Pick<DeviceRecord, 'kind' | 'lastSeenAt' | 'widgetCount'>,
  widgets: readonly DeviceWidgetRecord[],
  displays: readonly DeviceDisplay[] | null,
  now: number,
): WidgetCopyIssue[] {
  const shown = new Set(shownCopies(device.kind, widgets).map(widget => widget.id));
  return widgetCopyIssues(device, widgets, displays, now).filter(issue => issue.kind !== 'unknown-monitor' || shown.has(issue.widgetId));
}

/** widgetId → kind for naming requests; older habit windows read as the habit tracker. */
export function requestWidgetKinds(kind: DeviceKind, widgets: readonly DeviceWidgetRecord[]): Record<string, string> {
  return Object.fromEntries(widgets.map(widget => [
    widget.id, kind === 'windows' && isLegacyWindowsHabitWidget(widget) ? 'habit-daily' : widget.kind,
  ]));
}
