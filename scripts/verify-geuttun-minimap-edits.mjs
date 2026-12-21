// 그뚠웹 관제탑 미니맵 편집의 조합 검사(앱·에뮬레이터 불필요).
// 입력 경로(키보드·패드·끌기·화면 넘기기·모서리 손잡이) × 바꾼 축 × 화면 배율(100·125·150·혼합) × 다른 작성자가
// 그 사이에 바꾼 축을 표로 모두 돌리고, 그 위에 무작위 조합을 더 돌린다. 각 경우에 다음을 확인한다.
//  1. 기록하는 축은 사용자가 실제로 움직인 축뿐이다(같은 화면 끌기는 움직인 축만, 화면을 넘기면 화면·x·y, 손잡이는
//     바뀐 변만). 키보드와 패드는 한 축이다. 비율을 고정하는 런처의 크기 조절은 두 변을 함께 검사한다.
//  2. 저장되는 결과(사본 + 요청)는 최신 대기 요청에 사용자의 축을 얹어 그뚠뎃 계획(WindowsControlPlan.Place의 이식,
//     windowsPlacement.ts. C# 원본과의 대조는 verify-geuttun-windows-placement-parity.mjs)으로 맞춘 결과와 같다.
//     그래서 사용자가 바꾸지 않은 축은 다른 작성자의 최신 값을 그대로 따른다.
//  3. 다른 작성자의 변경이 없으면 미니맵 미리보기가 저장 결과와 같다(혼합 배율의 손잡이 포함).
//  4. 저장 결과는 다시 맞춰도 같고(그뚠뎃이 그대로 적용), 사용자의 입력이 있으면 요청은 비지 않는다(되돌리기 포함).
//  5. 대기 중인 화면 이동이 있는 위젯은 요청 위치(도착 화면)를 조작한다. 화면을 넘기지 않는 입력은 도착 화면에 남고,
//     기록하는 좌표는 도착 화면 기준이며, 원본 화면으로 돌아가지 않는다.
//  6. 화면 크기가 바뀐 뒤(해상도를 낮춤) 대기 위치가 보정되면, 휴대폰 미니맵이 자동으로 여는 화면은 보정된 위치가
//     실제로 그려지는 화면이다(보정 전 좌표가 가리키는 옆 화면이 아니다).
//   node scripts/verify-geuttun-minimap-edits.mjs [무작위 횟수]
import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import * as firestore from 'firebase/firestore';
import ts from 'typescript';

const root = new URL('../', import.meta.url);
async function load(path, aliases, cache = new Map()) {
  const url = new URL(path, root);
  if (cache.has(url.href)) return cache.get(url.href);
  const source = await readFile(url, 'utf8');
  if (url.pathname.endsWith('.json')) { const value = JSON.parse(source); cache.set(url.href, value); return value; }
  const { outputText } = ts.transpileModule(source, { compilerOptions: { module: ts.ModuleKind.CommonJS, target: ts.ScriptTarget.ES2022, esModuleInterop: true } });
  const local = {};
  for (const [, name] of outputText.matchAll(/require\("(\.{1,2}\/[^"]+)"\)/g)) {
    const target = new URL(name.endsWith('.json') ? name : name + '.ts', url);
    local[name] = await load(target.href, aliases, cache);
  }
  const exports = {};
  cache.set(url.href, exports);
  new Function('require', 'exports', outputText)((name) => {
    if (name in local) return local[name];
    if (name in aliases) return aliases[name];
    if (name === 'firebase/firestore') return firestore;
    throw new Error('Unexpected import ' + name + ' in ' + path);
  }, exports);
  return exports;
}
const control = await load('src/lib/geuttunControl.ts', {});
const plan = await load('src/app/propig/manage/devices/detail/windowsPlacement.ts', {});
const edits = await load('src/app/propig/manage/devices/detail/minimapEdits.ts', { '@/lib/geuttunControl': control });
const { mergePendingChanges, buildMinimapLayout, placementRect } = control;
const { fitWindowsPlacement, fitMergedPlacement } = plan;

const screen = (name, primary, scale, x, width, height, workHeight = height) => ({
  id: 'scr-' + name, name, primary, scale, bounds: { x, y: 0, width, height }, workArea: { x, y: 0, width, height: workHeight },
});
const SCREEN_SETS = {
  '100': [screen('D1', true, 1, 0, 1920, 1080, 1040)],
  '125': [screen('D1', true, 1.25, 0, 1500, 1000, 960)],
  '150': [screen('D1', true, 1.5, 0, 1500, 1050)],
  '125+150': [screen('D1', true, 1.25, 0, 1500, 1000, 960), screen('D2', false, 1.5, 1500, 1500, 1050)],
  '100+150(left)': [screen('D1', true, 1, 0, 1920, 1080, 1040), screen('D2', false, 1.5, -1500, 1500, 1050)],
};
const AXES = ['x', 'y', 'width', 'height'];
const close = (a, b) => Math.abs(a - b) <= 1e-6;
const samePlacement = (a, b) => a.monitor === b.monitor && AXES.every(axis => close(a[axis], b[axis]));
const show = (value) => JSON.stringify(value);

// Small deterministic random source, so a failure prints a seed that repeats it.
function rng(seed) {
  let state = seed >>> 0;
  return () => { state = (state * 1664525 + 1013904223) >>> 0; return state / 2 ** 32; };
}

/**
 * One case: the copy, writer B's pending request when A looks, A's input, and what B sends after A
 * computed its edit but before A's transaction reads. Returns null when the UI would refuse the input
 * (the PC rejects the placement), else the checked outcome.
 */
function runCase({ screens, kind, copy, seen, input, later }) {
  const layout = buildMinimapLayout(screens, [copy]);
  // What A's minimap shows: the copy with the pending request, fitted (LayoutMinimap.shownDraft).
  const raw = { ...copy, ...seen };
  const shown = fitWindowsPlacement(raw, kind, screens) ?? raw;
  const startRect = placementRect(shown, layout);
  let edit;
  let expectedAxes;
  if (input.path === 'key' || input.path === 'pad') {
    edit = edits.keyEdit(shown, input.key, input.shift, input.step, kind, layout);
    expectedAxes = [input.key === 'ArrowLeft' || input.key === 'ArrowRight' ? (input.shift ? 'width' : 'x') : (input.shift ? 'height' : 'y')];
  } else if (input.path === 'drag') {
    const dropped = { ...startRect, x: startRect.x + input.dx, y: startRect.y + input.dy };
    edit = edits.moveEdit(shown, startRect, dropped, layout);
    expectedAxes = edit.monitor !== undefined && edit.monitor !== shown.monitor
      ? ['monitor', 'x', 'y']
      : [...(input.dx ? ['x'] : []), ...(input.dy ? ['y'] : [])];
  } else {
    const dropped = { ...startRect, width: Math.max(1, startRect.width + input.dx), height: Math.max(1, startRect.height + input.dy) };
    edit = edits.resizeEdit(shown, startRect, dropped, layout, kind);
    expectedAxes = [...(input.dx ? ['width'] : []), ...(input.dy ? ['height'] : [])];
  }
  if (!edit || Object.keys(edit).length === 0) return { skipped: 'no movement' };
  // 1. Only the axes the user moved.
  assert.deepEqual(Object.keys(edit).sort(), [...expectedAxes].sort(), `recorded axes ${show(edit)} for ${show(input)}`);
  // The minimap does not offer an input the PC would reject.
  const preview = fitWindowsPlacement({ ...copy, ...seen, ...edit }, kind, screens);
  if (!preview) return { skipped: 'rejected input' };

  // Writer B's later request goes through the same merge and fit.
  let latest = seen;
  if (later && Object.keys(later).length) {
    const merged = fitMergedPlacement(mergePendingChanges(seen, later, copy), copy, kind, screens);
    if (!merged) return { skipped: 'rejected later write' };
    latest = merged;
  }
  // A's transaction: merge with the latest pending request, then fit (LayoutMinimap send → adjust).
  const merged = mergePendingChanges(latest, edit, copy);
  const request = fitMergedPlacement(merged, copy, kind, screens);
  assert.ok(request, `the request fits ${show({ latest, edit })}`);
  assert.ok(Object.keys(request).length > 0, 'a user input never makes an empty request');
  const stored = { ...copy, ...request };
  // 2. Same as the 그뚠뎃 plan of the latest values with the user's axes on top.
  const planned = fitWindowsPlacement({ ...copy, ...latest, ...edit }, kind, screens);
  assert.ok(samePlacement(stored, planned), `stored ${show(stored)} = plan ${show(planned)} for ${show({ latest, edit })}`);
  // 5. A pending move to another screen is edited where it goes: an input that does not cross screens
  // keeps that screen (not the copy's), and the stored placement is relative to it.
  if (seen.monitor !== undefined && seen.monitor !== copy.monitor && !('monitor' in edit) && !(later && 'monitor' in later)) {
    assert.equal(stored.monitor, seen.monitor, `an edit on a pending move to ${seen.monitor} stays there (${show({ seen, edit, stored })})`);
    assert.equal(shown.monitor, seen.monitor, 'the shown (edited) placement is the pending one');
  }
  // 4. What is stored is what the PC keeps.
  assert.ok(samePlacement(fitWindowsPlacement(stored, kind, screens), stored), `stored is a fixed point ${show(stored)}`);
  // Axes the user did not touch follow the latest request: B's later value survives A's submission.
  for (const axis of AXES) {
    if (axis in edit || !(later && axis in later)) continue;
    const withoutA = fitWindowsPlacement({ ...copy, ...latest }, kind, screens);
    // When A's own axes do not push this axis (fitting), it is exactly the latest value.
    const pushed = !close(planned[axis], withoutA[axis]);
    if (!pushed) assert.ok(close(stored[axis], withoutA[axis]), `${axis} keeps B's latest ${withoutA[axis]}, got ${stored[axis]}`);
  }
  // 3. Without a later write, the preview is what gets stored.
  if (!later || Object.keys(later).length === 0) assert.ok(samePlacement(preview, stored), `preview ${show(preview)} = stored ${show(stored)}`);
  return { stored };
}

const KEYS = ['ArrowLeft', 'ArrowRight', 'ArrowUp', 'ArrowDown'];
const kinds = ['clock', 'habit-daily'];
let runs = 0;
let skipped = 0;
const table = new Map();
const count = (key) => table.set(key, (table.get(key) ?? 0) + 1);

function copyOn(screens, which, kind, random) {
  const target = screens[which % screens.length];
  const work = { width: target.workArea.width / target.scale, height: target.workArea.height / target.scale };
  const width = 260 + Math.floor(random() * 300);
  const height = 250 + Math.floor(random() * 220);
  const placement = { monitor: target.name, x: Math.floor(random() * (work.width - width)), y: Math.floor(random() * (work.height - height)), width, height };
  return fitWindowsPlacement(placement, kind, screens);
}

function inputsFor(screens) {
  const list = [];
  for (const key of KEYS) for (const shift of [false, true]) {
    list.push({ path: 'key', key, shift, step: 10 }, { path: 'pad', key, shift, step: 1 });
  }
  for (const [dx, dy] of [[37, 0], [0, -29], [41, 23], [-55, 0]]) list.push({ path: 'drag', dx, dy }, { path: 'handle', dx, dy });
  if (screens.length > 1) list.push({ path: 'drag', dx: 1700, dy: 0 }, { path: 'drag', dx: -1700, dy: 12 }, { path: 'handle', dx: 1400, dy: 0 });
  return list;
}

const LATER = [null, { x: 600 }, { y: 320 }, { width: 330 }, { height: 500 }, { x: 520, height: 300 }];

// A launcher resize changes both axes. Ordinary widgets above still edit only the requested axes.
const launcher = 'quick-launcher';
const strip = { monitor: 'D1', x: 20, y: 20, width: 44, height: 187 };
const desktop = SCREEN_SETS['100'];
const layout = buildMinimapLayout(desktop, [strip]);
const startRect = placementRect(strip, layout);
const request = (edit, copy = strip, screens = desktop) => fitMergedPlacement(edit, copy, launcher, screens);
const step = (key, shift = true) => edits.keyEdit(strip, key, shift, 10, launcher, layout);
assert.deepEqual(request(step('ArrowRight', false)), { x: 30 });
assert.deepEqual(request(step('ArrowRight')), { width: 54, height: 230 });
assert.deepEqual(request(step('ArrowLeft')), { width: 34, height: 144 });
assert.deepEqual(request(step('ArrowDown')), { width: 46, height: 197 });
assert.equal(step('Tab'), null);
assert.deepEqual(request(edits.keyEdit(strip, 'ArrowRight', true, 1, launcher, layout)), { width: 45, height: 191 });
const handle = (dx, dy) => edits.resizeEdit(strip, startRect, {
  ...startRect, width: startRect.width + dx, height: startRect.height + dy,
}, layout, launcher);
assert.deepEqual(handle(0.1, 0), {});
assert.deepEqual(request(handle(44, 0)), { width: 88, height: 374 });
assert.deepEqual(request(handle(1, 187)), { width: 88, height: 374 });
assert.deepEqual(request(handle(-40, 0)), { width: 22, height: 94 });
assert.deepEqual(request(handle(200, 0)), { width: 132, height: 561 });
const pendingSize = { width: 88, height: 374 };
assert.deepEqual(request(mergePendingChanges(pendingSize, step('ArrowRight', false), strip)), { ...pendingSize, x: 30 });

// DeviceRegistry.Copy rounds each DIP to one decimal. Moving 280 px at 150% must not add a resize.
const copy150 = { ...strip, height: 186.7 };
assert.deepEqual(request({ x: 30 }, copy150, SCREEN_SETS['150']), { x: 30 });
const anchored = { ...copy150, x: 500.7 };
const resize = request({ width: 34, height: 144.5 }, anchored, SCREEN_SETS['150']);
assert.deepEqual(resize, { width: 34, height: 144.666667 }, 'a resize does not add a rounded x position');
const mixed = SCREEN_SETS['100+150(left)'];
const absolute = { ...strip, monitor: null, x: -800, width: 66, height: 280 };
const mixedLayout = buildMinimapLayout(mixed, [absolute]);
const double = edits.keyEdit(absolute, 'ArrowRight', true, 66, launcher, mixedLayout);
assert.deepEqual(request(double, absolute, mixed), { width: 132, height: 561 });
const largest = edits.keyEdit(absolute, 'ArrowRight', true, 200, launcher, mixedLayout);
assert.deepEqual(request(largest, absolute, mixed), { width: 198, height: 842 });
console.log('PASS launcher keyboard, pad, handle, pending size, rounded copy and mixed DPI');

const retired = await load('src/app/propig/manage/retiredWidgets.ts', { '@/lib/geuttunControl': control });
const history = [launcher, 'dock', 'habit-stats', 'unknown'].map(widgetId => ({ target: 'widget', widgetId }));
for (const copies of [null, [], [{ id: launcher, kind: launcher }]]) {
  assert.deepEqual(retired.shownRequests('windows', history, copies), [history[0], history[2]]);
}
console.log('PASS launcher history with and without the current copy, preserving older habit requests');

// The full table.
for (const [setName, screens] of Object.entries(SCREEN_SETS)) {
  for (const kind of kinds) {
    for (let which = 0; which < screens.length; which++) {
      const random = rng(setName.length * 97 + which * 13 + kind.length);
      const copy = copyOn(screens, which, kind, random);
      // What another tab sent and is waiting: nothing, a step, a size, or a move to another screen.
      const other = screens.find(entry => entry.name !== copy.monitor);
      const pendings = [{}, { x: copy.x + 9.6 }, { height: copy.height + 30 }, ...(other ? [{ monitor: other.name, x: 100, y: 80 }] : [])];
      for (const seen of pendings) {
        for (const input of inputsFor(screens)) {
          for (const later of LATER) {
            const result = runCase({ screens, kind, copy, seen, input, later });
            runs += 1;
            if (result.skipped) skipped += 1;
            else {
              count(`${input.path} · ${setName} · ${later ? Object.keys(later).join('+') : 'no later write'}`);
              if (seen.monitor) count(`pending move to another screen · ${input.path} · ${setName}`);
            }
          }
        }
      }
    }
  }
}

// The revert from the review: the copy is at x 600, the pending request at 609.6 (125%); one step left
// shows x 600 again and must be sent as an explicit revert, not an empty request.
{
  const screens = SCREEN_SETS['125'];
  const copy = { monitor: 'D1', x: 600, y: 160, width: 320, height: 240 };
  const result = runCase({ screens, kind: 'clock', copy, seen: { x: 609.6 }, input: { path: 'key', key: 'ArrowLeft', shift: false, step: 10 }, later: null });
  assert.ok(samePlacement(result.stored, copy), 'reverted to the copy');
  console.log('PASS explicit revert of a pending move (x 609.6 → 600 at 125%) is a valid request');
}

// 6. Auto screen choice after a screen got smaller: the screen the minimap opens is the one the fitted
// pending placement is drawn on (LayoutMinimap's focusScreen: screenAtRect of the fitted work placement).
{
  let checked = 0;
  let wouldMiss = 0;
  const random = rng(181_8);
  const sizes = [[2560, 1440, 1.25], [1920, 1080, 1], [1600, 900, 1.25], [1280, 720, 1], [3840, 2160, 1.5], [1366, 768, 1]];
  for (let index = 0; index < 2000; index++) {
    const [w1, h1, s1] = sizes[Math.floor(random() * sizes.length)];
    const [w0, h0, s0] = sizes[Math.floor(random() * sizes.length)];
    const [w2, h2, s2] = sizes[Math.floor(random() * sizes.length)];
    const kind = kinds[Math.floor(random() * kinds.length)];
    // Left DISPLAY2, centre DISPLAY1 (primary), right DISPLAY3 touching DISPLAY1's (new) right edge.
    const before = [screen('D2', false, s2, -w2, w2, h2, h2 - 40), screen('D1', true, s1, 0, w1, h1, h1 - 40), screen('D3', false, s0, w1, w0, h0, h0 - 40)];
    const work = { width: (w1 / s1), height: ((h1 - 40) / s1) };
    const pending = { monitor: 'D1', x: Math.round(random() * Math.max(0, work.width - 340)), y: Math.round(random() * Math.max(0, work.height - 260)), width: 340, height: 260 };
    // The resolution of D1 drops (or not); D3 moves to its new right edge.
    const [nw, nh] = sizes.filter(([sw]) => sw <= w1)[Math.floor(random() * sizes.filter(([sw]) => sw <= w1).length)];
    const after = [before[0], screen('D1', true, s1, 0, nw, nh, nh - 40), screen('D3', false, s0, nw, w0, h0, h0 - 40)];
    const copy = { monitor: 'D2', x: 20, y: 20, width: 340, height: 260 };
    const layout = buildMinimapLayout(after, [copy]);
    const fitted = fitWindowsPlacement(pending, kind, after);
    if (!fitted) continue;
    const auto = edits.screenAtRect(placementRect(fitted, layout), layout.displays);
    assert.equal(auto?.display.name, fitted.monitor, `the auto screen is where the fitted request is drawn (${show({ pending, fitted, after: [nw, nh, s1] })})`);
    const naive = edits.screenAtRect(placementRect(pending, layout), layout.displays);
    if (naive?.display.name !== fitted.monitor) wouldMiss += 1;
    checked += 1;
  }
  assert.ok(wouldMiss > 0, 'some cases would open the wrong screen with the unfitted request');
  console.log(`PASS auto screen after a screen got smaller: ${checked} cases, the fitted request's screen each time (${wouldMiss} would have opened another screen with the unfitted coordinates)`);
}

// Random combinations.
const extra = Number(process.argv[2] ?? 3000);
const random = rng(20261203);
const setNames = Object.keys(SCREEN_SETS);
for (let index = 0; index < extra; index++) {
  const screens = SCREEN_SETS[setNames[Math.floor(random() * setNames.length)]];
  const kind = kinds[Math.floor(random() * kinds.length)];
  const copy = copyOn(screens, Math.floor(random() * 2), kind, random);
  const pick = (values) => values[Math.floor(random() * values.length)];
  const randomAxes = () => {
    const change = {};
    for (const axis of AXES) if (random() < 0.3) change[axis] = Math.round((axis === 'x' || axis === 'y' ? random() * 900 : 240 + random() * 500) * 10) / 10;
    return change;
  };
  const seen = randomAxes();
  const path = pick(['key', 'pad', 'drag', 'handle']);
  const input = path === 'key' || path === 'pad'
    ? { path, key: pick(KEYS), shift: random() < 0.5, step: path === 'pad' && random() < 0.5 ? 1 : 10 }
    : { path, dx: random() < 0.25 ? 0 : Math.round((random() - 0.5) * 800), dy: random() < 0.25 ? 0 : Math.round((random() - 0.5) * 500) };
  const later = random() < 0.2 ? null : randomAxes();
  try {
    const result = runCase({ screens, kind, copy, seen, input, later });
    runs += 1;
    if (result.skipped) skipped += 1;
  } catch (error) {
    console.error('FAIL random case', index, show({ screens: screens.map(entry => entry.name + '@' + entry.scale), kind, copy, seen, input, later }));
    throw error;
  }
}

console.log('Table (input path · screens · later write by another writer): cases checked');
for (const [key, value] of [...table.entries()].sort()) console.log(`  ${key}: ${value}`);
console.log(`PASS ${runs - skipped} combinations checked (${skipped} skipped where the UI refuses the input or there is no movement), ${extra} of them random`);
