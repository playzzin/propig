#!/usr/bin/env bash
set -euo pipefail

if [[ $# != 2 || ! -f "$1" || ! -f "$2" ]]; then
  echo "Usage: $0 <app-debug.apk> <app-debug-androidTest.apk>" >&2
  exit 2
fi

device=(adb -e)
if [[ -n "${ANDROID_SERIAL:-}" ]]; then device=(adb -s "$ANDROID_SERIAL"); fi
if [[ "$("${device[@]}" shell getprop ro.kernel.qemu | tr -d '\r')" != 1 &&
      "$("${device[@]}" shell getprop ro.boot.qemu | tr -d '\r')" != 1 ]]; then
  echo 'A booted Android emulator is required for the widget host test.' >&2
  exit 1
fi

package=com.propig.app
"${device[@]}" install -r -t "$1"
"${device[@]}" install -r -t "$2"
"${device[@]}" shell am start -W -n "$package/.MainActivity"
# Start the widget-host test with its own empty activity stack on this emulator.
"${device[@]}" shell am force-stop "$package"

# The test uses a real AppWidgetHost in the instrumented app on a disposable emulator.
user_id=$("${device[@]}" shell am get-current-user | tr -d '\r')
"${device[@]}" shell appwidget grantbind --package "$package" --user "$user_id"
hour_format=$("${device[@]}" shell settings get system time_12_24 | tr -d '\r')
restore() {
  "${device[@]}" shell cmd uimode night no >/dev/null 2>&1
  if [[ $hour_format == 12 || $hour_format == 24 ]]; then
    "${device[@]}" shell settings put system time_12_24 "$hour_format" >/dev/null 2>&1
  else
    "${device[@]}" shell settings delete system time_12_24 >/dev/null 2>&1
  fi
  "${device[@]}" shell appwidget revokebind --package "$package" --user "$user_id"
}
trap restore EXIT

run_test() {
  local method=$1 theme=$2 expected=$3 hours=${4:-12} result
  result=$("${device[@]}" shell am instrument -w -e theme "$theme" -e hours "$hours" \
    -e class "$package.GeuttunWidgetHostTest#$method" \
    "$package.test/androidx.test.runner.AndroidJUnitRunner" | tr -d '\r')
  echo "$result"
  # am instrument can return zero even when the test failed or never ran.
  grep -Fxq "$expected" <<< "$result"
}

# TEMPORARY (remove before merge): measure the push refresh test in the order CI runs it (after the two tap tests),
# alternating the keyboard mode the emulator boots in (touch=false, the old host) and touch mode (the fix).
rounds=${PUSH_REFRESH_ROUNDS:-30}
declare -A runs=([false]=0 [true]=0) failed=([false]=0 [true]=0)
for ((i = 1; i <= rounds; i++)); do
  for touch in false true; do
    for method in keepsLegacyProvidersAndHandlesTaps retiredHabitWidgetShowsTheNoticeAndOpensTheTracker pushRefreshesOnlyTheNamedScopes; do
      out=$("${device[@]}" shell am instrument -w -e theme light -e touch "$touch" \
        -e class "$package.GeuttunWidgetHostTest#$method" \
        "$package.test/androidx.test.runner.AndroidJUnitRunner" | tr -d '\r')
      grep -F 'lock screen' <<< "$out" || true
      if [[ $method == pushRefreshesOnlyTheNamedScopes ]]; then runs[$touch]=$((runs[$touch] + 1)); fi
      if ! grep -Fxq 'OK (1 test)' <<< "$out"; then
        if [[ $method == pushRefreshesOnlyTheNamedScopes ]]; then failed[$touch]=$((failed[$touch] + 1)); fi
        echo "round $i touch=$touch $method: FAIL"
        grep -m1 'AssertionError' <<< "$out" || true
      fi
    done
  done
  echo "round $i/$rounds done"
done
echo "PUSH_REFRESH_SEQUENCE_RESULT touch=false runs=${runs[false]} failed=${failed[false]}"
echo "PUSH_REFRESH_SEQUENCE_RESULT touch=true runs=${runs[true]} failed=${failed[true]}"
exit 0

# Five Glance widgets: 1.1 provider names, a tap that reaches the write queue, opening the dashboard.
run_test keepsLegacyProvidersAndHandlesTaps light 'OK (1 test)'
# The retired 오늘 습관: still registered, hidden from the picker, a placed copy shows the notice and opens the tracker.
run_test retiredHabitWidgetShowsTheNoticeAndOpensTheTracker light 'OK (1 test)'
# A widget refresh push (data message) re-reads only the scopes it names.
run_test pushRefreshesOnlyTheNamedScopes light 'OK (1 test)'

# Every widget at 2x1, 2x2, 4x2 and 4x4 in light and dark mode, plus the retired 오늘 습관 notice. Screenshots go to $shots.
shots=${ANDROID_WIDGET_SHOTS:-android/app/build/outputs/widget-shots}
# Saved in the debuggable test build's private files; read back with run-as (Android 11 hides Android/data).
mkdir -p "$shots"
"${device[@]}" shell run-as "$package" rm -rf files/widget-shots
for theme in light dark; do
  if [[ $theme == dark ]]; then "${device[@]}" shell cmd uimode night yes; else "${device[@]}" shell cmd uimode night no; fi
  "${device[@]}" shell am force-stop "$package"
  sleep 2
  run_test capturesEveryWidgetAtEverySize "$theme" 'OK (1 test)'
  # 관심 종목 with mock quotes: push `market` re-reads the list only, then its state screens (market-*).
  run_test marketShowsSnapshotStatesAndPush "$theme" 'OK (1 test)'
  # 관심 종목 on a weekday KRX closure (추석): 휴장 instead of 장 마감 at every size (market-holiday-*).
  run_test marketShowsHolidayAtEverySize "$theme" 'OK (1 test)'
  # 그뚠 공통 규칙의 상태: 메모 저장 대기(반영 중), 할 일·요약 오프라인(확인 필요) at 2x1 and 4x2 (status-*).
  run_test capturesStatusAtSmallAndWide "$theme" 'OK (1 test)'
done

# The clock in 12- and 24-hour mode: hour and minute digits must be visible at every size (12h-clock-*, 24h-clock-*).
"${device[@]}" shell cmd uimode night no
for hours in 12 24; do
  "${device[@]}" shell settings put system time_12_24 "$hours"
  "${device[@]}" shell am force-stop "$package"
  sleep 2
  run_test clockShowsTheTimeInEveryHourFormat light 'OK (1 test)' "$hours"
done

"${device[@]}" exec-out run-as "$package" tar -cf - -C files widget-shots | tar -xf - -C "$shots" --strip-components=1
count=$(find "$shots" -name '*.png' | wc -l)
echo "Captured $count widget screenshots in $shots"
# 5 widgets x 4 sizes x light/dark (40), the retired 오늘 습관 notice x 4 sizes x light/dark (8),
# the clock x 4 sizes in 12/24-hour (8), 7 관심 종목 states x light/dark (14), 3 status states x 2 sizes x light/dark (12),
# 관심 종목 휴장 x 4 sizes x light/dark (8).
[[ $count -ge 90 ]]
