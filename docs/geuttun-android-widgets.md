# 그뚠앱 Android 홈 위젯 (3단계-A)

그뚠앱(`android/app`, 패키지 `com.propig.app`)의 홈 화면 위젯을 Jetpack Glance로 다시 만들었다. 원칙은 **보기는 어디서나, 실행은 그 기기에서**다. 앱을 열지 않고 홈 화면에서 보고, 한 번 눌러 기록한다.

## 위젯

| 위젯 | 종류 ID | 하는 일 | 데이터 |
| --- | --- | --- | --- |
| 오늘 할 일 | `todo` | 오늘 할 일과 날짜 없는 할 일 보기, 체크, `+`로 추가 | `users/{uid}/todoListTasks` |
| 오늘 습관 | `habit` | 고른 체크형 습관 보기와 체크 | `users/{uid}/habitTracker/workspace` |
| 고정 메모 | `memo` | 고른 메모(기본: 최근 고정 메모) 보기, `+`로 한 줄 덧붙이기 | `users/{uid}/stickyNotes` |
| 오늘 요약 | `summary` | 오늘 할 일·습관 완료 수, 4×4에서 남은 일 체크 | 할 일 + 습관 |
| 시계·날씨 | `clock` | 시계(TextClock)와 계정 도시의 날씨 | `pcWidgetSettings/weather.station`, Bright Sky |

- 같은 필드를 웹과 같은 방식으로 쓴다. 할 일 체크는 `completedDates`에 `arrayUnion/arrayRemove`, 날짜 없는 할 일은 `__anytime__` 키, 습관 체크는 `records.<날짜>.<id>.checked` 필드 경로, 할 일 추가는 웹 데스크톱 위젯과 같은 `once` 문서, 메모 한 줄은 트랜잭션으로 본문 끝에 덧붙인다(4000자 제한, 체크리스트·보관 메모는 앱에서만 편집).
- 요약 수는 웹 대시보드와 같다. 할 일은 오늘 예정 + 끝나지 않은 날짜 없는 할 일, 습관은 모든 습관 중 오늘 기록이 있는 것.
- 날씨는 웹·그뚠뎃이 쓰는 무료 Bright Sky(DWD) API를 키 없이 부른다. 도시는 계정 설정을 따르고 없으면 서울이다.

### 관심 종목은 만들지 않았다

국내 시세는 사용자 본인의 공공데이터포털 인증키가 필요하다. 웹은 그 키를 기기 브라우저의 암호화 저장소(`geuttun-market`)에 두거나, 계정 시세 연결(`marketAccount` + `accountMarket` 함수, 서버에 암호화 보관)을 쓴다. 위젯에서 시세를 보려면 키를 Android로 옮기거나 `accountMarket`을 15분마다 호출해야 하는데, 앞의 것은 키 저장 경계를 바꾸고 뒤의 것은 계정 시세 키와 공유 호출 한도를 쓴다. 과업 조건(유료 API 또는 `marketAccount`가 필요하면 구현하지 않음)에 따라 제외했다. 푸시의 `market` 범위는 받아도 무시한다.

## 크기와 화면

`SizeMode.Responsive`로 네 가지 배치를 만든다. 런처가 알려 준 크기에 맞는 가장 큰 배치를 고른다.

| 칸 | 기준 크기 | 화면 |
| --- | --- | --- |
| 2×1 | 110×48dp | 숫자 한 줄(남은 할 일, 습관 2/4, 메모 제목, 시계+기온) |
| 2×2 | 110×110dp | 머리 + 목록 3개 |
| 4×2 | 250×110dp | 머리(추가·새로고침 버튼) + 목록 5개 |
| 4×4 | 250×250dp | 전체 목록(최대 30), 요약은 남은 일, 시계는 시간별 예보 |

상태 화면은 다섯 가지다. 로그인 필요(누르면 앱), 불러오는 중, 빈 값, 오류(누르면 다시 시도), 오프라인(마지막 데이터 + `오프라인 · 오후 3:12 기준`). 저장이 끝내 실패하면 10분 동안 `저장하지 못했어요`를 보여 준다.

디자인은 1단계 토큰(`res/values/geuttun_*.xml`)을 쓴다. 그뚠 테마는 낮에 paper, 밤에 neon-glass이고, 글자·강조색 쌍은 `npm run verify:tokens`의 AA 검사 대상 쌍만 쓴다. 휴대폰 배경색 테마는 Android 12 이상의 동적 색(system_neutral/accent)이며 그보다 낮으면 그뚠 테마로 그린다. 누르는 곳은 모두 48dp 이상이고 내용 설명을 단다. 시계는 RemoteViews `TextClock`이라 앱을 깨우지 않고 간다. 숫자(`h:mm`/`HH:mm`)는 줄바꿈 없는 한 줄로 두고 오전·오후는 따로 그린다. 2×1은 숫자와 기온만, 2×2는 오전·오후를 날짜 줄 앞에 둔다. 하나의 `a h:mm`에 `maxLines`만 주면 좁은 위젯에서 공백에서 줄이 바뀌어 `AM`만 보였다.

위젯 선택기 미리보기는 Android 12 이상에서 `widget_preview_*` 레이아웃, 그 아래에서 `widget_preview_*` 그림을 쓴다. 설명은 `widget_*_description`이다.

## 설정

위젯을 추가하면 `WidgetConfigActivity`가 열린다(Android 12 이상은 건너뛸 수 있고 길게 눌러 다시 설정할 수 있다). 위젯마다 따로 저장한다.

- 테마: 그뚠 테마 / 휴대폰 배경색
- 배경 불투명도: 40~100%
- 습관 위젯: 표시할 체크형 습관
- 메모 위젯: 표시할 메모(고정 메모가 위에 온다)

습관·메모 선택은 계정이 바뀌면 지우고 테마·불투명도는 남긴다. 설정이 없는 위젯(1.1에서 놓은 위젯 포함)은 기본값과 앱(`HabitsActivity`)에서 고른 습관을 쓴다.

## 기록과 갱신

- **체크·추가**: 누르면 기기 대기열(`geuttun-widget-queue`)에 넣고 바로 다시 그린다. WorkManager가 네트워크가 있을 때 순서대로 보낸다. 오프라인이면 남겨 두고 재시도한다. 같은 항목을 여러 번 누르면 마지막 상태만 보낸다. 다른 계정의 대기 항목은 보내지 않고 버린다. 지워진 항목처럼 다시 해도 안 되는 쓰기는 버리고 알린다.
- **중복 방지와 시간 초과**: 메모 한 줄은 대기열 항목 ID로 `users/{uid}/geuttunWidgetReceipts/{actionId}`(종류와 시각만)를 같은 트랜잭션에 쓴다. 응답을 잃은 뒤 재시도해도 두 번 붙지 않고, 일부러 같은 문장을 다시 입력하거나 앞 줄의 끝과 같은 문장을 입력해도 저장된다. 할 일 추가는 미리 만든 문서 ID로 같은 효과를 낸다. 읽기·쓰기의 자체 제한 시간(20초)은 취소가 아니라 네트워크 오류로 처리해 대기열을 남기고 다시 시도한다.
- **`+`**: 앱 전체가 아니라 다이얼로그 테마의 `QuickInputActivity`(한 줄, 200자)만 연다.
- **푸시**: `GeuttunMessagingService`가 data 메시지 `{ kind: 'geuttun-widget-refresh', scopes, at }`를 받아 해당 범위만 다시 읽는다(`habit,summary` → 습관·요약, `todo,summary` → 할 일·요약, `memo`, `weather`; `market`은 무시). 알림은 띄우지 않는다. 다시 읽은 값이 같으면 다시 그리지 않아, 자기 체크가 푸시로 되돌아와도 깜박이지 않는다.
- **보조 갱신**: 위젯이 하나라도 있으면 15분 주기 WorkManager 갱신을 둔다. 자정에 한 번 다시 그려 `오늘`을 새로 계산하고, 시간·시간대 변경과 앱 업데이트 때도 다시 읽는다. 마지막 위젯을 지우면 주기 작업을 끈다.
- 서버 푸시는 고정 메모가 바뀔 때만 `memo`를 보낸다. 고정하지 않은 메모를 고른 메모 위젯은 15분 갱신과 새로고침으로 따라간다.

## 인증과 계정

인증 방식은 바꾸지 않았다. 앱은 이미 `@capacitor-firebase/authentication`(`skipNativeAuth: false`)으로 네이티브 Firebase 세션을 갖고, 이메일 로그인도 네이티브 세션에 맞춘다(`AuthContext.syncAndroidPasswordSession`). 위젯은 1.1의 규칙 그대로 네이티브 세션의 uid가 대시보드가 확인한 계정(`dashboard-today`의 `uid`)과 같을 때만 읽고 쓴다.

- 계정이 바뀌면(`DashboardWidget.setAccount`) 캐시, 대기열, 위젯별 습관·메모 선택을 지운다.
- 로그아웃 때 웹이 네이티브 로그아웃 전에 `DashboardWidget.signOut`을 부른다. 아직 세션이 있을 때 `pushTargets/{deviceId}`를 지우고 FCM 토큰을 폐기한 뒤 위젯을 비운다.

## 기기 등록 (#143)과 푸시 대상

- `deviceId`는 계정별로 네이티브(`geuttun-device`)에 둔다. 처음 한 번은 대시보드가 WebView에 두었던 값을 넘겨받아 같은 기기 항목을 잇는다.
- 네이티브가 `users/{uid}/devices/{deviceId}`에 `appVersion`(설치된 APK의 `versionName`, 예 `1.2.0`), `osVersion`, 모델 이름, `capabilities: [dashboard, home-widgets, push]`, `widgetCount`를 쓰고, `widgets/android-<appWidgetId>`에 위젯 사본을 쓴다. 위젯 사본은 `kind`, `width`/`height`(dp), `opacity`, `items: [size-4x2, theme-geuttun]`만 담고 위치는 `0,0`, `layer: desktop`이다. 습관 ID·메모 ID·메모 본문·토큰·경로·URL은 넣지 않는다. 바뀐 위젯만 `version`을 올리고, 없어진 위젯 문서는 지운다.
- 웹 대시보드는 네이티브가 답하면 그 ID와 앱 버전으로 `lastSeenAt`만 갱신하고 `widgetCount`는 쓰지 않는다. 1.1 APK에서는 예전처럼 `web`과 `widgetCount: 0`을 쓴다.
- FCM 토큰은 `users/{uid}/pushTargets/{deviceId}`에 `{ platform: 'android', token, appVersion, updatedAt: serverTimestamp() }` 네 필드만 쓴다(규칙은 PR #145). 토큰이 바뀌거나 7일이 지나면 다시 쓴다.

## 기존 위젯 이전

1.1의 `오늘 요약`(`com.propig.app.TodayWidget`)과 `오늘 습관`(`com.propig.app.HabitWidget`)은 같은 클래스 이름과 같은 provider XML 이름을 유지한다. 업데이트 뒤 Android가 같은 위젯을 Glance로 다시 그리므로 홈 화면에서 사라지지 않는다. 1.1이 `dashboard-today`에 남긴 오늘 완료 수는 같은 계정·같은 날이면 첫 네이티브 읽기 전까지 그대로 보여 준다(오프라인에서 업데이트해도 값이 사라지지 않는다). 앱 ID와 서명 체계는 그대로이고 `versionName`만 `1.2.0`으로 올렸다(`versionCode`는 기존처럼 `HABIT_ANDROID_VERSION_CODE`).

`android/habit-store`는 앱의 소스 세트로만 쓴다. 독립 Gradle 프로젝트(`ProPigHabits`)는 CI에서 만들지 않았고 위젯 코드가 `android/app`의 Kotlin으로 옮겨져 더 이상 따로 빌드되지 않는다.

## 코드

- Kotlin/Glance: `android/app/src/main/java/com/propig/app/widget/` (`ui/`에 위젯 화면), `LegacyWidgets.kt`
- 리소스: `res/xml/*_widget.xml`, `res/layout/widget_*`, `res/drawable/ic_widget_*`, `res/values/geuttun_widgets.xml`
- 웹 브리지: `src/app/propig/_lib/mobileDashboardWidget.ts`(`device`, `signOut`), `src/lib/geuttunAndroidDevice.ts`
- 빌드: Kotlin 2.4.10(Firebase BOM 35의 Kotlin 메타데이터를 읽으려면 2.3 이상 필요), Glance 1.1.1, WorkManager 2.10.0

## 검증

```bash
cd android
./gradlew :app:assembleDebug :app:bundleRelease :app:assembleDebugAndroidTest :app:testDebugUnitTest
# Android 에뮬레이터: 위젯 바인딩·탭·대시보드 열기, 푸시 범위 갱신, 위젯 5종 × 4크기 × 라이트/다크 스크린샷
bash scripts/check-android-dashboard-widget.sh android/app/build/outputs/apk/debug/app-debug.apk android/app/build/outputs/apk/androidTest/debug/app-debug-androidTest.apk
# Firestore 에뮬레이터(격리, demo-propig-android-widgets): 네이티브가 쓰는 pushTargets·devices·widgets 값과 규칙
FIRESTORE_EMULATOR_HOST=127.0.0.1:8194 node scripts/verify-geuttun-android-widgets-emulator.mjs
```

- 시계 검사(`clockShowsTheTimeInEveryHourFormat`): 기기를 12시간제와 24시간제로 바꿔 네 크기마다 시·분 숫자가 잘리지 않고 그려지는지, 오전·오후가 12시간제(2×2 이상)에서만 온전히 보이는지 확인하고 `12h-clock-*`, `24h-clock-*` 캡처를 남긴다(산출물 `geuttun-android-widget-checks`에 모두 48장).
- 에뮬레이터 호스트 검사(`GeuttunWidgetHostTest`): 1.1 provider 이름 유지, 할 일을 누르면 위젯에 바로 반영되고 대기열을 거쳐 저장, 오늘 요약을 누르면 대시보드, `geuttun-widget-refresh` 데이터 메시지(`todo,summary`)가 할 일 위젯만 다시 그리고 메모 위젯은 그대로인지, 40장 스크린샷.
- Glance 세션이 살아 있는 동안에도 다시 그리도록 `WidgetUpdater.revisions`를 Compose 상태로 읽고 `key(revision)`로 감싼다. 데이터가 Compose 밖(기기 캐시)에 있어서, 이것이 없으면 세션이 끝날 때까지 체크·푸시가 화면에 늦게 나타난다.
- 단위 검사는 고정된 시각(2026-12-02 00:00 UTC = 09:00 KST)을 쓰며 UTC와 KST에서 같은 결과를 낸다(`JAVA_TOOL_OPTIONS=-Duser.timezone=UTC ./gradlew :app:testDebugUnitTest --rerun`).
- 단위 검사(Robolectric): `GlanceLayoutTest`(크기별 화면, 상태 5종, 동적 색), `WidgetSyncTest`(오프라인 대기열, 재시도, 영구 실패, 계정 변경, 푸시 범위, 같은 값 재그리기 생략), `WidgetConfigActivityTest`(설정 저장·취소), `WidgetLogicTest`(웹과 같은 반복·요약 규칙, 허용 필드).
- CI `Habit store packages`의 Android 작업이 위 명령을 실행하고, 스크린샷과 단위 검사 보고서를 `geuttun-android-widget-checks` 산출물로 올린다.
- 에뮬레이터 검사는 고정 데이터만 쓰고 Firebase나 네트워크에 쓰지 않는다.
