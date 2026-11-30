'use client';

import { useSearchParams } from 'next/navigation';
import { lazy, Suspense, type ComponentType, type MouseEvent } from 'react';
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
}

function habitScreen(view: HabitView) {
  return function HabitScreen({ openPath, notifyHabitWrite }: MenuActions) {
    return (
      <HabitTracker
        initialView={view}
        onWorkspaceWrite={notifyHabitWrite}
        onViewChange={next => openPath(next === 'daily' ? '/habit-tracker' : `/habit-tracker/${next}`)}
      />
    );
  };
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
  'habit-daily': habitScreen('daily'),
  'habit-stats': habitScreen('stats'),
  'habit-manage': habitScreen('manage'),
  'habit-manual': habitScreen('manual'),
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

  function openPath(path: string) {
    if (isMenuPath(path)) openTarget(path);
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
        <Screen openPath={openPath} notifyHabitWrite={notifyHabitWrite} />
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
