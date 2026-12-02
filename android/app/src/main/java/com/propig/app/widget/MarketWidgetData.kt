package com.propig.app.widget

import org.json.JSONArray
import org.json.JSONObject
import java.text.DecimalFormat
import java.text.DecimalFormatSymbols
import java.util.Calendar
import java.util.Locale
import java.util.TimeZone
import kotlin.math.abs

/** One watched item: a market index (`index`, KOSPI/KOSDAQ) or a listed stock (`stock`, six-character code). */
data class WatchItem(val code: String, val name: String, val kind: String) {
    fun toJson(): JSONObject = JSONObject().put("code", code).put("name", name).put("kind", kind)

    companion object {
        fun fromJson(json: JSONObject) = WatchItem(json.getString("code"), json.optString("name"), json.optString("kind"))
    }
}

/**
 * The latest daily close of one item as the dashboard received it. [change] is the day's change in percent
 * (`fltRt`), [date] the trading day of the close and [quotedAt] when the dashboard received it.
 */
data class MarketQuote(val code: String, val close: Double, val change: Double?, val date: String, val quotedAt: Long) {
    fun toJson(): JSONObject = JSONObject().put("code", code).put("close", close).putOpt("change", change)
        .put("date", date).put("quotedAt", quotedAt)

    companion object {
        fun fromJson(json: JSONObject) = MarketQuote(
            json.getString("code"), json.getDouble("close"), if (json.has("change")) json.getDouble("change") else null,
            json.optString("date"), json.optLong("quotedAt"),
        )
    }
}

/**
 * What the 관심 종목 widget stores: the account's watch list and the quotes the app's dashboard last received.
 * There is no service key, account token or raw response here. [failed] means the dashboard's last refresh did not
 * bring a valid quote for every item it asked for (rejected key, offline, empty response); earlier quotes stay.
 * [listedAt] is when [watchlist] was last set, so a slow list read never replaces a newer list.
 */
data class MarketSnapshot(val watchlist: List<WatchItem>, val quotes: List<MarketQuote>, val failed: Boolean, val listedAt: Long = 0) {
    fun quote(code: String): MarketQuote? = quotes.firstOrNull { it.code == code }

    fun toJson(): JSONObject = JSONObject()
        .put("watchlist", JSONArray(watchlist.map { it.toJson() }))
        .put("quotes", JSONArray(quotes.map { it.toJson() }))
        .put("failed", failed)
        .put("listedAt", listedAt)

    companion object {
        fun fromJson(json: JSONObject) = MarketSnapshot(
            json.optJSONArray("watchlist").objects().mapNotNull { runCatching { WatchItem.fromJson(it) }.getOrNull() },
            json.optJSONArray("quotes").objects().mapNotNull { runCatching { MarketQuote.fromJson(it) }.getOrNull() },
            json.optBoolean("failed"),
            json.optLong("listedAt"),
        )
    }
}

data class MarketRow(val item: WatchItem, val quote: MarketQuote?)

/**
 * What the widget draws. [rows] are the items to show (after this widget's settings), [quotedAt] the oldest
 * receive time among the shown quotes, [stale] when that is older than [MarketLogic.STALE_MS], [open] while the
 * regular KRX session runs.
 */
data class MarketView(
    val rows: List<MarketRow>,
    val quotedAt: Long?,
    val stale: Boolean,
    val failed: Boolean,
    val open: Boolean,
    /** The last list read came from the device cache or failed for lack of network. */
    val offline: Boolean = false,
) {
    val hasQuotes get() = rows.any { it.quote != null }
}

/** Rules shared with the web market dashboard (src/app/propig/market, src/app/propig/_lib/mobileMarketWidget.ts). */
object MarketLogic {
    val INDICES = listOf(WatchItem("KOSPI", "코스피", "index"), WatchItem("KOSDAQ", "코스닥", "index"))
    private val STOCK_CODE = Regex("^[A-Z0-9]{6}$")
    private val DATE = Regex("^\\d{4}-\\d{2}-\\d{2}$")
    private const val NAME_MAX = 40
    const val MAX_ITEMS = 20
    /** Quotes received more than 12 hours ago are shown as 오래된 시세. */
    const val STALE_MS = 12 * 3_600_000L
    private val SEOUL: TimeZone = TimeZone.getTimeZone("Asia/Seoul")

    /** The dashboard's list: the chosen stock or index first, then 코스피 and 코스닥 (the cards it always loads). */
    fun watchlist(selected: WatchItem?): List<WatchItem> = (listOfNotNull(selected) + INDICES).distinctBy { it.code }

    /** `marketView.instrument`, read with the web's `instrumentFrom` rules. Null when missing or invalid (the web then uses 코스피). */
    fun instrument(raw: Map<*, *>?): WatchItem? {
        if (raw == null) return null
        return when (raw["kind"]) {
            "index" -> INDICES.firstOrNull { it.code == raw["code"] }
            "stock" -> {
                val code = raw["code"] as? String ?: return null
                val name = (raw["name"] as? String)?.trim().orEmpty()
                if (!STOCK_CODE.matches(code) || name.isEmpty() || name.length > 120) return null
                if (raw["market"] != "KOSPI" && raw["market"] != "KOSDAQ") return null
                WatchItem(code, name.take(NAME_MAX), "stock")
            }
            else -> null
        }
    }

    private fun item(json: JSONObject): WatchItem? {
        val code = json.optString("code")
        return when (json.optString("kind")) {
            "index" -> INDICES.firstOrNull { it.code == code }
            "stock" -> {
                val name = json.optString("name").trim()
                if (!STOCK_CODE.matches(code) || name.isEmpty()) null else WatchItem(code, name.take(NAME_MAX), "stock")
            }
            else -> null
        }
    }

    private fun number(json: JSONObject, key: String): Double? {
        if (!json.has(key) || json.isNull(key)) return null
        val value = json.opt(key) as? Number ?: return null
        return value.toDouble().takeIf { it.isFinite() }
    }

    /**
     * Builds a snapshot from what the dashboard sent. Only allow-listed fields of known items are copied, so a
     * service key, an account token or a raw response can never be stored, whatever the input contains.
     * Returns null when the input has no valid list.
     */
    fun sanitize(input: JSONObject, now: Long): MarketSnapshot? {
        val list = input.optJSONArray("watchlist").objects().take(MAX_ITEMS).mapNotNull(::item).distinctBy { it.code }
        if (list.isEmpty()) return null
        // A wrong device clock on the web side must not make old quotes look new (or new ones look old).
        fun time(sent: Long, fallback: Long) = if (sent in (now - 7 * 86_400_000L)..(now + 300_000L)) sent else fallback
        val quotedAt = time(input.optLong("quotedAt", now), now)
        val quotes = input.optJSONArray("quotes").objects().take(MAX_ITEMS).mapNotNull { json ->
            val code = json.optString("code")
            val close = number(json, "close")?.takeIf { it >= 0 } ?: return@mapNotNull null
            val date = json.optString("date").takeIf { DATE.matches(it) } ?: return@mapNotNull null
            if (list.none { it.code == code }) return@mapNotNull null
            // Each quote keeps the time it actually arrived; re-sending it (another item chosen) does not renew it.
            MarketQuote(code, close, number(json, "change")?.takeIf { abs(it) <= 100 }, date, time(json.optLong("quotedAt", quotedAt), quotedAt))
        }.distinctBy { it.code }
        return MarketSnapshot(list, quotes, input.optBoolean("failed"), now)
    }

    /** A new dashboard snapshot over the stored one. Items without a new quote keep their last quote. */
    fun merge(previous: MarketSnapshot?, next: MarketSnapshot): MarketSnapshot =
        MarketSnapshot(next.watchlist, next.watchlist.mapNotNull { next.quote(it.code) ?: previous?.quote(it.code) }, next.failed, next.listedAt)

    /**
     * The account's list as read at [readAt] (push `market` or the periodic read), applied to the snapshot stored
     * now: quotes of items still listed stay. A list the dashboard set after the read started wins.
     */
    fun reconcile(previous: MarketSnapshot?, list: List<WatchItem>, readAt: Long): MarketSnapshot {
        if (previous != null && previous.listedAt > readAt) return previous
        return MarketSnapshot(list, list.mapNotNull { previous?.quote(it.code) }, previous?.failed ?: false, readAt)
    }

    /** Rows for one widget: its hidden items removed, at most [limit] (0 = all). */
    fun view(snapshot: MarketSnapshot, hidden: Collection<String>, limit: Int, now: Long, offline: Boolean = false): MarketView {
        val visible = snapshot.watchlist.filter { it.code !in hidden }
        val rows = (if (limit > 0) visible.take(limit) else visible).map { MarketRow(it, snapshot.quote(it.code)) }
        val quotedAt = rows.mapNotNull { it.quote?.quotedAt }.minOrNull()
        return MarketView(rows, quotedAt, quotedAt != null && now - quotedAt > STALE_MS, snapshot.failed, isOpen(now), offline)
    }

    /** The KRX regular session, Monday to Friday 09:00–15:30 in Seoul. Exchange holidays are not known here. */
    fun isOpen(now: Long): Boolean {
        val time = Calendar.getInstance(SEOUL).apply { timeInMillis = now }
        val day = time.get(Calendar.DAY_OF_WEEK)
        if (day == Calendar.SATURDAY || day == Calendar.SUNDAY) return false
        val minute = time.get(Calendar.HOUR_OF_DAY) * 60 + time.get(Calendar.MINUTE)
        return minute in (9 * 60) until (15 * 60 + 30)
    }

    /** Same digits as the web's `priceText` (up to two decimals, thousands separators). */
    fun price(value: Double): String = DecimalFormat("#,##0.##", DecimalFormatSymbols(Locale.KOREA)).format(value)

    /** `▲1.23%`, `▼0.45%` or `0.00%`: the direction is a symbol, not only a colour. */
    fun change(value: Double?): String = when {
        value == null -> "—"
        value > 0 -> "▲" + percent(value)
        value < 0 -> "▼" + percent(-value)
        else -> percent(0.0)
    }

    /** Spoken form for content descriptions. */
    fun changeWords(value: Double?): String = when {
        value == null -> "등락률 없음"
        value > 0 -> percent(value) + " 상승"
        value < 0 -> percent(-value) + " 하락"
        else -> "보합"
    }

    fun unit(item: WatchItem) = if (item.kind == "index") "" else "원"

    private fun percent(value: Double) = String.format(Locale.ROOT, "%.2f%%", value)
}
