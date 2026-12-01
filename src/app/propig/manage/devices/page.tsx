import type { Metadata } from 'next';
import DeviceList from './DeviceList';

export const metadata: Metadata = {
  title: '내 기기 | 그뚠웹',
  description: '이 계정에 연결된 그뚠뎃·그뚠앱 기기와 마지막 연결 시각을 확인합니다.',
};

export default function ManageDevicesPage() {
  return (
    <main id="content-area" tabIndex={-1} aria-labelledby="devices-title">
      <h1 id="devices-title" className="sr-only">내 기기</h1>
      <DeviceList />
    </main>
  );
}
