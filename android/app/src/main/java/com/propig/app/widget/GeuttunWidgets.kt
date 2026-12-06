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
     *
     * Bound to the session that started it: the owner and session are captured first, and after the (slow) push
     * clean-up the widget data is released only if that is still the confirmed account and session
     * ([WidgetStore.releaseOwner]). An account confirmed meanwhile keeps its caches and queue, and gets a new push
     * registration because the clean-up dropped this install's FCM token.
     */
    @JvmStatic
    fun prepareSignOut(context: Context, uid: String?, done: Runnable) {
        val app = context.applicationContext
        val store = WidgetStore(app)
        val session = store.session()
        scope.launch {
            if (uid != null) withTimeoutOrNull(10_000) { PushRegistration.unregister(app, uid) }
            if (uid == null) store.setOwner(null) else if (!store.releaseOwner(uid, session)) reRegisterIfAnotherOwner(app, uid)
            WidgetUpdater.update(app, WidgetKind.entries.toSet())
            done.run()
        }
    }

    /** The FCM token was dropped for [uid]; a different confirmed account registers again (a new token). */
    private fun reRegisterIfAnotherOwner(app: Context, uid: String?) {
        val owner = WidgetStore(app).owner()
        if (owner != null && owner != uid && WidgetGraph.pushEnabled) WidgetWork.account(app)
    }

    /**
     * Account deletion: signs the native Firebase session out only while it is still [uid]. The check and the
     * sign-out run in one call on the native side, so a sign-in of another account between a separate lookup and
     * sign-out call cannot be ended. Returns true when [uid] was signed out.
     */
    @JvmStatic
    fun signOutNativeAccount(uid: String?): Boolean = signOutNativeIf(
        uid,
        { runCatching { com.google.firebase.auth.FirebaseAuth.getInstance().currentUser?.uid }.getOrNull() },
        { com.google.firebase.auth.FirebaseAuth.getInstance().signOut() },
    )

    private val nativeSignOutLock = Any()

    fun signOutNativeIf(uid: String?, current: () -> String?, signOut: () -> Unit): Boolean = synchronized(nativeSignOutLock) {
        if (uid.isNullOrEmpty() || current() != uid) return@synchronized false
        signOut()
        true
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
            // Another account confirmed during the wait lost this install's token with it: register again.
            reRegisterIfAnotherOwner(app, uid)
            WidgetUpdater.update(app, WidgetKind.entries.toSet())
            done(true)
        }
    }

    /** The local part of [forgetAccount] (no network, no redraw). */
    fun forgetAccountNow(context: Context, uid: String) {
        WidgetStore(context).forgetAccount(uid)
        DeviceIdentity.forget(context, uid)
        DeletedAccounts.clear(context, uid)
    }

    /**
     * The app's web screen found [uid] deleted on another device (docs/account-deletion-device-contract.md 3): from now
     * on no widget write, read, settings report or push registration runs for it, before the user is asked about the
     * local copies. The widgets redraw (로그인 필요).
     */
    @JvmStatic
    fun markAccountDeleted(context: Context, uid: String?, email: String?) {
        if (uid.isNullOrEmpty()) return
        val app = context.applicationContext
        DeletedAccounts.mark(app, uid, email, WidgetGraph.clock())
        scope.launch { WidgetUpdater.update(app, WidgetKind.entries.toSet()) }
    }

    /** Accounts this install found deleted and the user has not answered about yet (JSON for the web screen). */
    @JvmStatic
    fun deletedAccounts(context: Context): String = org.json.JSONArray(DeletedAccounts.all(context.applicationContext).map {
        org.json.JSONObject().put("uid", it.uid).putOpt("email", it.email).put("detectedAt", it.detectedAt)
    }).toString()

    /** Unsent widget writes a 그뚠 reset held, per account (JSON for the web screen's 그뚠 question). */
    @JvmStatic
    fun heldWork(context: Context): String = org.json.JSONArray(WidgetStore(context.applicationContext).heldSummary().map { (uid, count, resetAt) ->
        org.json.JSONObject().put("uid", uid).put("count", count).put("resetAt", resetAt)
    }).toString()

    /**
     * The 그뚠 question's [지우기]: the writes resets up to [upTo] (the reset the question showed) held for [uid] go; the
     * account, its session, newer writes and writes a later reset held stay. False when it could not be saved.
     */
    @JvmStatic
    fun clearHeldWork(context: Context, uid: String?, upTo: Long?): Boolean {
        if (uid.isNullOrEmpty() || upTo == null || upTo <= 0) return false
        return WidgetStore(context.applicationContext).clearHeld(uid, upTo) >= 0
    }

    /** The native Firebase session changed (MainActivity). Redraw so a mismatched account shows 로그인 필요. */
    @JvmStatic
    fun nativeAuthChanged(context: Context) {
        val app = context.applicationContext
        scope.launch { WidgetUpdater.update(app, WidgetKind.entries.toSet()) }
    }
}
