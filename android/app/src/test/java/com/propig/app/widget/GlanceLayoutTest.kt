package com.propig.app.widget

import android.content.Context
import androidx.compose.ui.unit.DpSize
import androidx.glance.appwidget.testing.unit.runGlanceAppWidgetUnitTest
import androidx.glance.testing.unit.hasContentDescriptionEqualTo
import androidx.glance.testing.unit.hasText
import androidx.glance.testing.unit.hasTextEqualTo
import com.propig.app.widget.ui.ClockContent
import com.propig.app.widget.ui.LONG_DATE
import com.propig.app.widget.ui.MarketContent
import com.propig.app.widget.ui.SQUARE_DATE_12H
import com.propig.app.widget.ui.SQUARE_DATE_24H
import com.propig.app.widget.ui.clockViews
import com.propig.app.widget.ui.MemoContent
import com.propig.app.widget.ui.SummaryContent
import com.propig.app.widget.ui.TodoContent
import com.propig.app.widget.ui.WidgetPalettes
import com.propig.app.widget.ui.WidgetSize
import android.widget.FrameLayout
import android.widget.TextClock
import com.propig.app.R
import org.junit.Assert.assertEquals
import org.junit.Before
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner

/** Renders each widget at 2×1, 2×2, 4×2 and 4×4 and in the five states, without a launcher. */
@RunWith(RobolectricTestRunner::class)
class GlanceLayoutTest {
    private lateinit var context: Context
    private val today = TestGraph.TODAY
    private val sizes = mapOf(
        WidgetSize.SMALL to WidgetSize.SMALL_SIZE, WidgetSize.SQUARE to WidgetSize.SQUARE_SIZE,
        WidgetSize.WIDE to WidgetSize.WIDE_SIZE, WidgetSize.LARGE to WidgetSize.LARGE_SIZE,
    )
    private val todos = (1..8).map { TodoRow("t$it", "할 일 $it", "", today, done = it == 8) }

    @Before fun setUp() {
        context = TestGraph.install()
    }

    private fun palette() = WidgetPalettes.of(context, WidgetConfig())

    private fun render(size: DpSize, content: @androidx.compose.runtime.Composable () -> Unit, check: androidx.glance.appwidget.testing.unit.GlanceAppWidgetUnitTest.() -> Unit) =
        runGlanceAppWidgetUnitTest {
            setAppWidgetSize(size)
            setContext(context)
            provideComposable { content() }
            check()
        }

    @Test fun todoSizes() {
        val ready = WidgetState.Ready(todos, offline = false, updatedAt = TestGraph.NOW)
        render(WidgetSize.SMALL_SIZE, { TodoContent(context, palette(), WidgetSize.SMALL, ready, 1) }) {
            onNode(hasTextEqualTo("7")).assertExists()
            onNode(hasTextEqualTo("남은 할 일")).assertExists()
            onAllNodes(hasTextEqualTo("할 일 1")).assertCountEquals(0)
        }
        render(WidgetSize.SQUARE_SIZE, { TodoContent(context, palette(), WidgetSize.SQUARE, ready, 1) }) {
            onNode(hasTextEqualTo("할 일 3")).assertExists()
            onAllNodes(hasTextEqualTo("할 일 4")).assertCountEquals(0)
            onAllNodes(hasContentDescriptionEqualTo("할 일 추가")).assertCountEquals(0)
        }
        render(WidgetSize.WIDE_SIZE, { TodoContent(context, palette(), WidgetSize.WIDE, ready, 1) }) {
            onNode(hasTextEqualTo("할 일 5")).assertExists()
            onAllNodes(hasTextEqualTo("할 일 6")).assertCountEquals(0)
            onNode(hasContentDescriptionEqualTo("할 일 추가")).assertExists()
        }
        render(WidgetSize.LARGE_SIZE, { TodoContent(context, palette(), WidgetSize.LARGE, ready, 1) }) {
            onNode(hasTextEqualTo("할 일 8")).assertExists()
            onNode(hasContentDescriptionEqualTo("할 일 1, 미완료. 누르면 완료")).assertExists()
            onNode(hasContentDescriptionEqualTo("할 일 8, 완료. 누르면 완료 취소")).assertExists()
        }
    }

    @Test fun fiveStatesAtEverySize() {
        val states: List<Pair<WidgetState<List<TodoRow>>, String>> = listOf(
            WidgetState.SignedOut to "로그인이 필요해요",
            WidgetState.Loading to "불러오는 중",
            WidgetState.Failed("불러오지 못했어요") to "불러오지 못했어요",
            WidgetState.Ready(emptyList<TodoRow>(), false, TestGraph.NOW) to "오늘 할 일이 없어요",
        )
        for ((kind, size) in sizes) for ((state, text) in states) {
            if (kind == WidgetSize.SMALL && state is WidgetState.Ready) continue // the 2×1 layout shows the count (0)
            render(size, { TodoContent(context, palette(), kind, state, 1) }) {
                onNode(hasText(text)).assertExists()
            }
        }
        val offline = WidgetState.Ready(todos.take(1), offline = true, updatedAt = TestGraph.NOW)
        render(WidgetSize.WIDE_SIZE, { TodoContent(context, palette(), WidgetSize.WIDE, offline, 1) }) {
            onNode(hasText("오프라인 ·")).assertExists()
            onNode(hasText("기준")).assertExists()
        }
        render(WidgetSize.SMALL_SIZE, { TodoContent(context, palette(), WidgetSize.SMALL, offline, 1) }) {
            onNode(hasTextEqualTo("남은 할 일")).assertExists()
            onNode(hasTextEqualTo("오프라인")).assertExists()
        }
    }

    @Test fun memoSizes() {
        val note = MemoNote("m1", "장보기\n우유\n달걀\n사과\n빵\n치즈\n버터", true, false, 1)
        val ready = WidgetState.Ready(MemoView(note, 1, false), false, TestGraph.NOW)
        render(WidgetSize.SMALL_SIZE, { MemoContent(context, palette(), WidgetSize.SMALL, ready, 3) }) {
            onNode(hasTextEqualTo("장보기")).assertExists()
        }
        render(WidgetSize.SQUARE_SIZE, { MemoContent(context, palette(), WidgetSize.SQUARE, ready, 3) }) {
            onNode(hasTextEqualTo("사과")).assertExists()
            onAllNodes(hasTextEqualTo("빵")).assertCountEquals(0)
            onAllNodes(hasContentDescriptionEqualTo("메모에 한 줄 추가")).assertCountEquals(0)
        }
        render(WidgetSize.WIDE_SIZE, { MemoContent(context, palette(), WidgetSize.WIDE, ready, 3) }) {
            onNode(hasTextEqualTo("치즈")).assertExists()
            onNode(hasContentDescriptionEqualTo("메모에 한 줄 추가")).assertExists()
        }
        render(WidgetSize.LARGE_SIZE, { MemoContent(context, palette(), WidgetSize.LARGE, ready, 3) }) {
            onNode(hasTextEqualTo("버터")).assertExists()
        }
        val checklist = WidgetState.Ready(MemoView(note.copy(checklist = true), 1, false), false, 1)
        render(WidgetSize.WIDE_SIZE, { MemoContent(context, palette(), WidgetSize.WIDE, checklist, 3) }) {
            onAllNodes(hasContentDescriptionEqualTo("메모에 한 줄 추가")).assertCountEquals(0)
        }
        render(WidgetSize.WIDE_SIZE, { MemoContent(context, palette(), WidgetSize.WIDE, WidgetState.Ready(MemoView(null, 0, false), false, 1), 3) }) {
            onNode(hasText("고정 메모가 없어요")).assertExists()
        }
        // 그뚠 공통 규칙: a pending save is 반영 중 (저장 대기), not an error, and 2×1 keeps a short status under the title.
        val pending = WidgetState.Ready(MemoView(note, 1, true), false, TestGraph.NOW)
        render(WidgetSize.WIDE_SIZE, { MemoContent(context, palette(), WidgetSize.WIDE, pending, 3) }) {
            onNode(hasTextEqualTo("저장 대기")).assertExists()
        }
        render(WidgetSize.SMALL_SIZE, { MemoContent(context, palette(), WidgetSize.SMALL, pending, 3) }) {
            onNode(hasTextEqualTo("장보기")).assertExists()
            onNode(hasTextEqualTo("저장 대기")).assertExists()
        }
        render(WidgetSize.SMALL_SIZE, { MemoContent(context, palette(), WidgetSize.SMALL, WidgetState.Ready(MemoView(note, 1, false), true, TestGraph.NOW), 3) }) {
            onNode(hasTextEqualTo("오프라인")).assertExists()
        }
        render(WidgetSize.SMALL_SIZE, { MemoContent(context, palette(), WidgetSize.SMALL, WidgetState.Ready(MemoView(note, 1, true), false, TestGraph.NOW, "저장하지 못했어요"), 3) }) {
            onNode(hasTextEqualTo("실패")).assertExists()
            onAllNodes(hasTextEqualTo("저장 대기")).assertCountEquals(0)
        }
    }

    @Test fun summarySizes() {
        val view = SummaryView(SummaryCounts(1, 3, 2, 4), listOf(TodoRow("t1", "남은 할 일 하나", "", today, false)), emptyList())
        val ready = WidgetState.Ready(view, false, TestGraph.NOW)
        render(WidgetSize.SMALL_SIZE, { SummaryContent(context, palette(), WidgetSize.SMALL, ready, today) }) {
            onNode(hasTextEqualTo("1/3")).assertExists()
            onNode(hasTextEqualTo("2/4")).assertExists()
        }
        render(WidgetSize.SMALL_SIZE, { SummaryContent(context, palette(), WidgetSize.SMALL, WidgetState.Ready(view, true, TestGraph.NOW), today) }) {
            onNode(hasTextEqualTo("1/3")).assertExists()
            onNode(hasTextEqualTo("2/4")).assertExists()
            onNode(hasTextEqualTo("오프라인")).assertExists()
        }
        render(WidgetSize.WIDE_SIZE, { SummaryContent(context, palette(), WidgetSize.WIDE, ready, today) }) {
            onNode(hasTextEqualTo("1 / 3")).assertExists()
            onAllNodes(hasTextEqualTo("남은 할 일 하나")).assertCountEquals(0)
        }
        render(WidgetSize.LARGE_SIZE, { SummaryContent(context, palette(), WidgetSize.LARGE, ready, today) }) {
            onNode(hasTextEqualTo("남은 할 일 하나")).assertExists()
        }
    }

    @Test fun clockShowsWeatherOrItsState() {
        val weather = Weather("47108", "서울", listOf(WeatherHour(TestGraph.NOW - 1, 3.4, "clear-day", 10)))
        for ((kind, size) in sizes) {
            render(size, { ClockContent(context, palette(), kind, WidgetState.Ready(weather, false, TestGraph.NOW), TestGraph.NOW) }) {
                // 2×2 has no side column; the line under the clock carries the weather.
                onNode(hasTextEqualTo(when (kind) {
                    WidgetSize.SQUARE -> "서울 맑음 3°"
                    WidgetSize.SMALL -> "3°" // 2x1 keeps room for the clock digits
                    else -> "☀ 3°"
                })).assertExists()
            }
        }
        render(WidgetSize.SQUARE_SIZE, { ClockContent(context, palette(), WidgetSize.SQUARE, WidgetState.SignedOut, TestGraph.NOW) }) {
            onNode(hasTextEqualTo("로그인하면 날씨를 보여 드려요")).assertExists()
        }
    }

    private fun marketRows(count: Int = 6) = listOf(
        MarketRow(WatchItem("005930", "삼성전자", "stock"), MarketQuote("005930", 71200.0, 1.71, "2026-12-01", TestGraph.NOW)),
        MarketRow(WatchItem("KOSPI", "코스피", "index"), MarketQuote("KOSPI", 2512.34, -0.52, "2026-12-01", TestGraph.NOW)),
        MarketRow(WatchItem("KOSDAQ", "코스닥", "index"), MarketQuote("KOSDAQ", 700.0, 0.0, "2026-12-01", TestGraph.NOW)),
    ) + (4..6).map { MarketRow(WatchItem("00000$it", "종목$it", "stock"), MarketQuote("00000$it", 1000.0 * it, 0.1, "2026-12-01", TestGraph.NOW)) }
        .take((count - 3).coerceAtLeast(0))

    private fun market(rows: List<MarketRow> = marketRows(), stale: Boolean = false, failed: Boolean = false, open: Boolean = true, offline: Boolean = false) =
        WidgetState.Ready(MarketView(rows, rows.mapNotNull { it.quote?.quotedAt }.minOrNull(), stale, failed, open, offline), offline, TestGraph.NOW)

    @Test fun marketSizes() {
        render(WidgetSize.SMALL_SIZE, { MarketContent(context, palette(), WidgetSize.SMALL, market(), TestGraph.NOW) }) {
            onNode(hasTextEqualTo("삼성전자")).assertExists()
            onNode(hasTextEqualTo("71,200")).assertExists()
            onNode(hasTextEqualTo("▲1.71%")).assertExists()
            onAllNodes(hasTextEqualTo("코스피")).assertCountEquals(0)
        }
        render(WidgetSize.SQUARE_SIZE, { MarketContent(context, palette(), WidgetSize.SQUARE, market(), TestGraph.NOW) }) {
            onNode(hasTextEqualTo("코스닥")).assertExists()
            onNode(hasTextEqualTo("▼0.52%")).assertExists()
            onAllNodes(hasTextEqualTo("종목4")).assertCountEquals(0)
            onNode(hasText("기준")).assertExists()
        }
        render(WidgetSize.WIDE_SIZE, { MarketContent(context, palette(), WidgetSize.WIDE, market(), TestGraph.NOW) }) {
            onNode(hasTextEqualTo("관심 종목")).assertExists()
            onNode(hasTextEqualTo("종목5")).assertExists()
            onAllNodes(hasTextEqualTo("종목6")).assertCountEquals(0)
            onNode(hasTextEqualTo("2,512.34")).assertExists()
        }
        render(WidgetSize.LARGE_SIZE, { MarketContent(context, palette(), WidgetSize.LARGE, market(), TestGraph.NOW) }) {
            onNode(hasTextEqualTo("종목6")).assertExists()
            onNode(hasTextEqualTo("71,200원")).assertExists()
            onNode(hasTextEqualTo("005930 · 12/1 종가")).assertExists()
            onNode(hasContentDescriptionEqualTo("삼성전자 71,200원, 1.71% 상승. 그뚠앱 열기")).assertExists()
            onNode(hasContentDescriptionEqualTo("코스피 2,512.34포인트, 0.52% 하락. 그뚠앱 열기")).assertExists()
            onNode(hasContentDescriptionEqualTo("그뚠앱을 열어 시세 새로 받기")).assertExists()
            onNode(hasText("기준")).assertExists()
        }
    }

    @Test fun marketStatesAtEverySize() {
        val noQuotes = marketRows(3).map { it.copy(quote = null) }
        val states: List<Pair<WidgetState<MarketView>, String>> = listOf(
            WidgetState.SignedOut to "로그인이 필요해요",
            WidgetState.Loading to "불러오는 중",
            WidgetState.Failed("불러오지 못했어요") to "불러오지 못했어요",
            market(noQuotes) to "아직 시세가 없어요",
            market(noQuotes, failed = true) to "시세를 받지 못했어요",
            market(emptyList()) to "표시할 종목이 없어요",
        )
        for ((kind, size) in sizes) for ((state, text) in states) {
            render(size, { MarketContent(context, palette(), kind, state, TestGraph.NOW) }) {
                onNode(hasText(text)).assertExists()
            }
        }
        for ((kind, size) in sizes - WidgetSize.SMALL) {
            render(size, { MarketContent(context, palette(), kind, market(stale = true, open = false), TestGraph.NOW) }) {
                onNode(hasText("오래된 시세")).assertExists()
                onNode(hasText("장 마감")).assertExists()
            }
            render(size, { MarketContent(context, palette(), kind, market(failed = true), TestGraph.NOW) }) {
                onNode(hasText(if (kind == WidgetSize.LARGE) "새 시세를 받지 못했어요" else "새 시세 실패")).assertExists()
                onAllNodes(hasText("장 마감")).assertCountEquals(0)
            }
        }
        // Review 5: kept quotes with an offline list read and a failed refresh still say so.
        for ((kind, size) in sizes - WidgetSize.SMALL) {
            render(size, { MarketContent(context, palette(), kind, market(offline = true, failed = true), TestGraph.NOW) }) {
                onNode(hasText("오프라인")).assertExists()
                onNode(hasTextEqualTo("코스피")).assertExists()
            }
        }
        // Two flags on 4×2: the second one and the time are compact so 장 마감 still fits.
        render(WidgetSize.WIDE_SIZE, { MarketContent(context, palette(), WidgetSize.WIDE, market(failed = true, stale = true, open = false), TestGraph.NOW) }) {
            onNode(hasTextEqualTo("새 시세 실패")).assertExists()
            onNode(hasText("오래됨 · ")).assertExists()
            onNode(hasText("장 마감")).assertExists()
            onAllNodes(hasText("기준")).assertCountEquals(0)
        }
        // 2×1 keeps the quote; its description carries the time and the market state.
        render(WidgetSize.SMALL_SIZE, { MarketContent(context, palette(), WidgetSize.SMALL, market(stale = true, open = false), TestGraph.NOW) }) {
            onNode(hasTextEqualTo("71,200")).assertExists()
        }
    }

    /** Q13: on a weekday KRX closure (추석) every size shows 휴장 and none 장 마감; every size reads 오늘은 증시 휴장일. */
    @Test fun marketHolidayAtEverySize() {
        val holiday = java.time.OffsetDateTime.parse("2026-09-25T11:00:00+09:00").toInstant().toEpochMilli()
        val rows = marketRows()
        val snapshot = MarketSnapshot(rows.map { it.item }, rows.mapNotNull { it.quote?.copy(quotedAt = holiday - 3_600_000L) }, failed = false)
        for ((kind, size) in sizes) {
            val view = MarketLogic.view(snapshot, emptyList(), 0, holiday)
            val status = com.propig.app.widget.ui.MarketText.status(context, view, holiday)
            // The rows each layout puts in its description: 2×1 the first quote, 2×2 three, 4×2 five.
            val shown = view.rows.take(when (kind) { WidgetSize.SMALL -> 1; WidgetSize.SQUARE -> 3; else -> 5 })
            val description = com.propig.app.widget.ui.MarketText.describe(shown, status) + ". 그뚠앱 열기"
            render(size, { MarketContent(context, palette(), kind, WidgetState.Ready(view, false, holiday), holiday) }) {
                onAllNodes(hasText("장 마감")).assertCountEquals(0)
                onNode(hasText("휴장")).assertExists()
                // 2×1 shows 휴장 in the change's place; the others on the status line.
                if (kind == WidgetSize.SMALL) {
                    onNode(hasTextEqualTo("휴장")).assertExists()
                    onAllNodes(hasTextEqualTo("▲1.71%")).assertCountEquals(0)
                }
                // 4×4 has no whole-widget description: its status line carries the spoken form.
                if (kind == WidgetSize.LARGE) onNode(hasContentDescriptionEqualTo(status.spoken)).assertExists()
                else onNode(hasContentDescriptionEqualTo(description)).assertExists()
            }
            assertEquals(true, (if (kind == WidgetSize.LARGE) status.spoken else description).contains("오늘은 증시 휴장일"))
        }
    }

    /** 2×2 clock: the date line uses the short weekday in 12- and 24-hour formats (a long English weekday was squeezed). */
    @Test fun clockDateFormatsForEveryHourFormat() {
        for ((size, formats) in mapOf(
            WidgetSize.SQUARE to (SQUARE_DATE_12H to SQUARE_DATE_24H),
            WidgetSize.WIDE to (LONG_DATE to LONG_DATE), WidgetSize.LARGE to (LONG_DATE to LONG_DATE),
        )) {
            val root = clockViews(context, palette(), 28f, size).apply(context, FrameLayout(context))
            val date = root.findViewById<TextClock>(R.id.widget_clock_date)
            assertEquals("12h $size", formats.first, date.format12Hour.toString())
            assertEquals("24h $size", formats.second, date.format24Hour.toString())
        }
        assertEquals("M/d E", SQUARE_DATE_24H)
    }

    @Test fun materialYouThemeRendersToo() {
        val dynamic = WidgetPalettes.of(context, WidgetConfig(theme = WidgetTheme.DEVICE, opacity = 60))
        render(WidgetSize.WIDE_SIZE, { TodoContent(context, dynamic, WidgetSize.WIDE, WidgetState.Ready(todos, false, 1), 1) }) {
            onNode(hasTextEqualTo("할 일 1")).assertExists()
        }
    }
}
