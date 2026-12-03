// Account device registry: users/{uid}/devices/{deviceId} with widget copies and stage-4 change requests
// (requests and their slots: src/lib/geuttunChangeRequests.ts).
// The device is the source of truth for its layout. The web reads copies, renames entries and removes them.
// Schema and rules: docs/geuttun-3device-widget-plan.md, firestore.rules (match /devices/{deviceId}).
import {
  collection,
  deleteField,
  doc,
  getDocFromServer,
  getDocsFromServer,
  onSnapshot,
  orderBy,
  query,
  runTransaction,
  serverTimestamp,
  updateDoc,
  type DocumentData,
  type Firestore,
  type Timestamp,
  type Transaction,
} from 'firebase/firestore';
import { readGeuttunThemeChoice, type GeuttunThemeChoice } from './geuttunTheme';

export type DeviceKind = 'windows' | 'android';

export interface DeviceRecord {
  id: string;
  kind: DeviceKind;
  reportedName: string;
  displayName: string | null;
  appVersion: string;
  osVersion: string;
  lastSeenAt: Date | null;
  createdAt: Date | null;
  capabilities: string[];
  widgetCount: number | null;
  /** Compared with device-level change requests. Missing means 0. */
  settingsVersion: number;
  /** Device theme override (stage 4). Empty when the device inherits the account default. */
  theme: GeuttunThemeChoice;
  preset: { id: string; generation: string; version: number } | null;
  /** Number of screens the Windows device reported (devices/{id}/displays). Null until reported. */
  displayCount: number | null;
}

export interface DeviceRect {
  x: number;
  y: number;
  width: number;
  height: number;
}

/**
 * devices/{deviceId}/displays/{displayId}. bounds and workArea are physical pixels of the Windows
 * virtual desktop, one coordinate space shared by every screen (the primary screen's top-left is
 * 0,0; other screens may be negative). scale is that screen's DPI / 96.
 */
export interface DeviceDisplay {
  /** Opaque id the device derives for the screen; stable across restarts. */
  id: string;
  /** The value widget copies use as `monitor` (e.g. DISPLAY2). */
  name: string;
  primary: boolean;
  bounds: DeviceRect;
  workArea: DeviceRect;
  scale: number;
  updatedAt: Date | null;
}

export const DEVICE_DISPLAYS_MAX = 16;

export type DeviceWidgetLayer = 'desktop' | 'topmost';

export interface DeviceWidgetRecord {
  id: string;
  kind: string;
  monitor: string | null;
  x: number;
  y: number;
  width: number;
  height: number;
  layer: DeviceWidgetLayer;
  locked: boolean;
  opacity: number;
  scale: number;
  items: string[];
  themeOverride: GeuttunThemeChoice;
  version: number;
  updatedAt: Date | null;
}

export const DEVICE_CONNECTED_WINDOW_MS = 2 * 60 * 1000;
export const DEVICE_DISPLAY_NAME_MAX = 40;
const DEVICE_ID = /^[a-f0-9]{32}$/;

export function isDeviceId(value: string): boolean {
  return DEVICE_ID.test(value);
}

export function isDeviceConnected(lastSeenAt: Date | null, now = Date.now()): boolean {
  return lastSeenAt != null && now - lastSeenAt.getTime() <= DEVICE_CONNECTED_WINDOW_MS && lastSeenAt.getTime() - now < DEVICE_CONNECTED_WINDOW_MS;
}

export function deviceName(device: Pick<DeviceRecord, 'displayName' | 'reportedName'>): string {
  return device.displayName?.trim() || device.reportedName;
}

/** Mirrors validDeviceText in firestore.rules so the form can explain a rejection before saving. */
export function validateDisplayName(value: string): string | null {
  const name = value.trim();
  if (name.length > DEVICE_DISPLAY_NAME_MAX) return `이름은 ${DEVICE_DISPLAY_NAME_MAX}자까지 입력할 수 있습니다.`;
  if (/[A-Za-z][A-Za-z0-9+.-]*:\/\/|[A-Za-z]:[\\/]|\\\\/.test(name)) return '주소나 파일 경로는 이름으로 쓸 수 없습니다.';
  if (/[\u0000-\u001f\u007f]/.test(name)) return '표시할 수 없는 문자가 있습니다.';
  return null;
}

function toDate(value: unknown): Date | null {
  if (value && typeof value === 'object' && 'toDate' in value && typeof (value as Timestamp).toDate === 'function') {
    return (value as Timestamp).toDate();
  }
  return null;
}

function text(value: unknown, fallback = ''): string {
  return typeof value === 'string' ? value : fallback;
}

function number(value: unknown, fallback: number): number {
  return typeof value === 'number' && Number.isFinite(value) ? value : fallback;
}

function strings(value: unknown): string[] {
  return Array.isArray(value) ? value.filter((item): item is string => typeof item === 'string') : [];
}

function readRect(value: unknown): DeviceRect | null {
  if (!value || typeof value !== 'object') return null;
  const rect = value as Record<string, unknown>;
  const [x, y, width, height] = [rect.x, rect.y, rect.width, rect.height].map(entry => number(entry, Number.NaN));
  return [x, y, width, height].every(Number.isFinite) && width > 0 && height > 0 ? { x, y, width, height } : null;
}

export function readDeviceDisplay(id: string, data: DocumentData): DeviceDisplay | null {
  const bounds = readRect(data.bounds);
  const workArea = readRect(data.workArea);
  if (typeof data.name !== 'string' || !bounds || !workArea) return null;
  return {
    id,
    name: data.name,
    primary: data.primary === true,
    bounds,
    workArea,
    scale: number(data.scale, 1),
    updatedAt: toDate(data.updatedAt),
  };
}

/**
 * Places a widget copy on the shared pixel space. Widget x, y, width and height are DIP relative
 * to the work area of its `monitor`; DIP times the screen scale gives pixels.
 */
export function widgetRectInPixels(
  widget: Pick<DeviceWidgetRecord, 'x' | 'y' | 'width' | 'height'>,
  display: Pick<DeviceDisplay, 'workArea' | 'scale'>,
): DeviceRect {
  return {
    x: display.workArea.x + widget.x * display.scale,
    y: display.workArea.y + widget.y * display.scale,
    width: widget.width * display.scale,
    height: widget.height * display.scale,
  };
}

/** Places a preset rectangle (0..1 ratios of the work area) on the shared pixel space. */
export function ratioRectInPixels(rect: DeviceRect, display: Pick<DeviceDisplay, 'workArea'>): DeviceRect {
  const area = display.workArea;
  return {
    x: area.x + rect.x * area.width,
    y: area.y + rect.y * area.height,
    width: rect.width * area.width,
    height: rect.height * area.height,
  };
}

/** Preset monitorSlot order: primary first, then left to right, then top to bottom. */
export function orderDisplaysForPresetSlots<T extends Pick<DeviceDisplay, 'primary' | 'bounds'>>(displays: T[]): T[] {
  return [...displays].sort((a, b) => Number(b.primary) - Number(a.primary) || a.bounds.x - b.bounds.x || a.bounds.y - b.bounds.y);
}

export function readDevice(id: string, data: DocumentData): DeviceRecord | null {
  if (data.kind !== 'windows' && data.kind !== 'android') return null;
  return {
    id,
    kind: data.kind,
    reportedName: text(data.reportedName, data.kind === 'windows' ? 'Windows PC' : 'Android 기기'),
    displayName: typeof data.displayName === 'string' && data.displayName.trim() ? data.displayName : null,
    appVersion: text(data.appVersion, '-'),
    osVersion: text(data.osVersion, '-'),
    lastSeenAt: toDate(data.lastSeenAt),
    createdAt: toDate(data.createdAt),
    capabilities: strings(data.capabilities),
    widgetCount: typeof data.widgetCount === 'number' ? data.widgetCount : null,
    settingsVersion: Number.isInteger(data.settingsVersion) ? data.settingsVersion : 0,
    theme: readGeuttunThemeChoice(data),
    preset: typeof data.presetId === 'string' && typeof data.presetGeneration === 'string' && Number.isInteger(data.presetVersion)
      ? { id: data.presetId, generation: data.presetGeneration, version: data.presetVersion }
      : null,
    displayCount: Number.isInteger(data.displayCount) ? data.displayCount : null,
  };
}

export function readDeviceWidget(id: string, data: DocumentData): DeviceWidgetRecord {
  return {
    id,
    kind: text(data.kind, id),
    monitor: typeof data.monitor === 'string' ? data.monitor : null,
    x: number(data.x, 0),
    y: number(data.y, 0),
    width: number(data.width, 0),
    height: number(data.height, 0),
    layer: data.layer === 'topmost' ? 'topmost' : 'desktop',
    locked: data.locked === true,
    opacity: number(data.opacity, 100),
    scale: number(data.scale, 100),
    items: strings(data.items),
    themeOverride: readGeuttunThemeChoice(data.themeOverride),
    version: number(data.version, 1),
    updatedAt: toDate(data.updatedAt),
  };
}

const devicesPath = (uid: string) => ['users', uid, 'devices'] as const;

/**
 * fromCache is true until the server confirms the result. An empty cached result is not proof that
 * the account has no devices, so the pages keep loading (or explain that they are offline) instead.
 */
export type Snapshot<T> = { value: T; fromCache: boolean };
const withMetadata = { includeMetadataChanges: true } as const;

export function subscribeDevices(
  db: Firestore,
  uid: string,
  next: (devices: Snapshot<DeviceRecord[]>) => void,
  fail: (error: Error) => void,
): () => void {
  return onSnapshot(
    query(collection(db, ...devicesPath(uid)), orderBy('lastSeenAt', 'desc')),
    withMetadata,
    snapshot => next({
      value: snapshot.docs.map(entry => readDevice(entry.id, entry.data())).filter((entry): entry is DeviceRecord => entry != null),
      fromCache: snapshot.metadata.fromCache,
    }),
    fail,
  );
}

export function subscribeDevice(
  db: Firestore,
  uid: string,
  deviceId: string,
  next: (device: Snapshot<DeviceRecord | null>) => void,
  fail: (error: Error) => void,
): () => void {
  return onSnapshot(
    doc(db, ...devicesPath(uid), deviceId),
    withMetadata,
    snapshot => next({ value: snapshot.exists() ? readDevice(snapshot.id, snapshot.data()) : null, fromCache: snapshot.metadata.fromCache }),
    fail,
  );
}

export function subscribeDeviceWidgets(
  db: Firestore,
  uid: string,
  deviceId: string,
  next: (widgets: Snapshot<DeviceWidgetRecord[]>) => void,
  fail: (error: Error) => void,
): () => void {
  return onSnapshot(
    collection(db, ...devicesPath(uid), deviceId, 'widgets'),
    withMetadata,
    snapshot => next({
      value: snapshot.docs.map(entry => readDeviceWidget(entry.id, entry.data())).sort((a, b) => a.kind.localeCompare(b.kind)),
      fromCache: snapshot.metadata.fromCache,
    }),
    fail,
  );
}

/** Screens of a Windows device, in preset slot order (primary first, then left to right). */
export function subscribeDeviceDisplays(
  db: Firestore,
  uid: string,
  deviceId: string,
  next: (displays: Snapshot<DeviceDisplay[]>) => void,
  fail: (error: Error) => void,
): () => void {
  return onSnapshot(
    collection(db, ...devicesPath(uid), deviceId, 'displays'),
    withMetadata,
    snapshot => next({
      value: orderDisplaysForPresetSlots(snapshot.docs
        .map(entry => readDeviceDisplay(entry.id, entry.data()))
        .filter((entry): entry is DeviceDisplay => entry != null)),
      fromCache: snapshot.metadata.fromCache,
    }),
    fail,
  );
}

/** Saves the web-only display name. An empty value restores the name the device reports. */
export async function renameDevice(db: Firestore, uid: string, deviceId: string, displayName: string): Promise<void> {
  const name = displayName.trim();
  const problem = validateDisplayName(name);
  if (problem) throw new Error(problem);
  await updateDoc(doc(db, ...devicesPath(uid), deviceId), { displayName: name ? name : deleteField() });
}

/** Firestore's limit on writes in one batch. */
const BATCH_WRITE_LIMIT = 500;

function isPermissionDenied(error: unknown): boolean {
  return (error as { code?: string }).code === 'permission-denied';
}

/** A removal stopped because the device registered again (removeDevice). */
export class DeviceRegistrationChanged extends Error {
  constructor() {
    super('기기가 다시 등록되어 제거하지 않았습니다.');
    this.name = 'DeviceRegistrationChanged';
  }
}

/** Which registration a device document is: its creation time (a new registration writes a new one). */
function registrationOf(snapshot: { exists(): boolean; data(): DocumentData | undefined }): string | null {
  if (!snapshot.exists()) return null;
  const created = snapshot.data()?.createdAt as { toMillis?: () => number } | undefined;
  return typeof created?.toMillis === 'function' ? String(created.toMillis()) : 'unknown';
}

/**
 * Removes the device entry with its widget copies, change requests, request slots and screens.
 * Firestore keeps subcollections when a parent is deleted, so the children go explicitly.
 *
 * Batch order (the rules let a schemaVersion 2 widget copy go only together with the device, in a
 * commit that stamps the device's widgetSyncAt, or by an admin):
 * 1. Requests, slots and screens in batches of up to 500. These never contain a widget copy.
 * 2. Widget copies together with the device delete in one final batch (up to 499 copies).
 * 3. Only if there are more copies than fit (devices report at most 64, so this is a damaged
 *    account): the overflow goes first in batches of 499 deletes plus a widgetSyncAt stamp on the
 *    device. An admin cannot write the device, so for an admin the stamp is dropped; admin
 *    deletes are allowed without it.
 * A failure part-way leaves the device and its remaining copies; running it again finishes.
 * The device creates the entry again the next time it connects with this account and then
 * uploads only the widgets it currently has.
 * Every commit is a transaction, so nothing waits in the SDK's offline queue (a transaction runs only online), and it
 * first reads the device in that transaction: it deletes only while the registration is the one read here (same
 * `createdAt`). A delete carries no reset generation (docs/account-deletion-device-contract.md 4.2), so a removal that
 * reached the server after a 그뚠 reset, or after the device registered again, would otherwise remove the newer entry;
 * now it fails with DeviceRegistrationChanged and removes nothing more.
 * The registration is settled before anything else is read: [shownCreatedAt] (the one the user saw and chose to
 * remove, from the device screen) must be the server's, and only then are the lists read, from the server. Read in
 * parallel, the lists could come from the old registration and the device from the new one, and the commits would then
 * delete the new registration's copies that share an ID with old ones. A registration that changes after this read
 * fails every later commit.
 */
export async function removeDevice(db: Firestore, uid: string, deviceId: string, shownCreatedAt?: Date | null): Promise<void> {
  const device = doc(db, ...devicesPath(uid), deviceId);
  const registration = registrationOf(await getDocFromServer(device));
  if (shownCreatedAt && registration !== String(shownCreatedAt.getTime())) throw new DeviceRegistrationChanged();
  const [widgets, requests, slots, displays] = await Promise.all([
    getDocsFromServer(collection(device, 'widgets')),
    getDocsFromServer(collection(device, 'changeRequests')),
    getDocsFromServer(collection(device, 'changeSlots')),
    getDocsFromServer(collection(device, 'displays')),
  ]);
  const commit = (write: (transaction: Transaction) => void) => runTransaction(db, async transaction => {
    if (registrationOf(await transaction.get(device)) !== registration) throw new DeviceRegistrationChanged();
    write(transaction);
  });

  const others = [...requests.docs, ...slots.docs, ...displays.docs].map(entry => entry.ref);
  for (let start = 0; start < others.length; start += BATCH_WRITE_LIMIT) {
    await commit(transaction => others.slice(start, start + BATCH_WRITE_LIMIT).forEach(ref => transaction.delete(ref)));
  }

  const copies = widgets.docs.map(entry => entry.ref);
  const finalCopies = BATCH_WRITE_LIMIT - 1;
  const overflow = copies.slice(0, Math.max(0, copies.length - finalCopies));
  for (let start = 0; start < overflow.length; start += BATCH_WRITE_LIMIT - 1) {
    const chunk = overflow.slice(start, start + BATCH_WRITE_LIMIT - 1);
    try {
      await commit(transaction => {
        chunk.forEach(ref => transaction.delete(ref));
        transaction.update(device, { widgetSyncAt: serverTimestamp() });
      });
    } catch (error) {
      if (!isPermissionDenied(error)) throw error;
      await commit(transaction => chunk.forEach(ref => transaction.delete(ref)));
    }
  }

  await commit(transaction => {
    copies.slice(overflow.length).forEach(ref => transaction.delete(ref));
    transaction.delete(device);
  });
}
