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
  /** 이 시세를 실제로 받은 시각(epoch ms). 다른 종목을 골라 다시 넘겨도 바뀌지 않는다. */
  quotedAt: number;
}

export interface MobileMarketSnapshot {
  /** 대시보드 순서: 고른 종목·지수, 코스피, 코스닥 */
  watchlist: MobileMarketItem[];
  quotes: MobileMarketQuote[];
  /** 스냅샷을 만든 시각(epoch ms). 시세별 시각이 없을 때만 쓴다. */
  quotedAt: number;
  /** 이번에 끝난 요청 중 유효한 시세를 주지 못한 것이 있음(인증 거절, 오프라인, 빈 응답) */
  failed: boolean;
  /**
   * 이 대시보드가 서버에서 확인한 관심 목록이 직전에 넘긴 것과 달라 목록을 바꾸라고 알림. false면 시세만 넘기며,
   * 위젯은 이미 가진(다른 기기에서 바뀐 더 새로운) 목록을 그대로 둔다.
   */
  listChanged?: boolean;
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

const arrivals = new WeakMap<object, number>();
const claimed = new Map<string, string>();

/**
 * [uid]의 관심 목록이 서버에서 확인된 값([confirmed])이고 이 대시보드가 직전에 넘긴 목록과 다를 때만 true.
 * 확인되지 않은 캐시 값이나 같은 목록으로 지수만 새로 받은 게시는 목록을 바꾸지 않는다.
 */
export function claimsListChange(uid: string, watchlist: readonly { code: string }[], confirmed: boolean): boolean {
  if (!confirmed) return false;
  const key = watchlist.map(item => item.code).join(',');
  if (claimed.get(uid) === key) return false;
  claimed.set(uid, key);
  return true;
}

/**
 * 결과 객체를 처음 본 시각. 같은 결과(다시 받지 않은 지수 등)는 다음 게시에서도 같은 시각을 돌려준다.
 */
export function receivedAt(result: object, now: number): number {
  const known = arrivals.get(result);
  if (known !== undefined) return known;
  arrivals.set(result, now);
  return now;
}

/**
 * [items] (고른 종목 다음 코스피·코스닥)과 받은 결과로 스냅샷을 만든다. 아직 받은 결과가 하나도 없으면 null.
 * 시세마다 [received]가 알려 준, 그 결과가 실제로 들어온 시각을 담는다.
 */
export function buildMobileMarketSnapshot(items: readonly Item[], results: readonly QuoteResult[], quotedAt: number,
  received: (result: object) => number = () => quotedAt): MobileMarketSnapshot | null {
  const watchlist: MobileMarketItem[] = [];
  for (const item of items) {
    if (watchlist.some(entry => entry.code === item.code)) continue;
    watchlist.push({ code: String(item.code), name: String(item.name).slice(0, 40), kind: item.kind === 'index' ? 'index' : 'stock' });
  }
  const settled = results.filter((result): result is NonNullable<QuoteResult> => result !== null);
  if (!watchlist.length || !settled.length) return null;
  const quotes: MobileMarketQuote[] = [];
  let failed = false;
  for (const result of settled) {
    const code = result.instrument.code;
    if (!watchlist.some(item => item.code === code) || quotes.some(quote => quote.code === code)) continue;
    const last = result.status === 'ready' ? result.bars.at(-1) : undefined;
    // An error, an empty response or an invalid last bar is a failed refresh even when other items arrived.
    if (!last || !finite(last.close) || !DATE.test(last.date)) { failed = true; continue; }
    quotes.push({ code, close: last.close, change: finite(last.change) ? last.change : null, date: last.date, quotedAt: received(result) });
  }
  return { watchlist, quotes, quotedAt, failed };
}

/** 네이티브로 넘기는 값. 허용한 필드만 새로 만든다. */
export function nativeMarketPayload(snapshot: MobileMarketSnapshot): MobileMarketSnapshot {
  return {
    watchlist: snapshot.watchlist.map(({ code, name, kind }) => ({ code, name, kind })),
    quotes: snapshot.quotes.map(({ code, close, change, date, quotedAt }) => ({ code, close, change, date, quotedAt })),
    quotedAt: snapshot.quotedAt,
    failed: snapshot.failed === true,
    listChanged: snapshot.listChanged === true,
  };
}
