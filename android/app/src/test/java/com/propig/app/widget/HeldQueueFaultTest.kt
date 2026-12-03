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
 * Codex recheck of cfe87bc (items 3 and 4): failure injection over every step that moves unsent widget writes between
 * the active queue and the held list, and over the 그뚠 question's clearing. A clean run counts the commits of the
 * queue file; then, for each commit, a run fails exactly that commit once (a full disk, a process killed mid-write) and
 * retries the step the way the next flush, sign-in or tap would. After every attempt:
 * 1. nothing held for a reset (or pinned before it) is sent;
 * 2. no write disappears without the user's agreement;
 * 3. no write is in the queue and the held list at once, or twice in either (retries do not duplicate);
 * 4. [지우기] for the reset the question showed clears only what that reset (or an earlier one) held.
 */
@RunWith(RobolectricTestRunner::class)
class HeldQueueFaultTest {
    private lateinit var context: Context
    private val source get() = TestGraph.source
    private val firstReset = TestGraph.NOW - 2_000
    private val secondReset = TestGraph.NOW - 1_000

    @Before fun setUp() {
        context = fresh()
    }

    private fun fresh(): Context {
        // Each run of the matrix starts from an empty install: the app data of one test method survives between runs.
        val base = androidx.test.core.app.ApplicationProvider.getApplicationContext<Context>()
        for (name in listOf("geuttun-widget-cache", "geuttun-widget-config", "geuttun-widget-queue", "geuttun-device", WidgetStore.LEGACY_TODAY)) {
            base.getSharedPreferences(name, Context.MODE_PRIVATE).edit().clear().commit()
        }
        WidgetStore.commitFault = null
        val app = TestGraph.install()
        TestGraph.uid = "uid-a"
        for (task in listOf("t1", "t2", "t3")) source.tasks += TodoTask(task, task, TestGraph.TODAY, "", "once")
        return app
    }

    private fun toggle(id: String, task: String) =
        PendingAction(id, "uid-a", PendingAction.TODO_TOGGLE, task, TestGraph.TODAY, done = true)

    private class Run {
        val alive = mutableSetOf<String>()
        val cleared = mutableSetOf<String>()
    }

    private fun step(block: suspend (WidgetStore) -> Boolean) = block

    /** Each step returns true once it is done; a false (or a failed commit) is retried. */
    private fun steps(run: Run): List<Pair<String, suspend (WidgetStore) -> Boolean>> = listOf(
        "queue a1 and a2" to step { store ->
            runCatching {
                if (store.allPending().none { it.id == "a1" }) store.enqueue(toggle("a1", "t1"))
                if (store.allPending().none { it.id == "a2" }) store.enqueue(toggle("a2", "t2"))
            }.isSuccess.also { if (it) run.alive += listOf("a1", "a2") }
        },
        "sign out (release)" to step { store -> store.setOwner(null); true },
        "sign in again (restore)" to step { store ->
            store.setOwner("uid-a")
            store.held("uid-a").none { it.reason == WidgetStore.HELD_RELEASE }
        },
        "first reset (hold before sending)" to step { store ->
            source.resetAt = firstReset
            !WidgetRepository.flush(context) && store.seenReset("uid-a") == firstReset
        },
        "queue a3 after the first reset" to step { store ->
            runCatching { if (store.allPending().none { it.id == "a3" }) store.enqueue(toggle("a3", "t3")) }
                .isSuccess.also { if (it) run.alive += "a3" }
        },
        "second reset (hold a3)" to step { store ->
            source.resetAt = secondReset
            !WidgetRepository.flush(context) && store.seenReset("uid-a") == secondReset
        },
        "[지우기] shown for the first reset" to step { store ->
            val shown = store.held("uid-a").filter { it.resetAt != null && it.resetAt!! <= firstReset }.map { it.action.id }
            GeuttunWidgets.clearHeldWork(context, "uid-a", firstReset).also { if (it) { run.cleared += shown; run.alive -= shown.toSet() } }
        },
    )

    private fun checkInvariants(store: WidgetStore, label: String, run: Run) {
        val queued = store.allPending().map { it.id }
        val held = store.held("uid-a").map { it.action.id }
        val all = queued + held
        assertTrue("$label: nothing held is sent (1): ${source.writes}", source.writes.isEmpty())
        for (id in run.alive) assertTrue("$label: $id is kept (2): queue $queued, held $held", id in all)
        assertEquals("$label: no write twice (3): queue $queued, held $held", all.size, all.toSet().size)
        for (id in run.cleared) assertTrue("$label: $id stays cleared", id !in all)
    }

    private suspend fun runScenario(failing: Int?) {
        val run = Run()
        for ((label, step) in steps(run)) {
            var done = false
            for (attempt in 0 until 3) {
                val store = WidgetStore(context)
                done = runCatching { step(store) }.getOrDefault(false)
                checkInvariants(store, "$label (fault at commit $failing, attempt $attempt)", run)
                if (done) break
            }
            assertTrue("$label finishes once the disk works again (fault at commit $failing)", done)
        }
        val held = WidgetStore(context).held("uid-a")
        // 4: what the second reset held is left for its own question; nothing of the first reset is.
        assertTrue("a3 stays held for the second reset (fault at commit $failing): $held",
            held.any { it.action.id == "a3" && it.resetAt == secondReset })
        assertTrue("only the second reset's writes are left (fault at commit $failing): $held", held.all { it.resetAt == secondReset })
    }

    @Test fun everyCommitThatFailsOnceKeepsTheInvariants() = runTest {
        var commits = 0
        WidgetStore.commitFault = { commits += 1; false }
        runScenario(null)
        val total = commits
        assertTrue("the scenario writes the queue file ($total commits)", total >= 6)
        for (failing in 1..total) {
            context = fresh()
            var seen = 0
            WidgetStore.commitFault = { seen += 1; seen == failing }
            runScenario(failing)
        }
        WidgetStore.commitFault = null
    }
}
