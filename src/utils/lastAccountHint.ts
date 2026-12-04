// The account this browser was last signed in with (docs/memo-performance.md 4.1). Firebase Auth's web SDK checks a saved
// session with the server (accounts:lookup, and a token refresh when the ID token expired) before its first
// onAuthStateChanged, so a page does not know whose local copy to show for one or more server round trips. The memo
// list shows this account's local copy meanwhile, read only: nothing is written or uploaded until Auth confirms the same
// account (src/hooks/useStickyNotes.ts). AuthContext keeps it equal to the signed-in account and removes it on every
// signed-out state, so a signed-out browser never shows a copy. An account whose deletion elsewhere this browser
// recorded (deletedAccounts) is never shown this way.
import { useSyncExternalStore } from 'react';
import { readDeletedAccounts } from '@/app/propig/_lib/deletedAccounts';

export const LAST_ACCOUNT_KEY = 'propig-last-account:v1';

export function readLastAccount(): string | null {
  try {
    const uid = localStorage.getItem(LAST_ACCOUNT_KEY);
    if (!uid || uid.length > 128) return null;
    if (readDeletedAccounts().some(entry => entry.uid === uid && entry.scope === 'account')) return null;
    return uid;
  } catch {
    return null;
  }
}

/** The signed-in account (AuthContext, every auth state), or null to forget it. */
export function rememberLastAccount(uid: string | null) {
  try {
    if (uid) localStorage.setItem(LAST_ACCOUNT_KEY, uid);
    else localStorage.removeItem(LAST_ACCOUNT_KEY);
  } catch {
    // Without storage the list waits for Auth, as before.
  }
}

const noSubscription = () => () => {};

/** [readLastAccount] for rendering: null on the server and while hydrating, so the first client render matches. */
export function useLastAccount(): string | null {
  return useSyncExternalStore(noSubscription, readLastAccount, () => null);
}
