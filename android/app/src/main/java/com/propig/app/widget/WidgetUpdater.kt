package com.propig.app.widget

import android.appwidget.AppWidgetManager
import android.content.ComponentName
import android.content.Context
import androidx.glance.appwidget.GlanceAppWidget
import androidx.glance.appwidget.GlanceAppWidgetManager
import androidx.glance.appwidget.state.updateAppWidgetState
import com.propig.app.HabitWidget
import com.propig.app.TodayWidget
import com.propig.app.widget.ui.ClockWidget
import com.propig.app.widget.ui.ClockWidgetReceiver
import com.propig.app.widget.ui.GeuttunWidget
import com.propig.app.widget.ui.HabitGlanceWidget
import com.propig.app.widget.ui.MarketWidget
import com.propig.app.widget.ui.MarketWidgetReceiver
import com.propig.app.widget.ui.MemoWidget
import com.propig.app.widget.ui.MemoWidgetReceiver
import com.propig.app.widget.ui.SummaryGlanceWidget
import com.propig.app.widget.ui.TodoWidget
import com.propig.app.widget.ui.TodoWidgetReceiver
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.update

/** Which receiver and Glance widget draw each kind, and redraws after data changes. */
object WidgetUpdater {
    val receivers: Map<WidgetKind, Class<*>> = mapOf(
        WidgetKind.TODO to TodoWidgetReceiver::class.java,
        WidgetKind.HABIT to HabitWidget::class.java,
        WidgetKind.MEMO to MemoWidgetReceiver::class.java,
        WidgetKind.SUMMARY to TodayWidget::class.java,
        WidgetKind.CLOCK to ClockWidgetReceiver::class.java,
        WidgetKind.MARKET to MarketWidgetReceiver::class.java,
    )

    fun widget(kind: WidgetKind): GlanceAppWidget = when (kind) {
        WidgetKind.TODO -> TodoWidget()
        WidgetKind.HABIT -> HabitGlanceWidget()
        WidgetKind.MEMO -> MemoWidget()
        WidgetKind.SUMMARY -> SummaryGlanceWidget()
        WidgetKind.CLOCK -> ClockWidget()
        WidgetKind.MARKET -> MarketWidget()
    }

    fun kindOf(context: Context, appWidgetId: Int): WidgetKind? {
        val provider = AppWidgetManager.getInstance(context).getAppWidgetInfo(appWidgetId)?.provider ?: return null
        return receivers.entries.firstOrNull { it.value.name == provider.className }?.key
    }

    fun ids(context: Context, kind: WidgetKind): IntArray =
        runCatching { AppWidgetManager.getInstance(context).getAppWidgetIds(ComponentName(context, receivers.getValue(kind))) }
            .getOrNull() ?: IntArray(0)

    fun installedKinds(context: Context): Set<WidgetKind> = WidgetKind.entries.filter { ids(context, it).isNotEmpty() }.toSet()

    fun instances(context: Context): List<WidgetInstance> {
        val manager = AppWidgetManager.getInstance(context)
        val store = WidgetStore(context)
        return WidgetKind.entries.flatMap { kind ->
            ids(context, kind).map { id ->
                val options = manager.getAppWidgetOptions(id)
                val width = options.getInt(AppWidgetManager.OPTION_APPWIDGET_MIN_WIDTH).takeIf { it > 0 } ?: 110
                val height = options.getInt(AppWidgetManager.OPTION_APPWIDGET_MAX_HEIGHT).takeIf { it > 0 } ?: 110
                WidgetInstance(kind, id, width, height, store.config(id))
            }
        }.sortedBy { it.appWidgetId }
    }

    /**
     * Ticks once per data change. A running Glance session collects it as Compose state, so it recomposes and
     * re-reads the device cache; a session that has ended starts again through [GlanceAppWidget.update].
     */
    val revisions = MutableStateFlow(0L)

    /** Bumps each widget's revision so a running Glance session recomposes, then asks Glance to draw it. */
    suspend fun update(context: Context, kinds: Set<WidgetKind>) {
        if (kinds.isNotEmpty()) revisions.update { it + 1 }
        val glance = GlanceAppWidgetManager(context)
        for (kind in kinds) {
            val ids = ids(context, kind)
            if (ids.isEmpty()) continue
            val widget = widget(kind)
            for (appWidgetId in ids) {
                val glanceId = runCatching { glance.getGlanceIdBy(appWidgetId) }.getOrNull() ?: continue
                updateAppWidgetState(context, glanceId) { prefs ->
                    prefs[GeuttunWidget.REVISION] = (prefs[GeuttunWidget.REVISION] ?: 0L) + 1
                }
                widget.update(context, glanceId)
            }
        }
    }

    /** Java entry point (dashboard plugin, HabitsActivity). */
    @JvmStatic
    fun requestRefresh(context: Context, scopes: String) {
        WidgetWork.refresh(context.applicationContext, RefreshScopes.parse(scopes))
    }
}
