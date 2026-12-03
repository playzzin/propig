// 그뚠웹 관제탑 미니맵의 배치 보정이 그뚠뎃(WPF)과 같은지 검사한다(앱·에뮬레이터 불필요).
// 1. C# 원본에서 최소 크기, MiraBox 판정, 위젯 카탈로그와 은퇴·구형 습관 ID를 읽어 웹 표와 비교한다.
// 2. 보정 규칙(최소 크기 → FitSize → 작업 영역 안으로 Fit → 물리 픽셀 격자 반올림)이 C#에 그대로 있는지 본다.
//    규칙 문장이 바뀌면 실패하므로, 그때 src/app/propig/manage/devices/detail/windowsPlacement.ts를 함께 고친다.
// 3. 웹 구현으로 검토에서 재현한 경우(125% 오른쪽 끝, 150% 작업 영역 폭, 습관 트래커 최소, 반올림)를 계산한다.
//   node scripts/verify-geuttun-windows-placement-parity.mjs
import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import ts from 'typescript';

const root = new URL('../', import.meta.url);
const cs = async (file) => (await readFile(new URL(`apps/habit-windows/${file}`, root), 'utf8')).replace(/\r\n/g, '\n');
const source = await readFile(new URL('src/app/propig/manage/devices/detail/windowsPlacement.ts', root), 'utf8');
const { outputText } = ts.transpileModule(source, { compilerOptions: { module: ts.ModuleKind.ESNext, target: ts.ScriptTarget.ES2022 } });
const web = await import('data:text/javascript;base64,' + Buffer.from(outputText).toString('base64'));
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
const miraBox = await cs('PcMiraBoxModel.cs');
const manager = await cs('WidgetManager.cs');
const panelsSource = await cs('PcWidgetWindows.cs');

check('plan minimum (WindowsControlPlan.Place) matches WINDOWS_PLAN_MINIMUM', () => {
  const [, width, height] = match(plan, /var minimum = new Size\((\d+), (\d+)\);/, 'Place minimum');
  assert.deepEqual(web.WINDOWS_PLAN_MINIMUM, { width: Number(width), height: Number(height) });
});

check('desktop widget window minimum (HabitApp.OpenWidget) is the plan minimum', () => {
  const [, width, height] = match(openWidget, /const int minWidth = (\d+), minHeight = (\d+);/, 'OpenWidget minimum');
  assert.deepEqual(web.windowsMinimum('calendar'), { width: Math.max(240, Number(width)), height: Math.max(230, Number(height)) });
  assert.deepEqual({ width: Number(width), height: Number(height) }, web.WINDOWS_PLAN_MINIMUM, 'a larger desktop window minimum needs a table entry');
});

check('habit tracker window minimum (HabitApp.Habits) matches WINDOWS_WINDOW_MINIMUMS', () => {
  const [, width] = match(habits, /const double minWidth = (\d+);/, 'tracker minWidth');
  const [, height] = match(habits, /const double minHeight = (\d+);/, 'tracker minHeight');
  assert.deepEqual(web.WINDOWS_WINDOW_MINIMUMS['habit-daily'], { width: Number(width), height: Number(height) });
  assert.deepEqual(web.windowsMinimum('habit-daily'), { width: Number(width), height: Number(height) });
});

const panels = [...panelsSource.matchAll(/\(DesktopSurface\.(\w+),\s*"([a-z0-9-]+)",\s*"[^"]*"\)/g)].map(([, surface, id]) => ({ surface, id }));

check('MiraBox decks (PcMiraBoxModel.IsDeck) match WINDOWS_DECK_IDS', () => {
  const [, body] = match(miraBox, /internal static bool IsDeck\(DesktopSurface\? surface\) => surface is ([^;]+);/, 'IsDeck');
  const surfaces = [...body.matchAll(/DesktopSurface\.(\w+)/g)].map(([, name]) => name);
  const ids = surfaces.map(surface => panels.find(panel => panel.surface === surface)?.id);
  assert.ok(ids.every(Boolean), 'every deck surface is a panel');
  assert.deepEqual([...ids].sort(), [...web.WINDOWS_DECK_IDS].sort());
});

check('widget catalog (WidgetEntry.All + Panels) matches WINDOWS_WIDGET_IDS', () => {
  const [, all] = match(manager, /internal static readonly WidgetEntry\[\] All = \[([\s\S]*?)\n {4}\];/, 'WidgetEntry.All');
  const direct = [...all.matchAll(/new\("([a-z0-9-]+)"/g)].map(([, id]) => id);
  const [, tracker] = match(manager, /HabitTracker = new\("([a-z0-9-]+)"/, 'HabitTracker');
  assert.match(all, /HabitTracker,/, 'the tracker is in All');
  assert.match(all, /PcWidgetWindows\.Panels\.Select/, 'the panels are in All');
  const catalog = [...direct, tracker, ...panels.map(panel => panel.id)];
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
  match(presentation, /if \(!PcMiraBoxModel\.IsDeck\(entry\.Surface\)\)\n\s*return new\(Math\.Min\(requested\.Width, work\.Width\), Math\.Min\(requested\.Height, work\.Height\)\);/, 'FitSize: at most the work area');
  match(presentation, /var scale = Math\.Min\(1, Math\.Min\(work\.Width \/ requested\.Width, work\.Height \/ requested\.Height\)\);\n\s*return new\(requested\.Width \* scale, requested\.Height \* scale\);/, 'FitSize: decks scale down whole');
  match(layoutStore, /internal static Rect Fit\(Rect work, Rect bounds\) => new\(\n\s*Math\.Clamp\(bounds\.Left, work\.Left, Math\.Max\(work\.Left, work\.Right - bounds\.Width\)\),\n\s*Math\.Clamp\(bounds\.Top, work\.Top, Math\.Max\(work\.Top, work\.Bottom - bounds\.Height\)\),/, 'WidgetMonitor.Fit: clamp inside the work area');
  match(layoutStore, /internal Rect Work => new\(WorkPixels\.Left \/ Scale, WorkPixels\.Top \/ Scale, WorkPixels\.Width \/ Scale, WorkPixels\.Height \/ Scale\);/, 'Work: physical work area divided by the scale');
});

const screen125 = { name: 'DISPLAY1', scale: 1.25, workArea: { x: 0, y: 0, width: 1500, height: 960 } };
const screen150 = { name: 'DISPLAY2', scale: 1.5, workArea: { x: 1500, y: 0, width: 1500, height: 1050 } };

check('Math.Round half to even', () => {
  assert.deepEqual([62.5, 63.5, 312.5, -0.5, 1.4, 1.6].map(web.roundHalfEven), [62, 64, 312, 0, 1, 2]);
});

check('125% right edge: a step to 890 DIP is applied at 880 (work area 1200 DIP)', () => {
  const fitted = web.fitWindowsPlacement({ monitor: 'DISPLAY1', x: 890, y: 40, width: 320, height: 240 }, 'usage', screen125);
  assert.deepEqual(fitted, { monitor: 'DISPLAY1', x: 880, y: 40, width: 320, height: 240 });
});

check('150% work area: a 1010 DIP width is applied at 1000', () => {
  const fitted = web.fitWindowsPlacement({ monitor: 'DISPLAY2', x: 0, y: 0, width: 1010, height: 300 }, 'clock', screen150);
  assert.deepEqual(fitted, { monitor: 'DISPLAY2', x: 0, y: 0, width: 1000, height: 300 });
});

check('habit tracker stops at 260 × 250; other widgets at 240 × 230', () => {
  assert.deepEqual(web.fitWindowsPlacement({ monitor: 'DISPLAY2', x: 0, y: 400, width: 240, height: 230 }, 'habit-daily', screen150),
    { monitor: 'DISPLAY2', x: 0, y: 400, width: 260, height: 250 });
  assert.deepEqual(web.fitWindowsPlacement({ monitor: 'DISPLAY2', x: 0, y: 400, width: 200, height: 200 }, 'calendar', screen150),
    { monitor: 'DISPLAY2', x: 0, y: 400, width: 240, height: 230 });
});

check('125% pixel grid: 50 DIP is stored as 49.6 (62.5 px rounds to 62)', () => {
  const fitted = web.fitWindowsPlacement({ monitor: 'DISPLAY1', x: 50, y: 40, width: 320, height: 250 }, 'clock', screen125);
  assert.deepEqual(fitted, { monitor: 'DISPLAY1', x: 49.6, y: 40, width: 320, height: 249.6 });
});

check('MiraBox keeps its proportions when the work area is smaller', () => {
  const fitted = web.fitWindowsPlacement({ monitor: 'DISPLAY1', x: 0, y: 0, width: 2400, height: 1200 }, 'mirabox', screen125);
  assert.equal(fitted.width, 1200);
  assert.equal(fitted.height, 600);
});

check('no screen: only the minimum is known', () => {
  assert.deepEqual(web.fitWindowsPlacement({ monitor: null, x: 5000, y: 5000, width: 100, height: 100 }, 'todo', null),
    { monitor: null, x: 5000, y: 5000, width: 240, height: 230 });
});

console.log(`${results.length} placement parity checks passed`);
