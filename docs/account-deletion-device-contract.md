# 계정 삭제 뒤 기기의 처리 계약 (그뚠뎃·그뚠앱·그뚠웹)

서버 삭제(`docs/account-deletion.md`)는 Firebase의 계정과 데이터만 지운다. 기기 안의 사본은 그 기기가 지워야 한다. 오너 결정(2026-12-03): **기기에 남은 그 계정의 로컬 데이터는 사용자에게 확인한 뒤 지운다.**

이 문서는 기기가 (1) 삭제를 알아채는 방법, (2) 알아챈 뒤 해야 할 일, (3) 확인 뒤 지울 로컬 데이터 목록을 정한다. 그뚠뎃(Windows) 구현은 Codex가 이 문서로 한다. 그뚠웹(브라우저)과 그뚠앱(Android)은 4절대로 구현했다: 삭제한 기기는 #177, 삭제하지 않은 다른 브라우저·휴대폰은 4.2절.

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
- **확인 시점**: 로그인 직후, 앱 시작 때 세션을 복원한 직후, 그리고 **오프라인 저널(메모·할 일·습관 대기 편집)을 올리기 직전과 기기 등록(`devices/{id}`)·PC 공유 업로드 직전**. 업로드 직전 확인은 매번 서버에서 읽는다(시간 캐시를 두지 않는다. 직전 확인 뒤에 생긴 리셋을 놓치기 때문이다). 동시에 기다린 호출은 같은 읽기 결과를 함께 받는다. 웹과 그뚠앱은 여기에 더해 **앱을 열 때·로그인할 때·탭으로 돌아올 때(직전 확인 10분 뒤)와 위젯 새로 고침 직전**에도 읽는다(4.2절). 지운 데이터를 보여 주는 사본을 빨리 치우기 위해서다.
- **쓰는 순간 확인**: 업로드 직전 확인과 실제 쓰기 사이에도 리셋이 끝날 수 있다. 웹은 각 쓰기 트랜잭션 안에서 표시 문서를 다시 읽고, 그 편집(또는 그 화면이 데이터를 불러온 세대, 4.2절)보다 새 `resetAt`이면 그 쓰기를 취소한다. 대기 작업은 버리지 않고 보내지 않는 곳에 보관한 뒤 묻는다(`assertQueuedGeneration`, `holdForResetGuard`). 그뚠뎃은 Firestore REST 읽기-쓰기 트랜잭션(`beginTransaction` → 읽기 → `commit`) 안에서 그 계정의 `geuttunReset` 표시 문서를 읽고, 그 값을 대기 편집에 고정된 `resetAt` 세대와 비교한다. 표시가 더 새로우면 그 변경을 보내지 않고(트랜잭션을 커밋하지 않는다), 고정된 세대와 맞으면 같은 트랜잭션으로 커밋한다. 직전에 따로 읽는 방식은 그 읽기와 실제 저장 사이에 끝난 리셋을 놓치므로 쓰지 않는다. 이전 형식의 항목(세대 없음)과 리셋 뒤에 만든 새 편집의 처리 기준은 바로 다음 ‘편집에 세대를 고정한다’ 문단을 따른다. 서버는 그뚠 지움이 진행되는 동안 쓰기를 막고(2.3절), 지움이 끝난 뒤에는 쓰기에 실린 세대(`geuttunGen`)를 표시 문서와 비교해 옛 세대의 쓰기를 거절한다(4.2절 ‘서버의 세대 확인’. 그뚠뎃이 그 필드를 싣기 전까지는 이 트랜잭션 안 비교가 그뚠뎃의 방어선이다).
- **편집에 세대를 고정한다**: 대기 편집(메모·할 일·습관 저널 항목)을 큐에 넣을 때 그 순간 이 기기가 적용한 세대(`lastGeuttunResetAt`, 없으면 null)를 항목에 함께 저장한다. 보낼 때는 서버의 `resetAt`을 그 항목에 고정된 세대와 비교한다(`resetAt` > 고정 세대, 또는 고정 세대 null이면 보내지 않는다). 기기 전체의 "마지막으로 적용한 세대"와 비교하면, 다른 창·프로세스가 리셋을 먼저 적용해 그 값을 올린 뒤 이 창이 이미 읽어 둔 옛 편집이 통과한다. 웹은 `desktopMemoJournal`의 `resetGen`, `desktopTodoJournal`의 항목 `resetGen`, 판단은 `assertQueuedGeneration`. 이 필드가 없는 이전 버전의 항목은 **가장 오래된 세대**로 본다(쓰는 순간 공유 값을 읽지 않는다). 거부된 편집을 정리할 때, 그 리셋을 이 기기가 이미 적용했다면(다른 창이 먼저) **그 세대 이전 항목만** 큐에서 빼고 리셋 뒤 만든 항목은 남긴다. 아직 적용하지 않았으면 3절대로 그 계정의 그뚠 사본을 정리한다. 큐에서 뺀 이전 편집은 **어느 기기에서도 보내지 않는다**. 웹과 그뚠앱은 그것을 지우지 않고 보관했다가 사용자가 동의하면 지운다(4.2절, 그뚠뎃 3절과 같은 기준). 웹은 `holdForResetGuard`(`geuttunLocalData.holdForReset`), 그뚠앱은 `PendingAction.resetGen`·`WidgetStore.dropBeforeReset`(보관), 서버 쓰기 트랜잭션 안 비교(`ResetGuard`).
- 기기는 계정별로 마지막으로 적용한 세대(`lastGeuttunResetAt`, 없으면 null)를 저장한다. 판단은 웹(`src/app/propig/_lib/geuttunResetGuard.ts` `resetDecision`)·Android(`WidgetStore.applyGeuttunReset`)와 같다:

  | 서버 `resetAt` | 저장한 세대 | 이 계정의 대기 작업 | 할 일 |
  | --- | --- | --- | --- |
  | 없음 | — | — | 평소대로 |
  | 있음 | 같거나 더 새로움 | — | 평소대로 |
  | 있음 | 더 오래됨 | 있거나 없음 | **대기 작업은 올리지 않는다**(큐에서 빼서 보관, 3절·4.2절), 세대 기록 |
  | 있음 | 없음(처음 봄) | 없음 | 세대만 기록 |
  | 있음 | 없음(처음 봄) | 있음 | 리셋 전후를 구별할 수 없으므로 **올리지 않는다**(보관), 세대 기록 |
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
- **웹·그뚠앱도 같은 동의 기준을 쓴다**(4.2절, Codex 재검토 반영). 새 세대는 두 가지에만 쓴다: 이전 편집의 전송을 바로 막고, **서버 데이터의 사본인 표시용 캐시**를 묻지 않고 새로 받는다. **이 기기에서만 복구할 수 있는 것**(보내지 못한 편집, 충돌·복구 사본, 초안, 관심 종목 연결 키, 휴대폰의 보내지 못한 위젯 작업)은 어떤 화면도 읽거나 올리지 않는 곳에 보관하고, 그 계정의 그뚠 질문에 [지우기]로 답할 때만 지운다. 보관할 것이 없으면 묻지 않고 “그뚠 사본 새로 고침”만 한 번 알린다. #177이 리셋 전 대기 편집을 버리던 동작도 “보내지 않고 보관”으로 바꿨다.

## 4. 그뚠웹·그뚠앱(웹·Android)

| 상황 | 동작 | 코드 |
| --- | --- | --- |
| 이 휴대폰에서 삭제(앱 안 웹 화면 `/propig/account-deletion`) | 삭제가 끝나면 화면이 “이 휴대폰의 위젯 캐시, 보내지 못한 작업, 기기 ID, 앱 화면 저장 데이터를 지울까요?”를 묻는다. [지우기]면 `DashboardWidget.forgetAccount({uid})` → `GeuttunWidgets.forgetAccount`가 4.1 목록을 지우고 위젯을 다시 그린 뒤, 웹 저장소도 지운다. 계정 삭제면 이어서 네이티브·웹 로그아웃 | `src/app/propig/account-deletion/AccountDeletion.tsx`, `android/.../GeuttunWidgets.kt`, `WidgetStore.forgetAccount`, `DeviceIdentity.forget` |
| 앱 안 진입점 | 계정 메뉴의 ‘계정 삭제’, 앱 아이콘을 길게 누르면 나오는 ‘계정 삭제’ 바로가기(`MainActivity.OPEN_ACCOUNT_DELETION`) | `ProfileButton.tsx`, `res/xml/shortcuts.xml` |
| 다른 브라우저·다른 Android 휴대폰(전체 삭제) | 4.2절: 2.1 신호로 알아채면 그 계정의 업로드·푸시 재등록을 바로 멈추고, 남은 사본을 지울지 묻는다. [지우기]면 위 줄과 같은 정리(`forgetAccount` + 웹 저장소). 세션이 끝날 때 로그아웃 처리(`setAccount(null)`)는 위젯 캐시와 위젯별 선택을 비우지만, **보내지 못한 위젯 작업은 그 uid에 묶어 남긴다**(그 계정의 정리 동의 때만 지운다) | `deviceAccountWatch.ts`, `accountGoneSignal.ts`, `deletedAccounts.ts`, `clearDeletedAccountData`, `AccountGone.kt` |
| 다른 브라우저·다른 Android 휴대폰(그뚠만) | 대기 쓰기를 보내기 직전과 앱을 열 때·로그인·위젯 새로 고침 때 2.2 세대를 읽는다. 리셋 전 표시용 캐시·요청 기록·원격 설정 사본은 묻지 않고 새로 받고, 리셋 전 대기 쓰기와 기기에만 있는 기록은 보내지 않고 보관한 뒤 묻는다(4.2절). 세대를 못 읽으면 보내지 않고 재시도 | `WidgetRepository.flush`·`refresh`, `WidgetStore.applyGeuttunReset`, `applyGeuttunResetOnOpen` |
| 이전 앱 버전 | `forgetAccount`가 없어 호출이 거부된다. 화면은 “이 앱 버전은 위젯 데이터 정리를 지원하지 않습니다”를 보여 주고, 로그아웃이 위젯 캐시를 지운다 | `forgetMobileAccountData` |

### 4.1 Android에서 지우는 것 (`GeuttunWidgets.forgetAccount`)

- `dashboard-today`의 확인된 계정·세션(그 계정이 현재 계정일 때) → 이어서 위젯 캐시(`geuttun-widget-cache`), 대기열(`geuttun-widget-queue`), 위젯별 계정 선택(습관·메모·관심 종목 숨김)
- `geuttun-widget-config`의 그 계정 요청 기록(`journal.*`), 원격 설정 사본(`remote.device.<uid>`, `remote.account.<uid>`), 그 계정이 웹에서 정한 위젯 테마 덮어쓰기
- `geuttun-device`의 기기 ID(`id.<uid>`), 푸시·동기화 기록(`push.<uid>`, `sync.<uid>`)
- FCM 등록 토큰(`deleteToken`, 응답을 최대 5초 기다린다. 토큰은 설치 단위라 다음 로그인 때 새로 등록된다)
- 남기는 것: 위젯의 불투명도·표시 항목·로컬 테마(계정 데이터가 아님), 다른 계정의 기록
- 삭제 표시(`geuttun-device`의 `gone.<uid>`, 4.2절)와 그 계정에 묶어 보관한 위젯 작업(`geuttun-widget-queue`의 `held`)도 함께 지운다

### 4.2 다른 기기에서 삭제된 경우 (웹·Android)

삭제를 실행하지 않은 브라우저와 휴대폰의 처리다. 이 기기에는 아직 그 계정의 사본과(웹) 세션 기록, (휴대폰) 위젯 캐시·대기열·요청 기록·원격 설정 사본·기기 ID·FCM 토큰이 있다.

**알아채기 — 계정 전체 삭제**

- 판단은 2.1절과 같다. `USER_NOT_FOUND`이거나, `TOKEN_EXPIRED`·`INVALID_REFRESH_TOKEN` 뒤 아직 유효한 마지막 ID 토큰으로 `accounts:lookup`이 `USER_NOT_FOUND`일 때만 삭제다(`accountGoneSignal.ts`). 네트워크 오류, 5xx, 그 밖의 400은 삭제로 보지 않고 페이지가 열려 있는 동안 30초·2분·10분·30분 뒤와 온라인으로 돌아올 때 다시 묻는다. `USER_DISABLED`는 아무것도 지우지 않는다.
- 웹: Firebase SDK는 세션을 복원하거나 갱신하다 실패하면 이유를 알려 주지 않고 로그아웃한다(`USER_NOT_FOUND`와 `TOKEN_EXPIRED`가 같은 오류 코드). 그래서 (1) 이 브라우저가 로그아웃하지 않았는데 세션이 끝나면 끝난 사용자 객체의 토큰으로, (2) 앱을 열 때 SDK가 지우기 전에 읽어 둔 저장된 세션(`sessionSnapshot.ts`, 메모리에만 둔다)으로 위 두 Auth 주소에 직접 묻는다. 이 기기의 삭제 화면이 끝낸 로그아웃(`logoutAccount`)은 이미 물었으므로 다시 묻지 않는다.
- Android 네이티브: 위젯 쓰기 보내기(flush)·새로 고침·푸시 등록 직전에 네이티브 세션의 ID 토큰을 확인한다(`AccountWatch.usable`, 토큰이 유효하면 요청 없음). `ERROR_USER_NOT_FOUND`면 삭제로 기록한다. 앱의 웹 화면이 알아채면 `DashboardWidget.markAccountDeleted`로 알려 준다.
- 로그인 상태가 이미 끝난 채로 열어도(같은 페이지에 세션 기록이 없어도) 한 번 기록한 질문(`geuttun-deleted-accounts:v1`, 휴대폰은 `gone.<uid>`)은 다시 연 뒤에도 남는다.

**바로 하는 일(묻지 않음)**: 휴대폰은 삭제 표시가 있는 계정에 대해 위젯 쓰기, 새로 고침, 기기·위젯 사본 등록, 관제탑 결과 보고, FCM 등록을 하지 않는다(`WidgetGraph.uid`가 그 계정을 돌려주지 않는다). 그 계정의 대기 쓰기는 보내지도 버리지도 않고 답을 기다린다. 웹 세션이 끝나 `setAccount(null)`이 불리거나 다른 계정이 로그인해도(`setOwner`) 보내지 못한 위젯 작업은 지우지 않고 그 uid에 묶어 보관한다(`WidgetStore` held: 로그아웃·전환으로 빠진 것은 같은 계정이 다시 로그인하면 큐로 돌아가고, 리셋 전 것은 돌아가지 않는다). 웹은 세션이 끝나 쓸 수 있는 것이 없다.

**묻기**: 화면 아래 카드 “삭제된 계정의 데이터가 이 브라우저(이 휴대폰)에 남아 있습니다”. 지우는 것(메모·할 일·습관 사본과 초안, 화면 설정, 관심 종목 연결 정보, 휴대폰은 위젯 캐시·보내지 못한 작업·기기 ID·푸시 등록)과 남는 것(다른 계정, 로그인하지 않은 상태의 기록, 기기 공용 설정)을 적는다. 브라우저는 그 계정의 localStorage 키나 IndexedDB 레코드(할 일 저널, 시세 연결, 보관한 사본)가 남아 있을 때 묻고, 저장소를 읽을 수 없으면 질문을 지우지 않고 남긴다. 다른 탭이나 삭제 화면이 이미 모두 지웠을 때만 묻지 않는다. 휴대폰은 네이티브 데이터를 웹에서 볼 수 없어 항상 묻는다.

- [지우기]: `clearDeletedAccountData` — #177의 동의 기록(`geuttun-local-cleanup:v1:<동의 ID>`)을 먼저 남기고 `forgetMobileAccountData`(4.1) + `clearLocalAccountData('account')`. 탭이 닫히거나 앱이 죽으면 다음 시작 때 `resumeLocalCleanup`이 마친다. 그 계정이 지금 로그인돼 있으면 삭제가 아니었으므로 하지 않는다.
- [남겨 두기]: 사본은 쓰이지 않은 채 남고 **30일 뒤 다음 시작 때 다시 묻는다**(`ASK_AGAIN_MS`). 같은 계정을 다시 알아채도 30일을 앞당기지 않는다.

**그뚠 데이터만 지운 경우**: 웹은 앱을 열 때·로그인할 때·10분 넘게 떠났다가 탭으로 돌아올 때, 휴대폰은 위젯 새로 고침과 보내기 직전에 표시 문서를 읽는다. 적용한 세대보다 새 리셋이면(처음 보는 리셋 포함) 그 계정의 사본을 세 가지로 나눈다(`holdForReset`, `WidgetStore.applyGeuttunReset`).

| 구분 | 웹 | 휴대폰 | 처리 |
| --- | --- | --- | --- |
| 서버 데이터의 표시용 캐시 | 할 일 위젯 캐시(`geuttun-todo:v1:`), 대시보드 앱 목록, 메모 태그 색, 계산기 사본, 보내지 않은 것이 없는 메모 저널 행, 비어 있는 스티커 메모 저장소 | 리셋 전에 읽은 위젯 캐시, 원격 설정 사본, 요청 기록 | **묻지 않고** 지우고 다음 읽기로 새로 받는다 |
| 이 기기에서만 복구할 수 있는 것 | 스티커 메모 저장소(빈 서버로 다시 가져오는 경로가 있어 제자리에 두지 않는다)와 복구 사본, 메모 초안, 보내지 못했거나 충돌한 메모 저널 행, 보내지 못한 할 일 저널(IndexedDB), 관심 종목 연결 키(IndexedDB) | 리셋 전 대기 쓰기 | 화면과 업로드가 읽지 않는 곳에 **보관**(`geuttun-held:v1:<uid>:<resetAt>:…`, IndexedDB `held:v1:<resetAt>:…`, 큐의 `held`). **절대 올리지 않는다**. 그뚠 질문 카드(“그뚠 데이터를 지우기 전의 기록이 이 브라우저(휴대폰)에 남아 있습니다”)로 묻는다 |
| 서버 데이터가 아닌 것 | 낙서장, 스마트 메모 보기 설정, Android 기기 ID | 위젯 투명도·표시 항목·로컬 테마 | 그대로 둔다 |

- [지우기]: 보관한 것만 지운다(`clearHeld`, 휴대폰 `clearHeldWork`). 리셋 뒤에 만든 기록과 로그인은 그대로다. 실패하면 질문을 남긴다.
- [남겨 두기]: 보관한 채 30일 뒤 다시 묻는다. 보관한 것은 다시 큐로 돌아가지 않는다.
- 보관할 것이 없으면 묻지 않고 “그뚠 사본 새로 고침”을 한 번 알린다. 표시 문서를 못 읽으면 아무것도 바꾸지 않는다. 같은 계정이 전체 삭제되면 전체 삭제 질문이 그뚠 질문을 대신한다.

**모든 웹 쓰기의 세대 확인**(Codex 재검토 cfe87bc 반영):

- 앱의 `firebase/firestore`는 `src/lib/geuttunFirestore.ts`다(next.config.ts의 Turbopack·webpack 별칭). 그뚠 경로(`users/{uid}/<그뚠 컬렉션>/…`, `users/{uid}`의 그뚠 필드)에 쓰는 모든 `setDoc`·`updateDoc`·`addDoc`·`deleteDoc`·배치·트랜잭션은 먼저 **화면 세대 울타리**(`geuttunWriteGuard`)를 지난다. 한 화면은 그 계정이 로그인한 순간의 세대로 데이터를 불러온 것으로 보고, 그보다 새 리셋을 알면(이 탭이 적용, 다른 탭이 적용, 표시 문서 실시간 구독) 그 계정의 그뚠 쓰기를 거부한다. 새로 고친 화면은 새 세대로 다시 시작한다.
- 트랜잭션이 그뚠 문서를 처음 읽을 때 같은 트랜잭션에서 그 계정의 표시 문서도 읽어, 화면 세대보다 새 리셋이면 커밋하지 않는다(서버의 답으로 판단). 계산기와 스티커 메모 본문 저장은 표시 문서를 직접 읽는다.
- 그 화면에서 큐에 넣는 편집은 화면 세대로 고정되어 보내지지 않고, 기기에만 남는 사본(스티커 메모 저장소·복구본, 계산기 사본)은 보관 키에 쓴다(`setDeviceLocal`).
- 오프라인으로 쌓인 Firestore 자체 대기열(SDK 내부)은 울타리를 지난 뒤 SDK가 알아서 보낸다. 그 쓰기는 큐에 넣을 때의 세대를 싣고 가므로, 그 사이 다른 기기에서 리셋했으면 서버 규칙이 거절한다(아래 ‘서버의 세대 확인’).
- `scripts/verify-geuttun-write-guard.mjs`(CI)가 별칭, 래퍼의 쓰기 함수 교체, 실제 SDK·lite SDK·REST를 직접 쓰는 파일이 없음, 그뚠 컬렉션 목록이 카탈로그와 같음, 그리고 세대 필드(아래)가 빠진 쓰기가 없음을 검사한다.

**서버의 세대 확인**(규칙 `geuttunGenCurrent`, 출시 전 별도 PR로 남겼던 틈):

- **필드**: 그뚠 쓰기는 두 필드를 함께 싣는다. `geuttunGen`은 이 쓰기의 데이터가 기준으로 삼은 리셋 세대(표시 문서의 `resetAt`, 밀리초 정수, 리셋 전이면 0)이고, `geuttunGenAt`은 이 쓰기의 서버 시각(`serverTimestamp()`, REST는 `REQUEST_TIME` 변환)이다. 규칙은 그 계정에 표시 문서가 있으면 `geuttunGenAt == request.time`이고 `geuttunGen == resetAt.toMillis()`인 쓰기만 받는다. `geuttunGenAt`이 이 요청의 시각이어야 하므로, 필드를 싣지 않은 부분 업데이트가 문서에 남은 현재 세대를 이어받아 통과하지 못하고 ‘필드 없는 쓰기’로 분류된다(아래 구버전 표).
- **웹**: 래퍼가 해당 쓰기마다 붙인다(`setDoc`·merge·`mergeFields`(필드 이름도 추가), 변환기(`withConverter`)를 적용한 뒤, `updateDoc`의 객체와 필드 목록 형식, `addDoc`, 배치, 트랜잭션). 값은 화면 세대(울타리가 켜진 화면) 또는 이 브라우저가 적용한 세대(그뚠뎃 문서 화면, 울타리 꺼짐). SDK 대기열의 쓰기가 리셋 뒤에 도착하면 `permission-denied`로 거절되고 SDK가 로컬 반영을 되돌린다.
- **그뚠앱**: 위젯 쓰기(`FirestoreWidgetSource`)가 대기 작업에 고정된 세대(`ResetGuard.pinned`, 없으면 0)를 싣는다. 이 쓰기는 모두 트랜잭션이라 SDK 오프라인 대기열에 들어가지 않지만 같은 계약을 쓴다. 기기 등록·푸시 토큰은 아래 표대로 세대를 확인하지 않는다.
- **그뚠뎃**: 아직 싣지 않는다. 그뚠뎃 쓰기는 REST 트랜잭션 안에서 이미 세대를 비교하므로(2.2절) SDK 대기열 틈은 없지만, 규칙을 엄격하게(아래 `geuttunGenRequired()`) 켜려면 필드가 필요하다. 넘길 내용은 아래 ‘그뚠뎃(Codex)에 넘길 것’.
- **Admin SDK**(Functions)는 규칙을 거치지 않는다. 서버 자신의 쓰기(삭제, 시세 연결 상태, 메모 알림, 푸시 대기열)라 기기 대기열의 재생이 아니다.

| 경로 | 문서 ID | 생성·업데이트 | 삭제 | 옛 삭제가 리셋 뒤 문서를 지울 수 있나 |
| --- | --- | --- | --- | --- |
| `habitTracker` | `workspace`(고정) | 잠금 + 세대 | 잠금 | 없음: 웹·그뚠앱·그뚠뎃 모두 필드 업데이트만 하고 문서를 지우지 않는다 |
| `todoListTasks`, `todoListCategories` | 무작위(`addDoc`, UUID, 그뚠뎃 GUID) | 잠금 + 세대 | 잠금 | 없음: 옛 삭제가 가리키는 ID는 리셋이 이미 지웠고 무작위라 다시 생기지 않는다(옛 생성은 세대로 거절) |
| `todoWidgetSync` | 그뚠뎃 커서·수신 기록 | 잠금 + 세대 | 잠금 | 없음: 지우는 클라이언트가 없다 |
| `stickyNotes` | 무작위(`randomUUID`). 리셋을 건너 사본으로 다시 쓸 때(지운 뒤 리셋이 있었던 되돌리기, 리셋 뒤 빈 서버로 가져오기)는 세대 ID(`rewriteId`·`generationId`: `<원래 ID에서 앞 세대의 _r<n>을 뗀 것>_r<G>`, 1–128자 `A–Z a–z 0–9 _ -`로 그뚠뎃 `MemoWindowTarget.IsValidId`가 받는 형식) | 잠금 + 세대 | 잠금 | 없음: 되돌리기와 가져오기는 원래 ID를 다시 썼다(Codex 검토). 같은 세대 안의 되돌리기(지운 세대 = 지금 세대)는 원래 ID를 그대로 써서 그뚠앱 메모 위젯처럼 ID를 기억하는 기기가 복원본을 찾는다. 리셋을 건너면 그 세대의 ID로 다시 쓰므로 리셋 전 ID가 다시 생기지 않는다(`_r<G>`로 끝나는 ID는 세대 G에서만 만든다). 가져오기는 사본의 세대를 모르므로 리셋 뒤에는 늘 세대 ID를 쓰고, 같은 세대에서 다시 쓰면 같은 ID라 두 탭이 같은 사본을 가져와도 문서는 하나다. 리셋 전에는 ID가 그대로다. ‘기존 문서의 세대가 현재일 때만 삭제 허용’은 쓰지 않았다: 리셋 뒤 원래 ID로 되살린 메모도 현재 세대를 달고 있어 옛 삭제를 구별하지 못한다 |
| `geuttunWidgetReceipts` | 작업 ID(무작위) | 잠금 + 세대 | 잠금 | 없음: 지우는 클라이언트가 없다 |
| `pcWidgetSettings` | `weather`(고정) | 잠금 + 세대 | 잠금 | 없음: 지우는 클라이언트가 없다 |
| `pcWidgetDevices` | 그뚠뎃 기기 GUID(고정) | 잠금 + 세대 | 잠금 | 없음: 그뚠뎃 REST만 지우고(표본이 없을 때), REST는 SDK 대기열이 없으며 자기 트랜잭션에서 세대를 비교한다 |
| `bucketListItems`, `bucketListCategories` | 무작위(`addDoc`) | 잠금 + 세대 | 잠금 | 없음: 무작위 ID |
| `propigStore`, `propigCalculator` | 고정(앱 등록·`marketView`·대시보드 설정, `workspace`) | 잠금 + 세대 | 잠금 | 없음: 지우는 클라이언트가 없다 |
| `users/{uid}`의 그뚠 필드(`stickyNotesTagColors`) | 사용자 문서 | 그 필드가 바뀔 때 잠금 + 세대. 세대 필드 자체도 그뚠 필드(`GEUTTUN_USER_ROOT_FIELDS`)라 리셋이 함께 지운다 | 필드 지우기는 업데이트라 세대 확인 | 해당 없음 |
| `geuttunSettings` | `theme`(고정) | 잠금 + 세대(허용 키에 두 필드 추가) | 잠금 | 없음: 지우는 클라이언트가 없다 |
| `geuttunPresets/{id}`, `…/widgets/{n}` | 무작위 조합 ID | 잠금 + 세대(허용 키에 두 필드 추가) | 잠금 | 없음: 무작위 조합 ID, 위젯은 그 조합과 함께만 지운다 |
| `devices/**`(기기·위젯 사본·화면·관제탑 요청·슬롯), `pushTargets` | 기기 ID(고정) | 잠금만(세대 확인 안 함) | 기기 하위는 잠금 없음(기존), `pushTargets`는 잠금 | 아래 ‘기기 경로의 예외’ |
| `memoNotifications` | 서버가 만든 ID | 서버가 만들고 클라이언트는 `readAt`만 | 클라이언트 불가 | 해당 없음 |
| `marketAccount`, `accountState` | — | 클라이언트 쓰기 없음 | — | 해당 없음 |

- **기기 경로의 예외**(세대를 확인하지 않는 쓰기와 삭제): ① 기기 자신의 등록(그뚠앱 `DeviceRegistry` 배치: 기기 문서와 위젯 사본의 생성·업데이트·사라진 사본 삭제, 그뚠뎃 REST의 기기·위젯·화면, 앱 셸의 `geuttunAndroidDevice`), ② 그뚠앱 `PushRegistration`의 `pushTargets` 쓰기와 로그아웃 때 삭제, ③ 관제탑 요청·슬롯(웹·기기 모두 온라인 트랜잭션), ④ 웹의 기기 이름 바꾸기(`updateDoc`)와 기기 제거(`removeDevice` 배치). 사용자 내용(메모 본문 등)은 허용 키 목록으로 들어오지 못하고, 관제탑 규칙은 `getAfter`로 이미 표현식 한도에 가깝다. **이전 세대의 삭제**: 웹의 기기 제거(`removeDevice`)는 먼저 서버에서 기기 등록을 읽어(`getDocFromServer`) 기기 화면이 보여 준 등록(`createdAt`)과 같은지 확인한 뒤에야 하위 목록을 서버에서 읽고(`getDocsFromServer`), 모든 삭제를 트랜잭션으로 보낸다. 등록과 목록을 동시에 읽으면 목록은 예전 등록에서, 등록은 재등록 뒤에서 읽혀 새 등록의 같은 ID 위젯 사본을 지울 수 있었다(Codex 검토). 트랜잭션은 온라인에서만 커밋되므로 읽기 전이든 읽은 뒤든 연결이 끊기면 아무것도 큐에 남지 않는다. 각 트랜잭션은 먼저 기기 문서를 읽어 처음 읽은 등록(`createdAt`)과 같을 때만 지우므로, 그 사이 기기가 다시 등록했으면(리셋 뒤 재등록 포함) `DeviceRegistrationChanged`로 멈추고 새 항목은 남는다. 같은 트랜잭션에서 래퍼가 표시 문서를 읽어 화면 세대보다 새 리셋이면 거절한다(관리자는 표시를 읽을 수 없어 이 확인만 건너뛴다). 이름 바꾸기의 재생은 사용자가 정한 이름을 늦게 쓰는 것뿐이다. 트랜잭션(관제탑)은 오프라인 큐에 들어가지 않는다. **리셋 뒤 다시 등록**: 리셋은 `devices/{id}`와 `pushTargets/{id}`를 지운다. 그뚠앱은 같은 토큰·기기 서명이면 등록을 최대 7일(`RESEND_MS`)·재동기화 간격 동안 건너뛰므로, 리셋을 적용할 때(`WidgetStore.applyGeuttunReset`) 그 계정의 등록 기록(`push.`, `sync.`)을 지우고 바로 다시 등록한다(`WidgetGraph.reregister` → `WidgetWork.account`). 기기 ID는 그대로다. 그뚠뎃은 리셋을 적용한 뒤 기기 등록을 다시 쓰는지 A7d에서 확인한다(아래 넘길 것).
- **삭제는 세대를 볼 수 없다.** 삭제 요청은 데이터를 싣지 못하고, 리셋 뒤에 있는 문서는 모두 리셋 뒤에 쓰인 것이라 `resource.data`로도 옛 삭제와 새 삭제를 구별하지 못한다. 그래서 삭제는 잠금만 확인하고, 위험은 문서 ID로 막는다(표의 마지막 열). 고정 ID 문서를 지우는 코드가 새로 생기면 그 경로는 세대를 문서 ID나 상위 경로에 넣거나, 같은 커밋에 쓰는 토큰 문서를 `getAfter`로 확인하게 바꾼 뒤 넣는다.

| 쓰기 | 리셋한 적 없는 계정(표시 없음) | 리셋한 계정, `geuttunGenRequired()` = `false`(지금 규칙) | 리셋한 계정, `true`(A1에서 배포) |
| --- | --- | --- | --- |
| 필드 있음, 현재 세대 | 허용 | 허용 | 허용 |
| 필드 있음, 옛 세대 또는 0 | 허용(비교할 표시가 없다) | **거절** | **거절** |
| 필드 없음(이전 그뚠뎃, 이 변경 전 웹 탭, 지금 그뚠뎃) | 허용 | 허용 | **거절** |
| 삭제 중 잠금 | 거절 | 거절 | 거절 |

- **구버전 처리 근거**: 리셋한 적 없는 계정에는 되살릴 지운 데이터가 없으니 어떤 버전이든 계속 쓴다(위젯이 멈추지 않는다). 리셋한 계정에서 필드 없이 쓰는 앱은 리셋을 모르거나(이전 그뚠뎃 설치본, #184 이전 웹 탭) 세대를 서버에 알리지 않는 앱이다. 앞의 둘은 지운 데이터를 다시 올릴 수 있으므로 A1부터 거절한다. 그 사용자의 이전 그뚠뎃은 업데이트할 때까지 그뚠 쓰기가 `PERMISSION_DENIED`로 멈추고(2.3절대로 재시도 대기), 업데이트하면 다시 쓴다. 그뚠앱은 공개 출시(A9) 전이라 공개된 구버전이 없다. 내부 테스트판은 업데이트한다.
- **출시 순서**: (1) 이 변경(develop): 규칙은 필드를 실은 쓰기의 세대를 확인하고 필드 없는 쓰기는 받는다. 웹·그뚠앱은 필드를 싣는다. 이것만으로 웹 SDK 대기열 틈은 닫힌다. (2) 그뚠뎃이 필드를 싣고(아래, A7d와 함께) 같은 PR에서 `geuttunGenRequired()`를 `true`로 바꾼다. Windows 에뮬레이터 검사(`Verify-AccountDeletionEmulator`)가 엄격한 규칙으로 통과해야 한다. (3) A1이 그 규칙을 배포한다. 표시 문서는 삭제 함수가 배포되는 A3 뒤에야 생기고 A1은 A3보다 먼저이므로, 표시가 있는 계정이 생길 때는 이미 엄격한 규칙과 새 Hosting이 있다. (2)가 A1까지 준비되지 않으면 A1은 `false`로 배포할 수 있지만, **‘그뚠 데이터만 지우기’를 공개하는 A3 전에** 그뚠뎃 업데이트 → `true` 전환 배포(따로 승인) → 콘솔에서 `true` 게시 확인을 끝낸다(점검표 A3 선행 조건, Codex 검토). `false`인 채로 리셋이 열리면 #193 전에 열린 웹 탭과 이미 쌓인 SDK 큐의 필드 없는 쓰기가 리셋 뒤에도 통과하기 때문이다(이 변경으로 닫히는 것은 필드를 싣는 새 웹·그뚠앱의 쓰기뿐이다).
- **규칙 읽기 비용**: 해당 경로에 쓰는 요청(커밋) 하나마다 표시 문서 읽기 1회가 늘어난다. `exists()`와 `get()`은 같은 문서라 한 번만 과금되고, 배치·트랜잭션의 여러 쓰기도 커밋당 한 번이다. 잠금 확인(`accountDeletionLocks/{uid}`)은 다른 문서라 그 1회와 합쳐지지 않는다(잠금 1회 + 표시 1회). 삭제, 세대를 확인하지 않는 경로, 다른 제품의 쓰기는 늘지 않는다. 표시를 잠금 문서에 합치면 추가가 없지만, 잠금 문서는 리셋이 끝나면 지워지고 소유자가 읽을 수 없어 기기가 세대를 읽는 문서로 쓸 수 없다.
- **그뚠뎃(Codex)에 넘길 것**: 아래 경로의 모든 생성·업데이트 write에 `geuttunGen`(그 대기 편집에 고정된 `resetAt` 밀리초, 없으면 0, `integerValue`)을 넣고, `updateMask`를 쓰면 `fieldPaths`에 `geuttunGen`을 더하고, `updateTransforms`에 `{ fieldPath: 'geuttunGenAt', setToServerValue: 'REQUEST_TIME' }`을 더한다. 경로: `todoListTasks`·`todoListCategories`·`todoWidgetSync`(`FirebaseHabits.Todos.cs`), `stickyNotes`(`FirebaseHabits.Memos.cs`), `habitTracker/workspace`·`pcWidgetDevices`(`FirebaseHabits.cs`, 삭제는 그대로), `pcWidgetSettings/weather`(`FirebaseHabits.Weather.cs`. 이미 `rest.Commit`으로 보내므로 기존 `updateMask`·`currentDocument` 조건을 그대로 두고 `fields`와 `updateMask`에 `geuttunGen`을, write에 `updateTransforms`(`geuttunGenAt` `REQUEST_TIME`)를 더한다. commit 콜백이 없을 때 쓰는 PATCH 경로가 운영에서 쓰이면 그 경로도 같은 commit으로 보낸다). `devices/**`는 바꾸지 않는다. 리셋을 적용한 뒤 기기 등록(`devices/{id}`)을 바로 다시 쓰는지 확인한다(리셋이 그 문서를 지운다). 그 뒤 `firestore.rules`의 `geuttunGenRequired()`를 `true`로 바꾸고, 리셋 뒤 재개(`resume`) 단계의 새 세대 쓰기가 통과하고 리셋 전 대기 편집이 서버에서도 거절되는지 Windows 에뮬레이터 검사로 확인한다.
- **검사(Codex 검토 반영)**: 메모 되돌리기는 같은 세대에서 원래 ID를, 리셋을 건너면 세대 ID를 쓰고, 가져오기는 리셋 뒤 세대 ID를 쓰며 모든 ID가 그뚠뎃 ID 검사(소스와 대조)를 통과한다(`verify-sticky-note-lifecycle.mjs`), 웹 기기 제거가 읽기 전·후 어느 쪽에서 연결이 끊겨도 아무것도 큐에 넣지 않고 다시 등록한 기기를 지우지 않는다(`verify-geuttun-write-guard.mjs`, 에뮬레이터의 실제 SDK로 소유자·관리자·재등록·낡은 화면: `verify-geuttun-reset-generation-emulator.mjs`), 그뚠앱이 리셋을 적용하면 등록 기록을 지우고 한 번 다시 등록한다(`OtherDeviceDeletionTest.aResetMakesThePushTargetAndDeviceEntryBeWrittenAgain`). 셋 다 고치기 전 코드에서 실패한다.
- **검사**: `scripts/verify-geuttun-reset-generation-emulator.mjs`(CI는 `verify-account-deletion-emulator.mjs`의 마지막 그룹으로 실행). 경로마다 생성·업데이트·삭제 × 현재 세대·옛 세대·0·필드 없음·잠금(웹 SDK), 같은 표를 `geuttunGenRequired()` 켠 규칙과 이 변경 전 규칙(세대 확인 제거, 옛 세대가 통과해 표가 실패함)으로, REST 커밋과 Admin SDK, 그리고 앱의 실제 래퍼로 오프라인 대기열에 쌓은 쓰기가 다른 기기의 실제 그뚠 지우기 뒤 다시 온라인이 되면 거절되고(이 변경 전 규칙에서는 지운 메모가 되살아나고 새 계산기 기록을 덮어씀) 리셋 뒤 화면의 새 쓰기는 통과하는지 본다.

**보관과 질문의 실패 처리**: 보관은 사본을 쓰고 확인한 뒤 원본을 지우며(IndexedDB는 한 트랜잭션), 실패하면 세대를 기록하지 않고 다음 시작에 다시 한다. 보관본은 **누구의 것인지를 키 문자열이 아니라 기록의 필드로** 남긴다(Firebase uid에는 `~2`, `:`, `/` 같은 문자가 들어갈 수 있고 한 uid가 다른 uid로 시작할 수 있어, 키를 잘라 읽으면 다른 계정으로 오인한다). localStorage는 `geuttun-held:v2:<내용 해시>` = `{ uid, resetAt, key(원래 키), value }`, IndexedDB는 같은 저장소의 `held:v2:<무작위>` = `{ uid, resetAt, key, copy(보관본 번호), record }`이다. 내용 해시 키라 같은 사본을 다시 보관하면 같은 키에 한 번만 남고, 다른 사본(여러 낡은 탭의 사본, 같은 리셋의 늦은 할 일 저널)은 서로 덮어쓰지 않는다. 집계·질문·[지우기]·[남겨 두기]·계정 정리는 모두 이 필드로 소유자를 판단한다. v2만 읽는다. 이 PR의 출시되지 않은 이전 빌드(첫 형식 ef37168, develop·main에 들어간 적 없음)가 쓴 v1 키(`geuttun-held:v1:…`, `held:v1:…`)는 소유자를 확정할 수 없어(이전 빌드의 `abc` 두 번째 사본과 `abc~2` 계정의 첫 사본은 키와 값이 같을 수 있다) 그대로 두고, 어떤 계정의 집계·질문·[지우기]·계정 정리에도 쓰지 않는다. 질문 기록의 키도 두 범위 모두 접두사(`account:`, `geuttun:`)를 붙여, `geuttun:x`라는 계정이 `x`의 그뚠 질문과 섞이지 않는다. 질문은 시작·복귀마다 실제 보관 목록(`heldInventory`, 휴대폰 `heldWork`)으로 다시 만들고(`settleQuestions`), 저장소나 휴대폰을 읽지 못하면 질문을 지우지 않는다. 질문 지우기는 읽은 판과 같을 때만 한다(비교 후 삭제). [지우기]와 [남겨 두기]는 화면에 보인 질문의 세대에만 적용되고(`clearHeld(uid, upTo)`, Android `clearHeldWork({uid, upTo})`), 더 새 리셋의 보관분은 새 질문이 된다. Android는 활성 큐와 보관 목록을 한 번의 commit으로 바꾸고, 실패를 호출자에게 돌려주며(아무것도 보내지 않음), 재시도는 작업 ID로 중복을 건너뛴다.

**한계**: 웹이 세션 기록을 읽기 전에 SDK가 지우면(드묾) 그 시작에서는 알아채지 못한다. 세션 기록이 없는 오래된 로그아웃 상태(삭제 전에 이미 로그아웃한 브라우저)는 물을 근거가 없어 묻지 않는다(브라우저의 사이트 데이터 삭제로 지운다). 웹의 재시도는 페이지가 열려 있는 동안만 한다. 휴대폰의 네이티브 확인은 ID 토큰이 만료될 때(최대 1시간) 알아챈다. 그 사이 올라간 쓰기는 서버 정리(2.1절 ‘지연’)가 지운다.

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
