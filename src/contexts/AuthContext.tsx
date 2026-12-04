'use client';

import React, { createContext, useCallback, useContext, useEffect, useMemo, useState, ReactNode } from 'react';
import {
  User,
  signInWithEmailAndPassword,
  signInWithCredential,
  signInWithPopup,
  signOut,
  onAuthStateChanged,
  browserPopupRedirectResolver,
  createUserWithEmailAndPassword,
  GoogleAuthProvider,
  sendPasswordResetEmail,
  UserCredential,
} from 'firebase/auth';
import { auth, db, ensureFirestorePersistence, googleProvider } from '../firebase/config';
import { forgetCacheMark, markCacheForClearingIfSent, settleMarkedCache } from '../firebase/firestoreCacheCleanup';
import { getDashboardPlatform, prepareMobileWidgetSignOut, signOutNativeAccount, syncMobileWidgetAccount } from '@/app/propig/_lib/mobileDashboardWidget';
import { signOutBoundSession } from '@/app/propig/_lib/boundSignOut';
import { syncAndroidDevice } from '@/lib/geuttunAndroidDevice';
import { localFirebase } from '../firebase/browserDefaults';
import { persistedSessionAtStart } from '../firebase/sessionSnapshot';
import { noteAuthState, noteDeletionHandledHere, startDeviceAccountWatch } from '@/app/propig/_lib/deviceAccountWatch';
import { isDesktopWorkspaceRoute, isWindowsDashboard } from '@/lib/desktopWorkspaceRoute';
import { DeviceAccountNotices } from '@/components/DeviceAccountNotices';

// Read before the SDK's start-up reload can drop it: a deleted account's persisted session (docs/account-deletion-device-contract.md).
const watchDeviceAccounts = typeof window !== 'undefined' && !isWindowsDashboard && !isDesktopWorkspaceRoute(window.location.pathname);
if (watchDeviceAccounts) {
  startDeviceAccountWatch({
    apiKey: process.env.NEXT_PUBLIC_FIREBASE_API_KEY ?? '',
    emulatorOrigin: localFirebase ? `http://${localFirebase.host}:${localFirebase.authPort}` : null,
    android: getDashboardPlatform() === 'android',
    persisted: persistedSessionAtStart(process.env.NEXT_PUBLIC_FIREBASE_API_KEY),
  });
}

type FirebaseEnv = {
  apiKey?: string;
  authDomain?: string;
  projectId?: string;
};

const getFirebaseEnv = (): FirebaseEnv => {
  return {
    apiKey: process.env.NEXT_PUBLIC_FIREBASE_API_KEY,
    authDomain: process.env.NEXT_PUBLIC_FIREBASE_AUTH_DOMAIN,
    projectId: process.env.NEXT_PUBLIC_FIREBASE_PROJECT_ID,
  };
};

const isFirebaseConfigured = (env: FirebaseEnv): boolean => {
  return Boolean(env.apiKey && env.authDomain && env.projectId && env.apiKey !== 'your-api-key-here');
};

interface AuthContextType {
  currentUser: User | null;
  loading: boolean;
  error: string | null;
  isConfigured: boolean;
  loginWithEmail: (email: string, password: string) => Promise<UserCredential>;
  loginWithGoogle: () => Promise<UserCredential>;
  signUpWithEmail: (email: string, password: string) => Promise<UserCredential>;
  sendPasswordReset: (email: string) => Promise<void>;
  logout: () => Promise<void>;
  /** Signs [uid]'s current session out, never a session that replaced it meanwhile; false when it was replaced. */
  logoutAccount: (uid: string) => Promise<boolean>;
}

const AuthContext = createContext<AuthContextType | undefined>(undefined);

const isNativeAuthPlatform = async () => {
  if (typeof window === 'undefined') return false;
  const { Capacitor } = await import('@capacitor/core');
  return Capacitor.isNativePlatform();
};
const AUTH_BOOTSTRAP_TIMEOUT_MS = 9000;

const isMissingNativeAuthPluginError = (error: unknown) => {
  if (!(error instanceof Error)) return false;
  return /not implemented|no implementation|not available|plugin .*not/i.test(error.message);
};

// The Android check-off widget uses Firebase's native session as well as the web dashboard.
async function syncAndroidPasswordSession(email: string, password: string, uid: string) {
  if (getDashboardPlatform() !== 'android' || auth.currentUser?.uid !== uid) return;
  try {
    const { FirebaseAuthentication } = await import('@capacitor-firebase/authentication');
    await FirebaseAuthentication.signInWithEmailAndPassword({ email, password });
  } catch {
    // The dashboard already authenticated. The independent check-off widget requires matching sessions.
    console.warn('[Android] Habit widget sign-in is unavailable.');
  }
}

const signInWithNativeGoogle = async (): Promise<UserCredential> => {
  try {
    const { FirebaseAuthentication } = await import('@capacitor-firebase/authentication');
    const result = await FirebaseAuthentication.signInWithGoogle();
    const idToken = result.credential?.idToken ?? null;
    const accessToken = result.credential?.accessToken ?? null;

    if (!idToken && !accessToken) {
      throw new Error('Google authentication token was not returned by the native app.');
    }

    const credential = GoogleAuthProvider.credential(idToken, accessToken);
    return await signInWithCredential(auth, credential);
  } catch (error) {
    if (isMissingNativeAuthPluginError(error)) {
      throw new Error('모바일 앱 로그인 모듈이 아직 반영되지 않았습니다. 새 앱 버전으로 업데이트한 뒤 다시 시도하세요.');
    }
    throw error;
  }
};

/** [expectedUid]: sign the native session out only while it is that account (account deletion). */
const signOutNativeAuth = async (expectedUid?: string) => {
  if (getDashboardPlatform() === 'ios' || !(await isNativeAuthPlatform())) return;

  try {
    // Android: the check and the sign-out run in one native call, so a native sign-in of another account between a
    // separate lookup and sign-out is never ended. An older app falls back to the lookup below.
    if (expectedUid !== undefined && (await signOutNativeAccount(expectedUid)) !== null) return;
    const { FirebaseAuthentication } = await import('@capacitor-firebase/authentication');
    if (expectedUid !== undefined) {
      const { user } = await FirebaseAuthentication.getCurrentUser();
      if (user && user.uid !== expectedUid) return;
    }
    await FirebaseAuthentication.signOut();
  } catch (error) {
    console.warn('[Firebase Auth] Native sign out failed.', error);
  }
};

export const useAuth = () => {
  const context = useContext(AuthContext);
  if (!context) {
    throw new Error('useAuth must be used within an AuthProvider');
  }
  return context;
};

interface AuthProviderProps {
  children: ReactNode;
}

export const AuthProvider: React.FC<AuthProviderProps> = ({ children }) => {
  const [currentUser, setCurrentUser] = useState<User | null>(null);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);

  const firebaseEnv = useMemo(() => getFirebaseEnv(), []);
  const isConfigured = useMemo(() => isFirebaseConfigured(firebaseEnv), [firebaseEnv]);

  // An account deletion whose device cleanup the user agreed to but that did not finish (closed tab, killed app).
  useEffect(() => {
    void import('@/app/propig/account-deletion/accountDeletionClient')
      .then(({ resumeLocalCleanupNow }) => resumeLocalCleanupNow())
      .catch(() => undefined);
  }, []);

  useEffect(() => {
    if (!isConfigured) {
      queueMicrotask(() => {
        setCurrentUser(null);
        setError('Firebase 환경변수가 설정되지 않았습니다. .env.local 파일을 확인하세요.');
        setLoading(false);
      });
      return;
    }

    queueMicrotask(() => {
      setError(null);
    });

    let unsubscribe: (() => void) | null = null;
    let didCancel = false;
    const bootstrapTimeout = window.setTimeout(() => {
      if (didCancel) return;
      setLoading(false);
    }, AUTH_BOOTSTRAP_TIMEOUT_MS);

    const bootstrap = async () => {
      try {
        unsubscribe = onAuthStateChanged(auth, (user) => {
          if (didCancel) return;
          void syncMobileWidgetAccount(user?.uid ?? null);
          syncAndroidDevice(user?.uid ?? null);
          noteAuthState(user);
          // The Firestore cache marked at an explicit sign-out is cleared before Firestore starts; a sign-in drops a
          // mark that could not be cleared yet (firestoreCacheCleanup).
          void settleMarkedCache(db).then(() => { if (user) forgetCacheMark(); });
          window.clearTimeout(bootstrapTimeout);
          setCurrentUser(user);
          setError(null);
          setLoading(false);
        });
      } catch {
        if (didCancel) return;
        window.clearTimeout(bootstrapTimeout);
        setError('Firebase 인증 초기화에 실패했습니다.');
        setLoading(false);
      }
    };

    bootstrap();

    return () => {
      didCancel = true;
      window.clearTimeout(bootstrapTimeout);
      unsubscribe?.();
    };
  }, [isConfigured]);

  const assertConfigured = useCallback(() => {
    if (!isConfigured) {
      throw new Error('Firebase가 설정되지 않았습니다. .env.local 파일을 확인하세요.');
    }
  }, [isConfigured]);

  const loginWithEmail = useCallback(
    async (email: string, password: string): Promise<UserCredential> => {
      assertConfigured();
      const credential = await signInWithEmailAndPassword(auth, email, password);
      await syncAndroidPasswordSession(email, password, credential.user.uid);
      setCurrentUser(credential.user);
      setError(null);
      setLoading(false);
      return credential;
    },
    [assertConfigured],
  );

  const loginWithGoogle = useCallback(async (): Promise<UserCredential> => {
    if (getDashboardPlatform() === 'ios') throw new Error('iPhone에서는 로그인 메뉴에서 이메일과 비밀번호로 로그인해 주세요.');
    assertConfigured();
    const credential = await isNativeAuthPlatform()
      ? await signInWithNativeGoogle()
      : await signInWithPopup(auth, googleProvider, browserPopupRedirectResolver);
    setCurrentUser(credential.user);
    setError(null);
    setLoading(false);
    return credential;
  }, [assertConfigured]);

  const signUpWithEmail = useCallback(
    async (email: string, password: string): Promise<UserCredential> => {
      assertConfigured();
      const credential = await createUserWithEmailAndPassword(auth, email, password);
      await syncAndroidPasswordSession(email, password, credential.user.uid);
      setCurrentUser(credential.user);
      setError(null);
      setLoading(false);
      return credential;
    },
    [assertConfigured],
  );

  const sendPasswordReset = useCallback(
    async (email: string): Promise<void> => {
      assertConfigured();
      await sendPasswordResetEmail(auth, email);
    },
    [assertConfigured],
  );

  const logout = useCallback(async (): Promise<void> => {
    assertConfigured();
    // Android: remove this install's widget push target while the session can still delete it.
    await prepareMobileWidgetSignOut(auth.currentUser?.uid ?? null);
    // This browser's Firestore cache goes at the next start when the account's writes all reached the server; with a
    // write still waiting it stays (docs/memo-performance.md 0). The memo store (localStorage) stays: unsent edits.
    if (auth.currentUser) await markCacheForClearingIfSent(db, ensureFirestorePersistence);
    await signOutNativeAuth();
    await signOut(auth);
    setCurrentUser(null);
    setLoading(false);
  }, [assertConfigured]);

  const logoutAccount = useCallback(async (uid: string): Promise<boolean> => {
    assertConfigured();
    const session = auth.currentUser?.uid === uid ? auth.currentUser : null;
    // The deletion screen already asked about this device; its sign-out is not a deletion found elsewhere.
    noteDeletionHandledHere(uid);
    const signedOut = await signOutBoundSession(session, () => auth.currentUser, [
      () => prepareMobileWidgetSignOut(uid),
      () => signOutNativeAuth(uid),
    ], () => signOut(auth));
    if (signedOut) {
      setCurrentUser(null);
      setLoading(false);
    }
    return signedOut;
  }, [assertConfigured]);

  const value: AuthContextType = {
    currentUser,
    loading,
    error,
    isConfigured,
    loginWithEmail,
    loginWithGoogle,
    signUpWithEmail,
    sendPasswordReset,
    logout,
    logoutAccount,
  };

  return (
    <AuthContext.Provider value={value}>
      {children}
      <DeviceAccountNotices enabled={watchDeviceAccounts} />
    </AuthContext.Provider>
  );
};
