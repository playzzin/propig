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
        // Kept bound to uid-a (out of the active queue) until the user answers; never deleted here.
        assertTrue(store.pending("uid-a").isEmpty())
        assertEquals("the write waits for the user's answer", listOf("t1"), store.held("uid-a").map { it.action.target })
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
        // An entry of uid-a still in the active queue (as an older build left it) is released, not deleted.
        store.enqueue(toggle("uid-a", "t2"))

        WidgetRepository.flush(context)

        assertTrue(store.pending("uid-a").isEmpty())
        assertEquals(listOf("t1", "t2"), store.held("uid-a").map { it.action.target })
        assertTrue(source.writes.isEmpty())
    }

    /**
     * Codex recheck of 7996509 (item 2): the deletion is found by the app's web screen. Its order is AuthContext:
     * the session ends (syncMobileWidgetAccount(null) → setAccount(null)), then the Auth check marks the account
     * (markAccountDeleted), then another account signs in (setAccount(uid-b)). The deleted account's unsent writes must
     * survive all three, never be sent or shown for uid-b, and go only with that account's cleanup.
     */
    @Test fun theDeletedAccountsQueueSurvivesSignOutMarkAndAnotherSignIn() = runTest {
        source.tasks += TodoTask("t1", "장보기", TestGraph.TODAY, "", "once")
        store.enqueue(toggle("uid-a", "t1"))

        GeuttunWidgets.setAccount(context, null) // the web session of uid-a ended
        TestGraph.uid = null
        GeuttunWidgets.markAccountDeleted(context, "uid-a", "a@example.test")
        TestGraph.uid = "uid-b"
        GeuttunWidgets.setAccount(context, "uid-b")
        WidgetRepository.flush(context)

        assertTrue("nothing of uid-a is sent", source.writes.isEmpty())
        assertTrue("nothing of uid-a is queued or shown for uid-b", store.allPending().isEmpty())
        assertEquals(listOf("t1"), store.held("uid-a").map { it.action.target })
        GeuttunWidgets.forgetAccountNow(context, "uid-a")
        assertTrue("the user's agreement clears it", store.held("uid-a").isEmpty())
    }

    @Test fun aSignedOutAccountsWritesReturnWhenItSignsInAgain() = runTest {
        source.tasks += TodoTask("t1", "장보기", TestGraph.TODAY, "", "once")
        store.enqueue(toggle("uid-a", "t1"))
        store.setOwner(null)
        assertTrue(store.allPending().isEmpty())
        assertEquals(1, store.held("uid-a").size)

        store.setOwner("uid-a")
        assertFalse(WidgetRepository.flush(context))

        assertEquals(listOf("todo:t1:${TestGraph.TODAY}:true"), source.writes)
        assertTrue(store.held("uid-a").isEmpty())
    }

    /** Codex recheck of 7996509 (item 1): a 그뚠 reset holds the older writes; they are never sent and never deleted unasked. */
    @Test fun aResetHoldsOlderWritesUntilTheUserAgrees() = runTest {
        source.tasks += TodoTask("t1", "장보기", TestGraph.TODAY, "", "once")
        store.enqueue(toggle("uid-a", "t1"))
        source.resetAt = TestGraph.NOW

        assertFalse(WidgetRepository.flush(context))

        assertTrue(source.writes.isEmpty())
        assertTrue(store.pending("uid-a").isEmpty())
        val held = store.held("uid-a").single()
        assertEquals(WidgetStore.HELD_RESET, held.reason)
        assertEquals(TestGraph.NOW, held.resetAt)
        val summary = JSONArray(GeuttunWidgets.heldWork(context)).getJSONObject(0)
        assertEquals("uid-a", summary.getString("uid"))
        assertEquals(1, summary.getInt("count"))
        // Signing out and in again does not bring a reset-held write back.
        store.setOwner(null)
        store.setOwner("uid-a")
        assertFalse(WidgetRepository.flush(context))
        assertTrue(source.writes.isEmpty())
        assertTrue(GeuttunWidgets.clearHeldWork(context, "uid-a", TestGraph.NOW))
        assertTrue(store.held("uid-a").isEmpty())
        assertEquals(0, JSONArray(GeuttunWidgets.heldWork(context)).length())
    }

    @Test fun aResetDuringTheDrainHoldsTheRestOfTheOldQueue() = runTest {
        source.tasks += TodoTask("t1", "장보기", TestGraph.TODAY, "", "once")
        source.tasks += TodoTask("t2", "운동", TestGraph.TODAY, "", "once")
        store.enqueue(toggle("uid-a", "t1"))
        store.enqueue(toggle("uid-a", "t2"))
        source.afterWrite = { source.resetAt = TestGraph.NOW; source.afterWrite = null }

        WidgetRepository.flush(context)

        assertEquals(listOf("todo:t1:${TestGraph.TODAY}:true"), source.writes)
        assertEquals(listOf("t2"), store.held("uid-a").map { it.action.target })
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

    @Test fun aResetMakesThePushTargetAndDeviceEntryBeWrittenAgain() = runTest {
        // Registered before the reset: the same token and device, written moments ago (skipped for up to a week).
        val prefs = DeviceIdentity.prefs(context)
        val deviceId = DeviceIdentity.get(context, "uid-a")
        prefs.edit()
            .putString("push.uid-a", JSONObject().put("token", "fcm-token").put("device", deviceId).put("at", TestGraph.NOW).toString())
            .putString("sync.uid-a", JSONObject().put("sig", "same").put("at", TestGraph.NOW).toString())
            .putString("push.uid-b", JSONObject().put("token", "other").put("device", "d").put("at", TestGraph.NOW).toString())
            .commit()
        // Another device's 그뚠 reset removed pushTargets/{id} and devices/{id}; this phone learns it at its refresh.
        source.resetAt = TestGraph.NOW - 1_000

        WidgetRepository.refresh(context, setOf("todo"), onlyInstalled = false)

        assertNull("the push registration is written again", prefs.getString("push.uid-a", null))
        assertNull("the device entry is uploaded again", prefs.getString("sync.uid-a", null))
        assertEquals("same device ID", deviceId, DeviceIdentity.existing(context, "uid-a"))
        assertNotNull("another account's registration stays", prefs.getString("push.uid-b", null))
        assertEquals("registration runs now", 1, TestGraph.reregistered)

        // The same reset again (another refresh): nothing more.
        WidgetRepository.refresh(context, setOf("todo"), onlyInstalled = false)
        assertEquals(1, TestGraph.reregistered)

        // A reset that also held queued writes re-registers too.
        store.enqueue(toggle("uid-a", "t9"))
        source.resetAt = TestGraph.NOW
        WidgetRepository.flush(context)
        assertEquals(2, TestGraph.reregistered)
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
