package com.propig.app.widget

import java.io.IOException

/**
 * In-memory `changeRequests`, device and widget copies with the transitions firestore.rules allows: pending →
 * applying → applied|rejected, pending → expired after 7 days, applied only at baseVersion + 1 in the commit that
 * writes the target. Hooks simulate the web acting at the same moment and dropped replies.
 */
class FakeSettingsBackend : SettingsBackend {
    var offline = false
    var deviceExists = true
    var settingsVersion = 0L
    var deviceChoice = ThemeChoice()
    var account: ThemeChoice? = null
    val widgets = mutableMapOf<String, MutableMap<String, Any?>>()
    val requests = linkedMapOf<String, MutableMap<String, Any?>>()
    /** The next result commit is stored, then its reply is lost (IOException). */
    var loseNextCommitReply = false
    /** Runs right before `start` (the web replacing the request at the same moment). */
    var beforeStart: ((String) -> Unit)? = null
    /** Runs right before a result commit (another upload, a sign-out). */
    var beforeCommit: ((String) -> Unit)? = null
    val calls = mutableListOf<String>()

    private fun network() { if (offline) throw IOException("offline") }

    fun widgetCopy(id: String, version: Long, extra: Map<String, Any?> = emptyMap()) {
        widgets[id] = (mapOf<String, Any?>("version" to version) + extra).toMutableMap()
    }

    fun add(
        id: String, changes: Map<String, Any?>, widgetId: String? = null, baseVersion: Long = 1,
        status: String = "pending", requestedAt: Long = TestGraph.NOW - 60_000,
    ) {
        requests[id] = mutableMapOf(
            "target" to if (widgetId == null) "device" else "widget", "widgetId" to widgetId, "baseVersion" to baseVersion,
            "changes" to changes, "status" to status, "requestedAt" to requestedAt,
        )
    }

    fun status(id: String) = requests.getValue(id)["status"]

    private fun record(id: String): ChangeRequest? = requests[id]?.let {
        @Suppress("UNCHECKED_CAST")
        ChangeRequest(id, it["target"] as String, it["widgetId"] as String?, it["baseVersion"] as Long,
            it["changes"] as Map<String, Any?>, it["status"] as String, it["requestedAt"] as Long?)
    }

    override suspend fun device(uid: String, deviceId: String): DeviceSettings? {
        network()
        return if (deviceExists) DeviceSettings(settingsVersion, deviceChoice) else null
    }

    override suspend fun accountTheme(uid: String): ThemeChoice? = network().let { account }

    override suspend fun openRequests(uid: String, deviceId: String): List<ChangeRequest> {
        network()
        return requests.keys.mapNotNull(::record).filter { it.status == "pending" || it.status == "applying" }
            .sortedWith(compareBy(nullsLast()) { it.requestedAt })
    }

    override suspend fun widgetVersion(uid: String, deviceId: String, widgetId: String): Long? =
        network().let { (widgets[widgetId]?.get("version") as Number?)?.toLong() }

    override suspend fun start(uid: String, deviceId: String, requestId: String, now: Long): StartResult {
        network()
        beforeStart?.invoke(requestId)
        calls += "start:$requestId"
        val request = record(requestId) ?: return StartResult.Closed(null)
        return when {
            request.status == "applying" -> StartResult.Started(request)
            request.status != "pending" -> StartResult.Closed(request.status)
            request.expired(now) -> {
                requests.getValue(requestId).putAll(mapOf("status" to "expired", "reason" to "expired"))
                StartResult.Expired
            }
            else -> {
                requests.getValue(requestId)["status"] = "applying"
                StartResult.Started(request.copy(status = "applying"))
            }
        }
    }

    override suspend fun reject(uid: String, deviceId: String, requestId: String, reason: String, detail: String?): Boolean {
        network()
        val request = requests[requestId] ?: return false
        if (request["status"] != "pending" && request["status"] != "applying") return false
        calls += "reject:$requestId:$reason"
        request.putAll(mapOf("status" to "rejected", "reason" to reason, "reasonDetail" to detail))
        return true
    }

    private fun settle(request: AppliedChange): CommitResult? {
        val stored = requests.getValue(request.requestId)
        if (stored["status"] == "applying") return null
        return if (stored["status"] == "applied" && stored["appliedVersion"] == request.baseVersion + 1) CommitResult.AlreadyApplied
        else CommitResult.Closed(stored["status"] as String?)
    }

    private fun markApplied(request: AppliedChange) {
        requests.getValue(request.requestId).putAll(mapOf("status" to "applied", "appliedVersion" to request.baseVersion + 1))
        calls += "applied:${request.requestId}"
        if (loseNextCommitReply) { loseNextCommitReply = false; throw IOException("reply lost") }
    }

    override suspend fun commitWidget(uid: String, deviceId: String, request: AppliedChange, copy: Map<String, Any?>): CommitResult {
        network()
        beforeCommit?.invoke(request.requestId)
        settle(request)?.let { return it }
        if ((widgets[request.widgetId]?.get("version") as Number?)?.toLong() != request.baseVersion) return CommitResult.Conflict
        check(copy["version"] == request.baseVersion + 1) { "the copy must be at baseVersion + 1" }
        widgets[request.widgetId!!] = copy.toMutableMap()
        markApplied(request)
        return CommitResult.Applied
    }

    override suspend fun commitDevice(uid: String, deviceId: String, request: AppliedChange, next: ThemeChoice): CommitResult {
        network()
        beforeCommit?.invoke(request.requestId)
        settle(request)?.let { return it }
        if (settingsVersion != request.baseVersion) return CommitResult.Conflict
        settingsVersion = request.baseVersion + 1
        deviceChoice = next
        markApplied(request)
        return CommitResult.Applied
    }
}
