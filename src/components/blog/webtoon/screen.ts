import { useEffect, useLayoutEffect, useRef, useSyncExternalStore, type FocusEvent, type KeyboardEvent, type SyntheticEvent } from 'react';

/* ───────── 주소 끝(#)으로 여닫기: 뒤로 가기와 링크 공유가 그대로 통한다 ───────── */

/** 저장하지 않은 내용이 있을 때 뒤로 가기를 붙잡는다. true 를 돌려주면 원래 주소로 되돌린다. */
let hold: { hash: string; ask: () => boolean } | null = null;

const liveHash = () => decodeURIComponent(window.location.hash.slice(1));
/** 화면이 받아들인 주소. 라우터가 뒤로 가기를 먼저 읽고 다시 그려도, 붙잡을지 정하기 전에는 바뀌지 않는다. */
let accepted: string | null = null;
const readHash = () => accepted ?? liveHash();
const onHash = (notify: () => void) => {
  accepted = liveHash();
  const listen = () => {
    const next = liveHash();
    if (hold && next !== hold.hash && hold.ask()) { window.location.hash = hold.hash; return; }
    accepted = next;
    notify();
  };
  window.addEventListener('popstate', listen);
  window.addEventListener('hashchange', listen);
  return () => {
    accepted = null;
    window.removeEventListener('popstate', listen);
    window.removeEventListener('hashchange', listen);
  };
};
export const useHash = () => useSyncExternalStore(onHash, readHash, () => '');

/** 방문 기록을 늘리지 않고 주소만 바꾼다 */
export function replaceHash(to: string) {
  accepted = to;
  window.history.replaceState(window.history.state, '', `#${to}`);
}

export function useHashHold(active: boolean, ask: () => void) {
  useEffect(() => {
    if (!active) return undefined;
    const mine = { hash: readHash(), ask: () => { ask(); return true; } };
    hold = mine;
    const warn = (event: BeforeUnloadEvent) => event.preventDefault();
    window.addEventListener('beforeunload', warn);
    return () => { if (hold === mine) hold = null; window.removeEventListener('beforeunload', warn); };
  }, [active, ask]);
}

/** 이 화면에서 연 창은 뒤로 가기로 닫고, 링크로 바로 들어온 창은 남길 주소로 바꿔 닫는다. */
let openedHere = false;
let leaving = false;
export function openHash(to: string, replace = false) {
  leaving = false;
  if (replace) { window.location.replace(`#${to}`); return; }
  openedHere = true;
  window.location.hash = to;
}
export function closeHash(fallback: string) {
  if (leaving) return;
  if (!openedHere) { window.location.replace(`#${fallback}`); return; }
  openedHere = false;
  leaving = true;
  window.addEventListener('hashchange', () => { leaving = false; }, { once: true });
  window.history.back();
}

/** 열자마자 초점을 주는 읽기 영역은 자판을 쓸 때만 테두리를 보인다. 링크로 바로 열면 브라우저가 늘 테두리를 그리기 때문이다. */
export const keyboardFocus = {
  onKeyUp: (event: KeyboardEvent<HTMLElement>) => { event.currentTarget.dataset.keys = ''; },
  onBlur: (event: FocusEvent<HTMLElement>) => { delete event.currentTarget.dataset.keys; },
};

/* ───────── 화면을 덮는 대화창 ───────── */

/** 뒤 화면을 잠그고, 닫으면 눌렀던 단추로 초점을 돌려준다. Esc 와 휴대폰 뒤로 가기는 onClose 로 온다. */
export function useFullDialog(onClose: () => void) {
  const ref = useRef<HTMLDialogElement>(null);
  useLayoutEffect(() => {
    const node = ref.current;
    if (!node) return undefined;
    if (!node.open) node.showModal();
    const overflow = document.documentElement.style.overflow;
    document.documentElement.style.overflow = 'hidden';
    return () => { document.documentElement.style.overflow = overflow; if (node.open) node.close(); };
  }, []);
  return {
    ref,
    // 파일 고르기 창의 '취소'도 cancel 로 올라오므로 대화창 자신의 것만 받는다.
    onCancel: (event: SyntheticEvent<HTMLDialogElement>) => { if (event.target === event.currentTarget) { event.preventDefault(); onClose(); } },
    onClose: (event: SyntheticEvent<HTMLDialogElement>) => {
      const node = event.currentTarget;
      if (event.target !== node || node.open) return;
      node.showModal();
      onClose();
    },
  };
}
