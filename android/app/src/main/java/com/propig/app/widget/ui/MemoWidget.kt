package com.propig.app.widget.ui

import android.content.Context
import androidx.compose.runtime.Composable
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.glance.GlanceModifier
import androidx.glance.action.clickable
import androidx.glance.appwidget.lazy.LazyColumn
import androidx.glance.appwidget.lazy.itemsIndexed
import androidx.glance.layout.fillMaxWidth
import androidx.glance.layout.padding
import androidx.glance.semantics.contentDescription
import androidx.glance.semantics.semantics
import androidx.glance.text.FontWeight
import androidx.glance.text.Text
import androidx.glance.text.TextStyle
import com.propig.app.R
import com.propig.app.widget.MemoView
import com.propig.app.widget.QuickInputActivity
import com.propig.app.widget.WidgetKind
import com.propig.app.widget.WidgetRepository
import com.propig.app.widget.WidgetState
import com.propig.app.widget.WidgetStore

class MemoWidget : GeuttunWidget(WidgetKind.MEMO) {
    @Composable
    override fun Content(context: Context, appWidgetId: Int, size: WidgetSize, revision: Long) {
        val config = WidgetStore(context).config(appWidgetId)
        MemoContent(context, WidgetPalettes.of(context, config), size, WidgetRepository.memoState(context, appWidgetId), appWidgetId)
    }
}

class MemoWidgetReceiver : GeuttunWidgetReceiver() {
    override val glanceAppWidget = MemoWidget()
}

@Composable
fun MemoContent(context: Context, palette: WidgetPalette, size: WidgetSize, state: WidgetState<MemoView>, appWidgetId: Int) {
    val open = WidgetActions.openApp(context)
    val retry = WidgetActions.refresh(setOf("memo"))
    val ready = state as? WidgetState.Ready<MemoView>
    val note = ready?.data?.note
    WidgetFrame(palette, "고정 메모 위젯") {
        if (size == WidgetSize.SMALL) {
            when {
                ready == null -> StateScreen(palette, state, compact = true, open = open, retry = retry)
                note == null -> Message(palette, "메모가 없어요", null, open, "그뚠앱 열기")
                else -> {
                    // 2×1 keeps a one-line status (icon + short words) under the title when there is one.
                    val status = WidgetStatus.of(context, ready.offline, ready.updatedAt, ready.notice, ready.data.pending)
                    // With a status the title loses its weight and vertical padding so both lines fit in 2×1 unclipped.
                    Text(note.title, maxLines = if (status == null) 2 else 1,
                        modifier = (if (status == null) GlanceModifier.fillMaxWidth().defaultWeight().padding(4.dp)
                            else GlanceModifier.fillMaxWidth().padding(horizontal = 4.dp)).clickable(open)
                            .semantics { contentDescription = listOfNotNull("고정 메모: ${note.title}", status?.text).joinToString(", ") },
                        style = TextStyle(color = palette.text, fontSize = 14.sp, fontWeight = FontWeight.Medium))
                    StatusLine(palette, ready.offline, ready.updatedAt, ready.notice, ready.data.pending, compact = true)
                }
            }
            return@WidgetFrame
        }
        val canAppend = size.hasActions && note != null && !note.checklist
        val buttons = if (canAppend) listOf(
            HeaderButton(R.drawable.ic_widget_add, "메모에 한 줄 추가",
                WidgetActions.quickInput(context, QuickInputActivity.MODE_MEMO, appWidgetId, note!!.id)),
        ) else emptyList()
        WidgetHeader(palette, note?.title?.ifEmpty { null } ?: "고정 메모", open, buttons)
        if (StateScreen(palette, state, compact = false, open = open, retry = retry)) return@WidgetFrame
        if (note == null) {
            EmptyMessage(palette, "고정 메모가 없어요. 앱에서 메모를 고정하세요")
        } else {
            val limit = when (size) {
                WidgetSize.SQUARE -> 3
                WidgetSize.WIDE -> 5
                else -> 40
            }
            val lines = note.lines.drop(1).take(limit)
            LazyColumn(modifier = GlanceModifier.fillMaxWidth().defaultWeight()) {
                itemsIndexed(lines) { _, line ->
                    Text(line, maxLines = if (size == WidgetSize.LARGE) 3 else 1,
                        modifier = GlanceModifier.fillMaxWidth().padding(horizontal = 4.dp, vertical = 3.dp).clickable(open),
                        style = TextStyle(color = palette.text, fontSize = 13.sp))
                }
                if (note.checklist && size.hasActions) item {
                    Text("체크리스트는 앱에서 편집해 주세요", modifier = GlanceModifier.padding(4.dp),
                        style = TextStyle(color = palette.textSecondary, fontSize = 11.sp))
                }
            }
        }
        StatusLine(palette, ready!!.offline, ready.updatedAt, ready.notice, ready.data.pending)
    }
}
