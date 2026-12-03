package com.propig.app.widget.ui

import android.content.Context
import androidx.compose.runtime.Composable
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.key
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.glance.GlanceId
import androidx.glance.GlanceModifier
import androidx.glance.LocalSize
import androidx.glance.action.clickable
import androidx.glance.appwidget.GlanceAppWidget
import androidx.glance.appwidget.GlanceAppWidgetManager
import androidx.glance.appwidget.SizeMode
import androidx.glance.appwidget.provideContent
import androidx.glance.layout.Alignment
import androidx.glance.layout.Column
import androidx.glance.layout.Spacer
import androidx.glance.layout.fillMaxSize
import androidx.glance.layout.height
import androidx.glance.layout.padding
import androidx.glance.semantics.contentDescription
import androidx.glance.semantics.semantics
import androidx.glance.text.FontWeight
import androidx.glance.text.Text
import androidx.glance.text.TextStyle
import com.propig.app.widget.RetiredWidgets
import com.propig.app.widget.WidgetStore
import com.propig.app.widget.WidgetUpdater

/**
 * 오늘 습관 is no longer offered (the habit tracker and 오늘 요약 cover it). Copies placed earlier stay bound to the
 * 1.1 provider `com.propig.app.HabitWidget` and draw this notice instead of data, so the home screen never shows
 * "위젯을 불러올 수 없음". A tap opens the app's habit tracker. Nothing is read, scheduled or reported for it.
 */
class RetiredHabitGlanceWidget : GlanceAppWidget() {
    override val sizeMode = SizeMode.Responsive(WidgetSize.SIZES)

    override suspend fun provideGlance(context: Context, id: GlanceId) {
        val appWidgetId = GlanceAppWidgetManager(context).getAppWidgetId(id)
        provideContent {
            // Same redraw signal as the data widgets, so a theme change reaches the notice too.
            key(WidgetUpdater.revisions.collectAsState().value) {
                RetiredHabitContent(context, WidgetPalettes.of(context, WidgetStore(context).config(appWidgetId)), WidgetSize.of(LocalSize.current))
            }
        }
    }
}

@Composable
fun RetiredHabitContent(context: Context, palette: WidgetPalette, size: WidgetSize) {
    val open = WidgetActions.openHabits(context)
    WidgetFrame(palette, RetiredWidgets.HABIT_NOTICE) {
        Column(
            modifier = GlanceModifier.fillMaxSize().clickable(open).padding(horizontal = 4.dp)
                .semantics { contentDescription = "${RetiredWidgets.HABIT_NOTICE} 누르면 습관 트래커 열기" },
            verticalAlignment = Alignment.CenterVertically,
        ) {
            if (size == WidgetSize.SMALL) {
                // 2×1 has room for two short lines only.
                Text(RetiredWidgets.HABIT_SHORT_TITLE, maxLines = 1,
                    style = TextStyle(color = palette.text, fontSize = 13.sp, fontWeight = FontWeight.Bold))
                Text(RetiredWidgets.HABIT_SHORT_ACTION, maxLines = 1, style = TextStyle(color = palette.accent, fontSize = 12.sp))
                return@Column
            }
            val square = size == WidgetSize.SQUARE
            Text(if (square) RetiredWidgets.HABIT_SHORT_TITLE else RetiredWidgets.HABIT_TITLE, maxLines = 1,
                style = TextStyle(color = palette.text, fontSize = if (square) 13.sp else 15.sp, fontWeight = FontWeight.Bold))
            Spacer(GlanceModifier.height(4.dp))
            Text(if (square) RetiredWidgets.HABIT_SHORT_DETAIL else RetiredWidgets.HABIT_DETAIL, maxLines = if (square) 3 else 2,
                style = TextStyle(color = palette.textSecondary, fontSize = 12.sp))
            Spacer(GlanceModifier.height(if (square) 4.dp else 6.dp))
            Text(if (square) RetiredWidgets.HABIT_SHORT_ACTION else RetiredWidgets.HABIT_ACTION, maxLines = 1,
                style = TextStyle(color = palette.accent, fontSize = 13.sp, fontWeight = FontWeight.Medium))
        }
    }
}
