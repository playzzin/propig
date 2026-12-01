package com.propig.app

import com.propig.app.widget.ui.GeuttunWidgetReceiver
import com.propig.app.widget.ui.HabitGlanceWidget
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

/** 오늘 습관 (1.1 `HabitWidget`). */
class HabitWidget : GeuttunWidgetReceiver() {
    override val glanceAppWidget = HabitGlanceWidget()
}
