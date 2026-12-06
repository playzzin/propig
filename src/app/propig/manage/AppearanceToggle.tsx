'use client';

import { useEffect, useRef, useSyncExternalStore } from 'react';
import { Moon, Sun } from 'lucide-react';

type Appearance = 'dark' | 'light';
const STORAGE_KEY = 'geuttun-manage-appearance';
const CHANGE_EVENT = 'geuttun-manage-appearance';
// The manage frame draws with 그뚠 tokens: calm (dark, like the /propig dashboard) or paper (light).
const THEMES: Record<Appearance, string> = { dark: 'calm', light: 'paper' };

function readAppearance(): Appearance {
  try {
    return window.localStorage.getItem(STORAGE_KEY) === 'light' ? 'light' : 'dark';
  } catch {
    return 'dark';
  }
}

function subscribe(onChange: () => void) {
  window.addEventListener(CHANGE_EVENT, onChange);
  window.addEventListener('storage', onChange);
  return () => {
    window.removeEventListener(CHANGE_EVENT, onChange);
    window.removeEventListener('storage', onChange);
  };
}

/**
 * Light or dark manage screen, remembered per browser. The layout renders the frame on the server
 * as calm (dark); this sets the frame's data-geuttun-theme in the browser, so the pages under it
 * stay server-rendered.
 */
export default function AppearanceToggle({ className }: { className: string }) {
  const appearance = useSyncExternalStore(subscribe, readAppearance, () => 'dark' as Appearance);
  const button = useRef<HTMLButtonElement>(null);

  useEffect(() => {
    button.current?.closest('[data-geuttun-theme]')?.setAttribute('data-geuttun-theme', THEMES[appearance]);
  }, [appearance]);

  function toggle() {
    try {
      window.localStorage.setItem(STORAGE_KEY, appearance === 'dark' ? 'light' : 'dark');
    } catch {
      return; // Storage is unavailable (private mode); keep the current look.
    }
    window.dispatchEvent(new Event(CHANGE_EVENT));
  }

  const light = appearance === 'light';
  return (
    <button ref={button} type="button" className={className} onClick={toggle} aria-pressed={light}>
      {light ? <Moon size={16} aria-hidden="true" /> : <Sun size={16} aria-hidden="true" />}
      밝은 화면
    </button>
  );
}
