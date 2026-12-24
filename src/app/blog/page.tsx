import { StoryHome } from '@/components/blog/StoryHome';
import { SiteAppDownload } from '@/components/site-home/SiteAppDownload';
import { blogMetadata } from '@/lib/blogMetadata';

export const metadata = blogMetadata('home');

export default function BlogPage() {
  return <StoryHome appDownload={<SiteAppDownload siteId="blog" />} />;
}
