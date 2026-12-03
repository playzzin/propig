// Browser side of account deletion: re-authentication, the `accountDeletion` callable and clearing what this
// browser or phone keeps. Server: functions/src/accountDeletion.ts.
import type { User } from 'firebase/auth';
import {
  DELETION_CONFIRMATION, type DeletionScope, type DeletionStage,
} from './accountDeletionCatalog';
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
  | 'reauth-required' | 'another-request' | 'scope-mismatch' | 'account-not-found' | 'account-changed' | 'signed-out' | 'unavailable';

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
  if (reason === 'account-changed') return new AccountDeletionError(reason, '삭제를 확인한 계정과 지금 로그인한 계정이 다릅니다. 화면을 새로 고쳐 주세요.');
  if (code === 'functions/unauthenticated') return new AccountDeletionError('signed-out', '로그인이 필요합니다.');
  return new AccountDeletionError('unavailable', '삭제 서버에 연결하지 못했습니다. 잠시 뒤 다시 시도해 주세요.');
}

/**
 * Every call names the account the screen confirmed ([expectedUid]); the server refuses a different signed-in
 * account, and this side refuses before sending when the session already changed (another tab).
 */
async function callDeletion<T>(expectedUid: string, data: Record<string, unknown>): Promise<T> {
  const [{ asiaNortheastFunctions }, { httpsCallable }, { auth }] = await Promise.all([
    import('@/firebase/functions'), import('firebase/functions'), import('@/firebase/config'),
  ]);
  if (auth.currentUser?.uid !== expectedUid) {
    throw new AccountDeletionError('account-changed', '삭제를 확인한 계정과 지금 로그인한 계정이 다릅니다. 화면을 새로 고쳐 주세요.');
  }
  // The function may work for up to nine minutes before it hands back `running`.
  const call = httpsCallable<Record<string, unknown>, T>(asiaNortheastFunctions, 'accountDeletion', { timeout: 570_000 });
  try {
    return (await call({ ...data, expectedUid })).data;
  } catch (error) {
    throw deletionError(error);
  }
}

/** The signed-in account's open request (to continue it after a reload), or null. */
export async function loadDeletionJob(uid: string): Promise<DeletionJob | null> {
  const result = await callDeletion<{ job: DeletionJob | null }>(uid, { op: 'status' });
  return result?.job ?? null;
}

export function newRequestId(): string {
  const bytes = crypto.getRandomValues(new Uint8Array(16));
  return Array.from(bytes, byte => byte.toString(16).padStart(2, '0')).join('');
}

/** One call: starts or continues the request. The caller repeats while the result is running or waiting. */
export function runDeletion(uid: string, scope: DeletionScope, requestId: string): Promise<DeletionJob> {
  return callDeletion<DeletionJob>(uid, { op: 'start', scope, requestId, confirmation: DELETION_CONFIRMATION });
}

export { clearLocalAccountData, type LocalCleanup } from '../_lib/geuttunLocalData';

/** An open request found by the status call, bound to the account it was read for. */
export type BoundJob = { uid: string; job: DeletionJob };

/** The restored request may be continued only by the account it was read for (a switch can land before the reset). */
export function boundJobFor(pending: BoundJob | null, currentUid: string | null): DeletionJob | null {
  return pending && currentUid !== null && pending.uid === currentUid ? pending.job : null;
}

export type DeviceCleanupResult = { phoneCleared: boolean | null; failed: string[]; signedOut: boolean; skipped: 'account-changed' | null };

/**
 * The last step after a finished deletion, bound to [uid]. [currentUid] reads the live session at each step, so an
 * account switch while the phone cleanup runs neither signs out nor clears the account that is now signed in:
 * - 그뚠 only keeps the session: nothing runs unless [uid] is still signed in.
 * - Whole account: the phone and browser copies of [uid] are cleared when asked, and the session ends only while it
 *   is still [uid]'s.
 */
export async function finishDeviceCleanup(options: {
  scope: DeletionScope; uid: string; clear: boolean; android: boolean;
  currentUid: () => string | null;
  forgetMobile: (uid: string) => Promise<boolean>;
  /** Bound to [uid]'s session (AuthContext.logoutAccount): false when another account replaced it meanwhile. */
  logout: (uid: string) => Promise<boolean>;
  clearLocal: (scope: DeletionScope, uid: string) => Promise<{ failed: string[] }>;
}): Promise<DeviceCleanupResult> {
  const { scope, uid, clear, android, currentUid } = options;
  if (scope === 'geuttun' && currentUid() !== uid) return { phoneCleared: null, failed: [], signedOut: false, skipped: 'account-changed' };
  // The user agreed to clear this device: recorded first, so a closed tab or a killed app finishes it on the next
  // start (resumeLocalCleanup) instead of leaving the deleted account's copies behind.
  const marker = clear ? writeCleanupMarker({ scope, uid, android }) : null;
  const phoneCleared = clear && android ? await options.forgetMobile(uid) : null;
  let signedOut = false;
  let skipped: DeviceCleanupResult['skipped'] = null;
  if (scope === 'account') {
    if (currentUid() === uid) {
      signedOut = await options.logout(uid).catch(() => false);
      if (!signedOut && currentUid() !== null && currentUid() !== uid) skipped = 'account-changed';
    } else if (currentUid() !== null) {
      skipped = 'account-changed';
    }
  } else if (currentUid() !== uid) {
    return { phoneCleared, failed: [], signedOut: false, skipped: 'account-changed' };
  }
  const failed = clear ? (await options.clearLocal(scope, uid)).failed : [];
  // Only the record of this agreement goes: another account's, or a wider one of the same account, stays.
  if (marker && !failed.length && phoneCleared !== false) removeCleanupMarker(marker);
  return { phoneCleared, failed, signedOut, skipped };
}

/**
 * An account deleted on another device (docs/account-deletion-device-contract.md 3, web and Android), after the user
 * agreed: the same clearing as finishDeviceCleanup's whole-account case, with the same agreement record, so a closed
 * tab or a killed app finishes it at the next start (resumeLocalCleanup). Nothing signs out: the deleted account's
 * session already ended. Refused while [uid] is signed in (then it was not deleted after all).
 */
export async function clearDeletedAccountData(options: {
  uid: string; android: boolean;
  currentUid: () => string | null;
  forgetMobile: (uid: string) => Promise<boolean>;
  clearLocal: (scope: DeletionScope, uid: string) => Promise<{ failed: string[] }>;
}): Promise<DeviceCleanupResult> {
  const { uid, android, currentUid } = options;
  if (currentUid() === uid) return { phoneCleared: null, failed: [], signedOut: false, skipped: 'account-changed' };
  const marker = writeCleanupMarker({ scope: 'account', uid, android });
  const phoneCleared = android ? await options.forgetMobile(uid).catch(() => false) : null;
  const failed = (await options.clearLocal('account', uid).catch(() => ({ failed: ['localStorage'] }))).failed;
  if (marker && !failed.length && phoneCleared !== false) removeCleanupMarker(marker);
  return { phoneCleared, failed, signedOut: false, skipped: null };
}

/**
 * 그뚠 데이터만 지우기 on another device, after the user agreed: only what the reset held on this device goes (held
 * browser copies and the phone's held widget writes). Copies made after the reset and the session stay. Not recorded
 * for a resume: the question itself stays until this succeeds.
 */
export async function clearHeldGeuttunData(options: {
  uid: string;
  /** The reset the question showed: only what resets up to it held is cleared (a later reset asks again). */
  upTo: number;
  clearHeld: (uid: string, upTo: number) => Promise<{ failed: string[] }>;
  clearMobileHeld: (uid: string, upTo: number) => Promise<boolean>;
}): Promise<DeviceCleanupResult> {
  const phoneCleared = await options.clearMobileHeld(options.uid, options.upTo).catch(() => false);
  const failed = (await options.clearHeld(options.uid, options.upTo).catch(() => ({ failed: ['localStorage'] }))).failed;
  return { phoneCleared, failed, signedOut: false, skipped: null };
}

// ---- unfinished device cleanup -------------------------------------------------------------------------------------

// One record per agreement: `geuttun-local-cleanup:v1:<id>` = { id, scope, uid, android }. The key holds only the
// random agreement ID (never the uid), so a whole-account cleanup of that uid does not remove its own record. The
// plain `geuttun-local-cleanup:v1` key of an earlier build is read as one record too.
const CLEANUP_PREFIX = 'geuttun-local-cleanup:v1:';
const LEGACY_CLEANUP_KEY = 'geuttun-local-cleanup:v1';
type CleanupMarker = { key: string; id: string; scope: DeletionScope; uid: string; android: boolean };

function newAgreementId() {
  try { return crypto.randomUUID(); } catch { return Date.now().toString(36) + Math.random().toString(36).slice(2); }
}

function writeCleanupMarker(value: { scope: DeletionScope; uid: string; android: boolean }): CleanupMarker | null {
  const id = newAgreementId();
  const marker = { key: CLEANUP_PREFIX + id, id, ...value };
  try {
    localStorage.setItem(marker.key, JSON.stringify({ id, scope: value.scope, uid: value.uid, android: value.android }));
    return marker;
  } catch {
    return null; // storage closed: nothing to resume from
  }
}

function removeCleanupMarker(marker: CleanupMarker) {
  try { localStorage.removeItem(marker.key); } catch { /* retried next start */ }
}

function parseCleanupMarker(key: string, raw: string | null): CleanupMarker | null {
  try {
    const value = JSON.parse(raw ?? 'null') as Partial<CleanupMarker> | null;
    if (!value || typeof value.uid !== 'string' || !value.uid || (value.scope !== 'account' && value.scope !== 'geuttun')) return null;
    return { key, id: typeof value.id === 'string' ? value.id : key, scope: value.scope, uid: value.uid, android: value.android === true };
  } catch {
    return null;
  }
}

function readCleanupMarkers(): CleanupMarker[] {
  try {
    const keys = Array.from({ length: localStorage.length }, (_, index) => localStorage.key(index))
      .filter((key): key is string => key === LEGACY_CLEANUP_KEY || !!key?.startsWith(CLEANUP_PREFIX));
    return keys.map(key => parseCleanupMarker(key, localStorage.getItem(key))).filter((marker): marker is CleanupMarker => marker !== null);
  } catch {
    return [];
  }
}

/**
 * Finishes every device cleanup the user agreed to that did not complete (the tab closed, the app was killed, storage
 * failed): runs the same clearing for each recorded agreement again and forgets that record once it succeeded. Only
 * the recorded accounts' data is touched, whoever is signed in now. Resolves the agreements it ran (empty: none left).
 */
export async function resumeLocalCleanup(deps: {
  forgetMobile: (uid: string) => Promise<boolean>;
  clearLocal: (scope: DeletionScope, uid: string) => Promise<{ failed: string[] }>;
}): Promise<{ uid: string; scope: DeletionScope; failed: string[] }[]> {
  const done: { uid: string; scope: DeletionScope; failed: string[] }[] = [];
  for (const marker of readCleanupMarkers()) {
    const phone = marker.android ? await deps.forgetMobile(marker.uid).catch(() => false) : true;
    const { failed } = await deps.clearLocal(marker.scope, marker.uid).catch(() => ({ failed: ['localStorage'] }));
    if (!failed.length && phone !== false) removeCleanupMarker(marker);
    done.push({ uid: marker.uid, scope: marker.scope, failed });
  }
  return done;
}

/** resumeLocalCleanup with this browser's and phone's real clean-up (called once per app start). */
export async function resumeLocalCleanupNow() {
  const [{ clearLocalAccountData }, { forgetMobileAccountData }] = await Promise.all([
    import('../_lib/geuttunLocalData'), import('../_lib/mobileDashboardWidget'),
  ]);
  return resumeLocalCleanup({ forgetMobile: forgetMobileAccountData, clearLocal: clearLocalAccountData });
}
