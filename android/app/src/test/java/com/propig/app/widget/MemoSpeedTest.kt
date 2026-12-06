package com.propig.app.widget

import android.content.Context
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch
import kotlinx.coroutines.test.runTest
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Before
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner

/**
 * Server round trips of the memo widget (docs/memo-performance.md 4.3 and 4.4): a widget memo line reads the 그뚠 reset
 * generation once before the queue and once inside its transaction (FakeSource.guard), and a refresh reads its scopes
 * while the generation is read. The reset guarantees stay: nothing queued before a reset is sent, and nothing read
 * before a reset this refresh applies is stored. Synthetic uids only.
 */
@RunWith(RobolectricTestRunner::class)
class MemoSpeedTest {
    private lateinit var context: Context
    private val source get() = TestGraph.source
    private val store get() = WidgetStore(context)

    @Before fun setUp() {
        context = TestGraph.install()
    }

    @Test fun aMemoLineReadsTheResetGenerationOnceBeforeTheQueue() = runTest {
        source.memos += MemoNote("m1", "장보기", true, false, 1)
        store.enqueue(PendingAction(WidgetStore.newId(), "uid-a", PendingAction.MEMO_APPEND, "m1", TestGraph.TODAY, text = "달걀"))

        assertTrue("sent", !WidgetRepository.flush(context))

        assertEquals(listOf("memo:m1:달걀"), source.writes)
        // develop read it three times: before the queue, again before the write, and before the refresh that follows.
        assertEquals("once for the queue, once with the refresh's reads", 2, source.reads.count { it == "reset" })
        assertTrue(store.pending("uid-a").isEmpty())
    }

    @Test fun aResetBeforeTheWriteStillHoldsTheMemoLine() = runTest {
        source.memos += MemoNote("m1", "장보기", true, false, 1)
        store.enqueue(PendingAction(WidgetStore.newId(), "uid-a", PendingAction.MEMO_APPEND, "m1", TestGraph.TODAY, text = "달걀"))
        store.enqueue(PendingAction(WidgetStore.newId(), "uid-a", PendingAction.MEMO_APPEND, "m1", TestGraph.TODAY, text = "사과"))
        // Another device runs 그뚠 데이터만 지우기 right after the queue's check answered (no reset yet): the write's own
        // transaction read refuses the first line, and both are held.
        val fake = source
        val resetAfterTheQueueCheck = object : WidgetDataSource by fake {
            override suspend fun geuttunResetAt(uid: String): Long? = fake.geuttunResetAt(uid).also { fake.resetAt = TestGraph.NOW }
        }
        WidgetGraph.source = { resetAfterTheQueueCheck }

        WidgetRepository.flush(context)

        assertTrue("nothing from before the reset reaches the server", source.writes.isEmpty())
        assertEquals("both lines held, never sent", listOf("달걀", "사과"), store.held("uid-a").map { it.action.text })
        assertTrue(store.pending("uid-a").isEmpty())
    }

    @Test fun aRefreshReadsTheMemosWhileTheResetGenerationIsRead() = runTest {
        source.memos += MemoNote("m1", "장보기", true, false, 1)
        source.resetReadDelay = 50

        WidgetRepository.refresh(context, setOf("memo", "todo"), onlyInstalled = false)

        // The memo read went out before the generation answered (develop: only after it).
        assertTrue(source.reads.toString(), source.reads.indexOf("memos") < source.reads.indexOf("reset-end"))
        assertEquals("장보기", store.memos("uid-a")!!.single().content)
    }

    @Test fun readsThatMayPredateAResetThisRefreshAppliesAreReadAgain() = runTest {
        // A copy from before the reset is on the widget.
        source.memos += MemoNote("m1", "지운 메모", true, false, 1)
        WidgetRepository.refresh(context, setOf("memo"), onlyInstalled = false)
        assertEquals("지운 메모", store.memos("uid-a")!!.single().content)

        // 그뚠 데이터만 지우기 on another device. The read that goes out with the check still sees the old list.
        source.reads.clear()
        source.resetAt = TestGraph.NOW + 1
        source.resetReadDelay = 50
        source.memosForRead = { read -> if (read == 1) listOf(MemoNote("m1", "지운 메모", true, false, 1)) else emptyList() }

        WidgetRepository.refresh(context, setOf("memo"), onlyInstalled = false)

        assertEquals("read again after the reset", 2, source.reads.count { it == "memos" })
        assertTrue("nothing from before the reset is stored", store.memos("uid-a").orEmpty().isEmpty())
    }

    /**
     * Codex review of 49ac6cd: the first reset this install sees, with nothing cached or queued, records the generation
     * without dropping anything (applyGeuttunReset answers false). The read that went out with the check still predates
     * it and must not be stored.
     */
    @Test fun theFirstResetWithNothingCachedOrQueuedStillDropsTheReadThatWentOutWithIt() = runTest {
        source.resetAt = TestGraph.NOW
        source.resetReadDelay = 50
        source.memosForRead = { read -> if (read == 1) listOf(MemoNote("m1", "지운 메모", true, false, 1)) else emptyList() }

        WidgetRepository.refresh(context, setOf("memo"), onlyInstalled = false)

        assertEquals(TestGraph.NOW, store.seenReset("uid-a"))
        assertEquals("read again after the reset", 2, source.reads.count { it == "memos" })
        assertTrue("nothing from before the reset is stored", store.memos("uid-a").orEmpty().isEmpty())
    }

    /** Codex review of 49ac6cd: of two refreshes that overlap, a slow answer of the older one never replaces the newer. */
    @Test fun aLateAnswerOfAnOlderRefreshNeverReplacesANewerOne() = runTest {
        source.memosForRead = { read -> listOf(MemoNote("m1", if (read == 1) "옛 목록" else "새 목록", true, false, 1)) }
        source.memosGate = { read -> if (read == 1) delay(100) }

        val older = launch { WidgetRepository.refresh(context, setOf("memo"), onlyInstalled = false) }
        val newer = launch { delay(10); WidgetRepository.refresh(context, setOf("memo"), onlyInstalled = false) }
        older.join(); newer.join()

        assertEquals("새 목록", store.memos("uid-a")!!.single().content)
    }

    /**
     * Codex review of 49ac6cd: after a reset the device's Firestore cache may still hold the deleted list. An answer from
     * it is not stored until this scope has a server answer from after the reset; then cache answers are fine again.
     */
    @Test fun aDeviceCacheAnswerAfterAResetIsNotStoredBeforeAServerAnswer() = runTest {
        source.memos += MemoNote("m1", "지운 메모", true, false, 1)
        WidgetRepository.refresh(context, setOf("memo"), onlyInstalled = false)

        source.resetAt = TestGraph.NOW + 1
        source.memosFromCache = true // offline: the SDK answers from its cache, which still has the old list
        assertTrue("read again later", WidgetRepository.refresh(context, setOf("memo"), onlyInstalled = false))
        assertTrue("nothing from before the reset is stored", store.memos("uid-a").orEmpty().isEmpty())
        assertTrue(WidgetRepository.memoState(context, 1) is WidgetState.Failed)

        source.memos.clear()
        source.memos += MemoNote("m2", "리셋 뒤 메모", true, false, 2)
        source.memosFromCache = false
        WidgetRepository.refresh(context, setOf("memo"), onlyInstalled = false)
        source.memosFromCache = true
        WidgetRepository.refresh(context, setOf("memo"), onlyInstalled = false)
        assertEquals("리셋 뒤 메모", store.memos("uid-a")!!.single().content)
    }

    /**
     * Codex review of 49ac6cd (develop too): the memo disappears after the write's transaction read the generation,
     * because 그뚠 데이터만 지우기 removed it. The line is from before the reset: held, not dropped as 저장하지 못했어요.
     */
    @Test fun aMemoRemovedByAResetAfterTheGenerationReadIsHeldNotDropped() = runTest {
        source.memos += MemoNote("m1", "장보기", true, false, 1)
        store.enqueue(PendingAction(WidgetStore.newId(), "uid-a", PendingAction.MEMO_APPEND, "m1", TestGraph.TODAY, text = "달걀"))
        source.afterGuard = {
            source.afterGuard = null
            source.resetAt = TestGraph.NOW
            source.missing += "m1"
        }

        WidgetRepository.flush(context)

        assertTrue(source.writes.isEmpty())
        assertEquals("held, never sent", listOf("달걀"), store.held("uid-a").map { it.action.text })
        assertEquals(null, store.notice("memo", "uid-a", TestGraph.NOW))
    }

    @Test fun aMemoDeletedWithoutAResetIsStillReportedAsNotSaved() = runTest {
        store.enqueue(PendingAction(WidgetStore.newId(), "uid-a", PendingAction.MEMO_APPEND, "m1", TestGraph.TODAY, text = "달걀"))
        source.missing += "m1"

        WidgetRepository.flush(context)

        assertTrue(store.held("uid-a").isEmpty())
        assertTrue(store.pending("uid-a").isEmpty())
        assertEquals(WidgetRepository.SAVE_ERROR, store.notice("memo", "uid-a", TestGraph.NOW))
        assertEquals("recorded as dropped only after the server accepted it", 1, source.dropped.size)
    }

    /**
     * Codex review of ef9d0bd (develop too): 그뚠 데이터만 지우기 removes the memo first and writes the reset generation
     * only when it ends. In between the generation is still the old one (or none): the line must not be dropped then,
     * and once the deletion ends with its generation it is held for the user's answer.
     */
    @Test fun aMemoRemovedWhileADeletionRunsStaysQueuedAndIsHeldWhenItEnds() = runTest {
        source.memos += MemoNote("m1", "장보기", true, false, 1)
        store.enqueue(PendingAction(WidgetStore.newId(), "uid-a", PendingAction.MEMO_APPEND, "m1", TestGraph.TODAY, text = "달걀"))
        source.afterGuard = {
            source.afterGuard = null
            source.missing += "m1"
            source.deletionRunning = true
        }

        assertTrue("tried again later", WidgetRepository.flush(context))
        assertEquals("still queued", listOf("달걀"), store.pending("uid-a").map { it.text })
        assertTrue(store.held("uid-a").isEmpty())
        assertEquals(null, store.notice("memo", "uid-a", TestGraph.NOW))
        assertTrue(source.dropped.isEmpty())

        // The deletion ends: its generation appears, and the next flush holds the line for the 그뚠 question.
        source.deletionRunning = false
        source.resetAt = TestGraph.NOW
        WidgetRepository.flush(context)

        assertTrue(source.writes.isEmpty())
        assertEquals("held, never sent", listOf("달걀"), store.held("uid-a").map { it.action.text })
        assertTrue("listed for the user's answer", store.heldSummary().any { it.first == "uid-a" })
        assertEquals(null, store.notice("memo", "uid-a", TestGraph.NOW))
    }

    /** Codex review of ef9d0bd (develop too): a write the server refuses during a deletion (its lock) is not dropped. */
    @Test fun aWriteRefusedWhileADeletionRunsStaysQueued() = runTest {
        source.tasks += TodoTask("t1", "장보기", TestGraph.TODAY, "", "once")
        store.enqueue(PendingAction(WidgetStore.newId(), "uid-a", PendingAction.TODO_TOGGLE, "t1", TestGraph.TODAY, done = true))
        source.deletionRunning = true

        assertTrue(WidgetRepository.flush(context))
        assertEquals(1, store.pending("uid-a").size)
        assertEquals(null, store.notice("todo", "uid-a", TestGraph.NOW))

        source.deletionRunning = false
        source.resetAt = TestGraph.NOW
        WidgetRepository.flush(context)
        assertTrue(source.writes.isEmpty())
        assertEquals(listOf("t1"), store.held("uid-a").map { it.action.target })
    }

    @Test fun aPermanentFailureWhoseCauseCannotBeCheckedStaysQueued() = runTest {
        source.memos += MemoNote("m1", "장보기", true, false, 1)
        store.enqueue(PendingAction(WidgetStore.newId(), "uid-a", PendingAction.MEMO_APPEND, "m1", TestGraph.TODAY, text = "달걀"))
        source.afterGuard = {
            source.afterGuard = null
            source.missing += "m1"
            source.offline = true // the connection drops before the cause can be checked
        }

        assertTrue(WidgetRepository.flush(context))
        assertEquals(1, store.pending("uid-a").size)
        assertEquals(null, store.notice("memo", "uid-a", TestGraph.NOW))
    }
}
