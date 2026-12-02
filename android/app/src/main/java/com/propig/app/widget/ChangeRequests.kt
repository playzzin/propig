package com.propig.app.widget

import android.content.Context
import android.util.Log
import com.google.firebase.Timestamp
import com.google.firebase.firestore.FieldValue
import com.google.firebase.firestore.FirebaseFirestore
import com.google.firebase.firestore.FirebaseFirestoreException
import com.google.firebase.firestore.Source
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import kotlinx.coroutines.tasks.await
import org.json.JSONObject

// Stage 4: 그뚠앱 applies the change requests the web control tower sends to this device.
// Contract: docs/geuttun-3device-widget-plan.md (변경 요청, 기기 쪽 의무); web helpers: src/lib/geuttunChangeRequests.ts.

/** The device document's theme layer and the version device requests compare against (missing = 0). */
data class DeviceSettings(val settingsVersion: Long, val choice: ThemeChoice) {
    fun toJson(): JSONObject = JSONObject().put("settingsVersion", settingsVersion).put("choice", choice.toJson())

    companion object {
        fun fromJson(json: JSONObject) = DeviceSettings(json.optLong("settingsVersion"), ThemeChoice.fromJson(json.optJSONObject("choice")))
    }
}

/** A `users/{uid}/devices/{deviceId}/changeRequests/{id}` document (schemaVersion 2). */
data class ChangeRequest(
    val id: String,
    val target: String,
    val widgetId: String?,
    val baseVersion: Long,
    val changes: Map<String, Any?>,
    val status: String,
    val requestedAt: Long?,
) {
    val isWidget get() = target == WIDGET

    /** Only pending requests expire (7 days after the server's requestedAt). A started one is always finished. */
    fun expired(now: Long) = status == PENDING && requestedAt != null && now >= requestedAt + TTL_MS

    companion object {
        const val WIDGET = "widget"
        const val DEVICE = "device"
        const val PENDING = "pending"
        const val APPLYING = "applying"
        const val TTL_MS = 7 * 24 * 3_600_000L
        const val DETAIL_MAX = 200
        private val WIDGET_ID = Regex("^android-(\\d{1,10})$")

        /** The launcher's appWidgetId behind an Android widget copy ID (`android-<appWidgetId>`). */
        fun appWidgetId(widgetId: String?): Int? = widgetId?.let { WIDGET_ID.matchEntire(it) }?.groupValues?.get(1)?.toIntOrNull()
    }
}

/**
 * A request applied locally whose result may not have reached the server yet. Stored under the request ID in the
 * same commit as the local change ([WidgetStore.applyLocally]); after a restart the loop sends the result from it.
 * [previous] restores the widget or device layer if the server refuses (`conflict`).
 */
data class AppliedChange(
    val requestId: String,
    val uid: String,
    val widgetId: String?,
    val appWidgetId: Int?,
    val baseVersion: Long,
    val previous: JSONObject?,
    val next: JSONObject,
    /** The device entry it belongs to; with [uid] it survives sign-outs until that account settles it. */
    val deviceId: String? = null,
) {
    fun toJson(): JSONObject = JSONObject().put("requestId", requestId).put("uid", uid).putOpt("widgetId", widgetId)
        .putOpt("appWidgetId", appWidgetId).put("baseVersion", baseVersion).putOpt("previous", previous).put("next", next)
        .putOpt("deviceId", deviceId)

    companion object {
        fun fromJson(json: JSONObject) = AppliedChange(
            json.getString("requestId"), json.getString("uid"), json.optString("widgetId").ifEmpty { null },
            if (json.has("appWidgetId")) json.getInt("appWidgetId") else null, json.getLong("baseVersion"),
            json.optJSONObject("previous"), json.getJSONObject("next"), json.optString("deviceId").ifEmpty { null },
        )
    }
}

/** What to do with a request: apply this result, or reject with a contract reason. */
sealed interface Decision<out T> {
    data class Apply<T>(val next: T) : Decision<T>
    data class Reject(val reason: String, val detail: String) : Decision<Nothing>
}

/** Pure checks of a request against what Android can apply (unit tested; same rules as `androidWidgetChangeProblem`). */
object ChangeEvaluator {
    const val UNSUPPORTED = "unsupported"
    const val INVALID = "invalid"
    const val CONFLICT = "conflict"

    fun widget(kind: WidgetKind?, current: WidgetConfig, changes: Map<String, Any?>): Decision<WidgetConfig> {
        if (changes.isEmpty()) return Decision.Reject(INVALID, "바꿀 항목이 없습니다.")
        val unsupported = changes.keys.filterNot { it in AndroidWidgetContract.WIDGET_KEYS }
        if (unsupported.isNotEmpty()) {
            return Decision.Reject(UNSUPPORTED, "Android 위젯의 위치·크기는 홈 화면에서 정합니다: ${unsupported.sorted().joinToString(", ")}")
        }
        if (kind == null) return Decision.Reject(INVALID, "이 기기에 없는 위젯입니다.")
        var next = current
        if ("opacity" in changes) {
            val value = changes["opacity"]
            val opacity = (value as? Number)?.takeIf { it.toDouble() == Math.floor(it.toDouble()) }?.toLong()
                ?: return Decision.Reject(INVALID, "불투명도는 정수여야 합니다.")
            if (opacity !in AndroidWidgetContract.MIN_OPACITY..AndroidWidgetContract.MAX_OPACITY) {
                return Decision.Reject(INVALID, AndroidWidgetContract.OPACITY_DETAIL)
            }
            next = next.copy(opacity = opacity.toInt())
        }
        if ("items" in changes) {
            val vocabulary = AndroidWidgetContract.items(kind)
            val list = changes["items"] as? List<*>
            val items = list?.filterIsInstance<String>()
            if (list == null || items!!.size != list.size || items.toSet().size != items.size || items.any { it !in vocabulary }) {
                val allowed = if (vocabulary.isEmpty()) "이 위젯은 고를 표시 항목이 없습니다." else "표시 항목은 ${vocabulary.joinToString(", ")}만 됩니다."
                return Decision.Reject(INVALID, allowed)
            }
            next = next.copy(items = vocabulary.filter { it in items })
        }
        if ("themeOverride" in changes) {
            val change = changes["themeOverride"]
            val override = ThemeRules.applyChange(current.themeOverride, change)
                ?: return Decision.Reject(INVALID, "알 수 없는 테마나 강조색입니다.")
            if (override.incompatible) return Decision.Reject(INVALID, "이 테마에서 쓸 수 없는 강조색입니다.")
            next = next.copy(themeOverride = override)
            // A theme chosen on the web is the newest explicit choice: it replaces the phone's own colours. The
            // settings screen can switch back to 휴대폰 배경색.
            if ((change as? Map<*, *>)?.get("theme") != null) next = next.copy(theme = WidgetTheme.TOKEN)
        }
        return Decision.Apply(next)
    }

    fun device(current: ThemeChoice, changes: Map<String, Any?>): Decision<ThemeChoice> {
        if (changes.isEmpty()) return Decision.Reject(INVALID, "바꿀 항목이 없습니다.")
        if (changes.keys.any { it in AndroidWidgetContract.PRESET_KEYS }) return Decision.Reject(UNSUPPORTED, "조합은 Windows 기기에만 적용됩니다.")
        if (changes.keys.any { it !in AndroidWidgetContract.DEVICE_KEYS }) return Decision.Reject(INVALID, "알 수 없는 기기 설정입니다.")
        val next = ThemeRules.applyChange(current, changes, nullClears = false)
            ?: return Decision.Reject(INVALID, "알 수 없는 테마나 강조색입니다.")
        if (next.incompatible) return Decision.Reject(INVALID, "이 테마에서 쓸 수 없는 강조색입니다.")
        return Decision.Apply(next)
    }
}

sealed interface StartResult {
    data class Started(val request: ChangeRequest) : StartResult
    data object Expired : StartResult
    /** Already finished, replaced, missing or not schemaVersion 2: nothing to do. */
    data class Closed(val status: String?) : StartResult
}

sealed interface CommitResult {
    data object Applied : CommitResult
    /** The request was already applied with this result (an earlier commit whose reply was lost). */
    data object AlreadyApplied : CommitResult
    /** The target is no longer at baseVersion. */
    data object Conflict : CommitResult
    data class Closed(val status: String?) : CommitResult
}

/** Firestore operations of the apply loop. [FirestoreSettingsBackend] in the app, a fake in unit tests. */
interface SettingsBackend {
    /** Null when the device document does not exist (not registered yet, or removed on the web). */
    suspend fun device(uid: String, deviceId: String): DeviceSettings?
    suspend fun accountTheme(uid: String): ThemeChoice?
    /** Pending and applying schemaVersion 2 requests, oldest `requestedAt` first. */
    suspend fun openRequests(uid: String, deviceId: String): List<ChangeRequest>
    /** The widget copy's `version`, or null when there is no copy. */
    suspend fun widgetVersion(uid: String, deviceId: String, widgetId: String): Long?
    /** pending → applying (or expired past 7 days); an applying request is returned as started again. */
    suspend fun start(uid: String, deviceId: String, requestId: String, now: Long): StartResult
    suspend fun reject(uid: String, deviceId: String, requestId: String, reason: String, detail: String?): Boolean
    /** One conditional commit: the widget copy at baseVersion + 1 and the request `applied`. */
    suspend fun commitWidget(uid: String, deviceId: String, request: AppliedChange, copy: Map<String, Any?>): CommitResult
    /** One conditional commit: the device layer at settingsVersion baseVersion + 1 and the request `applied`. */
    suspend fun commitDevice(uid: String, deviceId: String, request: AppliedChange, next: ThemeChoice): CommitResult
}

/** Serialises the device's own Firestore uploads: widget copy sync and request results never interleave. */
object RemoteSync {
    val mutex = Mutex()
}

/**
 * The apply loop. Runs on a `settings` push, the periodic refresh, app and widget start, sign-in and reconnect
 * ([WidgetWork.settings]). Returns true when it should run again (network error).
 */
object ChangeApplier {
    private const val TAG = "GeuttunSettings"

    /** Result of one run, for logs and checks. */
    data class Report(val applied: List<String> = emptyList(), val rejected: Map<String, String> = emptyMap(), val retry: Boolean = false)

    suspend fun run(context: Context): Report = RemoteSync.mutex.withLock { runLocked(context.applicationContext) }

    private suspend fun runLocked(app: Context): Report {
        val store = WidgetStore(app)
        val uid = WidgetGraph.uid(app) ?: return Report()
        val session = store.session()
        val deviceId = DeviceIdentity.existing(app, uid) ?: return Report()
        val backend = WidgetGraph.settings(app)
        val applied = mutableListOf<String>()
        val rejected = mutableMapOf<String, String>()
        val redraw = mutableSetOf<WidgetKind>()
        fun stillActive() = WidgetGraph.uid(app) == uid && store.session() == session
        try {
            /**
             * Mirrors the server's device layer (settingsVersion, theme, accent) and the account theme. It runs again after
             * saved results are settled and at the end, so a device request is always compared with the server's version,
             * never with a mirror emptied by a sign-out or left at a refused result.
             */
            suspend fun mirror(): Boolean {
                val device = backend.device(uid, deviceId) ?: return false
                if (store.putRemoteMirror(uid, session, device, backend.accountTheme(uid))) redraw += WidgetKind.entries
                return true
            }
            if (!mirror()) return Report()
            fun record(id: String, outcome: Outcome?) {
                when (outcome) {
                    is Outcome.Applied -> { applied += id; redraw += outcome.kinds }
                    is Outcome.Rejected -> { rejected[id] = outcome.reason; redraw += outcome.kinds }
                    null -> Unit
                }
            }
            // 1. Results saved earlier (a restart, a lost reply, signing in again) are settled before any upload, so the
            //    copy sync can never replace an applied result with older local values.
            val settled = mutableSetOf<String>()
            for (entry in store.journal(uid).filter { it.deviceId == null || it.deviceId == deviceId }) {
                if (!stillActive()) break
                settled += entry.requestId
                val resumed = ChangeRequest(entry.requestId, if (entry.appWidgetId == null) ChangeRequest.DEVICE else ChangeRequest.WIDGET,
                    entry.widgetId, entry.baseVersion, emptyMap(), ChangeRequest.APPLYING, null)
                record(entry.requestId, process(app, store, backend, uid, session, deviceId, resumed, ::stillActive))
            }
            if (!stillActive()) return Report(applied, rejected, retry = false)
            if (settled.isNotEmpty()) mirror()
            // 2. Local edits not uploaded yet go up first, so a request based on an older copy becomes a real conflict.
            //    While the upload fails, requests stay pending and the run is retried.
            if (!WidgetGraph.syncWidgets(app)) return Report(applied, rejected, retry = true)
            // 3. Open requests, oldest first.
            for (request in backend.openRequests(uid, deviceId)) {
                if (!stillActive()) break
                if (request.id in settled) continue
                val outcome = process(app, store, backend, uid, session, deviceId, request, ::stillActive) ?: continue
                when (outcome) {
                    is Outcome.Applied -> { applied += request.id; redraw += outcome.kinds }
                    is Outcome.Rejected -> { rejected[request.id] = outcome.reason; redraw += outcome.kinds }
                }
            }
            if (stillActive() && (applied.isNotEmpty() || rejected.isNotEmpty())) mirror()
            return Report(applied, rejected, retry = false)
        } catch (error: CancellationException) {
            throw error
        } catch (error: Exception) {
            Log.w(TAG, "Settings apply stopped: ${error.javaClass.simpleName}")
            return Report(applied, rejected, retry = true)
        } finally {
            if (redraw.isNotEmpty()) WidgetUpdater.update(app, redraw)
        }
    }

    private sealed interface Outcome {
        val kinds: Set<WidgetKind>
        data class Applied(override val kinds: Set<WidgetKind>) : Outcome
        data class Rejected(val reason: String, override val kinds: Set<WidgetKind>) : Outcome
    }

    private suspend fun process(
        app: Context, store: WidgetStore, backend: SettingsBackend, uid: String, session: String?, deviceId: String, open: ChangeRequest,
        stillActive: () -> Boolean,
    ): Outcome? {
        val request = when (val started = backend.start(uid, deviceId, open.id, WidgetGraph.clock())) {
            is StartResult.Started -> started.request
            StartResult.Expired -> return Outcome.Rejected("expired", emptySet())
            is StartResult.Closed -> {
                // Finished meanwhile (for example applied by an earlier run whose reply was lost): settle the entry.
                store.journalFor(open.id)?.let { if (started.status == "applied") store.confirm(it, session) else store.revert(it, session) }
                return null
            }
        }
        val kinds = kindsOf(app, request)
        // Resumed after a restart or a dropped connection: send the saved result.
        store.journalFor(request.id)?.takeIf { it.uid == uid }?.let { return send(app, store, backend, uid, session, deviceId, request, it, kinds, stillActive) }

        val decision: Decision<JSONObject> = if (request.isWidget) {
            val appWidgetId = ChangeRequest.appWidgetId(request.widgetId)
            val instance = appWidgetId?.let { id -> WidgetGraph.instances(app).firstOrNull { it.appWidgetId == id } }
            when (val version = request.widgetId?.let { backend.widgetVersion(uid, deviceId, it) }) {
                null -> Decision.Reject(ChangeEvaluator.INVALID, "이 기기에 없는 위젯입니다.")
                request.baseVersion -> when (val result = ChangeEvaluator.widget(instance?.kind, store.config(appWidgetId ?: -1), request.changes)) {
                    is Decision.Apply -> Decision.Apply(result.next.copy(overrideUid = uid).toJson())
                    is Decision.Reject -> result
                }
                else -> if (request.changes.keys.any { it !in AndroidWidgetContract.WIDGET_KEYS }) {
                    ChangeEvaluator.widget(null, WidgetConfig(), request.changes) as Decision.Reject
                } else Decision.Reject(ChangeEvaluator.CONFLICT, "기기의 위젯이 그 사이 바뀌었습니다(버전 $version).")
            }
        } else {
            val current = store.deviceSettings(uid) ?: DeviceSettings(0, ThemeChoice())
            when {
                request.changes.keys.any { it in AndroidWidgetContract.PRESET_KEYS } -> ChangeEvaluator.device(current.choice, request.changes) as Decision.Reject
                current.settingsVersion != request.baseVersion ->
                    Decision.Reject(ChangeEvaluator.CONFLICT, "기기 설정이 그 사이 바뀌었습니다(버전 ${current.settingsVersion}).")
                else -> when (val result = ChangeEvaluator.device(current.choice, request.changes)) {
                    is Decision.Apply -> Decision.Apply(DeviceSettings(request.baseVersion + 1, result.next).toJson())
                    is Decision.Reject -> result
                }
            }
        }
        if (decision is Decision.Reject) {
            backend.reject(uid, deviceId, request.id, decision.reason, decision.detail.take(ChangeRequest.DETAIL_MAX))
            return Outcome.Rejected(decision.reason, emptySet())
        }
        val next = (decision as Decision.Apply).next
        val appWidgetId = if (request.isWidget) ChangeRequest.appWidgetId(request.widgetId) else null
        val previous = if (appWidgetId != null) store.config(appWidgetId).toJson()
        else (store.deviceSettings(uid) ?: DeviceSettings(request.baseVersion, ThemeChoice())).toJson()
        val entry = AppliedChange(request.id, uid, request.widgetId, appWidgetId, request.baseVersion, previous, next, deviceId)
        // Saved with the local change; stops if the account or sign-in changed since the run started.
        if (!store.applyLocally(entry, session)) return null
        WidgetUpdater.update(app, kinds)
        return send(app, store, backend, uid, session, deviceId, request, entry, kinds, stillActive)
    }

    private suspend fun send(
        app: Context, store: WidgetStore, backend: SettingsBackend, uid: String, session: String?, deviceId: String,
        request: ChangeRequest, entry: AppliedChange, kinds: Set<WidgetKind>, stillActive: () -> Boolean,
    ): Outcome? {
        // Signed out (or in again) since the run started: the local change was undone with the account data. The
        // request stays applying; the next sign-in of this account applies it again from the start.
        if (!stillActive() || store.journalFor(entry.requestId) == null) return null
        val result = if (entry.appWidgetId != null) {
            val instance = WidgetGraph.instances(app).firstOrNull { it.appWidgetId == entry.appWidgetId }
            if (instance == null) {
                // The widget was removed before the result went out: nothing to report as applied.
                store.revert(entry, session)
                backend.reject(uid, deviceId, request.id, ChangeEvaluator.INVALID, "이 기기에 없는 위젯입니다.")
                return Outcome.Rejected(ChangeEvaluator.INVALID, kinds)
            }
            val config = WidgetConfig.fromJson(entry.next)
            backend.commitWidget(uid, deviceId, entry, instance.copy(config = config).fields(entry.baseVersion + 1))
        } else {
            backend.commitDevice(uid, deviceId, entry, DeviceSettings.fromJson(entry.next).choice)
        }
        return when (result) {
            CommitResult.Applied, CommitResult.AlreadyApplied -> {
                store.confirm(entry, session)
                Outcome.Applied(kinds)
            }
            CommitResult.Conflict -> {
                store.revert(entry, session)
                backend.reject(uid, deviceId, request.id, ChangeEvaluator.CONFLICT, "기기의 설정이 그 사이 바뀌었습니다.")
                Outcome.Rejected(ChangeEvaluator.CONFLICT, kinds)
            }
            is CommitResult.Closed -> {
                store.revert(entry, session)
                Outcome.Rejected(result.status ?: "closed", kinds)
            }
        }
    }

    private fun kindsOf(app: Context, request: ChangeRequest): Set<WidgetKind> =
        if (!request.isWidget) WidgetKind.entries.toSet()
        else ChangeRequest.appWidgetId(request.widgetId)?.let { kindsOf(app, it) } ?: emptySet()

    /** The widget's kind, or every kind for a device-level change (null). */
    private fun kindsOf(app: Context, appWidgetId: Int?): Set<WidgetKind> =
        if (appWidgetId == null) WidgetKind.entries.toSet()
        else setOfNotNull(WidgetGraph.instances(app).firstOrNull { it.appWidgetId == appWidgetId }?.kind)
}

/** The apply loop's Firestore calls in the `pppp` database, each a server read or a transaction. */
class FirestoreSettingsBackend : SettingsBackend {
    private val db get() = WidgetGraph.firestore()
    private fun deviceRef(uid: String, deviceId: String) = db.collection("users").document(uid).collection("devices").document(deviceId)
    private fun requestRef(uid: String, deviceId: String, id: String) = deviceRef(uid, deviceId).collection("changeRequests").document(id)

    override suspend fun device(uid: String, deviceId: String): DeviceSettings? = timed(TIMEOUT) {
        val snapshot = deviceRef(uid, deviceId).get(Source.SERVER).await()
        if (!snapshot.exists() || snapshot.getString("kind") != "android") null
        else DeviceSettings(snapshot.getLong("settingsVersion") ?: 0, ThemeChoice.read(snapshot.get("theme"), snapshot.get("accent")))
    }

    override suspend fun accountTheme(uid: String): ThemeChoice? = timed(TIMEOUT) {
        val snapshot = db.collection("users").document(uid).collection("geuttunSettings").document("theme").get(Source.SERVER).await()
        if (snapshot.exists()) ThemeChoice.read(snapshot.get("theme"), snapshot.get("accent")) else null
    }

    override suspend fun openRequests(uid: String, deviceId: String): List<ChangeRequest> = timed(TIMEOUT) {
        // An `in` filter on one field needs no composite index; the order is applied here.
        deviceRef(uid, deviceId).collection("changeRequests").whereIn("status", listOf(ChangeRequest.PENDING, ChangeRequest.APPLYING))
            .get(Source.SERVER).await().documents
            .mapNotNull { read(it.id, it.data ?: return@mapNotNull null) }
            .sortedWith(compareBy(nullsLast()) { it.requestedAt })
    }

    override suspend fun widgetVersion(uid: String, deviceId: String, widgetId: String): Long? = timed(TIMEOUT) {
        deviceRef(uid, deviceId).collection("widgets").document(widgetId).get(Source.SERVER).await().getLong("version")
    }

    override suspend fun start(uid: String, deviceId: String, requestId: String, now: Long): StartResult = raced {
        val ref = requestRef(uid, deviceId, requestId)
        db.runTransaction { tx ->
            val snapshot = tx.get(ref)
            val record = snapshot.data?.let { read(snapshot.id, it) } ?: return@runTransaction StartResult.Closed(snapshot.getString("status"))
            when {
                record.status == ChangeRequest.APPLYING -> StartResult.Started(record)
                record.status != ChangeRequest.PENDING -> StartResult.Closed(record.status)
                record.expired(now) -> {
                    tx.update(ref, mapOf("status" to "expired", "reason" to "expired", "resolvedAt" to FieldValue.serverTimestamp()))
                    StartResult.Expired
                }
                else -> {
                    tx.update(ref, mapOf("status" to ChangeRequest.APPLYING, "startedAt" to FieldValue.serverTimestamp()))
                    StartResult.Started(record.copy(status = ChangeRequest.APPLYING))
                }
            }
        }.await()
    }

    override suspend fun reject(uid: String, deviceId: String, requestId: String, reason: String, detail: String?): Boolean = raced {
        val ref = requestRef(uid, deviceId, requestId)
        db.runTransaction { tx ->
            val status = tx.get(ref).getString("status")
            if (status != ChangeRequest.PENDING && status != ChangeRequest.APPLYING) return@runTransaction false
            tx.update(ref, buildMap<String, Any> {
                put("status", "rejected"); put("reason", reason); put("resolvedAt", FieldValue.serverTimestamp())
                detail?.trim()?.take(ChangeRequest.DETAIL_MAX)?.takeIf { it.isNotEmpty() }?.let { put("reasonDetail", it) }
            })
            true
        }.await()
    }

    override suspend fun commitWidget(uid: String, deviceId: String, request: AppliedChange, copy: Map<String, Any?>): CommitResult = raced {
        val requestRef = requestRef(uid, deviceId, request.requestId)
        val widgetRef = deviceRef(uid, deviceId).collection("widgets").document(request.widgetId!!)
        db.runTransaction { tx ->
            val current = tx.get(requestRef)
            val widget = tx.get(widgetRef)
            settled(current, request)?.let { return@runTransaction it }
            if (widget.getLong("version") != request.baseVersion) return@runTransaction CommitResult.Conflict
            tx.set(widgetRef, copy)
            tx.update(requestRef, applied(request))
            CommitResult.Applied
        }.await()
    }

    override suspend fun commitDevice(uid: String, deviceId: String, request: AppliedChange, next: ThemeChoice): CommitResult = raced {
        val requestRef = requestRef(uid, deviceId, request.requestId)
        val deviceRef = deviceRef(uid, deviceId)
        db.runTransaction { tx ->
            val current = tx.get(requestRef)
            val device = tx.get(deviceRef)
            settled(current, request)?.let { return@runTransaction it }
            if ((device.getLong("settingsVersion") ?: 0) != request.baseVersion) return@runTransaction CommitResult.Conflict
            // Only this device's own fields, like the other writers (updateMask): the rest of the document stays.
            tx.update(deviceRef, mapOf(
                "settingsVersion" to request.baseVersion + 1,
                "theme" to (next.theme ?: FieldValue.delete()),
                "accent" to (next.accent ?: FieldValue.delete()),
                "lastSeenAt" to FieldValue.serverTimestamp(),
            ))
            tx.update(requestRef, applied(request))
            CommitResult.Applied
        }.await()
    }

    /** The request is no longer applying: done if it already carries this result, otherwise closed. */
    private fun settled(snapshot: com.google.firebase.firestore.DocumentSnapshot, request: AppliedChange): CommitResult? {
        val status = snapshot.getString("status")
        if (status == ChangeRequest.APPLYING) return null
        return if (status == "applied" && snapshot.getLong("appliedVersion") == request.baseVersion + 1) CommitResult.AlreadyApplied
        else CommitResult.Closed(status)
    }

    private fun applied(request: AppliedChange) =
        mapOf("status" to "applied", "appliedVersion" to request.baseVersion + 1, "resolvedAt" to FieldValue.serverTimestamp())

    /**
     * When the web and this device write the same request at once, the loser's commit is checked by the rules against
     * the winner's state and fails with permission-denied. Running the transaction again reads the new state
     * (`retryAfterRace` in the web helpers).
     */
    private suspend fun <T> raced(block: suspend () -> T): T {
        var attempt = 1
        while (true) {
            try {
                return timed(TIMEOUT) { block() }
            } catch (error: FirebaseFirestoreException) {
                if (error.code != FirebaseFirestoreException.Code.PERMISSION_DENIED || attempt >= 3) throw error
                attempt++
            }
        }
    }

    companion object {
        private const val TIMEOUT = 20_000L

        fun read(id: String, data: Map<String, Any?>): ChangeRequest? {
            if ((data["schemaVersion"] as? Number)?.toInt() != 2) return null
            @Suppress("UNCHECKED_CAST")
            return ChangeRequest(
                id = id,
                target = if (data["target"] == ChangeRequest.DEVICE) ChangeRequest.DEVICE else ChangeRequest.WIDGET,
                widgetId = data["widgetId"] as? String,
                baseVersion = (data["baseVersion"] as? Number)?.toLong() ?: 0,
                changes = (data["changes"] as? Map<String, Any?>).orEmpty(),
                status = data["status"] as? String ?: "",
                requestedAt = (data["requestedAt"] as? Timestamp)?.toDate()?.time,
            )
        }
    }
}
