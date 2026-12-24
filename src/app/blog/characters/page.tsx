import { StoryCharacters } from '@/components/blog/StoryCharacters';
import { blogMetadata } from '@/lib/blogMetadata';

export const metadata = blogMetadata('characters');

export default function BlogCharactersPage() {
  return <StoryCharacters />;
}
