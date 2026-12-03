# 그뚠 3기기 위젯 계획

그뚠웹(Next.js `/propig`), 그뚠앱(Android, Capacitor `android/app`), 그뚠뎃(Windows WPF `apps/habit-windows`)의 위젯을 한 계정에서 관리하기 위한 계획과 데이터 구조다. 원칙은 **보기는 어디서나, 실행은 그 기기에서**다.

## 승인된 5단계

| 단계 | 내용 |
| --- | --- |
| 1. 기반 | 디자인 토큰, 계정의 기기·위젯 설정 구조, 그뚠웹 ‘내 기기’ |
| 2. 그뚠뎃 레인미터급 | 클릭 통과, 전체 숨김 단축키, 전체 화면 앱 감지, 상주 위젯 네이티브화, 테마 4종 적용, 사용자 조합 |
| 3. 그뚠앱 홈 위젯 | Jetpack Glance로 재작성, 위젯 6종 × 크기별 화면 |
| 4. 그뚠웹 관제탑 | 미니맵 배치 편집, 테마·조합 배포, 진단, 백업 |
| 5. 출시 | 스토어·Hosting 배포 |

2단계와 3단계는 1단계가 끝난 뒤 동시에 진행한다.

## 승인된 결정

- 기본 위젯은 일반 사용자 기준으로 둔다. MiraBox·AI 사용량은 장치나 도구가 감지될 때만 보이는 **확장 위젯**이다.
- 배치의 원본은 기기다. 웹은 변경을 **요청**만 보내고, 기기가 적용한 뒤 웹에 ‘적용됨’으로 표시한다. 요청 계약은 아래 4단계 절이다.
- Android 위젯은 Jetpack Glance로 다시 만든다(3단계).
- iPhone은 이번 범위 밖이다. 기존 iOS 동작은 깨지 않는다.
- 테마 커스터마이즈는 강조색과 글꼴까지만 허용한다. 글꼴은 기기마다 설치된 글꼴이 달라서 기기 로컬 설정이며, 동기화하지 않고 4단계 계약(기기 문서·위젯 사본·변경 요청)에도 넣지 않는다.

## 데이터 구조 (1단계)

Firestore `pppp` 데이터베이스의 기존 사용자 경로 아래에 둔다. 규칙은 `firestore.rules`의 `match /devices/{deviceId}`이며, 허용 목록에 없는 필드는 모두 거부한다.

권한:

- 쓰기(생성·수정)는 계정 소유자만 한다. 기기는 자기 보고와 위젯 사본을, 웹은 표시 이름과 목록에서 빼기를 쓴다.
- 운영 관리자(`isAdmin`)는 지원과 계정 정리를 위해 `devices`·`widgets`·`changeRequests`·`changeSlots`와 `geuttunSettings`·`geuttunPresets`(위젯 포함)를 읽고 지울 수만 있다. 생성·수정은 거부된다. 기존 사용자 하위 데이터 규칙의 관리자 경계와 같다.
- 다른 계정은 읽기·쓰기·삭제가 모두 거부된다.
- 토큰·파일 경로·URL·장치 일련번호·메모 본문은 애초에 저장하지 않는다.

### `users/{uid}/devices/{deviceId}`

| 필드 | 형식 | 쓰는 쪽 |
| --- | --- | --- |
| `schemaVersion` | `1` | 기기 |
| `kind` | `windows` \| `android` (변경 불가) | 기기 |
| `reportedName` | 64자 이하 문자열 | 기기 |
| `displayName` | 40자 이하 문자열, 선택 | 웹만 |
| `appVersion` | `^[0-9A-Za-z][0-9A-Za-z.+-]{0,31}$` | 기기 |
| `osVersion` | 64자 이하 문자열 | 기기 |
| `lastSeenAt` | 서버 시각(`request.time`) | 기기 |
| `capabilities` | 소문자 토큰 목록, 16개 이하 | 기기 |
| `widgetCount` | 0~64 정수, 선택 | 기기 |
| `createdAt` | 처음 등록할 때의 서버 시각 (변경 불가) | 기기 |
| `settingsVersion`, `theme`, `accent`, `presetId`, `presetGeneration`, `presetVersion`, `displayCount`, `widgetSyncAt` | 4단계. 아래 ‘기기 설정과 화면’ | 기기 |

`deviceId`는 32자리 소문자 16진수다. 문자열 필드는 URL(`scheme://`), 드라이브 경로(`C:\`, `C:/`), UNC 경로(`\\`)를 담을 수 없다. 웹에서 ‘연결됨’은 `lastSeenAt`이 2분 이내인 경우다.

### `users/{uid}/devices/{deviceId}/widgets/{widgetId}`

| 필드 | 형식 |
| --- | --- |
| `schemaVersion` | `1`(1단계 그뚠뎃, `themeOverride`는 비어 있음) 또는 `2`(테마를 아는 기기). 아래 ‘구버전과의 경계’ |
| `kind` | 위젯 종류 ID (`clock`, `system`, `memo` 등) |
| `monitor` | 화면 문서의 `name`(`DISPLAY2`) 또는 `null`(절대 좌표) |
| `x`, `y`, `width`, `height` | DIP. 모니터가 있으면 해당 모니터 작업 영역 기준 |
| `layer` | `desktop`(바탕화면) \| `topmost`(항상 위) |
| `locked` | 위치 잠금 |
| `opacity` | 10~100 |
| `scale` | 25~400 (%) |
| `items` | 표시 중인 항목 키 목록 |
| `themeOverride` | `{ theme?, accent? }`. 비어 있으면 상속. 값은 `schemaVersion: 2`에서만(4단계) |
| `version` | 1부터 시작해 내용이 바뀔 때마다 1씩 증가 |
| `updatedAt` | 서버 시각 |

### `users/{uid}/devices/{deviceId}/changeRequests/{id}` (4단계, schemaVersion 2)

웹은 요청만 만들고, 기기가 적용한 뒤 결과를 쓴다. 규칙은 `schemaVersion: 2`만 새로 만들게 한다. 1단계에서 정의만 했던 v1 문서가 남아 있으면 읽기와 삭제만 된다(상태 변경 불가). 공용 코드는 `src/lib/geuttunChangeRequests.ts`다.

| 필드 | 형식 | 쓰는 쪽 |
| --- | --- | --- |
| `schemaVersion` | `2` | 웹 |
| `target` | `widget` \| `device` | 웹 |
| `widgetId` | widget일 때만, 위젯 문서 ID | 웹 |
| `baseVersion` | 요청할 때 본 버전. widget은 위젯 `version`, device는 기기 `settingsVersion`(없으면 0) | 웹 |
| `changes` | 아래 대상별 부분 집합. 비어 있으면 안 된다 | 웹 |
| `status` | `pending` → (`applying`) → `applied` \| `rejected` \| `expired` \| `replaced` | 웹·기기 |
| `requestedAt` | 서버 시각(만료 기준) | 웹 |
| `startedAt` | `applying`이 된 서버 시각 | 기기 |
| `resolvedAt` | 끝난 서버 시각 | 웹(`replaced`)·기기 |
| `reason` | `conflict` \| `locked` \| `unsupported` \| `invalid`(rejected), `expired`(expired) | 기기 |
| `reasonDetail` | 선택, 200자 이하. URL·경로 불가 | 기기 |
| `appliedVersion` | 적용 뒤 대상의 버전 | 기기 |
| `replacedBy` | `replaced`일 때 새 요청 ID | 웹 |

`changes`:

- **widget**: `monitor`, `x`, `y`, `width`, `height`, `layer`, `locked`, `opacity`, `scale`, `items`, `themeOverride`. 값 범위는 위젯 사본과 같다. `themeOverride`는 `{ theme?, accent? }`이고 `null`이면 덮어쓰기를 없애며, 안쪽 키가 `null`이면 그 키만 상속으로 돌아간다. Android는 런처가 위치·크기를 정하므로 `items`, `themeOverride`, `opacity`만 받고, 나머지가 들어 있으면 `unsupported`로 거절한다. Android의 `items` 어휘와 불투명도 범위는 아래 ‘그뚠앱(Android, 4단계-C)’이다.
- **device**: `theme`, `accent`, `presetId` + `presetGeneration` + `presetVersion`. 생략은 그대로, `null`은 상속(조합은 셋 다 `null`이면 해제). 조합 세 필드는 함께 온다. 조합은 Windows 기기에만 요청할 수 있고, 규칙이 요청 시점에 `geuttunPresets/{presetId}`의 `generation`과 `version`이 요청과 같은지 확인한다.

**상태 전이** (규칙이 강제):

| 전이 | 누가 | 조건 |
| --- | --- | --- |
| 생성 → `pending` | 웹 | 같은 commit에서 대상 슬롯이 이 요청을 가리키고, 이전 요청은 이미 끝났거나 이 commit에서 `replaced`가 된다. 기기 문서가 있어야 한다 |
| `pending` → `applying` | 기기 | `startedAt` 서버 시각, `requestedAt`부터 7일이 지나기 전 |
| `pending` → `replaced` | 웹 | 같은 commit에서 슬롯이 `replacedBy`로 옮겨 간다 |
| `pending`·`applying` → `rejected` | 기기 | reason 코드. 로컬 배치는 바꾸지 않는다 |
| `pending` → `expired` | 기기(웹도 가능) | `requestedAt`부터 7일이 지났다. `reason: expired`. 시작된(`applying`) 요청은 만료되지 않는다 |
| `applying` → `applied` | 기기 | 적용한 사본과 같은 commit. commit 전 대상 버전이 `baseVersion`이고, commit 뒤 `baseVersion + 1 == appliedVersion`이다. widget은 위젯 문서(`version`, `updatedAt` 서버 시각), device는 기기 문서(`settingsVersion`, `lastSeenAt` 서버 시각)를 함께 쓴다. 시간 제한 없음 |

`pending`이 바로 `applied`가 될 수는 없다. 기기가 먼저 `applying`으로 표시해야 웹이 그 요청을 바꾸지 못한다. 끝난 상태는 바꿀 수 없다.

#### 대상별 슬롯 `changeSlots/{slotId}`

대상마다 열린 요청(`pending`·`applying`)은 하나뿐이다. 슬롯 문서 ID는 기기 설정이면 `device`, 위젯이면 `widget-<widgetId>`다.

| 필드 | 형식 |
| --- | --- |
| `schemaVersion` | `1` |
| `target`, `widgetId` | 슬롯 ID와 일치 |
| `requestId` | 이 대상의 가장 새 요청 |
| `updatedAt` | 서버 시각 |

슬롯은 새 요청을 만드는 commit에서만 움직인다(그 요청이 `pending`이고 `requestedAt`이 같은 서버 시각). 이전 요청이 아직 `pending`·`applying`이면 그 commit에서 끝나지 않는 한 슬롯을 옮길 수 없다. 웹의 `submitChangeRequest`는 트랜잭션에서 슬롯과 이전 요청을 읽고, `pending`이면 `replaced`로 바꾸고, `applying`이면 `ChangeRequestBusyError`로 멈춘다.

경쟁: 웹 교체와 기기 시작이 동시에 일어나면 한쪽만 commit된다. 진 쪽은 규칙이 바뀐 상태로 검사하므로 트랜잭션 재시도 대신 `permission-denied`를 받을 수 있다. 공용 코드는 이때 트랜잭션을 다시 실행해 새 상태를 본다(`applying`이면 웹은 Busy, `replaced`면 기기는 시작하지 않는다). 그뚠뎃 REST 구현도 같은 처리를 한다.

#### 만료와 재시작 복구

- 만료는 **`pending`에만** 적용한다. 서버 `requestedAt`부터 7일이 지난 `pending`은 시작할 수 없고 `expired`가 된다. 기기는 재연결 때 적용하지 않고 `expired`로 바꾼다. 웹은 아직 표시되지 않은 요청도 `isChangeRequestExpired`로 만료로 보여 주고, 새 요청은 그 요청을 `replaced`로 바꾸며 만든다.
- 기기가 `applying`으로 표시한 요청은 만료되지 않는다. 슬롯은 기기가 `applied`나 `rejected`를 보낼 때까지 잡혀 있고(웹 새 요청은 Busy), 7일이 지나도 결과를 보낼 수 있다.
- 재시작·단절 뒤 기기는 자기 기기의 `applying` 요청을 모두 다시 읽어 끝낸다(`startChangeRequest`는 `applying`을 나이와 상관없이 `started`로 돌려준다).
  - 요청 ID와 함께 저장한 적용 결과가 있고 대상이 아직 `baseVersion`이면: 사본(`baseVersion + 1`)과 `applied`를 한 commit으로 보낸다.
  - 저장한 결과가 없으면(적용 전에 멈춤) 처음부터 다시 적용하거나 `rejected`(`invalid`)로 끝낸다.
  - 대상이 이미 다른 버전이면(그 사이 다른 업로드) 규칙이 `applied`를 거부하므로 `rejected`(`conflict`)로 끝낸다.
- 기기는 `applying` 요청의 대상을 결과 commit 밖에서 따로 올리지 않는다. 그 사이 올리면 위 세 번째 경우가 된다.

#### 기기 쪽 의무

공통:

1. 열린 요청을 읽어 `startChangeRequest`처럼 `pending` → `applying`을 트랜잭션(또는 REST `currentDocument.updateTime` 조건)으로 잡는다. 이미 `applying`이면 이어서 처리한다.
2. `baseVersion`을 현재 버전과 비교한다. 다르면 `conflict`. 잠긴 위젯이나 편집 중인 배치는 `locked`. 지원하지 않는 필드는 `unsupported`, 값·조합이 맞지 않으면(테마가 허용하지 않는 강조색, 없는 위젯, 불완전한 조합) `invalid`로 거절한다.
3. 요청 ID를 로컬 변경과 함께 내구성 있게 저장하고, 적용한 사본과 `applied`를 한 조건부 commit으로 쓴다. 재시작·단절 뒤에는 위 ‘만료와 재시작 복구’대로 결과 전송부터 이어 간다.
4. 조합 요청은 `loadPreset(presetId, { generation, version })`처럼 요청이 고정한 세대·버전의 완전한 사본(위젯 `0..widgetCount-1`이 모두 그 `presetVersion`)을 읽어 확인한 뒤 적용한다. 조합이 다른 버전·다른 세대(지운 뒤 같은 ID로 다시 만든 조합)이거나 지워졌으면 `conflict`.

그뚠뎃(Windows, Codex 담당):

- 60초 heartbeat와 로그인·재연결 때 열린 요청을 확인한다.
- 열린 요청과 로컬 변경이 없는 heartbeat는 기기·계정 테마·열린 요청만 읽고 기기 확인 시각을 갱신한다. 원격 사본만 사라지는 경우를 복구하기 위해 마지막 전체 동기화에서 30분이 지난 뒤 첫 heartbeat에 위젯·화면 사본을 다시 대조한다.
- 아직 서버에 올라가지 않은 로컬 편집까지 비교해 충돌을 판단한다. 편집 중인 배치나 잠긴 위젯은 덮어쓰지 않는다.
- 기기 설정(`theme`·`accent`·`presetId`·`presetGeneration`·`presetVersion`)을 바꾸는 commit은 `settingsVersion`을 1 올린다. 기기 문서는 지금처럼 `updateMask`로 써서 자기가 쓰지 않는 필드를 지우지 않는다.
- 테마를 아는 그뚠뎃은 위젯 사본을 `schemaVersion: 2`로 쓰고 `themeOverride`를 그대로 싣는다. 위젯을 닫아 사본을 지우는 commit에는 기기 문서 `widgetSyncAt`을 서버 시각(`REQUEST_TIME` 변환)으로 함께 쓴다. 화면은 아래 화면 문서로 올린다.
- 조합은 대상 모니터의 현재 작업 영역과 배율로 비율 좌표를 복원한다. `monitorSlot`에 해당하는 모니터가 없으면 주 모니터(슬롯 0)에 놓고, 작업 영역 밖으로 나가면 안쪽으로 당긴다.

그뚠앱(Android, 4단계-C):

- **깨어나는 때**: 푸시 `settings` 범위(서버가 그 기기에만 보냄, `docs/geuttun-widget-push.md`), 15분 WorkManager 주기 갱신, 앱·위젯 시작(대시보드 `setAccount`, 위젯 `onEnabled`, 앱 업데이트·시간대 변경), 로그인·재연결(네트워크 조건이 있는 작업). 모두 `WidgetWork.settings` 하나로 모이고, 실행 중에 또 깨우면 끝난 뒤 한 번 더 돈다.
- **순서**: 기기 문서·계정 테마를 서버에서 읽어 거울로 두고, 올리지 않은 로컬 위젯 편집을 먼저 올린 뒤(그래야 오래된 요청이 진짜 `conflict`가 된다), `pending`·`applying` 요청을 `requestedAt` 순서로 처리한다. `status in [...]` 한 필드 조건이라 복합 색인이 필요 없다.
- **받는 것**: widget은 `items`·`themeOverride`·`opacity`, device는 `theme`·`accent`. 위치·크기·층·잠금·배율은 `unsupported`, 조합(`presetId` 등)도 `unsupported`(규칙이 Android 기기에는 조합 요청 생성을 막는다).
- **`items` 어휘**(정본: `src/lib/geuttunChangeRequests.ts`의 `ANDROID_WIDGET_ITEMS`, Android `AndroidWidgetContract`): 위젯에 보이는 구역이다. `summary`: `todo`, `habit` / `clock`: `date`, `weather`, `forecast` / 나머지 종류는 빈 목록만. 어휘 밖 토큰이나 중복은 `invalid`. 시각 자체는 항상 보인다.
- **불투명도**: 기기 종류별 범위(`WIDGET_OPACITY_RANGE`)는 Windows 10~100, Android 40~100이다. Android에 10~39를 보내면 `invalid`이고 `reasonDetail`은 `Android 위젯은 40~100%`다. 관제탑 폼도 Android 위젯은 40부터만 고르게 한다.
- **테마**: 위젯 덮어쓰기 → 기기 → 계정 → 기본 순서와 `null` 상속을 지킨다. **Android의 기본 테마는 시스템 낮·밤을 따른다**: 어느 층도 테마를 정하지 않으면 낮 paper, 밤 neon-glass이고, 강조색은 낮·밤 테마마다 따로 manifest 허용 목록에서 고른다. 어느 층이든 테마를 정하면 그 테마로 고정한다. 같은 층에서 테마가 허용하지 않는 강조색(예: paper + mint)은 `invalid`.
- **휴대폰 배경색**: 웹에서 위젯 덮어쓰기 `theme`가 오면 로컬의 동적 색 선택을 그뚠 테마로 바꾼다(마지막에 명시한 선택이 이긴다). 위젯 설정 화면에서 다시 휴대폰 배경색을 고르면 그 위젯의 웹 덮어쓰기를 지운다.
- **적용**: `applying`으로 잡은 뒤 위젯 사본(`baseVersion` 확인) 또는 기기 `settingsVersion`을 비교해 다르면 `conflict`. 적용할 결과는 요청 ID와 함께 위젯 설정과 같은 SharedPreferences commit에 저장하고(`journal.<requestId>`), 바로 다시 그린 다음, 트랜잭션 하나로 사본(`baseVersion + 1`, `schemaVersion: 2`) 또는 기기 문서(`settingsVersion + 1`, `theme`·`accent`, `lastSeenAt`)와 `applied`를 쓴다.
- **재시작·단절**: 저장한 결과가 있는 `applying` 요청은 결과 전송부터 잇는다. 응답만 잃어 이미 `applied`인 요청은 저장한 결과를 확정만 하고(두 번 적용하지 않음), 그 사이 대상이 바뀌었으면 `conflict`로 끝내고 그 요청이 바꾼 필드 중 아직 요청 값인 것만 되돌린다(결과를 보내는 중이나 오프라인에서 사용자가 저장한 값은 남는다). 저장한 결과가 없는 `applying`은 처음부터 다시 적용한다. 결과가 갈 때까지 그 위젯은 일반 사본 동기화에서 빠진다. 저장한 결과는 사본 업로드보다 먼저 정리한다(실행 첫 단계, 로그인 직후 `AccountWorker`의 강제 등록 전).
- **아직 올라가지 않은 로컬 편집**: 요청을 보기 전에 로컬 위젯 편집을 먼저 올린다. 업로드가 실패하면 요청을 건드리지 않고(`pending` 유지) 다시 시도하며, 업로드가 되면 그 이전 버전 기준의 요청은 `conflict`가 된다.
- **계정·세션**: 모든 로컬 저장은 실행을 시작한 UID와 로그인 세션(#151의 세션 ID)이 같을 때만 한다. 로그아웃·계정 변경은 기기·계정 테마 거울을 지운다(불투명도·표시 구역·로컬 테마는 남는다). 저장한 결과(`journal.*`)는 계정·기기에 묶여 남고, 그 계정이 다시 로그인하면 사본 업로드 전에 정리한다(응답만 잃고 이미 적용된 결과도 지켜진다). 다른 계정은 그 결과를 보지도 보내지도 않는다. 결과의 확정·복구도 저장 잠금 안에서 그 실행의 UID·세션이 아직 활성일 때만 하고, 지난 세션의 늦은 응답은 결과를 현재 세션에 남긴다. 저장한 결과를 정리한 뒤와 실행 끝에는 기기 문서의 `settingsVersion`·테마·강조색을 서버에서 다시 읽어 거울에 둔다(로그아웃으로 비었거나 거절된 결과가 남은 거울로 기기 요청을 비교하지 않는다). 웹 위젯 덮어쓰기는 그것을 적용한 계정에 묶여 그 계정에만 보이고 보고된다. 같은 계정으로 다시 로그인하면 그대로 쓰고, 다른 계정에는 보이지 않는다. 같은 UID로 다시 로그인하면 이전 세션이 시작한 `applying` 요청을 새 세션이 처음부터 적용한다.
- **사본**: `schemaVersion: 2`, `items`는 보이는 구역, `themeOverride`는 웹 덮어쓰기, capabilities에 `widget-theme`. v2 사본을 지우는 commit은 기기 문서 `widgetSyncAt`을 같이 쓴다. 대시보드 하트비트는 네이티브가 만든 기기 문서의 `capabilities`를 다시 쓰지 않는다.

### 기기 설정과 화면 (4단계)

기기 문서에 추가한 필드:

| 필드 | 형식 | 쓰는 쪽 |
| --- | --- | --- |
| `settingsVersion` | 0 이상 정수, 없으면 0. 한 번에 1씩만 오르고, `theme`·`accent`·`presetId`·`presetGeneration`·`presetVersion`이 바뀌는 commit에서는 반드시 오른다 | 기기 |
| `theme` | 테마 ID. 없거나 `null`이면 상속 | 기기 |
| `accent` | 강조색 프리셋 ID(`^[a-z][a-z0-9-]{0,23}$`). 없거나 `null`이면 상속 | 기기 |
| `presetId`, `presetGeneration`, `presetVersion` | 마지막으로 적용한 조합. 셋 다 있거나 셋 다 없다. Windows만 | 기기 |
| `widgetSyncAt` | 테마를 아는 기기가 `schemaVersion: 2` 위젯 사본을 지우는 commit의 서버 시각. 쓸 때는 항상 그 commit의 서버 시각이어야 한다 | 기기 |
| `displayCount` | 0~16. 올린 화면 문서 수. Windows만 | 기기 |

#### 화면 `devices/{deviceId}/displays/{displayId}` (Windows)

화면마다 문서 하나다. 화면 목록을 기기 문서의 배열로 두면 규칙 평가식 1000개 제한 때문에 화면 4~5대에서 등록·갱신이 거부되어(검사 결과), 화면별 문서로 나눴다. 문서 하나의 검사는 작아서 화면 수와 상관없이 통과한다. 상한은 16대이고, 기기가 지킨다(규칙은 문서 수를 셀 수 없으므로 `displayCount` ≤ 16만 검사한다).

| 필드 | 형식 |
| --- | --- |
| 문서 ID | 기기가 화면마다 만드는 안정적인 불투명 ID(`^[A-Za-z0-9_-]{8,64}$`). 재시작해도 같다. 장치 일련번호나 장치 경로를 그대로 쓰지 않는다(예: 계정·기기 ID와 모니터 장치 인스턴스 경로를 섞은 해시) |
| `schemaVersion` | `1` |
| `name` | 위젯 사본 `monitor`에 쓰는 이름(`DISPLAY2`, `^[A-Za-z0-9_.-]{1,64}$`) |
| `primary` | 주 화면 여부 |
| `bounds`, `workArea` | 공통 가상 데스크톱의 **물리 픽셀** 정수 `{ x, y, width, height }` |
| `scale` | 그 화면의 DPI ÷ 96 (1.25 = 125%, 0.5~8) |
| `updatedAt` | 서버 시각 |

좌표계와 연결:

- **공통 좌표계**는 Windows 가상 데스크톱의 물리 픽셀이다(Per-Monitor DPI Aware v2에서 `GetMonitorInfo`가 주는 값). 주 화면 왼쪽 위가 (0, 0)이고, 왼쪽·위에 있는 화면은 음수다. 혼합 DPI에서도 모든 화면이 한 좌표계에 놓이므로 웹 미니맵은 `bounds`를 그대로 축소해 그린다.
- **위젯 사본**의 `x`·`y`·`width`·`height`는 지금처럼 `monitor` 화면 작업 영역 기준 DIP다. 픽셀 위치는 `workArea.x + x × scale`, `workArea.y + y × scale`, 크기는 `width × scale`, `height × scale`이다(`widgetRectInPixels`). `monitor`가 `null`이면 가상 데스크톱 기준 DIP(주 화면 배율)로 본다.
- **조합** `rect`는 대상 화면 작업 영역의 0~1 비율이다. 픽셀은 `workArea.x + rect.x × workArea.width` 등이다(`ratioRectInPixels`). 그뚠뎃은 이것을 그 화면의 DIP로 바꿔 창을 놓는다.
- **조합 `monitorSlot`**은 화면 순서다. 주 화면이 0이고, 나머지는 `bounds.x`, 같으면 `bounds.y` 순이다(`orderDisplaysForPresetSlots`). 해당 순번의 화면이 없으면 주 화면에 놓고, 작업 영역 밖으로 나가면 안쪽으로 당긴다.
- **후속 결정**: 원점(`bounds.x`·`bounds.y`)이 같은 화면(복제 표시 등)의 순서는 아직 정하지 않았다. 지금은 정렬이 안정적이지 않을 수 있다. 화면 문서 ID 순으로 끊을지 등을 Windows 연결(그뚠뎃 화면 업로드) 전에 정한다.

등록·갱신·분리: 그뚠뎃은 화면 구성이 바뀌면(연결·분리·해상도·배율·작업 영역 변화) 바뀐 화면 문서를 쓰고, 없어진 화면 문서를 지우고, `displayCount`를 같은 commit에 쓴다. 하트비트마다 다시 쓸 필요는 없다. 기기 삭제(`removeDevice`)는 화면 문서도 함께 지운다. 운영 관리자는 읽기·삭제만, 다른 계정은 모두 거부다.

#### 구버전과의 경계 (필드 소유와 병합)

| 문서·필드 | 소유 | 병합 방식 |
| --- | --- | --- |
| 기기 문서 보고 필드(`reportedName`·`appVersion`·`osVersion`·`capabilities`·`widgetCount`·`lastSeenAt`) | 기기 | 문서가 있으면 `updateMask`(REST)나 `updateDoc`으로 자기 필드만 쓴다 |
| 기기 문서 `displayName` | 웹 | `updateDoc` |
| 기기 문서 `settingsVersion`·`theme`·`accent`·`presetId`·`presetGeneration`·`presetVersion`·`displayCount`·`widgetSyncAt` | 기기(4단계 그뚠뎃·그뚠앱) | `updateMask`. 1단계 그뚠뎃은 이 필드를 모르고 마스크에 넣지 않으므로 그대로 남는다 |
| 위젯 사본 전체 | 기기 | 문서 전체 교체. 그래서 버전으로 경계를 둔다 |
| 화면 문서 | 기기(4단계 그뚠뎃) | 문서 전체 교체 |

1단계 그뚠뎃은 위젯 사본을 `schemaVersion: 1`, `themeOverride: {}`로 통째로 쓴다. 그래서 규칙은 다음을 강제한다.

- `schemaVersion: 1` 사본은 `themeOverride`가 비어 있어야 한다. 값이 있는 덮어쓰기는 `schemaVersion: 2`에만 들어간다.
- `schemaVersion: 2` 사본을 `schemaVersion: 1`로 덮어쓸 수 없다. 1단계 그뚠뎃이 그런 업로드를 보내면 commit 전체가 거부되고, 서버의 테마 값은 남는다(그 기기는 업데이트할 때까지 업로드가 멈춘다).
- **삭제도 같은 경계를 둔다.** 1단계 그뚠뎃은 자기가 모르는 위젯 사본을 일반 삭제로 정리한다(같은 기기 ID로 구버전이 다시 실행된 경우). `schemaVersion: 2` 사본은 다음 경우에만 지울 수 있다.
  - 같은 commit에서 기기 문서도 지운다(명시적인 기기 삭제, `removeDevice`. 위젯 사본은 마지막 batch에 기기와 함께 들어간다).
  - 같은 commit에서 기기 문서 `widgetSyncAt`을 그 commit의 서버 시각으로 쓴다(테마를 아는 그뚠뎃이 위젯을 닫을 때). 1단계 그뚠뎃은 이 필드를 쓰지 않는다.
  - 운영 관리자의 지원 삭제.
  그 밖의 삭제(1단계 그뚠뎃의 정리 등)는 commit 전체가 거부된다. `schemaVersion: 1` 사본은 지금처럼 지울 수 있다.
- **기기 삭제의 배치 순서**(`removeDevice`, 배치당 쓰기 500개 한도):
  1. 변경 요청·슬롯·화면 문서를 500개씩 지운다. 이 배치에는 위젯 사본을 넣지 않는다.
  2. 위젯 사본 전부와 기기 문서 삭제를 마지막 배치 하나로 묶는다(사본 499개까지).
  3. 사본이 499개를 넘으면(기기는 64개까지만 보고하므로 손상된 계정에서만 생긴다) 넘치는 사본부터 499개씩 지우고, 그 배치마다 기기 문서 `widgetSyncAt`을 서버 시각으로 함께 쓴다. 운영 관리자는 기기 문서를 쓸 수 없으므로 표시 없이 지운다(관리자 삭제는 허용된다). 나머지 499개 이하는 2단계처럼 기기와 함께 지운다.
  중간에 실패하면 기기 문서와 남은 사본이 그대로 있어 다시 실행하면 이어서 지운다.
- 웹은 위젯 테마 요청(`themeOverride`)을 테마를 아는 기기에만 보낸다. 기기는 `capabilities`에 `widget-theme`을 넣어 알린다. 이 토큰이 없는 기기에는 웹이 위젯 테마 요청을 만들지 않는다. 기기 수준 테마(`theme`·`accent`)는 기기 문서에 있어 구버전도 지우지 않는다.

### 테마 `users/{uid}/geuttunSettings/theme`

`{ theme, accent?, updatedAt }`. `theme`은 `neon-glass` \| `calm` \| `paper` \| `minimal`, `accent`는 강조색 프리셋 ID, `updatedAt`은 서버 시각이다. 다른 문서 ID는 거부된다.

선택 순서는 **위젯 덮어쓰기 → 기기 덮어쓰기 → 계정 기본값 → 기본 테마**(`manifest.json`의 `defaultTheme`)다. 테마는 이 순서로 처음 정해진 값을 쓴다. 강조색도 같은 순서로 찾되, 고른 테마가 허용하지 않는 강조색(`manifest.json`의 `themes[].accents`)은 건너뛰고, 없으면 테마 자체 강조색을 쓴다. 공용 코드는 `src/lib/geuttunTheme.ts`의 `resolveGeuttunTheme`, `applyGeuttunThemeChange`(생략은 유지, `null`은 상속)다.

테마별 허용 강조색의 정본은 `design/tokens/geuttun.tokens.json`의 `contrast.accent` 대비 쌍이다. 여기에는 WPF가 실제로 그리는 선택 표면(`chrome.rowSelected`·`choiceSelected`·`weekdayActive`·`titleBarEditing`)과 그 위 글자, 강조색 포커스 윤곽, 컨트롤 표면, 유리 그라데이션이 들어간다. `npm run build:tokens`가 이 쌍을 모두 통과한 조합만 `manifest.json`의 `themes[].accents`로 생성하고, 웹·Windows·Android는 이 목록만 쓴다. 기준에 못 미치는 조합은 목록에서 빠진다(예: `neon-glass` + `violet`은 rowSelected 위 강조색 글자가 4.48:1이라 빠짐). Windows 검사는 자기 계산 결과가 manifest 목록과 같은지 단언해서, 둘이 어긋나면 실패하게 한다(그뚠뎃 쪽 작업).

### 조합 `users/{uid}/geuttunPresets/{presetId}`

| 문서 | 필드 |
| --- | --- |
| `geuttunPresets/{presetId}` | `name`(40자), `kind: 'windows'`, `generation`(만들 때 정하는 무작위 ID, `^[A-Za-z0-9_-]{16,64}$`, 저장해도 바뀌지 않는다), `version`(1부터, 저장마다 +1), `widgetCount`(0~32), `updatedAt`(서버 시각) |
| `geuttunPresets/{presetId}/widgets/{index}` | `type`, `monitorSlot`(0~7), `rect`(작업 영역 기준 0~1 비율 `{ x, y, width, height }`), `options`(선택: `layer`, `locked`, `opacity`, `scale`, `items`, `themeOverride`), `presetVersion` |

합의한 계약은 조합 문서 안의 `widgets` 배열이었다. 하지만 지도 목록을 규칙으로 검사하면 위젯 2개에서 평가식 1000개 제한에 걸린다. 그래서 위젯 모양은 그대로 두고 위젯마다 문서(`index`는 0부터)를 둔다. 공용 코드는 `src/lib/geuttunPresets.ts`다.

- **저장**(`savePreset(…, expected)`): 편집기는 불러온 `{ generation, version }`을 넘긴다(새 조합은 `null`이고 새 `generation`을 받는다). 한 트랜잭션에서 부모를 읽어 세대·버전이 다르면 `PresetConflictError`로 멈추고, 같으면 부모(version + 1, `widgetCount`)와 모든 위젯(`presetVersion` = 새 version)을 쓰고, 새 개수부터 최대 32까지의 위젯 문서를 지운다. 규칙은 `version == 이전 + 1`, `generation` 불변, 위젯의 `presetVersion`·같은 서버 시각·`index < widgetCount`를 확인한다. 두 편집기가 동시에 저장하면 진 쪽은 규칙 거부를 받고, 공용 코드는 트랜잭션을 다시 실행해 새 버전을 보고 `PresetConflictError`로 알린다.
- **삭제**(`deletePreset(…, expected?)`): 같은 방식으로 세대·버전을 확인하고, 부모와 위젯 0~31을 한 트랜잭션으로 지운다. 규칙은 부모가 commit 뒤에 없을 때 위젯 삭제를 허용한다.
- **읽기**(`loadPreset(…, expected?)`): `0..widgetCount-1`이 모두 그 `presetVersion`인지 한 트랜잭션으로 확인한다. 고정한 세대·버전과 다르면 `null`.
- **이미 보낸 요청의 고정 버전**: 조합은 최신 버전 하나만 둔다(이전 버전을 보관하지 않는다). 요청은 `presetId`·`presetGeneration`·`presetVersion`을 함께 고정한다. 요청을 만든 뒤 조합을 다시 저장하거나, 지우거나, 지운 뒤 같은 ID로 다시 만들면(버전은 다시 1이지만 세대가 다르다), 기기는 그 요청을 적용하지 않고 `conflict`로 거절한다. 웹은 거절 사유를 보여 주고 최신 조합으로 다시 보내게 한다. 요청을 만들 때는 규칙이 고정한 세대·버전이 현재 조합과 같은지 확인한다.

### 저장 금지

인증 토큰, 파일 경로, 키에 등록한 URL, 장치 일련번호, 메모 본문은 이 구조에 넣지 않는다. 규칙의 허용 목록과 문자열 검사로 거부하고, 그뚠뎃 `WidgetChecks`와 에뮬레이터 검사로 확인한다. 메모 창은 메모 ID가 아니라 `memo` 위젯 종류로만 올라간다.

### 기존 PC 공유와의 관계

- 그뚠뎃은 PC 공유(`users/{uid}/pcWidgetDevices/{id}`)의 기기 식별자 `PcDeviceLink.Id`(설치·계정별 GUID, `widget-state.json`에 보관)를 그대로 `deviceId`(`N` 형식)로 쓴다. 같은 PC는 두 경로에서 같은 ID를 갖는다.
- `pcWidgetDevices`는 공유를 켰을 때만 올라가는 **측정값 사본**이고, `devices`는 로그인만 하면 올라가는 **기기 등록과 위젯 배치 사본**이다. 공유를 끄고 웹 사본을 지워도 `devices` 항목은 남는다.
- 기기 이름은 PR #119의 PC 별칭을 먼저 쓰고, 없으면 Windows 컴퓨터 이름을 쓴다.

## 기기별 동작

### 그뚠뎃 (Windows)

- 로그인한 계정에서만 올린다. 게스트는 아무것도 보내지 않는다.
- 실행 중에는 30초 점검 주기에서 60초마다 `lastSeenAt`을 갱신한다.
- 위젯 배치·설정이 `widget-state.json`에 저장되면 3초 동안 변화를 모아 한 번 올린다. 로그인 직후와 계정 전환 후 첫 보고도 위젯 사본을 함께 올린다.
- 업로드는 Firestore REST `:commit` 한 번이다. 바뀐 위젯만 `version`을 올려 다시 쓰고, 지금 열려 있지 않은 원격 위젯 문서는 지운다(전체 동기화). 오프라인이면 다음 점검 때 다시 보낸다.
- 보고할 때마다 기기 문서가 있는지 먼저 읽는다. 없으면(첫 등록, 또는 앱이 켜진 채 웹에서 목록에서 뺀 경우) 배치가 바뀌지 않았어도 현재 위젯 전체를 같은 commit에 넣는다. 기기 문서와 위젯 사본은 항상 함께 생긴다.
- 기존 Firebase 세션(DPAPI 보관 갱신 토큰)과 REST 접근 방식을 그대로 쓴다. 인증 방식은 바꾸지 않았다.
- 습관 트래커는 창 하나(`habit-daily`)다. 기록·통계·관리·설명서는 그 창 안의 보기다. 이전 빌드의 별도 창 ID `habit-stats`·`habit-manage`·`habit-manual`은 더 보고하지 않는다(전체 동기화가 남은 원격 사본을 지운다). 로컬 배치·조합에 남은 이 ID는 `habit-daily`로 합쳐 열고, 조합 요청의 `type`으로 오면 `habit-daily`를 배치한다(같은 조합에 `habit-daily`가 있으면 그 행이 우선). 이 ID를 대상으로 한 위젯 요청은 열린 위젯이 아니므로 거절한다. 웹 라벨(`deviceUi.tsx`)은 구버전 보고를 위해 남긴다.
- 코드: `DeviceRegistry.cs`, `FirebaseHabits.Devices.cs`, `HabitApp.DeviceRegistry.cs`.

### 그뚠앱 (Android)

- Capacitor 앱 안에서 웹 대시보드가 Android 네이티브로 실행되고 로그인했을 때 `kind: android`로 등록한다(`src/lib/geuttunAndroidDevice.ts`). 앱을 다시 보거나 60초가 지나면 `lastSeenAt`을 갱신한다.
- `deviceId`는 계정별로 한 번 만든 임의 값을 앱 WebView 저장소에 둔다. 이름과 OS 버전은 WebView 사용자 에이전트에서 읽고, 앱 버전은 네이티브 연결이 생기는 3단계 전까지 `web`으로 표시한다.
- 홈 위젯 목록은 3단계에서 올린다. 지금은 `widgetCount: 0`이며 Java 코드는 바꾸지 않았다.

### 그뚠웹

- `/propig/manage`(개요), `/propig/manage/devices`(목록), `/propig/manage/devices/detail?id=…`(상세), `/propig/manage/themes`(1단계-A 테마 미리보기). 정적 내보내기라 기기 ID는 쿼리로 전달한다. 관리 레이아웃은 머리글과 탭만 그리고, 각 페이지가 자기 `<main>`과 `<h1>`을 갖는다.
- 대시보드의 ‘위젯 배치’ 줄과 계정 메뉴의 ‘내 기기’ 버튼으로 들어간다. 운영 메뉴 데이터(Firestore)는 바꾸지 않았다.
- 상세에서 위젯 사본을 읽기 전용으로 보고, 웹 표시 이름을 바꾸거나 목록에서 뺄 수 있다. 목록에서 빼기는 위젯 사본과 변경 요청을 기기 문서와 함께 한 batch로 지운다. 기기가 다시 연결되면 지금 위젯만 가지고 다시 나타난다.
- 서버에서 확인되지 않은 빈 캐시 결과는 ‘기기 없음’으로 보여 주지 않는다. 10초 동안 서버 응답이 없으면 연결 오류 화면을 보여 준다.

#### 4단계-B 관제탑

`/propig/manage` 아래에 개요·내 기기·테마·조합·진단·백업 탭이 있다. 화면은 그뚠 토큰(`data-geuttun-theme="calm"`, `--gt-*`)으로 그리고, 머리글 제목은 ‘그뚠 관리’다. 화면 보조 코드는 `src/lib/geuttunControl.ts`(순수 함수), 요청·조합·테마 쓰기는 4단계-A 공용 코드를 그대로 쓴다.

- **개요**: 연결된 기기 수, 대기·적용 중 요청 수, 최근 7일 실패(거절·만료) 요청 수, 3일 넘게 연결되지 않은 기기. 실패 시점은 기기의 `resolvedAt`, 기기가 아직 표시하지 않은 만료는 `requestedAt + 7일`이다. 그보다 오래된 미정리 요청은 진단에서 본다.
- **미니맵**(Windows 상세): 화면 문서의 `bounds`를 실제 비율로 그리고(번호는 조합 화면 순서), 위젯은 `widgetRectInPixels`로 놓는다. 화면 문서가 없으면 위젯 DIP 좌표로 대신 그린다. 끌기·크기 조절은 놓는 순간, 키보드(화살표 10 DIP 이동, Alt는 1 DIP, Shift+화살표 크기)는 Enter로 widget 요청을 만든다. 놓은 사각형의 중심이 있는 화면이 `monitor`가 되고 그 화면 작업 영역 기준 DIP로 바뀐다. 잠긴 위젯, 기기가 더 이상 보고하지 않는 화면의 위젯, 적용 중 요청이 있는 위젯은 옮길 수 없다. 대기 요청의 위치는 점선으로 함께 그린다.
- **요청 합치기**: 폼과 미니맵은 편집을 시작한 대상 버전과 사용자가 바꾼 필드만 기록해 보낸다. 편집 중 다른 탭에서 온 값은 보내지 않는다. 미니맵의 키보드·끌기는 지금 화면에 보이는 배치(최신 대기 위치 위에 내가 바꾼 축)에서 시작하고, 사본 값으로 되돌린 축도 바꾼 필드로 보낸다. 테마를 바꿔 강조색 선택지가 상속으로 보이는 것은 화면 표시일 뿐 사용자의 선택이 아니어서 보내지 않는다. 제출이 성공하면 폼의 표시값과 다음 편집 기준을 트랜잭션이 실제로 남긴 대기 변경값(다른 탭 값 포함)으로 바꾼다. `submitChangeRequest`의 선택 `merge`(요청 형식·규칙은 그대로)로 `submitControlRequest`가 슬롯 트랜잭션 안에서 처리한다: (1) 대상(위젯 사본 `version`, 기기 `settingsVersion`)을 읽어 제출의 `baseVersion`이 현재가 아니면, 또는 대기 요청의 `baseVersion`보다 오래됐으면 `StaleEditError`로 멈추고 대기 요청은 그대로 둔다. (2) 같은 `baseVersion`의 대기 요청과 합칠 때 제출에 든 필드만 바꾸고 나머지는 둔다. 테마만 보낸 제출은 강조색을 지우지 않는다. `themeOverride`는 키별로 합치며, 전체 초기화(`null`)는 테마·강조색 둘 다 상속으로 바꾼 것으로 다뤄서 뒤이은 부분 변경이 이전 값을 되살리지 않게 한다. (3) 합친 뒤 사본·기기 설정과 같아진 필드는 빼서, 일부를 되돌린 것도 기기에 간다. (4) 강조색 호환성은 트랜잭션에서 읽은 최신 강조색(대기 또는 저장)으로 판단한다. 사용자가 보낸 강조색을 테마가 허용하지 않으면 `IncompatibleAccentError`로 멈추고, 사용자가 보내지 않은 강조색은 새 테마가 허용하지 않을 때만 상속으로 돌린다. 호환되는 강조색은 그대로 둔다. (5) 대기 조합 고정값이 그 뒤 조합 저장·삭제로 맞지 않으면 그 세 필드만 빼고 알린다. 폼이 보여 주는 위젯 테마 시작값은 기기와 같은 방식(`applyGeuttunThemeChange`)으로 계산한다.
- **위젯 옵션**: 불투명도, 항상 위, 위치 잠금, 표시 항목, 위젯 테마 덮어쓰기(`widget-theme` capability가 있는 기기만). Android는 표시 항목·테마·불투명도만 보낸다. Android 위젯의 표시 항목은 그 종류의 어휘(`androidWidgetItems`)만 체크 상자로 보여 주고, 불투명도는 40%부터 고른다.
- **테마**: 계정 기본 테마를 1단계 미리보기 카드로 바로 보여 주고 저장한다. 강조색은 manifest 허용 목록만 고른다. 기기 덮어쓰기는 device 요청이며 ‘상속’은 `null`로 보낸다.
- **조합**: Windows 기기의 현재 배치를 화면 문서로 비율 좌표(`presetWidgetsFromLayout`)로 바꿔 만들고, 이름 바꾸기(불러온 세대·버전으로 저장)와 삭제를 한다. 기기로 보낼 때 presetId·generation·version을 고정하며, 조합이 그 뒤 바뀌어 `conflict`로 거절되면 상세에서 최신 버전으로 다시 보낼 수 있다.
- **진단**: 하트비트가 늦거나 3일 넘게 없는 기기, 보고한 위젯 수와 사본 수가 다르거나 없는 화면을 가리키는 사본, 24시간 안에 7일 만료가 되는 대기 요청과 이미 만료된 대기 요청, 기기별 요청 기록.
- **백업**: 기기 문서, 위젯 사본, 화면, 조합(현재 버전 위젯), 계정 테마를 JSON으로 내려받는다. 요청 기록은 넣지 않는다. 문서마다 계약의 필드 허용 목록만 넣고, 비밀처럼 보이는 키는 뺀다. 사용자가 입력한 이름(기기 이름·표시 이름·조합 이름)은 그대로 넣되, 경로·URL·이메일·전화번호처럼 보이는 것이 하나라도 있으면 이름 전체를 `[제외됨]`으로 가린다. 그 밖의 문자열은 경로·URL을 여는 따옴표와 짝이 맞는 닫는 따옴표까지(안에 다른 따옴표가 섞여도) 가리고, 따옴표가 없거나 닫히지 않으면 문자열 끝까지 가린다. 경로와 함께 이스케이프된 따옴표(`\"` 등)가 있으면 경계를 믿을 수 없으므로 문자열 전체를 가린다. 국내·국제 전화번호 형식도 가린다. 가져오기는 아직 없다.

## 검증

```bash
# 4단계 계약(격리 에뮬레이터, 프로젝트 demo-propig-control, DB pppp, 포트 8194)
FIRESTORE_EMULATOR_HOST=127.0.0.1:8194 node scripts/verify-geuttun-change-requests-emulator.mjs

# 격리 에뮬레이터(프로젝트 demo-propig-devices, DB pppp, 포트 8191)
dotnet run --project apps/habit-windows/checks/WidgetChecks.csproj -c Release -- --device-registry-payload <임시 파일>
FIRESTORE_EMULATOR_HOST=127.0.0.1:8191 GEUTTUN_DEVICE_WINDOWS_PAYLOAD=<임시 파일> node scripts/verify-device-registry-emulator.mjs

# 4단계-B 관제탑 왕복(가짜 기기가 계약대로 적용: 적용됨·replaced·conflict·locked·7일 만료·조합 고정·Android unsupported·백업)
FIRESTORE_EMULATOR_HOST=127.0.0.1:8196 node scripts/verify-geuttun-control-tower-emulator.mjs

# 4단계-C 그뚠앱 적용 왕복(CI Android 작업: Android 에뮬레이터 + Auth 9198·Firestore 8198 에뮬레이터, 프로젝트 demo-propig-android-apply)
# 웹 공용 코드로 요청 → 앱 적용 → applied, 사유별 거절, 웹 교체·기기 시작 경합, 응답 유실·단절 뒤 재시작, 같은 UID 재로그인, 다시 그리기
firebase emulators:exec --only auth,firestore --project demo-propig-android-apply --config <설정> \n  "bash scripts/check-android-settings-apply.sh <app-debug.apk> <app-debug-androidTest.apk>"

# 4단계-B 브라우저(1440px·390px, 미니맵 키보드·끌기, 테마, 조합, 진단, 백업, 넘침·대비·포커스·동작 줄이기)
# Auth·Firestore 에뮬레이터(demo-propig-local)와 NEXT_PUBLIC_PROPIG_LOCAL_EMULATORS=true 개발 서버가 필요하다. 파일 머리말 참고
GEUTTUN_QA_BASE_URL=http://127.0.0.1:<port> node scripts/verify-geuttun-control-tower-browser.mjs

# 4단계 마지막 왕복(수동, Windows): 웹 화면 요청 → 실제 그뚠뎃 WPF 적용 → 웹 '적용됨', 로컬 편집 충돌 → '거절됨'과 이유
# Auth 19174·Firestore 8191 에뮬레이터(demo-propig-local), 위 개발 서버, WidgetChecks Release가 필요하다. 파일 머리말 참고
GEUTTUN_QA_BASE_URL=http://127.0.0.1:<port> GEUTTUN_WINDOWS_FIXTURE_DLL=<ProPig.WidgetChecks.dll> GEUTTUN_QA_OUT=<폴더> \
  node scripts/verify-geuttun-browser-windows-roundtrip.mjs

# Windows 업로드 검사(게스트·debounce·하트비트·오프라인 재시도·허용 필드)
dotnet run --project apps/habit-windows/checks/WidgetChecks.csproj -c Release
```

에뮬레이터 검사는 본인 허용, 관리자 읽기·삭제 허용과 생성·수정 거부, 다른 계정 거부, 금지 필드 거부, 위젯 버전 증가, 변경 요청 상태 전환, Android 등록, 그뚠뎃 REST commit 재현, 목록에서 빼기 후 하위 문서(위젯·요청·슬롯·화면) 0개, 위젯을 줄여 다시 등록했을 때 지금 위젯만 남는지, 앱이 켜진 채 목록에서 뺀 뒤 하트비트가 기기와 위젯을 함께 복원하는지를 확인한다.

4단계 검사는 생성 검증(대상·위젯 ID·baseVersion·허용 필드·서버 시각), 모든 상태 전이와 끝난 상태 고정, `applied`의 baseVersion→appliedVersion 묶음(대상이 그 사이 바뀌면 거부), 7일이 지난 시작된 요청의 재시작 뒤 결과 전송·시작되지 않은 요청의 만료, 화면 5대·16대 등록·갱신·분리·기기 삭제, 1단계 그뚠뎃 REST 업로드(기기 테마 보존, schemaVersion 2 위젯 덮어쓰기 거부), 조합 동시 편집 충돌·확장 뒤 축소·삭제·고정 버전·같은 ID 재생성의 세대 불일치, 1단계 그뚠뎃 정리 삭제의 v2 사본 보호와 새 클라이언트·기기 삭제·관리자 삭제 허용, 슬롯 없이 만들기·슬롯 우회 거부, 웹 교체와 기기 시작의 경쟁(어느 쪽이 이기든 열린 요청 1개), 여러 웹 탭 동시 요청, 7일 만료(관리자 SDK로 과거 시각 기록), v1 읽기 전용, 기기 설정·`settingsVersion`, 계정 테마, 조합 저장·버전·위젯 정리, 관리자 읽기·삭제만, 다른 계정 거부, 금지 필드를 확인한다.

Windows에서 에뮬레이터 jar를 직접 띄울 때는 `-Duser.language=en`을 준다. 한국어 로캘에서는 규칙 오류 메시지 번들을 찾지 못해 요청이 멈춘다. 이름 있는 DB(`pppp`)는 시작할 때 `--rules`로 준 규칙을 쓰므로, 규칙을 바꾸면 에뮬레이터를 다시 시작한다.

## 배포

`firestore.rules` 변경은 운영 규칙 배포가 필요하다. `users/{uid}/devices/**`는 기존 사용자 와일드카드에서 빠지고 위 검증 규칙을 따른다. 4단계 규칙으로 `geuttunSettings`·`geuttunPresets`도 사용자 와일드카드에서 빠진다. 새 복합 색인은 필요하지 않다(`lastSeenAt`, `requestedAt` 단일 필드 정렬). 이전 규칙에서 v1 요청 생성은 막히므로, 규칙 배포 전후로 v1 요청을 만드는 코드는 없다(1단계에는 쓰기 화면이 없었다).
