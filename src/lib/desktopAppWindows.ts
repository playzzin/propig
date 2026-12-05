import { PROPIG_AVAILABLE_STORE_APPS } from '@/constants/propigStore';

/**
 * Screens that 그뚠뎃 opens in their own app window instead of inside its main window: the store programs marked
 * `desktopOpen: 'window'` plus the other tools that have a window of their own.
 *
 * Each path must equal a `MenuPath` in `WidgetEntry.All` (or a habit view path in `WidgetEntry.HabitViews`) in
 * apps/habit-windows/WidgetManager.cs, which is how 그뚠뎃 finds the window. Only windows that already exist are listed,
 * so window IDs and titles do not change (MiraBox workspace restore finds 그뚠뎃 windows by title).
 */
const OTHER_WINDOW_PATHS = [
  '/sticky-notes',
  '/bookmarks',
  '/habit-tracker/stats',
  '/habit-tracker/manage',
  '/habit-tracker/manual',
] as const;

export const DESKTOP_APP_WINDOW_PATHS: ReadonlySet<string> = new Set([
  ...PROPIG_AVAILABLE_STORE_APPS.flatMap((app) => (app.desktopOpen === 'window' && app.path ? [app.path] : [])),
  ...OTHER_WINDOW_PATHS,
]);

/**
 * The app window path for a link or menu address in the 그뚠뎃 main window, or null when it stays in the main window.
 * Addresses with a query or fragment stay in the main window: the window opens its screen without them.
 */
export function desktopAppWindowPath(href: string, base: string): `/${string}` | null {
  let url: URL;
  let origin: string;
  try {
    url = new URL(href, base);
    origin = new URL(base).origin;
  } catch {
    return null;
  }
  if (url.origin !== origin || url.search || url.hash) return null;
  const path = url.pathname.replace(/\/+$/, '');
  return DESKTOP_APP_WINDOW_PATHS.has(path) ? (path as `/${string}`) : null;
}
