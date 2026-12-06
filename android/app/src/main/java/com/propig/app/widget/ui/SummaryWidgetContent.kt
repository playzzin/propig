package com.propig.app.widget.ui

import android.content.Context
import androidx.compose.runtime.Composable
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.glance.GlanceModifier
import androidx.glance.action.Action
import androidx.glance.action.clickable
import androidx.compose.ui.unit.Dp
import androidx.glance.LocalSize
import androidx.glance.appwidget.cornerRadius
import androidx.glance.background
import androidx.glance.layout.Box
import androidx.glance.layout.size
import androidx.glance.appwidget.lazy.LazyColumn
import androidx.glance.appwidget.lazy.items
import androidx.glance.layout.Alignment
import androidx.glance.layout.Column
import androidx.glance.layout.Row
import androidx.glance.layout.Spacer
import androidx.glance.layout.fillMaxSize
import androidx.glance.layout.fillMaxWidth
import androidx.glance.layout.height
import androidx.glance.layout.padding
import androidx.glance.layout.width
import androidx.glance.semantics.contentDescription
import androidx.glance.semantics.semantics
import androidx.glance.text.FontWeight
import androidx.glance.text.Text
import androidx.glance.text.TextStyle
import com.propig.app.R
import com.propig.app.widget.AndroidWidgetContract
import com.propig.app.widget.SummaryView
import com.propig.app.widget.WidgetGraph
import com.propig.app.widget.WidgetKind
import com.propig.app.widget.WidgetLogic
import com.propig.app.widget.WidgetRepository
import com.propig.app.widget.WidgetState
import com.propig.app.widget.WidgetStore

/** 오늘 요약. The receiver keeps the 1.1 component name `com.propig.app.TodayWidget`. */
class SummaryGlanceWidget : GeuttunWidget(WidgetKind.SUMMARY) {
    @Composable
    override fun Content(context: Context, appWidgetId: Int, size: WidgetSize, revision: Long) {
        val config = WidgetStore(context).config(appWidgetId)
        SummaryContent(context, WidgetPalettes.of(context, config), size, WidgetRepository.summaryState(context),
            WidgetLogic.today(WidgetGraph.clock()), config.sections(WidgetKind.SUMMARY))
    }
}

@Composable
fun SummaryContent(
    context: Context, palette: WidgetPalette, size: WidgetSize, state: WidgetState<SummaryView>, today: String,
    sections: List<String> = AndroidWidgetContract.items(WidgetKind.SUMMARY),
) {
    // Sections chosen on the web control tower (`items`): to-dos, habits, or neither.
    val showTodo = "todo" in sections
    val showHabit = "habit" in sections
    val open = WidgetActions.openApp(context)
    val retry = WidgetActions.refresh(setOf("todo", "habit"))
    val ready = state as? WidgetState.Ready<SummaryView>
    val counts = ready?.data?.counts
    WidgetFrame(palette, "오늘 요약 위젯") {
        if (size == WidgetSize.SMALL) {
            if (counts != null) {
                val spoken = listOfNotNull(
                    "오늘 할 일 ${counts.todoDone}/${counts.todoTotal}".takeIf { showTodo },
                    "습관 ${counts.habitDone}/${counts.habitTotal}".takeIf { showHabit },
                ).joinToString(", ").ifEmpty { "표시할 항목 없음" }
                val status = WidgetStatus.of(context, ready!!.offline, ready.updatedAt, ready.notice)
                if (status != null) {
                    // 2×1 with a status: the status line (icon + short words) takes the labels' row. The counts keep
                    // the normal 2×1 order (할 일, 습관) and the description still names each one.
                    Column(modifier = GlanceModifier.fillMaxSize().clickable(open)
                        .semantics { contentDescription = "오늘 요약 $spoken, ${status.text}" },
                        verticalAlignment = Alignment.CenterVertically) {
                        Row(modifier = GlanceModifier.padding(horizontal = 4.dp), verticalAlignment = Alignment.CenterVertically) {
                            val values = listOfNotNull(
                                "${counts.todoDone}/${counts.todoTotal}".takeIf { showTodo },
                                "${counts.habitDone}/${counts.habitTotal}".takeIf { showHabit },
                            )
                            values.forEachIndexed { index, value ->
                                if (index > 0) Spacer(GlanceModifier.width(12.dp))
                                Text(value, maxLines = 1, style = TextStyle(color = palette.accent, fontSize = 16.sp, fontWeight = FontWeight.Bold))
                            }
                            if (values.isEmpty()) Text("표시할 항목 없음", maxLines = 1, style = TextStyle(color = palette.textSecondary, fontSize = 12.sp))
                        }
                        StatusLine(palette, ready.offline, ready.updatedAt, ready.notice, compact = true)
                    }
                } else Row(modifier = GlanceModifier.fillMaxSize().clickable(open)
                    .semantics { contentDescription = "오늘 요약 $spoken" },
                    verticalAlignment = Alignment.CenterVertically) {
                    if (showTodo) MiniStat(palette, "할 일", "${counts.todoDone}/${counts.todoTotal}")
                    if (showTodo && showHabit) Spacer(GlanceModifier.width(12.dp))
                    if (showHabit) MiniStat(palette, "습관", "${counts.habitDone}/${counts.habitTotal}")
                    if (!showTodo && !showHabit) Text("표시할 항목 없음", maxLines = 1, style = TextStyle(color = palette.textSecondary, fontSize = 12.sp))
                }
            } else StateScreen(palette, state, compact = true, open = open, retry = retry)
            return@WidgetFrame
        }
        val buttons = if (size.hasActions && ready != null) listOf(HeaderButton(R.drawable.ic_widget_refresh, "새로고침", retry)) else emptyList()
        WidgetHeader(palette, "오늘 요약", open, buttons)
        if (StateScreen(palette, state, compact = false, open = open, retry = retry)) return@WidgetFrame
        val view = ready!!.data
        // Frame padding 8dp each side, block padding 4dp each side.
        val full = LocalSize.current.width - 24.dp
        if (!showTodo && !showHabit) {
            EmptyMessage(palette, "표시할 항목이 없어요")
        } else if (size == WidgetSize.WIDE) {
            val both = showTodo && showHabit
            val bar = if (both) (full - 16.dp) / 2 else full
            Row(modifier = GlanceModifier.fillMaxWidth().defaultWeight()) {
                if (showTodo) StatBlock(palette, "할 일", view.counts.todoDone, view.counts.todoTotal, open, GlanceModifier.defaultWeight(), bar)
                if (both) Spacer(GlanceModifier.width(8.dp))
                if (showHabit) StatBlock(palette, "습관", view.counts.habitDone, view.counts.habitTotal, open, GlanceModifier.defaultWeight(), bar)
            }
        } else {
            if (showTodo) StatBlock(palette, "할 일", view.counts.todoDone, view.counts.todoTotal, open, GlanceModifier.fillMaxWidth(), full)
            if (showHabit) StatBlock(palette, "습관", view.counts.habitDone, view.counts.habitTotal, open, GlanceModifier.fillMaxWidth(), full)
            if (size == WidgetSize.LARGE) {
                val todoRows = if (showTodo) view.openTodos.take(4) else emptyList()
                val habitRows = if (showHabit) view.openHabits.take(4) else emptyList()
                val rows = todoRows.map { Triple("t" + it.taskId + it.dateKey, it.title, WidgetActions.toggleTodo(it.taskId, it.dateKey, true)) } +
                    habitRows.map { Triple("h" + it.id, it.name, WidgetActions.toggleHabit(it.id, today, true)) }
                if (rows.isEmpty()) {
                    EmptyMessage(palette, "오늘 남은 일이 없어요")
                } else {
                    Text("남은 일", modifier = GlanceModifier.padding(start = 4.dp, top = 4.dp),
                        style = TextStyle(color = palette.textSecondary, fontSize = 12.sp, fontWeight = FontWeight.Medium))
                    LazyColumn(modifier = GlanceModifier.fillMaxWidth().defaultWeight()) {
                        items(rows, itemId = { it.first.hashCode().toLong() }) { (_, label, action) ->
                            CheckRow(palette, label, null, checked = false, pending = false, action = action)
                        }
                    }
                }
            }
        }
        StatusLine(palette, ready.offline, ready.updatedAt, ready.notice)
    }
}

@Composable
private fun MiniStat(palette: WidgetPalette, label: String, value: String) {
    Column {
        Text(value, maxLines = 1, style = TextStyle(color = palette.accent, fontSize = 18.sp, fontWeight = FontWeight.Bold))
        Text(label, maxLines = 1, style = TextStyle(color = palette.textSecondary, fontSize = 11.sp))
    }
}

@Composable
private fun StatBlock(palette: WidgetPalette, label: String, done: Int, total: Int, open: Action, modifier: GlanceModifier, barWidth: Dp) {
    val progress = if (total == 0) 0f else done.toFloat() / total
    Column(modifier = modifier.padding(horizontal = 4.dp, vertical = 4.dp).clickable(open)
        .semantics { contentDescription = "$label $done/$total 완료" }) {
        Row(verticalAlignment = Alignment.CenterVertically, modifier = GlanceModifier.fillMaxWidth()) {
            Text(label, modifier = GlanceModifier.defaultWeight(), style = TextStyle(color = palette.text, fontSize = 13.sp, fontWeight = FontWeight.Medium))
            Text("$done / $total", style = TextStyle(color = palette.accent, fontSize = 15.sp, fontWeight = FontWeight.Bold))
        }
        Spacer(GlanceModifier.height(4.dp))
        // Drawn with boxes: Glance's progress bar ignores day/night colours before Android 12.
        Box(modifier = GlanceModifier.fillMaxWidth().height(6.dp).cornerRadius(3.dp).background(palette.accentSoft)) {
            val filled = barWidth * progress
            if (filled > 0.dp) Box(modifier = GlanceModifier.size(filled, 6.dp).cornerRadius(3.dp).background(palette.accent)) {}
        }
    }
}
