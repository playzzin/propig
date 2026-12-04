package com.propig.app.widget

import android.content.Context
import androidx.test.core.app.ApplicationProvider
import androidx.work.Configuration
import androidx.work.testing.SynchronousExecutor
import androidx.work.testing.WorkManagerTestInitHelper
import java.io.IOException

/** In-memory stand-in for Firestore and Bright Sky. [offline] makes every call fail like a dropped network. */
class FakeSource : WidgetDataSource {
    var offline = false
    var tasks = mutableListOf<TodoTask>()
    var habitDay = HabitDay("", emptyList(), emptySet(), emptySet())
    var memos = mutableListOf<MemoNote>()
    var weather = Weather("47108", "서울", emptyList())
    /** The account's 관심 종목 list (`propigStore/marketView`). There is deliberately no quote call to fake. */
    var watchlist = MarketLogic.watchlist(null)
    var watchlistReads = 0
    /** Runs while the list read is in flight (another publish, a sign-out); may throw to fail the read. */
    var duringWatchlistRead: (suspend () -> Unit)? = null
    /** `marketView.revision` of the list read, and whether Firestore answered from its device cache. */
    var watchlistRevision = 0L
    var watchlistFromCache = false
    /** Per-read answers and gates (read number from 1), to overlap reads and choose which one ends first. */
    var listForRead: ((Int) -> MarketList)? = null
    var readGate: (suspend (Int) -> Unit)? = null
    val writes = mutableListOf<String>()
    val missing = mutableSetOf<String>()
    /** Memo appends already applied, keyed by queue action ID (the server's receipt documents). */
    val receipts = mutableSetOf<String>()
    /** Apply the next write but lose its reply, like a dropped connection after the commit. */
    var loseNextReply = false
    /** The next write answers only after this many ms (virtual time under runTest). */
    var writeDelay = 0L
    /** Runs after each applied todo toggle (another device acting while this queue drains). */
    var afterWrite: (() -> Unit)? = null

    private fun network() { if (offline) throw IOException("offline") }

    /**
     * FirestoreWidgetSource.guardReset: a queued write's transaction reads the 그뚠 reset generation and refuses the write
     * when it is newer than the one pinned on the write (ResetGuard). WidgetRepository.flush relies on it (no separate
     * read before each write).
     */
    private suspend fun guard() {
        val pinned = kotlin.coroutines.coroutineContext[ResetGuard] ?: return
        val current = resetAt
        if (PendingAction.predates(pinned.pinned, current)) throw GeuttunResetPending(current!!)
    }

    /** What the refresh and flush read, in order (`reset`, `memos`, …; `reset-end` when a reset read answers). */
    val reads = mutableListOf<String>()
    /** The reset read answers only after this many ms (virtual time under runTest); 0 answers at once. */
    var resetReadDelay = 0L
    /** Per-read memo answers (read number from 1), e.g. the server's list before and after a reset. */
    var memosForRead: ((Int) -> List<MemoNote>)? = null
    /** Runs before memo read [n] answers (virtual time under runTest), to make one answer arrive late. */
    var memosGate: (suspend (Int) -> Unit)? = null
    /** Memo answers come from the device's Firestore cache (offline), like `get()` without a server answer. */
    var memosFromCache = false
    /** Runs right after a write's transaction read the reset generation (another device acting in between). */
    var afterGuard: (() -> Unit)? = null
    /**
     * A deletion of this account's 그뚠 data is running (accountDeletionLocks): the server refuses every 그뚠 write
     * (PERMISSION_DENIED, a PermanentWidgetError here) and the reset generation is still the old one until it ends.
     */
    var deletionRunning = false
    /** Queue entries markDropped recorded (receipts of kind `dropped`). */
    val dropped = mutableListOf<String>()

    private fun locked() { if (deletionRunning) throw PermanentWidgetError("PERMISSION_DENIED") }

    override suspend fun markDropped(uid: String, actionId: String): Boolean {
        network()
        val pinned = kotlin.coroutines.coroutineContext[ResetGuard]
        if (deletionRunning || PendingAction.predates(pinned?.pinned, resetAt)) return false
        dropped += actionId
        return true
    }

    private suspend fun slow() {
        val wait = writeDelay
        writeDelay = 0
        if (wait > 0) timed(TestGraph.WRITE_TIMEOUT_FOR_TESTS) { kotlinx.coroutines.delay(wait) }
    }

    private fun reply() {
        if (loseNextReply) { loseNextReply = false; throw IOException("reply lost") }
    }

    override suspend fun todos(uid: String) = network().let { Fetched(tasks.toList(), false) }
    override suspend fun habits(uid: String, date: String) = network().let { Fetched(habitDay.copy(date = date), false) }
    override suspend fun memos(uid: String): Fetched<List<MemoNote>> {
        network()
        reads += "memos"
        val index = reads.count { it == "memos" }
        val answer = memosForRead?.invoke(index) ?: memos.toList()
        memosGate?.invoke(index)
        return Fetched(answer, memosFromCache)
    }
    override suspend fun weather(uid: String, now: Long) = network().let { Fetched(weather, false) }
    override suspend fun marketWatchlist(uid: String): Fetched<MarketList> {
        network()
        val index = ++watchlistReads
        val read = listForRead?.invoke(index) ?: MarketList(watchlist, watchlistRevision)
        val fromCache = watchlistFromCache
        readGate?.invoke(index)
        duringWatchlistRead?.invoke()
        return Fetched(read, fromCache)
    }

    override suspend fun setTodoDone(uid: String, taskId: String, dateKey: String, done: Boolean) {
        network()
        slow()
        guard()
        locked()
        if (taskId in missing) throw PermanentWidgetError("deleted")
        writes += "todo:$taskId:$dateKey:$done"
        tasks.replaceAll { if (it.id == taskId) it.copy(completed = if (done) it.completed + dateKey else it.completed - dateKey) else it }
        afterWrite?.invoke()
    }

    override suspend fun createTodo(uid: String, taskId: String, title: String, date: String) {
        network()
        guard()
        writes += "add:$title"
        if (tasks.none { it.id == taskId }) tasks += TodoTask(taskId, title, date, "", "once", createdAt = 1)
    }

    override suspend fun setHabitChecked(uid: String, date: String, habitId: String, checked: Boolean) {
        network()
        guard()
        writes += "habit:$habitId:$checked"
        habitDay = habitDay.copy(checked = if (checked) habitDay.checked + habitId else habitDay.checked - habitId)
    }

    override suspend fun appendMemoLine(uid: String, memoId: String, line: String, actionId: String) {
        network()
        guard()
        afterGuard?.invoke()
        if (actionId in receipts) return reply() // same queue entry: already applied
        locked()
        if (memoId in missing) throw PermanentWidgetError("메모가 삭제되었습니다.")
        writes += "memo:$memoId:$line"
        memos.replaceAll { if (it.id == memoId) it.copy(content = WidgetLogic.appendLine(it.content, line)!!) else it }
        receipts += actionId
        reply()
    }

    /** `accountState/geuttunReset.resetAt`; null until a test resets 그뚠 data. */
    var resetAt: Long? = null
    override suspend fun geuttunResetAt(uid: String): Long? {
        network()
        reads += "reset"
        val answer = resetAt
        if (resetReadDelay > 0) kotlinx.coroutines.delay(resetReadDelay)
        reads += "reset-end"
        return answer
    }
}

object TestGraph {
    var uid: String? = "uid-a"
    val source = FakeSource()
    /** Stage 4 change requests; replaced for every test. */
    var settings = FakeSettingsBackend()
    /** The copy upload fails (offline, a refused commit) while true. */
    var syncFails = false
    /** Widgets on the (fake) home screen: appWidgetId to kind. */
    val placed = linkedMapOf<Int, WidgetKind>()

    fun install(): Context {
        val context = ApplicationProvider.getApplicationContext<Context>()
        WorkManagerTestInitHelper.initializeTestWorkManager(
            context, Configuration.Builder().setExecutor(SynchronousExecutor()).setMinimumLoggingLevel(android.util.Log.DEBUG).build(),
        )
        uid = "uid-a"
        source.offline = false
        source.tasks.clear(); source.memos.clear(); source.writes.clear(); source.missing.clear(); source.receipts.clear()
        source.loseNextReply = false; source.writeDelay = 0
        source.habitDay = HabitDay("", emptyList(), emptySet(), emptySet())
        source.watchlist = MarketLogic.watchlist(null); source.watchlistReads = 0; source.duringWatchlistRead = null
        source.watchlistRevision = 0; source.watchlistFromCache = false
        source.listForRead = null; source.readGate = null
        source.resetAt = null
        source.reads.clear(); source.resetReadDelay = 0; source.memosForRead = null
        source.memosGate = null; source.memosFromCache = false; source.afterGuard = null
        source.deletionRunning = false; source.dropped.clear()
        source.afterWrite = null
        WidgetGraph.account = { uid }
        WidgetGraph.source = { source }
        WidgetGraph.clock = { NOW }
        WidgetStore.commitFault = null
        // The native session answers "exists" unless a test says otherwise; no account starts as deleted.
        WidgetGraph.accountCheck = { _, _ -> AccountStatus.ACTIVE }
        DeletedAccounts.all(context).forEach { DeletedAccounts.clear(context, it.uid) }
        rechecks = 0
        reregistered = 0
        WidgetGraph.reregister = { reregistered++ }
        WidgetGraph.marketRecheck = { rechecks++ }
        settings = FakeSettingsBackend()
        placed.clear()
        WidgetGraph.settings = { settings }
        WidgetGraph.instances = { ctx -> placed.map { (id, kind) -> WidgetInstance(kind, id, 250, 110, WidgetStore(ctx).config(id)) } }
        // Uploads local widget edits like DeviceRegistry: a changed copy goes up at version + 1.
        syncFails = false
        WidgetGraph.syncWidgets = { ctx ->
            if (syncFails) false else run {
            val pendingResults = WidgetStore(ctx).journal(uid).mapNotNull { it.widgetId }.toSet()
            for (instance in WidgetGraph.instances(ctx)) {
                if (instance.documentId in pendingResults) continue
                val stored = settings.widgets[instance.documentId]
                if (stored == null || !DeviceRegistry.sameCopy(stored, instance.content())) {
                    val version = (stored?.get("version") as Number?)?.toLong() ?: 0
                    settings.widgets[instance.documentId] = (instance.content() + ("version" to version + 1)).toMutableMap()
                }
            }
            true
            }
        }
        WidgetStore(context).setOwner("uid-a")
        WidgetStore(context).clearAccountData()
        return context
    }

    /**
     * 2026-12-02 09:00 KST = 00:00 UTC, a fixed instant (a Wednesday in both zones). It must not depend on the
     * machine's zone: the weather fixtures are KST timestamps and CI runs in UTC.
     */
    /** Server re-reads of the 관심 종목 list that were requested (WidgetGraph.marketRecheck). */
    var rechecks = 0
    /** Calls of [WidgetGraph.reregister] (device entry and push target written again after a 그뚠 reset). */
    var reregistered = 0

    val NOW: Long = java.time.Instant.parse("2026-12-02T00:00:00Z").toEpochMilli()
    const val WRITE_TIMEOUT_FOR_TESTS = 20_000L
    const val TODAY = "2026-12-02"
}
