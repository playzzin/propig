// What each 그뚠뎃 widget can show or hide, with the names 그뚠뎃 uses (WidgetPresentation.Parts in
// apps/habit-windows). A widget's `items` lists the visible part keys. The device rejects keys that
// are not in its list, so the web offers these as on/off switches by name and keeps typing keys for
// the advanced section. scripts/verify-geuttun-windows-placement-parity.mjs compares this table with
// the C# source. No React or Firebase imports, so the check can load it directly.

export interface WindowsPart { key: string; label: string }

export const WINDOWS_WIDGET_PARTS: Readonly<Record<string, readonly WindowsPart[]>> = {
  memo: [{ key: 'memo-body', label: '본문 미리보기' }, { key: 'memo-checklist', label: '체크리스트 진행률' }, { key: 'memo-pin', label: '목록에서 메모 고정 버튼 표시' }],
  'memo-note': [{ key: 'memo-editor-color', label: '메모 색상 선택' }, { key: 'memo-editor-status', label: '저장 상태' }],
  todo: [{ key: 'todo-date', label: '오늘 날짜' }, { key: 'todo-completed', label: '완료한 할 일' }, { key: 'todo-anytime', label: '상시 할 일' }, { key: 'todo-details', label: '할 일 목록에 시간·분류 표시' }],
  system: [
    { key: 'motherboard', label: '메인보드' }, { key: 'memory', label: '메모리' }, { key: 'memory-details', label: 'RAM 종류·용량·속도' },
    { key: 'thermal-cards', label: 'CPU·GPU 온도 카드' }, { key: 'cpu', label: 'CPU' }, { key: 'gpu', label: 'GPU' },
    { key: 'usage-history', label: '최근 30회 사용량 그래프' }, { key: 'commit', label: '커밋 메모리' },
    { key: 'operating-system', label: 'Windows 정보' }, { key: 'disks', label: '드라이브 용량' },
    { key: 'network', label: '네트워크 사용량' }, { key: 'speed-test', label: '인터넷 속도 측정' }, { key: 'sensors', label: '센서 출처와 측정 시각' },
  ],
  clock: [{ key: 'date', label: '날짜' }, { key: 'weather', label: '현재 날씨' }, { key: 'forecast', label: '7일 예보' }],
  calendar: [{ key: 'weekends', label: '주말' }, { key: 'adjacent-dates', label: '이전·다음 달 날짜' }],
  usage: [{ key: 'history', label: '7일 토큰 사용량' }, { key: 'credits', label: 'Codex 초기화권' }],
  'geuttun-xl': [{ key: 'key-labels', label: '키 이름' }, { key: 'page-name', label: '페이지 이름' }],
  'geuttun-n4': [{ key: 'key-labels', label: '키 이름' }, { key: 'page-name', label: '페이지 이름' }],
  dock: [{ key: 'web-shortcuts', label: '웹 서비스' }, { key: 'app-shortcuts', label: 'Windows 앱' }, { key: 'tool-shortcuts', label: '폴더와 도구' }],
  market: [{ key: 'indices', label: '코스피·코스닥 지수' }, { key: 'search', label: '종목 검색 바로가기' }, { key: 'chart', label: '전체 차트 바로가기' }],
  dashboard: [{ key: 'date', label: '오늘 날짜' }, { key: 'progress', label: '오늘 루틴 진행률' }],
  store: [{ key: 'summary', label: '앱 요약' }, { key: 'description', label: '앱 상세 설명' }],
  'memo-workspace': [{ key: 'metadata', label: '목록의 날짜·태그·상태' }],
  'sticky-notes': [{ key: 'counts', label: '메모 개수' }, { key: 'shortcut', label: '단축키 안내' }],
  'todo-planner': [{ key: 'summary', label: '현재 보기 요약' }, { key: 'progress', label: '완료율 막대' }],
  'habit-daily': [{ key: 'metadata', label: '기록 방식과 목표' }],
  calculator: [{ key: 'result', label: '마지막 계산 결과' }],
  bookmarks: [{ key: 'view-switch', label: '목록·카드 보기 전환' }],
  guide: [{ key: 'mobile', label: '휴대폰 위젯 안내' }, { key: 'features', label: '위젯과 연결 기능' }],
};

export function windowsParts(kind: string): readonly WindowsPart[] {
  return WINDOWS_WIDGET_PARTS[kind] ?? [];
}
