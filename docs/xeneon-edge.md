# XENEON EDGE 개발 및 검증

제논엣지와 그뚠뎃 개발은 같은 담당에서 진행합니다. [구성 요소별 위치](../apps/xeneon-edge/README.md)를 기준으로 작업하고 설치본, 브라우저 프로필, 원본 작업 폴더를 보존합니다. 운영 웹과 Store 제출은 별도의 통합 절차를 따릅니다.

## 소스와 설치본

- `apps/habit-windows`의 PC 센서 구현을 `packages/widget-core/WindowsSensors.props`가 제논엣지 모니터에 연결합니다. 센서를 수정하면 두 Windows 프로젝트를 모두 검증합니다.
- `home/compose.mjs`가 홈 화면 조각을 합칩니다. 대시보드가 홈 모델과 알림 코드를 직접 컴파일합니다. 설치 폴더에서 원본 HTML을 가져오거나 줄 번호로 패치할 필요가 없습니다.
- `dashboard/obj`는 자동 생성됩니다. 설치본의 상태 파일과 웹뷰 캐시, OAuth 파일, 사진, 페어링 키, 기기 식별자와 프로필은 소스에 추가하지 않습니다.
- 일반 빌드는 서울을 기본 도시로 쓰고 8번에 연결 안내를 표시합니다. 기기 전용 현황판, 기존 날씨 캐시와 Google 할 일 프로젝트는 해당 PC의 로컬 빌드에서만 연결합니다. 일반 빌드를 기존 설치 위에 복사하지 마세요.
- 관리용 실행 파일은 개발 소스와 분리합니다. 기존 대시보드는 `%LOCALAPPDATA%\XeneonPage56\Dashboard\Run`, 패널은 `%LOCALAPPDATA%\XeneonPage56\Panels`, 모니터는 `%LOCALAPPDATA%\XeneonEdgeMonitor`에 있습니다. 채팅은 `%LOCALAPPDATA%\XeneonChat`, 음악은 `%USERPROFILE%\XeneonMusic`, 미라박스 버튼은 `%LOCALAPPDATA%\MiraBoxXeneon`을 사용합니다.

## 격리 빌드

Windows x64, PowerShell 7.2 이상, .NET 10 SDK와 Windows Desktop, Node.js 22 이상이 필요합니다. 미라박스는 Windows의 .NET Framework 4.x 컴파일러를 사용합니다. 아래 명령은 저장소 루트에서 실행합니다.

```powershell
$edge = 'apps/xeneon-edge'
foreach ($part in 'dashboard','chat','monitor','panels') {
    dotnet build "$edge/$part" -c Release -o "output/xeneon/$part"
    if ($LASTEXITCODE) { throw "Build failed for $part" }
}
& "$edge/mirabox/build.ps1" -OutputPath "$PWD/output/xeneon/mirabox"
& "$edge/home/Test-Board.ps1"
& "$edge/home/Test-Sync.ps1"
node --test "$edge/music/test.mjs" scripts/verify-edge-music-install.test.mjs
```

음악 위젯 패키징은 [Edge Music 안내](../apps/xeneon-edge/music/README.md)를 따릅니다. 검증 시에는 새 임시 폴더를 지정합니다. 빌드 과정에서 생성한 연결 키와 패키지를 Git이나 CI 산출물로 올리지 않습니다. 과거 버전과 대조하는 선택적 테스트는 예전 로컬 Git 이력을 필요로 합니다.

## 9950X 전용 빌드

원래 PC의 백업에 들어 있는 `Restore-Profile.ps1 -Checkout <저장소 경로>`는 같은 Windows 계정으로만 사용할 수 있습니다. 이 도구는 기존 파일을 덮어쓰지 않고 무시되는 `dashboard/.local`에 전용 입력 4개만 복원합니다. 해당 폴더가 준비돼 있으면 복원 단계를 건너뜁니다.

```powershell
dotnet build apps/xeneon-edge/dashboard -c Release -p:UseLocalProfile=true -o output/xeneon/local
```

개인 빌드에는 기존 지역과 연결 정보가 포함됩니다. 이 빌드는 로컬 검증용입니다. 이 명령은 자동 시작 경로를 바꾸거나 실행 중인 프로그램을 교체하지 않습니다.

## iCUE 위젯이 화면을 가릴 때

대시보드는 시작과 화면 복귀 후, 그리고 실행 중 약 2초마다 왼쪽 페이지 버튼 영역의 위아래 두 지점이 터치를 받는지 확인합니다. 6번의 채팅창은 이 영역을 사용하지 않습니다. `dashboard-state.json`의 `fullScreen`은 위치와 크기를, `railVisible`은 두 지점에서 대시보드가 입력을 받는지를 나타냅니다.

두 지점을 가린 창이 제논엣지와 위치 및 크기가 정확히 같고 제목, Qt 도구 창 종류, 기본 설치 경로가 모두 Corsair iCUE 5 위젯과 일치할 때만 그 창을 대시보드 바로 뒤로 보냅니다. 대시보드를 항상 위로 고정하거나 iCUE 설정을 변경하지 않습니다. 창 순서 변경은 비동기이므로 다음 검사까지 기다려 주세요. 다른 앱이 가렸거나 iCUE를 다른 경로에 설치한 경우에는 창 순서를 직접 확인하세요.

아래 검사는 가상 화면 바깥에 테스트 창을 만들고 위젯이 다시 나타나는 경우와 일반 창, 부분 창, 채팅창을 구분합니다. PowerShell 7.6 이상에서 실행합니다.

```powershell
& ./apps/xeneon-edge/dashboard/layer-test.ps1 -AssemblyPath ./output/xeneon/dashboard/XeneonDashboard.dll
```

## 확인 순서

1. Chromium 실행 파일을 `EDGE_TEST_CHROMIUM`으로 지정하고 `playwright-core`가 설치된 환경에서 아래의 화면 테스트를 실행합니다. 로컬 빌드 확인 시 마지막 경로 요소를 `local`로 바꿉니다.
2. 실제 기기에서 `Test-Live.ps1`을 실행해 표시 해상도, 왼쪽 페이지 버튼 영역의 가림 여부, 화면과 채팅 창의 일치, PC 샘플, 네트워크, 패널 6개, 음악 응답 갱신을 확인합니다. 온도 센서가 값을 주지 않으면 해당 값은 비어 있습니다. 이 명령은 현재 화면만 검사합니다.
3. 1~10번 각 화면을 눌러 실제 콘텐츠를 확인합니다. 2번에서 PC·네트워크·오디오, 3번에서 AI 작업·사용량·승인 대기, 4번에서 음악 컨트롤, 5번에서 웹앱 세 패널, 6번에서 채팅과 알림, 7번에서 앨범, 8번에서 로컬 연결, 9·10번에서 메모와 세계 시계가 보이는지 확인합니다. 시작한 화면으로 복귀합니다.
   - 6번은 Edge Chat 1.2.0과 함께 사용합니다. 6번을 벗어나면 채팅이 사라지고 예전 키패드는 어느 화면에도 나타나지 않아야 합니다.
   - 기존 `units.json`의 3번 웹앱 행은 읽을 때만 5번으로 연결합니다. 2번 키패드는 불러오지 않습니다. 원본 프로필과 `selected.json`은 그대로 둡니다.
4. 미라박스의 실제 키를 확인할 때는 다른 앱의 단축키에 영향을 줄 수 있으므로 기존 키 매핑을 먼저 확인합니다. 대시보드의 `--check-layout`은 실제 키 입력 없이 장면 순환과 프로필을 검사합니다. 이 명령은 실행 파일의 상위 폴더에 `units.json`과 `selected.json`이 필요하며 결과를 같은 폴더의 `check-layout.json`에 저장하므로 별도 검증 폴더를 사용합니다.

```powershell
node apps/xeneon-edge/home/ui-test.mjs apps/xeneon-edge/dashboard/obj/surface/Release/portable
node apps/xeneon-edge/dashboard/pages-test.mjs
node apps/xeneon-edge/chat/ui-test.mjs
./apps/xeneon-edge/Test-Live.ps1 -MusicCommit (git rev-parse HEAD)
```

마지막 명령은 음악 설치본과 현재 커밋의 파일도 대조합니다. 페어링 키가 들어간 자리는 건너뛰며, 차이가 있으면 파일 이름과 성공 개수만 보고합니다. 설치나 자동 업데이트는 수행하지 않습니다.

## 1번 화면의 네이버 바로가기

홈 하단에서 **네이버**를 누르면 **일정 · 할 일 · 메모 · 메일** 네 가지가 나타납니다. 선택한 서비스가 Windows 기본 브라우저에서 열리며 로그인도 해당 브라우저에서 합니다. 닫기 버튼이나 바깥을 누르면 기존 화면으로 돌아갑니다.

홈 1.2.0은 네이버 계정 정보를 저장하거나 Google에 네이버 데이터를 복사하지 않습니다. 홈의 메일 수와 목록은 계속 Gmail 기준입니다. 제논엣지에서 습관을 기록하려면 기존 **오늘 습관**을 쓰면 됩니다. [네이버 습관 기능](https://help.naver.com/service/5620/contents/21510?lang=ko&osType=MOBILE)은 네이버 캘린더 모바일 앱에서 이용합니다.

## 1번 화면의 받은 메일

가운데 **받은 메일**에는 Gmail 받은편지함의 안 읽은 메일 수와 마지막 확인 시각이 표시됩니다. 전체 메일함의 안 읽은 메일 수나 화면에 보이는 목록 길이와 다를 수 있습니다.

- **받은 메일**을 누르면 오른쪽에서 최근 12통의 보낸 사람·제목·시각을 확인할 수 있습니다. **안 읽음**을 누르면 최근 12통보다 오래된 메일도 포함해 읽지 않은 메일부터 최대 12통을 보여 줍니다.
- 제목을 누르면 큰 글씨로 확인할 수 있습니다. 목록과 제목만 보는 동안 읽음 상태는 유지됩니다. **Gmail에서 열기**를 누르면 기본 브라우저에서 원문이 열리고 Gmail의 읽음 처리가 적용될 수 있습니다.
- 1번 화면을 보는 동안 5분 간격으로 확인하며, 목록 오른쪽 위에서 새로고침할 수 있습니다. 조회에 실패하면 수량은 ‘–’로 표시하고 기존 목록을 숨깁니다.
- 이 PC의 Codex에 연결된 Gmail과 일정의 Google 계정이 같아야 합니다. 계정을 대조한 후 받은편지함 통계와 메일 목록만 읽습니다. Google 일정·할 일의 기존 로그인 권한은 그대로 둡니다. 메일 본문·첨부파일을 열거나 메일을 변경하는 기능은 없습니다.
- 대시보드는 메일 머리글을 메모리에만 두고, 상태 파일에는 연결 상태만 기록합니다. 브라우저에서 원문을 열 때는 해당 브라우저의 방문 기록 설정이 적용됩니다. 앱 검증에는 실제 편지함 대신 모의 데이터를 사용합니다.

## 1번 화면의 Google 연동

오늘 할 일·일정·메모·습관을 한 Google 계정과 맞춥니다. 화면에서 바꾸면 약 3초 뒤에 보내고, 그 밖에는 5분마다 확인합니다. 연결이 끊기면 변경 사항을 이 PC에 보관했다가 다시 보냅니다.

| 항목 | Google에서 저장되는 곳 | 범위 |
| --- | --- | --- |
| 할 일 | Google 할 일. 새 항목은 기본 목록 | 추가, 체크, 이름 변경, 삭제 |
| 일정 | Google 캘린더의 기본 캘린더 | 추가, 이름·시각 변경, 삭제. 초대 손님이 있는 일정, 반복 일정, 종일 일정과 공휴일은 읽기 전용 |
| 메모 | Google 할 일의 ‘제논 메모’ 목록 | 추가, 수정, 삭제. Google에서 완료로 표시해도 화면에서 사라집니다. |
| 습관 | Google 할 일의 ‘제논 습관’ 목록 | 추가, 체크, 이름 변경, 삭제. 습관마다 할 일 하나가 날짜를 옮겨 갑니다. |

- Google Keep API는 기업 관리자용이므로 메모에 쓰지 않습니다. 습관의 반복 요일과 알림, 일정 알림, 메모 고정은 이 PC에만 저장합니다.
- 화면에서 직접 삭제한 항목만 Google에서 삭제합니다. 로컬 파일이 사라져도 Google 기록은 지우지 않습니다. 같은 메모를 양쪽에서 고치면 두 개로 남깁니다.
- 처음 맞추기 전에 `planner-v1.json`을 `planner-v1.before-google.json`으로 한 번 복사합니다. 연결 정보는 `google-links.json`에 있습니다. 로그인 정보는 `GoogleTasks`에 Windows 계정으로 암호화해 저장합니다. 모두 설치본의 `Briefing` 폴더에 있으며 Git에 추가하지 않습니다.

### 처음 연결하기

1번 화면 아래의 ‘Google 연결’을 누르고 안내 순서대로 진행합니다. 로컬 빌드에 지정한 Google Cloud 프로젝트만 사용할 수 있습니다.

1. **API 켜기**: Google Tasks API와 Google Calendar API를 사용 설정합니다.
2. **앱 등록**: 대상을 ‘외부’로 선택하고 본인 이메일을 입력합니다.
3. **앱 게시**: 브랜딩 페이지에 승인된 도메인, 홈페이지, 개인정보처리방침 주소를 저장해야 ‘앱 게시’ 버튼이 켜집니다. ‘테스트’ 상태에서는 7일마다 로그인이 만료됩니다.
4. **클라이언트**: ‘데스크톱 앱’ 클라이언트를 만들고 JSON을 저장합니다. JSON은 만든 직후에만 받을 수 있습니다.
5. ‘JSON 선택 후 연결’에서 저장한 파일을 고르고 브라우저에서 로그인합니다. 할 일과 캘린더 권한을 모두 허용합니다. 본인이 등록한 앱이므로 인증하지 않은 앱이라는 경고가 나올 수 있습니다. 4분 안에 마치지 않으면 ‘로그인’을 다시 누릅니다.

계정을 연결하기 전에는 일정만 기존 Codex 커넥터로 불러옵니다.

`Test-Sync.ps1`은 메모리에서 동작하는 모의 Google 서버로 동기화와 오류 복구를 검사합니다. 실제 계정에는 연결하지 않습니다.

## 3번 화면의 AI 작업 현황

왼쪽에서 Codex, Claude, Antigravity의 작업명과 프로젝트, 현재 단계와 경과 시간을 확인합니다. 약 3초마다 갱신하며 승인과 입력 대기를 먼저 표시합니다. 작업 중인 세션이 없을 때는 최근 기록에 날짜나 시각을 붙입니다. 새로 완료되거나 오류가 발생하면 패널 안에서 잠깐 알려 줍니다. 갱신이 12초 넘게 끊기면 이전 작업을 숨깁니다.

- ‘대화 열기’가 표시되면 카드 본문이나 목록의 작업을 눌러 해당 대화로 이동합니다. Codex 로컬 대화와 Claude Code의 데스크톱 세션이 대상입니다. 이름이나 폴더가 같아도 대화별로 구분합니다. 새 대화를 만들거나 질문을 보내지 않습니다.
- ‘작업’ 또는 ‘기록’을 누르면 진행 중인 작업과 최근 30일 내 기록 최대 8개를 봅니다. 다른 대화로 바로 이동할 수 있도록 목록을 유지하며 30초 동안 조작하지 않으면 닫습니다. 강조 표시는 마지막으로 선택한 행을 뜻합니다. 앱에서 따로 바꾼 탭은 추적하지 않습니다.
- Antigravity IDE와 데스크톱 대화 연결이 없는 세션은 ‘창 이동’ 또는 ‘앱 열기’를 사용합니다. 창이 여러 개면 작업명이나 프로젝트와 일치하는 창을 찾고, 구분되지 않으면 선택 목록을 엽니다. 명령줄에서 별도 에이전트를 실행하지 않습니다.
- Antigravity가 임시 실행 폴더를 기록하면 해당 폴더는 생략합니다. IDE 창이 하나이고 창 제목에서 작업 폴더를 확인할 수 있으면 대기 중인 카드에 ‘열린 폴더’로 표시합니다. ‘최근’은 실제 작업 기록을 가리킵니다.
- Codex는 로컬 세션 이벤트와 스레드의 별도 이름, Claude는 실행 중인 Code 세션과 데스크톱의 작업명, Antigravity는 로컬 작업 목록의 상태·제목·작업 공간을 사용합니다. 도구 종류가 명확할 때만 수정·테스트·빌드 등을 표시합니다. 이름이 없으면 본문으로 채우지 않습니다.
- 작업명과 프로젝트 폴더 이름은 이 PC의 화면에 공개됩니다. 대화 내용, 명령 인수, 계정 ID, 경로 전체는 표시하지 않습니다. 로컬 모니터의 `/activity/tasks`는 전용 헤더를 요구하며 승인 패널의 `/activity/data`는 집계만 반환합니다. 창 전환은 3번 화면의 전용 WebView에서만 처리합니다. 일반 브라우저로 열면 목록을 볼 수 있습니다.

모니터가 발급한 임시 키만 화면에 전달합니다. 대시보드는 선택 시 현재 사용자 전용 Windows 명명된 파이프에서 해당 앱과 키를 대조해 로컬 대화 ID를 확인합니다. 요청이 만료되면 목록을 갱신하고 다시 선택합니다. Windows의 등록된 앱에 대화 열기를 요청하며, 화면에서 보낸 URL이나 명령을 실행하지 않습니다.

모니터와 대시보드를 함께 빌드합니다. 아래 마지막 명령은 이 PC의 실제 작업 수와 제목 및 연결 유무만 출력합니다. 3번 화면에서 같은 프로젝트에 속한 Codex 대화 두 개를 번갈아 누릅니다. 각 대화의 본문이 표시되고 목록이 유지되는지, 새로고침 뒤에도 같은 행이 같은 대화를 여는지 확인합니다. 대화 ID와 계정 정보가 보이는 화면은 CI에 올리지 않습니다.

```powershell
dotnet run -c Release --project apps/xeneon-edge/monitor/checks/QuotaChecks.csproj
node apps/xeneon-edge/monitor/checks/activity-ui.mjs
dotnet run -c Release --project apps/xeneon-edge/monitor/checks/QuotaChecks.csproj -- --tasks
```

## 3번 화면의 AI 한도

가운데 카드의 숫자와 막대는 모두 **남은 비율**입니다. 주간과 5시간 한도가 있으면 같이 표시합니다. 카드를 누르면 모델별 사용량, 잔여율, 최근 확인 시각과 다시 확인 버튼이 나옵니다. 정기 초기화와 초기화권 만료는 별개이며 모두 한국 시간으로 표시합니다. 초기화권을 사용하거나 구매하는 기능은 없습니다.

| 공급자 | 확인 경로 |
| --- | --- |
| Codex | 이 PC의 Codex CLI에서 `account/rateLimits/read`로 잔여량과 사용 가능한 초기화권 정보를 읽습니다. 장수가 없으면 미확인으로 표시하며 응답에 명시된 0장과 구분합니다. |
| Claude Code | 그뚠뎃의 최근 한도 기록이나 상태줄을 먼저 읽습니다. 사용자가 이 PC에서 자동 확인을 켰고 최근 기록이 없으면 그뚠뎃의 읽기 전용 조회 모듈을 사용합니다. 동의 변경은 그뚠뎃에서만 가능합니다. |
| Gemini | Antigravity의 `agy usage --json`과 상태줄이 제공하는 남은 비율을 사용합니다. |

3번 화면이 열려 있을 때 조회 요청이 들어옵니다. 계정 확인은 기본 3분, Antigravity는 5분 간격입니다. 새로 확인은 중복 실행을 막고 요청 제한 응답을 받으면 간격을 늘립니다. 15분이 지난 측정치는 이전 값으로 표시하고, 6시간이 지났거나 해당 구간이 끝난 값은 숨깁니다. 만료한 초기화권을 임의로 차감하거나 새 구간을 100%로 채우지 않습니다.

아래 첫 두 명령은 격리 검사입니다. 마지막 명령만 이 PC에 연결한 공급자의 실제 한도와 초기화권 요약을 확인합니다. 인증 정보, 계정 ID, 초기화권 식별자와 원본 응답은 화면과 검사 출력에 포함하지 않습니다. 실계정 결과는 Git과 CI 로그에 남기지 않습니다.

```powershell
dotnet run -c Release --project apps/xeneon-edge/monitor/checks/QuotaChecks.csproj
node apps/xeneon-edge/monitor/checks/usage-ui.mjs
dotnet run -c Release --project apps/xeneon-edge/monitor/checks/QuotaChecks.csproj -- --live
```
