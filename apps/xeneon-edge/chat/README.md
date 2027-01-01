# Edge Chat 1.1.0

XENEON EDGE 대시보드 왼쪽의 **2번**을 선택하면 왼쪽에 8개 바로가기, 오른쪽에 최근 알림이 보입니다. 앱과 알림을 누르면 해당 PC 앱 또는 기본 브라우저가 열립니다. 채팅 입력과 전송, 로그인은 해당 서비스에서 직접 합니다.

## 어디로 열리나요?

| 타일 | 기본 동작 |
| --- | --- |
| 카카오톡, 피클 | 이 PC에 등록된 Windows 앱 실행 |
| 슬랙, 텔레그램 | Windows 앱 실행. 실행 요청 자체가 실패하면 [Slack](https://app.slack.com/client) 또는 [Telegram Web](https://web.telegram.org/k/) 열기 |
| 뮤즈 | [Meta Muse](https://muse.ai/) 웹 열기 |
| 클로드 듀엣 | [Claude Duet](https://claude.ai/duet) 웹으로 직접 이동. [공식 사용 안내](https://support.claude.com/en/articles/17631495-get-started-with-claude-duet) |
| 닷츠 | [ChatGPT Dots](https://chatgpt.com/dots) 웹 열기 |
| 그록봇 | 지원하는 시작 메뉴에 Grok Bot 바로가기가 있으면 PC 앱을 엽니다. 없으면 [공식 사이트](https://x.ai/bot)를 엽니다. 앱은 자동으로 설치하지 않습니다. |

기본 브라우저와 PC 앱의 기존 로그인 상태를 이용합니다. 서비스에서 로그인을 다시 요청할 수 있습니다. 이 버전은 채팅 사이트를 내장하지 않으며 웹에서 전용 앱으로 로그인 정보를 옮기지 않습니다. 이전 버전의 웹 프로필은 보존합니다. 예전 두잇 타일의 자리는 클로드 듀엣이 이어받고 이전에 입력한 주소는 사용하지 않습니다.

## 알림과 설정

- 오른쪽에는 Windows 알림 센터에 남은 해당 앱 알림 중 **최근 24시간, 최대 20건**을 표시합니다. 새 알림이 먼저 오고 같은 앱의 알림 여러 건도 각각 표시됩니다. 5건 이상은 손으로 스크롤할 수 있습니다.
- 기본은 내용 숨김입니다. **내용 보기**를 누르면 알림 제목과 본문 일부를 표시합니다. 45초 뒤, 앱을 열 때, 페이지를 떠날 때, 화면을 잠글 때 다시 가립니다.
- 알림은 서비스 바로가기입니다. 특정 대화방이 열리거나 해당 메시지가 읽음 처리되는 것을 보장하지 않습니다. Windows에 앱 이름이나 앱 ID가 전달되지 않는 알림, 일반 브라우저 명의로만 온 알림, 앱 안에만 있는 메시지는 집계할 수 없습니다. Claude 데스크톱 알림은 듀엣 바로가기에 연결되므로 다른 Claude 작업 알림도 포함될 수 있습니다.
- **연결 설정**에서 Windows 알림을 켜고 끄거나, 앱 두 개의 자리를 바꾸거나, 이번 실행 중 보이는 알림만 비울 수 있습니다. Windows 알림을 삭제하지 않습니다.
- **기존 2페이지**를 누르면 원래 2번 페이지를 쓸 수 있습니다. 다른 페이지를 다녀오면 다시 채팅이 표시됩니다. 트레이 메뉴에서 기존 페이지 유지, 채팅 다시 표시, 종료도 선택할 수 있습니다.

## 설치와 확인

Windows 11 x64, .NET 10 Desktop Runtime, WebView2 Runtime 및 이 PC의 XeneonDashboard 구성을 사용합니다. WebView2는 파일에 포함된 로컬 보드만 렌더링합니다. 빌드는 .NET 10 SDK와 PowerShell 7을 사용합니다. 저장소 루트에서 실행합니다.

~~~powershell
./apps/xeneon-edge/chat/install.ps1 -VerifyOnly
./apps/xeneon-edge/chat/install.ps1 -EnableNotifications -AutoStart -Start
./apps/xeneon-edge/chat/layer-test.ps1
~~~

두 번째 명령은 최초 설치 예시입니다. 기존 1.0.x가 실행 중이고 시작프로그램에 연결된 경우에는 `./apps/xeneon-edge/chat/install.ps1 -AutoStart`만 실행하면 열려 있는 창과 설정을 유지한 채 다음 Windows 로그인부터 새 버전을 사용합니다. 동일한 버전을 덮어쓰지 않습니다. 기존 설정과 시작프로그램 바로가기가 있으면 먼저 백업합니다. Windows 알림 권한 자체가 차단된 경우 앱이 임의로 바꾸지 않습니다.

- 사용자 앱은 %LOCALAPPDATA%\XeneonChat\App-1.1.0에, 설정과 상태 파일은 그 상위 폴더에 있습니다. 상태에는 버전, 표시 상태, 연결 상태, 알림 수와 가림 여부만 기록합니다. 알림 본문을 파일에 쓰지 않습니다.
- XENEON EDGE 한 대와 전체 화면 대시보드 2번이 일치할 때만 표시합니다. 왼쪽 탐색 영역 92px은 대시보드가 계속 사용합니다.
- 현재 사용자 시작프로그램의 Edge Chat 바로가기로 로그인 때 시작됩니다. 자동 실행을 해제하려면 이 바로가기만 제거합니다. 트레이에서 Edge Chat을 종료하면 원래 대시보드가 그대로 보입니다.
