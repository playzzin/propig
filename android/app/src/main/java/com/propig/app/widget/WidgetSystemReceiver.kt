package com.propig.app.widget

import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent

/** Clock, time zone and app updates: recompute 오늘, reschedule, and report the new native app version. */
class WidgetSystemReceiver : BroadcastReceiver() {
    override fun onReceive(context: Context, intent: Intent) {
        val app = context.applicationContext
        if (WidgetUpdater.installedKinds(app).isEmpty()) return
        WidgetWork.schedule(app)
        WidgetWork.refresh(app, RefreshScopes.ALL_DATA)
        WidgetWork.settings(app)
        if (intent.action == Intent.ACTION_MY_PACKAGE_REPLACED) WidgetWork.account(app)
    }
}
