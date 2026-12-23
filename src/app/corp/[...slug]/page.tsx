import { notFound } from 'next/navigation';
import { CORP_PAGE_DEFINITIONS, getCorpPageBySlug } from '@/constants/corpPages';
import { CorpInfoPage } from '@/components/corp/CorpInfoPage';
import { corpMetadata } from '@/lib/corpMetadata';

const DEDICATED_CORP_PAGE_PATHS = new Set([
  '/corp/partnership/business',
  '/corp/partnership/sponsorship',
  '/corp/careers/jobs',
  '/corp/careers/apply',
]);

const CATCH_ALL_CORP_PAGE_DEFINITIONS = CORP_PAGE_DEFINITIONS.filter(
  (page) => !page.path.startsWith('/corp/company/') && !DEDICATED_CORP_PAGE_PATHS.has(page.path),
);

// Only the listed corporate pages exist in the static export and local preview.
export const dynamicParams = false;

export function generateStaticParams() {
  return CATCH_ALL_CORP_PAGE_DEFINITIONS.map((page) => ({
    slug: page.path.replace(/^\/corp\//, '').split('/'),
  }));
}

// Next.js 15+: params is a Promise
interface CorpDynamicPageProps {
  params: Promise<{
    slug: string[];
  }>;
}

export async function generateMetadata({ params }: CorpDynamicPageProps) {
  const { slug } = await params;
  return corpMetadata(`/corp/${(slug ?? []).join('/')}`);
}

export default async function CorpDynamicPage({ params }: CorpDynamicPageProps) {
  // Await the params
  const { slug } = await params;

  if (!slug || !Array.isArray(slug)) {
    notFound();
  }

  const page = getCorpPageBySlug(slug);
  const slugPath = slug.join('/');

  if (!page) {
    notFound();
  }

  if (slugPath === 'partnership/advertising' || slugPath === 'partnership/investment') {
    const { PartnershipHubExperience } = await import(
      '@/components/corp/PartnershipHubExperience'
    );

    return (
      <PartnershipHubExperience
        initialChapter={slugPath === 'partnership/advertising' ? 'advertising' : 'investment'}
      />
    );
  }

  return <CorpInfoPage page={page} />;
}
