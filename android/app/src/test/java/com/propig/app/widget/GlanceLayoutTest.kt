package com.propig.app.widget

import android.content.Context
import androidx.compose.ui.unit.DpSize
import androidx.glance.appwidget.testing.unit.runGlanceAppWidgetUnitTest
import androidx.glance.testing.unit.hasContentDescriptionEqualTo
import androidx.glance.testing.unit.hasText
import androidx.glance.testing.unit.hasTextEqualTo
import com.propig.app.widget.ui.ClockContent
import com.propig.app.widget.ui.HabitContent
import com.propig.app.widget.ui.MemoContent
import com.propig.app.widget.ui.SummaryContent
import com.propig.app.widget.ui.TodoContent
import com.propig.app.widget.ui.WidgetPalettes
import com.propig.app.widget.ui.WidgetSize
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
    }

    @Test fun habitSizesAndPending() {
        val rows = (1..6).map { HabitRow("h$it", "습관 $it", checked = it == 1, pending = it == 1) }
        val ready = WidgetState.Ready(rows, false, TestGraph.NOW)
        render(WidgetSize.SMALL_SIZE, { HabitContent(context, palette(), WidgetSize.SMALL, ready, today) }) {
            onNode(hasTextEqualTo("1/6")).assertExists()
        }
        render(WidgetSize.SQUARE_SIZE, { HabitContent(context, palette(), WidgetSize.SQUARE, ready, today) }) {
            onNode(hasTextEqualTo("습관 3")).assertExists()
            onAllNodes(hasTextEqualTo("습관 4")).assertCountEquals(0)
            onNode(hasTextEqualTo("저장 대기")).assertExists()
        }
        render(WidgetSize.LARGE_SIZE, { HabitContent(context, palette(), WidgetSize.LARGE, ready, today) }) {
            onNode(hasTextEqualTo("습관 6")).assertExists()
            onNode(hasContentDescriptionEqualTo("새로고침")).assertExists()
        }
        render(WidgetSize.SQUARE_SIZE, { HabitContent(context, palette(), WidgetSize.SQUARE, WidgetState.Ready(emptyList(), false, 1), today) }) {
            onNode(hasText("체크형 습관이 없어요")).assertExists()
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
    }

    @Test fun summarySizes() {
        val view = SummaryView(SummaryCounts(1, 3, 2, 4), listOf(TodoRow("t1", "남은 할 일 하나", "", today, false)), emptyList())
        val ready = WidgetState.Ready(view, false, TestGraph.NOW)
        render(WidgetSize.SMALL_SIZE, { SummaryContent(context, palette(), WidgetSize.SMALL, ready, today) }) {
            onNode(hasTextEqualTo("1/3")).assertExists()
            onNode(hasTextEqualTo("2/4")).assertExists()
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

    @Test fun materialYouThemeRendersToo() {
        val dynamic = WidgetPalettes.of(context, WidgetConfig(theme = WidgetTheme.DEVICE, opacity = 60))
        render(WidgetSize.WIDE_SIZE, { TodoContent(context, dynamic, WidgetSize.WIDE, WidgetState.Ready(todos, false, 1), 1) }) {
            onNode(hasTextEqualTo("할 일 1")).assertExists()
        }
    }
}
