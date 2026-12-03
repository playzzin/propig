#!/usr/bin/env bash
# Checks the network guard of scripts/capture-geuttun-play-shots.sh against a fake adb (no emulator needed):
#   1. blocking works          → the script reports offline, then installs the app (installed after blocking)
#   2. blocking does not work   → the script stops before installing anything
#   3. the check cannot see the network (offline even before blocking) → the script stops before installing
# The fake install fails on purpose so case 1 ends right after the network stage.
set -euo pipefail

root=$(cd "$(dirname "$0")/.." && pwd)
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
mkdir -p "$work/bin"
touch "$work/app.apk" "$work/test.apk"

cat > "$work/bin/adb" <<'FAKE'
#!/usr/bin/env bash
# Fake adb for the network guard test. State: $FAKE_DIR/net (online|offline), calls in $FAKE_DIR/log.
[[ $1 == -e || $1 == -s ]] && shift
[[ $1 == emulator-* ]] && shift
echo "$*" >> "$FAKE_DIR/log"
net=$(cat "$FAKE_DIR/net")
case "$1" in
  root|wait-for-device) exit 0 ;;
  install) exit 1 ;;
  shell) shift ;;
  *) exit 0 ;;
esac
command="$*"
case "$command" in
  'getprop ro.kernel.qemu'|'getprop sys.boot_completed') echo 1 ;;
  'getprop persist.sys.locale') echo ko-KR ;;
  'getprop persist.sys.timezone') echo Asia/Seoul ;;
  'dumpsys connectivity')
    if [[ $net == online ]]; then echo 'Active default network: 100'; else echo 'Active default network: none'; fi ;;
  'toybox nc '*) [[ $net == online ]] ;;
  'cmd connectivity airplane-mode enable'|'settings put global airplane_mode_on 1'|'svc wifi disable'|'svc data disable')
    [[ $FAKE_BLOCK == works ]] && echo offline > "$FAKE_DIR/net"; exit 0 ;;
  *) exit 0 ;;
esac
FAKE
chmod +x "$work/bin/adb"

run_case() {
  local name=$1 start=$2 block=$3 dir="$work/$1"
  mkdir -p "$dir"
  echo "$start" > "$dir/net"
  : > "$dir/log"
  set +e
  FAKE_DIR=$dir FAKE_BLOCK=$block PATH="$work/bin:$PATH" GEUTTUN_PLAY_NET_TRIES=2 GEUTTUN_PLAY_NET_SLEEP=0 \
    bash "$root/scripts/capture-geuttun-play-shots.sh" "$work/app.apk" "$work/test.apk" "$dir/out" > "$dir/output" 2>&1
  status=$?
  set -e
}
fail() { echo "FAIL $1"; cat "$2/output"; exit 1; }

run_case blocked online works
grep -q 'network check (before install): offline' "$work/blocked/output" || fail 'blocking works: no offline confirmation' "$work/blocked"
grep -q '^install' "$work/blocked/log" || fail 'blocking works: the app was never installed' "$work/blocked"
first_install=$(grep -n '^install' "$work/blocked/log" | head -1 | cut -d: -f1)
airplane=$(grep -n 'airplane-mode enable' "$work/blocked/log" | head -1 | cut -d: -f1)
(( airplane < first_install )) || fail 'blocking works: installed before the network was cut' "$work/blocked"
echo 'PASS blocking works: offline confirmed, then installed'

run_case leak online fails
(( status != 0 )) || fail 'blocking fails: the script did not stop' "$work/leak"
! grep -q '^install' "$work/leak/log" || fail 'blocking fails: the app was installed anyway' "$work/leak"
grep -q 'not verifiably offline (before install)' "$work/leak/output" || fail 'blocking fails: wrong reason' "$work/leak"
echo 'PASS blocking fails: stopped before install'

run_case blind offline works
(( status != 0 )) || fail 'blind check: the script did not stop' "$work/blind"
! grep -q '^install' "$work/blind/log" || fail 'blind check: the app was installed anyway' "$work/blind"
grep -q 'cannot be trusted' "$work/blind/output" || fail 'blind check: wrong reason' "$work/blind"
echo 'PASS blind check: stopped before install'
