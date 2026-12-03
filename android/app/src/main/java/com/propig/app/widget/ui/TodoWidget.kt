package com.propig.app.widget.ui

import android.content.Context
import androidx.compose.runtime.Composable
import androidx.glance.GlanceModifier
import androidx.glance.appwidget.lazy.LazyColumn
import androidx.glance.appwidget.lazy.items
import androidx.glance.layout.fillMaxWidth
import com.propig.app.R
import com.propig.app.widget.QuickInputActivity
import com.propig.app.widget.TODO_ANYTIME
import com.propig.app.widget.TodoRow
import com.propig.app.widget.WidgetKind
import com.propig.app.widget.WidgetRepository
import com.propig.app.widget.WidgetState
import com.propig.app.widget.WidgetStore

class TodoWidget : GeuttunWidget(WidgetKind.TODO) {
    @Composable
    override fun Content(context: Context, appWidgetId: Int, size: WidgetSize, revision: Long) {
        val config = WidgetStore(context).config(appWidgetId)
        TodoContent(context, WidgetPalettes.of(context, config), size, WidgetRepository.todoState(context), appWidgetId)
    }
}

class TodoWidgetReceiver : GeuttunWidgetReceiver() {
    override val glanceAppWidget = TodoWidget()
}

@Composable
fun TodoContent(context: Context, palette: WidgetPalette, size: WidgetSize, state: WidgetState<List<TodoRow>>, appWidgetId: Int) {
    val open = WidgetActions.openApp(context)
    val retry = WidgetActions.refresh(setOf("todo"))
    val ready = state as? WidgetState.Ready<List<TodoRow>>
    val remaining = ready?.data?.count { !it.done } ?: 0
    WidgetFrame(palette, "오늘 할 일 위젯") {
        if (size == WidgetSize.SMALL) {
            if (ready != null) BigCount(palette, "$remaining", "남은 할 일", open,
                WidgetStatus.of(context, ready.offline, ready.updatedAt, ready.notice, ready.data.any { it.pending }))
            else StateScreen(palette, state, compact = true, open = open, retry = retry)
            return@WidgetFrame
        }
        val buttons = if (size.hasActions && ready != null) listOf(
            HeaderButton(R.drawable.ic_widget_add, "할 일 추가", WidgetActions.quickInput(context, QuickInputActivity.MODE_TODO, appWidgetId)),
            HeaderButton(R.drawable.ic_widget_refresh, "새로고침", retry),
        ) else emptyList()
        val title = if (size == WidgetSize.SQUARE) "할 일" else "오늘 할 일"
        WidgetHeader(palette, if (ready != null) "$title · $remaining" else title, open, buttons)
        if (StateScreen(palette, state, compact = false, open = open, retry = retry)) return@WidgetFrame
        val rows = ready!!.data.take(size.listLimit)
        if (rows.isEmpty()) {
            EmptyMessage(palette, if (size.hasActions) "오늘 할 일이 없어요. + 로 추가하세요" else "오늘 할 일이 없어요")
        } else {
            LazyColumn(modifier = GlanceModifier.fillMaxWidth().defaultWeight()) {
                items(rows, itemId = { (it.taskId + it.dateKey).hashCode().toLong() }) { row ->
                    CheckRow(palette, row.title, todoDetail(row), row.done, row.pending, WidgetActions.toggleTodo(row.taskId, row.dateKey, !row.done))
                }
            }
        }
        StatusLine(palette, ready.offline, ready.updatedAt, ready.notice)
    }
}

private fun todoDetail(row: TodoRow): String? = when {
    row.dateKey == TODO_ANYTIME -> "언제든"
    row.time.isNotEmpty() -> row.time
    else -> null
}
