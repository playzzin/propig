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
- 테마 커스터마이즈는 강조색과 글꼴까지만 허용한다.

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
| `settingsVersion`, `theme`, `accent`, `presetId`, `presetVersion`, `displays` | 4단계. 아래 ‘기기 설정과 표시 정보’ | 기기 |

`deviceId`는 32자리 소문자 16진수다. 문자열 필드는 URL(`scheme://`), 드라이브 경로(`C:\`, `C:/`), UNC 경로(`\\`)를 담을 수 없다. 웹에서 ‘연결됨’은 `lastSeenAt`이 2분 이내인 경우다.

### `users/{uid}/devices/{deviceId}/widgets/{widgetId}`

| 필드 | 형식 |
| --- | --- |
| `schemaVersion` | `1` |
| `kind` | 위젯 종류 ID (`clock`, `system`, `memo` 등) |
| `monitor` | 모니터 표시 이름(`DISPLAY2`) 또는 `null`(절대 좌표) |
| `x`, `y`, `width`, `height` | DIP. 모니터가 있으면 해당 모니터 작업 영역 기준 |
| `layer` | `desktop`(바탕화면) \| `topmost`(항상 위) |
| `locked` | 위치 잠금 |
| `opacity` | 10~100 |
| `scale` | 25~400 (%) |
| `items` | 표시 중인 항목 키 목록 |
| `themeOverride` | `{ theme?, accent? }`. 비어 있으면 상속(4단계) |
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

- **widget**: `monitor`, `x`, `y`, `width`, `height`, `layer`, `locked`, `opacity`, `scale`, `items`, `themeOverride`. 값 범위는 위젯 사본과 같다. `themeOverride`는 `{ theme?, accent? }`이고 `null`이면 덮어쓰기를 없애며, 안쪽 키가 `null`이면 그 키만 상속으로 돌아간다. Android는 런처가 위치·크기를 정하므로 `items`, `themeOverride`, `opacity`만 받고, 나머지가 들어 있으면 `unsupported`로 거절한다.
- **device**: `theme`, `accent`, `presetId` + `presetVersion`. 생략은 그대로, `null`은 상속(조합은 해제). `presetId`와 `presetVersion`은 함께 온다. 조합은 Windows 기기에만 요청할 수 있고, 규칙이 요청 시점에 `geuttunPresets/{presetId}.version == presetVersion`을 확인한다.

**상태 전이** (규칙이 강제):

| 전이 | 누가 | 조건 |
| --- | --- | --- |
| 생성 → `pending` | 웹 | 같은 commit에서 대상 슬롯이 이 요청을 가리키고, 이전 요청은 이미 끝났거나 이 commit에서 `replaced`가 된다. 기기 문서가 있어야 한다 |
| `pending` → `applying` | 기기 | `startedAt` 서버 시각, `requestedAt`부터 7일이 지나기 전 |
| `pending` → `replaced` | 웹 | 같은 commit에서 슬롯이 `replacedBy`로 옮겨 간다 |
| `pending`·`applying` → `rejected` | 기기 | reason 코드. 로컬 배치는 바꾸지 않는다 |
| `pending`·`applying` → `expired` | 기기(웹도 가능) | `requestedAt`부터 7일이 지났다. `reason: expired` |
| `applying` → `applied` | 기기 | 적용한 사본과 같은 commit. widget은 위젯 문서(`version == appliedVersion`, `updatedAt` 서버 시각), device는 기기 문서(`settingsVersion == appliedVersion`, `lastSeenAt` 서버 시각)를 함께 쓴다. `appliedVersion > baseVersion` |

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

#### 만료

서버 `requestedAt`부터 7일. 기기는 재연결 때 오래된 `pending`을 적용하지 않고 `expired`로 바꾼다. 웹은 아직 표시되지 않은 요청도 `isChangeRequestExpired`로 만료로 보여 주고, 새 요청은 그 요청을 `replaced`로 바꾸며 만든다. 기기가 이미 `applying`으로 표시한 요청은 7일이 지나도 `applied`나 `rejected`로 끝낼 수 있다(재시작 뒤 결과 전송).

#### 기기 쪽 의무

공통:

1. 열린 요청을 읽어 `startChangeRequest`처럼 `pending` → `applying`을 트랜잭션(또는 REST `currentDocument.updateTime` 조건)으로 잡는다. 이미 `applying`이면 이어서 처리한다.
2. `baseVersion`을 현재 버전과 비교한다. 다르면 `conflict`. 잠긴 위젯이나 편집 중인 배치는 `locked`. 지원하지 않는 필드는 `unsupported`, 값·조합이 맞지 않으면(테마가 허용하지 않는 강조색, 없는 위젯, 불완전한 조합) `invalid`로 거절한다.
3. 요청 ID를 로컬 변경과 함께 내구성 있게 저장하고, 적용한 사본과 `applied`를 한 조건부 commit으로 쓴다. 재시작·단절 뒤에는 결과 전송부터 이어 간다.

그뚠뎃(Windows, Codex 담당):

- 60초 heartbeat와 로그인·재연결 때 열린 요청을 확인한다.
- 아직 서버에 올라가지 않은 로컬 편집까지 비교해 충돌을 판단한다. 편집 중인 배치나 잠긴 위젯은 덮어쓰지 않는다.
- 기기 설정(`theme`·`accent`·`presetId`·`presetVersion`)을 바꾸는 commit은 `settingsVersion`을 1 올린다. 업로드는 지금처럼 `updateMask`로 해서 이 필드들을 지우지 않는다.
- 조합은 대상 모니터의 현재 작업 영역과 배율로 비율 좌표를 복원한다. `monitorSlot`에 해당하는 모니터가 없으면 주 모니터(슬롯 0)에 놓고, 작업 영역 밖으로 나가면 안쪽으로 당긴다.

그뚠앱(Android):

- 푸시 `settings` 범위로 바로 받고, WorkManager 주기 작업으로 보완한다.
- 위치·크기 요청은 `unsupported`로 거절한다.

### 기기 설정과 표시 정보 (4단계에서 추가한 기기 문서 필드)

| 필드 | 형식 | 쓰는 쪽 |
| --- | --- | --- |
| `settingsVersion` | 0 이상 정수, 없으면 0. 한 번에 1씩만 오르고, `theme`·`accent`·`presetId`·`presetVersion`이 바뀌는 commit에서는 반드시 오른다 | 기기 |
| `theme` | 테마 ID. 없거나 `null`이면 상속 | 기기 |
| `accent` | 강조색 프리셋 ID(`^[a-z][a-z0-9-]{0,23}$`). 없거나 `null`이면 상속 | 기기 |
| `presetId`, `presetVersion` | 마지막으로 적용한 조합. 둘 다 있거나 둘 다 없다. Windows만 | 기기 |
| `displays` | Windows만. 최대 4개 `{ id, bounds, workArea, scale }`. `id`는 위젯 `monitor`와 같은 형식, `bounds`·`workArea`는 DIP `{ x, y, width, height }`, `scale`은 배율(1.25 = 125%, 0.5~8) | 기기 |

`displays`는 웹 미니맵용이며 바뀔 때만 검사한다(heartbeat마다 다시 검사하지 않는다). 4개 제한은 규칙의 평가식 1000개 제한 때문이다. 들어오는 문서를 참조할 때마다 문서 전체 크기가 평가 수에 들어가서, 기기 문서 검사와 함께 5개까지만 통과했다. 업로드 구현은 Codex 담당이다.

위젯 사본의 `themeOverride`는 이제 `{ theme?, accent? }`를 저장한다(상속하는 키는 넣지 않는다).

### 테마 `users/{uid}/geuttunSettings/theme`

`{ theme, accent?, updatedAt }`. `theme`은 `neon-glass` \| `calm` \| `paper` \| `minimal`, `accent`는 강조색 프리셋 ID, `updatedAt`은 서버 시각이다. 다른 문서 ID는 거부된다.

선택 순서는 **위젯 덮어쓰기 → 기기 덮어쓰기 → 계정 기본값 → 기본 테마**(`manifest.json`의 `defaultTheme`)다. 테마는 이 순서로 처음 정해진 값을 쓴다. 강조색도 같은 순서로 찾되, 고른 테마가 허용하지 않는 강조색(`manifest.json`의 `themes[].accents`)은 건너뛰고, 없으면 테마 자체 강조색을 쓴다. 공용 코드는 `src/lib/geuttunTheme.ts`의 `resolveGeuttunTheme`, `applyGeuttunThemeChange`(생략은 유지, `null`은 상속)다.

### 조합 `users/{uid}/geuttunPresets/{presetId}`

| 문서 | 필드 |
| --- | --- |
| `geuttunPresets/{presetId}` | `name`(40자), `kind: 'windows'`, `version`(1부터, 저장마다 +1), `widgetCount`(0~32), `updatedAt`(서버 시각) |
| `geuttunPresets/{presetId}/widgets/{index}` | `type`, `monitorSlot`(0~7), `rect`(작업 영역 기준 0~1 비율 `{ x, y, width, height }`), `options`(선택: `layer`, `locked`, `opacity`, `scale`, `items`, `themeOverride`), `presetVersion` |

합의한 계약은 조합 문서 안의 `widgets` 배열이었다. 하지만 지도 목록을 규칙으로 검사하면 위젯 2개에서 평가식 1000개 제한에 걸린다. 그래서 위젯 모양은 그대로 두고 위젯마다 문서(`index`는 0부터)를 둔다. 저장은 조합 문서와 모든 위젯을 한 commit으로 쓰고(규칙이 `presetVersion == 새 version`, 같은 서버 시각, `index < widgetCount`를 확인), 줄어든 위젯은 같은 commit에서 지운다. 한 버전을 읽을 때는 `0..widgetCount-1`이 모두 그 `presetVersion`인지 확인한다(`loadPreset`). 맞지 않으면 기기는 `invalid`로 거절한다. 공용 코드는 `src/lib/geuttunPresets.ts`다.

조합 요청은 `presetId`와 선택 시점의 `presetVersion`을 함께 고정한다. 기기가 적용할 때 조합이 다른 버전이면 `conflict`로 거절한다.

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

## 검증

```bash
# 4단계 계약(격리 에뮬레이터, 프로젝트 demo-propig-control, DB pppp, 포트 8194)
FIRESTORE_EMULATOR_HOST=127.0.0.1:8194 node scripts/verify-geuttun-change-requests-emulator.mjs

# 격리 에뮬레이터(프로젝트 demo-propig-devices, DB pppp, 포트 8191)
dotnet run --project apps/habit-windows/checks/WidgetChecks.csproj -c Release -- --device-registry-payload <임시 파일>
FIRESTORE_EMULATOR_HOST=127.0.0.1:8191 GEUTTUN_DEVICE_WINDOWS_PAYLOAD=<임시 파일> node scripts/verify-device-registry-emulator.mjs

# Windows 업로드 검사(게스트·debounce·하트비트·오프라인 재시도·허용 필드)
dotnet run --project apps/habit-windows/checks/WidgetChecks.csproj -c Release
```

에뮬레이터 검사는 본인 허용, 관리자 읽기·삭제 허용과 생성·수정 거부, 다른 계정 거부, 금지 필드 거부, 위젯 버전 증가, 변경 요청 상태 전환, Android 등록, 그뚠뎃 REST commit 재현, 목록에서 빼기 후 하위 문서(위젯·요청·슬롯) 0개, 위젯을 줄여 다시 등록했을 때 지금 위젯만 남는지, 앱이 켜진 채 목록에서 뺀 뒤 하트비트가 기기와 위젯을 함께 복원하는지를 확인한다.

4단계 검사는 생성 검증(대상·위젯 ID·baseVersion·허용 필드·서버 시각), 모든 상태 전이와 끝난 상태 고정, 슬롯 없이 만들기·슬롯 우회 거부, 웹 교체와 기기 시작의 경쟁(어느 쪽이 이기든 열린 요청 1개), 여러 웹 탭 동시 요청, 7일 만료(관리자 SDK로 과거 시각 기록), v1 읽기 전용, 기기 설정·`settingsVersion`·`displays`, 계정 테마, 조합 저장·버전·위젯 정리, 관리자 읽기·삭제만, 다른 계정 거부, 금지 필드를 확인한다.

Windows에서 에뮬레이터 jar를 직접 띄울 때는 `-Duser.language=en`을 준다. 한국어 로캘에서는 규칙 오류 메시지 번들을 찾지 못해 요청이 멈춘다. 이름 있는 DB(`pppp`)는 시작할 때 `--rules`로 준 규칙을 쓰므로, 규칙을 바꾸면 에뮬레이터를 다시 시작한다.

## 배포

`firestore.rules` 변경은 운영 규칙 배포가 필요하다. `users/{uid}/devices/**`는 기존 사용자 와일드카드에서 빠지고 위 검증 규칙을 따른다. 4단계 규칙으로 `geuttunSettings`·`geuttunPresets`도 사용자 와일드카드에서 빠진다. 새 복합 색인은 필요하지 않다(`lastSeenAt`, `requestedAt` 단일 필드 정렬). 이전 규칙에서 v1 요청 생성은 막히므로, 규칙 배포 전후로 v1 요청을 만드는 코드는 없다(1단계에는 쓰기 화면이 없었다).
