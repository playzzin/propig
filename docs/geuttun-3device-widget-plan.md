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
- 배치의 원본은 기기다. 웹은 변경을 **요청**만 보내고, 기기가 적용한 뒤 웹에 ‘적용됨’으로 표시한다. 요청 적용은 4단계에서 만든다.
- Android 위젯은 Jetpack Glance로 다시 만든다(3단계).
- iPhone은 이번 범위 밖이다. 기존 iOS 동작은 깨지 않는다.
- 테마 커스터마이즈는 강조색과 글꼴까지만 허용한다.

## 데이터 구조 (1단계)

Firestore `pppp` 데이터베이스의 기존 사용자 경로 아래에 둔다. 규칙은 `firestore.rules`의 `match /devices/{deviceId}`이며, 허용 목록에 없는 필드는 모두 거부한다.

권한:

- 쓰기(생성·수정)는 계정 소유자만 한다. 기기는 자기 보고와 위젯 사본을, 웹은 표시 이름과 목록에서 빼기를 쓴다.
- 운영 관리자(`isAdmin`)는 지원과 계정 정리를 위해 `devices`·`widgets`·`changeRequests`를 읽고 지울 수만 있다. 생성·수정은 거부된다. 기존 사용자 하위 데이터 규칙의 관리자 경계와 같다.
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
| `themeOverride` | 빈 맵. 2단계에서 강조색·글꼴만 연다 |
| `version` | 1부터 시작해 내용이 바뀔 때마다 1씩 증가 |
| `updatedAt` | 서버 시각 |

### `users/{uid}/devices/{deviceId}/changeRequests/{id}` (4단계용 스키마)

`schemaVersion`, `widgetId`, `baseVersion`(요청 당시 위젯 `version`), `changes`(위 위젯 배치 필드의 부분 집합), `status`(`pending` → `applied` \| `rejected`), `requestedAt`, `resolvedAt`, `reason`(200자 이하). 생성은 `pending`과 서버 시각만 허용하고, 기기는 `status`·`resolvedAt`·`reason`만 한 번 바꿀 수 있다. 1단계에는 쓰기 화면이 없다.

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
# 격리 에뮬레이터(프로젝트 demo-propig-devices, DB pppp, 포트 8191)
dotnet run --project apps/habit-windows/checks/WidgetChecks.csproj -c Release -- --device-registry-payload <임시 파일>
FIRESTORE_EMULATOR_HOST=127.0.0.1:8191 GEUTTUN_DEVICE_WINDOWS_PAYLOAD=<임시 파일> node scripts/verify-device-registry-emulator.mjs

# Windows 업로드 검사(게스트·debounce·하트비트·오프라인 재시도·허용 필드)
dotnet run --project apps/habit-windows/checks/WidgetChecks.csproj -c Release
```

에뮬레이터 검사는 본인 허용, 관리자 읽기·삭제 허용과 생성·수정 거부, 다른 계정 거부, 금지 필드 거부, 위젯 버전 증가, 변경 요청 상태 전환, Android 등록, 그뚠뎃 REST commit 재현, 목록에서 빼기 후 하위 문서 0개, 위젯을 줄여 다시 등록했을 때 지금 위젯만 남는지, 앱이 켜진 채 목록에서 뺀 뒤 하트비트가 기기와 위젯을 함께 복원하는지를 확인한다.

## 배포

`firestore.rules` 변경은 운영 규칙 배포가 필요하다. `users/{uid}/devices/**`는 기존 사용자 와일드카드에서 빠지고 위 검증 규칙을 따른다. 새 복합 색인은 필요하지 않다(`lastSeenAt` 단일 필드 정렬).
