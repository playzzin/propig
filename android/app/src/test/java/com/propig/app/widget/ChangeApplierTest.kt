package com.propig.app.widget

import android.content.Context
import android.graphics.Color as AndroidColor
import androidx.compose.ui.graphics.toArgb
import androidx.glance.appwidget.testing.unit.runGlanceAppWidgetUnitTest
import androidx.glance.testing.unit.hasTextEqualTo
import androidx.work.WorkInfo
import androidx.work.WorkManager
import com.propig.app.widget.ui.ClockContent
import com.propig.app.widget.ui.GeuttunTokens
import com.propig.app.widget.ui.SummaryContent
import com.propig.app.widget.ui.WidgetPalettes
import com.propig.app.widget.ui.WidgetSize
import kotlinx.coroutines.test.runTest
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Before
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner
import org.robolectric.annotation.Config

/**
 * Stage 4: 그뚠앱 applies the web control tower's change requests (docs/geuttun-3device-widget-plan.md).
 * The backend fake follows the rules' transitions; [ChangeApplier] is the real loop.
 */
@RunWith(RobolectricTestRunner::class)
class ChangeApplierTest {
    private lateinit var context: Context
    private val backend get() = TestGraph.settings
    private val store get() = WidgetStore(context)
    private val clock = 41
    private val summary = 42

    @Before fun setUp() {
        context = TestGraph.install()
        DeviceIdentity.get(context, "uid-a")
        TestGraph.placed[clock] = WidgetKind.CLOCK
        TestGraph.placed[summary] = WidgetKind.SUMMARY
        backend.widgetCopy("android-$clock", 3)
        backend.widgetCopy("android-$summary", 1)
    }

    private suspend fun run() = ChangeApplier.run(context)

    // ---- applying ------------------------------------------------------------------------------------------------

    @Test fun widgetRequestIsAppliedWithTheCopyInOneCommit() = runTest {
        // The first run uploads the local copy (v2 sections + override) before comparing versions.
        run()
        val base = backend.widgets.getValue("android-$clock")["version"] as Long
        backend.add("r1", mapOf("opacity" to 70L, "items" to listOf("weather", "date"), "themeOverride" to mapOf("theme" to "calm", "accent" to "sky")),
            widgetId = "android-$clock", baseVersion = base)

        val report = run()

        assertEquals(listOf("r1"), report.applied)
        assertEquals("applied", backend.status("r1"))
        assertEquals(base + 1, backend.requests.getValue("r1")["appliedVersion"])
        val copy = backend.widgets.getValue("android-$clock")
        assertEquals(base + 1, copy["version"])
        assertEquals(2, copy["schemaVersion"])
        assertEquals(70, copy["opacity"])
        assertEquals("sections in vocabulary order", listOf("date", "weather"), copy["items"])
        assertEquals(mapOf("theme" to "calm", "accent" to "sky"), copy["themeOverride"])
        val local = store.config(clock)
        assertEquals(70, local.opacity)
        assertEquals(listOf("date", "weather"), local.sections(WidgetKind.CLOCK))
        assertEquals(ThemeChoice("calm", "sky"), local.themeOverride)
        assertTrue("nothing left to resend", store.journal("uid-a").isEmpty())
    }

    @Test fun requestsAreHandledInRequestedOrder() = runTest {
        run()
        backend.add("late", mapOf("theme" to "paper"), requestedAt = TestGraph.NOW - 1_000, baseVersion = 0)
        val v = backend.widgets.getValue("android-$summary")["version"] as Long
        backend.add("early", mapOf("opacity" to 60L), widgetId = "android-$summary", baseVersion = v, requestedAt = TestGraph.NOW - 9_000)
        run()
        assertEquals(listOf("start:early", "applied:early", "start:late", "applied:late"), backend.calls)
    }

    @Test fun deviceRequestMovesSettingsVersionAndRedrawsWithTheTheme() = runTest {
        backend.add("d1", mapOf("theme" to "calm", "accent" to "violet"), baseVersion = 0)
        run()
        assertEquals("applied", backend.status("d1"))
        assertEquals(1L, backend.settingsVersion)
        assertEquals(ThemeChoice("calm", "violet"), backend.deviceChoice)
        assertEquals(DeviceSettings(1, ThemeChoice("calm", "violet")), store.deviceSettings("uid-a"))

        // null inherits: clearing the accent keeps the theme.
        backend.add("d2", mapOf("accent" to null), baseVersion = 1)
        run()
        assertEquals(ThemeChoice("calm", null), backend.deviceChoice)
        assertEquals(2L, backend.settingsVersion)
    }

    // ---- rejections ----------------------------------------------------------------------------------------------

    @Test fun everyRejectReason() = runTest {
        run()
        val v = backend.widgets.getValue("android-$clock")["version"] as Long
        backend.add("position", mapOf("x" to 10L, "width" to 300L), widgetId = "android-$clock", baseVersion = v, requestedAt = TestGraph.NOW - 9_000)
        backend.add("preset", mapOf("presetId" to "p1", "presetGeneration" to "g".repeat(16), "presetVersion" to 1L), baseVersion = 0, requestedAt = TestGraph.NOW - 8_000)
        backend.add("faint", mapOf("opacity" to 20L), widgetId = "android-$clock", baseVersion = v, requestedAt = TestGraph.NOW - 7_000)
        backend.add("token", mapOf("items" to listOf("size-4x2")), widgetId = "android-$clock", baseVersion = v, requestedAt = TestGraph.NOW - 6_000)
        backend.add("memoItems", mapOf("items" to listOf("todo")), widgetId = "android-$summary", baseVersion = 2, requestedAt = TestGraph.NOW - 5_500)
        backend.add("accent", mapOf("themeOverride" to mapOf("theme" to "paper", "accent" to "mint")), widgetId = "android-$clock", baseVersion = v, requestedAt = TestGraph.NOW - 5_000)
        backend.add("stale", mapOf("opacity" to 80L), widgetId = "android-$clock", baseVersion = v - 1, requestedAt = TestGraph.NOW - 4_000)
        backend.add("gone", mapOf("opacity" to 80L), widgetId = "android-99", baseVersion = 1, requestedAt = TestGraph.NOW - 3_000)
        backend.add("old", mapOf("opacity" to 80L), widgetId = "android-$clock", baseVersion = v, requestedAt = TestGraph.NOW - ChangeRequest.TTL_MS - 1)

        run()

        fun reason(id: String) = backend.requests.getValue(id)["reason"]
        fun detail(id: String) = backend.requests.getValue(id)["reasonDetail"] as String
        assertEquals("unsupported", reason("position"))
        assertTrue(detail("position").contains("width") && detail("position").contains("x"))
        assertEquals("unsupported", reason("preset"))
        assertEquals("invalid", reason("faint"))
        assertEquals("Android 위젯은 40~100%", detail("faint"))
        assertEquals("invalid", reason("token"))
        // 오늘 요약 at version 2 after the first upload; `todo` is its own section, so this one is applied.
        assertEquals("applied", backend.status("memoItems"))
        assertEquals("invalid", reason("accent"))
        assertEquals("conflict", reason("stale"))
        assertEquals("invalid", reason("gone"))
        assertEquals("expired", backend.status("old"))
        assertEquals("expired", reason("old"))
        // A rejected request leaves the local widget as it was.
        assertEquals(100, store.config(clock).opacity)
        assertEquals(ThemeChoice(), store.config(clock).themeOverride)
    }

    @Test fun localEditNotUploadedYetMakesAnOlderRequestAConflict() = runTest {
        run()
        val v = backend.widgets.getValue("android-$clock")["version"] as Long
        backend.add("r", mapOf("opacity" to 50L), widgetId = "android-$clock", baseVersion = v)
        // The user changed the widget on the phone before the request arrived.
        store.putConfig(clock, store.config(clock).copy(opacity = 90))
        run()
        assertEquals("conflict", backend.requests.getValue("r")["reason"])
        assertEquals(90, store.config(clock).opacity)
        assertEquals(v + 1, backend.widgets.getValue("android-$clock")["version"])
    }

    // ---- races and restarts ----------------------------------------------------------------------------------------

    @Test fun webReplacementWinsBeforeTheDeviceStarts() = runTest {
        run()
        val v = backend.widgets.getValue("android-$clock")["version"] as Long
        backend.add("old", mapOf("opacity" to 50L), widgetId = "android-$clock", baseVersion = v, requestedAt = TestGraph.NOW - 9_000)
        backend.beforeStart = { id ->
            if (id == "old" && backend.status("old") == "pending") {
                backend.requests.getValue("old")["status"] = "replaced"
                backend.add("new", mapOf("opacity" to 60L), widgetId = "android-$clock", baseVersion = v, requestedAt = TestGraph.NOW - 1_000)
            }
        }
        run()
        assertEquals("replaced", backend.status("old"))
        // The replacement was created after the list was read: the next run (its push) applies it.
        run()
        assertEquals("applied", backend.status("new"))
        assertEquals(60, store.config(clock).opacity)
    }

    @Test fun deviceStartedFirstSoTheWebIsBusyAndTheRequestIsStillApplied() = runTest {
        run()
        val v = backend.widgets.getValue("android-$clock")["version"] as Long
        backend.add("r", mapOf("opacity" to 55L), widgetId = "android-$clock", baseVersion = v)
        var webSawBusy = false
        backend.beforeCommit = { webSawBusy = backend.status("r") == "applying" } // submitChangeRequest would throw Busy
        run()
        assertTrue(webSawBusy)
        assertEquals("applied", backend.status("r"))
    }

    @Test fun lostReplyAfterTheCommitIsSettledWithoutApplyingTwice() = runTest {
        run()
        val v = backend.widgets.getValue("android-$clock")["version"] as Long
        backend.add("r", mapOf("opacity" to 65L), widgetId = "android-$clock", baseVersion = v)
        backend.loseNextCommitReply = true

        val first = run()
        assertTrue("network error: run again", first.retry)
        assertEquals("applied on the server", "applied", backend.status("r"))
        assertEquals("kept for the resend", listOf("r"), store.journal("uid-a").map { it.requestId })

        val second = run()
        assertFalse(second.retry)
        assertTrue(store.journal("uid-a").isEmpty())
        assertEquals(65, store.config(clock).opacity)
        assertEquals(v + 1, backend.widgets.getValue("android-$clock")["version"])
        assertEquals(1, backend.calls.count { it == "applied:r" })
    }

    @Test fun offlineAfterTheLocalChangeResumesFromTheSavedResult() = runTest {
        run()
        val v = backend.widgets.getValue("android-$clock")["version"] as Long
        backend.add("r", mapOf("items" to listOf("date")), widgetId = "android-$clock", baseVersion = v)
        backend.beforeCommit = { backend.offline = true; throw java.io.IOException("dropped") }
        assertTrue(run().retry)
        assertEquals("applying", backend.status("r"))
        assertEquals("the widget already shows it", listOf("date"), store.config(clock).sections(WidgetKind.CLOCK))
        backend.beforeCommit = null

        // Even a restart past 7 days finishes a started request.
        backend.offline = false
        TestGraph.uid = "uid-a"
        WidgetGraph.clock = { TestGraph.NOW + ChangeRequest.TTL_MS * 2 }
        run()
        assertEquals("applied", backend.status("r"))
        assertEquals(listOf("date"), backend.widgets.getValue("android-$clock")["items"])
        WidgetGraph.clock = { TestGraph.NOW }
    }

    @Test fun savedResultWhoseTargetMovedIsAConflictAndTheWidgetGoesBack() = runTest {
        run()
        val v = backend.widgets.getValue("android-$clock")["version"] as Long
        backend.add("r", mapOf("opacity" to 45L), widgetId = "android-$clock", baseVersion = v)
        backend.beforeCommit = { backend.widgets.getValue("android-$clock")["version"] = v + 1 } // another upload
        run()
        assertEquals("conflict", backend.requests.getValue("r")["reason"])
        assertEquals("rejected leaves the widget as it was", 100, store.config(clock).opacity)
        assertTrue(store.journal("uid-a").isEmpty())
    }

    @Test fun startedWithoutASavedResultIsAppliedFromTheStart() = runTest {
        run()
        val v = backend.widgets.getValue("android-$clock")["version"] as Long
        backend.add("r", mapOf("opacity" to 75L), widgetId = "android-$clock", baseVersion = v, status = "applying")
        run()
        assertEquals("applied", backend.status("r"))
        assertEquals(75, store.config(clock).opacity)
    }

    @Test fun signingOutAndInToTheSameAccountMidRunReappliesAfterwards() = runTest {
        run()
        val v = backend.widgets.getValue("android-$clock")["version"] as Long
        backend.add("r", mapOf("opacity" to 85L), widgetId = "android-$clock", baseVersion = v)
        backend.beforeStart = {
            store.setOwner(null)
            store.setOwner("uid-a") // a new session for the same uid
        }
        run()
        assertEquals("the old session does not apply or report", "applying", backend.status("r"))
        assertEquals(100, store.config(clock).opacity)

        backend.beforeStart = null
        run()
        assertEquals("applied", backend.status("r"))
        assertEquals(85, store.config(clock).opacity)
    }

    @Test fun anotherAccountNeverReceivesTheResult() = runTest {
        run()
        val v = backend.widgets.getValue("android-$clock")["version"] as Long
        backend.add("r", mapOf("opacity" to 85L), widgetId = "android-$clock", baseVersion = v)
        backend.beforeStart = { TestGraph.uid = "uid-b"; store.setOwner("uid-b") }
        run()
        assertEquals("applying", backend.status("r"))
        assertTrue(store.journal("uid-a").isEmpty())
        assertEquals(100, store.config(clock).opacity)
    }

    // ---- theme selection and drawing ------------------------------------------------------------------------------

    @Test fun themeOrderAndInheritance() {
        val auto = ThemeRules.resolve(null, null, null)
        assertNull("no layer chose a theme: follow the system", auto.theme)
        assertEquals(ResolvedTheme("calm", "sky", "sky"), ThemeRules.resolve(ThemeChoice(accent = "sky"), ThemeChoice("calm"), ThemeChoice("paper", "ocean")))
        assertEquals("widget beats device beats account", "minimal", ThemeRules.resolve(ThemeChoice("minimal"), ThemeChoice("calm"), ThemeChoice("paper")).theme)
        assertEquals("account when nothing closer", "paper", ThemeRules.resolve(ThemeChoice(), ThemeChoice(), ThemeChoice("paper")).theme)
        // paper does not allow mint (manifest): the next allowed accent wins, else the theme's own.
        assertEquals("ocean", ThemeRules.resolve(ThemeChoice(accent = "mint"), null, ThemeChoice("paper", "ocean")).dayAccent)
        assertNull(ThemeRules.resolve(ThemeChoice("paper", "mint"), null, null).dayAccent)
        // Automatic day/night picks the accent separately for paper (day) and neon-glass (night).
        val split = ThemeRules.resolve(ThemeChoice(accent = "mint"), ThemeChoice(accent = "plum"), null)
        assertEquals("plum", split.dayAccent)
        assertEquals("mint", split.nightAccent)
        // Change semantics: missing keeps, null inherits, a null override clears.
        assertEquals(ThemeChoice("calm", null), ThemeRules.applyChange(ThemeChoice("calm", "sky"), mapOf("accent" to null)))
        assertEquals(ThemeChoice(), ThemeRules.applyChange(ThemeChoice("calm", "sky"), null))
        assertNull(ThemeRules.applyChange(ThemeChoice(), mapOf("theme" to "neon")))
        assertNull(ThemeRules.applyChange(ThemeChoice(), mapOf("font" to "x")))
    }

    @Test fun webThemeReplacesPhoneColoursAndTheSettingsScreenCanGoBack() {
        val dynamic = WidgetConfig(theme = WidgetTheme.DEVICE)
        val applied = (ChangeEvaluator.widget(WidgetKind.CLOCK, dynamic, mapOf("themeOverride" to mapOf("theme" to "calm"))) as Decision.Apply).next
        assertEquals(WidgetTheme.TOKEN, applied.theme)
        val accentOnly = (ChangeEvaluator.widget(WidgetKind.CLOCK, dynamic, mapOf("themeOverride" to mapOf("accent" to "sky"))) as Decision.Apply).next
        assertEquals("an accent alone keeps the phone's colours", WidgetTheme.DEVICE, accentOnly.theme)
    }

    @Test @Config(qualifiers = "notnight") fun paletteDrawsTheResolvedThemeAndOpacity() {
        store.putConfig(clock, WidgetConfig(opacity = 60, themeOverride = ThemeChoice("calm", "rose"), overrideUid = "uid-a"))
        val palette = WidgetPalettes.of(context, store.config(clock))
        val rose = GeuttunTokens.themes.getValue("calm").accents.getValue("rose")
        assertEquals(rose.accent, palette.accent.getColor(context).toArgb())
        assertEquals(rose.text, palette.textPair.first)
        assertEquals("fixed theme: same by night", rose.text, palette.textPair.second)
        val background = palette.background.getColor(context).toArgb()
        assertEquals(0.6f, AndroidColor.alpha(background) / 255f, 0.01f)
        assertEquals(AndroidColor.rgb(AndroidColor.red(rose.surface), AndroidColor.green(rose.surface), AndroidColor.blue(rose.surface)),
            AndroidColor.rgb(AndroidColor.red(background), AndroidColor.green(background), AndroidColor.blue(background)))

        // No layer: paper by day (the device layer's accent applies where paper allows it).
        store.putRemoteMirror("uid-a", store.session(), DeviceSettings(1, ThemeChoice(accent = "ocean")), null)
        val auto = WidgetPalettes.of(context, WidgetConfig())
        assertEquals(GeuttunTokens.themes.getValue("paper").accents.getValue("ocean").accent, auto.accent.getColor(context).toArgb())
        assertEquals(GeuttunTokens.themes.getValue("neon-glass").colors.text, auto.textPair.second)
    }

    @Test fun redrawShowsOnlyTheChosenSections() {
        val view = SummaryView(SummaryCounts(1, 3, 2, 4), emptyList(), emptyList())
        val ready = WidgetState.Ready(view, false, TestGraph.NOW)
        runGlanceAppWidgetUnitTest {
            setAppWidgetSize(WidgetSize.SMALL_SIZE); setContext(context)
            provideComposable { SummaryContent(context, WidgetPalettes.of(context, WidgetConfig()), WidgetSize.SMALL, ready, TestGraph.TODAY, listOf("habit")) }
            onAllNodes(hasTextEqualTo("1/3")).assertCountEquals(0)
            onNode(hasTextEqualTo("2/4")).assertExists()
        }
        val weather = Weather("47108", "서울", listOf(WeatherHour(TestGraph.NOW - 1, 3.4, "clear-day", 10)))
        runGlanceAppWidgetUnitTest {
            setAppWidgetSize(WidgetSize.WIDE_SIZE); setContext(context)
            provideComposable { ClockContent(context, WidgetPalettes.of(context, WidgetConfig()), WidgetSize.WIDE, WidgetState.Ready(weather, false, TestGraph.NOW), TestGraph.NOW, listOf("date")) }
            onAllNodes(hasTextEqualTo("☀ 3°")).assertCountEquals(0)
        }
    }

    // ---- copies, push, account change -----------------------------------------------------------------------------

    @Test fun copyIsSchemaVersion2WithSectionsAndOverrideOnly() {
        val config = WidgetConfig(opacity = 80, items = listOf("weather", "bogus"), themeOverride = ThemeChoice("paper", "plum"), habits = listOf("h1"))
        val copy = WidgetInstance(WidgetKind.CLOCK, 7, 250, 110, config).fields(4)
        assertEquals(2, copy["schemaVersion"])
        assertEquals(listOf("weather"), copy["items"])
        assertEquals(mapOf("theme" to "paper", "accent" to "plum"), copy["themeOverride"])
        assertEquals(emptyList<String>(), WidgetInstance(WidgetKind.MEMO, 8, 250, 110, WidgetConfig()).fields(1)["items"])
        assertTrue(DeviceRegistry.documentFields(1).getValue("capabilities").toString().contains("widget-theme"))
        assertFalse("no habit IDs in the copy", copy.toString().contains("h1"))
    }

    @Test fun settingsPushStartsTheApplyLoopOnly() {
        val scopes = GeuttunMessagingService.handle(context, mapOf("kind" to GeuttunMessagingService.KIND, "scopes" to "settings", "at" to "1"))
        assertTrue("no data scope to read", scopes.isEmpty())
        val work = WorkManager.getInstance(context).getWorkInfosForUniqueWork(WidgetWork.SETTINGS).get()
        assertEquals(1, work.size)
        assertTrue(work.single().state == WorkInfo.State.ENQUEUED || work.single().state == WorkInfo.State.SUCCEEDED)
    }

    @Test fun accountChangeKeepsTheSavedResultForItsAccountAndHidesTheWebOverride() = runTest {
        store.putConfig(clock, WidgetConfig(opacity = 90, themeOverride = ThemeChoice("calm"), items = listOf("date"), overrideUid = "uid-a"))
        store.applyLocally(AppliedChange("r", "uid-a", "android-$clock", clock, 3, store.config(clock).toJson(),
            store.config(clock).copy(opacity = 50).toJson()), store.session())
        assertEquals(50, store.config(clock).opacity)
        TestGraph.uid = "uid-b"
        store.setOwner("uid-b")
        val after = store.config(clock)
        assertEquals("the result may already be applied on the server: kept", 50, after.opacity)
        assertEquals(ThemeChoice(), after.themeOverride)
        assertEquals("sections stay like opacity", listOf("date"), after.items)
        assertEquals("kept for uid-a only", listOf("r"), store.journal("uid-a").map { it.requestId })
        assertTrue(store.journal("uid-b").isEmpty())
        assertNull(store.deviceSettings("uid-a"))
    }

    // ---- review of b25b010 (Codex): setting loss on three paths ---------------------------------------------------

    @Test fun failedCopyUploadKeepsTheRequestPendingThenItIsAConflict() = runTest {
        run()
        val v = backend.widgets.getValue("android-$clock")["version"] as Long
        backend.add("web55", mapOf("opacity" to 55L), widgetId = "android-$clock", baseVersion = v)
        store.putConfig(clock, store.config(clock).copy(opacity = 90)) // saved on the phone, not uploaded yet
        TestGraph.syncFails = true

        assertTrue("upload failed: try again later", run().retry)
        assertEquals("pending", backend.status("web55"))
        assertEquals(90, store.config(clock).opacity)
        assertEquals(v, backend.widgets.getValue("android-$clock")["version"])

        TestGraph.syncFails = false
        run()
        assertEquals("the request predates the local edit", "conflict", backend.requests.getValue("web55")["reason"])
        assertEquals(90, store.config(clock).opacity)
        assertEquals(v + 1, backend.widgets.getValue("android-$clock")["version"])
        assertEquals(90, backend.widgets.getValue("android-$clock")["opacity"])
    }

    @Test fun lostReplyThenSignInAgainSettlesBeforeTheForcedUpload() = runTest {
        store.putConfig(clock, store.config(clock).copy(opacity = 70))
        run()
        val v = backend.widgets.getValue("android-$clock")["version"] as Long
        backend.add("web55", mapOf("opacity" to 55L), widgetId = "android-$clock", baseVersion = v)
        backend.loseNextCommitReply = true
        assertTrue(run().retry)
        assertEquals("applied", backend.status("web55"))

        store.setOwner(null)
        store.setOwner("uid-a")
        assertEquals("kept across the sign-out", listOf("web55"), store.journal("uid-a").map { it.requestId })
        assertEquals(55, store.config(clock).opacity)
        // Even an upload before settling leaves the widget with a pending result alone.
        WidgetGraph.syncWidgets(context)
        assertEquals(v + 1, backend.widgets.getValue("android-$clock")["version"])
        // AccountWorker order: settle saved results, then the forced upload.
        run()
        WidgetGraph.syncWidgets(context)
        assertTrue(store.journal("uid-a").isEmpty())
        assertEquals(55, store.config(clock).opacity)
        assertEquals("web appliedVersion matches what is shown", v + 1, backend.widgets.getValue("android-$clock")["version"])
        assertEquals(55, backend.widgets.getValue("android-$clock")["opacity"])
        assertEquals(v + 1, backend.requests.getValue("web55")["appliedVersion"])
    }

    @Test fun conflictKeepsAnEditMadeWhileTheResultWasBeingSent() = runTest {
        store.putConfig(clock, store.config(clock).copy(opacity = 70))
        run()
        val v = backend.widgets.getValue("android-$clock")["version"] as Long
        backend.add("web55", mapOf("opacity" to 55L, "items" to listOf("date")), widgetId = "android-$clock", baseVersion = v)
        backend.beforeCommit = {
            store.putConfig(clock, store.config(clock).copy(opacity = 90)) // the user saves 90 meanwhile
            backend.widgets.getValue("android-$clock")["version"] = v + 1 // and the target moved
        }
        run()
        assertEquals("conflict", backend.requests.getValue("web55")["reason"])
        assertEquals("the newer local edit stays", 90, store.config(clock).opacity)
        assertEquals("what the request changed and nobody touched goes back", listOf("date", "weather", "forecast"),
            store.config(clock).sections(WidgetKind.CLOCK))
    }

    @Test fun conflictAfterReconnectKeepsAnEditMadeOffline() = runTest {
        store.putConfig(clock, store.config(clock).copy(opacity = 70))
        run()
        val v = backend.widgets.getValue("android-$clock")["version"] as Long
        backend.add("web55", mapOf("opacity" to 55L), widgetId = "android-$clock", baseVersion = v)
        backend.beforeCommit = { throw java.io.IOException("offline") }
        assertTrue(run().retry)
        backend.beforeCommit = null
        store.putConfig(clock, store.config(clock).copy(opacity = 90)) // saved offline
        backend.widgets.getValue("android-$clock")["version"] = v + 1 // another upload won meanwhile
        run()
        assertEquals("conflict", backend.requests.getValue("web55")["reason"])
        assertEquals(90, store.config(clock).opacity)
    }

    // ---- re-review of ce4676d (Codex): device theme results ---------------------------------------------------------

    @Test fun deviceResultLostThenSignInAgainAppliesTheNextRequestAtTheServerVersion() = runTest {
        backend.add("d0", mapOf("theme" to "calm"), baseVersion = 0, requestedAt = TestGraph.NOW - 9_000)
        run()
        backend.add("d1", mapOf("theme" to "paper", "accent" to "ocean"), baseVersion = 1, requestedAt = TestGraph.NOW - 8_000)
        backend.loseNextCommitReply = true
        assertTrue(run().retry)
        assertEquals("applied", backend.status("d1"))
        assertEquals(2L, backend.settingsVersion)

        store.setOwner(null)
        store.setOwner("uid-a")
        assertNull("the sign-out emptied the device mirror", store.deviceSettings("uid-a"))
        // The web saw v2 and asks for plum.
        backend.add("d2", mapOf("accent" to "plum"), baseVersion = 2, requestedAt = TestGraph.NOW - 1_000)
        val report = run()

        assertEquals("d1 settled, then d2 applied in the same run", listOf("d2"), report.applied)
        assertEquals("applied", backend.status("d2"))
        assertEquals(3L, backend.requests.getValue("d2")["appliedVersion"])
        assertEquals(3L, backend.settingsVersion)
        assertEquals(ThemeChoice("paper", "plum"), backend.deviceChoice)
        assertEquals(DeviceSettings(3, ThemeChoice("paper", "plum")), store.deviceSettings("uid-a"))
        assertTrue(store.journal("uid-a").isEmpty())
    }

    @Test fun lateConflictOfAnEarlierSessionLeavesTheResultToTheNewSession() = runTest {
        backend.add("d0", mapOf("theme" to "calm"), baseVersion = 0, requestedAt = TestGraph.NOW - 9_000)
        run()
        backend.add("d1", mapOf("theme" to "paper", "accent" to "ocean"), baseVersion = 1, requestedAt = TestGraph.NOW - 8_000)
        backend.beforeCommit = {
            // The server moved to v2 minimal while the result was on its way, and the same account signed in again.
            backend.settingsVersion = 2
            backend.deviceChoice = ThemeChoice("minimal")
            store.setOwner(null)
            store.setOwner("uid-a")
        }
        run()
        backend.beforeCommit = null
        assertEquals("conflict", backend.requests.getValue("d1")["reason"])
        assertEquals("the earlier session left its saved result", listOf("d1"), store.journal("uid-a").map { it.requestId })
        assertTrue("no stale paper/ocean in the new session", store.deviceSettings("uid-a")?.choice != ThemeChoice("paper", "ocean"))

        run() // the new session settles it from the server's latest state
        assertTrue(store.journal("uid-a").isEmpty())
        assertEquals(DeviceSettings(2, ThemeChoice("minimal")), store.deviceSettings("uid-a"))
    }

    @Test fun undoChangeTouchesOnlyFieldsStillHoldingTheRequestValue() {
        val previous = org.json.JSONObject().put("opacity", 70).put("theme", "device")
        val next = org.json.JSONObject().put("opacity", 55).put("theme", "geuttun").put("items", org.json.JSONArray(listOf("date")))
        val current = org.json.JSONObject().put("opacity", 90).put("theme", "geuttun").put("items", org.json.JSONArray(listOf("date")))
        val undone = WidgetStore.undoChange(current, previous, next)
        assertEquals(90, undone.getInt("opacity"))
        assertEquals("device", undone.getString("theme"))
        assertFalse(undone.has("items"))
    }

    @Test fun signingInAgainToTheSameAccountKeepsItsWebOverride() = runTest {
        run()
        val v = backend.widgets.getValue("android-$clock")["version"] as Long
        backend.add("r", mapOf("themeOverride" to mapOf("theme" to "calm", "accent" to "sky")), widgetId = "android-$clock", baseVersion = v)
        run()
        assertEquals(ThemeChoice("calm", "sky"), store.config(clock).themeOverride)

        store.setOwner(null)
        assertEquals("signed out: not shown", ThemeChoice(), store.config(clock).themeOverride)
        store.setOwner("uid-a")
        assertEquals("same account again: still its override", ThemeChoice("calm", "sky"), store.config(clock).themeOverride)
        run()
        assertEquals("the copy keeps the override (no upload without it)", mapOf("theme" to "calm", "accent" to "sky"),
            backend.widgets.getValue("android-$clock")["themeOverride"])
        assertEquals(v + 1, backend.widgets.getValue("android-$clock")["version"])

        TestGraph.uid = "uid-b"
        store.setOwner("uid-b")
        assertEquals("another account never sees it", ThemeChoice(), store.config(clock).themeOverride)
    }
}
