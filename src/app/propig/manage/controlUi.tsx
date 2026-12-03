'use client';

import { CircleCheck, CircleX, Clock3, LoaderCircle, Repeat2, TimerOff, type LucideIcon } from 'lucide-react';
import { db } from '@/firebase/config';
import {
  ChangeRequestBusyError,
  type ChangeRequestRecord,
  type ChangeRequestStatus,
  type DeviceChanges,
  type WidgetChanges,
} from '@/lib/geuttunChangeRequests';
import { PresetConflictError } from '@/lib/geuttunPresets';
import {
  NoChangeError,
  REQUEST_STATUS_LABELS,
  displayStatus,
  requestReasonText,
  statusTone,
  submitControlRequest,
  type ControlRequestResult,
} from '@/lib/geuttunControl';
import type { DeviceRecord, DeviceWidgetRecord } from '@/lib/geuttunDevices';
import styles from './Control.module.css';

const STATUS_ICONS: Record<ChangeRequestStatus, LucideIcon> = {
  pending: Clock3, applying: LoaderCircle, applied: CircleCheck, rejected: CircleX, expired: TimerOff, replaced: Repeat2,
};

export function StatusBadge({ status }: { status: ChangeRequestStatus }) {
  const Icon = STATUS_ICONS[status];
  return (
    <span className={styles.badge} data-tone={statusTone(status)} data-status={status}>
      <Icon size={14} aria-hidden="true" strokeWidth={2.25} />
      {REQUEST_STATUS_LABELS[status]}
    </span>
  );
}

/** Status badge with the plain-language reason for rejected and expired requests. */
export function RequestStatus({ request, now, compact = false }: { request: ChangeRequestRecord; now: number; compact?: boolean }) {
  const status = displayStatus(request, now);
  const reason = requestReasonText(request, now);
  return (
    <span className={styles.statusBlock}>
      <StatusBadge status={status} />
      {reason && !compact ? <span className={styles.reason} data-tone={statusTone(status)}>{reason}{request.reasonDetail ? ` (${request.reasonDetail})` : ''}</span> : null}
    </span>
  );
}

const dateTime = new Intl.DateTimeFormat('ko-KR', { month: 'numeric', day: 'numeric', hour: '2-digit', minute: '2-digit' });

export function formatTime(date: Date | null): string {
  return date ? dateTime.format(date) : '보내는 중';
}

/** Korean message for a failed request, preset save or delete. */
export function submitErrorText(error: unknown): string {
  if (error instanceof ChangeRequestBusyError || error instanceof PresetConflictError || error instanceof NoChangeError) return error.message;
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

/** The copy's values at its version, what a widget request is compared with. */
export function widgetOriginal(widget: DeviceWidgetRecord): Record<string, unknown> {
  return {
    monitor: widget.monitor, x: widget.x, y: widget.y, width: widget.width, height: widget.height, layer: widget.layer,
    locked: widget.locked, opacity: widget.opacity, scale: widget.scale, items: widget.items, themeOverride: widget.themeOverride,
  };
}

/** The device settings at settingsVersion, what a device request is compared with. */
export function deviceOriginal(device: DeviceRecord): Record<string, unknown> {
  return {
    theme: device.theme.theme ?? null,
    accent: device.theme.accent ?? null,
    presetId: device.preset?.id ?? null,
    presetGeneration: device.preset?.generation ?? null,
    presetVersion: device.preset?.version ?? null,
  };
}

/**
 * Sends only what the user changed. The merge with the pending request happens inside the slot
 * transaction (submitControlRequest), so a request another tab sent meanwhile is not lost.
 */
export function sendWidgetRequest(
  uid: string,
  deviceId: string,
  widget: DeviceWidgetRecord,
  edits: WidgetChanges,
  /** Adjusts the changes after the merge with the pending request, inside the transaction. */
  adjust?: (merged: Record<string, unknown>, original: Record<string, unknown>) => Record<string, unknown>,
): Promise<ControlRequestResult> {
  return submitControlRequest(db, uid, deviceId, { target: 'widget', widgetId: widget.id, baseVersion: widget.version },
    edits as Record<string, unknown>, widgetOriginal(widget), adjust);
}

export function sendDeviceRequest(uid: string, device: DeviceRecord, edits: DeviceChanges): Promise<ControlRequestResult> {
  return submitControlRequest(db, uid, device.id, { target: 'device', baseVersion: device.settingsVersion },
    edits as Record<string, unknown>, deviceOriginal(device));
}

export const STALE_PRESET_NOTE = ' 대기 중이던 조합 요청은 그 뒤 조합이 바뀌어 뺐습니다. 조합을 보내려면 ‘조합 보내기’에서 다시 골라 주세요.';

export function isOpen(request: ChangeRequestRecord | null | undefined, now: number): request is ChangeRequestRecord {
  if (!request) return false;
  const status = displayStatus(request, now);
  return status === 'pending' || status === 'applying';
}
