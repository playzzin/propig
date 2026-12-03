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

## 2. 그래픽 자료와 스크린샷

### Play 규격 (2026-12-03 확인)

출처: Play Console 도움말 [Add preview assets to showcase your app](https://support.google.com/googleplay/android-developer/answer/9866151), 아이콘은 [Google Play icon design specifications](https://developer.android.com/google-play/resources/icon-design-specifications).

| 자료 | 규격 | 우리 파일 |
| --- | --- | --- |
| 휴대폰 스크린샷 | 2~8장, JPEG 또는 24비트 PNG(알파 없음), 각 변 320~3840px, 긴 변 ≤ 짧은 변 × 2.3(이전 안내는 2배), 장당 8MB 이하 | 7장, 1080×1920 JPEG(알파 없음, sRGB) |
| 추천 노출 조건 | 앱은 1080px 이상 스크린샷 4장 이상, 세로는 9:16(최소 1080×1920) | 7장 모두 9:16 1080×1920 |
| 그래픽 이미지 | 1024×500, JPEG 또는 24비트 PNG(알파 없음). 용량 상한은 도움말에 없음 | 1024×500 JPEG |
| 앱 아이콘 | 512×512, 32비트 PNG(알파 포함), sRGB, 1024KB 이하, 정사각형 그대로(모서리 30% 둥글림과 그림자는 Play가 넣는다) | 512×512 RGBA PNG |

- 스크린샷은 앱을 실제로 쓰는 화면이어야 하고, 상태 표시줄에 통신사·알림이 보이지 않게 하고 배터리·Wi-Fi·신호는 가득 찬 상태로 둔다(도움말 ‘Content guidelines’). 그래서 SystemUI 데모 모드로 찍는다.
- 1170×2532(390×844 화면의 3배)나 1080×2340(9:19.5)은 2배 제한을 넘거나 추천 노출 비율(9:16)이 아니어서 쓰지 않는다.
- 규격 검사: `node scripts/check-geuttun-play-graphics.mjs docs/store/play`(크기, 비율, 알파, 형식, 색 공간, 용량). 저장소 용량을 위해 스크린샷·그래픽 이미지는 1MB 이하로 더 묶는다. CI `Geuttun Play graphics` › `check`가 같은 검사를 돈다.

### 파일 (`docs/store/play/`)

Play Console에는 아래 파일만 올린다. `contact-sheet.jpg`는 오너 검수용 미리보기(전체를 한 장에 모은 그림)이고 올리지 않는다.

| 슬롯 | 파일 | 장면 | 문구(제목 / 설명) |
| --- | --- | --- | --- |
| 1 | `phone-01-home-light.jpg` | 밝은 홈 화면: 오늘 할 일 4×2, 오늘 요약 2×2, 시계·날씨 2×1, 관심 종목 2×1, 고정 메모 4×2 | 홈 화면에서 바로 체크 / 할 일·습관·메모를 앱을 열지 않고 위젯에서 |
| 2 | `phone-02-home-dark.jpg` | 같은 배치의 어두운 홈 화면, 21:41 | 밤에는 어둡게 / 그뚠 테마는 낮에는 밝게, 밤에는 어둡게 |
| 3 | `phone-03-summary.jpg` | 오늘 요약 4×2와 4×4(남은 할 일·습관) | 오늘을 한눈에 / 할 일·습관 완료 수와 남은 일을 바로 체크 |
| 4 | `phone-04-memo-input.jpg` | 고정 메모 4×2의 + 로 연 한 줄 추가 창(오늘 할 일 4×2 위) | 메모에 한 줄 덧붙이기 / + 버튼으로 고정 메모에 바로 추가 |
| 5 | `phone-05-clock.jpg` | 시계·날씨 4×4(시간별 예보), 2×2, 2×1 | 시계와 날씨 / 내가 고른 도시의 날씨, 큰 크기에서는 시간별 예보 |
| 6 | `phone-06-market.jpg` | 관심 종목 4×4, 2×2, 2×1. 종목 `예시전자`(코드 `EX0001`)와 시세는 만든 값 | 관심 종목 / 앱에서 마지막으로 받은 시세 · 종목과 값은 예시 |
| 7 | `phone-07-widget-settings.jpg` | 위젯을 놓을 때 열리는 고정 메모 위젯 설정(표시할 메모, 테마, 배경 불투명도) | 위젯마다 테마와 불투명도 / 그뚠 테마 또는 휴대폰 배경색, 불투명도 40~100% |
| — | `feature-graphic.jpg` | 앱 아이콘, ‘그뚠앱’, ‘할 일·습관·메모를 홈 화면 위젯으로’와 슬롯 1의 위젯 캡처 | |
| — | `icon-512.png` | 앱 아이콘 원본 `assets/icon.png`를 512로 줄인 것 | |

- 밝은 화면을 기본으로 하고 어두운 화면은 슬롯 2 한 장만 넣는다. 그뚠 테마가 ‘낮 밝게, 밤 어둡게’라는 기능을 보여 주는 데 한 장이면 충분하고, 나머지는 같은 위젯의 밝은 화면이라 두 테마를 섞으면 목록이 어수선해진다. 어두운 장면의 시각도 밤(21:41)으로 맞췄다.
- 처음 계획의 슬롯 7(그뚠웹 관제탑 390px 화면)은 위젯 설정 화면으로 바꿨다. Play 스크린샷은 앱이 직접 그린 화면이어야 하는데 관제탑은 웹 화면이고, 같은 장면을 다시 찍으려면 CI에 개발 서버와 Firebase 에뮬레이터를 더 띄워야 한다. 관제탑을 넣기로 하면 8번째 슬롯으로 별도 작업에서 추가한다.
- 문구는 1절 기능 목록과 같은 말만 쓴다. 색은 그뚠 토큰(밝은 장면 paper `#F4F5F1`·`#1B2520`·`#47554E`, 어두운 장면 neon-glass `#0C181B`·`#F2F7F4`·`#ACC4BC`), 글꼴은 그뚠웹과 같은 Pretendard다. 강조색(민트)은 쓰지 않는다(`docs/geuttun-design-rules.md` 2절).
- 오늘 습관 위젯(은퇴)과 버킷리스트는 어느 화면에도 없다. 습관은 오늘 요약에서만 보인다. 생성 스크립트가 문구에 ‘오늘 습관’·‘버킷’이 들어가면 멈춘다.

### 만드는 방법

화면은 앱이 실제로 그린 것이다. 에뮬레이터 안에서 실제 `AppWidgetHost`에 다섯 위젯을 붙여 런처처럼 4열 격자(칸 92×96dp)에 놓고, 상태 표시줄·내비게이션 바까지 화면 전체를 `UiAutomation`으로 찍는다. 위젯 단독 캡처를 그림판처럼 붙이지 않으므로 글자 크기, 밀도(420dpi), 시스템 글꼴, 상태 표시줄이 실제 휴대폰과 같다. 런처 앱 아이콘과 독은 넣지 않았다(배경은 단색 그라데이션).

1. `Geuttun Play graphics` 워크플로(PR 또는 수동 실행 `workflow_dispatch`)의 `capture` 작업이 디버그 APK와 계측 테스트 APK를 만들고, API 33(Android 13) 에뮬레이터(Pixel 프로필 1080×1920, `-change-locale ko-KR -timezone Asia/Seoul`)에서 `scripts/capture-geuttun-play-shots.sh`를 돈다.
   - 장면마다 기기 시계를 2026-12-05(토) 09:41(어두운 장면은 21:41) KST로 맞추고(`adb root` + `date`), 같은 시각을 계측 테스트 `GeuttunPlayShotsTest`(`scripts/mobile-widget-checks/android/…`)에 넘긴다. 시계 위젯이 그 시각을 그리지 않으면 실패한다.
   - SystemUI 데모 모드(시계 고정, 배터리 100%, 신호 가득, 알림 숨김), 애니메이션 끔, 키보드 끔. 데이터는 테스트 안의 예시 데이터뿐이다.
   - **운영에 닿지 않게 두 겹으로 막는다.** (1) 캡처 빌드는 `scripts/use-demo-android-config.mjs`로 운영 값을 빼고 만든다. `firebase`는 `google-services.json`을 demo 프로젝트(`demo-propig-play`) 값으로, `capacitor`는 `cap sync`가 만든 `assets/capacitor.config.json`에서 WebView `server.url`을 빼고(앱에 든 로컬 화면) 인증 `authDomain`을 `localhost`로 바꾼다(CI 작업 복사본에서만, 저장소 파일은 그대로). 빌드 뒤 `verify`가 앱·테스트 APK를 풀어 모든 항목(자산, 리소스, dex)에 운영 값(프로젝트 번호·ID·버킷·앱 ID·API 키·OAuth 클라이언트·호스팅 주소)이 UTF-8·UTF-16 어느 쪽으로도 없는지, 패키지의 Capacitor 설정이 로컬인지 확인한다. `scripts/test-use-demo-android-config.sh`가 가짜 APK로 이 검사를 검사한다. (2) 앱을 설치하기 **전에** 에뮬레이터의 Wi-Fi·모바일 데이터를 끈 뒤(비행기 모드는 데모 상태 표시줄의 신호 아이콘을 없애서 쓰지 않는다), 활성 네트워크가 없고(`dumpsys connectivity`의 `Active default network: none`) 바깥 주소(8.8.8.8:53, 1.1.1.1:443)에 TCP 연결이 안 되는지 확인한다. 확인 명령(`dumpsys`, TCP 검사)은 먼저 명령 전체가 성공했는지 보고, 실패하면 무엇을 출력했든 ‘알 수 없음’으로 보며 오프라인으로 치지 않는다. 확인되지 않으면 캡처를 멈추고 실패로 끝낸다. 장면 전후에도 다시 확인한다. 이 확인이 믿을 만한지도 먼저 본다: 차단 전에 바깥 주소로 TCP 연결이 실제로 열려야 하고(명령 오류는 연결로 치지 않는다), 그렇지 않으면 스크립트가 멈춘다.
   - 이 보장은 `scripts/test-capture-geuttun-play-network.sh`가 가짜 adb로 검사한다(CI `check` 작업): 차단이 되면 오프라인 확인 뒤에 설치, 차단이 안 되면 설치 전에 멈춤, 확인이 네트워크를 못 보면 설치 전에 멈춤, 확인 명령이 처음부터 오류면 온라인으로 치지 않고 멈춤, 차단 뒤 확인 명령이 오류면 오프라인으로 치지 않고 멈춤, `dumpsys`가 `none`을 출력하고도 실패 코드로 끝나면 출력과 상관없이 ‘알 수 없음’으로 보고 멈춤.
   - 스크롤 막대는 시간이 지나면 사라져 실행마다 달라지므로 숨긴다. 한 줄 추가 창은 글자 커서를 숨긴다.
2. 같은 작업이 `scripts/geuttun-play-graphics.mjs`로 문구를 얹고(1080×1920, 화면은 850px 너비로 줄여 휴대폰 틀 안에 둔다), 그래픽 이미지·아이콘·미리보기를 만든 뒤 규격 검사를 돈다. 결과는 산출물 `geuttun-play-graphics`(`play/` 완성본, `play-raw/` 원본 캡처와 위젯 단독 투명 PNG)에 있다.
3. 저장소 이미지를 바꿀 때는 산출물의 `play/` 파일을 `docs/store/play/`에 그대로 복사해 커밋한다. 지금 저장소의 이미지는 실행 [47161511189](https://github.com/playzzin/propig/actions/runs/47161511189)(커밋 `8e31d46`)의 산출물이다. 원본 캡처가 있으면 로컬에서 `node scripts/geuttun-play-graphics.mjs <play-raw 폴더> docs/store/play`로 문구만 다시 얹을 수 있다(Chrome 필요).

같은 커밋에서 다시 돌리면 시각·날짜·데이터·로캘이 같아 같은 화면이 나온다. 에뮬레이터 이미지나 글꼴(Pretendard 1.3.9, jsDelivr) 버전이 바뀌면 픽셀은 조금 달라질 수 있다.

### 위젯 단독 CI 캡처 (검수용)

`Habit store packages` 워크플로의 산출물 **`geuttun-android-widget-checks`**(`outputs/widget-shots/`)에 위젯 단독 캡처가 있다(`scripts/check-android-dashboard-widget.sh`, `GeuttunWidgetHostTest`). 예시 데이터만 쓴다. 회색 배경 위의 위젯 한 개라 Play 비율 조건에 맞지 않아 Play에는 쓰지 않고, 위젯 배치·상태 검수에 쓴다.

| 파일 이름 | 내용 | 수 |
| --- | --- | --- |
| `{light,dark}-{kind}-{size}.png` | `kind` = `todo` `memo` `summary` `clock` `market`, `size` = `2x1` `2x2` `4x2` `4x4` | 5 × 4 × 2 = 40 |
| `{light,dark}-habit-retired-{size}.png` | 은퇴한 오늘 습관의 안내 화면(이미 놓인 위젯). 검수용, Play에 쓰지 않는다 | 4 × 2 = 8 |
| `{12,24}h-clock-{size}.png` | 시계 12·24시간제 | 8 |
| `{light,dark}-market-{state}-4x2.png`, `{light,dark}-market-push-4x4.png` | 관심 종목 상태(`no-quotes` `failed` `stale-closed` `refresh-failed` `offline` `signed-out`)와 푸시 뒤 4×4 | 14 |

오늘 습관 위젯은 은퇴했다(습관은 오늘 요약에서 본다, `docs/geuttun-android-widgets.md` ‘은퇴한 위젯’). 등록 정보와 스크린샷에는 넣지 않는다. 다만 `hide_from_picker`는 Android 9(API 28) 이상에서 런처가 따를 수도 있는 표시 힌트라, Android 7.0~8.1이나 힌트를 무시하는 런처에서는 선택기에 ‘오늘 습관 (제공 종료)’로 남을 수 있다(놓으면 안내만 나온다). 그래서 등록 정보에 ‘위젯 선택기에 5종만 보인다’고 쓰지 않는다.

**남은 검수 메모**

- 실행 `46842004019`(develop `170375f`)의 위젯 단독 캡처 `{dark,light}-summary-2x2.png`(110×110dp)에서 두 번째 줄(습관)이 아래에서 잘린다. Play 장면의 2×2(176×184dp)에서는 잘리지 않지만, 작은 2×2 런처에서의 배치 확인은 `android/**` 작업으로 남긴다.
- 위젯 단독 캡처는 에뮬레이터 로캘이 `en-US`라 `12월 2일 Wednesday`처럼 영어 요일을 그린다. Play 캡처는 `ko-KR`로 찍으므로 해당 없다.
- Android 13으로 찍는다. 사용자 대부분이 Android 12 이상이고, 위젯 설정의 ‘휴대폰 배경색’은 Android 12 이상에서만 켜진다(API 30으로 찍으면 꺼진 선택지로 보여 문구와 어긋났다). Android 12 이상의 위젯 둥근 모서리도 그대로 보인다.
- 오늘 할 일 4×2(184dp)는 머리글 아래에 줄이 세 개 다 들어가지 않아 세 번째 줄의 아래가 가장자리에 걸린다. 스크롤 목록이라 실제 런처에서도 같다. 위젯 배치는 그대로 두고, 세 번째 할 일(장보기)의 시간을 빼서 반쯤 잘린 시간 글자가 보이지 않게 했다.
- 슬롯 3(오늘 요약)은 할 일 6개 중 4개를 끝낸 시점(4 / 6)으로 찍는다. 다른 장면처럼 1 / 6이면 4×4의 ‘남은 일’ 목록이 길어 맨 아래 줄(스트레칭)의 체크 상자가 잘려 보인다. 남은 일이 4줄(할 일 2, 습관 2)이면 4×4 안에 다 들어간다.
- 슬롯 6(관심 종목)은 토요일 09:41이라 `장 마감`으로 보인다. 휴장 표시 작업(#188, 평일 휴장일에 `휴장`)이 주말 표시까지 바꾸면 슬롯 6을 다시 찍는다. #188의 지금 설명은 주말을 `장 마감`으로 둔다.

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

### 계정 종류에 따른 테스트 요건 (2026-12-04 확인)

오너가 Play 개발자 계정 종류를 아직 알려 주지 않았으므로 **가장 엄격한 경우(2023-11-13 이후 만든 개인 계정)** 를 기준으로 일정을 잡는다(점검표 A8a).

| 계정 | 프로덕션 전 요건 | 출처 |
| --- | --- | --- |
| 개인, 2023-11-13 이후 생성 | **비공개 테스트**에 테스터 12명 이상이 **14일 연속** 참여한 뒤 대시보드에서 ‘프로덕션 신청’(비공개 테스트·앱·출시 준비 설문). 검토는 보통 7일 이내이며 더 걸릴 수 있다. 내부 테스트는 선택이고 조건에 들어가지 않으며, 공개 테스트는 프로덕션 권한을 받은 뒤에야 쓸 수 있어 조건에 들어가지 않는다. 14일 전에 나간 테스터는 세지 않는다 | [테스트 요건](https://support.google.com/googleplay/android-developer/answer/14151465) |
| 개인, 그 전 생성 | 위 요건 없음 | 같은 문서(대상이 2023-11-13 이후 개인 계정) |
| 조직 | 위 요건 대상 아님. 계정을 만들 때 D-U-N-S 번호가 필요하다(Dun & Bradstreet에서 무료, 최대 30일. 정부 기관은 예외) | [계정 필수 정보](https://support.google.com/googleplay/android-developer/answer/13628312) |

새 개인 계정이면 A8에서 내부 테스트와 함께 비공개 테스트 트랙을 열고(테스터는 이메일 목록이나 Google 그룹), A9 공개 출시까지는 다음을 모두 더해 잡는다.

| 단계 | 기간 | 근거 |
| --- | --- | --- |
| 테스터 12명 모으기 | 며칠(초대하고 각자 참여를 눌러야 한다) | 내부 추정 |
| 비공개 테스트 | 12명째가 참여한 날부터 14일 연속 | [테스트 요건](https://support.google.com/googleplay/android-developer/answer/14151465) |
| 프로덕션 권한 신청 검토 | 보통 7일 이내, 더 걸릴 수 있음 | 같은 문서 |
| 추가 테스트(요청받으면) | 정해진 기간 없음. 테스터가 12명보다 적거나 참여가 부족하면 비공개 테스트를 계속하라고 할 수 있다 | 같은 문서 |
| 첫 프로덕션 출시본 게시 검토 | 일부 개발자 계정은 최대 7일, 예외적으로 더 걸릴 수 있음 | [앱 게시](https://support.google.com/googleplay/android-developer/answer/9859751) |

합계는 **내부 추정**으로 빨라도 약 4주 반(테스터 모으기 며칠 + 14일 + 권한 검토 보통 7일 이내 + 첫 출시본 검토 최대 7일)이다. 추가 테스트를 요청받거나 검토가 늦어지면 그만큼 늘고 상한은 정할 수 없다. Play 문서가 정한 기간은 14일 연속뿐이고, 나머지는 ‘보통’·‘최대’로만 안내된다.

1. **준비(승인 필요 없음)**: 이 문서의 1~5절을 Play Console에 입력할 초안으로 확정한다. 개인정보처리방침 초안(`/propig/privacy`)의 오너 검토와 계정 삭제 경로를 끝낸다.
2. **오너 확인과 승인**: 점검표 A8a(계정 종류: 개인/조직, 개인이면 만든 날짜)를 확인하고 A8(Play 내부 테스트 업로드)을 승인받는다.
3. 업로드 키를 만든다(오너 PC, `keytool -genkeypair -v -keystore <파일> -alias <별칭> -keyalg RSA -keysize 4096 -validity 10000`). 파일과 비밀번호는 비밀 저장소에만 보관한다.
4. Play Console → 앱 만들기(또는 기존 `com.propig.app` 선택) → **Play 앱 서명** 사용 동의.
5. GitHub Environment에 6절 비밀값을 넣고 `HABIT_ANDROID_VERSION_CODE`를 정한다.
6. 서명된 `app-release.aab`를 만든다. 업로드 인증서 지문을 Play Console에 표시된 값과 비교한다.
7. Play Console → 테스트 → **내부 테스트** → 테스터 목록(이메일 목록, 최대 100명) → 새 버전 → AAB 업로드 → 출시 노트(한국어) → 검토 및 출시.
8. 앱 콘텐츠: 개인정보처리방침, 광고(없음), 앱 액세스(로그인 필요 → 검토용 테스트 계정 안내: 운영 데이터가 없는 별도 계정), 콘텐츠 등급 설문, 대상 연령, 데이터 보안(3절), 계정 삭제 URL.
9. Play 앱 서명 인증서 지문을 Firebase에 등록(6절)한 뒤, 테스터가 초대 링크로 설치해 점검표의 ‘Android’ 실기 QA를 돈다.
10. 새 개인 계정이면 비공개 테스트 12명·14일 연속 조건을 채우고 ‘프로덕션 신청’을 낸다(위 표). 공개(프로덕션) 출시는 별도 승인(점검표 A9). 단계적 출시(예: 10% → 50% → 100%)로 시작하고, 문제가 있으면 ‘출시 중단’한다.
11. 공개되면 `src/app/propig/about/guideContent.ts`의 `STORE_LINKS.play`에 Play 주소를 넣는다.
