// Whether an account whose session ended in this browser was deleted on another device
// (docs/account-deletion-device-contract.md 2.1). Only Firebase Auth answers decide: the refresh endpoint's
// USER_NOT_FOUND, or, when the refresh says TOKEN_EXPIRED / INVALID_REFRESH_TOKEN (the Auth emulator drops the
// refresh token with the user), accounts:lookup with the last ID token while it is still valid. A network error, a
// server error or any other answer is never read as a deletion.
//
// The credentials come from the session that just ended: the User object the SDK signed out (user.toJSON()), or the
// persisted record read at start before the SDK removed it (src/firebase/sessionSnapshot.ts). They stay in memory
// and go only to the two Google Auth endpoints the SDK itself calls.

export type SessionCredentials = {
  uid: string;
  email: string | null;
  refreshToken: string;
  idToken: string | null;
  /** ms since epoch; null when unknown (the ID token is then not used). */
  idTokenExpiresAt: number | null;
};

/** active: the account exists. deleted: USER_NOT_FOUND. disabled: USER_DISABLED (not a deletion, nothing local
 * changes). signed-out: the session is over for another reason (password change, revoked). unknown: no answer that
 * decides (offline, server error): try again later, never treat it as a deletion. */
export type AccountVerdict = 'active' | 'deleted' | 'disabled' | 'signed-out' | 'unknown';

/** The code part of an Auth error message (`USER_NOT_FOUND : details`). */
export function authErrorCode(message: unknown): string {
  return typeof message === 'string' ? message.split(' : ')[0].trim() : '';
}

/** A failed refresh ([status] with `error.message` [message]). `confirm`: ask accounts:lookup before deciding. */
export function classifyRefresh(status: number, message: unknown): AccountVerdict | 'confirm' {
  if (status >= 200 && status < 300) return 'active';
  if (status !== 400) return 'unknown';
  const code = authErrorCode(message);
  if (code === 'USER_NOT_FOUND') return 'deleted';
  if (code === 'USER_DISABLED') return 'disabled';
  if (code === 'TOKEN_EXPIRED' || code === 'INVALID_REFRESH_TOKEN') return 'confirm';
  return 'unknown';
}

/** accounts:lookup with the last ID token, after a refresh that asked for confirmation. */
export function classifyLookup(status: number, message: unknown): AccountVerdict {
  if (status >= 200 && status < 300) return 'signed-out';
  if (status !== 400) return 'unknown';
  return authErrorCode(message) === 'USER_NOT_FOUND' ? 'deleted' : 'signed-out';
}

/** Reads the credentials of a User's toJSON() or of the SDK's persisted record. Null when the shape is unexpected. */
export function credentialsOf(value: unknown): SessionCredentials | null {
  const user = value as {
    uid?: unknown; email?: unknown;
    stsTokenManager?: { refreshToken?: unknown; accessToken?: unknown; expirationTime?: unknown };
  } | null;
  const tokens = user?.stsTokenManager;
  if (!user || typeof user.uid !== 'string' || !user.uid || typeof tokens?.refreshToken !== 'string' || !tokens.refreshToken) return null;
  const expires = Number(tokens.expirationTime);
  return {
    uid: user.uid,
    email: typeof user.email === 'string' ? user.email : null,
    refreshToken: tokens.refreshToken,
    idToken: typeof tokens.accessToken === 'string' && tokens.accessToken ? tokens.accessToken : null,
    idTokenExpiresAt: Number.isFinite(expires) && expires > 0 ? expires : null,
  };
}

export type ProbeEndpoints = { token: string; lookup: string };

/** The two endpoints for [apiKey]; on the Auth emulator ([emulator] = `http://host:port`) the emulator's paths. */
export function probeEndpoints(apiKey: string, emulator: string | null): ProbeEndpoints {
  const key = encodeURIComponent(apiKey);
  const token = emulator ? `${emulator}/securetoken.googleapis.com` : 'https://securetoken.googleapis.com';
  const lookup = emulator ? `${emulator}/identitytoolkit.googleapis.com` : 'https://identitytoolkit.googleapis.com';
  return { token: `${token}/v1/token?key=${key}`, lookup: `${lookup}/v1/accounts:lookup?key=${key}` };
}

type FetchLike = (url: string, init: { method: string; headers: Record<string, string>; body: string }) =>
  Promise<{ status: number; json(): Promise<unknown> }>;

async function call(fetcher: FetchLike, url: string, contentType: string, body: string) {
  const response = await fetcher(url, { method: 'POST', headers: { 'Content-Type': contentType }, body });
  const json = await response.json().catch(() => null) as { error?: { message?: unknown } } | null;
  return { status: response.status, message: json?.error?.message };
}

/**
 * Asks Firebase Auth whether [credentials]' account still exists. Never throws: a failed request is `unknown`.
 * The ID token counts as valid until 30 s before its expiry.
 */
export async function probeAccount(
  credentials: SessionCredentials,
  deps: { fetch: FetchLike; endpoints: ProbeEndpoints; now: () => number },
): Promise<AccountVerdict> {
  try {
    const refresh = await call(deps.fetch, deps.endpoints.token, 'application/x-www-form-urlencoded',
      `grant_type=refresh_token&refresh_token=${encodeURIComponent(credentials.refreshToken)}`);
    const first = classifyRefresh(refresh.status, refresh.message);
    if (first !== 'confirm') return first;
    const fresh = credentials.idToken && credentials.idTokenExpiresAt !== null && credentials.idTokenExpiresAt - 30_000 > deps.now();
    if (!fresh) return 'signed-out';
    const lookup = await call(deps.fetch, deps.endpoints.lookup, 'application/json', JSON.stringify({ idToken: credentials.idToken }));
    return classifyLookup(lookup.status, lookup.message);
  } catch {
    return 'unknown';
  }
}
