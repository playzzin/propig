import { CorpHomeGddooniExperience } from '@/components/corp/CorpHomeGddooniExperience';
import { SiteAppDownload } from '@/components/site-home/SiteAppDownload';

export default function CorpHomePage() {
  return <CorpHomeGddooniExperience appDownload={<SiteAppDownload siteId="corp" />} />;
}
