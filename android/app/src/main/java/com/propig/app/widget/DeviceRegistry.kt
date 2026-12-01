package com.propig.app.widget

import android.content.Context
import android.os.Build
import com.google.firebase.FirebaseApp
import com.google.firebase.firestore.FieldValue
import com.google.firebase.firestore.FirebaseFirestore
import com.google.firebase.firestore.Source
import com.google.firebase.messaging.FirebaseMessaging
import com.propig.app.BuildConfig
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.tasks.await
import kotlinx.coroutines.withTimeout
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

    /** Fields allowed by `validDeviceWidget` in firestore.rules. */
    fun fields(version: Long): Map<String, Any?> = mapOf(
        "schemaVersion" to 1,
        "kind" to kind.id,
        "monitor" to null,
        "x" to 0, "y" to 0,
        "width" to widthDp.coerceIn(1, 20_000), "height" to heightDp.coerceIn(1, 20_000),
        "layer" to "desktop",
        "locked" to false,
        "opacity" to config.opacity.coerceIn(10, 100),
        "scale" to 100,
        "items" to listOf(sizeToken, "theme-" + config.theme.id),
        "themeOverride" to emptyMap<String, Any>(),
        "version" to version,
        "updatedAt" to FieldValue.serverTimestamp(),
    )

    fun signature(): JSONObject = JSONObject().put("id", documentId).put("kind", kind.id).put("w", widthDp).put("h", heightDp)
        .put("opacity", config.opacity).put("theme", config.theme.id)
}

/** Registers this install under the account and mirrors the placed widgets (see docs/geuttun-android-widgets.md). */
object DeviceRegistry {
    private const val RESYNC_MS = 6 * 3_600_000L
    private val CAPABILITIES = listOf("dashboard", "home-widgets", "push")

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
    suspend fun sync(context: Context, force: Boolean): Boolean {
        val app = context.applicationContext
        val uid = WidgetGraph.uid(app) ?: return true
        val deviceId = DeviceIdentity.get(app, uid)
        val instances = WidgetUpdater.instances(app).take(64)
        val signature = JSONObject().put("device", deviceId).put("app", appVersion())
            .put("widgets", JSONArray(instances.map { it.signature() })).toString()
        val prefs = DeviceIdentity.prefs(app)
        val last = prefs.getString("sync.$uid", null)?.let { runCatching { JSONObject(it) }.getOrNull() }
        val now = System.currentTimeMillis()
        if (!force && last?.optString("sig") == signature && now - last.optLong("at") < RESYNC_MS) return true
        return try {
            withTimeout(30_000) { upload(uid, deviceId, instances) }
            prefs.edit().putString("sync.$uid", JSONObject().put("sig", signature).put("at", now).toString()).apply()
            true
        } catch (error: CancellationException) {
            throw error
        } catch (error: Exception) {
            false
        }
    }

    private suspend fun upload(uid: String, deviceId: String, instances: List<WidgetInstance>) {
        val db = FirebaseFirestore.getInstance(FirebaseApp.getInstance(), FirestoreWidgetSource.DATABASE)
        val device = db.collection("users").document(uid).collection("devices").document(deviceId)
        val exists = device.get(Source.SERVER).await().exists()
        val existing = if (exists) device.collection("widgets").get(Source.SERVER).await().documents.associateBy { it.id } else emptyMap()
        val batch = db.batch()
        val fields = documentFields(instances.size)
        if (exists) batch.update(device, fields) else batch.set(device, fields + ("createdAt" to FieldValue.serverTimestamp()))
        for (instance in instances) {
            val previous = existing[instance.documentId]
            val version = previous?.getLong("version") ?: 0
            val unchanged = previous != null && previous.getString("kind") == instance.kind.id &&
                previous.getLong("width")?.toInt() == instance.widthDp.coerceIn(1, 20_000) &&
                previous.getLong("height")?.toInt() == instance.heightDp.coerceIn(1, 20_000) &&
                previous.getLong("opacity")?.toInt() == instance.config.opacity &&
                previous.get("items") == listOf(instance.sizeToken, "theme-" + instance.config.theme.id)
            if (!unchanged) batch.set(device.collection("widgets").document(instance.documentId), instance.fields(version + 1))
        }
        val current = instances.map { it.documentId }.toSet()
        for (id in existing.keys - current) batch.delete(device.collection("widgets").document(id))
        batch.commit().await()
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
        val uid = WidgetGraph.uid(app) ?: return true
        return try {
            val token = withTimeout(20_000) { FirebaseMessaging.getInstance().token.await() }
            val deviceId = DeviceIdentity.get(app, uid)
            val prefs = DeviceIdentity.prefs(app)
            val saved = prefs.getString("push.$uid", null)?.let { runCatching { JSONObject(it) }.getOrNull() }
            val now = System.currentTimeMillis()
            if (saved?.optString("token") == token && saved.optString("device") == deviceId && now - saved.optLong("at") < RESEND_MS) return true
            withTimeout(20_000) {
                FirebaseFirestore.getInstance(FirebaseApp.getInstance(), FirestoreWidgetSource.DATABASE)
                    .collection("users").document(uid).collection("pushTargets").document(deviceId).set(fields(token)).await()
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
                withTimeout(5_000) {
                    FirebaseFirestore.getInstance(FirebaseApp.getInstance(), FirestoreWidgetSource.DATABASE)
                        .collection("users").document(uid).collection("pushTargets").document(deviceId).delete().await()
                }
            }
        }
        runCatching { withTimeout(5_000) { FirebaseMessaging.getInstance().deleteToken().await() } }
        DeviceIdentity.prefs(app).edit().remove("push.$uid").remove("sync.$uid").apply()
    }
}
