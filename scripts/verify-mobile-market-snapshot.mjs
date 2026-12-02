// 그뚠앱 관심 종목 위젯 스냅샷 검사: 모의 시세만 쓴다(실제 인증키·시세 호출 없음).
// node scripts/verify-mobile-market-snapshot.mjs
import assert from 'node:assert/strict';
import { readFile, rm, writeFile } from 'node:fs/promises';
import { tmpdir } from 'node:os';
import path from 'node:path';
import { pathToFileURL } from 'node:url';
import ts from 'typescript';

const source = await readFile(path.resolve('src/app/propig/_lib/mobileMarketSnapshot.ts'), 'utf8');
const { outputText } = ts.transpileModule(source, {
  compilerOptions: { module: ts.ModuleKind.ES2022, target: ts.ScriptTarget.ES2022 },
});
const tempPath = path.join(tmpdir(), `mobileMarketSnapshot-${Date.now()}.mjs`);
await writeFile(tempPath, outputText, 'utf8');

try {
  const { buildMobileMarketSnapshot, claimsListChange, nativeMarketPayload, receivedAt } = await import(pathToFileURL(tempPath).href);
  const kospi = { kind: 'index', code: 'KOSPI', name: '코스피' };
  const kosdaq = { kind: 'index', code: 'KOSDAQ', name: '코스닥' };
  const samsung = { kind: 'stock', code: '005930', name: '삼성전자', market: 'KOSPI', isin: 'KR7005930003' };
  const bar = (date, close, change) => ({ date, open: null, high: null, low: null, close, change });
  const at = Date.UTC(2026, 11, 2, 6, 12);

  // 아직 받은 결과가 없으면 만들지 않는다.
  assert.equal(buildMobileMarketSnapshot([samsung, kospi, kosdaq], [null, null, null], at), null);

  // 고른 종목, 코스피, 코스닥 순. 마지막 봉의 종가·등락률·거래일만 담는다.
  const ready = buildMobileMarketSnapshot([samsung, kospi, kosdaq], [
    { instrument: samsung, refresh: 0, status: 'ready', bars: [bar('2026-11-30', 70000, -1), bar('2026-12-01', 71200, 1.71)] },
    { instrument: kospi, refresh: 0, status: 'ready', bars: [bar('2026-12-01', 2512.34, 0.52)] },
    { instrument: kosdaq, refresh: 0, status: 'error', message: '공공데이터포털 인증키와 선택한 시세 서비스의 이용 승인을 확인해 주세요.' },
  ], at);
  assert.deepEqual(ready, {
    watchlist: [{ code: '005930', name: '삼성전자', kind: 'stock' }, { code: 'KOSPI', name: '코스피', kind: 'index' }, { code: 'KOSDAQ', name: '코스닥', kind: 'index' }],
    quotes: [{ code: '005930', close: 71200, change: 1.71, date: '2026-12-01', quotedAt: at }, { code: 'KOSPI', close: 2512.34, change: 0.52, date: '2026-12-01', quotedAt: at }],
    quotedAt: at,
    failed: true, // 코스닥 요청이 실패했다: 받은 시세는 넘기되 '새로 받지 못함'을 알린다.
  });

  // 지수를 고르면 목록이 겹치지 않는다. 받는 중인 종목은 시세 없이 목록에만 있다(관심 목록 변경).
  const indexOnly = buildMobileMarketSnapshot([kosdaq, kospi, kosdaq], [null, { instrument: kospi, status: 'ready', bars: [bar('2026-12-01', 2500, 0)] }, null], at);
  assert.deepEqual(indexOnly.watchlist.map(item => item.code), ['KOSDAQ', 'KOSPI']);
  assert.deepEqual(indexOnly.quotes.map(quote => quote.code), ['KOSPI']);

  // 모든 요청이 실패하면 failed만 알린다. 오류 문구(원본 응답)는 넘기지 않는다.
  const failed = buildMobileMarketSnapshot([kospi, kosdaq], [
    { instrument: kospi, status: 'error', message: 'HTTP 401 SERVICE_KEY_IS_NOT_REGISTERED_ERROR' },
    { instrument: kosdaq, status: 'error', message: 'HTTP 401' },
  ], at);
  assert.deepEqual(failed.quotes, []);
  assert.equal(failed.failed, true);
  assert.ok(!JSON.stringify(failed).includes('401'));

  // 입력에 키·토큰·원본이 섞여 있어도 네이티브로 넘기는 값에는 허용한 필드만 남는다.
  const secret = 'TEST-SERVICE-KEY-not-real-0123456789';
  const polluted = {
    ...ready, serviceKey: secret, idToken: 'eyJ.test.token', raw: { response: { header: { resultCode: '00' } } },
    watchlist: ready.watchlist.map(item => ({ ...item, serviceKey: secret, isin: 'KR7005930003' })),
    quotes: ready.quotes.map(quote => ({ ...quote, url: `https://apis.data.go.kr/?serviceKey=${secret}`, open: 1 })),
  };
  const payload = nativeMarketPayload(polluted);
  const text = JSON.stringify(payload);
  for (const forbidden of [secret, 'serviceKey', 'idToken', 'token', 'raw', 'url', 'isin', 'apis.data.go.kr', 'open']) {
    assert.ok(!text.includes(forbidden), `payload must not contain ${forbidden}: ${text}`);
  }
  assert.deepEqual(Object.keys(payload).sort(), ['failed', 'listChanged', 'quotedAt', 'quotes', 'watchlist']);
  assert.ok(!JSON.stringify(payload.quotes).includes('url'));
  assert.deepEqual(payload.watchlist.flatMap(Object.keys).filter((key, i, all) => all.indexOf(key) === i).sort(), ['code', 'kind', 'name']);
  assert.deepEqual(payload.quotes.flatMap(Object.keys).filter((key, i, all) => all.indexOf(key) === i).sort(), ['change', 'close', 'code', 'date', 'quotedAt']);
  assert.deepEqual(payload, { ...ready, listChanged: false });

  // 회귀(재검토 1): 목록을 바꾸라고 하는 것은 서버가 확인한 새 선택뿐이다. 같은 목록으로 지수만 다시 받은 게시나
  // 확인되지 않은 캐시 목록은 위젯의 (다른 기기에서 바뀐) 목록을 되돌리지 않는다.
  const listA = [{ code: '005930' }, { code: 'KOSPI' }, { code: 'KOSDAQ' }];
  const listB = [{ code: '000660' }, { code: 'KOSPI' }, { code: 'KOSDAQ' }];
  assert.equal(claimsListChange('qa-1', listA, false), false, 'an unconfirmed (cached) list never claims');
  assert.equal(claimsListChange('qa-1', listA, true), true, 'the first confirmed list claims');
  assert.equal(claimsListChange('qa-1', listA, true), false, 'index-only refresh on the same list does not claim');
  assert.equal(claimsListChange('qa-1', listB, true), true, 'a new selection claims');
  assert.equal(claimsListChange('qa-2', listB, true), true, 'per account');
  assert.equal(nativeMarketPayload({ ...ready, listChanged: true }).listChanged, true);

  // 회귀(재검토 2): 8일 전에 받은 시세의 수신 시각은 다시 게시해도 그대로 넘긴다.
  const eightDays = at - 8 * 86_400_000;
  const kept = buildMobileMarketSnapshot([kospi], [{ instrument: kospi, status: 'ready', bars: [bar('2026-11-24', 2400, 0.1)] }], at, () => eightDays);
  assert.equal(nativeMarketPayload(kept).quotes[0].quotedAt, eightDays);

  // 회귀(리뷰 3): 종목을 바꿔 다시 게시해도 다시 받지 않은 지수의 조회 시각은 그대로다.
  const kospiResult = { instrument: kospi, status: 'ready', bars: [bar('2026-12-01', 2512.34, 0.52)] };
  const old = at - 13 * 3_600_000;
  const first = buildMobileMarketSnapshot([samsung, kospi, kosdaq], [null, kospiResult, null], old, result => receivedAt(result, old));
  const hynix = { kind: 'stock', code: '000660', name: 'SK하이닉스', market: 'KOSPI', isin: null };
  const hynixResult = { instrument: hynix, status: 'ready', bars: [bar('2026-12-01', 150000, -0.3)] };
  const second = buildMobileMarketSnapshot([hynix, kospi, kosdaq], [hynixResult, kospiResult, null], at, result => receivedAt(result, at));
  assert.equal(first.quotes.find(quote => quote.code === 'KOSPI').quotedAt, old);
  assert.equal(second.quotes.find(quote => quote.code === 'KOSPI').quotedAt, old, 'the index was not fetched again');
  assert.equal(second.quotes.find(quote => quote.code === '000660').quotedAt, at);

  // 회귀(리뷰 5): 빈 응답이나 잘못된 마지막 봉은 성공이 아니다. 일부만 받아도 실패를 알린다.
  const empty = buildMobileMarketSnapshot([kospi, kosdaq], [
    { instrument: kospi, status: 'ready', bars: [] },
    { instrument: kosdaq, status: 'ready', bars: [{ date: 'bad', close: 1, change: 0 }] },
  ], at);
  assert.deepEqual([empty.quotes.length, empty.failed], [0, true]);
  const partial = buildMobileMarketSnapshot([kospi, kosdaq], [kospiResult, { instrument: kosdaq, status: 'ready', bars: [] }], at);
  assert.deepEqual([partial.quotes.map(quote => quote.code), partial.failed], [['KOSPI'], true]);
  const allGood = buildMobileMarketSnapshot([kospi, kosdaq], [kospiResult, { instrument: kosdaq, status: 'ready', bars: [bar('2026-12-01', 700, 0)] }], at);
  assert.equal(allGood.failed, false);

  console.log('mobile market snapshot: 11 checks passed (order, watch-list change, failure, key/token-free payload, per-quote receive time, empty or partial refresh, list claims, 8-day-old time)');
} finally {
  await rm(tempPath, { force: true });
}
