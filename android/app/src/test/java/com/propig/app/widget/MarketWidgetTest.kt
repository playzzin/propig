package com.propig.app.widget

import android.content.Context
import kotlinx.coroutines.CompletableDeferred
import kotlinx.coroutines.launch
import kotlinx.coroutines.test.advanceUntilIdle
import kotlinx.coroutines.test.runCurrent
import kotlinx.coroutines.test.runTest
import org.json.JSONArray
import org.json.JSONObject
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Before
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner

/** 관심 종목: the dashboard snapshot, its allow-list, the push `market` scope and the market-hours rules. Mock quotes only. */
@RunWith(RobolectricTestRunner::class)
class MarketWidgetTest {
    private lateinit var context: Context
    private val now = TestGraph.NOW // Wednesday 2026-12-02 09:00 KST
    private val secret = "TEST-SERVICE-KEY-not-real-0123456789"

    @Before fun setUp() {
        context = TestGraph.install()
    }

    private fun item(code: String, name: String, kind: String) = JSONObject().put("code", code).put("name", name).put("kind", kind)
    private fun quote(code: String, close: Double, change: Double?) =
        JSONObject().put("code", code).put("close", close).putOpt("change", change).put("date", "2026-12-01")

    private fun snapshot(at: Long = now, failed: Boolean = false, quotes: List<JSONObject> = listOf(
        quote("005930", 71200.0, 1.71), quote("KOSPI", 2512.34, -0.52), quote("KOSDAQ", 700.0, 0.0),
    )) = JSONObject()
        .put("watchlist", JSONArray(listOf(item("005930", "삼성전자", "stock"), item("KOSPI", "코스피", "index"), item("KOSDAQ", "코스닥", "index"))))
        .put("quotes", JSONArray(quotes)).put("quotedAt", at).put("failed", failed)

    private fun stored(): MarketSnapshot = WidgetStore(context).marketSnapshot("uid-a")!!

    @Test fun storesOnlyAllowListedFieldsAndNeverAKeyOrToken() {
        val polluted = snapshot().put("uid", "uid-a").put("serviceKey", secret).put("idToken", "eyJ.test.token")
            .put("raw", JSONObject().put("response", JSONObject().put("resultCode", "00")))
        val list = polluted.getJSONArray("watchlist")
        for (i in 0 until list.length()) list.getJSONObject(i).put("serviceKey", secret).put("isin", "KR7005930003")
        val quotes = polluted.getJSONArray("quotes")
        for (i in 0 until quotes.length()) quotes.getJSONObject(i).put("url", "https://apis.data.go.kr/?serviceKey=$secret").put("open", 1)

        assertTrue(GeuttunWidgets.storeMarket(context, "uid-a", polluted.toString(), now))
        // Everything the widgets keep on the device, read raw.
        val raw = context.getSharedPreferences("geuttun-widget-cache", Context.MODE_PRIVATE).all.values.joinToString("\n")
        for (forbidden in listOf(secret, "serviceKey", "idToken", "token", "raw", "url", "isin", "apis.data.go.kr", "open", "uid-b")) {
            assertFalse("cache must not contain $forbidden: $raw", raw.contains(forbidden))
        }
        val payload = WidgetStore(context).entry("market", "uid-a")!!.payload!!
        assertEquals(setOf("watchlist", "quotes", "failed", "generation", "revision", "readTicket"), payload.keys().asSequence().toSet())
        assertEquals(setOf("code", "name", "kind"), payload.getJSONArray("watchlist").getJSONObject(0).keys().asSequence().toSet())
        assertEquals(setOf("code", "close", "change", "date", "quotedAt"), payload.getJSONArray("quotes").getJSONObject(0).keys().asSequence().toSet())
        assertEquals(listOf("005930", "KOSPI", "KOSDAQ"), stored().watchlist.map { it.code })
        assertEquals(71200.0, stored().quote("005930")!!.close, 0.0)
    }

    @Test fun rejectsAnotherAccountAndInvalidValues() {
        assertFalse(GeuttunWidgets.storeMarket(context, "uid-b", snapshot().toString(), now))
        assertFalse(GeuttunWidgets.storeMarket(context, null, snapshot().toString(), now))
        assertFalse(GeuttunWidgets.storeMarket(context, "uid-a", "{}", now))
        assertFalse(GeuttunWidgets.storeMarket(context, "uid-a", "not json", now))
        assertNull(WidgetStore(context).marketSnapshot("uid-a"))
        val bad = JSONObject()
            .put("watchlist", JSONArray(listOf(item("../x", "나쁜 코드", "stock"), item("KOSPI", "가짜 이름", "index"), item("ABC", "?", "fund"))))
            .put("quotes", JSONArray(listOf(quote("KOSPI", -1.0, 1.0), quote("999999", 1.0, 1.0),
                JSONObject().put("code", "KOSPI").put("close", 1.0).put("date", "어제"))))
            .put("quotedAt", now + 86_400_000L * 30)
        assertTrue(GeuttunWidgets.storeMarket(context, "uid-a", bad.toString(), now))
        assertEquals(listOf(WatchItem("KOSPI", "코스피", "index")), stored().watchlist) // index names come from the app
        assertTrue(stored().quotes.isEmpty())
    }

    @Test fun aNewSnapshotKeepsQuotesItDidNotBringAndAFailureKeepsTheLastQuotes() {
        GeuttunWidgets.storeMarket(context, "uid-a", snapshot().toString(), now)
        // The stock is still loading on the dashboard: only the indices arrive.
        GeuttunWidgets.storeMarket(context, "uid-a", snapshot(at = now + 60_000, quotes = listOf(quote("KOSPI", 2520.0, 0.3))).toString(), now + 60_000)
        assertEquals(71200.0, stored().quote("005930")!!.close, 0.0)
        assertEquals(now, stored().quote("005930")!!.quotedAt)
        assertEquals(2520.0, stored().quote("KOSPI")!!.close, 0.0)
        // Every request failed (for example a rejected key): keep what the widget had and say so.
        GeuttunWidgets.storeMarket(context, "uid-a", snapshot(at = now + 120_000, failed = true, quotes = emptyList()).toString(), now + 120_000)
        assertTrue(stored().failed)
        assertEquals(3, stored().quotes.size)
        val view = (WidgetRepository.marketState(context, 1) as WidgetState.Ready).data
        assertTrue(view.failed && view.hasQuotes)
        assertEquals(now, view.quotedAt)
    }

    @Test fun pushMarketScopeReadsOnlyTheListAndKeepsQuotes() = runTest {
        GeuttunWidgets.storeMarket(context, "uid-a", snapshot().toString(), now)
        TestGraph.source.watchlist = MarketLogic.watchlist(WatchItem("000660", "SK하이닉스", "stock"))
        assertEquals(setOf("market"), RefreshScopes.parse("market"))
        WidgetRepository.refresh(context, setOf("market"), onlyInstalled = false)
        assertEquals(1, TestGraph.source.watchlistReads)
        val view = (WidgetRepository.marketState(context, 1) as WidgetState.Ready).data
        assertEquals(listOf("000660", "KOSPI", "KOSDAQ"), view.rows.map { it.item.code })
        assertNull("no quote for the new stock until the app fetches one", view.rows[0].quote)
        assertEquals(2512.34, view.rows[1].quote!!.close, 0.0)
        assertEquals("the receive time is not reset by the list read", now, view.quotedAt)
        assertNull(stored().quote("005930"))
    }

    @Test fun firstReadWithoutADashboardSnapshotShowsTheListWithoutQuotes() = runTest {
        WidgetRepository.refresh(context, setOf("market"), onlyInstalled = false)
        val view = (WidgetRepository.marketState(context, 1) as WidgetState.Ready).data
        assertEquals(listOf("KOSPI", "KOSDAQ"), view.rows.map { it.item.code })
        assertFalse(view.hasQuotes)
        assertNull(view.quotedAt)
    }

    @Test fun signOutAndAccountChangeClearTheSnapshotAndItsSelection() {
        GeuttunWidgets.storeMarket(context, "uid-a", snapshot().toString(), now)
        WidgetStore(context).putConfig(7, WidgetConfig(opacity = 70, marketHidden = listOf("KOSDAQ"), marketLimit = 3))
        WidgetStore(context).setOwner("uid-b")
        assertNull(WidgetStore(context).marketSnapshot("uid-a"))
        assertEquals(WidgetConfig(opacity = 70, marketLimit = 3), WidgetStore(context).config(7))
        WidgetStore(context).setOwner(null)
        TestGraph.uid = null // the native session no longer matches a confirmed account
        assertEquals(WidgetState.SignedOut, WidgetRepository.marketState(context, 7))
    }

    @Test fun widgetSettingsHideItemsAndCapTheCount() {
        GeuttunWidgets.storeMarket(context, "uid-a", snapshot().toString(), now)
        WidgetStore(context).putConfig(3, WidgetConfig(marketHidden = listOf("KOSPI")))
        assertEquals(listOf("005930", "KOSDAQ"), (WidgetRepository.marketState(context, 3) as WidgetState.Ready).data.rows.map { it.item.code })
        WidgetStore(context).putConfig(4, WidgetConfig(marketLimit = 1))
        assertEquals(listOf("005930"), (WidgetRepository.marketState(context, 4) as WidgetState.Ready).data.rows.map { it.item.code })
        assertEquals(0, WidgetConfig.fromJson(JSONObject().put("marketLimit", 7)).marketLimit)
    }

    @Test fun staleQuotesAndMarketHours() {
        val snap = MarketLogic.sanitize(snapshot(), now)!!
        assertFalse(MarketLogic.view(snap, emptyList(), 0, now + 3_600_000L).stale)
        assertTrue(MarketLogic.view(snap, emptyList(), 0, now + 13 * 3_600_000L).stale)
        val kst = { iso: String -> java.time.OffsetDateTime.parse(iso).toInstant().toEpochMilli() }
        assertTrue(MarketLogic.isOpen(kst("2026-12-02T09:00:00+09:00")))
        assertTrue(MarketLogic.isOpen(kst("2026-12-02T15:29:00+09:00")))
        assertFalse(MarketLogic.isOpen(kst("2026-12-02T15:30:00+09:00")))
        assertFalse(MarketLogic.isOpen(kst("2026-12-02T08:59:00+09:00")))
        assertFalse(MarketLogic.isOpen(kst("2026-12-05T11:00:00+09:00"))) // Saturday
        assertFalse(MarketLogic.isOpen(kst("2026-12-06T11:00:00+09:00"))) // Sunday
    }

    // ---- regressions from the PR #151 review ------------------------------------------------------------------

    /** Review 1: a list read that ends after the dashboard published must not bring back the older quotes. */
    @Test fun aSlowListReadKeepsQuotesPublishedMeanwhile() = runTest {
        GeuttunWidgets.storeMarket(context, "uid-a", snapshot().toString(), now)
        TestGraph.source.watchlist = MarketLogic.watchlist(WatchItem("005930", "삼성전자", "stock"))
        TestGraph.source.duringWatchlistRead = {
            assertTrue(GeuttunWidgets.storeMarket(context, "uid-a",
                snapshot(at = now + 1, quotes = listOf(quote("005930", 222.0, 1.0), quote("KOSPI", 2600.0, 0.5))).toString(), now + 1))
        }
        WidgetRepository.refresh(context, setOf("market"), onlyInstalled = false)
        assertEquals(222.0, stored().quote("005930")!!.close, 0.0)
        assertEquals(2600.0, stored().quote("KOSPI")!!.close, 0.0)
    }

    /** Review 1: a newer list from the dashboard also wins over the list a slow read brings back. */
    @Test fun aSlowListReadKeepsANewerListFromTheDashboard() = runTest {
        GeuttunWidgets.storeMarket(context, "uid-a", snapshot().toString(), now)
        TestGraph.source.watchlist = MarketLogic.watchlist(WatchItem("005930", "삼성전자", "stock"))
        val newer = JSONObject()
            .put("watchlist", JSONArray(listOf(item("000660", "SK하이닉스", "stock"), item("KOSPI", "코스피", "index"), item("KOSDAQ", "코스닥", "index"))))
            .put("quotes", JSONArray(listOf(quote("000660", 150000.0, -0.3)))).put("quotedAt", now + 1).put("listRevision", 3)
        TestGraph.source.duringWatchlistRead = { GeuttunWidgets.storeMarket(context, "uid-a", newer.toString(), now + 1) }
        WidgetRepository.refresh(context, setOf("market"), onlyInstalled = false)
        assertEquals(listOf("000660", "KOSPI", "KOSDAQ"), stored().watchlist.map { it.code })
        assertEquals(150000.0, stored().quote("000660")!!.close, 0.0)
    }

    /** Review 2: the previous account's read failing late leaves the new account's quotes alone. */
    @Test fun aLateFailureOfThePreviousAccountKeepsTheNewAccountsQuotes() = runTest {
        GeuttunWidgets.storeMarket(context, "uid-a", snapshot().toString(), now)
        TestGraph.source.duringWatchlistRead = {
            WidgetStore(context).setOwner("uid-b")
            TestGraph.uid = "uid-b"
            assertTrue(GeuttunWidgets.storeMarket(context, "uid-b", snapshot(quotes = listOf(quote("005930", 300.0, 0.1))).toString(), now))
            throw java.io.IOException("offline")
        }
        WidgetRepository.refresh(context, setOf("market"), onlyInstalled = false)
        val view = (WidgetRepository.marketState(context, 1) as WidgetState.Ready).data
        assertEquals(300.0, view.rows.first().quote!!.close, 0.0)
        assertFalse(view.offline)
        // And directly: a failure mark for another account is ignored.
        WidgetStore(context).markFailure("market", "uid-a", WidgetStore(context).session(), offline = true, error = null)
        assertEquals("uid-b", WidgetStore(context).entry("market", "uid-b")!!.uid)
        assertFalse(WidgetStore(context).entry("market", "uid-b")!!.offline)
    }

    /** Review 3: a quote keeps the time it arrived, so re-sending it with another stock leaves it stale. */
    @Test fun eachQuoteKeepsItsOwnReceiveTime() {
        val old = now - 13 * 3_600_000L
        val sent = snapshot(at = now, quotes = listOf(quote("005930", 71200.0, 1.71), quote("KOSPI", 2512.34, -0.52).put("quotedAt", old)))
        assertTrue(GeuttunWidgets.storeMarket(context, "uid-a", sent.toString(), now))
        assertEquals(old, stored().quote("KOSPI")!!.quotedAt)
        assertEquals(now, stored().quote("005930")!!.quotedAt)
        val view = (WidgetRepository.marketState(context, 1) as WidgetState.Ready).data
        assertEquals(old, view.quotedAt)
        assertTrue(view.stale)
    }

    /** Review 4: a tap opens the market screen of the app's own origin, not the dashboard start page. */
    @Test fun aTapOpensTheMarketScreen() {
        val intent = com.propig.app.widget.ui.WidgetActions.marketIntent(context)
        assertEquals(com.propig.app.MainActivity.OPEN_MARKET, intent.action)
        assertEquals("com.propig.app.MainActivity", intent.component!!.className)
        assertEquals("https://propig-63524.firebaseapp.com/propig/market",
            com.propig.app.MainActivity.marketUrl("https://propig-63524.firebaseapp.com/propig?x=1#top"))
        assertEquals("https://propig-63524--pr151.web.app/propig/market",
            com.propig.app.MainActivity.marketUrl("https://propig-63524--pr151.web.app"))
    }

    /** Review 5: with quotes kept, an offline list read or a failed refresh is still shown. */
    @Test fun offlineAndFailedRefreshesAreShownOverKeptQuotes() = runTest {
        GeuttunWidgets.storeMarket(context, "uid-a", snapshot().toString(), now)
        TestGraph.source.offline = true
        WidgetRepository.refresh(context, setOf("market"), onlyInstalled = false)
        val offline = (WidgetRepository.marketState(context, 1) as WidgetState.Ready).data
        assertTrue(offline.offline && offline.hasQuotes)
        TestGraph.source.offline = false
        // Some quotes arrived but one item did not: the refresh is reported as failed and the rest are kept.
        val partial = snapshot(failed = true, quotes = listOf(quote("KOSPI", 2520.0, 0.1)))
        assertTrue(GeuttunWidgets.storeMarket(context, "uid-a", partial.toString(), now))
        val view = (WidgetRepository.marketState(context, 1) as WidgetState.Ready).data
        assertTrue(view.failed && !view.offline)
        assertEquals(2520.0, stored().quote("KOSPI")!!.close, 0.0)
        assertEquals(71200.0, stored().quote("005930")!!.close, 0.0)
    }

    // ---- regressions from the second PR #151 review -----------------------------------------------------------

    private fun listB() = JSONObject()
        .put("watchlist", JSONArray(listOf(item("000660", "SK하이닉스", "stock"), item("KOSPI", "코스피", "index"), item("KOSDAQ", "코스닥", "index"))))
        .put("quotes", JSONArray(listOf(quote("000660", 333.0, 0.4)))).put("quotedAt", now).put("listRevision", 1)

    /** Re-review 1: a new selection published in the same millisecond a read started still wins over that read. */
    @Test fun aSelectionInTheSameMillisecondAsAReadIsKept() = runTest {
        GeuttunWidgets.storeMarket(context, "uid-a", snapshot().toString(), now)
        TestGraph.source.watchlist = MarketLogic.watchlist(WatchItem("005930", "삼성전자", "stock")) // the read brings the old list A
        TestGraph.source.duringWatchlistRead = { assertTrue(GeuttunWidgets.storeMarket(context, "uid-a", listB().toString(), now)) }
        WidgetRepository.refresh(context, setOf("market"), onlyInstalled = false)
        assertEquals(listOf("000660", "KOSPI", "KOSDAQ"), stored().watchlist.map { it.code })
        assertEquals(333.0, stored().quote("000660")!!.close, 0.0)
    }

    /** Re-review 1: a dashboard still on list A that only refreshes 코스피 never brings A back over a newer list B. */
    @Test fun anIndexOnlyPublishKeepsTheNewerList() = runTest {
        GeuttunWidgets.storeMarket(context, "uid-a", snapshot().put("listRevision", 1).toString(), now)
        val listAWithNewKospi = snapshot(at = now + 2, quotes = listOf(quote("KOSPI", 2700.0, 0.9))).put("listRevision", 1)
        // B was chosen on another device; the read is in flight when the dashboard (still on A) publishes 코스피.
        TestGraph.source.watchlist = MarketLogic.watchlist(WatchItem("000660", "SK하이닉스", "stock"))
        TestGraph.source.watchlistRevision = 2
        TestGraph.source.duringWatchlistRead = { assertTrue(GeuttunWidgets.storeMarket(context, "uid-a", listAWithNewKospi.toString(), now + 2)) }
        WidgetRepository.refresh(context, setOf("market"), onlyInstalled = false)
        assertEquals(listOf("000660", "KOSPI", "KOSDAQ"), stored().watchlist.map { it.code })
        assertEquals(2700.0, stored().quote("KOSPI")!!.close, 0.0)
        // And after the read: another index-only publish from the same dashboard keeps B.
        TestGraph.source.duringWatchlistRead = null
        assertTrue(GeuttunWidgets.storeMarket(context, "uid-a", snapshot(at = now + 3, quotes = listOf(quote("KOSDAQ", 710.0, 0.2))).put("listRevision", 1).toString(), now + 3))
        assertEquals(listOf("000660", "KOSPI", "KOSDAQ"), stored().watchlist.map { it.code })
        assertEquals(710.0, stored().quote("KOSDAQ")!!.close, 0.0)
        // A confirmed new selection from the dashboard does replace it.
        assertTrue(GeuttunWidgets.storeMarket(context, "uid-a", snapshot().put("listRevision", 3).toString(), now + 4))
        assertEquals(listOf("005930", "KOSPI", "KOSDAQ"), stored().watchlist.map { it.code })
    }

    /** Re-review 2: a quote received 8 days ago keeps that time and stays 오래된 시세; a future time is not trusted. */
    @Test fun aQuoteOlderThanAWeekKeepsItsReceiveTime() {
        val eightDays = now - 8 * 86_400_000L
        val sent = snapshot(at = now, quotes = listOf(quote("KOSPI", 2400.0, 0.1).put("quotedAt", eightDays), quote("KOSDAQ", 700.0, 0.0).put("quotedAt", now + 86_400_000L)))
        assertTrue(GeuttunWidgets.storeMarket(context, "uid-a", sent.toString(), now))
        assertEquals(eightDays, stored().quote("KOSPI")!!.quotedAt)
        assertEquals("a future time falls back to the publish time", now, stored().quote("KOSDAQ")!!.quotedAt)
        val view = (WidgetRepository.marketState(context, 1) as WidgetState.Ready).data
        assertEquals(eightDays, view.quotedAt)
        assertTrue(view.stale)
    }

    /** Re-review 3: a read that fails (or succeeds) just after sign-out writes nothing into the emptied cache. */
    @Test fun aReadEndingAfterSignOutWritesNothing() = runTest {
        GeuttunWidgets.storeMarket(context, "uid-a", snapshot().toString(), now)
        val cache = context.getSharedPreferences("geuttun-widget-cache", Context.MODE_PRIVATE)
        for (fail in listOf(true, false)) {
            WidgetStore(context).setOwner("uid-a"); TestGraph.uid = "uid-a"
            GeuttunWidgets.storeMarket(context, "uid-a", snapshot().toString(), now)
            TestGraph.source.duringWatchlistRead = {
                WidgetStore(context).setOwner(null)
                TestGraph.uid = null
                if (fail) throw java.io.IOException("offline")
            }
            WidgetRepository.refresh(context, setOf("market", "weather"), onlyInstalled = false)
            assertFalse("fail=$fail: nothing written after sign-out: ${cache.all}", cache.contains("cache.market"))
        }
        // Directly: no failure mark without an active account, even on an empty cache.
        WidgetStore(context).markFailure("market", "uid-a", WidgetStore(context).session(), offline = true, error = null)
        assertFalse(cache.contains("cache.market"))
        assertFalse(WidgetStore(context).putIfActive("todo", CacheEntry("uid-a", now, false, null, JSONObject()), WidgetStore(context).session()))
        assertFalse(cache.contains("cache.todo"))
    }

    // ---- third PR #151 review: one source of truth for the list (server revision) and a session per sign-in ----

    private fun listWith(code: String, name: String, revision: Long?, vararg quotes: JSONObject) = JSONObject()
        .put("watchlist", JSONArray(listOf(item(code, name, "stock"), item("KOSPI", "코스피", "index"), item("KOSDAQ", "코스닥", "index"))))
        .put("quotes", JSONArray(quotes.toList())).put("quotedAt", now).apply { if (revision != null) put("listRevision", revision) }

    private suspend fun readServerList(code: String, name: String, revision: Long, fromCache: Boolean = false) {
        TestGraph.source.watchlist = MarketLogic.watchlist(WatchItem(code, name, "stock"))
        TestGraph.source.watchlistRevision = revision
        TestGraph.source.watchlistFromCache = fromCache
        WidgetRepository.refresh(context, setOf("market"), onlyInstalled = false)
    }

    /** First paint: a dashboard showing an older selection (lower revision, or not yet server-confirmed) keeps B. */
    @Test fun firstPaintOfAnOlderSelectionKeepsTheNewerList() = runTest {
        readServerList("000660", "SK하이닉스", revision = 6) // B, chosen on another device
        assertTrue(GeuttunWidgets.storeMarket(context, "uid-a", listWith("005930", "삼성전자", 5, quote("KOSPI", 2600.0, 0.1)).toString(), now))
        assertEquals("000660", stored().watchlist.first().code)
        assertEquals(2600.0, stored().quote("KOSPI")!!.close, 0.0) // the quotes still merge
        assertTrue(GeuttunWidgets.storeMarket(context, "uid-a", listWith("005930", "삼성전자", null, quote("KOSDAQ", 701.0, 0.1)).toString(), now))
        assertEquals("000660", stored().watchlist.first().code)
        assertEquals(701.0, stored().quote("KOSDAQ")!!.close, 0.0)
        assertEquals(6L, stored().revision)
    }

    /** A real selection: the dashboard publishes the list at the revision its own write produced. */
    @Test fun aRealSelectionReplacesTheList() = runTest {
        readServerList("000660", "SK하이닉스", revision = 6)
        assertTrue(GeuttunWidgets.storeMarket(context, "uid-a", listWith("005930", "삼성전자", 7, quote("005930", 71500.0, 0.4)).toString(), now))
        assertEquals("005930", stored().watchlist.first().code)
        assertEquals(7L, stored().revision)
        // A later read of the older revision (a slow push read) does not undo it.
        readServerList("000660", "SK하이닉스", revision = 6)
        assertEquals("005930", stored().watchlist.first().code)
    }

    /** Offline restore: a device-cache answer fills an empty widget, unconfirmed, and the next server read replaces it. */
    @Test fun aCacheAnswerOnlyFillsAnEmptyWidget() = runTest {
        readServerList("005930", "삼성전자", revision = 9, fromCache = true)
        assertEquals("005930", stored().watchlist.first().code)
        assertEquals(MarketSnapshot.UNCONFIRMED, stored().revision)
        assertTrue((WidgetRepository.marketState(context, 1) as WidgetState.Ready).data.offline)
        readServerList("000660", "SK하이닉스", revision = 0)
        assertEquals("000660", stored().watchlist.first().code)
        assertFalse((WidgetRepository.marketState(context, 1) as WidgetState.Ready).data.offline)
    }

    /** Cache read: an old cached list never replaces a confirmed one or its quotes; it only shows 오프라인. */
    @Test fun aCacheAnswerNeverReplacesAConfirmedList() = runTest {
        assertTrue(GeuttunWidgets.storeMarket(context, "uid-a", listWith("000660", "SK하이닉스", 6, quote("000660", 335.0, 0.2)).toString(), now))
        readServerList("005930", "삼성전자", revision = 99, fromCache = true)
        assertEquals("000660", stored().watchlist.first().code)
        assertEquals(335.0, stored().quote("000660")!!.close, 0.0)
        assertTrue((WidgetRepository.marketState(context, 1) as WidgetState.Ready).data.offline)
    }

    /** The same account signing in again starts a new session: results of reads from the earlier one are dropped. */
    @Test fun aSignInAgainWithTheSameAccountIgnoresTheEarlierSession() = runTest {
        for (fail in listOf(false, true)) {
            WidgetStore(context).setOwner(null); WidgetStore(context).setOwner("uid-a")
            assertTrue(GeuttunWidgets.storeMarket(context, "uid-a", snapshot().toString(), now))
            val firstSession = WidgetStore(context).session()
            TestGraph.source.watchlist = MarketLogic.watchlist(WatchItem("005930", "삼성전자", "stock"))
            TestGraph.source.watchlistRevision = 99 // even a higher revision from the earlier session must not land
            TestGraph.source.duringWatchlistRead = {
                WidgetStore(context).setOwner(null)
                WidgetStore(context).setOwner("uid-a") // TestGraph.uid stays uid-a: the same account
                assertTrue(GeuttunWidgets.storeMarket(context, "uid-a", listWith("000660", "SK하이닉스", 2, quote("000660", 400.0, 0.3)).toString(), now))
                if (fail) throw java.io.IOException("offline")
            }
            WidgetRepository.refresh(context, setOf("market", "weather"), onlyInstalled = false)
            TestGraph.source.duringWatchlistRead = null
            assertTrue(firstSession != WidgetStore(context).session())
            assertEquals("fail=$fail", "000660", stored().watchlist.first().code)
            assertEquals(400.0, stored().quote("000660")!!.close, 0.0)
            assertFalse("fail=$fail: the new session is not marked offline", WidgetStore(context).entry("market", "uid-a")!!.offline)
            assertNull("fail=$fail: weather from the earlier session is not stored", WidgetStore(context).entry("weather", "uid-a"))
        }
    }

    // ---- fourth PR #151 review: an older client's write at the same revision, with two reads overlapping -------

    private fun marketRefreshQueued() = TestGraph.rechecks > 0

    /**
     * An older client changed A to B without raising revision 12. A periodic refresh started first and reads A; a
     * market push started later and reads B. Whichever ends first, B (the later-started read) is kept.
     */
    private fun overlappingReadsKeepTheLaterStartedOne(pushEndsFirst: Boolean) = runTest {
        assertTrue(GeuttunWidgets.storeMarket(context, "uid-a", listWith("005930", "삼성전자", 12, quote("005930", 71200.0, 1.0)).toString(), now))
        val a = MarketList(MarketLogic.watchlist(WatchItem("005930", "삼성전자", "stock")), 12)
        val b = MarketList(MarketLogic.watchlist(WatchItem("000660", "SK하이닉스", "stock")), 12)
        val refreshGate = CompletableDeferred<Unit>()
        val pushGate = CompletableDeferred<Unit>()
        TestGraph.source.listForRead = { index -> if (index == 1) a else b }
        TestGraph.source.readGate = { index -> if (index == 1) refreshGate.await() else if (index == 2) pushGate.await() }
        val refresh = launch { WidgetRepository.refresh(context, setOf("market"), onlyInstalled = false) }
        runCurrent() // the periodic refresh has its ticket and waits for its answer
        val push = launch { WidgetRepository.refresh(context, setOf("market"), onlyInstalled = false) }
        runCurrent()
        val first = if (pushEndsFirst) pushGate else refreshGate
        val second = if (pushEndsFirst) refreshGate else pushGate
        first.complete(Unit); runCurrent()
        second.complete(Unit); advanceUntilIdle()
        refresh.join(); push.join()
        assertEquals("pushEndsFirst=$pushEndsFirst", "000660", stored().watchlist.first().code)
        assertEquals(12L, stored().revision)
        assertTrue(stored().readTicket >= 2)
        // The losing read (refresh ending last) asks the server again at once.
        if (pushEndsFirst) assertTrue("a conflicting answer schedules a server re-read", marketRefreshQueued())
    }

    @Test fun anOlderClientsWriteWithThePushReadEndingFirst() = overlappingReadsKeepTheLaterStartedOne(pushEndsFirst = true)

    @Test fun anOlderClientsWriteWithTheRefreshReadEndingFirst() = overlappingReadsKeepTheLaterStartedOne(pushEndsFirst = false)

    /** A dashboard showing another list at the same revision keeps the stored list, re-reads the server, and a failed re-read shows. */
    @Test fun aSameRevisionConflictFromTheDashboardRereadsTheServer() = runTest {
        assertTrue(GeuttunWidgets.storeMarket(context, "uid-a", listWith("005930", "삼성전자", 12).toString(), now))
        assertFalse(marketRefreshQueued())
        assertTrue(GeuttunWidgets.storeMarket(context, "uid-a", listWith("000660", "SK하이닉스", 12, quote("KOSPI", 2610.0, 0.1)).toString(), now))
        assertEquals("005930", stored().watchlist.first().code)
        assertEquals(2610.0, stored().quote("KOSPI")!!.close, 0.0)
        assertTrue("a same-revision conflict schedules a server re-read", marketRefreshQueued())
        // The re-read decides: the server says B at revision 12, read after the stored list was set.
        TestGraph.source.watchlist = MarketLogic.watchlist(WatchItem("000660", "SK하이닉스", "stock"))
        TestGraph.source.watchlistRevision = 12
        WidgetRepository.refresh(context, setOf("market"), onlyInstalled = false)
        assertEquals("000660", stored().watchlist.first().code)
        // If the re-read fails, the widget keeps the list and says it could not refresh.
        TestGraph.source.offline = true
        WidgetRepository.refresh(context, setOf("market"), onlyInstalled = false)
        assertTrue((WidgetRepository.marketState(context, 1) as WidgetState.Ready).data.offline)
    }

    // ---- fifth PR #151 review: the server's answer order inverted at one revision -------------------------------

    /**
     * An older client wrote B over A at revision 12. The earlier-started read answers B and lands first; the
     * later-started read still answers the old A and lands last, so it applies A. Applying a same-revision list asks
     * the server again, and the re-reads converge on B without scheduling forever. [pushFirst] swaps the roles: which
     * of the market push and the periodic refresh holds the earlier ticket.
     */
    private fun aLaterReadOfTheOldListIsRechecked(pushFirst: Boolean) = runTest {
        assertTrue(GeuttunWidgets.storeMarket(context, "uid-a", listWith("005930", "삼성전자", 12).toString(), now))
        val a = MarketList(MarketLogic.watchlist(WatchItem("005930", "삼성전자", "stock")), 12)
        val b = MarketList(MarketLogic.watchlist(WatchItem("000660", "SK하이닉스", "stock")), 12)
        val earlierGate = CompletableDeferred<Unit>()
        val laterGate = CompletableDeferred<Unit>()
        // Read 1 (earlier ticket) observes B; read 2 (later ticket) observes the old A; every re-read sees B.
        TestGraph.source.listForRead = { index -> if (index == 2) a else b }
        TestGraph.source.readGate = { index -> if (index == 1) earlierGate.await() else if (index == 2) laterGate.await() }
        val push = setOf("market")
        val periodic = RefreshScopes.ALL_DATA
        val earlier = launch { WidgetRepository.refresh(context, if (pushFirst) push else periodic, onlyInstalled = false) }
        runCurrent()
        val later = launch { WidgetRepository.refresh(context, if (pushFirst) periodic else push, onlyInstalled = false) }
        runCurrent()
        earlierGate.complete(Unit); runCurrent()
        assertEquals("000660", stored().watchlist.first().code)
        laterGate.complete(Unit); advanceUntilIdle()
        earlier.join(); later.join()
        assertEquals("the later-started read applied the old list", "005930", stored().watchlist.first().code)
        assertTrue("applying a same-revision list asks the server again", TestGraph.rechecks > 0)
        // Run the requested re-reads (the RefreshWorker would): they converge on B and then stop.
        var rounds = 0
        while (TestGraph.rechecks > 0) {
            TestGraph.rechecks = 0
            WidgetRepository.refresh(context, setOf("market"), onlyInstalled = false)
            assertTrue("re-reads must stop once the answers agree", ++rounds <= 3)
        }
        assertEquals("000660", stored().watchlist.first().code)
        assertEquals(12L, stored().revision)
        // With no new conflict, another read schedules nothing.
        WidgetRepository.refresh(context, setOf("market"), onlyInstalled = false)
        assertEquals(0, TestGraph.rechecks)
        assertEquals("000660", stored().watchlist.first().code)
    }

    @Test fun anInvertedAnswerOrderConvergesWithThePushFirst() = aLaterReadOfTheOldListIsRechecked(pushFirst = true)

    @Test fun anInvertedAnswerOrderConvergesWithThePeriodicRefreshFirst() = aLaterReadOfTheOldListIsRechecked(pushFirst = false)

    /** Agreeing answers never ask the server again. */
    @Test fun agreeingReadsScheduleNoRecheck() = runTest {
        assertTrue(GeuttunWidgets.storeMarket(context, "uid-a", listWith("005930", "삼성전자", 12).toString(), now))
        TestGraph.source.watchlist = MarketLogic.watchlist(WatchItem("005930", "삼성전자", "stock"))
        TestGraph.source.watchlistRevision = 12
        repeat(3) { WidgetRepository.refresh(context, setOf("market"), onlyInstalled = false) }
        TestGraph.source.watchlistRevision = 13
        TestGraph.source.watchlist = MarketLogic.watchlist(WatchItem("000660", "SK하이닉스", "stock"))
        WidgetRepository.refresh(context, setOf("market"), onlyInstalled = false) // a higher revision is not a conflict
        assertEquals("000660", stored().watchlist.first().code)
        assertEquals(0, TestGraph.rechecks)
    }

    @Test fun textsUseSymbolsNotOnlyColour() {
        assertEquals("▲1.71%", MarketLogic.change(1.71))
        assertEquals("▼0.52%", MarketLogic.change(-0.52))
        assertEquals("0.00%", MarketLogic.change(0.0))
        assertEquals("—", MarketLogic.change(null))
        assertEquals("0.52% 하락", MarketLogic.changeWords(-0.52))
        assertEquals("2,512.34", MarketLogic.price(2512.34))
        assertEquals("71,200", MarketLogic.price(71200.0))
    }

    @Test fun watchListFollowsTheWebInstrumentRules() {
        assertEquals(listOf("KOSPI", "KOSDAQ"), MarketLogic.watchlist(MarketLogic.instrument(null) ?: MarketLogic.INDICES[0]).map { it.code })
        assertEquals(listOf("KOSDAQ", "KOSPI"), MarketLogic.watchlist(MarketLogic.instrument(mapOf("kind" to "index", "code" to "KOSDAQ"))).map { it.code })
        val stock = MarketLogic.instrument(mapOf("kind" to "stock", "code" to "005930", "name" to " 삼성전자 ", "market" to "KOSPI"))
        assertEquals(WatchItem("005930", "삼성전자", "stock"), stock)
        assertNull(MarketLogic.instrument(mapOf("kind" to "stock", "code" to "5930", "name" to "x", "market" to "KOSPI")))
        assertNull(MarketLogic.instrument(mapOf("kind" to "stock", "code" to "005930", "name" to "x", "market" to "NYSE")))
    }
}
