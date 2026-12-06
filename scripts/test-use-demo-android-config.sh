#!/usr/bin/env bash
# Checks `node scripts/use-demo-android-config.mjs verify` on small fake APKs (zip files):
#   1. demo resources and a local Capacitor config            → passes
#   2. a production value hidden as UTF-16 in resources.arsc  → fails
#   3. a packaged capacitor.config.json that keeps server.url → fails
set -euo pipefail

root=$(cd "$(dirname "$0")/.." && pwd)
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
cd "$root"
production=$(node -p "require('./android/app/google-services.json').project_info.project_id")

make_apk() {
  local name=$1 arsc=$2 config=$3
  mkdir -p "$work/$name/assets"
  node -e "require('fs').writeFileSync(process.argv[1], Buffer.from(process.argv[2], process.argv[3]))" \
    "$work/$name/resources.arsc" "$arsc" "${4:-utf8}"
  [[ -n $config ]] && printf '%s' "$config" > "$work/$name/assets/capacitor.config.json"
  (cd "$work/$name" && zip -qr "../$name.apk" .)
}
make_apk clean 'demo-propig-play' '{"server":{"appStartPath":"/propig"},"plugins":{"FirebaseAuthentication":{"authDomain":"localhost"}}}' utf16le
make_apk leak "demo-propig-play $production.web.app" '' utf16le
make_apk url 'demo-propig-play' '{"server":{"url":"https://example.test"}}'

node scripts/use-demo-android-config.mjs verify "$work/clean.apk" > /dev/null || { echo 'FAIL the clean APK did not pass'; exit 1; }
echo 'PASS demo resources and a local WebView pass'
if node scripts/use-demo-android-config.mjs verify "$work/leak.apk" > /dev/null 2>&1; then echo 'FAIL a UTF-16 production value passed'; exit 1; fi
echo 'PASS a production value in the resources fails'
if node scripts/use-demo-android-config.mjs verify "$work/url.apk" > /dev/null 2>&1; then echo 'FAIL a packaged server.url passed'; exit 1; fi
echo 'PASS a packaged WebView server.url fails'
