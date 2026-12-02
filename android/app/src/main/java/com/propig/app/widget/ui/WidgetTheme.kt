package com.propig.app.widget.ui

import android.content.Context
import android.content.res.Configuration
import android.os.Build
import androidx.annotation.ColorRes
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.unit.DpSize
import androidx.compose.ui.unit.dp
import androidx.glance.color.ColorProvider
import androidx.glance.unit.ColorProvider
import com.propig.app.R
import com.propig.app.widget.WidgetConfig
import com.propig.app.widget.WidgetTheme

/**
 * Colours for one widget. Every pair has a day and a night value: 그뚠 테마 uses the generated design tokens
 * (paper by day, neon-glass by night, the same pairing as `geuttun_color_*`), 휴대폰 배경색 uses the
 * Android 12+ dynamic palette. Text pairs pass WCAG AA in both (checked by `npm run verify:tokens` for the
 * tokens; the dynamic pairs are tone 10/90 and 30/90 combinations).
 */
data class WidgetPalette(
    val background: ColorProvider,
    val surface: ColorProvider,
    val text: ColorProvider,
    val textSecondary: ColorProvider,
    val accent: ColorProvider,
    val onAccent: ColorProvider,
    val accentSoft: ColorProvider,
    val border: ColorProvider,
    val danger: ColorProvider,
    val warning: ColorProvider,
    /**
     * 관심 종목 rise and fall: the Korean convention, red (danger) up and blue (info) down. Both are AA text pairs
     * on the surface in `npm run verify:tokens`, and the widget always adds ▲/▼ so colour is never the only cue.
     */
    val up: ColorProvider,
    val down: ColorProvider,
    /** Raw day/night pairs for RemoteViews that Glance does not draw (the clock). */
    val textPair: Pair<Int, Int>,
)

object WidgetPalettes {
    fun of(context: Context, config: WidgetConfig): WidgetPalette {
        val alpha = config.opacity.coerceIn(WidgetConfig.MIN_OPACITY, 100) / 100f
        return if (config.theme == WidgetTheme.DEVICE && Build.VERSION.SDK_INT >= Build.VERSION_CODES.S) dynamic(context, alpha)
        else tokens(context, alpha)
    }

    private fun tokens(context: Context, alpha: Float): WidgetPalette {
        fun pair(@ColorRes day: Int, @ColorRes night: Int, a: Float = 1f) =
            ColorProvider(day = Color(context.getColor(day)).copy(alpha = a), night = Color(context.getColor(night)).copy(alpha = a))
        return WidgetPalette(
            background = pair(R.color.geuttun_paper_surface, R.color.geuttun_neon_glass_surface, alpha),
            surface = pair(R.color.geuttun_paper_surface_raised, R.color.geuttun_neon_glass_surface_raised),
            text = pair(R.color.geuttun_paper_text, R.color.geuttun_neon_glass_text),
            textSecondary = pair(R.color.geuttun_paper_text_secondary, R.color.geuttun_neon_glass_text_secondary),
            accent = pair(R.color.geuttun_paper_accent, R.color.geuttun_neon_glass_accent),
            onAccent = pair(R.color.geuttun_paper_on_accent, R.color.geuttun_neon_glass_on_accent),
            accentSoft = pair(R.color.geuttun_paper_accent_soft, R.color.geuttun_neon_glass_accent_soft),
            border = pair(R.color.geuttun_paper_border_strong, R.color.geuttun_neon_glass_border_strong),
            danger = pair(R.color.geuttun_paper_danger, R.color.geuttun_neon_glass_danger),
            warning = pair(R.color.geuttun_paper_warning, R.color.geuttun_neon_glass_warning),
            up = pair(R.color.geuttun_paper_danger, R.color.geuttun_neon_glass_danger),
            down = pair(R.color.geuttun_paper_info, R.color.geuttun_neon_glass_info),
            textPair = context.getColor(R.color.geuttun_paper_text) to context.getColor(R.color.geuttun_neon_glass_text),
        )
    }

    private fun dynamic(context: Context, alpha: Float): WidgetPalette {
        fun pair(day: Int, night: Int, a: Float = 1f) =
            ColorProvider(day = Color(context.getColor(day)).copy(alpha = a), night = Color(context.getColor(night)).copy(alpha = a))
        return WidgetPalette(
            background = pair(android.R.color.system_neutral1_50, android.R.color.system_neutral1_900, alpha),
            surface = pair(android.R.color.system_neutral2_100, android.R.color.system_neutral2_800),
            text = pair(android.R.color.system_neutral1_900, android.R.color.system_neutral1_50),
            textSecondary = pair(android.R.color.system_neutral2_700, android.R.color.system_neutral2_200),
            accent = pair(android.R.color.system_accent1_600, android.R.color.system_accent1_200),
            onAccent = pair(android.R.color.system_accent1_0, android.R.color.system_accent1_800),
            accentSoft = pair(android.R.color.system_accent1_100, android.R.color.system_accent1_700),
            border = pair(android.R.color.system_neutral2_500, android.R.color.system_neutral2_400),
            danger = pair(R.color.geuttun_paper_danger, R.color.geuttun_neon_glass_danger),
            warning = pair(R.color.geuttun_paper_warning, R.color.geuttun_neon_glass_warning),
            up = pair(R.color.geuttun_paper_danger, R.color.geuttun_neon_glass_danger),
            down = pair(R.color.geuttun_paper_info, R.color.geuttun_neon_glass_info),
            textPair = context.getColor(android.R.color.system_neutral1_900) to context.getColor(android.R.color.system_neutral1_50),
        )
    }

    fun isNight(context: Context) =
        (context.resources.configuration.uiMode and Configuration.UI_MODE_NIGHT_MASK) == Configuration.UI_MODE_NIGHT_YES

    /** Plain colour for places that need a fixed value. */
    fun solid(color: Int) = ColorProvider(Color(color))
}

/** The four layouts. Launchers report the size; Glance picks the largest of [SIZES] that fits. */
enum class WidgetSize { SMALL, SQUARE, WIDE, LARGE;

    val listLimit: Int
        get() = when (this) {
            SMALL -> 0
            SQUARE -> 3
            WIDE -> 5
            LARGE -> 30
        }

    val hasActions get() = this == WIDE || this == LARGE

    companion object {
        /** 2×1, 2×2, 4×2 and 4×4 cells. */
        val SMALL_SIZE = DpSize(110.dp, 48.dp)
        val SQUARE_SIZE = DpSize(110.dp, 110.dp)
        val WIDE_SIZE = DpSize(250.dp, 110.dp)
        val LARGE_SIZE = DpSize(250.dp, 250.dp)
        val SIZES = setOf(SMALL_SIZE, SQUARE_SIZE, WIDE_SIZE, LARGE_SIZE)

        fun of(size: DpSize): WidgetSize = when {
            size.height < 100.dp -> SMALL
            size.width < 220.dp -> SQUARE
            size.height < 220.dp -> WIDE
            else -> LARGE
        }
    }
}
