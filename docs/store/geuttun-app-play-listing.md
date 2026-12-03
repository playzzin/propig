# 그뚠앱 Google Play 등록 자료 (5단계-A 초안)

그뚠앱(Android, 패키지 `com.propig.app`)을 Google Play에 올릴 때 쓰는 목록 문구, 스크린샷 계획, 데이터 보안 양식 초안, 권한·등급 메모, 버전과 서명 절차다. **제출은 오너 승인 뒤에 한다.** 이 문서는 준비만 한다. 출시 순서와 승인 항목은 `docs/geuttun-release-checklist.md`가 정본이다.

비밀값(키스토어, 비밀번호, 서비스 계정)은 이 문서와 저장소에 넣지 않는다. 이름만 적는다.

## 1. 기본 정보

| 항목 | 값 | 근거 |
| --- | --- | --- |
| 앱 이름 (30자) | 그뚠앱 - 홈 화면 할 일·습관·메모 위젯 | `capacitor.config.ts` `appName: '그뚠앱'` |
| 패키지 | `com.propig.app` | `android/app/build.gradle` `applicationId` |
| 기본 언어 | 한국어(ko-KR) | |
| 앱/게임 | 앱 · 카테고리 **생산성** | |
| 무료/유료 | 무료, 광고 없음, 인앱 결제 없음 | 광고·결제 SDK 없음(`android/app/build.gradle` 의존성) |
| 연락처 이메일 | (오너가 Play Console에 입력) | 개인 주소를 이 문서에 쓰지 않는다 |
| 개인정보처리방침 URL | `https://propig-63524.web.app/propig/privacy` (초안, 공개 전 오너 검토 필요) | Play 필수 항목. 초안은 별도 PR에서 만든다(점검표 A13) |

### 짧은 설명 (80자 이하)

> 할 일·습관·메모를 홈 화면 위젯으로. Windows 바탕화면, 웹과 한 계정으로 이어집니다.

### 긴 설명 (4000자 이하)

> 그뚠앱은 오늘 할 일, 습관, 고정 메모를 앱을 열지 않고 홈 화면에서 보고 바로 체크하는 위젯 앱입니다. 같은 계정으로 Windows 바탕화면 위젯 그뚠뎃, 웹 대시보드 그뚠웹과 이어져, 어디서 체크해도 모든 기기에 반영됩니다.
>
> ■ 홈 화면 위젯 5종
> • 오늘 할 일 — 오늘 할 일과 날짜 없는 할 일을 보고 한 번 눌러 완료. + 버튼으로 바로 추가
> • 고정 메모 — 고른 메모를 보고 + 버튼으로 한 줄 덧붙이기
> • 오늘 요약 — 오늘 할 일·습관 완료 수를 한눈에, 큰 크기에서는 남은 할 일과 습관을 바로 체크
> • 시계·날씨 — 시계와 내가 고른 도시의 날씨, 큰 크기에서는 시간별 예보
> • 관심 종목 — 앱에서 마지막으로 받은 코스피·코스닥과 관심 종목 시세
>
> ■ 크기와 테마
> • 2×1부터 4×4까지, 크기에 맞춰 보여 주는 내용이 달라집니다
> • 그뚠 테마(낮에는 밝게, 밤에는 어둡게) 또는 휴대폰 배경색(Android 12 이상)
> • 배경 불투명도 40~100%
>
> ■ 오프라인에서도
> • 체크와 추가는 휴대폰에 모아 두었다가 연결되면 순서대로 저장합니다
> • 마지막으로 받은 내용과 시각을 함께 보여 줍니다
>
> ■ 세 기기를 한 계정으로
> • 웹의 관제탑에서 내 휴대폰과 PC의 위젯을 한곳에서 보고, 표시 항목·테마·불투명도 변경을 요청할 수 있습니다
> • 다른 기기에서 바꾼 할 일·습관·메모는 알림 없이 위젯만 조용히 새로 고칩니다
>
> ■ 개인정보
> • 광고가 없고, 데이터를 제3자와 공유하지 않습니다
> • 위젯 배치 정보에는 메모 본문, 파일 경로, 장치 일련번호를 넣지 않습니다
> • 국내 시세 인증키는 위젯이 받지 않습니다
>
> 시세는 금융위원회 공공데이터(일별 종가)로 실시간 시세가 아니며, 투자 판단의 근거로 쓰지 마세요.

### 기능 목록 (등록 정보·스크린샷 문구용)

1. 위젯 5종 × 4크기(2×1·2×2·4×2·4×4)
2. 홈 화면에서 바로 체크·추가(할 일, 습관, 메모 한 줄)
3. 오프라인 대기열과 자동 재시도
4. 그뚠 테마·휴대폰 배경색, 불투명도
5. 다른 기기 변경 시 조용한 위젯 새로 고침(FCM data 메시지, 알림 없음)
6. 웹 관제탑에서 기기·위젯 관리

## 2. 그래픽 자료와 스크린샷 계획

Play 요구: 휴대폰 스크린샷 2~8장(각 변 320~3840px, 긴 변이 짧은 변의 2배 이하), 아이콘 512×512, 그래픽 이미지 1024×500.

### 원본: CI 캡처

`Habit store packages` 워크플로의 산출물 **`geuttun-android-widget-checks`**(`outputs/widget-shots/`)에 위젯 단독 캡처 70장이 있다(`scripts/check-android-dashboard-widget.sh`, `GeuttunWidgetHostTest`). 예시 데이터만 쓰므로 개인정보가 없다.

| 파일 이름 | 내용 | 수 |
| --- | --- | --- |
| `{light,dark}-{kind}-{size}.png` | `kind` = `todo` `memo` `summary` `clock` `market`, `size` = `2x1` `2x2` `4x2` `4x4` | 5 × 4 × 2 = 40 |
| `{light,dark}-habit-retired-{size}.png` | 은퇴한 오늘 습관의 안내 화면(이미 놓인 위젯). 검수용, Play에 쓰지 않는다 | 4 × 2 = 8 |
| `{12,24}h-clock-{size}.png` | 시계 12·24시간제 | 8 |
| `{light,dark}-market-{state}-4x2.png`, `{light,dark}-market-push-4x4.png` | 관심 종목 상태(`no-quotes` `failed` `stale-closed` `refresh-failed` `offline` `signed-out`)와 푸시 뒤 4×4 | 14 |

위젯 단독 캡처(예: 4×2는 731×346)는 Play 비율 조건(긴 변 ≤ 짧은 변 × 2)을 넘기므로 그대로 올릴 수 없다. **휴대폰 화면 크기의 합성 스크린샷**으로 만든다.

### 위젯 × 크기 × 라이트·다크 계획

| 위젯 | 2×1 | 2×2 | 4×2 | 4×4 | 라이트·다크 |
| --- | --- | --- | --- | --- | --- |
| 오늘 할 일 `todo` | ○ | ○ | ● 대표 | ○ | 둘 다 |
| 고정 메모 `memo` | ○ | ○ | ● 대표 | ○ | 둘 다 |
| 오늘 요약 `summary` | ○ | ● 대표 | ● 대표 | ● 4×4 남은 일 | 둘 다 |
| 시계·날씨 `clock` | ● | ○ | ○ | ● 시간별 예보 | 둘 다 |
| 관심 종목 `market` | ○ | ○ | ● 대표 | ○ | 둘 다 |

●는 Play 스크린샷에 쓰는 캡처, ○는 검수용으로만 둔다. 40장 전부를 Play에 올리지 않는다. 오늘 습관 위젯은 은퇴했다(습관은 오늘 요약에서 본다, `docs/geuttun-android-widgets.md` ‘은퇴한 위젯’). 등록 정보와 스크린샷에는 넣지 않는다. 다만 `hide_from_picker`는 Android 9(API 28) 이상에서 런처가 따를 수도 있는 표시 힌트라, Android 7.0~8.1이나 힌트를 무시하는 런처에서는 선택기에 ‘오늘 습관 (제공 종료)’로 남을 수 있다(놓으면 안내만 나온다). 그래서 등록 정보에 ‘위젯 선택기에 5종만 보인다’고 쓰지 않는다.

| Play 슬롯 (1080×2340, 9:19.5) | 구성 | 사용할 CI 캡처 |
| --- | --- | --- |
| 1. 대표 — “홈 화면에서 바로 체크” | 라이트 홈 화면에 4×2 할 일 + 2×2 요약 + 2×1 시계 | `light-todo-4x2`, `light-summary-2x2`, `light-clock-2x1` |
| 2. “밤에는 어둡게” | 다크 홈 화면에 같은 배치 | `dark-todo-4x2`, `dark-summary-2x2`, `dark-clock-2x1` |
| 3. “오늘을 한눈에” | 요약 4×2·4×4 | `light-summary-4x2`, `dark-summary-4x4` |
| 4. “메모 한 줄 덧붙이기” | 고정 메모 4×2와 + 입력 대화 상자 | `light-memo-4x2` (+ 입력 대화 상자는 새 캡처 필요) |
| 5. “시계·날씨” | 시계 4×4 시간별 예보 | `light-clock-4x4`, `dark-clock-4x4` |
| 6. “관심 종목” | 관심 종목 4×2·오래된 시세 표시 | `light-market-4x2`, `light-market-stale-closed-4x2` |
| 7. “웹 관제탑과 연결” | 그뚠웹 관제탑 390px 화면(에뮬레이터 데이터) | `scripts/verify-geuttun-control-tower-browser.mjs` 산출물 |

**제작 전에 고칠 것(검수 중 발견)**

- 실행 `46842004019`(develop `170375f`)의 `dark-summary-2x2.png`, `light-summary-2x2.png`에서 두 번째 줄(습관)이 아래에서 잘린다. 2×2 요약 배치 확인이 필요하다(`android/**` 담당 작업).
- 같은 실행의 `light-clock-4x2.png`가 `12월 2일 Wednesday`처럼 영어 요일을 그린다. 에뮬레이터 로캘이 `en-US`이기 때문이다. Play용 캡처는 `ko-KR` 로캘로 다시 찍는다.
- 합성 스크린샷(런처 배경 + 위젯 배치)을 만드는 CI 단계는 아직 없다. `android/**` 작업에서 실제 런처 홈 화면 캡처(`adb exec-out screencap`)를 추가하거나, 위 캡처를 고정 배경 위에 배치하는 스크립트를 만든다. 어느 쪽이든 예시 데이터만 쓴다.

아이콘 512×512와 그래픽 이미지 1024×500은 아직 없다(디자인 필요).

## 3. 데이터 보안 양식 초안

근거는 실제 코드가 저장·전송하는 필드다. **오너 확인** 표시는 운영 설정에 따라 답이 달라지는 항목이다.

### 앱이 수집하거나 공유하는 데이터

| Play 데이터 유형 | 수집 | 공유 | 목적 | 선택 여부 | 근거(코드·문서) |
| --- | --- | --- | --- | --- | --- |
| 개인 정보 › 이메일 주소 | 예 | 아니요 | 계정 관리 | 필수(로그인 시) | Firebase Auth 이메일·Google 로그인(`src/contexts/AuthContext.tsx`, `@capacitor-firebase/authentication`) |
| 개인 정보 › 이름 | 예 | 아니요 | 계정 관리 | 선택(Google 로그인 프로필) | Firebase Auth가 Google 계정의 표시 이름을 보관 |
| 개인 정보 › 사용자 ID | 예 | 아니요 | 앱 기능, 계정 관리 | 필수 | Firebase `uid`(모든 `users/{uid}/…` 경로) |
| 앱 활동 › 기타 사용자 제작 콘텐츠 | 예 | 아니요 | 앱 기능 | 필수(사용하는 기능만) | 할 일 `users/{uid}/todoListTasks`, 습관 `habitTracker/workspace`, 메모 `stickyNotes`, 관심 종목 목록 `propigStore/marketView`, 날씨 도시 `pcWidgetSettings/weather`, 위젯 쓰기 중복 방지 기록 `geuttunWidgetReceipts`(종류·시각만) |
| 기기 또는 기타 ID | 예 | 아니요 | 앱 기능(기기 등록·위젯 새로 고침 푸시) | 필수(로그인 시) | 계정별 무작위 `deviceId`(32자리 16진수), FCM 토큰 `users/{uid}/pushTargets/{deviceId}` `{ platform, token, appVersion, updatedAt }`(`docs/geuttun-widget-push.md`) |
| 앱 정보 및 성능 › 기타 | 예 | 아니요 | 앱 기능(관제탑 기기 목록·진단) | 필수(로그인 시) | `users/{uid}/devices/{deviceId}`의 `reportedName`(모델 이름), `osVersion`, `appVersion`, `capabilities`, `widgetCount`, `lastSeenAt`, 위젯 사본 `kind`·`width`·`height`·`opacity`·`items`(`docs/geuttun-android-widgets.md` ‘기기 등록’) |
| 앱 활동 › 앱 상호작용 | **예** | 아니요 | 분석 | 필수(끌 수 있는 설정 없음) | Firebase Analytics(웹 SDK). 아래 ‘Firebase Analytics’ 참고 |
| 기기 또는 기타 ID › 분석용 클라이언트 ID | **예** | 아니요 | 분석 | 필수 | Analytics가 WebView 저장소에 두는 무작위 클라이언트 ID(`_ga` 쿠키 등). 계정 `uid`와 연결하지 않는다 |
| 앱 정보 및 성능 › 비정상 종료 로그·진단 | 아니요 | 아니요 | — | — | Android에 Crashlytics 없음. 운영 배포 워크플로가 `DISABLE_SENTRY=true`로 Sentry를 끈다(`.github/workflows/firebase-deploy.yml`) |
| 위치 | 아니요 | 아니요 | — | — | 위치 권한 없음. 날씨는 사용자가 고른 도시(없으면 서울)만 쓴다 |
| 금융 정보 | 아니요 | 아니요 | — | — | 관심 종목 목록은 사용자 콘텐츠로 본다. 시세 인증키는 위젯이 받지 않는다(`MarketLogic.sanitize`) — **오너 확인**: 웹에서 ‘계정 시세 연결’을 쓰면 인증키가 서버에 암호화 보관된다(`functions` `accountMarket`). 앱 WebView에서 그 화면을 쓸 수 있으므로 ‘기타 사용자 제작 콘텐츠’에 포함해 신고할지 결정한다 |
| 연락처, 사진·동영상, 오디오, 파일, 캘린더, 건강 | 아니요 | 아니요 | — | — | 해당 권한·코드 없음 |

### Firebase Analytics

운영 빌드는 `NEXT_PUBLIC_FIREBASE_MEASUREMENT_ID`가 있으면 Firebase Analytics 웹 SDK를 켠다. 운영 배포 워크플로가 이 값을 GitHub Secret에서 넘기므로 **사용한다고 신고한다**. 그뚠앱은 웹 대시보드를 WebView로 열기 때문에 앱 안에서도 같은 코드가 돈다.

- 코드: `src/app/providers.tsx`(운영 빌드에서 첫 화면 5초 뒤 초기화) → `src/firebase/analytics.ts`(`getAnalytics(app)`만 호출). 로컬호스트·개발 빌드·값이 없을 때는 켜지 않는다.
- **직접 보내는 이벤트·식별자: 없음.** 저장소 전체에 `logEvent`, `setUserId`, `setUserProperties` 호출이 없다. 계정 `uid`·이메일을 Analytics에 넘기지 않는다.
- **자동 수집**(Firebase Analytics 웹 기본): `page_view`(페이지 주소·제목·이전 페이지), `first_visit`, `session_start`, `user_engagement`. 식별자는 기기 브라우저 저장소의 무작위 클라이언트 ID다. 브라우저·OS·화면 크기·언어, 그리고 Google이 IP로 추정한 대략적인 지역(국가·도시)이 함께 집계된다.
- 페이지 주소에는 쿼리가 들어간다. 관제탑 기기 상세(`/propig/manage/devices/detail?id=…`)의 `id`는 계정별 무작위 기기 ID라 개인을 식별하지 않지만, 주소에서 빼려면 별도 작업이 필요하다.
- 공유: 아니요(Google은 서비스 제공자). 목적: 분석. 사용자가 끌 수 있는 설정은 지금 없다.
- 대략적인 위치: 앱이 위치를 수집하지는 않지만 Analytics가 IP로 지역을 추정한다. Google의 Play 데이터 보안 안내(Firebase 항목)를 따라 ‘대략적인 위치 › 분석’ 신고 여부를 제출 때 최종 확인한다.

외부 전송: 날씨는 Bright Sky(DWD) 공개 API에 **도시 좌표만** 보낸다(사용자 ID 없음). Firebase(Google)는 서비스 제공자로 처리하므로 ‘공유’에 해당하지 않는다.

### 보안 관행

| 질문 | 답 | 근거 |
| --- | --- | --- |
| 전송 중 암호화 | 예 | Firestore·Firebase Auth·FCM·Hosting 모두 HTTPS/TLS. 앱 WebView 원본은 `https://propig-63524.firebaseapp.com`만 허용(`capacitor.config.ts`). 평문 HTTP 예외는 디버그 빌드의 에뮬레이터 설정(`src/debug/res/xml/geuttun_emulator_network.xml`, #155)에만 있다 |
| 데이터 삭제 요청 방법 | 예 — 앱 안 즉시 삭제 | 계정 메뉴 ‘계정 삭제’와 앱 아이콘 바로가기 ‘계정 삭제’가 `/propig/account-deletion`을 앱 안에서 연다. 다시 로그인해 확인하면 바로 지운다. 계정 전체 삭제와 데이터만 삭제(그뚠 데이터만 지우기)를 모두 제공한다(`docs/account-deletion.md`, 점검표 A7) |
| 독립 보안 검토 | 아니요 | |

### 삭제 경로 (구현됨, 오너 결정 2026-12-03)

1. **계정 삭제 URL(앱 밖 경로)**: `https://propig-63524.firebaseapp.com/propig/account-deletion`. 로그인하지 않은 사람에게는 두 방식, 지워지는 것, 익명화해서 남는 기록과 보관 기간을 보여 주고 로그인을 안내한다(점검표 A7c).
2. **앱 안 경로**: 계정 메뉴 ‘계정 삭제’, 앱 아이콘을 길게 눌러 나오는 ‘계정 삭제’ 바로가기. 같은 화면을 앱 안에서 연다.
3. **범위**: 계정 전체 삭제(Firebase Auth 계정과 모든 ProPig 사이트의 사용자 데이터·파일), 그뚠 데이터만 지우기(계정 유지). 목록은 `functions/src/shared/accountDeletionCatalog.ts`, 설명은 `docs/account-deletion.md`.
4. **보관하는 것(Play ‘보관 예외’)**: 익명화한 활동 로그 1년(보안·운영 감사), AI 비용 장부 5년(회계), 삭제 처리 기록 3년(uid 해시와 시각만, 분쟁 대응).
5. **처리 기간**: 요청하면 바로 처리하며 보통 몇 분 안에 끝난다. 이 휴대폰의 위젯 캐시 등 로컬 데이터는 삭제가 끝난 뒤 묻고 지운다.

## 4. 권한, 콘텐츠 등급, 대상 API

### 권한 (CI APK에서 확인)

실행 `46842004019`의 `propig-android-packages` `app-debug.apk` 병합 매니페스트에서 읽은 권한이다. 앱 자체 매니페스트는 `INTERNET`만 선언하고 나머지는 라이브러리가 더한다.

| 권한 | 출처 | 사용자 노출 | 메모 |
| --- | --- | --- | --- |
| `INTERNET`, `ACCESS_NETWORK_STATE` | 앱, Firebase, WorkManager | 없음 | 동기화·오프라인 판단 |
| `WAKE_LOCK`, `RECEIVE_BOOT_COMPLETED`, `FOREGROUND_SERVICE` | WorkManager, FCM | 없음 | 15분 보조 갱신과 대기열 재시도. 앱은 포그라운드 서비스를 직접 시작하지 않는다. Play Console이 포그라운드 서비스 유형 신고를 요구하면 ‘사용 안 함’으로 답할 수 있는지 병합 매니페스트의 `foregroundServiceType`을 확인한다 |
| `com.google.android.c2dm.permission.RECEIVE` | Firebase Messaging | 없음 | 위젯 새로 고침 data 메시지 |
| `POST_NOTIFICATIONS` | Firebase Messaging이 매니페스트에 추가 | **요청하지 않음** | 앱은 알림을 띄우지 않고 런타임에 이 권한을 요청하지 않는다. 위젯 갱신 푸시는 알림이 없는 data 메시지라 권한 없이 동작한다. 앱 매니페스트에서 `tools:node="remove"`로 병합 선언도 뺀다(오너 승인, 별도 PR) |

위치·카메라·연락처·저장소 권한은 없다.

### 콘텐츠 등급(IARC) 메모

- 폭력·성적 내용·도박·약물 없음. 사용자 간 소통·콘텐츠 공유 없음(자기 계정 데이터만). 위치 공유 없음. 디지털 상품 구매 없음.
- 예상 등급: **전체이용가**(IARC 3+). 설문 답에 따라 Play가 정한다.
- 대상 연령: 만 13세 이상 권장(어린이 대상 아님, 가족 정책 대상 아님). 관심 종목(금융 정보 표시)이 있으므로 ‘어린이 대상’에 체크하지 않는다.
- 광고 포함: 아니요.

### 대상 API 수준

| 항목 | 값 | 근거 |
| --- | --- | --- |
| `targetSdkVersion` | 36 (Android 16) | `android/variables.gradle` |
| `compileSdkVersion` | 36 | 같은 파일 |
| `minSdkVersion` | 24 (Android 7.0) | 같은 파일 |

Play는 새 앱과 업데이트에 ‘출시 시점의 최신 Android 버전 − 1년 이내’ 대상 API를 요구한다. 36은 2026년 요구 수준을 충족한다. 제출할 때 Play Console의 ‘대상 API 수준’ 경고가 없는지 다시 확인한다.

## 5. 버전 계획

| 항목 | 지금 | 근거 |
| --- | --- | --- |
| `versionName` | `1.2.0` | `android/app/build.gradle` (Glance 위젯 3단계에서 올림). 오늘 습관 은퇴(#176) 전후 빌드가 같은 값이므로 빌드 구분에는 커밋, APK 파일 SHA-256, `versionCode`를 쓴다(점검표 Q10) |
| `versionCode` | 환경 변수 `HABIT_ANDROID_VERSION_CODE`, 없으면 `3` | 같은 파일. CI는 저장소 변수 `vars.HABIT_ANDROID_VERSION_CODE`를 넘긴다(`.github/workflows/habit-store-build.yml`) |

규칙:

- `versionCode`는 Play에 올린 적 있는 모든 값보다 커야 하고 줄일 수 없다. 첫 제출 전에 Play Console에서 `com.propig.app`의 기존 버전 코드(있으면)를 확인한다.
- 제안: `versionCode = 주 × 1,000,000 + 부 × 10,000 + 수 × 100 + 빌드`(빌드 0~99). `1.2.0` 첫 내부 테스트 = `1020000`, 같은 버전의 재빌드 = `1020001`… 상한 2,100,000,000 안에서 충분하다. 기존 Play 코드가 이보다 크면 그 값 + 1부터 같은 간격을 쓴다.
- 값은 저장소 변수 `HABIT_ANDROID_VERSION_CODE`로만 바꾼다(코드 기본값 `3`은 개발용). 트랙에 올린 값은 아래 표에 남긴다.
- **오늘 습관 은퇴 갱신 검수(점검표 Q10 c)**: 은퇴 전 기준은 #176 병합 `11613f7`의 첫 부모 `9bb8963`이다(둘째 부모 `754938f`는 은퇴 적용). 설치를 유지한 채 갱신하려면 두 APK가 패키지 이름(`com.propig.app`)과 서명 인증서가 같고 후보의 `versionCode`가 더 커야 한다. 그래서 같은 시험 키로 서명한 APK 쌍(키는 저장소·PR에 넣지 않음)이나 같은 Play 앱 서명을 쓰는 내부 테스트 트랙의 두 버전으로만 검수한다. 지금 CI debug APK 쌍은 둘 다 `versionCode` 3이고 러너마다 디버그 키가 달라 갱신이 서명 불일치로 막힌다. 실행 링크와 파일·인증서 SHA-256은 점검표 Q10에 있다.

| 트랙 | versionName | versionCode | 날짜 | 커밋 |
| --- | --- | --- | --- | --- |
| (내부 테스트 첫 업로드 때 기록) | | | | |

## 6. 서명과 CI 비밀값

- **Play 앱 서명**을 쓴다. Google이 앱 서명 키를 보관하고, 우리는 **업로드 키**로 AAB에 서명해 올린다.
- 업로드 키는 저장소와 CI 로그에 두지 않는다. Gradle은 네 값이 모두 있을 때만 서명한다(하나만 있으면 빌드 실패, `android/app/build.gradle`).

| 이름 | 내용 | 보관 위치 |
| --- | --- | --- |
| `HABIT_ANDROID_KEYSTORE` | 업로드 키스토어 파일의 경로(CI에서는 Secret을 임시 파일로 풀어 그 경로를 넘긴다) | GitHub Environment Secret(예: `play-release`)에 Base64로 |
| `HABIT_ANDROID_STORE_PASSWORD` | 키스토어 비밀번호 | 같은 Environment Secret |
| `HABIT_ANDROID_KEY_ALIAS` | 키 별칭 | 같은 Environment Secret |
| `HABIT_ANDROID_KEY_PASSWORD` | 키 비밀번호 | 같은 Environment Secret |
| `HABIT_ANDROID_VERSION_CODE` | 위 5절 값 | 저장소 변수(비밀 아님) |

- 지금 `Habit store packages`는 서명 값을 넘기지 않아 **서명하지 않은 AAB**를 만든다. 서명 빌드는 승인 대기 Environment(필수 검토자 지정)에서만 돌게 별도 작업으로 추가한다. PR·포크 빌드에는 비밀을 노출하지 않는다.
- Google 로그인: Play 앱 서명 인증서의 SHA-1/SHA-256을 Firebase 프로젝트의 Android 앱(`com.propig.app`)에 등록해야 Play에서 받은 앱의 Google 로그인이 된다(`docs/habit-store-widgets-handoff.md` 3항). 업로드 키 인증서도 내부 테스트 사이드로드용으로 함께 등록한다.

## 7. 내부 테스트 트랙 절차

1. **준비(승인 필요 없음)**: 이 문서의 1~5절을 Play Console에 입력할 초안으로 확정한다. 개인정보처리방침 초안(`/propig/privacy`)의 오너 검토와 계정 삭제 경로를 끝낸다.
2. **오너 승인**: 점검표 A8(Play 내부 테스트 업로드)을 승인받는다.
3. 업로드 키를 만든다(오너 PC, `keytool -genkeypair -v -keystore <파일> -alias <별칭> -keyalg RSA -keysize 4096 -validity 10000`). 파일과 비밀번호는 비밀 저장소에만 보관한다.
4. Play Console → 앱 만들기(또는 기존 `com.propig.app` 선택) → **Play 앱 서명** 사용 동의.
5. GitHub Environment에 6절 비밀값을 넣고 `HABIT_ANDROID_VERSION_CODE`를 정한다.
6. 서명된 `app-release.aab`를 만든다. 업로드 인증서 지문을 Play Console에 표시된 값과 비교한다.
7. Play Console → 테스트 → **내부 테스트** → 테스터 목록(이메일 목록, 최대 100명) → 새 버전 → AAB 업로드 → 출시 노트(한국어) → 검토 및 출시.
8. 앱 콘텐츠: 개인정보처리방침, 광고(없음), 앱 액세스(로그인 필요 → 검토용 테스트 계정 안내: 운영 데이터가 없는 별도 계정), 콘텐츠 등급 설문, 대상 연령, 데이터 보안(3절), 계정 삭제 URL.
9. Play 앱 서명 인증서 지문을 Firebase에 등록(6절)한 뒤, 테스터가 초대 링크로 설치해 점검표의 ‘Android’ 실기 QA를 돈다.
10. 공개(프로덕션) 출시는 별도 승인(점검표 A9). 단계적 출시(예: 10% → 50% → 100%)로 시작하고, 문제가 있으면 ‘출시 중단’한다.
11. 공개되면 `src/app/propig/about/guideContent.ts`의 `STORE_LINKS.play`에 Play 주소를 넣는다.
