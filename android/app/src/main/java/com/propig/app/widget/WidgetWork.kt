package com.propig.app.widget

import android.content.Context
import androidx.work.BackoffPolicy
import androidx.work.Constraints
import androidx.work.CoroutineWorker
import androidx.work.ExistingPeriodicWorkPolicy
import androidx.work.ExistingWorkPolicy
import androidx.work.NetworkType
import androidx.work.OneTimeWorkRequestBuilder
import androidx.work.PeriodicWorkRequestBuilder
import androidx.work.WorkManager
import androidx.work.WorkerParameters
import androidx.work.workDataOf
import java.util.concurrent.TimeUnit

/** Background work for the widgets. All requests are unique so repeated triggers collapse. */
object WidgetWork {
    const val PERIODIC = "geuttun-widgets-periodic"
    const val MIDNIGHT = "geuttun-widgets-midnight"
    const val FLUSH = "geuttun-widgets-flush"
    const val ACCOUNT = "geuttun-widgets-account"
    private const val REFRESH = "geuttun-widgets-refresh-"
    const val KEY_SCOPES = "scopes"

    private val online = Constraints.Builder().setRequiredNetworkType(NetworkType.CONNECTED).build()

    /** Reads [scopes] now; a push or a tap on 새로고침 lands here. */
    fun refresh(context: Context, scopes: Set<String>) {
        if (scopes.isEmpty()) return
        val name = REFRESH + scopes.sorted().joinToString("-")
        val request = OneTimeWorkRequestBuilder<RefreshWorker>()
            .setInputData(workDataOf(KEY_SCOPES to scopes.joinToString(",")))
            .setBackoffCriteria(BackoffPolicy.EXPONENTIAL, 30, TimeUnit.SECONDS)
            .build()
        WorkManager.getInstance(context).enqueueUniqueWork(name, ExistingWorkPolicy.REPLACE, request)
    }

    /** Sends queued widget writes once a network is available, retrying with backoff. */
    fun flush(context: Context) {
        val request = OneTimeWorkRequestBuilder<FlushWorker>()
            .setConstraints(online)
            .setBackoffCriteria(BackoffPolicy.EXPONENTIAL, 30, TimeUnit.SECONDS)
            .build()
        WorkManager.getInstance(context).enqueueUniqueWork(FLUSH, ExistingWorkPolicy.APPEND_OR_REPLACE, request)
    }

    /** Device registration and the push target, after sign-in, an update, or a widget change. */
    fun account(context: Context) {
        val request = OneTimeWorkRequestBuilder<AccountWorker>()
            .setConstraints(online)
            .setInitialDelay(3, TimeUnit.SECONDS) // collects a burst of widget changes into one upload
            .setBackoffCriteria(BackoffPolicy.EXPONENTIAL, 60, TimeUnit.SECONDS)
            .build()
        WorkManager.getInstance(context).enqueueUniqueWork(ACCOUNT, ExistingWorkPolicy.REPLACE, request)
    }

    /** The 15-minute fallback refresh and the midnight roll-over, while at least one widget is placed. */
    fun schedule(context: Context) {
        val manager = WorkManager.getInstance(context)
        val periodic = PeriodicWorkRequestBuilder<RefreshWorker>(15, TimeUnit.MINUTES)
            .setConstraints(online)
            .setInputData(workDataOf(KEY_SCOPES to RefreshScopes.ALL_DATA.joinToString(",")))
            .build()
        manager.enqueueUniquePeriodicWork(PERIODIC, ExistingPeriodicWorkPolicy.KEEP, periodic)
        scheduleMidnight(context)
    }

    fun scheduleMidnight(context: Context) {
        val request = OneTimeWorkRequestBuilder<MidnightWorker>()
            .setInitialDelay(WidgetLogic.millisUntilMidnight(WidgetGraph.clock()), TimeUnit.MILLISECONDS)
            .build()
        WorkManager.getInstance(context).enqueueUniqueWork(MIDNIGHT, ExistingWorkPolicy.REPLACE, request)
    }

    fun cancelSchedules(context: Context) {
        val manager = WorkManager.getInstance(context)
        manager.cancelUniqueWork(PERIODIC)
        manager.cancelUniqueWork(MIDNIGHT)
    }
}

class RefreshWorker(context: Context, params: WorkerParameters) : CoroutineWorker(context, params) {
    override suspend fun doWork(): Result {
        val scopes = RefreshScopes.parse(inputData.getString(WidgetWork.KEY_SCOPES))
        // Unsent taps go first so the read that follows already contains them.
        if (WidgetStore(applicationContext).allPending().isNotEmpty()) WidgetWork.flush(applicationContext)
        val retry = WidgetRepository.refresh(applicationContext, scopes)
        DeviceRegistry.syncIfDue(applicationContext)
        return if (retry && runAttemptCount < 3) Result.retry() else Result.success()
    }
}

class FlushWorker(context: Context, params: WorkerParameters) : CoroutineWorker(context, params) {
    override suspend fun doWork(): Result =
        if (WidgetRepository.flush(applicationContext)) Result.retry() else Result.success()
}

/** Redraws at local midnight so 오늘 moves to the new day, then reads the new day and schedules the next run. */
class MidnightWorker(context: Context, params: WorkerParameters) : CoroutineWorker(context, params) {
    override suspend fun doWork(): Result {
        WidgetUpdater.update(applicationContext, WidgetKind.entries.toSet())
        WidgetWork.refresh(applicationContext, RefreshScopes.ALL_DATA)
        WidgetWork.scheduleMidnight(applicationContext)
        return Result.success()
    }
}

class AccountWorker(context: Context, params: WorkerParameters) : CoroutineWorker(context, params) {
    override suspend fun doWork(): Result {
        val synced = DeviceRegistry.sync(applicationContext, force = true)
        val registered = PushRegistration.register(applicationContext)
        return if ((!synced || !registered) && runAttemptCount < 5) Result.retry() else Result.success()
    }
}
