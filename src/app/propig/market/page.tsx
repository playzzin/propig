import type { Metadata } from 'next';
import Link from 'next/link';
import MarketDashboard from '@/app/propig/market/MarketDashboard';
import MarketRoute from './MarketRoute';
import styles from './MarketPage.module.css';

// 그뚠웹 프로그램이 아니다. 그뚠앱(Android 관심 종목 위젯)과 그뚠뎃 대시보드 전용이며, 일반 브라우저는 /propig로 보낸다.
export const metadata: Metadata = {
  title: '국내 증시 | 그뚠',
  description: '코스피·코스닥 지수와 국내 상장 종목의 시세 차트를 확인합니다.',
  robots: { index: false, follow: false },
};

export default function MarketPage() {
  return (
    <MarketRoute>
      <main id="content-area" className={styles.page} aria-labelledby="market-title" tabIndex={-1}>
        <div className={styles.content}>
          <header className={styles.header}>
            <h1 id="market-title">국내 증시</h1>
            <Link className={styles.backLink} href="/propig">대시보드로</Link>
          </header>
          <MarketDashboard />
        </div>
      </main>
    </MarketRoute>
  );
}
