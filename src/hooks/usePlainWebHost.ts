'use client';

import { useSyncExternalStore } from 'react';
import { getDashboardPlatform } from '@/app/propig/_lib/mobileDashboardWidget';

/**
 * True in an ordinary browser (그뚠웹). False when the same page runs inside 그뚠뎃 (Windows WebView2) or
 * 그뚠앱 (Android/iOS Capacitor), which still offer the programs that 그뚠웹 retired.
 */
export function isPlainWebHost(): boolean {
  if (typeof window === 'undefined') return true;
  if (getDashboardPlatform() !== 'web') return false;
  return !(window as Window & { chrome?: { webview?: unknown } }).chrome?.webview;
}

const subscribe = () => () => {};
const onServer = () => true;

export function usePlainWebHost(): boolean {
  return useSyncExternalStore(subscribe, isPlainWebHost, onServer);
}
