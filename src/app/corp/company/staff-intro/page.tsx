import { StaffGddooniExperience } from '@/components/corp/StaffGddooniExperience';
import { corpMetadata } from '@/lib/corpMetadata';

export const metadata = corpMetadata('/corp/company/staff-intro');

export default function CompanyStaffIntroPage() {
  return <StaffGddooniExperience />;
}
