// Sign-out bound to one session (account deletion, docs/account-deletion.md). A general logout awaits native steps
// (Android widget push target, native Firebase session) before the web sign-out. If another account signs in while
// they run (another tab, the native app), an unbound logout would end that new session. This runs each step, and
// the final web sign-out, only while [session] is still the signed-in user.

/** Resolves true when [session] was signed out; false when the signed-in user changed before that (nothing more runs). */
export async function signOutBoundSession<S>(
  session: S | null,
  current: () => S | null,
  steps: ReadonlyArray<() => Promise<void>>,
  signOut: () => Promise<void>,
): Promise<boolean> {
  if (session === null) return false;
  for (const step of steps) {
    if (current() !== session) return false;
    await step();
  }
  // Checked right before the call: nothing can switch the session between this check and the start of signOut.
  if (current() !== session) return false;
  await signOut();
  return true;
}
