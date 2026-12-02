import { buildMobileMarketSnapshot, nativeMarketPayload, type QuoteResult } from '@/app/propig/_lib/mobileMarketSnapshot';
import { indices, type Instrument } from './marketData';

export type MarketSection = 'settings' | 'search' | 'chart';
type MarketAction = MarketSection | 'refresh';
type MarketRequest = { id: string; snapshotOnly: boolean; section?: MarketSection };
type MarketWindow = Window & {
  __geuttunNativeMarket?: MarketRequest;
  chrome?: { webview?: {
    postMessage?: (value: unknown) => void;
    addEventListener?: (type: 'message', listener: (event: MessageEvent<unknown>) => void) => void;
    removeEventListener?: (type: 'message', listener: (event: MessageEvent<unknown>) => void) => void;
  } };
};
type MarketStatus = 'ready' | 'partial' | 'empty' | 'unconnected' | 'offline' | 'failed';
type TimedQuote = NonNullable<QuoteResult> & { receivedAt?: number };

export function windowsMarketRequest(): MarketRequest | null {
  if (typeof window === 'undefined' || window !== window.top ||
      window.location.pathname.replace(/\/$/, '') !== '/propig/desktop/market') return null;
  const host = window as MarketWindow;
  const request = host.__geuttunNativeMarket;
  return request && typeof host.chrome?.webview?.postMessage === 'function' &&
    /^[0-9a-f]{8}(?:-[0-9a-f]{4}){3}-[0-9a-f]{12}$/.test(request.id) &&
    typeof request.snapshotOnly === 'boolean' ? {
      id: request.id, snapshotOnly: request.snapshotOnly,
      section: isSection(request.section) ? request.section : undefined,
    } : null;
}

function isSection(value: unknown): value is MarketSection {
  return value === 'settings' || value === 'search' || value === 'chart';
}

export function listenToWindowsMarket(onAction: (action: MarketAction) => void) {
  const request = windowsMarketRequest();
  if (!request || request.snapshotOnly) return;
  const bridge = (window as MarketWindow).chrome?.webview;
  if (!bridge?.addEventListener || !bridge.removeEventListener) return;
  const handle = (event: MessageEvent<unknown>) => {
    if (!event.data || typeof event.data !== 'object') return;
    const { type, version, id, action } = event.data as Record<string, unknown>;
    if (type === 'market-command' && version === 1 && id === request.id && (action === 'refresh' || isSection(action))) onAction(action);
  };
  bridge.addEventListener('message', handle);
  return () => bridge.removeEventListener?.('message', handle);
}

export function focusMarketSection(section: MarketSection) {
  const settings = '[data-market-connection]';
  const selector = section === 'search' ? '[data-widget-part="search"]' : section === 'chart' ? '[data-market-chart]' : settings;
  const target = document.querySelector<HTMLElement>(selector) ??
    document.querySelector<HTMLElement>(settings);
  target?.focus({ preventScroll: true });
  target?.scrollIntoView({ block: 'start' });
  return target != null;
}

// Send the Android projection of the already received quotes. Windows never receives a service key, a chart,
// a connection object, an account identifier or an error body.
export function postWindowsMarket(status: MarketStatus, selection?: {
  instrument: Instrument; revision: number; results: readonly TimedQuote[];
}) {
  const request = windowsMarketRequest();
  if (!request) return;
  const bridge = (window as MarketWindow).chrome?.webview;
  const now = Date.now();
  const snapshot = selection && buildMobileMarketSnapshot([selection.instrument, ...indices], selection.results, now,
    result => (result as TimedQuote).receivedAt ?? now);
  const payload = snapshot && nativeMarketPayload({ ...snapshot, listRevision: selection.revision });
  const watchlist = payload?.watchlist.map(item => ({
    ...item, name: item.name.replace(/[\u0000-\u001f\u007f-\u009f\u2028\u2029]/g, ' ').trim(),
  })).filter(item => item.name) ?? [];
  const quotes = payload?.quotes.filter(quote => watchlist.some(item => item.code === quote.code) && quote.close >= 0)
    .map(quote => ({ ...quote, change: quote.change !== null && Math.abs(quote.change) <= 100 ? quote.change : null })) ?? [];
  const outcome = status === 'ready' ? quotes.length === 0 ? (payload?.failed ? 'failed' : 'empty')
    : payload?.failed ? 'partial' : 'ready' : status;
  try {
    bridge?.postMessage?.({
      type: 'market-snapshot', version: 1, id: request.id,
      snapshot: { watchlist, quotes, listRevision: payload?.listRevision ?? -1, status: outcome },
    });
  } catch {
    // The native renderer may already be closing.
  }
}
