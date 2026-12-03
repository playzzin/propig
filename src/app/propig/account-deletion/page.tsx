import type { Metadata } from 'next';
import '@/styles/geuttun/base.css';
import '@/styles/geuttun/theme-calm.css';
import AccountDeletion from './AccountDeletion';

// Account deletion (release checklist A7). This address is also the Google Play data safety "delete outside the
// app" link: signed-out visitors see the scopes and retention and are asked to sign in.
export const metadata: Metadata = {
  title: '계정 삭제 | ProPig·그뚠',
  description: 'ProPig 계정 전체 또는 그뚠 데이터만 지웁니다. 지워지는 것, 익명화해서 남는 기록과 보관 기간을 확인하고 바로 요청할 수 있습니다.',
  robots: { index: false, follow: false },
};

export default function AccountDeletionPage() {
  return <AccountDeletion />;
}
