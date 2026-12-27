import { NextResponse, type NextRequest } from 'next/server';
import admin, { db } from '@/lib/firebase-admin';
import { requireAdminAuth } from '@/lib/server/admin-auth';
import { WebtoonError, type WebtoonStore } from '@/lib/server/webtoon-library';

// 개발 서버용 연결부. 운영에서는 functions/src/api/hostingWebtoonRoutes.ts 가 같은 일을 한다.
export const webtoonStore = (): WebtoonStore => ({ db, bucket: admin.storage().bucket() });

export async function requireWebtoonAdmin(request: NextRequest) {
  const auth = await requireAdminAuth(request);
  if (!auth.ok) throw new WebtoonError(auth.status, auth.message);
  return auth;
}

export async function webtoonResponse(run: () => Promise<object>, cache = 'no-store') {
  try {
    return NextResponse.json({ success: true, ...await run() }, { headers: { 'Cache-Control': cache } });
  } catch (error) {
    if (!(error instanceof WebtoonError)) console.error('[webtoon]', error);
    const [status, message] = error instanceof WebtoonError ? [error.status, error.message] : [500, '웹툰을 처리하지 못했습니다. 잠시 뒤 다시 시도해 주세요.'];
    return NextResponse.json({ success: false, error: message }, { status, headers: { 'Cache-Control': 'no-store' } });
  }
}
