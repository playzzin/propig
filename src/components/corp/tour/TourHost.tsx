'use client';

import { X } from 'lucide-react';
import { usePathname } from 'next/navigation';
import { Component, lazy, Suspense, useLayoutEffect, useRef, type ReactNode } from 'react';
import { createPortal } from 'react-dom';
import { useTour } from './Tour';
import { closeTour, enterRoute } from './tourState';
import styles from './Tour.module.css';

const ShortPlayer = lazy(() => import('./Stage').then(module => ({ default: module.ShortPlayer })));
const Passport = lazy(() => import('./Passport'));
const Rooftop = lazy(() => import('./Rooftop'));

class FilmError extends Component<{ children: ReactNode }> {
  state = { failed: false };
  static getDerivedStateFromError() { return { failed: true }; }
  render() {
    return this.state.failed
      ? <div id="tour-title" className={styles.loading} role="alert">필름을 불러오지 못했어요. 창을 닫고 다시 열어 주세요.</div>
      : this.props.children;
  }
}

function Viewer() {
  const { surface, active } = useTour();
  const dialog = useRef<HTMLDialogElement>(null);
  const dismiss = useRef<HTMLButtonElement>(null);

  useLayoutEffect(() => {
    const node = dialog.current!;
    const trigger = document.activeElement;
    node.showModal();
    return () => {
      node.close();
      const target = trigger instanceof HTMLElement && trigger.isConnected && trigger !== document.body
        ? trigger : document.querySelector<HTMLElement>('[data-tour-book], [data-tour-roof], main h1');
      if (target && target.getClientRects().length) {
        if (!target.matches('a,button,[tabindex]')) target.tabIndex = -1;
        target.focus({ preventScroll: true });
      }
    };
  }, []);

  useLayoutEffect(() => {
    dialog.current?.scrollTo(0, 0);
    dismiss.current?.focus({ preventScroll: true });
  }, [surface, active]);

  return (
    <dialog ref={dialog} aria-labelledby="tour-title" data-surface={surface} className={styles.dialog}
      onCancel={event => { event.preventDefault(); closeTour(); }}
      onClick={event => {
        if (event.target !== event.currentTarget) return;
        const box = event.currentTarget.getBoundingClientRect();
        if (event.clientX < box.left || event.clientY < box.top || event.clientX > box.right || event.clientY > box.bottom) closeTour();
      }}>
      <div className={styles.close}>
        <button type="button" ref={dismiss} aria-label="닫기" onClick={closeTour}><X size={21} /></button>
      </div>
      <FilmError key={surface}>
        <Suspense fallback={<div id="tour-title" className={styles.loading} role="status">필름을 꺼내고 있어요…</div>}>
          {surface === 'book' ? <Passport /> : surface === 'roof' ? <Rooftop /> : active && <ShortPlayer key={active} id={active} />}
        </Suspense>
      </FilmError>
    </dialog>
  );
}

export function TourHost() {
  const { surface } = useTour();
  const pathname = usePathname();
  useLayoutEffect(() => {
    if (pathname) enterRoute(pathname.replace(/\/$/, ''));
    return closeTour;
  }, [pathname]);
  return surface ? createPortal(<Viewer />, document.body) : null;
}
