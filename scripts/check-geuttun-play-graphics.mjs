// 그뚠앱 Play 그래픽 규격 검사(docs/store/geuttun-app-play-listing.md §2).
// 기준: Play Console 도움말 'Add preview assets to showcase your app'
// (https://support.google.com/googleplay/android-developer/answer/9866151) — 2026-12-03 확인.
//   - 휴대폰 스크린샷: 2~8장, JPEG 또는 24비트 PNG(알파 없음), 각 변 320~3840px, 긴 변 ≤ 짧은 변 × 2.3, 8MB 이하.
//     추천 노출 조건: 앱은 1080px 이상 9:16 세로(최소 1080×1920) 4장 이상.
//   - 그래픽 이미지: 1024×500, JPEG 또는 24비트 PNG(알파 없음). 용량 상한은 도움말에 없다.
//   - 앱 아이콘: 512×512, 32비트 PNG(알파 포함), sRGB, 1024KB 이하, 정사각형(모서리는 Play가 자른다).
// 저장소 용량을 위해 스크린샷·그래픽 이미지는 자체 상한 1MB를 더 둔다. contact-sheet.jpg는 검수용이라 검사하지 않는다.
// 사용: node scripts/check-geuttun-play-graphics.mjs [dir=docs/store/play]
import { readdir, stat } from 'node:fs/promises';
import { join } from 'node:path';
import sharp from 'sharp';

const dir = process.argv[2] ?? 'docs/store/play';
const MB = 1024 * 1024;
const problems = [];
const rows = [];

async function inspect(name) {
  const path = join(dir, name);
  const meta = await sharp(path).metadata();
  const bytes = (await stat(path)).size;
  rows.push(`${name}\t${meta.format}\t${meta.width}x${meta.height}\talpha=${meta.hasAlpha}\t${meta.space}\t${(bytes / 1024).toFixed(0)}KB`);
  const fail = message => problems.push(`${name}: ${message}`);
  return { meta, bytes, fail };
}

const names = (await readdir(dir)).sort();
const shots = names.filter(n => /^phone-\d\d-[a-z-]+\.(jpg|png)$/.test(n));
if (shots.length < 2 || shots.length > 8) problems.push(`phone screenshots: ${shots.length} (Play allows 2–8)`);
if (shots.length < 4) problems.push(`phone screenshots: ${shots.length} (recommendations need at least 4)`);
for (const name of shots) {
  const { meta, bytes, fail } = await inspect(name);
  if (!['jpeg', 'png'].includes(meta.format)) fail(`format ${meta.format} (JPEG or PNG)`);
  if (meta.hasAlpha) fail('has an alpha channel (24-bit PNG or JPEG only)');
  const long = Math.max(meta.width, meta.height);
  const short = Math.min(meta.width, meta.height);
  if (short < 320 || long > 3840) fail(`side outside 320–3840px`);
  if (long > short * 2.3) fail(`long side ${long} is more than 2.3 × the short side ${short}`);
  if (long > short * 2) fail(`long side ${long} is more than 2 × the short side ${short} (the listing doc keeps the older, stricter limit)`);
  if (!(meta.height > meta.width && meta.width * 16 === meta.height * 9 && meta.width >= 1080)) fail('not 9:16 portrait of at least 1080×1920 (recommendation format)');
  if (bytes > 8 * MB) fail('over 8MB');
  if (bytes > MB) fail('over the 1MB repository budget');
  if (meta.space !== 'srgb') fail(`colour space ${meta.space} (sRGB)`);
}

const features = names.filter(n => /^feature-graphic\.(jpg|png)$/.test(n));
if (features.length !== 1) problems.push(`feature graphic: ${features.length} files (exactly one)`);
for (const name of features) {
  const { meta, bytes, fail } = await inspect(name);
  if (!['jpeg', 'png'].includes(meta.format)) fail(`format ${meta.format} (JPEG or 24-bit PNG)`);
  if (meta.hasAlpha) fail('has an alpha channel');
  if (meta.width !== 1024 || meta.height !== 500) fail(`${meta.width}x${meta.height} (1024x500)`);
  if (bytes > MB) fail('over the 1MB repository budget');
  if (meta.space !== 'srgb') fail(`colour space ${meta.space} (sRGB)`);
}

if (!names.includes('icon-512.png')) problems.push('icon-512.png is missing');
else {
  const { meta, bytes, fail } = await inspect('icon-512.png');
  if (meta.format !== 'png') fail(`format ${meta.format} (PNG)`);
  if (meta.width !== 512 || meta.height !== 512) fail(`${meta.width}x${meta.height} (512x512)`);
  if (!meta.hasAlpha || meta.channels !== 4 || meta.depth !== 'uchar') fail('not a 32-bit PNG with alpha');
  if (bytes > 1024 * 1024) fail('over 1024KB');
  if (meta.space !== 'srgb') fail(`colour space ${meta.space} (sRGB)`);
}

const unknown = names.filter(n => ![...shots, ...features, 'icon-512.png', 'contact-sheet.jpg'].includes(n));
if (unknown.length) problems.push(`unexpected files: ${unknown.join(', ')}`);

console.log(rows.join('\n'));
if (problems.length) {
  console.error(`\n${problems.length} problem(s):\n- ${problems.join('\n- ')}`);
  process.exit(1);
}
console.log(`\nOK: ${shots.length} phone screenshots, feature graphic and icon meet the Play rules.`);
