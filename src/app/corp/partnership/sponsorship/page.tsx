import { PartnershipHubExperience } from '@/components/corp/PartnershipHubExperience';
import { corpMetadata } from '@/lib/corpMetadata';

export const metadata = corpMetadata('/corp/partnership/sponsorship');

export default function SponsorshipPage() {
  return <PartnershipHubExperience initialChapter="sponsorship" />;
}
