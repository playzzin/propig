# 그뚠 디자인 토큰

그뚠웹·그뚠앱·그뚠뎃은 같은 디자인 값을 쓴다. 원본은 `design/tokens/geuttun.tokens.json` 한 파일이고, 나머지는 생성물이다. 생성물은 직접 고치지 않는다.

상태 색·강조색·선택·포커스·테두리·글자 위계와 용어를 어디에 쓰는지는 [그뚠 공통 디자인 규칙](geuttun-design-rules.md)이 정한다.

## 구조

| 묶음 | 내용 |
| --- | --- |
| `base.font` | 한글 우선 글꼴 스택(웹·Windows·Android 별도), 크기 단계, 굵기, 줄 높이 |
| `base.space`, `base.radius` | 간격과 모서리 |
| `base.motion` | 시간(ms)·곡선, 그리고 동작 줄이기일 때의 시간(`reduced`) |
| `base.widget` | 위젯 머리·본문·바닥의 여백과 높이, 모서리, 최소 크기 |
| `themes.<id>.color` | 배경·표면·테두리·글자(기본·보조·흐림)·강조·성공·경고·위험·정보, 상태 넷(`statusApplied`·`statusPending`·`statusAttention`·`statusError`와 각 `*Soft` 칩 배경), 차트 6색 |
| `themes.<id>.glass` | 유리 흐림(px)·불투명도, 표면·테두리 그라데이션 |
| `themes.<id>.shadow` | `sm`·`md`·`lg`·`glow` 그림자 층 |
| `themes.<id>.chrome` | 위젯 창 장식(제목줄, 캡션 버튼, 선택 행, 스크롤 등). 비우면 `chromeDefaults`의 참조(`{surface}` 등)를 쓴다 |
| `accents` | 테마와 별도로 덮어쓸 강조색 프리셋 |
| `accentMix` | 강조색을 덮어쓸 때 파생 색(선택 배경 등)을 만드는 섞기 비율 |
| `contrast` | WCAG AA로 검사할 글자·배경 쌍 |

테마는 `neon-glass`(기본, 그뚠뎃 위젯의 어두운 유리), `calm`(`/propig` 대시보드의 청회색), `paper`(밝은 낮 화면), `minimal`(글자 위주) 4종이다. `neon-glass`의 `chrome` 값은 기존 `HabitTheme.xaml`의 색을 그대로 옮긴 것이다. 테마 커스터마이즈는 강조색과 글꼴까지만 허용한다. 테마별 허용 강조색은 `contrast.accent`의 대비 쌍(WPF 선택 표면·포커스 윤곽·유리 표면 포함)을 모두 통과한 조합이며, 생성된 `manifest.json`의 `themes[].accents`가 모든 플랫폼의 정본이다. 글꼴은 기기 로컬 설정이다.

## 생성물

| 대상 | 파일 | 쓰는 법 |
| --- | --- | --- |
| 웹 | `src/styles/geuttun/base.css`, `theme-<id>.css`, `manifest.json` | 요소에 `data-geuttun-theme="<id>"`를 붙이면 그 안에서 `--gt-*` 변수를 쓸 수 있다. 붙이지 않은 기존 화면에는 영향이 없다. 강조색은 같은 요소에 `data-geuttun-accent="<프리셋>"`, 또는 `data-geuttun-accent="custom"`과 `--gt-accent-custom`·`--gt-on-accent-custom`을 준다. 동작 줄이기는 OS 설정이나 `data-geuttun-motion="reduce"`로 켠다 |
| Windows | `apps/habit-windows/Themes/Geuttun.Base.xaml`, `Geuttun.<Theme>.xaml` | 테마 사전 하나가 Base를 합친다. 키는 `GeuttunColor*`(Color), `GeuttunBrush*`(SolidColorBrush), `GeuttunFontSize*`, `GeuttunRadius*`, `GeuttunDuration*` 등. `HabitTheme.xaml`이 `Geuttun.NeonGlass.xaml`을 합치고 기존 `HabitMint` 등 키가 토큰을 가리킨다 |
| Android | `res/values/geuttun_tokens.xml`, `res/values/geuttun_colors.xml`, `res/values-night/geuttun_colors.xml` | 테마별 `geuttun_<theme>_*` 색과 공통 `dimen`·`integer`. 위젯은 별칭 `geuttun_color_*`를 쓰면 낮에는 paper, 밤에는 neon-glass가 된다. 3단계 Glance 위젯에서 사용한다 |

강조색 프리셋은 테마마다 대비 검사를 통과한 것만 허용한다. 허용 목록은 `manifest.json`의 `themes[].accents`에 있다. 비교 화면과 계정 기본 테마 선택은 `/propig/manage/themes`다.

## 명령

```bash
npm run build:tokens   # 원본에서 생성물을 다시 만든다
npm run verify:tokens  # 생성물이 원본과 같은지, 대비가 AA(글자 4.5:1, UI 3:1)인지 검사한다
node scripts/geuttun-tokens.mjs --markdown  # 규칙 문서의 대비 표(테마·강조색별)를 출력한다
```

CI의 `Web build` 작업이 `verify:tokens`를 실행한다. 생성물이 다르거나, 원본에 없는 테마 생성물이 남아 있거나, 대비가 부족하면 실패한다. 생성기는 `scripts/geuttun-tokens.mjs`이고 node 기본 모듈만 쓴다.

## 토큰 추가하기

1. `design/tokens/geuttun.tokens.json`에 값을 넣는다. 테마 색을 추가하면 4개 테마 모두에 같은 키를 넣어야 한다(빠지면 생성기가 멈춘다). 위젯 장식 색은 `chromeDefaults`에 참조로 기본값을 주고, 필요한 테마만 `chrome`에서 덮어쓴다.
2. 글자로 쓰이는 색이면 `contrast.text`에, 테두리·초점처럼 UI 요소면 `contrast.ui`에 쌍을 추가한다.
3. `npm run build:tokens`로 생성하고 `npm run verify:tokens`로 확인한 뒤 원본과 생성물을 함께 커밋한다.
4. Windows에서 기존 하드코딩 색을 토큰으로 바꿀 때는 기본 테마에서 화면이 바뀌지 않는지 변경 전후로 비교한다. 이번 단계는 `HabitTheme.xaml`만 옮겼고 다른 XAML·C#의 색은 2단계에서 옮긴다.
