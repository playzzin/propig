import { redirect } from 'next/navigation';

// 예전 그뚠뎃 메인 창(DesktopShell)이 있던 주소다. 지금 그뚠뎃은 메인 창으로 /propig?windows=dashboard를 연다
// (apps/habit-windows DesktopWorkspace.EntryPath). 예전 링크로 들어와도 같은 메인 화면을 보여 준다.
// /propig/desktop/memo·todo·pc-widgets·market·menu는 설치된 그뚠뎃이 쓰므로 그대로 둔다.
export default function PropigDesktopPage() {
  redirect('/propig?windows=dashboard');
}
