import type { MenuPlacement, SiteData } from '@/types/menu';

export const MENU_SETTINGS_VERSION = 46 as const;

export function isMenuPlacement(value: unknown): value is MenuPlacement {
  return value === 'left' || value === 'top';
}

export function getSiteMenuPlacement(siteId: string, site?: SiteData): MenuPlacement {
  if (isMenuPlacement(site?.menuPlacement)) return site.menuPlacement;

  return siteId === 'corp' ? 'top' : 'left';
}
