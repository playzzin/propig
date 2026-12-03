package com.propig.app.widget

import android.content.Context
import com.propig.app.widget.ui.MarketText
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Before
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner
import java.time.DayOfWeek
import java.time.LocalDate
import java.time.OffsetDateTime
import java.time.ZoneId

/**
 * 관심 종목 휴장 (Q13): on a weekday KRX closure the widget says 휴장, not the normal-weekday state, and keeps 장 마감 for
 * the ordinary closed hours and weekends. Fixed times in Seoul; mock quotes only.
 */
@RunWith(RobolectricTestRunner::class)
class MarketHolidayTest {
    private lateinit var context: Context

    @Before fun setUp() {
        context = TestGraph.install()
    }

    private fun kst(iso: String) = OffsetDateTime.parse(iso).toInstant().toEpochMilli()

    private fun snapshot(quotedAt: Long, date: String) = MarketSnapshot(
        MarketLogic.watchlist(WatchItem("005930", "삼성전자", "stock")),
        listOf(
            MarketQuote("005930", 71200.0, 1.71, date, quotedAt),
            MarketQuote("KOSPI", 2512.34, -0.52, date, quotedAt),
            MarketQuote("KOSDAQ", 700.0, 0.0, date, quotedAt),
        ),
        failed = false,
    )

    /** The view and status a widget draws at [now] for quotes received an hour earlier. */
    private fun widgetAt(now: Long, quotedAt: Long = now - 3_600_000L, date: String = "2026-12-01"): Pair<MarketView, MarketText.Status> {
        val view = MarketLogic.view(snapshot(quotedAt, date), emptyList(), 0, now)
        return view to MarketText.status(context, view, now)
    }

    private enum class Expect(val word: String?) { OPEN(null), CLOSED("장 마감"), HOLIDAY("휴장") }

    @Test fun weekdaysWeekendsAndWeekdayClosures() {
        val cases = linkedMapOf(
            "2026-12-02T11:00:00+09:00" to Expect.OPEN, // 평일 장중
            "2026-12-02T08:59:00+09:00" to Expect.CLOSED, // 장 시작 전
            "2026-12-02T09:00:00+09:00" to Expect.OPEN,
            "2026-12-02T15:30:00+09:00" to Expect.CLOSED, // 장 마감 뒤
            "2026-12-05T11:00:00+09:00" to Expect.CLOSED, // 토요일은 그대로 장 마감
            "2026-12-06T11:00:00+09:00" to Expect.CLOSED, // 일요일
            "2026-02-17T11:00:00+09:00" to Expect.HOLIDAY, // 설날
            "2026-02-16T08:00:00+09:00" to Expect.HOLIDAY, // 설 연휴, 장 시작 전에도
            "2026-02-18T20:00:00+09:00" to Expect.HOLIDAY, // 설 연휴, 저녁에도
            "2026-02-19T11:00:00+09:00" to Expect.OPEN, // 연휴 다음 날
            "2026-09-25T11:00:00+09:00" to Expect.HOLIDAY, // 추석
            "2026-09-24T09:30:00+09:00" to Expect.HOLIDAY, // 추석 연휴
            "2026-10-05T11:00:00+09:00" to Expect.HOLIDAY, // 개천절 대체공휴일
            "2026-06-03T11:00:00+09:00" to Expect.HOLIDAY, // 전국동시지방선거 (임시 공휴일)
            "2026-07-17T11:00:00+09:00" to Expect.HOLIDAY, // 제헌절
            "2026-12-31T11:00:00+09:00" to Expect.HOLIDAY, // 연말 휴장일
            "2026-12-30T11:00:00+09:00" to Expect.OPEN, // 마지막 거래일
            "2027-02-09T11:00:00+09:00" to Expect.HOLIDAY, // 설 대체공휴일 (잠정 목록)
            // The Seoul date decides, not UTC: 2026-02-15 15:30Z is 2/16 00:30 in Seoul, 2026-02-18 15:00Z is 2/19.
            "2026-02-15T15:30:00Z" to Expect.HOLIDAY,
            "2026-02-19T00:30:00Z" to Expect.OPEN,
        )
        for ((iso, expect) in cases) {
            val now = kst(iso)
            val (view, status) = widgetAt(now)
            assertEquals("open at $iso", expect == Expect.OPEN, view.open)
            assertEquals("holiday at $iso", expect == Expect.HOLIDAY, view.holiday)
            assertEquals("market word at $iso", expect.word, status.market)
            assertEquals("휴장 at $iso", expect == Expect.HOLIDAY, status.joined.contains("휴장"))
            assertEquals("장 마감 at $iso", expect == Expect.CLOSED, status.joined.contains("장 마감"))
        }
    }

    @Test fun aYearWithoutAListFallsBackToTheWeekdayRule() {
        // 2030-03-05 (a Tuesday) is a weekday; with no 2030 list it is an ordinary session, as before the list existed.
        val (view, status) = widgetAt(kst("2030-03-05T11:00:00+09:00"))
        assertTrue(view.open)
        assertFalse(view.holiday)
        assertEquals(null, status.market)
    }

    /** Quotes received before the holiday (the dashboard was last opened on the previous trading day). */
    @Test fun lateDataOnAHoliday() {
        val now = kst("2026-09-25T10:00:00+09:00")
        val (view, status) = widgetAt(now, quotedAt = kst("2026-09-23T16:10:00+09:00"), date = "2026-09-22")
        assertTrue(view.stale)
        assertTrue(view.holiday)
        assertEquals(listOf(MarketText.STALE), status.flags)
        assertTrue(status.joined, status.joined.startsWith("오래된 시세 · 9/23 "))
        assertTrue(status.joined, status.joined.endsWith(" 기준 · 휴장"))
        // 2×2 lines and the 4×2 line beside the flag both end with 휴장.
        assertEquals("휴장", status.lines.last().substringAfterLast(" · "))
        assertTrue(status.rest, status.rest.endsWith("휴장"))
        // A failed refresh on top: the 4×2 line uses the compact forms and still ends with 휴장.
        val failed = MarketText.status(context, view.copy(failed = true), now)
        assertTrue(failed.rest, failed.rest.startsWith("오래됨 · ") && failed.rest.endsWith(" · 휴장") && !failed.rest.contains("기준"))
        assertFalse(failed.joined.contains("장 마감"))
    }

    @Test fun talkBackSaysItIsAClosedDay() {
        val now = kst("2026-02-17T11:00:00+09:00")
        val (view, status) = widgetAt(now)
        val spoken = MarketText.describe(view.rows.take(1), status)
        assertTrue(spoken, spoken.endsWith(" 기준 · 오늘은 증시 휴장일"))
        assertFalse(spoken, spoken.contains("장 마감"))
        // An ordinary closed hour still reads 장 마감.
        val (evening, eveningStatus) = widgetAt(kst("2026-12-02T18:00:00+09:00"))
        assertTrue(MarketText.describe(evening.rows.take(1), eveningStatus).endsWith(" · 장 마감"))
    }

    @Test fun listsAreWellFormedWeekdays() {
        for (year in KrxCalendar.years) {
            val dates = KrxCalendar.dates(year)
            assertTrue("$year has dates", dates.isNotEmpty())
            for (date in dates) {
                val day = LocalDate.parse(date)
                assertEquals("$date is in $year", year, day.year)
                assertFalse("$date is a weekday (weekends are 장 마감 anyway)", day.dayOfWeek == DayOfWeek.SATURDAY || day.dayOfWeek == DayOfWeek.SUNDAY)
            }
            assertTrue("$year ends with the 12/31 year-end closure or its weekday", dates.any { it.startsWith("$year-12-") })
        }
        assertTrue("confirmed years are listed", KrxCalendar.years.containsAll(KrxCalendar.CONFIRMED))
    }

    /**
     * The yearly update reminder. Fails when the current year (Seoul) is missing or still provisional, or, from July 1
     * (after the 월력요항 is out), when next year is missing. Update KrxCalendar from the KRX notice to fix it.
     */
    @Test fun calendarCoversThisAndNextYear() {
        val today = LocalDate.now(ZoneId.of("Asia/Seoul"))
        assertTrue("KrxCalendar has no ${today.year} list: add it from the KRX closure notice", today.year in KrxCalendar.years)
        assertTrue("KrxCalendar ${today.year} is provisional: check it against the KRX closure notice and add it to CONFIRMED",
            today.year in KrxCalendar.CONFIRMED)
        if (today.monthValue >= 7) {
            assertTrue("KrxCalendar has no ${today.year + 1} list: add it from the 월력요항 (provisional) by July",
                today.year + 1 in KrxCalendar.years)
        }
    }
}
