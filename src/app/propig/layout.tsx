import type { Metadata } from 'next';
import type { ReactNode } from 'react';
import { SITE_MODE_NAMES } from '@/constants/siteHome';
import { siteMetadata } from '@/lib/corpMetadata';

export const metadata: Metadata = {
  ...siteMetadata({
    siteName: SITE_MODE_NAMES.shop,
    title: `${SITE_MODE_NAMES.shop} | 나에게 맞는 대시보드`,
    description: '메모와 할 일, 습관, 날씨, PC 상태를 내 대시보드에 모아 보세요.',
  }),
  applicationName: '그뚠웹',
  manifest: '/propig/dashboard.webmanifest',
  appleWebApp: { capable: true, title: '그뚠웹' },
  icons: { apple: '/icons/justpig-favicon-144.png' },
};

export default function DashboardLayout({ children }: { children: ReactNode }) {
  return children;
}
