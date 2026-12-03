package com.propig.app

import android.app.Activity
import android.app.Instrumentation
import android.appwidget.AppWidgetHost
import android.appwidget.AppWidgetHostView
import android.appwidget.AppWidgetManager
import android.appwidget.AppWidgetProviderInfo
import android.content.ComponentName
import android.content.Context
import android.content.Intent
import android.graphics.Bitmap
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.drawable.GradientDrawable
import android.os.Bundle
import android.os.SystemClock
import android.view.View
import android.view.ViewGroup
import android.view.WindowManager
import android.view.inputmethod.InputMethodManager
import android.widget.AbsListView
import android.widget.EditText
import android.widget.FrameLayout
import android.widget.TextView
import androidx.test.ext.junit.runners.AndroidJUnit4
import androidx.test.platform.app.InstrumentationRegistry
import com.propig.app.widget.CacheEntry
import com.propig.app.widget.Fetched
import com.propig.app.widget.GeuttunWidgets
import com.propig.app.widget.HabitDay
import com.propig.app.widget.HabitDef
import com.propig.app.widget.MarketList
import com.propig.app.widget.MarketLogic
import com.propig.app.widget.MemoNote
import com.propig.app.widget.QuickInputActivity
import com.propig.app.widget.TodoTask
import com.propig.app.widget.WatchItem
import com.propig.app.widget.Weather
import com.propig.app.widget.WeatherHour
import com.propig.app.widget.WidgetConfig
import com.propig.app.widget.WidgetConfigActivity
import com.propig.app.widget.WidgetDataSource
import com.propig.app.widget.WidgetGraph
import com.propig.app.widget.WidgetKind
import com.propig.app.widget.WidgetLogic
import com.propig.app.widget.WidgetStore
import com.propig.app.widget.WidgetUpdater
import kotlinx.coroutines.runBlocking
import org.json.JSONArray
import org.json.JSONObject
import org.junit.After
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertTrue
import org.junit.Assert.fail
import org.junit.Before
import org.junit.Test
import org.junit.runner.RunWith
import java.io.File

/**
 * Google Play phone screenshots (docs/store/geuttun-app-play-listing.md §2). One scene per run: the five Glance widgets
 * are bound in a real AppWidgetHost and laid out on a launcher-like 4-column grid over a plain wallpaper, then the whole
 * display (status bar and navigation bar included) is saved with UiAutomation. Fixture data only (no network, no
 * Firebase account), and every value the widgets show is synthetic: 관심 종목 is the made-up `예시전자` with example
 * quotes. scripts/capture-geuttun-play-shots.sh sets the emulator clock to the scene time first, so the TextClock and
 * the fixture agree and a rerun on the same commit draws the same screen.
 *
 * Arguments: `scene` (see [SCENES]) and `now` (epoch millis of the fixed scene time).
 */
@RunWith(AndroidJUnit4::class)
class GeuttunPlayShotsTest {
    private val instrumentation: Instrumentation = InstrumentationRegistry.getInstrumentation()
    private val context: Context = instrumentation.targetContext
    private val manager = AppWidgetManager.getInstance(context)
    private val host = AppWidgetHost(context, 0x4756)
    private val args = InstrumentationRegistry.getArguments()
    private val now = args.getString("now")?.toLongOrNull() ?: error("pass -e now <epoch millis>")
    private val today = WidgetLogic.today(now)
    private val realClock = WidgetGraph.clock
    private lateinit var activity: Activity
    private lateinit var mount: FrameLayout

    /** A widget on the grid: [col], [row] and the span in cells (the 2×1, 2×2, 4×2 and 4×4 the listing names). */
    private data class Spot(val kind: WidgetKind, val col: Int, val row: Int, val cols: Int, val rows: Int)

    /** [done]: to-dos already checked today. The summary scene checks more so its 4×4 list of 남은 일 fits without a cut row. */
    private data class Scene(val dark: Boolean, val spots: List<Spot>, val done: Set<String> = setOf("t4"))

    @Before fun setUp() {
        WidgetGraph.account = { "widget-qa" }
        WidgetGraph.clock = { now }
        val store = WidgetStore(context)
        store.setOwner("widget-qa")
        seed(store)
        activity = instrumentation.startActivitySync(Intent().setClassName(context, "com.propig.app.HabitsActivity").addFlags(Intent.FLAG_ACTIVITY_NEW_TASK))
        mount = FrameLayout(activity)
        instrumentation.runOnMainSync { host.startListening() }
    }

    @After fun tearDown() {
        WidgetGraph.clock = realClock
        instrumentation.runOnMainSync {
            host.stopListening()
            host.deleteHost()
            activity.finish()
        }
        WidgetStore(context).setOwner(null)
    }

    @Test fun capturesPlayScene() {
        val name = args.getString("scene") ?: error("pass -e scene <name>")
        val scene = SCENES[name] ?: error("unknown scene $name; known: ${SCENES.keys}")
        val out = File(context.filesDir, "play-shots").apply { mkdirs() }
        showHome(scene.dark)
        val views = scene.spots.map { it to place(it) }
        runBlocking { WidgetUpdater.update(context, scene.spots.map { it.kind }.toSet()) }
        for ((spot, view) in views) waitForText(view, expectedText(spot))
        // The TextClock reads the emulator clock; the capture script set it to the scene time.
        args.getString("clock")?.let { clock ->
            for ((spot, view) in views) if (spot.kind == WidgetKind.CLOCK) waitForText(view, clock)
        }
        when (name) {
            "memo-input" -> openMemoInput()
            "widget-settings" -> openSettings(views.first { it.first.kind == WidgetKind.MEMO }.second)
        }
        // Scroll bars fade on a timer, so two runs would differ; a launcher page at rest shows none.
        instrumentation.runOnMainSync { hideScrollBars(mount) }
        SystemClock.sleep(1_500)
        // Android 12+ may recreate a widget list after an update; hide again on the list that is drawn now.
        instrumentation.runOnMainSync { hideScrollBars(mount) }
        instrumentation.waitForIdleSync()
        SystemClock.sleep(300)
        val screen = instrumentation.uiAutomation.takeScreenshot() ?: error("UiAutomation returned no screenshot")
        File(out, "$name.png").outputStream().use { screen.compress(Bitmap.CompressFormat.PNG, 100, it) }
        // Each widget alone on a transparent background, for the feature graphic.
        for ((spot, view) in views) save(view, File(out, "$name-${spot.kind.id}-${spot.cols}x${spot.rows}.png"))
    }

    /** The launcher-like page: edge to edge behind the system bars, plain gradient wallpaper, no app icons. */
    @Suppress("DEPRECATION")
    private fun showHome(dark: Boolean) {
        instrumentation.runOnMainSync {
            activity.actionBar?.hide()
            val window = activity.window
            window.clearFlags(WindowManager.LayoutParams.FLAG_TRANSLUCENT_STATUS or WindowManager.LayoutParams.FLAG_TRANSLUCENT_NAVIGATION)
            window.addFlags(WindowManager.LayoutParams.FLAG_DRAWS_SYSTEM_BAR_BACKGROUNDS)
            window.statusBarColor = Color.TRANSPARENT
            window.navigationBarColor = Color.TRANSPARENT
            var flags = View.SYSTEM_UI_FLAG_LAYOUT_STABLE or View.SYSTEM_UI_FLAG_LAYOUT_FULLSCREEN or View.SYSTEM_UI_FLAG_LAYOUT_HIDE_NAVIGATION
            if (!dark) flags = flags or View.SYSTEM_UI_FLAG_LIGHT_STATUS_BAR or View.SYSTEM_UI_FLAG_LIGHT_NAVIGATION_BAR
            window.decorView.systemUiVisibility = flags
            mount.background = GradientDrawable(
                GradientDrawable.Orientation.TL_BR,
                if (dark) intArrayOf(0xFF0C181B.toInt(), 0xFF173236.toInt(), 0xFF22403F.toInt())
                else intArrayOf(0xFFF4F5F1.toInt(), 0xFFDCE7DF.toInt(), 0xFFC3D6CB.toInt()),
            )
            activity.setContentView(mount, ViewGroup.LayoutParams(-1, -1))
        }
        instrumentation.waitForIdleSync()
    }

    /** Binds [spot] and puts it on the grid: 4 columns of 92 dp and rows of 96 dp, so the spans keep their layouts. */
    private fun place(spot: Spot): AppWidgetHostView {
        val provider = ComponentName(context, WidgetUpdater.receivers.getValue(spot.kind))
        val info: AppWidgetProviderInfo = manager.installedProviders.firstOrNull { it.provider == provider }
            ?: error("Android registered $provider")
        val id = host.allocateAppWidgetId()
        assertTrue("bound $provider", manager.bindAppWidgetIdIfAllowed(id, provider))
        WidgetStore(context).putConfig(id, WidgetConfig())
        val metrics = context.resources.displayMetrics
        val density = metrics.density
        // The span less an 8 dp gutter: 2×1 = 176×88, 2×2 = 176×184, 4×2 = 360×184, 4×4 = 360×376 (WidgetSize.of).
        val widthDp = spot.cols * CELL_W - 8
        val heightDp = spot.rows * CELL_H - 8
        val padding = AppWidgetHostView.getDefaultPaddingForWidget(context, provider, null)
        val padW = ((padding.left + padding.right) / density).toInt()
        val padH = ((padding.top + padding.bottom) / density).toInt()
        val screenDp = metrics.widthPixels / density
        val left = (screenDp - 4 * CELL_W) / 2 + spot.col * CELL_W + 4 - padW / 2f
        val top = TOP_DP + spot.row * CELL_H + 4 - padH / 2f
        var view: AppWidgetHostView? = null
        instrumentation.runOnMainSync {
            view = host.createView(activity, id, info).also {
                    it.updateAppWidgetSize(Bundle(), widthDp + padW, heightDp + padH, widthDp + padW, heightDp + padH)
                mount.addView(it, FrameLayout.LayoutParams(((widthDp + padW) * density).toInt(), ((heightDp + padH) * density).toInt()).apply {
                    leftMargin = (left * density).toInt()
                    topMargin = (top * density).toInt()
                })
            }
        }
        return view!!
    }

    private fun expectedText(spot: Spot): String = when (spot.kind) {
        WidgetKind.TODO -> if (spot.rows == 1) "남은 할 일" else "보고서 보내기"
        WidgetKind.MEMO -> "장보기 목록"
        WidgetKind.SUMMARY -> "습관"
        WidgetKind.CLOCK -> "°"
        WidgetKind.MARKET -> if (spot.rows == 1) "예시전자" else "코스피"
    }

    /** The memo's + : the one-line dialog over the home screen, with a line typed in (the keyboard is disabled). */
    private fun openMemoInput() {
        val monitor = instrumentation.addMonitor(QuickInputActivity::class.java.name, null, false)
        try {
            context.startActivity(Intent(context, QuickInputActivity::class.java)
                .putExtra(QuickInputActivity.EXTRA_MODE, QuickInputActivity.MODE_MEMO)
                .putExtra(QuickInputActivity.EXTRA_MEMO, "m1")
                .addFlags(Intent.FLAG_ACTIVITY_NEW_TASK))
            val dialog = instrumentation.waitForMonitorWithTimeout(monitor, 15_000)
            assertNotNull("the memo's + opens the one-line dialog", dialog)
            instrumentation.runOnMainSync {
                dialog.findViewById<EditText>(R.id.widget_quick_input).apply {
                    setText("식빵 한 봉")
                    setSelection(text.length)
                    // A blinking cursor would make two runs differ.
                    isCursorVisible = false
                    // No on-screen keyboard over the home screen (the capture script also turns the keyboards off).
                    dialog.window.setSoftInputMode(WindowManager.LayoutParams.SOFT_INPUT_STATE_ALWAYS_HIDDEN)
                    (dialog.getSystemService(Context.INPUT_METHOD_SERVICE) as InputMethodManager).hideSoftInputFromWindow(windowToken, 0)
                }
            }
        } finally {
            instrumentation.removeMonitor(monitor)
        }
        instrumentation.waitForIdleSync()
    }

    /** The settings screen a launcher opens when the memo widget is placed (theme, opacity, which memo). */
    private fun openSettings(view: AppWidgetHostView) {
        val monitor = instrumentation.addMonitor(WidgetConfigActivity::class.java.name, null, false)
        try {
            context.startActivity(Intent(context, WidgetConfigActivity::class.java)
                .putExtra(AppWidgetManager.EXTRA_APPWIDGET_ID, view.appWidgetId)
                .addFlags(Intent.FLAG_ACTIVITY_NEW_TASK))
            val settings = instrumentation.waitForMonitorWithTimeout(monitor, 15_000)
            assertNotNull("the widget settings screen opens", settings)
            waitUntil("the settings list the memo") {
                var found = false
                instrumentation.runOnMainSync { found = texts(settings.window.decorView).any { it.isShown && it.text.toString().contains("장보기 목록") } }
                found
            }
        } finally {
            instrumentation.removeMonitor(monitor)
        }
        instrumentation.waitForIdleSync()
    }

    private fun seed(store: WidgetStore) {
        val fixture = Fixture.create(today, now, SCENES[args.getString("scene")]?.done ?: setOf("t4"))
        store.putEntry("todo", CacheEntry("widget-qa", now, false, null, JSONObject().put("tasks", JSONArray(fixture.tasks.map { it.toJson() }))))
        store.putEntry("habit", CacheEntry("widget-qa", now, false, null, fixture.habits.toJson()))
        store.putEntry("memo", CacheEntry("widget-qa", now, false, null, JSONObject().put("notes", JSONArray(fixture.memos.map { it.toJson() }))))
        store.putEntry("weather", CacheEntry("widget-qa", now, false, null, fixture.weather.toJson()))
        // The dashboard sent these an hour ago (Friday's close, so a Saturday shows 장 마감). Example values only.
        assertTrue(GeuttunWidgets.storeMarket(context, "widget-qa", marketJson(now - 3_600_000L), now))
        WidgetGraph.source = { FixtureSource(fixture) }
    }

    private fun marketJson(at: Long): String {
        fun item(code: String, name: String, kind: String) = JSONObject().put("code", code).put("name", name).put("kind", kind)
        fun quote(code: String, close: Double, change: Double) =
            JSONObject().put("code", code).put("close", close).put("change", change).put("date", QUOTE_DATE)
        return JSONObject()
            .put("watchlist", JSONArray(listOf(item(EXAMPLE_STOCK.code, EXAMPLE_STOCK.name, "stock"), item("KOSPI", "코스피", "index"), item("KOSDAQ", "코스닥", "index"))))
            .put("quotes", JSONArray(listOf(quote(EXAMPLE_STOCK.code, 12345.0, 1.23), quote("KOSPI", 2345.67, -0.45), quote("KOSDAQ", 789.01, 0.12))))
            .put("quotedAt", at).put("failed", false).toString()
    }

    private fun save(view: View, file: File) {
        var bitmap: Bitmap? = null
        instrumentation.runOnMainSync {
            bitmap = Bitmap.createBitmap(view.width.coerceAtLeast(1), view.height.coerceAtLeast(1), Bitmap.Config.ARGB_8888).also {
                view.draw(Canvas(it))
            }
        }
        file.outputStream().use { bitmap!!.compress(Bitmap.CompressFormat.PNG, 100, it) }
    }

    private fun hideScrollBars(view: View) {
        if (view is AbsListView) {
            view.isVerticalScrollBarEnabled = false
            view.invalidate()
        }
        if (view is ViewGroup) for (i in 0 until view.childCount) hideScrollBars(view.getChildAt(i))
    }

    private fun texts(view: View, into: MutableList<TextView> = mutableListOf()): List<TextView> {
        if (view is TextView) into += view
        if (view is ViewGroup) for (i in 0 until view.childCount) texts(view.getChildAt(i), into)
        return into
    }

    private fun waitUntil(what: String, condition: () -> Boolean) {
        val deadline = SystemClock.elapsedRealtime() + 30_000
        while (SystemClock.elapsedRealtime() < deadline) {
            if (condition()) return
            SystemClock.sleep(150)
        }
        fail("Timed out waiting until $what")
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
        instrumentation.runOnMainSync { seen = texts(view).joinToString(" | ") { "${it.text}${if (it.isShown) "" else " (hidden)"}" } }
        fail("Timed out waiting for '$text' in ${view.appWidgetInfo.provider.shortClassName}; showing: $seen")
    }

    private class Fixture(val tasks: List<TodoTask>, val habits: HabitDay, val memos: List<MemoNote>, val weather: Weather) {
        companion object {
            fun create(today: String, now: Long, done: Set<String>): Fixture {
                fun checked(id: String) = if (id in done) setOf(today) else emptySet()
                val hour = 3_600_000L
                val start = now - now % hour
                val temps = listOf(3.0, 4.0, 5.0, 6.0, 7.0, 7.0, 8.0, 8.0, 7.0, 6.0, 5.0, 4.0)
                return Fixture(
                    listOf(
                        TodoTask("t1", "장보기", today, "", "once", completed = checked("t1"), createdAt = 1),
                        TodoTask("t2", "운동 30분", today, "18:00", "once", completed = checked("t2"), createdAt = 2),
                        TodoTask("t3", "보고서 보내기", today, "", "once", completed = checked("t3"), createdAt = 3),
                        TodoTask("t4", "치과 예약", today, "", "once", completed = checked("t4"), createdAt = 4),
                        TodoTask("t5", "책 반납", "", "", "unscheduled", completed = checked("t5"), createdAt = 5),
                        TodoTask("t6", "세탁", today, "", "daily", completed = checked("t6"), createdAt = 6),
                    ),
                    HabitDay(today, listOf(HabitDef("h1", "물 2L 마시기", 0, "check"), HabitDef("h2", "스트레칭", 1, "check"),
                        HabitDef("h3", "일기 쓰기", 2, "check"), HabitDef("h4", "영양제", 3, "check")), setOf("h1", "h4"), setOf("h1", "h4")),
                    listOf(MemoNote("m1", listOf("장보기 목록", "우유", "달걀", "사과", "두부", "대파").joinToString("\n"), true, false, now)),
                    Weather("47108", "서울", (0 until 24).map {
                        WeatherHour(start - hour + it * hour, temps[it % temps.size], if (it % 5 == 3) "cloudy" else "clear-day", if (it % 5 == 3) 20 else 0)
                    }),
                )
            }
        }
    }

    /** Fixture data source: no network or Firebase. Nothing is written in these scenes. */
    private class FixtureSource(private val data: Fixture) : WidgetDataSource {
        override suspend fun todos(uid: String) = Fetched(data.tasks, false)
        override suspend fun habits(uid: String, date: String) = Fetched(data.habits, false)
        override suspend fun memos(uid: String) = Fetched(data.memos, false)
        override suspend fun weather(uid: String, now: Long) = Fetched(data.weather, false)
        override suspend fun marketWatchlist(uid: String) = Fetched(MarketList(MarketLogic.watchlist(EXAMPLE_STOCK), 0L), false)
        override suspend fun setTodoDone(uid: String, taskId: String, dateKey: String, done: Boolean) = Unit
        override suspend fun createTodo(uid: String, taskId: String, title: String, date: String) = Unit
        override suspend fun setHabitChecked(uid: String, date: String, habitId: String, checked: Boolean) = Unit
        override suspend fun appendMemoLine(uid: String, memoId: String, line: String, actionId: String) = Unit
    }

    companion object {
        private const val CELL_W = 92
        private const val CELL_H = 96
        /** First grid row, below the status bar (24 dp) like a launcher page without a search bar. */
        private const val TOP_DP = 52
        private const val QUOTE_DATE = "2026-12-04"
        /** A made-up stock (valid code shape, no real listing) so no screen shows a real quote. */
        private val EXAMPLE_STOCK = WatchItem("EX0001", "예시전자", "stock")

        private fun home(dark: Boolean) = Scene(dark, listOf(
            Spot(WidgetKind.TODO, 0, 0, 4, 2),
            Spot(WidgetKind.SUMMARY, 0, 2, 2, 2),
            Spot(WidgetKind.CLOCK, 2, 2, 2, 1),
            Spot(WidgetKind.MARKET, 2, 3, 2, 1),
            Spot(WidgetKind.MEMO, 0, 4, 4, 2),
        ))

        /** The scene names are the file names; the listing doc maps them to the Play slots and captions. */
        private val SCENES = linkedMapOf(
            "home-light" to home(false),
            "home-dark" to home(true),
            "summary" to Scene(false, listOf(Spot(WidgetKind.SUMMARY, 0, 0, 4, 2), Spot(WidgetKind.SUMMARY, 0, 2, 4, 4)), done = setOf("t1", "t2", "t4", "t6")),
            "memo-input" to Scene(false, listOf(Spot(WidgetKind.MEMO, 0, 0, 4, 2), Spot(WidgetKind.TODO, 0, 2, 4, 2))),
            "clock" to Scene(false, listOf(Spot(WidgetKind.CLOCK, 0, 0, 4, 4), Spot(WidgetKind.CLOCK, 0, 4, 2, 2), Spot(WidgetKind.CLOCK, 2, 4, 2, 1))),
            "market" to Scene(false, listOf(Spot(WidgetKind.MARKET, 0, 0, 4, 4), Spot(WidgetKind.MARKET, 0, 4, 2, 2), Spot(WidgetKind.MARKET, 2, 4, 2, 1))),
            "widget-settings" to Scene(false, listOf(Spot(WidgetKind.MEMO, 0, 0, 4, 2))),
        )
    }
}
