'use client';

import { useState } from 'react';
import { Layers, Lock, LockOpen, Move, Search, SlidersHorizontal } from 'lucide-react';
import type { ChangeRequestRecord, WidgetChanges } from '@/lib/geuttunChangeRequests';
import { displayStatus, placementOf } from '@/lib/geuttunControl';
import type { DeviceKind, DeviceWidgetRecord } from '@/lib/geuttunDevices';
import { RequestStatus, isOpen, sendWidgetRequest, submitErrorText } from '../../controlUi';
import { widgetLabels } from '../deviceUi';
import { WidgetIcon, placementText } from './widgetUi';
import styles from '../../Control.module.css';

export type WidgetFilter = 'all' | 'open' | 'failed' | 'locked';

const SEARCH_FROM = 6;

export function widgetName(widget: DeviceWidgetRecord) {
  return widgetLabels[widget.kind] ?? widget.kind;
}

function matches(filter: WidgetFilter, widget: DeviceWidgetRecord, request: ChangeRequestRecord | null, now: number) {
  if (filter === 'all') return true;
  if (filter === 'locked') return widget.locked;
  if (!request) return false;
  const status = displayStatus(request, now);
  return filter === 'open' ? status === 'pending' || status === 'applying' : status === 'rejected' || status === 'expired';
}

interface Props {
  uid: string;
  deviceId: string;
  kind: DeviceKind;
  widgets: DeviceWidgetRecord[];
  latest: Map<string, ChangeRequestRecord>;
  selectedId: string | null;
  onSelect: (id: string) => void;
  /** Selects the widget and moves to its options and theme. */
  onEdit: (id: string) => void;
  /** Selects the widget and moves focus to it on the minimap (Windows). */
  onLocate: (id: string) => void;
  /** A quick action sent a request for this widget; the options form starts again from it. */
  onQuickSent: (id: string) => void;
  filter: WidgetFilter;
  onFilter: (filter: WidgetFilter) => void;
  now: number;
}

/**
 * Widgets as cards: what each one is, where it is, the state of its newest request with the
 * reason in plain words, and quick actions. The list and the minimap share one selection.
 */
export default function WidgetCards({ uid, deviceId, kind, widgets, latest, selectedId, onSelect, onEdit, onLocate, onQuickSent, filter, onFilter, now }: Props) {
  const [search, setSearch] = useState('');
  const [sending, setSending] = useState<string | null>(null);
  const [notes, setNotes] = useState<Record<string, { text: string; error: boolean }>>({});
  const windows = kind === 'windows';

  const counts = { all: widgets.length, open: 0, failed: 0, locked: 0 };
  for (const widget of widgets) {
    const request = latest.get(widget.id) ?? null;
    if (matches('open', widget, request, now)) counts.open += 1;
    if (matches('failed', widget, request, now)) counts.failed += 1;
    if (widget.locked) counts.locked += 1;
  }
  const filters: Array<{ id: WidgetFilter; label: string }> = [
    { id: 'all', label: '전체' },
    { id: 'open', label: '진행 중' },
    { id: 'failed', label: '확인 필요' },
    ...(windows ? [{ id: 'locked' as const, label: '잠김' }] : []),
  ];
  const query = search.trim().toLowerCase();
  const shown = widgets.filter(widget => matches(filter, widget, latest.get(widget.id) ?? null, now) &&
    (!query || widgetName(widget).toLowerCase().includes(query) || widget.kind.includes(query)));

  async function toggleLock(widget: DeviceWidgetRecord, request: ChangeRequestRecord | null) {
    const open = isOpen(request, now) ? request : null;
    const locked = ((open?.changes ?? {}) as WidgetChanges).locked ?? widget.locked;
    setSending(widget.id);
    setNotes(previous => { const next = { ...previous }; delete next[widget.id]; return next; });
    try {
      await sendWidgetRequest(uid, deviceId, widget, { locked: !locked });
      onQuickSent(widget.id);
      setNotes(previous => ({ ...previous, [widget.id]: { text: locked ? '잠금 해제를 요청했습니다.' : '잠금을 요청했습니다.', error: false } }));
    } catch (error) {
      setNotes(previous => ({ ...previous, [widget.id]: { text: submitErrorText(error), error: true } }));
    } finally {
      setSending(null);
    }
  }

  return (
    <div className={styles.cardsWrap}>
      {widgets.length > 1 ? (
        <div className={styles.filterBar}>
          <div className={styles.filterChips} role="group" aria-label="위젯 거르기">
            {filters.map(entry => (
              <button key={entry.id} type="button" className={styles.filterChip} aria-pressed={filter === entry.id}
                onClick={() => onFilter(entry.id)} data-tone={entry.id === 'failed' && counts.failed ? 'danger' : undefined}>
                {entry.label} <span className={styles.count}>{counts[entry.id]}</span>
              </button>
            ))}
          </div>
          {widgets.length >= SEARCH_FROM ? (
            <label className={styles.searchField}>
              <Search size={16} aria-hidden="true" />
              <span className="sr-only">위젯 이름으로 찾기</span>
              <input type="search" value={search} placeholder="위젯 찾기" onChange={event => setSearch(event.target.value)} />
            </label>
          ) : null}
        </div>
      ) : null}

      {shown.length === 0 ? (
        <div className={styles.emptyState}>
          <p>조건에 맞는 위젯이 없습니다.</p>
          <button type="button" className={styles.button} onClick={() => { onFilter('all'); setSearch(''); }}>모든 위젯 보기</button>
        </div>
      ) : null}

      <ul className={styles.widgetCards} aria-label="위젯과 요청 상태">
        {shown.map(widget => {
          const request = latest.get(widget.id) ?? null;
          const status = request ? displayStatus(request, now) : null;
          const open = isOpen(request, now) ? request : null;
          const pendingLock = ((open?.changes ?? {}) as WidgetChanges).locked;
          const locked = pendingLock ?? widget.locked;
          const name = widgetName(widget);
          const selected = widget.id === selectedId;
          const note = notes[widget.id];
          const themed = Boolean(widget.themeOverride.theme || widget.themeOverride.accent);
          return (
            <li key={widget.id} className={styles.widgetCard} data-selected={selected || undefined} data-status={status ?? undefined}>
              <button type="button" className={styles.widgetSelect} aria-pressed={selected} onClick={() => onSelect(widget.id)}>
                <span className={styles.widgetIcon}><WidgetIcon kind={widget.kind} /></span>
                <span className={styles.widgetText}>
                  <span className={styles.widgetRowName}>
                    {name}
                    {widget.locked ? <Lock size={14} aria-label="잠김" /> : null}
                  </span>
                  <span className={styles.widgetRowMeta}>
                    {windows ? placementText(placementOf(widget)) : `항목 ${widget.items.length}개 · 위치·크기는 홈 화면에서`}
                  </span>
                </span>
              </button>
              <div className={styles.widgetStatus}>
                {request ? <RequestStatus request={request} now={now} /> : <span className={styles.widgetRowMeta}>보낸 요청 없음</span>}
              </div>
              <p className={styles.tags}>
                <span>불투명도 {widget.opacity}%</span>
                {windows && widget.layer === 'topmost' ? <span><Layers size={12} aria-hidden="true" /> 항상 위</span> : null}
                {themed ? <span>위젯 테마 따로 씀</span> : null}
              </p>
              <div className={styles.quickActions}>
                {windows ? (
                  <button type="button" className={styles.quick} aria-label={`${name} 위치 옮기기`} onClick={() => onLocate(widget.id)}>
                    <Move size={15} aria-hidden="true" />위치
                  </button>
                ) : null}
                <button type="button" className={styles.quick} aria-label={`${name} 옵션과 테마`} onClick={() => onEdit(widget.id)}>
                  <SlidersHorizontal size={15} aria-hidden="true" />옵션·테마
                </button>
                {windows ? (
                  <button type="button" className={styles.quick} aria-label={`${name} ${locked ? '잠금 풀기' : '잠그기'}`}
                    disabled={sending === widget.id || open?.status === 'applying'} onClick={() => void toggleLock(widget, request)}>
                    {locked ? <LockOpen size={15} aria-hidden="true" /> : <Lock size={15} aria-hidden="true" />}{locked ? '잠금 풀기' : '잠그기'}
                  </button>
                ) : null}
              </div>
              {note ? <p className={`${styles.cardNote} ${note.error ? styles.error : ''}`} role={note.error ? 'alert' : 'status'}>{note.text}</p> : null}
            </li>
          );
        })}
      </ul>
    </div>
  );
}
