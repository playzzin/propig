# 그뚠 공통 디자인 규칙

그뚠웹·그뚠앱·그뚠뎃이 같은 상태를 같은 색과 같은 말로 보여 주기 위한 규칙이다. 색 값의 정본은 `design/tokens/geuttun.tokens.json`이고, 웹·Windows·Android 리소스는 생성물이다([그뚠 디자인 토큰](geuttun-design-tokens.md)). 이 문서는 그 토큰을 **어디에, 어떤 뜻으로** 쓰는지를 정한다.

## 1. 상태 색과 말

색만으로 구분하지 않는다. 상태는 항상 **글자와 아이콘**을 함께 쓰고, 색은 세 번째 단서다.

| 상태 | 말 | 색 | 아이콘(웹 lucide · Windows Segoe Fluent · 글자 대체) | 쓰는 곳 |
| --- | --- | --- | --- | --- |
| 적용됨 | 적용됨, 열림, 연결됨 | 초록(민트) | `CircleCheck` · `E73E` · ✓ | 기기에 반영이 끝난 값, 열린 위젯, 실행 중인 그뚠뎃 |
| 반영 중 | 반영 중 | 파랑 | `RefreshCw` · `E895` · ⟳ | 기기가 받기를 기다리는 변경 |
| 확인 필요 | 확인 필요 | 주황 | `CircleAlert` · `E7BA` · ! | 충돌·거절·만료·오프라인·오래된 값처럼 **다시 하면 되는** 상태. 바로 고칠 동작(다시 보내기, 다시 열기)을 곁에 둔다 |
| 오류·위험 | 실패, 삭제, 빼기 | 빨강 | `CircleX` · `EA39` · ✕ | 실패, 삭제, 목록에서 빼기에만 쓴다. 다시 하면 되는 상태에 빨강을 쓰지 않는다 |

### 상태 토큰과 기기별 리소스

상태 칩은 옅은 배경(`*Soft`) 위에 상태 색 글자와 아이콘을 둔다. 줄 안의 상태 글자는 표면(`surface`, `surfaceRaised`) 위에 바로 쓴다. 상태 색은 강조색과 무관하게 **고정**이다.

| 역할 | 원본 키 | 웹 CSS 변수 | Windows (WPF) | Android (`res/values*`, Glance 별칭) | Android Kotlin (`GeuttunThemeColors`) |
| --- | --- | --- | --- | --- | --- |
| 적용됨 글자·아이콘 | `statusApplied` | `--gt-color-status-applied` | `GeuttunBrushStatusApplied` | `@color/geuttun_color_status_applied` | `statusApplied` |
| 적용됨 칩 배경 | `statusAppliedSoft` | `--gt-color-status-applied-soft` | `GeuttunBrushStatusAppliedSoft` | `@color/geuttun_color_status_applied_soft` | — |
| 반영 중 글자·아이콘 | `statusPending` | `--gt-color-status-pending` | `GeuttunBrushStatusPending` | `@color/geuttun_color_status_pending` | `statusPending` |
| 반영 중 칩 배경 | `statusPendingSoft` | `--gt-color-status-pending-soft` | `GeuttunBrushStatusPendingSoft` | `@color/geuttun_color_status_pending_soft` | — |
| 확인 필요 글자·아이콘 | `statusAttention` | `--gt-color-status-attention` | `GeuttunBrushStatusAttention` | `@color/geuttun_color_status_attention` | `statusAttention` |
| 확인 필요 칩 배경 | `statusAttentionSoft` | `--gt-color-status-attention-soft` | `GeuttunBrushStatusAttentionSoft` | `@color/geuttun_color_status_attention_soft` | — |
| 오류 글자·아이콘 | `statusError` | `--gt-color-status-error` | `GeuttunBrushStatusError` | `@color/geuttun_color_status_error` | `statusError` |
| 오류 칩 배경 | `statusErrorSoft` | `--gt-color-status-error-soft` | `GeuttunBrushStatusErrorSoft` | `@color/geuttun_color_status_error_soft` | — |

WPF는 같은 이름의 `GeuttunColor*`(Color)도 있다. Android는 테마별 값 `geuttun_<theme>_status_*`가 있고, 별칭 `geuttun_color_status_*`는 낮에 paper, 밤에 neon-glass를 가리킨다.

테마별 값(`#RRGGBB`):

| 토큰 | neon-glass | calm | paper | minimal |
| --- | --- | --- | --- | --- |
| `statusApplied` | `#79F0B2` | `#42D392` | `#157A4C` | `#86D4A2` |
| `statusAppliedSoft` | `#22443C` | `#1B3A3A` | `#E8F2ED` | `#27342C` |
| `statusPending` | `#7CC4FF` | `#8FB8FF` | `#1F5FB8` | `#9EC2F0` |
| `statusPendingSoft` | `#223D49` | `#27364B` | `#E9EFF8` | `#2B3138` |
| `statusAttention` | `#FFAD6B` | `#FFAD6B` | `#A44A00` | `#F0AE78` |
| `statusAttentionSoft` | `#373931` | `#393434` | `#F6EDE6` | `#382D25` |
| `statusError` | `#FF8F8F` | `#FF8F8F` | `#B4282E` | `#F08C8C` |
| `statusErrorSoft` | `#373437` | `#392F39` | `#F8EAEA` | `#382828` |

적용됨·반영 중·오류는 기존 `success`·`info`·`danger`와 같은 값이다. 확인 필요는 기존 `warning`(노랑에 가까운 호박색)과 구분되도록 주황으로 새로 정했다. 칩 배경은 상태 색을 `surface`에 16%(밝은 테마 10%) 섞은 값이다. 기존 `success`·`warning`·`danger`·`info` 키는 차트와 기존 화면 호환을 위해 남기고, 새 상태 표시는 `status*`를 쓴다.

## 2. 강조색과 선택

- 민트(테마 강조색)는 한 화면의 **주요 동작 버튼 하나**와 **켜짐 상태**(스위치, 체크)에만 쓴다. 보조 버튼·링크·탭·카드 테두리에는 쓰지 않는다.
- 선택한 항목은 옅은 배경(`accentSoft`, 위젯 창은 `chrome.rowSelected`·`chrome.choiceSelected`)으로 표시한다. 글자는 기본 글자색 그대로 두고 굵기만 올린다. 선택을 글자색·테두리색만으로 표시하지 않는다.
- 키보드 포커스는 밝은 2px 외곽선(`chrome.focusRing`, 웹 `--gt-chrome-focus-ring`)과 2px 간격으로 표시한다. 마우스 클릭에는 그리지 않는다(`:focus-visible`).

### 사용자가 강조색을 바꿀 때

강조색 프리셋은 테마마다 대비 검사를 통과한 것만 고를 수 있다(`manifest.json`의 `themes[].accents`). 바꾸면 다음처럼 나뉜다.

| 강조색을 따른다 | 고정이다 |
| --- | --- |
| 주요 동작 버튼 채움(`accent`)과 그 글자(`onAccent`) | 상태 색 넷과 칩 배경(`status*`, `status*Soft`) |
| 켜짐 상태: 스위치·체크 채움, 켜진 토글 글자 | 글자 위계(`text`, `textSecondary`, `textMuted`) |
| 선택 배경(`accentSoft`, `chrome.rowSelected`, `chrome.choiceSelected`, `chrome.weekdayActive`, `chrome.titleBarEditing`) — `accentMix` 비율로 다시 섞는다 | 표면·테두리(`surface*`, `border*`) |
| 키보드 포커스 외곽선(강조색 프리셋을 고르면 `chrome.focusRing` = 강조색) | 위험 동작(삭제, 빼기)의 빨강 |

하늘·호박처럼 강조색이 상태 색(반영 중 파랑, 확인 필요 주황)과 비슷해질 수 있다. 그래서 상태는 항상 글자·아이콘과 칩 모양으로 구분하고, 주요 버튼은 채운 버튼 모양으로 구분한다. 색만으로 상태와 동작을 가르지 않는다는 1절 규칙이 이 경우를 덮는다.

## 3. 테두리와 구분

- 카드는 옅은 테두리(`borderSubtle`) 또는 배경 대비(`surface` ↔ `background`)만 쓴다.
- 버튼은 채움(주요: `accent` 채움)과 윤곽(보조: `borderStrong` 1px, 투명 배경)으로 위계를 둔다. 윤곽 버튼 테두리는 3:1을 넘는다(아래 표).
- 목록 안은 얇은 구분선(`borderSubtle` 1px)으로 나눈다.
- 버튼 테두리가 카드 테두리보다 진해야 한다. 둘의 강도가 같으면 빽빽해 보인다.

## 4. 글자

- 이름(위젯, PC, 항목 이름)은 굵게(`fontWeight.semibold` 이상) 쓴다.
- 위치·크기·시각 같은 보조 정보는 한 단계 작고(`fontSize.sm` 등) 옅게(`textSecondary`, 더 옅게는 `textMuted`) 쓰되 대비 4.5:1 이상을 지킨다. 반투명 글자(`opacity`)로 옅게 만들지 않는다. 대비를 잴 수 없기 때문이다.

## 5. 용어 (그뚠뎃·그뚠앱·그뚠웹 공통)

- 상태: 열림, 닫힘, 숨김, 접힘, 반영 중, 적용됨, 확인 필요
- 동작: 열기, 창 찾기, 닫기, 숨기기, 다시 표시, 위치 잠금 / 잠금 풀기, 항상 위, 다시 보내기
- 그뚠앱의 `저장 대기`는 휴대폰에서 바꾼 값이 아직 서버에 저장되지 않은 상태로, 반영 중(파랑)에 속한다.
- 그뚠웹은 PC가 기록한 측정 시각(`sampledAt`)만 알 수 있다. 그래서 '실행 중'이라고 단정하지 않고 `측정 <시각>`과 `측정 뒤 <경과>`로 쓴다(받은 시각이 아니다). 서버에서 확인한 3분 이내 값은 적용됨, 이 기기 캐시의 사본은 반영 중(서버 확인 대기), 오래된 값·구형 형식·미래 시각(시계 오차)은 확인 필요로 쓴다. 캐시에서 온 값은 오래된 값이나 구형 형식이어도 `이 기기에 저장된 사본, 서버 확인 중`을 함께 쓰고, 캐시의 빈 목록은 `PC가 없습니다`로 확정하지 않고 반영 중(`서버 확인 중`)으로 쓴다.
- 위치는 좌표 대신 말로 쓴다. 예: `보조 모니터 · 오른쪽 아래`. 숫자는 펼칠 때만 보여 준다.
- 내부 키(`date`, `weather` 등)를 사용자에게 보이지 않는다. 한국어 이름과 켜기·끄기로 쓴다.
- 버튼은 **무엇이 어디서 열리는지** 쓴다. 예: `Windows 위젯 열기` 대신 `이 PC에서 시스템 정보 열기`.

## 6. 화면 순서

열린 위젯과 위젯 추가를 먼저 보여 주고, 테마·일괄 동작·설정은 그다음에 둔다.

## 7. 고대비 모드

고대비(Windows 고대비 테마, 웹 `forced-colors: active`, Android 고대비 글자)에서는 테마 색이 시스템 색으로 바뀐다. 이때는 색이 아니라 **시스템 색, 아이콘, 글자, 외곽선**으로 구분한다.

시스템 색은 사용자가 고른 고대비 테마가 정한다. 앱은 어느 역할에 어느 시스템 색을 쓸지만 정하고 값은 지정하지 않는다. 아래 Windows 열은 합성 WPF 고대비 화면에서 실제로 그려진 색이다(그뚠뎃 공통 상태 칩은 #179).

| 구분할 것 | Windows (WPF, `SystemParameters.HighContrast`) | 웹 (`@media (forced-colors: active)`) | Android |
| --- | --- | --- | --- |
| 글자·아이콘 | `SystemColors.WindowTextBrush`(바탕 `WindowBrush`) | `CanvasText`(바탕 `Canvas`) | 시스템 |
| 상태 넷 | 칩 바탕 `WindowBrush`, 경계 1px `WindowTextBrush`, 글자·아이콘 `WindowTextBrush`. 상태는 아이콘 글리프와 말로만 구분한다 | 칩 경계 `1px solid CanvasText`, 글자·아이콘 `CanvasText`. 상태 색은 지정하지 않는다 | 아이콘(또는 글자 기호 ✓ ⟳ ! ✕) + 말 |
| 주요 동작 | 기본 버튼(`IsDefault`)의 `ControlTextBrush` 글자와 더 굵은 경계 | `ButtonText` 2px 경계, 굵은 글자 | 시스템 버튼 |
| 선택 | 선택 **표식**(행 앞 막대·체크·밑줄)만 `SystemColors.HighlightBrush`. 행 바탕은 채우지 않고 글자는 `WindowTextBrush` 그대로 둔다 | 선택 탭 밑 3px `Highlight` 표식, 글자 `CanvasText`, 굵은 글자. `aria-current`/`aria-selected`도 함께 둔다 | 체크 아이콘과 굵은 글자 |
| 포커스 | 2px `WindowTextBrush` 외곽선 | 2px `CanvasText` `outline`(`box-shadow` 포커스는 강제 색에서 사라지므로 쓰지 않는다) | 시스템 포커스 |
| 비활성 | `SystemColors.GrayTextBrush` | `GrayText` | 시스템 |

선택은 `Highlight` **표식**, 포커스는 글자색 **외곽선**, 상태 칩은 글자색 **얇은 경계**로 그린다. 셋 다 글자색 계열이 될 수 있으므로 굵기와 모양(표식 막대, 2px 외곽선, 1px 경계)으로 구분한다.

## 8. 대비

`node scripts/geuttun-tokens.mjs --markdown`이 아래 두 표를 만든다. 값은 WCAG 2.x 대비비이고, 반투명 색은 배경 위에 합성해서 쟀다. 글자는 4.5:1, UI(외곽선·테두리)는 3:1이 기준이다. 상태·보조 글자 쌍은 `contrast.text`에도 들어 있어 `npm run verify:tokens`가 CI에서 검사한다.

### 테마 네 가지

| 용도 | 글자 / 배경 | 기준 | neon-glass | calm | paper | minimal |
| --- | --- | --- | ---: | ---: | ---: | ---: |
| 보조 글자 | `textSecondary` / `surface` | 4.5:1 | 8.80 | 8.87 | 7.84 | 8.91 |
| 보조 글자 | `textSecondary` / `surfaceRaised` | 4.5:1 | 7.15 | 8.18 | 7.84 | 8.40 |
| 흐린 글자 | `textMuted` / `surface` | 4.5:1 | 6.16 | 6.88 | 5.68 | 5.57 |
| 흐린 글자 | `textMuted` / `surfaceRaised` | 4.5:1 | 5.00 | 6.35 | 5.68 | 5.26 |
| 상태 글자 | `statusApplied` / `surface` | 4.5:1 | 11.55 | 8.87 | 5.36 | 10.39 |
| 상태 칩 | `statusApplied` / `statusAppliedSoft` | 4.5:1 | 7.61 | 6.40 | 4.68 | 7.41 |
| 상태 글자 | `statusPending` / `surface` | 4.5:1 | 8.66 | 8.47 | 6.20 | 9.94 |
| 상태 칩 | `statusPending` / `statusPendingSoft` | 4.5:1 | 6.11 | 6.10 | 5.36 | 7.15 |
| 상태 글자 | `statusAttention` / `surface` | 4.5:1 | 8.85 | 9.26 | 5.90 | 9.59 |
| 상태 칩 | `statusAttention` / `statusAttentionSoft` | 4.5:1 | 6.38 | 6.67 | 5.11 | 7.02 |
| 상태 글자 | `statusError` / `surface` | 4.5:1 | 7.41 | 7.75 | 6.40 | 7.68 |
| 상태 칩 | `statusError` / `statusErrorSoft` | 4.5:1 | 5.60 | 5.84 | 5.47 | 5.88 |
| 포커스 외곽선 | `chrome.focusRing` / `surface` | 3:1 | 16.25 | 15.30 | 5.34 | 18.26 |
| 윤곽 버튼 테두리 | `borderStrong` / `surface` | 3:1 | 4.10 | 3.04 | 3.75 | 3.58 |

### 강조색 선택지마다

`기본`은 테마 자체 강조색, 나머지는 그 테마에서 허용된 프리셋이다(`accentMix`로 선택 배경을 다시 섞은 값).

| 테마 + 강조색 | 주요 버튼 `onAccent`/`accent` | 켜짐 글자 `accent`/`surface` | 선택 행 글자 `text`/`rowSelected` | 선택 보조 글자 `textSecondary`/`choiceSelected` | 선택 행 위 상태 글자(최저) | 포커스 `focusRing`/`surface` |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| neon-glass + 기본 | 11.89 | 11.55 | 10.31 | 5.30 | 5.09 | 16.25 |
| neon-glass + mint | 11.89 | 11.55 | 8.06 | 5.18 | 3.98 | 11.55 |
| neon-glass + sky | 9.82 | 8.66 | 8.64 | 5.68 | 4.27 | 8.66 |
| neon-glass + amber | 10.71 | 10.33 | 8.39 | 5.45 | 4.15 | 10.33 |
| neon-glass + rose | 8.95 | 8.13 | 9.07 | 5.90 | 4.48 | 8.13 |
| calm + 기본 | 10.02 | 8.87 | 13.08 | 7.59 | 6.63 | 15.30 |
| calm + mint | 11.89 | 12.08 | 9.30 | 5.29 | 4.71 | 12.08 |
| calm + sky | 9.82 | 9.06 | 9.91 | 5.74 | 5.02 | 9.06 |
| calm + violet | 8.30 | 7.67 | 10.38 | 6.04 | 5.26 | 7.67 |
| calm + amber | 10.71 | 10.80 | 9.71 | 5.50 | 4.92 | 10.80 |
| calm + rose | 8.95 | 8.50 | 10.29 | 5.94 | 5.22 | 8.50 |
| paper + 기본 | 5.34 | 5.34 | 13.38 | 6.66 | 4.55 | 5.34 |
| paper + ocean | 6.20 | 6.20 | 12.41 | 5.81 | 4.22 | 6.20 |
| paper + plum | 6.77 | 6.77 | 12.33 | 5.77 | 4.19 | 6.77 |
| minimal + 기본 | 16.57 | 16.02 | 13.28 | 7.38 | 6.37 | 18.26 |
| minimal + mint | 11.89 | 12.97 | 10.16 | 5.39 | 4.87 | 12.97 |
| minimal + sky | 9.82 | 9.74 | 10.83 | 5.86 | 5.19 | 9.74 |
| minimal + violet | 8.30 | 8.24 | 11.27 | 6.12 | 5.40 | 8.24 |
| minimal + amber | 10.71 | 11.60 | 10.34 | 5.55 | 4.96 | 11.60 |
| minimal + rose | 8.95 | 9.13 | 11.06 | 5.96 | 5.30 | 9.13 |

`선택 행 위 상태 글자(최저)`는 상태 색 넷을 칩 없이 선택 행 배경에 바로 쓸 때의 최저값이다. 일부 조합이 4.5:1에 못 미친다(예: neon-glass + mint). 그래서 **선택된 행 안의 상태는 항상 칩(옅은 상태 배경)으로 그린다.** 칩 안의 대비는 강조색과 무관해 위 첫 표의 `상태 칩` 값을 따른다.

## 9. 기기별 적용

| 기기 | 적용 위치 | 상태 |
| --- | --- | --- |
| 그뚠웹 | `src/app/propig/pc-widgets/**`(PC 위젯 화면) | 이 규칙을 적용함. 웹 관제탑(`src/app/propig/manage/**`)은 별도 작업 |
| 그뚠앱 | Android Glance 위젯 `WidgetPalette`, `StatusLine`·`StatusMark` | 오류(저장·시세 실패)는 `statusError`와 × 아이콘, 확인 필요(오프라인·오래된 시세)는 `statusAttention`과 ! 아이콘, 반영 중(메모·할 일의 저장 대기)은 `statusPending`과 동기화 아이콘으로 그린다. 메모 저장 대기가 예전에는 오류 빨강이었다. 2×1은 본문 아래 한 줄에 아이콘과 짧은 말(`실패`, `오프라인`, `저장 대기`)을 두고, 전체 문장은 콘텐츠 설명에 넣는다. 데이터를 읽지 못한 화면(공통 `Message`, 시세 실패)은 제목 앞에 × 아이콘을 `statusError`로 둔다. 2×1 오늘 요약은 상태가 있을 때 숫자 아래의 이름 줄(할 일·습관)을 상태 줄로 바꾸고, 순서는 평소 2×1과 같다. CI 캡처 `status-*` |
| 그뚠뎃 | `apps/habit-windows` | `GeuttunBrushStatus*` 리소스를 쓰도록 별도 작업 |
