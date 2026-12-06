// Callable functions refuse an account whose deletion is running (./accountDeletionLock).
import { HttpsError } from 'firebase-functions/v2/https';
import { AccountDeletionLockedError, assertNotDeleting } from './accountDeletionLock';
import { db } from './firestore';

/** Throws `failed-precondition` while [uid] is being deleted; [geuttun] also refuses during a 그뚠-only deletion. */
export async function refuseDeletingAccount(uid: string, options: { geuttun?: boolean } = {}): Promise<void> {
    try {
        await assertNotDeleting(db, uid, options);
    } catch (error) {
        if (error instanceof AccountDeletionLockedError) throw new HttpsError('failed-precondition', error.message, { reason: 'account-deletion' });
        throw error;
    }
}
