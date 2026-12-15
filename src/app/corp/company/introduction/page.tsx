import CompanyIntroductionExperience from '@/components/corp/CompanyIntroductionExperience';
import { corpMetadata } from '@/lib/corpMetadata';

export const metadata = corpMetadata('/corp/company/introduction');

export default function CompanyIntroductionPage() {
  return <CompanyIntroductionExperience />;
}
