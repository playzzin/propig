'use client';

import { useEffect, useRef, useState, type KeyboardEvent } from 'react';
import { Layers, Lock, LockOpen, MoreHorizontal, Move, Palette, RotateCcw, Search, SlidersHorizontal } from 'lucide-react';
import type { ChangeRequestRecord, WidgetChanges } from '@/lib/geuttunChangeRequests';
import { displayStatus, placementOf } from '@/lib/geuttunControl';
import type { DeviceDisplay, DeviceKind, DeviceWidgetRecord } from '@/lib/geuttunDevices';
import { RequestStatus, canSendAgain, isOpen, sendWidgetRequest, statusToneOf, submitErrorText } from '../../controlUi';
import { widgetLabels } from '../deviceUi';
import { placementWords } from './placementWords';
import { WidgetIcon, placementText } from './widgetUi';
import { fitMergedPlacement, placementRejectedText, type WindowsPlacement } from './windowsPlacement';
import styles from '../../Control.module.css';

export type WidgetFilter = 'all' | 'open' | 'failed' | 'locked';

const SEARCH_FROM = 6;
const WIDGET_KEYS = ['monitor', 'x', 'y', 'width', 'height', 'layer', 'locked', 'opacity', 'scale', 'items', 'themeOverride'];

export function widgetName(widget: DeviceWidgetRecord) {
  return widgetLabels[widget.kind] ?? widget.kind;
}

function matches(filter: WidgetFilter, widget: DeviceWidgetRecord, request: ChangeRequestRecord | null, now: number) {
  if (filter === 'all') return true;
  if (filter === 'locked') return widget.locked;
  if (!request) return false;
  const tone = statusToneOf(displayStatus(request, now));
  return filter === 'open' ? tone === 'pending' : tone === 'attention';
}

interface Props {
  uid: string;
  deviceId: string;
  kind: DeviceKind;
  widgets: DeviceWidgetRecord[];
  /** Screens the device reports (Windows), for positions in words and fitting a placement sent again. */
  displays: DeviceDisplay[] | null;
  latest: Map<string, ChangeRequestRecord>;
  selectedId: string | null;
  onSelect: (id: string) => void;
  /** Selects the widget and opens its options and theme (beside the list, or as a sheet on phones). */
  onEdit: (id: string) => void;
  /** Selects the widget and moves focus to it on the minimap (Windows). */
  onLocate: (id: string) => void;
  filter: WidgetFilter;
  onFilter: (filter: WidgetFilter) => void;
  now: number;
}

/** The ⋯ menu of a card: a small menu button pattern with arrow keys and Escape. */
function CardMenu({ name, items }: { name: string; items: Array<{ label: string; icon: typeof Lock; disabled?: boolean; run: () => void }> }) {
  const [open, setOpen] = useState(false);
  const wrap = useRef<HTMLDivElement>(null);
  const button = useRef<HTMLButtonElement>(null);

  useEffect(() => {
    if (!open) return;
    wrap.current?.querySelector<HTMLButtonElement>('[role="menuitem"]:not([disabled])')?.focus();
    const outside = (event: PointerEvent) => { if (!wrap.current?.contains(event.target as Node)) setOpen(false); };
    document.addEventListener('pointerdown', outside);
    return () => document.removeEventListener('pointerdown', outside);
  }, [open]);

  function onMenuKey(event: KeyboardEvent<HTMLDivElement>) {
    const entries = [...(wrap.current?.querySelectorAll<HTMLButtonElement>('[role="menuitem"]:not([disabled])') ?? [])];
    const index = entries.indexOf(document.activeElement as HTMLButtonElement);
    if (event.key === 'Escape') { event.preventDefault(); setOpen(false); button.current?.focus(); }
    else if (event.key === 'ArrowDown') { event.preventDefault(); entries[(index + 1) % entries.length]?.focus(); }
    else if (event.key === 'ArrowUp') { event.preventDefault(); entries[(index - 1 + entries.length) % entries.length]?.focus(); }
    else if (event.key === 'Tab') setOpen(false);
  }

  return (
    <div ref={wrap} className={styles.menuWrap}>
      <button ref={button} type="button" className={styles.iconButton} aria-label={`${name} 더 보기`} aria-haspopup="menu" aria-expanded={open}
        onClick={() => setOpen(value => !value)}>
        <MoreHorizontal size={18} aria-hidden="true" />
      </button>
      {open ? (
        <div className={styles.menu} role="menu" aria-label={`${name} 동작`} onKeyDown={onMenuKey}>
          {items.map(item => (
            <button key={item.label} type="button" role="menuitem" className={styles.menuItem} disabled={item.disabled}
              onClick={() => {
                // The ⋯ button holds focus while the menu closes, so a sheet the item opens returns focus to it.
                button.current?.focus();
                setOpen(false);
                item.run();
              }}>
              <item.icon size={16} aria-hidden="true" />{item.label}
            </button>
          ))}
        </div>
      ) : null}
    </div>
  );
}

/**
 * Widgets as cards: what each one is, where it is in words, the state of its newest request with the
 * reason, and 다시 보내기 when it needs attention. A card selects its widget (the list and the minimap
 * share one selection); the numbers show on the selected card; less used actions sit in the ⋯ menu.
 */
export default function WidgetCards({ uid, deviceId, kind, widgets, displays, latest, selectedId, onSelect, onEdit, onLocate, filter, onFilter, now }: Props) {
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
    { id: 'open', label: '반영 중' },
    { id: 'failed', label: '확인 필요' },
    ...(windows ? [{ id: 'locked' as const, label: '잠김' }] : []),
  ];
  const query = search.trim().toLowerCase();
  const shown = widgets.filter(widget => matches(filter, widget, latest.get(widget.id) ?? null, now) &&
    (!query || widgetName(widget).toLowerCase().includes(query) || widget.kind.includes(query)));

  const note = (id: string, text: string, error: boolean) => setNotes(previous => ({ ...previous, [id]: { text, error } }));
  const clearNote = (id: string) => setNotes(previous => { const next = { ...previous }; delete next[id]; return next; });
  // The transaction fits the merged request when it runs, possibly after newer screen reports arrived,
  // so it reads the screens of the latest render, never the ones from when the button was pressed.
  const latestDisplays = useRef(displays);
  latestDisplays.current = displays;
  // A placement sent again is fitted the way the PC applies it (windowsPlacement.ts), over the pending
  // request. With no matching screen connected the PC would reject it, so nothing is written and the
  // card says why (the pending slot stays as it was).
  const adjust = (widget: DeviceWidgetRecord) => windows
    ? (merged: Record<string, unknown>, original: Record<string, unknown>) => {
      const screens = latestDisplays.current;
      const fitted = fitMergedPlacement(merged, original as unknown as WindowsPlacement, widget.kind, screens);
      if (!fitted) throw new Error(placementRejectedText(widgetName(widget), ('monitor' in merged ? merged.monitor : original.monitor) as string | null, screens));
      return fitted;
    }
    : undefined;

  async function run(widget: DeviceWidgetRecord, edits: WidgetChanges, done: string) {
    setSending(widget.id);
    clearNote(widget.id);
    try {
      await sendWidgetRequest(uid, deviceId, widget, edits, adjust(widget));
      note(widget.id, done, false);
    } catch (error) {
      note(widget.id, submitErrorText(error), true);
    } finally {
      setSending(null);
    }
  }

  function toggleLock(widget: DeviceWidgetRecord, request: ChangeRequestRecord | null) {
    const open = isOpen(request, now) ? request : null;
    const locked = ((open?.changes ?? {}) as WidgetChanges).locked ?? widget.locked;
    void run(widget, { locked: !locked }, locked ? '잠금 해제를 요청했습니다.' : '잠금을 요청했습니다.');
  }

  function sendAgain(widget: DeviceWidgetRecord, request: ChangeRequestRecord) {
    // The same changes from the current copy (a newer version than the one that was refused).
    const changes = Object.fromEntries(Object.entries(request.changes).filter(([key]) => WIDGET_KEYS.includes(key))) as WidgetChanges;
    void run(widget, changes, '다시 보냈습니다. 기기가 받으면 ‘반영 중’에서 ‘적용됨’으로 바뀝니다.');
  }

  return (
    <div className={styles.cardsWrap}>
      {widgets.length > 1 ? (
        <div className={styles.filterBar}>
          <div className={styles.filterChips} role="group" aria-label="위젯 거르기">
            {filters.map(entry => (
              <button key={entry.id} type="button" className={styles.filterChip} aria-pressed={filter === entry.id}
                onClick={() => onFilter(entry.id)} data-tone={entry.id === 'failed' && counts.failed ? 'attention' : undefined}>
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
          const locked = ((open?.changes ?? {}) as WidgetChanges).locked ?? widget.locked;
          const name = widgetName(widget);
          const selected = widget.id === selectedId;
          const entryNote = notes[widget.id];
          const themed = Boolean(widget.themeOverride.theme || widget.themeOverride.accent);
          const where = windows ? placementWords(placementOf(widget), displays ?? []) : '홈 화면 위젯 · 위치와 크기는 홈 화면에서';
          const busy = sending === widget.id || open?.status === 'applying';
          return (
            <li key={widget.id} className={styles.widgetCard} data-selected={selected || undefined} data-tone={status ? statusToneOf(status) : undefined}>
              <button type="button" className={styles.widgetSelect} aria-pressed={selected} data-widget-card={widget.id}
                onClick={event => { event.currentTarget.focus(); onSelect(widget.id); }}>
                <span className={styles.widgetIcon}><WidgetIcon kind={widget.kind} /></span>
                <span className={styles.widgetText}>
                  <span className={styles.widgetRowName}>
                    {name}
                    {widget.locked ? <Lock size={14} aria-label="위치 잠김" /> : null}
                  </span>
                  <span className={styles.widgetRowMeta}>{where}</span>
                </span>
              </button>
              <CardMenu name={name} items={[
                ...(windows ? [{ label: locked ? '잠금 풀기' : '위치 잠금', icon: locked ? LockOpen : Lock, disabled: busy, run: () => toggleLock(widget, request) }] : []),
                ...(windows ? [{ label: '배치에서 보기', icon: Move, run: () => onLocate(widget.id) }] : []),
                { label: '옵션·테마', icon: SlidersHorizontal, run: () => onEdit(widget.id) },
              ]} />
              <div className={styles.widgetStatus}>
                {request ? <RequestStatus request={request} now={now} /> : <span className={styles.widgetRowMeta}>보낸 요청 없음</span>}
                {request && canSendAgain(request, now) ? (
                  <button type="button" className={styles.resend} disabled={busy} onClick={() => sendAgain(widget, request)}
                    aria-label={`${name} 다시 보내기`}>
                    <RotateCcw size={15} aria-hidden="true" />다시 보내기
                  </button>
                ) : null}
              </div>
              {(windows && widget.layer === 'topmost') || themed ? (
                <p className={styles.tags}>
                  {windows && widget.layer === 'topmost' ? <span><Layers size={12} aria-hidden="true" /> 항상 위</span> : null}
                  {themed ? <span><Palette size={12} aria-hidden="true" /> 위젯 테마 따로 씀</span> : null}
                </p>
              ) : null}
              {selected ? (
                <p className={styles.cardNumbers}>
                  {windows ? <span>{placementText(placementOf(widget))}</span> : null}
                  <span>불투명도 {widget.opacity}%</span>
                </p>
              ) : null}
              {entryNote ? <p className={`${styles.cardNote} ${entryNote.error ? styles.error : ''}`} role={entryNote.error ? 'alert' : 'status'}>{entryNote.text}</p> : null}
            </li>
          );
        })}
      </ul>
    </div>
  );
}
