import type { NextRequest } from 'next/server';
import { readCatalog, readEpisodeById, WEBTOON_PUBLIC_CACHE } from '@/lib/server/webtoon-library';
import { webtoonResponse, webtoonStore } from '@/lib/server/webtoon-route';

export const dynamic = 'force-dynamic';

/** 공개한 시리즈와 웹툰 목록. ?episode= 를 붙이면 그 화의 컷까지 준다. */
export async function GET(request: NextRequest) {
  const episode = request.nextUrl.searchParams.get('episode');
  return webtoonResponse(async () => (episode === null
    ? readCatalog(webtoonStore(), false)
    : { episode: await readEpisodeById(webtoonStore(), episode, false) }), WEBTOON_PUBLIC_CACHE);
}
