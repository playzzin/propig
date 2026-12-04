package com.propig.app.widget

import android.content.Context
import kotlin.coroutines.coroutineContext
import com.google.firebase.FirebaseApp
import com.google.firebase.Timestamp
import com.google.firebase.firestore.FieldPath
import com.google.firebase.firestore.FieldValue
import com.google.firebase.firestore.FirebaseFirestore
import com.google.firebase.firestore.FirebaseFirestoreException
import com.google.firebase.firestore.FirebaseFirestoreException.Code
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.tasks.await
import kotlinx.coroutines.withContext
import org.json.JSONObject
import java.net.HttpURLConnection
import java.net.URL
import java.net.URLEncoder
import java.text.SimpleDateFormat
import java.util.Date
import java.util.Locale
import java.util.TimeZone

/**
 * Reads and writes the same documents and fields as the web, with the native Firebase session.
 * Firestore rules are unchanged: these are the account owner's own `users/{uid}/…` documents.
 */
class FirestoreWidgetSource(private val context: Context) : WidgetDataSource {
    private val db: FirebaseFirestore by lazy {
        FirebaseApp.initializeApp(context)
        FirebaseFirestore.getInstance(FirebaseApp.getInstance(), DATABASE)
    }

    private fun user(uid: String) = db.collection("users").document(uid)

    override suspend fun todos(uid: String): Fetched<List<TodoTask>> {
        val snapshot = timed(READ_TIMEOUT) { user(uid).collection("todoListTasks").get().await() }
        val tasks = snapshot.documents.mapNotNull { doc ->
            val title = doc.getString("title") ?: return@mapNotNull null
            val recurrence = doc.get("recurrence") as? Map<*, *>
            TodoTask(
                id = doc.id, title = title, startDate = doc.getString("startDate").orEmpty(), time = doc.getString("time").orEmpty(),
                mode = recurrence?.get("mode") as? String ?: "once",
                weekdays = (recurrence?.get("weekdays") as? List<*>).orEmpty().mapNotNull { (it as? Number)?.toInt() },
                monthDays = (recurrence?.get("monthDays") as? List<*>).orEmpty().mapNotNull { (it as? Number)?.toInt() },
                dates = (recurrence?.get("dates") as? List<*>).orEmpty().filterIsInstance<String>(),
                completed = (doc.get("completedDates") as? List<*>).orEmpty().filterIsInstance<String>().toSet(),
                createdAt = (doc.get("createdAt") as? Timestamp)?.toDate()?.time ?: 0,
            )
        }
        return Fetched(tasks, snapshot.metadata.isFromCache)
    }

    override suspend fun habits(uid: String, date: String): Fetched<HabitDay> {
        val doc = timed(READ_TIMEOUT) { workspace(uid).get().await() }
        val habits = (doc.get("habits") as? List<*>).orEmpty().mapNotNull { raw ->
            val entry = raw as? Map<*, *> ?: return@mapNotNull null
            val id = (entry["id"] as? String)?.takeIf { it.isNotBlank() } ?: return@mapNotNull null
            HabitDef(id, entry["name"] as? String ?: return@mapNotNull null, (entry["order"] as? Number)?.toInt() ?: 0, entry["mode"] as? String ?: "")
        }
        val records = ((doc.get("records") as? Map<*, *>)?.get(date) as? Map<*, *>).orEmpty()
        val done = habits.filter { WidgetLogic.habitRecordDone(records[it.id] as? Map<*, *>) }.map { it.id }.toSet()
        val checked = habits.filter { (records[it.id] as? Map<*, *>)?.get("checked") == true }.map { it.id }.toSet()
        return Fetched(HabitDay(date, habits, done, checked), doc.metadata.isFromCache)
    }

    override suspend fun memos(uid: String): Fetched<List<MemoNote>> {
        val snapshot = timed(READ_TIMEOUT) { user(uid).collection("stickyNotes").get().await() }
        val notes = snapshot.documents.mapNotNull { doc ->
            if (doc.getBoolean("isArchived") == true) return@mapNotNull null
            val updated = when (val value = doc.get("updatedAt")) {
                is Timestamp -> value.toDate().time
                is Number -> value.toLong()
                else -> 0L
            }
            MemoNote(doc.id, (doc.getString("content") ?: "").take(MEMO_MAX_LENGTH), doc.getBoolean("isPinned") == true,
                doc.getString("memoType") == "checklist", updated)
        }
        return Fetched(notes, snapshot.metadata.isFromCache)
    }

    override suspend fun weather(uid: String, now: Long): Fetched<Weather> {
        // The account's city is the one 그뚠웹 and 그뚠뎃 use (pcWidgetSettings/weather.station).
        val settings = runCatching { timed(READ_TIMEOUT) { user(uid).collection("pcWidgetSettings").document("weather").get().await() } }.getOrNull()
        val station = settings?.getString("station")?.takeIf { it in CITIES } ?: DEFAULT_STATION
        val weather = withContext(Dispatchers.IO) { BrightSky.fetch(station, now) }
        return Fetched(weather, false)
    }

    override suspend fun marketWatchlist(uid: String): Fetched<MarketList> {
        // The same document and rules as the web's useMarketView; only the chosen instrument is read.
        val doc = timed(READ_TIMEOUT) { user(uid).collection("propigStore").document("marketView").get().await() }
        val selected = MarketLogic.instrument(doc.get("instrument") as? Map<*, *>) ?: MarketLogic.INDICES[0]
        // `revision` is raised by every web write of this document (dashboardPreferences.ts); 0 before the first one.
        val revision = (doc.get("revision") as? Number)?.toLong()?.takeIf { it >= 0 } ?: 0L
        return Fetched(MarketList(MarketLogic.watchlist(selected), revision), doc.metadata.isFromCache)
    }

    override suspend fun setTodoDone(uid: String, taskId: String, dateKey: String, done: Boolean) = write {
        val ref = user(uid).collection("todoListTasks").document(taskId)
        val pinned = coroutineContext[ResetGuard]
        db.runTransaction { transaction ->
            guardReset(transaction, uid, pinned)
            if (!transaction.get(ref).exists()) throw PermanentWidgetError("할 일이 삭제되었습니다.")
            transaction.update(ref,
                "completedDates", if (done) FieldValue.arrayUnion(dateKey) else FieldValue.arrayRemove(dateKey),
                "updatedAt", FieldValue.serverTimestamp(),
                GEN, generation(pinned), GEN_AT, FieldValue.serverTimestamp(),
            )
            null
        }.await()
    }

    override suspend fun createTodo(uid: String, taskId: String, title: String, date: String) = write {
        val ref = user(uid).collection("todoListTasks").document(taskId)
        val pinned = coroutineContext[ResetGuard]
        // A retried add after a lost reply must not reset a task another device already changed.
        db.runTransaction { transaction ->
            guardReset(transaction, uid, pinned)
            if (!transaction.get(ref).exists()) {
                transaction.set(ref, mapOf(
                    "title" to title, "note" to "", "categoryId" to "", "startDate" to date, "time" to "",
                    "recurrence" to mapOf("mode" to "once", "weekdays" to emptyList<Int>(), "monthDays" to emptyList<Int>(), "dates" to emptyList<String>()),
                    "completedDates" to emptyList<String>(),
                    "createdAt" to FieldValue.serverTimestamp(), "updatedAt" to FieldValue.serverTimestamp(),
                ) + stamp(pinned))
            }
            null
        }.await()
    }

    override suspend fun setHabitChecked(uid: String, date: String, habitId: String, checked: Boolean) = write {
        // Same field paths as Habits.save and the web, so concurrent edits of other habits are preserved.
        val ref = workspace(uid)
        val pinned = coroutineContext[ResetGuard]
        val now = isoNow()
        db.runTransaction { transaction ->
            guardReset(transaction, uid, pinned)
            transaction.update(ref,
                FieldPath.of("records", date, habitId, "checked"), checked,
                FieldPath.of("records", date, habitId, "updatedAt"), now,
                FieldPath.of("updatedAt"), FieldValue.serverTimestamp(),
                FieldPath.of(GEN), generation(pinned), FieldPath.of(GEN_AT), FieldValue.serverTimestamp(),
            )
            null
        }.await()
    }

    override suspend fun geuttunResetAt(uid: String): Long? {
        val snapshot = timed(READ_TIMEOUT) {
            user(uid).collection("accountState").document("geuttunReset").get(com.google.firebase.firestore.Source.SERVER).await()
        }
        return snapshot.getTimestamp("resetAt")?.toDate()?.time
    }

    override suspend fun appendMemoLine(uid: String, memoId: String, line: String, actionId: String) = write {
        val ref = user(uid).collection("stickyNotes").document(memoId)
        // A receipt per queue entry, committed with the memo, makes a retry after a lost reply a no-op while a
        // second, identical line typed on purpose (another entry) is still added.
        val receipt = user(uid).collection(RECEIPTS).document(actionId)
        val pinned = coroutineContext[ResetGuard]
        db.runTransaction { transaction ->
            guardReset(transaction, uid, pinned)
            // A receipt of kind [DROPPED] is only markDropped's probe: this entry was never applied.
            val applied = transaction.get(receipt)
            if (applied.exists() && applied.getString("kind") != DROPPED) return@runTransaction null
            val snapshot = transaction.get(ref)
            if (!snapshot.exists()) throw PermanentWidgetError("메모가 삭제되었습니다.")
            if (snapshot.getString("memoType") == "checklist" || snapshot.getBoolean("isArchived") == true) {
                throw PermanentWidgetError("이 메모는 앱에서 편집해 주세요.")
            }
            val next = WidgetLogic.appendLine(snapshot.getString("content") ?: "", line) ?: throw PermanentWidgetError("메모가 너무 깁니다.")
            transaction.update(ref, mapOf("content" to next, "updatedAt" to FieldValue.serverTimestamp()) + stamp(pinned))
            transaction.set(receipt, mapOf("kind" to "memo-append", "at" to FieldValue.serverTimestamp()) + stamp(pinned))
            null
        }.await()
    }

    override suspend fun markDropped(uid: String, actionId: String): Boolean {
        val receipt = user(uid).collection(RECEIPTS).document(actionId)
        val pinned = coroutineContext[ResetGuard]
        return try {
            // A transaction, not a set: it needs the server now and never waits in the SDK's offline queue.
            timed(WRITE_TIMEOUT) {
                db.runTransaction { transaction ->
                    transaction.set(receipt, mapOf("kind" to DROPPED, "at" to FieldValue.serverTimestamp()) + stamp(pinned))
                    null
                }.await()
            }
            true
        } catch (error: FirebaseFirestoreException) {
            if (error.code == Code.PERMISSION_DENIED) false else throw error
        }
    }

    private fun workspace(uid: String) = user(uid).collection("habitTracker").document("workspace")

    /**
     * The reset generation a write carries (docs/account-deletion-device-contract.md 4.2 '서버의 세대 확인'): the one pinned on
     * the queued write, 0 when it was queued before any reset. firestore.rules (geuttunGenCurrent) refuses it unless it is
     * the account's current one; [GEN_AT] is this write's server time, so a partial update cannot inherit an old [GEN].
     */
    private fun generation(guard: ResetGuard?): Long = guard?.pinned ?: 0L

    private fun stamp(guard: ResetGuard?): Map<String, Any> = mapOf(GEN to generation(guard), GEN_AT to FieldValue.serverTimestamp())

    /**
     * Inside a write's transaction: refuses the write when the server's 그뚠 reset is newer than the generation pinned on
     * the queued write ([ResetGuard]); the read joins the transaction, so a reset committed after it aborts the commit.
     * Writes without a guard (none today) are not checked.
     */
    private fun guardReset(transaction: com.google.firebase.firestore.Transaction, uid: String, guard: ResetGuard?) {
        if (guard == null) return
        val resetAt = transaction.get(user(uid).collection("accountState").document("geuttunReset"))
            .getTimestamp("resetAt")?.toDate()?.time
        if (PendingAction.predates(guard.pinned, resetAt)) throw GeuttunResetPending(resetAt!!)
    }

    private suspend fun write(block: suspend () -> Unit) {
        try {
            timed(WRITE_TIMEOUT) { block() }
        } catch (error: FirebaseFirestoreException) {
            (error.cause as? GeuttunResetPending)?.let { throw it }
            (error.cause as? PermanentWidgetError)?.let { throw it }
            if (error.code in PERMANENT) throw PermanentWidgetError(error.message ?: error.code.name)
            throw error
        }
    }

    companion object {
        const val GEN = "geuttunGen"
        const val GEN_AT = "geuttunGenAt"
        const val DATABASE = "pppp"
        /** `users/{uid}/geuttunWidgetReceipts/{actionId}`: applied widget memo appends (kind and time only). */
        const val RECEIPTS = "geuttunWidgetReceipts"
        /** Receipt kind of [markDropped]: the entry was dropped, not applied. */
        const val DROPPED = "dropped"
        private const val READ_TIMEOUT = 20_000L
        private const val WRITE_TIMEOUT = 20_000L
        private val PERMANENT = setOf(Code.PERMISSION_DENIED, Code.NOT_FOUND, Code.INVALID_ARGUMENT, Code.OUT_OF_RANGE, Code.FAILED_PRECONDITION)

        /** The 9 forecast cities of src/app/propig/pc-widgets/forecast.ts. */
        val CITIES = linkedMapOf(
            "47108" to "서울", "47153" to "부산", "47143" to "대구", "47133" to "대전", "47156" to "광주",
            "47152" to "울산", "47105" to "강릉", "47146" to "전주", "47182" to "제주",
        )
        const val DEFAULT_STATION = "47108"

        fun isoNow(): String = SimpleDateFormat("yyyy-MM-dd'T'HH:mm:ss.SSS'Z'", Locale.ROOT)
            .apply { timeZone = TimeZone.getTimeZone("UTC") }.format(Date())
    }
}

/** The free, keyless DWD forecast API the web and 그뚠뎃 already use (no account key, no cost). */
object BrightSky {
    private const val HOUR = 3_600_000L

    fun url(station: String, now: Long): String {
        val day = SimpleDateFormat("yyyy-MM-dd", Locale.ROOT).apply { timeZone = TimeZone.getTimeZone("Asia/Seoul") }
        val end = day.format(Date(now + 2 * 86_400_000L)) + "T23:00:00+09:00"
        fun q(value: String) = URLEncoder.encode(value, "UTF-8")
        return "https://api.brightsky.dev/weather?wmo_station_id=${q(station)}&date=${q(day.format(Date(now)))}" +
            "&last_date=${q(end)}&tz=${q("Asia/Seoul")}&units=dwd"
    }

    fun fetch(station: String, now: Long): Weather {
        val connection = URL(url(station, now)).openConnection() as HttpURLConnection
        try {
            connection.connectTimeout = 10_000
            connection.readTimeout = 15_000
            connection.setRequestProperty("Accept", "application/json")
            if (connection.responseCode != 200) throw java.io.IOException("weather ${connection.responseCode}")
            val body = connection.inputStream.bufferedReader().use { it.readText() }
            return parse(JSONObject(body), station, now)
        } finally {
            connection.disconnect()
        }
    }

    /** Port of `parseForecast`: keep the station's forecast rows only, sorted by time. */
    fun parse(payload: JSONObject, station: String, now: Long): Weather {
        val sources = payload.optJSONArray("sources").objects()
            .filter { it.optString("wmo_station_id") == station && it.optString("observation_type") == "forecast" && it.has("id") }
            .map { it.optInt("id") }.toSet()
        val format = SimpleDateFormat("yyyy-MM-dd'T'HH:mm:ssXXX", Locale.ROOT)
        val hours = payload.optJSONArray("weather").objects().take(192).mapNotNull { row ->
            if (row.optInt("source_id", -1) !in sources) return@mapNotNull null
            val time = runCatching { format.parse(row.optString("timestamp"))?.time }.getOrNull() ?: return@mapNotNull null
            val temperature = if (row.isNull("temperature")) null else row.optDouble("temperature").takeIf { it in -100.0..100.0 }
            val rain = listOf("precipitation_probability", "precipitation_probability_6h")
                .mapNotNull { key -> if (row.isNull(key)) null else row.optInt(key, -1).takeIf { it in 0..100 } }.maxOrNull()
            val icon = row.optString("icon").takeIf { !row.isNull("icon") && it.isNotEmpty() }
            if (temperature == null && icon == null && rain == null) null else WeatherHour(time, temperature, icon, rain)
        }.sortedBy { it.time }
        if (hours.isEmpty() || hours.last().time < now - HOUR) throw java.io.IOException("해당 지역의 예보가 없습니다.")
        return Weather(station, FirestoreWidgetSource.CITIES[station] ?: station, hours)
    }
}
