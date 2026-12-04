// The signed-in account, shared by this browser's tabs (docs/memo-performance.md 4.1). AuthContext keeps
// `propig-last-account:v1` equal to the account of every auth state and removes it on every signed-out state. A tab
// learns from the storage event at once when another tab signs out or switches accounts; Firebase Auth tells it only
// later (its next persistence check). Memo content of the account this tab shows is hidden from that moment
// (useStickyNotes). The key is never used to show content: memos appear only after Auth confirmed the account's session.

export const LAST_ACCOUNT_KEY = 'propig-last-account:v1';

/** The signed-in account (AuthContext, every auth state), or null when signed out. */
export function rememberLastAccount(uid: string | null) {
  try {
    if (uid) localStorage.setItem(LAST_ACCOUNT_KEY, uid);
    else localStorage.removeItem(LAST_ACCOUNT_KEY);
  } catch {
    // Without storage, tabs follow Firebase Auth's own notice.
  }
}

/**
 * Calls [onChange] when another tab records the signed-in account: `false` when it is no longer [uid] (signed out,
 * another account, or the site data cleared), `true` when it is [uid] again. Returns the unsubscribe function.
 */
export function watchAccountElsewhere(uid: string, onChange: (stillSignedIn: boolean) => void): () => void {
  if (typeof window === 'undefined' || typeof window.addEventListener !== 'function') return () => {};
  const listener = (event: StorageEvent) => {
    if (event.key !== null && event.key !== LAST_ACCOUNT_KEY) return;
    onChange(event.key !== null && event.newValue === uid);
  };
  window.addEventListener('storage', listener);
  return () => window.removeEventListener('storage', listener);
}
