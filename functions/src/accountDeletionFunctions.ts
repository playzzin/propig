// Cloud Functions for account deletion (logic: ./accountDeletion.ts, scope: ./shared/accountDeletionCatalog.ts).
import { getAuth } from 'firebase-admin/auth';
import { getStorage } from 'firebase-admin/storage';
import { logger } from 'firebase-functions';
import { HttpsError, onCall } from 'firebase-functions/v2/https';
import { onSchedule } from 'firebase-functions/v2/scheduler';
import { z } from 'zod';
import {
    createAccountDeletion, DELETION_TEST_FAULTS, DeletionRequestError, type DeletionDeps,
} from './accountDeletion';
import { db } from './firestore';
import { DELETION_CONFIRMATION, type DeletionStage } from './shared/accountDeletionCatalog';

const region = 'asia-northeast3';

/**
 * Failure injection for the emulator checks only (scripts/verify-account-deletion-emulator.mjs): a
 * `accountDeletionTestFaults/{uidHash}` document with `stage` makes that stage throw. Never active outside a
 * `demo-*` project in the Functions emulator.
 */
const emulatorFaults = process.env.FUNCTIONS_EMULATOR === 'true' && /^demo-/.test(process.env.GCLOUD_PROJECT ?? '');
const fault: DeletionDeps['fault'] = emulatorFaults
    ? async (uidHash: string, stage: DeletionStage) => {
        const snapshot = await db.collection(DELETION_TEST_FAULTS).doc(uidHash).get();
        if (snapshot.get('stage') === stage) throw Object.assign(new Error('injected failure'), { code: 'test/injected' });
    }
    : undefined;

const deletion = createAccountDeletion({
    db,
    bucket: () => getStorage().bucket(),
    auth: getAuth(),
    fault,
});

const request = z.discriminatedUnion('op', [
    z.object({ op: z.literal('status') }).strict(),
    z.object({
        op: z.literal('start'),
        scope: z.enum(['account', 'geuttun']),
        requestId: z.string().regex(/^[a-f0-9]{32}$/),
        confirmation: z.literal(DELETION_CONFIRMATION),
    }).strict(),
]);

export const accountDeletion = onCall({
    region, timeoutSeconds: 540, memory: '512MiB', maxInstances: 5, concurrency: 4,
}, async call => {
    const uid = call.auth?.uid;
    if (!uid) throw new HttpsError('unauthenticated', '로그인이 필요합니다.');
    if (uid.length > 128 || uid.includes('/') || uid === '.' || uid === '..' || /^__.*__$/.test(uid)) {
        throw new HttpsError('permission-denied', '계정 정보를 확인해 주세요.');
    }
    const parsed = request.safeParse(call.data);
    if (!parsed.success) throw new HttpsError('invalid-argument', '삭제 요청의 입력값을 확인해 주세요.');
    const input = parsed.data;
    if (input.op === 'status') return { job: await deletion.status(uid) };

    const authTime = Number(call.auth?.token?.auth_time);
    try {
        return await deletion.start(uid, { scope: input.scope, requestId: input.requestId, authTime: Number.isFinite(authTime) ? authTime : 0 });
    } catch (error) {
        if (error instanceof DeletionRequestError) {
            const code = error.reason === 'reauth-required' ? 'unauthenticated'
                : error.reason === 'account-not-found' ? 'not-found' : 'failed-precondition';
            throw new HttpsError(code, error.message, { reason: error.reason });
        }
        logger.error('Account deletion request failed.', { code: (error as { code?: unknown })?.code ?? null });
        throw new HttpsError('internal', '삭제를 진행하지 못했습니다. 잠시 뒤 다시 시도해 주세요.');
    }
});

/** Hourly: post-deletion sweep for writes made with tokens issued before the deletion, then expired kept records. */
export const accountDeletionMaintenance = onSchedule({
    schedule: 'every 60 minutes', timeZone: 'Asia/Seoul', region,
    timeoutSeconds: 540, memory: '512MiB', maxInstances: 1, retryCount: 0,
}, async () => {
    const swept = await deletion.sweepDeletedAccounts();
    const purged = await deletion.purgeExpired();
    logger.info('Account deletion maintenance complete.', { swept, purged });
});
