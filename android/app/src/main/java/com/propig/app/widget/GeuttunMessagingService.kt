package com.propig.app.widget

import com.google.firebase.messaging.FirebaseMessagingService
import com.google.firebase.messaging.RemoteMessage

/**
 * Receives `{ kind: 'geuttun-widget-refresh', scopes, at }` data messages from the server and redraws only the
 * widgets for those scopes. The message carries no user content and nothing is shown as a notification.
 */
class GeuttunMessagingService : FirebaseMessagingService() {
    override fun onMessageReceived(message: RemoteMessage) {
        handle(this, message.data)
    }

    override fun onNewToken(token: String) {
        WidgetWork.account(applicationContext)
    }

    companion object {
        const val KIND = "geuttun-widget-refresh"

        /** Returns the data scopes that were scheduled, for tests. */
        fun handle(context: android.content.Context, data: Map<String, String>): Set<String> {
            if (data["kind"] != KIND) return emptySet()
            val scopes = RefreshScopes.parse(data["scopes"])
            WidgetWork.refresh(context.applicationContext, scopes)
            return scopes
        }
    }
}
