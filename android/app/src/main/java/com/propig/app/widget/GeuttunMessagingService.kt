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

        /**
         * Returns the data scopes that were scheduled, for tests. `settings` (stage 4, sent only to the device a change
         * request is for) starts the apply loop instead of a data read.
         */
        fun handle(context: android.content.Context, data: Map<String, String>): Set<String> {
            if (data["kind"] != KIND) return emptySet()
            if (RefreshScopes.settings(data["scopes"])) WidgetWork.settings(context.applicationContext)
            val scopes = RefreshScopes.parse(data["scopes"])
            WidgetWork.refresh(context.applicationContext, scopes)
            return scopes
        }
    }
}
