import { PartnershipHubExperience } from '@/components/corp/PartnershipHubExperience';
import { corpMetadata } from '@/lib/corpMetadata';

export const metadata = corpMetadata('/corp/partnership/business');

export default function BusinessPartnershipPage() {
  return <PartnershipHubExperience initialChapter="business" />;
}
