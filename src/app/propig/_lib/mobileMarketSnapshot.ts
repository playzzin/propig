// 그뚠앱 관심 종목 위젯 스냅샷. 대시보드가 이미 받은 시세로만 만들고, 위젯은 시세를 직접 조회하지 않는다.
// 인증키, 계정 토큰, 원본 응답은 담지 않는다. 필드를 하나씩 골라 새 객체로 만들기 때문에 입력에 다른 값이
// 섞여 있어도 넘어가지 않는다. Android 쪽도 같은 허용 목록으로 다시 거른다(MarketLogic.sanitize).
// scripts/verify-mobile-market-snapshot.mjs가 이 파일을 그대로 검사하므로 런타임 import를 두지 않는다.

export interface MobileMarketItem {
  code: string;
  name: string;
  kind: 'index' | 'stock';
}

export interface MobileMarketQuote {
  code: string;
  /** 마지막 거래일 종가(주식은 원, 지수는 포인트) */
  close: number;
  /** 등락률(%) */
  change: number | null;
  /** 종가의 거래일 YYYY-MM-DD */
  date: string;
}

export interface MobileMarketSnapshot {
  /** 대시보드 순서: 고른 종목·지수, 코스피, 코스닥 */
  watchlist: MobileMarketItem[];
  quotes: MobileMarketQuote[];
  /** 대시보드가 시세를 받은 시각(epoch ms) */
  quotedAt: number;
  /** 받은 시세가 하나도 없고 모든 요청이 실패함 */
  failed: boolean;
}

type Item = { kind: 'index' | 'stock'; code: string; name: string };
type Bar = { date: string; close: number; change: number | null };
/** MarketDashboard의 시세 결과와 같은 모양. null은 아직 받는 중이다. */
export type QuoteResult =
  | { instrument: { code: string }; status: 'ready'; bars: readonly Bar[] }
  | { instrument: { code: string }; status: 'error' }
  | null;

const DATE = /^\d{4}-\d{2}-\d{2}$/;

function finite(value: unknown): value is number {
  return typeof value === 'number' && Number.isFinite(value);
}

/**
 * [items] (고른 종목 다음 코스피·코스닥)과 받은 결과로 스냅샷을 만든다. 아직 받은 결과가 하나도 없으면 null.
 */
export function buildMobileMarketSnapshot(items: readonly Item[], results: readonly QuoteResult[], quotedAt: number): MobileMarketSnapshot | null {
  const watchlist: MobileMarketItem[] = [];
  for (const item of items) {
    if (watchlist.some(entry => entry.code === item.code)) continue;
    watchlist.push({ code: String(item.code), name: String(item.name).slice(0, 40), kind: item.kind === 'index' ? 'index' : 'stock' });
  }
  const settled = results.filter((result): result is NonNullable<QuoteResult> => result !== null);
  if (!watchlist.length || !settled.length) return null;
  const quotes: MobileMarketQuote[] = [];
  for (const result of settled) {
    if (result.status !== 'ready') continue;
    const code = result.instrument.code;
    const last = result.bars.at(-1);
    if (!last || !finite(last.close) || !DATE.test(last.date) || quotes.some(quote => quote.code === code)
        || !watchlist.some(item => item.code === code)) continue;
    quotes.push({ code, close: last.close, change: finite(last.change) ? last.change : null, date: last.date });
  }
  return { watchlist, quotes, quotedAt, failed: quotes.length === 0 && settled.every(result => result.status === 'error') };
}

/** 네이티브로 넘기는 값. 허용한 필드만 새로 만든다. */
export function nativeMarketPayload(snapshot: MobileMarketSnapshot): MobileMarketSnapshot {
  return {
    watchlist: snapshot.watchlist.map(({ code, name, kind }) => ({ code, name, kind })),
    quotes: snapshot.quotes.map(({ code, close, change, date }) => ({ code, close, change, date })),
    quotedAt: snapshot.quotedAt,
    failed: snapshot.failed === true,
  };
}
