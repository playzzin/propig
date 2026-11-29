export type SpeedTestPhase = 'download' | 'upload';
export type InternetSpeedResult = { downloadMbps: number; uploadMbps: number };

// The two directions together transfer at most 16 MB of test payload.
const sampleSizes = [100_000, 900_000, 7_000_000];
const timeoutMessage = '측정 시간이 초과됐습니다. 인터넷 연결을 확인한 뒤 다시 측정하세요.';

function uploadData(size: number) {
  const data = new Uint8Array(size);
  // Web Crypto accepts at most 64 KiB per call.
  for (let offset = 0; offset < size; offset += 65_536) {
    crypto.getRandomValues(data.subarray(offset, offset + 65_536));
  }
  return data;
}

async function readDownload(response: Response, expected: number) {
  if (!response.body) return expected === 0;
  const reader = response.body.getReader();
  let bytes = 0;
  try {
    while (bytes <= expected) {
      const { done, value } = await reader.read();
      if (done) return bytes === expected;
      bytes += value.byteLength;
    }
    await reader.cancel();
    return false;
  } finally {
    reader.releaseLock();
  }
}

async function transfer(phase: SpeedTestPhase, size: number, controller: AbortController) {
  controller.signal.throwIfAborted();
  const download = phase === 'download';
  const url = download
    ? `https://speed.cloudflare.com/__down?bytes=${size}`
    : 'https://speed.cloudflare.com/__up';
  const body = download ? undefined : uploadData(size);
  const timer = setTimeout(() => controller.abort(new Error(timeoutMessage)), 20_000);
  try {
    const start = performance.now();
    const response = await fetch(url, {
      method: download ? 'GET' : 'POST',
      body,
      signal: controller.signal,
      credentials: 'omit',
      referrerPolicy: 'no-referrer',
      cache: 'no-store',
      redirect: 'error',
    });
    if (!response.ok) {
      await response.body?.cancel();
      throw new Error('측정 서버를 사용할 수 없습니다. 잠시 후 다시 측정하세요.');
    }
    if (download) {
      if (!await readDownload(response, size)) throw new Error('측정 데이터 크기를 확인하지 못했습니다. 다시 측정하세요.');
    } else {
      await response.body?.cancel();
    }
    return performance.now() - start;
  } finally {
    clearTimeout(timer);
  }
}

async function measureDirection(phase: SpeedTestPhase, controller: AbortController) {
  let mbps = 0;
  for (const size of sampleSizes) {
    const elapsed = await transfer(phase, size, controller);
    if (!(elapsed > 0)) throw new Error('전송 시간을 읽지 못했습니다. 다시 측정하세요.');
    mbps = size * 8 / (elapsed * 1_000);
    if (elapsed >= 750) break;
  }
  return mbps;
}

export async function measureInternetSpeed(
  signal: AbortSignal,
  onPhase: (phase: SpeedTestPhase) => void,
): Promise<InternetSpeedResult> {
  signal.throwIfAborted();
  const controller = new AbortController();
  const cancel = () => controller.abort(signal.reason);
  signal.addEventListener('abort', cancel, { once: true });
  const deadline = setTimeout(() => controller.abort(new Error(timeoutMessage)), 45_000);
  try {
    onPhase('download');
    // Establish the connection before timing the payload.
    await transfer('download', 0, controller);
    const downloadMbps = await measureDirection('download', controller);
    onPhase('upload');
    const uploadMbps = await measureDirection('upload', controller);
    return { downloadMbps, uploadMbps };
  } catch (error) {
    if (controller.signal.aborted) throw controller.signal.reason;
    if (error instanceof TypeError) throw new Error('Cloudflare에 연결할 수 없습니다. 인터넷 연결을 확인한 뒤 다시 측정하세요.');
    throw error;
  } finally {
    clearTimeout(deadline);
    signal.removeEventListener('abort', cancel);
  }
}
