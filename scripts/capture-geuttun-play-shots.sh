#!/usr/bin/env bash
# Google Play phone screenshots of 그뚠앱 (docs/store/geuttun-app-play-listing.md §2), raw device captures.
# Runs GeuttunPlayShotsTest once per scene on a disposable emulator (Pixel profile, 1080×1920) with fixture data:
# ko-KR, Asia/Seoul, the clock set to the scene time, SystemUI demo mode (fixed clock, full battery and signal, no
# notifications), keyboard off. scripts/geuttun-play-graphics.mjs then adds the captions.
# Network: the emulator is cut off (Wi-Fi and mobile data off) before the app is installed, and the
# capture stops unless that is verified: no active network and no outside connection. The check is proven first:
# while the network is still on it must fail (stop), otherwise the script exits. The capture build also carries a
# demo Firebase project and a local WebView only (scripts/use-demo-android-config.mjs), so even an open network
# reaches no production.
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
# One TCP probe to a public address (Google and Cloudflare DNS, no app involved). Prints one word:
#   reachable    the connection opened
#   unreachable  the device answered that it could not connect (no route, unreachable, refused, timeout)
#   unknown      the probe itself failed (adb error, no nc, any other message), so nothing can be concluded
probe() {
  local out rc
  # The whole adb call must succeed (adb shell returns the device exit status; the device side always ends with
  # echo, so a failure here is adb or the transport). Any failure is unknown, whatever was printed.
  out=$("${device[@]}" shell "toybox nc -w 5 $1 </dev/null 2>&1 >/dev/null; echo rc=\$?" 2>&1) || { echo unknown; return; }
  out=${out//$'\r'/}
  rc=$(grep -o 'rc=[0-9]*' <<< "$out" | tail -1 | cut -d= -f2)
  if [[ -z $rc ]]; then echo unknown
  elif [[ $rc == 0 ]]; then echo reachable
  elif [[ $rc != 126 && $rc != 127 ]] && grep -qiE 'connect|unreachable|refused|no route|timeout|timed out' <<< "$out"; then echo unreachable
  else echo unknown
  fi
}
# The device's view of its default network: active, none, or unknown. The query must succeed as a whole: if
# dumpsys (or adb) exits non-zero, the answer is unknown even when the output says 'none'.
default_network() {
  local out line
  out=$("${device[@]}" shell dumpsys connectivity 2>/dev/null) || { echo unknown; return; }
  line=$(grep -m1 'Active default network:' <<< "${out//$'\r'/}" || true)
  if [[ -z $line ]]; then echo unknown
  elif [[ $line == *'Active default network: none'* ]]; then echo none
  else echo active
  fi
}
# offline only when the device reports no default network and every probe is refused by the device; online when
# any probe connects or a default network is active; unknown otherwise (a failed check never counts as offline).
network_state() {
  local network result target seen_unknown=0
  network=$(default_network)
  for target in '8.8.8.8 53' '1.1.1.1 443'; do
    result=$(probe "$target")
    [[ $result == reachable ]] && { echo online; return; }
    [[ $result == unknown ]] && seen_unknown=1
  done
  if [[ $network == active ]]; then echo online
  elif [[ $network == none && $seen_unknown == 0 ]]; then echo offline
  else echo unknown
  fi
}
require_offline() {
  local _ state
  for _ in $(seq 1 "$net_tries"); do
    state=$(network_state)
    [[ $state == offline ]] && { echo "network check ($1): offline"; return 0; }
    sleep "$net_sleep"
  done
  echo "Stopping: the emulator is not verifiably offline ($1): the last check said $state." >&2
  exit 1
}

# Control first: the check must see a working connection before blocking, or it could not catch a leak. Only a
# TCP connection that actually opened counts; a probe that errors is not evidence of anything.
control=unknown
for _ in $(seq 1 "$((net_tries * 2))"); do
  if [[ $(probe '8.8.8.8 53') == reachable || $(probe '1.1.1.1 443') == reachable ]]; then control=reachable; break; fi
  sleep "$net_sleep"
done
if [[ $control != reachable || $(network_state) != online ]]; then
  echo 'Stopping: before blocking, the check could not confirm a working connection, so it cannot be trusted.' >&2
  exit 1
fi
echo 'network check (control): online before blocking, as expected'

# Wi-Fi and mobile data off (both must succeed); the offline check below decides. Airplane mode is not used: it
# removes the signal icon the demo status bar must show full.
# Right after boot the Wi-Fi service can refuse the call ('Broken pipe'), so each command is retried; if it never
# succeeds the capture stops.
retry() {
  local _
  for _ in $(seq 1 "$net_tries"); do "$@" && return 0; sleep "$net_sleep"; done
  echo "Stopping: '$*' kept failing." >&2
  exit 1
}
retry shell svc wifi disable
retry shell svc data disable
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
