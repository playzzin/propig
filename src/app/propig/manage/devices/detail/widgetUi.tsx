import {
  AppWindow,
  Bookmark,
  Calculator,
  CalendarCheck,
  CalendarDays,
  CalendarRange,
  Clock3,
  Cpu,
  Gauge,
  Keyboard,
  LayoutDashboard,
  ListTodo,
  NotebookPen,
  PanelBottom,
  StickyNote,
  TrendingUp,
  type LucideIcon,
} from 'lucide-react';
import type { WidgetPlacement } from '@/lib/geuttunControl';

const WIDGET_ICONS: Record<string, LucideIcon> = {
  clock: Clock3, calendar: CalendarDays, memo: StickyNote, 'sticky-notes': StickyNote, 'memo-workspace': NotebookPen,
  todo: ListTodo, 'todo-planner': CalendarRange, system: Cpu, usage: Gauge, market: TrendingUp, calculator: Calculator,
  dock: PanelBottom, bookmarks: Bookmark, summary: LayoutDashboard, dashboard: LayoutDashboard, 'habit-daily': CalendarCheck,
  'geuttun-xl': Keyboard, 'geuttun-n4': Keyboard,
  mirabox: Keyboard, 'mirabox-n4': Keyboard,
};

export function WidgetIcon({ kind, size = 18 }: { kind: string; size?: number }) {
  const Icon = WIDGET_ICONS[kind] ?? AppWindow;
  return <Icon size={size} aria-hidden="true" />;
}

/** "DISPLAY1 · 40, 40 · 320 × 180": the screen, the top-left corner and the size, in device pixels. */
export const placementText = (placement: WidgetPlacement) =>
  `${placement.monitor ?? '가상 데스크톱'} · ${Math.round(placement.x)}, ${Math.round(placement.y)} · ${Math.round(placement.width)} × ${Math.round(placement.height)}`;
