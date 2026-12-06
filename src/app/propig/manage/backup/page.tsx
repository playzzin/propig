import type { Metadata } from 'next';
import BackupExport from './BackupExport';

export const metadata: Metadata = {
  title: '백업 | 그뚠웹',
  description: '그뚠 기기·위젯·화면·조합·계정 테마 설정을 JSON 파일로 내려받습니다.',
};

export default function ManageBackupPage() {
  return (
    <main id="content-area" tabIndex={-1} aria-labelledby="backup-title">
      <h1 id="backup-title" className="sr-only">백업</h1>
      <BackupExport />
    </main>
  );
}
