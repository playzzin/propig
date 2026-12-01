package com.propig.app.widget

import java.text.SimpleDateFormat
import java.util.Calendar
import java.util.Date
import java.util.Locale

/** Rules shared with the web dashboard. Kept free of Android and Firebase types for unit tests. */
object WidgetLogic {
    private val DATE = Regex("^\\d{4}-\\d{2}-\\d{2}$")

    /** The device-local day, like `Habits.today()` and the web's `getLocalDateKey()`. */
    fun today(now: Long = System.currentTimeMillis()): String =
        SimpleDateFormat("yyyy-MM-dd", Locale.ROOT).format(Date(now))

    /** Milliseconds until the next local midnight (at least one minute). */
    fun millisUntilMidnight(now: Long = System.currentTimeMillis()): Long {
        val next = Calendar.getInstance().apply {
            timeInMillis = now
            add(Calendar.DAY_OF_YEAR, 1)
            set(Calendar.HOUR_OF_DAY, 0); set(Calendar.MINUTE, 0); set(Calendar.SECOND, 5); set(Calendar.MILLISECOND, 0)
        }
        return (next.timeInMillis - now).coerceAtLeast(60_000)
    }

    /** Port of `shouldTodoTaskOccurOn` (src/services/todoListService.ts). */
    fun occursOn(task: TodoTask, dateKey: String): Boolean {
        if (!DATE.matches(dateKey)) return false
        return when (task.mode) {
            "unscheduled" -> false
            "dates" -> dateKey in task.dates
            else -> {
                if (dateKey < task.startDate) return false
                when (task.mode) {
                    "once" -> dateKey == task.startDate
                    "daily" -> true
                    "weekly", "monthly" -> {
                        val (year, month, day) = dateKey.split('-').map(String::toInt)
                        val calendar = Calendar.getInstance().apply { clear(); set(year, month - 1, day) }
                        if (task.mode == "weekly") (calendar.get(Calendar.DAY_OF_WEEK) - 1) in task.weekdays
                        else day in task.monthDays
                    }
                    else -> false
                }
            }
        }
    }

    /**
     * Today's to-dos: scheduled occurrences (unfinished first, then time, then newest), followed by
     * to-dos without a date (unfinished first). Pending widget actions are applied on top.
     */
    fun todoRows(tasks: List<TodoTask>, today: String, pending: List<PendingAction> = emptyList()): List<TodoRow> {
        val adds = pending.filter { it.type == PendingAction.TODO_ADD && it.date == today && tasks.none { task -> task.id == it.target } }
        val all = tasks + adds.map { TodoTask(it.target, it.text, today, "", "once", createdAt = it.createdAt) }
        val toggles = pending.filter { it.type == PendingAction.TODO_TOGGLE }.associateBy { it.target + "|" + it.date }
        fun row(task: TodoTask, key: String): TodoRow {
            val toggle = toggles[task.id + "|" + key]
            val added = adds.any { it.target == task.id }
            return TodoRow(task.id, task.title, task.time, key, toggle?.done ?: (key in task.completed), toggle != null || added)
        }
        val scheduled = all.filter { occursOn(it, today) }.map { row(it, today) }
            .sortedWith(compareBy<TodoRow> { it.done }.thenBy { it.time.ifEmpty { "00:00" } }
                .thenByDescending { row -> all.first { it.id == row.taskId }.createdAt })
        val anytime = all.filter { it.mode == "unscheduled" }.sortedByDescending { it.createdAt }
            .map { row(it, TODO_ANYTIME) }.sortedBy { it.done }
        return scheduled + anytime
    }

    /** Habits shown on a widget: checkable habits in the workspace order, limited to [selected] when given. */
    fun habitRows(day: HabitDay?, today: String, selected: List<String>?, pending: List<PendingAction> = emptyList()): List<HabitRow> {
        if (day == null) return emptyList()
        val sameDay = day.date == today
        val toggles = pending.filter { it.type == PendingAction.HABIT_TOGGLE && it.date == today }.associateBy { it.target }
        val checkable = day.habits.filter { it.checkable }.sortedBy { it.order }
        val chosen = if (selected == null) checkable else checkable.filter { it.id in selected }
        return chosen.map { habit ->
            val toggle = toggles[habit.id]
            HabitRow(habit.id, habit.name, toggle?.done ?: (sameDay && habit.id in day.checked), toggle != null)
        }
    }

    /**
     * Same counts as the web dashboard: scheduled to-dos today plus unfinished to-dos without a date,
     * and every habit with any record today.
     */
    fun summary(tasks: List<TodoTask>?, day: HabitDay?, today: String, pending: List<PendingAction> = emptyList()): SummaryCounts {
        val rows = todoRows(tasks.orEmpty(), today, pending)
        val scheduled = rows.filter { it.dateKey != TODO_ANYTIME }
        val anytimeOpen = rows.count { it.dateKey == TODO_ANYTIME && !it.done }
        val habitTotal = day?.habits?.size ?: 0
        val toggles = pending.filter { it.type == PendingAction.HABIT_TOGGLE && it.date == today }.associateBy { it.target }
        val habitDone = if (day == null || day.date != today) {
            toggles.values.count { it.done }
        } else {
            day.habits.count { habit -> toggles[habit.id]?.done ?: (habit.id in day.done || habit.id in day.checked) }
        }
        return SummaryCounts(scheduled.count { it.done }, scheduled.size + anytimeOpen, habitDone, habitTotal)
    }

    /** Port of `isHabitRecordDone` (PropigDashboard.tsx) for a raw Firestore record map. */
    fun habitRecordDone(record: Map<*, *>?): Boolean {
        if (record == null) return false
        if (record["checked"] == true) return true
        for (key in listOf("value", "distance", "minutes", "rating")) {
            val number = record[key] as? Number
            if (number != null && number.toDouble() > 0) return true
        }
        if ((record["selectedOptionId"] as? String)?.isNotEmpty() == true) return true
        if ((record["selectedOptionIds"] as? List<*>)?.isNotEmpty() == true) return true
        fun positive(value: Any?) = ((value as? Number)?.toDouble() ?: 0.0) > 0
        if ((record["sets"] as? List<*>)?.any { set -> set is Map<*, *> && (positive(set["reps"]) || positive(set["load"])) } == true) return true
        if ((record["todos"] as? List<*>)?.any { todo ->
                todo is Map<*, *> && (todo["done"] == true || (todo["text"] as? String)?.isNotBlank() == true)
            } == true) return true
        return (record["note"] as? String)?.isNotBlank() == true
    }

    /** Memo shown by default: the most recently updated pinned memo, otherwise the most recent memo. */
    fun defaultMemo(notes: List<MemoNote>): MemoNote? =
        notes.filter { it.pinned }.maxByOrNull { it.updatedAt } ?: notes.maxByOrNull { it.updatedAt }

    /** Applies pending appends so a new line shows immediately. */
    fun memoWithPending(note: MemoNote, pending: List<PendingAction>): Pair<MemoNote, Boolean> {
        val appends = pending.filter { it.type == PendingAction.MEMO_APPEND && it.target == note.id }
        if (appends.isEmpty()) return note to false
        return note.copy(content = appends.fold(note.content) { body, action -> appendLine(body, action.text) ?: body }) to true
    }

    /** Appends one line to a memo body, or returns null when it would exceed [MEMO_MAX_LENGTH]. */
    fun appendLine(content: String, line: String): String? {
        val clean = cleanLine(line) ?: return null
        val joined = if (content.isEmpty() || content.endsWith("\n")) content + clean else content + "\n" + clean
        return if (joined.length > MEMO_MAX_LENGTH) null else joined
    }

    /** Trims and flattens quick input text. Returns null for empty or over-long text. */
    fun cleanLine(text: String): String? {
        val flat = text.replace(Regex("[\\r\\n\\t]+"), " ").trim()
        return if (flat.isEmpty() || flat.length > QUICK_TEXT_MAX_LENGTH) null else flat
    }

    /** The forecast hour in effect at [now], or the first hour. */
    fun currentHour(weather: Weather?, now: Long): WeatherHour? =
        weather?.hours?.lastOrNull { it.time <= now } ?: weather?.hours?.firstOrNull()

    /** Lowest and highest temperature over the local day of [now]. */
    fun dayRange(weather: Weather?, now: Long): Pair<Int, Int>? {
        val start = Calendar.getInstance().apply {
            timeInMillis = now; set(Calendar.HOUR_OF_DAY, 0); set(Calendar.MINUTE, 0); set(Calendar.SECOND, 0); set(Calendar.MILLISECOND, 0)
        }.timeInMillis
        val temps = weather?.hours.orEmpty().filter { it.time >= start && it.time < start + 86_400_000 }.mapNotNull { it.temperature }
        if (temps.isEmpty()) return null
        return Math.round(temps.min()).toInt() to Math.round(temps.max()).toInt()
    }

    fun weatherLabel(icon: String?): String = when (icon) {
        "clear-day", "clear-night" -> "맑음"
        "partly-cloudy-day", "partly-cloudy-night" -> "구름 조금"
        "cloudy" -> "흐림"
        "fog" -> "안개"
        "wind" -> "바람"
        "rain" -> "비"
        "sleet" -> "진눈깨비"
        "snow" -> "눈"
        "hail" -> "우박"
        "thunderstorm" -> "뇌우"
        else -> "날씨 정보 없음"
    }

    fun weatherSymbol(icon: String?): String = when (icon) {
        "clear-day" -> "☀"
        "clear-night" -> "☾"
        "partly-cloudy-day", "partly-cloudy-night", "cloudy", "fog", "wind" -> "☁"
        "rain", "sleet", "thunderstorm" -> "☂"
        "snow", "hail" -> "❄"
        else -> "·"
    }
}
