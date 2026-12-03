// Write boundary while an account deletion runs (docs/account-deletion.md "삭제 중 쓰기 잠금").
// The deletion engine writes `accountDeletionLocks/{uid}` when a request is claimed, before anything is drained or
// deleted. Firestore rules (firestore.rules `deletionLocked`) and the server write paths below refuse writes for
// that uid while it exists:
//   scope 'account' → every write of that account; scope 'geuttun' → writes of 그뚠 data.
// The lock of a whole-account deletion stays until the post-deletion sweep, so ID tokens issued before the deletion
// (valid up to an hour) cannot write anything back.
import type { Firestore, Transaction } from 'firebase-admin/firestore';

export const DELETION_LOCKS = 'accountDeletionLocks';
export type DeletionLockScope = 'account' | 'geuttun';

export class AccountDeletionLockedError extends Error {
    constructor(public readonly scope: DeletionLockScope) {
        super(scope === 'account' ? '계정 삭제가 진행 중입니다.' : '그뚠 데이터 삭제가 진행 중입니다.');
        this.name = 'AccountDeletionLockedError';
    }
}

const validUid = (uid: unknown): uid is string =>
    typeof uid === 'string' && uid.length > 0 && uid.length <= 128 && !uid.includes('/') && uid !== '.' && uid !== '..' && !/^__.*__$/.test(uid);

export const deletionLockRef = (db: Pick<Firestore, 'collection'>, uid: string) => db.collection(DELETION_LOCKS).doc(uid);

/** The lock's scope for [uid], or null. Reads inside [transaction] when given, so a commit races with the lock. */
export async function readDeletionLock(
    db: Pick<Firestore, 'collection'>, uid: unknown, transaction?: Pick<Transaction, 'get'>,
): Promise<DeletionLockScope | null> {
    if (!validUid(uid)) return null;
    const ref = deletionLockRef(db, uid);
    const snapshot = transaction ? await transaction.get(ref) : await ref.get();
    if (!snapshot.exists) return null;
    return snapshot.get('scope') === 'geuttun' ? 'geuttun' : 'account';
}

/**
 * Throws [AccountDeletionLockedError] when [uid] may not write: any lock for 그뚠 writes ([geuttun] true),
 * only a whole-account lock otherwise.
 */
export async function assertNotDeleting(
    db: Pick<Firestore, 'collection'>, uid: unknown, options: { geuttun?: boolean; transaction?: Pick<Transaction, 'get'> } = {},
): Promise<void> {
    const scope = await readDeletionLock(db, uid, options.transaction);
    if (scope === 'account' || (scope === 'geuttun' && options.geuttun)) throw new AccountDeletionLockedError(scope);
}
