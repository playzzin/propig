import ManageOverview from './ManageOverview';
import styles from './ManageShell.module.css';

export default function ManageHomePage() {
  return (
    <main id="content-area" tabIndex={-1} aria-labelledby="manage-title">
      <h1 id="manage-title" className="sr-only">관리 개요</h1>
      <p className={styles.muted} style={{ marginBottom: 16 }}>
        보기는 어디서나, 실행은 그 기기에서. 위젯 배치의 원본은 각 기기에 있고, 그뚠웹은 변경을 요청만 보냅니다. 기기가 적용하면 ‘적용됨’으로 표시됩니다.
      </p>
      <ManageOverview />
    </main>
  );
}
