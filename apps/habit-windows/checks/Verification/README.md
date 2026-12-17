# 그뚠뎃과 그뚠 런처 검증용 실행본

두 실행 파일은 같은 WPF 화면과 저장 코드를 사용합니다. 새 계정이나 Store 설치가 필요하지 않습니다.
Windows 11 x64와 .NET 10 SDK가 있는 개발 PC에서 아래 명령을 `apps/habit-windows` 폴더에서 실행합니다.
게시 대상은 새 폴더로 지정하세요. 폴더를 통째로 복사하면 .NET을 별도로 설치하지 않고 실행할 수 있습니다.

```powershell
$out = Join-Path $env:TEMP ("Geuttun-" + [guid]::NewGuid().ToString("N"))
dotnet publish checks/Verification/Geuttun.Verify.csproj -c Release -r win-x64 --self-contained true -p:DebugSymbols=false -p:DebugType=None -o $out
if ($LASTEXITCODE) { throw "게시용 파일을 만들지 못했습니다." }
foreach ($exe in "Geuttun.Verify.exe","Geuttun.Launcher.Verify.exe") {
    $process = Start-Process -FilePath (Join-Path $out $exe) -ArgumentList "--self-check" -WindowStyle Hidden -PassThru -Wait
    if ($process.ExitCode) { throw "$exe 자체 검사 실패" }
}
```

## 실행 범위

- `Geuttun.Verify.exe`는 32키 홈을, `Geuttun.Launcher.Verify.exe`는 런처를 엽니다. 한 프로그램에서 두 창을 관리하며 다시 실행하면 기존 창으로 이동합니다.
- 제논엣지처럼 가로가 긴 화면에서 작업 표시줄과 창 제목을 뺀 높이가 작으면 도구가 키 오른쪽으로 옮겨집니다. F1로 사용법을 열고 Esc로 닫습니다. 키 폴더에서 사용법을 열어 둔 경우 오른쪽의 화면 목록을 아래로 스크롤하면 ‘실행 취소’가 보입니다.
- 연습 프로필은 검증본 번호별로 `%LOCALAPPDATA%\GeuttunVerification\20261217-r19`과 같은 별도 폴더에 저장합니다. 번호는 `Program.cs`의 `Revision`과 같습니다. 두 창 사이에서 키를 복사하는 동안 원본 창과 프로필을 유지해 주세요. 텍스트 편집에는 Windows의 일반 편집 명령이 적용됩니다.
- 연습 키로 이동, 편집, 타이머, 프로필 전환, 연결된 런처 열기를 확인할 수 있습니다. 앱·URL·시스템 명령 실행은 화면 안내로 대체합니다. 실행 중인 앱의 로그인 채널과 전역 노브 단축키를 사용하지 않습니다.
- 런처 기본 크기에서는 창이나 키를 키우지 않고 화살표를 누를 수 있는 범위를 넓혔습니다. 가로형·세로형에서는 상단 또는 왼쪽의 홑화살표로 프로필을, 반대편의 겹화살표로 페이지를 바꿉니다.
- 런처의 ‘넓게 · 터치’에서는 다섯 모양 모두 창에 맞춰 한 페이지의 바로가기 수를 조절합니다. 페이지 번호와 화살표로 남은 바로가기를 확인하세요. 화면을 바꿔도 원래 페이지 첫 버튼이 보이며 저장된 순서와 버튼 수는 그대로입니다.
- 런처 설정의 ‘프로필’에서 자동 전환과 백업 항목을 눌러 펼칩니다. 키보드로는 Tab으로 항목을 고르고 Enter로 열고 닫습니다. 노브의 전역 단축키 항목은 일반 앱에서만 표시합니다.
- 그뚠뎃이 프로필을 읽지 못하면 ‘다시 읽기’와 ‘백업 확인’으로 이동합니다. 파일 잠금이 풀린 뒤 ‘다시 읽기’를 누르면 저장된 배치로 돌아옵니다. 복구 검사는 임시 폴더에서만 `--deck-recovery`로 실행합니다.
- `--self-check`는 매번 새 임시 폴더를 사용합니다. 지정한 곳에 예제 화면만 남기려면 검사 전에 `GEUTTUN_VERIFY_CAPTURES` 환경 변수를 빈 캡처 폴더로 지정합니다.
- `--self-check-displays`는 자체 검사에 이어 모든 연결 화면에서 숨겨진 연습용 런처를 옮기고 재실행해 실제 픽셀 위치, 크기, 배율, 프로필을 확인합니다. 화면을 분리하거나 다른 앱 창을 옮기지 않습니다.

## 확인 순서

1. 그뚠뎃 홈에서 웹앱 2를 복사해 빈칸에 붙여 넣습니다. 복사한 키를 열고 홈 탭을 누른 뒤 Ctrl+Z로 복사본만 사라지는지 확인합니다. 첫 키로 런처를 엽니다.
2. 런처의 다음 프로필에서 Page Down을 누릅니다. 메모 버튼을 복사해 빈칸에 붙여넣고 Ctrl+Z와 Ctrl+Y를 확인합니다. Delete 확인창에서 취소하면 내용이 남아야 합니다. 런처를 닫고 다시 열면 프로필마다 마지막으로 넘긴 페이지가 보입니다.
3. F1으로 사용법, Ctrl+,로 런처 설정을 엽니다. 설정에서 배치와 크기를 바꾸고 창을 닫았다 다시 열어 확인합니다.
4. 런처 버튼이나 프로필을 그뚠뎃에 연결한 뒤 실행 취소 또는 다시 실행으로 연결 대상이 사라지는 경우에는 안내를 확인합니다. 연결을 직접 해제한 뒤 다시 시도할 수 있습니다.
   연결된 프로필에서 Delete를 누르면 그뚠뎃의 프로필 또는 키 위치가 표시됩니다. ‘목록으로’는 설정을 유지합니다. 연결을 해제한 다음 ‘다시 확인’을 눌러도 즉시 삭제되지 않습니다. 삭제 확인 화면에서 ‘취소’를 누르세요. 연결된 그룹을 다른 그룹에 합치려는 경우에도 원래 키가 그대로 남아야 합니다.
5. 저장 오류는 아래의 격리된 검사에서 재현합니다. 설치본의 설정 파일이나 계정 자료로 장애를 재현하지 않습니다.
6. 런처 버튼에서 F2를 눌러 항목을 편집합니다. 이름과 주소를 바꾼 뒤 하단의 **실행 취소**로 두 값을 함께 되돌리고 **다시 실행**으로 복원합니다. 그룹 이름을 쓰는 동안에는 Esc를 한 번 눌러 입력만 취소할 수 있습니다.
7. ‘넓게 · 터치’에서는 편집 창의 버튼도 커집니다. 짧은 화면에서 목록을 아래로 내려도 제목과 닫기 버튼이 목록을 덮지 않는지 확인합니다.
8. 런처 설정의 **버튼**에서 **휠로 버튼 선택**을 켭니다. 설정을 닫고 버튼 위에서 휠을 돌려 선택한 다음 7초 안에 가운데 버튼이나 Enter로 엽니다. Esc는 선택을 취소합니다. 연습용에서는 전역 단축키를 등록하지 않습니다.

## Windows 회귀 검사

```powershell
$project = "checks/WidgetChecks.csproj"
dotnet build $project -c Release
if ($LASTEXITCODE) { throw "검사 프로젝트 빌드 실패" }
dotnet run --project $project -c Release --no-build
if ($LASTEXITCODE) { throw "Windows 기본 검사 실패" }
foreach ($case in "--deck-benchmark","--deck-artwork-benchmark","--launcher-workload","--launcher-save-benchmark","--deck-lifecycle","--deck-transitions","--deck-usage","--xl-press-logic","--deck-recovery","--xl-artwork-compat","--launcher-ux","--launcher-touch","--launcher-share","--launcher-link","--launcher-freshness","--launcher-knob","--launcher-wheel","--deck-display","--launcher-devices") {
    dotnet run --project $project -c Release --no-build -- $case
    if ($LASTEXITCODE) { throw "$case 검사 실패" }
}
```

장시간 검사는 `PROPIG_SOAK_CYCLES`에 30초 단위의 반복 횟수를 설정하고 `--launcher-soak`을 실행합니다.
실제 XL과 N4가 함께 등록·연결된 PC에서는 `--mirabox-paired-readonly`로 양쪽 키 위치와 선택 기기를 대조할 수 있습니다. 이 검사는 직접 기기를 전환하지 않으며 장치 명령과 앱 실행을 차단합니다.
성능은 같은 PC에서 같은 검사 코드와 구성으로 순서를 바꿔가며 비교합니다. 그뚠뎃 측정 범위는 WPF 입력 처리와 레이아웃이며 런처는 모의 실행 후 버튼이 다시 활성화될 때까지입니다.
`--launcher-save-benchmark`는 4MiB의 알 수 없는 확장 필드를 포함한 연습 프로필로 이름 변경을 4번 예열하고 20번 측정합니다. 끝난 뒤 저장 번호, 마지막 이름, 확장 필드 전체를 확인합니다.
`--deck-recovery`는 파일 크기 한도와 1바이트 초과, 긴 로컬 경로에서 그뚠뎃·런처의 첫 저장과 재저장, 외부 교체 감지, 필수 백업 실패 시 원본 보존을 확인합니다. `--launcher-knob`는 배치 5종에서 20회씩 연속으로 돌릴 때 선택 안내 창이 하나만 유지되는지 검사합니다.
`--launcher-wheel`은 연습용과 일반 화면의 휠 설정, 방향 전환, 방향키 이동, 반복 입력, Esc와 Enter, 7초 뒤의 선택 해제를 검사합니다. 기존 설정에서는 사용자 변경 전까지 이전 노브 사용 여부를 따릅니다.
`--xl-press-logic`과 `--launcher-wheel`은 실행이 끝난 직후에도 같은 링크가 Windows 더블 클릭 시간 안에 두 번 열리지 않는지 확인합니다. 같은 버튼의 주소를 바꾸면 새 대상은 즉시 열려야 합니다. 두 번 누르기에 따로 지정한 동작과 연속 오디오 입력도 확인합니다.
이 결과로 실제 앱의 시작 지연, 손가락 터치 정확도, USB 재연결, KVM 전환, Store 업데이트 보존을 판정할 수 없습니다. 해당 항목은 실기기와 별도 시험 계정에서 확인해야 합니다.
