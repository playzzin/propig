import type { Metadata } from 'next';
import PresetManager from './PresetManager';

export const metadata: Metadata = {
  title: '조합 | 그뚠웹',
  description: '그뚠뎃 위젯 배치를 조합으로 저장하고 이름을 바꾸거나 지웁니다.',
};

export default function ManagePresetsPage() {
  return (
    <main id="content-area" tabIndex={-1} aria-labelledby="presets-title">
      <h1 id="presets-title" className="sr-only">조합</h1>
      <PresetManager />
    </main>
  );
}
