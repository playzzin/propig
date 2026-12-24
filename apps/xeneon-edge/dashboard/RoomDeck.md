# 10번 우리 집 도면

개인 배치를 프로그램 바깥의 데이터 폴더에 보관합니다. 도면을 읽지 못하면 기존 우리 집 화면을 사용합니다. PC의 주 모니터에서 같은 도면을 보려면 ‘PC에서 열기’를 누르거나 XeneonDashboard.exe --roomdesk를 실행합니다. 창이 이미 떠 있으면 해당 창을 앞으로 가져옵니다. 도면을 연 것만으로 화면 공유, 마이크 입력, 기기 명령이 실행되지 않습니다.

## 로컬 자료 형식

- RoomMap/plan.json에는 version 1, name, furniture 문자열 목록, zones, views를 둡니다. zones의 key는 desk, window, tv, water, vacuum, bath를 한 번씩 사용합니다. 각 공간은 title과 items를 가지며, 각 기기는 name, info, status 문자열을 가집니다. 등록 정보는 실제 센서 상태와 구분해 표시합니다.
- 0.png는 기본 3D 시점, 1.png는 평면 시점입니다. 2.png부터는 회전 순서대로 렌더링한 투명 PNG입니다. 각 시점은 같은 번호의 views 원소와 대응하며, pins에 여섯 공간의 key, 중심 좌표 x와 y를 0~100 백분율로 담습니다. 내보내는 이미지 크기는 1780×726을 기준으로 합니다.
- 선택 사항인 RoomMap/sensors.json에는 temperature, humidity, motion에 Home Assistant 엔티티 ID를, leftName과 rightName에 서로 다른 커튼 표시 이름을 지정합니다. 동일한 이름이 두 번 발견되면 위치를 표시하지 않습니다.
- ‘센서 연결’에서 사용자가 홈어시스턴트에 직접 로그인합니다. 인증은 로컬 콜백과 Windows 계정별 보호 저장소를 사용합니다. 실내 환경과 커튼 위치는 읽기 전용으로 조회하며 15초 이상 지난 값은 숨깁니다. 실제 커튼 명령은 기존 Home Assistant 화면을 통해 처리합니다.
- 화면에는 설치된 기기의 제어 버튼만 노출하거나 해당 기능을 비활성화합니다. TV 전원 확인, X1 명령 중복 방지, 정수기 갱신 시각과 같은 기존 동작은 유지합니다. 별도 PC 음성 대기 프로그램은 선택 사항입니다.

## 검증

저장소 루트에서 node scripts/verify-xeneon-room.mjs, node scripts/verify-xeneon-iot.mjs 및 dotnet run --project apps/xeneon-edge/purifier-tests -c Release를 실행합니다. 화면 검사는 격리된 예제 데이터를 사용하고 외부 요청을 차단합니다. 실제 배치로 확인할 때는 개발 PC에만 보관한 자료를 사용합니다.
