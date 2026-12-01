// Account device registry: users/{uid}/devices/{deviceId} with widget copies and stage-4 change requests.
// The device is the source of truth for its layout. The web reads copies, renames entries and removes them.
// Schema and rules: docs/geuttun-3device-widget-plan.md, firestore.rules (match /devices/{deviceId}).
import {
  collection,
  deleteField,
  doc,
  getDocs,
  onSnapshot,
  orderBy,
  query,
  updateDoc,
  writeBatch,
  type DocumentData,
  type Firestore,
  type Timestamp,
} from 'firebase/firestore';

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
}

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
  version: number;
  updatedAt: Date | null;
}

/** Stage 4 only. Devices apply requests and mark them applied or rejected. */
export interface DeviceChangeRequest {
  schemaVersion: 1;
  widgetId: string;
  baseVersion: number;
  changes: Partial<Pick<DeviceWidgetRecord, 'monitor' | 'x' | 'y' | 'width' | 'height' | 'layer' | 'locked' | 'opacity' | 'scale' | 'items'>> & {
    themeOverride?: Record<string, never>;
  };
  status: 'pending' | 'applied' | 'rejected';
  requestedAt: Timestamp;
  resolvedAt?: Timestamp;
  reason?: string;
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

/** Saves the web-only display name. An empty value restores the name the device reports. */
export async function renameDevice(db: Firestore, uid: string, deviceId: string, displayName: string): Promise<void> {
  const name = displayName.trim();
  const problem = validateDisplayName(name);
  if (problem) throw new Error(problem);
  await updateDoc(doc(db, ...devicesPath(uid), deviceId), { displayName: name ? name : deleteField() });
}

/**
 * Removes the device entry with its widget copies and change requests in one batch.
 * Firestore keeps subcollections when a parent is deleted, so the children go explicitly.
 * The device creates the entry again the next time it connects with this account and then
 * uploads only the widgets it currently has.
 */
export async function removeDevice(db: Firestore, uid: string, deviceId: string): Promise<void> {
  const device = doc(db, ...devicesPath(uid), deviceId);
  const [widgets, requests] = await Promise.all([
    getDocs(collection(device, 'widgets')),
    getDocs(collection(device, 'changeRequests')),
  ]);
  const refs = [...widgets.docs, ...requests.docs].map(entry => entry.ref);
  // A device uploads a few dozen widget copies at most, so this is one batch in practice.
  // Larger request histories fall back to child-first chunks with the device deleted last.
  const LIMIT = 499;
  let pending = refs;
  while (pending.length > LIMIT) {
    const chunk = writeBatch(db);
    pending.slice(0, LIMIT).forEach(ref => chunk.delete(ref));
    await chunk.commit();
    pending = pending.slice(LIMIT);
  }
  const batch = writeBatch(db);
  pending.forEach(ref => batch.delete(ref));
  batch.delete(device);
  await batch.commit();
}
