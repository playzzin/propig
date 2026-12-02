# 사용자에 연결된 데이터 목록과 계정 삭제 시 처리 제안

계정 삭제(Play 정책 필수, 출시 점검표 A7)의 범위를 정하기 위한 목록이다. **운영 데이터는 읽지 않았다.** 코드(`src/**`, `functions/src/**`, `apps/habit-windows/**`, `android/**`), `firestore.rules`, `storage.rules`, `docs/**`만 근거로 했다. 처리 방식은 **제안**이며 오너가 정한다.

ProPig의 Firebase 계정은 corp·blog·shop·admin·ERP·스토리보드·영상·그뚠이 함께 쓴다. 그래서 두 가지를 나눠서 정한다.

- **공용 로그인 종료**: Firebase Authentication 사용자를 지우면 모든 ProPig 사이트와 그뚠뎃·그뚠앱의 로그인이 함께 끝난다(1절). 되돌릴 수 없다.
- **제품별 데이터 제거**: Firestore·Storage의 데이터는 제품마다 경로가 다르다(2~4절). 계정 전체 삭제라면 모두 지우고, 특정 제품만 그만 쓰는 경우라면 로그인은 남기고 그 제품의 경로만 지울 수 있다. 어느 쪽을 제공할지는 오너 결정(31번)이다.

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

## 1. Firebase Authentication

| 데이터 | 근거 | 제안 |
| --- | --- | --- |
| 계정(uid, 이메일, 표시 이름, 사진 URL, 로그인 제공자, 갱신 토큰) | `src/contexts/AuthContext.tsx`, Google·이메일 로그인 | **삭제** — 마지막 단계에서 `auth.deleteUser(uid)`. 갱신 토큰이 무효가 되어 그뚠뎃(DPAPI 보관 토큰)·그뚠앱·웹 세션이 다음 갱신 때 끊긴다 |
| 사용자 지정 클레임(데스크톱 채널) | `functions/src/habitDesktopAuth.ts` | 삭제(계정과 함께 사라짐) |

## 2. `pppp` 데이터베이스 `users/{uid}` 아래

`users/{uid}` 문서와 아래 하위 컬렉션 전체. 규칙상 대부분 사용자 와일드카드(`/{collectionId}/{document=**}`)를 타서 목록이 규칙에 다 나오지 않는다. 코드에서 찾은 이름이다.

| 하위 컬렉션 | 제품 | 근거 | 제안 |
| --- | --- | --- | --- |
| (문서 자체) `users/{uid}` | 공통 | `hostingAdminUsers.ts`(이메일·이름·사진·역할·사용 중지) | **삭제** |
| `todoListTasks`, `todoListCategories`, `todoWidgetSync` | 할 일 | `src/services`, 그뚠앱 위젯 | **삭제** |
| `habitTracker` | 습관 | 웹·그뚠뎃·그뚠앱 | **삭제** |
| `stickyNotes`, `memoNotifications` | 메모 | 웹·그뚠뎃·`memoReminders` | **삭제** |
| `bucketListItems`, `bucketListCategories` | 버킷리스트 | `bucketListService.ts` | **삭제** |
| `propigStore`(앱 등록·`marketView`), `propigCalculator` | 그뚠웹 | `dashboardPreferences.ts`, `PropigCalculator` | **삭제** |
| `pcWidgetSettings`, `pcWidgetDevices` | PC 위젯·PC 공유 | 그뚠뎃 REST | **삭제** |
| `devices/{id}` + `widgets`·`displays`·`changeRequests`·`changeSlots` | 그뚠 관제탑 | `firestore.rules` `match /devices` | **삭제** — 기존 `removeDevice` 순서(요청·슬롯·화면 → 위젯+기기 마지막 batch)를 그대로 쓴다. 규칙 우회가 필요 없으면 Admin SDK `recursiveDelete` |
| `geuttunSettings`, `geuttunPresets/{id}/widgets` | 그뚠 테마·조합 | 규칙 | **삭제** |
| `pushTargets` | 그뚠앱 FCM 토큰 | 규칙(관리자도 읽기 불가) | **삭제** |
| `geuttunWidgetReceipts` | 그뚠앱 쓰기 중복 방지 | `docs/geuttun-android-widgets.md` | **삭제** |
| `marketAccount/status` | 계정 시세 연결 상태 | `functions/src/marketAccount.ts` | **삭제** |
| `preferences/erpHome` | ERP 홈 | `hostingCoreRoutes.ts` | **삭제** |
| `youtubeAnalyses`, `youtubeCategories` | 유튜브 분석 | `src/services` | **삭제** |
| `imageStoryboards`, `storyboards` | 스토리보드 | `imageStoryboardService.ts`, 스토리보드 API | **삭제** — 진행 중 생성 작업이 있으면 먼저 취소·완료를 기다린다(`storyboardDeletion.ts`가 같은 절차를 가진다) |
| `storyboardArtifactCleanupCandidates` | 스토리보드 정리 | 규칙(서버 전용 쓰기) | **삭제** |
| 그 밖에 와일드카드로 쓰이는 이름 | — | — | **삭제**(Admin SDK `recursiveDelete(users/{uid})`가 이름과 상관없이 모두 지운다) |

## 3. 최상위 컬렉션 중 uid를 참조하는 문서

| 컬렉션 | 사용자 연결 필드 | 근거 | 제안 |
| --- | --- | --- | --- |
| `driveItems` | `ownerId` | 규칙 | **삭제** |
| `bookmarks`, `categories` | `userId` | 규칙 | **삭제** |
| `ai_generations` | `userId` | 규칙, `generateImage.ts` | **삭제**(Storage `ai_generations/{uid}/**`와 함께) |
| `video_studio_projects`, `video_studio_clips` | `userId` | 규칙 | **삭제**(Storage `video_studio/{uid}/**`와 함께) |
| `video_studio_jobs` | `userId` | 규칙(쓰기는 서버만) | 진행 중 작업은 먼저 취소·드레인한 뒤 **익명화**(비용·제공자 정산 근거), 끝난 작업은 **삭제** — 오너 결정 |
| `memoReminderJobs` | `userId` | `functions/src/triggers/memoReminders.ts` | **삭제** |
| `geuttunWidgetPushQueue/{uid}` | 문서 ID | `functions/src/geuttunWidgetPush.ts` | **삭제** |
| `marketAccountCredentials/{uid}` | 문서 ID(암호화한 시세 인증키) | `marketAccount.ts` | **삭제** |
| `onboardingInvitations/habitDesktopAuth/accounts/{sha256(uid)}`, `…/grants/{codeHash}`(`uid`) | uid 해시, uid | `habitDesktopAuth.ts` | **삭제**(grant는 수명이 짧지만 남은 것을 함께 지운다) |
| `onboardingInvitations/{id}` | `email`, 받은 uid | `onboardingInvitations.ts` | 이 사람에게 보낸 초대는 **삭제**, 이 사람이 보낸 초대의 보낸 사람 표시는 **익명화** |
| `admins/{uid}`, `userAccess/{uid}` | 문서 ID | 규칙 | **삭제** |
| `activityLogs` | `userId`, `email`, 경로 | `hostingCommon.ts` 활동 기록 | **익명화**(보안·운영 감사용으로 기간을 정해 보관 후 삭제) — 보관 기간 오너 결정 |
| `openrouter_usage` | 요청자 uid | `openrouterUsage.ts` | **익명화**(비용 장부) |
| `aiDailyBudgets`, `aiOperationReservations`(+`resultChunks`), `aiBudgetPolicies`, 그 `audit` | 키에 uid 포함(`imageBudgetKey(uid, …)`) | `imageBudgetOperations.ts`, 규칙 주석 “Financial policy and accounting” | **익명화** 보관(회계 장부). `resultChunks`(생성 결과 조각)는 **삭제** |
| `serverRateLimits`, `rateLimits` | uid 해시 키 | `security.ts` 등 | **만료**(창이 지나면 의미 없음) 또는 함께 **삭제** |
| `userPreferences`, `sessions`, `files`, `apiKeys`, `agentMetrics` | `userId` 등 | `src/agents/**`(에이전트 실험 코드) | 운영에서 쓰는지 **확인 필요**. 쓰면 **삭제**(`agentMetrics`는 익명화) |
| `corpPages`, `corpPageDrafts`, `corpPageVersions`, `albums`, `corpProjectBoards`, `menuSettings`, `system_settings`, `managedArtifacts*` | 작성·수정한 관리자 uid가 있을 수 있음 | 규칙(관리자 쓰기) | 공용 콘텐츠는 **유지**, 작성자 uid가 있으면 **익명화** |

## 4. Cloud Storage (`storage.rules`)

| 경로 | 제안 |
| --- | --- |
| `users/{uid}/**` | **삭제** |
| `drive/{uid}/**` | **삭제** |
| `ai_generations/{uid}/**` | **삭제** |
| `video_studio/{uid}/{projectId}/**` | **삭제**(진행 중 작업 드레인 뒤) |
| `drive/shared/**`, `images/albums/**`, `corp/**` | 공용. **유지**(이 사람이 올린 파일을 가려낼 메타데이터가 있는지 확인 필요) |

## 5. 기기·브라우저 안의 데이터 (서버 삭제로 지울 수 없음)

| 위치 | 내용 | 처리 |
| --- | --- | --- |
| 그뚠뎃 로그인 세션 파일(DPAPI로 암호화한 갱신 토큰) | 로그인 | 로그아웃(`FirebaseHabits.SignOut`)이 이 파일만 지운다. Auth 삭제 뒤에는 다음 갱신이 거부되어 연결 확인 안내가 뜬다 |
| 그뚠뎃 게스트 기록, 계정별 습관 장부, 메모·할 일 저널(대기 편집, 충돌·복구 사본, `UnreadableLegacyUtf16` 원문), `widget-state.json`(배치), `WidgetPresets/`(조합) | 오프라인 편집, 배치 | 로그아웃해도 남는다(다시 로그인하면 이어짐). 계정 삭제 때 이 PC의 계정별 파일을 지울지는 앱 쪽 작업(오너 결정) |
| 그뚠뎃 이전 버전 WebView2 프로필(이관 원본) | 이관 전 메모·할 일 원본 | 이관 뒤에도 키와 값을 그대로 둔다(`docs/geuttun-windows-resident-widget-handoff.md`). 정리 시점은 오너 결정 |
| 그뚠뎃 국내 증시 시세 캐시 `%LOCALAPPDATA%\ProPig\Habits\market-native-v1\<guest 또는 uid SHA-256 앞 16바이트 hex>.json`(#161, MSIX에서는 패키지 전용 위치로 가상화될 수 있음) | `NativeMarketSnapshot`: `Watchlist`(최대 3개, `Code`·`Name`·`Kind`), `Quotes`(`Code`·`Close`·`Change`·`Date`·`QuotedAt`), `ListRevision`, `Status`. 인증키·토큰·원본 응답 없음(`IsValid`가 허용 필드와 값 범위만 통과) | 로그아웃·계정 전환 때 **지우지 않는다**. 계정마다 파일이 달라 다른 계정이 읽지 않는다. 계정 삭제 때 이 PC의 해당 파일을 지울지 결정(오너 결정 대기) |
| 그뚠앱 위젯 캐시·대기열·`geuttun-device`, WebView 저장소 | 위젯 표시값, 대기 쓰기 | 로그아웃(`DashboardWidget.signOut`)·계정 변경 때 지운다. 삭제 흐름은 마지막에 로그아웃을 부르게 한다 |
| 웹 브라우저 사이트 데이터: localStorage·IndexedDB(`geuttun-market` 암호화 시세 키 등), 분석 쿠키 | 화면 설정, 시세 키, 분석 ID | 삭제 화면에서 로그아웃과 함께 지운다. 브라우저 사이트 데이터는 Windows·Android 앱 데이터와 저장 위치가 다르다 |

**설치 제거 때 무엇이 지워지는지는 아직 확정하지 않았다.** MSIX(Store·직접 설치)와 Play 설치, 사용자 데이터 폴더 위치에 따라 남는 파일이 다를 수 있으므로, 설치 형태별로 제거 후 남는 파일을 실기에서 확인한 뒤 이 표와 개인정보처리방침에 적는다.

## 6. 외부 서비스

| 서비스 | 내용 | 처리 |
| --- | --- | --- |
| Google Analytics for Firebase | 무작위 클라이언트 ID 기준 사용 기록. uid와 연결하지 않음 | 계정과 연결할 수 없어 개별 삭제 대상이 아니다. 보존 기간 설정으로 만료(개인정보처리방침에 적음) |
| Firebase Cloud Messaging | 등록 토큰 | `pushTargets` 삭제와 앱 로그아웃 시 토큰 폐기 |
| Sentry | 운영 배포에서 꺼져 있음(`DISABLE_SENTRY=true`) | 해당 없음 |
| OpenRouter 등 AI 제공자 | 생성 요청 내용(제공자 쪽 보관 정책) | 제공자 약관을 따른다. 개인정보처리방침의 위탁 항목에 적을지 오너 결정 |

## 7. 삭제 순서 제안 (구현할 때)

1. 진행 중 생성 작업(`video_studio_jobs`, 스토리보드, `aiOperationReservations`) 취소·완료 대기. 비용 장부는 익명화.
2. 최상위 컬렉션의 소유 문서 삭제·익명화(3절).
3. Storage 경로 삭제(4절).
4. `users/{uid}` 재귀 삭제(2절). `devices`는 기존 순서를 지킨다.
5. `marketAccountCredentials/{uid}`, `geuttunWidgetPushQueue/{uid}`, 데스크톱 로그인 기록 삭제.
6. Firebase Auth 사용자 삭제(마지막. 앞 단계가 실패하면 다시 실행할 수 있게 남겨 둔다).
7. 처리 기록: 삭제 요청 시각과 완료 시각만, uid 해시로 남긴다(분쟁 대응). 보관 기간 오너 결정.

## 확인 필요

- `src/agents/**`의 `sessions`·`files`·`apiKeys`·`userPreferences`·`agentMetrics`를 운영에서 쓰는지.
- 관리자 공용 콘텐츠(`corpPages` 등)와 공용 Storage에 작성자 uid가 남는지.
- 이모티콘 스튜디오·제작 수신함·ERP 세무 화면이 위 표 밖의 경로를 쓰는지(헬퍼 함수로 경로를 만드는 곳은 이름 검색에 다 잡히지 않았다). 구현 전에 Firestore 에뮬레이터에 전 기능을 한 번씩 돌려 실제 생성 경로를 덤프해 이 표와 대조한다.
- `activityLogs`, `openrouter_usage`, AI 비용 장부의 보관 기간.
