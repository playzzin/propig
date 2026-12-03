package com.propig.app.widget

import android.content.Context
import kotlinx.coroutines.tasks.await
import org.json.JSONObject

/**
 * What the native Firebase session says about the widgets' account (docs/account-deletion-device-contract.md 2.1).
 * Only [DELETED] marks the account as deleted; [TRANSIENT] (offline, a server error, no answer) is never read as one.
 */
enum class AccountStatus { ACTIVE, DELETED, DISABLED, SIGNED_OUT, TRANSIENT }

object AccountSignal {
    /**
     * The Android Auth SDK's error code of a failed token refresh (`FirebaseAuthInvalidUserException.errorCode`):
     * `ERROR_USER_NOT_FOUND` is the server's USER_NOT_FOUND. Other invalid-user codes end the session without a
     * deletion; the app's web screen confirms an emulator-style INVALID_REFRESH_TOKEN with accounts:lookup.
     */
    fun fromAuthErrorCode(code: String?): AccountStatus = when (code) {
        "ERROR_USER_NOT_FOUND" -> AccountStatus.DELETED
        "ERROR_USER_DISABLED" -> AccountStatus.DISABLED
        "ERROR_USER_TOKEN_EXPIRED", "ERROR_INVALID_USER_TOKEN" -> AccountStatus.SIGNED_OUT
        else -> AccountStatus.TRANSIENT
    }

    /** Default [WidgetGraph.accountCheck]: the cached ID token, refreshed by the SDK only when it is about to expire. */
    suspend fun nativeStatus(uid: String): AccountStatus = try {
        val user = com.google.firebase.auth.FirebaseAuth.getInstance().currentUser
        if (user == null || user.uid != uid) AccountStatus.SIGNED_OUT
        else {
            timed(20_000) { user.getIdToken(false).await() }
            AccountStatus.ACTIVE
        }
    } catch (error: kotlinx.coroutines.CancellationException) {
        throw error
    } catch (error: com.google.firebase.auth.FirebaseAuthInvalidUserException) {
        fromAuthErrorCode(error.errorCode)
    } catch (error: Exception) {
        AccountStatus.TRANSIENT
    }
}

/**
 * Accounts this install found deleted (here or through the app's web screen), until the user answers about the local
 * copies. While an account is listed, [WidgetGraph.uid] never returns it: no widget write, read, settings report,
 * device registration or push registration runs for it. [GeuttunWidgets.forgetAccountNow] removes the entry with the
 * rest of the account's data; [남겨 두기] keeps it (the account cannot sign in again).
 */
object DeletedAccounts {
    private const val PREFS = "geuttun-device"
    private const val PREFIX = "gone."

    private fun prefs(context: Context) = context.applicationContext.getSharedPreferences(PREFS, Context.MODE_PRIVATE)

    fun isGone(context: Context, uid: String?): Boolean = uid != null && prefs(context).contains(PREFIX + uid)

    /** Idempotent: a repeated detection keeps the first time and adds an email learnt later. */
    fun mark(context: Context, uid: String, email: String?, at: Long) {
        if (uid.isEmpty()) return
        val prefs = prefs(context)
        val existing = prefs.getString(PREFIX + uid, null)?.let { runCatching { JSONObject(it) }.getOrNull() }
        if (existing != null && (existing.optString("email").isNotEmpty() || email.isNullOrEmpty())) return
        val entry = JSONObject().put("detectedAt", existing?.optLong("detectedAt") ?: at).putOpt("email", email?.takeIf { it.isNotEmpty() })
        prefs.edit().putString(PREFIX + uid, entry.toString()).commit()
    }

    data class Entry(val uid: String, val email: String?, val detectedAt: Long)

    fun all(context: Context): List<Entry> = prefs(context).all.mapNotNull { (key, value) ->
        if (!key.startsWith(PREFIX) || value !is String) return@mapNotNull null
        val json = runCatching { JSONObject(value) }.getOrNull() ?: return@mapNotNull null
        Entry(key.removePrefix(PREFIX), json.optString("email").ifEmpty { null }, json.optLong("detectedAt"))
    }

    fun clear(context: Context, uid: String) {
        prefs(context).edit().remove(PREFIX + uid).commit()
    }
}

object AccountWatch {
    /**
     * Before a widget flush, refresh or registration for [uid]: asks the native session (no extra request while the
     * ID token is valid). A deletion is recorded at once and the caller stops; anything else lets it go on (a session
     * that ended for another reason fails on its own, a transient error is retried as before). Returns false when
     * [uid] must not be used.
     */
    suspend fun usable(context: Context, uid: String): Boolean {
        if (DeletedAccounts.isGone(context, uid)) return false
        if (WidgetGraph.accountCheck(context, uid) != AccountStatus.DELETED) return true
        DeletedAccounts.mark(context, uid, null, WidgetGraph.clock())
        WidgetUpdater.update(context.applicationContext, WidgetKind.entries.toSet())
        return false
    }
}
