// Account deletion (Google Play policy, release checklist A7). Scope and retention:
// docs/account-data-inventory.md, owner decision 2026-12-03, shared list in ./shared/accountDeletionCatalog.
//
// Order: lock writes → drain in-flight work → delete/anonymize documents → delete Storage files → record that the
// server will finish → delete the Auth user (whole account only) → completion record.
// - The job document `accountDeletions/{uidHash}` records the stage and the run that owns it (`runId`, lease).
//   Every write of a run checks it still owns the job, so a replaced run never overwrites the newer one.
// - Every step queries by the uid again, so running the same request again continues where it stopped.
// - Before the Auth user is deleted the job switches to `phase: 'finishing'` with the uid; if the call dies after
//   that, the hourly maintenance finishes it (the signed-in user cannot come back once Auth is gone).
// - `accountDeletionLocks/{uid}` (./accountDeletionLock) blocks client and server writes from the claim on. A whole
//   account stays locked until the post-deletion sweep has run the full deletion list once more.
// - A finished request leaves `accountDeletionRecords/{sha256(uidHash:scope:requestId)}` with the uid hash and times
//   only, so the same request (same scope) sent twice answers "completed" without doing anything.
//
// This module takes its Firestore, Storage and Auth handles as arguments so the emulator checks can run it.
import { createHash, randomUUID } from 'node:crypto';
import {
    FieldValue, Timestamp,
    type CollectionReference, type DocumentData, type DocumentReference, type Firestore, type Query,
    type QueryDocumentSnapshot, type WriteBatch,
} from 'firebase-admin/firestore';
import { DELETION_LOCKS, deletionLockRef } from './accountDeletionLock';
import { AI_RESULT_CLEANUPS_COLLECTION as AI_RESULT_CLEANUPS, aiCostLedgerId } from './aiCostLedger';
import {
    ACCOUNT_STORAGE_PREFIXES, ACCOUNT_TOP_LEVEL_DELETE, AI_COST_LEDGER, CONTINUE_WINDOW_SECONDS, DELETED_USER,
    GEUTTUN_USER_COLLECTIONS, GEUTTUN_USER_ROOT_FIELDS, REAUTH_MAX_AGE_SECONDS, RETENTION, stagesFor,
    type DeletionScope, type DeletionStage, type RetentionKind,
} from './shared/accountDeletionCatalog';

export const DELETION_JOBS = 'accountDeletions';
export const DELETION_RECORDS = 'accountDeletionRecords';
/** Emulator-only fault injection (see `functions/src/accountDeletionFunctions.ts`). */
export const DELETION_TEST_FAULTS = 'accountDeletionTestFaults';
export { DELETION_LOCKS };

const MINUTE = 60_000;
const DAY = 24 * 60 * MINUTE;
const LEASE_MS = 10 * MINUTE;
/** An unfinished job nobody continues is removed after this long (only its uid hash is stored). */
const JOB_IDLE_MS = 30 * DAY;
/** Devices may still hold a valid ID token for up to an hour after the Auth user is gone. */
const SWEEP_DELAY_MS = 65 * MINUTE;
const SWEEP_EXPIRY_MS = 7 * DAY;
/** An image request reserved this recently may still be running at the provider. */
const IN_FLIGHT_MS = 10 * MINUTE;
const WAIT_SECONDS = 15;
const PAGE = 300;
/** How long unconfirmed result content of a still-pending reservation is left for its finisher (cleanupAbandonedResults). */
const RESULT_PENDING_GRACE_MS = 2 * 60 * MINUTE;
const TERMINAL_VIDEO_STATUSES = new Set(['completed', 'failed', 'canceled']);
const ACTIVE_VIDEO_STATUSES = new Set(['running', 'uploading']);

export type DeletionStatus = 'completed' | 'running' | 'waiting' | 'failed';
export type DeletionResult = {
    status: DeletionStatus;
    scope: DeletionScope;
    requestId: string;
    stage: DeletionStage | null;
    stagesDone: DeletionStage[];
    retryAfterSeconds?: number;
};

export type DeletionBucket = {
    deleteFiles(options: { prefix: string; force?: boolean }): Promise<unknown>;
    file(path: string): { delete(options?: { ignoreNotFound?: boolean }): Promise<unknown> };
};
export type DeletionAuth = {
    getUser(uid: string): Promise<{ uid: string; email?: string | null }>;
    deleteUser(uid: string): Promise<void>;
};
/** Fault points for the emulator checks: a stage, or `complete` (after the Auth user is deleted). */
export type DeletionFaultPoint = DeletionStage | 'complete';
export type DeletionDeps = {
    db: Firestore;
    bucket: () => DeletionBucket;
    auth: DeletionAuth;
    now?: () => number;
    /** Wall time one call may spend before it hands back `running` (the client calls again). */
    budgetMs?: number;
    /** Emulator checks only: throws to simulate a failure at [point]. */
    fault?: (uidHash: string, point: DeletionFaultPoint) => Promise<void>;
};

export class DeletionRequestError extends Error {
    constructor(
        public readonly reason: 'reauth-required' | 'scope-mismatch' | 'another-request' | 'account-not-found' | 'account-changed',
        message: string,
    ) {
        super(message);
        this.name = 'DeletionRequestError';
    }
}

/** Not an error: the time budget of this call ran out between two idempotent steps. */
class Continue extends Error {}
/** Another run claimed the job (this one's lease ran out): stop without writing. */
class LeaseLost extends Error {}

const sha256 = (value: string) => createHash('sha256').update(value).digest('hex');
/** The irreversible uid value kept in deletion jobs and records. */
export const deletionUidHash = (uid: string) => sha256('propig-account-deletion:v1\0' + uid);
/** The record of one request in one scope; the same request ID in the other scope is a different record. */
export const deletionRecordId = (uidHash: string, requestId: string, scope: DeletionScope) =>
    sha256(uidHash + ':' + scope + ':' + requestId);
/** Same digest as functions/src/habitDesktopAuth.ts `digest`. */
const desktopAccountKey = (uid: string) => createHash('sha256').update(uid).digest('base64url');
/** Same key as functions/src/api/imageBudgetOperations.ts `imageBudgetPolicyKey`. */
const budgetPolicyKey = (uid: string) => sha256(uid);
/** Same path as functions/src/api/hostingGenerationRoutes.ts `finishImageOperation`. */
const operationResultPath = (operationKey: string) => `ai-operation-results/${sha256(operationKey)}.json.gz`;
/** Ledger entries get an ID that no longer leads back to the reservation key, budget key or uid on its own. */
const ledgerId = aiCostLedgerId;
/** Retry delay of a finishing/sweep job after [failures] failed attempts: 1h, 2h, 4h … up to a day. */
const retryDelay = (failures: number) => Math.min(DAY, 60 * MINUTE * 2 ** Math.max(0, failures - 1));
/** Same key as functions/src/api/onboardingInvitations.ts `rateLimit`. */
const ONBOARDING_OPERATIONS = ['create', 'reissue', 'accept'];

export const retentionExpiry = (kind: RetentionKind, from: number) => Timestamp.fromMillis(from + RETENTION[kind].days * DAY);

type Job = {
    scope: DeletionScope;
    requestId: string;
    status: DeletionStatus;
    stage: DeletionStage;
    stagesDone: DeletionStage[];
    requestedAt: number;
    authTime: number;
    leaseUntil: number;
    runId: string;
};

function asJob(data: DocumentData | undefined): Job | null {
    if (!data || (data.scope !== 'account' && data.scope !== 'geuttun') || typeof data.requestId !== 'string') return null;
    return {
        scope: data.scope,
        requestId: data.requestId,
        status: data.status,
        stage: data.stage,
        stagesDone: Array.isArray(data.stagesDone) ? data.stagesDone : [],
        requestedAt: Number(data.requestedAt) || 0,
        authTime: Number(data.authTime) || 0,
        leaseUntil: Number(data.leaseUntil) || 0,
        runId: String(data.runId || ''),
    };
}

const millis = (value: unknown) =>
    value instanceof Timestamp ? value.toMillis() : value instanceof Date ? value.getTime() : typeof value === 'number' ? value : 0;
const pick = (data: DocumentData, fields: Record<string, 'string' | 'number' | 'boolean' | 'time'>) => {
    const out: DocumentData = {};
    for (const [field, type] of Object.entries(fields)) {
        const value = data[field];
        if (type === 'time' ? (value instanceof Timestamp || value instanceof Date) : typeof value === type) out[field] = value;
    }
    return out;
};

export function createAccountDeletion(deps: DeletionDeps) {
    const { db } = deps;
    const now = deps.now ?? Date.now;
    const budgetMs = deps.budgetMs ?? 7 * MINUTE;
    const unlimited = () => undefined;

    async function commitInBatches(docs: QueryDocumentSnapshot[], apply: (batch: WriteBatch, doc: QueryDocumentSnapshot) => void) {
        for (let index = 0; index < docs.length; index += PAGE) {
            const batch = db.batch();
            for (const doc of docs.slice(index, index + PAGE)) apply(batch, doc);
            await batch.commit();
        }
    }

    /**
     * Runs [handle] on pages of [query] until a page comes back empty. [handle] must make each document stop
     * matching (delete or rewrite the queried field), so a rerun after a failure simply continues.
     */
    async function drainQuery(query: Query, handle: (docs: QueryDocumentSnapshot[]) => Promise<void>, check: () => void) {
        for (;;) {
            const snapshot = await query.limit(PAGE).get();
            if (snapshot.empty) return;
            await handle(snapshot.docs);
            check();
            if (snapshot.size < PAGE) return;
        }
    }

    const deleteWhere = (query: Query, check: () => void) =>
        drainQuery(query, docs => commitInBatches(docs, (batch, doc) => batch.delete(doc.ref)), check);

    const updateWhere = (query: Query, values: DocumentData, check: () => void) =>
        drainQuery(query, docs => commitInBatches(docs, (batch, doc) => batch.update(doc.ref, values)), check);

    /**
     * `devices` keeps the control tower's removeDevice order: requests, slots and displays before the widgets and the
     * device. `listDocuments` also returns device IDs whose parent document is gone but whose widgets remain.
     */
    async function deleteDevices(uid: string, check: () => void) {
        const devices = db.collection('users').doc(uid).collection('devices');
        for (const device of await devices.listDocuments()) {
            for (const child of ['changeRequests', 'changeSlots', 'displays']) await db.recursiveDelete(device.collection(child));
            await db.recursiveDelete(device);
            check();
        }
    }

    /** 그뚠 data. Both scopes. */
    async function deleteGeuttunDocuments(uid: string, check: () => void) {
        const user = db.collection('users').doc(uid);
        for (const name of GEUTTUN_USER_COLLECTIONS) {
            if (name === 'devices') await deleteDevices(uid, check);
            else await db.recursiveDelete(user.collection(name));
            check();
        }
        // 그뚠 fields on the user document itself; the document and its other fields stay.
        await user.update(Object.fromEntries(GEUTTUN_USER_ROOT_FIELDS.map(field => [field, FieldValue.delete()])))
            .catch((error: { code?: unknown }) => { if (error?.code !== 5) throw error; }); // 5 = NOT_FOUND: no user document
        await deleteWhere(db.collection('memoReminderJobs').where('userId', '==', uid), check);
        const desktop = db.collection('onboardingInvitations').doc('habitDesktopAuth');
        await deleteWhere(desktop.collection('grants').where('uid', '==', uid), check);
        const batch = db.batch();
        batch.delete(desktop.collection('accounts').doc(desktopAccountKey(uid)));
        batch.delete(db.collection('marketAccountCredentials').doc(uid));
        batch.delete(db.collection('geuttunWidgetPushQueue').doc(uid));
        await batch.commit();
    }

    const anonymousActor = { uid: DELETED_USER, email: null, displayName: null };

    /** Admin-authored shared content (inventory 3-1): content stays, author fields are anonymized. */
    async function anonymizeAuthorFields(uid: string, email: string | null, check: () => void) {
        const identities = email ? [uid, email] : [uid];
        await updateWhere(db.collection('corpProjectBoards').where('updatedBy', '==', uid),
            { updatedBy: DELETED_USER, updatedByEmail: null }, check);
        await updateWhere(db.collection('managedArtifacts').where('createdBy.uid', '==', uid), { createdBy: anonymousActor }, check);
        await updateWhere(db.collection('managedArtifacts').where('updatedBy.uid', '==', uid), { updatedBy: anonymousActor }, check);
        for (const name of ['managedArtifactContents', 'managedArtifactPaths']) {
            await updateWhere(db.collection(name).where('updatedBy.uid', '==', uid), { updatedBy: anonymousActor }, check);
            await updateWhere(db.collection(name).where('createdBy.uid', '==', uid), { createdBy: anonymousActor }, check);
        }
        // The earlier settings screen stored the current email string in system_settings/ai.updatedBy. A display name
        // stored there by older versions is not matched: it is not proof of who wrote it (docs/account-deletion.md).
        for (const name of ['menuSettings', 'system_settings', 'userAccess', 'aiBudgetPolicies']) {
            await updateWhere(db.collection(name).where('updatedBy', 'in', identities), { updatedBy: DELETED_USER }, check);
        }
        // Budget policy audit entries this person wrote as an admin, on other accounts' policies.
        const policies = await db.collection('aiBudgetPolicies').select().get();
        for (const policy of policies.docs) {
            await updateWhere(policy.ref.collection('audit').where('actor', '==', uid), { actor: DELETED_USER }, check);
        }
        await updateWhere(db.collection('onboardingInvitations').where('createdBy', '==', uid), { createdBy: DELETED_USER }, check);
    }

    /**
     * Kept records (owner decision 2026-12-03). Each is rewritten from an allow-list instead of patched, so free-form
     * fields (log summaries and metadata, AI results, request fingerprints, keys derived from the uid) do not survive.
     * - Activity logs written by this person, and logs of admin actions on this person: 1 year.
     * - AI cost ledger (`aiCostLedger`): new entries with amounts, model, operation and dates only; the reservations,
     *   daily budgets and budget policy (+audit) they come from are deleted with their result chunks and files: 5 years.
     */
    async function anonymizeKeptRecords(uid: string, at: number, check: () => void) {
        const anonymizedAt = Timestamp.fromMillis(at);
        const logExpiry = retentionExpiry('activityLog', at);
        const logBase = (data: DocumentData) => ({
            action: typeof data.action === 'string' ? data.action : 'unknown',
            ...(data.createdAt instanceof Timestamp ? { createdAt: data.createdAt } : {}),
            summary: null, metadata: {}, route: null, anonymizedAt, expireAt: logExpiry,
        });
        await drainQuery(db.collection('activityLogs').where('actor.uid', '==', uid), docs => commitInBatches(docs, (batch, doc) => {
            const data = doc.data();
            const target = (data.target && typeof data.target === 'object' ? data.target : {}) as DocumentData;
            batch.set(doc.ref, {
                ...logBase(data),
                actor: { uid: DELETED_USER, email: null, role: typeof data.actor?.role === 'string' ? data.actor.role : null, isAdmin: data.actor?.isAdmin === true },
                target: { type: typeof target.type === 'string' ? target.type : 'unknown', id: target.id === uid ? DELETED_USER : null, path: null, label: null },
                userAgent: null,
            });
        }), check);
        // Logs of admin actions on this person (for example a role change): the summary names them, so it goes too.
        await drainQuery(db.collection('activityLogs').where('target.id', '==', uid), docs => commitInBatches(docs, (batch, doc) => {
            const data = doc.data();
            const actor = (data.actor && typeof data.actor === 'object' ? data.actor : {}) as DocumentData;
            const target = (data.target && typeof data.target === 'object' ? data.target : {}) as DocumentData;
            batch.set(doc.ref, {
                ...logBase(data),
                actor: pick(actor, { uid: 'string', email: 'string', role: 'string', isAdmin: 'boolean' }),
                target: { type: typeof target.type === 'string' ? target.type : 'unknown', id: DELETED_USER, path: null, label: null },
                userAgent: typeof data.userAgent === 'string' ? data.userAgent : null,
            });
        }), check);

        const ledger = (source: string, values: DocumentData) => ({
            source, uid: DELETED_USER, ...values, anonymizedAt, expireAt: retentionExpiry('aiCostLedger', at),
        });
        const ledgerRef = (path: string) => db.collection(AI_COST_LEDGER).doc(ledgerId(path));
        // Each move re-reads its source inside the transaction that writes the entry and deletes the source: an amount
        // settled after the query is never hidden by the query's snapshot.
        await drainQuery(db.collection('aiDailyBudgets').where('uid', '==', uid), async docs => {
            for (const doc of docs) {
                await db.runTransaction(async transaction => {
                    const fresh = await transaction.get(doc.ref);
                    if (!fresh.exists) return;
                    transaction.set(ledgerRef(doc.ref.path), ledger('aiDailyBudget', {
                        ...pick(fresh.data() ?? {}, { spentUsd: 'number', reservedUsd: 'number', limitUsd: 'number', updatedAt: 'time' }),
                        ...(typeof fresh.get('date') === 'string' ? { date: fresh.get('date') } : {}),
                    }));
                    transaction.delete(doc.ref);
                });
            }
        }, check);
        await drainQuery(db.collection('aiOperationReservations').where('uid', '==', uid), async docs => {
            const bucket = deps.bucket();
            for (const doc of docs) {
                // Generated content first: chunks, the stored result file (its path follows from the key), a recorded path.
                // If this run stops after it, the reservation is still there and the next run repeats it.
                await db.recursiveDelete(doc.ref.collection('resultChunks'));
                const paths = new Set([operationResultPath(doc.id)]);
                const recorded = doc.get('resultStoragePath');
                if (typeof recorded === 'string' && recorded.startsWith('ai-operation-results/')) paths.add(recorded);
                for (const path of paths) await bucket.file(path).delete({ ignoreNotFound: true });
                // Then the move, from the reservation as it is now: a finisher that settled the cost after the query
                // (chargedUsd, budgetSettled) is in the entry. Entry and removal commit together.
                await db.runTransaction(async transaction => {
                    const fresh = await transaction.get(doc.ref);
                    if (!fresh.exists) return;
                    const data = fresh.data() ?? {};
                    const reconciliation = data.costReconciliation && typeof data.costReconciliation === 'object'
                        ? pick(data.costReconciliation, { decision: 'string', actualCostUsd: 'number', previousAccounted: 'number', at: 'time' })
                        : null;
                    transaction.set(ledgerRef(doc.ref.path), ledger('aiOperationReservation', {
                        ...pick(data, {
                            operation: 'string', status: 'string', model: 'string', modelUsed: 'string', provider: 'string',
                            budgetDate: 'string', reservedUsd: 'number', estimatedCostUsd: 'number', chargedUsd: 'number',
                            costUsd: 'number', budgetSettled: 'boolean', createdAt: 'time', updatedAt: 'time',
                        }),
                        ...(reconciliation ? { reconciliation } : {}),
                    }));
                    transaction.delete(doc.ref);
                });
            }
        }, check);
        const policy = db.collection('aiBudgetPolicies').doc(budgetPolicyKey(uid));
        const policySnapshot = await policy.get();
        const audits = await policy.collection('audit').get();
        if (policySnapshot.get('uid') === uid || audits.docs.some(doc => doc.get('uid') === uid)) {
            const batch = db.batch();
            if (policySnapshot.exists) {
                batch.set(ledgerRef(policy.path), ledger('aiBudgetPolicy', pick(policySnapshot.data() ?? {}, { dailyLimitUsd: 'number', updatedAt: 'time' })));
            }
            for (const audit of audits.docs) {
                batch.set(ledgerRef(audit.ref.path), ledger('aiBudgetPolicyAudit', pick(audit.data(), {
                    operation: 'string', at: 'time', previousDailyLimitUsd: 'number', dailyLimitUsd: 'number',
                })));
            }
            await batch.commit();
            await db.recursiveDelete(policy);
        }
    }

    /** Every top-level document and key a whole-account deletion removes (first pass and post-deletion sweep). */
    async function deleteAccountDocuments(uid: string, email: string | null, check: () => void) {
        for (const { collection, field } of ACCOUNT_TOP_LEVEL_DELETE) {
            await deleteWhere(db.collection(collection).where(field, '==', uid), check);
        }
        const invitations = db.collection('onboardingInvitations');
        await deleteWhere(invitations.where('acceptedBy', '==', uid), check);
        if (email) await deleteWhere(invitations.where('email', '==', email.toLowerCase()), check);
        const batch = db.batch();
        batch.delete(db.collection('admins').doc(uid));
        batch.delete(db.collection('userAccess').doc(uid));
        // Rate limit documents keyed by a digest of the uid (the others carry a `uid` field, deleted above).
        for (const id of [
            `admin-user-update-${sha256(uid)}`, `image_budget_admin_${sha256(uid)}`,
            ...ONBOARDING_OPERATIONS.map(operation => `onboarding_${operation}_${sha256(uid)}`),
        ]) batch.delete(db.collection('serverRateLimits').doc(id));
        await batch.commit();
        await db.recursiveDelete(db.collection('users').doc(uid));
    }

    async function deleteAccountFiles(uid: string, check: () => void) {
        const bucket = deps.bucket();
        for (const prefix of ACCOUNT_STORAGE_PREFIXES) {
            await bucket.deleteFiles({ prefix: prefix.replace('{uid}', uid), force: true });
            check();
        }
    }

    /** The whole-account deletion list, documents then files. The post-deletion sweep runs it again in full. */
    async function deleteWholeAccount(uid: string, email: string | null, check: () => void) {
        await deleteGeuttunDocuments(uid, check);
        await anonymizeAuthorFields(uid, email, check);
        await anonymizeKeptRecords(uid, now(), check);
        await deleteAccountDocuments(uid, email, check);
    }

    /**
     * Video jobs are canceled or asked to stop inside a transaction on the job, and the worker's claim refuses a
     * locked account (videoStudio/processor.ts `claimJob`), so a job cannot start between this check and the lock.
     */
    async function drain(uid: string, scope: DeletionScope): Promise<number> {
        if (scope !== 'account') return 0;
        const at = now();
        let active = 0;
        const jobs = await db.collection('video_studio_jobs').where('userId', '==', uid).select().get();
        for (const { ref } of jobs.docs) {
            const stillActive = await db.runTransaction(async transaction => {
                const job = await transaction.get(ref);
                const status = String(job.get('status') || '');
                if (!job.exists || TERMINAL_VIDEO_STATUSES.has(status)) return false;
                if (ACTIVE_VIDEO_STATUSES.has(status) && millis(job.get('leaseExpiresAt')) > at) {
                    // Same request as the studio's cancel button; the worker stops at its next safe checkpoint.
                    if (!job.get('cancelRequestedAt')) {
                        transaction.update(ref, {
                            cancelRequestedAt: FieldValue.serverTimestamp(),
                            message: 'Cancellation requested. Processing will stop at the next safe checkpoint.',
                        });
                    }
                    return true;
                }
                transaction.update(ref, {
                    status: 'canceled', message: 'Job canceled before processing.',
                    cancelRequestedAt: FieldValue.serverTimestamp(), canceledAt: FieldValue.serverTimestamp(),
                    leaseExpiresAt: null, nextAttemptAt: null, finishedAt: FieldValue.serverTimestamp(),
                });
                return false;
            });
            if (stillActive) active += 1;
        }
        const reservations = await db.collection('aiOperationReservations').where('uid', '==', uid).get();
        for (const reservation of reservations.docs) {
            if (reservation.get('status') === 'pending' && at - millis(reservation.get('updatedAt')) < IN_FLIGHT_MS) active += 1;
        }
        return active;
    }

    async function deleteAuthUser(uid: string) {
        try {
            await deps.auth.deleteUser(uid);
        } catch (error) {
            if ((error as { code?: unknown })?.code !== 'auth/user-not-found') throw error;
        }
    }

    async function lookupEmail(uid: string): Promise<string | null> {
        try {
            return (await deps.auth.getUser(uid)).email ?? null;
        } catch (error) {
            if ((error as { code?: unknown })?.code === 'auth/user-not-found') return null;
            throw error;
        }
    }

    function result(job: Pick<Job, 'scope' | 'requestId' | 'stagesDone'>, status: DeletionStatus, stage: DeletionStage | null, retryAfterSeconds?: number): DeletionResult {
        return { status, scope: job.scope, requestId: job.requestId, stage, stagesDone: job.stagesDone, ...(retryAfterSeconds ? { retryAfterSeconds } : {}) };
    }

    const lockValues = (scope: DeletionScope, uidHash: string, requestId: string, at: number, expiresIn = JOB_IDLE_MS) => ({
        scope, uidHash, requestId, lockedAt: Timestamp.fromMillis(at), expireAt: Timestamp.fromMillis(at + expiresIn),
    });

    /**
     * Starts or continues a deletion. [authTime] is the caller's ID token `auth_time` (seconds). A new request needs
     * a sign-in within REAUTH_MAX_AGE_SECONDS; continuing needs the same sign-in (or a newer one). [expectedUid] is
     * the account the screen confirmed; a different signed-in account is refused.
     */
    async function start(uid: string, input: { scope: DeletionScope; requestId: string; authTime: number; expectedUid: string }): Promise<DeletionResult> {
        if (input.expectedUid !== uid) {
            throw new DeletionRequestError('account-changed', '삭제를 확인한 계정과 지금 로그인한 계정이 다릅니다.');
        }
        const uidHash = deletionUidHash(uid);
        const jobRef = db.collection(DELETION_JOBS).doc(uidHash);
        const recordRef = db.collection(DELETION_RECORDS).doc(deletionRecordId(uidHash, input.requestId, input.scope));
        const lockRef = deletionLockRef(db, uid);
        const runId = randomUUID();
        const startedAt = now();
        const seconds = startedAt / 1000;
        const freshSignIn = input.authTime > 0 && seconds - input.authTime <= REAUTH_MAX_AGE_SECONDS && input.authTime <= seconds + 60;

        const otherScope: DeletionScope = input.scope === 'account' ? 'geuttun' : 'account';
        const otherRecordRef = db.collection(DELETION_RECORDS).doc(deletionRecordId(uidHash, input.requestId, otherScope));
        const claim = await db.runTransaction(async transaction => {
            const [jobSnapshot, recordSnapshot, otherRecord] = await Promise.all([
                transaction.get(jobRef), transaction.get(recordRef), transaction.get(otherRecordRef),
            ]);
            const stored = jobSnapshot.data();
            if (recordSnapshot.exists) return { kind: 'done' as const };
            // A request ID that already finished in the other scope is never reused for a new deletion.
            if (otherRecord.exists) throw new DeletionRequestError('scope-mismatch', '이미 다른 방식으로 끝난 요청입니다.');
            if (stored?.phase === 'sweep') {
                // A finished whole-account deletion. Only its own requestId (above) is answered.
                throw new DeletionRequestError('account-not-found', '이미 삭제된 계정입니다.');
            }
            const job = asJob(stored);
            if (!job) {
                if (!freshSignIn) throw new DeletionRequestError('reauth-required', '삭제하려면 다시 로그인해 본인을 확인해 주세요.');
                const stages = stagesFor(input.scope);
                const created: Job = {
                    scope: input.scope, requestId: input.requestId, status: 'running', stage: stages[0], stagesDone: [],
                    requestedAt: startedAt, authTime: input.authTime, leaseUntil: startedAt + LEASE_MS, runId,
                };
                transaction.create(jobRef, {
                    ...created, uidHash, attempts: 1, updatedAt: startedAt, expireAt: Timestamp.fromMillis(startedAt + JOB_IDLE_MS),
                });
                // From here on rules and server paths refuse this account's writes (./accountDeletionLock).
                transaction.set(lockRef, lockValues(input.scope, uidHash, input.requestId, startedAt));
                return { kind: 'run' as const, job: created };
            }
            if (job.requestId !== input.requestId) {
                throw new DeletionRequestError('another-request', '진행 중인 삭제 요청이 있습니다. 그 요청을 이어서 진행해 주세요.');
            }
            if (job.scope !== input.scope) throw new DeletionRequestError('scope-mismatch', '진행 중인 요청과 삭제 범위가 다릅니다.');
            // The server finishes a request whose Auth user is already gone (maintenance); report progress only.
            if (stored?.phase === 'finishing') return { kind: 'busy' as const, job };
            const sameSignIn = input.authTime >= job.authTime && startedAt - job.requestedAt <= CONTINUE_WINDOW_SECONDS * 1000;
            if (!freshSignIn && !sameSignIn) throw new DeletionRequestError('reauth-required', '이어서 진행하려면 다시 로그인해 본인을 확인해 주세요.');
            if (job.leaseUntil > startedAt) return { kind: 'busy' as const, job };
            transaction.update(jobRef, {
                status: 'running', leaseUntil: startedAt + LEASE_MS, runId, attempts: FieldValue.increment(1),
                authTime: Math.max(job.authTime, input.authTime), updatedAt: startedAt,
                expireAt: Timestamp.fromMillis(startedAt + JOB_IDLE_MS), failedStage: FieldValue.delete(),
            });
            transaction.set(lockRef, lockValues(job.scope, uidHash, job.requestId, startedAt));
            return { kind: 'run' as const, job: { ...job, runId } };
        });

        if (claim.kind === 'done') {
            return { status: 'completed', scope: input.scope, requestId: input.requestId, stage: null, stagesDone: stagesFor(input.scope) };
        }
        if (claim.kind === 'busy') return result(claim.job, 'running', claim.job.stage, 5);
        return run(uid, uidHash, jobRef, recordRef, claim.job, startedAt);
    }

    /** Updates the job only while [runId] still owns it. */
    async function ownedUpdate(jobRef: DocumentReference, runId: string, values: DocumentData) {
        await db.runTransaction(async transaction => {
            const snapshot = await transaction.get(jobRef);
            if (!snapshot.exists || snapshot.get('runId') !== runId) throw new LeaseLost();
            transaction.update(jobRef, { ...values, updatedAt: now() });
        });
    }

    async function run(uid: string, uidHash: string, jobRef: DocumentReference, recordRef: DocumentReference, job: Job, startedAt: number): Promise<DeletionResult> {
        const stages = stagesFor(job.scope);
        const done = new Set(job.stagesDone);
        const check = () => { if (now() - startedAt > budgetMs) throw new Continue(); };
        let stage: DeletionStage = job.stage;
        const progress = (values: DocumentData) => ownedUpdate(jobRef, job.runId, values);
        try {
            for (let index = Math.max(0, stages.indexOf(job.stage)); index < stages.length; index += 1) {
                stage = stages[index];
                if (done.has(stage)) continue;
                await deps.fault?.(uidHash, stage);
                if (stage === 'drain') {
                    const active = await drain(uid, job.scope);
                    if (active > 0) {
                        await progress({ status: 'waiting', stage, leaseUntil: 0 });
                        return result({ ...job, stagesDone: [...done] }, 'waiting', stage, WAIT_SECONDS);
                    }
                } else if (stage === 'documents') {
                    if (job.scope === 'account') await deleteWholeAccount(uid, await lookupEmail(uid), check);
                    else await deleteGeuttunDocuments(uid, check);
                } else if (stage === 'storage') {
                    if (job.scope === 'account') await deleteAccountFiles(uid, check);
                } else if (stage === 'auth') {
                    // Durable hand-over first: once Auth is gone the user cannot sign in to continue, so the hourly
                    // maintenance finishes a job left in this phase (`finishPendingDeletions`).
                    await progress({ phase: 'finishing', finishUid: uid, finishAfter: now() + LEASE_MS, leaseUntil: now() + LEASE_MS });
                    await deleteAuthUser(uid);
                }
                done.add(stage);
                const next = stages[index + 1] ?? stage;
                await progress({ stage: next, stagesDone: FieldValue.arrayUnion(stage), leaseUntil: now() + LEASE_MS });
                if (index + 1 < stages.length) check();
            }
            await deps.fault?.(uidHash, 'complete');
            await complete(uid, uidHash, jobRef, recordRef, job.runId);
            return result({ ...job, stagesDone: [...done] }, 'completed', null);
        } catch (error) {
            if (error instanceof LeaseLost) return result({ ...job, stagesDone: [...done] }, 'running', stage, 5);
            if (error instanceof Continue) {
                await progress({ status: 'running', stage, leaseUntil: 0 }).catch(() => undefined);
                return result({ ...job, stagesDone: [...done] }, 'running', stage, 1);
            }
            console.error('[accountDeletion] stage failed', { uidHash, stage, code: (error as { code?: unknown })?.code ?? null });
            await progress({ status: 'failed', stage, failedStage: stage, leaseUntil: 0 }).catch(() => undefined);
            return result({ ...job, stagesDone: [...done] }, 'failed', stage);
        }
    }

    /** Completion record, job and lock in one transaction owned by [runId]. */
    async function complete(uid: string, uidHash: string, jobRef: DocumentReference, recordRef: DocumentReference, runId: string) {
        await db.runTransaction(async transaction => {
            const snapshot = await transaction.get(jobRef);
            const job = asJob(snapshot.data());
            if (!job || snapshot.get('runId') !== runId) throw new LeaseLost();
            const at = now();
            // Owner decision 2026-12-03: the uid hash and times only.
            transaction.set(recordRef, {
                uidHash, requestedAt: Timestamp.fromMillis(job.requestedAt), completedAt: Timestamp.fromMillis(at),
                expireAt: retentionExpiry('deletionRecord', at),
            });
            const lockRef = deletionLockRef(db, uid);
            if (job.scope === 'account') {
                // Devices can write with an ID token issued before the deletion for up to an hour. The lock stays and the
                // hourly maintenance runs the whole deletion list once more, then forgets the uid (`sweepDeletedAccounts`).
                transaction.set(jobRef, {
                    phase: 'sweep', uid, uidHash, requestId: job.requestId, scope: job.scope, status: 'completed',
                    sweepAfter: at + SWEEP_DELAY_MS, completedAt: at, expireAt: Timestamp.fromMillis(at + SWEEP_EXPIRY_MS),
                });
                transaction.set(lockRef, lockValues('account', uidHash, job.requestId, at, SWEEP_EXPIRY_MS));
            } else {
                transaction.delete(jobRef);
                transaction.delete(lockRef);
                // Devices compare this generation with the last one they applied (docs/account-deletion-device-contract.md)
                // and never upload work queued before it.
                transaction.set(db.collection('users').doc(uid).collection('accountState').doc('geuttunReset'), {
                    resetAt: Timestamp.fromMillis(at), requestId: job.requestId,
                });
            }
        });
    }

    /** The owner's current request, so the screen can continue it after a reload. */
    async function status(uid: string, expectedUid: string): Promise<DeletionResult | null> {
        if (expectedUid !== uid) throw new DeletionRequestError('account-changed', '삭제를 확인한 계정과 지금 로그인한 계정이 다릅니다.');
        const snapshot = await db.collection(DELETION_JOBS).doc(deletionUidHash(uid)).get();
        if (snapshot.get('phase') === 'sweep') return null;
        const job = asJob(snapshot.data());
        if (!job) return null;
        const state: DeletionStatus = snapshot.get('phase') === 'finishing' ? 'running'
            : job.status === 'waiting' || job.status === 'failed' ? job.status : 'running';
        return result(job, state, job.stage, state === 'running' ? 5 : state === 'waiting' ? WAIT_SECONDS : undefined);
    }

    /**
     * A failed finishing/sweep job moves its due time back (1h, 2h, 4h … a day) so it does not hold the front of the
     * next batch, and its expiry moves with it: unfinished clean-up state (and its lock) is never purged.
     */
    async function postpone(ref: DocumentReference, field: 'finishAfter' | 'sweepAfter') {
        await db.runTransaction(async transaction => {
            const snapshot = await transaction.get(ref);
            if (!snapshot.exists) return;
            const failures = (Number(snapshot.get('failures')) || 0) + 1;
            const dueAt = now() + retryDelay(failures);
            transaction.update(ref, { [field]: dueAt, failures, lastFailureAt: now(), expireAt: Timestamp.fromMillis(dueAt + SWEEP_EXPIRY_MS) });
        });
    }

    /**
     * Hourly: finishes whole-account deletions whose call ended after the hand-over to `finishing` (the Auth user may
     * already be gone). Each job is claimed like a call would, so only one runner finishes it.
     */
    async function finishPendingDeletions(): Promise<{ finished: number; failed: number }> {
        const at = now();
        const due = await db.collection(DELETION_JOBS).where('finishAfter', '<=', at).orderBy('finishAfter').limit(20).get();
        let finished = 0;
        let failed = 0;
        for (const doc of due.docs) {
            try {
                const runId = randomUUID();
                const claimed = await db.runTransaction(async transaction => {
                    const snapshot = await transaction.get(doc.ref);
                    if (snapshot.get('phase') !== 'finishing' || Number(snapshot.get('leaseUntil')) > now()) return null;
                    transaction.update(doc.ref, { runId, leaseUntil: now() + LEASE_MS, updatedAt: now() });
                    return { uid: String(snapshot.get('finishUid')), job: asJob(snapshot.data()) };
                });
                if (!claimed?.job || !claimed.uid) continue;
                await deleteAuthUser(claimed.uid);
                const uidHash = deletionUidHash(claimed.uid);
                await complete(claimed.uid, uidHash, doc.ref,
                    db.collection(DELETION_RECORDS).doc(deletionRecordId(uidHash, claimed.job.requestId, claimed.job.scope)), runId);
                finished += 1;
            } catch (error) {
                failed += 1;
                await postpone(doc.ref, 'finishAfter').catch(() => undefined);
                console.error('[accountDeletion] finishing failed', { job: doc.id, code: (error as { code?: unknown })?.code ?? null });
            }
        }
        return { finished, failed };
    }

    /**
     * Hourly: after the token window, runs the whole deletion list (documents, kept-record rewrites, files) once more for
     * every finished whole-account deletion, then removes the lock and the job holding the uid. A job that fails stays
     * for the next hour; the others continue.
     */
    async function sweepDeletedAccounts(): Promise<{ swept: number; failed: number }> {
        const at = now();
        const due = await db.collection(DELETION_JOBS).where('sweepAfter', '<=', at).orderBy('sweepAfter').limit(20).get();
        let swept = 0;
        let failed = 0;
        for (const job of due.docs) {
            const uid = job.get('uid');
            if (job.get('phase') !== 'sweep' || typeof uid !== 'string') continue;
            try {
                await deleteWholeAccount(uid, null, unlimited);
                await deleteAccountFiles(uid, unlimited);
                const batch = db.batch();
                batch.delete(deletionLockRef(db, uid));
                batch.delete(job.ref);
                await batch.commit();
                swept += 1;
            } catch (error) {
                failed += 1;
                await postpone(job.ref, 'sweepAfter').catch(() => undefined);
                console.error('[accountDeletion] sweep failed', { job: job.id, code: (error as { code?: unknown })?.code ?? null });
            }
        }
        return { swept, failed };
    }

    /**
     * Expired documents that may go. A job still finishing or sweeping, and the lock of such a job, stay whatever their
     * expireAt says: they are the only record of clean-up that is not done yet.
     */
    async function purgeable(name: string, docs: QueryDocumentSnapshot[]): Promise<QueryDocumentSnapshot[]> {
        const unfinished = (doc: { get(field: string): unknown }) => doc.get('phase') === 'finishing' || doc.get('phase') === 'sweep';
        if (name === DELETION_JOBS) return docs.filter(doc => !unfinished(doc));
        if (name !== DELETION_LOCKS) return docs;
        const keep = await Promise.all(docs.map(async doc => {
            const hash = doc.get('uidHash');
            if (typeof hash !== 'string') return false;
            const job = await db.collection(DELETION_JOBS).doc(hash).get();
            return job.exists && unfinished(job);
        }));
        return docs.filter((_, index) => !keep[index]);
    }

    /** Deletes kept records whose retention ended (backstop for the Firestore TTL policy on `expireAt`). */
    async function purgeExpired(): Promise<Record<string, number | string>> {
        const cutoff = Timestamp.fromMillis(now());
        const counts: Record<string, number | string> = {};
        const collections: Array<[string, boolean]> = [
            ['activityLogs', false], [AI_COST_LEDGER, false], ['aiDailyBudgets', false], ['aiOperationReservations', true],
            ['aiBudgetPolicies', true], [DELETION_RECORDS, false], [DELETION_JOBS, false], [DELETION_LOCKS, false],
        ];
        for (const [name, recursive] of collections) {
            let count = 0;
            try {
                const reference: CollectionReference = db.collection(name);
                for (let round = 0; round < 20; round += 1) {
                    const snapshot = await reference.where('expireAt', '<=', cutoff).limit(PAGE).get();
                    if (snapshot.empty) break;
                    const docs = await purgeable(name, snapshot.docs);
                    if (recursive) for (const doc of docs) await db.recursiveDelete(doc.ref);
                    else await commitInBatches(docs, (batch, doc) => batch.delete(doc.ref));
                    count += docs.length;
                    if (snapshot.size < PAGE) break;
                }
                counts[name] = count;
            } catch (error) {
                counts[name] = 'failed';
                console.error('[accountDeletion] purge failed', { collection: name, code: (error as { code?: unknown })?.code ?? null });
            }
        }
        return counts;
    }

    /**
     * Finishes clean-up records a finisher left (aiResultCleanups): it wrote result chunks or a file, then stopped or
     * failed before keeping or removing them. Records younger than 15 minutes may belong to a finisher still running.
     * - Released (record only): the reservation exists, is not being deleted and records this content
     *   (resultChunkCount / resultStoragePath): the daily resultExpiresAt clean-up owns it from then on.
     * - Waiting: the reservation is still pending and the record is younger than RESULT_PENDING_GRACE_MS.
     * - Removed (content, then record): anything else — no reservation, an account being deleted, a terminal
     *   reservation that does not reference this content, or a pending one past the grace period. Without this, content
     *   stored by a finisher that died before its final transaction would have no reference and no expiry at all.
     */
    async function cleanupAbandonedResults(): Promise<{ removed: number; released: number; waiting: number; failed: number }> {
        const result = { removed: 0, released: 0, waiting: 0, failed: 0 };
        const cutoff = Timestamp.fromMillis(now() - 15 * MINUTE);
        const due = await db.collection(AI_RESULT_CLEANUPS).where('createdAt', '<=', cutoff).limit(PAGE).get();
        for (const record of due.docs) {
            try {
                const path = record.get('reservationPath');
                if (typeof path !== 'string' || !/^aiOperationReservations\/[^/]+$/.test(path)) {
                    await record.ref.delete();
                    continue;
                }
                const reservation = await db.doc(path).get();
                const owner = reservation.get('uid');
                const deleting = typeof owner === 'string' && owner !== '' &&
                    (await db.collection(DELETION_LOCKS).doc(owner).get()).get('scope') === 'account';
                const file = record.get('storagePath');
                // Released only when the reservation records exactly this content (its resultExpiresAt clean-up then
                // owns it). A reservation merely existing is not enough: a finisher that stopped after storing content
                // and before its final transaction leaves the reservation pending with no reference to it.
                const confirmed = reservation.exists && !deleting &&
                    (record.get('chunks') !== true || Number(reservation.get('resultChunkCount')) > 0) &&
                    (typeof file !== 'string' || reservation.get('resultStoragePath') === file);
                if (confirmed) {
                    await record.ref.delete();
                    result.released++;
                    continue;
                }
                // Still pending and recent: a slow finisher may yet confirm it (function runs end well within this).
                const createdAt = record.get('createdAt');
                const age = now() - (createdAt instanceof Timestamp ? createdAt.toMillis() : 0);
                if (reservation.exists && !deleting && reservation.get('status') === 'pending' && age < RESULT_PENDING_GRACE_MS) {
                    result.waiting++;
                    continue;
                }
                if (record.get('chunks') === true) await db.recursiveDelete(db.doc(path).collection('resultChunks'));
                if (typeof file === 'string' && file.startsWith('ai-operation-results/')) {
                    await deps.bucket().file(file).delete({ ignoreNotFound: true });
                }
                await record.ref.delete();
                result.removed++;
            } catch (error) {
                result.failed++;
                console.error('[accountDeletion] result clean-up failed', { code: (error as { code?: unknown })?.code ?? null });
            }
        }
        return result;
    }

    return { start, status, finishPendingDeletions, sweepDeletedAccounts, purgeExpired, cleanupAbandonedResults };
}
