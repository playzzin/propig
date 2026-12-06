'use client';

import Link from 'next/link';
import { usePathname } from 'next/navigation';
import { Activity, ArrowLeft, Download, Layers, LayoutGrid, MonitorSmartphone, Palette } from 'lucide-react';
import styles from './ManageShell.module.css';

const sections = [
  { href: '/propig/manage', label: '개요', icon: LayoutGrid, exact: true },
  { href: '/propig/manage/devices', label: '내 기기', icon: MonitorSmartphone, exact: false },
  { href: '/propig/manage/themes', label: '테마', icon: Palette, exact: false },
  { href: '/propig/manage/presets', label: '조합', icon: Layers, exact: false },
  { href: '/propig/manage/diagnostics', label: '진단', icon: Activity, exact: false },
  { href: '/propig/manage/backup', label: '백업', icon: Download, exact: false },
];

export default function ManageNav() {
  const pathname = (usePathname() ?? '').replace(/\/$/, '');
  // A device page has its own section menu; the manage tabs give way to one way back.
  if (pathname === '/propig/manage/devices/detail') {
    return (
      <nav className={styles.nav} aria-label="관리 메뉴">
        <Link href="/propig/manage/devices" prefetch={false} className={styles.backRow}>
          <ArrowLeft size={18} aria-hidden="true" />내 기기
        </Link>
      </nav>
    );
  }
  return (
    <nav className={styles.nav} aria-label="관리 메뉴">
      {sections.map(({ href, label, icon: Icon, exact }) => {
        const active = exact ? pathname === href : pathname === href || pathname.startsWith(href + '/');
        return (
          <Link key={href} href={href} prefetch={false} className={styles.navLink} aria-current={active ? 'page' : undefined}>
            <Icon size={16} aria-hidden="true" />
            {label}
          </Link>
        );
      })}
    </nav>
  );
}
