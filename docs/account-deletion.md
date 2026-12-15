# 계정 삭제 (출시 점검표 A7)

Google Play 정책상 앱 안에서 바로 계정을 삭제할 수 있어야 한다. 범위는 `docs/account-data-inventory.md`, 결정은 오너 결정(2026-12-03)을 따른다. 교차 검토(Codex 항목 53)에서 지적한 쓰기 경계·제작 작업·Auth 뒤 복구·그뚠 리셋·보관 기록·계정 전환을 반영했다.

| 오너 결정 | 구현 |
| --- | --- |
| 익명화해서 남기는 기록: 활동 로그 1년, AI 비용 장부 5년, 삭제 처리 기록 3년(uid 해시와 시각만) | 허용한 필드만으로 다시 쓴 기록에 `expireAt`을 적고, 매시간 예약 함수가 지난 문서를 지운다(Firestore TTL은 선택 승인 A7b) |
| 두 방식: 계정 전체 삭제, 그뚠 데이터만 지우기 | 호출 함수 `accountDeletion`의 `scope: 'account' \| 'geuttun'` |
| 기기에 남은 로컬 데이터는 사용자 확인 뒤 지움 | 삭제한 브라우저·Android 휴대폰은 완료 화면에서 묻는다. 삭제하지 않은 다른 브라우저·Android 휴대폰은 다음에 열 때(휴대폰 위젯은 새로 고치거나 보낼 때) 알아채고 그 계정의 업로드·푸시 등록을 바로 멈춘 뒤 묻는다([남겨 두기]는 30일 뒤 다시). 그뚠만 지운 경우 다른 기기는 리셋 전 표시용 캐시를 묻지 않고 새로 받고, 기기에서만 복구할 수 있는 것(보내지 못한 편집, 충돌·복구 사본, 초안, 시세 연결 키, 휴대폰의 보내지 못한 위젯 작업)은 보내지 않고 보관한 뒤 묻는다. 그뚠뎃과 자세한 규칙: `docs/account-deletion-device-contract.md` 4.2절 |
| 개인정보처리방침에 AI 제공자 위탁 | `/propig/privacy` 5절 |
| 익명화 대체 값: uid는 `deleted-user`, 이메일·이름은 비움 | `DELETED_USER`, `null` |

## 구성

| 부분 | 파일 |
| --- | --- |
| 범위·보관 기간·화면 문구(서버와 화면이 같은 값) | `functions/src/shared/accountDeletionCatalog.ts` (정적 내보내기는 `src/app/propig/account-deletion/accountDeletionCatalog.ts`에 이 파일을 복사해 넣는다) |
| 삭제 처리(잠금·단계·멱등·익명화·정리) | `functions/src/accountDeletion.ts` |
| 삭제 중 쓰기 잠금 | `functions/src/accountDeletionLock.ts`, 규칙 `firestore.rules`의 `geuttunWritable`·`accountWritable` |
| Cloud Functions: 호출 함수 `accountDeletion`, 매시간 `accountDeletionMaintenance` | `functions/src/accountDeletionFunctions.ts` (`asia-northeast3`, DB `pppp`) |
| 삭제 화면 `/propig/account-deletion` | `src/app/propig/account-deletion/` |
| 브라우저 로컬 정리, 그뚠 리셋 세대 확인 | `src/app/propig/_lib/geuttunLocalData.ts`, `src/app/propig/_lib/geuttunResetGuard.ts` |
| 진입점 | 계정 메뉴 ‘계정 삭제’(`src/components/ProfileButton.tsx`), 그뚠앱 아이콘 길게 누르기 ‘계정 삭제’(`android/app/src/main/res/xml/shortcuts.xml`), 개인정보처리방침 4절 링크 |
| Android 로컬 정리·리셋 세대 | `GeuttunWidgets.forgetAccount`, `WidgetStore.forgetAccount`·`applyGeuttunReset`, `WidgetRepository.flush`, `DeviceIdentity.forget` |
| 배포 | `.github/workflows/firebase-deploy.yml` ‘Deploy account deletion functions’(Hosting 전), `scripts/verify-firebase-deploy-functions.mjs`가 두 함수를 필수 목록으로 검사 |

## 처리 순서

새 요청은 **최근에 다시 로그인한 사용자만** 시작한다(ID 토큰 `auth_time` 5분 이내). 화면은 비밀번호 또는 Google로 다시 확인한 계정의 uid를 `expectedUid`로 보내고, 서버는 지금 인증한 uid와 다르면 `account-changed`로 거부한다. 확인 입력 ‘삭제’도 서버가 검사한다.

| 순서 | 하는 일 | 범위 |
| --- | --- | --- |
| 0. 잠금 | 요청을 접수하는 트랜잭션에서 `accountDeletionLocks/{uid}`(범위, uid 해시, 요청 ID, 만료)를 쓴다. 이후 아래 ‘쓰기 잠금’ | 둘 다 |
| 1. `drain` 진행 중 작업 정리 | 영상 작업을 **작업마다 트랜잭션으로** 다시 읽어, 대기 중이면 취소하고 워커가 잡고 있으면 취소를 요청한 뒤 끝날 때까지 `waiting`(15초 뒤 다시). 워커의 claim은 같은 잠금을 트랜잭션 안에서 읽으므로 잠금 뒤에는 새로 시작하지 못한다. 10분 안에 예약된 이미지 생성(`pending`)도 기다린다 | 전체 |
| 2. `documents` 문서 삭제·익명화 | 그뚠 데이터 삭제(두 범위 공통). 전체면 관리자 콘텐츠 작성자 익명화 → 보관 기록 다시 쓰기(아래) → 최상위 소유 문서·초대·권한·요청 제한 기록 삭제 → `users/{uid}` 재귀 삭제 | 둘 다 |
| 3. `storage` 파일 삭제 | `users/{uid}/`, `drive/{uid}/`, `ai_generations/{uid}/`, `video_studio/{uid}/` | 전체 |
| 4. `auth` 계정 삭제 | 먼저 작업 문서를 `phase: 'finishing'`(uid, `finishAfter`)으로 바꿔 **서버가 이어받을 수 있게 기록**한 뒤 Firebase Auth 사용자를 지운다 | 전체 |
| 완료 | 한 트랜잭션: `accountDeletionRecords/{sha256(uidHash:scope:requestId)}`에 `uidHash`·`requestedAt`·`completedAt`·`expireAt`(3년)만 쓴다. 전체면 작업을 `phase: 'sweep'`으로 바꾸고 잠금은 정리 때까지 둔다. 그뚠만이면 작업과 잠금을 지우고 `users/{uid}/accountState/geuttunReset`(`resetAt`, 요청 ID)을 남긴다 | 둘 다 |

- **단계 기록과 소유권**: `accountDeletions/{uidHash}`에 범위, 요청 ID, 단계, 끝난 단계, 상태, 요청 시각, 다시 로그인한 시각, 실행 임대(`runId`, `leaseUntil`)를 둔다. 진척·실패·완료 기록은 모두 **그 실행이 아직 `runId`를 가지고 있을 때만** 트랜잭션으로 쓴다. 임대가 끝나 다른 실행이 이어받았으면 이전 실행은 아무것도 쓰지 않고 멈춘다. uid 원문은 두지 않는다(`finishing`·`sweep` 단계만 예외, 아래).
- **이어서 끝내기**: 각 단계는 uid로 다시 조회해 지우거나 다시 쓰므로, 같은 요청을 다시 보내면 남은 것만 처리된다. 같은 로그인(같거나 더 새로운 `auth_time`)이면 24시간 안에 이어서 할 수 있고, 그 뒤에는 다시 로그인해야 한다. 화면은 실패를 보여 주고 ‘다시 시도’로 같은 요청 ID를 보낸다. 다시 열면 `op: 'status'`로 열린 요청을 찾아 ‘이어서 진행’을 보여 준다(다른 계정에는 보이지 않는다).
- **Auth 삭제 뒤 실패**: `finishing`에서 호출이 끝났거나 마지막 저장이 실패하면, 그 사용자는 다시 로그인할 수 없으므로 매시간 예약 함수(`finishPendingDeletions`)가 같은 방식으로 임대를 잡고 Auth 삭제(이미 없으면 성공)와 완료를 마친다. 그동안 같은 요청은 `running`을 받는다.
- **한 번 호출의 시간**: 7분이 지나면 다음 단계 전에 `running`을 돌려주고 화면이 바로 다시 부른다(함수 제한 9분).
- **멱등**: 같은 요청이 동시에 두 번 오면 임대를 가진 쪽만 실행하고 다른 쪽은 `running`을 받는다. 끝난 요청은 완료 기록(범위 포함 ID)이 있어 아무것도 하지 않고 `completed`를 돌려준다. 같은 요청 ID를 다른 범위로 보내면 완료로 보지 않는다. 진행 중인 요청이 있을 때 다른 요청 ID나 다른 범위는 거부한다. 지워진 계정의 새 요청은 `not-found`다.
- **실패 기록**: 로그에는 uid 해시, 단계, 오류 코드만 남긴다.
- **다른 범위의 같은 요청 ID**: 이미 끝난 요청 ID를 다른 범위로 보내면 `scope-mismatch`로 거부한다(완료로 답하지 않고, 새 삭제로 시작하지도 않는다).

## 삭제 중 쓰기 잠금

`accountDeletionLocks/{uid}`가 있는 동안:

| 경로 | 범위 `account`(전체) | 범위 `geuttun` |
| --- | --- | --- |
| Firestore 규칙: `users/{uid}` 문서와 모든 하위 컬렉션 쓰기(관리자 포함) | 거부 | 그뚠 하위 컬렉션만 거부(`geuttunUserCollections()`와 기기·위젯·화면·요청·슬롯·설정·조합·푸시 토큰·메모 알림) |
| 기기 하위(`devices/{id}`와 위젯·화면·요청·슬롯)의 **삭제** | 허용 | 허용. 만들기·고치기만 잠근다: 삭제는 데이터를 되살리지 못하고, 기기 제거는 한 묶음에 최대 500건을 지우는데 문서마다 잠금을 조회하면 규칙 평가가 느려져 클라이언트가 멈췄다(change-requests 검사) |
| Firestore 규칙: `users/{uid}` 문서의 그뚠 필드 `stickyNotesTagColors`(메모 태그 색상)·`memoCategoryNames`(메모 카테고리 이름) | 거부 | 그 필드를 바꾸는 쓰기만 거부(프로필 등 다른 필드는 허용) |
| Firestore 규칙: `driveItems`, `bookmarks`, `categories`, `ai_generations`, `video_studio_projects`, `video_studio_clips`, `video_studio_jobs` 쓰기 | 거부(**문서 소유자 기준**: `ownerId`/`userId`의 계정이 잠겨 있으면 관리자 쓰기도 거부. 넓은 관리자 쓰기 규칙에서 이 컬렉션들을 뺐다) | 허용 |
| 호스팅 API 전부(`hostingCommon.requireUser`), `analyzeBookmark`(`requireAuthenticatedUser`), `analyzeYoutubeVideo`, `extractBookmarkMetadata`·`extractBatchMetadata`, `adminStorage` | 거부(423 또는 `failed-precondition`) | 허용 |
| 그뚠 서버 경로: `accountMarket`(연결·해제 트랜잭션 안에서 잠금 확인), `setMemoReminder`와 알림 발송(트랜잭션 안), 그뚠뎃 로그인 연결 3종(승인·코드 교환·작업 공간 세션 트랜잭션 안에서 확인하고, 사용자 지정 토큰 발급 직전에 한 번 더 확인) | 거부 | 거부 |
| 위젯 푸시 대기열(`geuttunWidgetPushQueue`, 트리거) | 대기열을 만드는 트랜잭션에서 잠금을 읽고 만들지 않음 | 같음. 지움이 끝난 뒤에도 **리셋 시각 이전에 일어난 변경의 이벤트**(삭제 자체가 일으킨 늦은 트리거)는 대기열을 다시 만들지 않음. 대기열 항목은 첫 변경 때의 세대(`resetGen`)를 고정하고, **재시도와 예정 처리도 그 세대로 검사**한다: 지금 세대보다 오래된 항목·재시도는 보내지 않고 버리며 새 변경을 그런 항목에 합치지 않는다 |
| 영상 워커: claim·진행 저장·클립 저장(트랜잭션 안에서 잠금 확인) | claim 거부, 진행 중이면 취소로 처리 | 해당 없음 |
| 이미지·이모티콘 예약 | 예약 트랜잭션이 잠금을 읽고 거부(423) | 해당 없음 |
| 이미지·이모티콘 결과 기록 | 비용·상태만 예약에 정산하고 결과·조각·파일·메모리 캐시는 남기지 않는다. 결과를 먼저 저장한 뒤 마지막 트랜잭션에서 잠금을 보면 **그 실행이 쓴 조각과 결과 파일을 지운다.** 삭제 중에는 일별 예산 문서를 건드리지 않는다(삭제 단계가 이미 장부로 옮겼거나 옮길 문서라 uid 없는 예산 문서를 새로 만들지 않기 위해). 예약이 이미 장부로 옮겨졌으면 장부 항목(경로 해시 ID)에 최종 비용·상태를 **한 번만** 적는다(`budgetSettled`가 거짓일 때만, `lateSettledAt`) — 예약을 다시 만들지 않는다. 조각·결과 파일을 쓰기 **전에** 정리 기록(`aiResultCleanups/{경로 해시}`: 예약 경로·조각 여부·파일 경로, uid 없음)을 남기고, 결과를 예약에 남기면 마지막 트랜잭션에서, 지우면 다 지운 뒤에 그 기록을 지운다. 그 사이 실패하거나 프로세스가 끝나면 매시간 점검(`cleanupAbandonedResults`, 15분 넘은 기록)이 이어서 지운다 | 해당 없음 |

- 그뚠만 지우는 잠금은 완료와 함께 풀린다. 전체 삭제 잠금은 삭제 뒤 정리(아래)가 끝날 때 풀린다. 끝나지 않은 요청의 잠금은 그 요청과 함께 30일 뒤 만료된다(그 사이 사용자는 같은 화면에서 이어서 진행할 수 있다).
- **Storage 규칙에는 잠금이 없다.** Storage 규칙은 이름 있는 DB(`pppp`)의 문서를 읽을 수 없다. 삭제 전에 받은 토큰으로 올린 파일은 삭제 뒤 정리가 사용자 폴더 4곳을 다시 지운다.
- Next.js 서버의 옛 API 사본(`src/app/api/**`)은 운영에서 쓰지 않는다(`docs/api-runtime-boundary.json`, 운영은 `hostingApi`). 잠금을 넣지 않았다.
- 이미지 생성 응답의 프로세스 메모리 캐시(최대 2분)는 잠금 뒤에 새로 채우지 않는다. 이미 있던 항목은 2분 안에 사라진다.

## 전체 삭제 뒤 정리와 보관 만료 (`accountDeletionMaintenance`, 매시간)

각 부분과 각 작업은 따로 실패한다. 한 작업이 실패해도 나머지는 진행한다. 실패한 `finishing`/`sweep` 작업은 예정 시각(`finishAfter`/`sweepAfter`)을 1시간·2시간·4시간…(최대 하루) 뒤로 미루고 `failures`를 늘린다. 그래서 계속 실패하는 작업이 매시간 한 묶음(`sweep`·`finishing` 각각 최대 20개)의 앞자리를 차지해 다른 작업을 막지 않는다.

1. **이어받기**: `finishAfter`가 지난 `finishing` 작업을 마친다(위).
2. **늦은 쓰기 정리**: 삭제 전에 발급된 ID 토큰은 최대 1시간 유효하다. 완료 65분 뒤(`sweepAfter`) 첫 실행에서 **전체 삭제 목록 전부**(그뚠 데이터, 관리자 작성자, 보관 기록 다시 쓰기, 최상위 소유 문서·초대·권한·요청 제한, `users/{uid}`, Storage 폴더 4곳)를 한 번 더 실행한 뒤 잠금과 uid가 든 작업 문서를 지운다. **uid 원문의 보관**: 정리가 한 번에 성공하면 완료 뒤 약 2시간(65분 대기 + 매시간 실행 간격)이다. 정리가 실패하면 성공할 때까지 남는다: 실패할 때마다 다음 시도를 1·2·4…시간(최대 하루) 뒤로 미루고 `expireAt`도 그 시도 시각 + 7일로 늘리며, 보관 만료는 끝나지 않은 작업과 그 잠금을 지우지 않는다(아래 4·5). 정해진 상한은 없고, 계속 실패하는 작업은 운영 점검 대상이다(5).
3. **버려진 결과 정리**(`cleanupAbandonedResults`): 15분 넘게 남은 `aiResultCleanups` 기록마다, 예약이 그 콘텐츠를 **기록하고 있을 때만**(`resultChunkCount`, 같은 `resultStoragePath`) 기록을 지운다(그 뒤로는 `resultExpiresAt` 매일 정리가 맡는다). 예약이 아직 pending이고 기록이 2시간이 안 됐으면 기다린다(완료가 늦은 실행). 그 밖에는(예약 없음, 삭제 중, 이 콘텐츠를 참조하지 않는 종료 상태, 유예가 지난 pending) 조각·결과 파일을 지운 뒤 기록을 지운다. 예약이 있다는 것만으로는 기록을 지우지 않는다: 최종 트랜잭션 전에 멈춘 정상 생성은 참조도 만료 시각도 없는 콘텐츠를 남기기 때문이다.
4. **보관 기간 만료**: `activityLogs`, `aiCostLedger`, `aiDailyBudgets`, `aiOperationReservations`(하위 포함), `aiBudgetPolicies`(감사 하위 포함), `accountDeletionRecords`, `accountDeletions`, `accountDeletionLocks`에서 `expireAt`이 지난 문서를 지운다. `expireAt`이 없는 문서(다른 사용자의 기록)는 건드리지 않는다. **끝나지 않은 `finishing`/`sweep` 작업과 그 잠금은 `expireAt`이 지나도 지우지 않는다**(지우면 Auth 삭제·늦은 쓰기 정리가 영영 끝나지 않고 잠금도 사라진다).
5. **계속 실패하는 정리**(예: Storage 폴더 삭제가 권한·할당량 문제로 계속 실패): 작업은 하루 간격으로 계속 다시 시도되고 uid 원문이 든 작업 문서와 잠금은 성공할 때까지 남는다(그동안 쓰기는 계속 막힌다). 운영자는 `accountDeletions`에서 `failures`가 3 이상인 작업과 `[accountDeletion] sweep failed`/`finishing failed` 로그(uid 해시·오류 코드)를 보고 원인을 고친다. 하루 넘게 성공하지 못하면 개인정보 처리 지연으로 보고 A7 운영 점검에서 처리한다.

## 그뚠 데이터만 지우기의 범위

`GEUTTUN_USER_COLLECTIONS`(서버가 지우는 목록이자 화면이 보여 주는 목록의 근거):

- `users/{uid}` 아래: `habitTracker`(습관), `todoListTasks`·`todoListCategories`·`todoWidgetSync`(할 일), `stickyNotes`·`memoNotifications`(메모), `devices`(+`widgets`·`displays`·`changeRequests`·`changeSlots`, 관제탑 순서대로. 부모 문서가 없는 기기의 하위 문서도 `listDocuments`로 찾아 지운다), `geuttunPresets`(+`widgets`), `geuttunSettings`, `pushTargets`, `geuttunWidgetReceipts`, `pcWidgetSettings`·`pcWidgetDevices`(PC 위젯 공유), `bucketListItems`·`bucketListCategories`(버킷리스트 데이터, 화면을 빼도(#173) 남는 데이터), `propigStore`(대시보드 앱 등록·관심 종목 목록 `marketView`), `propigCalculator`, `marketAccount`(관심 종목 계정 연결)
- 최상위: `memoReminderJobs`(`userId`), `marketAccountCredentials/{uid}`, `geuttunWidgetPushQueue/{uid}`, `onboardingInvitations/habitDesktopAuth/accounts/{sha256(uid)}`와 `grants`(`uid`)
- `users/{uid}` 문서의 그뚠 필드: `stickyNotesTagColors`(메모 태그 색상), `memoCategoryNames`(색=카테고리의 이름)와 그 쓰기가 싣는 리셋 세대 `geuttunGen`·`geuttunGenAt`(`GEUTTUN_USER_ROOT_FIELDS`, `docs/account-deletion-device-contract.md` 4.2절). 문서의 다른 필드는 남긴다.
- 남는 것: Auth 계정, `users/{uid}` 문서(그뚠 필드 제외), 다른 사이트의 기록, 업로드한 파일, **삭제 표시** `users/{uid}/accountState/geuttunReset`(계정이 있는 동안. 기기가 리셋 전 작업을 다시 올리지 않게 하는 세대 값)
- **리셋 세대**: 이 브라우저(`geuttunResetGuard`, 메모·할 일 저널 업로드 직전에 매번 서버에서 읽고(시간 캐시 없음, 동시에 기다린 호출은 같은 결과), **각 쓰기 트랜잭션 안에서 표시 문서를 다시 읽어** 그 편집을 큐에 넣을 때 고정한 세대(메모 행·할 일 항목의 `resetGen`, `assertQueuedGeneration`)보다 새 리셋이면 그 쓰기를 취소하고 버린다. 공유 저장소의 "적용한 세대"와 비교하지 않는다: 다른 탭이 먼저 리셋을 적용해 그 값을 올려도, 이 탭이 이미 읽어 둔 옛 편집은 고정된 세대로 걸러진다. 할 일 저널은 확인 뒤 대기열을 다시 읽어 그 사이 버려진 항목을 보내지 않는다)와 그뚠앱(`WidgetRepository.flush`, 대기 쓰기 전송 직전)은 `resetAt`을 마지막으로 적용한 값과 비교한다. 더 새로우면 그 계정의 대기 작업과 사본을 버리고 세대를 기록한다. 세대를 처음 보는 기기에 대기 작업이 있으면 리셋 전후를 구별할 수 없으므로 버린다. 세대를 읽지 못하면 올리지 않고 다음에 다시 시도한다. 그뚠뎃은 계약 문서 2.2절대로 구현한다(Codex).

## 익명화해서 남기는 기록

원래 문서를 고치지 않고 **허용한 필드만으로 다시 쓴다.** 자유 형식 필드(요약 문장, 세부 내용, 메모), 경로, 작업 번호, 요청 지문, uid로 만든 키, 결과 해시는 남지 않는다.

| 기록 | 남기는 필드 | 보관 |
| --- | --- | --- |
| `activityLogs`(이 사람이 한 작업, `actor.uid`) | `action`, `createdAt`, `actor.role`·`actor.isAdmin`, `target.type`(대상이 본인이면 `target.id: deleted-user`), `actor.uid: deleted-user`. `summary`·`route`·`userAgent`는 `null`, `metadata`는 `{}` | 1년 |
| `activityLogs`(관리자가 이 사람에게 한 작업, `target.id`) | 위와 같고, 행동한 관리자(`actor`)와 그 브라우저 정보는 남긴다. 요약·세부 내용은 이 사람을 가리키므로 지운다 | 1년 |
| `aiCostLedger`(새 장부) ← `aiDailyBudgets` | `source: 'aiDailyBudget'`, `date`, `spentUsd`, `reservedUsd`, `limitUsd`, `updatedAt` | 5년 |
| `aiCostLedger` ← `aiOperationReservations` | `operation`, `status`, `model`·`modelUsed`·`provider`, `budgetDate`, `reservedUsd`·`estimatedCostUsd`·`chargedUsd`·`costUsd`, `budgetSettled`, `createdAt`·`updatedAt`, 수동 정산의 `decision`·`actualCostUsd`·`previousAccounted`·`at`(메모·처리한 관리자 제외) | 5년 |
| `aiCostLedger` ← `aiBudgetPolicies/{sha256(uid)}`와 `audit` | 한도 `dailyLimitUsd`, `updatedAt` / 변경 `operation`·`at`·`previousDailyLimitUsd`·`dailyLimitUsd` | 5년 |
| `accountDeletionRecords` | `uidHash`, `requestedAt`, `completedAt`, `expireAt` | 3년 |
| 관리자 공용 콘텐츠(인벤토리 3-1절) | 콘텐츠는 그대로, `corpProjectBoards.updatedBy/updatedByEmail`, `managedArtifacts(+Contents/Paths).createdBy/updatedBy`, `menuSettings`·`system_settings`·`userAccess`·`aiBudgetPolicies`의 `updatedBy`(uid 또는 지금 이메일과 같을 때), 다른 정책 `audit.actor`, 보낸 초대 `createdBy` → `deleted-user`, 이메일·이름 `null` | 콘텐츠가 있는 동안 |

- **장부로 옮기는 순서**: 예약마다 결과 조각과 결과 파일을 먼저 지운다(멈추면 예약이 남아 다음 실행이 다시 한다). 그다음 **한 트랜잭션에서 예약을 다시 읽어** 그 값으로 장부 항목을 쓰고 예약을 지운다. 첫 조회 뒤 확정된 비용(`chargedUsd`, `budgetSettled`)이 조회 당시 값에 가려지지 않는다. 일별 예산도 같은 방식으로 옮긴다.
- 장부 항목의 ID는 원래 문서 경로에서 다시 만든 해시라 원래 키나 uid로 되돌아가지 않는다. 원래 예약·일별·정책 문서와 결과 조각·결과 파일(`ai-operation-results/<키 해시>.json.gz`)은 지운다.
- 남기는 연계 값은 없다. 장부는 관리자 화면의 사용자별 예산 화면에서 더는 보이지 않고, 회계 합계용으로만 남는다.
- `openrouter_usage`는 사용자 식별자를 저장하지 않으므로(`functions/src/openrouterUsage.ts`) 바꿀 것이 없다.

처리하지 않는 것(이유):

- `src/agents/**` 실험 컬렉션과 `agent_jobs`·`sub_agent_jobs`: 배포 코드가 쓰지 않는다(인벤토리 3-2절). 오너 콘솔 확인 질문으로 남아 있다.
- 예전 AI 설정 화면이 `system_settings/ai.updatedBy`에 남긴 **표시 이름**: 누가 쓴 것인지 증명할 수 없어 바꾸지 않는다(uid·지금 이메일과 같을 때만 바꾼다).
- 공용 Storage(`drive/shared`, `images/albums`, `corp`): 올린 사람을 가려낼 정보가 없다(인벤토리 4절).
- `users/{uid}` 밖의 Next 서버 사본 경로(위 ‘쓰기 잠금’ 참고).

## 비동기 경계 점검 (재검토 c43f3c7 뒤)

삭제·리셋이 걸리는 비동기 경계마다 다섯 상황을 넣어 본 결과. **수정**은 이번에 고친 것(검사 있음), **안전**은 기존 구조로 막히는 것, **허용**은 남겨 두는 것(이유 포함). 앞선 라운드에서 고친 것은 그 라운드를 적었다.

| 경계 | 그 사이 계정 전환 | 다른 탭·기기의 리셋 | 프로세스 강제 종료 | 중복 실행 | 구형 데이터(새 필드 없음) |
| --- | --- | --- | --- | --- | --- |
| 웹 메모 저널: 리셋 확인 → 행 읽기 → 쓰기 트랜잭션 (`desktopMemoJournal.send`) | 안전: 트랜잭션 안팎에서 같은 Auth 사용자 객체·uid 확인(`check`) | 안전(R4): 행에 고정한 `resetGen`과 트랜잭션 안 표시 비교. **수정**: 이미 적용된 리셋으로 거부되면 그 세대 이전 행만 버리고 다른 탭이 리셋 뒤 만든 편집은 남김(`discardForReset`의 `dropStale`) | 안전: 행이 남아 다음 패스가 다시 보냄. 서버 쓰기는 `base` 비교라 두 번 적용되지 않음 | 안전: 탭 간 `navigator.locks` 동기화 잠금 | **수정**: `resetGen`이 없는 행은 가장 오래된 세대(공유 "적용한 세대"를 쓰기 때 읽지 않음). 다시 저장해도 null 유지 |
| 웹 할 일 저널 drain (`desktopTodoJournal`) | 안전: `active()`, 트랜잭션 안 `stillCurrent` | 안전(R4): 항목 `resetGen` 고정·트랜잭션 안 비교. **수정**: 이미 적용된 리셋이면 그 세대 이전 항목(대기·충돌)만 버림 | 안전: IndexedDB 저널 유지, `todoWidgetSync` 커서로 재전송 멱등 | 안전: 계정별 리더 잠금 | **수정**: `resetGen` 없음 = 가장 오래됨 |
| 웹 리셋 확인 패스 (`applyGeuttunReset`) | 안전: uid별 | 안전(R3): 매번 서버 읽기 | 안전: 지운 뒤 세대 기록 전에 끝나면 다음 패스가 다시 지움 | 안전(R3): 같은 읽기 공유 | 안전: 세대를 처음 보는 브라우저의 대기 작업은 버림 |
| 웹 기기 로컬 정리 (`finishDeviceCleanup`) | 안전(R3): 단계마다 현재 uid 재확인 | 해당 없음 | **수정**: 동의한 정리를 동의마다 따로 먼저 기록(`geuttun-local-cleanup:v1:<동의 ID>` = 범위·uid)하고, 끝나지 않으면 다음 시작 때 기록마다 이어서 지움(`resumeLocalCleanup`). 끝난 정리는 자기 기록만 지운다: 두 계정이 각각 동의하고 둘 다 멈춰도 둘 다 이어지고, 같은 계정의 그뚠만 정리가 먼저 끝나도 전체 정리 기록은 남는다(재검토 72dadc3) | 안전: 같은 정리 반복은 멱등 | 안전(R4): 정확한 소유 키(`keyOwnedBy`) |
| 로그아웃 (`AuthContext.logoutAccount`) | 웹: 안전(R4) 단계마다 같은 사용자 객체. 네이티브: **수정** 확인과 종료를 한 네이티브 호출에서(`DashboardWidget.signOutAccount` → `GeuttunWidgets.signOutNativeAccount`) | 해당 없음 | 안전: 삭제된 계정은 다음 토큰 갱신에서 세션이 끝남(`USER_NOT_FOUND`) | 안전: 두 번째는 세션이 없어 아무것도 안 함 | 허용: `signOutAccount`가 없는 이전 앱만 조회 뒤 종료(이전 방식, 새 앱으로 올리면 사라짐). 새 앱에서 이 호출이 다른 이유로 실패하면 이전 방식으로 가지 않고 네이티브 로그아웃을 건너뛴다(`isMissingNativeMethod`: 오류 코드가 있으면 그 코드만 본다 — `UNIMPLEMENTED`만 이전 앱, `UNAVAILABLE` 등은 일시 장애. 코드가 없을 때는 "not implemented"류 문구만 이전 앱으로 인정하고 "not available"은 인정하지 않는다): 따로 조회·종료하면 그 사이 바뀐 세션을 끝낼 수 있고, 삭제된 계정의 네이티브 세션은 다음 토큰 갱신(`USER_NOT_FOUND`)에서 어차피 끝난다 |
| Android 로그아웃 준비 (`GeuttunWidgets.prepareSignOut`) | **수정**: 시작할 때 소유자·세션을 잡고, 푸시 해제(최대 10초) 뒤 같은 소유자·세션일 때만 위젯 데이터를 놓음(`WidgetStore.releaseOwner`). 그 사이 확인된 다른 계정은 캐시·큐를 유지하고 푸시를 다시 등록 | 해당 없음 | 안전: 놓기 전에 끝나면 다음 시작 때 웹이 `setAccount(null)`로 정리 | 안전: 두 번째는 소유자가 달라 아무것도 안 함 | 안전: 세션 없는 이전 소유자는 null 세션끼리 비교 |
| Android 계정 정리 (`forgetAccount`) | 안전: 잠금 안에서 `owner == uid`일 때만 소유자 정리, 그 uid 키만. **수정**: FCM 토큰을 지운 뒤 다른 계정이 확인돼 있으면 다시 등록 | 해당 없음 | **수정**: 웹 기록으로 다음 시작 때 다시 실행 | 안전: 멱등 | 해당 없음 |
| Android 대기 쓰기 flush (`WidgetRepository.flush`) | 안전: 다른 uid 항목은 버림 | **수정**: 큐에 넣을 때 `resetGen` 고정(`WidgetStore.enqueue`), 항목마다 서버 세대를 다시 읽고 Firestore 트랜잭션 안에서도 비교(`ResetGuard`, `guardReset`). 이미 적용된 리셋이면 그 세대 이전 항목만 버림(`dropBeforeReset`) | 안전: 큐 유지, 토글은 최종 상태·메모는 영수증·할 일 추가는 존재 확인으로 재전송 멱등 | 안전: 같은 이유로 멱등 | **수정**: `resetGen` 없음 = 가장 오래됨 |
| Functions 예약 (`reserveImageOperation`) | 해당 없음(uid 고정) | 해당 없음(그뚠 데이터 아님) | 안전: pending 예약은 삭제 drain이 10분 기다린 뒤 장부로 옮김 | 안전: 같은 키 멱등 | 해당 없음 |
| Functions 결과 저장 (`finishImageOperation`) | 해당 없음 | 해당 없음 | **수정**: 정리 기록은 결과가 예약에 확정되거나 청소가 끝날 때만 지움. 확정 전 콘텐츠는 기록이 계속 추적하고, pending이면 2시간 유예 뒤 지움 | 안전: pending 동안 같은 키의 새 생성은 거부 | 해당 없음 |
| Functions 장부 이동 (`anonymizeKeptRecords`) | 해당 없음 | 해당 없음 | 안전: 콘텐츠 먼저 지우고 이동은 트랜잭션, 멈추면 예약이 남아 다시 | 안전(R4): 트랜잭션 안에서 최신 값, 이미 옮겨졌으면 건너뜀 | 해당 없음 |
| Functions 늦은 정산 | 해당 없음 | 해당 없음 | 안전: 트랜잭션 | 안전(R3): `budgetSettled`가 거짓일 때 한 번 | 해당 없음 |
| Functions 정리 기록 처리 (`cleanupAbandonedResults`) | 해당 없음 | 해당 없음 | 안전: 기록이 남아 다음 실행 | 안전: `maxInstances: 1`, 삭제 멱등 | 해당 없음(새 컬렉션) |
| Functions 위젯 푸시 큐·재시도·예정 처리 | 해당 없음 | 안전(R4): 첫 변경의 세대 고정 | 허용: 클레임 뒤 전송 전에 끝나면 그 푸시 하나가 빠진다(내용 없는 새로고침 신호, 다음 변경 때 다시 감) | 안전: 클레임 트랜잭션 | 안전: `resetGen` 없음 = 0, 리셋 뒤에는 버림 |
| Functions 삭제 작업(임대·`finishing`·`sweep`) | 안전(R1): `expectedUid` | 해당 없음 | 안전(R2·R3): 단계 기록, 이어받기, 실패 미루기 | 안전(R2): `runId` 임대 | 안전: 끝나지 않은 작업은 보관 만료가 지우지 않음 |

## 검증 (에뮬레이터만)

```bash
npm run build --prefix functions
# Java 21(JAVA_HOME), Firebase CLI(FIREBASE_BIN 또는 PATH의 firebase)
node scripts/run-account-deletion-emulator.mjs
node scripts/verify-geuttun-local-cleanup.mjs
```

`demo-propig-account-deletion`의 Auth·Firestore·Storage·Functions 에뮬레이터를 전용 포트(19231, 8231, 19232, 15231, 허브 14631)로 띄우고, 삭제 함수 두 개만 올린 임시 소스로 실제 호출 함수를 HTTP로 부른다. 합성 사용자만 쓴다. 33개 묶음(묶음마다 PASS/FAIL, 하나라도 실패하면 종료 1):

- 거부(재인증·확인 입력·범위), **계정 전환(expectedUid)**
- 그뚠만 삭제, **부모 없는 기기 하위 문서**, 같은 요청 병렬 두 번
- **쓰기 잠금**(전체: 규칙으로 모든 쓰기 거부·서버 경로 잠금 확인 / 그뚠만: 그뚠 경로만 거부)
- **claim과 drain 경합**(삭제가 시작된 뒤 실제 `processQueuedVideoStudioJob`이 claim하지 못함)
- **늦은 AI 결과**(실제 `finishImageOperation`: 삭제 중엔 비용만 정산, 장부로 옮긴 뒤엔 아무것도 쓰지 않음)
- 진행 중 작업 대기, 중간 실패와 재실행, 기기 신호(토큰 갱신·`accounts:lookup`), 전체 삭제 범위
- **보관 기록 허용 필드**(로그 요약·세부·경로 제거, 장부에 작업 번호·지문·결과·메모·uid 없음, 기간)
- 관리자 작성자, **완료 기록과 범위**(같은 ID 다른 범위는 완료가 아님)
- **Auth 삭제 뒤 마지막 저장 실패 → 예정 작업이 이어받기**, **임대 소유권**(이어받힌 실행은 덮어쓰지 않음)
- **재검토(0e6e816) 추가 6개**: 그뚠만 지울 때 `stickyNotesTagColors` 삭제와 잠금 중 그 필드만 거부·다른 범위 같은 ID 거부, 관리자가 잠긴 계정 소유 문서(북마크·드라이브·영상 작업)를 쓰지 못함, 위젯 푸시 대기열(잠금 중·리셋 이전 이벤트는 만들지 않음, 리셋 뒤 새 변경은 보냄), AI 예약(잠금 중 예약 거부, 첫 확인 뒤 잠금이면 쓴 조각 삭제·일별 예산 그대로, 장부로 옮긴 뒤 늦은 비용은 장부에 한 번만), 그뚠뎃 로그인·시세·메모 알림의 트랜잭션 안 잠금 확인(소스 검사), 실패 작업 미루기와 보관 만료가 끝나지 않은 작업·잠금을 남김
- **재검토(b61f6e5) 추가 3개**: 푸시 세대(리셋 전에 쌓인 항목은 예정 처리와 재시도 모두 보내지 않음, 리셋 뒤 변경은 보냄), 장부 이동 경합(삭제가 예약을 조회한 뒤 결과 파일을 지우는 사이 실제 `finishImageOperation`이 비용을 확정해도 장부에 확정 값), 정리 기록(마지막 확인 전에 죽은 실행의 조각, 지우는 도중 죽은 실행의 결과 파일을 점검이 지움, 15분 전에는 건드리지 않음, 남긴 결과에는 기록 없음)
- **재검토(c43f3c7) 추가 1개**: 정상 생성이 결과를 저장하고 최종 트랜잭션 전에 죽으면 기록이 계속 추적한다(16분: 유지, pending 예약), 3시간 뒤 조각을 지운다, 이 콘텐츠를 참조하지 않고 끝난 예약은 바로 지운다
- **삭제 뒤 정리 전체 목록**(늦은 북마크·드라이브·AI·영상·로그·장부·파일, 실패하는 작업이 있어도 나머지 진행), 보관 만료, 다른 사용자 그대로, 규칙(잠금·장부 포함)

**고치기 전과 후**: 같은 검사를 검토 커밋 `eadf01d`(호출 스키마가 새 `expectedUid` 필드를 받아들이게 하고 결과 기록 함수를 검사에서 부를 수 있게만 한 임시 작업 트리)에서 돌리면 기존 9개만 통과하고 새 경계 14개가 실패한다(계정 전환 요청이 그 계정을 실제로 지움, 잠금 없음, claim 성공, 늦은 결과 저장, 다른 범위의 같은 ID를 완료로 답함, Auth 뒤 실패가 없던 일처럼 완료, 임대 덮어쓰기, 정리가 북마크를 남기고 잘못된 작업 하나에 멈춤 등). 고친 코드에서는 23개 모두 통과한다. 재검토(`0e6e816`) 뒤 같은 방식으로 `0e6e816` 작업 트리에서 29개 묶음을 돌리면 22개만 통과하고 새 6개와 다른 범위 같은 ID 검사가 실패한다. 고친 코드에서는 29개 모두 통과한다. 재검토(`b61f6e5`) 뒤 `b61f6e5` 작업 트리에서 32개 묶음을 돌리면 28개만 통과한다: 푸시 세대(옛 항목이 전송됨)와 장부 이동(조회 당시 값이 장부에 남음)은 실제 결함으로 실패하고, 정리 기록과 기존 AI 예약 묶음은 이전 코드에 그 시험 지점(hook)과 기록이 없어 실패한다. 재검토(`c43f3c7`) 뒤 `c43f3c7` 작업 트리에서 33개를 돌리면 새 묶음이 실패한다(16분 시점에 pending 예약의 기록을 "released"로 지움).

`scripts/verify-geuttun-local-cleanup.mjs`: 그뚠만 지울 때 이 계정의 그뚠 키 11개만 지우고 이모티콘 초안, 스토리보드 프리셋, 지원서 초안, 다른 계정, 게스트, 기기 설정은 남는지, 전체 삭제 때는 그 계정의 다른 키까지 지우는지, 읽을 수 없는 저장소는 실패로 알리는지, 리셋 세대 판단, **직전 확인 뒤 생긴 리셋을 다음 확인이 찾는지(시간 캐시 없음), 동시에 기다린 두 호출이 같은 버림 결과를 받는지, 쓰기 순간 확인**, 그리고 **계정 묶음**(다른 계정에 열린 요청을 보이지 않음, 휴대폰 정리 중 계정이 바뀌면 새 계정을 로그아웃하거나 지우지 않음). **세대 고정**(다른 탭이 리셋을 적용한 뒤에도 그 전에 큐에 넣은 편집은 거부), **묶인 로그아웃**(삭제한 계정의 네이티브 로그아웃 도중 다른 계정이 로그인하면 그 웹 세션은 끝내지 않음, `signOutBoundSession`·`AuthContext.logoutAccount`), **정확한 소유 키**(전체 삭제가 `user1`의 키만 지우고 `user12`의 키는 남김, `keyOwnedBy`). 이전 접두사 방식은 이 다섯 종류를 모두 지웠다. `GUARD_SOURCE=<이전 guard 파일>`로 `0e6e816`의 guard를 넣으면 늦은 리셋 검사에서 실패한다.

화면: 개발 서버를 `NEXT_PUBLIC_PROPIG_LOCAL_EMULATORS=true`, `NEXT_PUBLIC_FIREBASE_PROJECT_ID=demo-propig-local`로 띄운 뒤

```bash
GEUTTUN_QA_BASE_URL=http://127.0.0.1:<포트> ACCOUNT_DELETION_PROJECT=demo-propig-local \
  node scripts/run-account-deletion-emulator.mjs scripts/verify-account-deletion-browser.mjs
```

Chromium 1440px·390px에서 로그아웃·로그인(두 범위)·완료 화면의 가로 넘침·잘림과 axe(WCAG 2.1 A/AA), 화면으로 그뚠만 삭제(1440px, 이 계정의 그뚠 키와 시세 기록만 지워지고 다른 제품 초안·다른 계정 기록은 남는지), **계정 전환**(A의 열린 요청이 로그아웃 뒤 B에게 보이지 않음), **두 탭**(탭 1에서 C의 전체 삭제가 끝난 뒤 정리 전에 탭 2에서 D로 로그인하면 탭 1은 C에 묶인 상태를 버리고, D는 로그인과 사본을 유지), 전체 삭제(390px, 틀린 비밀번호 거부 포함)를 끝까지 한다. 개발 서버의 에뮬레이터 주소를 이 검사의 포트로 바꾸고 그 밖의 요청은 모두 막는다.

Android: `AccountDeletionTest`(다른 계정 보존, 현재 계정 정리, 리셋 전 대기 쓰기 미전송, 세대를 못 읽으면 전송하지 않음, 적용한 세대 뒤 새 작업 전송, **비우는 도중 다른 기기의 리셋이 끝나면 남은 옛 쓰기를 보내지 않음, 로그아웃의 푸시 해제를 기다리는 동안 확인된 다른 계정의 소유·세션·대기 쓰기를 지우지 않음, 네이티브 로그아웃은 그 uid일 때만, 큐 항목의 세대 고정과 세대 없는 항목은 가장 오래됨, 이미 적용된 리셋은 그 세대 이전 항목만 버림**)를 PR CI가 돌린다. 앞의 두 검사는 `c43f3c7` 코드에서 실패한다(검사용 브랜치 `codex/9950x-account-deletion-a7-probe`).

**다른 기기**(계약 4.2절):

- `scripts/verify-account-deletion-other-device.mjs`: 신호 판단(`USER_NOT_FOUND`만 삭제, lookup 확인 단계, 오프라인·5xx·다른 400·사용 중지·만료된 ID 토큰은 삭제 아님), 질문 기록(한 번, 이메일 보강, [남겨 두기] 30일, 깨진 기록), 감지(업로드 중지가 질문보다 먼저, 같은 계정이 다시 로그인하면 기록하지 않음, 동시 확인 한 번, 알 수 없음은 재시도), 정리(그 계정만, 로그인 중이면 거부, 휴대폰 정리 실패 시 다음 시작에서 이어서), 시작 때 그뚠 리셋(표시용 캐시는 바로 정리, 기기에서만 복구할 수 있는 것은 보관하고 그뚠 질문 기록, 제자리에 둘 것은 유지, 리셋 뒤 사본·다른 계정 유지, 못 읽으면 그대로, 기다리던 저널도 결과를 받음, [지우기]는 보관한 것만), 질문 고르기(IndexedDB나 읽을 수 없는 저장소가 있으면 질문 유지, 전체 삭제 질문이 그뚠 질문을 대신함). `SOURCE_ROOT=<7996509 작업 트리>`로 돌리면 그뚠 리셋·질문 고르기 묶음이 실패한다.
- `node scripts/run-account-deletion-emulator.mjs scripts/verify-account-deletion-other-device-emulator.mjs`: 두 기기. 기기 A가 실제 `accountDeletion`으로 지우고 기기 B가 앱 모듈로 Auth·Firestore 에뮬레이터에 묻는다(전체 삭제: 감지·업로드 중지·질문·그 계정만 정리, 오프라인은 삭제 아님. 그뚠만: 로그인 유지, 시작 때 캐시는 정리하고 스티커 메모 저장소는 보관, 그뚠 질문 기록, 동의 뒤 보관한 것만 정리, 다른 제품 기록 유지).
- `scripts/verify-account-deletion-other-device-browser.mjs`: Chromium 두 프로필(위 화면 검사와 같은 개발 서버). 프로필 B가 로그인해 사본을 둔 뒤 다른 곳에서 삭제하고 B를 다시 연다. 전체 삭제는 1440px·390px에서 질문 카드(axe WCAG 2.1 A/AA, 넘침 없음), [남겨 두기]는 다음 시작에 다시 묻지 않음, [지우기]는 그 계정만. **IndexedDB에만 남은 계정**(할 일 저널·시세 연결만 있어도 질문, 다시 열어도 유지, 동의 뒤 그 계정 레코드만 정리). 그뚠만은 로그인 유지, 초안·시세 키 보관과 그뚠 질문([남겨 두기]는 다음 시작에 다시 묻지 않음), 보관할 것이 없으면 캐시만 새로 받고 한 번 알림(390px).
- Android: `OtherDeviceDeletionTest` 14개(Auth 변경 → `setAccount(null)` → 삭제 표시 → 다른 계정 `setAccount`를 거쳐도 삭제된 계정의 대기열이 보관되고 동의 때만 지워짐, 로그아웃한 계정의 대기열이 다시 로그인하면 돌아옴, 그뚠 리셋은 이전 쓰기를 보관하고 다시 로그인해도 보내지 않으며 `clearHeldWork`로만 지움, 비우는 도중 리셋이면 나머지를 보관, 오류 코드 판단, flush 전 삭제 감지 시 전송 없음·대기열 유지·계정 사용 중지, 일시 오류는 삭제 아님, 새로 고침 전 감지 시 읽기·저장 없음, 다른 계정 flush가 삭제된 계정 대기열을 지우지 않음, 웹 화면의 표시와 정리, 다른 계정은 계속 동작, 처음 보는 리셋이 리셋 전 캐시만 지움, 새로 고침 전 리셋 적용, 리셋을 못 읽으면 그대로).

GitHub Actions: `.github/workflows/account-deletion-emulator.yml`이 관련 파일이 바뀐 PR에서 에뮬레이터 검사, 로컬 정리 검사, 다른 기기 검사(노드·두 기기 에뮬레이터·Chromium 두 프로필)를 돌린다.

## 운영 전에 승인할 것

출시 점검표 A7a~A7d(`docs/geuttun-release-checklist.md`). 규칙(잠금 포함)은 A1과 함께 배포한다.
