// 그뚠 theme selection shared by the web control tower and the devices (stage 4).
// Order: widget override -> device override -> account default -> manifest default theme.
// Contract: docs/geuttun-3device-widget-plan.md (테마). Rules: firestore.rules (geuttunSettings).
import {
  doc,
  onSnapshot,
  serverTimestamp,
  setDoc,
  type DocumentData,
  type Firestore,
} from 'firebase/firestore';
import manifest from '../styles/geuttun/manifest.json';

export const GEUTTUN_THEME_IDS = ['neon-glass', 'calm', 'paper', 'minimal'] as const;
export type GeuttunThemeId = (typeof GEUTTUN_THEME_IDS)[number];

export const DEFAULT_GEUTTUN_THEME: GeuttunThemeId = isGeuttunThemeId(manifest.defaultTheme)
  ? manifest.defaultTheme
  : 'neon-glass';

const ACCENT_ID = /^[a-z][a-z0-9-]{0,23}$/;

/** A layer of the theme selection. A missing key or null inherits from the next layer. */
export interface GeuttunThemeChoice {
  theme?: GeuttunThemeId | null;
  accent?: string | null;
}

export type GeuttunThemeSource = 'widget' | 'device' | 'account' | 'default';

export interface ResolvedGeuttunTheme {
  theme: GeuttunThemeId;
  /** Accent preset id, or null for the theme's own accent. */
  accent: string | null;
  themeSource: GeuttunThemeSource;
  accentSource: GeuttunThemeSource;
}

export function isGeuttunThemeId(value: unknown): value is GeuttunThemeId {
  return typeof value === 'string' && (GEUTTUN_THEME_IDS as readonly string[]).includes(value);
}

/** Format check that firestore.rules applies. Whether the theme allows the accent is checked separately. */
export function isGeuttunAccentId(value: unknown): value is string {
  return typeof value === 'string' && ACCENT_ID.test(value);
}

/** Accent presets that passed the contrast check for the theme (manifest `themes[].accents`). */
export function accentsForTheme(theme: GeuttunThemeId): readonly string[] {
  return manifest.themes.find(entry => entry.id === theme)?.accents ?? [];
}

export function isAccentAllowed(theme: GeuttunThemeId, accent: string): boolean {
  return accentsForTheme(theme).includes(accent);
}

/**
 * Picks the theme from the first layer that sets one, then the accent from the first layer whose
 * accent the chosen theme allows. An accent the theme does not allow falls through to the next
 * layer, and finally to the theme's own accent (null).
 */
export function resolveGeuttunTheme(layers: {
  widget?: GeuttunThemeChoice | null;
  device?: GeuttunThemeChoice | null;
  account?: GeuttunThemeChoice | null;
}): ResolvedGeuttunTheme {
  const ordered: Array<[GeuttunThemeSource, GeuttunThemeChoice | null | undefined]> = [
    ['widget', layers.widget],
    ['device', layers.device],
    ['account', layers.account],
  ];
  let theme: GeuttunThemeId = DEFAULT_GEUTTUN_THEME;
  let themeSource: GeuttunThemeSource = 'default';
  for (const [source, layer] of ordered) {
    if (isGeuttunThemeId(layer?.theme)) {
      theme = layer.theme;
      themeSource = source;
      break;
    }
  }
  for (const [source, layer] of ordered) {
    const accent = layer?.accent;
    if (isGeuttunAccentId(accent) && isAccentAllowed(theme, accent)) {
      return { theme, accent, themeSource, accentSource: source };
    }
  }
  return { theme, accent: null, themeSource, accentSource: 'default' };
}

/**
 * Applies a requested change to a stored layer: a missing key keeps the stored value, null
 * removes it (inherit). The result has no null values, which is how devices store overrides.
 */
export function applyGeuttunThemeChange(
  current: GeuttunThemeChoice | null | undefined,
  change: GeuttunThemeChoice | null,
): GeuttunThemeChoice {
  if (change === null) return {};
  const next: GeuttunThemeChoice = {};
  for (const key of ['theme', 'accent'] as const) {
    const value = key in change ? change[key] : current?.[key];
    if (value != null) (next as Record<string, unknown>)[key] = value;
  }
  return next;
}

/** Reads a stored layer (device document, widget themeOverride, account settings). Unknown values inherit. */
export function readGeuttunThemeChoice(data: DocumentData | null | undefined): GeuttunThemeChoice {
  const choice: GeuttunThemeChoice = {};
  if (isGeuttunThemeId(data?.theme)) choice.theme = data.theme;
  if (isGeuttunAccentId(data?.accent)) choice.accent = data.accent;
  return choice;
}

// --- Account default: users/{uid}/geuttunSettings/theme ---------------------------------

export function accountThemePath(uid: string) {
  return ['users', uid, 'geuttunSettings', 'theme'] as const;
}

export interface AccountThemeInput {
  theme: GeuttunThemeId;
  accent?: string | null;
}

/** Returns a Korean message when the input would be rejected, otherwise null. */
export function validateAccountTheme(input: AccountThemeInput): string | null {
  if (!isGeuttunThemeId(input.theme)) return '알 수 없는 테마입니다.';
  if (input.accent != null && !(isGeuttunAccentId(input.accent) && isAccentAllowed(input.theme, input.accent))) {
    return '이 테마에서 쓸 수 없는 강조색입니다.';
  }
  return null;
}

export async function saveAccountTheme(db: Firestore, uid: string, input: AccountThemeInput): Promise<void> {
  const problem = validateAccountTheme(input);
  if (problem) throw new Error(problem);
  await setDoc(doc(db, ...accountThemePath(uid)), {
    theme: input.theme,
    ...(input.accent != null ? { accent: input.accent } : {}),
    updatedAt: serverTimestamp(),
  });
}

export function subscribeAccountTheme(
  db: Firestore,
  uid: string,
  next: (choice: GeuttunThemeChoice | null) => void,
  fail: (error: Error) => void,
): () => void {
  return onSnapshot(
    doc(db, ...accountThemePath(uid)),
    snapshot => next(snapshot.exists() ? readGeuttunThemeChoice(snapshot.data()) : null),
    fail,
  );
}
