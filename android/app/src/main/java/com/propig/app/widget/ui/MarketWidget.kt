package com.propig.app.widget.ui

import android.content.Context
import androidx.compose.runtime.Composable
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.glance.GlanceModifier
import androidx.glance.action.Action
import androidx.glance.action.clickable
import androidx.glance.appwidget.lazy.LazyColumn
import androidx.glance.appwidget.lazy.items
import androidx.glance.layout.Alignment
import androidx.glance.layout.Column
import androidx.glance.layout.Row
import androidx.glance.layout.Spacer
import androidx.glance.layout.fillMaxSize
import androidx.glance.layout.fillMaxWidth
import androidx.glance.layout.height
import androidx.glance.layout.padding
import androidx.glance.layout.width
import androidx.glance.semantics.contentDescription
import androidx.glance.semantics.semantics
import androidx.glance.text.FontWeight
import androidx.glance.text.Text
import androidx.glance.text.TextStyle
import androidx.glance.unit.ColorProvider
import com.propig.app.R
import com.propig.app.widget.MarketLogic
import com.propig.app.widget.MarketRow
import com.propig.app.widget.MarketView
import com.propig.app.widget.WidgetGraph
import com.propig.app.widget.WidgetKind
import com.propig.app.widget.WidgetRepository
import com.propig.app.widget.WidgetState
import com.propig.app.widget.WidgetStore
import java.text.SimpleDateFormat
import java.util.Date
import java.util.Locale

/**
 * 관심 종목. Shows the quotes the app's dashboard last received, with the time they were received. The widget never
 * requests a quote and holds no service key: a tap opens the app, whose dashboard fetches new quotes.
 */
class MarketWidget : GeuttunWidget(WidgetKind.MARKET) {
    @Composable
    override fun Content(context: Context, appWidgetId: Int, size: WidgetSize, revision: Long) {
        val config = WidgetStore(context).config(appWidgetId)
        MarketContent(context, WidgetPalettes.of(context, config), size, WidgetRepository.marketState(context, appWidgetId), WidgetGraph.clock())
    }
}

class MarketWidgetReceiver : GeuttunWidgetReceiver() {
    override val glanceAppWidget = MarketWidget()
}

@Composable
fun MarketContent(context: Context, palette: WidgetPalette, size: WidgetSize, state: WidgetState<MarketView>, now: Long) {
    // Always the market screen: it fetches quotes even when 국내 증시 is hidden or not installed on the dashboard.
    val open = WidgetActions.openMarket(context)
    val retry = WidgetActions.refresh(setOf("market"))
    val ready = state as? WidgetState.Ready<MarketView>
    val view = ready?.data
    WidgetFrame(palette, "관심 종목 위젯") {
        if (size == WidgetSize.SMALL) {
            when {
                view == null -> StateScreen(palette, state, compact = true, open = open, retry = retry)
                !view.hasQuotes -> NoQuotes(palette, view, compact = true, open = open)
                else -> SmallQuote(palette, view.rows.first { it.quote != null }, MarketText.status(context, view, now), open)
            }
            return@WidgetFrame
        }
        if (size == WidgetSize.LARGE) {
            WidgetHeader(palette, "관심 종목", open, if (ready != null) listOf(HeaderButton(R.drawable.ic_widget_refresh, "그뚠앱을 열어 시세 새로 받기", open)) else emptyList())
        }
        if (view == null) {
            StateScreen(palette, state, compact = size != WidgetSize.LARGE, open = open, retry = retry)
            return@WidgetFrame
        }
        if (!view.hasQuotes) {
            NoQuotes(palette, view, compact = false, open = open)
            return@WidgetFrame
        }
        val status = MarketText.status(context, view, now)
        val tone = when {
            view.failed -> palette.danger
            view.offline || view.stale -> palette.warning
            else -> palette.textSecondary
        }
        val emphasis = if (status.flags.isNotEmpty()) FontWeight.Bold else FontWeight.Medium
        when (size) {
            WidgetSize.SQUARE -> Column(
                modifier = GlanceModifier.fillMaxSize().clickable(open)
                    .semantics { contentDescription = MarketText.describe(view.rows.take(3), status) + ". 그뚠앱 열기" },
            ) {
                // About 94dp inside: name and change only; the price is in the content description and on 4×2.
                for (row in view.rows.take(3)) CompactRow(palette, row, showPrice = false)
                Spacer(GlanceModifier.defaultWeight())
                for (line in status.lines) {
                    Text(line, maxLines = 1, modifier = GlanceModifier.padding(horizontal = 4.dp),
                        style = TextStyle(color = tone, fontSize = 11.sp, fontWeight = emphasis))
                }
            }
            WidgetSize.WIDE -> Column(
                modifier = GlanceModifier.fillMaxSize().clickable(open)
                    .semantics { contentDescription = MarketText.describe(view.rows.take(5), status) + ". 그뚠앱 열기" },
            ) {
                // One line for both: a stale or failed flag takes the title's place so the time and 장 마감 (or 휴장) still fit.
                Row(modifier = GlanceModifier.fillMaxWidth().padding(horizontal = 4.dp, vertical = 2.dp), verticalAlignment = Alignment.CenterVertically) {
                    Text(status.flags.firstOrNull()?.let(MarketText::short) ?: "관심 종목", maxLines = 1,
                        style = TextStyle(color = if (status.flags.isNotEmpty()) tone else palette.text, fontSize = 14.sp, fontWeight = FontWeight.Bold))
                    Spacer(GlanceModifier.defaultWeight())
                    Text(status.rest, maxLines = 1, modifier = GlanceModifier.padding(start = 6.dp),
                        style = TextStyle(color = tone, fontSize = 11.sp, fontWeight = emphasis))
                }
                for (row in view.rows.take(5)) CompactRow(palette, row, showPrice = true)
            }
            else -> {
                LazyColumn(modifier = GlanceModifier.fillMaxWidth().defaultWeight()) {
                    items(view.rows, itemId = { it.item.code.hashCode().toLong() }) { row -> LargeRow(palette, row, open) }
                }
                // 4×4 has no whole-widget description (each row has its own), so the status line carries the spoken form.
                Text(status.joined, maxLines = 1, modifier = GlanceModifier.fillMaxWidth().padding(horizontal = 4.dp, vertical = 2.dp)
                    .semantics { contentDescription = status.spoken },
                    style = TextStyle(color = tone, fontSize = 12.sp, fontWeight = emphasis))
            }
        }
    }
}

/** No quote yet (or the dashboard could not get one): only the app can fetch, so the message opens it. */
@Composable
private fun NoQuotes(palette: WidgetPalette, view: MarketView, compact: Boolean, open: Action) {
    val (title, detail) = when {
        view.rows.isEmpty() -> "표시할 종목이 없어요" to "위젯 설정에서 종목을 고르세요"
        view.failed -> "시세를 받지 못했어요" to "그뚠앱에서 시세 연결을 확인해 주세요"
        else -> "아직 시세가 없어요" to "그뚠앱을 열면 시세를 받아 와요"
    }
    Message(palette, title, if (compact) null else detail, open, "그뚠앱 열기", failed = view.failed && view.rows.isNotEmpty())
}

@Composable
private fun SmallQuote(palette: WidgetPalette, row: MarketRow, status: MarketText.Status, open: Action) {
    val quote = row.quote!!
    Column(
        modifier = GlanceModifier.fillMaxSize().clickable(open).padding(horizontal = 4.dp)
            .semantics { contentDescription = MarketText.describe(listOf(row), status) + ". 그뚠앱 열기" },
        verticalAlignment = Alignment.CenterVertically,
    ) {
        // About 94dp wide: the change sits beside the name and the price has its own line, so neither is cut. 2×1 has no
        // status line, so on a weekday closure 휴장 takes the change's place (the change stays in the description).
        Row(modifier = GlanceModifier.fillMaxWidth(), verticalAlignment = Alignment.CenterVertically) {
            Text(row.item.name, maxLines = 1, modifier = GlanceModifier.defaultWeight(),
                style = TextStyle(color = palette.text, fontSize = 12.sp, fontWeight = FontWeight.Medium))
            if (status.holiday) {
                Text(MarketText.HOLIDAY, maxLines = 1, modifier = GlanceModifier.padding(start = 4.dp),
                    style = TextStyle(color = palette.textSecondary, fontSize = 11.sp, fontWeight = FontWeight.Bold))
            } else {
                Text(MarketLogic.change(quote.change), maxLines = 1, modifier = GlanceModifier.padding(start = 4.dp),
                    style = TextStyle(color = palette.trend(quote.change), fontSize = 11.sp, fontWeight = FontWeight.Medium))
            }
        }
        Text(MarketLogic.price(quote.close), maxLines = 1, style = TextStyle(color = palette.text, fontSize = 15.sp, fontWeight = FontWeight.Bold))
    }
}

/** One line of the 2×2 and 4×2 lists. The whole widget is the touch target there, not each line. */
@Composable
private fun CompactRow(palette: WidgetPalette, row: MarketRow, showPrice: Boolean) {
    val quote = row.quote
    Row(modifier = GlanceModifier.fillMaxWidth().padding(horizontal = 4.dp), verticalAlignment = Alignment.CenterVertically) {
        Text(row.item.name, maxLines = 1, modifier = GlanceModifier.defaultWeight(),
            style = TextStyle(color = palette.text, fontSize = 12.sp, fontWeight = FontWeight.Medium))
        if (showPrice) {
            Text(quote?.let { MarketLogic.price(it.close) } ?: "—", maxLines = 1, modifier = GlanceModifier.padding(start = 6.dp),
                style = TextStyle(color = palette.text, fontSize = 12.sp, fontWeight = FontWeight.Bold))
        }
        Text(quote?.let { MarketLogic.change(it.change) } ?: "—", maxLines = 1, modifier = GlanceModifier.padding(start = 6.dp),
            style = TextStyle(color = palette.trend(quote?.change), fontSize = 11.sp, fontWeight = FontWeight.Medium))
    }
}

/** A 48dp row of the 4×4 list: name and close day, price and change. A tap opens the app. */
@Composable
private fun LargeRow(palette: WidgetPalette, row: MarketRow, open: Action) {
    val quote = row.quote
    Row(
        modifier = GlanceModifier.fillMaxWidth().height(TOUCH).clickable(open)
            .semantics { contentDescription = MarketText.row(row) + ". 그뚠앱 열기" },
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Column(modifier = GlanceModifier.defaultWeight().padding(start = 4.dp)) {
            Text(row.item.name, maxLines = 1, style = TextStyle(color = palette.text, fontSize = 14.sp, fontWeight = FontWeight.Medium))
            Text(MarketText.detail(row), maxLines = 1, style = TextStyle(color = palette.textSecondary, fontSize = 11.sp))
        }
        Column(horizontalAlignment = Alignment.End, modifier = GlanceModifier.padding(end = 4.dp)) {
            Text(quote?.let { MarketLogic.price(it.close) + MarketLogic.unit(row.item) } ?: "—", maxLines = 1,
                style = TextStyle(color = palette.text, fontSize = 14.sp, fontWeight = FontWeight.Bold))
            Text(quote?.let { MarketLogic.change(it.change) } ?: "시세 없음", maxLines = 1,
                style = TextStyle(color = palette.trend(quote?.change), fontSize = 12.sp, fontWeight = FontWeight.Medium))
        }
    }
}

private fun WidgetPalette.trend(change: Double?): ColorProvider = when {
    change == null || change == 0.0 -> textSecondary
    change > 0 -> up
    else -> down
}

/** Texts of the 관심 종목 widget, kept apart from the layout for the unit tests. */
object MarketText {
    /**
     * [flags] (오프라인, 새 시세를 받지 못했어요, 오래된 시세), the receive [time] and the market state: 휴장 on a weekday
     * closure ([holiday]), otherwise 장 마감 outside the session ([closed]). [lines] for the narrow 2×2 layout, [joined]
     * for one line, and for 4×2 the first flag in the title's place with [rest] beside it.
     */
    data class Status(val flags: List<String>, val time: String?, val closed: Boolean, val holiday: Boolean = false) {
        /** 휴장 is shorter than 장 마감, so it fits wherever 장 마감 did. */
        val market: String? get() = when {
            holiday -> HOLIDAY
            closed -> CLOSED
            else -> null
        }
        private val tail get() = listOfNotNull(time, market)
        val lines get() = listOfNotNull(flags.joinToString(" · ", transform = MarketText::short).ifEmpty { null }) + tail
        val joined get() = (flags + tail).joinToString(" · ")
        /** What TalkBack reads: 휴장 alone is easy to mishear, so the description says it is a closed day. */
        val spoken get() = (flags + listOfNotNull(time, if (holiday) HOLIDAY_SPOKEN else market)).joinToString(" · ")
        // With a second flag beside the title, the flag and time get their compact forms so 장 마감 still fits on 4×2.
        val rest get() = if (flags.size < 2) tail.joinToString(" · ")
            else (flags.drop(1).map(MarketText::compact) + listOfNotNull(time?.removeSuffix(" 기준"), market)).joinToString(" · ")
    }

    const val FAILED = "새 시세를 받지 못했어요"
    const val STALE = "오래된 시세"
    const val OFFLINE = "오프라인"
    const val CLOSED = "장 마감"
    const val HOLIDAY = "휴장"
    const val HOLIDAY_SPOKEN = "오늘은 증시 휴장일"

    /** The short form of a flag for narrow places. */
    fun short(flag: String) = if (flag == FAILED) "새 시세 실패" else flag

    /** The shortest form, for a second flag on the 4×2 status line. */
    fun compact(flag: String) = if (flag == STALE) "오래됨" else short(flag)

    /** `오후 3:12 기준` (another day: `12/1 오후 3:12 기준`), with 오래된 시세, 새 시세 실패 and 휴장 or 장 마감 when they apply. */
    fun status(context: Context, view: MarketView, now: Long): Status {
        val time = view.quotedAt?.let { "${received(context, it, now)} 기준" }
        val flags = listOfNotNull(
            if (view.offline) OFFLINE else null,
            if (view.failed) FAILED else null,
            if (view.stale) STALE else null,
        )
        return Status(flags, time, !view.open, view.holiday)
    }

    fun received(context: Context, time: Long, now: Long): String {
        val day = SimpleDateFormat("yyyyMMdd", Locale.ROOT)
        val clock = clock(context, time)
        return if (day.format(Date(time)) == day.format(Date(now))) clock else SimpleDateFormat("M/d", Locale.KOREAN).format(Date(time)) + " " + clock
    }

    /** `005930 · 12/1 종가` or `지수 · 12/1 종가`. */
    fun detail(row: MarketRow): String {
        val kind = if (row.item.kind == "index") "지수" else row.item.code
        val close = row.quote?.date?.split('-')?.takeIf { it.size == 3 }?.let { "${it[1].toInt()}/${it[2].toInt()} 종가" }
        return listOfNotNull(kind, close).joinToString(" · ")
    }

    fun row(row: MarketRow): String {
        val quote = row.quote ?: return "${row.item.name}, 시세 없음"
        val unit = if (row.item.kind == "index") "포인트" else "원"
        return "${row.item.name} ${MarketLogic.price(quote.close)}$unit, ${MarketLogic.changeWords(quote.change)}"
    }

    fun describe(rows: List<MarketRow>, status: Status): String =
        (listOf("관심 종목") + rows.map(::row) + status.spoken).joinToString(". ")
}
