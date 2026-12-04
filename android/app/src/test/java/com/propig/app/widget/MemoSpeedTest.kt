package com.propig.app.widget

import android.content.Context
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
}
