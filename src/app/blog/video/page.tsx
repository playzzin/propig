import { StoryFilms } from '@/components/blog/StoryFilms';
import { blogMetadata } from '@/lib/blogMetadata';

export const metadata = blogMetadata('video');

export default function BlogVideoPage() {
  return <StoryFilms />;
}
