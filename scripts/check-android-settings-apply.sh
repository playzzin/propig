#!/usr/bin/env bash
# 그뚠 4단계-C 왕복: 웹 공용 코드로 만든 변경 요청을 그뚠앱이 적용하고 '적용됨'(또는 사유가 있는 거절)을 돌려주는지
# Android 에뮬레이터와 Firebase Auth·Firestore 에뮬레이터(프로젝트 demo-propig-android-apply)로 확인한다.
# 실제 Firebase 프로젝트에는 아무것도 보내지 않는다. firebase emulators:exec 안에서 실행한다:
#   firebase emulators:exec --only auth,firestore --project demo-propig-android-apply --config <설정> \
#     "bash scripts/check-android-settings-apply.sh <app-debug.apk> <app-debug-androidTest.apk>"
# 설정: firestore { database: pppp, rules: firestore.rules }, emulators.auth.port 9198, emulators.firestore.port 8198.
set -euo pipefail

if [[ $# != 2 || ! -f "$1" || ! -f "$2" ]]; then
  echo "Usage: $0 <app-debug.apk> <app-debug-androidTest.apk>" >&2
  exit 2
fi
if [[ "${FIRESTORE_EMULATOR_HOST:-}" != 127.0.0.1:8198 || "${FIREBASE_AUTH_EMULATOR_HOST:-}" != 127.0.0.1:9198 ]]; then
  echo 'Run inside firebase emulators:exec with Auth on 127.0.0.1:9198 and Firestore on 127.0.0.1:8198.' >&2
  exit 1
fi

device=(adb -e)
if [[ -n "${ANDROID_SERIAL:-}" ]]; then device=(adb -s "$ANDROID_SERIAL"); fi
if [[ "$("${device[@]}" shell getprop ro.kernel.qemu | tr -d '\r')" != 1 &&
      "$("${device[@]}" shell getprop ro.boot.qemu | tr -d '\r')" != 1 ]]; then
  echo 'A booted Android emulator is required for the settings round trip.' >&2
  exit 1
fi

package=com.propig.app
"${device[@]}" install -r -t "$1"
"${device[@]}" install -r -t "$2"
"${device[@]}" shell am force-stop "$package"
user_id=$("${device[@]}" shell am get-current-user | tr -d '\r')
"${device[@]}" shell appwidget grantbind --package "$package" --user "$user_id"
"${device[@]}" shell cmd uimode night no
trap '"${device[@]}" shell appwidget revokebind --package "$package" --user "$user_id" >/dev/null 2>&1' EXIT

state=$(mktemp)
web() { node scripts/verify-geuttun-android-apply-emulator.mjs "$1" "$state"; }
field() { node -e "process.stdout.write(String(JSON.parse(require('fs').readFileSync(process.argv[1], 'utf8'))[process.argv[2]]))" "$state" "$1"; }

# Each device phase is its own `am instrument` process, so every phase is also an app restart.
phase() {
  local method=$1 result
  shift
  result=$("${device[@]}" shell am instrument -w -e class "$package.GeuttunSettingsApplyTest#$method" \
    -e email "$email" -e password "$password" -e authPort 9198 -e firestorePort 8198 "$@" \
    "$package.test/androidx.test.runner.AndroidJUnitRunner" | tr -d '\r')
  echo "$result" | grep -v '^INSTRUMENTATION_STATUS' || true
  # am instrument can return zero even when the test failed or never ran.
  grep -Fxq 'OK (1 test)' <<< "$result"
}

web seed
# Read once: a web phase below runs in the background and rewrites the state file.
email=$(field email)
password=$(field password)
phase register
web round1;  phase apply; web verify1
web round2;  phase apply; web verify2
web round3;  phase apply; web verify3

# Web replacement and device start at the same moment.
web raceA
web raceB & racer=$!
phase apply
wait "$racer"
phase apply
web verifyRace

# The result commit lands but its reply is lost; the restarted app settles it without applying twice.
web lose; phase applyLosingTheReply; web verifyLoseCommitted; phase apply; web verifyLoseSettled
# The connection drops before the result commit; the restarted app sends the saved result.
web drop; phase applyDroppingBeforeTheCommit; web verifyDropOpen; phase apply; web verifyDropSettled
# Signing out and in to the same account while a request starts; the new session applies it.
web relogin; phase reloginDuringTheRun; web verifyReloginOpen; phase apply; web verifyReloginSettled

# Review of b25b010: the phone saves 90% while its copy upload fails; the older web request waits, then conflicts.
web uploadFails; phase saveLocallyWhileTheUploadFails -e opacity 90; web verifyUploadFailsPending
phase apply; web verifyUploadFailsConflict
# A lost reply, then the same account signs in again: the result is settled before the forced upload.
web lostThenSignIn; phase applyLosingTheReply; phase signInAgainAfterALostReply -e expectOpacity 45; web verifyLostThenSignIn
# The user saves 85% while the result is sent and another upload wins: conflict, and the 85% stays.
web editDuringSend; phase editWhileTheResultIsSent -e opacity 85; web verifyEditDuringSend
# The kept 85% goes up on the next run, before the draw requests read the copy version.
phase apply

# Re-review of ce4676d: a device result's reply is lost, the same account signs in again, the next request applies.
web deviceLost; phase applyLosingTheDeviceReply; web deviceNext
phase signInAgainThenApplyTheNextDeviceRequest -e expectVersion "$(field expectDeviceVersion)" -e expectTheme paper -e expectAccent plum
web verifyDeviceNext
# The server moves on while the device result is sent and the same account signs in again before the conflict lands.
web deviceLate; phase lateConflictFromAnEarlierSession; web verifyDeviceLate

# The widget is redrawn with the applied theme, opacity and sections in a real AppWidgetHost.
web draw1; phase apply; web verifyDraw1
phase drawsTheAppliedSettings -e expectOpacity 60 -e expectTheme calm -e expectWeather false
web draw2; phase apply; web verifyDraw2
phase drawsTheAppliedSettings -e expectOpacity 80 -e expectTheme calm -e expectWeather true

shots=${ANDROID_WIDGET_SHOTS:-android/app/build/outputs/widget-shots}
mkdir -p "$shots"
"${device[@]}" exec-out run-as "$package" tar -cf - -C files widget-shots | tar -xf - -C "$shots" --strip-components=1
phase cleanup
rm -f "$state"
echo 'Settings round trip passed.'
