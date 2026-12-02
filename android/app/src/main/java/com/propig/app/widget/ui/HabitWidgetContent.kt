package com.propig.app.widget.ui

import android.content.Context
import androidx.compose.runtime.Composable
import androidx.glance.GlanceModifier
import androidx.glance.appwidget.lazy.LazyColumn
import androidx.glance.appwidget.lazy.items
import androidx.glance.layout.fillMaxWidth
import com.propig.app.R
import com.propig.app.widget.HabitRow
import com.propig.app.widget.WidgetGraph
import com.propig.app.widget.WidgetKind
import com.propig.app.widget.WidgetLogic
import com.propig.app.widget.WidgetRepository
import com.propig.app.widget.WidgetState
import com.propig.app.widget.WidgetStore

/** 오늘 습관. The receiver keeps the 1.1 component name `com.propig.app.HabitWidget` so placed widgets stay. */
class HabitGlanceWidget : GeuttunWidget(WidgetKind.HABIT) {
    @Composable
    override fun Content(context: Context, appWidgetId: Int, size: WidgetSize, revision: Long) {
        val config = WidgetStore(context).config(appWidgetId)
        HabitContent(context, WidgetPalettes.of(context, config), size, WidgetRepository.habitState(context, appWidgetId),
            WidgetLogic.today(WidgetGraph.clock()))
    }
}

@Composable
fun HabitContent(context: Context, palette: WidgetPalette, size: WidgetSize, state: WidgetState<List<HabitRow>>, today: String) {
    val open = WidgetActions.openApp(context)
    val retry = WidgetActions.refresh(setOf("habit"))
    val ready = state as? WidgetState.Ready<List<HabitRow>>
    val done = ready?.data?.count { it.checked } ?: 0
    val total = ready?.data?.size ?: 0
    WidgetFrame(palette, "오늘 습관 위젯") {
        if (size == WidgetSize.SMALL) {
            if (ready != null) BigCount(palette, "$done/$total", "오늘 습관", open)
            else StateScreen(palette, state, compact = true, open = open, retry = retry)
            return@WidgetFrame
        }
        val buttons = if (size.hasActions && ready != null) listOf(HeaderButton(R.drawable.ic_widget_refresh, "새로고침", retry)) else emptyList()
        val title = if (size == WidgetSize.SQUARE) "습관" else "오늘 습관"
        WidgetHeader(palette, if (ready != null) "$title $done/$total" else title, open, buttons)
        if (StateScreen(palette, state, compact = false, open = open, retry = retry)) return@WidgetFrame
        val rows = ready!!.data.take(size.listLimit)
        if (rows.isEmpty()) {
            EmptyMessage(palette, "체크형 습관이 없어요. 앱에서 추가하세요")
        } else {
            LazyColumn(modifier = GlanceModifier.fillMaxWidth().defaultWeight()) {
                items(rows, itemId = { it.id.hashCode().toLong() }) { row ->
                    CheckRow(palette, row.name, null, row.checked, row.pending, WidgetActions.toggleHabit(row.id, today, !row.checked))
                }
            }
        }
        StatusLine(palette, ready.offline, ready.updatedAt, ready.notice)
    }
}
