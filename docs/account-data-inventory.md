# 사용자에 연결된 데이터 목록과 계정 삭제 시 처리 제안

계정 삭제(Play 정책 필수, 출시 점검표 A7)의 범위를 정하기 위한 목록이다. **운영 데이터는 읽지 않았다.** 코드(`src/**`, `functions/src/**`, `apps/habit-windows/**`, `android/**`), `firestore.rules`, `storage.rules`, `docs/**`만 근거로 했다.

**구현 상태(2026-12-03).** 오너 결정(2026-12-03)을 반영해 구현했다: `docs/account-deletion.md`(서버·화면·검증), `docs/account-deletion-device-contract.md`(기기). 삭제·익명화 대상의 정본은 `functions/src/shared/accountDeletionCatalog.ts`와 `functions/src/accountDeletion.ts`이며 아래 표의 ‘제안’ 열은 **구현된 처리**로 읽는다. 결정 요약: 계정 전체 삭제와 그뚠 데이터만 지우기 두 방식, 익명화 대체 값 uid → `deleted-user`·이메일·이름 → 비움, 보관 기간 활동 로그 1년·AI 비용 장부 5년·삭제 처리 기록 3년(uid 해시와 시각만), 기기 로컬 데이터는 사용자 확인 뒤 삭제, AI 제공자 위탁은 개인정보처리방침에 적음.

**개인정보처리방침과 대조(2026-12-04).** #177(앱 안 삭제·보관 기간), #184(다른 브라우저·휴대폰의 감지와 보관·30일 재질문), #185(그뚠뎃 감지와 확인 뒤 정리), #193(리셋 세대 필드), #173·#176(버킷리스트·‘오늘 습관’ 위젯 은퇴)이 들어온 `develop`(de2e00b) 코드에 맞췄다. 5절의 그뚠뎃 ‘오너 결정 대기’ 행은 #185 구현(`apps/habit-windows/WindowsAccountCleanup.cs`)으로 바꿨고, 삭제 감지 기록·보관본 행과 설치 제거 때 남는 파일(5-1절)을 더했다. `/propig/privacy`의 문장은 이 목록을 근거로 한다.

ProPig의 Firebase 계정은 corp·blog·shop·admin·ERP·스토리보드·영상·그뚠이 함께 쓴다. 그래서 두 가지를 나눠서 정한다.

- **공용 로그인 종료**: Firebase Authentication 사용자를 지우면 모든 ProPig 사이트와 그뚠뎃·그뚠앱의 로그인이 함께 끝난다(1절). 되돌릴 수 없다.
- **제품별 데이터 제거**: Firestore·Storage의 데이터는 제품마다 경로가 다르다(2~4절). 계정 전체 삭제라면 모두 지우고, 특정 제품만 그만 쓰는 경우라면 로그인은 남기고 그 제품의 경로만 지울 수 있다. 오너가 두 방식을 모두 제공하기로 정했다(2026-12-03). ‘그뚠 데이터만 지우기’의 범위는 2절 표에서 제품이 그뚠(습관·할 일·메모·버킷리스트·그뚠 관제탑·그뚠웹·PC 위젯)인 행과 3절의 `memoReminderJobs`, `marketAccountCredentials`, `geuttunWidgetPushQueue`, 데스크톱 로그인 기록이다(`GEUTTUN_USER_COLLECTIONS`).

Google Play는 앱 안에서 웹의 삭제 요청 화면으로 연결해도 된다고 안내한다. 그 화면은 요청할 수 있는 범위(계정 전체·데이터만), 처리 기간, 법령·회계 등으로 보관하는 예외를 알려야 한다. [Google Play 계정 삭제 요건](https://support.google.com/googleplay/android-developer/answer/13327111)

## 처리 방식

| 표시 | 뜻 |
| --- | --- |
| **삭제** | 계정 삭제와 함께 지운다 |
| **익명화** | 문서는 남기고 uid·이메일·이름처럼 사람을 가리키는 값만 지우거나 되돌릴 수 없는 값으로 바꾼다(통계·회계·감사용) |
| **법정 보관** | 법이 정한 기간 동안 보관한 뒤 지운다 |
| **만료** | 이미 짧은 수명이 있어 그대로 두면 사라진다 |
| **유지** | 개인 데이터가 아니거나 서비스 공용 콘텐츠다 |

**법정 보관 대상은 지금 코드에 없다.** 주문·결제·환불·청약 철회 기록(전자상거래법 5년·3년), 세금계산서 같은 거래 기록을 저장하는 컬렉션이나 결제 연동 코드가 없다(`toss`·`portone`·`iamport`·`stripe`·`orders`·`payments` 검색 결과는 소개 문구뿐). 유료 기능이 생기면 이 표에 더한다. 단, 아래 ‘AI 사용 비용 장부’는 회사 회계 자료라서 익명화 보관을 제안한다.

## 경로 대조 결과 (2026-12-02)

**방법.** `.github/workflows/account-data-inventory.yml`(수동 실행)이 GitHub Actions 러너에서 격리 에뮬레이터를 띄운다. 운영 프로젝트와 비밀값은 쓰지 않는다.

1. 기존 에뮬레이터 검사 10개와 서비스 실행 1개를 각각 자기 `demo-*` 프로젝트에서 돌린다. 서비스 실행(`scripts/inventory/exercise-services.mjs`)은 합성 사용자 하나가 실제 `src/services`의 할 일·버킷리스트·회사 프로젝트 보드 코드를 실행한다.
2. 실행이 끝날 때마다 `scripts/inventory/dump-emulator.mjs`가 남은 문서를 모두 읽는다. `users/` 아래 문서 ID를 사용자 ID로 보고, 그 ID가 경로나 필드 값에 든 문서를 나열한다. 값은 기록하지 않고 경로와 필드 이름만 남긴다.
3. `scripts/inventory/static-paths.mjs`가 `src`·`functions/src`·`apps/habit-windows`·`android`의 Firestore·Storage 경로를 정적으로 찾는다. 그뚠뎃(C#)은 REST 이름을 URL·사용자 루트 속성·지역 경로 변수·Listen 대상·컬렉션 상수로 조합하므로 `scripts/inventory/windows-paths.mjs`가 따로 추적하고 파일:줄 근거를 남긴다. 정적 항목마다 실제 DB를 붙인다(웹 `src/firebase/config.ts`, Next 서버 `src/lib/firebase-admin.ts`, Functions `functions/src/firestore.ts`, Android `FirestoreWidgetSource.DATABASE`, 그뚠뎃 REST URL은 모두 `pppp`, `admin.firestore()`를 쓰는 `src/agents`만 `(default)`). 경로 도우미(`devicesPath(uid)` 등)를 펼치고 참조 변수(`const device = doc(...)`)를 따라가 상위 경로까지 전체 경로로 만든다. 상위를 알 수 없는 상대 경로는 내지 않는다. `scripts/inventory/compare.mjs`는 **DB와 루트부터의 전체 경로가 모두 같을 때만** 일치로 본다(마지막 컬렉션 이름만 같은 경우는 불일치).
   - **전제: 프로젝트 표준 설정(`NEXT_PUBLIC_FIREBASE_DATABASE_ID=pppp`) 기준이다.** 웹 클라이언트(`src/firebase/config.ts`)와 Functions(`functions/src/firestore.ts`)는 `pppp`가 아니면 시작하지 않는다. Next 서버(`src/lib/firebase-admin.ts:290`)는 `getFirestore(admin.app(), process.env.NEXT_PUBLIC_FIREBASE_DATABASE_ID || "(default)")`라서 **이 값 없이 실행하면 `(default)`를 쓴다**(로컬 에뮬레이터 모드는 `:182`에서 `pppp`를 강제). 그러므로 ‘`src/agents`만 `(default)`’는 모든 환경에서 성립하는 사실이 아니라 이 설정에서의 판정이다. 이번 에뮬레이터 대조와 판정은 모두 확인한 `pppp` 설정 기준이다. 운영은 정적 내보내기라 브라우저 API를 Functions(`hostingApi`)가 처리하고, Functions는 `pppp`가 아니면 시작하지 않는다(`docs/deployment-boundary.md`). `src/lib/firebase-admin.ts`는 로컬 개발이나 Next 서버로 띄울 때만 쓰이므로 그 환경 값을 확인해야 한다.
4. **실패하면 멈춘다.** 검사·덤프·에뮬레이터의 종료 상태를 실행마다 따로 기록하고, 하나라도 0이 아니거나 덤프가 HTTP 오류를 받거나 필수 DB가 비었거나 실행에서 생긴 경로를 정적 스캔이 찾지 못하면 작업이 실패한다. 실패해도 보고서와 덤프는 산출물로 남는다.

결과는 실행 [46893351151](https://github.com/playzzin/propig/actions/runs/46893351151)(통과, DB·전체 경로 일치 기준과 대조 자체 검사 포함. 같은 결과의 이전 실행 [46888036510](https://github.com/playzzin/propig/actions/runs/46888036510))의 산출물 `account-data-inventory`(`report.md`, 실행별 덤프)에 있다. 11개 실행이 모두 통과했고, 사용자에 연결된 문서 218개가 23가지 경로로 나왔다. 실행에서 생긴 경로는 모두 정적 스캔과 맞았다.

실패를 일부러 넣은 확인 실행(임시 브랜치 `inventory-probe/*`, 병합하지 않음):

| 넣은 실패 | 실행 | 결과 |
| --- | --- | --- |
| 서비스 실행 한 단계에서 예외(`service-throw`) | [46888044779](https://github.com/playzzin/propig/actions/runs/46888044779) | 실패 — `services: check exited 1`. 산출물은 남음 |
| 한 실행의 덤프를 빈 포트로(`dump-port`) | [46888052748](https://github.com/playzzin/propig/actions/runs/46888052748) | 실패 — `habit-store-sync: pppp: fetch failed`, `dump exited 1`. 산출물은 남음 |

이전 실행 46881855687(22aaef9)은 실패를 흡수하는 구조였으므로 근거로 쓰지 않는다.

**실행으로 확인한 경로**(아래 표에서 ✔. 실제 덤프 기록이 있는 경로만): `users/{uid}`와 하위 `todoWidgetSync`(웹 `replayDesktopChange`), `bucketListCategories`, `bucketListItems`, `devices/{id}`(+`changeRequests`, `changeSlots`, `displays`, `widgets`), `geuttunPresets/{id}`(+`widgets/{index}`), `geuttunSettings`, `geuttunWidgetReceipts`, `habitTracker`, `memoNotifications`, `propigStore`, `pushTargets`, `stickyNotes`, `todoListCategories`, `todoListTasks`. 최상위 `geuttunWidgetPushQueue/{uid}`(문서 ID), `memoReminderJobs`(필드 `userId`), `corpProjectBoards`(필드 `updatedBy`, `updatedByEmail`).

**기존 목록과 다른 점**

- 처음 정적 스캔이 놓친 경로가 실행에서 3개 나왔다: `devices/{id}/changeSlots`, `devices/{id}/displays`, `geuttunPresets/{id}/widgets/{index}`. 호출부를 따라 전체 경로로 연결했다: `src/lib/geuttunChangeRequests.ts`의 `doc(db, ...devicePath(uid, deviceId), 'changeSlots', slotId)`, `src/lib/geuttunDevices.ts`의 `collection(db, ...devicesPath(uid), deviceId, 'displays')`와 `const device = doc(db, ...devicesPath(uid), deviceId)` 뒤의 `collection(device, 'changeSlots')`, `src/lib/geuttunPresets.ts`의 `const ref = doc(db, ...presetsPath(uid), presetId)` 뒤의 `doc(ref, 'widgets', String(index))`. 모두 `pppp`. 이 목록의 2절에는 이미 있었다.
- 대조 회귀 입력(`scripts/inventory/fixtures/`, `node scripts/inventory/selftest.mjs`): 정상 실행의 23개 경로는 통과(종료 0), `(default):users/{uid}/todoWidgetSync/{id}`(웹은 `pppp`에 씀)와 `pppp:users/{uid}/inventoryCannotMatch/{id}/widgets/{id}`(알려진 부모 없음)는 각각 실패(종료 1). 워크플로가 실행 전에 이 자체 검사를 먼저 돌린다.
- 처음 정적 스캔은 그뚠뎃의 Firestore 경로를 하나도 찾지 못했다. 아래 ‘그뚠뎃 경로’ 표로 보완했다.
- `habitTracker/workspace` 문서는 경로뿐 아니라 필드 `userId`에도 uid를 담는다. 처리는 그대로 **삭제**다.
- `corpProjectBoards`(회사 프로젝트 보드, 관리자 공용 콘텐츠)에 작성자 uid와 **이메일**이 남는 것을 실행으로 확인했다(3-1절).
- 에이전트 실험용 `src/agents/**` 외에 Functions 트리거용 최상위 `agent_jobs`, `sub_agent_jobs`가 있다(3-2절).
- 정적 스캔의 `users/{uid}/storyboards/{id}/audio|final|frames|images|references|videos`는 Firestore가 아니라 **Storage** 경로다(4절).
- Auth 계정을 만드는 검사는 없었다(검사들은 에뮬레이터 모의 토큰을 쓴다). Auth 항목은 코드로 확인했다.

**그뚠뎃 경로**(모두 `pppp`. 이번 실행은 Windows 앱을 돌리지 않았으므로 그뚠뎃 자체의 쓰기는 모두 코드로만 확인이다. 같은 경로를 웹 코드가 쓴 덤프 기록이 있으면 함께 적는다):

| 경로 | 근거(파일:줄) | 같은 경로의 덤프 기록 |
| --- | --- | --- |
| `users/{uid}/devices/{id}` | `apps/habit-windows/DeviceRegistry.cs:220`, `FirebaseHabits.Devices.cs:34` | 있음(웹·검사) |
| `users/{uid}/devices/{id}/widgets/{id}` | `DeviceRegistry.cs:256`, `:262`, `FirebaseHabits.Devices.cs:37` | 있음(웹·검사) |
| `users/{uid}/habitTracker/workspace` | `FirebaseHabits.cs:278` | 있음(웹·검사) |
| `users/{uid}/pcWidgetDevices/{기기 ID}` | `FirebaseHabits.cs:227` | **없음 — 코드로만 확인** |
| `users/{uid}/pcWidgetSettings/weather` | `FirebaseHabits.Weather.cs:25` | **없음 — 코드로만 확인** |
| `users/{uid}/stickyNotes/{id}` | `FirebaseHabits.Memos.cs:30`, `:101`, `FirebaseHabits.MemoListen.cs:49` | 있음(웹·검사) |
| `users/{uid}/todoListTasks/{id}`, `todoListCategories/{id}` | `FirebaseHabits.Todos.cs:93` | 있음(웹 서비스 실행) |
| `users/{uid}/todoWidgetSync/{client}` | `FirebaseHabits.Todos.cs:68`, `:94`, `:103` | 있음(웹 `replayDesktopChange`) |

`windows-sync` 검사는 웹 SDK로 Windows 본창 화면의 저장 함수를 재현하는 것이라 그뚠뎃의 REST 쓰기를 직접 확인하지 않는다. 그뚠뎃 자체 쓰기를 실행으로 확인하려면 Windows 러너에서 `apps/habit-windows/checks/Verify-TodoEmulator.mjs` 같은 왕복 검사를 같은 덤프와 함께 돌려야 한다(후속).

**코드로만 확인**(실행하지 못한 기능): 스토리보드, 영상 스튜디오, AI 생성·이모티콘 스튜디오, 제작 수신함, 북마크, 유튜브 분석, 계산기, ERP 홈 설정, 시세 계정 연결, 데스크톱 로그인 기록, 활동 기록, 관리자 콘텐츠(프로젝트 보드 제외), Storage 전체. 대부분 Functions(`hostingApi`)와 외부 AI 제공자를 거쳐서, 에뮬레이터에서 돌리려면 Functions 에뮬레이터와 제공자 모의 객체가 필요하다. 표에서 ✔가 없는 행이 여기에 해당한다.

## 1. Firebase Authentication

| 데이터 | 근거 | 제안 |
| --- | --- | --- |
| 계정(uid, 이메일, 표시 이름, 사진 URL, 로그인 제공자, 갱신 토큰). 이메일 가입·로그인의 **비밀번호**는 Firebase Authentication으로 보내 확인·보관하고(`src/contexts/AuthContext.tsx:222, 247`, Android 위젯 세션도 같은 값으로 로그인 `:85-93`) 앱의 DB에는 저장하지 않는다 | `src/contexts/AuthContext.tsx`, Google·이메일 로그인 | **삭제** — 마지막 단계에서 `auth.deleteUser(uid)`. 갱신 토큰이 무효가 되어 그뚠뎃(DPAPI 보관 토큰)·그뚠앱·웹 세션이 다음 갱신 때 끊긴다 |
| 사용자 지정 클레임(데스크톱 채널) | `functions/src/habitDesktopAuth.ts` | 삭제(계정과 함께 사라짐) |

## 2. `pppp` 데이터베이스 `users/{uid}` 아래

`users/{uid}` 문서와 아래 하위 컬렉션 전체. 규칙상 대부분 사용자 와일드카드(`/{collectionId}/{document=**}`)를 타서 목록이 규칙에 다 나오지 않는다. 코드에서 찾은 이름이다.

| 하위 컬렉션 | 제품 | 근거 | 제안 |
| --- | --- | --- | --- |
| (문서 자체) `users/{uid}` | 공통 | `hostingAdminUsers.ts`(이메일·이름·사진·역할·사용 중지) | **삭제** |
| `todoListTasks`, `todoListCategories`, `todoWidgetSync` ✔ | 할 일 | 웹 `src/services/todoListService.ts`(서비스 실행으로 확인. `todoWidgetSync`는 `replayDesktopChange`), 그뚠앱 위젯. 그뚠뎃 REST 쓰기는 코드로만 확인(`apps/habit-windows/FirebaseHabits.Todos.cs:93-103`) | **삭제** |
| `habitTracker` ✔ | 습관 | 웹·그뚠뎃·그뚠앱. 문서 안에 `userId` 필드도 있다(실행 확인) | **삭제** |
| `stickyNotes`, `memoNotifications` ✔ | 메모 | 웹·그뚠뎃·`memoReminders` | **삭제** |
| `bucketListItems`, `bucketListCategories` ✔ | 버킷리스트 | `bucketListService.ts`. 웹 화면과 PC 위젯은 #173에서 없어졌지만 예전에 저장한 데이터는 남으므로 삭제 대상이다 | **삭제**(두 방식 모두) |
| `propigStore` ✔(앱 등록·`marketView`), `propigCalculator` | 그뚠웹 | `dashboardPreferences.ts`, `PropigCalculator` | **삭제** |
| `pcWidgetSettings`(`weather`), `pcWidgetDevices/{기기 ID}` | PC 위젯·PC 공유 | 그뚠뎃 REST — 코드로만 확인(`apps/habit-windows/FirebaseHabits.Weather.cs:25`, `apps/habit-windows/FirebaseHabits.cs:227`). 웹 `PcWidgetBoard.tsx`·`WeatherPanel` 쓰기도 실행하지 않음 | **삭제** |
| `devices/{id}` + `widgets`·`displays`·`changeRequests`·`changeSlots` ✔ | 그뚠 관제탑 | `firestore.rules` `match /devices` | **삭제** — 기존 `removeDevice` 순서(요청·슬롯·화면 → 위젯+기기 마지막 batch)를 그대로 쓴다. 규칙 우회가 필요 없으면 Admin SDK `recursiveDelete` |
| `geuttunSettings`, `geuttunPresets/{id}/widgets` ✔ | 그뚠 테마·조합 | 규칙 | **삭제** |
| `pushTargets` ✔ | 그뚠앱 FCM 토큰 | 규칙(관리자도 읽기 불가) | **삭제** |
| `geuttunWidgetReceipts` ✔ | 그뚠앱 쓰기 중복 방지 | `docs/geuttun-android-widgets.md` | **삭제** |
| `marketAccount/status` | 계정 시세 연결 상태 | `functions/src/marketAccount.ts` | **삭제** |
| `preferences/erpHome` | ERP 홈 | `hostingCoreRoutes.ts` | **삭제** |
| `youtubeAnalyses`, `youtubeCategories` | 유튜브 분석 | `src/services` | **삭제** |
| `imageStoryboards`, `storyboards` | 스토리보드 | `imageStoryboardService.ts`, 스토리보드 API | **삭제** — 진행 중 생성 작업이 있으면 먼저 취소·완료를 기다린다(`storyboardDeletion.ts`가 같은 절차를 가진다) |
| `storyboardArtifactCleanupCandidates` | 스토리보드 정리 | 규칙(서버 전용 쓰기) | **삭제** |
| `accountState/geuttunReset` | 그뚠 지움 표시 | `functions/src/accountDeletion.ts`(서버만 씀). `resetAt`(지움을 끝낸 서버 시각), `requestId`(32자리 16진수) | 그뚠 데이터만 지우기 뒤 **계정이 있는 동안 유지**(다른 기기가 리셋 전 사본을 다시 올리지 않게). 계정 전체 삭제 때 `users/{uid}`와 함께 **삭제** |
| 그 밖에 와일드카드로 쓰이는 이름 | — | — | **삭제**(Admin SDK `recursiveDelete(users/{uid})`가 이름과 상관없이 모두 지운다) |
| (필드) `geuttunGen`, `geuttunGenAt` | 그뚠 리셋 세대 | 그뚠 경로 문서(`habitTracker`, `todoListTasks`, `todoListCategories`, `todoWidgetSync`, `stickyNotes`, `geuttunWidgetReceipts`, `pcWidgetSettings`, `pcWidgetDevices`, `bucketListItems`, `bucketListCategories`, `propigStore`, `propigCalculator`, `geuttunSettings`, `geuttunPresets`)와 메모 태그 색을 쓴 `users/{uid}` 문서에 붙는다. 쓴 기기가 기준으로 삼은 리셋 시각(밀리초 정수, 리셋 전 0)과 그 쓰기의 서버 시각뿐이고 개인을 가리키는 값이 아니다. 규칙이 리셋 전 쓰기를 거절하는 데 쓴다(`docs/account-deletion-device-contract.md` 4.2절 ‘서버의 세대 확인’) | **삭제** — 그 문서와 함께 지운다. 사용자 문서의 두 필드는 그뚠 필드(`GEUTTUN_USER_ROOT_FIELDS`)라 두 방식 모두 지운다 |

## 3. 최상위 컬렉션 중 uid를 참조하는 문서

| 컬렉션 | 사용자 연결 필드 | 근거 | 제안 |
| --- | --- | --- | --- |
| `driveItems` | `ownerId` | 규칙 | **삭제** |
| `bookmarks`, `categories` | `userId` | 규칙 | **삭제** |
| `ai_generations` | `userId` | 규칙, `generateImage.ts` | **삭제**(Storage `ai_generations/{uid}/**`와 함께) |
| `video_studio_projects`, `video_studio_clips` | `userId` | 규칙 | **삭제**(Storage `video_studio/{uid}/**`와 함께) |
| `video_studio_jobs` | `userId` | 규칙(쓰기는 서버만) | 진행 중 작업은 먼저 취소·드레인(워커가 잡은 작업은 끝날 때까지 대기)한 뒤 **삭제**. 비용 근거는 AI 비용 장부(`aiOperationReservations`, `aiDailyBudgets`)에 익명화해 남는다 |
| `memoReminderJobs` ✔ | `userId` | `functions/src/triggers/memoReminders.ts` | **삭제** |
| `geuttunWidgetPushQueue/{uid}` ✔ | 문서 ID | `functions/src/geuttunWidgetPush.ts` | **삭제** |
| `marketAccountCredentials/{uid}` | 문서 ID(암호화한 시세 인증키) | `marketAccount.ts` | **삭제** |
| `onboardingInvitations/habitDesktopAuth/accounts/{sha256(uid)}`, `…/grants/{codeHash}`(`uid`) | uid 해시, uid | `habitDesktopAuth.ts` | **삭제**(grant는 수명이 짧지만 남은 것을 함께 지운다) |
| `onboardingInvitations/{id}` | `email`, 받은 uid | `onboardingInvitations.ts` | 이 사람에게 보낸 초대는 **삭제**, 이 사람이 보낸 초대의 보낸 사람 표시는 **익명화** |
| `admins/{uid}`, `userAccess/{uid}` | 문서 ID | 규칙 | **삭제** |
| `activityLogs` | `actor.uid`, `actor.email`, `userAgent`, 대상 `target.id`, 자유 형식 `summary`·`metadata`·`route`(관리자 사용자 변경 로그의 요약에 이메일이 들어감: `hostingAdminUsers.ts`) | `hostingCommon.ts` 활동 기록 | **허용 필드만으로 다시 쓰기** 1년: `action`, 시각, 역할, 대상 종류만 남기고 `actor.uid`·본인인 `target.id` → `deleted-user`, 요약·세부·경로·브라우저 정보 제거. 관리자가 이 사람에게 한 작업의 로그도 같은 방식으로 다시 쓰고 1년 만료를 붙인다 |
| `openrouter_usage` | 없음(확인: `openrouterUsage.ts`·`src/lib/server/openrouter-usage.ts`는 사용자 식별자를 저장하지 않는다) | `openrouterUsage.ts` | 해당 없음 |
| `aiDailyBudgets`, `aiOperationReservations`(+`resultChunks`), `aiBudgetPolicies`, 그 `audit` | 필드 `uid`, 문서 키는 uid 해시(`imageBudgetKey(uid, …)`), `operationId`, `requestFingerprint`, `resultSha256`, 수동 정산 메모 | `imageBudgetOperations.ts`, 규칙 주석 “Financial policy and accounting” | **새 장부 `aiCostLedger`로 옮겨 적기** 5년(금액·모델·상태·날짜만, `uid: deleted-user`). 원래 문서와 결과 조각·결과 파일은 **삭제** |
| `serverRateLimits`, `rateLimits` | `serverRateLimits`는 대부분 키가 `base64url(namespace:uid)`(되돌릴 수 있음)이고 필드 `uid`가 있다. 일부는 uid 해시 키(`admin-user-update-`, `image_budget_admin_`, `onboarding_<create·reissue·accept>_`) | `security.ts`, `hostingGenerationRoutes.ts`, `onboardingInvitations.ts` 등 | **삭제**(`uid` 필드가 본인인 문서와 위 해시 키 전부). `rateLimits`는 `src/agents` 전용(3-2절) |
| `userPreferences`, `sessions`, `files`, `apiKeys`, `agentMetrics`(+`systemMetrics`, `slowQueries`) | `userId` 등 | `src/agents/**` | **배포된 코드는 쓰지 않는다**(3-2절). 데이터가 남아 있으면 `userId`가 일치하는 문서를 **삭제**, 지표 컬렉션은 **익명화** |
| `agent_jobs`, `sub_agent_jobs` | 작업 문서(3-2절) | `functions/src/agentRunner.ts` 트리거 | 앱에서 만드는 곳이 없다. 남아 있으면 관리자가 만든 실험 기록이므로 처리 방식은 오너 결정 대기 |
| 관리자 공용 콘텐츠 | 작성·수정한 관리자의 uid·이메일·이름 | 3-1절 | 콘텐츠는 **유지**, 작성자 필드만 **익명화** |
| `accountDeletionLocks/{uid}` | 문서 ID | `functions/src/accountDeletionLock.ts` | 삭제 처리 중 쓰기 잠금. 그뚠만 지우기는 끝나면 풀고, 전체 삭제는 삭제 뒤 정리(약 2시간)가 끝나면 지운다 |
| `accountDeletions/{uid 해시}` | uid 해시, `uid`(`finishing`·`sweep` 단계) | `functions/src/accountDeletion.ts` `DELETION_JOBS` | 진행 단계 기록. 그뚠만 지우기는 끝날 때, 전체 삭제는 삭제 뒤 정리(`sweepDeletedAccounts`)가 끝날 때 잠금과 함께 **삭제** |
| `accountDeletionRecords/{sha256(uid 해시:범위:요청 번호)}` | uid 해시와 요청·완료 시각만 | `functions/src/accountDeletion.ts` `DELETION_RECORDS`, `RETENTION.deletionRecord` | **3년 보관 뒤 만료**(분쟁 대응) |

### 3-1. 관리자 공용 콘텐츠의 작성자 필드

블로그 글과 상점 상품은 Firestore에 저장하지 않는다(상점 목록은 `src/constants/propigStore.ts`의 고정 값이고, 블로그용 글 컬렉션은 코드에 없다). 작성자 정보가 남는 곳은 아래다.

| 컬렉션 | 필드 | 근거 | 익명화 방법(제안) |
| --- | --- | --- | --- |
| `corpProjectBoards/{mode}` | `updatedBy`(uid), `updatedByEmail` | `src/services/projectBoardService.ts` `saveBoard` (실행 확인 ✔) | `updatedBy`를 대체 값으로, `updatedByEmail`을 `null`로 |
| `managedArtifacts/{id}` (+`managedArtifactContents`·`managedArtifactPaths`) | `createdBy`·`updatedBy` = `{ uid, email, displayName }` | `src/services/managedArtifactService.ts`, `src/schemas/managedArtifactSchema.ts` | `{ uid: 대체 값, email: null, displayName: null }` |
| `menuSettings/sites` | `updatedBy`(uid) | `functions/src/api/hostingCoreRoutes.ts`, `src/app/api/admin/menu-sites/route.ts` | 대체 값 |
| `system_settings/ai` | `updatedBy`(uid. 이전 웹 화면은 이름·이메일 문자열을 썼다) | `functions/src/api/hostingAiConfigRoutes.ts`, `src/app/admin/openrouter-settings/page.tsx` | 대체 값 |
| `userAccess/{다른 사용자 uid}` | `updatedBy`(권한을 바꾼 관리자 uid) | `src/app/api/admin/users/route.ts` | 다른 사용자의 문서에 남으므로 대체 값 |
| `aiBudgetPolicies/{key}`와 `audit` | `updatedBy`(관리자 uid) | `functions/src/api/imageBudgetOperations.ts` | 대체 값(회계 감사 기록은 익명화 보관) |
| `onboardingInvitations/{id}` | `createdBy`(보낸 관리자), `acceptedBy`(받은 사용자), `email` | `src/lib/server/onboarding-invitations.ts` | 보낸 사람이면 `createdBy`를 대체 값으로, 받은 사람이면 초대 문서를 삭제 |
| `users/{uid}/preferences/erpHome` | `updatedBy = { uid, email }` | `functions/src/api/hostingCoreRoutes.ts` | 본인 문서라 `users/{uid}`와 함께 삭제 |
| `corpPages`, `corpPageDrafts`, `corpPageVersions`, `albums` | 코드에서 작성자 필드를 쓰지 않는다(`corpPages*`는 코드에 쓰기 경로가 없고, 사진 앨범은 파일 정보만 쓴다) | 정적 스캔 | 해당 없음. 콘솔에서 직접 넣은 값이 있는지는 오너 확인 |

대체 값은 `deleted-user`, 이메일·이름은 `null`로 정했다(오너 결정 2026-12-03). 위 표의 모든 행을 구현했고 에뮬레이터 검사가 확인한다(`docs/account-deletion.md`). 공용 Storage(`drive/shared/**`, `images/albums/**`, `corp/**`)는 코드가 업로드한 사람을 경로나 사용자 지정 메타데이터에 남기지 않는다(사진은 앨범 문서가 경로만 가진다). 콘솔·CLI로 올린 파일의 메타데이터는 코드로 알 수 없다.

### 3-2. 에이전트 실험용 컬렉션

운영 데이터는 읽지 않고 배포 대상만 보고 판단했다.

- `sessions`·`userPreferences`(`MemoryManager`), `files`(`MultimodalProcessor`), `apiKeys`·`rateLimits`(`RateLimiter`), `agentMetrics`·`systemMetrics`·`slowQueries`(`MetricsCollector`)를 쓰는 클래스는 `src/agents/__tests__/agent.test.ts`에서만 가져온다.
- 배포되는 코드(`src/app/api/**` 5곳과 `src/lib/server/managed-text-provider.ts`)가 `src/agents`에서 가져오는 것은 `llm/LLMAdapter`뿐이다. 이 API는 운영에서 `hostingApi`가 대신하고(`docs/api-runtime-boundary.json`), `functions/src`는 `src/agents`를 가져오지 않는다.
- 규칙상 이 컬렉션들은 최상위 관리자 와일드카드로만 쓸 수 있다.
- **결론: 지금 배포되는 Hosting·Functions는 이 컬렉션에 쓰지 않는다.** 과거 실험으로 남은 문서가 있을 수는 있다.
- Functions의 `onAgentJobCreated`·`onSubAgentJobCreated`(`agent_jobs`, `sub_agent_jobs` 트리거)는 `functions/src/index.ts`가 export하지만 `Firebase Deploy` 워크플로의 배포 목록에는 없다. 앱 코드에서 이 컬렉션에 문서를 만드는 곳도 없다.

**오너 확인 질문**(운영 데이터를 보는 일이므로 오너가 직접):

1. Firebase 콘솔 → Firestore → 데이터베이스 `pppp`와 `(default)`의 최상위 컬렉션 목록에 `sessions`, `files`, `apiKeys`, `userPreferences`, `agentMetrics`, `systemMetrics`, `slowQueries`, `rateLimits`, `agent_jobs`, `sub_agent_jobs`가 있는가? 있다면 문서 수는 대략 얼마인가?
2. Firebase 콘솔 → Functions 목록에 `onAgentJobCreated`, `onSubAgentJobCreated`가 배포되어 있는가?
3. 둘 다 없으면 계정 삭제 범위에서 이 항목을 뺀다. 있으면 위 표의 처리(사용자 문서 삭제, 지표 익명화)를 적용하거나 컬렉션째 정리한다(오너 결정 대기).

## 4. Cloud Storage (`storage.rules`)

| 경로 | 제안 |
| --- | --- |
| `users/{uid}/**` — 스토리보드 `users/{uid}/storyboards/{id}/references·images·videos·frames·audio·final/…`(`imageStoryboardService.ts`), 이미지 생성 업로드(`imageGenerationService.ts`) | **삭제** (코드로만 확인) |
| `drive/{uid}/**` | **삭제** |
| `ai_generations/{uid}/**` | **삭제** |
| `video_studio/{uid}/{projectId}/**` | **삭제**(진행 중 작업 드레인 뒤) |
| `drive/shared/**`, `images/albums/**`, `corp/**` | 공용. **유지**(이 사람이 올린 파일을 가려낼 메타데이터가 있는지 확인 필요) |

## 5. 기기·브라우저 안의 데이터 (서버 삭제로 지울 수 없음)

| 위치 | 내용 | 처리 |
| --- | --- | --- |
| 그뚠뎃 키 배치 `GeuttunDecks/<프로필>/xl.json` | 키 이름·색상·아이콘 썸네일, 사용자가 등록한 앱·파일·폴더 경로 또는 웹 주소, 페이지와 마지막 선택. 그뚠뎃에는 선택한 모니터의 해시 식별자, 이름 붙인 프로필, 사용자가 선택하거나 입력한 단축키 조합도 저장한다. 드래그나 붙여넣기는 사용자가 등록한 대상만 보관한다. Windows의 게스트 또는 계정별로 이 PC에만 저장한다. | 로그아웃 후에도 복원한다. 계정 삭제나 그뚠 데이터 초기화 시 이 PC의 데이터 정리에 동의하면 해당 계정의 그뚠뎃 파일, 이전 버전에서 남긴 N4 파일과 임시 사본을 지운다. N4 키 파일은 업그레이드만으로 지워지지 않는다. 게스트와 다른 계정 및 제조사 프로필은 보존한다. 사용자가 직접 내보낸 그뚠뎃 파일은 자동 삭제 대상에 포함되지 않는다. |
| 그뚠뎃 로그인 세션 파일(DPAPI로 암호화한 갱신 토큰) | 로그인 | 로그아웃(`FirebaseHabits.SignOut`)이 이 파일만 지운다. Auth 삭제 뒤에는 다음 갱신이 거부되어 연결 확인 안내가 뜬다 |
| 그뚠뎃 게스트 기록, 계정별 습관 장부, 메모·할 일 저널(대기 편집, 충돌·복구 사본, `UnreadableLegacyUtf16` 원문), `WidgetPresets/`(조합) | 오프라인 편집, 배치 | 계정마다 **파일이 따로** 있다. 로그아웃해도 남고 같은 계정으로 다시 로그인하면 이어진다. 계정 삭제·그뚠 지움을 알아채면 묻고, [이 PC에서 지우기]면 그 계정의 파일만 지운다(#185, `apps/habit-windows/WindowsAccountCleanup.cs:13-26`, 계약 5절) |
| 그뚠뎃 `widget-state.json`(한 파일) | 앱 공통 설정·창 위치·위젯 배치와 함께, **같은 파일 안에 계정별 레코드**가 있다: `PcDevices[uid]`(기기 ID = 관제탑·PC 공유의 `deviceId`, PC 공유 켜짐, 별칭, 공유 범위, 신뢰한 보기, 목록에서 빼기 진행 상태, 바로가기 독의 숨김·순서·**사용자 추가 항목(이름·종류·대상 경로나 주소)**, AI 사용량 **직접 기록**(`ManualGemini`: 사용자가 입력한 5시간·주간 잔여율과 기록 시각)), 계정별 표시 습관 선택(`Habits`). 키가 계정 uid다(`apps/habit-windows/Program.cs:47-55`, `PcWidgetHub.cs:9-21`, `PcDockLayout.cs:9`). 독 대상 경로·주소와 직접 기록은 이 PC에만 있고, PC 공유를 켜면 직접 기록만 공유 범위(AI 사용량)에 따라 올라간다(`PcWidgetHub.cs:93-104`) | 계정 전환은 다른 키의 레코드를 쓰므로 이전 계정의 기기 레코드가 파일에 **남는다**. 정리 동의 때 그 uid 키와 계정 해시 키만 지운다(#185, `WindowsAccountCleanup.cs:51-57`·`:154`, 계약 5절) |
| 그뚠뎃 날씨 `weather-native-v1/city-<guest 또는 account-uid SHA-256>.json`, `weather-<관측소>.json` | 도시 설정(`Station`, `Client`, `Revision`)과 **보내지 못한 변경 표시**(`Pending`), 관측소별 예보 캐시(계정 정보 없음) (`apps/habit-windows/NativeWeatherForecast.cs:19-28, 55-70, 123`) | 계정마다 도시 파일이 따로 있고 로그아웃해도 남는다. 대기 중 변경은 다음 로그인 때 계정의 `pcWidgetSettings/weather`로 보낸다 |
| **예전 버전에서 남은 것**: 그뚠뎃 버킷리스트 위젯의 `%LOCALAPPDATA%\ProPig\Habits\bucket-native-v1\<uid SHA-256 앞 16바이트 hex>.json` | 계정별 버킷 항목·분류의 로컬 읽기 사본 | 버킷리스트는 PC 위젯과 웹 화면 모두 없어졌다(#173: 그뚠뎃은 `bucket` 위젯을 열지 않고 배치·조합·관제탑 요청에서 건너뛴다, 웹 `/bucket-list`는 `/propig`로 301). 지금 그뚠뎃은 이 폴더를 읽거나 쓰지 않으므로 예전 버전에서 위젯을 쓴 PC에만 파일이 그대로 남는다. 계정 삭제 때 지우는 목록은 `docs/account-deletion-device-contract.md` 5절이다. Firestore의 `bucketListItems`·`bucketListCategories`는 2절대로 삭제 대상이다 |
| 그뚠뎃 AI 사용량 상태줄 파일 `%USERPROFILE%\.propig\pc-widgets\`: 도구별 수신 파일 `<claude 또는 antigravity>.json`과 공용 스크립트 `Submit-ProPigAiStatus.ps1` | 수신 파일: 도구별 사용률·초기화 시각·측정 시각·상태(4KB 이하). 스크립트: 앱에 들어 있는 상태줄 전달 스크립트의 사본. **Windows 사용자 프로필에 도구별로 저장하며 그뚠 계정과 독립**이다(같은 PC라도 Windows 사용자마다 따로다) (`apps/habit-windows/PcAiUsage.cs:12-13, 124-135`, `PcAiStatusLine.cs:9, 119-130`) | #163 이전부터 있던 저장소다(#163은 WPF 화면만 바꿨고 새 파일을 만들지 않음). 로그아웃·계정 전환과 상관없이 남는다. 앱에서 연결을 해제하면 **그 도구의 수신 파일만** 지운다. 다른 도구의 수신 파일과 공용 스크립트는 남는다(`PcAiStatusLine.cs:190-196`) |
| 그뚠뎃 AI 사용량 장부 `%USERPROFILE%\.propig\pc-widgets\usage-ledger.json`과 Claude Code 자동 확인 동의 `claude-auto.json` | 장부(`apps/habit-windows/PcUsageLedger.cs`): 파일별 이어 읽기 위치(경로 SHA-256 앞 16바이트 키, offset·size·수정 시각, 모델, 백그라운드 여부), 응답별 토큰(입력·출력·캐시 쓰기·캐시 읽기)·모델·시각과 중복 방지 키(응답 ID SHA-256 앞 12바이트) 8일, 날짜별 합계·API 정가 환산 금액(`PcUsagePricing.cs`, 이 PC에서만 계산) 120일, 계정 한도 최근 측정값(사용률·초기화 시각·출처)과 소진 예측용 측정 기록 8시간. 대화 내용·프롬프트·경로 원문 없음. 저장은 임시 파일 뒤 교체, 30초에 한 번 이하. 동의 파일: `enabled`·`at`만. **Claude 토큰**: 동의한 경우에만 `.credentials.json`의 `claudeAiOauth.accessToken`을 읽기만 하고 메모리에 둔 채 `api.anthropic.com/api/oauth/usage`에만 보낸다(`PcClaudeLimits.cs`). 갱신·파일 수정·로그·스냅샷·PC 공유 없음. 만료된 토큰은 보내지 않는다 | Windows 사용자 프로필에 저장하며 그뚠 계정과 독립이다. 로그아웃·계정 전환·계정 삭제와 상관없이 남는다. ‘Claude Code 자동 확인 끄기’가 동의 파일을 지운다. PC 공유(`PcUsage.ForSharing`)는 금액·모델별 한도·출처를 빼고 보낸다. 앱 제거 뒤에도 남는다(5-1절) |
| 사용자가 연결한 AI 도구의 설정 파일: Claude Code `~/.claude/settings.json`(`CLAUDE_CONFIG_DIR`를 쓰면 그 폴더의 `settings.json`), Antigravity `~/.gemini/antigravity-cli/settings.json` | `statusLine` 항목만 다룬다(`apps/habit-windows/PcAiStatusLine.cs:17-23, 118-205`). 상태줄 설정이 없으면 `statusLine`을 **추가**한다. 지원되는 기존 Claude 상태줄 명령이 있으면 `command`만 연결용으로 **바꾸고**, 해제할 때 **원래 값으로 되돌린다**. 지원 범위 밖의 기존 설정(다른 형식, 연결된 파일 등)은 **그대로 두고** 수동 안내만 보여 준다. 다른 설정값·주석·BOM은 보존한다 | 사용자가 연결할 때만 바뀐다. 로그아웃·계정 전환과 상관없이 남고, 앱에서 연결을 해제하면 되돌린다(Codex가 임시 설정 네 가지로 해제 뒤 원본 바이트가 같은 것을 확인). ProPig 데이터 폴더 밖이므로 앱 제거로 되돌려지지 않는다 |
| 그뚠뎃 국내 증시 WebView2 프로필(`MarketWebView` 또는 공용 `WidgetBrowser` 아래 `MarketWebView-<계정 해시>`) | 웹 화면의 `geuttun-market` IndexedDB: 시세 인증키를 **AES-GCM으로 암호화한 값과 추출 불가 키**(`src/app/propig/market/marketConnection.ts:64-82`), 화면 설정. 기존 프로필이 있으면 그 위치를 그대로 쓴다(`apps/habit-windows/WidgetBrowserEnvironment.cs:19-40`, `DesktopWorkspace.cs:95`) | 계정·게스트마다 프로필이 따로다. 로그아웃해도 남는다. 사용자가 웹 화면에서 ‘연결 해제’로 지울 수 있다. 정리 동의 때 그 계정의 화면별 프로필(새·이전 위치 모두)만 지운다(#185, `WindowsAccountCleanup.cs:31-48`) |
| 그뚠뎃 이전 버전 WebView2 프로필(이관 원본) | 이관 전 메모·할 일 원본 | 이관 뒤에도 키와 값을 그대로 둔다(`docs/geuttun-windows-resident-widget-handoff.md`). 정리 동의 때 이 PC에 다른 계정 기록이 없을 때만 지우고, 있으면 남기고 알린다(계약 5절 △) |
| 그뚠뎃 삭제 감지 기록 `account-deletion-device.json`(한 파일, uid 키) | uid별: 계정 삭제 감지 시각(`DeletedAt`), 사용자의 선택(`Kept`), **이메일 표기**(`AccountLabel`, 마지막 ID 토큰의 `email`), 서버 리셋 시각·적용한 세대(`ResetAt`·`Applied`), 등록 일시 중지(`RegistrationPaused`)·보관한 리셋(`RetainedReset`), 정리 작업 대기열(`Cleanup`) (`apps/habit-windows/AccountDeletionState.cs:12-24`, `FirebaseHabits.AccountDeletion.cs:44-58`) | 감지하면 쓴다(`FirebaseHabits.cs:339`, `AccountDeletionState.ObserveReset`). 범위별 동작(`HabitApp.AccountDeletion.cs:126-205`, `HabitApp.Workspace.cs:95, 106-111`): **계정 전체 삭제** — 선택과 상관없이 로그인 종료(`FirebaseHabits.cs:340`). [남겨 두기]면 다시 묻지 않고(30일 재질문 없음) 계정 화면에 ‘(이메일 표기)의 남은 사본 지우기’ 버튼(`ClearKeptAccount`)을 보인다. **그뚠만 지우기** — 로그인 유지. 이 PC에 사본이 없으면 묻지 않고 세대만 기록(`RecordEmptyReset`). [남겨 두기]면 리셋 전 편집을 저널 안 보관본(`RetainedCopies`)으로 옮기고 업로드하지 않으며(`WindowsAccountCleanup.Run` `job.Keep`), 기기 등록을 멈추고(`RegistrationPaused`), 계정 화면에 ‘보관한 이 PC 사본’(`ViewRetainedCopies`)과 ‘이 PC 다시 등록’(`ResumeRegistration`)을 보인다. 보관본만 지우는 버튼은 없다(다음 그뚠 지움의 [지우기], 계정 삭제 정리, 앱 제거로 지워짐). **정리 뒤**(`AccountDeletionState.Complete`) — 전체 삭제 [지우기]는 이메일 표기만 비우고 uid·감지 시각·선택을 남긴다. 그뚠만은 적용 세대(`Applied`)와 보관 상태를 남긴다. 같은 질문을 다시 하지 않기 위해서다. 앱 데이터 폴더 안이다(제거는 5-1절) |
| 그뚠뎃 이전 등록 보관 `account-retained/<h>.json` | 그뚠만 지운 뒤 [남겨 두기]를 고른 PC에서 사용자가 ‘이 PC 다시 등록’을 누르면 `widget-state.json`에서 옮겨 둔 리셋 전 기기 레코드(`PcDevices[uid]`: 기기 ID, PC 공유 설정, 독 항목, AI 사용량 직접 기록)와 그 계정의 위젯 배치 키(`OpenWidgets`·`OpenMemos`·`RemotePlacements`·`RemoteControls`), 리셋 시각별 (`WindowsAccountCleanup.RetireRegistration` `:177-214`, 호출 `HabitApp.AccountDeletion.cs:262-282`) | 쓰지도 올리지도 않는다(새 등록은 새로 만든다). 정리 동의 때 지운다(`:28-29`, `:145`). 리셋 전 메모·할 일·습관 편집은 각 저널 파일의 `RetainedCopies`에 남고 업로드 대상에서 빠진다(`TodoJournal.cs:76, 193-197`, `HabitLedger.cs:16, 65-66`) |
| 그뚠뎃 국내 증시 시세 캐시 `%LOCALAPPDATA%\ProPig\Habits\market-native-v1\<guest 또는 uid SHA-256 앞 16바이트 hex>.json`(#161, MSIX에서는 패키지 전용 위치로 가상화될 수 있음) | `NativeMarketSnapshot`: `Watchlist`(최대 3개, `Code`·`Name`·`Kind`), `Quotes`(`Code`·`Close`·`Change`·`Date`·`QuotedAt`), `ListRevision`, `Status`. 인증키·토큰·원본 응답 없음(`IsValid`가 허용 필드와 값 범위만 통과) | 로그아웃·계정 전환 때 **지우지 않는다**. 계정마다 파일이 달라 다른 계정이 읽지 않는다. 정리 동의 때 지운다(#185, `WindowsAccountCleanup.cs:22`) |
| 그뚠앱 위젯 캐시·대기열·`geuttun-device`, WebView 저장소 | 위젯 표시값, 대기 쓰기 | 로그아웃(`DashboardWidget.signOut`)·계정 변경 때 위젯 캐시와 위젯별 선택을 지운다. 보내지 못한 위젯 작업은 지우지 않고 그 uid에 묶어 `geuttun-widget-queue`의 `held`로 옮기며, 같은 계정이 다시 로그인하면 큐로 돌아가고 그 계정의 정리 동의 때만 지운다. 그뚠 리셋 전 작업도 `held`(보내지 않음)로 옮긴다. 계정 삭제 화면은 끝난 뒤 묻고, 동의하면 `DashboardWidget.forgetAccount`가 그 계정의 캐시·대기열·요청 기록·기기 ID·FCM 토큰을 지운다(`docs/account-deletion-device-contract.md` 4절). 다른 기기에서 삭제된 계정은 `geuttun-device`의 `gone.<uid>`(감지 시각·이메일)로 표시해 업로드를 멈추고, 묻고 지울 때 함께 지운다(4.2절) |
| 웹 브라우저 사이트 데이터: localStorage·IndexedDB(`geuttun-market` 암호화 시세 키 등), 분석 쿠키 | 화면 설정, 시세 키, 분석 ID | 삭제 화면이 끝난 뒤 묻고, 동의하면 지운다(계정 전체: 그 계정의 키와 레코드 — uid가 들어간 localStorage 키, 그뚠 IndexedDB 레코드와 보관본. 다른 계정·게스트·공용 설정은 남긴다. 그뚠만: 그뚠 키와 그 계정의 `geuttun-market`·할 일 저널 레코드). 그뚠 리셋 뒤 기기에만 있던 것은 localStorage `geuttun-held:v2:<내용 해시>` = `{ uid, resetAt, key, value }`와 IndexedDB `held:v2:<무작위>` = `{ uid, resetAt, key, copy, record }`로 보관한다(소유자는 필드로 판단, 계약 4.2절 ‘보관과 질문의 실패 처리’). 메모 목록의 브라우저 사본은 두 가지다(`docs/memo-performance.md` 0절). ① 메모 저장소(localStorage `sticky_notes:v1:{uid}`, 같은 이름의 `:recovery` 복구 사본): 메모 전체와 아직 보내지 못한 편집을 담는다. 보내지 못한 편집이 있을 수 있어 **로그아웃해도 남고**, 계정 삭제 뒤에는 묻고 동의하면 지우며, 그뚠 데이터만 지우기(리셋) 뒤에는 서버에 다시 올리지 않고 보관했다가 묻는다. ② Firestore IndexedDB 지속 캐시(`firestore/…` 데이터베이스, SDK가 관리): 화면들이 읽은 서버 데이터의 사본과 모든 계정·화면의 SDK 보내기 대기열이다. **로그아웃해도 남고**(앱은 지우지 않는다. 데이터베이스 전체를 지우면 다른 계정·화면의 보내지 못한 쓰기도 사라지므로), 브라우저의 사이트 데이터 삭제로 지워진다. 리셋을 알게 된 뒤에는 메모 목록이 이 캐시(와 열린 질의, 늦은 응답)가 답한 메모 중 그 세대(`geuttunGen`)를 단 것만 화면과 메모 저장소에 쓴다. 메모 저장소가 남아도 여러 탭의 미전송 편집이 모두 복구된다고 보장하지는 않는다(탭마다 목록 전체를 쓰고, 다시 로그인한 뒤 서버 목록으로 맞춰질 수 있음). 두 사본 모두 브라우저의 사이트 데이터 삭제로 지워진다. 브라우저 사이트 데이터는 Windows·Android 앱 데이터와 저장 위치가 다르다. 삭제하지 않은 다른 브라우저는 **그 계정의 세션 기록이 남아 있고 서버 신호(Auth `USER_NOT_FOUND`, `geuttunReset` 표시)를 확인할 수 있을 때** 다음에 열 때 알아채고 묻는다(세션 기록 없이 이미 로그아웃한 브라우저는 알아채지 못한다, 계약 4.2절 ‘한계’). 답을 기다리는 동안 `geuttun-deleted-accounts:v1`에 uid·범위·이메일·감지 시각·[남겨 두기] 시각(`keptAt`)·리셋 시각을 두고, [남겨 두기]면 30일(`ASK_AGAIN_MS`) 뒤 다시 묻고, 지우거나 남은 것이 없으면 그 항목도 지운다(`src/app/propig/_lib/deletedAccounts.ts:10-16`, `:105-141`, 계약 4.2절) |

**그뚠뎃의 계정별 파일은 삭제를 알아챈 뒤 사용자 확인을 받아 지운다**(오너 결정 2026-12-03, #185 구현). 알아채는 방법과 지울 목록은 `docs/account-deletion-device-contract.md` 2·5절이고 코드는 `apps/habit-windows/AccountDeletionState.cs`, `WindowsAccountCleanup.cs`, `HabitApp.AccountDeletion.cs`다. 계정 삭제면 고른 것과 상관없이 로그인을 끝낸다. AI 사용량 상태줄 파일, 사용량 장부, 자동 확인 동의 파일은 Windows 사용자 프로필에 저장하며 그뚠 계정과 독립이라 계정 삭제 대상이 아니다.

### 5-1. 설치 제거 때 남는 것 (코드와 공식 문서로 확인, 2026-12-04)

| 설치 형태 | 제거로 지워지는 것 | 남는 것 | 근거 |
| --- | --- | --- | --- |
| 그뚠앱(Play, Android) | 앱 전용 저장소 전체: SharedPreferences(`geuttun-device`의 기기 ID·`gone.<uid>`, `geuttun-widget-queue`), 위젯 캐시, WebView 저장소, 로그인 세션 | 서버의 계정·기록, `devices/{id}`·`pushTargets`(토큰은 다음 푸시 때 무효 확인 뒤 삭제). **기기 간 전송**: `android:allowBackup="false"`(`android/app/src/main/AndroidManifest.xml:5`)라 클라우드 백업은 꺼져 있지만, targetSdk 36(`android/variables.gradle:4`)에서는 일부 제조사 기기의 기기 간 전송이 막히지 않는다고 공식 문서가 밝힌다. `dataExtractionRules`가 없다 | [앱 전용 저장소](https://developer.android.com/training/data-storage/app-specific) “When the user uninstalls your app, the files saved in app-specific storage are removed.” · [자동 백업](https://developer.android.com/identity/data/autobackup) “…disables cloud-based backup and restore … but doesn't disable device-to-device transfers” |
| 그뚠뎃(Microsoft Store, 직접 설치) — 둘 다 MSIX(`apps/habit-windows/package.ps1:29-64`, `runFullTrust`, 가상화 끄기 선언 없음). 패키지 식별자는 빌드 인자(`-PackageName`, 기본 `ProPig.Habits.Development`)로 정한다. Store 설치본은 `heddun.ProPig`(패밀리 `heddun.ProPig_g16qkw42g5bxa`, 점검표 6.1절), 직접 설치본이 쓰는 식별자는 설치판 확인 | **실제로 패키지 전용 위치에 쓰인 데이터만** 제거 때 지워진다. 공식 문서: Windows 10 1903 이후 패키지 앱이 AppData에 **새로 만든** 파일·폴더는 사용자·앱별 전용 위치에 쓰이고, 제거 때 그 리디렉션된 쓰기가 지워진다. 그뚠뎃의 앱 데이터는 `%LOCALAPPDATA%\ProPig\Habits`(`FirebaseHabits.cs:35`)이므로 5절의 세션·계정별 파일·`widget-state.json`·`account-deletion-device.json`·`account-retained`가 여기에 해당할 것으로 본다(설치판 확인) | **제거 뒤 남는 것(코드로 확인)**: AppData 밖에 쓴 것 — `%USERPROFILE%\.propig\pc-widgets\`(수신 파일·`Submit-ProPigAiStatus.ps1`·사용량 장부 `usage-ledger.json`·자동 확인 동의 `claude-auto.json`, `PcAiUsage.cs:12-13`), 연결한 AI 도구 설정의 `statusLine`(`PcAiStatusLine.cs:16-23`. 연결 해제를 하지 않고 지우면 도구가 계속 그 스크립트를 실행한다), 바탕화면 바로가기 `그뚠뎃.lnk`(`DesktopShortcut.cs:11`, 개인정보 없음). **설치판에서 확인할 것**: (1) 설치 전부터 있던 `%LOCALAPPDATA%\ProPig\Habits`의 파일 — 기존 파일의 수정은 실제 위치에서 일어나고 제거 때 지워진다는 명시가 없다(개발판·이전 비패키지 실행 PC). (2) WebView2 프로필(`WidgetBrowser\EBWebView`, 화면 폴더 아래 `EBWebView`) — 런타임 프로세스 `msedgewebview2.exe`는 패키지 밖 실행 파일이라 리디렉션 여부가 문서에 없다 | [패키지 데스크톱 앱의 동작 — 제거](https://learn.microsoft.com/en-us/windows/msix/desktop/desktop-to-uwp-behind-the-scenes#uninstallation): “All newly created files and folders in the user's AppData folder … are written to a private per-user, per-app location”, 제거 시 “any redirected writes to AppData or the registry that were captured during the packaging process” 삭제, “Modifications to existing files under the user's AppData folder is allowed” |
| 웹 브라우저 | 해당 없음(사이트 데이터 삭제로 지움) | — | — |

**설치판 확인(A13·A7d)**: Store 설치본과 직접 설치본 각각에 대해 (a) 패키지 식별자·패밀리(`Get-AppxPackage`), (b) 실제 프로필 경로 — `%LOCALAPPDATA%\ProPig\Habits`와 `%LOCALAPPDATA%\Packages\<패밀리>\LocalCache\Local\ProPig\Habits` 중 어디에 세션·계정 파일·`WidgetBrowser\EBWebView`가 생기는지, (c) 제거 뒤 두 위치에 남는 것을 기록해 이 표와 개인정보처리방침 4절의 `[설치판 확인 — …]`을 고친다.

## 6. 외부 서비스

| 서비스 | 내용 | 처리 |
| --- | --- | --- |
| Google Analytics for Firebase | 무작위 클라이언트 ID 기준 사용 기록. uid와 연결하지 않음(`setUserId` 호출 없음). 운영 빌드의 웹에서만 켜진다(`src/firebase/analytics.ts`: 개발·localhost·측정 ID 없음이면 끔). Android 네이티브 코드에는 Analytics SDK가 없다 | 계정과 연결할 수 없어 개별 삭제 대상이 아니다. 보존 기간 설정(표준 속성 2개월 또는 14개월, [GA 도움말](https://support.google.com/analytics/answer/7667196))으로 만료. 실제 설정값은 오너 확인 |
| Firebase Cloud Messaging | 등록 토큰, 그리고 토큰과 별개인 Firebase 설치 ID(FID) | 토큰: `pushTargets` 삭제와 앱 로그아웃·계정 정리 때 `FirebaseMessaging.deleteToken()`(`android/.../widget/DeviceRegistry.kt:238`, `GeuttunWidgets.kt:141`). FID: Google이 보관하며 설치 삭제 API를 부르면 180일 안에 지워진다([Firebase 개인정보 보호](https://firebase.google.com/support/privacy), [설치 관리](https://firebase.google.com/docs/projects/manage-installations)). **지금 앱은 FID 삭제(`FirebaseInstallations.delete()`)를 부르지 않는다** — 계정 정리 때 부를지 오너 확인 |
| Cloud Storage for Firebase | 업로드 파일·AI 결과 파일(4절) | 버킷마다 위치를 정하며 기본 위치가 없다([Firebase 위치](https://firebase.google.com/docs/projects/locations)). 운영 버킷 `propig-63524.firebasestorage.app`의 위치는 오너 확인 |
| Cloud Functions 실행 지역 | 요청 내용과 요청자의 IP(잠시) | 서울(`asia-northeast3`) 지정: `accountDeletionFunctions.ts:14`, `triggers/geuttunWidgetPush.ts:12`, `triggers/memoReminders.ts:18, 29`, `habitDesktopAuth.ts:12`, `marketAccount.ts:95`, `triggers/cleanupAiOperationResults.ts:13`, `triggers/onVideoStudioJobQueued.ts:20`, `triggers/recoverVideoStudioJobs.ts:261`. **지역 지정 없음(Firebase 기본값 `us-central1`)**: `hostingApi`(`api/hostingApi.ts:168-176`, Hosting `/api/**` 연결 `firebase.json:58-60`. AI·관리·코어 API), `analyzeBookmark`, `adminCheck`, `adminStorage`, `openRouterUsage`. `setGlobalOptions` 없음. 실제 배포 지역은 오너 확인 |
| Sentry | 운영 배포에서 꺼져 있음(`DISABLE_SENTRY=true`) | 해당 없음 |
| OpenRouter 등 AI 제공자 | 생성 요청 내용(제공자 쪽 보관 정책). 배포 코드의 AI 호출은 모두 OpenRouter(`functions/src/openrouter.ts`, `functions/src/videoStudio/openrouter.ts`, `functions/src/api/hostingAiRuntime.ts`, `src/lib/server/managed-text-provider.ts`)이고 OpenAI·Anthropic 직접 호출은 배포되지 않는 `src/agents`·`functions/src/agents`뿐이다. 요청 본문에 uid·이메일을 넣지 않고, 요청별 `provider.zdr`(ZDR 엔드포인트로만 보내기)과 `provider.data_collection`(저장·학습하는 제공자 허용 여부, 기본 `allow`)을 지정하지 않는다. 두 설정은 서로 다르며 계정 단위 값은 각각 오너 확인 | 제공자 약관을 따른다. 개인정보처리방침 5절 위탁·국외 이전 표에 적었다(오너 결정 2026-12-03) |
| Bright Sky(`api.brightsky.dev`) | 고른 도시의 관측소 번호와 날짜만(`src/app/propig/pc-widgets/forecast.ts:41-50`, `apps/habit-windows/NativeWeatherForecast.cs:186`). 요청한 기기의 IP | 위탁이 아닌 외부 조회. 개인정보처리방침 5절 끝에 적음 |
| 공공데이터포털(`apis.data.go.kr`) | 사용자 본인의 인증키와 종목 코드(`functions/src/shared/koreanMarket.ts`, `src/app/propig/market/marketData.ts`) | 같음 |
| Cloudflare 속도 측정(`speed.cloudflare.com`) | 사용자가 측정을 누를 때만 시험 데이터(최대 16MB)를 주고받는다. 계정 정보 없음, 요청한 기기의 IP(`src/app/propig/pc-widgets/measureInternetSpeed.ts:38-39`, `apps/habit-windows/NativeInternetSpeed.cs:66`) | 같음 |

## 7. 삭제 순서 (구현됨 — `docs/account-deletion.md`)

1. 진행 중 생성 작업(`video_studio_jobs`, 스토리보드, `aiOperationReservations`) 취소·완료 대기. 비용 장부는 익명화.
2. 최상위 컬렉션의 소유 문서 삭제·익명화(3절).
3. Storage 경로 삭제(4절).
4. `users/{uid}` 재귀 삭제(2절). `devices`는 기존 순서를 지킨다.
5. `marketAccountCredentials/{uid}`, `geuttunWidgetPushQueue/{uid}`, 데스크톱 로그인 기록 삭제.
6. Firebase Auth 사용자 삭제(마지막. 앞 단계가 실패하면 다시 실행할 수 있게 남겨 둔다).
7. 처리 기록: 삭제 요청 시각과 완료 시각만, uid 해시로 남긴다(분쟁 대응). 3년 보관.

구현은 요청 접수와 함께 **쓰기 잠금**(`accountDeletionLocks/{uid}`, 규칙과 서버 경로가 확인)을 건 뒤 위 1~6을 `drain` → `documents`(2·3·4·5) → `storage`(3) → `auth`(6) 네 단계로 묶고(Auth 삭제 전에 서버가 이어받을 상태를 기록), 단계마다 `accountDeletions/{uid 해시}`에 기록해 실패하면 같은 요청으로 이어서 끝낸다.

## 오너 결정 대기와 남은 확인

- ~~`src/agents/**` 컬렉션을 운영에서 쓰는지~~ → 배포 코드는 쓰지 않는다(3-2절). 남은 데이터가 있는지는 3-2절의 콘솔 확인 질문.
- ~~관리자 공용 콘텐츠에 작성자 uid가 남는지~~ → 3-1절. 대체 값 `deleted-user`로 구현.
- 이모티콘 스튜디오·제작 수신함·ERP 세무 화면이 위 표 밖의 경로를 쓰는지(헬퍼 함수로 경로를 만드는 곳은 이름 검색에 다 잡히지 않았다). 구현 전에 Firestore 에뮬레이터에 전 기능을 한 번씩 돌려 실제 생성 경로를 덤프해 이 표와 대조한다.
- ~~보관 기간·익명화 범위, 처리 기록 보관, 끝난 `video_studio_jobs`, 기기 로컬 파일~~ → 오너 결정(2026-12-03)대로 구현(활동 로그 1년, AI 비용 장부 5년, 처리 기록 3년, 영상 작업은 드레인 뒤 삭제, 기기 파일은 확인 뒤 삭제).
- **오너 결정 대기**: `agent_jobs`·`sub_agent_jobs`와 `src/agents` 컬렉션의 처리(3-2절 콘솔 확인 뒤). 지금 삭제 범위에 넣지 않았다.
- 코드로만 확인한 기능(위 ‘경로 대조 결과’)을 실행으로 확인하려면 Functions 에뮬레이터와 AI 제공자 모의 객체로 `hostingApi`를 돌리는 검사가 더 필요하다. 삭제 구현 전에 추가한다.
