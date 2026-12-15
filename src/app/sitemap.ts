import type { MetadataRoute } from 'next';
import { CORP_PAGE_PATHS, SITE_ORIGIN } from '@/lib/corpMetadata';

export const dynamic = 'force-static';

export default function sitemap(): MetadataRoute.Sitemap {
  return CORP_PAGE_PATHS.map((path) => ({ url: new URL(path, SITE_ORIGIN).href }));
}
