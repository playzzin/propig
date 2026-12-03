package com.propig.app.widget

/**
 * Weekday closures of the KRX securities market (유가증권·코스닥) for the 관심 종목 widget's 휴장 state.
 *
 * The quotes cannot tell a holiday apart: they are the FSC daily closes (`basDt`), published on the next business day,
 * so during a normal session the newest close is already an earlier day. A list is the only reliable source.
 *
 * Sources, per year:
 * - 2026: KRX annual closure notice (2025-12-18) and the KRX notice of 2026-05-20 adding 6/3 (전국동시지방선거) and
 *   7/17 (제헌절, a public holiday again from 2026).
 * - 2027: provisional, from the 2027 월력요항 (우주항공청, 2026-06-29) and the substitute-holiday rules of 관공서의 공휴일에
 *   관한 규정 (노동절 a public holiday since 2026), plus the usual 12/31 year-end closure. Replace it with the KRX notice
 *   (expected mid-December 2026) and move 2027 into [CONFIRMED].
 *
 * Every year: add the next year by July (after the 월력요항) and confirm it from the KRX notice before January.
 * KrxCalendarTest fails when the current year is missing or unconfirmed, or the next year is missing from July on.
 * A year not listed falls back to the plain weekday rule (no 휴장 shown), as before this list existed.
 */
object KrxCalendar {
    private val CLOSED: Map<Int, Set<String>> = mapOf(
        2026 to setOf(
            "2026-01-01", // 신정
            "2026-02-16", "2026-02-17", "2026-02-18", // 설날 연휴
            "2026-03-02", // 삼일절 대체공휴일
            "2026-05-01", // 노동절
            "2026-05-05", // 어린이날
            "2026-05-25", // 부처님오신날 대체공휴일
            "2026-06-03", // 전국동시지방선거
            "2026-07-17", // 제헌절
            "2026-08-17", // 광복절 대체공휴일
            "2026-09-24", "2026-09-25", // 추석 연휴 (9/26 토)
            "2026-10-05", // 개천절 대체공휴일
            "2026-10-09", // 한글날
            "2026-12-25", // 성탄절
            "2026-12-31", // 연말 휴장일
        ),
        2027 to setOf(
            "2027-01-01", // 신정
            "2027-02-08", "2027-02-09", // 설날 연휴 (2/6 토 ~ 2/8 월), 2/7 일요일의 대체공휴일 2/9
            "2027-03-01", // 삼일절
            "2027-05-03", // 노동절 대체공휴일 (5/1 토)
            "2027-05-05", // 어린이날
            "2027-05-13", // 부처님오신날
            "2027-07-19", // 제헌절 대체공휴일 (7/17 토)
            "2027-08-16", // 광복절 대체공휴일 (8/15 일)
            "2027-09-14", "2027-09-15", "2027-09-16", // 추석 연휴
            "2027-10-04", // 개천절 대체공휴일 (10/3 일)
            "2027-10-11", // 한글날 대체공휴일 (10/9 토)
            "2027-12-27", // 성탄절 대체공휴일 (12/25 토)
            "2027-12-31", // 연말 휴장일
        ),
    )

    /** Years whose list is the KRX notice itself; the others are calculated and must be checked against it. */
    val CONFIRMED: Set<Int> = setOf(2026)

    val years: Set<Int> get() = CLOSED.keys

    fun dates(year: Int): Set<String> = CLOSED[year].orEmpty()

    /** Whether the regular session is closed all day on [day] (`yyyy-MM-dd`, Seoul) for a listed holiday. */
    fun isHoliday(day: String): Boolean = day.take(4).toIntOrNull()?.let { CLOSED[it] }?.contains(day) == true
}
