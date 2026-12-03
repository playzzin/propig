# 계정 삭제 (출시 점검표 A7)

Google Play 정책상 앱 안에서 바로 계정을 삭제할 수 있어야 한다. 범위는 `docs/account-data-inventory.md`, 결정은 오너 결정(2026-12-03)을 따른다.

| 오너 결정 | 구현 |
| --- | --- |
| 익명화해서 남기는 기록: 활동 로그 1년, AI 비용 장부 5년, 삭제 처리 기록 3년(uid 해시와 시각만) | 남기는 문서에 `expireAt`을 적고, 예약 함수가 지난 문서를 지운다(Firestore TTL 정책은 배포 때 승인 항목 A7b) |
| 두 방식: 계정 전체 삭제, 그뚠 데이터만 지우기 | 호출 함수 `accountDeletion`의 `scope: 'account' \| 'geuttun'` |
| 기기에 남은 로컬 데이터는 사용자 확인 뒤 지움 | 웹·Android는 삭제가 끝난 화면에서 묻는다. 다른 기기의 계약: `docs/account-deletion-device-contract.md` |
| 개인정보처리방침에 AI 제공자 위탁 | `/propig/privacy` 5절 |
| 익명화 대체 값: uid는 `deleted-user`, 이메일·이름은 비움 | `DELETED_USER`, `null` |

## 구성

| 부분 | 파일 |
| --- | --- |
| 범위·보관 기간·화면 문구(서버와 화면이 같은 값을 씀) | `functions/src/shared/accountDeletionCatalog.ts` |
| 삭제 처리(단계·멱등·익명화·정리) | `functions/src/accountDeletion.ts` |
| Cloud Functions: 호출 함수 `accountDeletion`, 매시간 `accountDeletionMaintenance` | `functions/src/accountDeletionFunctions.ts` (`asia-northeast3`, DB `pppp`) |
| 삭제 화면 `/propig/account-deletion` | `src/app/propig/account-deletion/` |
| 진입점 | 계정 메뉴 ‘계정 삭제’(`src/components/ProfileButton.tsx`), 그뚠앱 아이콘 길게 누르기 ‘계정 삭제’(`android/app/src/main/res/xml/shortcuts.xml`), 개인정보처리방침 4절 링크 |
| Android 로컬 정리 | `GeuttunWidgets.forgetAccount`, `WidgetStore.forgetAccount`, `DeviceIdentity.forget`, 웹 `forgetMobileAccountData` |
| 규칙 | `firestore.rules`: `accountDeletions`·`accountDeletionRecords`·`accountDeletionTestFaults`는 모든 클라이언트 차단(관리자 포함), `users/{uid}/accountState`는 소유자 읽기만 |
| 배포 | `.github/workflows/firebase-deploy.yml` ‘Deploy account deletion functions’(Hosting 전), `scripts/verify-firebase-deploy-functions.mjs`가 두 함수가 목록에 있는지 검사 |

## 처리 순서와 재실행

호출 함수는 **최근에 다시 로그인한 사용자만** 새 요청을 시작할 수 있다. ID 토큰의 `auth_time`이 5분 이내여야 하고(`REAUTH_MAX_AGE_SECONDS`), 화면은 비밀번호 또는 Google 계정으로 다시 확인한 뒤 바로 부른다. 확인 입력 ‘삭제’도 서버가 다시 검사한다.

| 단계 | 하는 일 | 범위 |
| --- | --- | --- |
| 1. `drain` 진행 중 작업 정리 | 대기 중인 영상 작업은 취소, 워커가 잡고 있는 작업은 취소 요청을 넣고 **끝날 때까지 기다린다**(`waiting`, 15초 뒤 다시). 10분 안에 예약된 이미지 생성(`aiOperationReservations` `pending`)도 기다린다 | 전체 |
| 2. `documents` 문서 삭제·익명화 | 그뚠 데이터 삭제(두 범위 공통). 전체 삭제면 관리자 콘텐츠 작성자 익명화 → 활동 로그·AI 비용 장부 익명화(+`expireAt`) → 최상위 소유 문서·초대·권한·요청 제한 기록 삭제 → `users/{uid}` 재귀 삭제 | 둘 다 |
| 3. `storage` 파일 삭제 | `users/{uid}/`, `drive/{uid}/`, `ai_generations/{uid}/`, `video_studio/{uid}/`, 익명화한 AI 작업의 결과 파일 | 전체(그뚠은 지울 파일 없음) |
| 4. `auth` 계정 삭제 | Firebase Auth 사용자 삭제(`auth/user-not-found`는 성공으로 봄) | 전체 |
| 완료 | `accountDeletionRecords/{sha256(uidHash:requestId)}`에 `uidHash`·`requestedAt`·`completedAt`·`expireAt`(3년)만 쓴다. 그뚠만이면 `users/{uid}/accountState/geuttunReset` 표시를 남기고 작업 문서를 지운다 | 둘 다 |

- **단계 기록**: `accountDeletions/{uidHash}`에 범위, 요청 ID, 단계, 끝난 단계, 상태(`running`·`waiting`·`failed`), 요청 시각, 다시 로그인한 시각, 실행 임대(`leaseUntil`)를 둔다. **uid 원문은 두지 않는다**(전체 삭제 완료 뒤의 정리 기간만 예외, 아래).
- **이어서 끝내기**: 각 단계의 모든 작업은 uid로 다시 조회해 지우거나 바꾸므로, 실패한 단계를 다시 실행하면 남은 것만 처리된다. 화면은 실패를 보여 주고 ‘다시 시도’로 **같은 요청 ID**를 다시 보낸다. 같은 로그인(같거나 더 새로운 `auth_time`)이면 24시간 안에 이어서 할 수 있고, 그 뒤에는 다시 로그인해야 한다. 화면을 새로 열면 `op: 'status'`로 열린 요청을 찾아 ‘이어서 진행’을 보여 준다.
- **한 번 호출의 시간**: 7분이 지나면 다음 단계 전에 `running`을 돌려주고 화면이 곧바로 다시 부른다(함수 제한 9분).
- **멱등**: 같은 요청이 동시에 두 번 오면 임대를 가진 쪽만 실행하고 다른 쪽은 `running`을 받는다. 끝난 요청을 다시 보내면 기록 문서가 있으므로 아무것도 하지 않고 `completed`를 돌려준다(Auth 사용자가 지워진 뒤에도). 진행 중인 요청이 있을 때 다른 요청 ID나 다른 범위는 거부한다. 지워진 계정의 새 요청은 `not-found`다.
- **실패 기록**: 로그에는 uid 해시, 단계, 오류 코드만 남긴다.

### 전체 삭제 뒤 정리(`accountDeletionMaintenance`, 매시간)

1. **늦은 쓰기 정리**: 삭제 전에 발급된 ID 토큰은 최대 1시간 유효해서, 로그인된 기기가 그사이 `users/{uid}`에 다시 쓸 수 있다. 전체 삭제가 끝나면 작업 문서를 `phase: 'sweep'`으로 바꾸고 uid를 두었다가, 65분 뒤 첫 실행에서 그뚠 데이터·요청 제한 기록·`users/{uid}`를 한 번 더 지운 뒤 **작업 문서(uid 포함)를 지운다.** uid 원문은 길어야 약 2시간 남는다(7일 `expireAt`로 한 번 더 막음).
2. **보관 기간 만료**: `activityLogs`, `aiDailyBudgets`, `aiOperationReservations`(하위 포함), `aiBudgetPolicies`(감사 하위 포함), `accountDeletionRecords`, `accountDeletions`에서 `expireAt`이 지난 문서를 지운다. `expireAt`이 없는 문서(다른 사용자의 기록)는 건드리지 않는다.

## 그뚠 데이터만 지우기의 범위

`GEUTTUN_USER_COLLECTIONS`(서버가 지우는 목록이자 화면이 보여 주는 목록의 근거):

- `users/{uid}` 아래: `habitTracker`(습관), `todoListTasks`·`todoListCategories`·`todoWidgetSync`(할 일), `stickyNotes`·`memoNotifications`(메모), `devices`(+`widgets`·`displays`·`changeRequests`·`changeSlots`, 관제탑 순서대로), `geuttunPresets`(+`widgets`), `geuttunSettings`, `pushTargets`, `geuttunWidgetReceipts`, `pcWidgetSettings`·`pcWidgetDevices`(PC 위젯 공유), `bucketListItems`·`bucketListCategories`(버킷리스트 데이터, 화면을 빼도(#173) 남는 데이터), `propigStore`(대시보드 앱 등록·관심 종목 목록 `marketView`), `propigCalculator`, `marketAccount`(관심 종목 계정 연결)
- 최상위: `memoReminderJobs`(`userId`), `marketAccountCredentials/{uid}`, `geuttunWidgetPushQueue/{uid}`, `onboardingInvitations/habitDesktopAuth/accounts/{sha256(uid)}`와 `grants`(`uid`)
- 남는 것: Auth 계정, `users/{uid}` 문서, 다른 사이트의 기록(스토리보드·북마크·드라이브·영상·ERP 설정 등), 업로드한 파일

## 익명화해서 남기는 기록

| 기록 | 바꾸는 값 | 보관 |
| --- | --- | --- |
| `activityLogs`(`actor.uid`가 본인) | `actor.uid` → `deleted-user`, `actor.email`·`userAgent` → `null`, `anonymizedAt`, `expireAt` | 1년 |
| `activityLogs`(`target.id`가 본인, 관리자가 이 사람에게 한 작업) | `target.id` → `deleted-user`, `target.label`·`target.path` → `null` | 원래 기록의 보관을 따름 |
| `aiDailyBudgets`, `aiOperationReservations`, `aiBudgetPolicies/{sha256(uid)}`와 `audit`(`uid`가 본인) | `uid` → `deleted-user`, 금액·모델·상태는 유지, 생성 결과(`result`, `resultChunks`, 결과 파일, 요청 내용 필드)는 삭제, `expireAt` | 5년 |
| `accountDeletionRecords` | 처음부터 `uidHash`와 시각만 | 3년 |
| 관리자 공용 콘텐츠(인벤토리 3-1절) | `corpProjectBoards.updatedBy/updatedByEmail`, `managedArtifacts(+Contents/Paths).createdBy/updatedBy`, `menuSettings`·`system_settings`(이메일 문자열 포함)·`userAccess`·`aiBudgetPolicies`의 `updatedBy`, 다른 정책 `audit.actor`, 보낸 초대 `createdBy` → `deleted-user`, 이메일·이름 `null` | 콘텐츠가 있는 동안 |

`openrouter_usage`는 사용자 식별자를 저장하지 않으므로(`functions/src/openrouterUsage.ts`) 바꿀 것이 없다.

처리하지 않는 것(이유):

- `src/agents/**` 실험 컬렉션과 `agent_jobs`·`sub_agent_jobs`: 배포된 코드가 쓰지 않는다(인벤토리 3-2절). 운영에 남은 문서가 있는지는 오너 콘솔 확인 질문으로 남아 있다.
- 해시 키 요청 제한 기록(`onboarding_<op>_<hash>`): 되돌릴 수 없는 키이고 창이 지나면 의미가 없다. `uid` 필드가 있는 기록과 `admin-user-update-`·`image_budget_admin_` 키는 지운다.
- 공용 Storage(`drive/shared`, `images/albums`, `corp`): 올린 사람을 가려낼 정보가 없다(인벤토리 4절).

## 검증 (에뮬레이터만)

```bash
npm run build --prefix functions
# Java 21(JAVA_HOME), Firebase CLI(FIREBASE_BIN 또는 PATH의 firebase)
node scripts/run-account-deletion-emulator.mjs
```

`demo-propig-account-deletion` 프로젝트의 Auth·Firestore·Storage·Functions 에뮬레이터를 전용 포트(19231, 8231, 19232, 15231, 허브 14631)로 띄우고, 삭제 함수 두 개만 올린 임시 소스로 실제 호출 함수를 HTTP로 부른다. 합성 사용자만 쓴다. 15개 검사 묶음: 재인증 없음·확인 입력 오류·알 수 없는 범위 거부, 그뚠만 삭제, 같은 요청 병렬 두 번, 진행 중 작업 대기, 중간 실패(에뮬레이터 전용 실패 스위치 `accountDeletionTestFaults`)와 재실행, 기기 신호(토큰 갱신 실패·`USER_NOT_FOUND`), 전체 삭제 범위, 익명화 내용과 `expireAt`, 관리자 콘텐츠 작성자, 기록과 완료 뒤 같은 요청, 다른 사용자 그대로, 늦은 쓰기 정리, 보관 기간 만료, 규칙.

화면: 개발 서버를 `NEXT_PUBLIC_PROPIG_LOCAL_EMULATORS=true`, `NEXT_PUBLIC_FIREBASE_PROJECT_ID=demo-propig-local`로 띄운 뒤

```bash
GEUTTUN_QA_BASE_URL=http://127.0.0.1:<포트> ACCOUNT_DELETION_PROJECT=demo-propig-local \
  node scripts/run-account-deletion-emulator.mjs scripts/verify-account-deletion-browser.mjs
```

Chromium 1440px·390px에서 로그아웃 화면, 두 범위의 로그인 화면, 완료 화면의 가로 넘침·잘림과 axe(WCAG 2.1 A/AA)를 보고, 화면으로 그뚠만 삭제(1440px)와 전체 삭제(390px, 틀린 비밀번호 거부 포함)를 끝까지 한다. 개발 서버의 에뮬레이터 주소를 이 검사의 포트로 바꾸고 그 밖의 요청은 모두 막는다.

GitHub Actions: `.github/workflows/account-deletion-emulator.yml`이 관련 파일이 바뀐 PR에서 위 에뮬레이터 검사를 돌린다.

## 운영 전에 승인할 것

출시 점검표 A7a~A7d(`docs/geuttun-release-checklist.md`).
