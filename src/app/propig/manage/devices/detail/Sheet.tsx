'use client';

import { useEffect, useId, useRef, type ReactNode } from 'react';
import { X } from 'lucide-react';
import styles from '../../Control.module.css';

/**
 * A panel that rises from the bottom of a phone screen (widget options, placement editing). It is a
 * modal dialog: focus moves into it, Escape and the close button or the backdrop close it, and focus
 * returns to where it was.
 */
export default function Sheet({ title, open, onClose, children }: { title: string; open: boolean; onClose: () => void; children: ReactNode }) {
  const panel = useRef<HTMLDivElement>(null);
  const titleId = useId();
  // The latest onClose without re-running the open effect (it moves focus) on every render.
  const close = useRef(onClose);
  useEffect(() => { close.current = onClose; });

  useEffect(() => {
    if (!open) return;
    const previous = document.activeElement as HTMLElement | null;
    panel.current?.focus();
    const onKey = (event: KeyboardEvent) => { if (event.key === 'Escape') close.current(); };
    document.addEventListener('keydown', onKey);
    return () => {
      document.removeEventListener('keydown', onKey);
      previous?.focus?.();
    };
  }, [open]);

  if (!open) return null;
  return (
    <div className={styles.sheetLayer}>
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
