import type { Metadata } from 'next';
import CompanyIntroductionExperience from '@/components/corp/CompanyIntroductionExperience';

export const metadata: Metadata = {
  title: '회사소개 | SIMPLYPIG',
  description: '그뚠이의 하루로 보는 SIMPLYPIG의 네 브랜드와 일하는 방식.',
  alternates: { canonical: '/corp/company/introduction' },
};

export default function CompanyIntroductionPage() {
  return <CompanyIntroductionExperience />;
}
