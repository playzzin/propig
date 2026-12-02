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
trap '"${device[@]}" shell appwidget revokebind --package "$package" --user "$user_id"' EXIT

run_test() {
  local method=$1 theme=$2 expected=$3 result
  result=$("${device[@]}" shell am instrument -w -e theme "$theme" \
    -e class "$package.GeuttunWidgetHostTest#$method" \
    "$package.test/androidx.test.runner.AndroidJUnitRunner" | tr -d '\r')
  echo "$result"
  # am instrument can return zero even when the test failed or never ran.
  grep -Fxq "$expected" <<< "$result"
}

# Five Glance widgets: 1.1 provider names, a tap that reaches the write queue, opening the dashboard.
run_test keepsLegacyProvidersAndHandlesTaps light 'OK (1 test)'
# A widget refresh push (data message) re-reads only the scopes it names.
run_test pushRefreshesOnlyTheNamedScopes light 'OK (1 test)'

# Every widget at 2x1, 2x2, 4x2 and 4x4 in light and dark mode. Screenshots go to $shots.
shots=${ANDROID_WIDGET_SHOTS:-android/app/build/outputs/widget-shots}
# Saved in the debuggable test build's private files; read back with run-as (Android 11 hides Android/data).
mkdir -p "$shots"
"${device[@]}" shell run-as "$package" rm -rf files/widget-shots
trap '"${device[@]}" shell cmd uimode night no >/dev/null 2>&1; "${device[@]}" shell appwidget revokebind --package "$package" --user "$user_id"' EXIT
for theme in light dark; do
  if [[ $theme == dark ]]; then "${device[@]}" shell cmd uimode night yes; else "${device[@]}" shell cmd uimode night no; fi
  "${device[@]}" shell am force-stop "$package"
  sleep 2
  run_test capturesEveryWidgetAtEverySize "$theme" 'OK (1 test)'
done
"${device[@]}" exec-out run-as "$package" tar -cf - -C files widget-shots | tar -xf - -C "$shots" --strip-components=1
count=$(find "$shots" -name '*.png' | wc -l)
echo "Captured $count widget screenshots in $shots"
[[ $count -ge 40 ]]
