# 그뚠 출시 점검표와 실행 절차 (5단계)

그뚠웹(`/propig`, 관제탑 `/propig/manage`), 그뚠앱(Android `com.propig.app`), 그뚠뎃(Windows MSIX)을 운영에 내보내는 순서와 확인 항목이다. 5단계-A는 **준비만** 한다. 아래 ‘승인 항목’은 오너가 항목별로 승인한 뒤에만 실행한다.

관련 문서: `docs/geuttun-3device-widget-plan.md`(데이터 계약), `docs/geuttun-widget-push.md`(푸시), `docs/geuttun-android-widgets.md`, `docs/geuttun-windows-resident-widget-handoff.md`, `docs/store/geuttun-app-play-listing.md`(Play 자료), `docs/deployment-boundary.md`, `docs/release-safety-boundaries.md`.

## 1. 오너가 승인할 항목

| # | 항목 | 하는 일 | 되돌리기 | 상태 |
| --- | --- | --- | --- | --- |
| A1 | Firestore 규칙 운영 배포 | `firebase deploy --only firestore:rules`. `devices/**`, `changeRequests`·`changeSlots`, `displays`, `geuttunSettings`, `geuttunPresets`, `pushTargets`, `geuttunWidgetPushQueue` 규칙 | 4.3절 | 대기 |
| A2 | FCM API(V1) 켜기 | Google Cloud 프로젝트 `propig-63524`에서 *Firebase Cloud Messaging API (V1)* 사용 설정 | API 사용 중지 | 대기 |
| A3 | `develop` → `main` 병합 | `Firebase Deploy` 워크플로가 자동 실행된다: 기존 데스크톱 로그인·시세 함수 → **그뚠 위젯 푸시 함수** → Hosting. **선행 조건: A13**(개인정보처리방침 페이지와 계정 메뉴 링크가 Hosting에 함께 공개된다) | 4.1·4.2절 | 대기 |
| A4 | Functions 운영 배포(A3에 포함) | 3.3절 함수 목록. 새 Firestore 트리거·1분 스케줄이 생긴다(실행 비용 발생) | 4.2절 | 대기 |
| A5 | Hosting 운영 배포(A3에 포함) | 시작하기 안내, 관제탑, 위젯 브리지, `/propig/privacy`(#160). 배포 전에 지금 운영 Hosting 버전 ID를 기록한다(4.1절) | 4.1절 | 대기 |
| A6 | 운영 과금 확인 | Listen 재개·푸시 함수 실행량을 하루 지켜본 뒤 예산 알림 기준 확정 | — | 대기 |
| A7 | 계정 삭제 경로 | Play 정책 필수. 앱 안 진입점 + 앱 밖 웹 경로 + 서버 삭제 범위(Play 자료 3절). 별도 PR에서 진행. 데이터 삭제 백엔드를 새로 만들어야 하면 그 구현을 따로 승인받는다 | — | 추천안 승인(2026-12-02), 진행 중(출시 차단) |
| A8 | Play 내부 테스트 업로드 | 업로드 키 생성, Play 앱 서명, 서명 AAB 업로드, 테스터 초대 | 트랙에서 버전 비활성화 | 대기 |
| A9 | Play 공개 출시 | 단계적 출시 시작 비율 결정 | ‘출시 중단’(4.4절) | 대기 |
| A10 | Microsoft Store 제출 | 6절(Codex 작성) | 6절 | 대기 |
| A11 | 공개 스토어 링크 반영 | `src/app/propig/about/guideContent.ts` `STORE_LINKS` 채우기 → PR → A3 경로로 Hosting 배포 | 링크를 `null`로 되돌림 | 대기 |
| A12 | 결정 사항 | (a) **규칙 배포는 워크플로에 넣지 않고, 배포할 때마다 따로 승인받아 수동으로 한다**(3.1절). (b) `POST_NOTIFICATIONS`는 요청하지 않는다(런타임 요청 없음, 매니페스트 병합 선언 제거). (c) Firebase Analytics 사용을 Play 데이터 보안에 공개한다(Play 자료 3절). (d) 관심 종목 휴장일 감지 여부(Q13). (e) 개인정보처리방침은 `/propig/privacy` 초안(A13) | — | (a)(b)(c)(e) 추천안 승인(2026-12-02), (d) Q13 |
| A13 | 개인정보처리방침 오너 검토 → 운영 공개 승인 | 두 단계다. ① 오너가 `/propig/privacy` 초안의 내용(수집 항목, 기기에 남는 것, 보관·삭제, 위탁, 문의처)을 검토하고 대괄호 항목을 채운 뒤 ‘초안’ 표시를 떼는 PR을 승인한다. ② 그 페이지를 운영에 공개하는 것을 승인한다. **②는 A3(`main` 병합)의 선행 조건이다.** 페이지와 계정 메뉴 링크는 정적 경로라 `main`에 들어가면 Hosting으로 바로 공개되고, `noindex`는 검색 색인만 막는다. ①이 끝나지 않았는데 A3를 해야 하면 #160의 페이지와 메뉴 링크를 `main`에 넣지 않는다 | 페이지·메뉴 링크를 뺀 커밋으로 Hosting 재배포 | 대기 |

비용·인증·원본 데이터 경계: A1~A5는 운영 변경, A2·A4·A6은 비용 경계, A7은 인증·사용자 데이터 삭제 경계다. 각각 따로 승인받는다.

## 2. 사전 조건

- [ ] `develop`에 4단계 작업이 모두 병합됨: #155(그뚠앱 요청 적용, `geuttunWidgetPushSettings`, 병합됨), Windows 요청 적용(Codex), 5단계-A(이 문서).
- [ ] 위젯 푸시 모듈에 함수가 새로 생기면 `.github/workflows/firebase-deploy.yml`의 ‘Deploy 그뚠 widget push functions’ 목록에 더한다. 빠지면 `node scripts/verify-firebase-deploy-functions.mjs`가 실패하고, 운영 워크플로도 배포 전에 멈춘다.
- [ ] 최신 `develop` CI(`CI`·`Habit store packages`) 통과, 미리보기 `Cloud preview QA` 통과.
- [ ] 에뮬레이터 검사 통과(로컬 또는 CI): `verify-geuttun-change-requests-emulator.mjs`, `verify-geuttun-control-tower-emulator.mjs`, `verify-geuttun-widget-push-emulator.mjs`, `verify-geuttun-android-widgets-emulator.mjs`, `verify-device-registry-emulator.mjs`.
- [ ] `npm run verify:firestore-boundary`, `npm run verify:deployment-boundary`, `node scripts/verify-firebase-deploy-functions.mjs`, `node scripts/verify-geuttun-guide.mjs` 통과.
- [ ] 7절 실기 QA 중 ‘배포 전’ 항목 통과.

## 3. 운영 배포 순서

순서는 **Firestore 규칙 → FCM API → Functions → Hosting**이다.

- 규칙이 먼저인 이유: 이전 규칙에서는 `pushTargets`와 `devices/**`가 사용자 하위 데이터 일반 규칙을 타서 **형식 검사 없이 쓰이고 운영 관리자도 토큰을 읽을 수 있다**. 앱이 토큰을 쓰거나 웹 관제탑이 요청을 만들기 전에 새 규칙이 있어야 한다.
- `Firebase Deploy` 워크플로는 규칙을 배포하지 않고 `main` 푸시 때 Functions와 Hosting을 함께 배포한다. 그래서 **A1(규칙)은 `main` 병합 전에 수동으로** 끝낸다.

### 3.1 Firestore 규칙 (A1)

규칙 배포는 `Firebase Deploy` 워크플로에 넣지 않는다. **배포할 때마다 따로 승인받아 수동으로** 한다(A12 a).

```bash
git switch --detach <병합할 develop 커밋>
firebase deploy --only firestore:rules --project propig-63524
```

- 배포 전: 콘솔 → Firestore(`pppp`) → 규칙 → 지금 규칙 게시 기록의 시각을 적어 둔다(되돌리기 기준).
- 배포 후 확인: 콘솔 규칙 탭에 `match /devices/{deviceId}`, `match /pushTargets/{deviceId}`가 있다. 그뚠웹에 로그인해 관제탑 `내 기기`가 열리는지, 기존 메모·할 일·습관이 그대로 읽히는지 본다.
- 이 단계는 앱·웹 코드를 바꾸지 않는다. 새 규칙은 이전 클라이언트가 쓰는 필드(1단계 그뚠뎃 REST 업로드 포함)를 허용한다(계획 문서 ‘구버전과의 경계’).

### 3.2 FCM API (A2)

1. Google Cloud 콘솔 → API 및 서비스 → *Firebase Cloud Messaging API (V1)* → 사용.
2. 서버 키·비밀은 만들지 않는다. Functions 기본 서비스 계정이 Admin SDK로 보낸다.
3. Android 앱의 `google-services.json`이 같은 프로젝트인지 확인한다(`android/app/google-services.json`의 `project_id`).

### 3.3 Functions (A4, `main` 병합 시 자동)

`Firebase Deploy`는 이름을 지정해서만 배포한다(`docs/release-safety-boundaries.md`). 그뚠 관련 함수:

| 함수 | 종류 | 지역·DB | 출처 |
| --- | --- | --- | --- |
| `geuttunWidgetPushHabit` | Firestore 트리거 `users/{uid}/habitTracker/workspace` | `asia-northeast3`, `pppp` | `functions/src/triggers/geuttunWidgetPush.ts` |
| `geuttunWidgetPushTodo` | Firestore 트리거 `users/{uid}/todoListTasks/{taskId}` | 같음 | 같음 |
| `geuttunWidgetPushMemo` | Firestore 트리거 `users/{uid}/stickyNotes/{noteId}` | 같음 | 같음 |
| `geuttunWidgetPushMarket` | Firestore 트리거 `users/{uid}/propigStore/marketView` | 같음 | 같음 |
| `geuttunWidgetPushWeather` | Firestore 트리거 `users/{uid}/pcWidgetSettings/weather` | 같음 | 같음 |
| `flushGeuttunWidgetPush` | 1분 스케줄 | `asia-northeast3` | 같음 |
| `geuttunWidgetPushSettings` | Firestore 트리거 `users/{uid}/devices/{deviceId}/changeRequests/{requestId}` (Android 기기에 `settings` 푸시) | 같음 | 같음(#155) |

- 워크플로 단계: `Verify functions`(빌드) → **`Verify targeted function list`**(`node scripts/verify-firebase-deploy-functions.mjs --built`: 목록의 모든 이름이 빌드된 Cloud Function인지, 위젯 푸시 모듈의 모든 export가 목록에 있는지) → 기존 데스크톱 로그인·`accountMarket` 배포와 확인 → **`Deploy 그뚠 widget push functions`** → Hosting.
- 처음 배포 때 Eventarc·Cloud Scheduler API와 서비스 에이전트 권한을 콘솔에서 확인한다. 같은 종류인 `onVideoStudioJobQueued`·`dispatchMemoReminders`가 운영에 있으면 이미 갖춰져 있다.
- `--force`로 이전 함수 삭제를 자동 승인하지 않는다.
- 수동으로 할 때(워크플로가 실패해 재실행이 필요할 때 등):

  ```bash
  firebase deploy --project propig-63524 --non-interactive \
    --only functions:geuttunWidgetPushHabit,functions:geuttunWidgetPushTodo,functions:geuttunWidgetPushMemo,functions:geuttunWidgetPushMarket,functions:geuttunWidgetPushWeather,functions:geuttunWidgetPushSettings,functions:flushGeuttunWidgetPush
  ```

- 배포 후 확인: 콘솔 Functions 목록에 위 함수가 `asia-northeast3`로 있다. 테스트 계정에서 할 일을 체크하고 로그에 `Widget refresh push failed.`·`Settings push failed.`·`Widget refresh pushes dropped after retries.` 오류가 없는지, `flushGeuttunWidgetPush`가 1분마다 성공하는지 본다. 로그에는 개수와 오류 코드만 남는다.

### 3.4 Hosting (A5, `main` 병합 시 자동)

- 워크플로가 정적 내보내기를 빌드하고 브라우저 게이트(`.github/scripts/verify-static-browser.sh`)를 통과한 뒤 `firebase deploy --only hosting`을 한다.
- 배포 후 확인: `/propig/about`(시작하기·도움말, 스토어 자리 표시), `/propig/manage`(로그인 후 개요, 기기 없으면 시작하기 카드), `/habit-tracker/connect`(워크플로가 자동 확인).
- Windows 새 패키지는 Hosting의 `/propig/desktop/**` 경로와 웹이 보내는 브리지 메시지(예: #161 국내 증시 스냅샷)를 쓰므로 **Hosting이 먼저, MSIX 제출이 나중**이다.
- **배포 직전에 지금 운영 Hosting 버전 ID(`v0`)를 기록하고, 배포 직후 새 버전 ID(`v1`)를 기록한다.** MSIX를 제출할 때 그 패키지가 필요로 하는 최소 Hosting 버전으로 `v1`을 적는다. 이 값이 4.1절 되돌리기의 기준이다.

### 3.5 순서 요약

0. A13 개인정보처리방침 오너 검토 → 운영 공개 승인 → 1. A1 규칙(수동) → 2. A2 FCM API → 3. A3 `main` 병합(워크플로: 함수 목록 검증 → 기존 함수 → 위젯 푸시 함수 → Hosting) → 4. 운영 확인 → 5. A8 Play 내부 테스트, A10 Microsoft Store 비공개 대상 → 6. 7절 실기 QA → 7. A9 공개 출시·A11 링크 반영.

## 4. 되돌리기 계획

### 4.1 Hosting

- 1순위: Firebase 콘솔 → Hosting → 릴리스 기록 → 직전 릴리스 **롤백**.
- CLI: 직전 버전 ID를 확인해 복제한다. `firebase hosting:clone propig-63524@<이전 버전 ID> propig-63524:live`(버전 ID는 콘솔 릴리스 기록 또는 Hosting REST API에서 확인).
- Hosting만 되돌리면 함수와 규칙은 새 상태로 남는다. 새 규칙은 이전 웹이 쓰는 필드를 허용하므로 **데이터 호환성**은 문제없다.
- **Windows 브리지 호환성은 따로 확인한다.** 그뚠뎃은 Hosting의 `/propig/desktop/**` 화면과 웹이 보내는 브리지 메시지에 기대므로, 설치된 패키지와 Hosting 버전의 조합이 맞아야 한다.

  | 설치된 그뚠뎃 | 되돌릴 Hosting | 결과 |
  | --- | --- | --- |
  | 구버전(이번 출시 전 패키지) | `v0` 이후 어느 버전이든 | 구버전은 기존 경로(`/propig/desktop`, `/habit-tracker/desktop`)만 쓰므로 동작한다. 로그인·위젯 열기를 확인한다 |
  | 새 패키지(A10에서 제출) | 새 패키지가 요구하는 최소 버전(`v1`) 이상 | 동작한다 |
  | 새 패키지 | `v1`보다 이전(`v0` 등) | **웹 연동이 끊길 수 있다**(예: 국내 증시 스냅샷 메시지가 없어 시세가 갱신되지 않음). 이 조합으로 되돌리지 않는다. 불가피하면 먼저 Store에서 새 패키지 단계적 출시를 중단(6절)하고 원인을 고친 Hosting을 다시 배포한다 |

  되돌린 뒤에는 구버전 패키지와 새 패키지가 설치된 PC 각각에서 로그인(브라우저 연결 승인 포함), 위젯 열기, 메모·할 일 동기화, 웹 브리지를 쓰는 위젯(국내 증시 등)을 확인한다.

### 4.2 Functions

- 위젯 푸시만 멈추기: 새 함수만 지운다(새 함수라 이전 버전이 없다). 승인 후 `firebase functions:delete geuttunWidgetPushHabit geuttunWidgetPushTodo geuttunWidgetPushMemo geuttunWidgetPushMarket geuttunWidgetPushWeather geuttunWidgetPushSettings flushGeuttunWidgetPush --region asia-northeast3 --project propig-63524`. 위젯은 15분 보조 갱신으로 계속 동작한다. `geuttunWidgetPushQueue`의 남은 문서는 해롭지 않다(서버 전용).
- 기존 함수(`createHabitDesktopLogin` 등)를 되돌릴 때: 직전 정상 `main` 커밋을 체크아웃해 같은 이름을 지정 배포한다.
- FCM API는 함수를 지운 뒤 사용 중지해도 된다.

### 4.3 Firestore 규칙

- 콘솔 → Firestore(`pppp`) → 규칙 → 기록에서 3.1에서 적어 둔 직전 버전을 골라 게시한다. 또는 직전 커밋의 `firestore.rules`로 `firebase deploy --only firestore:rules`.
- 주의: 이전 규칙으로 돌리면 `pushTargets`·`devices/**`가 다시 형식 검사 없이 열린다. 앱이 이미 토큰을 쓰고 있다면 규칙만 되돌리지 말고, 원인 수정 후 새 규칙을 다시 배포한다. 규칙 되돌리기는 새 규칙이 기존 기능(메모·할 일·습관)을 막는 경우에만 쓴다.

### 4.4 스토어

- **Play**: 단계적 출시 중이면 Play Console → 프로덕션 → **출시 중단**. 이미 받은 사용자는 그대로이며, 고친 버전(더 큰 `versionCode`)으로 다시 출시한다. 내부 테스트 트랙은 해당 버전을 비활성화한다. 다운그레이드는 불가하다.
- **Microsoft Store**: 6절(Codex).
- 공개 링크를 이미 넣었다면 `STORE_LINKS`를 `null`로 되돌리는 PR로 안내 페이지를 ‘공개 준비 중’으로 돌린다.

## 5. 공개 링크 바꾸기

1. 스토어 공개 주소를 받는다(Play: `https://play.google.com/store/apps/details?id=com.propig.app`, Microsoft Store: 공개 제품 페이지).
2. `src/app/propig/about/guideContent.ts`의 `STORE_LINKS.play`·`STORE_LINKS.microsoft`에 넣는다. 테스터 경로(`TESTER_LINKS`)는 비공개 테스트가 끝날 때까지 둔다.
3. `node scripts/verify-geuttun-guide.mjs`의 ‘store links are placeholders until release’ 검사를 새 값에 맞게 고친다.
4. PR → `develop` → 승인된 `main` 병합으로 Hosting 배포.

## 6. Windows Store (Codex 작성 예정)

> **이 절은 Codex가 채운다.** 담당: Windows Store 패키지·목록·실기 QA.
>
> 채울 내용: 패키지 ID·Publisher(`HABIT_WINDOWS_PACKAGE_NAME`, `HABIT_WINDOWS_PUBLISHER`), 버전 규칙, 목록 문구·스크린샷, 비공개 대상(‘ProPig Windows 비공개 테스트’) → 공개 전환 절차, 단계적 출시·중단 방법, 되돌리기, 승인 항목 A10의 세부.

## 7. 실기 QA 표

결과 칸은 실행할 때 채운다(통과·실패·보류, 날짜, 커밋, 기기). 운영 계정을 쓰는 항목은 개인 데이터가 화면이나 기록에 남지 않게 별도 테스트 계정으로 한다.

| # | 영역 | 항목 | 환경 | 절차 | 기대 결과 | 시점 | 담당 | 결과 |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| Q1 | 입력 | 실제 한국어 IME — 메모 | Windows 11, Microsoft 한국어 입력기, 설치된 MSIX | 개별 메모 창에서 조합 중 입력·확정·취소(Esc)·조합 중 창 닫기·다른 창 포커스 이동 | 확정 본문만 저장, 조합 중 텍스트는 ‘조합 중 입력 복구’로만 반영, 글자 유실·중복 없음 | 배포 전 | Codex | |
| Q2 | 입력 | 실제 한국어 IME — 할 일 | 같음 | 빠른 할 일 추가 입력에서 조합 중 Enter, 조합 중 닫기 | 조합 완료 전 저장되지 않음, 확정 후 한 번만 추가 | 배포 전 | Codex | |
| Q3 | 이관 | 설치된 MSIX의 첫 이관 — 게스트 메모 | 이전 버전 MSIX로 게스트 메모를 만든 PC | 새 MSIX로 업데이트 후 첫 실행 | 메모 전부 이관, 손상 행은 `UnreadableLegacyUtf16`에 보존, ‘보관 위치 보기’에 제외 건수 | 배포 전 | Codex | |
| Q4 | 이관 | 첫 이관 — 계정 메모 | 이전 버전에서 계정 로그인·메모 대기 기록이 있는 PC | 업데이트 후 첫 실행 | 확정·대기·충돌 사본 이관, 원본 WebView2 저장소 키·값 유지 | 배포 전 | Codex | |
| Q5 | 이관 | 첫 이관 — 할 일 | 이전 버전에서 빠른 할 일을 쓴 PC | 업데이트 후 첫 실행 | 할 일·완료 상태 유지, 중복 없음 | 배포 전 | Codex | |
| Q6 | 인증 | 매시간 ID 토큰 만료 중 Listen 유지 | 운영, 테스트 계정, 메모 창 2시간 이상 열어 둠 | 다른 기기에서 메모 수정을 1시간 경계 전후로 반복 | 재연결 후에도 변경이 1분 안에 반영, 전체 재조회 폭주 없음 | 배포 후 | Codex | |
| Q7 | 인증 | 계정 정지 | 운영, 테스트 계정을 Firebase Auth에서 사용 중지 | 그뚠뎃·그뚠앱·그뚠웹 동작 관찰 후 다시 사용 설정 | 각 기기가 ‘다시 로그인/연결 승인’ 안내, 로컬 초안 보존, 무한 재시도 없음 | 배포 후 | Claude·Codex | |
| Q8 | 비용 | 운영 과금 — Listen 재개 | 운영, Cloud Billing 보고서 | 메모 창 상주 24시간, 네트워크 끊김·복구 3회 | 재개 시 전체 컬렉션 재읽기가 없음(재개 토큰), 읽기 수가 예상 범위 | 배포 후 | Codex | |
| Q9 | 비용 | 운영 과금 — 푸시 | 운영, Functions 사용량 | 테스트 계정으로 체크 연타·몰아치기 | 사용자당 30초에 최대 1회 전송, `flushGeuttunWidgetPush` 1분 1회, 오류 재시도 상한 3회 | 배포 후 | Claude | |
| Q10 | Android | 런처별 위젯 | Pixel(기본 런처), Samsung One UI, 런처 1종 더 | 위젯 6종 × 4크기 추가·크기 조절·설정 재진입 | 잘림·겹침 없음, 48dp 터치, 설정 저장 | 내부 테스트 | Claude | |
| Q11 | Android | WebView | Android 7.0(최소), 최신 버전 | 로그인·대시보드·관심 종목 화면·로그아웃 | WebView 버전 차이로 깨지는 화면 없음, Google 로그인 성공(Play 서명 인증서 등록 확인) | 내부 테스트 | Claude | |
| Q12 | Android | FCM 수신 | 운영, 내부 테스트 설치본 | 웹에서 할 일 체크, 고정 메모 수정, 관제탑 표시 항목 요청 | 위젯이 약 1분 안에 해당 범위만 갱신, 알림 없음, 요청은 ‘적용됨’ | 내부 테스트 | Claude | |
| Q13 | Android | 휴장일 감지 **결정** | — | 평일 휴장일(예: 설·추석)에 관심 종목 위젯이 ‘장 마감’을 붙이지 않는 현재 동작을 유지할지, 휴장일 목록을 둘지 결정 | 결정 기록(A12 d) | 출시 전 | 오너 | |
| Q14 | Windows | 운영 로그인으로 기기 등록 | 운영, 설치된 MSIX, 테스트 계정 | 브라우저 연결 승인 → 관제탑 ‘내 기기’ | 2분 안에 ‘연결됨’, 위젯 사본·화면 문서 표시, 금지 필드(경로·URL·일련번호) 없음 | 배포 후 | Codex | |
| Q15 | Windows | Win+D | 설치된 MSIX | 위젯 표시 중 Win+D, 다시 Win+D | 위젯이 바탕화면에 남고 조작 가능 | 배포 전 | Codex | |
| Q16 | Windows | 혼합 DPI | 100%·150% 모니터 2대 | 위젯을 모니터 사이로 이동, 관제탑 미니맵 확인 | 크기·위치 비율 유지, 미니맵 좌표 일치 | 배포 전 | Codex | |
| Q17 | Windows | 모니터 분리 | 모니터 2대 → 1대 | 보조 모니터 위젯이 있는 상태로 분리·재연결 | 위젯이 보이는 작업 영역에 있음, 재연결 후 복원, 화면 문서 정리(`displayCount`) | 배포 전 | Codex | |
| Q18 | Windows | Explorer 재시작 | 설치된 MSIX | 작업 관리자에서 Windows 탐색기 다시 시작 | 위젯·트레이 아이콘 복구, 바탕화면 층 유지 | 배포 전 | Codex | |
| Q19 | 접근성 | 고대비 | Windows 고대비 테마 | 위젯·위젯 관리·설정 창 | 시스템 색 사용, 글자·포커스 식별 가능 | 배포 전 | Codex | |
| Q20 | 접근성 | Narrator | Windows Narrator | 위젯 관리 목록·클릭 통과 설정·트레이 메뉴 | 이름·상태 읽음, 키보드만으로 조작 | 배포 전 | Codex | |
| Q21 | 웹 | 시작하기·도움말 | 운영 Hosting | `/propig/about` 1440·390px, 키보드, 스크린 리더 | 넘침 없음, 포커스 보임, 링크 동작, 스토어 자리 표시 | 배포 후 | Claude | |
| Q22 | 웹 | 관제탑 빈 상태 | 운영, 기기 없는 새 테스트 계정 | `/propig/manage` | 시작하기 카드 → `/propig/about#start` | 배포 후 | Claude | |
| Q23 | 클릭 통과 | 빠져나오기 | 설치된 MSIX | 위젯 ‘클릭 통과’ 켬 → 트레이 ‘위젯 편집…’ → 클릭 통과 끔 → 배치 편집 완료. Ctrl+Alt+Shift+F11 두 번 | 안내 페이지 설명과 같은 동작 | 배포 전 | Codex | |

## 8. 출시 뒤

- 첫 주: Functions 오류 로그, FCM 등록 해제 토큰 삭제 수, Play Console 비정상 종료·ANR, 관제탑 ‘실패한 요청’ 추이를 매일 본다.
- 결과와 결정은 handoff와 이 문서의 표에 남긴다.
