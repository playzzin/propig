package com.propig.app

import android.app.Activity
import android.appwidget.AppWidgetHost
import android.appwidget.AppWidgetHostView
import android.appwidget.AppWidgetManager
import android.content.ComponentName
import android.content.Context
import android.content.Intent
import android.graphics.Bitmap
import android.graphics.Canvas
import android.os.Bundle
import android.os.SystemClock
import android.view.View
import android.view.ViewGroup
import android.widget.LinearLayout
import android.widget.TextView
import androidx.test.ext.junit.runners.AndroidJUnit4
import androidx.test.platform.app.InstrumentationRegistry
import androidx.work.WorkManager
import com.google.firebase.FirebaseApp
import com.google.firebase.FirebaseOptions
import com.google.firebase.auth.FirebaseAuth
import com.google.firebase.firestore.FirebaseFirestore
import com.propig.app.widget.AppliedChange
import com.propig.app.widget.ChangeApplier
import com.propig.app.widget.CommitResult
import com.propig.app.widget.DeviceIdentity
import com.propig.app.widget.DeviceRegistry
import com.propig.app.widget.DeviceSettings
import com.propig.app.widget.Fetched
import com.propig.app.widget.FirestoreSettingsBackend
import com.propig.app.widget.HabitDay
import com.propig.app.widget.MarketList
import com.propig.app.widget.MemoNote
import com.propig.app.widget.SettingsBackend
import com.propig.app.widget.StartResult
import com.propig.app.widget.ThemeChoice
import com.propig.app.widget.ThemeRules
import com.propig.app.widget.TodoTask
import com.propig.app.widget.Weather
import com.propig.app.widget.WidgetConfig
import com.propig.app.widget.WidgetDataSource
import com.propig.app.widget.WidgetGraph
import com.propig.app.widget.WidgetKind
import com.propig.app.widget.WidgetStore
import com.propig.app.widget.WidgetUpdater
import com.propig.app.widget.ui.WidgetPalettes
import kotlinx.coroutines.runBlocking
import kotlinx.coroutines.tasks.await
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertTrue
import org.junit.Before
import org.junit.Test
import org.junit.runner.RunWith
import java.io.File
import java.io.IOException
import kotlin.math.abs

/**
 * Stage 4 round trip on a disposable Android emulator against the Firebase Auth and Firestore emulators on the host
 * (10.0.2.2), project `demo-propig-android-apply`: nothing reaches a real Firebase project. The web side
 * (scripts/verify-geuttun-android-apply-emulator.mjs) creates requests with the shared web code; each method here is
 * one device phase run by scripts/check-android-settings-apply.sh in its own process, so every phase is also an app
 * restart. Widgets are bound once (`register`) and stay bound until `cleanup`.
 */
@RunWith(AndroidJUnit4::class)
class GeuttunSettingsApplyTest {
    private val instrumentation = InstrumentationRegistry.getInstrumentation()
    private val context: Context = instrumentation.targetContext
    private val args: Bundle = InstrumentationRegistry.getArguments()
    private val manager = AppWidgetManager.getInstance(context)
    private val host = AppWidgetHost(context, HOST_ID)
    private val store get() = WidgetStore(context)
    private lateinit var auth: FirebaseAuth
    private lateinit var db: FirebaseFirestore
    private lateinit var uid: String

    @Before fun setUp() = runBlocking<Unit> {
        val app = FirebaseApp.getApps(context).firstOrNull { it.name == APP } ?: FirebaseApp.initializeApp(
            context,
            FirebaseOptions.Builder().setProjectId(PROJECT).setApiKey("demo-key")
                .setApplicationId("1:000000000000:android:0000000000000000").build(),
            APP,
        )
        val address = args.getString("emulatorHost") ?: "10.0.2.2"
        auth = FirebaseAuth.getInstance(app).also { it.useEmulator(address, args.getString("authPort")!!.toInt()) }
        db = FirebaseFirestore.getInstance(app, "pppp").also { it.useEmulator(address, args.getString("firestorePort")!!.toInt()) }
        check(app.options.projectId!!.startsWith("demo-")) { "the round trip only talks to a demo project" }
        if (auth.currentUser == null) signIn()
        uid = auth.currentUser!!.uid
        // Everything this process reads or writes goes to the emulators; data reads for the widgets are offline.
        WidgetGraph.firestore = { db }
        WidgetGraph.settings = { FirestoreSettingsBackend() }
        WidgetGraph.source = { OfflineSource }
        WidgetGraph.account = { c -> auth.currentUser?.uid?.takeIf { it == WidgetStore(c).owner() } }
        WidgetGraph.pushEnabled = false
        // Binding widgets schedules registration and refresh work; the phases run the loop themselves.
        WorkManager.getInstance(context).cancelAllWork()
    }

    private suspend fun signIn() {
        auth.signInWithEmailAndPassword(args.getString("email")!!, args.getString("password")!!).await()
    }

    /** Signs in, registers the device and two widgets (clock, summary) with schemaVersion 2 copies. */
    @Test fun register() = runBlocking<Unit> {
        store.setOwner(uid)
        for (kind in listOf(WidgetKind.CLOCK, WidgetKind.SUMMARY)) {
            if (WidgetUpdater.ids(context, kind).isNotEmpty()) continue
            val id = host.allocateAppWidgetId()
            assertTrue("bound $kind", manager.bindAppWidgetIdIfAllowed(id, ComponentName(context, WidgetUpdater.receivers.getValue(kind))))
            store.putConfig(id, WidgetConfig())
        }
        DeviceIdentity.get(context, uid)
        assertTrue("registered on the emulator", DeviceRegistry.sync(context, force = true))
        cancelWork()
    }

    /** Applies every open request once; a fresh process each time, like a restart. */
    @Test fun apply() = runBlocking<Unit> {
        val report = ChangeApplier.run(context)
        println("GEUTTUN_APPLY applied=${report.applied} rejected=${report.rejected} retry=${report.retry}")
        assertFalse("no network error against the emulator", report.retry)
        assertTrue("every result reached the server", store.journal(uid).isEmpty())
        cancelWork()
    }

    /** The result commit reaches the server but its reply is lost: the run keeps the saved result for the resend. */
    @Test fun applyLosingTheReply() = runBlocking<Unit> {
        WidgetGraph.settings = { object : SettingsBackend by FirestoreSettingsBackend() {
            override suspend fun commitWidget(uid: String, deviceId: String, request: AppliedChange, copy: Map<String, Any?>): CommitResult {
                FirestoreSettingsBackend().commitWidget(uid, deviceId, request, copy)
                throw IOException("reply lost after the commit")
            }
        } }
        val report = ChangeApplier.run(context)
        assertTrue(report.retry)
        assertEquals("saved for the resend", 1, store.journal(uid).size)
        cancelWork()
    }

    /** The connection drops after the local change and before the commit: the request stays applying. */
    @Test fun applyDroppingBeforeTheCommit() = runBlocking<Unit> {
        WidgetGraph.settings = { object : SettingsBackend by FirestoreSettingsBackend() {
            override suspend fun commitWidget(uid: String, deviceId: String, request: AppliedChange, copy: Map<String, Any?>): CommitResult =
                throw IOException("offline before the commit")
        } }
        val report = ChangeApplier.run(context)
        assertTrue(report.retry)
        val saved = store.journal(uid).single()
        assertEquals("the widget already shows the change", saved.next.toString(), store.config(saved.appWidgetId!!).toJson().toString())
        cancelWork()
    }

    /**
     * Review P1: the phone saves 90% but the copy upload fails. The run must leave the web's older request pending and
     * ask to run again; the next normal `apply` uploads 90% first and the request ends as `conflict`.
     */
    @Test fun saveLocallyWhileTheUploadFails() = runBlocking<Unit> {
        val clock = WidgetUpdater.ids(context, WidgetKind.CLOCK).single()
        store.putConfig(clock, store.config(clock).copy(opacity = args.getString("opacity")!!.toInt()))
        WidgetGraph.syncWidgets = { false }
        val report = ChangeApplier.run(context)
        assertTrue("upload failed: run again later", report.retry)
        assertTrue("nothing applied while the local edit is not uploaded", report.applied.isEmpty() && report.rejected.isEmpty())
        cancelWork()
    }

    /**
     * Review P1: after a lost reply the account signs out and in again. Like AccountWorker, the saved result is settled
     * before the forced upload, so the copy keeps the applied value and version.
     */
    @Test fun signInAgainAfterALostReply() = runBlocking<Unit> {
        assertEquals("a saved result waits", 1, store.journal(uid).size)
        store.setOwner(null)
        auth.signOut()
        signIn()
        store.setOwner(auth.currentUser!!.uid)
        assertEquals("kept across the sign-out", 1, store.journal(uid).size)
        ChangeApplier.run(context)
        assertTrue(DeviceRegistry.sync(context, force = true))
        assertTrue(store.journal(uid).isEmpty())
        val clock = WidgetUpdater.ids(context, WidgetKind.CLOCK).single()
        assertEquals(args.getString("expectOpacity")!!.toInt(), store.config(clock).opacity)
        cancelWork()
    }

    /**
     * Review P2: while the result is being sent the user saves 90% and another upload moves the copy. The result ends as
     * `conflict` and only what the request changed goes back; the 90% stays.
     */
    @Test fun editWhileTheResultIsSent() = runBlocking<Unit> {
        val clock = WidgetUpdater.ids(context, WidgetKind.CLOCK).single()
        val saved = args.getString("opacity")!!.toInt()
        WidgetGraph.settings = { object : SettingsBackend by FirestoreSettingsBackend() {
            override suspend fun commitWidget(uid: String, deviceId: String, request: AppliedChange, copy: Map<String, Any?>): CommitResult {
                store.putConfig(clock, store.config(clock).copy(opacity = saved))
                // Another upload of this widget lands first (version + 1), as DeviceRegistry would write it.
                val ref = db.collection("users").document(uid).collection("devices").document(deviceId).collection("widgets").document(request.widgetId!!)
                val current = ref.get(com.google.firebase.firestore.Source.SERVER).await().data!!
                ref.set(current + mapOf("version" to (current["version"] as Long) + 1, "updatedAt" to com.google.firebase.firestore.FieldValue.serverTimestamp())).await()
                return FirestoreSettingsBackend().commitWidget(uid, deviceId, request, copy)
            }
        } }
        val report = ChangeApplier.run(context)
        assertEquals(listOf("conflict"), report.rejected.values.toList())
        assertEquals("the newer local edit stays", saved, store.config(clock).opacity)
        assertTrue(store.journal(uid).isEmpty())
        cancelWork()
    }

    /** Re-review P1: a device result is committed but its reply is lost. */
    @Test fun applyLosingTheDeviceReply() = runBlocking<Unit> {
        WidgetGraph.settings = { object : SettingsBackend by FirestoreSettingsBackend() {
            override suspend fun commitDevice(uid: String, deviceId: String, request: AppliedChange, next: ThemeChoice): CommitResult {
                FirestoreSettingsBackend().commitDevice(uid, deviceId, request, next)
                throw IOException("reply lost after the device commit")
            }
        } }
        assertTrue(ChangeApplier.run(context).retry)
        assertEquals("saved for the resend", 1, store.journal(uid).size)
        cancelWork()
    }

    /**
     * Re-review P1: the same account signs in again (the sign-out empties the device mirror) while the web already asks
     * for the next device change at the server's version. One run settles the saved result, mirrors the server and
     * applies the new request.
     */
    @Test fun signInAgainThenApplyTheNextDeviceRequest() = runBlocking<Unit> {
        store.setOwner(null)
        auth.signOut()
        signIn()
        store.setOwner(auth.currentUser!!.uid)
        assertEquals("kept across the sign-out", 1, store.journal(uid).size)
        val report = ChangeApplier.run(context)
        assertFalse(report.retry)
        assertEquals("the next request applied in the same run: $report", 1, report.applied.size)
        assertTrue(report.rejected.isEmpty())
        assertTrue(store.journal(uid).isEmpty())
        assertEquals(DeviceSettings(args.getString("expectVersion")!!.toLong(), ThemeChoice(args.getString("expectTheme"), args.getString("expectAccent"))),
            store.deviceSettings(uid))
        cancelWork()
    }

    /**
     * Re-review P2: while the device result is sent, the server moves on (another writer, minimal) and the same account
     * signs in again. The earlier session's conflict leaves its saved result; the new session settles it and mirrors the
     * server instead of restoring the old theme.
     */
    @Test fun lateConflictFromAnEarlierSession() = runBlocking<Unit> {
        WidgetGraph.settings = { object : SettingsBackend by FirestoreSettingsBackend() {
            override suspend fun commitDevice(uid: String, deviceId: String, request: AppliedChange, next: ThemeChoice): CommitResult {
                val ref = db.collection("users").document(uid).collection("devices").document(deviceId)
                val version = ref.get(com.google.firebase.firestore.Source.SERVER).await().getLong("settingsVersion") ?: 0
                ref.update(mapOf("settingsVersion" to version + 1, "theme" to "minimal", "accent" to com.google.firebase.firestore.FieldValue.delete(),
                    "lastSeenAt" to com.google.firebase.firestore.FieldValue.serverTimestamp())).await()
                store.setOwner(null)
                auth.signOut()
                signIn()
                store.setOwner(auth.currentUser!!.uid)
                return FirestoreSettingsBackend().commitDevice(uid, deviceId, request, next)
            }
        } }
        val stale = ChangeApplier.run(context)
        assertEquals(listOf("conflict"), stale.rejected.values.toList())
        assertEquals("the earlier session left its saved result", 1, store.journal(uid).size)
        assertTrue("no stale theme written into the new session", store.deviceSettings(uid)?.choice?.accent == null)

        WidgetGraph.settings = { FirestoreSettingsBackend() }
        ChangeApplier.run(context)
        assertTrue(store.journal(uid).isEmpty())
        assertEquals(ThemeChoice("minimal"), store.deviceSettings(uid)?.choice)
        cancelWork()
    }

    /** Signing out and in to the same account while the loop starts a request: the old sign-in reports nothing. */
    @Test fun reloginDuringTheRun() = runBlocking<Unit> {
        val before = WidgetUpdater.ids(context, WidgetKind.CLOCK).associateWith { store.config(it).toJson().toString() }
        WidgetGraph.settings = { object : SettingsBackend by FirestoreSettingsBackend() {
            override suspend fun start(uid: String, deviceId: String, requestId: String, now: Long): StartResult {
                val started = FirestoreSettingsBackend().start(uid, deviceId, requestId, now)
                store.setOwner(null)
                auth.signOut()
                signIn()
                store.setOwner(auth.currentUser!!.uid) // same uid, new session
                return started
            }
        } }
        ChangeApplier.run(context)
        assertTrue(store.journal(uid).isEmpty())
        assertEquals("no local change from the old sign-in", before, WidgetUpdater.ids(context, WidgetKind.CLOCK).associateWith { store.config(it).toJson().toString() })
        cancelWork()
    }

    /**
     * Draws the clock widget in a real AppWidgetHost and checks the applied settings: the background is the resolved
     * theme's surface at the applied opacity, and the weather line shows only when `weather` is among the items.
     */
    @Test fun drawsTheAppliedSettings() = runBlocking<Unit> {
        val clock = WidgetUpdater.ids(context, WidgetKind.CLOCK).single()
        val config = store.config(clock)
        assertEquals(args.getString("expectOpacity")!!.toInt(), config.opacity)
        assertEquals(args.getString("expectTheme"), config.themeOverride.theme)
        val activity: Activity = instrumentation.startActivitySync(Intent().setClassName(context, "com.propig.app.HabitsActivity").addFlags(Intent.FLAG_ACTIVITY_NEW_TASK))
        val mount = LinearLayout(activity)
        var view: AppWidgetHostView? = null
        val density = context.resources.displayMetrics.density
        val info = manager.getAppWidgetInfo(clock)
        // The host subtracts its default padding from the reported size, as a launcher does (see GeuttunWidgetHostTest).
        val padding = AppWidgetHostView.getDefaultPaddingForWidget(context, info.provider, null)
        val padW = ((padding.left + padding.right) / density).toInt()
        val padH = ((padding.top + padding.bottom) / density).toInt()
        instrumentation.runOnMainSync {
            activity.setContentView(mount)
            host.startListening()
            view = host.createView(activity, clock, info).also {
                @Suppress("DEPRECATION")
                it.updateAppWidgetSize(Bundle(), 250 + padW, 110 + padH, 250 + padW, 110 + padH)
                mount.addView(it, LinearLayout.LayoutParams(((250 + padW) * density).toInt(), ((110 + padH) * density).toInt()))
            }
        }
        WidgetUpdater.update(context, setOf(WidgetKind.CLOCK))
        val weatherShown = args.getString("expectWeather") == "true"
        // The weather read is offline here, so a shown weather section says it could not load.
        assertEquals("weather section", weatherShown, waitFor(view!!, "날씨", if (weatherShown) 30_000 else 5_000))

        val resolved = ThemeRules.resolve(config.themeOverride, store.deviceSettings(uid)?.choice, store.accountTheme(uid))
        val surface = WidgetPalettes.colors(resolved.theme!!, resolved.dayAccent).surface
        val shots = File(context.filesDir, "widget-shots").apply { mkdirs() }
        val bitmap = capture(view!!, File(shots, "settings-applied-clock-${config.opacity}.png"))
        // Inside the frame's padding, away from text: the wallpaper (#6B7280) under the surface at the opacity.
        val pixel = bitmap.getPixel(padding.left + (6 * density).toInt(), bitmap.height / 2)
        val alpha = config.opacity / 100f
        fun channel(shift: Int) = ((surface shr shift and 0xFF) * alpha + (WALLPAPER shr shift and 0xFF) * (1 - alpha)).toInt()
        for (shift in intArrayOf(16, 8, 0)) {
            assertTrue("drawn colour %08X near the expected composite".format(pixel), abs((pixel shr shift and 0xFF) - channel(shift)) <= 6)
        }
        instrumentation.runOnMainSync { host.stopListening(); activity.finish() }
        cancelWork()
    }

    /** Unbinds the widgets and signs out. */
    @Test fun cleanup() = runBlocking<Unit> {
        host.deleteHost()
        store.setOwner(null)
        auth.signOut()
        cancelWork()
    }

    private fun cancelWork() {
        WorkManager.getInstance(context).cancelAllWork()
    }

    private fun texts(view: View, into: MutableList<TextView> = mutableListOf()): List<TextView> {
        if (view is TextView) into += view
        if (view is ViewGroup) for (i in 0 until view.childCount) texts(view.getChildAt(i), into)
        return into
    }

    private fun waitFor(view: AppWidgetHostView, text: String, millis: Long): Boolean {
        val deadline = SystemClock.elapsedRealtime() + millis
        while (SystemClock.elapsedRealtime() < deadline) {
            var found = false
            instrumentation.runOnMainSync { found = texts(view).any { it.isShown && it.text.toString().contains(text) } }
            if (found) return true
            SystemClock.sleep(200)
        }
        return false
    }

    private fun capture(view: View, file: File): Bitmap {
        var bitmap: Bitmap? = null
        instrumentation.runOnMainSync {
            bitmap = Bitmap.createBitmap(view.width.coerceAtLeast(1), view.height.coerceAtLeast(1), Bitmap.Config.ARGB_8888).also {
                val canvas = Canvas(it)
                canvas.drawColor(WALLPAPER)
                view.draw(canvas)
            }
        }
        file.outputStream().use { bitmap!!.compress(Bitmap.CompressFormat.PNG, 100, it) }
        assertNotNull(bitmap)
        return bitmap!!
    }

    /** Widget data reads fail like an offline phone, so nothing reaches a real service from these phases. */
    private object OfflineSource : WidgetDataSource {
        private fun offline(): Nothing = throw IOException("offline in the settings round trip")
        override suspend fun todos(uid: String): Fetched<List<TodoTask>> = offline()
        override suspend fun habits(uid: String, date: String): Fetched<HabitDay> = offline()
        override suspend fun memos(uid: String): Fetched<List<MemoNote>> = offline()
        override suspend fun weather(uid: String, now: Long): Fetched<Weather> = offline()
        override suspend fun marketWatchlist(uid: String): Fetched<MarketList> = offline()
        override suspend fun setTodoDone(uid: String, taskId: String, dateKey: String, done: Boolean) = offline()
        override suspend fun createTodo(uid: String, taskId: String, title: String, date: String) = offline()
        override suspend fun setHabitChecked(uid: String, date: String, habitId: String, checked: Boolean) = offline()
        override suspend fun appendMemoLine(uid: String, memoId: String, line: String, actionId: String) = offline()
    }

    private companion object {
        const val APP = "geuttun-settings-qa"
        const val PROJECT = "demo-propig-android-apply"
        const val HOST_ID = 0x4756
        const val WALLPAPER = 0xFF6B7280.toInt()
    }
}
