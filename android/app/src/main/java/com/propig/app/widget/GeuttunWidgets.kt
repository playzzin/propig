package com.propig.app.widget

import android.content.Context
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.launch
import kotlinx.coroutines.tasks.await
import kotlinx.coroutines.withTimeoutOrNull

/** Entry points for the Java `DashboardWidgetPlugin` and `MainActivity`. */
object GeuttunWidgets {
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Default)

    /**
     * The dashboard confirmed [uid] (null after sign-out). A different account clears every cached value, queued
     * write and per-widget selection, then the widgets redraw and read the new account.
     */
    @JvmStatic
    fun setAccount(context: Context, uid: String?) {
        val app = context.applicationContext
        val changed = WidgetStore(app).setOwner(uid)
        if (changed) scope.launch { WidgetUpdater.update(app, WidgetKind.entries.toSet()) }
        if (uid != null) {
            WidgetWork.refresh(app, RefreshScopes.ALL_DATA)
            WidgetWork.account(app)
            if (WidgetUpdater.installedKinds(app).isNotEmpty()) WidgetWork.schedule(app)
        }
    }

    /** Counts the dashboard computed while open; shown by 오늘 요약 until a newer native read. */
    @JvmStatic
    fun publishSummary(context: Context, uid: String, date: String, todoDone: Int, todoTotal: Int, habitDone: Int, habitTotal: Int) {
        val app = context.applicationContext
        val store = WidgetStore(app)
        if (store.owner() != uid || date != WidgetLogic.today()) return
        store.putPublishedSummary(uid, date, SummaryCounts(todoDone, todoTotal, habitDone, habitTotal))
        scope.launch { WidgetUpdater.update(app, setOf(WidgetKind.SUMMARY)) }
    }

    /**
     * Quotes the dashboard received for 관심 종목 (`DashboardWidget.publishMarket`). Only the allow-listed fields of
     * [MarketLogic.sanitize] are kept; nothing is requested from a market API here.
     */
    @JvmStatic
    fun publishMarket(context: Context, uid: String?, json: String) {
        val app = context.applicationContext
        if (storeMarket(app, uid, json, WidgetGraph.clock())) scope.launch { WidgetUpdater.update(app, setOf(WidgetKind.MARKET)) }
    }

    /** Stores a dashboard snapshot for the confirmed account. Returns false when it is ignored. */
    fun storeMarket(context: Context, uid: String?, json: String, now: Long): Boolean {
        if (uid == null) return false
        val input = runCatching { org.json.JSONObject(json) }.getOrNull() ?: return false
        val next = MarketLogic.sanitize(input, now) ?: return false
        val store = WidgetStore(context)
        var conflict = false
        val stored = store.updateMarket(uid, store.session(), now) { previous ->
            conflict = MarketLogic.publishConflicts(previous, next)
            MarketLogic.merge(previous, next)
        }
        // Same revision, another list: an older client changed it. Keep ours and let a server read decide now.
        if (stored && conflict) WidgetGraph.marketRecheck(context.applicationContext)
        return stored
    }

    /** Device ID (adopting the dashboard's earlier WebView ID once) plus the native version for the device entry. */
    @JvmStatic
    fun deviceInfo(context: Context, uid: String, suggestedId: String?): Map<String, String> = mapOf(
        "deviceId" to DeviceIdentity.get(context.applicationContext, uid, suggestedId),
        "appVersion" to DeviceRegistry.appVersion(),
        "osVersion" to DeviceRegistry.osVersion(),
        "reportedName" to DeviceRegistry.reportedName(),
    )

    /**
     * Called before sign-out while the session is still valid: deletes this install's push target, drops the FCM
     * token and clears the widgets. [done] always runs, within about ten seconds.
     */
    @JvmStatic
    fun prepareSignOut(context: Context, uid: String?, done: Runnable) {
        val app = context.applicationContext
        scope.launch {
            if (uid != null) withTimeoutOrNull(10_000) { PushRegistration.unregister(app, uid) }
            WidgetStore(app).setOwner(null)
            WidgetUpdater.update(app, WidgetKind.entries.toSet())
            done.run()
        }
    }

    /**
     * After an account deletion, when the user agreed in the deletion screen (docs/account-deletion-device-contract.md):
     * removes [uid]'s widget caches, queued writes, per-widget selections, settings journal, device ID and FCM token
     * from this install, then redraws the widgets. The server already deleted the push target, so nothing is sent.
     * [done] receives true once the local data is gone.
     */
    @JvmStatic
    fun forgetAccount(context: Context, uid: String?, done: (Boolean) -> Unit) {
        val app = context.applicationContext
        if (uid.isNullOrEmpty()) {
            done(false)
            return
        }
        scope.launch {
            forgetAccountNow(app, uid)
            // Drops this install's FCM token and waits for the answer (bounded); the next sign-in registers a new one.
            if (WidgetGraph.pushEnabled) withTimeoutOrNull(5_000) {
                runCatching { com.google.firebase.messaging.FirebaseMessaging.getInstance().deleteToken().await() }
            }
            WidgetUpdater.update(app, WidgetKind.entries.toSet())
            done(true)
        }
    }

    /** The local part of [forgetAccount] (no network, no redraw). */
    fun forgetAccountNow(context: Context, uid: String) {
        WidgetStore(context).forgetAccount(uid)
        DeviceIdentity.forget(context, uid)
    }

    /** The native Firebase session changed (MainActivity). Redraw so a mismatched account shows 로그인 필요. */
    @JvmStatic
    fun nativeAuthChanged(context: Context) {
        val app = context.applicationContext
        scope.launch { WidgetUpdater.update(app, WidgetKind.entries.toSet()) }
    }
}
