'use client';

import { useEffect, useId, useRef, type ReactNode } from 'react';
import { X } from 'lucide-react';
import styles from '../../Control.module.css';

const FOCUSABLE = 'a[href], button:not([disabled]), input:not([disabled]), select:not([disabled]), textarea:not([disabled]), summary, [tabindex]:not([tabindex="-1"])';

/**
 * A panel that rises from the bottom of a phone screen (widget options, placement editing). It is a
 * modal dialog: focus moves into it and stays there (Tab and Shift+Tab wrap, the page behind is inert),
 * Escape and the close button or the backdrop close it, and focus returns to what opened it.
 * `returnFocus` names that control when the opener is gone or never had focus (a menu item that
 * closed with its menu); otherwise the element focused when the sheet opened gets it back.
 */
export default function Sheet({ title, open, onClose, returnFocus, children }: {
  title: string; open: boolean; onClose: () => void; returnFocus?: () => HTMLElement | null; children: ReactNode;
}) {
  const layer = useRef<HTMLDivElement>(null);
  const panel = useRef<HTMLDivElement>(null);
  const titleId = useId();
  // The latest callbacks without re-running the open effect (it moves focus) on every render.
  const close = useRef(onClose);
  const back = useRef(returnFocus);
  useEffect(() => { close.current = onClose; back.current = returnFocus; });

  useEffect(() => {
    if (!open) return;
    const active = document.activeElement as HTMLElement | null;
    const previous = active && active !== document.body ? active : null;
    // Everything outside the sheet is inert while it is open (no Tab stop, no screen-reader browsing):
    // the siblings of the sheet and of each of its ancestors up to <body>.
    const made: HTMLElement[] = [];
    for (let node: HTMLElement | null = layer.current; node && node !== document.body; node = node.parentElement) {
      for (const sibling of node.parentElement?.children ?? []) {
        if (sibling !== node && sibling instanceof HTMLElement && !sibling.inert) made.push(sibling);
      }
    }
    for (const element of made) element.inert = true;
    panel.current?.focus();

    const onKey = (event: KeyboardEvent) => {
      if (event.key === 'Escape') { event.preventDefault(); close.current(); return; }
      if (event.key !== 'Tab' || !panel.current) return;
      const stops = [...panel.current.querySelectorAll<HTMLElement>(FOCUSABLE)].filter(element => element.offsetParent !== null || element === document.activeElement);
      if (stops.length === 0) { event.preventDefault(); panel.current.focus(); return; }
      const first = stops[0];
      const last = stops[stops.length - 1];
      const current = document.activeElement;
      if (event.shiftKey && (current === first || current === panel.current || !panel.current.contains(current))) { event.preventDefault(); last.focus(); }
      else if (!event.shiftKey && (current === last || !panel.current.contains(current))) { event.preventDefault(); first.focus(); }
    };
    // Focus that still leaves (a script, a click on the backdrop edge) is brought back.
    const onFocusIn = (event: FocusEvent) => {
      if (panel.current && !panel.current.contains(event.target as Node)) panel.current.focus();
    };
    document.addEventListener('keydown', onKey);
    document.addEventListener('focusin', onFocusIn);
    return () => {
      document.removeEventListener('keydown', onKey);
      document.removeEventListener('focusin', onFocusIn);
      for (const element of made) element.inert = false;
      const target = (previous?.isConnected ? previous : null) ?? back.current?.() ?? null;
      target?.focus?.();
    };
  }, [open]);

  if (!open) return null;
  return (
    <div ref={layer} className={styles.sheetLayer}>
      <button type="button" className={styles.sheetBackdrop} aria-label={`${title} 닫기`} tabIndex={-1} onClick={onClose} />
      <div ref={panel} className={styles.sheet} role="dialog" aria-modal="true" aria-labelledby={titleId} tabIndex={-1}>
        <div className={styles.sheetHandle} aria-hidden="true" />
        <div className={styles.sheetHead}>
          <h3 id={titleId} className={styles.sheetTitle}>{title}</h3>
          <button type="button" className={styles.iconButton} aria-label="닫기" onClick={onClose}><X size={18} aria-hidden="true" /></button>
        </div>
        <div className={styles.sheetBody}>{children}</div>
      </div>
    </div>
  );
}
