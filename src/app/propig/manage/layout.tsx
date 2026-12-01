import type { Metadata } from 'next';
import type { ReactNode } from 'react';
import Link from 'next/link';
import ManageNav from './ManageNav';
import styles from './ManageShell.module.css';

export const metadata: Metadata = {
  title: '관리 | 그뚠웹',
  description: '내 계정에 연결된 그뚠뎃·그뚠앱 기기와 위젯 설정을 확인합니다.',
};

export default function ManageLayout({ children }: { children: ReactNode }) {
  return (
    // Each page renders its own <main> and <h1>; the theme preview (manage/themes) already does.
    <div className={styles.page}>
      <div className={styles.content}>
        <header className={styles.header}>
          <div>
            <p className={styles.eyebrow}>그뚠웹</p>
            <p className={styles.title}>관리</p>
          </div>
          <Link className={styles.backLink} href="/propig" prefetch={false}>대시보드로</Link>
        </header>
        <ManageNav />
        {children}
      </div>
    </div>
  );
}
