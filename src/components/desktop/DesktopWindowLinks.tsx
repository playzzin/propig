'use client';

import { useEffect } from 'react';
import { desktopAppWindowPath } from '@/lib/desktopAppWindows';
import type { DesktopTarget } from './DesktopSession';

/**
 * 그뚠뎃 메인 창: 자기 앱 창이 있는 화면(메모장·할일 일정표·습관 트래커·계산기·스티커 메모·북마크)으로 가는 링크와
 * 메뉴는 메인 창 화면을 바꾸지 않고 그 앱 창을 연다. 이미 열린 창은 앞으로 가져온다.
 *
 * - Links: a capture listener runs before React and Next.js see the click, so the main window does not navigate.
 * - Menu and other code navigation announce `propig:before-navigation` first (Sidebar, Header); cancelling it keeps
 *   the main window where it is.
 */
export function DesktopWindowLinks({ openTarget }: { openTarget: (target: DesktopTarget) => void }) {
  useEffect(() => {
    const handleClick = (event: MouseEvent) => {
      if (event.defaultPrevented || event.button !== 0 || event.metaKey || event.ctrlKey || event.shiftKey || event.altKey) return;
      const link = event.target instanceof Element ? event.target.closest<HTMLAnchorElement>('a[href]') : null;
      if (!link || link.hasAttribute('download') || (link.target && link.target !== '_self')) return;
      const path = desktopAppWindowPath(link.href, window.location.href);
      if (!path) return;
      event.preventDefault();
      event.stopPropagation();
      openTarget(path);
    };
    const handleNavigation = (event: Event) => {
      if (!event.cancelable || !(event instanceof CustomEvent)) return;
      const href: unknown = event.detail?.href;
      const path = typeof href === 'string' ? desktopAppWindowPath(href, window.location.href) : null;
      if (!path) return;
      event.preventDefault();
      openTarget(path);
    };
    document.addEventListener('click', handleClick, true);
    window.addEventListener('propig:before-navigation', handleNavigation);
    return () => {
      document.removeEventListener('click', handleClick, true);
      window.removeEventListener('propig:before-navigation', handleNavigation);
    };
  }, [openTarget]);

  return null;
}
