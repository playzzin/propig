// Registers the 그뚠앱 (Capacitor Android) install as an account device while the web dashboard runs natively.
// Android 1.2.0+ owns the device ID, the APK version and the home screen widget copies (widgetCount); the
// dashboard then only refreshes lastSeenAt with the native values. Older APKs keep the WebView fallback.
import { doc, getDoc, serverTimestamp, setDoc, updateDoc, type Firestore } from 'firebase/firestore';
import { getDashboardPlatform, readNativeAndroidDevice } from '@/app/propig/_lib/mobileDashboardWidget';

// The web shows a device as connected for two minutes after its last report.
const HEARTBEAT_MS = 60 * 1000;
const STORAGE_PREFIX = 'geuttun.device.android.';
const ANDROID_CAPABILITIES = ['dashboard', 'home-widgets'];
// Written only when the dashboard creates the entry before the native registry does. Afterwards the native app
// (DeviceRegistry.kt) owns `capabilities`: it adds `widget-theme` once it applies widget themes (stage 4), and a
// heartbeat must not take that away.
const NATIVE_CAPABILITIES = ['dashboard', 'home-widgets', 'push'];

export interface AndroidDeviceReport {
  reportedName: string;
  osVersion: string;
  appVersion: string;
}

/** Reads the model and Android version from the WebView user agent. No serial or hardware identifiers. */
export function readAndroidReport(userAgent: string): AndroidDeviceReport {
  const match = /Android\s+([0-9][0-9.]*)(?:;\s*([^;)]+?))?(?:\s+Build\/[^;)]*)?[;)]/.exec(userAgent);
  const version = match?.[1];
  const model = match?.[2]?.trim();
  const clean = (value: string | undefined, max: number) =>
    value && /^[\p{L}\p{N} ._+()-]+$/u.test(value) && value.toUpperCase() !== 'K' ? value.slice(0, max) : undefined;
  return {
    reportedName: clean(model, 64) ?? 'Android 기기',
    osVersion: version ? `Android ${version}`.slice(0, 64) : 'Android',
    // Replaced by the installed APK version when the native bridge answers (Android 1.2.0+).
    appVersion: 'web',
  };
}

function randomDeviceId(): string {
  const bytes = new Uint8Array(16);
  crypto.getRandomValues(bytes);
  return Array.from(bytes, byte => byte.toString(16).padStart(2, '0')).join('');
}

/** One random identifier per install and account, kept in this app's WebView storage. */
export function androidDeviceId(uid: string, storage: Pick<Storage, 'getItem' | 'setItem'> = window.localStorage): string {
  const key = STORAGE_PREFIX + uid;
  const saved = storage.getItem(key);
  if (saved && /^[a-f0-9]{32}$/.test(saved)) return saved;
  const created = randomDeviceId();
  storage.setItem(key, created);
  return created;
}

/** Creates or refreshes the device entry. Exported for the emulator check. */
export async function reportAndroidDevice(db: Firestore, uid: string, deviceId: string, report: AndroidDeviceReport,
  nativeWidgets = false): Promise<void> {
  const ref = doc(db, 'users', uid, 'devices', deviceId);
  const fields = {
    schemaVersion: 1,
    kind: 'android',
    reportedName: report.reportedName,
    appVersion: report.appVersion,
    osVersion: report.osVersion,
    // The native app reports widgetCount with the widget copies; an older APK has none.
    ...(nativeWidgets ? {} : { widgetCount: 0, capabilities: ANDROID_CAPABILITIES }),
    lastSeenAt: serverTimestamp(),
  };
  const existing = await getDoc(ref);
  if (existing.exists()) await updateDoc(ref, fields);
  else await setDoc(ref, { ...fields, capabilities: nativeWidgets ? NATIVE_CAPABILITIES : ANDROID_CAPABILITIES, createdAt: serverTimestamp() });
}

let activeUid: string | null = null;
let timer: number | undefined;
let sendNow: (() => Promise<void>) | undefined;
let listening = false;

function stop() {
  if (timer !== undefined) window.clearInterval(timer);
  timer = undefined;
  activeUid = null;
  sendNow = undefined;
}

/** Called on every auth change. Guests and non-Android platforms upload nothing. */
export function syncAndroidDevice(uid: string | null): void {
  if (typeof window === 'undefined' || getDashboardPlatform() !== 'android') return;
  if (uid === activeUid) return;
  stop();
  if (!uid) return;
  activeUid = uid;
  const send = async () => {
    if (activeUid !== uid || document.visibilityState === 'hidden') return;
    try {
      const { db } = await import('@/firebase/config');
      const webId = androidDeviceId(uid);
      const native = await readNativeAndroidDevice(uid, webId);
      if (activeUid !== uid) return;
      const report = readAndroidReport(navigator.userAgent);
      if (native) {
        await reportAndroidDevice(db, uid, native.deviceId, {
          reportedName: native.reportedName || report.reportedName,
          osVersion: native.osVersion || report.osVersion,
          appVersion: native.appVersion,
        }, true);
      } else {
        await reportAndroidDevice(db, uid, webId, report);
      }
    } catch {
      // Offline or signed out mid-request. The next heartbeat or app start retries.
    }
  };
  sendNow = send;
  void send();
  timer = window.setInterval(() => void send(), HEARTBEAT_MS);
  if (!listening) {
    listening = true;
    // Returning to the app counts as a fresh connection.
    document.addEventListener('visibilitychange', () => {
      if (document.visibilityState === 'visible') void sendNow?.();
    });
  }
}
