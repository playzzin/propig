import type { Metadata } from 'next';
import manifest from '@/styles/geuttun/manifest.json';
import '@/styles/geuttun/base.css';
import '@/styles/geuttun/theme-neon-glass.css';
import '@/styles/geuttun/theme-calm.css';
import '@/styles/geuttun/theme-paper.css';
import '@/styles/geuttun/theme-minimal.css';
import AccountThemePicker from './AccountThemePicker';
import { ThemeSection } from './ThemePreview';
import styles from './ThemePreview.module.css';

export const metadata: Metadata = {
  title: '테마 | 그뚠웹',
  description: '계정 기본 테마를 고르고 그뚠웹·그뚠앱·그뚠뎃이 함께 쓰는 테마 4종을 위젯 카드로 비교합니다.',
  robots: { index: false, follow: false },
};

export default function GeuttunThemePreviewPage() {
  return (
    <main className={styles.page}>
      <header className={styles.pageHead}>
        <p className={styles.eyebrow}>그뚠 디자인 토큰</p>
        <h1 className={styles.pageTitle}>테마</h1>
        <p className={styles.pageLead}>
          그뚠웹·그뚠앱·그뚠뎃이 같은 토큰 원본에서 만든 값을 씁니다. 기본 테마는 <code>{manifest.defaultTheme}</code>입니다.
          테마는 위젯 덮어쓰기 → 기기 덮어쓰기 → 계정 기본값 → 기본 테마 순서로 정해집니다.
        </p>
      </header>
      <AccountThemePicker />
      <h2 className={styles.compareTitle}>테마 4종 비교 (읽기 전용)</h2>
      {manifest.themes.map((theme) => (
        <ThemeSection key={theme.id} theme={theme} />
      ))}
    </main>
  );
}
