import { StoryWebtoon } from '@/components/blog/StoryWebtoon';
import { blogMetadata } from '@/lib/blogMetadata';

export const metadata = blogMetadata('webtoon');

export default function BlogWebtoonPage() {
  return <StoryWebtoon />;
}
