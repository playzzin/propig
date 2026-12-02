package com.propig.app.widget

import org.json.JSONObject
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner

@RunWith(RobolectricTestRunner::class)
class WidgetLogicTest {
    private val today = TestGraph.TODAY // Wednesday, 2nd

    private fun task(id: String, mode: String, start: String = today, time: String = "", completed: Set<String> = emptySet(),
                     weekdays: List<Int> = emptyList(), monthDays: List<Int> = emptyList(), createdAt: Long = 0) =
        TodoTask(id, id, start, time, mode, weekdays, monthDays, emptyList(), completed, createdAt)

    @Test fun recurrenceMatchesTheWeb() {
        assertTrue(WidgetLogic.occursOn(task("a", "once"), today))
        assertFalse(WidgetLogic.occursOn(task("a", "once", start = "2026-12-01"), today))
        assertTrue(WidgetLogic.occursOn(task("d", "daily", start = "2026-11-01"), today))
        assertFalse(WidgetLogic.occursOn(task("d", "daily", start = "2026-12-03"), today))
        assertTrue(WidgetLogic.occursOn(task("w", "weekly", start = "2026-11-01", weekdays = listOf(3)), today))
        assertFalse(WidgetLogic.occursOn(task("w", "weekly", start = "2026-11-01", weekdays = listOf(4)), today))
        assertTrue(WidgetLogic.occursOn(task("m", "monthly", start = "2026-01-01", monthDays = listOf(2)), today))
        assertFalse(WidgetLogic.occursOn(task("u", "unscheduled", start = ""), today))
    }

    @Test fun todayListPutsOpenItemsFirstThenAnytime() {
        val rows = WidgetLogic.todoRows(listOf(
            task("late", "once", time = "18:00"),
            task("done", "once", time = "07:00", completed = setOf(today)),
            task("early", "once", time = "08:00"),
            task("any", "unscheduled", start = ""),
        ), today)
        assertEquals(listOf("early", "late", "done", "any"), rows.map { it.taskId })
        assertEquals(TODO_ANYTIME, rows.last().dateKey)
    }

    @Test fun pendingActionsShowImmediately() {
        val pending = listOf(
            PendingAction("1", "u", PendingAction.TODO_TOGGLE, "early", today, done = true),
            PendingAction("2", "u", PendingAction.TODO_ADD, "new", today, text = "새 할 일"),
        )
        val rows = WidgetLogic.todoRows(listOf(task("early", "once")), today, pending)
        assertTrue(rows.first { it.taskId == "early" }.done)
        assertTrue(rows.first { it.taskId == "early" }.pending)
        assertEquals("새 할 일", rows.first { it.taskId == "new" }.title)
    }

    @Test fun summaryCountsMatchTheDashboard() {
        val tasks = listOf(task("a", "once", completed = setOf(today)), task("b", "once"),
            task("any", "unscheduled", start = ""), task("anyDone", "unscheduled", start = "", completed = setOf(TODO_ANYTIME)))
        val day = HabitDay(today, listOf(HabitDef("h1", "물", 0, "check"), HabitDef("h2", "달리기", 1, "distance")), setOf("h2"), emptySet())
        // scheduled 2 (1 done) + 1 open anytime; habits: every habit counts, any record type is done.
        assertEquals(SummaryCounts(1, 3, 1, 2), WidgetLogic.summary(tasks, day, today))
        val checked = listOf(PendingAction("1", "u", PendingAction.HABIT_TOGGLE, "h1", today, done = true))
        assertEquals(2, WidgetLogic.summary(tasks, day, today, checked).habitDone)
    }

    @Test fun habitsFromAnotherDayStartUnchecked() {
        val day = HabitDay("2026-12-01", listOf(HabitDef("h1", "물", 0, "check")), setOf("h1"), setOf("h1"))
        assertFalse(WidgetLogic.habitRows(day, today, null).single().checked)
    }

    @Test fun habitSelectionAndCheckOnly() {
        val day = HabitDay(today, listOf(HabitDef("b", "B", 2, "check"), HabitDef("a", "A", 1, "check"), HabitDef("n", "N", 0, "number")), emptySet(), setOf("a"))
        assertEquals(listOf("a", "b"), WidgetLogic.habitRows(day, today, null).map { it.id })
        assertEquals(listOf("b"), WidgetLogic.habitRows(day, today, listOf("b")).map { it.id })
        assertTrue(WidgetLogic.habitRows(day, today, null).first().checked)
    }

    @Test fun habitRecordDoneMatchesWeb() {
        assertTrue(WidgetLogic.habitRecordDone(mapOf("checked" to true)))
        assertTrue(WidgetLogic.habitRecordDone(mapOf("distance" to 1.5)))
        assertTrue(WidgetLogic.habitRecordDone(mapOf("sets" to listOf(mapOf("reps" to 0, "load" to 10)))))
        assertTrue(WidgetLogic.habitRecordDone(mapOf("todos" to listOf(mapOf("done" to false, "text" to "x")))))
        assertFalse(WidgetLogic.habitRecordDone(mapOf("checked" to false, "value" to 0, "note" to " ")))
        assertFalse(WidgetLogic.habitRecordDone(null))
    }

    @Test fun memoLinesAreAppendedWithinTheLimit() {
        assertEquals("a\nb", WidgetLogic.appendLine("a", "b"))
        assertEquals("a\nb", WidgetLogic.appendLine("a\n", " b "))
        assertEquals("b", WidgetLogic.appendLine("", "b"))
        assertNull(WidgetLogic.appendLine("x".repeat(MEMO_MAX_LENGTH), "b"))
        assertNull(WidgetLogic.cleanLine("   "))
        assertEquals("a b", WidgetLogic.cleanLine("a\nb"))
        assertNull(WidgetLogic.cleanLine("x".repeat(QUICK_TEXT_MAX_LENGTH + 1)))
    }

    @Test fun defaultMemoPrefersPinned() {
        val notes = listOf(MemoNote("a", "a", false, false, 9), MemoNote("b", "b", true, false, 1), MemoNote("c", "c", true, false, 5))
        assertEquals("c", WidgetLogic.defaultMemo(notes)?.id)
    }

    @Test fun pushScopesFollowTheContract() {
        assertEquals(setOf("todo", "habit"), RefreshScopes.parse("habit,summary"))
        assertEquals(setOf("todo", "habit"), RefreshScopes.parse("todo,summary"))
        assertEquals(setOf("memo"), RefreshScopes.parse("memo"))
        assertEquals(setOf("market"), RefreshScopes.parse("market"))
        assertEquals(setOf(WidgetKind.MARKET), WidgetKind.affectedBy(setOf("market")))
        assertEquals(setOf("weather"), RefreshScopes.parse(" weather , bogus"))
        assertEquals(emptySet<String>(), RefreshScopes.parse(null))
        assertEquals(setOf(WidgetKind.TODO, WidgetKind.SUMMARY), WidgetKind.affectedBy(setOf("todo")))
    }

    @Test fun brightSkyParsingKeepsTheStationForecast() {
        val payload = JSONObject("""{"sources":[{"id":1,"wmo_station_id":"47108","observation_type":"forecast"},
            {"id":2,"wmo_station_id":"47108","observation_type":"historical"}],
            "weather":[{"source_id":1,"timestamp":"2026-12-02T09:00:00+09:00","temperature":3.4,"icon":"clear-day","precipitation_probability":10},
            {"source_id":2,"timestamp":"2026-12-02T10:00:00+09:00","temperature":99,"icon":"rain"},
            {"source_id":1,"timestamp":"2026-12-02T12:00:00+09:00","temperature":6.6,"icon":"cloudy","precipitation_probability":null,"precipitation_probability_6h":40}]}""")
        val weather = BrightSky.parse(payload, "47108", TestGraph.NOW)
        assertEquals("서울", weather.city)
        assertEquals(2, weather.hours.size)
        assertEquals(40, weather.hours[1].rain)
        assertTrue(BrightSky.url("47108", TestGraph.NOW).startsWith("https://api.brightsky.dev/weather?wmo_station_id=47108"))
    }

    @Test fun widgetCopyHasOnlyAllowedFields() {
        val fields = WidgetInstance(WidgetKind.MEMO, 12, 250, 110, WidgetConfig(memoId = "secret-note", habits = listOf("h1")))
            .fields(1)
        assertEquals(setOf("schemaVersion", "kind", "monitor", "x", "y", "width", "height", "layer", "locked", "opacity",
            "scale", "items", "themeOverride", "version", "updatedAt"), fields.keys)
        // Stage 4: items are the shown sections (none for a memo widget); size and local colours are not reported.
        assertEquals(emptyList<String>(), fields["items"])
        assertEquals(2, fields["schemaVersion"])
        assertFalse(fields.values.any { it.toString().contains("secret-note") || it.toString().contains("h1") })
        assertEquals("android-12", WidgetInstance(WidgetKind.MEMO, 12, 1, 1, WidgetConfig()).documentId)
    }

    @Test fun deviceReportUsesTheNativeVersion() {
        val fields = DeviceRegistry.documentFields(3)
        assertTrue((fields["appVersion"] as String).matches(Regex("^[0-9A-Za-z][0-9A-Za-z.+-]{0,31}$")))
        assertFalse(fields["appVersion"] == "web")
        assertEquals(3, fields["widgetCount"])
        assertEquals(setOf("platform", "token", "appVersion", "updatedAt"), PushRegistration.fields("t".repeat(40)).keys)
    }
}
