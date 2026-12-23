import { SiteHomePage } from '@/components/site-home/SiteHomePage';
import { SITE_MODE_NAMES } from '@/constants/siteHome';
import { BLOG_HOME_CONTENT } from '@/constants/siteHomeContent';
import { siteMetadata } from '@/lib/corpMetadata';

export const metadata = siteMetadata({
  siteName: SITE_MODE_NAMES.blog,
  description: BLOG_HOME_CONTENT.description,
  path: '/blog',
});

export default function BlogHomePage() {
  return <SiteHomePage {...BLOG_HOME_CONTENT} appSiteId="blog" />;
}
