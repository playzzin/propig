# 그뚠앱 Android 홈 위젯 (3단계-A, 3단계-C, 4단계-C)

그뚠앱(`android/app`, 패키지 `com.propig.app`)의 홈 화면 위젯을 Jetpack Glance로 다시 만들었다. 원칙은 **보기는 어디서나, 실행은 그 기기에서**다. 앱을 열지 않고 홈 화면에서 보고, 한 번 눌러 기록한다.

## 위젯

| 위젯 | 종류 ID | 하는 일 | 데이터 |
| --- | --- | --- | --- |
| 오늘 할 일 | `todo` | 오늘 할 일과 날짜 없는 할 일 보기, 체크, `+`로 추가 | `users/{uid}/todoListTasks` |
| 고정 메모 | `memo` | 고른 메모(기본: 최근 고정 메모) 보기, `+`로 한 줄 덧붙이기 | `users/{uid}/stickyNotes` |
| 오늘 요약 | `summary` | 오늘 할 일·습관 완료 수, 4×4에서 남은 할 일·습관 체크 | 할 일 + 습관(`users/{uid}/habitTracker/workspace`) |
| 시계·날씨 | `clock` | 시계(TextClock)와 계정 도시의 날씨 | `pcWidgetSettings/weather.station`, Bright Sky |
| 관심 종목 | `market` | 앱 대시보드가 마지막으로 받은 시세와 조회 시각 | 대시보드 스냅샷 + `propigStore/marketView`(목록만) |

- 습관 위젯 ‘오늘 습관’(`habit`)은 은퇴했다. 습관은 오늘 요약과 앱의 습관 트래커에서 본다(아래 ‘은퇴한 위젯’).
- 같은 필드를 웹과 같은 방식으로 쓴다. 할 일 체크는 `completedDates`에 `arrayUnion/arrayRemove`, 날짜 없는 할 일은 `__anytime__` 키, 습관 체크는 `records.<날짜>.<id>.checked` 필드 경로, 할 일 추가는 웹 데스크톱 위젯과 같은 `once` 문서, 메모 한 줄은 트랜잭션으로 본문 끝에 덧붙인다(4000자 제한, 체크리스트·보관 메모는 앱에서만 편집).
- 요약 수는 웹 대시보드와 같다. 할 일은 오늘 예정 + 끝나지 않은 날짜 없는 할 일, 습관은 모든 습관 중 오늘 기록이 있는 것.
- 날씨는 웹·그뚠뎃이 쓰는 무료 Bright Sky(DWD) API를 키 없이 부른다. 도시는 계정 설정을 따르고 없으면 서울이다.

### 관심 종목 (3단계-C)

국내 시세는 사용자 본인의 공공데이터포털 인증키가 필요하다. 웹은 그 키를 기기 브라우저의 암호화 저장소(`geuttun-market`)에 두거나 계정 시세 연결(`marketAccount` + `accountMarket`, 서버에 암호화 보관)을 쓴다. 위젯은 **키를 받지 않고 시세를 조회하지 않는다.** 키 저장 경계와 `accountMarket` 호출 한도는 바뀌지 않는다.

- **스냅샷**: 앱(Capacitor WebView)의 국내 증시 화면(`MarketDashboard`)이 평소처럼 시세를 받으면 `useMobileMarketSnapshot`이 스냅샷을 만들어 `DashboardWidget.publishMarket`으로 넘긴다. 담는 값은 관심 목록(코드·이름·종류), 종목별 마지막 종가·등락률(%)·거래일·**그 시세를 실제로 받은 시각**, 이번 새로고침이 실패했는지 여부뿐이다. 받은 시각은 결과마다 처음 받은 때로 고정되어, 다른 종목을 골라 다시 넘겨도 이미 받아 둔 지수의 시각은 바뀌지 않는다. 웹(`nativeMarketPayload`)과 네이티브(`MarketLogic.sanitize`)가 같은 허용 목록으로 새 객체를 만들어, 입력에 인증키·계정 토큰·원본 응답·요청 주소가 섞여 있어도 저장되지 않는다. 오류 문구도 넘기지 않는다.
- **관심 목록**: 대시보드에서 고른 종목(또는 지수) 다음에 코스피·코스닥이다. 대시보드가 늘 이 셋을 불러오기 때문이다(`marketView`는 고른 종목 하나만 저장한다). 웹 저장 형식은 바꾸지 않았다.
- **병합**: 대시보드 게시와 목록 읽기는 모두 `WidgetStore.updateMarket`으로, 저장하는 순간의 최신 스냅샷 위에 잠금 안에서 합친다. 새 스냅샷에 없는 종목의 시세(예: 아직 받는 중인 종목)는 직전 값을 유지한다. 관심 목록의 정본은 서버가 확인한 `marketView` 하나다. 웹이 이 문서를 쓸 때마다 같은 트랜잭션에서 `revision`을 1 올리고(`dashboardPreferences.ts`의 `stamp`), 위젯은 더 높은 revision만 목록을 바꾸게 한다. 목록 읽기(푸시·15분 갱신)도, 대시보드 게시도 같은 규칙을 따른다. 대시보드는 서버가 확인한 목록의 revision을 `listRevision`으로 보낸다. 첫 표시의 기기 캐시나 오프라인 복원처럼 확인되지 않은 목록은 -1을 보낸다. 그래서 이전 선택을 보여 주는 첫 표시나 지수 갱신은 다른 기기에서 고른 더 새로운 목록을 바꾸지 못하고, 시세만 합쳐진다. Firestore가 기기 캐시로 답한 목록(`fromCache`)은 `오프라인` 표시에만 쓰고, 위젯이 비어 있을 때만 확인되지 않은 목록으로 채운다. revision이 같은데 목록이 다른 경우(revision을 올리지 않는 구버전 앱이 종목을 바꾼 경우)에는 읽기 시작 번호(`readTicket`, 읽기를 시작할 때 받는 번호)로 순서를 정한다. 더 늦게 시작한 서버 읽기만 목록을 바꾸고, 같은 목록을 읽은 늦은 읽기도 번호를 남겨 먼저 시작한 읽기가 나중에 끝나도 되돌리지 못한다. 같은 revision에서 다른 목록을 받으면(적용했든 밀려났든) 또는 대시보드가 같은 revision의 다른 목록을 보내면 이 세션에서 바로 서버를 한 번 더 읽는다. 서버가 답한 순서가 쓰기 순서와 뒤집혀 늦게 시작한 읽기가 이전 목록을 가져와도, 다시 읽기가 최신 목록으로 맞춘다. 저장된 목록과 같은 답이 오면 더 예약하지 않으므로 무한 반복되지 않는다(`WidgetWork.refresh(market)`, 같은 UID·세션 확인 후 저장). 다시 읽기도 실패하면 `오프라인`을 표시한다. 받은 시각은 얼마나 오래됐든 그대로 보존한다(미래 시각만 게시 시각으로 대체). 로그인할 때마다 세션 ID를 새로 만든다(같은 계정 재로그인 포함). 모든 비동기 결과(목록·시세 저장, 다른 범위의 읽기 결과, 실패·오프라인 표시)는 로그아웃 때 캐시를 비우는 잠금 안에서 UID와 세션 ID가 읽기를 시작할 때와 같을 때만 저장한다(`putIfActive`, `markFailure`, `updateMarket`). 요청 중 하나라도 유효한 시세를 주지 못하면(키 거절, 오프라인, 빈 응답) 받은 것만 바꾸고 `새 시세를 받지 못했어요`를 보여 준다.
- **지우기**: 로그아웃·계정 변경 때 `setAccount`가 다른 위젯 캐시와 함께 지운다. 위젯별 숨긴 종목도 지우고 테마·불투명도·최대 개수는 남긴다. 게스트(로그인 안 함)에서는 스냅샷을 만들지 않는다.
- **갱신**: 푸시 `market` 범위(서버가 `propigStore/marketView` 변경 때 보냄)와 15분 보조 갱신은 `marketView` 문서 하나만 읽어 목록을 맞춘다. 남은 종목은 시세와 받은 시각을 유지하고, 새 종목은 `시세 없음`으로 두었다가 앱을 열어 대시보드가 받으면 바뀐다. 읽는 동안 로그아웃하거나 계정이 바뀌면 그 읽기의 성공·실패 모두 캐시를 건드리지 않는다(`markFailure`도 다른 계정의 항목과 확인되지 않은 계정은 무시한다). 목록을 기기 캐시에서 읽었거나 네트워크 없이 실패하면 시세 위에 `오프라인`을 표시한다.
- **누르면**: 위젯 어디를 눌러도 앱의 국내 증시 화면(`/propig/market`, `MainActivity.OPEN_MARKET`)이 열린다. 대시보드에 국내 증시 항목을 설치하지 않았거나 숨겨도 그 화면이 시세를 받아 위젯에 다시 넘긴다. 앱이 꺼져 있을 때도 처음부터 그 화면을 연다. 위젯의 새로고침 버튼(4×4)도 같다.
- **화면**: 2×1은 대표 종목 1개(이름·가격·등락), 2×2는 3개(이름·등락), 4×2는 5개(이름·가격·등락)와 조회 시각, 4×4는 전체 목록(종목별 거래일)과 조회 시각이다. 상승은 빨강(`danger`)과 `▲`, 하락은 파랑(`info`)과 `▼`, 보합은 보조 글자색으로 색만으로 구분하지 않는다. 두 색은 `npm run verify:tokens`가 표면 위 AA를 검사하는 쌍이다.
- **상태**: 로그인 필요, 아직 시세 없음(앱을 열어 주세요), 받지 못함, 표시할 종목 없음, 오래된 시세(받은 지 12시간 초과, 경고색 굵게 `오래된 시세 · 12/4 오후 3:12 기준`), 새 시세 실패, 오프라인. 마지막 시세를 보여 주면서 오프라인·새 시세 실패·오래된 시세를 함께 표시한다(4×2는 첫 표시가 제목 자리에 온다). 평일 09:00~15:30(서울) 밖이면 `장 마감`을 붙인다. 평일 휴장일(설·추석·대체공휴일·선거일·연말 휴장일)에는 서울 날짜로 하루 종일 `장 마감` 대신 `휴장`을 붙이고(상태 줄이 없는 2×1은 등락률 자리에 `휴장`, 등락률은 낭독 설명에 남음), 낭독 설명은 `오늘은 증시 휴장일`이다(4×4는 상태 줄의 설명, Q13). `휴장`·`장 마감`은 시장 상태이지 디자인 규칙의 상태 넷이 아니라 보조 글자색(`textSecondary`, 오래된·실패 표시가 함께 있으면 그 색)으로 쓰고 말로 구분한다. 휴장일은 시세로 알 수 없어(일별 종가가 다음 영업일에 올라와 장중에도 마지막 거래일이 오늘이 아니다) KRX 휴장일 목록 `KrxCalendar.kt`를 쓴다. 해마다 다음 해 목록을 7월까지(월력요항, 잠정) 넣고 KRX 공지로 1월 전에 확정한다. PR 검사는 고정 날짜뿐이라 오늘 날짜로 실패하지 않고, 빠뜨림은 예약 워크플로 `krx-calendar-reminder.yml`(6월 말·12월, `scripts/check-krx-calendar.mjs --schedule`)이 알리며, `main` 수동 빌드(출시 후보)는 그 해 목록이 확정이어야 통과한다(`--release`). 목록이 없는 해는 평일 규칙으로 돌아간다. 관심 종목은 코스피·코스닥 지수와 국내 상장 종목만 고를 수 있어 KRX 일정만 쓴다. 시세 자체는 금융위원회 일별 종가라 장중에도 실시간이 아니다.
- **설정**: 표시할 종목(체크 해제한 종목만 숨김으로 저장해 나중에 생긴 종목은 보인다), 최대 표시 개수(크기에 맞게·1·3·5), 테마, 투명도.

## 은퇴한 위젯: 오늘 습관

오너 결정(2026-12): 습관 트래커가 있으므로 ‘오늘 습관’을 없앤다. 그뚠뎃·웹 PC 위젯은 PR #173에서 습관 기록(`habit-daily`) 하나로 정리했고, Android는 이 문서의 방식으로 정리한다. 습관 데이터(`habit` 범위)는 오늘 요약이 계속 읽는다.

- **새로 놓지 못하게**: provider XML(`res/xml/habit_widget.xml`)에 `android:widgetFeatures="hide_from_picker"`를 둔다. 이 값은 Android 9(API 28) 이상에서 런처가 따를 수도 있는 **표시 힌트**다([`WIDGET_FEATURE_HIDE_FROM_PICKER`](https://developer.android.com/reference/android/appwidget/AppWidgetProviderInfo#WIDGET_FEATURE_HIDE_FROM_PICKER)). 힌트를 따르는 런처(검사한 API 30 에뮬레이터의 provider 정보에 플래그가 실린 것까지 확인)에서는 위젯 선택기에서 빠지지만, Android 9 이상이어도 런처가 무시하면 목록에 남을 수 있다. 앱은 이를 강제할 수 없으므로 아래처럼 남아 보여도 안전하게 만든다. 설정 화면(`android:configure`)과 Android 12 미리보기 레이아웃도 뺐다.
- **Android 7.0~8.1 또는 힌트를 무시하는 런처**: 7.0~8.1은 이 플래그를 모른다. receiver를 끄면(`setComponentEnabledSetting`) provider가 사라져 이미 놓인 위젯이 지워지거나 ‘위젯을 불러올 수 없음’이 되고, `widgetCategory`를 바꾸면 런처가 home_screen provider 목록에서 못 찾아 같은 일이 생길 수 있다. 그래서 목록에 남는 경우에 대비해 이름을 ‘오늘 습관 (제공 종료)’로 바꾸고, 놓으면 설정 화면 없이 아래 안내를 바로 보여 준다. 해가 되는 동작은 없다. Android 12 이상에서 목록에 남으면 미리보기 레이아웃이 없으므로 `widget_preview_habit` 그림을 쓴다. 실제 런처에서의 모습은 점검표 Q10에서 실기로 판정한다.
- **이미 놓인 위젯**: 1.1부터 쓰던 receiver `com.propig.app.HabitWidget`과 provider XML 이름을 그대로 둔다. receiver는 데이터를 읽지 않는 `RetiredHabitGlanceWidget`을 그린다. 4×2 이상은 “이 위젯은 더 이상 제공되지 않아요 / ‘오늘 요약’ 위젯에서 습관을 볼 수 있어요 / 습관 트래커 열기 ›”, 2×2는 “제공 종료 / ‘오늘 요약’에서 습관을 볼 수 있어요 / 습관 트래커 ›”, 2×1은 “제공 종료 / 습관 트래커 ›”. 위젯 어디를 눌러도 앱의 습관 트래커(`/habit-tracker`, `MainActivity.OPEN_HABITS`)가 열린다. 테마·불투명도는 그 위젯의 기존 설정을 따른다. 사용자가 지우기 전까지 그대로 두고, 앱이 자동으로 지우지 않는다(Android에는 앱이 놓인 위젯을 지우는 API가 없다).
- **코드에서 뺀 것**: `WidgetKind.HABIT`, 습관 위젯 화면(`HabitContent`), 위젯별 습관 선택(`WidgetConfig.habits`, 설정 화면의 ‘표시할 습관’, 1.1 `HabitsActivity`의 ‘위젯 표시’·‘홈 화면 위젯 추가’). 그래서 갱신 작업(15분 주기·자정·푸시)은 은퇴한 위젯을 다시 그리지 않고, 은퇴한 위젯만 놓인 기기에서는 업데이트 뒤 주기 작업을 끈다(`HabitWidget.onUpdate`). 푸시 `habit`·`summary`와 15분 갱신은 습관 데이터를 계속 읽어 오늘 요약만 다시 그린다. 은퇴 정보는 `widget/RetiredWidgets.kt`에 모았다.
- **관제탑 보고**: 은퇴한 위젯은 기기 보고에 넣지 않는다. 업데이트 뒤 첫 동기화(앱 열기·로그인, 앱 업데이트 뒤 이 receiver의 `onUpdate`가 예약하는 `AccountWorker`)에서 예전 `widgets/android-<id>` 사본(`kind: habit`)을 지우고 `widgetCount`에서 뺀다. 관제탑(#173·#175 `retiredWidgets.ts`)은 Android 기기의 사본을 보고한 그대로 보여 주므로 웹은 바꿀 필요가 없다. 사본이 지워지기 전에 온 요청은 ‘이 기기에 없는 위젯입니다’로 거절된다. 업데이트하지 않은 이전 앱은 계속 `habit` 사본을 보고하고, 관제탑은 ‘오늘 습관’으로 이름을 보여 준다.

## 관제탑 요청 적용 (4단계-C)

그뚠웹 관제탑(`/propig/manage`)이 이 기기·위젯에 보낸 변경 요청을 앱이 적용하고 ‘적용됨’ 또는 사유가 있는 거절을 돌려준다. 계약은 `docs/geuttun-3device-widget-plan.md`의 ‘그뚠앱(Android, 4단계-C)’이 정본이다.

- **받는 것**: 위젯은 표시 항목(`items`)·테마 덮어쓰기(`themeOverride`)·불투명도, 기기는 테마·강조색. 위치·크기와 조합은 `unsupported`, 어휘 밖 항목·40% 미만 불투명도(`Android 위젯은 40~100%`)·테마가 허용하지 않는 강조색은 `invalid`, 버전이 다르면 `conflict`, 7일 지난 대기 요청은 `expired`.
- **표시 항목**: 오늘 요약 `todo`·`habit`(할 일·습관 블록과 4×4 남은 일), 시계·날씨 `date`·`weather`·`forecast`(날짜 줄, 날씨 줄, 4×4 시간별 예보). 시각은 항상 보인다. 2×2에서 날짜를 숨기면 12시간제의 오전·오후만 날짜 줄에 남는다. 다른 위젯은 고를 항목이 없다.
- **테마**: 위젯 덮어쓰기 → 기기 → 계정(`geuttunSettings/theme`) 순서. 아무 층도 테마를 정하지 않으면 지금처럼 낮 paper·밤 neon-glass다. 색은 `npm run build:tokens`가 만드는 `ui/GeuttunTokens.kt`(테마별 색과 대비 검사를 통과한 강조색만의 파생 값)에서 읽는다. 웹이 테마를 정하면 ‘휴대폰 배경색’이 그뚠 테마로 바뀌고, 설정 화면에서 다시 휴대폰 배경색을 고르면 그 위젯의 웹 덮어쓰기를 지운다.
- **흐름**: `ChangeApplier`(`widget/ChangeRequests.kt`)가 `RemoteSync` 잠금 안에서 로컬 편집을 먼저 올리고, 열린 요청을 `requestedAt` 순으로 `applying` → 로컬 적용(요청 ID와 한 commit) → 다시 그리기 → 사본·`applied` 한 트랜잭션으로 처리한다. 재시작·단절 뒤에는 저장한 결과부터 보낸다. 깨우는 곳은 푸시 `settings`, 15분 주기, 앱·위젯 시작, 로그인·재연결(`WidgetWork.settings`).
- **사본**: `schemaVersion: 2`, `items`는 보이는 구역, `themeOverride`, capabilities에 `widget-theme`. 이전의 `size-*`·`theme-*` 보고 토큰은 뺐다(크기는 `width`/`height`).
- **계정**: 로컬 저장은 같은 UID·세션일 때만. 저장한 결과는 계정·기기에 묶여 로그아웃 뒤에도 남고, 그 계정이 다시 로그인하면 사본 업로드 전에 정리한다. 로컬 편집이 올라가지 않으면 요청은 대기로 남고, 올라간 뒤 이전 버전 요청은 `conflict`다. 충돌로 되돌릴 때는 그 요청이 바꾼 필드만 되돌려 그 뒤의 사용자 편집을 지킨다. 웹 덮어쓰기는 적용한 계정(`overrideUid`)에만 보이므로 같은 계정 재로그인 뒤에도 남고, 다른 계정에는 보이지 않는다.

## 크기와 화면

`SizeMode.Responsive`로 네 가지 배치를 만든다. 런처가 알려 준 크기에 맞는 가장 큰 배치를 고른다.

| 칸 | 기준 크기 | 화면 |
| --- | --- | --- |
| 2×1 | 110×48dp | 숫자 한 줄(남은 할 일, 요약 수, 메모 제목, 시계+기온) |
| 2×2 | 110×110dp | 머리 + 목록 3개 |
| 4×2 | 250×110dp | 머리(추가·새로고침 버튼) + 목록 5개 |
| 4×4 | 250×250dp | 전체 목록(최대 30), 요약은 남은 일, 시계는 시간별 예보 |

상태 화면은 다섯 가지다(관심 종목은 위 상태를 따로 쓴다). 로그인 필요(누르면 앱), 불러오는 중, 빈 값, 오류(누르면 다시 시도), 오프라인(마지막 데이터 + `오프라인 · 오후 3:12 기준`). 저장이 끝내 실패하면 10분 동안 `저장하지 못했어요`를 보여 준다.

디자인은 1단계 토큰(`res/values/geuttun_*.xml`)을 쓴다. 그뚠 테마는 낮에 paper, 밤에 neon-glass이고, 글자·강조색 쌍은 `npm run verify:tokens`의 AA 검사 대상 쌍만 쓴다. 휴대폰 배경색 테마는 Android 12 이상의 동적 색(system_neutral/accent)이며 그보다 낮으면 그뚠 테마로 그린다. 누르는 곳은 모두 48dp 이상이고 내용 설명을 단다. 시계는 RemoteViews `TextClock`이라 앱을 깨우지 않고 간다. 숫자(`h:mm`/`HH:mm`)는 줄바꿈 없는 한 줄로 두고 오전·오후는 따로 그린다. 2×1은 숫자와 기온만, 2×2는 오전·오후를 날짜 줄 앞에 두고 날짜 줄은 12·24시간제 모두 짧은 요일(`a M/d E`, `M/d E`)이다. 24시간제 2×2가 `M월 d일 EEEE`를 그대로 써서 영문 요일(`Wednesday`)이 줄어들던 문제를 고쳤다. 크기를 바꿔도 이전 형식이 남지 않게 모든 크기에서 형식을 다시 지정한다. 하나의 `a h:mm`에 `maxLines`만 주면 좁은 위젯에서 공백에서 줄이 바뀌어 `AM`만 보였다.

위젯 선택기 미리보기는 Android 12 이상에서 `widget_preview_*` 레이아웃, 그 아래에서 `widget_preview_*` 그림을 쓴다. 설명은 `widget_*_description`이다. 은퇴한 오늘 습관은 레이아웃 미리보기를 없애고 그림 하나만 남겼다. 선택기에 남는 경우(7.0~8.1, 힌트를 무시하는 런처)에만 보인다.

## 설정

위젯을 추가하면 `WidgetConfigActivity`가 열린다(Android 12 이상은 건너뛸 수 있고 길게 눌러 다시 설정할 수 있다). 위젯마다 따로 저장한다.

- 테마: 그뚠 테마 / 휴대폰 배경색
- 배경 불투명도: 40~100%
- 메모 위젯: 표시할 메모(고정 메모가 위에 온다)
- 관심 종목 위젯: 표시할 종목, 최대 표시 개수

메모·종목 선택은 계정이 바뀌면 지우고 테마·불투명도는 남긴다. 설정이 없는 위젯(1.1에서 놓은 위젯 포함)은 기본값을 쓴다.

## 기록과 갱신

- **체크·추가**: 누르면 기기 대기열(`geuttun-widget-queue`)에 넣고 바로 다시 그린다. WorkManager가 네트워크가 있을 때 순서대로 보낸다. 오프라인이면 남겨 두고 재시도한다. 같은 항목을 여러 번 누르면 마지막 상태만 보낸다. 다른 계정의 대기 항목은 보내지 않고 버린다. 지워진 항목처럼 다시 해도 안 되는 쓰기는 버리고 알린다.
- **중복 방지와 시간 초과**: 메모 한 줄은 대기열 항목 ID로 `users/{uid}/geuttunWidgetReceipts/{actionId}`(종류와 시각만)를 같은 트랜잭션에 쓴다. 응답을 잃은 뒤 재시도해도 두 번 붙지 않고, 일부러 같은 문장을 다시 입력하거나 앞 줄의 끝과 같은 문장을 입력해도 저장된다. 할 일 추가는 미리 만든 문서 ID로 같은 효과를 낸다. 읽기·쓰기의 자체 제한 시간(20초)은 취소가 아니라 네트워크 오류로 처리해 대기열을 남기고 다시 시도한다.
- **`+`**: 앱 전체가 아니라 다이얼로그 테마의 `QuickInputActivity`(한 줄, 200자)만 연다.
- **푸시**: `GeuttunMessagingService`가 data 메시지 `{ kind: 'geuttun-widget-refresh', scopes, at }`를 받아 해당 범위만 다시 읽는다(`habit,summary` → 습관 데이터·요약, `todo,summary` → 할 일·요약, `memo`, `weather`, `market` → 관심 목록만). 알림은 띄우지 않는다. 다시 읽은 값이 같으면 다시 그리지 않아, 자기 체크가 푸시로 되돌아와도 깜박이지 않는다.
- **보조 갱신**: 위젯이 하나라도 있으면 15분 주기 WorkManager 갱신을 둔다. 자정에 한 번 다시 그려 `오늘`을 새로 계산하고, 시간·시간대 변경과 앱 업데이트 때도 다시 읽는다. 마지막 위젯을 지우면 주기 작업을 끈다.
- 서버 푸시는 고정 메모가 바뀔 때만 `memo`를 보낸다. 고정하지 않은 메모를 고른 메모 위젯은 15분 갱신과 새로고침으로 따라간다.

## 인증과 계정

인증 방식은 바꾸지 않았다. 앱은 이미 `@capacitor-firebase/authentication`(`skipNativeAuth: false`)으로 네이티브 Firebase 세션을 갖고, 이메일 로그인도 네이티브 세션에 맞춘다(`AuthContext.syncAndroidPasswordSession`). 위젯은 1.1의 규칙 그대로 네이티브 세션의 uid가 대시보드가 확인한 계정(`dashboard-today`의 `uid`)과 같을 때만 읽고 쓴다.

- 계정이 바뀌면(`DashboardWidget.setAccount`) 캐시, 대기열, 위젯별 메모·종목 선택을 지운다.
- 로그아웃 때 웹이 네이티브 로그아웃 전에 `DashboardWidget.signOut`을 부른다. 아직 세션이 있을 때 `pushTargets/{deviceId}`를 지우고 FCM 토큰을 폐기한 뒤 위젯을 비운다.

## 기기 등록 (#143)과 푸시 대상

- `deviceId`는 계정별로 네이티브(`geuttun-device`)에 둔다. 처음 한 번은 대시보드가 WebView에 두었던 값을 넘겨받아 같은 기기 항목을 잇는다.
- 네이티브가 `users/{uid}/devices/{deviceId}`에 `appVersion`(설치된 APK의 `versionName`, 예 `1.2.0`), `osVersion`, 모델 이름, `capabilities: [dashboard, home-widgets, push]`, `widgetCount`를 쓰고, `widgets/android-<appWidgetId>`에 위젯 사본을 쓴다. 위젯 사본은 `kind`, `width`/`height`(dp), `opacity`, `items: [size-4x2, theme-geuttun]`만 담고 위치는 `0,0`, `layer: desktop`이다. 습관 ID·메모 ID·메모 본문·토큰·경로·URL은 넣지 않는다. 바뀐 위젯만 `version`을 올리고, 없어진 위젯 문서는 지운다. 은퇴한 위젯(오늘 습관)은 놓여 있어도 보고하지 않는다(‘은퇴한 위젯’).
- 웹 대시보드는 네이티브가 답하면 그 ID와 앱 버전으로 `lastSeenAt`만 갱신하고 `widgetCount`는 쓰지 않는다. 1.1 APK에서는 예전처럼 `web`과 `widgetCount: 0`을 쓴다.
- FCM 토큰은 `users/{uid}/pushTargets/{deviceId}`에 `{ platform: 'android', token, appVersion, updatedAt: serverTimestamp() }` 네 필드만 쓴다(규칙은 PR #145). 토큰이 바뀌거나 7일이 지나면 다시 쓴다.

## 기존 위젯 이전

1.1의 `오늘 요약`(`com.propig.app.TodayWidget`)과 `오늘 습관`(`com.propig.app.HabitWidget`)은 같은 클래스 이름과 같은 provider XML 이름을 유지한다. 업데이트 뒤 Android가 같은 위젯을 Glance로 다시 그리므로 홈 화면에서 사라지지 않는다. 오늘 습관은 은퇴해 데이터 대신 안내를 그린다(‘은퇴한 위젯’). 1.1이 `dashboard-today`에 남긴 오늘 완료 수는 같은 계정·같은 날이면 첫 네이티브 읽기 전까지 그대로 보여 준다(오프라인에서 업데이트해도 값이 사라지지 않는다). 앱 ID와 서명 체계는 그대로이고 `versionName`만 `1.2.0`으로 올렸다(`versionCode`는 기존처럼 `HABIT_ANDROID_VERSION_CODE`).

`android/habit-store`는 앱의 소스 세트로만 쓴다. 독립 Gradle 프로젝트(`ProPigHabits`)는 CI에서 만들지 않았고 위젯 코드가 `android/app`의 Kotlin으로 옮겨져 더 이상 따로 빌드되지 않는다.

## 코드

- Kotlin/Glance: `android/app/src/main/java/com/propig/app/widget/` (`ui/`에 위젯 화면), `LegacyWidgets.kt`
- 리소스: `res/xml/*_widget.xml`, `res/layout/widget_*`, `res/drawable/ic_widget_*`, `res/values/geuttun_widgets.xml`
- 웹 브리지: `src/app/propig/_lib/mobileDashboardWidget.ts`(`device`, `signOut`, `publishMarket`), `src/lib/geuttunAndroidDevice.ts`
- 관심 종목: `widget/MarketWidgetData.kt`(허용 목록·병합·장 시간), `widget/ui/MarketWidget.kt`, 웹 `src/app/propig/_lib/mobileMarketSnapshot.ts`·`mobileMarketWidget.ts`
- 빌드: Kotlin 2.4.10(Firebase BOM 35의 Kotlin 메타데이터를 읽으려면 2.3 이상 필요), Glance 1.1.1, WorkManager 2.10.0

## 검증

```bash
cd android
./gradlew :app:assembleDebug :app:bundleRelease :app:assembleDebugAndroidTest :app:testDebugUnitTest
# Android 에뮬레이터: 위젯 바인딩·탭·대시보드 열기, 은퇴한 오늘 습관 안내, 푸시 범위 갱신, 위젯 5종 × 4크기 × 라이트/다크 스크린샷, 관심 종목 상태
bash scripts/check-android-dashboard-widget.sh android/app/build/outputs/apk/debug/app-debug.apk android/app/build/outputs/apk/androidTest/debug/app-debug-androidTest.apk
# Firestore 에뮬레이터(격리, demo-propig-android-widgets): 네이티브가 쓰는 pushTargets·devices·widgets 값과 규칙
FIRESTORE_EMULATOR_HOST=127.0.0.1:8194 node scripts/verify-geuttun-android-widgets-emulator.mjs
# 관심 종목 스냅샷(모의 시세): 순서, 목록 변경, 실패, 키·토큰 없는 전달 값
node scripts/verify-mobile-market-snapshot.mjs
# 4단계-C 왕복(Android 에뮬레이터 + Auth 9198·Firestore 8198 에뮬레이터, demo-propig-android-apply). CI Android 작업이 실행한다
firebase emulators:exec --only auth,firestore --project demo-propig-android-apply --config <설정> \n  "bash scripts/check-android-settings-apply.sh <app-debug.apk> <app-debug-androidTest.apk>"
```

- 4단계-C 단위 검사(`ChangeApplierTest`, 규칙과 같은 전이를 따르는 가짜 백엔드): 사본과 한 commit 적용, `requestedAt` 순서, 기기 테마와 `settingsVersion`, 사유별 거절 전부, 올리지 않은 로컬 편집 뒤 `conflict`, 웹 교체·기기 시작 경합, 응답 유실 뒤 두 번 적용하지 않음, 단절 뒤 재시작(7일이 지나도), 대상이 바뀐 저장 결과의 되돌림, 저장 결과 없는 `applying`, 같은 UID 재로그인, 다른 계정 차단, 테마 순서·상속, 팔레트(테마·강조색·투명도), 구역별 다시 그리기, v2 사본, `settings` 푸시, 계정 변경 정리.
- 왕복(`GeuttunSettingsApplyTest` + `scripts/verify-geuttun-android-apply-emulator.mjs`): 기기 단계마다 별도 프로세스(=앱 재시작). 실제 AppWidgetHost에서 적용한 테마·투명도의 배경색과 날씨 구역 표시를 확인하고 `settings-applied-clock-*.png`를 남긴다. 위젯 데이터 읽기와 FCM 등록은 끄고 `demo-` 프로젝트 에뮬레이터만 쓴다. 디버그 빌드에만 `10.0.2.2` 평문 연결을 허용한다(`src/debug`).

- 시계 검사(`clockShowsTheTimeInEveryHourFormat`): 기기를 12시간제와 24시간제로 바꿔 네 크기마다 시·분 숫자가 잘리지 않고 그려지는지, 오전·오후가 12시간제(2×2 이상)에서만 온전히 보이는지, 2×2 날짜 줄이 짧은 요일로 잘리지 않고 그려지는지 확인하고 `12h-clock-*`, `24h-clock-*` 캡처를 남긴다.
- 관심 종목 검사(`marketShowsSnapshotStatesAndPush`): 모의 시세 스냅샷을 넣고, `market` 푸시가 목록만 다시 읽어 새 종목은 `시세 없음`, 남은 종목은 시세를 유지하는지 확인한다. 시계를 토요일로 고정해 `장 마감`을 확인하고, 시세 없음·받지 못함·오래된 시세·새 시세 실패·오프라인·로그아웃 4×2 화면과 푸시 뒤 4×4를 라이트/다크로 캡처하고, 위젯을 누르면 `OPEN_MARKET`으로 앱이 열리는지 확인한다(`*-market-*`). 휴장 검사(`marketShowsHolidayAtEverySize`): 시계를 추석(2026-09-25 금 11:00)으로 고정해 4크기 모두 `장 마감` 없이 `휴장`이 한 줄에 잘리지 않고 그려지는지(2×1은 낭독 설명), 모든 크기의 설명에 `오늘은 증시 휴장일`이 있는지(2×1은 등락률 자리의 `휴장`, 4×4는 상태 줄 설명) 확인하고 라이트/다크로 캡처한다(`*-market-holiday-*`). 산출물 `geuttun-android-widget-checks`에 모두 90장(위젯 5종 × 4크기 × 라이트/다크 40, 은퇴한 오늘 습관 안내 4크기 × 라이트/다크 8 `*-habit-retired-*`, 12·24시간제 시계 8, 관심 종목 상태 14, 관심 종목 휴장 4크기 × 라이트/다크 8, 공통 상태 12 `*-status-*`).
- `pushRefreshesOnlyTheNamedScopes`는 먼저 갱신 작업이 새 할 일을 캐시에 저장했는지(상태)를 기다리고, 시간이 넘으면 WorkManager 상태와 캐시 내용을 남긴다. 그다음 화면을 기다린다. API 30 호스트의 목록(RemoteViews 컬렉션)이 머리보다 늦으면 로그를 남기고 한 번 다시 그린다.
- 에뮬레이터 호스트 검사(`GeuttunWidgetHostTest`): 1.1 provider 이름 유지, 할 일을 누르면 위젯에 바로 반영되고 대기열을 거쳐 저장, 오늘 요약을 누르면 대시보드, `geuttun-widget-refresh` 데이터 메시지(`todo,summary`)가 할 일 위젯만 다시 그리고 메모 위젯은 그대로인지, 스크린샷. `retiredHabitWidgetShowsTheNoticeAndOpensTheTracker`는 은퇴한 `com.propig.app.HabitWidget`이 여전히 등록되어 있고 `hide_from_picker`·설정 화면 없음인지 확인한 뒤, 업데이트 전에 놓인 위젯처럼 바인딩해 안내가 보이고 누르면 `OPEN_HABITS`로 앱이 열리는지 본다.
- Glance 세션이 살아 있는 동안에도 다시 그리도록 `WidgetUpdater.revisions`를 Compose 상태로 읽고 `key(revision)`로 감싼다. 데이터가 Compose 밖(기기 캐시)에 있어서, 이것이 없으면 세션이 끝날 때까지 체크·푸시가 화면에 늦게 나타난다.
- 단위 검사는 고정된 시각(2026-12-02 00:00 UTC = 09:00 KST)을 쓰며 UTC와 KST에서 같은 결과를 낸다(`JAVA_TOOL_OPTIONS=-Duser.timezone=UTC ./gradlew :app:testDebugUnitTest --rerun`).
- 단위 검사(Robolectric): `GlanceLayoutTest`(크기별 화면, 상태 5종, 동적 색, 관심 종목 4크기·상태, 시계 날짜 형식 12·24시간제), `MarketWidgetTest`(허용 목록·키 없음, 다른 계정 거부, PR #151 리뷰 회귀: 느린 목록 읽기가 새 시세·새 목록을 덮지 않음, 이전 계정의 늦은 실패, 시세별 받은 시각, 누르면 시세 화면, 오프라인·일부 실패 표시, 병합·실패 유지, `market` 푸시는 목록만, 계정 변경 정리, 설정, 오래된 시세·장 시간, ▲▼), `WidgetSyncTest`(오프라인 대기열, 재시도, 영구 실패, 계정 변경, 푸시 범위, 같은 값 재그리기 생략), `WidgetConfigActivityTest`(설정 저장·취소), `WidgetLogicTest`(웹과 같은 반복·요약 규칙, 허용 필드), `RetiredHabitWidgetTest`(은퇴한 오늘 습관: receiver·provider XML 유지와 `hide_from_picker`·설정 화면 없음, 놓인 위젯의 4크기 안내와 누르면 습관 트래커, `WidgetKind`·기기 보고·주기 작업에서 빠짐, `habit` 범위는 오늘 요약만 다시 그림).
- CI `Habit store packages`의 Android 작업이 위 명령을 실행하고, 스크린샷과 단위 검사 보고서를 `geuttun-android-widget-checks` 산출물로 올린다.
- 에뮬레이터 검사는 고정 데이터만 쓰고 Firebase나 네트워크에 쓰지 않는다.
