package com.propig.app

import android.app.Activity
import android.app.Application
import android.app.Instrumentation
import android.app.KeyguardManager
import android.appwidget.AppWidgetHost
import android.appwidget.AppWidgetHostView
import android.appwidget.AppWidgetManager
import android.appwidget.AppWidgetProviderInfo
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
import com.propig.app.widget.CacheEntry
import com.propig.app.widget.Fetched
import com.propig.app.widget.HabitDay
import com.propig.app.widget.GeuttunWidgets
import com.propig.app.widget.HabitDef
import com.propig.app.widget.MarketList
import com.propig.app.widget.MarketLogic
import com.propig.app.widget.MarketSnapshot
import com.propig.app.widget.WatchItem
import com.propig.app.widget.MemoNote
import com.propig.app.widget.PendingAction
import com.propig.app.widget.RetiredWidgets
import com.propig.app.widget.TodoTask
import com.propig.app.widget.Weather
import com.propig.app.widget.WeatherHour
import com.propig.app.widget.WidgetConfig
import com.propig.app.widget.WidgetDataSource
import com.propig.app.widget.WidgetGraph
import com.propig.app.widget.WidgetKind
import com.propig.app.widget.WidgetLogic
import com.propig.app.widget.WidgetStore
import com.propig.app.widget.WidgetUpdater
import com.propig.app.widget.ui.RetiredHabitGlanceWidget
import androidx.glance.appwidget.GlanceAppWidgetManager
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.runBlocking
import org.json.JSONArray
import org.json.JSONObject
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertTrue
import org.junit.Assert.fail
import org.junit.Before
import org.junit.Test
import org.junit.runner.RunWith
import java.io.File
import java.util.Collections

/**
 * Binds the five Glance widgets in a real AppWidgetHost on a disposable emulator with fixture data (no network, no
 * Firebase account), checks the 1.1 provider names, a tap on a to-do, opening the dashboard, and saves a screenshot
 * of every widget at 2×1, 2×2, 4×2 and 4×4. The retired 오늘 습관 provider is bound like a copy placed before the
 * update: it must show its notice and open the habit tracker. scripts/check-android-dashboard-widget.sh runs it in
 * light and dark mode.
 */
@RunWith(AndroidJUnit4::class)
class GeuttunWidgetHostTest {
    private val instrumentation: Instrumentation = InstrumentationRegistry.getInstrumentation()
    private val context: Context = instrumentation.targetContext
    private val manager = AppWidgetManager.getInstance(context)
    private val host = AppWidgetHost(context, 0x4755)
    private val writes = Collections.synchronizedList(mutableListOf<String>())
    private lateinit var activity: Activity
    private lateinit var mount: LinearLayout
    private val today = WidgetLogic.today()
    private lateinit var fixture: Fixture

    /**
     * Keeps the widgets on the live host activity. The emulator applies its display overlay a few seconds after
     * sys.boot_completed; that changes the resource configuration and Android recreates the activity, sometimes in the
     * middle of the first test. The widgets stayed in the destroyed window: drawn, but hidden and without list rows.
     */
    private val hostActivity = object : Application.ActivityLifecycleCallbacks {
        override fun onActivityStarted(started: Activity) {
            if (started !is HabitsActivity) return
            activity = started
            if (this@GeuttunWidgetHostTest::mount.isInitialized) showMount()
        }
        override fun onActivityCreated(activity: Activity, state: Bundle?) = Unit
        override fun onActivityResumed(activity: Activity) = Unit
        override fun onActivityPaused(activity: Activity) = Unit
        override fun onActivityStopped(activity: Activity) = Unit
        override fun onActivitySaveInstanceState(activity: Activity, state: Bundle) = Unit
        override fun onActivityDestroyed(activity: Activity) = Unit
    }

    private fun showMount() {
        (mount.parent as? ViewGroup)?.removeView(mount)
        activity.setContentView(mount)
    }

    @Before fun setUp() {
        WidgetGraph.account = { "widget-qa" }
        val store = WidgetStore(context)
        // A sign-out keeps unsent widget writes bound to their account and a sign-in of it brings them back
        // (docs/account-deletion-device-contract.md 4.2): start every test without an earlier test's held taps.
        store.forgetAccount("widget-qa")
        store.setOwner("widget-qa")
        seed(store)
        // Host the widgets in touch mode, as a launcher does. The emulator boots with a key event, which leaves
        // the device in keyboard mode: a Glance list (a ListView on API 30) then selects its first row and, when the
        // data changes, keeps that row's stable id at the top. A to-do that a push adds above it is laid out
        // off-screen, so the header shows the new count while the rows still start at the old first row.
        instrumentation.setInTouchMode(true)
        (context.applicationContext as Application).registerActivityLifecycleCallbacks(hostActivity)
        instrumentation.startActivitySync(Intent().setClassName(context, "com.propig.app.HabitsActivity").addFlags(Intent.FLAG_ACTIVITY_NEW_TASK))
        instrumentation.runOnMainSync {
            mount = LinearLayout(activity)
            mount.orientation = LinearLayout.VERTICAL
            showMount()
            host.startListening()
        }
        var touchMode = false
        instrumentation.runOnMainSync { touchMode = mount.isInTouchMode }
        assertTrue("the widget host runs in touch mode like a launcher", touchMode)
        // The first test after a cold boot sometimes found its host activity not on screen: the widgets drew (the
        // header had the right count) but nothing was shown and the list laid out no rows. A lock screen still up
        // after boot does that. Wait until the lock screen is gone (KeyguardManager) and the host window is shown and
        // has focus, as a launcher on an unlocked phone; an insecure lock screen is dismissed on the way.
        awaitUnlockedFocusedHost()
    }

    private fun report(line: String) =
        instrumentation.sendStatus(7, Bundle().apply { putString(Instrumentation.REPORT_KEY_STREAMRESULT, "widget host: $line\n") })

    private fun awaitUnlockedFocusedHost() {
        val keyguard = context.getSystemService(KeyguardManager::class.java)
        var requests = 0
        var lastRequest = 0L
        waitUntil("the widget host is unlocked, shown and focused", {
            var state = ""
            instrumentation.runOnMainSync { state = "shown=${mount.isShown} focus=${activity.hasWindowFocus()}" }
            "$state keyguardLocked=${keyguard.isKeyguardLocked} dismissRequests=$requests"
        }) {
            val locked = keyguard.isKeyguardLocked
            if (locked && SystemClock.elapsedRealtime() - lastRequest > 5_000) {
                requests++
                lastRequest = SystemClock.elapsedRealtime()
                report("lock screen is up; dismissing it (request $requests)")
                instrumentation.runOnMainSync {
                    keyguard.requestDismissKeyguard(activity, object : KeyguardManager.KeyguardDismissCallback() {
                        override fun onDismissSucceeded() = report("lock screen dismissal succeeded")
                        override fun onDismissError() = report("lock screen dismissal failed")
                        override fun onDismissCancelled() = report("lock screen dismissal cancelled")
                    })
                }
                // If the activity request did not clear it, ask the window manager directly (shell privileges).
                if (requests > 1) {
                    android.os.ParcelFileDescriptor.AutoCloseInputStream(
                        instrumentation.uiAutomation.executeShellCommand("wm dismiss-keyguard")).use { it.readBytes() }
                }
            }
            var ready = false
            instrumentation.runOnMainSync { ready = mount.isShown && activity.hasWindowFocus() }
            ready && !locked
        }
        if (requests > 0) report("lock screen gone after $requests request(s); host shown and focused")
    }

    private val realClock = WidgetGraph.clock

    @After fun tearDown() {
        WidgetGraph.clock = realClock
        (context.applicationContext as Application).unregisterActivityLifecycleCallbacks(hostActivity)
        instrumentation.runOnMainSync {
            host.stopListening()
            host.deleteHost()
            activity.finish()
        }
        WidgetStore(context).setOwner(null)
    }

    @Test fun keepsLegacyProvidersAndHandlesTaps() {
        assertEquals("1.1 provider name kept for 오늘 요약", "com.propig.app.TodayWidget", WidgetUpdater.receivers.getValue(WidgetKind.SUMMARY).name)
        assertEquals("1.1 provider name kept for the retired 오늘 습관", "com.propig.app.HabitWidget", RetiredWidgets.HABIT_RECEIVER.name)
        val todo = bind(WidgetKind.TODO, 250, 250)
        waitForText(todo, "보고서 보내기")

        // A tap ticks the row at once and reaches the data source through the queue.
        click(todo, "보고서 보내기")
        waitForText(todo, "오늘 할 일 · 4") // the tick shows before the write is sent
        val deadline = SystemClock.elapsedRealtime() + 30_000
        while (SystemClock.elapsedRealtime() < deadline && writes.none { it.startsWith("todo:t3:") }) SystemClock.sleep(200)
        assertEquals("one tap reached the store once", listOf("todo:t3:$today:true"), writes.filter { it.startsWith("todo:t3:") })

        val monitor = instrumentation.addMonitor("com.propig.app.MainActivity", null, false)
        try {
            val summary = bind(WidgetKind.SUMMARY, 250, 110)
            waitForText(summary, "오늘 요약")
            click(summary, "오늘 요약")
            val opened = instrumentation.waitForMonitorWithTimeout(monitor, 15_000)
            assertNotNull("Tapping 오늘 요약 opens the dashboard", opened)
            opened.finish()
        } finally {
            instrumentation.removeMonitor(monitor)
        }
    }

    /** A `geuttun-widget-refresh` data message re-reads only its scopes (here todo,summary; memo stays). */
    @Test fun pushRefreshesOnlyTheNamedScopes() {
        val todo = bind(WidgetKind.TODO, 250, 250)
        val memo = bind(WidgetKind.MEMO, 250, 250)
        waitForText(todo, "보고서 보내기")
        waitForText(memo, "우유")
        fixture.tasks = fixture.tasks + TodoTask("t7", "푸시로 온 할 일", today, "", "once", createdAt = 7)
        fixture.memos = listOf(fixture.memos.single().copy(content = listOf("장보기 목록", "푸시 전에는 없던 줄").joinToString("\n")))
        val scheduled = com.propig.app.widget.GeuttunMessagingService.handle(context,
            mapOf("kind" to "geuttun-widget-refresh", "scopes" to "todo,summary", "at" to System.currentTimeMillis().toString()))
        assertEquals(setOf("todo", "habit"), scheduled)
        // Wait on state, not only on the screen: first the refresh worker must have stored the pushed task. If it
        // never does, the failure names the worker state and the cache (push → WorkManager → data source).
        waitUntil("the push refresh stored the new to-do", {
            val infos = runBlocking { androidx.work.WorkManager.getInstance(context).getWorkInfosForUniqueWorkFlow("geuttun-widgets-refresh-habit-todo").first() }
            "work=" + infos.joinToString { "${it.state}(attempt ${it.runAttemptCount})" } +
                " cached=" + WidgetStore(context).todos("widget-qa")?.map { it.id }
        }) { WidgetStore(context).todos("widget-qa")?.any { it.id == "t7" } == true }
        // Then the host: the new to-do sorts first, so it is the list's top row (see the touch mode note in setUp).
        waitForText(todo, "푸시로 온 할 일")
        SystemClock.sleep(1_500)
        var memoText = ""
        instrumentation.runOnMainSync { memoText = texts(memo).joinToString { it.text } }
        assertTrue("memo was not in the push scopes", "우유" in memoText && "푸시 전에는 없던 줄" !in memoText)
        assertTrue("a push for another kind is ignored", com.propig.app.widget.GeuttunMessagingService.handle(context, mapOf("kind" to "other")).isEmpty())
    }

    /**
     * 오늘 습관 is retired. Its provider is still registered (so copies placed before the update keep drawing), carries
     * the hide_from_picker hint on Android 9+ (the launcher decides whether to follow it), has no configuration screen, and a placed copy shows the notice; a tap opens the
     * app's habit tracker (`OPEN_HABITS`).
     */
    @Test fun retiredHabitWidgetShowsTheNoticeAndOpensTheTracker() {
        val provider = ComponentName(context, RetiredWidgets.HABIT_RECEIVER)
        val info = manager.installedProviders.firstOrNull { it.provider == provider } ?: error("Android still registers $provider")
        if (android.os.Build.VERSION.SDK_INT >= 28) {
            assertTrue("hidden from the widget picker", (info.widgetFeatures and AppWidgetProviderInfo.WIDGET_FEATURE_HIDE_FROM_PICKER) != 0)
        }
        assertEquals("no configuration screen", null, info.configure)
        val view = bindRetiredHabit(250, 110)
        waitForText(view, RetiredWidgets.HABIT_TITLE)
        waitForText(view, "오늘 요약")
        assertTrue("the notice is the only content: ${shownTexts(view)}", !showsText(view, "체크형 습관", 500))
        val monitor = instrumentation.addMonitor("com.propig.app.MainActivity", null, false)
        try {
            click(view, RetiredWidgets.HABIT_ACTION)
            val opened = instrumentation.waitForMonitorWithTimeout(monitor, 15_000)
            assertNotNull("Tapping the notice opens the app", opened)
            assertEquals("the habit tracker", MainActivity.OPEN_HABITS, opened.intent.action)
            opened.finish()
        } finally {
            instrumentation.removeMonitor(monitor)
        }
    }

    /**
     * The clock must show its hour and minute digits in the host at every size, in the hour format the device uses
     * (the script sets `time_12_24` to 12 and then 24). Regression: a single "a h:mm" view wrapped at the space
     * on a narrow widget and the host showed only "AM".
     */
    @Test fun clockShowsTheTimeInEveryHourFormat() {
        val hours = InstrumentationRegistry.getArguments().getString("hours", "12")
        val is24 = android.text.format.DateFormat.is24HourFormat(context)
        assertEquals("device hour format", hours == "24", is24)
        val out = File(context.filesDir, "widget-shots").apply { mkdirs() }
        val sizes = linkedMapOf("2x1" to (110 to 48), "2x2" to (110 to 110), "4x2" to (250 to 110), "4x4" to (250 to 250))
        val digits = Regex(if (is24) "^\\d{2}:\\d{2}$" else "^\\d{1,2}:\\d{2}$")
        for ((label, size) in sizes) {
            val view = bind(WidgetKind.CLOCK, size.first, size.second)
            waitForText(view, "°")
            SystemClock.sleep(300)
            var time = ""
            var fits = false
            var markers = emptyList<String>()
            instrumentation.runOnMainSync {
                // A view counts only when it is drawn whole: inside the widget and with its text inside the view.
                fun whole(text: TextView): Boolean {
                    val rect = android.graphics.Rect()
                    return text.isShown && text.getGlobalVisibleRect(rect) && rect.width() == text.width && rect.height() == text.height &&
                        text.lineCount == 1 &&
                        text.paint.measureText(text.text.toString()) <= text.width - text.totalPaddingLeft - text.totalPaddingRight + 1
                }
                val clock = view.findViewById<TextView>(R.id.widget_clock_time)
                time = clock?.text?.toString().orEmpty()
                fits = clock != null && whole(clock)
                val amPm = java.text.DateFormatSymbols.getInstance().amPmStrings.filter { it.isNotBlank() }
                markers = texts(view).filter { tv -> amPm.any { tv.text.contains(it) } && whole(tv) }.map { it.text.toString() }
            }
            var date = ""
            var dateWhole = true
            instrumentation.runOnMainSync {
                val line = view.findViewById<TextView>(R.id.widget_clock_date)
                date = line?.text?.toString().orEmpty()
                val rect = android.graphics.Rect()
                dateWhole = line == null || !line.isShown || (line.getGlobalVisibleRect(rect) && rect.width() == line.width &&
                    line.lineCount == 1 && line.paint.measureText(date) <= line.width - line.totalPaddingLeft - line.totalPaddingRight + 1)
            }
            capture(view, File(out, "$hours" + "h-clock-$label.png"))
            if (label == "2x2") {
                // Regression: the 24-hour 2x2 date kept the full weekday ("Wednesday") and was squeezed.
                val symbols = java.text.DateFormatSymbols.getInstance()
                val long = (1..7).map { symbols.weekdays[it] to symbols.shortWeekdays[it] }.filter { it.first != it.second }.map { it.first }
                assertTrue("$hours-hour 2x2 date uses the short weekday: '$date'", date.isNotEmpty() && long.none { date.contains(it) })
                assertTrue("$hours-hour 2x2 date is drawn whole: '$date'", dateWhole)
            }
            assertTrue("$hours-hour clock at $label shows hour and minute digits, was '$time'", digits.matches(time))
            assertTrue("$hours-hour clock at $label is drawn whole: '$time'", fits)
            // 12-hour mode shows AM/PM whole at 2x2 and larger (2x1 leaves it out to keep the digits); 24-hour never.
            if (is24 || label == "2x1") assertTrue("no AM/PM at $label in ${hours}h mode: $markers", markers.isEmpty())
            else assertTrue("AM/PM drawn whole in 12-hour mode at $label", markers.isNotEmpty())
            instrumentation.runOnMainSync { mount.removeView(view) }
            host.deleteAppWidgetId(view.appWidgetId)
        }
    }

    @Test fun capturesEveryWidgetAtEverySize() {
        val theme = InstrumentationRegistry.getArguments().getString("theme", "light")
        val out = File(context.filesDir, "widget-shots").apply { mkdirs() }
        val sizes = linkedMapOf("2x1" to (110 to 48), "2x2" to (110 to 110), "4x2" to (250 to 110), "4x4" to (250 to 250))
        val expected = mapOf(
            WidgetKind.TODO to "할 일 ·", WidgetKind.MEMO to "장보기 목록",
            WidgetKind.SUMMARY to "습관", WidgetKind.CLOCK to "°", WidgetKind.MARKET to "코스피",
        )
        for (kind in WidgetKind.entries) for ((label, size) in sizes) {
            val view = bind(kind, size.first, size.second)
            // 2×1 shows a number instead of the list.
            val small = mapOf(WidgetKind.TODO to "남은 할 일", WidgetKind.MARKET to "삼성전자")
            waitForText(view, if (label == "2x1") small[kind] ?: expected.getValue(kind) else expected.getValue(kind))
            SystemClock.sleep(300)
            val file = File(out, "$theme-${kind.id}-$label.png")
            capture(view, file)
            assertTrue("saved ${file.name}", file.length() > 0)
            instrumentation.runOnMainSync { mount.removeView(view) }
            host.deleteAppWidgetId(view.appWidgetId)
        }
        // The retired 오늘 습관 notice, as a copy placed before the update shows it (habit-retired-*).
        for ((label, size) in sizes) {
            val view = bindRetiredHabit(size.first, size.second)
            waitForText(view, if (label == "2x1" || label == "2x2") RetiredWidgets.HABIT_SHORT_TITLE else RetiredWidgets.HABIT_TITLE)
            SystemClock.sleep(300)
            val file = File(out, "$theme-habit-retired-$label.png")
            capture(view, file)
            assertTrue("saved ${file.name}", file.length() > 0)
            instrumentation.runOnMainSync { mount.removeView(view) }
            host.deleteAppWidgetId(view.appWidgetId)
        }
    }

    /**
     * 그뚠 공통 규칙의 상태 표시(docs/geuttun-design-rules.md): a memo line waiting to be saved is 반영 중 (저장 대기, blue
     * with the sync icon), and cached reads are 확인 필요 (오프라인, orange with the alert icon). Captured at 2×1, where the
     * status is a short line under the content, and at 4×2 (status-*).
     */
    @Test fun capturesStatusAtSmallAndWide() {
        val theme = InstrumentationRegistry.getArguments().getString("theme", "light")
        val out = File(context.filesDir, "widget-shots").apply { mkdirs() }
        val store = WidgetStore(context)
        val sizes = linkedMapOf("2x1" to (110 to 48), "4x2" to (250 to 110))
        fun shoot(kind: WidgetKind, name: String, text: String) {
            for ((label, size) in sizes) {
                val view = bind(kind, size.first, size.second)
                waitForText(view, text)
                SystemClock.sleep(300)
                val file = File(out, "$theme-status-$name-$label.png")
                capture(view, file)
                assertTrue("saved ${file.name}", file.length() > 0)
                instrumentation.runOnMainSync { mount.removeView(view) }
                host.deleteAppWidgetId(view.appWidgetId)
            }
        }
        // The write fails like a dropped network, so the line stays queued (store.flush retries it later).
        fixture.holdWrites = true
        store.enqueue(PendingAction("status-memo", "widget-qa", PendingAction.MEMO_APPEND, "m1", today, text = "우유 더 사기"))
        try {
            shoot(WidgetKind.MEMO, "memo-pending", "저장 대기")
        } finally {
            store.remove("status-memo")
            fixture.holdWrites = false
        }
        fixture.cachedReads = true
        val now = System.currentTimeMillis()
        store.putEntry("todo", CacheEntry("widget-qa", now, true, null, JSONObject().put("tasks", JSONArray(fixture.tasks.map { it.toJson() }))))
        store.putEntry("habit", CacheEntry("widget-qa", now, true, null, fixture.habits.toJson()))
        try {
            shoot(WidgetKind.TODO, "todo-offline", "오프라인")
            shoot(WidgetKind.SUMMARY, "summary-offline", "오프라인")
        } finally {
            fixture.cachedReads = false
        }
    }

    /**
     * 관심 종목 with mock quotes. A `market` push re-reads only the watch list (the new stock has no quote until the app
     * fetches one); then the states are captured at 4x2: no quote yet, failed, stale on a closed market, a failed
     * refresh over earlier quotes, and signed out. The widget clock is a fixed Saturday so 장 마감 is deterministic.
     */
    @Test fun marketShowsSnapshotStatesAndPush() {
        val theme = InstrumentationRegistry.getArguments().getString("theme", "light")
        val out = File(context.filesDir, "widget-shots").apply { mkdirs() }
        val saturday = java.time.OffsetDateTime.parse("2026-12-05T11:00:00+09:00").toInstant().toEpochMilli()
        WidgetGraph.clock = { saturday }
        val store = WidgetStore(context)
        val list = MarketLogic.watchlist(WatchItem("005930", "삼성전자", "stock"))
        fun put(snapshot: MarketSnapshot) = store.putEntry("market", CacheEntry("widget-qa", saturday, false, null, snapshot.toJson()))

        assertTrue(GeuttunWidgets.storeMarket(context, "widget-qa", marketJson(saturday - 3_600_000L), saturday))
        val large = bind(WidgetKind.MARKET, 250, 250)
        waitForText(large, "삼성전자")
        waitForText(large, "장 마감")
        fixture.watchlist = MarketLogic.watchlist(WatchItem("000660", "SK하이닉스", "stock"))
        fixture.watchlistRevision = 1
        val scheduled = com.propig.app.widget.GeuttunMessagingService.handle(context,
            mapOf("kind" to "geuttun-widget-refresh", "scopes" to "market", "at" to System.currentTimeMillis().toString()))
        assertEquals(setOf("market"), scheduled)
        waitForText(large, "SK하이닉스")
        waitForText(large, "시세 없음")
        waitForText(large, "2,512.34") // 코스피 keeps the quote the dashboard sent
        assertTrue("the push read the watch list", fixture.watchlistReads > 0)
        SystemClock.sleep(300)
        capture(large, File(out, "$theme-market-push-4x4.png"))
        instrumentation.runOnMainSync { mount.removeView(large) }
        host.deleteAppWidgetId(large.appWidgetId)

        val failedRefresh = JSONObject(marketJson(saturday)).put("quotes", JSONArray()).put("failed", true).toString()
        val states = linkedMapOf<String, Pair<() -> Any, String>>(
            "no-quotes" to ({ put(MarketSnapshot(list, emptyList(), false)) } to "아직 시세가 없어요"),
            "failed" to ({ put(MarketSnapshot(list, emptyList(), true)) } to "시세를 받지 못했어요"),
            "stale-closed" to ({
                put(MarketSnapshot(list, emptyList(), false))
                GeuttunWidgets.storeMarket(context, "widget-qa", marketJson(saturday - 20 * 3_600_000L), saturday)
            } to "오래된 시세"),
            "refresh-failed" to ({ GeuttunWidgets.storeMarket(context, "widget-qa", failedRefresh, saturday) } to "새 시세 실패"), // 4x2 short form
            // Review 5: quotes kept, but the list read has no network. The fixture stays offline so the widget's own
            // background refresh (scheduled when it is placed) fails the same way instead of clearing the state.
            "offline" to ({
                GeuttunWidgets.storeMarket(context, "widget-qa", marketJson(saturday - 3_600_000L), saturday)
                fixture.offline = true
                store.markFailure("market", "widget-qa", store.session(), offline = true, error = null)
            } to "오프라인"),
            "signed-out" to ({ WidgetGraph.account = { null } } to "로그인이 필요해요"),
        )
        try {
            for ((name, step) in states) {
                step.first()
                val view = bind(WidgetKind.MARKET, 250, 110)
                waitForText(view, step.second)
                SystemClock.sleep(300)
                capture(view, File(out, "$theme-market-$name-4x2.png"))
                instrumentation.runOnMainSync { mount.removeView(view) }
                host.deleteAppWidgetId(view.appWidgetId)
            }
        } finally {
            WidgetGraph.account = { "widget-qa" }
            fixture.offline = false
        }

        // Review 4: a tap opens the app's market screen (it fetches quotes even without 국내 증시 on the dashboard).
        // Last, because the opened app may confirm another account and clear the widget cache.
        val tapped = bind(WidgetKind.MARKET, 250, 250)
        waitForText(tapped, "관심 종목")
        val monitor = instrumentation.addMonitor("com.propig.app.MainActivity", null, false)
        try {
            click(tapped, "관심 종목")
            val opened = instrumentation.waitForMonitorWithTimeout(monitor, 15_000)
            assertNotNull("Tapping 관심 종목 opens the app", opened)
            assertEquals("the market screen is requested", MainActivity.OPEN_MARKET, opened.intent.action)
            opened.finish()
        } finally {
            instrumentation.removeMonitor(monitor)
        }
    }

    /**
     * 관심 종목 on a weekday KRX closure (Q13): the widget clock is fixed at 추석 2026-09-25 11:00 (Friday) and the quotes
     * were received an hour earlier. Every size shows 휴장 (never 장 마감) drawn whole on one line: in the change's place
     * at 2x1, on the status line at the others. Every size reads 오늘은 증시 휴장일: the whole-widget description at 2x1,
     * 2x2 and 4x2, the status line's description at 4x4 (market-holiday-*).
     */
    @Test fun marketShowsHolidayAtEverySize() {
        val theme = InstrumentationRegistry.getArguments().getString("theme", "light")
        val out = File(context.filesDir, "widget-shots").apply { mkdirs() }
        val holiday = java.time.OffsetDateTime.parse("2026-09-25T11:00:00+09:00").toInstant().toEpochMilli()
        WidgetGraph.clock = { holiday }
        assertTrue(GeuttunWidgets.storeMarket(context, "widget-qa", marketJson(holiday - 3_600_000L), holiday))
        val sizes = linkedMapOf("2x1" to (110 to 48), "2x2" to (110 to 110), "4x2" to (250 to 110), "4x4" to (250 to 250))
        for ((label, size) in sizes) {
            val view = bind(WidgetKind.MARKET, size.first, size.second)
            waitForText(view, "삼성전자")
            waitForText(view, "휴장")
            SystemClock.sleep(300)
            var shown = ""
            var whole = true
            var spoken = false
            instrumentation.runOnMainSync {
                val all = texts(view).filter { it.isShown }
                shown = all.joinToString(" | ") { it.text.toString() }
                for (line in all.filter { it.text.contains("휴장") }) {
                    val rect = android.graphics.Rect()
                    whole = whole && line.getGlobalVisibleRect(rect) && rect.width() == line.width && line.lineCount == 1 &&
                        line.paint.measureText(line.text.toString()) <= line.width - line.totalPaddingLeft - line.totalPaddingRight + 1
                }
                fun described(v: View): Boolean = v.contentDescription?.contains("오늘은 증시 휴장일") == true ||
                    (v is ViewGroup && (0 until v.childCount).any { described(v.getChildAt(it)) })
                spoken = described(view)
            }
            capture(view, File(out, "$theme-market-holiday-$label.png"))
            assertFalse("no 장 마감 on a holiday at $label: $shown", shown.contains("장 마감"))
            assertTrue("휴장 drawn whole on one line at $label: $shown", whole)
            assertTrue("the $label description reads 오늘은 증시 휴장일", spoken)
            if (label == "2x1") assertFalse("2x1 shows 휴장 in the change's place: $shown", shown.contains("▲1.71%"))
            instrumentation.runOnMainSync { mount.removeView(view) }
            host.deleteAppWidgetId(view.appWidgetId)
        }
    }

    /** What the dashboard would send for 삼성전자, 코스피 and 코스닥 (mock values, no key). */
    private fun marketJson(at: Long): String {
        fun item(code: String, name: String, kind: String) = JSONObject().put("code", code).put("name", name).put("kind", kind)
        fun quote(code: String, close: Double, change: Double) =
            JSONObject().put("code", code).put("close", close).put("change", change).put("date", "2026-12-04")
        return JSONObject()
            .put("watchlist", JSONArray(listOf(item("005930", "삼성전자", "stock"), item("KOSPI", "코스피", "index"), item("KOSDAQ", "코스닥", "index"))))
            .put("quotes", JSONArray(listOf(quote("005930", 71200.0, 1.71), quote("KOSPI", 2512.34, -0.52), quote("KOSDAQ", 702.15, 0.0))))
            .put("quotedAt", at).put("failed", false).toString()
    }

    private fun seed(store: WidgetStore) {
        val now = System.currentTimeMillis()
        fixture = Fixture.create(today, now)
        store.putEntry("todo", CacheEntry("widget-qa", now, false, null, JSONObject().put("tasks", JSONArray(fixture.tasks.map { it.toJson() }))))
        store.putEntry("habit", CacheEntry("widget-qa", now, false, null, fixture.habits.toJson()))
        store.putEntry("memo", CacheEntry("widget-qa", now, false, null, JSONObject().put("notes", JSONArray(fixture.memos.map { it.toJson() }))))
        store.putEntry("weather", CacheEntry("widget-qa", now, false, null, fixture.weather.toJson()))
        assertTrue(GeuttunWidgets.storeMarket(context, "widget-qa", marketJson(now), now))
        WidgetGraph.source = { FixtureSource(fixture, writes) }
    }

    private fun bind(kind: WidgetKind, widthDp: Int, heightDp: Int): AppWidgetHostView {
        val provider = ComponentName(context, WidgetUpdater.receivers.getValue(kind))
        val view = bindProvider(provider, widthDp, heightDp) { info -> assertNotNull("configuration screen for $kind", info.configure) }
        runBlocking { WidgetUpdater.update(context, setOf(kind)) }
        return view
    }

    /** A 오늘 습관 copy as if placed before the update retired it. */
    private fun bindRetiredHabit(widthDp: Int, heightDp: Int): AppWidgetHostView {
        val view = bindProvider(ComponentName(context, RetiredWidgets.HABIT_RECEIVER), widthDp, heightDp) {}
        runBlocking {
            val glanceId = GlanceAppWidgetManager(context).getGlanceIdBy(view.appWidgetId)
            RetiredHabitGlanceWidget().update(context, glanceId)
        }
        return view
    }

    private fun bindProvider(provider: ComponentName, widthDp: Int, heightDp: Int, check: (AppWidgetProviderInfo) -> Unit): AppWidgetHostView {
        val info: AppWidgetProviderInfo = manager.installedProviders.firstOrNull { it.provider == provider }
            ?: error("Android registered $provider")
        assertTrue((info.widgetCategory and AppWidgetProviderInfo.WIDGET_CATEGORY_HOME_SCREEN) != 0)
        check(info)
        val id = host.allocateAppWidgetId()
        assertTrue("bound $provider", manager.bindAppWidgetIdIfAllowed(id, provider))
        WidgetStore(context).putConfig(id, WidgetConfig())
        val density = context.resources.displayMetrics.density
        // The host subtracts its default padding from the reported size, as a launcher does; add it back so the
        // widget receives exactly widthDp × heightDp.
        val padding = AppWidgetHostView.getDefaultPaddingForWidget(context, provider, null)
        val padW = ((padding.left + padding.right) / density).toInt()
        val padH = ((padding.top + padding.bottom) / density).toInt()
        var view: AppWidgetHostView? = null
        instrumentation.runOnMainSync {
            view = host.createView(activity, id, info).also {
                @Suppress("DEPRECATION")
                it.updateAppWidgetSize(Bundle(), widthDp + padW, heightDp + padH, widthDp + padW, heightDp + padH)
                mount.addView(it, LinearLayout.LayoutParams(((widthDp + padW) * density).toInt(), ((heightDp + padH) * density).toInt()))
            }
        }
        return view!!
    }

    private fun texts(view: View, into: MutableList<TextView> = mutableListOf()): List<TextView> {
        if (view is TextView) into += view
        if (view is ViewGroup) for (i in 0 until view.childCount) texts(view.getChildAt(i), into)
        return into
    }

    private fun lists(view: View, into: MutableList<android.widget.AdapterView<*>> = mutableListOf()): List<android.widget.AdapterView<*>> {
        if (view is android.widget.AdapterView<*>) into += view
        else if (view is ViewGroup) for (i in 0 until view.childCount) lists(view.getChildAt(i), into)
        return into
    }

    private fun shownTexts(view: AppWidgetHostView): String {
        var seen = ""
        instrumentation.runOnMainSync { seen = texts(view).filter { it.isShown }.joinToString(" | ") { it.text } }
        return seen
    }

    private fun showsText(view: AppWidgetHostView, text: String, millis: Long): Boolean {
        val deadline = SystemClock.elapsedRealtime() + millis
        while (SystemClock.elapsedRealtime() < deadline) {
            var found = false
            instrumentation.runOnMainSync { found = texts(view).any { it.isShown && it.text.toString().contains(text) } }
            if (found) return true
            SystemClock.sleep(150)
        }
        return false
    }

    /** Waits for a state condition; the failure message carries [describe] so a timeout says where it stopped. */
    private fun waitUntil(what: String, describe: () -> String, condition: () -> Boolean) {
        val deadline = SystemClock.elapsedRealtime() + 30_000
        while (SystemClock.elapsedRealtime() < deadline) {
            if (condition()) return
            SystemClock.sleep(150)
        }
        fail("Timed out waiting until $what: ${describe()}")
    }

    private fun waitForText(view: AppWidgetHostView, text: String) {
        val deadline = SystemClock.elapsedRealtime() + 30_000
        while (SystemClock.elapsedRealtime() < deadline) {
            var found = false
            instrumentation.runOnMainSync { found = texts(view).any { it.isShown && it.text.toString().contains(text) } }
            if (found) return
            SystemClock.sleep(150)
        }
        var seen = ""
        instrumentation.runOnMainSync {
            seen = texts(view).joinToString(" | ") { "${it.text}${if (it.isShown) "" else " (hidden)"}" } +
                lists(view).joinToString("") { " [list rows ${it.firstVisiblePosition}–${it.lastVisiblePosition} of ${it.count}, touch mode ${it.isInTouchMode}]" }
        }
        fail("Timed out waiting for '$text' in ${view.appWidgetInfo.provider.shortClassName}; showing: $seen")
    }

    /**
     * Taps [text] exactly once, when it is shown and its row takes taps, both checked in the same main-thread step as
     * the tap. The text a caller waited for can be gone again by now: Android empties a placed widget until the next
     * draw when its package changes (WorkManager enables its RescheduleReceiver on first use), and a list on API 30
     * shows "Loading…" rows while it reloads. A row that stays without a tap action still fails.
     */
    private fun click(view: AppWidgetHostView, text: String) {
        var tapped = false
        var accepted = false
        waitUntil("'$text' can be tapped", { "showing: ${shownTexts(view)}" }) {
            instrumentation.runOnMainSync {
                var target: View? = texts(view).firstOrNull { it.isShown && it.text.toString().contains(text) }
                while (target != null && !target.hasOnClickListeners()) target = target.parent as? View
                if (target != null) {
                    tapped = true
                    accepted = target.performClick()
                }
            }
            tapped
        }
        assertTrue("clickable '$text'", accepted)
    }

    private fun capture(view: View, file: File) {
        var bitmap: Bitmap? = null
        instrumentation.runOnMainSync {
            bitmap = Bitmap.createBitmap(view.width.coerceAtLeast(1), view.height.coerceAtLeast(1), Bitmap.Config.ARGB_8888).also {
                // A neutral wallpaper behind the widget so transparency and both themes are visible.
                val canvas = Canvas(it)
                canvas.drawColor(0xFF6B7280.toInt())
                view.draw(canvas)
            }
        }
        file.outputStream().use { bitmap!!.compress(Bitmap.CompressFormat.PNG, 100, it) }
    }

    private class Fixture(var tasks: List<TodoTask>, var habits: HabitDay, var memos: List<MemoNote>, val weather: Weather) {
        /** The account's 관심 종목 list. The data source has no quote call at all: quotes only come from the dashboard. */
        var watchlist: List<WatchItem> = MarketLogic.watchlist(WatchItem("005930", "삼성전자", "stock"))
        var watchlistReads = 0
        /** `marketView.revision` the fixture serves; the push test raises it like a selection on another device. */
        var watchlistRevision = 0L
        /** The list read fails like a dropped network. */
        var offline = false
        /** To-do, habit and memo reads come from the device cache (the widget is offline). */
        var cachedReads = false
        /** Queued writes fail like a dropped network and stay in the queue. */
        var holdWrites = false

        companion object {
            fun create(today: String, now: Long) = Fixture(
                listOf(
                    TodoTask("t1", "장보기", today, "09:00", "once", createdAt = 1),
                    TodoTask("t2", "운동 30분", today, "18:00", "once", createdAt = 2),
                    TodoTask("t3", "보고서 보내기", today, "", "once", createdAt = 3),
                    TodoTask("t4", "치과 예약", today, "", "once", completed = setOf(today), createdAt = 4),
                    TodoTask("t5", "책 반납", "", "", "unscheduled", createdAt = 5),
                    TodoTask("t6", "세탁", today, "", "daily", createdAt = 6),
                ),
                HabitDay(today, listOf(HabitDef("h1", "물 2L 마시기", 0, "check"), HabitDef("h2", "스트레칭", 1, "check"),
                    HabitDef("h3", "일기 쓰기", 2, "check"), HabitDef("h4", "영양제", 3, "check")), setOf("h1"), setOf("h1")),
                listOf(MemoNote("m1", listOf("장보기 목록", "우유", "달걀", "사과", "식빵", "치즈").joinToString("\n"), true, false, now)),
                Weather("47108", "서울", (0 until 24).map {
                    WeatherHour(now - 3_600_000L + it * 3_600_000L, 4.0 + it % 6, if (it % 4 == 0) "cloudy" else "clear-day", it * 3 % 100)
                }),
            )
        }
    }

    /** Fixture data source: no network or Firebase; writes are recorded and applied to the fixture. */
    private class FixtureSource(private val data: Fixture, private val writes: MutableList<String>) : WidgetDataSource {
        override suspend fun todos(uid: String) = Fetched(data.tasks, data.cachedReads)
        override suspend fun habits(uid: String, date: String) = Fetched(data.habits, data.cachedReads)
        override suspend fun memos(uid: String) = Fetched(data.memos, data.cachedReads)
        override suspend fun weather(uid: String, now: Long) = Fetched(data.weather, false)
        override suspend fun marketWatchlist(uid: String): Fetched<MarketList> {
            if (data.offline) throw java.io.IOException("offline")
            data.watchlistReads++
            return Fetched(MarketList(data.watchlist, data.watchlistRevision), false)
        }
        override suspend fun setTodoDone(uid: String, taskId: String, dateKey: String, done: Boolean) {
            writes += "todo:$taskId:$dateKey:$done"
            data.tasks = data.tasks.map { if (it.id == taskId) it.copy(completed = if (done) it.completed + dateKey else it.completed - dateKey) else it }
        }
        override suspend fun createTodo(uid: String, taskId: String, title: String, date: String) { writes += "add:$title" }
        override suspend fun setHabitChecked(uid: String, date: String, habitId: String, checked: Boolean) { writes += "habit:$habitId:$checked" }
        override suspend fun appendMemoLine(uid: String, memoId: String, line: String, actionId: String) {
            if (data.holdWrites) throw java.io.IOException("offline")
            writes += "memo:$memoId:$line"
        }
    }
}
