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
node --test "$edge/music/test.mjs" scripts/verify-edge-music-install.test.mjs
```

음악 위젯 패키징은 [Edge Music 안내](../apps/xeneon-edge/music/README.md)를 따릅니다. 검증 시에는 새 임시 폴더를 지정합니다. 빌드 과정에서 생성한 연결 키와 패키지를 Git이나 CI 산출물로 올리지 않습니다. 과거 버전과 대조하는 선택적 테스트는 예전 로컬 Git 이력을 필요로 합니다.

## 9950X 전용 빌드

원래 PC의 백업에 들어 있는 `Restore-Profile.ps1 -Checkout <저장소 경로>`는 같은 Windows 계정으로만 사용할 수 있습니다. 이 도구는 기존 파일을 덮어쓰지 않고 무시되는 `dashboard/.local`에 전용 입력 4개만 복원합니다. 해당 폴더가 준비돼 있으면 복원 단계를 건너뜁니다.

```powershell
dotnet build apps/xeneon-edge/dashboard -c Release -p:UseLocalProfile=true -o output/xeneon/local
```

개인 빌드에는 기존 지역과 연결 정보가 포함됩니다. 이 빌드는 로컬 검증용입니다. 이 명령은 자동 시작 경로를 바꾸거나 실행 중인 프로그램을 교체하지 않습니다.

## 확인 순서

1. Chromium 실행 파일을 `EDGE_TEST_CHROMIUM`으로 지정하고 `playwright-core`가 설치된 환경에서 아래의 화면 테스트를 실행합니다. 로컬 빌드 확인 시 마지막 경로 요소를 `local`로 바꿉니다.
2. 실제 기기에서 `Test-Live.ps1`을 실행해 표시 해상도, 화면과 채팅 창의 일치, PC 샘플, 네트워크, 패널 6개, 음악 응답 갱신을 확인합니다. 온도 센서가 값을 주지 않으면 해당 값은 비어 있습니다. 이 명령은 현재 화면만 검사합니다.
3. 1~10번 각 화면을 눌러 실제 콘텐츠를 확인합니다. 2번에서 채팅 창이 보이고 다른 페이지에서는 사라지는지, 4번에서 음악 컨트롤, 5·6번에서 패널과 수치, 7번에서 앨범, 8번에서 로컬 연결, 9·10번에서 메모와 세계 시계가 보이는지 확인합니다. 시작한 화면으로 복귀합니다.
4. 미라박스의 실제 키를 확인할 때는 다른 앱의 단축키에 영향을 줄 수 있으므로 기존 키 매핑을 먼저 확인합니다. 대시보드의 `--check-layout`은 실제 키 입력 없이 장면 순환과 프로필을 검사합니다. 이 명령은 실행 파일의 상위 폴더에 `units.json`과 `selected.json`이 필요하며 결과를 같은 폴더의 `check-layout.json`에 저장하므로 별도 검증 폴더를 사용합니다.

```powershell
node apps/xeneon-edge/home/ui-test.mjs apps/xeneon-edge/dashboard/obj/surface/Release/portable
node apps/xeneon-edge/chat/ui-test.mjs
./apps/xeneon-edge/Test-Live.ps1 -MusicCommit (git rev-parse HEAD)
```

마지막 명령은 음악 설치본과 현재 커밋의 파일도 대조합니다. 페어링 키가 들어간 자리는 건너뛰며, 차이가 있으면 파일 이름과 성공 개수만 보고합니다. 설치나 자동 업데이트는 수행하지 않습니다.
