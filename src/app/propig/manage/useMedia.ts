'use client';

import { useSyncExternalStore } from 'react';

/** The phone layout of the manage screens (matches the 640px breakpoint in the CSS modules). */
export const NARROW_QUERY = '(max-width: 640px)';

/** Whether a media query matches. The server and the first render assume it does not. */
export function useMedia(query: string): boolean {
  return useSyncExternalStore(
    onChange => {
      const list = window.matchMedia(query);
      list.addEventListener('change', onChange);
      return () => list.removeEventListener('change', onChange);
    },
    () => window.matchMedia(query).matches,
    () => false,
  );
}
