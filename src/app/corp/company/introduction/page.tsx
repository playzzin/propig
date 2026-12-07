import type { Metadata } from 'next';
import CompanyIntroductionExperience from '@/components/corp/CompanyIntroductionExperience';

export const metadata: Metadata = {
  title: '회사소개 | SIMPLYPIG',
  description: '대한민국에서 세계로. 그뚠이의 인터랙티브 세계지도와 SIMPLYPIG의 네 브랜드를 만나보세요.',
  alternates: { canonical: '/corp/company/introduction' },
};

export default function CompanyIntroductionPage() {
  return <CompanyIntroductionExperience />;
}
