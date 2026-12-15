import { CorpHomeGddooniExperience } from '@/components/corp/CorpHomeGddooniExperience';
import { SiteAppDownload } from '@/components/site-home/SiteAppDownload';
import { corpMetadata } from '@/lib/corpMetadata';

export const metadata = corpMetadata('/corp');

export default function CorpHomePage() {
  return <CorpHomeGddooniExperience appDownload={<SiteAppDownload siteId="corp" />} />;
}
