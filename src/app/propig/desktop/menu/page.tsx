'use client';

import { useSearchParams } from 'next/navigation';
import { lazy, Suspense, useEffect, useState, type ComponentType, type MouseEvent } from 'react';
import { DesktopSession, type DesktopTarget } from '@/components/desktop/DesktopSession';
import type { HabitView } from '@/components/habits/HabitTrackerApp';
import { getPropigStoreAppById } from '@/constants/propigStore';
import styles from './MenuWidget.module.css';

function LoadingScreen() {
  return <p className={styles.status} role="status">위젯을 여는 중…</p>;
}

const Dashboard = lazy(() => import('@/components/propig/PropigDashboard'));
const Store = lazy(() => import('@/components/propig/PropigStore'));
const MemoWorkspace = lazy(() => import('../../memos/page'));
const TodoPlanner = lazy(() => import('@/components/todo-list/TodoListApp'));
const BucketList = lazy(() => import('@/app/bucket-list/page'));
const Calculator = lazy(() => import('@/components/propig/PropigCalculator'));
const HabitTracker = lazy(() => import('@/components/habits/HabitTrackerApp'));
const Bookmarks = lazy(() => import('@/app/bookmarks/page'));
const StickyNotes = lazy(() => import('@/app/sticky-notes/page'));
const Guide = lazy(() => import('../../about/WidgetGuide'));

interface MenuActions {
  openPath: (path: string) => void;
  notifyHabitWrite: () => void;
  habitView: HabitView;
  setHabitView: (view: HabitView) => void;
}

const HABIT_VIEW_EVENT = 'geuttun-habit-view';
type HabitViewWindow = Window & { __geuttunHabitView?: unknown };
const habitViewPaths: Record<string, HabitView> = {
  '/habit-tracker': 'daily',
  '/habit-tracker/stats': 'stats',
  '/habit-tracker/manage': 'manage',
  '/habit-tracker/manual': 'manual',
};
// Older habit widget links use the same tracker as the current habit-daily entry.
const habitWidgetViews: Record<string, HabitView> = {
  habit: 'daily',
  'habit-daily': 'daily',
  'habit-stats': 'stats',
  'habit-manage': 'manage',
  'habit-manual': 'manual',
};

function toHabitView(value: unknown): HabitView | null {
  return typeof value === 'string' && Object.values(habitViewPaths).includes(value as HabitView) ? value as HabitView : null;
}

function habitViewForPath(path: string): HabitView | null {
  return habitViewPaths[path.replace(/\/$/, '') || '/'] ?? null;
}

// 기록·통계·관리·설명서 switch inside this one window. Windows requests a view with HABIT_VIEW_EVENT and
// window.__geuttunHabitView (DesktopWorkspace.ShowHabitView).
function HabitScreen({ notifyHabitWrite, habitView, setHabitView }: MenuActions) {
  return <HabitTracker initialView={habitView} onWorkspaceWrite={notifyHabitWrite} onViewChange={setHabitView} />;
}

const screens = {
  dashboard: ({ openPath }) => <Dashboard onOpenRoute={openPath} />,
  store: ({ openPath }) => (
    <Store
      onOpenDashboard={() => openPath('/propig')}
      onOpenApp={id => {
        const path = getPropigStoreAppById(id)?.path;
        if (path) openPath(path);
      }}
    />
  ),
  'memo-workspace': () => <MemoWorkspace />,
  'todo-planner': () => <TodoPlanner />,
  bucket: () => <BucketList />,
  calculator: () => <Calculator />,
  habit: HabitScreen,
  'habit-daily': HabitScreen,
  'habit-stats': HabitScreen,
  'habit-manage': HabitScreen,
  'habit-manual': HabitScreen,
  bookmarks: () => <Bookmarks />,
  'sticky-notes': () => <StickyNotes />,
  guide: () => <Guide desktop />,
} satisfies Record<string, ComponentType<MenuActions>>;

function isScreen(id: string | null): id is keyof typeof screens {
  return id !== null && Object.hasOwn(screens, id);
}

function isMenuPath(path: string): path is `/${string}` {
  return path.startsWith('/') && !path.startsWith('//');
}

function WidgetSurface({ widget, openTarget, notifyHabitWrite }: {
  widget: keyof typeof screens;
  openTarget: (target: DesktopTarget) => void;
  notifyHabitWrite: () => void;
}) {
  const Screen = screens[widget];
  const habitWindow = Object.hasOwn(habitWidgetViews, widget);
  const [habitView, setHabitView] = useState<HabitView>(habitWidgetViews[widget] ?? 'daily');

  useEffect(() => {
    if (!habitWindow) return;
    const host = window as HabitViewWindow;
    // Consume the request once so a later remount does not undo the view chosen in this window.
    const take = (value: unknown) => {
      delete host.__geuttunHabitView;
      const next = toHabitView(value);
      if (next) setHabitView(next);
    };
    if (host.__geuttunHabitView !== undefined) take(host.__geuttunHabitView);
    const show = (event: Event) => take(event instanceof CustomEvent ? event.detail : null);
    window.addEventListener(HABIT_VIEW_EVENT, show);
    return () => window.removeEventListener(HABIT_VIEW_EVENT, show);
  }, [habitWindow]);

  function openPath(path: string) {
    if (!isMenuPath(path)) return;
    const view = habitWindow ? habitViewForPath(path) : null;
    if (view) setHabitView(view);
    else openTarget(path);
  }

  function openMenuLink(event: MouseEvent<HTMLDivElement>) {
    const link = event.target instanceof Element ? event.target.closest<HTMLAnchorElement>('a[href]') : null;
    if (!link || link.hasAttribute('download') || link.target === '_blank' || link.origin !== window.location.origin) return;
    if (link.pathname === window.location.pathname && link.search === window.location.search) return;
    event.preventDefault();
    event.stopPropagation();
    openPath(link.pathname);
  }

  return (
    <div className={styles.surface} data-menu-widget={widget} onClickCapture={openMenuLink}>
      <Suspense fallback={<LoadingScreen />}>
        <Screen openPath={openPath} notifyHabitWrite={notifyHabitWrite} habitView={habitView} setHabitView={setHabitView} />
      </Suspense>
    </div>
  );
}

function MenuWidget() {
  const widget = useSearchParams()?.get('widget') ?? null;
  if (!isScreen(widget)) return <p className={styles.status} role="status">그뚠뎃 위젯 관리에서 열 위젯을 선택해 주세요.</p>;
  return <DesktopSession key={widget}>{({ openTarget, notifyHabitWrite }) => (
    <WidgetSurface widget={widget} openTarget={openTarget} notifyHabitWrite={notifyHabitWrite} />
  )}</DesktopSession>;
}

export default function DesktopMenuWidgetPage() {
  return <Suspense fallback={<LoadingScreen />}><MenuWidget /></Suspense>;
}
