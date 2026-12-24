# 제논엣지 위젯

그뚠뎃·그뚠앱·그뚠웹과 같은 저장소에서 XENEON EDGE용 Windows 구성 요소를 관리합니다. 대시보드 해상도는 2560×720입니다.

| 수정할 곳 | 담당 기능 |
| --- | --- |
| [dashboard](dashboard) | 화면 감지와 복귀, 10개 페이지, 5번 웹앱, 앨범, 현황판, 메모, 10번 우리 집·세계 시계 |
| [home](home) | 1번 홈의 시계·날씨·일정·습관·할 일·메모·[받은 메일](../../docs/xeneon-edge.md#1번-화면의-받은-메일), [Google 연동](../../docs/xeneon-edge.md#1번-화면의-google-연동)과 터치 키보드 |
| [chat](chat/README.md) | 6번에서만 표시하는 Edge Chat 보조 창 |
| [music](music/README.md) | 4번 Edge Music, iCUE 위젯, Chrome 확장, 로컬 연결 프로그램 |
| [monitor](monitor) | 2·3번의 작업 상태, 사용량, CPU·GPU·메모리·디스크 |
| [panels](panels) | 2·3번의 승인 대기, 네트워크, 드라이브와 오디오 |
| [mirabox](mirabox) | 기존 이전·다음 키에 연결하는 Windows 실행 파일 |
| [widget-core](../../packages/widget-core/WindowsSensors.props) | 그뚠뎃과 같은 센서 소스 3개를 모니터 빌드에 연결 |

## 지금 실행 중인 위젯 확인

9950X에서 페이지 전환을 마친 뒤 PowerShell 7로 실행합니다. 아래 명령은 앱을 열거나 닫지 않고, 네트워크 설정·재생·볼륨·계정·페이지를 변경하지 않습니다.

```powershell
./apps/xeneon-edge/Test-Live.ps1
```

기존 설치본을 그대로 사용합니다. 이 폴더를 시작 프로그램으로 지정하지 마세요. 새 PC에서 별도 빌드가 필요하면 [개발 및 검증 안내](../../docs/xeneon-edge.md)를 먼저 확인하세요.
