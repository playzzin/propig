# 그뚠 출시 점검표와 실행 절차 (5단계)

그뚠웹(`/propig`, 관제탑 `/propig/manage`), 그뚠앱(Android `com.propig.app`), 그뚠뎃(Windows MSIX)을 운영에 내보내는 순서와 확인 항목이다. 5단계-A는 **준비만** 한다. 아래 ‘승인 항목’은 오너가 항목별로 승인한 뒤에만 실행한다.

관련 문서: `docs/geuttun-3device-widget-plan.md`(데이터 계약), `docs/geuttun-widget-push.md`(푸시), `docs/geuttun-android-widgets.md`, `docs/geuttun-windows-resident-widget-handoff.md`, `docs/store/geuttun-app-play-listing.md`(Play 자료), `docs/deployment-boundary.md`, `docs/release-safety-boundaries.md`.

## 1. 오너가 승인할 항목

| # | 항목 | 하는 일 | 되돌리기 | 상태 |
| --- | --- | --- | --- | --- |
| A1 | Firestore 규칙 운영 배포 | `firebase deploy --only firestore:rules`. `devices/**`, `changeRequests`·`changeSlots`, `displays`, `geuttunSettings`, `geuttunPresets`, `pushTargets`, `geuttunWidgetPushQueue` 규칙, 계정 삭제의 `accountDeletions`·`accountDeletionRecords`·`accountDeletionTestFaults`·`accountDeletionLocks`(모두 차단)·`aiCostLedger`(관리자 읽기만)·`users/{uid}/accountState`(소유자 읽기만), 그리고 **삭제 중 쓰기 잠금**(`users/**`와 사용자 소유 최상위 컬렉션의 모든 쓰기가 `accountDeletionLocks/{uid}`를 확인. 쓰기마다 문서 읽기 1~2회가 늘어난다), **그뚠 리셋 세대 확인**(그뚠 경로의 생성·업데이트가 `geuttunGen`·`geuttunGenAt`으로 `users/{uid}/accountState/geuttunReset`의 세대를 맞춰야 한다. 해당 경로에 쓰는 커밋마다 표시 문서 읽기 1회가 더 늘고, 삭제·다른 경로는 늘지 않는다. **배포 전 조건**: 그뚠뎃이 세대 필드를 싣고 `geuttunGenRequired()`가 `true`인 커밋. 준비되지 않아 `false`로 배포하면, A3 전에 그뚠뎃 업데이트 → `true` 전환(따로 승인) 순서를 끝낸다(A3 선행 조건). `docs/account-deletion-device-contract.md` 4.2절 ‘서버의 세대 확인’) | 4.3절 | 완료: 2026-12-06 03:37Z(UTC), develop `470695a`의 규칙, `geuttunGenRequired()` = `true`, 릴리스 `cloud.firestore/pppp` 확인. 되돌리기 기준은 이 시각 직전 게시본 |
| A2 | FCM API(V1) 켜기 | Google Cloud 프로젝트 `propig-63524`에서 *Firebase Cloud Messaging API (V1)* 사용 설정 | API 사용 중지 | 완료: 2026-12-06 오너가 콘솔에서 사용 설정 |
| A3 | `develop` → `main` 병합 | `Firebase Deploy` 워크플로가 자동 실행된다: 기존 데스크톱 로그인·시세 함수 → **그뚠 위젯 푸시 함수** → Hosting. **선행 조건: A13**(개인정보처리방침 페이지와 계정 메뉴 링크가 Hosting에 함께 공개된다), 그리고 **운영 규칙이 엄격 규칙(`geuttunGenRequired()` = `true`)으로 게시됐는지 확인**(콘솔 규칙 탭에서 그 함수가 `return true;`인지 본다). A3가 ‘그뚠 데이터만 지우기’(삭제 함수)를 공개하므로, `false`인 채로 열면 #193 전에 열린 웹 탭과 이미 쌓인 SDK 큐의 필드 없는 쓰기가 리셋 뒤에도 통과한다 | 4.1·4.2절 | 완료 2026-12-06: #206(`main` `2feed1c`, 트리는 develop `bbe66d9`와 같음). 워크플로(run 47607172192)는 기존 함수와 푸시 트리거 6개까지 배포했다. 그 뒤 `flushGeuttunWidgetPush`의 Cloud Scheduler 작업에서 403(`cloudscheduler.jobs.update`)으로 멈췄다. **배포 서비스 계정에 Cloud Scheduler 권한이 없으므로, 권한을 주기 전에는 `main` 푸시 배포가 이 단계에서 계속 실패한다.** 오너 결정으로 나머지는 오너 PC의 Firebase CLI로 배포했다: `flushGeuttunWidgetPush`, `accountDeletion`, `accountDeletionMaintenance`, 그리고 Hosting(#206 미리보기 `branch-5e2f0413aeb28cd3`를 live로 `hosting:clone`. 직전 live는 `b39ed9bf7285677a`). 확인: `accountDeletion` 401 UNAUTHENTICATED, `/habit-tracker/connect`, `/propig/privacy`(초안 표시 없음, 시행일 표시), `/propig/desktop/**` 200 |
| A4 | Functions 운영 배포(A3에 포함) | 3.3절 함수 목록. 새 Firestore 트리거·1분 스케줄이 생긴다(실행 비용 발생) | 4.2절 | 대기 |
| A5 | Hosting 운영 배포(A3에 포함) | 시작하기 안내, 관제탑, 위젯 브리지, `/propig/privacy`(#160). 배포 전에 지금 운영 Hosting 버전 ID를 기록한다(4.1절) | 4.1절 | 대기 |
| A6 | 운영 과금 확인 | Listen 재개·푸시 함수 실행량을 하루 지켜본 뒤 예산 알림 기준 확정 | — | 대기 |
| A7 | 계정 삭제 경로 | Play 정책 필수. 앱 안 진입점(계정 메뉴, 앱 아이콘 바로가기) + 앱 밖 웹 경로 `/propig/account-deletion` + 서버 삭제(`docs/account-deletion.md`). 오너 결정(2026-12-03): 두 방식, 보관 기간 1·5·3년, 기기 로컬 데이터는 확인 뒤 삭제. 삭제하지 않은 다른 브라우저·Android 휴대폰도 알아채고 업로드를 멈춘 뒤 묻는다(그뚠만 지운 경우는 리셋 전 사본을 묻지 않고 정리, 계약 4.2절). 운영 반영은 A7a~A7d | 아래 A7a~A7d | 구현 완료·에뮬레이터 검증(PR 리뷰 대기). 운영 반영 전까지 출시 차단 |
| A7a | 계정 삭제 함수 운영 배포(A3에 포함) | `accountDeletion`(호출 함수, 사용자 데이터·Auth 계정 삭제), `accountDeletionMaintenance`(매시간 스케줄: Auth 삭제 뒤 끊긴 요청 마무리, 삭제 뒤 전체 목록 재정리, 보관 기간 지난 기록 삭제. Cloud Scheduler 작업 1개 추가). 같은 배포에 들어가는 기존 함수(`hostingApi`, `accountMarket`, `setMemoReminder`, 그뚠뎃 로그인 3종, 북마크·유튜브 분석, `adminStorage`, 영상 워커)가 삭제 잠금을 확인하므로 **A7a는 A3 배포 전체와 함께 나간다**(인증된 요청마다 잠금 문서 읽기 1회). 워크플로의 ‘Deploy account deletion functions’가 Hosting 전에 배포하고 미인증 호출이 401인지 확인한다. **인증·사용자 데이터 삭제 경계** | 4.2절(함수 삭제) | 대기 |
| A7b | Firestore TTL 정책(보관 기간) | 필드 `expireAt`, DB `pppp`, 컬렉션 그룹 `activityLogs`, `aiCostLedger`, `aiDailyBudgets`, `aiOperationReservations`, `aiBudgetPolicies`, `audit`, `accountDeletionRecords`, `accountDeletions`, `accountDeletionLocks`. 예: `gcloud firestore fields ttls update expireAt --collection-group=activityLogs --enable-ttl --database=pppp --project=propig-63524`. 예약 함수가 같은 일을 하므로 **선택**이지만 켜 두면 함수가 멈춰도 기간이 지켜진다. TTL은 문서만 지우고 하위 컬렉션은 남긴다(`audit`에도 `expireAt`이 있어 함께 지워짐). 배포 때마다 승인 | `--disable-ttl` | 대기 |
| A7c | Play Console ‘계정 삭제’ 항목 | 데이터 보안 → 계정 삭제 URL `https://propig-63524.firebaseapp.com/propig/account-deletion`, 데이터만 삭제 요청 가능 ‘예’, 보관 예외(활동 로그 1년, AI 비용 장부 5년, 처리 기록 3년). A3 뒤 운영 화면에서 로그아웃 상태로 열리는지 확인 | Play 항목 수정 | 대기 |
| A7d | 그뚠뎃 계정 삭제 처리(Codex) | `docs/account-deletion-device-contract.md`: `USER_NOT_FOUND`(+`accounts:lookup`) / `geuttunReset` 세대 감지(2.2절 표), 삭제 중 `PERMISSION_DENIED`는 재시도 대기(2.3절), 업로드 중지, 확인 뒤 5절 로컬 파일 삭제(`widget-state.json`의 uid 키 `PcDevices`·`Habits`·`OpenWidgets`와 계정 해시(`AccountProfileName`) 키 `OpenMemos`·`RemotePlacements`·`RemoteControls`, 해시 이름 파일, 두 위치의 계정별 WebView2 프로필(공용 `WidgetBrowser` 루트는 남김), 기존 버킷 캐시 포함). **실기기 확인: 이전 버전이 설치되어 대기 저널이 있는 PC에서 업그레이드 뒤 리셋 전 저널이 다시 올라가지 않을 것(창 두 개에서 한 창이 먼저 리셋을 적용한 경우 포함, 편집마다 큐에 넣을 때의 세대를 고정), 설치판에서 [이 PC에서 지우기]·[남겨 두기] 선택적 로컬 정리가 계약 5절대로 동작할 것**. Microsoft Store 후보(A10a) 전에 병합. 그 전까지 삭제 화면은 그뚠뎃 확인 기능이 준비 중이라고 안내한다 | — | 대기 |
| A8a | Play 개발자 계정 종류 확인(A8 전) | 오너에게 Play Console 계정이 **개인**인지 **조직**인지, 개인이면 만든 날짜(2023-11-13 이후인지)를 확인한다. 2023-11-13 이후 만든 개인 계정은 프로덕션 신청 전에 **비공개 테스트**(테스터 12명 이상이 14일 연속 참여)가 필요하다. 내부·공개 테스트는 이 조건에 들어가지 않는다. 조직 계정은 이 요건 대상이 아니지만 계정을 만들 때 D-U-N-S 번호가 필요하다(발급 최대 30일, 무료). 답을 받기 전에는 가장 엄격한 경우(새 개인 계정)로 일정을 잡는다. [테스트 요건](https://support.google.com/googleplay/android-developer/answer/14151465) · [계정 필수 정보](https://support.google.com/googleplay/android-developer/answer/13628312) (2026-12-04 확인) | — | 대기(오너 답 필요) |
| A8 | Play 내부 테스트 업로드 | 업로드 키 생성, Play 앱 서명, 서명 AAB 업로드, 테스터 초대. **출시 전 필수: 그 해 KRX 휴장일 목록 확정**(Q13) — 출시 AAB는 `main`에서 `Habit store packages`를 수동 실행해 만들고, 이 실행은 `check-krx-calendar.mjs --release`가 그 해(서울 날짜) 목록이 `CONFIRMED`가 아니면 실패한다. A8a에서 새 개인 계정이면 내부 테스트와 함께 **비공개 테스트 트랙**에도 같은 AAB를 올리고 테스터 12명 이상을 모은다(14일은 12명째가 참여한 날부터 센다). 테스터가 14일 전에 나가면 세지 않는다 | 트랙에서 버전 비활성화 | 대기 |
| A9 | Play 공개 출시 | 단계적 출시 시작 비율 결정. 공개 전 `node scripts/check-krx-calendar.mjs --release` 통과 확인(Q13). 새 개인 계정(A8a)이면 먼저 비공개 테스트 12명·14일 연속 조건을 채운 뒤 대시보드의 ‘프로덕션 신청’(비공개 테스트·앱·출시 준비 설문)을 내고 그 검토(보통 7일 이내이며 더 걸릴 수 있음)를 통과해야 프로덕션과 공개 테스트를 쓸 수 있다. 테스터나 참여가 부족하면 Google이 비공개 테스트를 계속하라고 할 수 있고, 그 기간은 정해져 있지 않다. 권한을 받은 뒤 첫 프로덕션 출시본도 게시 검토를 거치며, 일부 개발자 계정은 최대 7일이나 예외적으로 더 걸릴 수 있다. 그래서 A8부터 A9까지 **내부 추정**으로 빨라도 약 4주 반(테스터 모으기 며칠 + 14일 + 권한 검토 보통 7일 이내 + 첫 출시본 검토 최대 7일), 추가 테스트나 검토 지연이 있으면 그보다 길게(상한 없음) 잡는다(Play 자료 문서 7절). [테스트 요건](https://support.google.com/googleplay/android-developer/answer/14151465) · [앱 게시](https://support.google.com/googleplay/android-developer/answer/9859751) | ‘출시 중단’(4.4절) | 대기 |
| A10a | Microsoft Store 테스트 후보 제출 | 운영 규칙·Functions·Hosting 확인 뒤 비공개 대상 또는 패키지 플라이트로 제출한다. 심사용 운영 계정이 필요하면 계정 생성과 권한 범위도 승인에 포함한다(6.3절) | 6.4절 | 대기 |
| A10b | Microsoft Store 공개 배포 | Store 후보 실기 통과 뒤 공개 전환 또는 기존 공개 제품의 일반 대상 업데이트를 승인한다. 단계적 배포를 쓰면 시작 비율과 확대 기준도 확인한다(6.3·6.4절) | 6.4절 | 대기 |
| A11 | 공개 스토어 링크 반영 | `src/app/propig/about/guideContent.ts` `STORE_LINKS` 채우기 → PR → A3 경로로 Hosting 배포 | 링크를 `null`로 되돌림 | 대기 |
| A12 | 결정 사항 | (a) **규칙 배포는 워크플로에 넣지 않고, 배포할 때마다 따로 승인받아 수동으로 한다**(3.1절). (b) `POST_NOTIFICATIONS`는 요청하지 않는다(런타임 요청 없음, 매니페스트 병합 선언 제거). (c) Firebase Analytics 사용을 Play 데이터 보안에 공개한다(Play 자료 3절). (d) **평일 휴장일에 관심 종목 위젯이 `휴장`을 표시한다**(Q13). KRX 휴장일 목록(`KrxCalendar.kt`)을 앱에 두고 해마다 갱신한다. (e) 개인정보처리방침은 `/propig/privacy` 초안(A13) | — | (a)(b)(c)(e) 추천안 승인(2026-12-02), (d) 오너 결정(2026-12-04), 구현 PR 병합 대기 |
| A13 | 개인정보처리방침 오너 검토 → 운영 공개 승인 | 두 단계다. ① 오너가 `/propig/privacy` 초안의 내용(수집 항목, 기기에 남는 것, 보관·삭제, 위탁, 문의처)을 검토하고 대괄호 항목을 채운 뒤 ‘초안’ 표시를 떼는 PR을 승인한다. ② 그 페이지를 운영에 공개하는 것을 승인한다. **②는 A3(`main` 병합)의 선행 조건이다.** 페이지와 계정 메뉴 링크는 정적 경로라 `main`에 들어가면 Hosting으로 바로 공개되고, `noindex`는 검색 색인만 막는다. ①이 끝나지 않았는데 A3를 해야 하면 #160의 페이지와 메뉴 링크를 `main`에 넣지 않는다 | 페이지·메뉴 링크를 뺀 커밋으로 Hosting 재배포 | 완료: ①② 2026-12-06 오너 승인(#205, 운영자 값 입력, 나머지는 추천안 위임). 시행일 2026-12-06 |

**A13 남은 오너 입력**(초안은 코드 근거로 맞춤, 2026-12-04, #194. 근거 표는 그 PR 본문과 `docs/account-data-inventory.md`). `/propig/privacy`의 대괄호와 `OPERATOR` 값이다.

1. 운영자 이름(개인 또는 사업자명) — `OPERATOR.name`
2. 개인정보 보호책임자의 성명(또는 담당 부서)과 연락처(전화·전자우편) — `OPERATOR.officer`, `OPERATOR.officerContact`
3. 고충 처리 부서 이름과 연락처 — `OPERATOR.grievanceDesk`, `OPERATOR.grievanceContact`(보호책임자와 같아도 따로 적는다)
4. 시행일 — `OPERATOR.effectiveDate`
5. 운영자 소재지와 국외에서 직접 수집하는지, 그렇다면 처리 국가(시행령 제31조제1항제4호) — 5절 ‘국외 수집’
6. Google Analytics 데이터 보존 기간 설정값(2개월·14개월)과 Google 신호 데이터 사용 여부 — 4절, 5절 표
7. 사용 분석만 끄는 설정을 제공할지 — 6절과 5절 거부 문장(`ANALYTICS_SWITCH`로 문구 전환 준비됨)
8. 사용 분석과 선택 AI 기능의 국외 이전 근거(계약 이행 위탁 제28조의8제1항제3호로 볼지, 별도 동의 제1호를 받을지) — 5절 표 ‘근거’
9. (확인 2026-12-06: `pppp`는 `nam5`(미국). 배포된 함수 지역은 `functions:list`로 확인해 방침에 반영. 버킷 위치는 미확인.) `pppp` Firestore 데이터베이스의 위치가 `asia-northeast3`(서울)인지, 운영 Storage 버킷 `propig-63524.firebasestorage.app`의 위치, **실제로 배포된 함수별 지역**(콘솔 → Functions. 소스에 지역이 없는 `hostingApi`·`analyzeBookmark`·`adminCheck`·`adminStorage`·`openRouterUsage`는 기본값 `us-central1`로 보임) — 5절 표 Cloud Firestore·Cloud Functions 행
10. Google의 서비스별 이전 국가·항목·보유 기간 최종 확인(특히 Google Analytics 처리 국가) — 5절 표
11. 그뚠앱 계정 정리 때 Firebase 설치 ID 삭제(`FirebaseInstallations.delete()`)를 부를지 — 5절 FCM 행(지금은 토큰만 지움)
12. OpenRouter와 실제로 다시 이전받는 모델 제공자의 이름·연락처·국가, 입력과 결과의 보유 기간, 프롬프트 기록·학습 사용 여부. 그리고 서로 다른 두 설정을 따로 확인한다: (a) **ZDR**(데이터를 보관하지 않는 엔드포인트로만 보내기, 계정 설정 또는 요청의 `provider.zdr`), (b) **`data_collection`**(사용자 데이터를 저장·학습할 수 있는 제공자를 허용(`allow`, 기본)할지 막을지(`deny`)). 지금 코드는 요청마다 어느 것도 지정하지 않는다 — 5절 표. [OpenRouter 제공자 선택](https://openrouter.ai/docs/guides/routing/provider-selection#zero-data-retention-enforcement)
13. Google·OpenRouter의 개인정보 문의 창구로 적을 연락처 — 5절 표 ‘연락처’
14. 삭제 뒤 남기는 기록(활동 로그 1년, AI 비용 장부 5년, 삭제 처리 기록 3년)의 보관 근거(법령·내부 방침), 그리고 uid 해시를 남기는 삭제 처리 기록의 분류(가명정보·익명정보 등) — 4절
15. 만 14세 미만 이용 허용 여부와 법정대리인 동의 방법 — 7절
16. 이용자에게 불리한 중요한 변경의 사전 알림 기간(예: 30일) — 11절
17. 국내대리인(법 제31조의2)이 해당 없는지 — 운영자 소재지와 함께
18. 10절 구제 기관 전화·주소가 공개 시점에도 맞는지
19. 그뚠뎃 설치판 확인(A7d와 함께, `docs/account-data-inventory.md` 5-1절): Store 설치본과 직접 설치본 각각의 패키지 식별자·패밀리, 실제 프로필 경로(세션·계정 파일·WebView2 프로필), 제거 뒤 남는 것 — 4절 `[설치판 확인 — …]`
20. 그뚠만 지운 뒤 보관한 이 PC 사본만 따로 지우는 버튼을 그뚠뎃에 둘지(지금은 다음 그뚠 지움의 [지우기], 계정 삭제 정리, 앱 제거로만 지워짐)

법정 기재 항목 점검(개인정보 보호법 제30조 제1항, 시행령 제31조 제1항 제1~4호, 제28조의8, 개인정보보호위원회 2026년 4월 작성지침의 24개 기재 사항)은 #194 본문에 있다. 법률 자문이 아니므로 공개 전에 필요하면 전문가 검토를 받는다.

비용·인증·원본 데이터 경계: A1~A5는 운영 변경, A2·A4·A6·A7a(스케줄)은 비용 경계, A7·A7a는 인증·사용자 데이터 삭제 경계, A7b는 운영 데이터 자동 삭제 설정이다. 각각 따로 승인받는다.

## 2. 사전 조건

- [ ] `develop`에 4단계 작업이 모두 병합됨: #155(그뚠앱 요청 적용, `geuttunWidgetPushSettings`, 병합됨), Windows 요청 적용(Codex), 5단계-A(이 문서).
- [ ] 위젯 푸시 모듈에 함수가 새로 생기면 `.github/workflows/firebase-deploy.yml`의 ‘Deploy 그뚠 widget push functions’ 목록에 더한다. 빠지면 `node scripts/verify-firebase-deploy-functions.mjs`가 실패하고, 운영 워크플로도 배포 전에 멈춘다.
- [ ] 최신 `develop` CI(`CI`·`Habit store packages`) 통과, 미리보기 `Cloud preview QA` 통과.
- [ ] 에뮬레이터 검사 통과(로컬 또는 CI): `verify-geuttun-change-requests-emulator.mjs`, `verify-geuttun-control-tower-emulator.mjs`, `verify-geuttun-widget-push-emulator.mjs`, `verify-geuttun-android-widgets-emulator.mjs`, `verify-device-registry-emulator.mjs`.
- [ ] `npm run verify:firestore-boundary`, `npm run verify:deployment-boundary`, `node scripts/verify-firebase-deploy-functions.mjs`, `node scripts/verify-geuttun-guide.mjs` 통과.
- [ ] 7절 실기 QA 중 ‘배포 전’ 항목 통과. 이때 Windows는 격리 테스트 설치본과 에뮬레이터를 사용할 수 있다. Store 서명 설치본이 필요한 ‘Store 후보’ 항목(Q3–Q5, Q24–Q29)은 A3 및 운영 확인 뒤 A10a의 후보로 실행하고 A10b 전에 통과한다.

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
- 그뚠 리셋 세대 확인: 배포할 커밋의 `firestore.rules`에서 `geuttunGenRequired()`의 값을 확인해 승인 기록에 적는다(`true`: 필드 없는 그뚠 쓰기도 리셋한 계정에서는 거절, 이전 그뚠뎃은 업데이트할 때까지 그 계정의 그뚠 쓰기가 멈춘다. `false`: 필드를 실은 쓰기만 확인). `false`로 배포했다면 A3 전에 ① 세대 필드를 싣는 그뚠뎃 업데이트(A7d) ② `true`로 바꾼 규칙의 배포(따로 승인) ③ 콘솔에서 `true` 게시 확인을 끝낸다. 표시 문서는 A3 뒤에만 생기므로 이 순서면 리셋한 계정이 생길 때 엄격 규칙이 이미 있다. 배포 뒤 리셋한 적 없는 테스트 계정에서 메모·할 일·습관 쓰기가 그대로 되는지 본다.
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
| `accountDeletion` | 호출 함수(계정 삭제, A7a) | `asia-northeast3`, `pppp` | `functions/src/accountDeletionFunctions.ts` |
| `accountDeletionMaintenance` | 매시간 스케줄(삭제 뒤 정리, 보관 기간 만료) | 같음 | 같음 |
| `hostingApi` | HTTPS 함수(Hosting의 `/api/**`, 메뉴 저장·AI 생성, 계정 삭제 잠금) | `us-central1`, `pppp` | `functions/src/api/hostingApi.ts` |
| `adminStorage`, `analyzeBookmark`, `analyzeYoutubeVideo`, `extractBookmarkMetadata`, `extractBatchMetadata` | HTTPS·호출 함수(관리자 저장소, 북마크·유튜브 분석, 계정 삭제 잠금) | `us-central1`, `pppp` | `functions/src/api/`, `functions/src/` |
| `setMemoReminder`, `dispatchMemoReminders` | 호출 함수와 1분 스케줄(메모 알림, 계정 삭제 잠금) | `asia-northeast3`, `pppp` | `functions/src/triggers/memoReminders.ts` |
| `onVideoStudioJobQueued`, `onVideoStudioJobRequeued` | Firestore 트리거 `video_studio_jobs/{jobId}`(영상 작업, 계정 삭제 잠금) | `asia-northeast3`, `pppp` | `functions/src/triggers/onVideoStudioJobQueued.ts` |

- 워크플로 단계: `Verify functions`(빌드) → **`Verify targeted function list`**(`node scripts/verify-firebase-deploy-functions.mjs --built`: 목록의 모든 이름이 빌드된 Cloud Function인지, 위젯 푸시 모듈의 모든 export가 목록에 있는지) → 기존 데스크톱 로그인·`accountMarket` 배포와 확인 → **`Deploy 그뚠 widget push functions`** → 계정 삭제 함수 배포와 확인 → **`Deploy hosted API function`**과 로그인 없는 호출 확인(메뉴 저장·AI 설정 401, 없는 주소 404) → **`Deploy functions guarded by account deletion`**과 로그인 없는 호출 확인(401) → Hosting.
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
- **배포 직전에 지금 운영 Hosting 버전 ID(`v0`)를 기록하고, 배포 직후 새 버전 ID(`v1`)를 기록한다.** MSIX를 제출할 때 필요한 경로와 브리지를 `v1`에서 검증하고 패키지 버전과 함께 기록한다. 이 기록이 4.1절 되돌리기의 기준이다.

### 3.5 순서 요약

0. A13 개인정보처리방침 오너 검토 → 운영 공개 승인 → 1. A1 규칙(수동, 엄격 규칙 `geuttunGenRequired()` = `true`. `false`로 배포했으면 그뚠뎃 업데이트 → `true` 전환 배포를 여기서 끝낸다) → 2. A2 FCM API → 3. A3 `main` 병합(워크플로: 함수 목록 검증 → 기존 함수 → 위젯 푸시 함수 → Hosting) → 4. 운영 확인 → 5. A8a 계정 종류 확인 → A8 Play 내부 테스트(새 개인 계정이면 비공개 테스트 12명·14일 시작), A10a Microsoft Store 테스트 후보 → 6. 7절 실기 QA → 7. A9 Play 공개 출시, A10b Microsoft Store 공개 전환 또는 일반 대상 업데이트 → A11 링크 반영.

- **Hosting이 Windows 패키지보다 먼저다.** 새 그뚠뎃은 습관 기록·통계·관리·설명서를 한 창에서 바꿀 때 웹으로 `geuttun-habit-view` 메시지를 보낸다(#172). 이 메시지는 새 Hosting의 `/propig/desktop/menu`만 처리하므로, 새 Windows 패키지(A10a·A10b)는 새 Hosting이 운영에 올라간 뒤에 낸다. 구 Hosting에서는 새 패키지의 습관 창이 탭을 바꾸지 못하고 처음 연 보기에 머문다.

## 4. 되돌리기 계획

### 4.1 Hosting

- Firebase 콘솔 → Hosting → 릴리스 기록에서 현재 설치된 구·신 Windows 패키지와 호환을 확인한 릴리스로 롤백한다. 직전 릴리스와도 이 호환 조건을 먼저 확인한다.
- CLI에서 호환을 확인한 버전 ID를 복제한다. `firebase hosting:clone propig-63524@<호환 버전 ID> propig-63524:live`(버전 ID는 콘솔 릴리스 기록 또는 Hosting REST API에서 확인).
- Hosting만 되돌리면 함수와 규칙은 새 상태로 남는다. 새 규칙은 이전 웹이 쓰는 필드를 허용하므로 **데이터 호환성**은 문제없다.
- **Windows 브리지 호환성은 따로 확인한다.** 그뚠뎃은 Hosting의 `/propig/desktop/**` 화면과 웹이 보내는 브리지 메시지에 기대므로, 설치된 패키지와 Hosting 버전의 조합이 맞아야 한다.

  | 설치된 그뚠뎃 | 되돌릴 Hosting | 결과 |
  | --- | --- | --- |
  | 구버전(이번 출시 전 패키지) | `v0` 또는 구버전 호환을 검증한 버전 | 메인 창(`/propig?windows=dashboard`)과 `/propig/desktop/memo`·`todo`·`pc-widgets`·`market`·`menu`에서 로그인과 위젯 열기를 확인한다. 예전 메인 창 주소 `/propig/desktop`, `/habit-tracker/desktop`은 이제 메인 창 주소로 넘긴다(Store 1.4.24는 두 주소를 쓰지 않는다) |
  | 새 패키지(A10a 후보 및 A10b 공개 배포) | `v1` 또는 새 패키지의 경로·브리지를 검증한 버전 | 브라우저 연결과 국내 증시 스냅샷을 확인한다 |
  | 구버전(이번 출시 전 패키지) | 새 Hosting(#172 이후) | 국내 증시 위젯의 **웹에서 보기**가 기본 브라우저에서 `/propig/market`을 연다. 그뚠웹은 국내 증시를 내렸으므로 대시보드(`/propig`)로 이동한다(위젯 자체와 `/propig/desktop/market`은 그대로). 새 패키지는 이 버튼이 없다 |
  | 새 패키지 | 습관 탭 메시지(`geuttun-habit-view`)가 없는 구 Hosting | 습관 창은 열리지만 통계·관리·설명서로 탭이 바뀌지 않는다. 새 Hosting으로 복구한다 |
  | 새 패키지 | 필요한 경로·브리지가 빠진 Hosting 버전 | **웹 연동이 끊길 수 있다.** 구·신 설치본 모두와 호환되는 Hosting으로 복구한다. 호환 버전이 없으면 6.4절에 따라 진행 중인 Store 배포를 중단하고 원인을 고친 Hosting을 다시 배포한다 |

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
- Microsoft Store 패키지의 배포 중단과 복구는 6.4절을 따른다.
- 공개 링크를 이미 넣었다면 `src/app/propig/about/guideContent.ts`의 해당 `STORE_LINKS` 값만 `null`로 되돌리는 PR로 안내 페이지를 ‘공개 준비 중’으로 돌린다. `node scripts/verify-geuttun-guide.mjs`는 미게시(`null` → 자리 표시)와 게시(공개 스토어 주소 → 받기 버튼) 두 상태를 모두 통과하므로 검사 파일은 고치지 않는다. 검사를 실행해 그 스토어의 자리 표시가 다시 보이는지만 확인한다.

## 5. 공개 링크 바꾸기

1. 스토어 공개 주소를 받는다(Play: `https://play.google.com/store/apps/details?id=com.propig.app`, Microsoft Store: 공개 제품 페이지).
2. `src/app/propig/about/guideContent.ts`의 `STORE_LINKS.play`·`STORE_LINKS.microsoft`에 넣는다. 테스터 경로(`TESTER_LINKS`)는 비공개 테스트가 끝날 때까지 둔다.
3. `node scripts/verify-geuttun-guide.mjs`를 실행한다. 검사는 고치지 않는다. 미게시(`null`)와 게시 두 상태를 모두 받고, 값이 있으면 공개 스토어 주소(Play `https://play.google.com/store/apps/details?id=com.propig.app`, Microsoft Store `https://apps.microsoft.com/detail/9P80XDSKT26X`)인지와 자리 표시 대신 받기 버튼이 나오는지 본다. 다른 주소를 써야 하면 검사의 `STORE_PAGES`도 같은 PR에서 바꾼다.
4. PR → `develop` → 승인된 `main` 병합으로 Hosting 배포.

## 6. Windows Store

기존 Microsoft Store 제품 `9P80XDSKT26X`의 한국어 예약 이름 **그뚠뎃**을 사용한다. Windows 11 x64가 대상이다. 2026-12-02 검수 PC에서 확인한 설치본은 Store 서명 `heddun.ProPig` 1.4.24.0이며 Publisher는 `CN=C42B4B74-19CF-45EE-9B4D-7EC672EEA9B3`, 패키지 패밀리는 `heddun.ProPig_g16qkw42g5bxa`다. 제출 전 Partner Center의 제품 ID, 패키지 이름, Publisher 및 비공개·공개 대상에 배포한 버전을 대조한다. [기존 Store 인계](./habit-store-widgets-handoff.md) · [Microsoft 패키지 요구 사항](https://learn.microsoft.com/en-us/windows/apps/publish/publish-your-app/app-package-requirements?pivots=store-installer-msix)

### 6.1 출시 후보와 서명

1. Windows 2단계 상주 위젯과 4단계 관제탑 요청 적용까지 통합한 커밋을 정한다. 같은 커밋의 Windows 패키지와 `desktop-pages` 검사를 확인한다. 계정 로그인, 시세 상세와 스냅샷, 기존 위젯 경로를 검증한 Hosting 버전 ID를 함께 기록한다.
2. 로컬 후보를 만드는 PowerShell 세션의 환경 변수 `HABIT_WINDOWS_PACKAGE_NAME`과 `HABIT_WINDOWS_PUBLISHER`에 Partner Center의 식별자를 둘 다 지정한다. GitHub Actions에서는 같은 이름의 저장소 변수를 사용한다. 현재 패키지 워크플로는 `-Version`을 생략하므로 스크립트 기본값 1.4.4.0으로 빌드한다. 제출 후보에는 배포한 호환 패키지보다 높은 네 구간 버전을 명시하고 마지막 구간을 0으로 둔다. [패키지 워크플로](../.github/workflows/habit-store-build.yml) · [패키지 스크립트](../apps/habit-windows/package.ps1) · [Store 버전 번호](https://learn.microsoft.com/en-us/windows/apps/publish/publish-your-app/app-package-requirements?pivots=store-installer-msix#package-version-numbering)
3. 깨끗한 후보 작업 트리에서 같은 커밋의 `desktop-pages`를 준비한다. `$windowsReleaseVersion`, `$windowsWidgetPages`, `$windowsPackageDirectory`를 각각 확인한 후보 버전과 전용 디렉터리로 설정하고 패키지한다.

   ```powershell
   ./apps/habit-windows/package.ps1 `
     -PackageName $env:HABIT_WINDOWS_PACKAGE_NAME `
     -Publisher $env:HABIT_WINDOWS_PUBLISHER `
     -Version $windowsReleaseVersion `
     -WidgetPages $windowsWidgetPages `
     -OutputDirectory $windowsPackageDirectory

   Get-FileHash -Algorithm SHA256 -LiteralPath (Join-Path $windowsPackageDirectory 'ProPig-Habits-x64.msix')
   ```

   Windows SDK가 없는 PC에서는 Actions에서 만든다. `main`에서 `Habit store packages`를 수동 실행한다. `windows_store_version`에 새 버전(예: `1.4.25.0`)을 넣고 `windows_verification_only`를 켠다. 그러면 Store 이름(저장소 변수가 비어 있으면 `heddun.ProPig`와 제품의 Publisher)으로 만든 `propig-windows-store-msix-<버전>` 아티팩트가 나온다. 버전 입력은 `main`과 `develop`에서만 받는다. `develop`에서 만들 때는 앱·웹 코드가 운영(`main`)과 같은지 먼저 확인한다(`git diff origin/main origin/develop -- apps src functions`가 비어 있어야 한다).

4. MakeAppx로 후보 MSIX를 격리 폴더에 풀어 `AppxManifest.xml`의 이름·Publisher·버전·x64·한국어 표시 이름을 대조한다. 실행 파일, `WidgetWeb`의 메모·할 일 페이지와 정적 자산, 시작 작업과 `propig-widgets:` 등록을 확인한다. 커밋, 파일 SHA-256과 대응하는 설치본 기록을 저장한다. Windows App Certification Kit를 실행한 경우 결과도 기록한다.
5. Store 제출 파일은 Partner Center가 수락한 MSIX를 사용한다. Microsoft Store가 배포본에 서명한다. 로컬 인증서 테스트는 격리 테스트 설치본에서 수행한다. 실제 업그레이드는 같은 패키지 패밀리의 Store 서명 이전 버전과 A10a의 Store 후보로 확인한다. `Get-AppxPackage -Name heddun.ProPig`으로 설치된 버전, Publisher, 패밀리, `SignatureKind`를 기록한다. [Microsoft Store 서명과 검증](https://learn.microsoft.com/en-us/windows/apps/publish/store-readiness-checklist#signing)

### 6.2 한국어 등록 정보

**제목** 그뚠뎃

**설명 초안** 바탕화면에서 할 일, 습관과 메모를 보고 기록하세요. 달력과 PC 정보 등 필요한 위젯을 골라 배치하고, 테마와 글꼴을 바꾸거나 저장한 배치를 다시 불러올 수 있습니다. ProPig 계정을 연결하면 웹·Android와 기록을 이어 쓰고, 그뚠웹 관제탑에서 이 PC의 위젯 설정과 적용 결과를 확인할 수 있습니다.

**화면 자료** 같은 Windows 출시 후보와 예시 데이터로 데스크톱 PNG를 준비한다. 바탕화면의 빠른 할 일·습관·메모, 달력과 시스템 정보, 위젯 관리의 테마·저장 배치, 웹 관제탑에서 Windows에 적용된 결과를 보여 준다. 화면에 실제 계정·PC 이름·로컬 경로·시세 인증키가 들어가지 않게 한다. 제출에는 최소 한 장이 필요하다. [Store 등록 정보](https://learn.microsoft.com/en-us/windows/apps/publish/publish-your-app/msix/add-and-edit-store-listing-info#screenshots) · [이미지 규격](https://learn.microsoft.com/en-us/windows/apps/publish/publish-your-app/msix/screenshots-and-images)

**제출 정보** A13에서 오너가 검토해 공개한 개인정보처리방침과 확인된 지원 URL을 등록한다. Partner Center의 심사 메모(Notes for certification)에 합성 데이터 계정의 사용 방법, 로그인 없이 확인할 수 있는 위젯, `runFullTrust`가 필요한 트레이·바탕화면 창, 원격 설정 적용 확인 경로를 적는다. 승인된 전용 심사 계정의 자격 증명은 이 심사 메모에서만 전달한다. 지원 범위와 등급은 제출하는 Windows 빌드와 대조한다. [Microsoft Store 출시 준비](https://learn.microsoft.com/en-us/windows/apps/publish/store-readiness-checklist#store-listing) · [심사 메모 설정](https://learn.microsoft.com/en-us/windows/apps/publish/publish-your-app/msix/manage-submission-options#notes-for-certification)

### 6.3 Store 후보 제출과 Windows 실기

- §3의 규칙·Functions·Hosting 확인을 마친 뒤 Partner Center에서 기존 제품의 현재 공개 대상을 확인한다. A10a 승인 범위에서 제품이 비공개이면 **ProPig Windows 비공개 테스트** 그룹과 전용 링크를 쓴다. 이미 공개된 제품이면 패키지 플라이트로 후보를 제출하고 지정한 테스트 그룹만 업데이트를 받도록 한다. 별도 깨끗한 Windows 사용자와 이전 Store 설치본이 있는 사용자를 사용해 새 설치와 인플레이스 업데이트를 각각 검증한다. [비공개 대상 설정](https://learn.microsoft.com/en-us/windows/apps/publish/publish-your-app/msix/visibility-options#private-audience) · [패키지 플라이트](https://learn.microsoft.com/en-us/windows/apps/publish/package-flights)
- §7의 Windows 항목을 후보 버전으로 실행한다. 이전 설치본의 게스트·계정 메모와 할 일, 대기 편집과 이관 원본, 저장 배치와 첫 실행 예시, 오프라인 재시작, 한국어 IME, 키보드·OS 고대비·Narrator, Win+D·Explorer, 혼합 DPI·화면 분리를 확인한다. 달력은 240 DIP에서 테마·글꼴, 실제 절전·시각 변경, 125·150·175% 렌더링을 확인한다. 국내 증시 설정과 시세 캐시, MiraBox와 기존 PC 위젯도 검증한다.
- 같은 테스트 계정에서 관제탑의 배치·테마·조합 요청을 설치된 Windows 앱에 적용하고 웹에서 같은 요청 ID와 버전을 확인한다. 잠금, 이미 바뀐 버전, 네트워크 재연결과 중복 요청을 확인한다. 메모·할 일 변경 전후의 ID 토큰 갱신과 구독 복구, 계정 간 격리 및 Android와 같은 시나리오의 왕복을 기록한다.
- 검수 결과에 커밋·버전·기기·Hosting 버전·재현 로그를 붙인다. 사용자 데이터는 예시로 대체한다. Store 후보의 실기 결과를 붙인 뒤 A10b 공개 배포 승인을 받는다. 처음 공개하는 제품은 공개 대상으로 전환하고, 이미 공개된 제품은 일반 대상 업데이트를 제출한다. 제품을 공개 대상으로 제출하면 이후 제출에서 비공개 대상을 다시 선택할 수 없다. [공개 대상 전환](https://learn.microsoft.com/en-us/windows/apps/publish/publish-your-app/msix/visibility-options#audience)

### 6.4 공개 업데이트와 복구

- 기존 사용자의 공개 업데이트에 Partner Center의 단계적 패키지 배포를 사용하면, 시작 비율과 확대 기준을 승인받고 문제 시 Rollout을 중단한다. 중단 후 이미 설치된 후보는 해당 PC에 남는다. 영향받은 PC에는 데이터를 보존하는 새 수정 빌드를 더 높은 버전으로 제출한다. 기존 정상 패키지, 이관 테스트 기록과 호환 Hosting 버전을 보관한다. [단계적 패키지 배포](https://learn.microsoft.com/en-us/windows/apps/publish/gradual-package-rollout)
- Hosting 원인이면 §4.1에서 해당 Windows 설치본의 인증·웹 브리지를 지원하는 버전으로 복구한다. 설치된 이전·새 Windows 버전의 로그인, 시세 설정과 조회, 대시보드, 관제탑 요청 왕복을 다시 확인한다. 로컬 이관 데이터는 테스트 프로필의 원본과 대조해 새 패키지에서 복구한다.

## 7. 실기 QA 표

결과 칸은 실행할 때 채운다(통과·실패·보류, 날짜, 커밋, 기기). ‘Store 후보’는 A10a 후보가 테스트 그룹에 도착한 뒤 A10b 공개 배포 전에 확인한다. 운영 계정을 쓰는 항목은 개인 데이터가 화면이나 기록에 남지 않게 별도 테스트 계정으로 한다.

| # | 영역 | 항목 | 환경 | 절차 | 기대 결과 | 시점 | 담당 | 결과 |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| Q1 | 입력 | 실제 한국어 IME — 메모 | Windows 11, Microsoft 한국어 입력기, 설치된 MSIX | 개별 메모 창에서 조합 중 입력·확정·취소(Esc)·조합 중 창 닫기·다른 창 포커스 이동 | 확정 본문만 저장, 조합 중 텍스트는 ‘조합 중 입력 복구’로만 반영, 글자 유실·중복 없음 | 배포 전 | Codex | |
| Q2 | 입력 | 실제 한국어 IME — 할 일 | 같음 | 빠른 할 일 추가 입력에서 조합 중 Enter, 조합 중 닫기 | 조합 완료 전 저장되지 않음, 확정 후 한 번만 추가 | 배포 전 | Codex | |
| Q3 | 이관 | 설치된 MSIX의 첫 이관 — 게스트 메모 | 이전 버전 MSIX로 게스트 메모를 만든 PC | 새 MSIX로 업데이트 후 첫 실행 | 메모 전부 이관, 손상 행은 `UnreadableLegacyUtf16`에 보존, ‘보관 위치 보기’에 제외 건수 | Store 후보 | Codex | |
| Q4 | 이관 | 첫 이관 — 계정 메모 | 이전 버전에서 계정 로그인·메모 대기 기록이 있는 PC | 업데이트 후 첫 실행 | 확정·대기·충돌 사본 이관, 원본 WebView2 저장소 키·값 유지 | Store 후보 | Codex | |
| Q5 | 이관 | 첫 이관 — 할 일 | 이전 버전에서 빠른 할 일을 쓴 PC | 업데이트 후 첫 실행 | 할 일·완료 상태 유지, 중복 없음 | Store 후보 | Codex | |
| Q6 | 인증 | 매시간 ID 토큰 만료 중 Listen 유지 | 운영, 테스트 계정, 메모 창 2시간 이상 열어 둠 | 다른 기기에서 메모 수정을 1시간 경계 전후로 반복 | 재연결 후에도 변경이 1분 안에 반영, 전체 재조회 폭주 없음 | 배포 후 | Codex | |
| Q7 | 인증 | 계정 정지 | 운영, 테스트 계정을 Firebase Auth에서 사용 중지 | 그뚠뎃·그뚠앱·그뚠웹 동작 관찰 후 다시 사용 설정 | 각 기기가 ‘다시 로그인/연결 승인’ 안내, 로컬 초안 보존, 무한 재시도 없음 | 배포 후 | Claude·Codex | |
| Q8 | 비용 | 운영 과금 — Listen 재개 | 운영, Cloud Billing 보고서 | 메모 창 상주 24시간, 네트워크 끊김·복구 3회 | 재개 시 전체 컬렉션 재읽기가 없음(재개 토큰), 읽기 수가 예상 범위 | 배포 후 | Codex | |
| Q9 | 비용 | 운영 과금 — 푸시 | 운영, Functions 사용량 | 테스트 계정으로 체크 연타·몰아치기 | 사용자당 30초에 최대 1회 전송, `flushGeuttunWidgetPush` 1분 1회, 오류 재시도 상한 3회 | 배포 후 | Claude | |
| Q10 | Android | 런처별 위젯 | Pixel(기본 런처), Samsung One UI, 런처 1종 더 | 위젯 5종 × 4크기 추가·크기 조절·설정 재진입. 은퇴한 ‘오늘 습관’: (a) 런처마다 위젯 선택기에 보이는지 기록(`hide_from_picker`는 Android 9(API 28) 이상에서 런처가 따를 수도 있는 표시 힌트라, Android 7.0~8.1이나 힌트를 무시하는 런처에서는 선택기에 남을 수 있다). (b) 남아 보이면 이름이 ‘오늘 습관 (제공 종료)’이고, 놓으면 설정 화면 없이 바로 안내가 나오는지. (c) 은퇴 전 APK로 ‘오늘 습관’을 2×1·2×2·4×2로 놓은 뒤 후보로 **설치를 유지한 채 갱신**: 같은 자리에 안내가 나오고, 누르면 습관 트래커, 관제탑 기기 화면에서 그 위젯 사본이 사라짐. 은퇴 전 기준은 #176 병합 `11613f7`의 **첫 부모 `9bb8963`**(develop, `HabitGlanceWidget` 동작)이다. 둘째 부모 `754938f`는 은퇴가 이미 들어간 PR 브랜치라 기준이 아니다. 갱신 전 확인: 패키지 이름이 같고(`com.propig.app`), 서명 인증서가 같으며, 후보의 `versionCode`가 더 크다(`versionName`은 둘 다 `1.2.0`이라 구분에 쓰지 않는다). 확인값(패키지·`versionCode`·서명 인증서 SHA-256)과 APK 파일 SHA-256, 빌드 커밋을 결과에 적는다. 갱신 검수는 **같은 시험 키로 서명한 APK 쌍**(로컬 시험 키는 저장소·PR에 넣지 않음) 또는 **같은 Play 앱 서명을 쓰는 내부 테스트 트랙의 두 버전**으로만 한다. CI debug APK 쌍은 러너마다 디버그 키가 달라 갱신 검수에 쓸 수 없다(아래 표, 2026-12-03 확인): 그대로 설치하면 서명 불일치로 거부되고, 지우고 다시 설치하면 놓인 위젯이 사라진다. CI debug APK는 (a)·(b)와 새로 놓는 검수에만 쓴다<br><br>참고 CI debug APK(`propig-android-packages`의 `apk/debug/app-debug.apk`, 둘 다 `com.propig.app` · `1.2.0` · `versionCode` 3): 은퇴 전 `9bb8963` [실행 47035397433](https://github.com/playzzin/propig/actions/runs/47035397433) 파일 SHA-256 `96421503533cdd639e343e1e40196153668682c7dc196345642ab53e8d6de972`, 서명 인증서 SHA-256 `8ecf3b132d3aa59e45d2ff5a200d26b0a1a777e0cadeec5a7c72a57d422ce703` / 은퇴 적용 `754938f` [실행 47033621784](https://github.com/playzzin/propig/actions/runs/47033621784) 파일 SHA-256 `46ee0ddd4308bc65a798a53aaa9427d22174616aa70e872fb7e41edcdaee174e`, 서명 인증서 SHA-256 `8c010ed146573d809e6f6116685ba390e8f489005f7ab1ab4643dc8530b2a1e6` | 잘림·겹침 없음, 48dp 터치, 설정 저장, ‘위젯을 불러올 수 없음’ 없음, (a)~(c)는 런처·OS 버전별 결과를 기록 | 내부 테스트 | Claude | |
| Q11 | Android | WebView | Android 7.0(최소), 최신 버전 | 로그인·대시보드·관심 종목 화면·로그아웃 | WebView 버전 차이로 깨지는 화면 없음, Google 로그인 성공(Play 서명 인증서 등록 확인) | 내부 테스트 | Claude | |
| Q12 | Android | FCM 수신 | 운영, 내부 테스트 설치본 | 웹에서 할 일 체크, 고정 메모 수정, 관제탑 표시 항목 요청 | 위젯이 약 1분 안에 해당 범위만 갱신, 알림 없음, 요청은 ‘적용됨’ | 내부 테스트 | Claude | |
| Q13 | Android | 관심 종목 평일 휴장일 `휴장` | CI(Robolectric `MarketHolidayTest`·`GlanceLayoutTest`, 에뮬레이터 `marketShowsHolidayAtEverySize`) | **결정(2026-12-04): 평일 휴장일에 `휴장`을 표시한다.** 시세는 금융위원회 일별 종가라 다음 영업일에 올라와 장중에도 마지막 거래일이 오늘이 아니므로, 마지막 거래일로는 휴장을 가릴 수 없어 KRX 휴장일 목록(`android/.../widget/KrxCalendar.kt`)을 쓴다. 2026은 KRX 공지, 2027은 월력요항으로 계산한 잠정 목록이다. **2027 목록을 KRX 연간 휴장일 공지(12월 중순 예정)와 대조해 `CONFIRMED`에 넣는다.** 이후 해마다 7월까지 다음 해를 넣고 1월 전에 확정한다. 검사는 셋으로 나뉜다: PR은 오늘 날짜와 무관한 고정 날짜 검사만(`MarketHolidayTest`, `check-krx-calendar.mjs --self-test`), 예약 워크플로 `krx-calendar-reminder.yml`(6/25, 12/15, 12/28, `main`에 들어간 뒤 동작)은 다음 해가 없거나 올해가 미확정이거나 12월에 다음 해가 잠정이면 실패해 알리고, 출시(A8·A9)는 그 해 목록 확정이 필수다. 출처: KRX 휴장 규칙(global.krx.co.kr), 2026·2027 월력요항(astro.kasi.re.kr), KRX 2026-05-20 발표(6/3·7/17). **KRX 2026 연간 공지 원문과 줄 단위 대조는 아직 하지 못했다** | 설·추석·대체공휴일·선거일·연말 휴장일(서울 날짜 기준, 장 시간 밖 포함)에 모든 크기에서 `휴장`, `장 마감` 없음, 설명 낭독 `오늘은 증시 휴장일`(4×4는 상태 줄 설명). 2×1은 등락률 자리에 `휴장`. 주말과 평일 장 시간 밖은 그대로 `장 마감`. 목록이 없는 해는 예전처럼 평일 규칙 | 출시 전(2027 확정은 2026-12-31 전) | Claude | 구현 PR, 2027 KRX 대조 대기 |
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
| Q24 | Windows | 국내 증시 업그레이드와 캐시 | 이전 Store 설치본과 Store 후보, 호환 Hosting, 승인된 시세 검수 환경 | 업데이트 후 연결 설정·상세 창을 열고 종목을 갱신한 뒤 오프라인 재시작 | 기존 프로필과 키 유지, 새 종목과 수신 시각 반영, 캐시만 열릴 때 저장된 값이라고 표시 | Store 후보 | Codex | |
| Q25 | Windows | 새 설치·배치 및 오프라인 복원 | 깨끗한 Windows 사용자와 기존 Store 사용자, Store 후보 | 첫 실행 예시, 테마 네 종·강조색·글꼴, 저장한 조합을 확인하고 위젯 10개 상주에서 포커스와 리소스를 측정한 뒤 오프라인 재시작 | 예시가 첫 실행에 표시되고 기존 배치·프리셋과 창 좌표가 복원됨. 포커스와 리소스 측정 기록 | Store 후보 | Codex | |
| Q26 | Windows | 달력 실기·접근성 | Store 후보, 너비 240 DIP, 125·150·175%와 혼합 DPI, OS 고대비, Narrator 또는 NVDA | 테마·글꼴 변경, 키보드로 월 이동, 실제 절전 복귀와 시각·표준시간대 변경 | 날짜·포커스 식별, 맨 아래 주까지 탐색 가능, 복귀 날짜와 월 이동 낭독이 동작 | Store 후보 | Codex | |
| Q27 | 관제탑 | 웹 → Windows·Android → 웹 | 같은 승인된 테스트 계정, 설치된 Store 후보와 Play 내부 테스트 빌드 | 두 기기에 같은 시나리오로 지원하는 설정을 요청한다. Windows에서 배치·테마·조합의 합친 요청, 잠금·버전 충돌·오프라인 재연결·중복을 확인한다 | 기기별 요청 ID가 웹·기기에서 일치, 합친 Windows 요청에 적용 결과 하나와 한 번 증가한 버전, 거절 시 설정 유지 | Store 후보 | Codex·Claude | |
| Q28 | Windows | MiraBox·기존 PC 위젯 | Store 후보, 격리 프로필 | MiraBox 온라인·오프라인 화면과 시스템·PC 위젯을 열고 웹 연결을 확인 | 기존 표시·포커스·설정 정상, 오프라인 재실행 후 저장값 복원 | Store 후보 | Codex | |
| Q29 | Windows | AI 사용량 실기 | 이전 Store 설치본과 후보, 격리 Windows 테스트 프로필, 검수용 Codex CLI·Claude Code·Antigravity와 ProPig 테스트 계정 | 공유 항목과 상태줄 설정을 기록하고 업데이트한다. CLI·상태줄과 수집값을 대조하고 좁은 창의 Tab·마우스·OS 고대비, 접기·숨김·오프라인 재실행을 확인한다. 공유와 Claude Code 상태줄을 각각 켜고 해제한 뒤 로그아웃·게스트를 확인한다 | 잔여량·초기화·측정 시각과 Codex·Claude 7일 기록이 원본과 일치함. 포커스·캐럿 표시, 숨긴 창의 조회 중단, 재실행 뒤 배치 복원. 업데이트 전의 공유 선택·상태줄 연결 유지, 웹에는 선택한 항목만 표시. 연결한 상태줄이 동작하고 해제 뒤 다른 설정값이 보존됨. 로그아웃·게스트 상태에서 수집 및 새 공유 전송 0건 | Store 후보 | Codex | |

## 8. 출시 뒤

- 첫 주: Functions 오류 로그, FCM 등록 해제 토큰 삭제 수, Play Console 비정상 종료·ANR, 관제탑 ‘실패한 요청’ 추이를 매일 본다.
- 결과와 결정은 handoff와 이 문서의 표에 남긴다.
