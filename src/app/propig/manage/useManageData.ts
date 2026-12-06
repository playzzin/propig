'use client';

// Firestore subscriptions shared by the control tower pages. Each result is keyed so a result from
// a previous account or device is never shown for the current one.
import { useEffect, useMemo, useState } from 'react';
import { db } from '@/firebase/config';
import { subscribeChangeRequests, type ChangeRequestRecord } from '@/lib/geuttunChangeRequests';
import {
  subscribeDevice,
  subscribeDeviceDisplays,
  subscribeDeviceWidgets,
  subscribeDevices,
  type DeviceDisplay,
  type DeviceRecord,
  type DeviceWidgetRecord,
  type Snapshot,
} from '@/lib/geuttunDevices';
import { subscribePresets, type GeuttunPresetSummary } from '@/lib/geuttunPresets';
import { subscribeAccountTheme, type GeuttunThemeChoice } from '@/lib/geuttunTheme';

export type Loaded<T> =
  | { state: 'loading' }
  | { state: 'ready'; value: T; fromCache: boolean }
  | { state: 'error'; error: Error };

type Keyed<T> = { key: string; result: Loaded<T> };

/**
 * Runs `subscribe` while `key` is set and returns its latest result. Subscriptions that do not
 * report cache metadata are treated as server results.
 */
export function useSubscription<T>(
  key: string | null,
  subscribe: (next: (value: T | Snapshot<T>, fromCache?: boolean) => void, fail: (error: Error) => void) => () => void,
  attempt = 0,
): Loaded<T> {
  const [state, setState] = useState<Keyed<T> | null>(null);
  useEffect(() => {
    if (!key) return;
    return subscribe(
      value => {
        const snapshot = value && typeof value === 'object' && 'fromCache' in (value as object) && 'value' in (value as object)
          ? value as Snapshot<T>
          : { value: value as T, fromCache: false };
        setState({ key, result: { state: 'ready', value: snapshot.value, fromCache: snapshot.fromCache } });
      },
      error => setState({ key, result: { state: 'error', error } }),
    );
    // subscribe is recreated each render; key and attempt identify the subscription.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [key, attempt]);
  if (!key || state?.key !== key) return { state: 'loading' };
  return state.result;
}

export function useDevices(uid: string | null, attempt = 0) {
  return useSubscription<DeviceRecord[]>(uid ? `devices/${uid}` : null, (next, fail) => subscribeDevices(db, uid!, next, fail), attempt);
}

export function useDevice(uid: string | null, deviceId: string | null, attempt = 0) {
  return useSubscription<DeviceRecord | null>(uid && deviceId ? `device/${uid}/${deviceId}` : null,
    (next, fail) => subscribeDevice(db, uid!, deviceId!, next, fail), attempt);
}

export function useDeviceWidgets(uid: string | null, deviceId: string | null, attempt = 0) {
  return useSubscription<DeviceWidgetRecord[]>(uid && deviceId ? `widgets/${uid}/${deviceId}` : null,
    (next, fail) => subscribeDeviceWidgets(db, uid!, deviceId!, next, fail), attempt);
}

export function useDeviceDisplays(uid: string | null, deviceId: string | null, attempt = 0) {
  return useSubscription<DeviceDisplay[]>(uid && deviceId ? `displays/${uid}/${deviceId}` : null,
    (next, fail) => subscribeDeviceDisplays(db, uid!, deviceId!, next, fail), attempt);
}

export function useChangeRequests(uid: string | null, deviceId: string | null, attempt = 0) {
  return useSubscription<ChangeRequestRecord[]>(uid && deviceId ? `requests/${uid}/${deviceId}` : null,
    (next, fail) => subscribeChangeRequests(db, uid!, deviceId!, next, fail), attempt);
}

export function usePresets(uid: string | null, attempt = 0) {
  return useSubscription<GeuttunPresetSummary[]>(uid ? `presets/${uid}` : null, (next, fail) => subscribePresets(db, uid!, next, fail), attempt);
}

export function useAccountTheme(uid: string | null, attempt = 0) {
  return useSubscription<GeuttunThemeChoice | null>(uid ? `theme/${uid}` : null, (next, fail) => subscribeAccountTheme(db, uid!, next, fail), attempt);
}

export interface DeviceBundle {
  requests: ChangeRequestRecord[] | null;
  widgets: DeviceWidgetRecord[] | null;
  displays: DeviceDisplay[] | null;
  error: Error | null;
}

/**
 * Subscribes to requests, widget copies and screens of every listed device (overview and
 * diagnostics). A device whose data has not arrived yet has null fields.
 */
export function useDeviceBundles(uid: string | null, deviceIds: readonly string[], include: { widgets?: boolean; displays?: boolean } = {}) {
  const idsKey = deviceIds.join(',');
  const [bundles, setBundles] = useState<{ key: string; map: Record<string, DeviceBundle> } | null>(null);
  const key = uid ? `${uid}|${idsKey}|${include.widgets ? 1 : 0}${include.displays ? 1 : 0}` : null;

  useEffect(() => {
    if (!uid || !key) return;
    const ids = idsKey ? idsKey.split(',') : [];
    const update = (deviceId: string, patch: Partial<DeviceBundle>) => setBundles(previous => {
      const map = previous?.key === key ? previous.map : {};
      const current = map[deviceId] ?? { requests: null, widgets: null, displays: null, error: null };
      return { key, map: { ...map, [deviceId]: { ...current, ...patch } } };
    });
    const fail = (deviceId: string) => (error: Error) => update(deviceId, { error });
    const stops = ids.flatMap(deviceId => [
      subscribeChangeRequests(db, uid, deviceId, requests => update(deviceId, { requests }), fail(deviceId)),
      ...(include.widgets ? [subscribeDeviceWidgets(db, uid, deviceId, ({ value }) => update(deviceId, { widgets: value }), fail(deviceId))] : []),
      ...(include.displays ? [subscribeDeviceDisplays(db, uid, deviceId, ({ value }) => update(deviceId, { displays: value }), fail(deviceId))] : []),
    ]);
    return () => stops.forEach(stop => stop());
  }, [uid, key, idsKey, include.widgets, include.displays]);

  return useMemo(() => (bundles?.key === key ? bundles.map : {}), [bundles, key]);
}
