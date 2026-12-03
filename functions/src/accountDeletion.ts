// Account deletion (Google Play policy, release checklist A7). Scope and retention:
// docs/account-data-inventory.md, owner decision 2026-12-03, shared list in ./shared/accountDeletionCatalog.
//
// Order: drain in-flight work → delete/anonymize documents → delete Storage files → delete the Auth user
// (whole account only). The job document `accountDeletions/{uidHash}` records the stage; every step queries by
// the uid again, so running the same request again continues where it stopped. A finished request leaves
// `accountDeletionRecords/{sha256(uidHash:requestId)}` with the uid hash and times only, so the same request sent
// twice answers "completed" without doing anything.
//
// This module takes its Firestore, Storage and Auth handles as arguments so the emulator checks can run it.
import { createHash, randomUUID } from 'node:crypto';
import {
    FieldValue, Timestamp,
    type CollectionReference, type DocumentData, type DocumentReference, type Firestore, type Query,
    type QueryDocumentSnapshot, type WriteBatch,
} from 'firebase-admin/firestore';
import {
    ACCOUNT_STORAGE_PREFIXES, ACCOUNT_TOP_LEVEL_DELETE, CONTINUE_WINDOW_SECONDS, DELETED_USER, GEUTTUN_USER_COLLECTIONS,
    REAUTH_MAX_AGE_SECONDS, RETENTION, stagesFor, type DeletionScope, type DeletionStage, type RetentionKind,
} from './shared/accountDeletionCatalog';

export const DELETION_JOBS = 'accountDeletions';
export const DELETION_RECORDS = 'accountDeletionRecords';
/** Emulator-only fault injection (see `functions/src/accountDeletionFunctions.ts`). */
export const DELETION_TEST_FAULTS = 'accountDeletionTestFaults';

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
const TERMINAL_VIDEO_STATUSES = new Set(['completed', 'failed', 'canceled']);
const ACTIVE_VIDEO_STATUSES = new Set(['running', 'uploading']);
/** Fields of an AI operation reservation that hold generated content or request text (cost fields stay). */
const RESERVATION_CONTENT_FIELDS = ['result', 'resultChunkCount', 'prompt', 'request', 'input', 'output', 'plan', 'payload'];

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
export type DeletionDeps = {
    db: Firestore;
    bucket: () => DeletionBucket;
    auth: DeletionAuth;
    now?: () => number;
    /** Wall time one call may spend before it hands back `running` (the client calls again). */
    budgetMs?: number;
    /** Emulator checks only: throws to simulate a failure at the start of [stage]. */
    fault?: (uidHash: string, stage: DeletionStage) => Promise<void>;
};

export class DeletionRequestError extends Error {
    constructor(
        public readonly reason: 'reauth-required' | 'scope-mismatch' | 'another-request' | 'account-not-found',
        message: string,
    ) {
        super(message);
        this.name = 'DeletionRequestError';
    }
}

/** Not an error: the time budget of this call ran out between two idempotent steps. */
class Continue extends Error {}

const sha256 = (value: string) => createHash('sha256').update(value).digest('hex');
/** The irreversible uid value kept in deletion jobs and records. */
export const deletionUidHash = (uid: string) => sha256('propig-account-deletion:v1\0' + uid);
export const deletionRecordId = (uidHash: string, requestId: string) => sha256(uidHash + ':' + requestId);
/** Same digest as functions/src/habitDesktopAuth.ts `digest`. */
const desktopAccountKey = (uid: string) => createHash('sha256').update(uid).digest('base64url');
/** Same key as functions/src/api/imageBudgetOperations.ts `imageBudgetPolicyKey`. */
const budgetPolicyKey = (uid: string) => sha256(uid);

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

export function createAccountDeletion(deps: DeletionDeps) {
    const { db } = deps;
    const now = deps.now ?? Date.now;
    const budgetMs = deps.budgetMs ?? 7 * MINUTE;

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

    /** `devices` keeps the control tower's removeDevice order: requests, slots and displays before the widgets and the device. */
    async function deleteDevices(uid: string, check: () => void) {
        const devices = db.collection('users').doc(uid).collection('devices');
        for (;;) {
            const snapshot = await devices.limit(50).get();
            if (snapshot.empty) return;
            for (const device of snapshot.docs) {
                for (const child of ['changeRequests', 'changeSlots', 'displays']) await db.recursiveDelete(device.ref.collection(child));
                await db.recursiveDelete(device.ref);
                check();
            }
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
        // The earlier settings screen stored a name or email string in system_settings/ai.updatedBy.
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

    /** Kept records (owner decision 2026-12-03): activity log 1 year, AI cost ledger 5 years. */
    async function anonymizeKeptRecords(uid: string, uidHash: string, at: number, check: () => void) {
        const anonymizedAt = Timestamp.fromMillis(at);
        await updateWhere(db.collection('activityLogs').where('actor.uid', '==', uid), {
            'actor.uid': DELETED_USER, 'actor.email': null, userAgent: null,
            anonymizedAt, expireAt: retentionExpiry('activityLog', at),
        }, check);
        // Logs of admin actions on this person (for example a role change) name them as the target.
        await updateWhere(db.collection('activityLogs').where('target.id', '==', uid),
            { 'target.id': DELETED_USER, 'target.label': null, 'target.path': null }, check);

        const ledger = { uid: DELETED_USER, anonymizedAt, expireAt: retentionExpiry('aiCostLedger', at) };
        await updateWhere(db.collection('aiDailyBudgets').where('uid', '==', uid), ledger, check);
        await drainQuery(db.collection('aiOperationReservations').where('uid', '==', uid), async docs => {
            for (const doc of docs) {
                await db.recursiveDelete(doc.ref.collection('resultChunks'));
                const content = Object.fromEntries(RESERVATION_CONTENT_FIELDS.map(field => [field, FieldValue.delete()]));
                // The stored result file is removed in the storage stage; the marker finds it again after a rerun.
                const file = typeof doc.get('resultStoragePath') === 'string' ? { accountDeletionFiles: uidHash } : {};
                await doc.ref.update({ ...ledger, ...content, ...file });
            }
        }, check);
        const policy = db.collection('aiBudgetPolicies').doc(budgetPolicyKey(uid));
        await updateWhere(policy.collection('audit').where('uid', '==', uid), ledger, check);
        const snapshot = await policy.get();
        if (snapshot.exists && snapshot.get('uid') === uid) await policy.update(ledger);
    }

    async function deleteAccountDocuments(uid: string, email: string | null, check: () => void) {
        for (const { collection, field } of ACCOUNT_TOP_LEVEL_DELETE) {
            await deleteWhere(db.collection(collection).where(field, '==', uid), check);
        }
        const hashedLimits = [`admin-user-update-${sha256(uid)}`, `image_budget_admin_${sha256(uid)}`];
        const invitations = db.collection('onboardingInvitations');
        await deleteWhere(invitations.where('acceptedBy', '==', uid), check);
        if (email) await deleteWhere(invitations.where('email', '==', email.toLowerCase()), check);
        const batch = db.batch();
        batch.delete(db.collection('admins').doc(uid));
        batch.delete(db.collection('userAccess').doc(uid));
        for (const id of hashedLimits) batch.delete(db.collection('serverRateLimits').doc(id));
        await batch.commit();
        await db.recursiveDelete(db.collection('users').doc(uid));
    }

    async function drain(uid: string, scope: DeletionScope): Promise<number> {
        if (scope !== 'account') return 0;
        const at = now();
        let active = 0;
        const jobs = await db.collection('video_studio_jobs').where('userId', '==', uid).get();
        for (const job of jobs.docs) {
            const status = String(job.get('status') || '');
            if (TERMINAL_VIDEO_STATUSES.has(status)) continue;
            const lease = job.get('leaseExpiresAt');
            const leaseMs = lease instanceof Timestamp ? lease.toMillis() : typeof lease === 'number' ? lease : 0;
            if (ACTIVE_VIDEO_STATUSES.has(status) && leaseMs > at) {
                // Same request as the studio's cancel button; the worker stops at its next safe checkpoint.
                if (!job.get('cancelRequestedAt')) {
                    await job.ref.update({
                        cancelRequestedAt: FieldValue.serverTimestamp(),
                        message: 'Cancellation requested. Processing will stop at the next safe checkpoint.',
                    });
                }
                active += 1;
                continue;
            }
            await job.ref.update({
                status: 'canceled', message: 'Job canceled before processing.',
                cancelRequestedAt: FieldValue.serverTimestamp(), canceledAt: FieldValue.serverTimestamp(),
                leaseExpiresAt: null, nextAttemptAt: null, finishedAt: FieldValue.serverTimestamp(),
            });
        }
        const reservations = await db.collection('aiOperationReservations').where('uid', '==', uid).get();
        for (const reservation of reservations.docs) {
            if (reservation.get('status') !== 'pending') continue;
            const updated = reservation.get('updatedAt');
            const updatedMs = updated instanceof Timestamp ? updated.toMillis() : typeof updated === 'number' ? updated : 0;
            if (at - updatedMs < IN_FLIGHT_MS) active += 1;
        }
        return active;
    }

    async function deleteStorage(uid: string, uidHash: string, scope: DeletionScope, check: () => void) {
        if (scope !== 'account') return;
        const bucket = deps.bucket();
        for (const prefix of ACCOUNT_STORAGE_PREFIXES) {
            await bucket.deleteFiles({ prefix: prefix.replace('{uid}', uid), force: true });
            check();
        }
        await drainQuery(db.collection('aiOperationReservations').where('accountDeletionFiles', '==', uidHash), async docs => {
            for (const doc of docs) {
                const path = doc.get('resultStoragePath');
                if (typeof path === 'string' && path) await bucket.file(path).delete({ ignoreNotFound: true });
                await doc.ref.update({
                    resultStoragePath: FieldValue.delete(), resultSha256: FieldValue.delete(), accountDeletionFiles: FieldValue.delete(),
                });
            }
        }, check);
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

    /**
     * Starts or continues a deletion. [authTime] is the caller's ID token `auth_time` (seconds). A new request needs
     * a sign-in within REAUTH_MAX_AGE_SECONDS; continuing needs the same sign-in (or a newer one).
     */
    async function start(uid: string, input: { scope: DeletionScope; requestId: string; authTime: number }): Promise<DeletionResult> {
        const uidHash = deletionUidHash(uid);
        const jobRef = db.collection(DELETION_JOBS).doc(uidHash);
        const recordRef = db.collection(DELETION_RECORDS).doc(deletionRecordId(uidHash, input.requestId));
        const runId = randomUUID();
        const startedAt = now();
        const seconds = startedAt / 1000;
        const freshSignIn = input.authTime > 0 && seconds - input.authTime <= REAUTH_MAX_AGE_SECONDS && input.authTime <= seconds + 60;

        const claim = await db.runTransaction(async transaction => {
            const [jobSnapshot, recordSnapshot] = await Promise.all([transaction.get(jobRef), transaction.get(recordRef)]);
            const stored = jobSnapshot.data();
            if (recordSnapshot.exists) return { kind: 'done' as const };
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
                return { kind: 'run' as const, job: created };
            }
            if (job.requestId !== input.requestId) {
                throw new DeletionRequestError('another-request', '진행 중인 삭제 요청이 있습니다. 그 요청을 이어서 진행해 주세요.');
            }
            if (job.scope !== input.scope) throw new DeletionRequestError('scope-mismatch', '진행 중인 요청과 삭제 범위가 다릅니다.');
            const sameSignIn = input.authTime >= job.authTime && startedAt - job.requestedAt <= CONTINUE_WINDOW_SECONDS * 1000;
            if (!freshSignIn && !sameSignIn) throw new DeletionRequestError('reauth-required', '이어서 진행하려면 다시 로그인해 본인을 확인해 주세요.');
            if (job.leaseUntil > startedAt) return { kind: 'busy' as const, job };
            transaction.update(jobRef, {
                status: 'running', leaseUntil: startedAt + LEASE_MS, runId, attempts: FieldValue.increment(1),
                authTime: Math.max(job.authTime, input.authTime), updatedAt: startedAt,
                expireAt: Timestamp.fromMillis(startedAt + JOB_IDLE_MS), failedStage: FieldValue.delete(),
            });
            return { kind: 'run' as const, job: { ...job, runId } };
        });

        if (claim.kind === 'done') {
            return { status: 'completed', scope: input.scope, requestId: input.requestId, stage: null, stagesDone: stagesFor(input.scope) };
        }
        if (claim.kind === 'busy') return result(claim.job, 'running', claim.job.stage, 5);
        return run(uid, uidHash, jobRef, recordRef, claim.job, startedAt);
    }

    async function run(uid: string, uidHash: string, jobRef: DocumentReference, recordRef: DocumentReference, job: Job, startedAt: number): Promise<DeletionResult> {
        const stages = stagesFor(job.scope);
        const done = new Set(job.stagesDone);
        const check = () => { if (now() - startedAt > budgetMs) throw new Continue(); };
        let stage: DeletionStage = job.stage;
        const progress = (values: DocumentData) => jobRef.update({ ...values, updatedAt: now() });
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
                    await deleteGeuttunDocuments(uid, check);
                    if (job.scope === 'account') {
                        const email = await lookupEmail(uid);
                        await anonymizeAuthorFields(uid, email, check);
                        await anonymizeKeptRecords(uid, uidHash, now(), check);
                        await deleteAccountDocuments(uid, email, check);
                    }
                } else if (stage === 'storage') {
                    await deleteStorage(uid, uidHash, job.scope, check);
                } else if (stage === 'auth') {
                    await deleteAuthUser(uid);
                }
                done.add(stage);
                const next = stages[index + 1] ?? stage;
                await progress({ stage: next, stagesDone: FieldValue.arrayUnion(stage), leaseUntil: now() + LEASE_MS });
                if (index + 1 < stages.length) check();
            }
            await complete(uid, uidHash, jobRef, recordRef, job);
            return result({ ...job, stagesDone: [...done] }, 'completed', null);
        } catch (error) {
            if (error instanceof Continue) {
                await progress({ status: 'running', stage, leaseUntil: 0 });
                return result({ ...job, stagesDone: [...done] }, 'running', stage, 1);
            }
            console.error('[accountDeletion] stage failed', { uidHash, stage, code: (error as { code?: unknown })?.code ?? null });
            await progress({ status: 'failed', stage, failedStage: stage, leaseUntil: 0 }).catch(() => undefined);
            return result({ ...job, stagesDone: [...done] }, 'failed', stage);
        }
    }

    async function complete(uid: string, uidHash: string, jobRef: DocumentReference, recordRef: DocumentReference, job: Job) {
        const at = now();
        const batch = db.batch();
        // Owner decision 2026-12-03: the uid hash and times only.
        batch.set(recordRef, {
            uidHash, requestedAt: Timestamp.fromMillis(job.requestedAt), completedAt: Timestamp.fromMillis(at),
            expireAt: retentionExpiry('deletionRecord', at),
        });
        if (job.scope === 'account') {
            // Devices can write with an ID token issued before the deletion for up to an hour. The hourly
            // maintenance removes those writes once, then forgets the uid (`sweepDeletedAccounts`).
            batch.set(jobRef, {
                phase: 'sweep', uid, uidHash, requestId: job.requestId, scope: job.scope, status: 'completed',
                sweepAfter: at + SWEEP_DELAY_MS, completedAt: at, expireAt: Timestamp.fromMillis(at + SWEEP_EXPIRY_MS),
            });
        } else {
            batch.delete(jobRef);
            // Devices see this marker (docs/account-deletion-device-contract.md) and ask before clearing local copies.
            batch.set(db.collection('users').doc(uid).collection('accountState').doc('geuttunReset'), {
                resetAt: Timestamp.fromMillis(at), requestId: job.requestId,
            });
        }
        await batch.commit();
    }

    /** The owner's current request, so the screen can continue it after a reload. */
    async function status(uid: string): Promise<DeletionResult | null> {
        const snapshot = await db.collection(DELETION_JOBS).doc(deletionUidHash(uid)).get();
        if (snapshot.get('phase') === 'sweep') return null;
        const job = asJob(snapshot.data());
        if (!job) return null;
        const state: DeletionStatus = job.status === 'waiting' || job.status === 'failed' ? job.status : 'running';
        return result(job, state, job.stage, state === 'running' ? 5 : state === 'waiting' ? WAIT_SECONDS : undefined);
    }

    /** Hourly: removes what devices wrote after a whole-account deletion, then drops the uid from the job. */
    async function sweepDeletedAccounts(): Promise<number> {
        const at = now();
        const due = await db.collection(DELETION_JOBS).where('phase', '==', 'sweep').limit(50).get();
        let swept = 0;
        const unlimited = () => undefined;
        for (const job of due.docs) {
            const uid = job.get('uid');
            if (typeof uid !== 'string' || Number(job.get('sweepAfter')) > at) continue;
            await deleteGeuttunDocuments(uid, unlimited);
            await deleteWhere(db.collection('serverRateLimits').where('uid', '==', uid), unlimited);
            await db.recursiveDelete(db.collection('users').doc(uid));
            await job.ref.delete();
            swept += 1;
        }
        return swept;
    }

    /** Deletes kept records whose retention ended (backstop for the Firestore TTL policy on `expireAt`). */
    async function purgeExpired(): Promise<Record<string, number>> {
        const cutoff = Timestamp.fromMillis(now());
        const counts: Record<string, number> = {};
        const collections: Array<[string, boolean]> = [
            ['activityLogs', false], ['aiDailyBudgets', false], ['aiOperationReservations', true],
            ['aiBudgetPolicies', true], [DELETION_RECORDS, false], [DELETION_JOBS, false],
        ];
        for (const [name, recursive] of collections) {
            counts[name] = 0;
            const reference: CollectionReference = db.collection(name);
            for (let round = 0; round < 20; round += 1) {
                const snapshot = await reference.where('expireAt', '<=', cutoff).limit(PAGE).get();
                if (snapshot.empty) break;
                if (recursive) for (const doc of snapshot.docs) await db.recursiveDelete(doc.ref);
                else await commitInBatches(snapshot.docs, (batch, doc) => batch.delete(doc.ref));
                counts[name] += snapshot.size;
                if (snapshot.size < PAGE) break;
            }
        }
        return counts;
    }

    return { start, status, sweepDeletedAccounts, purgeExpired };
}
