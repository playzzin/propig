import Link from 'next/link';
import { MonitorSmartphone, Palette } from 'lucide-react';
import styles from './ManageShell.module.css';

export default function ManageHomePage() {
  return (
    <main id="content-area" tabIndex={-1} aria-labelledby="manage-title">
      <h1 id="manage-title" className="sr-only">관리 개요</h1>
      <p className={styles.muted}>
        보기는 어디서나, 실행은 그 기기에서. 위젯 배치의 원본은 각 기기에 있고, 그뚠웹은 계정에 올라온 사본을 보여 줍니다.
      </p>
      <div className={`${styles.grid} ${styles.section}`}>
        <Link className={styles.card} href="/propig/manage/devices" prefetch={false}>
          <div className={styles.cardHead}>
            <span className={styles.icon}><MonitorSmartphone size={20} aria-hidden="true" /></span>
            <h2 className={styles.name}>내 기기</h2>
          </div>
          <p className={styles.muted}>로그인한 그뚠뎃(Windows)과 그뚠앱(Android)의 연결 상태와 위젯 설정 사본을 확인합니다.</p>
        </Link>
        <Link className={styles.card} href="/propig/manage/themes" prefetch={false}>
          <div className={styles.cardHead}>
            <span className={styles.icon}><Palette size={20} aria-hidden="true" /></span>
            <h2 className={styles.name}>테마</h2>
          </div>
          <p className={styles.muted}>그뚠웹·그뚠앱·그뚠뎃이 함께 쓰는 테마 4종을 위젯 카드로 비교합니다. 읽기 전용 미리보기입니다.</p>
        </Link>
      </div>
    </main>
  );
}
