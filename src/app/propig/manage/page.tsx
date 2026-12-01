import Link from 'next/link';
import { MonitorSmartphone } from 'lucide-react';
import styles from './ManageShell.module.css';

export default function ManageHomePage() {
  return (
    <>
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
      </div>
    </>
  );
}
