#!/usr/bin/env bash
# Checks the network guard of scripts/capture-geuttun-play-shots.sh against a fake adb (no emulator needed):
#   1. blocking works          → the script reports offline, then installs the app (installed after blocking)
#   2. blocking does not work   → the script stops before installing anything
#   3. the check cannot see the network (offline even before blocking) → the script stops before installing
#   4. the check commands themselves fail from the start (dumpsys prints nothing, nc errors) → unknown, not
#      "online": the control step must not pass, and the script stops before installing
#   5. blocking works but the probe errors afterwards → unknown, not "offline": the script stops before installing
#   6. after blocking, dumpsys prints 'Active default network: none' but exits 1 and both TCP probes fail → the
#      failed query is unknown whatever it printed, so the script stops before installing
# The fake install fails on purpose so case 1 ends right after the network stage.
set -euo pipefail

root=$(cd "$(dirname "$0")/.." && pwd)
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
mkdir -p "$work/bin"
touch "$work/app.apk" "$work/test.apk"

cat > "$work/bin/adb" <<'FAKE'
#!/usr/bin/env bash
# Fake adb for the network guard test. State: $FAKE_DIR/net (online|offline|broken), calls in $FAKE_DIR/log.
# broken: dumpsys prints nothing and the nc probe fails as a command (no device answer about the connection).
# dumpsys-fails: offline, but dumpsys exits 1 after printing 'Active default network: none'.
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
    case $net in
      online) echo 'Active default network: 100' ;;
      offline) echo 'Active default network: none' ;;
      broken) exit 1 ;;
      dumpsys-fails) echo 'Active default network: none'; exit 1 ;;
    esac ;;
  'toybox nc '*)
    case $net in
      online) echo 'rc=0' ;;
      offline|dumpsys-fails) echo 'nc: connect: Network is unreachable'; echo 'rc=1' ;;
      broken) echo 'error: closed' >&2; exit 1 ;;
    esac ;;
  'svc wifi disable'|'svc data disable')
    [[ $FAKE_BLOCK == works ]] && echo offline > "$FAKE_DIR/net"
    [[ $FAKE_BLOCK == breaks ]] && echo broken > "$FAKE_DIR/net"
    [[ $FAKE_BLOCK == dumpsys-fails ]] && echo dumpsys-fails > "$FAKE_DIR/net"
    exit 0 ;;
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
cut=$(grep -n 'svc wifi disable' "$work/blocked/log" | head -1 | cut -d: -f1)
(( cut < first_install )) || fail 'blocking works: installed before the network was cut' "$work/blocked"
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

run_case tools-broken broken works
(( status != 0 )) || fail 'broken check commands: the script did not stop' "$work/tools-broken"
! grep -q '^install' "$work/tools-broken/log" || fail 'broken check commands: the app was installed anyway' "$work/tools-broken"
! grep -q 'online before blocking' "$work/tools-broken/output" || fail 'broken check commands: reported online' "$work/tools-broken"
grep -q 'could not confirm a working connection' "$work/tools-broken/output" || fail 'broken check commands: wrong reason' "$work/tools-broken"
echo 'PASS broken check commands: not counted as online, stopped before install'

run_case unknown-after online breaks
(( status != 0 )) || fail 'unknown after blocking: the script did not stop' "$work/unknown-after"
! grep -q '^install' "$work/unknown-after/log" || fail 'unknown after blocking: the app was installed anyway' "$work/unknown-after"
grep -q 'not verifiably offline (before install): the last check said unknown' "$work/unknown-after/output" || fail 'unknown after blocking: wrong reason' "$work/unknown-after"
echo 'PASS unknown after blocking: not counted as offline, stopped before install'

run_case dumpsys-fails online dumpsys-fails
(( status != 0 )) || fail 'failed dumpsys: the script did not stop' "$work/dumpsys-fails"
! grep -q '^install' "$work/dumpsys-fails/log" || fail 'failed dumpsys: the app was installed anyway' "$work/dumpsys-fails"
grep -q 'not verifiably offline (before install): the last check said unknown' "$work/dumpsys-fails/output" || fail 'failed dumpsys: wrong reason' "$work/dumpsys-fails"
echo 'PASS failed dumpsys printing none: unknown, stopped before install'
