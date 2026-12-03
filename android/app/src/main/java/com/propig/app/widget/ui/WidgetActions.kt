package com.propig.app.widget.ui

import android.content.Context
import android.content.Intent
import android.net.Uri
import androidx.glance.GlanceId
import androidx.glance.action.Action
import androidx.glance.action.ActionParameters
import androidx.glance.action.actionParametersOf
import androidx.glance.appwidget.action.ActionCallback
import androidx.glance.appwidget.action.actionRunCallback
import androidx.glance.appwidget.action.actionStartActivity
import com.propig.app.MainActivity
import com.propig.app.widget.QuickInputActivity
import com.propig.app.widget.RefreshScopes
import com.propig.app.widget.WidgetRepository
import com.propig.app.widget.WidgetWork

object WidgetParams {
    val TARGET = ActionParameters.Key<String>("target")
    val DATE = ActionParameters.Key<String>("date")
    val DONE = ActionParameters.Key<Boolean>("done")
    val SCOPES = ActionParameters.Key<String>("scopes")
}

class ToggleTodoAction : ActionCallback {
    override suspend fun onAction(context: Context, glanceId: GlanceId, parameters: ActionParameters) {
        val target = parameters[WidgetParams.TARGET] ?: return
        val date = parameters[WidgetParams.DATE] ?: return
        WidgetRepository.toggleTodo(context, target, date, parameters[WidgetParams.DONE] ?: true)
    }
}

class ToggleHabitAction : ActionCallback {
    override suspend fun onAction(context: Context, glanceId: GlanceId, parameters: ActionParameters) {
        val target = parameters[WidgetParams.TARGET] ?: return
        val date = parameters[WidgetParams.DATE] ?: return
        WidgetRepository.toggleHabit(context, target, date, parameters[WidgetParams.DONE] ?: true)
    }
}

class RefreshAction : ActionCallback {
    override suspend fun onAction(context: Context, glanceId: GlanceId, parameters: ActionParameters) {
        WidgetWork.refresh(context, RefreshScopes.parse(parameters[WidgetParams.SCOPES]))
    }
}

object WidgetActions {
    fun toggleTodo(taskId: String, dateKey: String, done: Boolean): Action = actionRunCallback<ToggleTodoAction>(
        actionParametersOf(WidgetParams.TARGET to taskId, WidgetParams.DATE to dateKey, WidgetParams.DONE to done),
    )

    fun toggleHabit(habitId: String, date: String, checked: Boolean): Action = actionRunCallback<ToggleHabitAction>(
        actionParametersOf(WidgetParams.TARGET to habitId, WidgetParams.DATE to date, WidgetParams.DONE to checked),
    )

    fun refresh(scopes: Set<String>): Action =
        actionRunCallback<RefreshAction>(actionParametersOf(WidgetParams.SCOPES to scopes.sorted().joinToString(",")))

    /** Opens the dashboard, as the 1.1 오늘 요약 widget did. */
    fun openApp(context: Context): Action = actionStartActivity(
        Intent(context, MainActivity::class.java).setAction(MainActivity.OPEN_DASHBOARD)
            .addFlags(Intent.FLAG_ACTIVITY_NEW_TASK or Intent.FLAG_ACTIVITY_CLEAR_TOP or Intent.FLAG_ACTIVITY_SINGLE_TOP),
    )

    /** 관심 종목: opens the app's market screen, which fetches new quotes and hands them back to the widget. */
    fun openMarket(context: Context): Action = actionStartActivity(marketIntent(context))

    fun marketIntent(context: Context): Intent =
        Intent(context, MainActivity::class.java).setAction(MainActivity.OPEN_MARKET)
            .addFlags(Intent.FLAG_ACTIVITY_NEW_TASK or Intent.FLAG_ACTIVITY_CLEAR_TOP or Intent.FLAG_ACTIVITY_SINGLE_TOP)

    /** Retired 오늘 습관: opens the app's habit tracker (`/habit-tracker`). */
    fun openHabits(context: Context): Action = actionStartActivity(habitsIntent(context))

    fun habitsIntent(context: Context): Intent =
        Intent(context, MainActivity::class.java).setAction(MainActivity.OPEN_HABITS)
            .addFlags(Intent.FLAG_ACTIVITY_NEW_TASK or Intent.FLAG_ACTIVITY_CLEAR_TOP or Intent.FLAG_ACTIVITY_SINGLE_TOP)

    /** Opens only the small input window, not the app. */
    fun quickInput(context: Context, mode: String, appWidgetId: Int, memoId: String? = null): Action = actionStartActivity(
        Intent(context, QuickInputActivity::class.java)
            .setData(Uri.parse("geuttun-widget://input/$mode/$appWidgetId"))
            .putExtra(QuickInputActivity.EXTRA_MODE, mode)
            .putExtra(QuickInputActivity.EXTRA_MEMO, memoId)
            .addFlags(Intent.FLAG_ACTIVITY_NEW_TASK or Intent.FLAG_ACTIVITY_MULTIPLE_TASK or Intent.FLAG_ACTIVITY_NO_ANIMATION),
    )
}
