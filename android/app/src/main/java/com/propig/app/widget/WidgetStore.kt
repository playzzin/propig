package com.propig.app.widget

import android.content.Context
import android.content.SharedPreferences
import org.json.JSONArray
import org.json.JSONObject
import java.util.UUID

/** A write made on a widget that has not reached Firestore yet. Kept on the device until it is sent. */
data class PendingAction(
    val id: String,
    val uid: String,
    val type: String,
    val target: String,
    val date: String,
    val done: Boolean = false,
    val text: String = "",
    val createdAt: Long = System.currentTimeMillis(),
    val attempts: Int = 0,
    /**
     * 그뚠 reset generation this install had applied for [uid] when the write was queued ([WidgetStore.enqueue]); null
     * when none was applied, and for entries queued by a version before this field (both count as the oldest). A
     * server reset newer than it means the write predates that reset: it is never sent.
     */
    val resetGen: Long? = null,
) {
    val scope: String
        get() = when (type) {
            TODO_TOGGLE, TODO_ADD -> "todo"
            HABIT_TOGGLE -> "habit"
            else -> "memo"
        }

    fun toJson(): JSONObject = JSONObject().put("id", id).put("uid", uid).put("type", type).put("target", target)
        .put("date", date).put("done", done).put("text", text).put("createdAt", createdAt).put("attempts", attempts)
        .apply { if (resetGen != null) put("resetGen", resetGen) }

    companion object {
        const val TODO_TOGGLE = "todo-toggle"
        const val TODO_ADD = "todo-add"
        const val HABIT_TOGGLE = "habit-toggle"
        const val MEMO_APPEND = "memo-append"

        fun fromJson(json: JSONObject) = PendingAction(
            json.getString("id"), json.getString("uid"), json.getString("type"), json.getString("target"),
            json.optString("date"), json.optBoolean("done"), json.optString("text"), json.optLong("createdAt"),
            json.optInt("attempts"),
            if (json.has("resetGen") && !json.isNull("resetGen")) json.getLong("resetGen") else null,
        )

        /** Whether a write pinned to [resetGen] predates the server's [resetAt] (null = never reset). */
        fun predates(resetGen: Long?, resetAt: Long?): Boolean = resetAt != null && (resetGen == null || resetAt > resetGen)
    }
}

/**
 * Cached data for one scope (`todo`, `habit`, `memo`, `weather`, `market`) and the account it belongs to. A read of
 * [WidgetRepository.refresh] also carries its start number [ticket] and the 그뚠 reset generation [generation] this
 * install had applied when it started ([WidgetStore.putRead]); 0 and null for everything else.
 */
data class CacheEntry(
    val uid: String, val fetchedAt: Long, val offline: Boolean, val error: String?, val payload: JSONObject?,
    val ticket: Long = 0, val generation: Long? = null,
) {
    fun toJson(): JSONObject = JSONObject().put("uid", uid).put("fetchedAt", fetchedAt).put("offline", offline)
        .putOpt("error", error).putOpt("payload", payload).put("ticket", ticket).putOpt("generation", generation)

    companion object {
        fun fromJson(json: JSONObject) = CacheEntry(
            json.getString("uid"), json.optLong("fetchedAt"), json.optBoolean("offline"),
            json.optString("error").ifEmpty { null }, json.optJSONObject("payload"),
            json.optLong("ticket"), json.optLong("generation").takeIf { it > 0 },
        )
    }
}

enum class WidgetTheme(val id: String, val label: String) {
    TOKEN("geuttun", "그뚠 테마"),
    DEVICE("device", "휴대폰 배경색");

    companion object {
        fun byId(id: String?) = entries.firstOrNull { it.id == id } ?: TOKEN
    }
}

/**
 * Settings for one placed widget. [memoId] and [marketHidden] belong to the signed-in account and are
 * cleared when it changes. A widget placed before 1.2.0 has no entry and uses the defaults, so it keeps working
 * after the update. [marketHidden] lists the watch-list codes this 관심 종목 widget leaves out (so an item added
 * later shows by default) and [marketLimit] caps how many it shows (0 = as many as the size allows).
 */
data class WidgetConfig(
    val theme: WidgetTheme = WidgetTheme.TOKEN,
    val opacity: Int = 100,
    val memoId: String? = null,
    val marketHidden: List<String>? = null,
    val marketLimit: Int = 0,
    /** Widget theme override set from the web control tower (stage 4). Empty inherits the device and account. */
    val themeOverride: ThemeChoice = ThemeChoice(),
    /** Shown sections ([AndroidWidgetContract.items]); null shows all of them. */
    val items: List<String>? = null,
    /**
     * The account whose request set [themeOverride]. [WidgetStore.config] shows the override only to that account, so
     * signing in again to the same account keeps it while another account never sees it.
     */
    val overrideUid: String? = null,
) {
    /** The sections this widget shows, in vocabulary order. */
    fun sections(kind: WidgetKind): List<String> {
        val vocabulary = AndroidWidgetContract.items(kind)
        val chosen = items ?: return vocabulary
        return vocabulary.filter { it in chosen }
    }

    fun shows(kind: WidgetKind, section: String): Boolean = section in sections(kind)

    fun toJson(): JSONObject = JSONObject().put("theme", theme.id).put("opacity", opacity)
        .putOpt("memoId", memoId)
        .putOpt("marketHidden", marketHidden?.let { JSONArray(it) }).put("marketLimit", marketLimit)
        .putOpt("themeOverride", themeOverride.takeUnless { it.isEmpty }?.toJson())
        .putOpt("items", items?.let { JSONArray(it) })
        .putOpt("overrideUid", overrideUid)

    companion object {
        const val MIN_OPACITY = 40
        /** Choices for 최대 표시 개수 in the settings screen (0 = 전체). */
        val MARKET_LIMITS = listOf(0, 1, 3, 5)
        fun fromJson(json: JSONObject) = WidgetConfig(
            WidgetTheme.byId(json.optString("theme")),
            json.optInt("opacity", 100).coerceIn(MIN_OPACITY, 100),
            json.optString("memoId").ifEmpty { null },
            json.optJSONArray("marketHidden")?.strings(),
            json.optInt("marketLimit", 0).takeIf { it in MARKET_LIMITS } ?: 0,
            ThemeChoice.fromJson(json.optJSONObject("themeOverride")),
            json.optJSONArray("items")?.strings(),
            json.optString("overrideUid").ifEmpty { null },
        )
    }
}

/** App-private storage for the widgets. Nothing here leaves the device except through [FirestoreWidgetSource]. */
class WidgetStore(context: Context) {
    private val app = context.applicationContext
    private val cache: SharedPreferences = app.getSharedPreferences(CACHE, Context.MODE_PRIVATE)
    private val config: SharedPreferences = app.getSharedPreferences(CONFIG, Context.MODE_PRIVATE)
    private val queue: SharedPreferences = app.getSharedPreferences(QUEUE, Context.MODE_PRIVATE)

    // ---- account ---------------------------------------------------------------------------------------------

    /** The account the dashboard last confirmed (`DashboardWidgetPlugin.setAccount`). Shared with the 1.1 widget. */
    fun owner(): String? = app.getSharedPreferences(LEGACY_TODAY, Context.MODE_PRIVATE).getString("uid", null)

    /**
     * Records the dashboard account. On a change every cached value, queued write and account-specific selection is
     * removed so another account's data never shows. Returns true when the account changed.
     */
    fun setOwner(uid: String?): Boolean = synchronized(LOCK) {
        val legacy = app.getSharedPreferences(LEGACY_TODAY, Context.MODE_PRIVATE)
        if (legacy.getString("uid", null) == uid && legacy.contains("uid") == (uid != null)) {
            // The same account confirmed again: writes an earlier release could not bring back are retried here.
            if (uid != null) restoreReleased(uid)
            return@synchronized false
        }
        // Every sign-in gets a new session, also for the same account after a sign-out: work started in the earlier
        // session can then never store into this one.
        legacy.edit().clear().apply { if (uid != null) putString("uid", uid).putString(SESSION, newId()) }.commit()
        clearAccountData()
        // Writes this account left unsent at an earlier release come back to its queue (their reset pin still guards them).
        if (uid != null) restoreReleased(uid)
        true
    }

    /**
     * Sign-out of [uid]'s session [session] (captured when the sign-out started): forgets the owner and its data only
     * while that is still the confirmed account and session. Another account (or a new sign-in of the same one) that
     * was confirmed meanwhile keeps everything. Returns true when the owner was released.
     */
    fun releaseOwner(uid: String?, session: String?): Boolean = synchronized(LOCK) {
        if (uid == null || owner() != uid || session() != session) return@synchronized false
        setOwner(null)
    }

    /** This sign-in's session ID (null for an account confirmed before sessions existed). Capture it with the uid. */
    fun session(): String? = app.getSharedPreferences(LEGACY_TODAY, Context.MODE_PRIVATE).getString(SESSION, null)

    fun clearAccountData() {
        synchronized(LOCK) {
            cache.edit().clear().commit()
            // Unsent writes are not deleted with the session: they stay bound to their account, out of the active queue
            // (never shown or sent for another account), until that account signs in again or its data is cleared
            // with the user's agreement (forgetAccount). A deleted account's writes therefore survive the sign-out
            // that follows the deletion until the user answers.
            releaseQueue()
            val edit = config.edit()
            // Saved request results (`journal.*`) stay: they belong to their account and device, and that account settles
            // them before any copy upload when it signs in again (a result may already be applied on the server).
            for ((key, value) in config.all) {
                if (key.startsWith(REMOTE)) { edit.remove(key); continue }
                if (!key.startsWith("w") || value !is String) continue
                // Opacity, sections, the local theme and the web override stay. The override belongs to the account that
                // set it ([WidgetConfig.overrideUid]) and is shown only to that account (see [config]).
                val cleaned = runCatching {
                    WidgetConfig.fromJson(JSONObject(value)).copy(memoId = null, marketHidden = null)
                }.getOrNull()
                if (cleaned == null) edit.remove(key) else edit.putString(key, cleaned.toJson().toString())
            }
            edit.commit()
        }
    }

    /**
     * Account deletion (docs/account-deletion-device-contract.md), after the user agreed: removes everything this
     * install keeps for [uid] — the confirmed account and its session when it is [uid], cached values, queued writes,
     * per-widget selections, the remote-settings mirror and request journal, and widget theme overrides that account
     * set. Opacity, sections and local themes of the placed widgets stay (they are not account data).
     */
    fun forgetAccount(uid: String) {
        synchronized(LOCK) {
            if (owner() == uid) {
                app.getSharedPreferences(LEGACY_TODAY, Context.MODE_PRIVATE).edit().clear().commit()
                clearAccountData()
            }
            val edit = config.edit()
            for ((key, value) in config.all) {
                if (key == "$REMOTE.device.$uid" || key == "$REMOTE.account.$uid" || key == RESET_SEEN + uid) {
                    edit.remove(key)
                } else if (key.startsWith(JOURNAL) && value is String) {
                    val entry = runCatching { AppliedChange.fromJson(JSONObject(value)) }.getOrNull()
                    if (entry?.uid == uid) edit.remove(key)
                } else if (key.startsWith("w") && value is String) {
                    val widget = runCatching { WidgetConfig.fromJson(JSONObject(value)) }.getOrNull() ?: continue
                    if (widget.overrideUid == uid) {
                        edit.putString(key, widget.copy(themeOverride = ThemeChoice(), overrideUid = null).toJson().toString())
                    }
                }
            }
            edit.commit()
            if (!writeState(readQueue().filterNot { it.uid == uid }, readHeld().filterNot { it.action.uid == uid })) throw StoreWriteFailed("forgotten account")
        }
    }

    /**
     * 그뚠 reset generation (docs/account-deletion-device-contract.md 2.2). [resetAt] is the server's (null = never
     * reset). When it is newer than the last one this install applied, [uid]'s server copies (caches, the remote
     * settings mirror, the request journal) go and its queued writes are held (never sent, kept for the 그뚠 question);
     * the generation is recorded; returns true then. An install that never saw a generation cannot tell old work from
     * new, so it holds queued work rather than sending deleted data back; with nothing queued it drops only the caches
     * read before the reset.
     */
    /** The 그뚠 reset generation this install applied for [uid] (null = none). Pinned on queued writes. */
    fun seenReset(uid: String): Long? = config.getLong(RESET_SEEN + uid, 0L).takeIf { it > 0 }

    /**
     * A write found a server reset [resetAt] newer than its pinned generation. When this install has not applied that
     * reset yet, this is [applyGeuttunReset]. When it has (another worker applied it meanwhile), only [uid]'s writes
     * pinned before it leave the queue (held, never sent; see held writes below): writes queued after the reset stay.
     * Returns true when anything was held.
     */
    fun dropBeforeReset(uid: String, resetAt: Long): Boolean = synchronized(LOCK) {
        val seen = seenReset(uid)
        if (seen == null || seen < resetAt) return@synchronized applyGeuttunReset(uid, resetAt)
        holdQueued(resetAt) { it.uid == uid && PendingAction.predates(it.resetGen, resetAt) }
    }

    fun applyGeuttunReset(uid: String, resetAt: Long?): Boolean = synchronized(LOCK) {
        if (resetAt == null) return@synchronized false
        val key = RESET_SEEN + uid
        val seen = config.getLong(key, 0L).takeIf { it > 0 }
        if (seen != null && seen >= resetAt) return@synchronized false
        val queued = pending(uid).isNotEmpty() || journal(uid).isNotEmpty()
        if (seen == null && !queued) {
            // Nothing to drop from the queue, but copies read before the reset still show the deleted data: they go,
            // and the next read fills the widgets from the server. Copies read after it stay.
            val stale = dropCacheBefore(uid, resetAt)
            config.edit().putLong(key, resetAt).commit()
            registerAgain(uid)
            return@synchronized stale
        }
        // Never sent, never deleted without the user's agreement: held for the 그뚠 question (heldSummary, clearHeld).
        holdQueued(resetAt) { it.uid == uid }
        if (owner() == uid) cache.edit().clear().commit()
        val edit = config.edit()
        for ((name, value) in config.all) {
            if (name == "$REMOTE.device.$uid" || name == "$REMOTE.account.$uid") edit.remove(name)
            else if (name.startsWith(JOURNAL) && value is String &&
                runCatching { AppliedChange.fromJson(JSONObject(value)) }.getOrNull()?.uid == uid) edit.remove(name)
        }
        edit.putLong(key, resetAt).commit()
        registerAgain(uid)
        true
    }

    /**
     * The reset removed [uid]'s device entry (`devices/{id}`) and push target (`pushTargets/{id}`) on the server. This
     * install still has them and must write them again now: otherwise its records skip the upload and the
     * registration for up to a week ([DeviceRegistry], [PushRegistration]) and pushes stop reaching it.
     */
    private fun registerAgain(uid: String) {
        DeviceIdentity.forgetRegistrations(app, uid)
        if (owner() == uid) runCatching { WidgetGraph.reregister(app) }
    }

    /** Removes [uid]'s cached values (and their notices) fetched before [resetAt]. Returns true when any went. */
    private fun dropCacheBefore(uid: String, resetAt: Long): Boolean {
        val edit = cache.edit()
        var dropped = false
        for ((name, value) in cache.all) {
            if (!name.startsWith("cache.") || value !is String) continue
            val entry = runCatching { CacheEntry.fromJson(JSONObject(value)) }.getOrNull() ?: continue
            if (entry.uid == uid && entry.fetchedAt < resetAt) {
                edit.remove(name)
                dropped = true
            }
        }
        edit.commit()
        return dropped
    }

    // ---- stage 4 remote settings ------------------------------------------------------------------------------

    /** The device document's theme layer and settingsVersion as last read from (or committed to) the server. */
    fun deviceSettings(uid: String?): DeviceSettings? {
        if (uid == null) return null
        return config.getString("$REMOTE.device.$uid", null)?.let { runCatching { DeviceSettings.fromJson(JSONObject(it)) }.getOrNull() }
    }

    /** The account default theme (`geuttunSettings/theme`) as last read. */
    fun accountTheme(uid: String?): ThemeChoice? {
        if (uid == null) return null
        return config.getString("$REMOTE.account.$uid", null)?.let { runCatching { ThemeChoice.fromJson(JSONObject(it)) }.getOrNull() }
    }

    /**
     * Stores what the server says about the device layer and the account theme, only for the active sign-in. A
     * device layer with an unconfirmed local change ([journal]) is left alone. Returns true when either changed.
     */
    fun putRemoteMirror(uid: String, session: String?, device: DeviceSettings?, account: ThemeChoice?): Boolean = synchronized(LOCK) {
        if (!active(uid, session)) return@synchronized false
        val edit = config.edit()
        var changed = false
        val deviceBusy = journal(uid).any { it.appWidgetId == null }
        if (device != null && !deviceBusy && device != deviceSettings(uid)) {
            edit.putString("$REMOTE.device.$uid", device.toJson().toString())
            changed = true
        }
        val accountChoice = account ?: ThemeChoice()
        if (accountChoice != (accountTheme(uid) ?: ThemeChoice())) {
            edit.putString("$REMOTE.account.$uid", accountChoice.toJson().toString())
            changed = true
        }
        edit.commit()
        changed
    }

    /** Local changes applied for requests whose result has not reached the server yet. */
    fun journal(uid: String?): List<AppliedChange> = config.all.entries
        .filter { it.key.startsWith(JOURNAL) && it.value is String }
        .mapNotNull { runCatching { AppliedChange.fromJson(JSONObject(it.value as String)) }.getOrNull() }
        .filter { it.uid == uid }

    fun journalFor(requestId: String): AppliedChange? =
        config.getString(JOURNAL + requestId, null)?.let { runCatching { AppliedChange.fromJson(JSONObject(it)) }.getOrNull() }

    /**
     * Applies [entry] locally and records it under its request ID in one commit of the same file, so a restart sees
     * both or neither. Only for the sign-in the work started in.
     */
    fun applyLocally(entry: AppliedChange, session: String?): Boolean = synchronized(LOCK) {
        if (!active(entry.uid, session)) return@synchronized false
        val edit = config.edit().putString(JOURNAL + entry.requestId, entry.toJson().toString())
        if (entry.appWidgetId != null) edit.putString("w${entry.appWidgetId}", entry.next.toString())
        else edit.putString("$REMOTE.device.${entry.uid}", entry.next.toString())
        edit.commit()
    }

    /**
     * The server has the result: keep the local change and forget the entry. Like every local write of a run, only for
     * the sign-in that ran it: a late answer to an earlier session leaves the entry to the current one, which settles it
     * from the server's latest state. Returns false when nothing was done.
     */
    fun confirm(entry: AppliedChange, session: String?): Boolean = synchronized(LOCK) {
        if (!active(entry.uid, session)) return@synchronized false
        config.edit().remove(JOURNAL + entry.requestId).commit()
    }

    /**
     * The result was refused (`conflict`) or will not be reported: undo what this request changed and forget the entry.
     * Only fields that still hold the request's value go back; an edit made on the phone after the request was applied
     * (while the result was being sent, or offline) is newer and stays.
     */
    fun revert(entry: AppliedChange, session: String?) {
        synchronized(LOCK) {
            // Checked under the lock that switches accounts: an earlier session never writes into the current one.
            if (!active(entry.uid, session) || !config.contains(JOURNAL + entry.requestId)) return
            val edit = config.edit().remove(JOURNAL + entry.requestId)
            if (entry.previous != null) {
                val key = if (entry.appWidgetId != null) "w${entry.appWidgetId}" else "$REMOTE.device.${entry.uid}"
                val current = config.getString(key, null)?.let { runCatching { JSONObject(it) }.getOrNull() }
                edit.putString(key, undoChange(current, entry.previous, entry.next).toString())
            }
            edit.commit()
        }
    }

    // ---- cache -----------------------------------------------------------------------------------------------

    fun entry(scope: String, uid: String?): CacheEntry? {
        if (uid == null) return null
        val raw = cache.getString("cache.$scope", null) ?: return null
        return runCatching { CacheEntry.fromJson(JSONObject(raw)) }.getOrNull()?.takeIf { it.uid == uid }
    }

    fun putEntry(scope: String, entry: CacheEntry) {
        cache.edit().putString("cache.$scope", entry.toJson().toString()).commit()
    }

    /**
     * Keeps the last good payload and marks it offline or failed. A late failure of another account's read never
     * touches the cache: only the account the dashboard confirmed, and only over its own (or no) entry.
     */
    fun markFailure(scope: String, uid: String, session: String?, offline: Boolean, error: String?) = synchronized(LOCK) {
        val raw = cache.getString("cache.$scope", null)?.let { runCatching { CacheEntry.fromJson(JSONObject(it)) }.getOrNull() }
        if ((raw != null && raw.uid != uid) || !active(uid, session)) return@synchronized
        putEntry(scope, raw?.copy(offline = offline, error = error) ?: CacheEntry(uid, 0, offline, error, null))
    }

    /** What [putRead] did with a read. */
    enum class ReadStore { STORED, SUPERSEDED, CACHED_AFTER_RESET }

    /** The next read start number of [WidgetRepository.refresh] (never reset): of two reads of a scope, the later one wins. */
    fun nextReadTicket(): Long = synchronized(LOCK) {
        val next = config.getLong(READ_TICKET, 0) + 1
        config.edit().putLong(READ_TICKET, next).commit()
        next
    }

    /**
     * Stores a refresh read of [scope] ([entry] carries its start number and the reset generation it started under),
     * checked under the lock that clears the cache on sign-out and on a reset (docs/memo-performance.md 4.4):
     * - SUPERSEDED, not stored: the account or sign-in changed, a 그뚠 reset was applied since the read started (its
     *   answer may predate the reset), or a read that started later is already stored (a slow answer never replaces a
     *   newer one);
     * - CACHED_AFTER_RESET, not stored: an answer from the device's Firestore cache while a reset is applied and this
     *   scope has no server answer from after it yet (the device cache may still hold the deleted data);
     * - STORED.
     */
    fun putRead(scope: String, entry: CacheEntry, session: String?): ReadStore = synchronized(LOCK) {
        if (!active(entry.uid, session) || seenReset(entry.uid) != entry.generation) return@synchronized ReadStore.SUPERSEDED
        val stored = entry(scope, entry.uid)
        if (stored != null && stored.ticket > entry.ticket) return@synchronized ReadStore.SUPERSEDED
        if (entry.offline && entry.generation != null && stored?.generation != entry.generation) {
            return@synchronized ReadStore.CACHED_AFTER_RESET
        }
        putEntry(scope, entry)
        ReadStore.STORED
    }

    /**
     * Stores a read result only if [entry]'s account is still the active one, checked under the same lock that
     * clears the cache on sign-out, so a read that ends just after a sign-out cannot write into the emptied cache.
     */
    fun putIfActive(scope: String, entry: CacheEntry, session: String?): Boolean = synchronized(LOCK) {
        if (!active(entry.uid, session)) return@synchronized false
        putEntry(scope, entry)
        true
    }

    /**
     * True when work that started for [uid] in sign-in [session] may still store: the widgets' account is that uid
     * ([WidgetGraph.account]) and no sign-out or new sign-in happened since. Always called under [LOCK], the lock
     * [setOwner] holds while it switches the owner and clears the cache.
     */
    private fun active(uid: String, session: String?): Boolean = WidgetGraph.uid(app) == uid && session() == session

    /**
     * Read-modify-write of the 관심 종목 snapshot against the value stored at this moment, so a dashboard publish and a
     * list read that overlap never drop each other's quotes or list. Ignored unless [uid] is the confirmed account.
     */
    fun updateMarket(uid: String, session: String?, now: Long, offline: Boolean = false, change: (MarketSnapshot?) -> MarketSnapshot?): Boolean =
        synchronized(LOCK) {
            if (owner() != uid || !active(uid, session)) return@synchronized false
            val next = change(marketSnapshot(uid)) ?: return@synchronized false
            putEntry("market", CacheEntry(uid, now, offline, null, next.toJson()))
            true
        }

    /** The next 관심 종목 list-read start number (see [MarketSnapshot.readTicket]); cleared with the account's cache. */
    fun nextMarketTicket(): Long = synchronized(LOCK) {
        val next = cache.getLong(MARKET_TICKET, 0) + 1
        cache.edit().putLong(MARKET_TICKET, next).commit()
        next
    }

    /** A short message (for example 저장하지 못했어요) shown on the widget for ten minutes. */
    fun putNotice(scope: String, uid: String, text: String, at: Long) {
        cache.edit().putString("notice.$scope", JSONObject().put("uid", uid).put("text", text).put("at", at).toString()).commit()
    }

    fun notice(scope: String, uid: String, now: Long): String? {
        val json = cache.getString("notice.$scope", null)?.let { runCatching { JSONObject(it) }.getOrNull() } ?: return null
        return json.optString("text").takeIf { json.optString("uid") == uid && now - json.optLong("at") in 0..NOTICE_MS }
    }

    fun clearNotice(scope: String) {
        cache.edit().remove("notice.$scope").commit()
    }

    fun todos(uid: String?): List<TodoTask>? =
        entry("todo", uid)?.payload?.optJSONArray("tasks")?.objects()?.map(TodoTask::fromJson)

    fun habitDay(uid: String?): HabitDay? = entry("habit", uid)?.payload?.let(HabitDay::fromJson)

    fun memos(uid: String?): List<MemoNote>? =
        entry("memo", uid)?.payload?.optJSONArray("notes")?.objects()?.map(MemoNote::fromJson)

    /** The 관심 종목 snapshot: the account's watch list and the quotes the dashboard last received. */
    fun marketSnapshot(uid: String?): MarketSnapshot? =
        entry("market", uid)?.payload?.let { runCatching { MarketSnapshot.fromJson(it) }.getOrNull() }

    fun weather(uid: String?): Weather? = entry("weather", uid)?.payload?.let { runCatching { Weather.fromJson(it) }.getOrNull() }

    /**
     * Counts the dashboard published while it was open. Before the first publish under 1.2 this falls back to what
     * the 1.1 TodayWidget stored in `dashboard-today`, so an update installed offline keeps showing today's counts.
     */
    fun publishedSummary(uid: String?, today: String): Pair<SummaryCounts, Long>? {
        val entry = entry("summary", uid) ?: return legacySummary(uid, today)
        val payload = entry.payload ?: return null
        if (payload.optString("date") != today) return null
        return SummaryCounts.fromJson(payload) to entry.fetchedAt
    }

    private fun legacySummary(uid: String?, today: String): Pair<SummaryCounts, Long>? {
        val legacy = app.getSharedPreferences(LEGACY_TODAY, Context.MODE_PRIVATE)
        if (uid == null || legacy.getString("uid", null) != uid || legacy.getString("date", null) != today) return null
        if (!legacy.contains("todoTotal") || !legacy.contains("habitTotal")) return null
        val counts = SummaryCounts(legacy.getInt("todoDone", 0), legacy.getInt("todoTotal", 0), legacy.getInt("habitDone", 0), legacy.getInt("habitTotal", 0))
        return counts to legacy.getLong("updatedAt", 0)
    }

    fun putPublishedSummary(uid: String, date: String, counts: SummaryCounts, at: Long = System.currentTimeMillis()) {
        putEntry("summary", CacheEntry(uid, at, false, null, counts.toJson().put("date", date)))
    }

    // ---- per-widget settings ---------------------------------------------------------------------------------

    fun config(appWidgetId: Int): WidgetConfig {
        val stored = config.getString("w$appWidgetId", null)?.let { runCatching { WidgetConfig.fromJson(JSONObject(it)) }.getOrNull() }
            ?: return WidgetConfig()
        // Another account's web override is neither drawn nor reported.
        return if (stored.themeOverride.isEmpty || stored.overrideUid == owner()) stored
        else stored.copy(themeOverride = ThemeChoice(), overrideUid = null)
    }

    fun hasConfig(appWidgetId: Int) = config.contains("w$appWidgetId")

    fun putConfig(appWidgetId: Int, value: WidgetConfig) {
        config.edit().putString("w$appWidgetId", value.toJson().toString()).commit()
    }

    fun removeConfig(appWidgetId: Int) {
        config.edit().remove("w$appWidgetId").commit()
    }

    // ---- offline queue ---------------------------------------------------------------------------------------

    fun pending(uid: String?): List<PendingAction> =
        if (uid == null) emptyList() else readQueue().filter { it.uid == uid }

    /**
     * Queues a write. A newer toggle of the same item replaces an older unsent one, because a toggle stores the
     * final state rather than a difference.
     */
    fun enqueue(action: PendingAction): PendingAction {
        synchronized(LOCK) {
            // The generation is pinned when the write is queued (docs/account-deletion-device-contract.md 2.2).
            val pinned = if (action.resetGen != null) action else action.copy(resetGen = seenReset(action.uid))
            val list = readQueue().filterNot {
                it.uid == pinned.uid && it.type == pinned.type && pinned.type != PendingAction.TODO_ADD &&
                    pinned.type != PendingAction.MEMO_APPEND && it.target == pinned.target && it.date == pinned.date
            } + pinned
            writeQueue(list)
            return pinned
        }
    }

    fun remove(id: String) = synchronized(LOCK) { writeQueue(readQueue().filterNot { it.id == id }) }

    fun replace(action: PendingAction) = synchronized(LOCK) { writeQueue(readQueue().map { if (it.id == action.id) action else it }) }

    fun allPending(): List<PendingAction> = readQueue()

    private fun readQueue(): List<PendingAction> {
        val raw = queue.getString("actions", null) ?: return emptyList()
        return runCatching { JSONArray(raw).objects().map(PendingAction::fromJson) }.getOrDefault(emptyList())
    }

    private fun writeQueue(list: List<PendingAction>) {
        if (!writeState(list, null)) throw StoreWriteFailed("queue")
    }

    // ---- held writes (docs/account-deletion-device-contract.md 4.2) --------------------------------------------------
    //
    // Unsent writes that must not be sent now but must not be deleted without the user's agreement, bound to their uid:
    // - RELEASE: the account was signed out or replaced; they return to the queue when it signs in again;
    // - RESET: they predate a 그뚠 reset; they are never sent and wait for the 그뚠 question (clearHeld) or forgetAccount.
    // Held writes are never shown on a widget (pending() reads only the active queue).
    //
    // The active queue and the held list live in one SharedPreferences file and every move writes both in one commit
    // ([writeState]): a failed or interrupted write leaves the previous state of both, never a write in neither or in
    // both. Moves skip a write whose ID is already where it goes, so a retry never duplicates one. A failed commit is
    // reported to the caller ([StoreWriteFailed] or false), which then sends nothing.

    data class HeldAction(val action: PendingAction, val reason: String, val resetAt: Long?)

    /** A commit of the widget queue file failed; nothing changed and the caller must not go on as if it had. */
    class StoreWriteFailed(what: String) : java.io.IOException("Could not save the widget $what")

    private fun readHeld(): List<HeldAction> {
        val raw = queue.getString(HELD, null) ?: return emptyList()
        return runCatching {
            JSONArray(raw).objects().map {
                HeldAction(PendingAction.fromJson(it.getJSONObject("action")), it.optString("reason", HELD_RELEASE),
                    if (it.has("resetAt") && !it.isNull("resetAt")) it.getLong("resetAt") else null)
            }
        }.getOrDefault(emptyList())
    }

    /** Writes the active queue and/or the held list in one commit. Returns false when the commit failed. */
    private fun writeState(active: List<PendingAction>?, held: List<HeldAction>?): Boolean {
        if (commitFault?.invoke(if (held == null) "queue" else "held") == true) return false
        val edit = queue.edit()
        if (active != null) edit.putString("actions", JSONArray(active.map { it.toJson() }).toString())
        if (held != null) {
            edit.putString(HELD, JSONArray(held.map {
                JSONObject().put("action", it.action.toJson()).put("reason", it.reason).putOpt("resetAt", it.resetAt)
            }).toString())
        }
        return edit.commit()
    }

    /** [held] plus [adding], skipping any write whose ID is already held (a retried move). */
    private fun withHeld(held: List<HeldAction>, adding: List<HeldAction>): List<HeldAction> {
        val ids = held.map { it.action.id }.toMutableSet()
        return held + adding.filter { ids.add(it.action.id) }
    }

    /** Moves the whole active queue to RELEASE (caller holds [LOCK]). Returns false when nothing could be saved. */
    private fun releaseQueue(): Boolean {
        val queued = readQueue()
        if (queued.isEmpty()) return true
        return writeState(emptyList(), withHeld(readHeld(), queued.map { HeldAction(it, HELD_RELEASE, null) }))
    }

    /** RELEASE writes of [uid] back to the queue, before anything queued since (caller holds [LOCK]). */
    private fun restoreReleased(uid: String): Boolean {
        val held = readHeld()
        val back = held.filter { it.reason == HELD_RELEASE && it.action.uid == uid }
        if (back.isEmpty()) return true
        val queued = readQueue()
        val ids = queued.map { it.id }.toSet()
        return writeState(back.map { it.action }.filterNot { it.id in ids } + queued, held - back.toSet())
    }

    /**
     * Moves the queued (and released) writes matching [which] to RESET for [resetAt], in one commit. Returns true when
     * any moved; throws [StoreWriteFailed] when the commit failed (nothing moved, nothing may be sent).
     */
    private fun holdQueued(resetAt: Long, which: (PendingAction) -> Boolean): Boolean {
        val queued = readQueue()
        val moving = queued.filter(which)
        val held = readHeld()
        val released = held.filter { it.reason == HELD_RELEASE && which(it.action) }
        if (moving.isEmpty() && released.isEmpty()) return false
        val next = withHeld(held - released.toSet(), (moving + released.map { it.action }).map { HeldAction(it, HELD_RESET, resetAt) })
        if (!writeState(queued - moving.toSet(), next)) throw StoreWriteFailed("held writes")
        return true
    }

    /** Unsent writes held for [uid] (both kinds). */
    fun held(uid: String): List<HeldAction> = readHeld().filter { it.action.uid == uid }

    /** Per account: how many writes a 그뚠 reset held and the newest such reset (for the app's 그뚠 question). */
    fun heldSummary(): List<Triple<String, Int, Long>> = readHeld().filter { it.reason == HELD_RESET }
        .groupBy { it.action.uid }.map { (uid, list) -> Triple(uid, list.size, list.maxOf { it.resetAt ?: 0L }) }

    /**
     * A queued write of an account that is not the active one: released to that account instead of deleted, in one
     * commit. Returns false when it could not be saved (it then stays queued and is never sent for another account).
     */
    fun releaseAction(action: PendingAction): Boolean = synchronized(LOCK) {
        writeState(readQueue().filterNot { it.id == action.id }, withHeld(readHeld(), listOf(HeldAction(action, HELD_RELEASE, null))))
    }

    /**
     * The 그뚠 question's [지우기]: the writes resets up to [upTo] (the reset the question showed) held for [uid] go;
     * writes a later reset held stay for their own question. Returns how many went, or -1 when it could not be saved.
     */
    fun clearHeld(uid: String, upTo: Long = Long.MAX_VALUE): Int = synchronized(LOCK) {
        val held = readHeld()
        val gone = held.filter { it.reason == HELD_RESET && it.action.uid == uid && (it.resetAt ?: 0L) <= upTo }
        if (gone.isEmpty()) return@synchronized 0
        if (!writeState(null, held - gone.toSet())) -1 else gone.size
    }

    companion object {
        private const val CACHE = "geuttun-widget-cache"
        private const val CONFIG = "geuttun-widget-config"
        private const val QUEUE = "geuttun-widget-queue"
        /** The 1.1 `TodayWidget` storage. Its `uid` key is the dashboard account and stays where it was. */
        const val LEGACY_TODAY = "dashboard-today"
        private const val SESSION = "session"
        private const val MARKET_TICKET = "market.ticket"
        private const val READ_TICKET = "read.ticket"
        private const val JOURNAL = "journal."
        private const val REMOTE = "remote"
        private const val RESET_SEEN = "geuttunResetSeen."
        private const val HELD = "held"
        /** Test seam: fails the next queue-file commits it answers true for ("queue" or "held"), like a full disk. */
        @Volatile internal var commitFault: ((String) -> Boolean)? = null
        const val HELD_RELEASE = "release"
        const val HELD_RESET = "reset"
        private val LOCK = Any()
        private const val NOTICE_MS = 10 * 60_000L

        fun newId(): String = UUID.randomUUID().toString().replace("-", "")

        /** [current] with each field that went from [previous] to [next] set back, unless it changed again since. */
        internal fun undoChange(current: JSONObject?, previous: JSONObject, next: JSONObject): JSONObject {
            val result = JSONObject((current ?: next).toString())
            val keys = (previous.keys().asSequence() + next.keys().asSequence()).toSet()
            for (key in keys) {
                val after = next.opt(key)?.toString()
                if (previous.opt(key)?.toString() == after || result.opt(key)?.toString() != after) continue
                if (previous.has(key)) result.put(key, previous.get(key)) else result.remove(key)
            }
            return result
        }
    }
}
