'use client';

import React, { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import Link from 'next/link';
import { usePathname, useRouter } from 'next/navigation';
import {
    isAvailablePropigStoreAppId,
    isPropigStoreAppOnWeb,
    PROPIG_STORE_MENU_ITEMS,
    PROPIG_STORE_PAGE_MENU_ITEM,
    type PropigStoreAppId,
} from '@/constants/propigStore';
import { isCompanyMenuRoute } from '@/constants/companyMenu';
import { DEFAULT_SITE_HOME_MENU_ITEMS, getSiteHomePath } from '@/constants/siteHome';
import { useMenuContext } from '@/contexts/MenuContext';
import { useSystem } from '@/contexts/SystemContext';
import { useBrandImageFallback } from '@/hooks/useBrandImageFallback';
import { usePlainWebHost } from '@/hooks/usePlainWebHost';
import { usePropigAppRegistry } from '@/hooks/usePropigAppRegistry';
import type { MenuItem, MenuPlacement } from '@/types/menu';
import { isDocumentMenuRoute } from '@/lib/menu-navigation';

interface SidebarProps {
    currentEnv: string;
    siteName: string;
    placement: MenuPlacement;
    isCollapsed: boolean;
    isMobileOpen?: boolean;
    isMobileViewport?: boolean;
    closeMobileSidebar?: () => void;
    setViewTitle: (title: string, desc: string) => void;
    toggleSidebar?: () => void;
}

interface PopoverState {
    top: number;
    left: number;
    trigger: HTMLButtonElement;
    siteId: string;
    itemId: string;
}

const PROPIG_ADMIN_DIVIDER_ID = 'propig-user-admin-divider';

const DEFAULT_PROPIG_ADMIN_DIVIDER: MenuItem = {
    id: PROPIG_ADMIN_DIVIDER_ID,
    text: '구분선',
    type: 'divider',
};

function isPropigHomeMenuItem(item: MenuItem): boolean {
    return item.id === DEFAULT_SITE_HOME_MENU_ITEMS.shop.id || item.path === DEFAULT_SITE_HOME_MENU_ITEMS.shop.path;
}

function isPropigStorePageMenuItem(item: MenuItem): boolean {
    return item.id === 'shop-store' || item.path === '/propig/store';
}

function getPropigManagedStoreAppId(item: Pick<MenuItem, 'id' | 'propigAppId'>): PropigStoreAppId | null {
    if (isAvailablePropigStoreAppId(item.propigAppId)) {
        return item.propigAppId;
    }

    const matchedStoreItem = PROPIG_STORE_MENU_ITEMS.find((storeItem) => storeItem.id === item.id);
    return isAvailablePropigStoreAppId(matchedStoreItem?.propigAppId)
        ? matchedStoreItem.propigAppId
        : null;
}

function filterInstalledPropigApps(
    item: MenuItem,
    isInstalled: (appId: PropigStoreAppId) => boolean,
): MenuItem | null {
    if (item.hidden) {
        return null;
    }

    const appId = getPropigManagedStoreAppId(item);
    if (appId && !isInstalled(appId)) {
        return null;
    }

    if (!item.sub || !Array.isArray(item.sub)) {
        return item;
    }

    const filteredSub = item.sub
        .map((subItem) => {
            if (typeof subItem === 'string') return subItem;
            return filterInstalledPropigApps(subItem, isInstalled);
        })
        .filter(Boolean) as MenuItem['sub'];
    const hasVisibleSubMenu = filteredSub?.some((subItem) => typeof subItem !== 'string') ?? false;

    if (!item.path && item.type === 'folder' && !hasVisibleSubMenu) {
        return null;
    }

    return { ...item, sub: filteredSub };
}

function isSameMenuTarget(left: MenuItem, right: MenuItem): boolean {
    const leftAppId = getPropigManagedStoreAppId(left);
    const rightAppId = getPropigManagedStoreAppId(right);
    if (leftAppId || rightAppId) {
        return Boolean(leftAppId && rightAppId && leftAppId === rightAppId);
    }

    const leftIsStorePage = isPropigStorePageMenuItem(left);
    const rightIsStorePage = isPropigStorePageMenuItem(right);
    if (leftIsStorePage || rightIsStorePage) {
        return leftIsStorePage && rightIsStorePage;
    }

    return (
        left.id === right.id ||
        Boolean(left.path && right.path && left.path === right.path)
    );
}

function isMenuRouteActive(item: MenuItem, pathname: string | null): boolean {
    if (item.path === pathname) return true;

    return (
        item.id === 'corp-partnership' &&
        Boolean(pathname?.startsWith('/corp/partnership/'))
    );
}

function appendIfMissing(items: MenuItem[], item: MenuItem): MenuItem[] {
    return items.some((existingItem) => isSameMenuTarget(existingItem, item))
        ? items
        : [...items, item];
}

function getMenuItemHref(item: MenuItem): string {
    return item.path || '#';
}

function collectIdlePrefetchTargets(items: MenuItem[], pathname: string | null, limit = 4): string[] {
    const targets: string[] = [];

    const visit = (menuItems: MenuItem[]) => {
        for (const item of menuItems) {
            if (targets.length >= limit) return;
            if (
                item.path &&
                !item.external &&
                item.path !== pathname &&
                item.path.startsWith('/') &&
                !isCompanyMenuRoute(item.path) &&
                !isDocumentMenuRoute(item.path) &&
                !targets.includes(item.path)
            ) {
                targets.push(item.path);
            }

            const subItems = (item.sub || []).filter((sub): sub is MenuItem => typeof sub !== 'string');
            if (subItems.length > 0) visit(subItems);
        }
    };

    visit(items);
    return targets;
}

function ensureDefaultPropigMenuItems(items: MenuItem[]): MenuItem[] {
    return [PROPIG_STORE_PAGE_MENU_ITEM, ...PROPIG_STORE_MENU_ITEMS].reduce(
        (nextItems, item) => appendIfMissing(nextItems, item),
        items,
    );
}

function collectMenuPaths(items: MenuItem[]): Set<string> {
    const paths = new Set<string>();
    const visit = (menuItems: MenuItem[]) => {
        menuItems.forEach((item) => {
            if (item.path && item.type !== 'divider') paths.add(item.path);
            const children = (item.sub || []).filter((sub): sub is MenuItem => typeof sub !== 'string');
            visit(children);
        });
    };
    visit(items);
    return paths;
}

function consolidateStandaloneCompanyItems(items: MenuItem[]): MenuItem[] {
    const companyGroupIndex = items.findIndex((item) => {
        if (item.text === '회사소개') return true;
        const children = (item.sub || []).filter((sub): sub is MenuItem => typeof sub !== 'string');
        return children.some((child) => child.path?.startsWith('/corp/company/'));
    });

    if (companyGroupIndex < 0) return items;

    const standaloneIndexes = new Set<number>();
    const standaloneCompanyItems: MenuItem[] = [];
    items.forEach((item, index) => {
        if (index === companyGroupIndex || !item.path || !isCompanyMenuRoute(item.path)) return;
        standaloneIndexes.add(index);
        standaloneCompanyItems.push(item);
    });

    if (standaloneCompanyItems.length === 0) return items;

    const companyGroup = items[companyGroupIndex];
    const existingSub = companyGroup.sub || [];
    const existingPaths = collectMenuPaths(
        existingSub.filter((sub): sub is MenuItem => typeof sub !== 'string'),
    );
    const missingStandaloneItems = standaloneCompanyItems.filter(
        (item) => !item.path || !existingPaths.has(item.path),
    );
    const nextCompanyGroup = missingStandaloneItems.length > 0
        ? { ...companyGroup, sub: [...existingSub, ...missingStandaloneItems] }
        : companyGroup;

    return items
        .map((item, index) => (index === companyGroupIndex ? nextCompanyGroup : item))
        .filter((_, index) => !standaloneIndexes.has(index));
}

function organizePropigSidebarMenu(
    items: MenuItem[],
    isInstalled: (appId: PropigStoreAppId) => boolean,
    installedAppIds: PropigStoreAppId[],
): MenuItem[] {
    let dividerItem: MenuItem = DEFAULT_PROPIG_ADMIN_DIVIDER;
    const fixedItems: MenuItem[] = [];
    const userItems: MenuItem[] = [];
    const adminItems: MenuItem[] = [];
    const appOrder = new Map(installedAppIds.map((appId, index) => [appId, index]));

    for (const item of ensureDefaultPropigMenuItems(items)) {
        if (item.hidden) {
            continue;
        }

        if (item.type === 'divider') {
            if (dividerItem.id === PROPIG_ADMIN_DIVIDER_ID) {
                dividerItem = item;
            }
            continue;
        }

        const filteredItem = filterInstalledPropigApps(item, isInstalled);
        if (!filteredItem) continue;

        const appId = getPropigManagedStoreAppId(filteredItem);
        if (isPropigHomeMenuItem(filteredItem)) {
            fixedItems.push(filteredItem);
            continue;
        }

        if (appId) {
            userItems.push(filteredItem);
            continue;
        }

        adminItems.push(filteredItem);
    }

    const hasPropigHome = fixedItems.some(isPropigHomeMenuItem);
    const getAppOrder = (item: MenuItem) => {
        const appId = getPropigManagedStoreAppId(item);
        return appId ? appOrder.get(appId) ?? Number.MAX_SAFE_INTEGER : Number.MAX_SAFE_INTEGER;
    };
    const orderedUserItems = [...userItems].sort((left, right) => {
        return getAppOrder(left) - getAppOrder(right);
    });
    const topItems = [
        ...(hasPropigHome ? [] : [DEFAULT_SITE_HOME_MENU_ITEMS.shop]),
        ...fixedItems.filter(isPropigHomeMenuItem),
        ...orderedUserItems,
    ];

    return adminItems.length > 0
        ? [...topItems, dividerItem, ...adminItems]
        : topItems;
}

export default function Sidebar({
    currentEnv,
    siteName,
    placement,
    isCollapsed,
    isMobileOpen = false,
    isMobileViewport = false,
    closeMobileSidebar,
    setViewTitle,
    toggleSidebar
}: SidebarProps) {
    const router = useRouter();
    const pathname = usePathname();
    const { currentSite, filteredMenu, siteData } = useMenuContext();
    const appRegistry = usePropigAppRegistry();
    const plainWeb = usePlainWebHost();
    // 그뚠웹(일반 브라우저)에서 내린 프로그램은 등록돼 있어도 메뉴에 보이지 않는다.
    const isInstalledApp = appRegistry.isInstalled;
    const isListedApp = useCallback(
        (appId: PropigStoreAppId) => isInstalledApp(appId) && (!plainWeb || isPropigStoreAppOnWeb(appId)),
        [isInstalledApp, plainWeb],
    );
    const [openItems, setOpenItems] = useState<string[]>([]);
    const [storedPopover, setPopover] = useState<PopoverState | null>(null);
    const popoverRef = useRef<HTMLDivElement>(null);
    const usesCollapsedBehavior = isCollapsed && !isMobileOpen;
    const isDesktopTop = placement === 'top' && !isMobileViewport;
    const usesPopover = isDesktopTop || usesCollapsedBehavior;
    const shouldFilterPropigStoreApps = currentEnv === 'shop';
    // Menu management and the shared access filter are the source of truth.
    // Never reinsert hidden/deleted pages after permission filtering.
    const menuSource = filteredMenu;
    const visibleMenu = useMemo(
        () =>
            shouldFilterPropigStoreApps
                ? organizePropigSidebarMenu(menuSource, isListedApp, appRegistry.installedAppIds)
                : menuSource,
        [appRegistry.installedAppIds, isListedApp, menuSource, shouldFilterPropigStoreApps],
    );
    const renderedMenu = useMemo(
        () => (currentEnv === 'corp' ? consolidateStandaloneCompanyItems(visibleMenu) : visibleMenu),
        [currentEnv, visibleMenu],
    );
    // Resolve the open group against the latest access-filtered menu on every update.
    const popover = useMemo(() => {
        if (!usesPopover || storedPopover?.siteId !== currentEnv) return null;
        const parent = renderedMenu.find((item) => item.id === storedPopover.itemId);
        return parent?.sub?.some((item) => typeof item !== 'string') ? { ...storedPopover, parent } : null;
    }, [currentEnv, renderedMenu, storedPopover, usesPopover]);
    const idlePrefetchTargets = useMemo(
        () => collectIdlePrefetchTargets(renderedMenu, pathname),
        [pathname, renderedMenu],
    );

    const getSubMenuItems = useCallback(
        (item: MenuItem): MenuItem[] =>
            (item.sub || []).filter((sub): sub is MenuItem => typeof sub !== 'string'),
        [],
    );

    const isMenuItemActive = useCallback((item: MenuItem): boolean => {
        const walk = (menuItem: MenuItem): boolean => {
            if (isMenuRouteActive(menuItem, pathname)) return true;
            return getSubMenuItems(menuItem).some(walk);
        };

        return walk(item);
    }, [getSubMenuItems, pathname]);

    const prefetchMenuItem = useCallback((item: MenuItem) => {
        if (
            !item.path ||
            item.external ||
            item.path === pathname ||
            !item.path.startsWith('/') ||
            isDocumentMenuRoute(item.path) ||
            isCompanyMenuRoute(item.path)
        ) return;
        router.prefetch(item.path);
    }, [pathname, router]);

    const prefetchMenuItemOnPointerDown = useCallback((item: MenuItem) => {
        if (item.path && !item.external && !isDocumentMenuRoute(item.path) && item.path !== pathname && item.path.startsWith('/')) {
            router.prefetch(item.path);
        }
    }, [pathname, router]);

    useEffect(() => {
        if (idlePrefetchTargets.length === 0) return;

        const connection = (navigator as Navigator & {
            connection?: { saveData?: boolean; effectiveType?: string };
        }).connection;
        if (connection?.saveData || connection?.effectiveType?.includes('2g')) return;

        const prefetch = () => {
            idlePrefetchTargets.forEach((target) => router.prefetch(target));
        };
        const idleWindow = window as typeof window & {
            requestIdleCallback?: (callback: () => void, options?: { timeout: number }) => number;
            cancelIdleCallback?: (handle: number) => void;
        };

        if (idleWindow.requestIdleCallback) {
            const idleId = idleWindow.requestIdleCallback(prefetch, { timeout: 1_500 });
            return () => idleWindow.cancelIdleCallback?.(idleId);
        }

        const timeoutId = window.setTimeout(prefetch, 800);
        return () => window.clearTimeout(timeoutId);
    }, [idlePrefetchTargets, router]);

    const navigateToMenuItem = useCallback((item: MenuItem) => {
        if (!item.path) return;
        if (item.path === pathname) {
            closeMobileSidebar?.();
            return;
        }

        const navigationEvent = new CustomEvent('propig:before-navigation', {
            cancelable: true,
            detail: { href: item.path },
        });
        if (!window.dispatchEvent(navigationEvent)) return;

        if (isDocumentMenuRoute(item.path)) window.location.assign(item.path);
        else router.push(item.path);
        closeMobileSidebar?.();
        setViewTitle(item.text, `현재 환경: ${currentEnv} / 메뉴: ${item.text}`);
    }, [closeMobileSidebar, currentEnv, pathname, router, setViewTitle]);

    useEffect(() => {
        let cancelled = false;
        queueMicrotask(() => {
            if (cancelled) return;
            setPopover(null);
            if (usesPopover) setOpenItems([]);
        });
        return () => { cancelled = true; };
    }, [currentEnv, pathname, usesPopover]);

    useEffect(() => {
        if (!popover) return;

        const dismiss = () => setPopover(null);
        const handleOutsidePointer = (event: PointerEvent) => {
            if (!(event.target instanceof Node)) return;
            if (popover.trigger.contains(event.target) || popoverRef.current?.contains(event.target)) return;
            dismiss();
        };
        const handleEscape = (event: KeyboardEvent) => {
            if (event.key !== 'Escape') return;
            dismiss();
            popover.trigger.focus({ preventScroll: true });
        };

        document.addEventListener('pointerdown', handleOutsidePointer);
        document.addEventListener('keydown', handleEscape);
        window.addEventListener('resize', dismiss);
        return () => {
            document.removeEventListener('pointerdown', handleOutsidePointer);
            document.removeEventListener('keydown', handleEscape);
            window.removeEventListener('resize', dismiss);
        };
    }, [popover]);

    useEffect(() => {
        if (usesPopover) return;

        const activeParent = renderedMenu.find((item) =>
            getSubMenuItems(item).length > 0 && isMenuItemActive(item),
        );

        if (!activeParent) return;

        let cancelled = false;
        queueMicrotask(() => {
            if (cancelled) return;
            setOpenItems((prev) => (prev.includes(activeParent.id) ? prev : [activeParent.id]));
        });

        return () => {
            cancelled = true;
        };
    }, [getSubMenuItems, isMenuItemActive, renderedMenu, usesPopover]);

    const toggleMenuItem = (item: MenuItem) => {
        setOpenItems((prev) => (prev.includes(item.id) ? [] : [item.id]));
    };

    const handleMenuClick = (item: MenuItem, event: React.MouseEvent<HTMLButtonElement>) => {
        const hasSub = getSubMenuItems(item).length > 0;

        if (usesPopover && hasSub) {
            const trigger = event.currentTarget;
            const rect = trigger.getBoundingClientRect();
            setPopover(popover?.parent === item ? null : {
                top: isDesktopTop ? rect.bottom + 8 : rect.top,
                left: rect.left,
                trigger,
                siteId: currentEnv,
                itemId: item.id,
            });
            return;
        }

        setPopover(null);

        if (item.path) {
            if (hasSub) {
                setOpenItems([item.id]);
            }
            navigateToMenuItem(item);
            return;
        }

        if (hasSub) {
            toggleMenuItem(item);
        }
    };

    const handleMenuToggle = (item: MenuItem, event: React.MouseEvent) => {
        event.stopPropagation();
        setPopover(null);
        toggleMenuItem(item);
    };

    const handleAnchorMenuClick = (item: MenuItem, event: React.MouseEvent<HTMLAnchorElement>) => {
        // Leave new-tab/window gestures to the browser without mutating this shell.
        if (event.metaKey || event.ctrlKey || event.shiftKey || event.altKey || event.button !== 0) return;
        if (!item.path) {
            event.preventDefault();
            return;
        }

        if (item.path === pathname) {
            event.preventDefault();
            setPopover(null);
            closeMobileSidebar?.();
            return;
        }

        if (item.external) {
            setPopover(null);
            closeMobileSidebar?.();
            return;
        }

        const navigationEvent = new CustomEvent('propig:before-navigation', {
            cancelable: true,
            detail: { href: item.path },
        });
        if (!window.dispatchEvent(navigationEvent)) {
            event.preventDefault();
            return;
        }

        if (isDocumentMenuRoute(item.path)) {
            event.preventDefault();
            window.location.assign(item.path);
            return;
        }

        setPopover(null);
        closeMobileSidebar?.();
        setViewTitle(item.text, `현재 환경: ${currentEnv} / 메뉴: ${item.text}`);
    };

    const { settings } = useSystem();
    const rawLogoUrl = settings.envLogos?.[currentEnv] || settings.logoUrl;
    const logoImage = useBrandImageFallback(rawLogoUrl);
    const homePath = getSiteHomePath(currentSite, siteData);
    const sidebarToggleLabel = isMobileViewport ? '메뉴 닫기' : isCollapsed ? '메뉴 펼치기' : '메뉴 접기';

    function renderSubMenu(items: MenuItem[], insidePopover: boolean): React.ReactNode {
        return items.map((item) => {
            if (item.type === 'divider') {
                return <li key={item.id} className="menu-divider" aria-hidden="true" />;
            }

            const children = getSubMenuItems(item);
            const isCurrentPage = isMenuRouteActive(item, pathname);
            return (
                <li key={item.id} className={`sub-nav-item ${isCurrentPage ? 'active' : ''}`}>
                    {item.path ? (
                        <Link
                            href={item.path}
                            prefetch={item.external || isDocumentMenuRoute(item.path) || isCompanyMenuRoute(item.path) ? false : null}
                            className={insidePopover ? 'popover-link' : undefined}
                            aria-current={isCurrentPage ? 'page' : undefined}
                            onMouseEnter={() => prefetchMenuItem(item)}
                            onFocus={() => prefetchMenuItem(item)}
                            onPointerDown={() => prefetchMenuItemOnPointerDown(item)}
                            onClick={(event) => handleAnchorMenuClick(item, event)}
                        >
                            {item.text}
                        </Link>
                    ) : (
                        <span className="sub-nav-heading">{item.text}</span>
                    )}
                    {children.length > 0 && <ul className="submenu-branch">{renderSubMenu(children, insidePopover)}</ul>}
                </li>
            );
        });
    }

    const popoverItems = popover ? getSubMenuItems(popover.parent) : [];
    const menuPopover = popover && (
        <div
            id="site-navigation-submenu"
            className="popover-card active"
            ref={popoverRef}
            style={{
                top: popover.top,
                left: isDesktopTop ? undefined : 'calc(var(--sb-collapsed) + 8px)',
                '--top-menu-trigger-x': `${popover.left}px`,
            } as React.CSSProperties}
        >
            {popover.parent.path && !collectMenuPaths(popoverItems).has(popover.parent.path) ? (
                <Link
                    href={popover.parent.path}
                    prefetch={popover.parent.external || isDocumentMenuRoute(popover.parent.path) || isCompanyMenuRoute(popover.parent.path) ? false : null}
                    className="popover-header popover-header-link"
                    aria-current={popover.parent.path === pathname ? 'page' : undefined}
                    onMouseEnter={() => prefetchMenuItem(popover.parent)}
                    onFocus={() => prefetchMenuItem(popover.parent)}
                    onPointerDown={() => prefetchMenuItemOnPointerDown(popover.parent)}
                    onClick={(event) => handleAnchorMenuClick(popover.parent, event)}
                >
                    <span>{popover.parent.text}</span>
                    <i className="fa-solid fa-arrow-right" aria-hidden="true" />
                </Link>
            ) : (
                <div className="popover-header">{popover.parent.text}</div>
            )}
            <ul className="popover-list">{renderSubMenu(popoverItems, true)}</ul>
        </div>
    );

    return (
        <aside
            id="sidebar"
            data-menu-placement={placement}
            className={`${isCollapsed ? 'collapsed' : ''} ${isMobileOpen ? 'mobile-open' : ''}`}
            role={isMobileViewport ? 'dialog' : undefined}
            aria-label={isMobileViewport ? '주 메뉴' : undefined}
            aria-modal={isMobileViewport && isMobileOpen ? 'true' : undefined}
            aria-hidden={isMobileViewport && !isMobileOpen ? true : undefined}
            inert={isMobileViewport && !isMobileOpen ? true : undefined}
            tabIndex={isMobileViewport ? -1 : undefined}
        >
            <div className="sidebar-brand-row">
            <button
                type="button"
                className="sidebar-collapse-toggle"
                onClick={isMobileViewport ? closeMobileSidebar : toggleSidebar}
                aria-label={sidebarToggleLabel}
                title={sidebarToggleLabel}
                aria-controls="sidebar"
                aria-expanded={isMobileViewport ? isMobileOpen : !isCollapsed}
            >
                <i className={`fa-solid fa-${isMobileViewport ? 'xmark' : isCollapsed ? 'chevron-right' : 'chevron-left'}`} aria-hidden="true" />
            </button>
            <Link
                href={homePath}
                className="sidebar-brand"
                aria-label={`${siteName} 홈`}
                title={`${siteName} 홈`}
                onClick={(event) => handleAnchorMenuClick({ id: 'site-home', text: siteName, path: homePath }, event)}
            >
                <div className="brand-icon flex-center">
                    {logoImage.canRenderImage ? (
                        <img
                            src={logoImage.displaySrc}
                            alt={`${siteName} 로고`}
                            onError={logoImage.markBroken}
                            style={{
                                width: '100%',
                                height: '100%',
                                display: 'block',
                                objectFit: 'contain'
                            }}
                        />
                    ) : (
                        <i className="fa-solid fa-layer-group"></i>
                    )}
                </div>
                {!usesCollapsedBehavior && (
                    <span className="brand-name">
                        {siteName}
                    </span>
                )}
            </Link>
            </div>

            <nav
                className="menu-container"
                aria-label="사이트 메뉴"
                onScroll={isDesktopTop && popover ? () => {
                    if (Math.abs(popover.trigger.getBoundingClientRect().left - popover.left) > 1) setPopover(null);
                } : undefined}
            >
                <ul className="nav-list">
                    {renderedMenu.map((item) => {
                        if (item.type === 'divider') {
                            return (
                                <li
                                    key={item.id}
                                    className="menu-divider"
                                    aria-hidden="true"
                                />
                            );
                        }

                        const subItems = getSubMenuItems(item);
                        const hasSub = subItems.length > 0;
                        const isOpen = openItems.includes(item.id);
                        const isPopoverOpen = popover?.parent === item;
                        const isActive = isMenuItemActive(item);
                        const iconName = item.icon || (item.type === 'folder' ? 'folder' : 'link');

                        return (
                            <li key={item.id} className={`nav-item ${isActive ? 'active' : ''} ${isOpen ? 'open' : ''}`}>
                                {hasSub ? (
                                    <div className="nav-btn nav-btn-composite">
                                        <button
                                            type="button"
                                            className="nav-action"
                                            onClick={(event) => handleMenuClick(item, event)}
                                            onMouseEnter={() => prefetchMenuItem(item)}
                                            onFocus={() => prefetchMenuItem(item)}
                                            title={usesCollapsedBehavior ? item.text : undefined}
                                            aria-expanded={usesPopover ? isPopoverOpen : undefined}
                                            aria-controls={isPopoverOpen ? 'site-navigation-submenu' : undefined}
                                        >
                                            <span className="nav-icon" aria-hidden="true">
                                                <i className={`fa-solid fa-${iconName}`}></i>
                                            </span>
                                            <span className="nav-label">{item.text}</span>
                                            {isDesktopTop && <i className="fa-solid fa-chevron-down top-menu-caret" aria-hidden="true" />}
                                        </button>

                                        {!usesPopover && (
                                            <button
                                                type="button"
                                                className="nav-toggle"
                                                onClick={(event) => handleMenuToggle(item, event)}
                                                aria-label={`${item.text} 하위 메뉴 ${isOpen ? '접기' : '펼치기'}`}
                                                aria-expanded={isOpen}
                                            >
                                                <i className="fa-solid fa-chevron-right nav-arrow" aria-hidden="true" />
                                            </button>
                                        )}
                                    </div>
                                ) : item.external ? (
                                    <a
                                        href={getMenuItemHref(item)}
                                        className="nav-btn"
                                        onClick={(event) => handleAnchorMenuClick(item, event)}
                                        title={usesCollapsedBehavior ? item.text : undefined}
                                    >
                                        <span className="nav-icon" aria-hidden="true">
                                            <i className={`fa-solid fa-${iconName}`}></i>
                                        </span>
                                        <span className="nav-label">{item.text}</span>
                                    </a>
                                ) : (
                                    <Link
                                        href={getMenuItemHref(item)}
                                        className="nav-btn"
                                        prefetch={isDocumentMenuRoute(item.path) ? false : null}
                                        aria-current={isActive ? 'page' : undefined}
                                        onClick={(event) => handleAnchorMenuClick(item, event)}
                                        onMouseEnter={() => prefetchMenuItem(item)}
                                        onFocus={() => prefetchMenuItem(item)}
                                        onPointerDown={() => prefetchMenuItemOnPointerDown(item)}
                                        title={usesCollapsedBehavior ? item.text : undefined}
                                    >
                                        <span className="nav-icon" aria-hidden="true">
                                            <i className={`fa-solid fa-${iconName}`}></i>
                                        </span>
                                        <span className="nav-label">{item.text}</span>
                                    </Link>
                                )}

                                {isDesktopTop && isPopoverOpen && menuPopover}
                                {hasSub && !usesPopover && isOpen && (
                                    <ul className="sub-nav">
                                        {renderSubMenu(subItems, false)}
                                    </ul>
                                )}
                            </li>
                        );
                    })}
                </ul>
            </nav>
            {!isDesktopTop && menuPopover}
        </aside>
    );
}
