'use client';

// Questions and notices about deletions made on another device (src/app/propig/_lib/deviceAccountWatch.ts). Renders
// nothing until there is something to say; the panel and its styles load only then.
import { lazy, Suspense, useSyncExternalStore } from 'react';
import { deviceNotices, subscribeDeviceNotices, type DeviceNotices } from '@/app/propig/_lib/deviceAccountWatch';

const Panel = lazy(() => import('./DeviceAccountNoticePanel'));
const empty: DeviceNotices = { deleted: [], reset: null, outcome: null, android: false, stale: false };

export function DeviceAccountNotices({ enabled }: { enabled: boolean }) {
  const notices = useSyncExternalStore(subscribeDeviceNotices, deviceNotices, () => empty);
  if (!enabled || (!notices.deleted.length && !notices.reset && !notices.outcome && !notices.stale)) return null;
  return (
    <Suspense fallback={null}>
      <Panel notices={notices} />
    </Suspense>
  );
}
