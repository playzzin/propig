import type { Metadata } from 'next';
import WidgetGuide from './WidgetGuide';

export const metadata: Metadata = {
  title: '그뚠웹·그뚠앱·그뚠뎃 | 위젯 사용 안내',
  description: '그뚠웹에서 대시보드를 꾸미고, 그뚠앱으로 Android와 iPhone 홈 화면에, 그뚠뎃으로 Windows 바탕화면에 위젯을 추가하세요.',
};

export default function GeuttunAboutPage() {
  return <WidgetGuide />;
}
