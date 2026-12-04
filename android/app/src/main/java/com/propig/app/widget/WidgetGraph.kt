package com.propig.app.widget

import android.content.Context
import com.google.firebase.FirebaseApp
import com.google.firebase.auth.FirebaseAuth
import com.google.firebase.firestore.FirebaseFirestore
import com.propig.app.BuildConfig

/** Result of a read. [fromCache] means Firestore answered from its device cache (offline). */
data class Fetched<T>(val value: T, val fromCache: Boolean)

/** Everything the widgets read or write. [FirestoreWidgetSource] in the app, a fake in tests. */
interface WidgetDataSource {
    suspend fun todos(uid: String): Fetched<List<TodoTask>>
    suspend fun habits(uid: String, date: String): Fetched<HabitDay>
    suspend fun memos(uid: String): Fetched<List<MemoNote>>
    suspend fun weather(uid: String, now: Long): Fetched<Weather>
    /** The account's 관심 종목 list from `propigStore/marketView`. Never a quote: quotes come from the dashboard. */
    suspend fun marketWatchlist(uid: String): Fetched<MarketList>

    suspend fun setTodoDone(uid: String, taskId: String, dateKey: String, done: Boolean)
    suspend fun createTodo(uid: String, taskId: String, title: String, date: String)
    suspend fun setHabitChecked(uid: String, date: String, habitId: String, checked: Boolean)
    /** [actionId] is the queue entry's ID: a retry of the same entry must not add the line twice. */
    suspend fun appendMemoLine(uid: String, memoId: String, line: String, actionId: String)

    /**
     * `users/{uid}/accountState/geuttunReset.resetAt` (ms) read from the server, or null when 그뚠 data was never
     * reset (docs/account-deletion-device-contract.md 2.2). Throws when it cannot be read. Test sources that do not model
     * resets keep the default.
     */
    suspend fun geuttunResetAt(uid: String): Long? = null

    /**
     * Before a write that failed permanently is dropped (WidgetRepository.flush): records the queue entry [actionId] as
     * dropped (receipt kind `dropped`, stamped with the pinned generation) and answers whether the server accepted it.
     * The server refuses it while a deletion of this account's 그뚠 data runs (its lock) or when the generation is no
     * longer the current one. Throws when the server cannot be reached. Test sources that do not model deletions keep
     * the default.
     */
    suspend fun markDropped(uid: String, actionId: String): Boolean = true
}

/** One of our own deadlines passed. Unlike a cancelled job this is retried later like any network error. */
class WidgetTimeoutException(message: String) : java.io.IOException(message)

/**
 * [withTimeout] that reports its own deadline as [WidgetTimeoutException]. A plain timeout is a
 * CancellationException, which callers must rethrow for real cancellation and would therefore skip the retry.
 */
suspend fun <T> timed(millis: Long, block: suspend () -> T): T = try {
    kotlinx.coroutines.withTimeout(millis) { block() }
} catch (error: kotlinx.coroutines.TimeoutCancellationException) {
    throw WidgetTimeoutException("No answer within $millis ms")
}

/** Thrown for writes that can never succeed (deleted item, rule rejection, memo too long). They are dropped. */
class PermanentWidgetError(message: String) : Exception(message)

/** A queued write predates the server's 그뚠 reset [resetAt] (docs/account-deletion-device-contract.md 2.2). */
class GeuttunResetPending(val resetAt: Long) : Exception("그뚠 데이터가 지워져 이전 작업을 보내지 않습니다.")

/**
 * The reset generation pinned on the write in progress ([PendingAction.resetGen]). Firestore writes read it inside
 * their transaction and refuse when the server's reset is newer (FirestoreWidgetSource.guardReset).
 */
class ResetGuard(val pinned: Long?) : kotlin.coroutines.AbstractCoroutineContextElement(ResetGuard) {
    companion object Key : kotlin.coroutines.CoroutineContext.Key<ResetGuard>
}

/** Service locator. Tests replace [account] and [source]. */
object WidgetGraph {
    /**
     * The account the widgets act for: Firebase's native session, and only when it matches the account the
     * dashboard confirmed. This is the existing 1.1 rule (`Habits.uid()`); no new sign-in is added.
     */
    @Volatile var account: (Context) -> String? = { context ->
        val user = runCatching { FirebaseApp.initializeApp(context.applicationContext); FirebaseAuth.getInstance().currentUser }.getOrNull()
        val owner = WidgetStore(context).owner()
        when {
            user == null -> null
            BuildConfig.DASHBOARD_HOST && user.uid != owner -> null
            else -> user.uid
        }
    }

    @Volatile var source: (Context) -> WidgetDataSource = { context -> FirestoreWidgetSource(context.applicationContext) }

    /** Stage 4 change requests (`changeRequests`, the device and widget copies). Tests use an in-memory fake. */
    @Volatile var settings: (Context) -> SettingsBackend = { FirestoreSettingsBackend() }

    /**
     * The `pppp` database the device registry and the settings apply loop write to. The emulator round trip
     * (scripts/mobile-widget-checks/android) points it at an isolated `demo-` project on the Firestore emulator.
     */
    @Volatile var firestore: () -> FirebaseFirestore = { FirebaseFirestore.getInstance(FirebaseApp.getInstance(), FirestoreWidgetSource.DATABASE) }

    /**
     * Writes the device entry and push target again ([WidgetWork.account]) after a 그뚠 reset removed them
     * ([WidgetStore.applyGeuttunReset]). Tests count the calls.
     */
    @Volatile var reregister: (Context) -> Unit = { context -> WidgetWork.account(context) }

    /** FCM registration (`pushTargets`). The emulator round trip turns it off so nothing reaches FCM. */
    @Volatile var pushEnabled = true

    /** The placed widgets ([WidgetUpdater.instances]); tests place widgets without a launcher. */
    @Volatile var instances: (Context) -> List<WidgetInstance> = { context -> WidgetUpdater.instances(context) }

    /** Uploads local widget edits before requests are compared (caller holds [RemoteSync.mutex]). */
    @Volatile var syncWidgets: suspend (Context) -> Boolean = { context -> DeviceRegistry.syncLocked(context, force = false) }

    @Volatile var clock: () -> Long = { System.currentTimeMillis() }

    /** Asks the server for the 관심 종목 list again (a same-revision conflict). Tests count the calls. */
    @Volatile var marketRecheck: (Context) -> Unit = { context -> WidgetWork.refresh(context.applicationContext, setOf("market")) }

    /**
     * Whether the widgets' account still exists ([AccountSignal.nativeStatus]); tests answer without Firebase. Asked
     * before a flush, a refresh and the push registration ([AccountWatch.usable]).
     */
    @Volatile var accountCheck: suspend (Context, String) -> AccountStatus = { _, uid -> AccountSignal.nativeStatus(uid) }

    /** The widgets' account, never one found deleted ([DeletedAccounts]): nothing is read or sent for that one. */
    fun uid(context: Context): String? = account(context)?.takeUnless { DeletedAccounts.isGone(context, it) }
}
