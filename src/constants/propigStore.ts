import type { MenuItem } from '@/types/menu';

export type PropigStoreAppId = 'memos' | 'habit' | 'todo' | 'calculator' | 'pc-widgets' | 'market' | 'finance';
export type PropigStoreAppStatus = 'available' | 'planned';
export type PropigWidgetId = 'memo' | 'habit' | 'todo' | 'market';
/** 프로그램을 제공하는 곳: 그뚠웹(일반 브라우저), 그뚠앱(Android·iOS), 그뚠뎃(Windows). */
export type PropigSurface = 'web' | 'app' | 'desktop';
/** 그뚠뎃 메인 창에서 고르면 여는 곳: 자기 앱 창(window) 또는 메인 창 안 화면(main). */
export type PropigDesktopOpen = 'window' | 'main';

const EVERYWHERE: readonly PropigSurface[] = ['web', 'app', 'desktop'];

export interface PropigStoreApp {
  id: PropigStoreAppId;
  title: string;
  shortTitle: string;
  summary: string;
  description: string;
  path?: string;
  menuItemId?: string;
  icon: string;
  color: string;
  badge: string;
  status: PropigStoreAppStatus;
  widgetId?: PropigWidgetId;
  /**
   * 이 프로그램을 제공하는 곳. 'web'이 없는 프로그램도 그뚠뎃·그뚠앱은 같은 화면을 계속 쓰므로 목록·등록 정보·
   * 위젯 배치에서는 빼지 않고, 일반 브라우저 화면에서만 숨긴다(usePlainWebHost).
   */
  surfaces: readonly PropigSurface[];
  /**
   * 그뚠뎃 메인 창에서 열 때 'window'는 자기 앱 창으로 연다. 이때 `path`는 apps/habit-windows/WidgetManager.cs
   * `WidgetEntry.All`의 MenuPath와 같아야 한다(src/lib/desktopAppWindows.ts).
   */
  desktopOpen: PropigDesktopOpen;
}

export const PROPIG_STORE_APPS: PropigStoreApp[] = [
  {
    id: 'memos',
    title: '메모장',
    shortTitle: '메모',
    summary: '생각, 링크, 아이디어를 빠르게 기록합니다.',
    description: '개인 메모를 색상과 태그로 정리하고 대시보드에서 바로 작성합니다.',
    path: '/propig/memos',
    menuItemId: 'shop-memos',
    icon: 'file-lines',
    color: '#2dd4bf',
    badge: 'MEMO',
    status: 'available',
    widgetId: 'memo',
    surfaces: EVERYWHERE,
    desktopOpen: 'window',
  },
  {
    id: 'habit',
    title: '습관 트래커',
    shortTitle: '습관',
    summary: '매일 반복하는 루틴과 기록 지표를 관리합니다.',
    description: '체크, 숫자, 운동, 평가형 습관을 날짜별로 기록하고 통계를 확인합니다.',
    path: '/habit-tracker',
    menuItemId: 'shop-habit-tracker',
    icon: 'calendar-check',
    color: '#42d392',
    badge: 'HABIT',
    status: 'available',
    widgetId: 'habit',
    surfaces: EVERYWHERE,
    desktopOpen: 'window',
  },
  {
    id: 'todo',
    title: '할일 일정표',
    shortTitle: '할일',
    summary: '오늘 할일과 반복 일정을 정리합니다.',
    description: '하루 일정, 반복 일정, 상시 할일을 대시보드에서 바로 처리합니다.',
    path: '/todo-list',
    menuItemId: 'shop-todo-list',
    icon: 'list-check',
    color: '#60a5fa',
    badge: 'PLAN',
    status: 'available',
    widgetId: 'todo',
    surfaces: EVERYWHERE,
    desktopOpen: 'window',
  },
  {
    id: 'calculator',
    title: '계산기',
    shortTitle: '계산',
    summary: '마지막 계산값을 보관하고 필요한 계산식을 저장합니다.',
    description: '사칙연산 결과를 즉시 계산하고, 자주 쓰는 계산값은 저장 목록에 추가해 복사하거나 삭제할 수 있습니다.',
    path: '/propig/calculator',
    menuItemId: 'shop-calculator',
    icon: 'calculator',
    color: '#f472b6',
    badge: 'CALC',
    status: 'available',
    surfaces: EVERYWHERE,
    desktopOpen: 'window',
  },
  {
    id: 'pc-widgets',
    title: 'PC 위젯',
    shortTitle: 'PC 위젯',
    summary: 'PC 상태와 AI 사용량을 확인하고 그뚠XL·N4의 키를 꾸밉니다.',
    description: '시계와 날씨를 보고, Windows 앱에서 공유한 PC별 측정값을 확인합니다.',
    path: '/propig/pc-widgets',
    menuItemId: 'shop-pc-widgets',
    icon: 'desktop',
    color: '#53c5bb',
    badge: 'PC',
    status: 'available',
    surfaces: EVERYWHERE,
    // 메인 창의 PC 위젯 화면이 측정값과 각 바탕화면 위젯을 여는 버튼을 함께 보여 준다.
    desktopOpen: 'main',
  },
  {
    id: 'market',
    title: '국내 증시',
    shortTitle: '주식',
    summary: '코스피·코스닥 지수와 국내 주식 시세를 확인합니다.',
    description: '종목명이나 코드로 검색하고, 대시보드와 Windows 바탕화면에서 거래일별 차트를 확인합니다.',
    path: '/propig/market',
    menuItemId: 'shop-market',
    icon: 'chart-line',
    color: '#53c5bb',
    badge: 'KRX',
    status: 'available',
    widgetId: 'market',
    // 그뚠웹에서는 내렸다. 그뚠뎃 메인 창에서는 종목 검색이 있는 전체 화면으로 연다.
    surfaces: ['app', 'desktop'],
    desktopOpen: 'main',
  },
  {
    id: 'finance',
    title: '머니 플래너',
    shortTitle: '머니',
    summary: '개인 예산과 지출 루틴을 다루는 예정 앱입니다.',
    description: '출시되면 상점에서 등록한 사람에게만 좌측 메뉴와 위젯이 표시됩니다.',
    icon: 'wallet',
    color: '#a3e635',
    badge: 'SOON',
    status: 'planned',
    surfaces: EVERYWHERE,
    desktopOpen: 'main',
  },
];

export const PROPIG_AVAILABLE_STORE_APPS = PROPIG_STORE_APPS.filter((app) => app.status === 'available');
export const PROPIG_AVAILABLE_STORE_APP_IDS = PROPIG_AVAILABLE_STORE_APPS.map((app) => app.id);
export const DEFAULT_PROPIG_INSTALLED_APP_IDS: PropigStoreAppId[] = ['memos'];
export const PROPIG_WIDGET_IDS: PropigWidgetId[] = ['memo', 'habit', 'todo', 'market'];

export const PROPIG_STORE_PAGE_MENU_ITEM: MenuItem = {
  id: 'shop-store',
  text: '상점',
  path: '/propig/store',
  icon: 'store',
  type: 'link',
  roles: ['admin', 'user', 'partner', 'guest'],
  position: ['ceo', 'manager', 'staff'],
  badge: 'STORE',
};

export const PROPIG_STORE_MENU_ITEMS: MenuItem[] = PROPIG_AVAILABLE_STORE_APPS.map((app) => ({
  id: app.menuItemId ?? `shop-${app.id}`,
  text: app.title,
  path: app.path,
  icon: app.icon,
  type: 'link',
  roles: ['admin', 'user', 'partner', 'guest'],
  position: ['ceo', 'manager', 'staff'],
  badge: app.badge,
  propigAppId: app.id,
}));

export function isPropigStoreAppId(value: unknown): value is PropigStoreAppId {
  return typeof value === 'string' && PROPIG_STORE_APPS.some((app) => app.id === value);
}

export function isAvailablePropigStoreAppId(value: unknown): value is PropigStoreAppId {
  return typeof value === 'string' && PROPIG_AVAILABLE_STORE_APP_IDS.includes(value as PropigStoreAppId);
}

export function getPropigStoreAppById(appId: PropigStoreAppId): PropigStoreApp | undefined {
  return PROPIG_STORE_APPS.find((app) => app.id === appId);
}

export function isPropigStoreAppOn(app: Pick<PropigStoreApp, 'surfaces'>, surface: PropigSurface): boolean {
  return app.surfaces.includes(surface);
}

/** False for a program that 그뚠웹 does not offer in an ordinary browser (no 'web' in `surfaces`). Unknown ids are false. */
export function isPropigStoreAppOnWeb(appId: unknown): boolean {
  return PROPIG_STORE_APPS.some((app) => app.id === appId && isPropigStoreAppOn(app, 'web'));
}

export function getPropigStoreAppForWidget(widgetId: PropigWidgetId): PropigStoreApp | undefined {
  return PROPIG_AVAILABLE_STORE_APPS.find((app) => app.widgetId === widgetId);
}

export function getPropigStoreAppIdForMenuItem(item: Pick<MenuItem, 'id' | 'path' | 'propigAppId'>): PropigStoreAppId | null {
  if (isAvailablePropigStoreAppId(item.propigAppId)) {
    return item.propigAppId;
  }

  return (
    PROPIG_AVAILABLE_STORE_APPS.find(
      (app) => app.menuItemId === item.id || Boolean(app.path && app.path === item.path),
    )?.id ?? null
  );
}
