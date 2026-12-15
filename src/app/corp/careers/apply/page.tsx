import { notFound } from 'next/navigation';
import { CareersApplyExperience } from '@/components/corp/CareersApplyExperience';
import { getCorpPageByPath } from '@/constants/corpPages';
import { corpMetadata } from '@/lib/corpMetadata';

export const metadata = corpMetadata('/corp/careers/apply');

export default function CareersApplyPage() {
  const page = getCorpPageByPath('/corp/careers/apply');
  if (!page) notFound();

  return <CareersApplyExperience page={page} />;
}
