// Browser side of account deletion: re-authentication, the `accountDeletion` callable and clearing what this
// browser or phone keeps. Server: functions/src/accountDeletion.ts.
import type { User } from 'firebase/auth';
import {
  DELETION_CONFIRMATION, type DeletionScope, type DeletionStage,
} from '../../../../functions/src/shared/accountDeletionCatalog';
import { getDashboardPlatform } from '../_lib/mobileDashboardWidget';

export type DeletionStatus = 'completed' | 'running' | 'waiting' | 'failed';
export type DeletionJob = {
  status: DeletionStatus;
  scope: DeletionScope;
  requestId: string;
  stage: DeletionStage | null;
  stagesDone: DeletionStage[];
  retryAfterSeconds?: number;
};

export type DeletionErrorReason =
  | 'reauth-required' | 'another-request' | 'scope-mismatch' | 'account-not-found' | 'signed-out' | 'unavailable';

export class AccountDeletionError extends Error {
  constructor(public readonly reason: DeletionErrorReason, message: string) {
    super(message);
    this.name = 'AccountDeletionError';
  }
}

export type ReauthMethod = 'password' | 'google';

/** Sign-in methods this account can confirm itself with on this device. */
export function reauthMethods(user: User): ReauthMethod[] {
  const providers = new Set(user.providerData.map(provider => provider.providerId));
  const methods: ReauthMethod[] = [];
  if (providers.has('password') && user.email) methods.push('password');
  // iPhone signs in with email and password only (AuthContext.loginWithGoogle).
  if (providers.has('google.com') && getDashboardPlatform() !== 'ios') methods.push('google');
  return methods;
}

function reauthMessage(error: unknown): string {
  const code = (error as { code?: unknown })?.code;
  switch (code) {
    case 'auth/wrong-password':
    case 'auth/invalid-credential':
    case 'auth/invalid-login-credentials': return '비밀번호가 맞지 않습니다.';
    case 'auth/user-mismatch': return '지금 로그인한 계정과 다른 계정을 골랐습니다. 같은 계정으로 확인해 주세요.';
    case 'auth/too-many-requests': return '확인 시도가 많습니다. 잠시 뒤 다시 시도해 주세요.';
    case 'auth/popup-closed-by-user':
    case 'auth/cancelled-popup-request': return '확인 창이 닫혔습니다. 다시 시도해 주세요.';
    case 'auth/popup-blocked': return '브라우저가 확인 창을 막았습니다. 팝업을 허용한 뒤 다시 시도해 주세요.';
    case 'auth/network-request-failed': return '네트워크에 연결할 수 없습니다.';
    default: return '본인 확인에 실패했습니다. 다시 시도해 주세요.';
  }
}

/** Signs in again as [user] so the server sees a recent `auth_time`. */
export async function reauthenticate(user: User, method: ReauthMethod, password = ''): Promise<void> {
  const authModule = await import('firebase/auth');
  try {
    if (method === 'password') {
      if (!user.email || !password) throw Object.assign(new Error('missing password'), { code: 'auth/invalid-credential' });
      await authModule.reauthenticateWithCredential(user, authModule.EmailAuthProvider.credential(user.email, password));
    } else {
      const { Capacitor } = await import('@capacitor/core');
      if (Capacitor.isNativePlatform()) {
        // Android app: the native Google sign-in sheet, then the same credential for this web session.
        const { FirebaseAuthentication } = await import('@capacitor-firebase/authentication');
        const result = await FirebaseAuthentication.signInWithGoogle();
        const idToken = result.credential?.idToken ?? null;
        const accessToken = result.credential?.accessToken ?? null;
        if (!idToken && !accessToken) throw Object.assign(new Error('no token'), { code: 'auth/invalid-credential' });
        await authModule.reauthenticateWithCredential(user, authModule.GoogleAuthProvider.credential(idToken, accessToken));
      } else {
        const { googleProvider } = await import('@/firebase/config');
        await authModule.reauthenticateWithPopup(user, googleProvider, authModule.browserPopupRedirectResolver);
      }
    }
    await user.getIdToken(true);
  } catch (error) {
    throw new AccountDeletionError('reauth-required', reauthMessage(error));
  }
}

function deletionError(error: unknown): AccountDeletionError {
  const { code, details } = (error ?? {}) as { code?: string; details?: { reason?: string } };
  const reason = details?.reason;
  if (reason === 'reauth-required') return new AccountDeletionError(reason, '다시 로그인해 본인을 확인해 주세요. 확인 뒤 5분 안에 시작해야 합니다.');
  if (reason === 'another-request') return new AccountDeletionError(reason, '이미 진행 중인 삭제 요청이 있습니다. 화면을 새로 고쳐 이어서 진행해 주세요.');
  if (reason === 'scope-mismatch') return new AccountDeletionError(reason, '진행 중인 요청과 삭제 방식이 다릅니다. 화면을 새로 고쳐 주세요.');
  if (reason === 'account-not-found') return new AccountDeletionError(reason, '이미 삭제된 계정입니다.');
  if (code === 'functions/unauthenticated') return new AccountDeletionError('signed-out', '로그인이 필요합니다.');
  return new AccountDeletionError('unavailable', '삭제 서버에 연결하지 못했습니다. 잠시 뒤 다시 시도해 주세요.');
}

async function callDeletion<T>(data: Record<string, unknown>): Promise<T> {
  const [{ asiaNortheastFunctions }, { httpsCallable }] = await Promise.all([
    import('@/firebase/functions'), import('firebase/functions'),
  ]);
  // The function may work for up to nine minutes before it hands back `running`.
  const call = httpsCallable<Record<string, unknown>, T>(asiaNortheastFunctions, 'accountDeletion', { timeout: 570_000 });
  try {
    return (await call(data)).data;
  } catch (error) {
    throw deletionError(error);
  }
}

/** The signed-in account's open request (to continue it after a reload), or null. */
export async function loadDeletionJob(): Promise<DeletionJob | null> {
  const result = await callDeletion<{ job: DeletionJob | null }>({ op: 'status' });
  return result?.job ?? null;
}

export function newRequestId(): string {
  const bytes = crypto.getRandomValues(new Uint8Array(16));
  return Array.from(bytes, byte => byte.toString(16).padStart(2, '0')).join('');
}

/** One call: starts or continues the request. The caller repeats while the result is running or waiting. */
export function runDeletion(scope: DeletionScope, requestId: string): Promise<DeletionJob> {
  return callDeletion<DeletionJob>({ op: 'start', scope, requestId, confirmation: DELETION_CONFIRMATION });
}

/** localStorage keys of 그뚠 (dashboard, memo, habit, todo, bucket list, market, PC widgets). */
const GEUTTUN_KEY = /^(propig|geuttun|dashboard|habit|todo|memo|sticky|bucket|market|pc-?widget)/i;

function deleteDatabase(name: string): Promise<void> {
  return new Promise(resolve => {
    try {
      const request = indexedDB.deleteDatabase(name);
      const done = () => resolve();
      request.onsuccess = done;
      request.onerror = done;
      // An open connection (for example Firestore's cache in another tab) blocks the delete; do not wait for it.
      request.onblocked = done;
      setTimeout(done, 3000);
    } catch {
      resolve();
    }
  });
}

/**
 * Removes what this browser keeps for the account. Whole account: every site storage of this origin (after the
 * sign-out). 그뚠 only: 그뚠 keys, keys holding the uid and the market key store.
 */
export async function clearBrowserData(scope: DeletionScope, uid: string): Promise<void> {
  const remove = (storage: Storage, all: boolean) => {
    try {
      if (all) {
        storage.clear();
        return;
      }
      const keys = Array.from({ length: storage.length }, (_, index) => storage.key(index)).filter((key): key is string => Boolean(key));
      for (const key of keys) if (GEUTTUN_KEY.test(key) || key.includes(uid)) storage.removeItem(key);
    } catch {
      // Storage can be unavailable (private mode); nothing to clear then.
    }
  };
  remove(localStorage, scope === 'account');
  remove(sessionStorage, scope === 'account');
  if (typeof indexedDB === 'undefined') return;
  if (scope === 'geuttun') {
    await deleteDatabase('geuttun-market');
    return;
  }
  const names = typeof indexedDB.databases === 'function'
    ? (await indexedDB.databases().catch(() => [])).map(database => database.name).filter((name): name is string => Boolean(name))
    : ['geuttun-market', 'firebaseLocalStorageDb'];
  await Promise.all(names.map(deleteDatabase));
}
