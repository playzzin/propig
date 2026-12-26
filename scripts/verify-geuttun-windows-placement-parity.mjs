// 그뚠웹 관제탑 미니맵의 배치 보정이 그뚠뎃(WPF)과 같은지 검사한다(앱·에뮬레이터 불필요).
// 1. C# 원본에서 최소 크기, Geuttun 판정, 위젯 카탈로그와 은퇴·구형 습관 ID를 읽어 웹 표와 비교한다.
// 2. 보정 규칙(최소 크기 → FitSize → 작업 영역 안으로 Fit → 물리 픽셀 격자 반올림)이 C#에 그대로 있는지 본다.
//    규칙 문장이 바뀌면 실패하므로, 그때 src/app/propig/manage/devices/detail/windowsPlacement.ts를 함께 고친다.
// 3. 웹 구현으로 검토에서 재현한 경우를 계산한다: 125% 오른쪽 끝, 150% 작업 영역 폭, 습관 트래커 최소, 반올림,
//    화면 이름 없는 절대 배치, 대기 축과 합친 뒤의 보정, C#이 거절하는 Geuttun 극단 비율.
// 4. 런처 전용 최소 크기, 비율, 배율, 이동 요청과 표시 옵션을 확인한다.
//   node scripts/verify-geuttun-windows-placement-parity.mjs
import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import ts from 'typescript';

const root = new URL('../', import.meta.url);
const cs = async (file) => (await readFile(new URL(`apps/habit-windows/${file}`, root), 'utf8')).replace(/\r\n/g, '\n');
const source = await readFile(new URL('src/app/propig/manage/devices/detail/windowsPlacement.ts', root), 'utf8');
const { outputText } = ts.transpileModule(source, { compilerOptions: { module: ts.ModuleKind.ESNext, target: ts.ScriptTarget.ES2022 } });
const web = await import('data:text/javascript;base64,' + Buffer.from(outputText).toString('base64'));
const partsSource = await readFile(new URL('src/app/propig/manage/devices/detail/windowsParts.ts', root), 'utf8');
const partsModule = await import('data:text/javascript;base64,' + Buffer.from(ts.transpileModule(partsSource, { compilerOptions: { module: ts.ModuleKind.ESNext, target: ts.ScriptTarget.ES2022 } }).outputText).toString('base64'));
const results = [];
const check = (label, run) => {
  try { run(); results.push(label); console.log('PASS', label); }
  catch (error) { console.log('FAIL', label, '-', error.message); process.exitCode = 1; }
};
const match = (text, pattern, what) => {
  const found = text.match(pattern);
  assert.ok(found, `${what}: pattern not found in the C# source (${pattern})`);
  return found;
};

const plan = await cs('WindowsControlPlan.cs');
const openWidget = await cs('HabitApp.OpenWidget.cs');
const habits = await cs('HabitApp.Habits.cs');
const presentation = await cs('WidgetPresentation.cs');
const layoutStore = await cs('WidgetLayoutStore.cs');
const deckRoutes = await cs('GeuttunDeckRoutes.cs');
const manager = await cs('WidgetManager.cs');
const panelsSource = await cs('PcWidgetWindows.cs');

check('plan minimum (WindowsControlPlan.Place) matches WINDOWS_PLAN_MINIMUM', () => {
  const [, width, height] = match(plan, /var minimum = entry\.Surface == DesktopSurface\.QuickLauncher\s*\? ProPigWindow\.LauncherBaseSize\(\.5\)\s*:\s*new Size\((\d+),\s*(\d+)\);/, 'Place minimum');
  assert.deepEqual(web.WINDOWS_PLAN_MINIMUM, { width: Number(width), height: Number(height) });
});

check('desktop widget window minimum (HabitApp.OpenWidget) is the plan minimum', () => {
  const [, width, height] = match(openWidget, /const int minWidth = (\d+), minHeight = (\d+);/, 'OpenWidget minimum');
  assert.deepEqual(web.windowsMinimum('clock'), { width: Math.max(240, Number(width)), height: Math.max(230, Number(height)) });
  assert.deepEqual({ width: Number(width), height: Number(height) }, web.WINDOWS_PLAN_MINIMUM, 'a larger desktop window minimum needs a table entry');
});

check('habit tracker window minimum (HabitApp.Habits) matches WINDOWS_WINDOW_MINIMUMS', () => {
  const [, width] = match(habits, /const double minWidth = (\d+);/, 'tracker minWidth');
  const [, height] = match(habits, /const double minHeight = (\d+);/, 'tracker minHeight');
  assert.deepEqual(web.WINDOWS_WINDOW_MINIMUMS['habit-daily'], { width: Number(width), height: Number(height) });
  assert.deepEqual(web.windowsMinimum('habit-daily'), { width: Number(width), height: Number(height) });
});

const panels = [...panelsSource.matchAll(/\(DesktopSurface\.(\w+),\s*"([a-z0-9-]+)",/g)].map(([, surface, id]) => ({ surface, id }));

check('display items (WidgetPresentation.Parts) match WINDOWS_WIDGET_PARTS: keys, Korean names and order', () => {
  const [, body] = match(presentation, /internal static WidgetPart\[\] Parts\(string id\) => id switch\n\s*\{([\s\S]*?)\n\s*_ => \[\]/, 'Parts');
  const fromCs = {};
  for (const [, ids, list] of body.matchAll(/((?:"[a-z0-9-]+"(?: or )?)+) => \[([\s\S]*?)\],?(?:\n|$)/g)) {
    const parts = [...list.matchAll(/new\("([a-z0-9-]+)", "([^"]+)"\)/g)].map(([, key, label]) => ({ key, label }));
    for (const [, id] of ids.matchAll(/"([a-z0-9-]+)"/g)) fromCs[id] = parts;
  }
  assert.ok(Object.hasOwn(fromCs, 'system') && Object.hasOwn(fromCs, 'geuttun-xl') && !Object.hasOwn(fromCs, 'geuttun-n4'), 'the active Parts table excludes the retired deck');
  assert.deepEqual(JSON.parse(JSON.stringify(partsModule.WINDOWS_WIDGET_PARTS)), fromCs);
});

check('Geuttun decks (GeuttunDeckRoutes.IsDeck) match WINDOWS_DECK_IDS', () => {
  const [, body] = match(deckRoutes, /internal static bool IsDeck\(DesktopSurface\? surface\) => surface is ([^;]+);/, 'IsDeck');
  const surfaces = [...body.matchAll(/DesktopSurface\.(\w+)/g)].map(([, name]) => name);
  const ids = surfaces.map(surface => panels.find(panel => panel.surface === surface)?.id);
  assert.ok(ids.every(Boolean), 'every deck surface is a panel');
  assert.deepEqual([...ids].sort(), [...web.WINDOWS_DECK_IDS].sort());
});

check('widget catalog (WidgetEntry.All + Panels) matches WINDOWS_WIDGET_IDS', () => {
  const [, all] = match(manager, /internal static readonly WidgetEntry\[\] All = \[([\s\S]*?)\n {4}\];/, 'WidgetEntry.All');
  const direct = [...all.matchAll(/new\("([a-z0-9-]+)"/g)].map(([, id]) => id);
  const aliases = [...all.matchAll(/^\s*(\w+),\s*$/gm)].map(([, symbol]) => symbol);
  assert.ok(aliases.includes('HabitTracker'), 'the tracker is in All');
  assert.ok(aliases.includes('QuickLauncher'), 'the launcher is in All');
  const ids = aliases.map(symbol => match(manager, new RegExp('\\b' + symbol + ' = new\\("([a-z0-9-]+)"'), symbol)[1]);
  assert.match(all, /PcWidgetWindows\.Panels\.Select/, 'the panels are in All');
  const catalog = [...direct, ...ids, ...panels.map(panel => panel.id)];
  assert.deepEqual([...catalog].sort(), [...web.WINDOWS_WIDGET_IDS].sort());
});

check('older habit IDs and the retired 버킷리스트 ID match', () => {
  const [, today] = match(manager, /LegacyTodayHabitId = "([a-z0-9-]+)"/, 'LegacyTodayHabitId');
  const [, views] = match(manager, /HabitViews =\s*\[([\s\S]*?)\];/, 'HabitViews');
  const viewIds = [...views.matchAll(/\("([a-z0-9-]+)",/g)].map(([, id]) => id);
  assert.deepEqual([today, ...viewIds].sort(), [...web.WINDOWS_LEGACY_HABIT_IDS].sort());
  const [, bucket] = match(manager, /RetiredBucketId = "([a-z0-9-]+)"/, 'RetiredBucketId');
  assert.equal(web.WINDOWS_RETIRED_BUCKET_ID, bucket);
});

check('placement rules in C# are the ones windowsPlacement.ts ports', () => {
  match(plan, /var size = WidgetPresentation\.FitSize\(entry, new Size\(Math\.Max\(minimum\.Width, raw\.Width\), Math\.Max\(minimum\.Height, raw\.Height\)\), work\.Size\);/, 'Place: minimum then FitSize');
  match(plan, /var fitted = WidgetMonitor\.Fit\(work, new Rect\(raw\.Location, size\)\);/, 'Place: Fit into the work area');
  match(plan, /var rect = new Rect\(PixelDip\(fitted\.X\), PixelDip\(fitted\.Y\), PixelDip\(fitted\.Width\), PixelDip\(fitted\.Height\)\);/, 'Place: PixelDip on every edge');
  match(plan, /double PixelDip\(double value\) => Math\.Round\(value \* target\.Monitor\.Scale\) \/ target\.Monitor\.Scale;/, 'PixelDip: Math.Round (half to even) on the physical grid');
  match(plan, /Place\(placement, entry, target, new Rect\(work\.X \+ x, work\.Y \+ y, width, height\), false, primaryScale\);/, 'monitor placement: DIP from the work area origin');
  match(presentation, /if \(!GeuttunDeckRoutes\.IsDeck\(entry\.Surface\)\)\n\s*return new\(Math\.Min\(requested\.Width, work\.Width\), Math\.Min\(requested\.Height, work\.Height\)\);/, 'FitSize: at most the work area');
  match(presentation, /var scale = Math\.Min\(1, Math\.Min\(work\.Width \/ requested\.Width, work\.Height \/ requested\.Height\)\);\n\s*return new\(requested\.Width \* scale, requested\.Height \* scale\);/, 'FitSize: decks scale down whole');
  match(layoutStore, /internal static Rect Fit\(Rect work, Rect bounds\) => new\(\n\s*Math\.Clamp\(bounds\.Left, work\.Left, Math\.Max\(work\.Left, work\.Right - bounds\.Width\)\),\n\s*Math\.Clamp\(bounds\.Top, work\.Top, Math\.Max\(work\.Top, work\.Bottom - bounds\.Height\)\),/, 'WidgetMonitor.Fit: clamp inside the work area');
  match(plan, /if \(size\.Width < minimum\.Width \|\| size\.Height < minimum\.Height\) throw new ControlRejected\("invalid"\);/, 'Place: invalid below the minimum after FitSize');
  match(plan, /var primaryScale = displays\[0\]\.Monitor\.Scale;/, 'ApplyGeometry: the first display is the primary scale');
  match(plan, /var pixels = new Rect\(x \* primaryScale, y \* primaryScale, width \* primaryScale, height \* primaryScale\);/, 'absolute placement: primary DIP to pixels');
  match(plan, /var target = displays\.FirstOrDefault\(screen => screen\.Monitor\.Pixels\.Contains\(center\)\) \?\? displays\[0\];/, 'absolute placement: the screen holding the centre');
  match(plan, /Place\(placement, entry, target, new Rect\(pixels\.X \/ scale, pixels\.Y \/ scale, pixels\.Width \/ scale, pixels\.Height \/ scale\), true, primaryScale\);/, 'absolute placement: target DIP');
  match(plan, /placement\.ControlAbsolute = absolute \? new\(rect\.Left \* ratio, rect\.Top \* ratio, rect\.Width \* ratio, rect\.Height \* ratio\) : null;/, 'absolute placement: reported in primary DIP');
  match(layoutStore, /internal Rect Work => new\(WorkPixels\.Left \/ Scale, WorkPixels\.Top \/ Scale, WorkPixels\.Width \/ Scale, WorkPixels\.Height \/ Scale\);/, 'Work: physical work area divided by the scale');
});

const screen125 = { name: 'DISPLAY1', primary: true, scale: 1.25, bounds: { x: 0, y: 0, width: 1500, height: 1000 }, workArea: { x: 0, y: 0, width: 1500, height: 960 } };
const screen150 = { name: 'DISPLAY2', primary: false, scale: 1.5, bounds: { x: 1500, y: 0, width: 1500, height: 1050 }, workArea: { x: 1500, y: 0, width: 1500, height: 1050 } };
const screens = [screen125, screen150];

check('Math.Round half to even', () => {
  assert.deepEqual([62.5, 63.5, 312.5, -0.5, 1.4, 1.6].map(web.roundHalfEven), [62, 64, 312, 0, 1, 2]);
});

check('125% right edge: a step to 890 DIP is applied at 880 (work area 1200 DIP)', () => {
  const fitted = web.fitWindowsPlacement({ monitor: 'DISPLAY1', x: 890, y: 40, width: 320, height: 240 }, 'usage', screens);
  assert.deepEqual(fitted, { monitor: 'DISPLAY1', x: 880, y: 40, width: 320, height: 240 });
});

check('150% work area: a 1010 DIP width is applied at 1000', () => {
  const fitted = web.fitWindowsPlacement({ monitor: 'DISPLAY2', x: 0, y: 0, width: 1010, height: 300 }, 'clock', screens);
  assert.deepEqual(fitted, { monitor: 'DISPLAY2', x: 0, y: 0, width: 1000, height: 300 });
});

check('habit tracker stops at 260 × 250; other widgets at 240 × 230', () => {
  assert.deepEqual(web.fitWindowsPlacement({ monitor: 'DISPLAY2', x: 0, y: 400, width: 240, height: 230 }, 'habit-daily', screens),
    { monitor: 'DISPLAY2', x: 0, y: 400, width: 260, height: 250 });
  assert.deepEqual(web.fitWindowsPlacement({ monitor: 'DISPLAY2', x: 0, y: 400, width: 200, height: 200 }, 'clock', screens),
    { monitor: 'DISPLAY2', x: 0, y: 400, width: 240, height: 230 });
});

check('125% pixel grid: 50 DIP is stored as 49.6 (62.5 px rounds to 62)', () => {
  const fitted = web.fitWindowsPlacement({ monitor: 'DISPLAY1', x: 50, y: 40, width: 320, height: 250 }, 'clock', screens);
  assert.deepEqual(fitted, { monitor: 'DISPLAY1', x: 49.6, y: 40, width: 320, height: 249.6 });
});

check('Geuttun keeps its proportions when the work area is smaller', () => {
  const fitted = web.fitWindowsPlacement({ monitor: 'DISPLAY1', x: 0, y: 0, width: 2400, height: 1200 }, 'geuttun-xl', screens);
  assert.equal(fitted.width, 1200);
  assert.equal(fitted.height, 600);
});

check('no reported screens or a screen the device no longer reports: rejected like ApplyGeometry', () => {
  match(plan, /if \(displays\.Count == 0\) throw new ControlRejected\("invalid"\);/, 'ApplyGeometry: no screens is invalid');
  match(plan, /var target = displays\.FirstOrDefault\(screen => screen\.Name == monitorName\) \?\? throw new ControlRejected\("invalid"\);/, 'ApplyGeometry: an unknown screen is invalid');
  assert.equal(web.fitWindowsPlacement({ monitor: null, x: 5000, y: 5000, width: 100, height: 100 }, 'todo', null), null);
  assert.equal(web.fitWindowsPlacement({ monitor: null, x: 40, y: 40, width: 320, height: 240 }, 'todo', []), null);
  assert.equal(web.fitWindowsPlacement({ monitor: 'GONE', x: 40, y: 40, width: 320, height: 240 }, 'todo', screens), null);
  assert.equal(web.fitMergedPlacement({ monitor: 'GONE' }, { monitor: 'DISPLAY1', x: 40, y: 40, width: 320, height: 240 }, 'todo', screens), null);
});

check('habit tracker in a 250 × 240 DIP work area: the window minimum is raised, then FitSize keeps it inside (250 × 240)', () => {
  const tiny = { name: 'TINY', primary: true, scale: 1, bounds: { x: 0, y: 0, width: 250, height: 240 }, workArea: { x: 0, y: 0, width: 250, height: 240 } };
  assert.deepEqual(web.fitWindowsPlacement({ monitor: 'TINY', x: 0, y: 0, width: 300, height: 280 }, 'habit-daily', [tiny]),
    { monitor: 'TINY', x: 0, y: 0, width: 250, height: 240 });
  assert.deepEqual(web.fitWindowsPlacement({ monitor: 'TINY', x: 0, y: 0, width: 240, height: 230 }, 'habit-daily', [tiny]),
    { monitor: 'TINY', x: 0, y: 0, width: 250, height: 240 });
});

check('a width-only edit at the 125% right edge: x comes from the latest request, not from the fitted preview', () => {
  const copy = { monitor: 'DISPLAY1', x: 880, y: 40, width: 320, height: 240 };
  assert.deepEqual(web.fitMergedPlacement({ width: 330 }, copy, 'usage', screens), { width: 329.6, x: 870.4 }, 'alone: the PC pulls it left');
  assert.deepEqual(web.fitMergedPlacement({ x: 600, width: 330 }, copy, 'usage', screens), { x: 600, width: 329.6 }, 'with another writer\'s x 600: x 600 stays');
  assert.deepEqual(web.fitMergedPlacement({ x: 880.2, width: 320 }, copy, 'usage', screens), { x: 880, width: 320 },
    'everything back at the copy: an explicit revert at the copy values (like mergePendingChanges), never an empty request');
  assert.deepEqual(web.fitMergedPlacement({ x: 600, y: 320, width: 330 }, copy, 'usage', screens), { x: 600, y: 320, width: 329.6 }, 'axes that stay changed are kept');
});

check('a merge with a newer pending height is fitted once (x only from the user; height 500 from the other writer stays)', () => {
  const copy = { monitor: 'DISPLAY1', x: 600, y: 160, width: 320, height: 240 };
  assert.deepEqual(web.fitMergedPlacement({ width: 800, height: 500, x: 609.6 }, copy, 'memo-workspace', screens), { width: 800, height: 500, x: 400 });
});

check('absolute placement (no screen name): x 890 at the 125% right edge is applied at 880', () => {
  const fitted = web.fitWindowsPlacement({ monitor: null, x: 890, y: 300, width: 320, height: 240 }, 'clock', screens);
  assert.deepEqual(fitted, { monitor: null, x: 880, y: 300, width: 320, height: 240 });
});

check('absolute placement on the 150% screen is placed there and reported in primary DIP', () => {
  // x 1900 · width 800 primary DIP = pixels 2375..3375; the centre (2875) is on DISPLAY2 (pixels 1500..3000).
  // In DISPLAY2 DIP the widget is 666.67 wide and must end by the work area's right edge (2000 DIP = pixel 3000),
  // so it starts at pixel 2000. Reported back in primary DIP: x 1600, width 800.
  const fitted = web.fitWindowsPlacement({ monitor: null, x: 1900, y: 0, width: 800, height: 400 }, 'clock', screens);
  assert.deepEqual(fitted, { monitor: null, x: 1600, y: 0, width: 800, height: 400 });
});

check('after merging a pending width, x is fitted again (x 609.6 with width 800 → 400 in a 1200 DIP work area)', () => {
  const copy = { monitor: 'DISPLAY1', x: 600, y: 150, width: 320, height: 240 };
  const merged = web.fitMergedPlacement({ width: 800, x: 609.6, y: 149.6 }, copy, 'clock', screens);
  assert.deepEqual(merged, { width: 800, x: 400, y: 149.6 });
  assert.deepEqual(web.fitMergedPlacement({ opacity: 70 }, copy, 'clock', screens), { opacity: 70 }, 'no placement axes: unchanged');
  assert.deepEqual(web.fitMergedPlacement({ width: 1300 }, copy, 'clock', screens), { width: 1200, x: 0, y: 150.4 }, 'fitted axes the user did not send are added (y 150 is 150.4 on the 125% grid)');
});

check('Geuttun: an input C# rejects (2400 × 240 into 800 × 400) is rejected, not shown as 800 × 80', () => {
  const small = { name: 'SMALL', primary: true, scale: 1, bounds: { x: 0, y: 0, width: 800, height: 400 }, workArea: { x: 0, y: 0, width: 800, height: 400 } };
  assert.equal(web.fitWindowsPlacement({ monitor: 'SMALL', x: 0, y: 0, width: 2400, height: 240 }, 'geuttun-xl', [small]), null);
  assert.equal(web.fitMergedPlacement({ width: 2400, height: 240 }, { monitor: 'SMALL', x: 0, y: 0, width: 800, height: 400 }, 'geuttun-xl', [small]), null);
  assert.deepEqual(web.fitWindowsPlacement({ monitor: 'SMALL', x: 0, y: 0, width: 1600, height: 800 }, 'geuttun-xl', [small]),
    { monitor: 'SMALL', x: 0, y: 0, width: 800, height: 400 }, 'a proportional fit that stays above the minimum is kept');
});

const registry = await cs('DeviceRegistry.cs');
const launcherSource = await cs('ProPigWindow.QuickLauncher.cs');
const arrangement = await cs('QuickLauncherArrangement.cs');
const quick = 'quick-launcher';
const strip = { monitor: 'PRIMARY', x: 20, y: 20, width: 44, height: 187 };
const desktop = { ...screen125, name: 'PRIMARY', scale: 1 };
const fitStrip = (values = {}, display = desktop) => web.fitWindowsPlacement({ ...strip, ...values }, quick, [display]);

check('launcher base size, minimum and fallback match the native vertical strip', () => {
  match(launcherSource, /LauncherBaseSize\(double scale = 1\) =>\s*Scaled\(QuickLauncherArrangement\.Desired\("vertical",\s*4,\s*QuickLauncherSkins\.DefaultMascot\),\s*scale\)/, 'launcher baseline');
  match(launcherSource, /Scaled\(size,\s*Math\.Min\(1,\s*Math\.Min\(work\.Width\s*\/\s*size\.Width,\s*work\.Height\s*\/\s*size\.Height\)\)\)/, 'FitLauncherRectangle');
  match(arrangement, /StripCell = 34, StripGap = 3, StripBreadth = 44, StripRim = 2, StripSectionGap = 4/, 'launcher cells');
  match(arrangement, /new\(5, 28, StripSectionGap, 0, 5\)/, 'default rail');
  match(arrangement, /double length = n \* StripCell \+ \(n - 1\) \* StripGap \+ chrome/, 'launcher height');
  match(presentation, /w is >= \.49 and <= 3\.01 && Math\.Abs\(w\s*-\s*h\)\s*<\s*\.06/, 'launcher preset tolerance');
  match(presentation, /ProPigWindow\.FitLauncherRectangle\(preset \? requested : baseline,\s*work\)/, 'launcher fallback');
  assert.deepEqual(web.windowsMinimum(quick), { width: 22, height: 93.5 });
  assert.deepEqual(fitStrip(), strip);
  assert.deepEqual(fitStrip({ width: 1, height: 3 }), { ...strip, width: 22, height: 94 });
});

check('moving the launcher leaves size and unrelated options intact', () => {
  match(registry, /double Round\(double value\) => Math\.Round\(value,\s*1,\s*MidpointRounding\.AwayFromZero\)/, 'device copy precision');
  assert.deepEqual(web.fitMergedPlacement({ x: 30 }, strip, quick, [desktop]), { x: 30 });
  assert.deepEqual(web.fitMergedPlacement({ x: 40, locked: true }, { ...strip, width: 88, height: 374 }, quick, [desktop]), { x: 40, locked: true });
});

check('launcher keeps proportionate sizes and falls back on unsuitable presets', () => {
  assert.deepEqual(fitStrip({ width: 88, height: 374 }), { ...strip, width: 88, height: 374 });
  assert.deepEqual(fitStrip({ width: 132, height: 561 }), { ...strip, width: 132, height: 561 });
  assert.deepEqual(fitStrip({ width: 176, height: 748 }), strip);
  assert.deepEqual(fitStrip({ width: 240, height: 230 }), strip);
  assert.deepEqual(fitStrip({ height: 198 }), { ...strip, height: 198 });
  assert.deepEqual(fitStrip({ height: 199 }), strip);
});

check('launcher rounding and negative display origins', () => {
  const scaled = { ...screen125, name: 'PRIMARY', bounds: { ...screen125.bounds, x: -1500 }, workArea: { ...screen125.workArea, x: -1500 } };
  assert.deepEqual(fitStrip({}, scaled), { ...strip, height: 187.2 });
  assert.deepEqual(fitStrip({}, { ...desktop, scale: 1.5 }), { ...strip, height: 186.666667 });
  assert.deepEqual(fitStrip({ monitor: null }), { ...strip, monitor: null });
});

check('launcher respects work area and rejects undersized and disconnected displays', () => {
  const tiny = width => ({ ...desktop, workArea: { ...desktop.workArea, width } });
  assert.deepEqual(fitStrip({}, tiny(35)), { ...strip, x: 0, width: 35, height: 149 });
  assert.equal(fitStrip({}, tiny(21)), null);
  assert.equal(fitStrip({ monitor: 'missing' }), null);
});

check('launcher stays identifiable without a copy and exposes the native switch', () => {
  assert.equal(web.isWindowsWidgetId(quick), true);
  assert.equal(web.isWindowsWidgetId('not-a-window'), false);
  assert.deepEqual(partsModule.windowsParts(quick), [{ key: 'drop-hint', label: '드롭 안내 문구' }]);
});

console.log(`${results.length} placement parity checks passed`);
