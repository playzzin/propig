'use client';

import { db } from '@/firebase/config';
import {
  ChangeRequestBusyError,
  isChangeRequestExpired,
  submitChangeRequest,
  type ChangeRequestRecord,
  type ChangeRequestStatus,
  type DeviceChanges,
  type WidgetChanges,
} from '@/lib/geuttunChangeRequests';
import { PresetConflictError } from '@/lib/geuttunPresets';
import { REQUEST_STATUS_LABELS, displayStatus, requestReasonText, statusTone } from '@/lib/geuttunControl';
import styles from './Control.module.css';

export function StatusBadge({ status }: { status: ChangeRequestStatus }) {
  return <span className={styles.badge} data-tone={statusTone(status)}>{REQUEST_STATUS_LABELS[status]}</span>;
}

/** Status badge with the plain-language reason for rejected and expired requests. */
export function RequestStatus({ request, now, compact = false }: { request: ChangeRequestRecord; now: number; compact?: boolean }) {
  const status = displayStatus(request, now);
  const reason = requestReasonText(request, now);
  return (
    <span className={styles.statusBlock}>
      <StatusBadge status={status} />
      {reason && !compact ? <span className={styles.reason}>{reason}{request.reasonDetail ? ` (${request.reasonDetail})` : ''}</span> : null}
    </span>
  );
}

const dateTime = new Intl.DateTimeFormat('ko-KR', { month: 'numeric', day: 'numeric', hour: '2-digit', minute: '2-digit' });

export function formatTime(date: Date | null): string {
  return date ? dateTime.format(date) : '보내는 중';
}

/** Korean message for a failed request, preset save or delete. */
export function submitErrorText(error: unknown): string {
  if (error instanceof ChangeRequestBusyError || error instanceof PresetConflictError) return error.message;
  const code = (error as { code?: string })?.code;
  if (code === 'permission-denied') {
    return '요청이 거부되었습니다. 기기가 목록에서 빠졌거나, 보내려던 조합이 방금 바뀌었을 수 있습니다. 화면이 새로 고쳐지면 다시 시도해 주세요.';
  }
  if (code === 'unavailable' || code === 'failed-precondition' || (typeof navigator !== 'undefined' && navigator.onLine === false)) {
    return '오프라인 상태라 요청을 보내지 못했습니다. 연결을 확인한 뒤 다시 시도해 주세요.';
  }
  if (error instanceof Error && /[가-힣]/.test(error.message)) return error.message;
  return '요청을 보내지 못했습니다. 잠시 뒤 다시 시도해 주세요.';
}

/**
 * Sending a request replaces this target's pending request, so the pending request's other changes
 * are carried into the new one (a newer value for the same field wins).
 */
function mergeWithPending<T extends object>(open: ChangeRequestRecord | null, changes: T): T {
  if (!open || open.status !== 'pending' || isChangeRequestExpired(open)) return changes;
  return { ...(open.changes as T), ...changes };
}

export async function sendWidgetRequest(
  uid: string,
  deviceId: string,
  widget: { id: string; version: number },
  changes: WidgetChanges,
  open: ChangeRequestRecord | null,
) {
  return submitChangeRequest(db, uid, deviceId, {
    target: 'widget',
    widgetId: widget.id,
    baseVersion: widget.version,
    changes: mergeWithPending(open, changes),
  });
}

export async function sendDeviceRequest(
  uid: string,
  deviceId: string,
  settingsVersion: number,
  changes: DeviceChanges,
  open: ChangeRequestRecord | null,
) {
  return submitChangeRequest(db, uid, deviceId, {
    target: 'device',
    baseVersion: settingsVersion,
    changes: mergeWithPending(open, changes),
  });
}

export function isOpen(request: ChangeRequestRecord | null | undefined, now: number): request is ChangeRequestRecord {
  if (!request) return false;
  const status = displayStatus(request, now);
  return status === 'pending' || status === 'applying';
}
