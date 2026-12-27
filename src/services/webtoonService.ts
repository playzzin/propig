import type { User } from 'firebase/auth';
import { buildJsonAuthHeaders } from '@/lib/client-auth';
import type { UploadedCut, WebtoonAction, WebtoonCatalog, WebtoonEpisode } from '@/lib/server/webtoon-library';

/** 서버가 알려 준 한국어 안내를 그대로 담는다. status 0 은 연결 자체가 안 된 경우다. */
export class WebtoonRequestError extends Error {
  constructor(public readonly status: number, message: string) {
    super(message);
    this.name = 'WebtoonRequestError';
  }
}

async function read<T>(request: Promise<Response>): Promise<T> {
  const response = await request.catch(() => { throw new WebtoonRequestError(0, '인터넷 연결을 확인한 뒤 다시 시도해 주세요.'); });
  const body = await response.json().catch(() => null) as ({ success?: boolean; error?: string } & T) | null;
  if (!response.ok || body?.success !== true) {
    const message = response.status === 401 || response.status === 403
      ? '관리자 계정으로 다시 로그인해 주세요.'
      : body?.error ?? '웹툰 서버가 응답하지 않습니다. 잠시 뒤 다시 시도해 주세요.';
    throw new WebtoonRequestError(response.status, message);
  }
  return body;
}

/** 관리자가 보면 비공개까지, 아니면 공개한 것만 읽는다. */
export async function fetchWebtoonCatalog(manager: User | null): Promise<WebtoonCatalog> {
  return manager
    ? read<WebtoonCatalog>(fetch('/api/admin/webtoon', { headers: await buildJsonAuthHeaders(manager) }))
    : read<WebtoonCatalog>(fetch('/api/webtoon'));
}

export async function fetchWebtoonEpisode(id: string, manager: User | null): Promise<WebtoonEpisode> {
  const query = `episode=${encodeURIComponent(id)}`;
  const { episode } = await read<{ episode: WebtoonEpisode }>(manager
    ? fetch(`/api/admin/webtoon?${query}`, { headers: await buildJsonAuthHeaders(manager) })
    : fetch(`/api/webtoon?${query}`));
  return episode;
}

export async function sendWebtoonAction(manager: User | null, action: WebtoonAction): Promise<{ id?: string; revision?: number }> {
  return read(fetch('/api/admin/webtoon', { method: 'POST', headers: await buildJsonAuthHeaders(manager), body: JSON.stringify(action) }));
}

export async function uploadWebtoonImage(manager: User | null, owner: string, file: File, purpose: 'cut' | 'cover'): Promise<UploadedCut[]> {
  const { Authorization } = await buildJsonAuthHeaders(manager);
  const { cuts } = await read<{ cuts: UploadedCut[] }>(fetch(`/api/admin/webtoon/images?owner=${encodeURIComponent(owner)}&purpose=${purpose}`, {
    method: 'POST', headers: { Authorization, 'Content-Type': 'application/octet-stream' }, body: file,
  }));
  return cuts;
}
