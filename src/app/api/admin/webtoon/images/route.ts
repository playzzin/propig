import type { NextRequest } from 'next/server';
import { saveImage, WebtoonError, WEBTOON_IMAGE_LIMIT } from '@/lib/server/webtoon-library';
import { requireWebtoonAdmin, webtoonResponse, webtoonStore } from '@/lib/server/webtoon-route';

export const dynamic = 'force-dynamic';

/** 그림 한 장을 본문 그대로 받는다. 긴 원고는 여러 컷으로 나뉘어 돌아온다. */
export async function POST(request: NextRequest) {
  return webtoonResponse(async () => {
    await requireWebtoonAdmin(request);
    if (Number(request.headers.get('content-length') ?? 0) > WEBTOON_IMAGE_LIMIT) {
      throw new WebtoonError(413, '그림 한 장은 25MB까지 올릴 수 있습니다.');
    }
    const { searchParams } = request.nextUrl;
    const body = Buffer.from(await request.arrayBuffer());
    return { cuts: await saveImage(webtoonStore(), searchParams.get('owner'), searchParams.get('purpose'), body) };
  });
}
