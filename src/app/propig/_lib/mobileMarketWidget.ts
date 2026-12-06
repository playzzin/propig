'use client';

import { useEffect } from 'react';
import { indices, type Instrument } from '../market/marketData';
import { getDashboardPlatform, publishMobileMarket } from './mobileDashboardWidget';
import { buildMobileMarketSnapshot, nativeMarketPayload, receivedAt, type QuoteResult } from './mobileMarketSnapshot';

/**
 * Android: after the market dashboard receives quotes, or its watch list changes, sends a key-free snapshot to the
 * 관심 종목 home widget (docs/geuttun-android-widgets.md). Does nothing on the web, iOS, Windows or for guests.
 */
export function useMobileMarketSnapshot(uid: string | null, selected: Instrument, listRevision: number,
  chosen: QuoteResult, kospi: QuoteResult, kosdaq: QuoteResult) {
  useEffect(() => {
    if (!uid || getDashboardPlatform() !== 'android') return;
    const now = Date.now();
    // Each quote keeps the time its result arrived: choosing another stock re-sends the indices, not new quotes.
    const snapshot = buildMobileMarketSnapshot([selected, ...indices], [chosen, kospi, kosdaq], now, result => receivedAt(result, now));
    if (!snapshot) return;
    // The list's server revision (-1 when not server-confirmed): the widget keeps a list with a higher revision, so
    // a first paint or an index refresh of an older selection never replaces a newer one chosen elsewhere.
    snapshot.listRevision = listRevision;
    void publishMobileMarket(uid, nativeMarketPayload(snapshot));
  }, [uid, selected, listRevision, chosen, kospi, kosdaq]);
}
