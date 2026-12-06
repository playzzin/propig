import type { Metadata } from 'next';
import type { ReactNode } from 'react';
import Link from 'next/link';
import '@/styles/geuttun/base.css';
import '@/styles/geuttun/theme-calm.css';
import '@/styles/geuttun/theme-paper.css';
import AppearanceToggle from './AppearanceToggle';
import ManageNav from './ManageNav';
import styles from './ManageShell.module.css';

export const metadata: Metadata = {
  title: '관리 | 그뚠웹',
  description: '내 계정에 연결된 그뚠뎃·그뚠앱 기기의 위젯 배치, 테마, 조합, 요청 기록과 진단을 관리합니다.',
};

export default function ManageLayout({ children }: { children: ReactNode }) {
  return (
    // Each page renders its own <main> and <h1>; the theme preview (manage/themes) already does.
    // The control tower draws with 그뚠 tokens (calm matches the dark /propig dashboard).
    <div className={styles.page} data-geuttun-theme="calm">
      <div className={styles.content}>
        <header className={styles.header}>
          <div>
            <p className={styles.eyebrow}>그뚠웹</p>
            <p className={styles.title}>그뚠 관리</p>
          </div>
          <div className={styles.headerActions}>
            <AppearanceToggle className={styles.backLink} />
            <Link className={styles.backLink} href="/propig" prefetch={false}>대시보드로</Link>
          </div>
        </header>
        <ManageNav />
        {children}
      </div>
    </div>
  );
}
