package com.propig.app.widget

import org.json.JSONArray
import org.json.JSONObject

/** Completion key the web uses for to-dos without a date (`TODO_ANYTIME_COMPLETION_KEY`). */
const val TODO_ANYTIME = "__anytime__"

/** Memo body limit shared with the web (`MAX_MEMO_LENGTH` in src/utils/smartMemo.ts). */
const val MEMO_MAX_LENGTH = 4000

/** One line typed in the quick input window. */
const val QUICK_TEXT_MAX_LENGTH = 200

/** A `users/{uid}/todoListTasks/{id}` document, reduced to what the widget needs. */
data class TodoTask(
    val id: String,
    val title: String,
    val startDate: String,
    val time: String,
    val mode: String,
    val weekdays: List<Int> = emptyList(),
    val monthDays: List<Int> = emptyList(),
    val dates: List<String> = emptyList(),
    val completed: Set<String> = emptySet(),
    val createdAt: Long = 0,
) {
    fun toJson(): JSONObject = JSONObject()
        .put("id", id).put("title", title).put("startDate", startDate).put("time", time).put("mode", mode)
        .put("weekdays", JSONArray(weekdays)).put("monthDays", JSONArray(monthDays)).put("dates", JSONArray(dates))
        .put("completed", JSONArray(completed.toList())).put("createdAt", createdAt)

    companion object {
        fun fromJson(json: JSONObject) = TodoTask(
            id = json.getString("id"), title = json.optString("title"), startDate = json.optString("startDate"),
            time = json.optString("time"), mode = json.optString("mode", "once"),
            weekdays = json.optJSONArray("weekdays").ints(), monthDays = json.optJSONArray("monthDays").ints(),
            dates = json.optJSONArray("dates").strings(), completed = json.optJSONArray("completed").strings().toSet(),
            createdAt = json.optLong("createdAt"),
        )
    }
}

/** A row in the 오늘 할 일 widget. [dateKey] is today or [TODO_ANYTIME]. */
data class TodoRow(val taskId: String, val title: String, val time: String, val dateKey: String, val done: Boolean, val pending: Boolean = false)

/** A habit definition from `habitTracker/workspace.habits`. Only `check` habits can be ticked on the widget. */
data class HabitDef(val id: String, val name: String, val order: Int, val mode: String) {
    val checkable get() = mode == "check"
    fun toJson(): JSONObject = JSONObject().put("id", id).put("name", name).put("order", order).put("mode", mode)

    companion object {
        fun fromJson(json: JSONObject) = HabitDef(json.getString("id"), json.optString("name"), json.optInt("order"), json.optString("mode"))
    }
}

/** The habit workspace for one day: definitions plus which habits have a record ([done]) or a check ([checked]). */
data class HabitDay(val date: String, val habits: List<HabitDef>, val done: Set<String>, val checked: Set<String>) {
    fun toJson(): JSONObject = JSONObject().put("date", date)
        .put("habits", JSONArray(habits.map { it.toJson() }))
        .put("done", JSONArray(done.toList())).put("checked", JSONArray(checked.toList()))

    companion object {
        fun fromJson(json: JSONObject) = HabitDay(
            json.optString("date"), json.optJSONArray("habits").objects().map(HabitDef::fromJson),
            json.optJSONArray("done").strings().toSet(), json.optJSONArray("checked").strings().toSet(),
        )
    }
}

data class HabitRow(val id: String, val name: String, val checked: Boolean, val pending: Boolean = false)

/** A `users/{uid}/stickyNotes/{id}` memo. The body stays on this device and is never reported anywhere. */
data class MemoNote(val id: String, val content: String, val pinned: Boolean, val checklist: Boolean, val updatedAt: Long) {
    val title: String get() = content.lineSequence().firstOrNull { it.isNotBlank() }?.trim().orEmpty()
    val lines: List<String> get() = content.lines().filter { it.isNotBlank() }

    fun toJson(): JSONObject = JSONObject().put("id", id).put("content", content).put("pinned", pinned)
        .put("checklist", checklist).put("updatedAt", updatedAt)

    companion object {
        fun fromJson(json: JSONObject) = MemoNote(
            json.getString("id"), json.optString("content"), json.optBoolean("pinned"),
            json.optBoolean("checklist"), json.optLong("updatedAt"),
        )
    }
}

/** One forecast hour from Bright Sky (`icon` uses its names, e.g. `partly-cloudy-day`). */
data class WeatherHour(val time: Long, val temperature: Double?, val icon: String?, val rain: Int?) {
    fun toJson(): JSONObject = JSONObject().put("time", time).putOpt("temperature", temperature).putOpt("icon", icon).putOpt("rain", rain)

    companion object {
        fun fromJson(json: JSONObject) = WeatherHour(
            json.getLong("time"), if (json.has("temperature")) json.getDouble("temperature") else null,
            json.optString("icon").ifEmpty { null }, if (json.has("rain")) json.getInt("rain") else null,
        )
    }
}

data class Weather(val station: String, val city: String, val hours: List<WeatherHour>) {
    fun toJson(): JSONObject = JSONObject().put("station", station).put("city", city).put("hours", JSONArray(hours.map { it.toJson() }))

    companion object {
        fun fromJson(json: JSONObject) = Weather(
            json.getString("station"), json.optString("city"), json.optJSONArray("hours").objects().map(WeatherHour::fromJson),
        )
    }
}

/** Today counts shown by 오늘 요약; the same rules as the web dashboard's `publishMobileWidget`. */
data class SummaryCounts(val todoDone: Int, val todoTotal: Int, val habitDone: Int, val habitTotal: Int) {
    fun toJson(): JSONObject = JSONObject().put("todoDone", todoDone).put("todoTotal", todoTotal)
        .put("habitDone", habitDone).put("habitTotal", habitTotal)

    companion object {
        fun fromJson(json: JSONObject) = SummaryCounts(
            json.optInt("todoDone"), json.optInt("todoTotal"), json.optInt("habitDone"), json.optInt("habitTotal"),
        )
    }
}

internal fun JSONArray?.strings(): List<String> =
    if (this == null) emptyList() else (0 until length()).mapNotNull { optString(it, null) }

internal fun JSONArray?.ints(): List<Int> =
    if (this == null) emptyList() else (0 until length()).map { optInt(it) }

internal fun JSONArray?.objects(): List<JSONObject> =
    if (this == null) emptyList() else (0 until length()).mapNotNull { optJSONObject(it) }
