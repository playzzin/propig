// Play 스크린샷 캡처 빌드 전용: APK에 들어가는 운영 주소와 Firebase 설정을 demo·로컬 값으로 바꾸고, 패키지를 검사한다.
// 캡처 APK가 운영 값을 하나도 담지 않으므로, 네트워크가 열려도 운영 Firebase나 운영 웹에 닿을 수 없다.
// 작업 복사본의 파일을 고치므로 CI(작업 복사본은 버려짐)에서만 돈다. 값은 로그에 쓰지 않는다.
//   node scripts/use-demo-android-config.mjs firebase    → android/app/google-services.json을 demo 프로젝트로 (빌드 전)
//   node scripts/use-demo-android-config.mjs capacitor   → cap sync가 만든 assets/capacitor.config.json에서
//                                                         WebView server.url을 빼고(앱에 든 로컬 화면) 인증 authDomain을 localhost로
//   node scripts/use-demo-android-config.mjs verify <apk>...
//       → 각 APK의 모든 항목(자산, 리소스, dex)을 풀어 운영 값이 UTF-8·UTF-16 어느 쪽으로도 없는지,
//         assets/capacitor.config.json이 로컬 설정인지, demo 프로젝트 리소스가 들어갔는지 본다.
import assert from 'node:assert/strict';
import { execFileSync } from 'node:child_process';
import { mkdtempSync, readFileSync, readdirSync, rmSync, statSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join, relative } from 'node:path';

const GOOGLE_SERVICES = 'android/app/google-services.json';
const CAPACITOR = 'android/app/src/main/assets/capacitor.config.json';
const DEMO = {
  projectNumber: '000000000000',
  projectId: 'demo-propig-play',
  // Shapes the Firebase SDK accepts (API key: 'A' + 38 characters; app id: number:number:android:hex).
  apiKey: 'AIzaSyDemoKeyForPlayScreenshots00000000',
  appId: '1:000000000000:android:0000000000000000',
  clientId: '000000000000-demo.apps.googleusercontent.com',
  authDomain: 'localhost',
};
assert.equal(DEMO.apiKey.length, 39);

// Production values: the committed google-services.json (read from git, so a rerun still knows them) and the
// production project's hosting names, which cover the WebView origin, preview channels and the auth domain.
const original = JSON.parse(execFileSync('git', ['show', `HEAD:${GOOGLE_SERVICES}`], { encoding: 'utf8' }));
const productionId = original.project_info.project_id;
const forbidden = [...new Set([
  original.project_info.project_number,
  productionId,
  original.project_info.storage_bucket,
  `${productionId}.firebaseapp.com`,
  `${productionId}.web.app`,
  ...original.client.flatMap(c => [
    c.client_info.mobilesdk_app_id,
    ...(c.api_key ?? []).map(k => k.current_key),
    ...(c.oauth_client ?? []).map(o => o.client_id),
  ]),
].filter(Boolean))];
const leaks = buffer => forbidden.filter(value => buffer.includes(Buffer.from(value, 'utf8')) || buffer.includes(Buffer.from(value, 'utf16le')));

const requireCi = () => assert.ok(process.env.CI === 'true', 'This rewrites working-copy files; run it only on CI (CI=true).');
const files = dir => readdirSync(dir).flatMap(name => {
  const path = join(dir, name);
  return statSync(path).isDirectory() ? files(path) : [path];
});

const [mode, ...rest] = process.argv.slice(2);
if (mode === 'firebase') {
  requireCi();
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
  assert.equal(leaks(Buffer.from(text)).length, 0, 'a production value survived the rewrite');
  writeFileSync(GOOGLE_SERVICES, text);
  console.log(`Replaced ${GOOGLE_SERVICES} with demo project ${DEMO.projectId}.`);
} else if (mode === 'capacitor') {
  requireCi();
  const config = JSON.parse(readFileSync(CAPACITOR, 'utf8'));
  // Without server.url Capacitor serves the bundled shell (apps/mobile-shell) from the APK: nothing remote.
  if (config.server) delete config.server.url;
  if (config.plugins?.FirebaseAuthentication) config.plugins.FirebaseAuthentication.authDomain = DEMO.authDomain;
  const text = `${JSON.stringify(config, null, 2)}\n`;
  assert.deepEqual(leaks(Buffer.from(text)), [], 'a production value is still in the Capacitor config');
  writeFileSync(CAPACITOR, text);
  console.log(`Replaced the WebView origin and auth domain in ${CAPACITOR} with local values.`);
} else if (mode === 'verify') {
  assert.ok(rest.length, 'Usage: verify <apk>...');
  let demoSeen = false;
  for (const apk of rest) {
    const dir = mkdtempSync(join(tmpdir(), 'play-apk-'));
    try {
      execFileSync('unzip', ['-q', '-o', apk, '-d', dir]);
      const entries = files(dir);
      const found = [];
      for (const path of entries) {
        const bytes = readFileSync(path);
        if (leaks(bytes).length) found.push(relative(dir, path));
        if (bytes.includes(Buffer.from(DEMO.projectId)) || bytes.includes(Buffer.from(DEMO.projectId, 'utf16le'))) demoSeen = true;
      }
      // Entry names only, never the values.
      assert.deepEqual(found, [], `${apk}: production values in ${found.join(', ')}`);
      const capacitor = join(dir, 'assets', 'capacitor.config.json');
      if (entries.includes(capacitor)) {
        const config = JSON.parse(readFileSync(capacitor, 'utf8'));
        assert.equal(config.server?.url, undefined, `${apk}: the packaged WebView still has a server.url`);
        assert.equal(config.plugins?.FirebaseAuthentication?.authDomain ?? DEMO.authDomain, DEMO.authDomain, `${apk}: the packaged auth domain is not local`);
      }
      console.log(`OK: ${apk}: ${entries.length} entries, no production value${entries.includes(capacitor) ? ', local Capacitor config' : ''}.`);
    } finally {
      rmSync(dir, { recursive: true, force: true });
    }
  }
  assert.ok(demoSeen, `none of the APKs carries the demo Firebase project ${DEMO.projectId}`);
  console.log(`OK: the capture build uses Firebase project ${DEMO.projectId} and a local WebView only.`);
} else {
  console.error('Usage: node scripts/use-demo-android-config.mjs firebase | capacitor | verify <apk>...');
  process.exit(2);
}
