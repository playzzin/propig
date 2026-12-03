package com.propig.app.widget

import android.content.Context
import androidx.work.WorkInfo
import androidx.work.WorkManager
import kotlinx.coroutines.test.runTest
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Before
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner

/** Offline queue, flushing, refresh states, account changes and push handling. */
@RunWith(RobolectricTestRunner::class)
class WidgetSyncTest {
    private lateinit var context: Context
    private val source get() = TestGraph.source
    private val today = TestGraph.TODAY

    @Before fun setUp() {
        context = TestGraph.install()
    }

    @Test fun checkShowsAtOnceAndWaitsOfflineThenSends() = runTest {
        source.tasks += TodoTask("t1", "장보기", today, "", "once")
        WidgetRepository.refresh(context, setOf("todo"), onlyInstalled = false)
        source.offline = true

        WidgetRepository.toggleTodo(context, "t1", today, true)
        val shown = (WidgetRepository.todoState(context) as WidgetState.Ready).data.single()
        assertTrue("the tap shows immediately", shown.done && shown.pending)

        assertTrue("offline: keep the write and retry", WidgetRepository.flush(context))
        assertEquals(1, WidgetStore(context).pending("uid-a").size)
        assertEquals(1, WidgetStore(context).pending("uid-a").single().attempts)

        source.offline = false
        assertFalse(WidgetRepository.flush(context))
        assertEquals(listOf("todo:t1:$today:true"), source.writes)
        assertTrue(WidgetStore(context).pending("uid-a").isEmpty())
        // No widget is placed in this test, so read explicitly (a placed widget is refreshed by flush).
        WidgetRepository.refresh(context, setOf("todo"), onlyInstalled = false)
        val synced = (WidgetRepository.todoState(context) as WidgetState.Ready).data.single()
        assertTrue(synced.done && !synced.pending)
    }

    @Test fun repeatedTogglesSendOnlyTheLastState() = runTest {
        WidgetRepository.toggleHabit(context, "h1", today, true)
        WidgetRepository.toggleHabit(context, "h1", today, false)
        WidgetRepository.toggleHabit(context, "h1", today, true)
        assertEquals(1, WidgetStore(context).pending("uid-a").size)
        WidgetRepository.flush(context)
        assertEquals(listOf("habit:h1:true"), source.writes)
    }

    @Test fun addsAndMemoLinesKeepTheirOrder() = runTest {
        source.memos += MemoNote("m1", "장보기", true, false, 1)
        WidgetRepository.addTodo(context, "  우유 사기 ")
        WidgetRepository.appendMemo(context, "m1", "달걀")
        WidgetRepository.appendMemo(context, "m1", "사과")
        WidgetRepository.flush(context)
        assertEquals(listOf("add:우유 사기", "memo:m1:달걀", "memo:m1:사과"), source.writes)
        assertEquals("장보기\n달걀\n사과", source.memos.single().content)
    }

    @Test fun aRepeatedOrSuffixLineIsStillAdded() = runTest {
        source.memos += MemoNote("m1", "프로젝트 회의", true, false, 1)
        WidgetRepository.appendMemo(context, "m1", "회의")      // a suffix of the last line
        WidgetRepository.appendMemo(context, "m1", "회의")      // the same line again, on purpose
        WidgetRepository.flush(context)
        assertEquals("프로젝트 회의\n회의\n회의", source.memos.single().content)
    }

    @Test fun aRetryAfterALostReplyDoesNotDuplicateTheLine() = runTest {
        source.memos += MemoNote("m1", "장보기", true, false, 1)
        WidgetRepository.appendMemo(context, "m1", "우유")
        source.loseNextReply = true
        assertTrue("lost reply: keep the entry and retry", WidgetRepository.flush(context))
        assertEquals(1, WidgetStore(context).allPending().size)
        // Another device adds a line before the retry; the retry must not add 우유 again.
        source.memos.replaceAll { it.copy(content = it.content + "\n달걀") }
        assertFalse(WidgetRepository.flush(context))
        assertEquals("장보기\n우유\n달걀", source.memos.single().content)
        assertTrue(WidgetStore(context).allPending().isEmpty())
    }

    @Test fun aWriteThatTimesOutIsRetriedNotDropped() = runTest {
        source.tasks += TodoTask("t1", "장보기", today, "", "once")
        WidgetRepository.toggleTodo(context, "t1", today, true)
        source.writeDelay = 60_000 // longer than the write deadline
        assertTrue("a timeout is a retry, not a cancellation", WidgetRepository.flush(context))
        assertEquals(1, WidgetStore(context).pending("uid-a").size)
        assertFalse(WidgetRepository.flush(context))
        assertEquals(listOf("todo:t1:$today:true"), source.writes)
    }

    @Test fun summaryFrom11KeepsShowingAfterAnOfflineUpdate() = runTest {
        // What the 1.1 TodayWidget stored before the update; no native read has happened (offline).
        context.getSharedPreferences(WidgetStore.LEGACY_TODAY, Context.MODE_PRIVATE).edit().clear()
            .putString("uid", "uid-a").putString("date", today).putLong("updatedAt", 1234)
            .putInt("todoDone", 2).putInt("todoTotal", 5).putInt("habitDone", 1).putInt("habitTotal", 3).commit()
        source.offline = true
        WidgetRepository.refresh(context, setOf("todo", "habit"), onlyInstalled = false)
        val shown = WidgetRepository.summaryState(context) as WidgetState.Ready
        assertEquals(SummaryCounts(2, 5, 1, 3), shown.data.counts)
        assertEquals(1234L, shown.updatedAt)
        // Yesterday's or another account's 1.1 counts are not shown.
        context.getSharedPreferences(WidgetStore.LEGACY_TODAY, Context.MODE_PRIVATE).edit().putString("date", "2026-12-01").commit()
        assertFalse(WidgetRepository.summaryState(context) is WidgetState.Ready)
    }

    @Test fun yesterdaysWidgetCannotTickToday() = runTest {
        assertNull(WidgetRepository.toggleHabit(context, "h1", "2026-12-01", true))
        assertNull(WidgetRepository.toggleTodo(context, "t1", "2026-12-01", true))
        assertTrue(WidgetStore(context).allPending().isEmpty())
    }

    @Test fun aDeletedItemIsDroppedWithANotice() = runTest {
        source.tasks += TodoTask("gone", "삭제됨", today, "", "once")
        WidgetRepository.refresh(context, setOf("todo"), onlyInstalled = false)
        source.missing += "gone"
        WidgetRepository.toggleTodo(context, "gone", today, true)
        assertFalse(WidgetRepository.flush(context))
        assertTrue(WidgetStore(context).allPending().isEmpty())
        assertEquals(WidgetRepository.SAVE_ERROR, (WidgetRepository.todoState(context) as WidgetState.Ready).notice)
    }

    @Test fun anotherAccountsQueueIsNeverSent() = runTest {
        WidgetRepository.toggleHabit(context, "h1", today, true)
        TestGraph.uid = "uid-b"
        WidgetRepository.flush(context)
        assertTrue(source.writes.isEmpty())
        assertTrue(WidgetStore(context).allPending().isEmpty())
    }

    @Test fun accountChangeClearsCachedDataQueueAndSelections() = runTest {
        source.tasks += TodoTask("t1", "비밀 할 일", today, "", "once")
        WidgetRepository.refresh(context, setOf("todo"), onlyInstalled = false)
        WidgetRepository.toggleTodo(context, "t1", today, true)
        val store = WidgetStore(context)
        store.putConfig(5, WidgetConfig(WidgetTheme.DEVICE, 70, memoId = "m1", marketHidden = listOf("005930")))

        assertTrue(store.setOwner("uid-b"))
        TestGraph.uid = "uid-b"
        assertEquals(WidgetState.Loading, WidgetRepository.todoState(context))
        assertTrue(store.allPending().isEmpty())
        assertEquals(WidgetConfig(WidgetTheme.DEVICE, 70), store.config(5))
        assertFalse("same account is not a change", store.setOwner("uid-b"))
    }

    @Test fun fiveStates() = runTest {
        TestGraph.uid = null
        assertEquals(WidgetState.SignedOut, WidgetRepository.todoState(context))
        TestGraph.uid = "uid-a"
        assertEquals(WidgetState.Loading, WidgetRepository.todoState(context))

        source.offline = true
        WidgetRepository.refresh(context, setOf("todo"), onlyInstalled = false)
        assertTrue("no data and no network is an error screen", WidgetRepository.todoState(context) is WidgetState.Failed)

        source.offline = false
        WidgetRepository.refresh(context, setOf("todo"), onlyInstalled = false)
        val empty = WidgetRepository.todoState(context) as WidgetState.Ready
        assertTrue(empty.data.isEmpty() && !empty.offline)

        source.offline = true
        WidgetRepository.refresh(context, setOf("todo"), onlyInstalled = false)
        val offline = WidgetRepository.todoState(context) as WidgetState.Ready
        assertTrue("last data stays, marked offline with its time", offline.offline && offline.updatedAt == TestGraph.NOW)
    }

    @Test fun summaryUsesNativeDataOrTheDashboardsPublishedCounts() = runTest {
        val store = WidgetStore(context)
        store.putPublishedSummary("uid-a", today, SummaryCounts(1, 2, 3, 4), at = 5)
        assertEquals(SummaryCounts(1, 2, 3, 4), (WidgetRepository.summaryState(context) as WidgetState.Ready).data.counts)
        source.tasks += TodoTask("t1", "a", today, "", "once")
        source.habitDay = HabitDay(today, listOf(HabitDef("h1", "물", 0, "check")), emptySet(), emptySet())
        WidgetRepository.refresh(context, setOf("todo", "habit"), onlyInstalled = false)
        val view = (WidgetRepository.summaryState(context) as WidgetState.Ready).data
        assertEquals(SummaryCounts(0, 1, 0, 1), view.counts)
        assertEquals(listOf("t1"), view.openTodos.map { it.taskId })
    }

    @Test fun pushRefreshesOnlyTheNamedScopes() {
        assertEquals(emptySet<String>(), GeuttunMessagingService.handle(context, mapOf("kind" to "other", "scopes" to "todo")))
        assertEquals(setOf("todo", "habit"), GeuttunMessagingService.handle(context, mapOf("kind" to "geuttun-widget-refresh", "scopes" to "habit,summary", "at" to "1")))
        val manager = WorkManager.getInstance(context)
        val infos = manager.getWorkInfosForUniqueWork("geuttun-widgets-refresh-habit-todo").get()
        assertEquals(1, infos.size)
        assertEquals(WorkInfo.State.SUCCEEDED, infos.single().state)
        // market: only the watch list is re-read (MarketWidgetTest); quotes are never requested.
        assertEquals(setOf("market"), GeuttunMessagingService.handle(context, mapOf("kind" to "geuttun-widget-refresh", "scopes" to "market")))
    }

    @Test fun anEchoedPushWithUnchangedDataDoesNotRedraw() = runTest {
        source.tasks += TodoTask("t1", "a", today, "", "once")
        WidgetRepository.refresh(context, setOf("todo"), onlyInstalled = false)
        val before = WidgetStore(context).entry("todo", "uid-a")!!.payload.toString()
        WidgetRepository.refresh(context, setOf("todo"), onlyInstalled = false)
        assertEquals(before, WidgetStore(context).entry("todo", "uid-a")!!.payload.toString())
    }

    @Test fun deviceIdAdoptsTheDashboardIdOnce() {
        val web = "0123456789abcdef0123456789abcdef"
        assertEquals(web, DeviceIdentity.get(context, "acct-1", web))
        assertEquals(web, DeviceIdentity.get(context, "acct-1", "ffffffffffffffffffffffffffffffff"))
        val fresh = DeviceIdentity.get(context, "acct-2", "not-hex")
        assertTrue(fresh.matches(Regex("^[a-f0-9]{32}$")))
    }
}
