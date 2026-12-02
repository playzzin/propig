// 그뚠 시작하기 안내(/propig/about)의 고정 값. 화면은 WidgetGuide.tsx가 그린다.

/**
 * 공개 스토어 링크. 공개 전에 바꿀 자리다: 스토어 등록이 승인되면 실제 주소를 넣는다.
 * null이면 화면에 '공개 준비 중'을 보여 주고, 아래 테스터용 경로를 그대로 안내한다.
 * 정본 절차: docs/geuttun-release-checklist.md '공개 링크 바꾸기'.
 */
export const STORE_LINKS: { play: string | null; microsoft: string | null } = {
  play: null,
  microsoft: null,
};

/** 지금 쓰는 테스터용 설치 경로. 공개 링크가 생겨도 비공개 테스트 동안 유지한다. */
export const TESTER_LINKS = {
  /** Microsoft Store 비공개 대상(MSIX) 제품 페이지. 'ProPig Windows 비공개 테스트' 그룹만 설치할 수 있다. */
  windows: 'https://apps.microsoft.com/detail/restricted/9P80XDSKT26X',
} as const;

/** 그뚠뎃 전체 숨김 단축키. apps/habit-windows/WidgetVisibilityHotkey.cs의 Shortcut과 같아야 한다. */
export const HIDE_ALL_SHORTCUT = ['Ctrl', 'Alt', 'Shift', 'F11'] as const;

/** 시작하기 단계의 앵커 ID. 관제탑 빈 상태 카드가 첫 단계로 바로 연결한다. */
export const GUIDE_ANCHORS = {
  start: 'start',
  help: 'help',
  privacy: 'privacy',
} as const;
