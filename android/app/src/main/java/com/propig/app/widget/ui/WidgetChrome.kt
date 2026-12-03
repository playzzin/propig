package com.propig.app.widget.ui

import android.content.Context
import android.text.format.DateFormat
import androidx.compose.runtime.Composable
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.glance.ColorFilter
import androidx.glance.GlanceModifier
import androidx.glance.Image
import androidx.glance.ImageProvider
import androidx.glance.LocalContext
import androidx.glance.action.Action
import androidx.glance.action.clickable
import androidx.glance.appwidget.CircularProgressIndicator
import androidx.glance.appwidget.cornerRadius
import androidx.glance.background
import androidx.glance.layout.Alignment
import androidx.glance.layout.Box
import androidx.glance.layout.Column
import androidx.glance.layout.ColumnScope
import androidx.glance.layout.Row
import androidx.glance.layout.Spacer
import androidx.glance.layout.fillMaxSize
import androidx.glance.layout.fillMaxWidth
import androidx.glance.layout.height
import androidx.glance.layout.padding
import androidx.glance.layout.size
import androidx.glance.layout.width
import androidx.glance.semantics.contentDescription
import androidx.glance.semantics.semantics
import androidx.glance.text.FontWeight
import androidx.glance.text.Text
import androidx.glance.text.TextStyle
import com.propig.app.R
import com.propig.app.widget.WidgetState
import java.util.Date

/** Minimum touch target for every tappable element (Android accessibility guideline). */
val TOUCH = 48.dp

data class HeaderButton(val icon: Int, val description: String, val action: Action)

@Composable
fun WidgetFrame(palette: WidgetPalette, description: String, content: @Composable ColumnScope.() -> Unit) {
    Column(
        modifier = GlanceModifier.fillMaxSize().background(palette.background).cornerRadius(16.dp)
            .padding(horizontal = 8.dp, vertical = 4.dp).semantics { contentDescription = description },
        content = content,
    )
}

@Composable
fun WidgetHeader(palette: WidgetPalette, title: String, open: Action, buttons: List<HeaderButton> = emptyList()) {
    Row(modifier = GlanceModifier.fillMaxWidth().height(TOUCH), verticalAlignment = Alignment.CenterVertically) {
        Box(
            modifier = GlanceModifier.defaultWeight().height(TOUCH).clickable(open)
                .semantics { contentDescription = "$title, 그뚠앱 열기" },
            contentAlignment = Alignment.CenterStart,
        ) {
            Text(title, maxLines = 1, style = TextStyle(color = palette.text, fontSize = 15.sp, fontWeight = FontWeight.Bold),
                modifier = GlanceModifier.padding(start = 4.dp))
        }
        for (button in buttons) IconButton(palette, button)
    }
}

@Composable
fun IconButton(palette: WidgetPalette, button: HeaderButton, filled: Boolean = false) {
    Box(
        modifier = GlanceModifier.size(TOUCH).clickable(button.action).semantics { contentDescription = button.description },
        contentAlignment = Alignment.Center,
    ) {
        Box(
            modifier = GlanceModifier.size(32.dp).cornerRadius(16.dp).background(if (filled) palette.accent else palette.accentSoft),
            contentAlignment = Alignment.Center,
        ) {
            Image(ImageProvider(button.icon), contentDescription = null, modifier = GlanceModifier.size(20.dp),
                colorFilter = ColorFilter.tint(if (filled) palette.onAccent else palette.accent))
        }
    }
}

/** A to-do or habit row: the whole 48dp row toggles. */
@Composable
fun CheckRow(palette: WidgetPalette, label: String, detail: String?, checked: Boolean, pending: Boolean, action: Action) {
    val state = (if (checked) "완료" else "미완료") + if (pending) ", 저장 대기" else ""
    Row(
        modifier = GlanceModifier.fillMaxWidth().height(TOUCH).clickable(action)
            .semantics { contentDescription = "$label, $state. 누르면 ${if (checked) "완료 취소" else "완료"}" },
        verticalAlignment = Alignment.CenterVertically,
    ) {
        // The whole 48dp-high row is the touch target, so the box column can stay narrow on 2×2.
        Box(modifier = GlanceModifier.width(40.dp).height(TOUCH), contentAlignment = Alignment.Center) {
            Image(
                ImageProvider(if (checked) R.drawable.ic_widget_checked else R.drawable.ic_widget_unchecked),
                contentDescription = null, modifier = GlanceModifier.size(24.dp),
                colorFilter = ColorFilter.tint(if (checked) palette.accent else palette.border),
            )
        }
        Column(modifier = GlanceModifier.defaultWeight()) {
            Text(label, maxLines = 1, style = TextStyle(color = if (checked) palette.textSecondary else palette.text, fontSize = 14.sp))
            if (detail != null || pending) Row(verticalAlignment = Alignment.CenterVertically) {
                if (detail != null) Text(detail + if (pending) " · " else "", maxLines = 1, style = TextStyle(color = palette.textSecondary, fontSize = 11.sp))
                // 반영 중(저장 대기)은 상태 색과 아이콘으로 표시한다 (docs/geuttun-design-rules.md).
                if (pending) StatusMark(palette, WidgetStatus(WidgetStatus.Kind.PENDING, "저장 대기", "저장 대기"), compact = true)
            }
        }
    }
}

/**
 * One widget status in the 그뚠 common rules (docs/geuttun-design-rules.md): 오류 for a notice such as 저장하지 못했어요,
 * 확인 필요 when offline, 반영 중 while a change waits to be saved. Each is drawn with its icon, its words and its colour.
 * [short] is the 2×1 wording.
 */
data class WidgetStatus(val kind: Kind, val text: String, val short: String) {
    enum class Kind { ERROR, ATTENTION, PENDING }

    companion object {
        fun of(context: Context, offline: Boolean, updatedAt: Long, notice: String?, pending: Boolean = false): WidgetStatus? = when {
            notice != null -> WidgetStatus(Kind.ERROR, notice, "실패")
            offline -> WidgetStatus(Kind.ATTENTION, "오프라인 · ${clock(context, updatedAt)} 기준", "오프라인")
            pending -> WidgetStatus(Kind.PENDING, "저장 대기", "저장 대기")
            else -> null
        }
    }
}

/** Icon and words of one status, in its status colour. Call inside a Row. */
@Composable
fun StatusMark(palette: WidgetPalette, status: WidgetStatus, compact: Boolean = false) {
    val (color, icon) = when (status.kind) {
        WidgetStatus.Kind.ERROR -> palette.danger to R.drawable.ic_widget_status_error
        WidgetStatus.Kind.ATTENTION -> palette.warning to R.drawable.ic_widget_status_attention
        WidgetStatus.Kind.PENDING -> palette.pending to R.drawable.ic_widget_refresh
    }
    Image(ImageProvider(icon), contentDescription = null, modifier = GlanceModifier.size(12.dp), colorFilter = ColorFilter.tint(color))
    Spacer(GlanceModifier.width(3.dp))
    Text(if (compact) status.short else status.text, maxLines = 1,
        style = TextStyle(color = color, fontSize = 11.sp, fontWeight = FontWeight.Medium))
}

/** Small line under the content: offline with the last update time, a pending save, or a notice such as 저장하지 못했어요. */
@Composable
fun StatusLine(palette: WidgetPalette, offline: Boolean, updatedAt: Long, notice: String?, pending: Boolean = false, compact: Boolean = false) {
    val status = WidgetStatus.of(LocalContext.current, offline, updatedAt, notice, pending) ?: return
    Row(modifier = GlanceModifier.fillMaxWidth().padding(horizontal = 4.dp, vertical = if (compact) 0.dp else 2.dp)
        .semantics { contentDescription = status.text }, verticalAlignment = Alignment.CenterVertically) {
        StatusMark(palette, status, compact)
    }
}

/**
 * Draws the four non-data screens (로그인 필요, 불러오는 중, 오류) and returns true, or returns false for [WidgetState.Ready].
 */
@Composable
fun StateScreen(palette: WidgetPalette, state: WidgetState<*>, compact: Boolean, open: Action, retry: Action): Boolean {
    when (state) {
        is WidgetState.Ready<*> -> return false
        WidgetState.SignedOut -> Message(palette, "로그인이 필요해요", if (compact) null else "그뚠앱을 열어 로그인하세요", open, "그뚠앱 열기")
        WidgetState.Loading -> Box(modifier = GlanceModifier.fillMaxSize().semantics { contentDescription = "불러오는 중" }, contentAlignment = Alignment.Center) {
            Row(verticalAlignment = Alignment.CenterVertically) {
                CircularProgressIndicator(modifier = GlanceModifier.size(20.dp), color = palette.accent)
                Spacer(GlanceModifier.width(8.dp))
                Text("불러오는 중", style = TextStyle(color = palette.textSecondary, fontSize = 13.sp))
            }
        }
        is WidgetState.Failed -> Message(palette, state.message, if (compact) null else "눌러서 다시 시도", retry, "다시 시도", failed = true)
    }
    return true
}

@Composable
fun Message(palette: WidgetPalette, title: String, detail: String?, action: Action, actionLabel: String, failed: Boolean = false) {
    Column(
        modifier = GlanceModifier.fillMaxSize().clickable(action).semantics { contentDescription = "$title. $actionLabel" },
        verticalAlignment = Alignment.CenterVertically, horizontalAlignment = Alignment.CenterHorizontally,
    ) {
        // 오류 (docs/geuttun-design-rules.md): a failed read carries the × icon in statusError; the words stay in the
        // body text colour so they keep their contrast.
        Row(verticalAlignment = Alignment.CenterVertically) {
            if (failed) {
                Image(ImageProvider(R.drawable.ic_widget_status_error), contentDescription = null, modifier = GlanceModifier.size(16.dp),
                    colorFilter = ColorFilter.tint(palette.danger))
                Spacer(GlanceModifier.width(4.dp))
            }
            Text(title, maxLines = 2, style = TextStyle(color = palette.text, fontSize = 14.sp, fontWeight = FontWeight.Medium))
        }
        if (detail != null) {
            Spacer(GlanceModifier.height(4.dp))
            Text(detail, maxLines = 2, style = TextStyle(color = palette.textSecondary, fontSize = 12.sp))
        }
    }
}

@Composable
fun ColumnScope.EmptyMessage(palette: WidgetPalette, text: String) {
    Box(modifier = GlanceModifier.fillMaxWidth().defaultWeight(), contentAlignment = Alignment.Center) {
        Text(text, maxLines = 2, style = TextStyle(color = palette.textSecondary, fontSize = 13.sp))
    }
}

/** Big number for the 2×1 layout. */
@Composable
fun BigCount(palette: WidgetPalette, value: String, label: String, open: Action, status: WidgetStatus? = null) {
    // 2×1 with a status: the count shrinks one step so the status line (icon + short words) fits under it.
    Column(modifier = GlanceModifier.fillMaxSize().clickable(open)
        .semantics { contentDescription = listOfNotNull("$label $value", status?.text).joinToString(", ") },
        verticalAlignment = Alignment.CenterVertically) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            Text(value, maxLines = 1, style = TextStyle(color = palette.accent, fontSize = if (status == null) 22.sp else 18.sp, fontWeight = FontWeight.Bold),
                modifier = GlanceModifier.padding(start = 4.dp, end = 8.dp))
            Text(label, maxLines = 1, style = TextStyle(color = palette.text, fontSize = 13.sp, fontWeight = FontWeight.Medium))
        }
        if (status != null) Row(modifier = GlanceModifier.padding(start = 4.dp), verticalAlignment = Alignment.CenterVertically) {
            StatusMark(palette, status, compact = true)
        }
    }
}

fun clock(context: Context, time: Long): String =
    if (time <= 0) "—" else DateFormat.getTimeFormat(context).format(Date(time))
