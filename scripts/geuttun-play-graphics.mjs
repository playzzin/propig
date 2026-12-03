// 그뚠앱 Google Play 그래픽(docs/store/geuttun-app-play-listing.md §2)을 만든다.
//   - 휴대폰 스크린샷: scripts/capture-geuttun-play-shots.sh가 에뮬레이터에서 찍은 1080×1920 화면 위에 짧은 설명을 얹는다.
//   - 그래픽 이미지 1024×500: 앱 아이콘, 이름, 짧은 설명과 같은 실행에서 찍은 위젯 캡처.
//   - 앱 아이콘 512×512: assets/icon.png(앱 아이콘 원본)를 줄이고 알파 채널이 있는 32비트 PNG로 저장한다.
//   - 미리보기(contact-sheet.jpg): 위 전부를 한 장에 모은 검수용 그림. Play에 올리지 않는다.
// 사용: node scripts/geuttun-play-graphics.mjs <raw-dir> [out-dir=docs/store/play]
// Chromium은 CHROME_PATH(없으면 설치된 Chrome)를 쓴다. 글꼴은 그뚠웹과 같은 Pretendard 1.3.9(jsDelivr)다.
import assert from 'node:assert/strict';
import { existsSync } from 'node:fs';
import { mkdir, readFile, readdir, unlink } from 'node:fs/promises';
import { join } from 'node:path';
import sharp from 'sharp';
import { chromium } from 'playwright-core';

const [raw, out = 'docs/store/play'] = process.argv.slice(2);
assert.ok(raw && existsSync(raw), 'Usage: node scripts/geuttun-play-graphics.mjs <raw-dir> [out-dir]');
const chromePath = process.env.CHROME_PATH ?? ['C:/Program Files/Google/Chrome/Application/chrome.exe', '/usr/bin/google-chrome', '/usr/bin/chromium']
  .find(path => existsSync(path));
assert.ok(chromePath, 'Chrome or Chromium is required (CHROME_PATH)');

// 순서가 Play 슬롯 순서다. 문구는 등록 정보의 기능 목록과 같은 말만 쓴다(과장하지 않는다).
const SHOTS = [
  { scene: 'home-light', title: '홈 화면에서 바로 체크', body: '할 일·습관·메모를 앱을 열지 않고 위젯에서' },
  { scene: 'home-dark', title: '밤에는 어둡게', body: '그뚠 테마는 낮에는 밝게, 밤에는 어둡게', dark: true },
  { scene: 'summary', title: '오늘을 한눈에', body: '할 일·습관 완료 수와 남은 일을 바로 체크' },
  { scene: 'memo-input', title: '메모에 한 줄 덧붙이기', body: '+ 버튼으로 고정 메모에 바로 추가' },
  { scene: 'clock', title: '시계와 날씨', body: '내가 고른 도시의 날씨, 큰 크기에서는 시간별 예보' },
  { scene: 'market', title: '관심 종목', body: '앱에서 마지막으로 받은 시세 · 종목과 값은 예시' },
  { scene: 'widget-settings', title: '위젯마다 테마와 불투명도', body: '그뚠 테마 또는 휴대폰 배경색, 불투명도 40~100%' },
];
// 은퇴한 기능은 문구에도 나오면 안 된다.
for (const shot of SHOTS) assert.ok(!/오늘 습관|버킷/.test(shot.title + shot.body), `${shot.scene}: retired feature in the caption`);

const W = 1080;
const H = 1920;
const COLORS = {
  light: { background: '#F4F5F1', text: '#1B2520', textSecondary: '#47554E', bezel: '#1B2520', border: '#E3E7E0' },
  dark: { background: '#0C181B', text: '#F2F7F4', textSecondary: '#ACC4BC', bezel: '#375659', border: '#2D494B' },
};
const FONT = '<link rel="stylesheet" href="https://cdn.jsdelivr.net/gh/orioncactus/pretendard@v1.3.9/dist/web/static/pretendard.min.css">';
const dataUrl = async path => `data:image/png;base64,${(await readFile(path)).toString('base64')}`;
const escape = text => text.replace(/[&<>"]/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' })[c]);

// Only this script's own files are replaced; anything else in the folder stays.
const GENERATED = /^(phone-\d\d-[a-z-]+\.jpg|feature-graphic\.jpg|icon-512\.png|contact-sheet\.jpg)$/;
await mkdir(out, { recursive: true });
for (const name of await readdir(out)) if (GENERATED.test(name)) await unlink(join(out, name));
const browser = await chromium.launch({ executablePath: chromePath, args: ['--font-render-hinting=none'] });

async function render(html, width, height) {
  const page = await browser.newPage({ viewport: { width, height }, deviceScaleFactor: 1 });
  await page.setContent(html, { waitUntil: 'networkidle' });
  await page.evaluate(() => document.fonts.ready);
  const fonts = await page.evaluate(() => [...document.fonts].filter(f => f.status === 'loaded').map(f => f.family));
  assert.ok(fonts.some(f => f.includes('Pretendard')), 'Pretendard did not load');
  const png = await page.screenshot({ type: 'png', omitBackground: false });
  await page.close();
  return png;
}

// Play: JPEG 또는 알파 없는 24비트 PNG. 글자가 번지지 않게 4:4:4 JPEG로 저장한다.
const jpeg = (png, file) => sharp(png).flatten({ background: '#ffffff' }).removeAlpha()
  .jpeg({ quality: 90, chromaSubsampling: '4:4:4', mozjpeg: true }).toFile(join(out, file));

const outputs = [];
for (const [index, shot] of SHOTS.entries()) {
  const path = join(raw, `${shot.scene}.png`);
  const meta = await sharp(path).metadata();
  assert.equal(`${meta.width}x${meta.height}`, `${W}x${H}`, `${shot.scene}: the emulator screen must be 1080×1920 (Pixel profile)`);
  const c = COLORS[shot.dark ? 'dark' : 'light'];
  const screenW = 850;
  const screenH = Math.round(screenW * H / W);
  const html = `<!doctype html><html lang="ko"><head><meta charset="utf-8">${FONT}<style>
    html,body{margin:0;width:${W}px;height:${H}px;background:${c.background};overflow:hidden}
    body{font-family:Pretendard,sans-serif;color:${c.text};display:flex;flex-direction:column;align-items:center}
    h1{margin:112px 0 0;font-size:68px;font-weight:700;letter-spacing:-1.5px;line-height:1.2}
    p{margin:22px 0 0;font-size:36px;font-weight:500;color:${c.textSecondary};letter-spacing:-0.5px}
    .phone{margin-top:72px;padding:14px;border-radius:64px;background:${c.bezel};box-shadow:0 14px 36px rgba(27,37,32,.18)}
    .phone img{display:block;width:${screenW}px;height:${screenH}px;border-radius:50px}
  </style></head><body>
    <h1>${escape(shot.title)}</h1><p>${escape(shot.body)}</p>
    <div class="phone"><img src="${await dataUrl(path)}" alt=""></div>
  </body></html>`;
  const file = `phone-${String(index + 1).padStart(2, '0')}-${shot.scene}.jpg`;
  await jpeg(await render(html, W, H), file);
  outputs.push({ file, label: `${index + 1}. ${shot.title}` });
}

// 그래픽 이미지 1024×500: 알파 없음. 가장자리에는 잘려도 되는 배경만 둔다.
{
  const icon = await sharp('assets/icon.png').resize(240, 240).png().toBuffer();
  const part = name => dataUrl(join(raw, name));
  const html = `<!doctype html><html lang="ko"><head><meta charset="utf-8">${FONT}<style>
    html,body{margin:0;width:1024px;height:500px;overflow:hidden}
    body{font-family:Pretendard,sans-serif;color:#1B2520;background:linear-gradient(135deg,#F4F5F1 0%,#DCE7DF 60%,#C3D6CB 100%);position:relative}
    .copy{position:absolute;left:72px;top:118px;width:430px}
    .copy img{width:96px;height:96px;border-radius:22px;display:block}
    h1{margin:26px 0 0;font-size:58px;font-weight:700;letter-spacing:-1px}
    p{margin:14px 0 0;font-size:27px;font-weight:500;color:#47554E;line-height:1.4;letter-spacing:-0.3px}
    .w{position:absolute;display:block;filter:drop-shadow(0 8px 18px rgba(27,37,32,.18))}
  </style></head><body>
    <div class="copy"><img src="data:image/png;base64,${icon.toString('base64')}" alt="">
      <h1>그뚠앱</h1><p>할 일·습관·메모를<br>홈 화면 위젯으로</p></div>
    <img class="w" style="left:545px;top:48px;width:400px" src="${await part('home-light-todo-4x2.png')}" alt="">
    <img class="w" style="left:545px;top:268px;width:195px" src="${await part('home-light-summary-2x2.png')}" alt="">
    <img class="w" style="left:750px;top:268px;width:195px" src="${await part('home-light-clock-2x1.png')}" alt="">
    <img class="w" style="left:750px;top:375px;width:195px" src="${await part('home-light-market-2x1.png')}" alt="">
  </body></html>`;
  await jpeg(await render(html, 1024, 500), 'feature-graphic.jpg');
  outputs.push({ file: 'feature-graphic.jpg', label: '그래픽 이미지 1024×500' });
}

// 앱 아이콘 512×512: 32비트 PNG(알파 포함), 정사각형 그대로(모서리는 Play가 둥글게 자른다).
await sharp('assets/icon.png').resize(512, 512, { kernel: 'lanczos3' }).ensureAlpha()
  .png({ compressionLevel: 9, adaptiveFiltering: true }).toFile(join(out, 'icon-512.png'));
outputs.push({ file: 'icon-512.png', label: '앱 아이콘 512×512' });

// 미리보기 한 장: 스크린샷 4열 + 그래픽 이미지 + 아이콘, 파일 이름과 함께.
{
  const tiles = [];
  for (const { file, label } of outputs) tiles.push({ file, label, src: `data:image/${file.endsWith('.png') ? 'png' : 'jpeg'};base64,${(await readFile(join(out, file))).toString('base64')}` });
  const shots = tiles.filter(t => t.file.startsWith('phone-'));
  const rest = tiles.filter(t => !t.file.startsWith('phone-'));
  const html = `<!doctype html><html lang="ko"><head><meta charset="utf-8">${FONT}<style>
    html,body{margin:0;background:#FFFFFF;width:1720px}
    body{font-family:Pretendard,sans-serif;color:#1B2520;padding:32px;box-sizing:border-box}
    h1{margin:0 0 20px;font-size:28px;font-weight:700}
    .grid{display:grid;grid-template-columns:repeat(4,390px);gap:28px}
    figure{margin:0}
    figure img{display:block;border:1px solid #D3D9D0}
    figcaption{margin-top:8px;font-size:17px;line-height:1.35}
    figcaption code{display:block;color:#47554E;font-size:14px}
    .shot img{width:390px;height:693px}
    .rest{display:flex;gap:28px;margin-top:28px;align-items:flex-start}
  </style></head><body>
    <h1>그뚠앱 Play 그래픽 미리보기 (검수용, 업로드하지 않음)</h1>
    <div class="grid">${shots.map(t => `<figure class="shot"><img src="${t.src}" alt=""><figcaption>${escape(t.label)}<code>${t.file}</code></figcaption></figure>`).join('')}</div>
    <div class="rest">${rest.map(t => `<figure><img src="${t.src}" style="height:${t.file.startsWith('icon') ? 256 : 400}px" alt=""><figcaption>${escape(t.label)}<code>${t.file}</code></figcaption></figure>`).join('')}</div>
  </body></html>`;
  const page = await browser.newPage({ viewport: { width: 1720, height: 800 }, deviceScaleFactor: 1 });
  await page.setContent(html, { waitUntil: 'networkidle' });
  await page.evaluate(() => document.fonts.ready);
  const png = await page.screenshot({ type: 'png', fullPage: true });
  await page.close();
  await sharp(png).flatten({ background: '#ffffff' }).jpeg({ quality: 82, mozjpeg: true }).toFile(join(out, 'contact-sheet.jpg'));
}
await browser.close();

console.log((await readdir(out)).sort().join('\n'));
