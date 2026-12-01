import type { Metadata } from 'next';
import { Suspense } from 'react';
import DeviceDetail from './DeviceDetail';
import { LoadingList } from '../deviceUi';

export const metadata: Metadata = {
  title: '기기 상세 | 그뚠웹',
  description: '연결된 기기의 위젯 설정 사본과 웹 표시 이름을 관리합니다.',
};

// The static export has no per-device routes. The device ID travels in ?id=.
export default function ManageDeviceDetailPage() {
  return (
    <main id="content-area" tabIndex={-1} aria-labelledby="device-detail-title">
      <h1 id="device-detail-title" className="sr-only">기기 상세</h1>
      <Suspense fallback={<LoadingList count={2} />}>
        <DeviceDetail />
      </Suspense>
    </main>
  );
}
