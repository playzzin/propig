import { notFound } from 'next/navigation';
import { CareersJobsExperience } from '@/components/corp/CareersJobsExperience';
import { getCorpPageByPath } from '@/constants/corpPages';
import { corpMetadata } from '@/lib/corpMetadata';

export const metadata = corpMetadata('/corp/careers/jobs');

export default function CareersJobsPage() {
  const page = getCorpPageByPath('/corp/careers/jobs');
  if (!page) notFound();

  return <CareersJobsExperience page={page} />;
}
