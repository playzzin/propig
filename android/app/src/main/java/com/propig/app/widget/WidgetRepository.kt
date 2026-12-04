package com.propig.app.widget

import android.content.Context
import kotlinx.coroutines.withContext
import com.google.firebase.firestore.FirebaseFirestoreException
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.async
import kotlinx.coroutines.coroutineScope
import org.json.JSONArray
import org.json.JSONObject

/** What a widget shows. The five screens are [SignedOut], [Loading], [Failed] and [Ready] (empty or with data; offline when [Ready.offline]). */
sealed interface WidgetState<out T> {
    data object SignedOut : WidgetState<Nothing>
    data object Loading : WidgetState<Nothing>
    data class Failed(val message: String) : WidgetState<Nothing>
    data class Ready<T>(val data: T, val offline: Boolean, val updatedAt: Long, val notice: String? = null) : WidgetState<T>
}

data class MemoView(val note: MemoNote?, val choices: Int, val pending: Boolean)
data class SummaryView(val counts: SummaryCounts, val openTodos: List<TodoRow>, val openHabits: List<HabitRow>)

object WidgetRepository {
    const val LOAD_ERROR = "불러오지 못했어요"

    // ---- reading -------------------------------------------------------------------------------------------

    /**
     * Reads Firestore for [scopes] and stores the result. Returns true when a network problem means it should be
     * retried later. Widgets showing these scopes are redrawn either way.
     */
    suspend fun refresh(context: Context, scopes: Set<String>, onlyInstalled: Boolean = true): Boolean {
        val app = context.applicationContext
        val store = WidgetStore(app)
        // An account deleted on another device is not read for (docs/account-deletion-device-contract.md 2.1).
        val uid = WidgetGraph.uid(app)?.takeIf { AccountWatch.usable(app, it) }
        // Every result below is stored only if this account and sign-in are still the active ones (checked under the
        // store's lock), so a slow read never reaches another account or a later sign-in of the same account.
        val session = store.session()
        val installed = if (onlyInstalled) WidgetUpdater.installedKinds(app).flatMap { it.dataScopes }.toSet() else RefreshScopes.ALL_DATA
        val wanted = scopes.intersect(installed)
        var retry = false
        val changed = mutableSetOf<String>()
        if (uid != null) {
            val source = WidgetGraph.source(app)
            val now = WidgetGraph.clock()
            val today = WidgetLogic.today(now)
            // 그뚠 데이터만 지우기 on another device: the cached copies predate it and must not keep showing the deleted data.
            // The check and the reads go out together (readTogether).
            val reads = readTogether(app, store, source, uid, wanted.filter { it in READ_TOGETHER }, today)
            for (scope in wanted) {
                try {
                    when (scope) {
                        in READ_TOGETHER -> {
                            val read = reads.getValue(scope).getOrThrow()
                            val previous = store.entry(scope, uid)
                            // Stored only under the same account, sign-in and reset generation the read started with,
                            // and only when no later read of the scope is stored (WidgetStore.putRead).
                            when (store.putRead(scope, read, session)) {
                                WidgetStore.ReadStore.STORED ->
                                    // A push echoing this device's own tap brings the same data: no redraw, no flicker.
                                    if (previous?.payload?.toString() != read.payload?.toString() || previous?.offline != read.offline ||
                                        previous.error != read.error) changed += scope
                                // A newer read or a reset since: their result stands (a reset redraws everything).
                                WidgetStore.ReadStore.SUPERSEDED -> Unit
                                // The device cache may still hold the deleted data: shown as 오프라인, read again later.
                                WidgetStore.ReadStore.CACHED_AFTER_RESET -> {
                                    retry = true
                                    store.markFailure(scope, uid, session, offline = true, error = null)
                                    changed += scope
                                }
                            }
                        }
                        // Only the list is read. It is applied to the snapshot stored when the read ends (see below).
                        "market" -> {
                            // Numbered when it starts: of two reads that disagree at one revision, the later one wins.
                            val ticket = store.nextMarketTicket()
                            val read = source.marketWatchlist(uid)
                            val before = store.entry(scope, uid)?.toJson()?.toString()
                            var conflict = false
                            // A device-cache answer only shows 오프라인 (and fills an empty widget); see reconcile.
                            val stored = store.updateMarket(uid, session, now, read.fromCache) { previous ->
                                conflict = MarketLogic.readConflicts(previous, read.value, read.fromCache)
                                MarketLogic.reconcile(previous, read.value, read.fromCache, ticket)
                            }
                            if (stored && before != store.entry(scope, uid)?.toJson()?.toString()) changed += scope
                            // An older client's selection made two server answers disagree, applied or not: ask the
                            // server once more now. A re-read that agrees with the stored list schedules nothing.
                            if (stored && conflict) WidgetGraph.marketRecheck(app)
                        }
                    }
                } catch (error: CancellationException) {
                    throw error
                } catch (error: Exception) {
                    val permanent = error is PermanentWidgetError ||
                        (error as? FirebaseFirestoreException)?.code == FirebaseFirestoreException.Code.PERMISSION_DENIED
                    if (!permanent) retry = true
                    // A read of an account that signed out meanwhile must not mark the new account's cache.
                    store.markFailure(scope, uid, session, offline = !permanent, error = if (permanent) LOAD_ERROR else null)
                    changed += scope
                }
            }
        }
        val redraw = if (uid == null) scopes else changed + (scopes - wanted)
        WidgetUpdater.update(app, WidgetKind.affectedBy(redraw))
        return retry
    }

    /** The scopes [refresh] reads together with the 그뚠 reset check (the market list keeps its own numbered read). */
    private val READ_TOGETHER = setOf("todo", "habit", "memo", "weather")

    /**
     * Reads [scopes] while the 그뚠 reset generation is read ([checkReset]): one round trip for all of them instead of the
     * check and then one per scope, one after another (docs/memo-performance.md 4.4). Every read pins the reset
     * generation this install had applied when it started ([CacheEntry.generation]). When the check records a newer
     * one (the first reset too, also with nothing cached or queued), the reads that went out with it may predate it:
     * they are dropped and every scope is read again. [WidgetStore.putRead] compares the generation once more when it
     * stores, for a reset another worker applies later. A failed read is returned as a failure for its scope.
     */
    private suspend fun readTogether(
        app: Context, store: WidgetStore, source: WidgetDataSource, uid: String, scopes: List<String>, today: String,
    ): Map<String, Result<CacheEntry>> = coroutineScope {
        fun start() = scopes.associateWith { scope -> async { readScope(store, source, uid, scope, today) } }
        val reset = async { checkReset(app, store, uid) }
        val first = start()
        reset.await()
        val reads = first.mapValues { it.value.await() }
        val generation = store.seenReset(uid)
        if (reads.values.all { read -> read.getOrNull()?.let { it.generation == generation } != false }) reads
        else start().mapValues { it.value.await() }
    }

    private suspend fun readScope(store: WidgetStore, source: WidgetDataSource, uid: String, scope: String, today: String): Result<CacheEntry> = try {
        // Pinned before the read goes out (see readTogether and WidgetStore.putRead).
        val generation = store.seenReset(uid)
        val ticket = store.nextReadTicket()
        val now = WidgetGraph.clock()
        fun entry(fromCache: Boolean, payload: JSONObject) = CacheEntry(uid, now, fromCache, null, payload, ticket, generation)
        Result.success(when (scope) {
            "todo" -> source.todos(uid).let { entry(it.fromCache, JSONObject().put("tasks", JSONArray(it.value.map(TodoTask::toJson)))) }
            "habit" -> source.habits(uid, today).let { entry(it.fromCache, it.value.toJson()) }
            "memo" -> source.memos(uid).let { entry(it.fromCache, JSONObject().put("notes", JSONArray(it.value.map(MemoNote::toJson)))) }
            "weather" -> source.weather(uid, now).let { entry(it.fromCache, it.value.toJson()) }
            else -> throw IllegalArgumentException("not read together: $scope")
        })
    } catch (error: CancellationException) {
        throw error
    } catch (error: Exception) {
        Result.failure(error)
    }

    /**
     * Reads the 그뚠 reset generation for a refresh. A newer reset drops this install's copies of [uid]
     * ([WidgetStore.applyGeuttunReset]) and returns true; an unreadable generation changes nothing (a read never
     * uploads, and the flush checks again before sending).
     */
    private suspend fun checkReset(app: Context, store: WidgetStore, uid: String): Boolean {
        val resetAt = try {
            WidgetGraph.source(app).geuttunResetAt(uid)
        } catch (error: CancellationException) {
            throw error
        } catch (error: Exception) {
            return false
        }
        // A failed save of the held writes changes nothing here; the next flush or refresh tries again.
        val applied = try { store.applyGeuttunReset(uid, resetAt) } catch (error: WidgetStore.StoreWriteFailed) { false }
        if (applied) WidgetUpdater.update(app, WidgetKind.entries.toSet())
        return applied
    }

    fun <T> state(context: Context, scope: String, build: (uid: String, entry: CacheEntry) -> T): WidgetState<T> {
        val store = WidgetStore(context)
        val uid = WidgetGraph.uid(context) ?: return WidgetState.SignedOut
        val entry = store.entry(scope, uid) ?: return WidgetState.Loading
        if (entry.payload == null) return if (entry.error != null) WidgetState.Failed(entry.error) else if (entry.offline) WidgetState.Failed("연결할 수 없어요") else WidgetState.Loading
        return WidgetState.Ready(build(uid, entry), entry.offline, entry.fetchedAt, store.notice(scope, uid, WidgetGraph.clock()) ?: entry.error)
    }

    fun todoState(context: Context): WidgetState<List<TodoRow>> {
        val store = WidgetStore(context)
        val today = WidgetLogic.today(WidgetGraph.clock())
        return state(context, "todo") { uid, _ -> WidgetLogic.todoRows(store.todos(uid).orEmpty(), today, store.pending(uid)) }
    }

    fun memoState(context: Context, appWidgetId: Int): WidgetState<MemoView> {
        val store = WidgetStore(context)
        val memoId = store.config(appWidgetId).memoId
        return state(context, "memo") { uid, _ ->
            val notes = store.memos(uid).orEmpty()
            val note = (memoId?.let { id -> notes.firstOrNull { it.id == id } } ?: WidgetLogic.defaultMemo(notes))
            val (shown, pending) = note?.let { WidgetLogic.memoWithPending(it, store.pending(uid)) } ?: (null to false)
            MemoView(shown, notes.size, pending)
        }
    }

    fun summaryState(context: Context): WidgetState<SummaryView> {
        val store = WidgetStore(context)
        val uid = WidgetGraph.uid(context) ?: return WidgetState.SignedOut
        val today = WidgetLogic.today(WidgetGraph.clock())
        val todo = store.entry("todo", uid)
        val habit = store.entry("habit", uid)
        val published = store.publishedSummary(uid, today)
        if (todo?.payload == null || habit?.payload == null) {
            // The dashboard's last published counts keep the 1.1 behaviour until the first native read lands.
            if (published != null) return WidgetState.Ready(SummaryView(published.first, emptyList(), emptyList()), false, published.second)
            val error = todo?.error ?: habit?.error
            return if (error != null) WidgetState.Failed(error) else WidgetState.Loading
        }
        val pending = store.pending(uid)
        val tasks = store.todos(uid).orEmpty()
        val day = store.habitDay(uid)
        val counts = WidgetLogic.summary(tasks, day, today, pending)
        val openTodos = WidgetLogic.todoRows(tasks, today, pending).filter { !it.done }
        val openHabits = WidgetLogic.habitRows(day, today, null, pending).filter { !it.checked }
        val fetchedAt = minOf(todo.fetchedAt, habit.fetchedAt)
        if (published != null && published.second > fetchedAt) {
            return WidgetState.Ready(SummaryView(published.first, openTodos, openHabits), false, published.second)
        }
        val notice = store.notice("todo", uid, WidgetGraph.clock()) ?: store.notice("habit", uid, WidgetGraph.clock()) ?: todo.error ?: habit.error
        return WidgetState.Ready(SummaryView(counts, openTodos, openHabits), todo.offline || habit.offline, fetchedAt, notice)
    }

    fun weatherState(context: Context): WidgetState<Weather> =
        state(context, "weather") { uid, _ -> WidgetStore(context).weather(uid) ?: Weather("", "", emptyList()) }

    /** 관심 종목: the stored snapshot through this widget's settings. No quote is requested here. */
    fun marketState(context: Context, appWidgetId: Int): WidgetState<MarketView> {
        val store = WidgetStore(context)
        val config = store.config(appWidgetId)
        return state(context, "market") { uid, entry ->
            val snapshot = store.marketSnapshot(uid) ?: MarketSnapshot(emptyList(), emptyList(), false)
            MarketLogic.view(snapshot, config.marketHidden.orEmpty(), config.marketLimit, WidgetGraph.clock(), entry.offline)
        }
    }

    // ---- writing -------------------------------------------------------------------------------------------

    /** Shows the change at once, queues it, and asks WorkManager to send it when the network is available. */
    suspend fun submit(context: Context, build: (uid: String, today: String) -> PendingAction?): PendingAction? {
        val app = context.applicationContext
        val uid = WidgetGraph.uid(app) ?: return null
        val action = build(uid, WidgetLogic.today(WidgetGraph.clock())) ?: return null
        WidgetStore(app).run {
            clearNotice(action.scope)
            enqueue(action)
        }
        WidgetUpdater.update(app, WidgetKind.affectedBy(setOf(action.scope)))
        WidgetWork.flush(app)
        return action
    }

    suspend fun toggleTodo(context: Context, taskId: String, dateKey: String, done: Boolean) = submit(context) { uid, today ->
        // A widget drawn yesterday cannot tick today's occurrence; the redraw shows today.
        if (dateKey != today && dateKey != TODO_ANYTIME) null
        else PendingAction(WidgetStore.newId(), uid, PendingAction.TODO_TOGGLE, taskId, dateKey, done)
    }

    suspend fun toggleHabit(context: Context, habitId: String, date: String, checked: Boolean) = submit(context) { uid, today ->
        if (date != today) null else PendingAction(WidgetStore.newId(), uid, PendingAction.HABIT_TOGGLE, habitId, date, checked)
    }

    suspend fun addTodo(context: Context, title: String) = submit(context) { uid, today ->
        WidgetLogic.cleanLine(title)?.let { PendingAction(WidgetStore.newId(), uid, PendingAction.TODO_ADD, WidgetStore.newId(), today, text = it) }
    }

    suspend fun appendMemo(context: Context, memoId: String, line: String) = submit(context) { uid, today ->
        WidgetLogic.cleanLine(line)?.let { PendingAction(WidgetStore.newId(), uid, PendingAction.MEMO_APPEND, memoId, today, text = it) }
    }

    /**
     * Sends queued writes in order. Writes of another account are dropped. A write that can never succeed is dropped
     * and its widget shows 저장하지 못했어요. Returns true when the rest must wait for the network.
     */
    suspend fun flush(context: Context): Boolean {
        val app = context.applicationContext
        val store = WidgetStore(app)
        // A deletion found now stops the flush before anything is sent; that account's queue stays until the user answers.
        val uid = WidgetGraph.uid(app)?.takeIf { AccountWatch.usable(app, it) }
        val source by lazy { WidgetGraph.source(app) }
        val touched = mutableSetOf<String>()
        var retry = false
        // 그뚠 reset (그뚠 데이터만 지우기): work queued before it is never sent. Unreadable generation: wait, never send blind.
        if (uid != null && store.pending(uid).isNotEmpty()) {
            val resetAt = try {
                source.geuttunResetAt(uid)
            } catch (error: CancellationException) {
                throw error
            } catch (error: Exception) {
                // Counts as the first write's failed attempt, like a send that could not reach the server.
                store.pending(uid).firstOrNull()?.let { store.replace(it.copy(attempts = it.attempts + 1)) }
                WidgetUpdater.update(app, WidgetKind.entries.toSet())
                return true
            }
            // The older writes could not be held (the queue file could not be saved): send nothing, try again later.
            val applied = try { store.applyGeuttunReset(uid, resetAt) } catch (error: WidgetStore.StoreWriteFailed) { return true }
            if (applied) {
                WidgetUpdater.update(app, WidgetKind.entries.toSet())
                return false
            }
        }
        for (action in store.allPending()) {
            if (action.uid != uid) {
                // Another (or a deleted) account's write is never sent here and never deleted without that account's
                // cleanup: it stays bound to its uid (released) until that account signs in again or is cleared.
                store.releaseAction(action)
                continue
            }
            try {
                // A reset (그뚠 데이터만 지우기 on another device) may finish while this queue drains: every write reads
                // the generation inside its own transaction and compares it with the one pinned when it was queued
                // (ResetGuard; GeuttunResetPending when it is older), so nothing queued before a reset commits after it.
                // That read is the check: no separate read before each write (docs/memo-performance.md 4.3).
                withContext(ResetGuard(action.resetGen)) {
                    when (action.type) {
                        PendingAction.TODO_TOGGLE -> source.setTodoDone(uid, action.target, action.date, action.done)
                        PendingAction.TODO_ADD -> source.createTodo(uid, action.target, action.text, action.date)
                        PendingAction.HABIT_TOGGLE -> source.setHabitChecked(uid, action.date, action.target, action.done)
                        PendingAction.MEMO_APPEND -> source.appendMemoLine(uid, action.target, action.text, action.id)
                    }
                }
                store.remove(action.id)
                touched += action.scope
            } catch (error: CancellationException) {
                throw error
            } catch (error: GeuttunResetPending) {
                // Held, never sent; if that cannot be saved the rest still is not sent and the next flush tries again.
                try { store.dropBeforeReset(uid, error.resetAt) } catch (failed: WidgetStore.StoreWriteFailed) { return true }
                WidgetUpdater.update(app, WidgetKind.entries.toSet())
                return false
            } catch (error: PermanentWidgetError) {
                // A write that can never succeed is dropped only when its cause is known not to be a deletion of 그뚠
                // data. A deletion removes the memo or task first and writes the reset generation only when it ends
                // (functions/src/accountDeletion.ts complete), so while it runs the generation is still the old one and
                // the server refuses this account's 그뚠 writes (its lock). In this order:
                // 1. markDropped: a receipt write the server refuses while any deletion of this account's data runs;
                // 2. the generation: a reset newer than the edit holds it like every edit from before a reset (never
                //    sent, never deleted without the user's answer);
                // 3. refused without a newer generation (a deletion running, or a cause not settled yet), or either
                //    unreadable: the edit stays queued and is tried again later;
                // 4. accepted without a newer generation: no deletion ran, the item is gone or never takes the edit
                //    (deleted elsewhere, too long): dropped and shown as 저장하지 못했어요.
                // A deletion that ended between 1 and 2 is seen in 2.
                val (writable, resetAt) = try {
                    val accepted = withContext(ResetGuard(action.resetGen)) { source.markDropped(uid, action.id) }
                    accepted to source.geuttunResetAt(uid)
                } catch (failed: CancellationException) {
                    throw failed
                } catch (failed: Exception) {
                    store.replace(action.copy(attempts = action.attempts + 1))
                    retry = true
                    break
                }
                if (PendingAction.predates(action.resetGen, resetAt)) {
                    try { store.dropBeforeReset(uid, resetAt!!) } catch (failed: WidgetStore.StoreWriteFailed) { return true }
                    WidgetUpdater.update(app, WidgetKind.entries.toSet())
                    return false
                }
                if (!writable) {
                    store.replace(action.copy(attempts = action.attempts + 1))
                    retry = true
                    break
                }
                store.remove(action.id)
                store.putNotice(action.scope, uid, SAVE_ERROR, WidgetGraph.clock())
                touched += action.scope
            } catch (error: Exception) {
                store.replace(action.copy(attempts = action.attempts + 1))
                retry = true
                break
            }
        }
        if (touched.isNotEmpty() && uid != null) {
            refresh(app, touched)
            // The queue changed even when the server data equals the optimistic view (or a write was dropped).
            WidgetUpdater.update(app, WidgetKind.affectedBy(touched))
        } else if (retry) WidgetUpdater.update(app, WidgetKind.entries.toSet())
        return retry
    }

    const val SAVE_ERROR = "저장하지 못했어요"
}
