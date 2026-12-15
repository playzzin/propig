# 위젯 모양 설정과 되돌리기

위젯 관리의 **모양 설정**과 XL의 **위젯** 탭에서 원본 위젯을 고른다. 두 경로 모두 `WidgetSettingsPanel` 안에 현재 불투명도와 **다른 위젯에 적용**을 표시한다. 대상을 고르고 적용한 뒤 같은 패널의 **되돌리기**로 원래 설정을 복구한다. 적용 후 따로 바꾼 대상은 이전 값으로 덮어쓰지 않는다.

`HabitApp.WidgetAppearanceCopy`의 공통 서비스가 계정별 `WidgetLayoutStore`에서 한 번에 읽고 쓴다. 창 위치·크기·잠금·클릭 통과는 복사하지 않는다. 대기 중 흐리기를 켜면 마우스를 올렸을 때 흐리기는 해제된다. 고대비 상태와 배치 편집에서는 대기 효과를 적용하지 않는다.

간편형·기본형·상세형은 위젯이 제공하는 표시 항목에 따라 달라진다. 시스템 정보의 맞춤 보기와 메모 저장 상태 표시는 보호한다.

Windows Release에서 `--xl-widget-settings`로 두 경로의 실제 복사·저장·되돌리기를 검사한다. `--widget-catalog-comfort`는 동시 수정 보호, `--widget-chrome-polish`는 창 효과, `--widget-layout-presets`와 `--widget-placement-isolated`는 창 복원을 검사한다.
