package com.propig.app.widget

/**
 * The 그뚠앱 home screen widgets. [id] is the widget kind reported to `users/{uid}/devices/{deviceId}/widgets`
 * and matches the 그뚠뎃 IDs where both exist (`todo`, `memo`, `clock`).
 * [scope] is the refresh scope used by the `geuttun-widget-refresh` push message.
 *
 * 오늘 습관 (`habit`) is retired: placed copies keep their provider and show a notice ([RetiredWidgets]), are not a
 * kind here, and are not reported. The `habit` data scope stays for 오늘 요약.
 */
enum class WidgetKind(val id: String, val scope: String, val title: String) {
    TODO("todo", "todo", "오늘 할 일"),
    MEMO("memo", "memo", "고정 메모"),
    SUMMARY("summary", "summary", "오늘 요약"),
    CLOCK("clock", "weather", "시계·날씨·달력"),
    MARKET("market", "market", "관심 종목");

    /** Data scopes this widget reads. The summary is computed from the to-do and habit data. */
    val dataScopes: Set<String>
        get() = if (this == SUMMARY) setOf("todo", "habit") else setOf(scope)

    companion object {
        fun byId(id: String?): WidgetKind? = entries.firstOrNull { it.id == id }

        /** Widgets that must be redrawn after the given data scopes change. */
        fun affectedBy(scopes: Set<String>): Set<WidgetKind> =
            entries.filter { kind -> kind.scope in scopes || kind.dataScopes.any(scopes::contains) }.toSet()
    }
}

/**
 * Scopes a refresh push may name. `market` re-reads only the account's watch list (`propigStore/marketView`);
 * quotes come from the app's dashboard, never from the widget (see docs/geuttun-android-widgets.md).
 */
object RefreshScopes {
    val KNOWN = setOf("todo", "habit", "memo", "summary", "weather", "market")
    val ALL_DATA = setOf("todo", "habit", "memo", "weather", "market")

    /** `settings`: apply this device's open change requests (not a data scope). */
    const val SETTINGS = "settings"

    fun settings(raw: String?): Boolean = raw?.split(',')?.any { it.trim() == SETTINGS } == true

    /** Parses `todo,habit` into the data scopes to read. Unknown names are dropped; an empty result means nothing. */
    fun parse(raw: String?): Set<String> {
        if (raw.isNullOrBlank()) return emptySet()
        val names = raw.split(',').map { it.trim() }.filter { it in KNOWN }.toSet()
        val data = names.filter { it in ALL_DATA }.toMutableSet()
        if ("summary" in names) data += setOf("todo", "habit")
        return data
    }
}
