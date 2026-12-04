import { localFirebase } from './browserDefaults';
import { initializeApp } from 'firebase/app';
import {
  browserLocalPersistence,
  browserSessionPersistence,
  connectAuthEmulator,
  getAuth,
  GoogleAuthProvider,
  inMemoryPersistence,
  indexedDBLocalPersistence,
  initializeAuth,
} from 'firebase/auth';
import { connectFirestoreEmulator, enableMultiTabIndexedDbPersistence, getFirestore } from 'firebase/firestore';
import { settleMarkedCache } from './firestoreCacheCleanup';
import { isDesktopWorkspaceRoute, isWindowsDashboard } from '@/lib/desktopWorkspaceRoute';

const firebaseConfig = {
  apiKey: process.env.NEXT_PUBLIC_FIREBASE_API_KEY,
  authDomain: process.env.NEXT_PUBLIC_FIREBASE_AUTH_DOMAIN,
  projectId: process.env.NEXT_PUBLIC_FIREBASE_PROJECT_ID,
  storageBucket: process.env.NEXT_PUBLIC_FIREBASE_STORAGE_BUCKET,
  messagingSenderId: process.env.NEXT_PUBLIC_FIREBASE_MESSAGING_SENDER_ID,
  appId: process.env.NEXT_PUBLIC_FIREBASE_APP_ID,
  measurementId: process.env.NEXT_PUBLIC_FIREBASE_MEASUREMENT_ID,
};

const shouldDebugFirebase =
  (process.env.NEXT_PUBLIC_DEBUG_FIREBASE ?? '').toLowerCase() === 'true';

const app = initializeApp(firebaseConfig);
const desktopDocument = typeof window !== 'undefined' && (isWindowsDashboard || isDesktopWorkspaceRoute(window.location.pathname)) &&
  Boolean((window as Window & { chrome?: { webview?: unknown } }).chrome?.webview);

const initializeBrowserAuth = () => {
  try {
    return initializeAuth(app, {
      persistence: desktopDocument
        ? inMemoryPersistence
        : [indexedDBLocalPersistence, browserLocalPersistence, browserSessionPersistence],
    });
  } catch {
    return getAuth(app);
  }
};

export const auth = typeof window === 'undefined' ? getAuth(app) : initializeBrowserAuth();
if (localFirebase) {
  connectAuthEmulator(auth, `http://${localFirebase.host}:${localFirebase.authPort}`);
}
export const EXPECTED_FIRESTORE_DATABASE_ID = 'pppp';
const configuredDatabaseId = process.env.NEXT_PUBLIC_FIREBASE_DATABASE_ID?.trim();

if (configuredDatabaseId && configuredDatabaseId !== EXPECTED_FIRESTORE_DATABASE_ID) {
  throw new Error(
    `[Firebase] NEXT_PUBLIC_FIREBASE_DATABASE_ID must be "${EXPECTED_FIRESTORE_DATABASE_ID}", ` +
      `but received "${configuredDatabaseId}".`,
  );
}

const dbId = EXPECTED_FIRESTORE_DATABASE_ID;
if (shouldDebugFirebase) {
  console.info(`[Firebase] Firestore DB ID: ${dbId}`);
}
export const db = getFirestore(app, dbId);
if (localFirebase) {
  connectFirestoreEmulator(db, localFirebase.host, localFirebase.firestorePort);
}
export const googleProvider = new GoogleAuthProvider();

let persistenceBootstrap: Promise<void> | null = null;

export const ensureFirestorePersistence = (): Promise<void> => {
  if (typeof window === 'undefined' || desktopDocument) return Promise.resolve();
  if (persistenceBootstrap) return persistenceBootstrap;

  // A cache marked at the last sign-out is cleared first, while Firestore has not started (firestoreCacheCleanup).
  persistenceBootstrap = settleMarkedCache(db).then(() => enableMultiTabIndexedDbPersistence(db)).catch(() => undefined);

  return persistenceBootstrap;
};

// Analytics (선택사항, 브라우저 환경에서만)
export default app;
