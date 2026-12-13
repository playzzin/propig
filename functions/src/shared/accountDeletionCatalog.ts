// What account deletion removes, anonymizes and keeps (docs/account-data-inventory.md).
// Shared by the server (functions/src/accountDeletion.ts) and the deletion screen
// (src/app/propig/account-deletion), so the screen shows exactly what the server does.
// Pure data: no imports, safe for the browser bundle.

/** Replaces the uid in kept records. Emails and names become null. Owner decision 2026-12-03. */
export const DELETED_USER = 'deleted-user';

/** The typed confirmation the screen asks for and the server checks. */
export const DELETION_CONFIRMATION = '삭제';

/** A new deletion needs a sign-in (re-authentication) at most this old (ID token `auth_time`). */
export const REAUTH_MAX_AGE_SECONDS = 5 * 60;

/** A request can be continued with the re-authentication that started it for this long. */
export const CONTINUE_WINDOW_SECONDS = 24 * 60 * 60;

export type DeletionScope = 'account' | 'geuttun';
export const DELETION_SCOPES: readonly DeletionScope[] = ['account', 'geuttun'];

export type DeletionStage = 'drain' | 'documents' | 'storage' | 'auth';
/** Processing order. `auth` runs only for the whole account. */
export const DELETION_STAGES: readonly DeletionStage[] = ['drain', 'documents', 'storage', 'auth'];
export const STAGE_LABELS: Record<DeletionStage, string> = {
  drain: '진행 중 작업 정리',
  documents: '기록 삭제·익명화',
  storage: '업로드한 파일 삭제',
  auth: '로그인 계정 삭제',
};
export const stagesFor = (scope: DeletionScope): DeletionStage[] =>
  DELETION_STAGES.filter(stage => scope === 'account' || stage !== 'auth');

const YEAR_DAYS = 365;
/** Kept, anonymized records and how long. Owner decision 2026-12-03. */
export const RETENTION = {
  activityLog: { days: 1 * YEAR_DAYS, label: '1년' },
  aiCostLedger: { days: 5 * YEAR_DAYS, label: '5년' },
  deletionRecord: { days: 3 * YEAR_DAYS, label: '3년' },
} as const;
export type RetentionKind = keyof typeof RETENTION;

/**
 * Subcollections of `users/{uid}` that are 그뚠 data (그뚠웹 대시보드, 그뚠뎃, 그뚠앱). Removed by both scopes.
 * `devices` and `geuttunPresets` are removed with everything below them.
 */
export const GEUTTUN_USER_COLLECTIONS = [
  'habitTracker',
  'todoListTasks',
  'todoListCategories',
  'todoWidgetSync',
  'stickyNotes',
  'memoNotifications',
  'devices',
  'geuttunPresets',
  'geuttunSettings',
  'pushTargets',
  'geuttunWidgetReceipts',
  'pcWidgetSettings',
  'pcWidgetDevices',
  'bucketListItems',
  'bucketListCategories',
  'propigStore',
  'propigCalculator',
  'marketAccount',
] as const;

/**
 * 그뚠 fields on the `users/{uid}` document itself (src/hooks/useStickyNotes.ts tag colours and memo category names, and
 * the reset generation such a write carries: docs/account-deletion-device-contract.md 4.2). Removed by both scopes;
 * firestore.rules closes only these fields of the user document during a 그뚠-only deletion.
 */
export const GEUTTUN_USER_ROOT_FIELDS = ['stickyNotesTagColors', 'memoCategoryNames', 'geuttunGen', 'geuttunGenAt'] as const;

/** Top-level 그뚠 data outside `users/{uid}`. Removed by both scopes. */
export const GEUTTUN_TOP_LEVEL = [
  'memoReminderJobs (userId)',
  'marketAccountCredentials/{uid}',
  'geuttunWidgetPushQueue/{uid}',
  'onboardingInvitations/habitDesktopAuth/accounts/{sha256(uid)}, grants (uid)',
] as const;

/** Top-level documents a whole-account deletion removes (owner field in brackets). */
export const ACCOUNT_TOP_LEVEL_DELETE = [
  { collection: 'driveItems', field: 'ownerId' },
  { collection: 'bookmarks', field: 'userId' },
  { collection: 'categories', field: 'userId' },
  { collection: 'ai_generations', field: 'userId' },
  { collection: 'video_studio_projects', field: 'userId' },
  { collection: 'video_studio_clips', field: 'userId' },
  { collection: 'video_studio_jobs', field: 'userId' },
  { collection: 'serverRateLimits', field: 'uid' },
] as const;

/** Anonymized AI cost entries rewritten from the reservations, daily budgets and budget policy of a deleted account. */
export const AI_COST_LEDGER = 'aiCostLedger';

/** Storage folders a whole-account deletion removes. */
export const ACCOUNT_STORAGE_PREFIXES = ['users/{uid}/', 'drive/{uid}/', 'ai_generations/{uid}/', 'video_studio/{uid}/'] as const;

export type CatalogItem = { title: string; detail: string };
/** retention null: kept while the shared content exists (only the author fields change). */
export type KeptItem = CatalogItem & { retention: RetentionKind | null };

/** 그뚠 데이터만 지우기: shown on the screen as-is. */
export const GEUTTUN_DELETES: CatalogItem[] = [
  { title: '습관', detail: '습관 목록과 체크 기록' },
  { title: '할 일', detail: '할 일, 분류, 그뚠뎃 동기화 기록' },
  { title: '메모', detail: '메모(스티커 메모 포함), 메모 태그 색상, 메모 알림과 예약된 알림' },
  { title: '버킷리스트', detail: '버킷리스트 항목과 분류(화면을 쓰지 않아도 남아 있는 데이터 포함)' },
  { title: '그뚠 기기와 위젯', detail: '내 기기 목록, 기기별 위젯 사본, 화면(모니터) 정보, 관제탑 변경 요청과 처리 기록' },
  { title: '그뚠 테마·조합', detail: '계정 테마 설정, 저장한 위젯 조합(프리셋)' },
  { title: '그뚠앱 푸시', detail: '위젯 새로 고침용 푸시 토큰, 위젯 쓰기 중복 방지 기록, 보내기 대기열' },
  { title: 'PC 위젯 공유', detail: 'PC 공유로 올린 상태, 날씨 지역 설정' },
  { title: '그뚠웹 대시보드', detail: '상점에서 등록한 앱, 대시보드 배치, 관심 종목 목록, 계산기 기록' },
  { title: '관심 종목 연결', detail: '계정 시세 연결 상태와 암호화해 보관한 공공데이터포털 인증키' },
  { title: '그뚠뎃 로그인 연결 기록', detail: 'Windows 앱 연결 코드와 연결 기록' },
];

/** 그뚠 데이터만 지우기: what stays. */
export const GEUTTUN_KEEPS: CatalogItem[] = [
  { title: 'ProPig 계정', detail: '로그인, 이메일, 다른 ProPig 사이트(기업·블로그·관리자·스토리보드·영상 등)의 기록은 그대로입니다.' },
  { title: '삭제 표시', detail: '그뚠 데이터를 지운 시각과 요청 번호. 다른 기기가 지우기 전의 사본을 다시 올리지 않도록 계정이 있는 동안 남깁니다.' },
];

/** 계정 전체 삭제: removed in addition to [GEUTTUN_DELETES]. */
export const ACCOUNT_DELETES: CatalogItem[] = [
  { title: '로그인 계정', detail: '이메일, 이름, 사진, 로그인 수단(Google·이메일). 모든 ProPig 사이트와 그뚠뎃·그뚠앱에서 로그인이 끝납니다.' },
  { title: '사용자 정보', detail: '프로필, 역할·권한, 사이트 접근 설정, ERP 홈 설정' },
  { title: '제작 기록', detail: '스토리보드, 영상 스튜디오 프로젝트·클립·작업, AI 이미지 생성 기록, 이모티콘 작업' },
  { title: '자료', detail: '북마크와 분류, 드라이브 항목, 유튜브 분석' },
  { title: '업로드한 파일', detail: '내 폴더의 스토리보드·생성 이미지·영상·드라이브 파일, 생성 결과 보관 파일' },
  { title: '초대와 요청 기록', detail: '나에게 온 초대, 요청 횟수 제한 기록' },
];

/** 계정 전체 삭제: kept after removing anything that points to the person. */
export const ACCOUNT_KEEPS_ANONYMIZED: KeptItem[] = [
  { title: '활동 로그', detail: '이 계정이 한 관리 작업과, 관리자가 이 계정에 한 작업(권한 변경 등)의 기록. 작업 종류·대상 종류·시각과 역할만 다시 써서 남기고 이 계정의 ID는 deleted-user로 바꿉니다. 이 계정의 이메일과 요약 문장, 세부 내용, 경로, 이 계정이 쓴 브라우저 정보는 지웁니다. 관리자가 이 계정에 한 작업의 기록에는 그 작업을 한 관리자 쪽 정보(관리자 계정과 관리자가 쓴 브라우저)가 남습니다(보안·운영 감사용).', retention: 'activityLog' },
  { title: 'AI 비용 장부', detail: '일별 AI 사용 금액, AI 작업별 예약·청구 금액과 모델·상태·날짜, 사용 한도와 그 변경 기록. 새 장부 항목으로 옮겨 적고 원래 기록(작업 번호·요청 지문·계정에서 만든 키·생성 결과와 결과 파일)은 지웁니다(회계 자료).', retention: 'aiCostLedger' },
  { title: '삭제 처리 기록', detail: '계정 ID를 되돌릴 수 없게 바꾼 값(해시)과 요청·완료 시각만 남깁니다(분쟁 대응).', retention: 'deletionRecord' },
  { title: '관리자로 만든 공용 콘텐츠', detail: '회사 프로젝트 보드, 관리 문서, 메뉴·AI 설정, 다른 사용자 권한 변경, 보낸 초대의 작성자 표시. 콘텐츠는 남고 작성자는 deleted-user, 이메일·이름은 비웁니다.', retention: null },
];

/** 계정 전체 삭제: effect on every site sharing the Firebase account. */
export const ACCOUNT_IMPACT: string[] = [
  'ProPig의 모든 사이트(기업·블로그·생활·관리자·ERP·스토리보드·영상)와 그뚠웹·그뚠뎃·그뚠앱이 같은 계정을 씁니다. 모두에서 로그인이 끝나고 되돌릴 수 없습니다.',
  '같은 이메일로 다시 가입하면 새 계정이 되며 지운 기록은 돌아오지 않습니다.',
  '삭제를 시작하면 끝날 때까지 이 계정으로 새 기록을 저장할 수 없습니다.',
  '삭제가 끝난 뒤 약 2시간 동안 늦게 들어온 기록을 한 번 더 지우며, 그때까지 계정 ID를 정리 작업에만 보관합니다. 이 정리가 실패하면 성공할 때까지 다시 시도하고 그동안 보관이 이어집니다.',
];

/** Shown for both scopes: local copies on devices are not reachable from the server. */
export const DEVICE_NOTICE: string[] = [
  '기기와 브라우저에 남은 사본은 서버에서 지울 수 없습니다. 삭제가 끝나면 지금 쓰는 이 브라우저와, 그뚠앱(Android)에서 삭제했다면 이 휴대폰의 사본을 지울지 묻습니다.',
  '다른 휴대폰의 그뚠앱은 로그인이 끝나면 위젯 캐시와 보내지 못한 작업을 지웁니다. 그 휴대폰의 기기 번호 같은 나머지는 앱 설정의 데이터 삭제로 지울 수 있습니다.',
  '그뚠뎃(Windows)이 삭제를 알아채고 묻는 기능은 준비 중입니다. 그 전까지는 그뚠뎃에서 로그아웃한 뒤 Windows 앱 설정에서 앱 데이터를 지워 주세요.',
  '‘그뚠 데이터만 지우기’ 뒤에는 이 브라우저와 그뚠앱이 지우기 전에 쌓아 둔 작업을 다시 올리지 않습니다. 다른 기기의 그뚠뎃은 지우기 전에 로그아웃해 두세요.',
];

/** Processing time shown to the user (Google Play asks for it). */
export const PROCESSING_TIME = '요청하면 바로 처리하며 보통 몇 분 안에 끝납니다. 중간에 멈추면 이 화면에서 다시 시도해 이어서 끝낼 수 있습니다.';
