import type { NextRequest } from 'next/server';
import { writeActivityLogSafely } from '@/lib/server/activity-log';
import { readCatalog, readEpisodeById, runWebtoonAction, WebtoonActionSchema, WebtoonError } from '@/lib/server/webtoon-library';
import { requireWebtoonAdmin, webtoonResponse, webtoonStore } from '@/lib/server/webtoon-route';

export const dynamic = 'force-dynamic';

/** 비공개까지 모두 담은 목록과 웹툰. 관리자만 본다. */
export async function GET(request: NextRequest) {
  return webtoonResponse(async () => {
    await requireWebtoonAdmin(request);
    const episode = request.nextUrl.searchParams.get('episode');
    return episode === null
      ? readCatalog(webtoonStore(), true)
      : { episode: await readEpisodeById(webtoonStore(), episode, true) };
  });
}

/** 시리즈·웹툰의 추가, 수정, 삭제. */
export async function POST(request: NextRequest) {
  return webtoonResponse(async () => {
    const auth = await requireWebtoonAdmin(request);
    const action = WebtoonActionSchema.safeParse(await request.json().catch(() => null));
    if (!action.success) throw new WebtoonError(400, '입력한 내용을 다시 확인해 주세요.');
    const { result, log } = await runWebtoonAction(webtoonStore(), action.data);
    if (log) {
      await writeActivityLogSafely({
        auth, request, action: log.action, summary: log.summary, target: { type: 'webtoon', id: log.id, label: log.label },
      });
    }
    return result;
  });
}
