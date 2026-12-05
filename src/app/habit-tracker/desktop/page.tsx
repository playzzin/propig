import { redirect } from 'next/navigation';

// 습관 트래커만 있던 예전 그뚠뎃 메인 창 주소다. 지금은 그뚠뎃 메인 창(/propig?windows=dashboard)에서
// 습관 트래커를 자기 창으로 연다. 예전 링크로 들어와도 같은 메인 화면을 보여 준다.
export default function HabitDesktopWorkspace() {
  redirect('/propig?windows=dashboard');
}
