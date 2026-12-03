# 계정 삭제 뒤 기기의 처리 계약 (그뚠뎃·그뚠앱)

서버 삭제(`docs/account-deletion.md`)는 Firebase의 계정과 데이터만 지운다. 기기 안의 사본은 그 기기가 지워야 한다. 오너 결정(2026-12-03): **기기에 남은 그 계정의 로컬 데이터는 사용자에게 확인한 뒤 지운다.**

이 문서는 기기가 (1) 삭제를 알아채는 방법, (2) 알아챈 뒤 해야 할 일, (3) 확인 뒤 지울 로컬 데이터 목록을 정한다. 그뚠뎃(Windows) 구현은 Codex가 이 문서로 한다. 그뚠앱(Android)은 이 PR에서 구현했다(4절).

## 1. 두 가지 삭제와 서버가 남기는 신호

| 삭제 방식 | 서버에서 일어나는 일 | 기기가 받는 신호 |
| --- | --- | --- |
| **계정 전체 삭제** (`scope: 'account'`) | `users/{uid}` 전체, 최상위 소유 문서, Storage 폴더를 지우고 **마지막에 Firebase Auth 사용자를 지운다** | 토큰 갱신이 `USER_NOT_FOUND`로 거부된다(2.1절) |
| **그뚠 데이터만 지우기** (`scope: 'geuttun'`) | `users/{uid}` 아래 그뚠 하위 컬렉션(`functions/src/shared/accountDeletionCatalog.ts`의 `GEUTTUN_USER_COLLECTIONS`)과 그뚠 최상위 문서만 지운다. 계정은 남는다 | 삭제 표시 문서 `users/{uid}/accountState/geuttunReset`(2.2절) |

## 2. 삭제를 알아채는 방법

### 2.1 계정 전체 삭제: 토큰 갱신 오류

그뚠뎃은 DPAPI로 보관한 갱신 토큰으로 ID 토큰을 받는다(`POST https://securetoken.googleapis.com/v1/token?key=<웹 API 키>`, `grant_type=refresh_token`). 응답이 HTTP 400이고 `error.message`가 다음일 때:

| `error.message` | 뜻 | 기기가 할 일 |
| --- | --- | --- |
| `USER_NOT_FOUND` | **계정이 삭제됨** | 3절 ‘계정 삭제’ 처리 |
| `USER_DISABLED` | 운영자가 계정을 사용 중지함(삭제 아님. 이 삭제 흐름은 사용 중지를 쓰지 않는다) | 로그인 세션만 끝내고 ‘계정을 사용할 수 없습니다’ 안내. 로컬 데이터는 묻지 않고 그대로 둔다 |
| `TOKEN_EXPIRED`, `INVALID_REFRESH_TOKEN` | 비밀번호 변경·세션 취소 등(에뮬레이터에서는 계정 삭제도 이렇게 온다) | 아래 ‘확인 단계’를 한 번 한다. `USER_NOT_FOUND`가 아니면 지금처럼 ‘다시 로그인’ 안내 |
| 그 밖의 오류, 네트워크 오류 | 일시 오류 | 재시도. 삭제로 보지 않는다 |

- 오류 문자열은 `error.message`의 앞부분으로 비교한다(`USER_NOT_FOUND : ...`처럼 뒤에 설명이 붙을 수 있다).
- **확인 단계**: 갱신이 `INVALID_REFRESH_TOKEN`이나 `TOKEN_EXPIRED`로 실패했고 마지막 ID 토큰이 아직 만료 전이면, `POST https://identitytoolkit.googleapis.com/v1/accounts:lookup?key=<웹 API 키>`에 `{ "idToken": <마지막 ID 토큰> }`을 보낸다. HTTP 400 `USER_NOT_FOUND`면 **계정 삭제**로 처리한다. 그 밖의 응답이면 지금처럼 ‘다시 로그인’이다. Firebase Auth 에뮬레이터는 사용자를 지울 때 갱신 토큰도 함께 지워 갱신이 `INVALID_REFRESH_TOKEN`으로 오고, 이 확인 단계가 `USER_NOT_FOUND`를 돌려준다(`scripts/verify-account-deletion-emulator.mjs`의 ‘device signal’ 검사). 운영 갱신 API는 문서상 `USER_NOT_FOUND`를 돌려준다.
- Firestore의 `PERMISSION_DENIED`(403)나 문서 404는 **삭제 신호가 아니다**. 판단은 위의 Auth 응답으로만 한다.
- 지연: 삭제 전에 받은 ID 토큰은 최대 1시간 동안 유효하다. 그동안 기기가 Firestore에 쓴 문서는 서버의 정리 함수(`accountDeletionMaintenance`, 삭제 65분 뒤 첫 실행)가 한 번 더 지운다. 그래도 기기는 삭제를 확인한 즉시 업로드를 멈춘다.

### 2.2 그뚠 데이터만 지우기: 삭제 표시 문서

- 경로: `pppp` DB의 `users/{uid}/accountState/geuttunReset`
- 필드: `resetAt`(Timestamp, 서버가 삭제를 끝낸 시각), `requestId`(32자리 소문자 16진수)
- 규칙: 계정 소유자만 읽을 수 있고 아무도 쓰거나 지울 수 없다(서버 함수만 쓴다). 문서가 없으면(404) 지운 적이 없다.
- 그뚠뎃 REST: `GET https://firestore.googleapis.com/v1/projects/<프로젝트>/databases/pppp/documents/users/{uid}/accountState/geuttunReset` (ID 토큰 Bearer). `fields.resetAt.timestampValue`, `fields.requestId.stringValue`.
- **확인 시점**: 로그인 직후, 앱 시작 때 세션을 복원한 직후, 그리고 **오프라인 저널(메모·할 일·습관 대기 편집)을 올리기 직전과 기기 등록(`devices/{id}`)·PC 공유 업로드 직전**. 업로드 직전 확인은 매번 서버에서 읽는다(시간 캐시를 두지 않는다. 직전 확인 뒤에 생긴 리셋을 놓치기 때문이다). 동시에 기다린 호출은 같은 읽기 결과를 함께 받는다.
- **쓰는 순간 확인**: 업로드 직전 확인과 실제 쓰기 사이에도 리셋이 끝날 수 있다. 웹은 각 쓰기 트랜잭션 안에서 표시 문서를 다시 읽고 적용한 세대보다 새 `resetAt`이면 그 쓰기를 취소하고 대기 작업을 버린다(`assertNoNewerReset`). 그뚠뎃은 REST 쓰기에 트랜잭션을 쓰지 않으므로 같은 효과를 위해 **대기 항목 하나를 보내기 직전마다** 표시 문서를 다시 읽고, 확인 뒤 저널을 다시 읽어 그 사이 버려진 항목을 보내지 않는다. 서버는 그뚠 지움이 진행되는 동안 쓰기를 막고(2.3절), 지움이 끝난 뒤에는 이 세대 비교가 마지막 방어선이다.
- **편집에 세대를 고정한다**: 대기 편집(메모·할 일·습관 저널 항목)을 큐에 넣을 때 그 순간 이 기기가 적용한 세대(`lastGeuttunResetAt`, 없으면 null)를 항목에 함께 저장한다. 보낼 때는 서버의 `resetAt`을 그 항목에 고정된 세대와 비교한다(`resetAt` > 고정 세대, 또는 고정 세대 null이면 보내지 않고 버린다). 기기 전체의 "마지막으로 적용한 세대"와 비교하면, 다른 창·프로세스가 리셋을 먼저 적용해 그 값을 올린 뒤 이 창이 이미 읽어 둔 옛 편집이 통과한다. 웹은 `desktopMemoJournal`의 `resetGen`, `desktopTodoJournal`의 항목 `resetGen`, 판단은 `assertQueuedGeneration`. 이 필드가 없는 이전 버전의 항목은 **가장 오래된 세대**로 본다(쓰는 순간 공유 값을 읽지 않는다). 거부된 편집을 정리할 때, 그 리셋을 이 기기가 이미 적용했다면(다른 창이 먼저) **그 세대 이전 항목만** 버리고 리셋 뒤 만든 항목은 남긴다. 아직 적용하지 않았으면 3절대로 그 계정의 그뚠 사본을 모두 버린다. 그뚠앱은 `PendingAction.resetGen`·`WidgetStore.dropBeforeReset`, 서버 쓰기 트랜잭션 안 비교(`ResetGuard`).
- 기기는 계정별로 마지막으로 적용한 세대(`lastGeuttunResetAt`, 없으면 null)를 저장한다. 판단은 웹(`src/app/propig/_lib/geuttunResetGuard.ts` `resetDecision`)·Android(`WidgetStore.applyGeuttunReset`)와 같다:

  | 서버 `resetAt` | 저장한 세대 | 이 계정의 대기 작업 | 할 일 |
  | --- | --- | --- | --- |
  | 없음 | — | — | 평소대로 |
  | 있음 | 같거나 더 새로움 | — | 평소대로 |
  | 있음 | 더 오래됨 | 있거나 없음 | **대기 작업은 올리지 않고 버린다**(3절), 세대 기록 |
  | 있음 | 없음(처음 봄) | 없음 | 세대만 기록 |
  | 있음 | 없음(처음 봄) | 있음 | 리셋 전후를 구별할 수 없으므로 **버린다**, 세대 기록 |
- 문서를 **읽지 못하면 아무것도 올리지 않고** 다음에 다시 시도한다(모르는 채로 올리지 않는다).

### 2.3 삭제가 진행 중일 때

삭제 요청을 접수하면 서버가 `accountDeletionLocks/{uid}`를 쓴다(`functions/src/accountDeletionLock.ts`). 그동안:

- Firestore 쓰기: 전체 삭제는 그 계정의 모든 쓰기, 그뚠만 지우기는 그뚠 경로 쓰기가 `PERMISSION_DENIED`로 거부된다. 기기는 이 오류를 일반 쓰기 실패처럼 **재시도 대기**로 두고 데이터를 버리지 않는다(뒤이어 2.1·2.2 신호가 온다).
- 그뚠 서버 경로(`accountMarket`, `setMemoReminder`, 그뚠뎃 로그인 연결): `failed-precondition`(`details.reason: 'account-deletion'`). 호스팅 API는 HTTP 423.
- 그뚠만 지우기는 완료와 함께 잠금이 풀린다. 전체 삭제는 계정이 없어지므로 2.1 신호가 이어진다.

## 3. 알아챈 뒤 할 일

### 공통 (두 경우 모두)

1. **즉시 업로드를 멈춘다.** 오프라인 저널 재전송, 기기·위젯 사본 등록, PC 공유, 날씨 대기 변경, 관제탑 요청 결과 보고를 하지 않는다. 지운 데이터를 다시 만들지 않기 위해서다.
2. **사용자에게 묻는다.** 대화상자 문구(예):
   - 계정 삭제: “이 계정(이메일)이 삭제되었습니다. 이 PC에 남은 이 계정의 데이터(메모·할 일·습관 사본, 위젯 배치, 시세 캐시 등)를 지울까요?” — [이 PC에서 지우기] [남겨 두기]
   - 그뚠 데이터 지움: “이 계정의 그뚠 데이터가 {resetAt 현지 시각}에 지워졌습니다. 이 PC에 남은 사본을 지울까요? 남겨 두어도 서버로 다시 올리지 않습니다.” — [이 PC에서 지우기] [남겨 두기]
3. 대화상자는 한 번만 띄운다. 사용자가 고른 결과와 처리 시각을 계정별로 기록한다(계정 삭제: `DeletedAccounts[uid] = { detectedAt, kept }`, 그뚠 지움: `lastGeuttunResetAt = resetAt`).

### 계정 삭제 (`USER_NOT_FOUND`)

- 고른 것과 상관없이 **로그인 세션을 끝낸다**: DPAPI 세션 파일을 지우고(`FirebaseHabits.SignOut`과 같음) 게스트 상태로 돌아간다.
- [지우기]: 5절 목록에서 ‘계정 삭제’ 열이 ✔인 항목을 지운다.
- [남겨 두기]: 파일은 남지만 그 uid로 다시 로그인할 수 없으므로 더 이상 쓰이지 않는다. 설정 화면이나 로그인 화면에 “삭제된 계정의 데이터가 이 PC에 남아 있습니다 [지우기]”를 보여 나중에 지울 수 있게 한다(권장).

### 그뚠 데이터 지움 (`geuttunReset`)

- 로그인은 유지한다.
- **`resetAt` 이전에 만든 대기 편집·충돌 사본은 [남겨 두기]여도 서버로 올리지 않는다**(저널에서 업로드 대상에서 뺀다). 지운 기록을 되살리지 않기 위해서다.
- [지우기]: 5절 목록에서 ‘그뚠 지움’ 열이 ✔인 항목을 지운다. 그 뒤 앱은 빈 상태로 정상 동작하고, 새로 만든 기록과 기기 등록은 평소처럼 올라간다.
- [남겨 두기]: 로컬 사본은 보이기만 하고 올리지 않는다. 사용자가 그 사본의 기록을 다시 쓰고 싶으면 새로 입력한다.

## 4. 그뚠앱(Android) — 이 PR에서 구현

| 상황 | 동작 | 코드 |
| --- | --- | --- |
| 이 휴대폰에서 삭제(앱 안 웹 화면 `/propig/account-deletion`) | 삭제가 끝나면 화면이 “이 휴대폰의 위젯 캐시, 보내지 못한 작업, 기기 ID, 앱 화면 저장 데이터를 지울까요?”를 묻는다. [지우기]면 `DashboardWidget.forgetAccount({uid})` → `GeuttunWidgets.forgetAccount`가 4.1 목록을 지우고 위젯을 다시 그린 뒤, 웹 저장소도 지운다. 계정 삭제면 이어서 네이티브·웹 로그아웃 | `src/app/propig/account-deletion/AccountDeletion.tsx`, `android/.../GeuttunWidgets.kt`, `WidgetStore.forgetAccount`, `DeviceIdentity.forget` |
| 앱 안 진입점 | 계정 메뉴의 ‘계정 삭제’, 앱 아이콘을 길게 누르면 나오는 ‘계정 삭제’ 바로가기(`MainActivity.OPEN_ACCOUNT_DELETION`) | `ProfileButton.tsx`, `res/xml/shortcuts.xml` |
| 다른 Android 휴대폰(전체 삭제) | 다음 토큰 갱신 때 웹 세션이 끝나고 기존 로그아웃 처리(`setAccount(null)`)가 위젯 캐시·대기열·위젯별 선택을 지운다(확인 없이, 로그아웃과 같은 동작). 그 휴대폰의 기기 ID·요청 기록은 남는다(앱 설정의 데이터 삭제로 지움) | 후속: 2.1 신호로 묻고 `forgetAccount`를 부르기 |
| 다른 Android 휴대폰(그뚠만) | 대기 쓰기를 보내기 직전 2.2 세대를 읽는다. 리셋 전 대기 쓰기·요청 기록·캐시·원격 설정 사본은 보내지 않고 버린다. 세대를 못 읽으면 보내지 않고 재시도 | `WidgetRepository.flush`, `WidgetStore.applyGeuttunReset`, `FirestoreWidgetSource.geuttunResetAt` |
| 이전 앱 버전 | `forgetAccount`가 없어 호출이 거부된다. 화면은 “이 앱 버전은 위젯 데이터 정리를 지원하지 않습니다”를 보여 주고, 로그아웃이 위젯 캐시를 지운다 | `forgetMobileAccountData` |

### 4.1 Android에서 지우는 것 (`GeuttunWidgets.forgetAccount`)

- `dashboard-today`의 확인된 계정·세션(그 계정이 현재 계정일 때) → 이어서 위젯 캐시(`geuttun-widget-cache`), 대기열(`geuttun-widget-queue`), 위젯별 계정 선택(습관·메모·관심 종목 숨김)
- `geuttun-widget-config`의 그 계정 요청 기록(`journal.*`), 원격 설정 사본(`remote.device.<uid>`, `remote.account.<uid>`), 그 계정이 웹에서 정한 위젯 테마 덮어쓰기
- `geuttun-device`의 기기 ID(`id.<uid>`), 푸시·동기화 기록(`push.<uid>`, `sync.<uid>`)
- FCM 등록 토큰(`deleteToken`, 응답을 최대 5초 기다린다. 토큰은 설치 단위라 다음 로그인 때 새로 등록된다)
- 남기는 것: 위젯의 불투명도·표시 항목·로컬 테마(계정 데이터가 아님), 다른 계정의 기록

## 5. 그뚠뎃(Windows) — 확인 뒤 지울 로컬 데이터 목록

근거와 줄 번호는 `docs/account-data-inventory.md` 5절. 경로의 기준 폴더는 `firebase.DataDirectory`(`%LOCALAPPDATA%\ProPig\Habits`, MSIX는 패키지 전용 위치로 가상화될 수 있음).

| 데이터 | 위치·키 | 계정 삭제 | 그뚠 지움 | 비고 |
| --- | --- | --- | --- | --- |
| 로그인 세션(DPAPI 갱신 토큰) | 세션 파일 | ✔(묻지 않고 항상) | — | 그뚠 지움은 로그인을 유지한다 |
| 계정별 습관 장부 | 계정별 파일 | ✔ | ✔ | |
| 메모·할 일 저널(대기 편집, 충돌·복구 사본, `UnreadableLegacyUtf16` 원문) | 계정별 파일 | ✔ | ✔ | [남겨 두기]여도 `resetAt` 이전 항목은 업로드하지 않는다 |
| 위젯 조합 | `WidgetPresets/`의 계정별 항목 | ✔ | ✔ | |
| `widget-state.json`의 계정 레코드(**원래 uid 키**) | `PcDevices[uid]`(기기 ID, PC 공유 켜짐·별칭·범위·신뢰한 보기, 목록에서 빼기 진행 상태, 바로가기 독 숨김·순서·사용자 추가 항목, AI 사용량 직접 기록 `ManualGemini`), `Habits[uid]`(표시 습관 선택), `OpenWidgets[uid]`(이 계정으로 연 위젯. 이전 버전이 남긴 메모 창 항목 포함) | ✔ 그 uid 키만 | ✔ 그 uid 키만 | 앱 공통 설정·창 위치·게스트 배치와 다른 uid 키는 남긴다 |
| `widget-state.json`의 계정 레코드(**계정 해시 키**) | `OpenMemos[h]`(열어 둔 메모 창), `RemotePlacements[h]`(관제탑이 보낸 배치), `RemoteControls[h]`(관제탑 요청 처리 상태). `h` = `AccountProfileName(uid)` = uid UTF-8의 SHA-256 앞 16바이트 소문자 hex(32자, `PublicWidgetView.cs:38`). 같은 해시 키를 위젯 조합 사이드카의 `Profiles[h]`도 쓴다 (`WidgetLayoutStore.cs:88–162`, `WidgetLayoutStore.Presets.cs`) | ✔ 그 해시 키만 | ✔ 그 해시 키만 | uid 키로 찾으면 남는다. 반드시 해시로 바꿔 찾는다. 게스트는 `guest` 키 |
| 계정 해시 이름의 파일 | `account-memos/<h>.json`(계정 메모 저널, `AccountMemoStore.cs`), `HabitRecords/<h>.json`(습관 장부), `mirabox-<h>.json`·`mirabox-n4-<h>.json`(스트림독 설정) | ✔ | ✔(스트림독 설정은 그뚠 데이터가 아니므로 남긴다) | |
| 날씨 도시 설정 | `weather-native-v1/city-<account-uid SHA-256>.json`(`Station`, `Client`, `Revision`, `Pending`) | ✔ | ✔ | 관측소 예보 캐시 `weather-<관측소>.json`은 계정 정보가 없어 남긴다 |
| 버킷리스트 사본(기존 캐시) | `bucket-native-v1/<uid SHA-256 앞 16바이트 hex>.json`(`BucketFirestore.cs:109`) | ✔ | ✔ | #173에서 버킷리스트 위젯을 뺀 뒤에도 이전 버전이 만든 파일이 남아 있을 수 있다. 코드에서 쓰지 않더라도 이 목록대로 지운다 |
| 국내 증시 시세 캐시 | `market-native-v1/<uid SHA-256 앞 16바이트 hex>.json` | ✔ | ✔ | |
| 계정별 WebView2 프로필 | 화면마다 계정 해시 프로필을 쓴다(`DesktopWorkspace.StorageFor`): 국내 증시 `MarketWebView`, 메모 `MemoWebView`, 할 일 `TodoWebView`, 메모 작업 공간·플래너·계산기 `MenuWebView`. 실제 위치(`WidgetBrowserEnvironment.StoragePath`)는 **새 위치** `WidgetBrowser/EBWebView/WV2Profile_<화면 폴더>-<h>`(예: `WV2Profile_MemoWebView-<h>`)이거나, 그것이 없고 이전 위치가 있으면 **이전 위치** `<화면 폴더>/EBWebView/WV2Profile_<h>`. 안에 IndexedDB(`geuttun-market` 시세 인증키, 메모·할 일 저널), localStorage(그뚠 사본·초안), 화면 설정 | ✔ 그 프로필 폴더만 | ✔ 그 프로필 폴더만 | 두 위치를 모두 확인한다. 지우기 전에 그 프로필을 쓰는 창을 닫는다(열린 WebView2가 잠근다) |
| 공용 브라우저 루트 | `WidgetBrowser/` 자체, `WidgetBrowser/EBWebView/`의 다른 `WV2Profile_*`, `Local State` 등 공용 파일, `WorkspaceWebView`(프로필 없음, 개인 모드) | — | — | **루트 폴더를 통째로 지우지 않는다.** 다른 계정·게스트(`WV2Profile_<화면>-guest`) 프로필이 같은 루트에 있다 |
| 이전 버전 WebView2 프로필(이관 원본) | 계정 구분이 없는 한 프로필(`MemoProfileMigration`이 옮기기 전 원본) | △ | △ | 이 PC에 다른 계정 기록이 없을 때만 지운다. 있으면 남기고 “이전 버전 저장소에 다른 기록이 있어 남겼습니다”를 안내 |
| 게스트 기록 | 게스트 파일 | — | — | 계정 데이터가 아니다 |
| AI 사용량 상태줄 수신 파일·공용 스크립트 | `%USERPROFILE%\.propig\pc-widgets\` | — | — | **Windows 사용자 프로필에 도구별로 저장하며 그뚠 계정과 독립**. 계정 삭제와 상관없다. 앱의 ‘연결 해제’로 지운다 |
| 연결한 AI 도구 설정(`statusLine`) | `~/.claude/settings.json`, `~/.gemini/antigravity-cli/settings.json` | — | — | 계정과 독립. ‘연결 해제’가 되돌린다 |

규칙:

- 지울 때는 **그 uid의 파일과 키만** 지운다. 다른 계정·게스트·앱 공통 설정은 건드리지 않는다.
- 파일 삭제가 실패하면(잠김 등) 다음 시작 때 다시 시도하고, 실패한 항목은 사용자에게 알린다. 조용히 넘기지 않는다.
- 지운 뒤 같은 uid 레코드를 다시 만들지 않는다(계정 삭제는 그 uid로 다시 로그인할 수 없다).

## 6. 그뚠뎃 검증 제안 (Codex)

- 에뮬레이터: Auth 에뮬레이터에서 합성 사용자를 지운 뒤 토큰 갱신이 `USER_NOT_FOUND`로 오는지, 그뚠뎃이 업로드를 멈추고 대화상자를 띄우는지. `scripts/run-account-deletion-emulator.mjs`의 격리 에뮬레이터 구성을 참고한다.
- `geuttunReset` 문서를 Admin SDK로 만든 뒤 저널 재전송이 멈추는지, [지우기] 뒤 5절 파일이 사라지고 다른 uid·게스트·상태줄 파일이 남는지. 해시 키(`OpenMemos`·`RemotePlacements`·`RemoteControls`)와 두 위치의 WebView2 프로필이 모두 지워지고 공용 `WidgetBrowser` 루트와 다른 프로필이 남는지.
- 실제 설치(필수, A7d): **이전 버전이 설치되어 대기 저널이 있는 PC**에서 새 버전으로 올린 뒤, 다른 기기에서 그뚠 데이터만 지우기를 하고 이 PC를 켠다. 리셋 전에 쌓인 메모·할 일·습관 저널이 다시 올라가지 않는지(서버 문서 수와 쓰기 기록으로 확인), 리셋 뒤 새로 만든 항목은 올라가는지. 창 두 개(메모 창·할 일 창)가 열린 상태에서 한 창이 리셋을 먼저 적용해도 다른 창이 읽어 둔 옛 편집을 보내지 않는지.
- 설치판의 선택적 로컬 정리(필수, A7d): 설치한 후보에서 [이 PC에서 지우기]를 고르면 5절 항목(uid 키·해시 키·해시 이름 파일·두 위치의 계정별 WebView2 프로필)이 지워지고 다른 계정·게스트·공용 `WidgetBrowser` 루트·상태줄 파일이 남는지, [남겨 두기]를 고르면 아무것도 지우지 않고 리셋 전 편집도 올리지 않는지. 파일이 잠겨 지우지 못한 항목을 알리고 다음 시작 때 다시 시도하는지.
- 실계정·운영 프로젝트는 쓰지 않는다.
