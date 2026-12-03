package com.propig.app.widget

import android.content.Context
import kotlinx.coroutines.test.runTest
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
 * Account deletion (docs/account-deletion-device-contract.md): after the user agrees, this phone forgets the deleted
 * account's local data and keeps another account's data and the widgets' own look. Synthetic uids only.
 */
@RunWith(RobolectricTestRunner::class)
class AccountDeletionTest {
    private lateinit var context: Context
    private lateinit var store: WidgetStore

    @Before fun setUp() {
        context = TestGraph.install()
        store = WidgetStore(context)
        store.setOwner(null)
    }

    private fun signIn(uid: String): String? {
        TestGraph.uid = uid
        store.setOwner(uid)
        return store.session()
    }

    private fun change(requestId: String, uid: String) =
        AppliedChange(requestId, uid, null, null, 1, null, JSONObject().put("theme", "paper"), "d".repeat(32))

    @Test fun forgettingAnotherAccountKeepsTheSignedInAccount() {
        val sessionA = signIn("uid-a")
        assertTrue(store.applyLocally(change("req-a", "uid-a"), sessionA))
        DeviceIdentity.get(context, "uid-a")
        store.putConfig(5, WidgetConfig(opacity = 70, themeOverride = ThemeChoice("paper", null), overrideUid = "uid-a"))

        val sessionB = signIn("uid-b")
        assertTrue(store.applyLocally(change("req-b", "uid-b"), sessionB))
        assertTrue(store.putRemoteMirror("uid-b", sessionB, DeviceSettings(3, ThemeChoice("calm", null)), ThemeChoice("calm", "plum")))
        val idB = DeviceIdentity.get(context, "uid-b")
        store.putConfig(6, WidgetConfig(opacity = 80, themeOverride = ThemeChoice("calm", null), overrideUid = "uid-b"))

        GeuttunWidgets.forgetAccountNow(context, "uid-a")

        assertEquals("uid-b", store.owner())
        assertEquals(sessionB, store.session())
        assertTrue(store.journal("uid-a").isEmpty())
        assertEquals(listOf("req-b"), store.journal("uid-b").map { it.requestId })
        assertNotNull(store.deviceSettings("uid-b"))
        assertNull(DeviceIdentity.existing(context, "uid-a"))
        assertEquals(idB, DeviceIdentity.existing(context, "uid-b"))
        // The deleted account's web override goes; the widget keeps its opacity.
        val raw5 = WidgetConfig.fromJson(JSONObject(context.getSharedPreferences("geuttun-widget-config", Context.MODE_PRIVATE).getString("w5", "{}")!!))
        assertEquals(70, raw5.opacity)
        assertTrue(raw5.themeOverride.isEmpty)
        assertNull(raw5.overrideUid)
        assertEquals("uid-b", store.config(6).overrideUid)
    }

    @Test fun forgettingTheSignedInAccountClearsItsSessionCachesAndQueue() {
        val session = signIn("uid-a")
        store.putEntry("todo", CacheEntry("uid-a", TestGraph.NOW, false, null, JSONObject().put("tasks", org.json.JSONArray())))
        store.enqueue(PendingAction(WidgetStore.newId(), "uid-a", "todo", "t1", "2026-12-03", done = true))
        assertTrue(store.applyLocally(change("req-a", "uid-a"), session))
        assertTrue(store.putRemoteMirror("uid-a", session, DeviceSettings(2, ThemeChoice("paper", null)), ThemeChoice("paper", null)))
        DeviceIdentity.get(context, "uid-a")
        DeviceIdentity.prefs(context).edit().putString("push.uid-a", "{}").putString("sync.uid-a", "{}").commit()

        GeuttunWidgets.forgetAccountNow(context, "uid-a")

        assertNull(store.owner())
        assertNull(store.session())
        assertNull(store.entry("todo", "uid-a"))
        assertTrue(store.allPending().isEmpty())
        assertTrue(store.journal("uid-a").isEmpty())
        assertNull(store.deviceSettings("uid-a"))
        assertNull(store.accountTheme("uid-a"))
        val prefs = DeviceIdentity.prefs(context)
        assertTrue(listOf("id.uid-a", "push.uid-a", "sync.uid-a").none(prefs::contains))
    }

    @Test fun workQueuedBeforeAGeuttunResetIsNeverSent() = runTest {
        signIn("uid-a")
        val source = TestGraph.source
        source.tasks += TodoTask("t1", "장보기", "2026-12-02", "", "once")
        store.enqueue(PendingAction(WidgetStore.newId(), "uid-a", PendingAction.TODO_TOGGLE, "t1", "2026-12-02", done = true))
        source.resetAt = TestGraph.NOW // another device ran 그뚠 데이터만 지우기 while this write waited

        assertFalse(WidgetRepository.flush(context))
        assertTrue("nothing from before the reset reaches the server", source.writes.isEmpty())
        assertTrue(store.pending("uid-a").isEmpty())

        // Work queued after the reset was applied is sent as usual.
        store.enqueue(PendingAction(WidgetStore.newId(), "uid-a", PendingAction.TODO_TOGGLE, "t1", "2026-12-02", done = true))
        assertFalse(WidgetRepository.flush(context))
        assertEquals(listOf("todo:t1:2026-12-02:true"), source.writes)
    }

    @Test fun anUnreadableResetGenerationSendsNothing() = runTest {
        signIn("uid-a")
        val source = TestGraph.source
        store.enqueue(PendingAction(WidgetStore.newId(), "uid-a", PendingAction.TODO_TOGGLE, "t1", "2026-12-02", done = true))
        source.offline = true
        assertTrue("retry later", WidgetRepository.flush(context))
        assertTrue(source.writes.isEmpty())
        assertEquals(1, store.pending("uid-a").single().attempts)
    }

    @Test fun aGenerationAlreadyAppliedKeepsNewWork() {
        signIn("uid-a")
        assertFalse("first sight with nothing queued only records", store.applyGeuttunReset("uid-a", 1_000L))
        store.enqueue(PendingAction(WidgetStore.newId(), "uid-a", PendingAction.TODO_TOGGLE, "t1", "2026-12-02", done = true))
        assertFalse(store.applyGeuttunReset("uid-a", 1_000L))
        assertEquals(1, store.pending("uid-a").size)
        assertTrue("a newer reset drops it", store.applyGeuttunReset("uid-a", 2_000L))
        assertTrue(store.pending("uid-a").isEmpty())
    }
}
