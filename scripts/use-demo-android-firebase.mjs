// Play 스크린샷 캡처 빌드 전용: android/app/google-services.json을 demo 프로젝트 값으로 바꾼다.
// 캡처 APK가 운영 Firebase 설정을 담지 않으므로, 네트워크가 열려도 운영 프로젝트에 닿을 수 없다.
// 저장소 파일을 고치므로 CI(작업 복사본은 버려짐)에서만 돈다. 값은 로그에 쓰지 않는다.
//   node scripts/use-demo-android-firebase.mjs            → 설정을 demo 값으로 바꾼다
//   node scripts/use-demo-android-firebase.mjs --verify   → 빌드가 만든 리소스에 운영 값이 없는지 본다
import assert from 'node:assert/strict';
import { execFileSync } from 'node:child_process';
import { readFileSync, readdirSync, statSync, writeFileSync } from 'node:fs';
import { join } from 'node:path';

const FILE = 'android/app/google-services.json';
const DEMO = {
  projectNumber: '000000000000',
  projectId: 'demo-propig-play',
  // Shapes the Firebase SDK accepts (API key: 'A' + 38 characters; app id: number:number:android:hex).
  apiKey: 'AIzaSyDemoKeyForPlayScreenshots00000000',
  appId: '1:000000000000:android:0000000000000000',
  clientId: '000000000000-demo.apps.googleusercontent.com',
};
assert.equal(DEMO.apiKey.length, 39);

// The committed (production) values, read from git so a second run still knows what to look for.
const original = JSON.parse(execFileSync('git', ['show', `HEAD:${FILE}`], { encoding: 'utf8' }));
const secrets = [
  original.project_info.project_number,
  original.project_info.project_id,
  original.project_info.storage_bucket,
  ...original.client.flatMap(c => [
    c.client_info.mobilesdk_app_id,
    ...(c.api_key ?? []).map(k => k.current_key),
    ...(c.oauth_client ?? []).map(o => o.client_id),
  ]),
].filter(Boolean);
const leaks = text => secrets.filter(value => text.includes(value)).length;

if (process.argv.includes('--verify')) {
  const root = 'android/app/build/generated/res';
  const files = [];
  const walk = dir => {
    for (const name of readdirSync(dir)) {
      const path = join(dir, name);
      if (statSync(path).isDirectory()) walk(path);
      else if (name.endsWith('.xml')) files.push(path);
    }
  };
  walk(root);
  const generated = files.map(f => readFileSync(f, 'utf8')).join('\n');
  assert.ok(generated.includes(DEMO.projectId), 'the build did not generate the demo Firebase resources');
  assert.equal(leaks(generated), 0, 'the build resources still contain production Firebase values');
  assert.equal(leaks(readFileSync(FILE, 'utf8')), 0, `${FILE} still contains production Firebase values`);
  console.log(`OK: the capture build uses Firebase project ${DEMO.projectId} only.`);
} else {
  assert.ok(process.env.CI === 'true', 'This rewrites a tracked file; run it only on CI (CI=true).');
  const config = structuredClone(original);
  config.project_info = { project_number: DEMO.projectNumber, project_id: DEMO.projectId, storage_bucket: `${DEMO.projectId}.appspot.com` };
  for (const client of config.client) {
    client.client_info.mobilesdk_app_id = DEMO.appId;
    client.api_key = [{ current_key: DEMO.apiKey }];
    for (const oauth of client.oauth_client ?? []) {
      oauth.client_id = DEMO.clientId;
      if (oauth.android_info) oauth.android_info.certificate_hash = '0'.repeat(40);
    }
    for (const oauth of client.services?.appinvite_service?.other_platform_oauth_client ?? []) oauth.client_id = DEMO.clientId;
  }
  const text = `${JSON.stringify(config, null, 2)}\n`;
  assert.equal(leaks(text), 0, 'a production value survived the rewrite');
  writeFileSync(FILE, text);
  console.log(`Replaced ${FILE} with demo project ${DEMO.projectId} for the capture build.`);
}
