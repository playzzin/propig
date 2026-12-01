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
    val writes = mutableListOf<String>()
    val missing = mutableSetOf<String>()

    private fun network() { if (offline) throw IOException("offline") }

    override suspend fun todos(uid: String) = network().let { Fetched(tasks.toList(), false) }
    override suspend fun habits(uid: String, date: String) = network().let { Fetched(habitDay.copy(date = date), false) }
    override suspend fun memos(uid: String) = network().let { Fetched(memos.toList(), false) }
    override suspend fun weather(uid: String, now: Long) = network().let { Fetched(weather, false) }

    override suspend fun setTodoDone(uid: String, taskId: String, dateKey: String, done: Boolean) {
        network()
        if (taskId in missing) throw PermanentWidgetError("deleted")
        writes += "todo:$taskId:$dateKey:$done"
        tasks.replaceAll { if (it.id == taskId) it.copy(completed = if (done) it.completed + dateKey else it.completed - dateKey) else it }
    }

    override suspend fun createTodo(uid: String, taskId: String, title: String, date: String) {
        network()
        writes += "add:$title"
        if (tasks.none { it.id == taskId }) tasks += TodoTask(taskId, title, date, "", "once", createdAt = 1)
    }

    override suspend fun setHabitChecked(uid: String, date: String, habitId: String, checked: Boolean) {
        network()
        writes += "habit:$habitId:$checked"
        habitDay = habitDay.copy(checked = if (checked) habitDay.checked + habitId else habitDay.checked - habitId)
    }

    override suspend fun appendMemoLine(uid: String, memoId: String, line: String) {
        network()
        writes += "memo:$memoId:$line"
        memos.replaceAll { if (it.id == memoId) it.copy(content = WidgetLogic.appendLine(it.content, line)!!) else it }
    }
}

object TestGraph {
    var uid: String? = "uid-a"
    val source = FakeSource()

    fun install(): Context {
        val context = ApplicationProvider.getApplicationContext<Context>()
        WorkManagerTestInitHelper.initializeTestWorkManager(
            context, Configuration.Builder().setExecutor(SynchronousExecutor()).setMinimumLoggingLevel(android.util.Log.DEBUG).build(),
        )
        uid = "uid-a"
        source.offline = false
        source.tasks.clear(); source.memos.clear(); source.writes.clear(); source.missing.clear()
        source.habitDay = HabitDay("", emptyList(), emptySet(), emptySet())
        WidgetGraph.account = { uid }
        WidgetGraph.source = { source }
        WidgetGraph.clock = { NOW }
        WidgetStore(context).setOwner("uid-a")
        WidgetStore(context).clearAccountData()
        return context
    }

    /** 2026-12-02 09:00 local time (a Wednesday). */
    val NOW: Long = java.util.Calendar.getInstance().apply { clear(); set(2026, 11, 2, 9, 0) }.timeInMillis
    const val TODAY = "2026-12-02"
}
