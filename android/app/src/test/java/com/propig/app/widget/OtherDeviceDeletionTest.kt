package com.propig.app.widget

import android.content.Context
import kotlinx.coroutines.test.runTest
import org.json.JSONArray
import org.json.JSONObject
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Before
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner

/**
 * A deletion made on another phone or browser (docs/account-deletion-device-contract.md 2–4): this install stops
 * uploading for the deleted account at once, keeps its data until the user answers, and a 그뚠 reset stops old
 * widget copies from showing the deleted data. Synthetic uids only.
 */
@RunWith(RobolectricTestRunner::class)
class OtherDeviceDeletionTest {
    private lateinit var context: Context
    private lateinit var store: WidgetStore
    private val source get() = TestGraph.source

    @Before fun setUp() {
        context = TestGraph.install()
        store = WidgetStore(context)
    }

    private fun toggle(uid: String, task: String) =
        PendingAction(WidgetStore.newId(), uid, PendingAction.TODO_TOGGLE, task, TestGraph.TODAY, done = true)

    @Test fun authErrorCodesDecideOnlyUserNotFoundAsADeletion() {
        assertEquals(AccountStatus.DELETED, AccountSignal.fromAuthErrorCode("ERROR_USER_NOT_FOUND"))
        assertEquals(AccountStatus.DISABLED, AccountSignal.fromAuthErrorCode("ERROR_USER_DISABLED"))
        assertEquals(AccountStatus.SIGNED_OUT, AccountSignal.fromAuthErrorCode("ERROR_USER_TOKEN_EXPIRED"))
        assertEquals(AccountStatus.SIGNED_OUT, AccountSignal.fromAuthErrorCode("ERROR_INVALID_USER_TOKEN"))
        assertEquals(AccountStatus.TRANSIENT, AccountSignal.fromAuthErrorCode("ERROR_NETWORK_REQUEST_FAILED"))
        assertEquals(AccountStatus.TRANSIENT, AccountSignal.fromAuthErrorCode(null))
    }

    @Test fun aDeletionFoundBeforeAFlushSendsNothingAndKeepsTheQueue() = runTest {
        source.tasks += TodoTask("t1", "장보기", TestGraph.TODAY, "", "once")
        store.enqueue(toggle("uid-a", "t1"))
        WidgetGraph.accountCheck = { _, _ -> AccountStatus.DELETED }

        assertFalse(WidgetRepository.flush(context))

        assertTrue("nothing reaches the server", source.writes.isEmpty())
        assertEquals("the queue waits for the user's answer", 1, store.pending("uid-a").size)
        assertTrue(DeletedAccounts.isGone(context, "uid-a"))
        assertNull("no widget, report or push registration acts for it", WidgetGraph.uid(context))
    }

    @Test fun aTransientAnswerIsNotADeletion() = runTest {
        source.tasks += TodoTask("t1", "장보기", TestGraph.TODAY, "", "once")
        store.enqueue(toggle("uid-a", "t1"))
        WidgetGraph.accountCheck = { _, _ -> AccountStatus.TRANSIENT }

        assertFalse(WidgetRepository.flush(context))

        assertEquals(listOf("todo:t1:${TestGraph.TODAY}:true"), source.writes)
        assertFalse(DeletedAccounts.isGone(context, "uid-a"))
    }

    @Test fun aDeletionFoundBeforeARefreshReadsAndStoresNothing() = runTest {
        source.tasks += TodoTask("t1", "장보기", TestGraph.TODAY, "", "once")
        WidgetGraph.accountCheck = { _, _ -> AccountStatus.DELETED }

        WidgetRepository.refresh(context, setOf("todo"), onlyInstalled = false)

        assertNull(store.entry("todo", "uid-a"))
        assertEquals(WidgetState.SignedOut, WidgetRepository.todoState(context))
    }

    @Test fun aDeletedAccountsQueueSurvivesAnotherAccountsFlush() = runTest {
        store.enqueue(toggle("uid-a", "t1"))
        DeletedAccounts.mark(context, "uid-a", null, TestGraph.NOW)
        TestGraph.uid = "uid-b"
        store.setOwner("uid-b")
        // setOwner cleared the queue of the confirmed account; put the deleted account's entry back as an older build left it.
        store.enqueue(toggle("uid-a", "t1"))

        WidgetRepository.flush(context)

        assertEquals(1, store.pending("uid-a").size)
        assertTrue(source.writes.isEmpty())
    }

    @Test fun theWebScreensMarkIsListedAndForgettingClearsEverything() {
        DeviceIdentity.get(context, "uid-a")
        store.enqueue(toggle("uid-a", "t1"))
        GeuttunWidgets.markAccountDeleted(context, "uid-a", "a@example.test")
        GeuttunWidgets.markAccountDeleted(context, "uid-a", null) // repeated: keeps the email

        val listed = JSONArray(GeuttunWidgets.deletedAccounts(context))
        assertEquals(1, listed.length())
        assertEquals("uid-a", listed.getJSONObject(0).getString("uid"))
        assertEquals("a@example.test", listed.getJSONObject(0).getString("email"))
        assertNull(WidgetGraph.uid(context))

        GeuttunWidgets.forgetAccountNow(context, "uid-a")

        assertFalse(DeletedAccounts.isGone(context, "uid-a"))
        assertEquals(0, JSONArray(GeuttunWidgets.deletedAccounts(context)).length())
        assertTrue(store.pending("uid-a").isEmpty())
        assertNull(DeviceIdentity.existing(context, "uid-a"))
    }

    @Test fun aMarkForOneAccountLeavesAnotherAccountWorking() = runTest {
        DeletedAccounts.mark(context, "uid-b", null, TestGraph.NOW)
        source.tasks += TodoTask("t1", "장보기", TestGraph.TODAY, "", "once")
        store.enqueue(toggle("uid-a", "t1"))

        WidgetRepository.flush(context)

        assertEquals("uid-a", WidgetGraph.uid(context))
        assertEquals(listOf("todo:t1:${TestGraph.TODAY}:true"), source.writes)
    }

    @Test fun aFirstSeenResetDropsCopiesReadBeforeIt() {
        val tasks = JSONObject().put("tasks", JSONArray())
        store.putEntry("todo", CacheEntry("uid-a", TestGraph.NOW - 60_000, false, null, tasks))
        store.putEntry("memo", CacheEntry("uid-a", TestGraph.NOW + 60_000, false, null, JSONObject().put("notes", JSONArray())))

        assertTrue("old copies went", store.applyGeuttunReset("uid-a", TestGraph.NOW))

        assertNull("read before the reset", store.entry("todo", "uid-a"))
        assertNotNull("read after the reset", store.entry("memo", "uid-a"))
        assertEquals(TestGraph.NOW, store.seenReset("uid-a"))
        assertFalse("applied once", store.applyGeuttunReset("uid-a", TestGraph.NOW))
    }

    @Test fun aRefreshAppliesANewResetBeforeReading() = runTest {
        store.putEntry("todo", CacheEntry("uid-a", TestGraph.NOW - 60_000, false, null, JSONObject().put("tasks", JSONArray())))
        source.resetAt = TestGraph.NOW - 1_000

        WidgetRepository.refresh(context, setOf("todo"), onlyInstalled = false)

        assertEquals(TestGraph.NOW - 1_000, store.seenReset("uid-a"))
        assertEquals("filled again from the server", TestGraph.NOW, store.entry("todo", "uid-a")?.fetchedAt)
    }

    @Test fun anUnreadableResetBeforeARefreshChangesNothing() = runTest {
        store.putEntry("todo", CacheEntry("uid-a", TestGraph.NOW - 60_000, false, null, JSONObject().put("tasks", JSONArray())))
        source.resetAt = TestGraph.NOW - 1_000
        source.offline = true

        WidgetRepository.refresh(context, setOf("todo"), onlyInstalled = false)

        assertNull(store.seenReset("uid-a"))
        assertNotNull("kept (shown as offline)", store.entry("todo", "uid-a")?.payload)
    }
}
