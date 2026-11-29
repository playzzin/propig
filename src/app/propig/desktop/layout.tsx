'use client';

import { useLayoutEffect, type ReactNode } from 'react';
import './WidgetGlass.css';

export default function DesktopLayout({ children }: { children: ReactNode }) {
  useLayoutEffect(() => {
    if ((window as Window & { __geuttunWidgetGlass?: boolean }).__geuttunWidgetGlass !== true) return;
    const root = document.documentElement;
    root.dataset.widgetChrome = 'glass';
    return () => { delete root.dataset.widgetChrome; };
  }, []);

  return children;
}
