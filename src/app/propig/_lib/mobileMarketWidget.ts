'use client';

import { useEffect } from 'react';
import { indices, type Instrument } from '../market/marketData';
import { getDashboardPlatform, publishMobileMarket } from './mobileDashboardWidget';
import { buildMobileMarketSnapshot, claimsListChange, nativeMarketPayload, receivedAt, type QuoteResult } from './mobileMarketSnapshot';

/**
 * Android: after the market dashboard receives quotes, or its watch list changes, sends a key-free snapshot to the
 * 관심 종목 home widget (docs/geuttun-android-widgets.md). Does nothing on the web, iOS, Windows or for guests.
 */
export function useMobileMarketSnapshot(uid: string | null, selected: Instrument, confirmed: boolean,
  chosen: QuoteResult, kospi: QuoteResult, kosdaq: QuoteResult) {
  useEffect(() => {
    if (!uid || getDashboardPlatform() !== 'android') return;
    const now = Date.now();
    // Each quote keeps the time its result arrived: choosing another stock re-sends the indices, not new quotes.
    const snapshot = buildMobileMarketSnapshot([selected, ...indices], [chosen, kospi, kosdaq], now, result => receivedAt(result, now));
    if (!snapshot) return;
    // Only a server-confirmed selection that changed here replaces the widget's list; index-only refreshes keep it.
    snapshot.listChanged = claimsListChange(uid, snapshot.watchlist, confirmed);
    void publishMobileMarket(uid, nativeMarketPayload(snapshot));
  }, [uid, selected, confirmed, chosen, kospi, kosdaq]);
}
