// 그뚠 디자인 토큰에서 생성됨. 직접 고치지 말고 design/tokens/geuttun.tokens.json을 고친 뒤 npm run build:tokens를 실행한다.
package com.propig.app.widget.ui

/** Colours a widget draws for one 그뚠 theme (ARGB). */
data class GeuttunThemeColors(
    val surface: Int,
    val surfaceRaised: Int,
    val text: Int,
    val textSecondary: Int,
    val accent: Int,
    val onAccent: Int,
    val accentSoft: Int,
    val borderStrong: Int,
    val danger: Int,
    val warning: Int,
    val info: Int,
)

/** One theme: its colours, and each allowed accent preset already mixed into them. */
data class GeuttunThemeTokens(val id: String, val dark: Boolean, val colors: GeuttunThemeColors, val accents: Map<String, GeuttunThemeColors>)

object GeuttunTokens {
    const val DEFAULT_THEME = "neon-glass"

    val themes: Map<String, GeuttunThemeTokens> = mapOf(
        "neon-glass" to GeuttunThemeTokens("neon-glass", true, GeuttunThemeColors(surface = 0xFF112326.toInt(), surfaceRaised = 0xFF1B3436.toInt(), text = 0xFFF2F7F4.toInt(), textSecondary = 0xFFACC4BC.toInt(), accent = 0xFF79F0B2.toInt(), onAccent = 0xFF092219.toInt(), accentSoft = 0xFF224B40.toInt(), borderStrong = 0xFF63877D.toInt(), danger = 0xFFFF8F8F.toInt(), warning = 0xFFF7C76D.toInt(), info = 0xFF7CC4FF.toInt()), mapOf(
            "mint" to GeuttunThemeColors(surface = 0xFF112326.toInt(), surfaceRaised = 0xFF1B3436.toInt(), text = 0xFFF2F7F4.toInt(), textSecondary = 0xFFACC4BC.toInt(), accent = 0xFF79F0B2.toInt(), onAccent = 0xFF092219.toInt(), accentSoft = 0xFF264C42.toInt(), borderStrong = 0xFF63877D.toInt(), danger = 0xFFFF8F8F.toInt(), warning = 0xFFF7C76D.toInt(), info = 0xFF7CC4FF.toInt()),
            "sky" to GeuttunThemeColors(surface = 0xFF112326.toInt(), surfaceRaised = 0xFF1B3436.toInt(), text = 0xFFF2F7F4.toInt(), textSecondary = 0xFFACC4BC.toInt(), accent = 0xFF7CC4FF.toInt(), onAccent = 0xFF041526.toInt(), accentSoft = 0xFF264351.toInt(), borderStrong = 0xFF63877D.toInt(), danger = 0xFFFF8F8F.toInt(), warning = 0xFFF7C76D.toInt(), info = 0xFF7CC4FF.toInt()),
            "amber" to GeuttunThemeColors(surface = 0xFF112326.toInt(), surfaceRaised = 0xFF1B3436.toInt(), text = 0xFFF2F7F4.toInt(), textSecondary = 0xFFACC4BC.toInt(), accent = 0xFFF7C76D.toInt(), onAccent = 0xFF2A1A00.toInt(), accentSoft = 0xFF3F4434.toInt(), borderStrong = 0xFF63877D.toInt(), danger = 0xFFFF8F8F.toInt(), warning = 0xFFF7C76D.toInt(), info = 0xFF7CC4FF.toInt()),
            "rose" to GeuttunThemeColors(surface = 0xFF112326.toInt(), surfaceRaised = 0xFF1B3436.toInt(), text = 0xFFF2F7F4.toInt(), textSecondary = 0xFFACC4BC.toInt(), accent = 0xFFFF9AB0.toInt(), onAccent = 0xFF33060F.toInt(), accentSoft = 0xFF413B42.toInt(), borderStrong = 0xFF63877D.toInt(), danger = 0xFFFF8F8F.toInt(), warning = 0xFFF7C76D.toInt(), info = 0xFF7CC4FF.toInt()),
        )),
        "calm" to GeuttunThemeTokens("calm", true, GeuttunThemeColors(surface = 0xFF131D29.toInt(), surfaceRaised = 0xFF182433.toInt(), text = 0xFFEDF4F8.toInt(), textSecondary = 0xFFAFBDCA.toInt(), accent = 0xFF42D392.toInt(), onAccent = 0xFF06110D.toInt(), accentSoft = 0x2442D392.toInt(), borderStrong = 0xFF536B7C.toInt(), danger = 0xFFFF8F8F.toInt(), warning = 0xFFF7C76D.toInt(), info = 0xFF8FB8FF.toInt()), mapOf(
            "mint" to GeuttunThemeColors(surface = 0xFF131D29.toInt(), surfaceRaised = 0xFF182433.toInt(), text = 0xFFEDF4F8.toInt(), textSecondary = 0xFFAFBDCA.toInt(), accent = 0xFF79F0B2.toInt(), onAccent = 0xFF092219.toInt(), accentSoft = 0xFF274744.toInt(), borderStrong = 0xFF536B7C.toInt(), danger = 0xFFFF8F8F.toInt(), warning = 0xFFF7C76D.toInt(), info = 0xFF8FB8FF.toInt()),
            "sky" to GeuttunThemeColors(surface = 0xFF131D29.toInt(), surfaceRaised = 0xFF182433.toInt(), text = 0xFFEDF4F8.toInt(), textSecondary = 0xFFAFBDCA.toInt(), accent = 0xFF7CC4FF.toInt(), onAccent = 0xFF041526.toInt(), accentSoft = 0xFF283E54.toInt(), borderStrong = 0xFF536B7C.toInt(), danger = 0xFFFF8F8F.toInt(), warning = 0xFFF7C76D.toInt(), info = 0xFF8FB8FF.toInt()),
            "violet" to GeuttunThemeColors(surface = 0xFF131D29.toInt(), surfaceRaised = 0xFF182433.toInt(), text = 0xFFEDF4F8.toInt(), textSecondary = 0xFFAFBDCA.toInt(), accent = 0xFFC49BFF.toInt(), onAccent = 0xFF1B0B33.toInt(), accentSoft = 0xFF363654.toInt(), borderStrong = 0xFF536B7C.toInt(), danger = 0xFFFF8F8F.toInt(), warning = 0xFFF7C76D.toInt(), info = 0xFF8FB8FF.toInt()),
            "amber" to GeuttunThemeColors(surface = 0xFF131D29.toInt(), surfaceRaised = 0xFF182433.toInt(), text = 0xFFEDF4F8.toInt(), textSecondary = 0xFFAFBDCA.toInt(), accent = 0xFFF7C76D.toInt(), onAccent = 0xFF2A1A00.toInt(), accentSoft = 0xFF413F37.toInt(), borderStrong = 0xFF536B7C.toInt(), danger = 0xFFFF8F8F.toInt(), warning = 0xFFF7C76D.toInt(), info = 0xFF8FB8FF.toInt()),
            "rose" to GeuttunThemeColors(surface = 0xFF131D29.toInt(), surfaceRaised = 0xFF182433.toInt(), text = 0xFFEDF4F8.toInt(), textSecondary = 0xFFAFBDCA.toInt(), accent = 0xFFFF9AB0.toInt(), onAccent = 0xFF33060F.toInt(), accentSoft = 0xFF423644.toInt(), borderStrong = 0xFF536B7C.toInt(), danger = 0xFFFF8F8F.toInt(), warning = 0xFFF7C76D.toInt(), info = 0xFF8FB8FF.toInt()),
        )),
        "paper" to GeuttunThemeTokens("paper", false, GeuttunThemeColors(surface = 0xFFFFFFFF.toInt(), surfaceRaised = 0xFFFFFFFF.toInt(), text = 0xFF1B2520.toInt(), textSecondary = 0xFF47554E.toInt(), accent = 0xFF0F7A55.toInt(), onAccent = 0xFFFFFFFF.toInt(), accentSoft = 0xFFDDF1E8.toInt(), borderStrong = 0xFF7A877E.toInt(), danger = 0xFFB4282E.toInt(), warning = 0xFF8A5300.toInt(), info = 0xFF1F5FB8.toInt()), mapOf(
            "ocean" to GeuttunThemeColors(surface = 0xFFFFFFFF.toInt(), surfaceRaised = 0xFFFFFFFF.toInt(), text = 0xFF1B2520.toInt(), textSecondary = 0xFF47554E.toInt(), accent = 0xFF1F5FB8.toInt(), onAccent = 0xFFFFFFFF.toInt(), accentSoft = 0xFFD2DFF1.toInt(), borderStrong = 0xFF7A877E.toInt(), danger = 0xFFB4282E.toInt(), warning = 0xFF8A5300.toInt(), info = 0xFF1F5FB8.toInt()),
            "plum" to GeuttunThemeColors(surface = 0xFFFFFFFF.toInt(), surfaceRaised = 0xFFFFFFFF.toInt(), text = 0xFF1B2520.toInt(), textSecondary = 0xFF47554E.toInt(), accent = 0xFF7A3FA8.toInt(), onAccent = 0xFFFFFFFF.toInt(), accentSoft = 0xFFE4D9EE.toInt(), borderStrong = 0xFF7A877E.toInt(), danger = 0xFFB4282E.toInt(), warning = 0xFF8A5300.toInt(), info = 0xFF1F5FB8.toInt()),
        )),
        "minimal" to GeuttunThemeTokens("minimal", true, GeuttunThemeColors(surface = 0xFF151515.toInt(), surfaceRaised = 0xFF1B1B1B.toInt(), text = 0xFFF0F0F0.toInt(), textSecondary = 0xFFB5B5B5.toInt(), accent = 0xFFF0F0F0.toInt(), onAccent = 0xFF111111.toInt(), accentSoft = 0xFF262626.toInt(), borderStrong = 0xFF6E6E6E.toInt(), danger = 0xFFF08C8C.toInt(), warning = 0xFFE3BF6E.toInt(), info = 0xFF9EC2F0.toInt()), mapOf(
            "mint" to GeuttunThemeColors(surface = 0xFF151515.toInt(), surfaceRaised = 0xFF1B1B1B.toInt(), text = 0xFFF0F0F0.toInt(), textSecondary = 0xFFB5B5B5.toInt(), accent = 0xFF79F0B2.toInt(), onAccent = 0xFF092219.toInt(), accentSoft = 0xFF294134.toInt(), borderStrong = 0xFF6E6E6E.toInt(), danger = 0xFFF08C8C.toInt(), warning = 0xFFE3BF6E.toInt(), info = 0xFF9EC2F0.toInt()),
            "sky" to GeuttunThemeColors(surface = 0xFF151515.toInt(), surfaceRaised = 0xFF1B1B1B.toInt(), text = 0xFFF0F0F0.toInt(), textSecondary = 0xFFB5B5B5.toInt(), accent = 0xFF7CC4FF.toInt(), onAccent = 0xFF041526.toInt(), accentSoft = 0xFF2A3844.toInt(), borderStrong = 0xFF6E6E6E.toInt(), danger = 0xFFF08C8C.toInt(), warning = 0xFFE3BF6E.toInt(), info = 0xFF9EC2F0.toInt()),
            "violet" to GeuttunThemeColors(surface = 0xFF151515.toInt(), surfaceRaised = 0xFF1B1B1B.toInt(), text = 0xFFF0F0F0.toInt(), textSecondary = 0xFFB5B5B5.toInt(), accent = 0xFFC49BFF.toInt(), onAccent = 0xFF1B0B33.toInt(), accentSoft = 0xFF383044.toInt(), borderStrong = 0xFF6E6E6E.toInt(), danger = 0xFFF08C8C.toInt(), warning = 0xFFE3BF6E.toInt(), info = 0xFF9EC2F0.toInt()),
            "amber" to GeuttunThemeColors(surface = 0xFF151515.toInt(), surfaceRaised = 0xFF1B1B1B.toInt(), text = 0xFFF0F0F0.toInt(), textSecondary = 0xFFB5B5B5.toInt(), accent = 0xFFF7C76D.toInt(), onAccent = 0xFF2A1A00.toInt(), accentSoft = 0xFF423927.toInt(), borderStrong = 0xFF6E6E6E.toInt(), danger = 0xFFF08C8C.toInt(), warning = 0xFFE3BF6E.toInt(), info = 0xFF9EC2F0.toInt()),
            "rose" to GeuttunThemeColors(surface = 0xFF151515.toInt(), surfaceRaised = 0xFF1B1B1B.toInt(), text = 0xFFF0F0F0.toInt(), textSecondary = 0xFFB5B5B5.toInt(), accent = 0xFFFF9AB0.toInt(), onAccent = 0xFF33060F.toInt(), accentSoft = 0xFF443034.toInt(), borderStrong = 0xFF6E6E6E.toInt(), danger = 0xFFF08C8C.toInt(), warning = 0xFFE3BF6E.toInt(), info = 0xFF9EC2F0.toInt()),
        )),
    )

    /** Every accent preset ID the manifest knows (allowed by at least one theme or not). */
    val accentIds: Set<String> = setOf("mint", "sky", "violet", "amber", "rose", "forest", "ocean", "plum")
}
