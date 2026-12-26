'use client';

import type { ReactNode } from 'react';
import { usePathname, useSelectedLayoutSegment } from 'next/navigation';
import { AppLayout } from '@/components/AppLayout';
import { isDesktopWorkspaceRoute } from '@/lib/desktopWorkspaceRoute';

type RouteAppLayoutProps = {
  children: ReactNode;
};

export function RouteAppLayout({ children }: RouteAppLayoutProps) {
  const pathname = usePathname();
  // Static Hosting serves the same 404 HTML for every unknown path. A pathname-based
  // menu would render different site modes on the server and in the browser.
  const segment = useSelectedLayoutSegment();
  if (pathname === '/' || segment === '_not-found' || isDesktopWorkspaceRoute(pathname)) return <>{children}</>;
  return <AppLayout>{children}</AppLayout>;
}
