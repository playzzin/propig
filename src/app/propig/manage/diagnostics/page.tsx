import type { Metadata } from 'next';
import Diagnostics from './Diagnostics';

export const metadata: Metadata = {
  title: '진단 | 그뚠웹',
  description: '연결이 늦은 기기, 맞지 않는 위젯 사본, 곧 만료될 변경 요청과 요청 기록을 확인합니다.',
};

export default function ManageDiagnosticsPage() {
  return (
    <main id="content-area" tabIndex={-1} aria-labelledby="diagnostics-title">
      <h1 id="diagnostics-title" className="sr-only">진단</h1>
      <Diagnostics />
    </main>
  );
}
