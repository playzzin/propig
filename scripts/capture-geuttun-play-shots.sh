#!/usr/bin/env bash
# Google Play phone screenshots of 그뚠앱 (docs/store/geuttun-app-play-listing.md §2), raw device captures.
# Runs GeuttunPlayShotsTest once per scene on a disposable emulator (Pixel profile, 1080×1920) with fixture data:
# ko-KR, Asia/Seoul, the clock set to the scene time, SystemUI demo mode (fixed clock, full battery and signal, no
# notifications), keyboard off. scripts/geuttun-play-graphics.mjs then adds the captions.
# Network: the emulator is cut off (airplane mode, Wi-Fi and mobile data off) before the app is installed, and the
# capture stops unless that is verified: no active network and no outside connection. The check is proven first:
# while the network is still on it must fail (stop), otherwise the script exits. The capture build also carries a
# demo Firebase project only (scripts/use-demo-android-firebase.mjs), so even an open network reaches no production.
# Usage: capture-geuttun-play-shots.sh <app-debug.apk> <app-debug-androidTest.apk> <out-dir>
set -euo pipefail

if [[ $# != 3 || ! -f "$1" || ! -f "$2" ]]; then
  echo "Usage: $0 <app-debug.apk> <app-debug-androidTest.apk> <out-dir>" >&2
  exit 2
fi
out=$3
mkdir -p "$out"

device=(adb -e)
if [[ -n "${ANDROID_SERIAL:-}" ]]; then device=(adb -s "$ANDROID_SERIAL"); fi
shell() { "${device[@]}" shell "$@" | tr -d '\r'; }
if [[ "$(shell getprop ro.kernel.qemu)" != 1 && "$(shell getprop ro.boot.qemu)" != 1 ]]; then
  echo 'A booted Android emulator is required (the clock and locale are changed).' >&2
  exit 1
fi

wait_boot() {
  "${device[@]}" wait-for-device
  for _ in $(seq 1 120); do
    [[ "$(shell getprop sys.boot_completed)" == 1 ]] && return 0
    sleep 2
  done
  echo 'The emulator did not finish booting.' >&2
  return 1
}

# Setting the clock needs root (the default system image allows it).
"${device[@]}" root >/dev/null
wait_boot

# Korean locale and Seoul time zone. The emulator options set both; set them here if they did not take.
if [[ "$(shell getprop persist.sys.locale)" != ko-KR || "$(shell getprop persist.sys.timezone)" != Asia/Seoul ]]; then
  shell setprop persist.sys.locale ko-KR
  shell setprop persist.sys.timezone Asia/Seoul
  "${device[@]}" reboot
  wait_boot
  "${device[@]}" root >/dev/null
  wait_boot
fi
[[ "$(shell getprop persist.sys.locale)" == ko-KR ]] || { echo 'Locale is not ko-KR' >&2; exit 1; }
[[ "$(shell getprop persist.sys.timezone)" == Asia/Seoul ]] || { echo 'Time zone is not Asia/Seoul' >&2; exit 1; }

# --- Network ------------------------------------------------------------------------------------------------
# scripts/test-capture-geuttun-play-network.sh runs this part against a fake adb (fewer, shorter waits).
net_tries=${GEUTTUN_PLAY_NET_TRIES:-15}
net_sleep=${GEUTTUN_PLAY_NET_SLEEP:-2}
# True when the device can open a TCP connection to a public address (Google and Cloudflare DNS, no app involved).
reaches_outside() {
  local target
  for target in '8.8.8.8 53' '1.1.1.1 443'; do
    if "${device[@]}" shell "toybox nc -w 5 $target </dev/null >/dev/null 2>&1"; then return 0; fi
  done
  return 1
}
# Succeeds only when the device has no active network and cannot reach outside.
offline() {
  local active
  active=$(shell dumpsys connectivity | grep -m1 'Active default network:' || true)
  if [[ "$active" != *'Active default network: none'* ]]; then
    echo "network check: $active" >&2
    return 1
  fi
  if reaches_outside; then
    echo 'network check: an outside address answered' >&2
    return 1
  fi
}
require_offline() {
  local _
  for _ in $(seq 1 "$net_tries"); do offline 2>/dev/null && { echo "network check ($1): offline"; return 0; }; sleep "$net_sleep"; done
  offline || true
  echo "Stopping: the emulator is not verifiably offline ($1)." >&2
  exit 1
}

# Prove the check first: with the network still on, it must report online, or it could not catch a leak.
for _ in $(seq 1 "$((net_tries * 2))"); do reaches_outside && break; sleep "$net_sleep"; done
if offline 2>/dev/null; then
  echo 'Stopping: the offline check passes while the network is on, so it cannot be trusted.' >&2
  exit 1
fi
echo 'network check (control): online before blocking, as expected'

# Airplane mode: the connectivity shell command where it works, else the setting and its broadcast (root).
# Either way the offline check below decides.
if ! shell cmd connectivity airplane-mode enable; then
  shell settings put global airplane_mode_on 1
  shell am broadcast -a android.intent.action.AIRPLANE_MODE --ez state true >/dev/null
fi
shell svc wifi disable
shell svc data disable
require_offline 'before install'

package=com.propig.app
"${device[@]}" install -r -t "$1"
"${device[@]}" install -r -t "$2"

# Steady screens: no animations, no network time, no keyboard, the locale's 12-hour clock.
shell settings put global auto_time 0
shell settings put global window_animation_scale 0
shell settings put global transition_animation_scale 0
shell settings put global animator_duration_scale 0
shell settings delete system time_12_24 >/dev/null || true
for ime in $(shell ime list -a -s); do shell ime disable "$ime" >/dev/null 2>&1 || true; done
shell settings put secure show_ime_with_hard_keyboard 0
# Gesture navigation (a thin handle instead of three buttons), when the image has the overlay.
shell cmd overlay enable-exclusive --category com.android.internal.systemui.navbar.gestural >/dev/null 2>&1 || true

user_id=$(shell am get-current-user)
shell appwidget grantbind --package "$package" --user "$user_id"

demo() { shell am broadcast -a com.android.systemui.demo -e command "$@" >/dev/null; }
shell settings put global sysui_demo_allowed 1
demo enter
demo battery -e level 100 -e plugged false
demo network -e wifi show -e level 4 -e fully true
# The device is in airplane mode; the demo status bar still shows full Wi-Fi and signal (Play asks for full icons).
demo network -e airplane hide
demo network -e sims 1
demo network -e mobile show -e datatype none -e level 4 -e fully true
demo notifications -e visible false
# SystemUI hides the system notifications (USB debugging, no network) a moment after the command.
sleep 5

restore() {
  demo exit || true
  shell cmd uimode night no >/dev/null 2>&1 || true
  shell appwidget revokebind --package "$package" --user "$user_id" >/dev/null 2>&1 || true
}
trap restore EXIT

shell run-as "$package" rm -rf files/play-shots
require_offline 'before the scenes'

# scene, local time (Asia/Seoul, Saturday 2026-12-05), night mode. The clock widgets must show this time.
scenes=(
  'home-light 09:41 no'
  'home-dark 21:41 yes'
  'summary 09:41 no'
  'memo-input 09:41 no'
  'clock 09:41 no'
  'market 09:41 no'
  'widget-settings 09:41 no'
)
for line in "${scenes[@]}"; do
  read -r scene time night <<< "$line"
  shell cmd uimode night "$night" >/dev/null
  shell am force-stop "$package"
  sleep 2
  hh=${time%:*}; mm=${time#*:}
  now=$(date -d "2026-12-05T${time}:00+09:00" +%s%3N)
  # toybox date: MMDDhhmmCCYY.ss in the device time zone.
  shell date "1205${hh}${mm}2026.00" >/dev/null
  demo clock -e hhmm "${hh}${mm}"
  demo notifications -e visible false
  result=$(shell am instrument -w -e scene "$scene" -e now "$now" -e clock "$((10#$hh % 12 == 0 ? 12 : 10#$hh % 12)):${mm}" \
    -e class "$package.GeuttunPlayShotsTest#capturesPlayScene" "$package.test/androidx.test.runner.AndroidJUnitRunner")
  echo "$scene: $result"
  # am instrument can return zero even when the test failed or never ran.
  grep -Fxq 'OK (1 test)' <<< "$result"
  # Anything posted to the shade would show as a status bar icon; list it so a stray icon can be traced.
  shell dumpsys notification --noredact | grep -E '^ +NotificationRecord' || true
done

require_offline 'after the scenes'

"${device[@]}" exec-out run-as "$package" tar -cf - -C files play-shots | tar -xf - -C "$out" --strip-components=1
count=$(find "$out" -maxdepth 1 -name '*.png' | wc -l)
echo "Captured $count files in $out"
for scene_line in "${scenes[@]}"; do
  scene=${scene_line%% *}
  [[ -s "$out/$scene.png" ]] || { echo "Missing $scene.png" >&2; exit 1; }
done
