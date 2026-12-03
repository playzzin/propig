// Where a widget is, in words: "보조 모니터 · 오른쪽 아래". The shared 그뚠 design rules use words for
// positions and show the numbers only when the user expands a widget.
import type { WidgetPlacement } from '@/lib/geuttunControl';
import type { DeviceDisplay } from '@/lib/geuttunDevices';

type Screen = Pick<DeviceDisplay, 'name' | 'primary' | 'scale' | 'bounds' | 'workArea'>;

/** A name for each screen: 화면 (one), 주·보조 모니터 (two), 왼쪽·가운데·오른쪽 (three), 모니터 N (more). */
export function screenNames(displays: readonly Screen[]): Map<string, string> {
  const names = new Map<string, string>();
  if (displays.length === 1) names.set(displays[0].name, '화면');
  else if (displays.length === 2) displays.forEach(display => names.set(display.name, display.primary ? '주 모니터' : '보조 모니터'));
  else {
    const byX = [...displays].sort((a, b) => a.bounds.x - b.bounds.x || a.bounds.y - b.bounds.y);
    byX.forEach((display, index) => names.set(display.name, displays.length === 3
      ? ['왼쪽 모니터', '가운데 모니터', '오른쪽 모니터'][index]
      : `모니터 ${index + 1}`));
  }
  return names;
}

/** 왼쪽 위 … 오른쪽 아래, or 가운데, from where the widget's centre is in thirds of the area. */
function area(centerX: number, centerY: number, width: number, height: number): string {
  const column = centerX < width / 3 ? '왼쪽' : centerX > (width * 2) / 3 ? '오른쪽' : '';
  const row = centerY < height / 3 ? '위' : centerY > (height * 2) / 3 ? '아래' : '';
  if (column && row) return `${column} ${row}`;
  return column || row || '가운데';
}

export function placementWords(placement: WidgetPlacement, displays: readonly Screen[]): string {
  if (displays.length === 0) return '화면 정보 없음 · 좌표로만 알려진 위치';
  const names = screenNames(displays);
  if (placement.monitor != null) {
    const screen = displays.find(display => display.name === placement.monitor);
    if (!screen) return `기기가 보고하지 않는 화면(${placement.monitor})`;
    const width = screen.workArea.width / screen.scale;
    const height = screen.workArea.height / screen.scale;
    return `${names.get(screen.name)} · ${area(placement.x + placement.width / 2, placement.y + placement.height / 2, width, height)}`;
  }
  // An absolute placement in primary DIP: find the screen that holds its centre in physical pixels.
  const primary = displays.find(display => display.primary) ?? displays[0];
  const cx = (placement.x + placement.width / 2) * primary.scale;
  const cy = (placement.y + placement.height / 2) * primary.scale;
  const screen = displays.find(display => cx >= display.bounds.x && cx <= display.bounds.x + display.bounds.width
    && cy >= display.bounds.y && cy <= display.bounds.y + display.bounds.height) ?? primary;
  return `${names.get(screen.name)} · ${area(cx - screen.workArea.x, cy - screen.workArea.y, screen.workArea.width, screen.workArea.height)}`;
}
