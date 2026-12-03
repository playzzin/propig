package com.propig.app

import android.appwidget.AppWidgetManager
import android.content.Context
import androidx.glance.appwidget.GlanceAppWidgetReceiver
import com.propig.app.widget.WidgetStore
import com.propig.app.widget.WidgetUpdater
import com.propig.app.widget.WidgetWork
import com.propig.app.widget.ui.GeuttunWidgetReceiver
import com.propig.app.widget.ui.RetiredHabitGlanceWidget
import com.propig.app.widget.ui.SummaryGlanceWidget

/*
 * Widgets placed with 1.1 are bound to these provider component names. Keeping the class names (and the
 * provider XML resources) means Android redraws the same placed widgets with Glance after the update instead
 * of removing them.
 */

/** 오늘 요약 (1.1 `TodayWidget`). */
class TodayWidget : GeuttunWidgetReceiver() {
    override val glanceAppWidget = SummaryGlanceWidget()
}

/**
 * 오늘 습관 (1.1 `HabitWidget`), retired. Kept so placed copies show a notice that opens the habit tracker instead of
 * "위젯을 불러올 수 없음"; launchers are asked to hide it from the picker (`hide_from_picker`, a hint the launcher may
 * ignore; res/xml/habit_widget.xml). It reads no data and starts no refresh schedule.
 */
class HabitWidget : GlanceAppWidgetReceiver() {
    override val glanceAppWidget = RetiredHabitGlanceWidget()

    override fun onUpdate(context: Context, appWidgetManager: AppWidgetManager, appWidgetIds: IntArray) {
        super.onUpdate(context, appWidgetManager, appWidgetIds)
        // After the update that retired it: report the device again so its old `habit` copy leaves the control tower,
        // and stop the refresh schedules a 1.2 habit widget started when no data widget is left to refresh.
        WidgetWork.account(context)
        if (WidgetUpdater.installedKinds(context).isEmpty()) WidgetWork.cancelSchedules(context)
    }

    override fun onDeleted(context: Context, appWidgetIds: IntArray) {
        super.onDeleted(context, appWidgetIds)
        val store = WidgetStore(context)
        appWidgetIds.forEach(store::removeConfig)
    }
}
