import { StoryBrand } from '@/components/blog/StoryBrand';
import { blogMetadata } from '@/lib/blogMetadata';

export const metadata = blogMetadata('brand');

export default function BlogBrandPage() {
  return <StoryBrand />;
}
