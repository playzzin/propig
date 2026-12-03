'use client';

import { useEffect, useMemo, useRef, useState } from 'react';
import type { User } from 'firebase/auth';
import { useRouter } from 'next/navigation';
import { useAuth } from '../contexts/AuthContext';
import { ACCOUNT_MENU_SITE_ID } from '@/constants/accountMenu';
import { useMenuContext } from '@/contexts/MenuContext';
import { MenuItem } from '@/types/menu';
import type { ManagedUserPermissionKey } from '@/types/userAccess';
import { filterMenuItemsForAccess } from '@/utils/menuAccess';
import MemoNotificationInbox, { useMemoNotificationInbox } from './propig/memos/MemoNotificationInbox';

type AccountMenuRenderItem = {
  item: MenuItem;
  depth: number;
  kind: 'divider' | 'group' | 'link';
};

const ROLE_LABELS: Record<string, string> = {
  admin: '관리자',
  user: '사용자',
  partner: '파트너',
  guest: '게스트',
};

const POSITION_LABELS: Record<string, string> = {
  ceo: '최고 관리자',
  manager: '매니저',
  staff: '스태프',
  intern: '인턴',
};

const PERMISSION_LABELS: Array<[ManagedUserPermissionKey, string]> = [
  ['userManagement', '유저 관리'],
  ['menuManagement', '메뉴 관리'],
  ['projectBoardManagement', '프로젝트 보드'],
  ['photoManagement', '사진첩'],
  ['storageManagement', 'Storage'],
];

function getMenuChildren(item: MenuItem): MenuItem[] {
  if (!item.sub) return [];
  return item.sub.filter((subItem): subItem is MenuItem => typeof subItem !== 'string');
}

function flattenAccountMenu(items: MenuItem[], depth = 0): AccountMenuRenderItem[] {
  return items.flatMap((item) => {
    if (item.type === 'divider') {
      return [{ item, depth, kind: 'divider' as const }];
    }

    const children = getMenuChildren(item);
    if (children.length > 0) {
      return [
        { item, depth, kind: 'group' as const },
        ...flattenAccountMenu(children, depth + 1),
      ];
    }

    return [{ item, depth, kind: 'link' as const }];
  });
}

type ProfileButtonProps = { onOpenSiteSelection: () => void; siteName?: string };

export function ProfileButton(props: ProfileButtonProps) {
  const { currentUser, logout } = useAuth();
  if (!currentUser) return null;

  return <SignedInProfileButton {...props} key={currentUser.uid} currentUser={currentUser} logout={logout} />;
}

function SignedInProfileButton({ onOpenSiteSelection, siteName, currentUser, logout }: ProfileButtonProps & {
  currentUser: User;
  logout: () => Promise<void>;
}) {
  const { currentSite, siteData, userRole, currentPosition, menuAccess, permissions } = useMenuContext();
  const router = useRouter();
  const buttonRef = useRef<HTMLButtonElement | null>(null);
  const notificationButtonRef = useRef<HTMLButtonElement | null>(null);
  const panelRef = useRef<HTMLElement | null>(null);
  const [isMenuOpen, setIsMenuOpen] = useState(false);
  const [showInbox, setShowInbox] = useState(false);
  const [isLoggingOut, setIsLoggingOut] = useState(false);
  const [error, setError] = useState('');
  const notifications = useMemoNotificationInbox(currentUser.uid);

  const accountMenu = useMemo(
    () =>
      filterMenuItemsForAccess(siteData[ACCOUNT_MENU_SITE_ID]?.menu ?? [], {
        siteId: ACCOUNT_MENU_SITE_ID,
        role: userRole,
        position: currentPosition,
        permissions,
        menuAccess,
      }),
    [currentPosition, menuAccess, permissions, siteData, userRole],
  );

  const accountMenuItems = useMemo(() => flattenAccountMenu(accountMenu), [accountMenu]);
  const canManageMenu = userRole === 'admin' || permissions.menuManagement;

  useEffect(() => {
    if (!isMenuOpen) return;

    const handlePointerDown = (event: PointerEvent) => {
      const target = event.target as Node;
      if (panelRef.current?.contains(target) || buttonRef.current?.contains(target)) {
        return;
      }

      setIsMenuOpen(false);
    };

    const handleKeyDown = (event: KeyboardEvent) => {
      if (event.key === 'Escape') {
        setIsMenuOpen(false);
        buttonRef.current?.focus();
      }
    };

    document.addEventListener('pointerdown', handlePointerDown);
    document.addEventListener('keydown', handleKeyDown);

    return () => {
      document.removeEventListener('pointerdown', handlePointerDown);
      document.removeEventListener('keydown', handleKeyDown);
    };
  }, [isMenuOpen]);

  const displayName = currentUser.displayName ?? '사용자';
  const displayEmail = currentUser.email ?? '이메일 없음';
  const profileLabel = currentUser.displayName || currentUser.email || '사용자 메뉴';

  const roleLabel = ROLE_LABELS[userRole] || userRole;
  const positionLabel = POSITION_LABELS[currentPosition] || currentPosition;
  const activePermissionLabels =
    userRole === 'admin'
      ? ['전체 관리']
      : PERMISSION_LABELS.filter(([key]) => permissions[key] === true).map(([, label]) => label);

  const handleOpenMenuRegistration = (targetSiteId: string) => {
    if (!canManageMenu) return;

    if (typeof window !== 'undefined') {
      window.sessionStorage.setItem('admin_menu_requested_panel', 'tools');
      window.sessionStorage.setItem('admin_menu_requested_site', targetSiteId);
      window.dispatchEvent(new Event('admin-menu-open-panel'));
    }

    setIsMenuOpen(false);
    router.push('/admin/menu');
  };

  const handleAccountMenuClick = (item: MenuItem) => {
    if (!item.path) return;

    setIsMenuOpen(false);
    if (item.external && typeof window !== 'undefined') {
      window.open(item.path, '_blank', 'noopener,noreferrer');
      return;
    }

    router.push(item.path);
  };

  const handleLogout = async () => {
    setError('');
    setIsLoggingOut(true);

    try {
      await logout();
      setIsMenuOpen(false);
    } catch (err: unknown) {
      setError(err instanceof Error ? err.message : '로그아웃에 실패했습니다.');
    } finally {
      setIsLoggingOut(false);
    }
  };

  const renderAvatar = () =>
    currentUser.photoURL ? (
      <span className="auth-avatar" aria-hidden="true">
        <img src={currentUser.photoURL} alt="" />
      </span>
    ) : (
      <span className="auth-avatar auth-avatar-fallback" aria-hidden="true">
        <span>{currentUser.displayName?.[0] || currentUser.email?.[0] || 'U'}</span>
      </span>
    );

  return (
    <div className="relative">
      <button
        ref={buttonRef}
        type="button"
        onClick={() => {
          setError('');
          setShowInbox(false);
          setIsMenuOpen((previous) => !previous);
        }}
        className={`auth-profile-btn ${isMenuOpen ? 'active' : ''}`}
        aria-label={notifications.unread ? `${profileLabel}, 읽지 않은 메모 알림 ${notifications.unread}개` : profileLabel}
        aria-haspopup="menu"
        aria-expanded={isMenuOpen}
      >
        <span className="auth-profile-avatar">
          {renderAvatar()}
          {notifications.unread > 0 && (
            <span className="auth-profile-notification-badge" aria-hidden="true">
              {notifications.unread > 9 ? '9+' : notifications.unread}
            </span>
          )}
        </span>
        <span className="auth-profile-name">{profileLabel}</span>
        <span className={`auth-profile-role is-${userRole}`}>{roleLabel}</span>
        <i className="fa-solid fa-chevron-down auth-profile-caret" aria-hidden="true" />
      </button>

      {isMenuOpen && showInbox ? (
        <div className="auth-account-overlay">
          <section ref={panelRef} className="auth-account-card" aria-label="메모 알림함">
            <MemoNotificationInbox
              inbox={notifications}
              onBack={() => {
                setShowInbox(false);
                window.requestAnimationFrame(() => (notificationButtonRef.current ?? buttonRef.current)?.focus());
              }}
              onOpenMemo={() => setIsMenuOpen(false)}
            />
          </section>
        </div>
      ) : isMenuOpen ? (
        <div className="auth-account-overlay">
          <section ref={panelRef} className="auth-account-card" role="menu" aria-label="계정 및 작업 환경">
            <div className="auth-account-head">
              <div className="auth-account-avatar">{renderAvatar()}</div>
              <div className="auth-account-copy">
                <strong>{displayName}</strong>
                <span>{displayEmail}</span>
                <div className="auth-account-role-row">
                  <span className={`auth-profile-role is-${userRole}`}>{roleLabel}</span>
                  <span className="auth-profile-position">{positionLabel}</span>
                </div>
              </div>
            </div>

            {(notifications.items.length > 0 || notifications.error) && (
              <div className="auth-account-section">
                <button
                  ref={notificationButtonRef}
                  type="button"
                  className="auth-account-action"
                  role="menuitem"
                  onClick={() => setShowInbox(true)}
                >
                  <span className="auth-account-action-icon" aria-hidden="true"><i className="fa-solid fa-bell" /></span>
                  <span className="auth-account-action-copy">
                    <strong>메모 알림</strong>
                    <span>{notifications.unread > 0 ? `읽지 않은 알림 ${notifications.unread}개` : notifications.items.length > 0 ? '알림 내역' : '알림 불러오기'}</span>
                  </span>
                  <i className="fa-solid fa-chevron-right auth-account-action-caret" aria-hidden="true" />
                </button>
              </div>
            )}

            <div className="auth-account-section">
              <div className="auth-account-section-title">권한</div>
              <div className="auth-account-permission-grid">
                {activePermissionLabels.length > 0 ? (
                  activePermissionLabels.map((label) => (
                    <span key={label} className="auth-account-permission">
                      {label}
                    </span>
                  ))
                ) : (
                  <span className="auth-account-permission is-muted">기본 사용자</span>
                )}
              </div>
            </div>

            <div className="auth-account-section">
              <button
                type="button"
                className="auth-account-action"
                role="menuitem"
                onClick={() => {
                  setIsMenuOpen(false);
                  onOpenSiteSelection();
                }}
              >
                <span className="auth-account-action-icon" aria-hidden="true"><i className="fa-solid fa-globe" /></span>
                <span className="auth-account-action-copy">
                  <strong>사이트 선택</strong>
                  <span>현재 {siteName || siteData[currentSite]?.name || currentSite}</span>
                </span>
                <i className="fa-solid fa-chevron-right auth-account-action-caret" aria-hidden="true" />
              </button>
              <button
                type="button"
                className="auth-account-action"
                role="menuitem"
                onClick={() => {
                  setIsMenuOpen(false);
                  router.push('/propig/manage/devices');
                }}
              >
                <span className="auth-account-action-icon" aria-hidden="true"><i className="fa-solid fa-laptop" /></span>
                <span className="auth-account-action-copy">
                  <strong>내 기기</strong>
                  <span>그뚠뎃·그뚠앱 연결 상태와 위젯</span>
                </span>
                <i className="fa-solid fa-chevron-right auth-account-action-caret" aria-hidden="true" />
              </button>
              <button
                type="button"
                className="auth-account-action"
                role="menuitem"
                onClick={() => {
                  setIsMenuOpen(false);
                  router.push('/propig/privacy');
                }}
              >
                <span className="auth-account-action-icon" aria-hidden="true"><i className="fa-solid fa-shield-halved" /></span>
                <span className="auth-account-action-copy">
                  <strong>개인정보처리방침</strong>
                  <span>무엇을 저장하고 언제 지우는지</span>
                </span>
                <i className="fa-solid fa-chevron-right auth-account-action-caret" aria-hidden="true" />
              </button>
              <button
                type="button"
                className="auth-account-action"
                role="menuitem"
                onClick={() => {
                  setIsMenuOpen(false);
                  router.push('/propig/account-deletion');
                }}
              >
                <span className="auth-account-action-icon" aria-hidden="true"><i className="fa-solid fa-user-xmark" /></span>
                <span className="auth-account-action-copy">
                  <strong>계정 삭제</strong>
                  <span>계정 전체 또는 그뚠 데이터만 지우기</span>
                </span>
                <i className="fa-solid fa-chevron-right auth-account-action-caret" aria-hidden="true" />
              </button>
            </div>

            <div className="auth-account-section">
              <div className="auth-account-section-title">우측 메뉴</div>
              {accountMenuItems.length > 0 ? (
                <div className="auth-account-shortcuts">
                  {accountMenuItems.map(({ item, depth, kind }) => {
                    if (kind === 'divider') {
                      return <div key={item.id} className="auth-account-shortcut-divider" role="separator" />;
                    }

                    if (kind === 'group') {
                      return (
                        <div
                          key={item.id}
                          className="auth-account-shortcut-group"
                          style={{ paddingLeft: 2 + depth * 14 }}
                        >
                          <i className={`fa-solid fa-${item.icon || 'folder'}`} aria-hidden="true" />
                          <span>{item.text}</span>
                        </div>
                      );
                    }

                    return (
                      <button
                        key={item.id}
                        type="button"
                        className="auth-account-shortcut"
                        style={{ paddingLeft: 10 + depth * 14 }}
                        onClick={() => handleAccountMenuClick(item)}
                        role="menuitem"
                        disabled={!item.path}
                      >
                        <span className="auth-account-shortcut-icon" aria-hidden="true">
                          <i className={`fa-solid fa-${item.icon || 'link'}`} />
                        </span>
                        <span className="auth-account-shortcut-copy">{item.text}</span>
                        <i className="fa-solid fa-chevron-right auth-account-action-caret" aria-hidden="true" />
                      </button>
                    );
                  })}
                </div>
              ) : (
                <p className="auth-account-empty">등록된 우측 메뉴가 없습니다.</p>
              )}
            </div>

            {canManageMenu ? (
              <div className="auth-account-section">
                <div className="auth-account-section-title">메뉴 관리</div>
                <button
                  type="button"
                  className="auth-account-action"
                  onClick={() => handleOpenMenuRegistration(currentSite)}
                  role="menuitem"
                >
                  <span className="auth-account-action-icon" aria-hidden="true">
                    <i className="fa-solid fa-square-plus" />
                  </span>
                  <span className="auth-account-action-copy">
                    <strong>메뉴 등록</strong>
                    <span>현재 작업 환경에 페이지 메뉴를 추가합니다</span>
                  </span>
                  <i className="fa-solid fa-chevron-right auth-account-action-caret" aria-hidden="true" />
                </button>
                <button
                  type="button"
                  className="auth-account-action"
                  onClick={() => handleOpenMenuRegistration(ACCOUNT_MENU_SITE_ID)}
                  role="menuitem"
                >
                  <span className="auth-account-action-icon" aria-hidden="true">
                    <i className="fa-solid fa-user-gear" />
                  </span>
                  <span className="auth-account-action-copy">
                    <strong>우측 메뉴 등록</strong>
                    <span>프로필 패널에 페이지 바로가기를 추가합니다</span>
                  </span>
                  <i className="fa-solid fa-chevron-right auth-account-action-caret" aria-hidden="true" />
                </button>
              </div>
            ) : null}

            {error ? (
              <div className="auth-alert error" style={{ marginTop: 12 }}>
                <i className="fa-solid fa-triangle-exclamation" style={{ marginTop: 2 }} />
                <div>{error}</div>
              </div>
            ) : null}

            <button
              type="button"
              className="auth-account-logout"
              onClick={handleLogout}
              disabled={isLoggingOut}
              role="menuitem"
            >
              <i className="fa-solid fa-right-from-bracket" aria-hidden="true" />
              {isLoggingOut ? '로그아웃 중...' : '로그아웃'}
            </button>
          </section>
        </div>
      ) : null}
    </div>
  );
}
