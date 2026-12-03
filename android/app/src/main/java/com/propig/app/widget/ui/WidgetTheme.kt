package com.propig.app.widget.ui

import android.content.Context
import android.content.res.Configuration
import android.os.Build
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.unit.DpSize
import androidx.compose.ui.unit.dp
import androidx.glance.color.ColorProvider
import androidx.glance.unit.ColorProvider
import com.propig.app.R
import com.propig.app.widget.ResolvedTheme
import com.propig.app.widget.ThemeRules
import com.propig.app.widget.WidgetConfig
import com.propig.app.widget.WidgetStore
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
    /** 오류·위험 (그뚠 공통 규칙의 statusError): 실패, 삭제, 목록에서 빼기에만 쓴다. */
    val danger: ColorProvider,
    /** 확인 필요 (statusAttention, 주황): 오프라인·오래된 값처럼 다시 하면 되는 상태. docs/geuttun-design-rules.md */
    val warning: ColorProvider,
    /** 반영 중 (statusPending, 파랑): 휴대폰에서 바꾼 값이 아직 서버에 저장되지 않음(저장 대기). */
    val pending: ColorProvider,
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
    /**
     * 휴대폰 배경색 (Android 12+) draws the dynamic palette. Otherwise the 그뚠 theme is chosen in the contract's
     * order: the widget override, the device layer, then the account default ([ThemeRules.resolve]). When no layer
     * picks a theme, Android follows the system: paper by day, neon-glass at night. Accents come only from the
     * manifest's allowed list for the drawn theme ([GeuttunTokens]).
     */
    fun of(context: Context, config: WidgetConfig): WidgetPalette {
        val alpha = config.opacity.coerceIn(WidgetConfig.MIN_OPACITY, 100) / 100f
        if (config.theme == WidgetTheme.DEVICE && Build.VERSION.SDK_INT >= Build.VERSION_CODES.S) return dynamic(context, alpha)
        val store = WidgetStore(context)
        val uid = store.owner()
        return themed(ThemeRules.resolve(config.themeOverride, store.deviceSettings(uid)?.choice, store.accountTheme(uid)), alpha)
    }

    /** Colours of one theme with an allowed accent (null: the theme's own accent). */
    fun colors(theme: String, accent: String?): GeuttunThemeColors {
        val tokens = GeuttunTokens.themes.getValue(theme)
        return accent?.let { tokens.accents[it] } ?: tokens.colors
    }

    fun themed(resolved: ResolvedTheme, alpha: Float): WidgetPalette {
        val day = colors(resolved.theme ?: ThemeRules.DAY_THEME, resolved.dayAccent)
        val night = colors(resolved.theme ?: ThemeRules.NIGHT_THEME, resolved.nightAccent)
        fun pair(pick: (GeuttunThemeColors) -> Int, a: Float = 1f) =
            ColorProvider(day = Color(pick(day)).copy(alpha = a), night = Color(pick(night)).copy(alpha = a))
        return WidgetPalette(
            background = pair({ it.surface }, alpha),
            surface = pair({ it.surfaceRaised }),
            text = pair({ it.text }),
            textSecondary = pair({ it.textSecondary }),
            accent = pair({ it.accent }),
            onAccent = pair({ it.onAccent }),
            accentSoft = pair({ it.accentSoft }),
            border = pair({ it.borderStrong }),
            danger = pair({ it.statusError }),
            warning = pair({ it.statusAttention }),
            pending = pair({ it.statusPending }),
            up = pair({ it.danger }),
            down = pair({ it.info }),
            textPair = day.text to night.text,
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
            danger = pair(R.color.geuttun_paper_status_error, R.color.geuttun_neon_glass_status_error),
            warning = pair(R.color.geuttun_paper_status_attention, R.color.geuttun_neon_glass_status_attention),
            pending = pair(R.color.geuttun_paper_status_pending, R.color.geuttun_neon_glass_status_pending),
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
