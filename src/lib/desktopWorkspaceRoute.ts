// 그뚠뎃이 WebView2로 띄우는 화면. 예전 메인 창 주소(/propig/desktop, /habit-tracker/desktop)는 메인 화면으로 넘기므로 빠졌다.
const desktopPaths = new Set([
  '/propig/desktop/memo',
  '/propig/desktop/todo',
  '/propig/desktop/pc-widgets',
  '/propig/desktop/market',
  '/propig/desktop/menu',
]);

export function isDesktopWorkspaceRoute(pathname: string | null) {
  return pathname !== null && desktopPaths.has(pathname.replace(/\/$/, ''));
}

// The native main window starts here and keeps the same document during Next.js navigation.
export const isWindowsDashboard = typeof window !== 'undefined'
  && window.location.pathname.replace(/\/$/, '') === '/propig'
  && new URLSearchParams(window.location.search).get('windows') === 'dashboard'
  && Boolean((window as Window & { chrome?: { webview?: unknown } }).chrome?.webview);

export const isWindowsMenuWidget = typeof window !== 'undefined'
  && window.location.pathname.replace(/\/$/, '') === '/propig/desktop/menu'
  && Boolean((window as Window & { chrome?: { webview?: unknown } }).chrome?.webview);
