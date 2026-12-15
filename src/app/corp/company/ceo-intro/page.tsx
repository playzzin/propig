import Dashboard2Experience from '@/components/dashboard/Dashboard2Experience';
import { corpMetadata } from '@/lib/corpMetadata';

export const metadata = corpMetadata('/corp/company/ceo-intro');

export default function CompanyCeoIntroPage() {
  return <Dashboard2Experience key="company-ceo-intro" variant="ceo" />;
}
