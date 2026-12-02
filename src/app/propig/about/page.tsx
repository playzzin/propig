import type { Metadata } from 'next';
import WidgetGuide from './WidgetGuide';

export const metadata: Metadata = {
  title: '그뚠 시작하기 | 그뚠웹·그뚠뎃·그뚠앱 안내와 도움말',
  description: '한 계정으로 그뚠뎃(Windows)과 그뚠앱(Android)을 설치하고 위젯을 추가한 뒤, 그뚠웹 관제탑에서 모든 기기를 관리하는 방법과 문제 해결 도움말입니다.',
};

export default function GeuttunAboutPage() {
  // The app shell scrolls only #content-area (globals.css .main-view > #content-area).
  return (
    <main id="content-area" tabIndex={-1} aria-labelledby="geuttun-title">
      <WidgetGuide />
    </main>
  );
}
