package com.propig.app.widget

import com.propig.app.widget.ui.GeuttunTokens
import org.json.JSONObject

/**
 * What 그뚠앱 accepts from the web control tower (stage 4, docs/geuttun-3device-widget-plan.md). The web keeps
 * the same values in src/lib/geuttunChangeRequests.ts (`ANDROID_WIDGET_ITEMS`, `WIDGET_OPACITY_RANGE`).
 */
object AndroidWidgetContract {
    /** Widget request fields Android applies. The launcher owns position and size, so the rest is `unsupported`. */
    val WIDGET_KEYS = setOf("items", "themeOverride", "opacity")
    /** Device request fields Android applies. Presets (presetId, presetGeneration, presetVersion) are Windows only. */
    val DEVICE_KEYS = setOf("theme", "accent")
    val PRESET_KEYS = setOf("presetId", "presetGeneration", "presetVersion")

    /** `items` = the sections a widget shows, from a fixed vocabulary per kind. Other kinds accept only `[]`. */
    private val ITEMS: Map<WidgetKind, List<String>> = mapOf(
        WidgetKind.SUMMARY to listOf("todo", "habit"),
        WidgetKind.CLOCK to listOf("date", "weather", "forecast"),
    )

    fun items(kind: WidgetKind): List<String> = ITEMS[kind].orEmpty()

    const val MIN_OPACITY = WidgetConfig.MIN_OPACITY
    const val MAX_OPACITY = 100
    const val OPACITY_DETAIL = "Android 위젯은 40~100%"

    /** Firestore copies of a widget whose theme this app understands (`themeOverride` filled). */
    const val COPY_SCHEMA = 2
    /** Reported in the device's capabilities so the web sends widget theme requests. */
    const val WIDGET_THEME_CAPABILITY = "widget-theme"

    private val ACCENT = Regex("^[a-z][a-z0-9-]{0,23}$")

    fun isTheme(value: Any?): Boolean = value is String && value in GeuttunTokens.themes
    /** Format and a preset the manifest knows. Whether the theme allows it is [accentAllowed]. */
    fun isAccent(value: Any?): Boolean = value is String && ACCENT.matches(value) && value in GeuttunTokens.accentIds
    fun accentAllowed(theme: String, accent: String): Boolean = GeuttunTokens.themes[theme]?.accents?.containsKey(accent) == true
}

/** One layer of the theme selection (widget override, device, account). A missing value inherits. */
data class ThemeChoice(val theme: String? = null, val accent: String? = null) {
    val isEmpty get() = theme == null && accent == null

    /** Firestore form: only the keys that are set (`themeOverride`, the device document fields). */
    fun toMap(): Map<String, String> = buildMap {
        theme?.let { put("theme", it) }
        accent?.let { put("accent", it) }
    }

    fun toJson(): JSONObject = JSONObject().putOpt("theme", theme).putOpt("accent", accent)

    /** Both set and the theme does not allow the accent: the request is `invalid`. */
    val incompatible get() = theme != null && accent != null && !AndroidWidgetContract.accentAllowed(theme, accent)

    companion object {
        fun fromJson(json: JSONObject?): ThemeChoice = if (json == null) ThemeChoice() else read(
            json.optString("theme").ifEmpty { null }, json.optString("accent").ifEmpty { null },
        )

        /** Reads a stored layer; unknown values inherit (like `readGeuttunThemeChoice`). */
        fun read(theme: Any?, accent: Any?) = ThemeChoice(
            (theme as? String)?.takeIf(AndroidWidgetContract::isTheme),
            (accent as? String)?.takeIf(AndroidWidgetContract::isAccent),
        )
    }
}

/** The theme a widget draws with. [theme] null means no layer chose one: Android follows the system day/night. */
data class ResolvedTheme(val theme: String?, val dayAccent: String?, val nightAccent: String?)

object ThemeRules {
    /** Without a chosen theme, Android draws paper by day and neon-glass at night (the contract's Android rule). */
    const val DAY_THEME = "paper"
    const val NIGHT_THEME = "neon-glass"

    /**
     * Same order as `resolveGeuttunTheme`: widget override → device → account. The first layer with a theme
     * wins; the accent is the first one the drawn theme allows (others fall through), else the theme's own.
     * When no layer picks a theme, the accent is chosen separately for the day and the night theme.
     */
    fun resolve(widget: ThemeChoice?, device: ThemeChoice?, account: ThemeChoice?): ResolvedTheme {
        val layers = listOf(widget, device, account)
        val theme = layers.firstNotNullOfOrNull { it?.theme }
        fun accentFor(drawn: String) = layers.firstNotNullOfOrNull { layer ->
            layer?.accent?.takeIf { AndroidWidgetContract.accentAllowed(drawn, it) }
        }
        return if (theme != null) accentFor(theme).let { ResolvedTheme(theme, it, it) }
        else ResolvedTheme(null, accentFor(DAY_THEME), accentFor(NIGHT_THEME))
    }

    /**
     * Applies a requested change to a stored layer like `applyGeuttunThemeChange`: a missing key keeps the
     * stored value, null removes it, and a null change clears the layer. Returns null when the change is malformed.
     */
    fun applyChange(current: ThemeChoice, change: Any?, nullClears: Boolean = true): ThemeChoice? {
        if (change == null) return if (nullClears) ThemeChoice() else null
        val map = change as? Map<*, *> ?: return null
        if (map.isEmpty() || map.keys.any { it != "theme" && it != "accent" }) return null
        var next = current
        if ("theme" in map) {
            val value = map["theme"]
            if (value != null && !AndroidWidgetContract.isTheme(value)) return null
            next = next.copy(theme = value as String?)
        }
        if ("accent" in map) {
            val value = map["accent"]
            if (value != null && !AndroidWidgetContract.isAccent(value)) return null
            next = next.copy(accent = value as String?)
        }
        return next
    }
}
