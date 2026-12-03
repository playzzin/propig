'use client';

import { useMemo, useRef, useState, type KeyboardEvent, type PointerEvent } from 'react';
import { ArrowDown, ArrowLeft, ArrowRight, ArrowUp } from 'lucide-react';
import type { ChangeRequestRecord, WidgetChanges } from '@/lib/geuttunChangeRequests';
import {
  buildMinimapLayout,
  displayStatus,
  placementChanges,
  placementOf,
  placementRect,
  requestedPlacement,
  type WidgetPlacement,
} from '@/lib/geuttunControl';
import type { DeviceDisplay, DeviceRect, DeviceWidgetRecord } from '@/lib/geuttunDevices';
import { STATUS_WORDS, isOpen, sendWidgetRequest, statusToneOf, submitErrorText } from '../../controlUi';
import { screenNames } from './placementWords';
import { widgetLabels } from '../deviceUi';
import { keyEdit, moveEdit, resizeEdit } from './minimapEdits';
import { placementText } from './widgetUi';
import { fitMergedPlacement, fitWindowsPlacement, placementRejectedText, windowsMinimum, type WindowsPlacement } from './windowsPlacement';
import styles from '../../Control.module.css';

/**
 * An edit session: the copy `version` it started from and the axes the user changed with their
 * values (`values`). What the screen shows is the latest pending placement with these axes on top,
 * and every key press or drag starts from what is shown. An axis set back to the copy's value is
 * still an edit, so the merge can replace another tab's pending value with it.
 */
type Session = { version: number; values: WidgetChanges };
type Drag = Session & { id: string; mode: 'move' | 'resize'; pointerId: number; start: { x: number; y: number }; origin: DeviceRect; rect: DeviceRect; free: DeviceRect; startPlacement: WidgetPlacement; moved: boolean };

type Draft = Session & { id: string };

const DRAG_THRESHOLD_PX = 4;

function svgPoint(svg: SVGSVGElement, clientX: number, clientY: number) {
  const matrix = svg.getScreenCTM();
  if (!matrix) return { x: clientX, y: clientY };
  const point = new DOMPoint(clientX, clientY).matrixTransform(matrix.inverse());
  return { x: point.x, y: point.y };
}

export interface LayoutMinimapProps {
  uid: string;
  deviceId: string;
  widgets: DeviceWidgetRecord[];
  displays: DeviceDisplay[];
  latest: Map<string, ChangeRequestRecord>;
  selectedId: string | null;
  onSelect: (id: string) => void;
  now: number;
  /** Phones: draw one screen at a time, large, with a screen picker. */
  oneScreen?: boolean;
  /** Bumped by a card's 배치에서 보기: the minimap shows that widget's screen even if another was picked. */
  locateSeq?: number;
}

/**
 * Windows layout minimap. Screens are drawn from their documents at real proportions (shared
 * physical pixels); without screens the widget DIP coordinates are drawn as they are. Dragging
 * or resizing a widget, or Enter after arrow-key edits, sends a widget change request.
 */
export default function LayoutMinimap({ uid, deviceId, widgets, displays, latest, selectedId, onSelect, now, oneScreen = false, locateSeq = 0 }: LayoutMinimapProps) {
  const svgRef = useRef<SVGSVGElement>(null);
  const [drag, setDrag] = useState<Drag | null>(null);
  const [draft, setDraft] = useState<Draft | null>(null);
  const [sending, setSending] = useState<string | null>(null);
  const [message, setMessage] = useState<{ text: string; error: boolean } | null>(null);
  const [fine, setFine] = useState(false);
  // A screen picked by hand, for the selection it was picked with. Selecting a widget anywhere else (a
  // card's 배치에서 보기) changes the selection, so the minimap opens that widget's screen instead.
  const [screenChoice, setScreenChoice] = useState<{ id: string; forSelected: string | null } | null>(null);
  const [seenLocate, setSeenLocate] = useState(locateSeq);
  if (seenLocate !== locateSeq) {
    setSeenLocate(locateSeq);
    setScreenChoice(null);
  }

  const layout = useMemo(() => buildMinimapLayout(displays, widgets.map(placementOf)), [displays, widgets]);
  const knownMonitors = useMemo(() => new Set(displays.map(display => display.name)), [displays]);
  const names = useMemo(() => screenNames(displays), [displays]);
  // One screen at a time (phones): the chosen screen, else the selected widget's, else the primary one.
  const selectedWidget = widgets.find(widget => widget.id === selectedId) ?? null;
  /** The screen a rectangle is on: the one holding its centre, else the nearest (like the PC's placement). */
  const screenAt = (rect: DeviceRect) => {
    const cx = rect.x + rect.width / 2;
    const cy = rect.y + rect.height / 2;
    const distance = (bounds: DeviceRect) => Math.hypot(Math.max(bounds.x - cx, 0, cx - bounds.x - bounds.width), Math.max(bounds.y - cy, 0, cy - bounds.y - bounds.height));
    return layout.displays.reduce<(typeof layout.displays)[number] | null>((best, entry) =>
      !best || distance(entry.display.bounds) < distance(best.display.bounds) ? entry : best, null);
  };
  /**
   * Where the selected widget is worked on: its draft, else its pending request, else its copy. A widget
   * with a pending or draft position is edited there (see the rendering below), so that is its screen.
   */
  const selectedWork = (() => {
    if (!selectedWidget) return null;
    const request = latest.get(selectedWidget.id) ?? null;
    const open = isOpen(request, now) ? request : null;
    const base = open ? requestedPlacement(selectedWidget, open.changes) : placementOf(selectedWidget);
    const values = draft?.id === selectedWidget.id ? (draft.values as Partial<WidgetPlacement>) : {};
    return { ...base, ...values } as WidgetPlacement;
  })();
  const chosen = screenChoice && screenChoice.forSelected === selectedId ? screenChoice.id : null;
  const focusScreen = oneScreen && layout.mode === 'displays' && layout.displays.length > 0
    ? (layout.displays.find(entry => entry.display.id === chosen)
      ?? (selectedWork ? screenAt(placementRect(selectedWork, layout)) : null)
      ?? layout.displays.find(entry => entry.display.primary) ?? layout.displays[0])
    : null;
  const frame = focusScreen ? focusScreen.display.bounds : layout.world;
  const pad = Math.max(frame.width, frame.height) * 0.02;
  const viewBox = [frame.x - pad, frame.y - pad, frame.width + pad * 2, frame.height + pad * 2];
  const unit = Math.max(viewBox[2], viewBox[3]) / 100;

  const entries = widgets.map(widget => {
    const request = latest.get(widget.id) ?? null;
    const open = isOpen(request, now) ? request : null;
    const asked = open ? requestedPlacement(widget, open.changes) : null;
    const orphan = layout.mode === 'displays' && widget.monitor != null && !knownMonitors.has(widget.monitor);
    // A lock waiting in the pending request blocks placement edits like an applied one: sending a
    // move now would replace that request with one that locks and moves at once.
    const pendingLock = (open?.changes as WidgetChanges | undefined)?.locked === true;
    // 그뚠뎃 rejects any placement without reported screens or on a screen it no longer reports, for the
    // copy and for the pending request alike.
    const pendingOrphan = layout.mode === 'displays' && asked?.monitor != null && !knownMonitors.has(asked.monitor);
    const editable = layout.mode === 'displays' && !widget.locked && !pendingLock && !orphan && !pendingOrphan && open?.status !== 'applying';
    return { widget, request, open, asked, orphan, pendingOrphan, pendingLock, editable, name: widgetLabels[widget.kind] ?? widget.kind };
  });

  // A draft lives only while its widget is the selected one, can still be edited (no applied or
  // pending lock) and its copy is still the version the draft started from. Anything else ends it at
  // once, so the send button, Enter and send never write a request for another or a locked widget.
  const draftOwner = draft ? entries.find(entry => entry.widget.id === draft.id) ?? null : null;
  if (draft && (!draftOwner || draft.id !== selectedId || !draftOwner.editable || draftOwner.widget.version !== draft.version)) {
    const name = draftOwner?.name ?? '위젯';
    setDraft(null);
    setMessage({
      text: draftOwner && draft.id !== selectedId
        ? `다른 위젯을 골라 ${name} 초안을 지웠습니다.`
        : `${name} 위젯이 잠겼거나 기기에서 바뀌어 편집 중이던 초안을 지웠습니다.`,
      error: false,
    });
  }
  const activeDraft = draft && draftOwner && draft.id === selectedId && draftOwner.editable && draftOwner.widget.version === draft.version ? draft : null;

  // Screens the PC places on: every reported screen, for named and absolute (monitor-less) placements.
  const screens = layout.mode === 'displays' ? displays : null;
  // A request is fitted inside its transaction, possibly after newer screen reports arrived; it reads
  // the screens of the latest render, never the ones from when the user pressed Enter or let go.
  const latestScreens = useRef(screens);
  latestScreens.current = screens;
  /**
   * What the PC applies for a placement of this widget (windowsPlacement.ts mirrors
   * WindowsControlPlan.ApplyGeometry and Place), or null when the PC would reject it as invalid.
   */
  const fit = (entry: (typeof entries)[number], placement: WidgetPlacement): WidgetPlacement | null =>
    fitWindowsPlacement(placement, entry.widget.kind, screens);
  /** Why the PC would reject a placement: no such screen connected, or a size it cannot fit. */
  const rejectedText = (entry: (typeof entries)[number], monitor: string | null | undefined, current = latestScreens.current) =>
    placementRejectedText(entry.name, monitor, current);

  /** Where editing starts: the pending request's placement if there is one, otherwise the copy. */
  const effective = (entry: (typeof entries)[number]) => entry.asked ?? placementOf(entry.widget);
  /**
   * A draft as shown: the user's changed axes over the latest pending placement, fitted again as the
   * PC would apply the merge (a width another writer sends can move the x the user chose).
   */
  const shownDraft = (entry: (typeof entries)[number], session: Session): WidgetPlacement => {
    const raw = { ...effective(entry), ...(session.values as Partial<WidgetPlacement>) };
    return fit(entry, raw) ?? raw;
  };
  /** The axes that differ between two placements, with their new values. */
  const changedAxes = (before: WidgetPlacement, after: WidgetPlacement): WidgetChanges => {
    const changes = placementChanges(before, after);
    // placementChanges compares with a tolerance; keep exact new values for the axes it reports.
    return Object.fromEntries(Object.keys(changes).map(key => [key, after[key as keyof WidgetPlacement]])) as WidgetChanges;
  };

  /**
   * Sends the axes the user changed since the session started. Values that arrived meanwhile (for
   * example a height another tab sent) are not part of the edit; the transaction keeps them from the
   * real pending request and drops any field that is back at the copy's value.
   */
  async function send(entry: (typeof entries)[number], session: Session) {
    // Only the axes the user changed. Screen bounds and the pixel grid are applied inside the transaction,
    // on the merge with the latest pending request (adjust below): a value fitted here from a pending
    // request another writer replaces meanwhile would overwrite that writer's newer value.
    const edits = session.values;
    if (!entry.editable || entry.widget.version !== session.version || entry.widget.id !== selectedId) {
      setDraft(null);
      setMessage({ text: `${entry.name} 위젯이 잠겼거나 기기에서 바뀌어 이 초안은 보낼 수 없습니다. 지금 위치에서 다시 조절해 주세요.`, error: false });
      return;
    }
    if (Object.keys(edits).length === 0) {
      setMessage({ text: '바뀐 위치나 크기가 없습니다.', error: false });
      return;
    }
    setSending(entry.widget.id);
    setMessage(null);
    try {
      // baseVersion is the version the edit started from; a newer copy makes it a StaleEditError.
      // Inside the transaction the merge with the latest pending request is fitted once more.
      const adjust = (merged: Record<string, unknown>, original: Record<string, unknown>) => {
        const now = latestScreens.current;
        const fitted = fitMergedPlacement(merged, original as unknown as WindowsPlacement, entry.widget.kind, now);
        if (!fitted) throw new Error(rejectedText(entry, ('monitor' in merged ? merged.monitor : original.monitor) as string | null, now));
        return fitted;
      };
      const result = await sendWidgetRequest(uid, deviceId, { ...entry.widget, version: session.version }, edits, adjust);
      setDraft(null);
      setMessage({
        text: `${entry.name} 위치·크기 요청을 보냈습니다. 기기가 적용하면 '적용됨'으로 바뀝니다.${result.replacedRequestId ? ' 이전 대기 요청은 새 요청으로 바뀌었습니다.' : ''}`,
        error: false,
      });
    } catch (error) {
      setMessage({ text: submitErrorText(error), error: true });
    } finally {
      setSending(null);
    }
  }

  function blockedText(entry: (typeof entries)[number]) {
    if (entry.widget.locked) return `${entry.name} 위젯은 잠겨 있어 옮길 수 없습니다. 아래 옵션에서 잠금 해제를 요청할 수 있습니다.`;
    if (entry.pendingLock) return `${entry.name} 위젯은 잠금 요청이 기기에서 대기 중이라 옮길 수 없습니다. 기기가 적용하거나 잠금 요청을 바꾼 뒤 다시 조절해 주세요.`;
    if (layout.mode !== 'displays') return `이 기기가 화면 정보를 보고하지 않아 그뚠뎃이 위치·크기 요청을 받지 않습니다. 그뚠뎃을 업데이트하면 여기서 옮길 수 있습니다.`;
    if (entry.pendingOrphan) return `${entry.name} 위젯의 대기 요청이 가리키는 화면(${entry.asked?.monitor})을 기기가 더 이상 보고하지 않아 옮길 수 없습니다.`;
    if (entry.orphan) return `${entry.name} 위젯이 놓인 화면(${entry.widget.monitor})을 기기가 더 이상 보고하지 않아 여기서 옮길 수 없습니다.`;
    return `${entry.name} 위젯은 기기가 이전 요청을 적용하는 중입니다. 끝난 뒤 다시 바꿔 주세요.`;
  }

  function onPointerDown(event: PointerEvent<SVGElement>, entry: (typeof entries)[number], mode: Drag['mode']) {
    if (event.button !== 0) return;
    onSelect(entry.widget.id);
    if (!entry.editable) {
      setMessage({ text: blockedText(entry), error: false });
      return;
    }
    const svg = svgRef.current;
    if (!svg) return;
    event.preventDefault();
    event.stopPropagation();
    (event.currentTarget as Element).setPointerCapture?.(event.pointerId);
    const session: Session = activeDraft?.id === entry.widget.id ? { version: activeDraft.version, values: activeDraft.values } : { version: entry.widget.version, values: {} };
    const startPlacement = shownDraft(entry, session);
    const origin = placementRect(startPlacement, layout);
    setDrag({ ...session, id: entry.widget.id, mode, pointerId: event.pointerId, start: svgPoint(svg, event.clientX, event.clientY), origin, rect: origin, free: origin, startPlacement, moved: false });
  }

  function onPointerMove(event: PointerEvent<SVGSVGElement>) {
    if (!drag || event.pointerId !== drag.pointerId || !svgRef.current) return;
    const point = svgPoint(svgRef.current, event.clientX, event.clientY);
    const dx = point.x - drag.start.x;
    const dy = point.y - drag.start.y;
    const ctm = svgRef.current.getScreenCTM();
    const moved = drag.moved || Math.hypot(dx * (ctm?.a ?? 1), dy * (ctm?.d ?? 1)) >= DRAG_THRESHOLD_PX;
    const free = drag.mode === 'move'
      ? { ...drag.origin, x: drag.origin.x + dx, y: drag.origin.y + dy }
      : { ...drag.origin, width: Math.max(unit, drag.origin.width + dx), height: Math.max(unit, drag.origin.height + dy) };
    // The preview is where the PC will put it: inside the work area, on its pixel grid, no smaller than its minimum.
    const entry = entries.find(item => item.widget.id === drag.id);
    const edit = drag.mode === 'move' ? moveEdit(drag.startPlacement, drag.origin, free, layout) : resizeEdit(drag.startPlacement, drag.origin, free, layout);
    // The preview is the same values the request will carry, fitted as the PC applies them.
    const fitted = entry ? fit(entry, { ...effective(entry), ...(drag.values as Partial<WidgetPlacement>), ...edit }) : null;
    // A size the PC would reject keeps the last valid preview.
    const rect = fitted ? placementRect(fitted, layout) : entry ? drag.rect : free;
    setDrag({ ...drag, rect, free, moved });
  }

  function onPointerUp(event: PointerEvent<SVGSVGElement>) {
    if (!drag || event.pointerId !== drag.pointerId) return;
    const entry = entries.find(item => item.widget.id === drag.id);
    setDrag(null);
    if (!entry || !drag.moved) return;
    // Only the axes the pointer moved, before fitting (moveEdit/resizeEdit in minimapEdits.ts).
    const edit = drag.mode === 'move' ? moveEdit(drag.startPlacement, drag.origin, drag.free, layout) : resizeEdit(drag.startPlacement, drag.origin, drag.free, layout);
    if (Object.keys(edit).length === 0) return;
    const values = { ...drag.values, ...edit } as WidgetChanges;
    if (!fit(entry, { ...effective(entry), ...(values as Partial<WidgetPlacement>) })) {
      setMessage({ text: rejectedText(entry, ('monitor' in edit ? edit.monitor : drag.startPlacement.monitor) ?? null), error: false });
      return;
    }
    void send(entry, { version: drag.version, values });
  }

  function onKeyDown(event: KeyboardEvent<SVGGElement>, entry: (typeof entries)[number]) {
    if (event.key === 'Enter' || event.key === ' ') {
      event.preventDefault();
      onSelect(entry.widget.id);
      if (event.key === 'Enter' && activeDraft?.id === entry.widget.id) void send(entry, activeDraft);
      return;
    }
    if (event.key === 'Escape' && activeDraft?.id === entry.widget.id) {
      event.preventDefault();
      setDraft(null);
      setMessage({ text: '편집을 취소했습니다.', error: false });
      return;
    }
    if (nudge(entry, event.key, event.shiftKey, event.altKey ? 1 : 10)) event.preventDefault();
  }

  /** One arrow step (Shift: resize) on the draft, from the keyboard or the on-screen pad. */
  function nudge(entry: (typeof entries)[number], key: string, shift: boolean, step: number): boolean {
    const session: Session = activeDraft?.id === entry.widget.id ? activeDraft : { version: entry.widget.version, values: {} };
    // Each step starts from what is shown now, including values another tab sent meanwhile.
    const shown = shownDraft(entry, session);
    // The step sets one axis from what is shown; the draft keeps only the axes the user set.
    const edit = keyEdit(shown, key, shift, step);
    if (!edit) return false;
    const values = { ...session.values, ...edit } as WidgetChanges;
    const next = fit(entry, { ...effective(entry), ...(values as Partial<WidgetPlacement>) });
    onSelect(entry.widget.id);
    if (!entry.editable) {
      setMessage({ text: blockedText(entry), error: false });
      return true;
    }
    if (!next) {
      setMessage({ text: rejectedText(entry, shown.monitor), error: false });
      return true;
    }
    if (Object.keys(changedAxes(shown, next)).length === 0) {
      const minimum = windowsMinimum(entry.widget.kind);
      setMessage({
        text: shift
          ? `${entry.name} 위젯은 ${minimum.width} × ${minimum.height}보다 작게 만들 수 없고, 화면 작업 영역보다 크게 만들 수 없습니다.`
          : `${entry.name} 위젯이 화면 작업 영역 끝에 있어 더 옮길 수 없습니다.`,
        error: false,
      });
      return true;
    }
    setDraft({ id: entry.widget.id, version: session.version, values });
    setMessage({ text: `${entry.name} 초안: ${placementText(next)}. Enter로 요청을 보내고 Esc로 취소합니다.`, error: false });
    return true;
  }

  const selectedEntry = entries.find(entry => entry.widget.id === selectedId) ?? null;
  const draftEntry = activeDraft ? draftOwner : null;

  return (
    <div className={styles.minimapWrap}>
      {layout.mode === 'widgets' ? (
        <p className={styles.note}>이 기기가 화면 정보를 아직 올리지 않아 위젯 좌표만으로 그렸습니다. 화면 경계는 실제와 다를 수 있습니다.</p>
      ) : (
        <p className={styles.note}>화면 {layout.displays.length}대를 실제 비율로 그렸습니다.{focusScreen ? ' 화면을 골라 하나씩 크게 봅니다.' : ''}</p>
      )}
      {focusScreen && layout.displays.length > 1 ? (
        <div className={styles.screenPicker} role="group" aria-label="화면 고르기">
          {layout.displays.map(({ display }) => (
            <button key={display.id} type="button" className={styles.filterChip} aria-pressed={display.id === focusScreen.display.id}
              onClick={() => setScreenChoice({ id: display.id, forSelected: selectedId })}>
              {names.get(display.name) ?? display.name}
            </button>
          ))}
        </div>
      ) : null}
      <div className={styles.minimapFrame}>
        <svg
          ref={svgRef}
          className={styles.minimap}
          viewBox={viewBox.join(' ')}
          style={{ aspectRatio: `${viewBox[2]} / ${viewBox[3]}` }}
          role="group"
          aria-label="위젯 배치 미니맵. 위젯을 선택한 뒤 화살표로 이동, Shift+화살표로 크기 조절, Enter로 요청을 보냅니다."
          onPointerMove={onPointerMove}
          onPointerUp={onPointerUp}
          onPointerCancel={() => setDrag(null)}
        >
          {layout.displays.map(({ display, slot }) => (
            <g key={display.id} aria-hidden="true">
              <rect className={styles.screen} x={display.bounds.x} y={display.bounds.y} width={display.bounds.width} height={display.bounds.height} rx={unit * 0.6} />
              <rect className={styles.workArea} x={display.workArea.x} y={display.workArea.y} width={display.workArea.width} height={display.workArea.height} />
              {/* Bottom-left, away from widgets that usually sit at the top; narrow screens get smaller text. */}
              {(() => {
                const caption = `${names.get(display.name) ?? display.name} · ${Math.round(display.scale * 100)}% · 조합 화면 ${slot}`;
                // Sized to fit the screen's width (a portrait screen is narrow): Hangul about 1em, the rest about 0.6em.
                const ems = [...caption].reduce((sum, char) => sum + (/[가-힣]/.test(char) ? 1 : 0.6), 0);
                const fontSize = Math.min(unit * 2.2, (display.bounds.width - unit * 2.4) / ems);
                return (
                  <text className={styles.screenLabel} x={display.bounds.x + unit * 1.2} y={display.bounds.y + display.bounds.height - unit * 1.2} fontSize={fontSize}>
                    {caption}
                  </text>
                );
              })()}
            </g>
          ))}
          {entries.map(entry => {
            const isDragging = drag?.id === entry.widget.id;
            const drafted = activeDraft?.id === entry.widget.id ? shownDraft(entry, activeDraft) : null;
            const actual = placementRect(placementOf(entry.widget), layout);
            const askedFitted = entry.asked && !entry.pendingOrphan ? fit(entry, entry.asked) ?? entry.asked : null;
            const target = isDragging ? drag.rect : drafted ? placementRect(drafted, layout) : askedFitted ? placementRect(askedFitted, layout) : null;
            const selected = entry.widget.id === selectedId;
            const status = entry.request ? displayStatus(entry.request, now) : null;
            const handle = unit * 2.2;
            // One rule for a widget with a pending or draft position: that position (the dashed outline) is
            // the control. Dragging it, its corner handle and the arrow keys all move it, the focus ring and
            // the selection mark are drawn on it, and what is sent is where it ends. The copy (지금 위치) is a
            // read-only picture: pressing it selects the widget and, one screen at a time, opens the screen
            // the request goes to. Without a request the copy is the control, as before.
            const work = target ?? actual;
            const onShown = (rect: DeviceRect) => !focusScreen || screenAt(rect)?.display.id === focusScreen.display.id;
            const copyShown = onShown(actual);
            const workShown = onShown(work);
            const targetKind = isDragging || drafted ? 'draft' : status ? statusToneOf(status) : 'pending';
            const dot = status && status !== 'applied' && status !== 'replaced' ? (rect: DeviceRect) => (
              <circle className={styles.statusDot} data-tone={statusToneOf(status)} aria-hidden="true"
                cx={rect.x + rect.width} cy={rect.y} r={unit * 0.9} />
            ) : null;
            const label = (rect: DeviceRect, withLock: boolean) => (
              <text className={styles.widgetLabel} x={rect.x + unit * 0.6} y={rect.y + Math.min(unit * 2.2, rect.height * 0.45)}
                fontSize={Math.min(unit * 1.8, rect.height * 0.32, rect.width / 5)}>
                {withLock && entry.widget.locked ? '🔒 ' : ''}{entry.name}
              </text>
            );
            /** Pressing the read-only copy: select the widget and show where it is edited. */
            const pickCopy = (event: PointerEvent<SVGElement>) => {
              if (event.button !== 0) return;
              event.preventDefault();
              onSelect(entry.widget.id);
              const destination = focusScreen ? screenAt(work) : null;
              if (destination) setScreenChoice({ id: destination.display.id, forSelected: entry.widget.id });
            };
            if (!workShown) {
              // The copy is on this screen but the widget is edited on another one: a picture, not a control
              // (out of the keyboard order); pressing it opens that screen.
              return copyShown ? (
                <g key={entry.widget.id} data-copy-id={entry.widget.id} className={styles.copyOnly} aria-hidden="true" onPointerDown={pickCopy}>
                  <rect className={styles.widgetRect} x={actual.x} y={actual.y} width={actual.width} height={actual.height} rx={unit * 0.4} opacity={0.45} />
                  {label(actual, true)}
                  {dot?.(actual)}
                </g>
              ) : null;
            }
            const ring = unit * 0.7;
            return (
              <g
                key={entry.widget.id}
                data-widget-id={entry.widget.id}
                className={styles.widgetShape}
                data-selected={selected || undefined}
                data-locked={!entry.editable || undefined}
                role="button"
                tabIndex={0}
                aria-pressed={selected}
                aria-disabled={!entry.editable || undefined}
                aria-label={`${entry.name}, ${placementText(placementOf(entry.widget))}${target && askedFitted && !drafted && !isDragging ? `, 요청 위치 ${placementText(askedFitted as WidgetPlacement)}` : ''}${entry.widget.locked ? ', 잠김' : ''}${status ? `, ${STATUS_WORDS[status]}` : ''}`}
                onKeyDown={event => onKeyDown(event, entry)}
                onFocus={() => onSelect(entry.widget.id)}
              >
                {copyShown ? (
                  <rect
                    className={styles.widgetRect}
                    data-role={target ? 'copy' : undefined}
                    x={actual.x} y={actual.y} width={actual.width} height={actual.height} rx={unit * 0.4}
                    opacity={target ? 0.45 : 1}
                    onPointerDown={event => (target ? pickCopy(event) : onPointerDown(event, entry, 'move'))}
                  />
                ) : null}
                {copyShown ? label(actual, true) : label(work, true)}
                {selected ? (
                  <path className={styles.selectedMark} aria-hidden="true"
                    d={`M ${work.x} ${work.y} h ${Math.min(unit * 2.4, work.width / 3)} L ${work.x} ${work.y + Math.min(unit * 2.4, work.height / 3)} Z`} />
                ) : null}
                {target ? (
                  <rect
                    className={styles.targetRect}
                    data-kind={targetKind}
                    x={target.x} y={target.y} width={target.width} height={target.height} rx={unit * 0.4}
                    strokeWidth={unit * 0.35}
                    onPointerDown={event => onPointerDown(event, entry, 'move')}
                  />
                ) : null}
                {dot?.(copyShown ? actual : work)}
                {selected && entry.editable ? (
                  <rect
                    className={styles.handle}
                    x={work.x + work.width - handle / 2} y={work.y + work.height - handle / 2} width={handle} height={handle}
                    onPointerDown={event => onPointerDown(event, entry, 'resize')}
                    aria-hidden="true"
                  />
                ) : null}
                <rect className={styles.focusRing} rx={unit * 0.8}
                  x={work.x - ring} y={work.y - ring} width={work.width + ring * 2} height={work.height + ring * 2} />
              </g>
            );
          })}
        </svg>
      </div>
      <p className={styles.legend} aria-hidden="true">
        <span><i data-kind="copy" /> 지금 위치</span>
        <span><i data-kind="pending" /> 요청 보낸 위치</span>
        <span><i data-kind="draft" /> 편집 중</span>
        <span><b data-tone="pending" /> 반영 중</span>
        <span><b data-tone="attention" /> 확인 필요</span>
      </p>
      {draftEntry && activeDraft ? (
        <div className={styles.draftBar}>
          <span>{draftEntry.name} 초안: {placementText(shownDraft(draftEntry, activeDraft))}</span>
          <button type="button" className={`${styles.button} ${styles.primary}`} disabled={sending != null} onClick={() => void send(draftEntry, activeDraft)}>요청 보내기</button>
          <button type="button" className={styles.button} onClick={() => setDraft(null)}>취소</button>
        </div>
      ) : null}
      <p className={`${styles.message} ${message?.error ? styles.error : ''}`} role={message?.error ? 'alert' : 'status'} aria-live="polite">
        {sending ? '요청을 보내는 중…' : message?.text ?? ''}
      </p>
      {selectedEntry ? (
        <details className={styles.precise}>
          <summary>정밀 조절 <span className={styles.preciseHint}>버튼·키보드로 10씩 옮기고 숫자 확인</span></summary>
          <div className={styles.padWrap}>
          <p className={styles.selectedLine}>
            <span className={styles.selectedLabel}>선택한 위젯</span>
            <strong>{selectedEntry.name}</strong>
            <span>{placementText(activeDraft?.id === selectedEntry.widget.id ? shownDraft(selectedEntry, activeDraft) : effective(selectedEntry))}</span>
          </p>
          {selectedEntry.editable ? (
            <div className={styles.pad} role="group" aria-label={`${selectedEntry.name} 위치와 크기 조절`}>
              <div className={styles.padGroup}>
                <span className={styles.padTitle}>옮기기</span>
                <div className={styles.dpad}>
                  <button type="button" className={styles.padButton} data-dir="up" aria-label="위로" onClick={() => nudge(selectedEntry, 'ArrowUp', false, fine ? 1 : 10)}><ArrowUp size={16} aria-hidden="true" /></button>
                  <button type="button" className={styles.padButton} data-dir="left" aria-label="왼쪽으로" onClick={() => nudge(selectedEntry, 'ArrowLeft', false, fine ? 1 : 10)}><ArrowLeft size={16} aria-hidden="true" /></button>
                  <button type="button" className={styles.padButton} data-dir="right" aria-label="오른쪽으로" onClick={() => nudge(selectedEntry, 'ArrowRight', false, fine ? 1 : 10)}><ArrowRight size={16} aria-hidden="true" /></button>
                  <button type="button" className={styles.padButton} data-dir="down" aria-label="아래로" onClick={() => nudge(selectedEntry, 'ArrowDown', false, fine ? 1 : 10)}><ArrowDown size={16} aria-hidden="true" /></button>
                </div>
              </div>
              <div className={styles.padGroup}>
                <span className={styles.padTitle}>크기</span>
                <div className={styles.sizeButtons}>
                  <button type="button" className={styles.padButton} onClick={() => nudge(selectedEntry, 'ArrowLeft', true, fine ? 1 : 10)}>너비 −</button>
                  <button type="button" className={styles.padButton} onClick={() => nudge(selectedEntry, 'ArrowRight', true, fine ? 1 : 10)}>너비 +</button>
                  <button type="button" className={styles.padButton} onClick={() => nudge(selectedEntry, 'ArrowUp', true, fine ? 1 : 10)}>높이 −</button>
                  <button type="button" className={styles.padButton} onClick={() => nudge(selectedEntry, 'ArrowDown', true, fine ? 1 : 10)}>높이 +</button>
                </div>
              </div>
              <label className={styles.fineToggle}>
                <input type="checkbox" checked={fine} onChange={event => setFine(event.target.checked)} /> 1씩 세밀하게
              </label>
            </div>
          ) : null}
          <p className={styles.note}>
            숫자는 화면 배율을 적용하기 전 크기(DIP)입니다. 150% 화면에서는 실제 픽셀이 1.5배입니다. 미리보기와 보내는 값은 그뚠뎃이 적용하는 값(작업 영역 안, 화면 픽셀 단위, 위젯별 최소 크기 {windowsMinimum(selectedEntry.widget.kind).width} × {windowsMinimum(selectedEntry.widget.kind).height})으로 맞춥니다.
          </p>
          <p className={styles.keys}>
            키보드: 미니맵의 위젯을 고른 뒤 <kbd>←</kbd><kbd>→</kbd><kbd>↑</kbd><kbd>↓</kbd> 10씩 이동 · <kbd>Alt</kbd>와 함께 1씩 ·{' '}
            <kbd>Shift</kbd>와 함께 크기 · <kbd>Enter</kbd> 요청 보내기 · <kbd>Esc</kbd> 취소
          </p>
          </div>
        </details>
      ) : null}
      {selectedEntry && !selectedEntry.editable ? <p className={styles.note}>{blockedText(selectedEntry)}</p> : null}
    </div>
  );
}
