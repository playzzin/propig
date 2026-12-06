package com.propig.app.widget

import android.content.Context
import android.os.Build
import com.google.firebase.firestore.FieldValue
import com.google.firebase.firestore.Source
import com.google.firebase.messaging.FirebaseMessaging
import com.propig.app.BuildConfig
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.sync.withLock
import kotlinx.coroutines.tasks.await
import org.json.JSONArray
import org.json.JSONObject
import java.security.SecureRandom

/**
 * The install's device ID for an account (`users/{uid}/devices/{deviceId}`, 32 lowercase hex digits).
 * Before 1.2.0 the dashboard kept it in WebView storage; the first native call adopts that value so the
 * existing device entry continues.
 */
object DeviceIdentity {
    private const val PREFS = "geuttun-device"
    private val HEX32 = Regex("^[a-f0-9]{32}$")

    fun get(context: Context, uid: String, suggested: String? = null): String {
        val prefs = context.getSharedPreferences(PREFS, Context.MODE_PRIVATE)
        prefs.getString("id.$uid", null)?.takeIf(HEX32::matches)?.let { return it }
        val id = suggested?.takeIf(HEX32::matches) ?: ByteArray(16).also(SecureRandom()::nextBytes).joinToString("") { "%02x".format(it) }
        prefs.edit().putString("id.$uid", id).commit()
        return id
    }

    fun existing(context: Context, uid: String): String? =
        context.getSharedPreferences(PREFS, Context.MODE_PRIVATE).getString("id.$uid", null)?.takeIf(HEX32::matches)

    internal fun prefs(context: Context) = context.getSharedPreferences(PREFS, Context.MODE_PRIVATE)

    /** Account deletion: this install's device ID and push/sync bookkeeping for [uid]. */
    fun forget(context: Context, uid: String) {
        prefs(context).edit().remove("id.$uid").remove("push.$uid").remove("sync.$uid").commit()
    }

    /**
     * A 그뚠 reset deleted [uid]'s device entry and push target on the server (docs/account-deletion-device-contract.md
     * 4.2). The upload and registration records (`sync.`, `push.`) would skip writing them again for up to a week, so
     * they go; the device ID stays (the same entry is written again).
     */
    fun forgetRegistrations(context: Context, uid: String) {
        prefs(context).edit().remove("push.$uid").remove("sync.$uid").commit()
    }
}

/** One placed widget as reported to the account. Only the kind, size and display settings; no item IDs or text. */
data class WidgetInstance(val kind: WidgetKind, val appWidgetId: Int, val widthDp: Int, val heightDp: Int, val config: WidgetConfig) {
    val documentId get() = "android-$appWidgetId"

    /** Approximate launcher cells (Android's 2×1 … 4×4) from the size the launcher reported. */
    val sizeToken: String
        get() {
            val columns = if (widthDp >= 220) 4 else 2
            val rows = when {
                heightDp >= 220 -> 4
                heightDp >= 100 -> 2
                else -> 1
            }
            return "size-${columns}x$rows"
        }

    /** Shown sections ([AndroidWidgetContract.items]); the launcher size and the local colours are not reported. */
    val items: List<String> get() = config.sections(kind)

    /**
     * Fields allowed by `validDeviceWidget` in firestore.rules. schemaVersion 2: this app keeps the web's theme
     * override, so a stage-1 writer can never replace the copy with an empty one.
     */
    fun fields(version: Long): Map<String, Any?> = content() + mapOf("version" to version, "updatedAt" to FieldValue.serverTimestamp())

    /** The copy without its version and time, to compare with what the server has. */
    fun content(): Map<String, Any?> = mapOf(
        "schemaVersion" to AndroidWidgetContract.COPY_SCHEMA,
        "kind" to kind.id,
        "monitor" to null,
        "x" to 0, "y" to 0,
        "width" to widthDp.coerceIn(1, 20_000), "height" to heightDp.coerceIn(1, 20_000),
        "layer" to "desktop",
        "locked" to false,
        "opacity" to config.opacity.coerceIn(10, 100),
        "scale" to 100,
        "items" to items,
        "themeOverride" to config.themeOverride.toMap(),
    )

    fun signature(): JSONObject = JSONObject().put("id", documentId).put("kind", kind.id).put("w", widthDp).put("h", heightDp)
        .put("opacity", config.opacity).put("items", JSONArray(items)).put("override", config.themeOverride.toJson())
}

/** Registers this install under the account and mirrors the placed widgets (see docs/geuttun-android-widgets.md). */
object DeviceRegistry {
    private const val RESYNC_MS = 6 * 3_600_000L
    private val CAPABILITIES = listOf("dashboard", "home-widgets", "push", AndroidWidgetContract.WIDGET_THEME_CAPABILITY)

    fun appVersion(): String = BuildConfig.VERSION_NAME.filter { it.isLetterOrDigit() || it in ".+-" }.take(32).ifEmpty { "0" }

    fun osVersion(): String = ("Android " + Build.VERSION.RELEASE).take(64)

    /** Model name only; no serial or hardware identifiers. */
    fun reportedName(): String {
        val clean = Build.MODEL.orEmpty().filter { it.isLetterOrDigit() || it in " ._+()-" }.trim().take(64)
        return clean.ifEmpty { "Android 기기" }
    }

    fun documentFields(widgetCount: Int): Map<String, Any> = mapOf(
        "schemaVersion" to 1,
        "kind" to "android",
        "reportedName" to reportedName(),
        "appVersion" to appVersion(),
        "osVersion" to osVersion(),
        "capabilities" to CAPABILITIES,
        "widgetCount" to widgetCount.coerceIn(0, 64),
        "lastSeenAt" to FieldValue.serverTimestamp(),
    )

    suspend fun syncIfDue(context: Context): Boolean = sync(context, force = false)

    /** Uploads the device entry and widget copies. Returns false when it should be retried. */
    suspend fun sync(context: Context, force: Boolean): Boolean = RemoteSync.mutex.withLock { syncLocked(context, force) }

    /** [sync] for a caller that already holds [RemoteSync.mutex] (the settings apply loop). */
    internal suspend fun syncLocked(context: Context, force: Boolean): Boolean {
        val app = context.applicationContext
        val uid = WidgetGraph.uid(app) ?: return true
        val deviceId = DeviceIdentity.get(app, uid)
        // Only [WidgetKind]s: a retired widget (오늘 습관, [RetiredWidgets]) is not reported, so its earlier copy is
        // removed below and widgetCount leaves it out.
        val instances = WidgetGraph.instances(app).take(64)
        // A widget whose request result is still on its way is uploaded only by that result's commit.
        val pendingResults = WidgetStore(app).journal(uid).mapNotNull { it.widgetId }.toSet()
        val signature = JSONObject().put("device", deviceId).put("app", appVersion())
            .put("widgets", JSONArray(instances.map { it.signature() })).toString()
        val prefs = DeviceIdentity.prefs(app)
        val last = prefs.getString("sync.$uid", null)?.let { runCatching { JSONObject(it) }.getOrNull() }
        val now = System.currentTimeMillis()
        if (!force && last?.optString("sig") == signature && now - last.optLong("at") < RESYNC_MS) return true
        return try {
            timed(30_000) { upload(uid, deviceId, instances, pendingResults) }
            prefs.edit().putString("sync.$uid", JSONObject().put("sig", signature).put("at", now).toString()).apply()
            true
        } catch (error: CancellationException) {
            throw error
        } catch (error: Exception) {
            false
        }
    }

    private suspend fun upload(uid: String, deviceId: String, instances: List<WidgetInstance>, pendingResults: Set<String>) {
        val db = WidgetGraph.firestore()
        val device = db.collection("users").document(uid).collection("devices").document(deviceId)
        val exists = device.get(Source.SERVER).await().exists()
        val existing = if (exists) device.collection("widgets").get(Source.SERVER).await().documents.associateBy { it.id } else emptyMap()
        val batch = db.batch()
        val current = instances.map { it.documentId }.toSet()
        val removed = existing.keys - current - pendingResults
        // schemaVersion 2 copies may only be removed in a commit that stamps widgetSyncAt (firestore.rules).
        val fields = documentFields(instances.size) + (if (removed.isNotEmpty()) mapOf("widgetSyncAt" to FieldValue.serverTimestamp()) else emptyMap())
        if (exists) batch.update(device, fields) else batch.set(device, fields + ("createdAt" to FieldValue.serverTimestamp()))
        for (instance in instances) {
            if (instance.documentId in pendingResults) continue
            val previous = existing[instance.documentId]
            val version = previous?.getLong("version") ?: 0
            if (previous == null || !sameCopy(previous.data.orEmpty(), instance.content())) {
                batch.set(device.collection("widgets").document(instance.documentId), instance.fields(version + 1))
            }
        }
        for (id in removed) batch.delete(device.collection("widgets").document(id))
        batch.commit().await()
    }

    /** True when the stored copy already has [content] (numbers compared by value: Firestore returns Long). */
    internal fun sameCopy(stored: Map<String, Any?>, content: Map<String, Any?>): Boolean = content.all { (key, value) ->
        val other = stored[key]
        when {
            value is Number && other is Number -> value.toDouble() == other.toDouble()
            else -> value == other
        }
    }
}

/**
 * The FCM target the server uses to ask widgets to refresh (`users/{uid}/pushTargets/{deviceId}`).
 * Only data messages are sent; nothing is shown as a notification.
 */
object PushRegistration {
    private const val RESEND_MS = 7 * 86_400_000L

    fun fields(token: String): Map<String, Any> = mapOf(
        "platform" to "android",
        "token" to token,
        "appVersion" to DeviceRegistry.appVersion(),
        "updatedAt" to FieldValue.serverTimestamp(),
    )

    suspend fun register(context: Context): Boolean {
        val app = context.applicationContext
        // An account deleted on another device is never registered again (docs/account-deletion-device-contract.md 3).
        val uid = WidgetGraph.uid(app)?.takeIf { AccountWatch.usable(app, it) } ?: return true
        if (!WidgetGraph.pushEnabled) return true
        return try {
            val token = timed(20_000) { FirebaseMessaging.getInstance().token.await() }
            val deviceId = DeviceIdentity.get(app, uid)
            val prefs = DeviceIdentity.prefs(app)
            val saved = prefs.getString("push.$uid", null)?.let { runCatching { JSONObject(it) }.getOrNull() }
            val now = System.currentTimeMillis()
            if (saved?.optString("token") == token && saved.optString("device") == deviceId && now - saved.optLong("at") < RESEND_MS) return true
            timed(20_000) {
                WidgetGraph.firestore().collection("users").document(uid).collection("pushTargets").document(deviceId).set(fields(token)).await()
            }
            prefs.edit().putString("push.$uid", JSONObject().put("token", token).put("device", deviceId).put("at", now).toString()).apply()
            true
        } catch (error: CancellationException) {
            throw error
        } catch (error: Exception) {
            false
        }
    }

    /** Removes this install's push target while the account is still signed in, then drops the FCM token. */
    suspend fun unregister(context: Context, uid: String) {
        val app = context.applicationContext
        val deviceId = DeviceIdentity.existing(app, uid)
        if (deviceId != null) {
            runCatching {
                timed(5_000) {
                    WidgetGraph.firestore()
                        .collection("users").document(uid).collection("pushTargets").document(deviceId).delete().await()
                }
            }
        }
        runCatching { timed(5_000) { FirebaseMessaging.getInstance().deleteToken().await() } }
        DeviceIdentity.prefs(app).edit().remove("push.$uid").remove("sync.$uid").apply()
    }
}
