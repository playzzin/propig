import type { Metadata } from 'next';
import CompanyIntroductionExperience from '@/components/corp/CompanyIntroductionExperience';

export const metadata: Metadata = {
  title: '회사소개 | SIMPLYPIG',
  description: '방구석에서 세계로. 서울에서 전국과 세계를 꿈꾸는 그뚠이의 이야기와 SIMPLYPIG의 네 브랜드를 만나보세요.',
  alternates: { canonical: '/corp/company/introduction' },
};

export default function CompanyIntroductionPage() {
  return <CompanyIntroductionExperience />;
}
