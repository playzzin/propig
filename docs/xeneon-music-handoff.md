# XENEON EDGE 개인용 음악 위젯 인계

- 기준은 `origin/develop`의 `d55f455c`입니다. 9950X에서 `codex/9950x-xeneon-music` 작업 사본을 분리했습니다. 웹앱, Firebase, 계정, 기기 프로필, 기존 변경을 수정하지 않습니다.
- 통합 담당은 `apps/xeneon-music/`의 위젯과 빌드, 확장, Windows 연결 프로그램을 맡았습니다. QA 범위는 `scripts/verify-xeneon-music.cjs`와 이 문서입니다. 확장 프로그램의 재생 대상, 지연된 명령과 다중 프로필 충돌을 별도 검토했습니다.
- [설치 방법과 검증 명령](../apps/xeneon-music/README.md)에 따라 패키지를 재생성할 수 있습니다. 출력은 Git에서 제외된 `output/EdgeMusic`에 둡니다. 설치별 연결 키가 포함되므로 소스만 공유합니다.
- 공식 CLI 0.5.2의 validate와 package, Node 단위 테스트 4건, 오프라인 재생 화면의 명령 9종, 실제 Chromium 확장과 위젯·루프백 간 왕복, iCUE 미디어 대체 동작 모의 테스트, 화면 12종의 터치 영역과 프로젝트 ESLint를 확인했습니다. Windows 임시 시작프로그램 폴더에서 자동 시작 등록, 중복 실행 방지와 해제도 확인했습니다.
- 실제 기기 확인은 iCUE 5.54의 가져오기와 터치, 로그인된 Chrome의 YouTube Music 재생 및 목록 선택, 가사 사용 동의 후 실제 동기화 순서로 진행합니다. 비로그인 브라우저가 구독 안내로 이동해 이 부분은 테스트 화면으로 검증했습니다. 계정 상태와 YouTube Music의 화면 변경에 따라 사용 가능한 기능이 달라집니다. GitHub 웹 빌드는 기기 검증을 포함하지 않습니다.
