'use client';

import Link from 'next/link';
import { usePathname } from 'next/navigation';
import { LayoutGrid, MonitorSmartphone } from 'lucide-react';
import styles from './ManageShell.module.css';

// Later stages add theme, layout and backup sections here.
const sections = [
  { href: '/propig/manage', label: '개요', icon: LayoutGrid, exact: true },
  { href: '/propig/manage/devices', label: '내 기기', icon: MonitorSmartphone, exact: false },
];

export default function ManageNav() {
  const pathname = (usePathname() ?? '').replace(/\/$/, '');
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
