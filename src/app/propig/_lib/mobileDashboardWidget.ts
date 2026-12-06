import type { CapacitorGlobal } from '@capacitor/core';
import { isWindowsDashboard, isWindowsMenuWidget } from '@/lib/desktopWorkspaceRoute';
import type { MobileMarketSnapshot } from './mobileMarketSnapshot';

export interface MobileWidgetSnapshot {
  date: string;
  habitDone: number;
  habitTotal: number;
  todoDone: number;
  todoTotal: number;
}

export interface NativeAndroidDevice {
  deviceId: string;
  appVersion: string;
  osVersion: string;
  reportedName: string;
}

interface DashboardWidgetPlugin {
  setAccount(options: { uid: string | null }): Promise<void>;
  publish(options: MobileWidgetSnapshot & { uid: string }): Promise<void>;
  requestPin(): Promise<{ supported: boolean }>;
  // Android 1.2.0+ (Glance widgets). Older native hosts reject these and the callers fall back.
  device?(options: { uid: string; deviceId?: string }): Promise<NativeAndroidDevice>;
  signOut?(options: { uid: string | null }): Promise<void>;
  // Android hosts with account deletion (docs/account-deletion-device-contract.md). Older hosts reject it.
  forgetAccount?(options: { uid: string }): Promise<{ cleared: boolean }>;
  signOutAccount?(options: { uid: string }): Promise<{ signedOut: boolean }>;
  // Android hosts that detect a deletion made on another device (docs/account-deletion-device-contract.md 3).
  markAccountDeleted?(options: { uid: string; email: string | null }): Promise<void>;
  deletedAccounts?(): Promise<{ accounts: { uid: string; email: string | null; detectedAt: number }[] }>;
  // Unsent widget writes held after a 그뚠 reset (never sent), per account, and their clearing after the user agrees.
  heldWork?(): Promise<{ accounts: { uid: string; count: number; resetAt: number }[] }>;
  clearHeldWork?(options: { uid: string; upTo: number }): Promise<{ cleared: boolean }>;
  // Android hosts with the 관심 종목 widget. Older hosts reject it.
  publishMarket?(options: MobileMarketSnapshot & { uid: string }): Promise<void>;
}

type DashboardPlatform = 'web' | 'android' | 'ios' | 'windows';

export function getDashboardPlatform(): DashboardPlatform {
  if (typeof window === 'undefined') return 'web';
  if (isWindowsDashboard || isWindowsMenuWidget) return 'windows';
  const { Capacitor } = window as Window & { Capacitor?: Pick<CapacitorGlobal, 'getPlatform'> };
  const platform = Capacitor?.getPlatform?.();
  return platform === 'ios' || platform === 'android' ? platform : 'web';
}

function isMobileDashboard() {
  const platform = getDashboardPlatform();
  return platform === 'ios' || platform === 'android';
}

let plugin: DashboardWidgetPlugin | undefined;
async function loadPlugin(): Promise<void> {
  if (plugin) return;
  const { Capacitor, registerPlugin } = await import('@capacitor/core');
  if (Capacitor.isPluginAvailable('DashboardWidget')) {
    // Capacitor proxies expose arbitrary method names, including "then". Keep the proxy out of Promise results.
    plugin ??= registerPlugin<DashboardWidgetPlugin>('DashboardWidget');
  }
}

let activeUid: string | null | undefined;
let revision = 0;
let confirmedRevision = -1;
let pending = Promise.resolve();

function enqueue(write: (widget: DashboardWidgetPlugin) => Promise<void>) {
  pending = pending.then(async () => {
    await loadPlugin();
    if (plugin) await write(plugin);
  }).catch(() => {
    // An older or interrupted native host must not block subsequent dashboard updates.
    confirmedRevision = -1;
  });
  return pending;
}

async function confirmAccount(widget: DashboardWidgetPlugin, uid: string | null, expected: number) {
  if (confirmedRevision === expected) return;
  await widget.setAccount({ uid });
  confirmedRevision = expected;
}

export function syncMobileWidgetAccount(uid: string | null): Promise<void> {
  if (!isMobileDashboard()) return Promise.resolve();
  if (uid !== activeUid) {
    activeUid = uid;
    revision++;
  }
  const expected = revision;
  return enqueue(async widget => {
    if (expected === revision) {
      await confirmAccount(widget, uid, expected);
    } else {
      // A sign-out and sign-in can both arrive before the bridge is ready.
      await widget.setAccount({ uid: null });
      confirmedRevision = -1;
    }
  });
}

export function publishMobileWidget(uid: string, snapshot: MobileWidgetSnapshot): Promise<void> {
  if (!isMobileDashboard() || !uid || uid !== activeUid) return Promise.resolve();
  const expected = revision;
  return enqueue(async widget => {
    if (expected !== revision) return;
    await confirmAccount(widget, uid, expected);
    if (expected === revision) await widget.publish({ ...snapshot, uid });
  });
}

/**
 * Android: hands the 관심 종목 home widget the quotes this dashboard already received (watch list, names, closes,
 * changes, receive time). [payload] must come from `nativeMarketPayload` (useMobileMarketSnapshot), so no service
 * key, account token or raw response is passed; the native side filters with the same allow-list again. The
 * widget never requests quotes itself. Sign-out and account changes clear it through setAccount.
 */
export function publishMobileMarket(uid: string, payload: MobileMarketSnapshot): Promise<void> {
  if (getDashboardPlatform() !== 'android' || !uid || uid !== activeUid) return Promise.resolve();
  const expected = revision;
  return enqueue(async widget => {
    if (expected !== revision) return;
    await confirmAccount(widget, uid, expected);
    if (expected !== revision || !widget.publishMarket) return;
    // An older APK has no publishMarket. Its rejection must not reset the confirmed account.
    await widget.publishMarket({ ...payload, uid }).catch(() => undefined);
  });
}

export async function requestMobileWidgetPin(): Promise<boolean> {
  if (getDashboardPlatform() !== 'android') return false;
  try {
    await loadPlugin();
    return plugin ? (await plugin.requestPin()).supported : false;
  } catch {
    return false;
  }
}

/**
 * Android 1.2.0+: the native device ID (adopting `suggestedId`, the dashboard's earlier WebView ID, once) and the
 * installed APK version. Returns null on the web, iOS and older Android hosts.
 */
export async function readNativeAndroidDevice(uid: string, suggestedId?: string): Promise<NativeAndroidDevice | null> {
  if (getDashboardPlatform() !== 'android') return null;
  try {
    await loadPlugin();
    if (!plugin?.device) return null;
    const result = await plugin.device({ uid, deviceId: suggestedId });
    return result && /^[a-f0-9]{32}$/.test(result.deviceId) && typeof result.appVersion === 'string' ? {
      deviceId: result.deviceId, appVersion: result.appVersion,
      osVersion: String(result.osVersion ?? ''), reportedName: String(result.reportedName ?? ''),
    } : null;
  } catch {
    return null;
  }
}

/**
 * Runs before signing out on Android: the native side deletes this install's push target while the session is
 * still valid and clears the home screen widgets. Never throws; sign-out continues either way.
 */
export async function prepareMobileWidgetSignOut(uid: string | null): Promise<void> {
  if (getDashboardPlatform() !== 'android') return;
  try {
    await loadPlugin();
    if (plugin?.signOut) await plugin.signOut({ uid });
  } catch {
    // An older native host has no signOut; setAccount(null) still clears the widgets.
  }
}

/**
 * After an account deletion the user agreed to: removes [uid]'s widget caches, queued writes, per-widget selections,
 * remote-settings journal, device ID and FCM token from this phone (GeuttunWidgets.forgetAccount). Resolves false
 * when the host is older than the account deletion release (Capacitor proxies accept any method name, so an
 * older host shows up as a rejected call, not a missing method).
 */
export async function forgetMobileAccountData(uid: string): Promise<boolean> {
  if (getDashboardPlatform() !== 'android' || !uid) return false;
  try {
    await loadPlugin();
    if (!plugin?.forgetAccount) return false;
    const result = await plugin.forgetAccount({ uid });
    return result?.cleared === true;
  } catch {
    return false;
  }
}

/**
 * Account deletion: signs the Android app's native Firebase session out only while it is still [uid]
 * (GeuttunWidgets.signOutNativeAccount: the check and the sign-out run in one native call). Resolves null on another
 * platform or an app version without it; the caller then uses its own check.
 */
export async function signOutNativeAccount(uid: string): Promise<boolean | null> {
  if (getDashboardPlatform() !== 'android' || !uid) return null;
  try {
    await loadPlugin();
    if (!plugin?.signOutAccount) return null;
    return (await plugin.signOutAccount({ uid })).signedOut === true;
  } catch (error) {
    // Only an app version without the method falls back to the caller's own lookup (the accepted older-app path).
    // Any other failure of the new method skips the native sign-out instead: a separate lookup and sign-out could end
    // a session that changed meanwhile, while the deleted account's native session ends at its next token refresh
    // anyway (USER_NOT_FOUND).
    return isMissingNativeMethod(error) ? null : false;
  }
}

/**
 * Capacitor's answer for a method the installed app does not have (an app older than the call). An error code decides
 * on its own: only `UNIMPLEMENTED` means the method is missing; any other code (`UNAVAILABLE` and the like) is a
 * failure of a supported method, whatever its message says. Without a code, only wording that clearly says the method
 * is not implemented counts; "not available" and similar wording can describe a passing outage and does not.
 */
export function isMissingNativeMethod(error: unknown): boolean {
  const code = (error as { code?: unknown } | null)?.code;
  if (typeof code === 'string' && code !== '') return code === 'UNIMPLEMENTED';
  const message = error instanceof Error ? error.message : String((error as { message?: unknown } | null)?.message ?? '');
  return /\bnot implemented\b|\bunimplemented\b|\bno such method\b/i.test(message);
}

/**
 * The account [uid] was deleted on another device: the native side stops its widget uploads, settings reports and
 * push registration for it at once (WidgetGraph.uid skips a deleted account), before the user is asked about the
 * local copies. Never throws; an older app has no such call and stops when its native session ends.
 */
export async function markMobileAccountDeleted(uid: string, email: string | null): Promise<void> {
  if (getDashboardPlatform() !== 'android' || !uid) return;
  try {
    await loadPlugin();
    if (plugin?.markAccountDeleted) await plugin.markAccountDeleted({ uid, email });
  } catch {
    // An older app: the native session ends at its next token refresh (USER_NOT_FOUND) and the widgets stop then.
  }
}

/** Accounts the native side found deleted while the app was closed (a widget refresh or flush). Empty elsewhere. */
export async function readMobileDeletedAccounts(): Promise<{ uid: string; email: string | null; detectedAt: number }[]> {
  if (getDashboardPlatform() !== 'android') return [];
  try {
    await loadPlugin();
    if (!plugin?.deletedAccounts) return [];
    const result = await plugin.deletedAccounts();
    return (Array.isArray(result?.accounts) ? result.accounts : []).flatMap(entry => (
      typeof entry?.uid === 'string' && entry.uid ? [{
        uid: entry.uid,
        email: typeof entry.email === 'string' && entry.email ? entry.email : null,
        detectedAt: Number.isFinite(entry.detectedAt) ? Number(entry.detectedAt) : Date.now(),
      }] : []));
  } catch {
    return [];
  }
}

/**
 * Widget writes this phone holds after a 그뚠 reset (never sent), per account. Empty off Android or on an app without
 * holding; null when the phone could not answer (the caller keeps its questions then).
 */
export async function readMobileHeldWork(): Promise<{ uid: string; count: number; resetAt: number }[] | null> {
  if (getDashboardPlatform() !== 'android') return [];
  try {
    await loadPlugin();
    if (!plugin?.heldWork) return [];
    const result = await plugin.heldWork();
    if (!Array.isArray(result?.accounts)) return null;
    return (Array.isArray(result?.accounts) ? result.accounts : []).flatMap(entry => (
      typeof entry?.uid === 'string' && entry.uid && Number(entry.count) > 0 ? [{
        uid: entry.uid, count: Number(entry.count), resetAt: Number.isFinite(entry.resetAt) ? Number(entry.resetAt) : 0,
      }] : []));
  } catch (error) {
    return isMissingNativeMethod(error) ? [] : null;
  }
}

/**
 * The 그뚠 question's [지우기] on Android: the widget writes resets up to [upTo] held for [uid] go. true off Android
 * (nothing to clear).
 */
export async function clearMobileHeldWork(uid: string, upTo: number): Promise<boolean> {
  if (getDashboardPlatform() !== 'android' || !uid) return true;
  try {
    await loadPlugin();
    if (!plugin?.clearHeldWork) return false;
    return (await plugin.clearHeldWork({ uid, upTo })).cleared === true;
  } catch (error) {
    // An app without holding has nothing held to clear.
    return isMissingNativeMethod(error);
  }
}
