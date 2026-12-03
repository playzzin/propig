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

/** The account's list as read from `propigStore/marketView`, with that document's server [revision]. */
data class MarketList(val items: List<WatchItem>, val revision: Long)

/**
 * What the 관심 종목 widget stores: the account's watch list and the quotes the app's dashboard last received.
 * There is no service key, account token or raw response here. [failed] means the dashboard's last refresh did not
 * bring a valid quote for every item it asked for (rejected key, offline, empty response); earlier quotes stay.
 *
 * The list has one source of truth, the server-confirmed `marketView`: [revision] is that document's `revision`
 * (raised by every write, see dashboardPreferences.ts), or [UNCONFIRMED] for a list only seen in a device cache. A
 * list replaces the stored one only with a higher revision, whoever brings it (a list read or the dashboard), so an
 * older selection can never come back. [generation] counts local list changes. [readTicket] is the start number of
 * the latest server list read applied: an older client changes the selection without raising the revision, so two
 * reads of the same revision can disagree, and then only the read that started later may replace the list.
 */
data class MarketSnapshot(
    val watchlist: List<WatchItem>,
    val quotes: List<MarketQuote>,
    val failed: Boolean,
    val generation: Long = 0,
    val revision: Long = UNCONFIRMED,
    val readTicket: Long = 0,
) {
    fun quote(code: String): MarketQuote? = quotes.firstOrNull { it.code == code }

    fun toJson(): JSONObject = JSONObject()
        .put("watchlist", JSONArray(watchlist.map { it.toJson() }))
        .put("quotes", JSONArray(quotes.map { it.toJson() }))
        .put("failed", failed)
        .put("generation", generation)
        .put("revision", revision)
        .put("readTicket", readTicket)

    companion object {
        const val UNCONFIRMED = -1L

        fun fromJson(json: JSONObject) = MarketSnapshot(
            json.optJSONArray("watchlist").objects().mapNotNull { runCatching { WatchItem.fromJson(it) }.getOrNull() },
            json.optJSONArray("quotes").objects().mapNotNull { runCatching { MarketQuote.fromJson(it) }.getOrNull() },
            json.optBoolean("failed"),
            json.optLong("generation"),
            json.optLong("revision", UNCONFIRMED),
            json.optLong("readTicket"),
        )
    }
}

data class MarketRow(val item: WatchItem, val quote: MarketQuote?)

/**
 * What the widget draws. [rows] are the items to show (after this widget's settings), [quotedAt] the oldest
 * receive time among the shown quotes, [stale] when that is older than [MarketLogic.STALE_MS], [open] while the
 * regular KRX session runs and [holiday] on a weekday the exchange is closed all day ([KrxCalendar]).
 */
data class MarketView(
    val rows: List<MarketRow>,
    val quotedAt: Long?,
    val stale: Boolean,
    val failed: Boolean,
    val open: Boolean,
    /** The last list read came from the device cache or failed for lack of network. */
    val offline: Boolean = false,
    /** A weekday KRX closure (설, 추석, 대체공휴일, 선거일, 연말 휴장일): shown as 휴장 instead of 장 마감. */
    val holiday: Boolean = false,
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
    /** 2000-01-01: anything earlier is not a receive time. */
    private const val EARLIEST = 946_684_800_000L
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
        // A past receive time is kept however old it is (an old quote must stay 오래된 시세). Only a missing value or one
        // in the future (a wrong clock) is replaced, so nothing can make a quote look newer than it is.
        fun time(sent: Long, fallback: Long) = if (sent < EARLIEST || sent > now + 300_000L) fallback else minOf(sent, now)
        val quotedAt = time(input.optLong("quotedAt", now), now)
        val quotes = input.optJSONArray("quotes").objects().take(MAX_ITEMS).mapNotNull { json ->
            val code = json.optString("code")
            val close = number(json, "close")?.takeIf { it >= 0 } ?: return@mapNotNull null
            val date = json.optString("date").takeIf { DATE.matches(it) } ?: return@mapNotNull null
            if (list.none { it.code == code }) return@mapNotNull null
            // Each quote keeps the time it actually arrived; re-sending it (another item chosen) does not renew it.
            MarketQuote(code, close, number(json, "change")?.takeIf { abs(it) <= 100 }, date, time(json.optLong("quotedAt", quotedAt), quotedAt))
        }.distinctBy { it.code }
        // The server revision of the list the dashboard shows; -1 when it is not server-confirmed (first paint from a
        // device cache, offline restore). Such a list can only fill an empty widget.
        val revision = input.optLong("listRevision", MarketSnapshot.UNCONFIRMED).coerceAtLeast(MarketSnapshot.UNCONFIRMED)
        return MarketSnapshot(list, quotes, input.optBoolean("failed"), revision = revision)
    }

    /**
     * A dashboard snapshot over the stored one. Its quotes always merge (items without a new quote keep their last
     * one). Its list replaces the stored list only when it has a higher server revision, or nothing is stored yet:
     * the first paint of an older selection, or an index refresh on a screen still showing it, never brings it back.
     */
    fun merge(previous: MarketSnapshot?, next: MarketSnapshot): MarketSnapshot {
        val takeList = previous == null || previous.watchlist.isEmpty() || next.revision > previous.revision
        val list = if (takeList) next.watchlist else previous!!.watchlist
        val revision = if (takeList) next.revision else previous!!.revision
        val generation = (previous?.generation ?: 0) + if (previous == null || list != previous.watchlist) 1 else 0
        return MarketSnapshot(list, list.mapNotNull { next.quote(it.code) ?: previous?.quote(it.code) }, next.failed, generation, revision,
            previous?.readTicket ?: 0)
    }

    /**
     * The dashboard shows a server-confirmed list of the stored revision that differs from the stored list: an older
     * client changed the selection without raising the revision. The list is kept and the server is asked again.
     */
    fun publishConflicts(previous: MarketSnapshot?, next: MarketSnapshot): Boolean =
        previous != null && next.revision >= 0 && next.revision == previous.revision && next.watchlist != previous.watchlist

    /**
     * A list read (push `market` or the periodic read) with start number [ticket], applied to the snapshot stored
     * now. A device-cache answer ([fromCache]) only fills an empty widget; it never replaces a list. A server answer
     * replaces it when its revision is higher, or, at the same revision with a different list (an older client
     * wrote without raising it), when this read started after the read that set the stored list. Quotes of items
     * still listed stay. A server answer of the stored list still records its ticket, so an earlier read that ends
     * later cannot replace it.
     */
    fun reconcile(previous: MarketSnapshot?, read: MarketList, fromCache: Boolean, ticket: Long): MarketSnapshot {
        val empty = previous == null || previous.watchlist.isEmpty()
        val apply = when {
            fromCache -> empty
            empty -> true
            else -> read.revision > previous!!.revision ||
                (read.revision == previous.revision && read.items != previous.watchlist && ticket > previous.readTicket)
        }
        if (!apply) {
            val seenLater = !fromCache && read.revision == previous!!.revision && read.items == previous.watchlist && ticket > previous.readTicket
            return if (seenLater) previous.copy(readTicket = ticket) else previous!!
        }
        val revision = if (fromCache) MarketSnapshot.UNCONFIRMED else read.revision
        val generation = (previous?.generation ?: 0) + if (read.items != previous?.watchlist) 1 else 0
        val readTicket = if (fromCache) previous?.readTicket ?: 0 else maxOf(ticket, previous?.readTicket ?: 0)
        return MarketSnapshot(read.items, read.items.mapNotNull { previous?.quote(it.code) }, previous?.failed ?: false, generation, revision, readTicket)
    }

    /**
     * A server answer of the stored revision with another list, whether it is applied or loses to a later-started
     * read. Only an older client writes like that, and the order the server answered in is then not the order of the
     * writes (a later-started read can still bring the earlier list). The server is read once more in this session;
     * a re-read that finds the stored list is not a conflict, so the checks stop as soon as the answers agree.
     */
    fun readConflicts(previous: MarketSnapshot?, read: MarketList, fromCache: Boolean): Boolean =
        !fromCache && previous != null && previous.watchlist.isNotEmpty() && read.revision == previous.revision &&
            read.items != previous.watchlist

    /** Rows for one widget: its hidden items removed, at most [limit] (0 = all). */
    fun view(snapshot: MarketSnapshot, hidden: Collection<String>, limit: Int, now: Long, offline: Boolean = false): MarketView {
        val visible = snapshot.watchlist.filter { it.code !in hidden }
        val rows = (if (limit > 0) visible.take(limit) else visible).map { MarketRow(it, snapshot.quote(it.code)) }
        val quotedAt = rows.mapNotNull { it.quote?.quotedAt }.minOrNull()
        return MarketView(rows, quotedAt, quotedAt != null && now - quotedAt > STALE_MS, snapshot.failed, isOpen(now), offline,
            isHoliday(now))
    }

    /** The KRX regular session: Monday to Friday 09:00–15:30 in Seoul, except the weekday closures of [KrxCalendar]. */
    fun isOpen(now: Long): Boolean {
        val time = seoul(now)
        val day = time.get(Calendar.DAY_OF_WEEK)
        if (day == Calendar.SATURDAY || day == Calendar.SUNDAY || isHoliday(now)) return false
        val minute = time.get(Calendar.HOUR_OF_DAY) * 60 + time.get(Calendar.MINUTE)
        return minute in (9 * 60) until (15 * 60 + 30)
    }

    /**
     * A weekday on which KRX is closed all day, by the Seoul date (all day long, before and after the session hours
     * too). Weekends stay 장 마감; a year missing from [KrxCalendar] is never a holiday.
     */
    fun isHoliday(now: Long): Boolean {
        val time = seoul(now)
        val day = time.get(Calendar.DAY_OF_WEEK)
        if (day == Calendar.SATURDAY || day == Calendar.SUNDAY) return false
        val date = String.format(Locale.ROOT, "%04d-%02d-%02d", time.get(Calendar.YEAR), time.get(Calendar.MONTH) + 1, time.get(Calendar.DAY_OF_MONTH))
        return KrxCalendar.isHoliday(date)
    }

    private fun seoul(now: Long) = Calendar.getInstance(SEOUL).apply { timeInMillis = now }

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
