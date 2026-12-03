package com.propig.app.widget

import android.appwidget.AppWidgetManager
import android.content.ComponentName
import android.content.Context
import com.propig.app.HabitWidget

/**
 * Widgets 그뚠앱 no longer offers. Their providers stay registered under the 1.1 component names: removing a provider
 * would leave placed copies as "위젯을 불러올 수 없음" on the home screen. They are hidden from the widget picker
 * where the launcher follows `hide_from_picker` (API 28+, a hint, not a guarantee), draw a notice instead of data, and are left out of [WidgetKind], the refresh work
 * and the device report (see docs/geuttun-android-widgets.md, "은퇴한 위젯").
 */
object RetiredWidgets {
    /** 오늘 습관 (`habit`). Its data scope `habit` stays: 오늘 요약 shows the habit counts. */
    const val HABIT_ID = "habit"
    val HABIT_RECEIVER: Class<*> = HabitWidget::class.java

    const val HABIT_TITLE = "이 위젯은 더 이상 제공되지 않아요"
    const val HABIT_DETAIL = "‘오늘 요약’ 위젯에서 습관을 볼 수 있어요"
    const val HABIT_ACTION = "습관 트래커 열기 ›"
    /** 2×1 and 2×2 are about 110dp wide: shorter lines so nothing is cut. */
    const val HABIT_SHORT_TITLE = "제공 종료"
    const val HABIT_SHORT_DETAIL = "‘오늘 요약’에서 습관을 볼 수 있어요"
    const val HABIT_SHORT_ACTION = "습관 트래커 ›"
    const val HABIT_NOTICE = "$HABIT_TITLE. $HABIT_DETAIL."

    /** Placed 오늘 습관 copies. */
    fun habitIds(context: Context): IntArray =
        runCatching { AppWidgetManager.getInstance(context).getAppWidgetIds(ComponentName(context, HABIT_RECEIVER)) }
            .getOrNull() ?: IntArray(0)
}
