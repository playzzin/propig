package com.propig.app.widget.ui

import android.appwidget.AppWidgetManager
import android.content.Context
import android.os.Bundle
import androidx.compose.runtime.Composable
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.key
import androidx.datastore.preferences.core.longPreferencesKey
import androidx.glance.GlanceId
import androidx.glance.LocalSize
import androidx.glance.appwidget.GlanceAppWidget
import androidx.glance.appwidget.GlanceAppWidgetManager
import androidx.glance.appwidget.GlanceAppWidgetReceiver
import androidx.glance.appwidget.SizeMode
import androidx.glance.appwidget.provideContent
import androidx.glance.currentState
import com.propig.app.widget.WidgetGraph
import com.propig.app.widget.WidgetKind
import com.propig.app.widget.WidgetLogic
import com.propig.app.widget.WidgetStore
import com.propig.app.widget.WidgetUpdater
import com.propig.app.widget.WidgetWork

/** Base for the five widgets: responsive sizes, a revision key that forces a redraw, and a first read when empty. */
abstract class GeuttunWidget(val kind: WidgetKind) : GlanceAppWidget() {
    override val sizeMode = SizeMode.Responsive(WidgetSize.SIZES)

    override suspend fun provideGlance(context: Context, id: GlanceId) {
        val appWidgetId = GlanceAppWidgetManager(context).getAppWidgetId(id)
        requestFirstRead(context)
        provideContent {
            // The data lives outside Compose state (the device cache). WidgetUpdater.update() bumps both
            // revisions after every change, and key() makes Compose re-run Content instead of skipping it.
            val revision = (currentState(REVISION) ?: 0L) + WidgetUpdater.revisions.collectAsState().value
            key(revision) {
                Content(context, appWidgetId, WidgetSize.of(LocalSize.current), revision)
            }
        }
    }

    @Composable
    abstract fun Content(context: Context, appWidgetId: Int, size: WidgetSize, revision: Long)

    /** Reads data when nothing is cached for the signed-in account, or the cached habits are from another day. */
    private fun requestFirstRead(context: Context) {
        val uid = WidgetGraph.uid(context) ?: return
        val store = WidgetStore(context)
        val stale = kind.dataScopes.filter { scope ->
            val entry = store.entry(scope, uid)
            entry?.payload == null || (scope == "habit" && store.habitDay(uid)?.date != WidgetLogic.today(WidgetGraph.clock()))
        }
        if (stale.isNotEmpty()) WidgetWork.refresh(context, stale.toSet())
    }

    companion object {
        val REVISION = longPreferencesKey("geuttun-revision")
    }
}

/**
 * Receiver base. Placing, resizing or removing a widget schedules the background refresh and updates the
 * account's widget copies; removing the last one stops the schedules.
 */
abstract class GeuttunWidgetReceiver : GlanceAppWidgetReceiver() {
    override fun onUpdate(context: Context, appWidgetManager: AppWidgetManager, appWidgetIds: IntArray) {
        super.onUpdate(context, appWidgetManager, appWidgetIds)
        WidgetWork.schedule(context)
    }

    override fun onAppWidgetOptionsChanged(context: Context, appWidgetManager: AppWidgetManager, appWidgetId: Int, newOptions: Bundle) {
        super.onAppWidgetOptionsChanged(context, appWidgetManager, appWidgetId, newOptions)
        WidgetWork.account(context)
    }

    override fun onDeleted(context: Context, appWidgetIds: IntArray) {
        super.onDeleted(context, appWidgetIds)
        val store = WidgetStore(context)
        appWidgetIds.forEach(store::removeConfig)
        WidgetWork.account(context)
        if (WidgetUpdater.installedKinds(context).isEmpty()) WidgetWork.cancelSchedules(context)
    }

    override fun onEnabled(context: Context) {
        super.onEnabled(context)
        WidgetWork.schedule(context)
        WidgetWork.account(context)
    }
}
