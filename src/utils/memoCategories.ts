import { z } from 'zod';
import { StickyNoteColorSchema, TAG_COLOR_ORDER, type StickyNoteColor } from '../types/stickyNote';

/**
 * A memo's colour is its category. Each of the six colours carries a name the person can change (users/{uid}
 * `memoCategoryNames`, only the renamed ones are stored); an unnamed colour shows its colour name. The Windows app
 * (apps/habit-windows/NativeMemo.cs MemoCategories) and the desktop widget use the same names and defaults.
 */
export const MEMO_CATEGORY_ORDER: readonly StickyNoteColor[] = TAG_COLOR_ORDER;
export const MEMO_CATEGORY_DEFAULT_NAMES: Record<StickyNoteColor, string> = {
  sun: '노랑', lime: '연두', sky: '하늘', rose: '분홍', violet: '보라', slate: '회색',
};
export const MEMO_CATEGORY_COLORS: Record<StickyNoteColor, string> = {
  sun: '#d6aa39', lime: '#78af42', sky: '#56a6d4', rose: '#d57890', violet: '#a38bd0', slate: '#909cab',
};
export const MEMO_CATEGORY_NAME_MAX = 20;
export const MEMO_CATEGORY_NAMES_FIELD = 'memoCategoryNames';

export type MemoCategoryNames = Partial<Record<StickyNoteColor, string>>;

export function normalizeMemoCategoryName(value: string) {
  return value.replace(/[\u0000-\u001f\u007f]/g, ' ').trim().replace(/\s+/g, ' ').slice(0, MEMO_CATEGORY_NAME_MAX);
}

/** Only well-formed, actually renamed entries survive; anything else falls back to the colour name. */
export function parseMemoCategoryNames(raw: unknown): MemoCategoryNames {
  const parsed = z.record(z.string(), z.unknown()).safeParse(raw);
  if (!parsed.success) return {};
  const names: MemoCategoryNames = {};
  for (const [key, value] of Object.entries(parsed.data)) {
    const color = StickyNoteColorSchema.safeParse(key);
    if (!color.success || typeof value !== 'string') continue;
    const name = normalizeMemoCategoryName(value);
    if (name && name !== MEMO_CATEGORY_DEFAULT_NAMES[color.data]) names[color.data] = name;
  }
  return names;
}

export function withMemoCategoryName(names: MemoCategoryNames, color: StickyNoteColor, value: string): MemoCategoryNames {
  const name = normalizeMemoCategoryName(value);
  const next = { ...names };
  if (!name || name === MEMO_CATEGORY_DEFAULT_NAMES[color]) delete next[color];
  else next[color] = name;
  return next;
}

export function memoCategoryName(color: StickyNoteColor, names: MemoCategoryNames) {
  return names[color] || MEMO_CATEGORY_DEFAULT_NAMES[color];
}

export function sameMemoCategoryNames(a: MemoCategoryNames, b: MemoCategoryNames) {
  return MEMO_CATEGORY_ORDER.every(color => (a[color] ?? '') === (b[color] ?? ''));
}

export const getMemoCategoryNamesStorageKey = (uid: string | null) => `sticky_notes:category_names:v1:${uid ?? 'anonymous'}`;

/** A memo's title is its first line, as every editor and the Windows app read it. */
export function memoTitle(content: string) {
  return (content.split(/[\r\n\u0085\u2028\u2029]/, 1)[0] ?? '').replace(/[\u0000-\u001f\u007f]/g, ' ').trim();
}
