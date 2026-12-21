// Local launcher integration test. Run from the repository root after building WidgetChecks.
// Set GEUTTUN_WINDOWS_FIXTURE_DLL, GEUTTUN_EMULATOR_JAR, GEUTTUN_JAVA and CHROME_PATH
// to existing absolute paths. Requires Windows, two different monitor scales and free 127.0.0.1:8191.
// The browser mounts the actual minimap and widget options. Only the Firebase bootstrap is
// replaced with a loopback demo database. Both clients share one synthetic emulator identity.
// node scripts/verify-geuttun-launcher-roundtrip.mjs
import assert from 'node:assert/strict';
import { spawn } from 'node:child_process';
import { once } from 'node:events';
import { createServer } from 'node:http';
import { mkdtemp, readFile, realpath, rename, rm, writeFile } from 'node:fs/promises';
import { existsSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { resolve, join, dirname, basename, isAbsolute } from 'node:path';
import { createRequire } from 'node:module';
import { randomUUID } from 'node:crypto';
import { setTimeout as pause } from 'node:timers/promises';
const require = createRequire(import.meta.url);
const { chromium } = require('playwright-core');
const { build } = require('esbuild');
const { createMockUserToken } = require('@firebase/util');

const env = process.env;
const root = process.cwd();
const dll = env.GEUTTUN_WINDOWS_FIXTURE_DLL;
const project = 'demo-propig-launcher';
const uid = 'fixture-launcher';
const device = randomUUID().replaceAll('-', '');
const host = '127.0.0.1';
const port = 8191;
const mock = createMockUserToken({ sub: uid }, project);
assert.equal(process.platform, 'win32');
for (const file of [dll, env.GEUTTUN_EMULATOR_JAR, env.GEUTTUN_JAVA, env.CHROME_PATH, 'firestore.rules']) {
  assert.ok(file && existsSync(file), 'Missing local test dependency: ' + file);
}
for (const file of [dll, env.GEUTTUN_EMULATOR_JAR, env.GEUTTUN_JAVA, env.CHROME_PATH]) assert.ok(isAbsolute(file));
const work = await mkdtemp(join(tmpdir(), 'geuttun-launcher-'));
const nodeModules = resolve(dirname(require.resolve('react')), '..');
let browser, web, wpf, emulator;
let sequence = 0;
function start(exe, args) {
  const child = spawn(exe, args, { cwd: work, windowsHide: true, stdio: ['ignore', 'pipe', 'pipe'] });
  const run = { child, log: '', exited: once(child, 'close') };
  const append = (data) => {
    run.log = (run.log + data).slice(-8000);
  };
  child.stdout.on('data', append);
  child.stderr.on('data', append);
  return run;
}
async function startEmulator() {
  const probe = createServer();
  probe.listen(port, host);
  await once(probe, 'listening');
  await new Promise((resolve) => probe.close(resolve));
  // Some Java emulator packages omit the Korean rule diagnostic bundle. Limit locale and scratch files to this child.
  emulator = start(env.GEUTTUN_JAVA, [
    '-Duser.language=en',
    '-Duser.country=US',
    '-Duser.home=' + work,
    '-Djava.io.tmpdir=' + work,
    '-jar',
    env.GEUTTUN_EMULATOR_JAR,
    '--host',
    host,
    '--port',
    String(port),
    '--project_id',
    project,
    '--rules',
    resolve('firestore.rules'),
  ]);
  for (let i = 0; i < 500; i++) {
    if (/Dev App Server is now running|API endpoint: http:\/\/127.0.0.1:8191/.test(emulator.log)) return;
    if (emulator.child.exitCode != null) break;
    await pause(50);
  }
  throw new Error('Emulator failed to start: ' + emulator.log);
}
async function wait(name) {
  for (let i = 0; i < 700; i++) {
    const file = join(work, name + '.json');
    if (existsSync(file)) return JSON.parse(await readFile(file, 'utf8'));
    if (wpf.child.exitCode != null || wpf.child.signalCode != null) break;
    await pause(50);
  }
  throw new Error('No fixture response for ' + name + ' (exit ' + wpf.child.exitCode + '): ' + wpf.log);
}
async function startWpf() {
  await writeFile(
    join(work, 'session.fixture.json'),
    JSON.stringify({
      uid,
      device,
      refresh: 'mock-only',
      launcherMock: mock,
      sequence: String(sequence),
      project,
      alias: 'QA launcher',
    }),
  );
  wpf = start('dotnet', [dll, '--windows-control-fixture', work]);
  const snapshot = await wait('ready-' + sequence);
  assert.ok(snapshot.launcherOpen && snapshot.pixels, 'actual WPF launcher is visible on its private desktop');
  return snapshot;
}
async function step(mode = 'sync', extra = {}) {
  const id = sequence++;
  const file = join(work, 'command-' + id + '.json');
  await writeFile(file + '.tmp', JSON.stringify({ mode, ...extra }));
  await rename(file + '.tmp', file);
  return wait('result-' + id);
}
async function stopWpf() {
  if (!wpf) return;
  if (wpf.child.exitCode != null) throw new Error('WPF fixture exited before stop: ' + wpf.child.exitCode);
  await step('stop');
  const [code] = await wpf.exited;
  assert.equal(code, 0, wpf.log);
  wpf = null;
}

async function openWeb() {
  // A small test page avoids starting Next, its account provider or any other product services.
  const bundle = await build({
    stdin: {
      contents: `import React from 'react';
import { createRoot } from 'react-dom/client';
import { db } from '@/firebase/config';
import WidgetOptions from '@/app/propig/manage/devices/detail/WidgetOptions';
import LayoutMinimap from '@/app/propig/manage/devices/detail/LayoutMinimap';
import { subscribeDevice, subscribeDeviceWidgets, subscribeDeviceDisplays } from '@/lib/geuttunDevices';
import { subscribeChangeRequests } from '@/lib/geuttunChangeRequests';
import { latestRequestByWidget } from '@/lib/geuttunControl';
import { sendWidgetRequest } from '@/app/propig/manage/controlUi';
import { fitMergedPlacement, fitWindowsPlacement } from '@/app/propig/manage/devices/detail/windowsPlacement';
const uid = FIXTURE_UID, device = FIXTURE_DEVICE, kind = 'quick-launcher';
const root = createRoot(document.getElementById('root'));
let widgets = [], displays = [], requests = [], record = null;
const fail = e => { window.problem = String(e); };
const render = () => {
  const widget = widgets.find(w=>w.kind === kind);
  const latest = latestRequestByWidget(requests);
  const request = latest.get(kind);
  if (!record || !widget || !displays.length) return;
  window.report = { widget, displays, request:request && { id:request.id, status:request.status, changes:request.changes, reason:request.reason, baseVersion:request.baseVersion } };
  window.place = changes => sendWidgetRequest(uid, device, widget, changes,
    (merged, original) => {
      const next = fitMergedPlacement(merged, original, kind, displays);
      if (!next) throw Error('placement rejected');
      return next;
    });
  window.preview = changes => fitWindowsPlacement({ ...widget, ...changes }, kind, displays);
  root.render(<><LayoutMinimap uid={uid} deviceId={device} widgets={widgets} displays={displays}
    latest={latest} selectedId={widget.id} onSelect={()=>{}} now={Date.now()} />
    <WidgetOptions uid={uid} device={record} widget={widget} request={request ?? null} accountTheme={null} now={Date.now()} />
  </>);
};
subscribeDevice(db,uid,device,s=>{record=s.value;render();}, fail);
subscribeDeviceWidgets(db,uid,device,s=>{widgets=s.value;render();}, fail);
subscribeDeviceDisplays(db,uid,device,s=>{displays=s.value;render();}, fail);
subscribeChangeRequests(db,uid,device,rows=>{requests=rows;render();}, fail);
`,
      resolveDir: root,
      loader: 'tsx',
    },
    jsx: 'automatic',
    bundle: true,
    write: false,
    outdir: 'out',
    platform: 'browser',
    nodePaths: [nodeModules],
    tsconfig: resolve('tsconfig.json'),
    loader: { '.css': 'local-css' },
    define: {
      'process.env': '{}',
      'process.env.NODE_ENV': '"production"',
      FIXTURE_UID: JSON.stringify(uid),
      FIXTURE_DEVICE: JSON.stringify(device),
    },
    plugins: [
      {
        name: 'fixture',
        setup(b) {
          b.onResolve({ filter: /^@\/firebase\/config$/ }, () => ({ path: 'demo', namespace: 'fixture' }));
          b.onLoad({ filter: /.*/, namespace: 'fixture' }, () => ({
            resolveDir: root,
            contents: `
        import { initializeApp } from 'firebase/app';
        import { getFirestore, connectFirestoreEmulator } from 'firebase/firestore';
        const app = initializeApp({projectId:'${project}', apiKey:'demo-key', appId:'demo-launcher'});
        export const db = getFirestore(app,'pppp');
        connectFirestoreEmulator(db, '127.0.0.1', 8191, {mockUserToken:'${mock}'});
      `,
          }));
        },
      },
    ],
  });
  const js = bundle.outputFiles.find((file) => file.path.endsWith('.js')).contents;
  const css = bundle.outputFiles.find((file) => file.path.endsWith('.css')).contents;
  web = createServer((req, res) => {
    if (req.url === '/main.js') return res.writeHead(200, { 'Content-Type': 'text/javascript' }).end(js);
    if (req.url === '/main.css') return res.writeHead(200, { 'Content-Type': 'text/css' }).end(css);
    res
      .writeHead(200, { 'Content-Type': 'text/html; charset=utf-8' })
      .end('<link rel="stylesheet" href="/main.css"><main id="root"></main><script src="/main.js"></script>');
  });
  web.listen(0, host);
  await once(web, 'listening');
  const origin = 'http://' + host + ':' + web.address().port;
  const endpoints = [origin, 'http://' + host + ':' + port];
  browser = await chromium.launch({
    executablePath: env.CHROME_PATH,
    headless: true,
    chromiumSandbox: true,
    proxy: { server: 'http://127.0.0.1:1', bypass: '<-loopback>,' + endpoints.map((url) => new URL(url).host).join(',') },
  });
  const context = await browser.newContext({ viewport: { width: 1500, height: 1030 }, locale: 'ko-KR', serviceWorkers: 'block' });
  await context.route('**/*', (route) => {
    const url = new URL(route.request().url());
    if (endpoints.includes(url.origin)) return route.continue();
    blocked.push(url.origin);
    return route.abort();
  });
  await context.routeWebSocket(/.*/, (socket) => {
    blocked.push('socket');
    socket.close();
  });
  const page = await context.newPage();
  page.setDefaultTimeout(12000);
  page.on('pageerror', (e) => {
    console.error('Page error', e.stack);
    blocked.push('pageerror');
  });
  page.on('console', (m) => {
    if (m.type() === 'error') console.error(m.text().slice(0, 220));
  });
  await page.goto(origin);
  await page.waitForFunction(() => window.report || window.problem);
  assert.equal(await page.evaluate(() => window.problem), undefined);
  await page.locator('[data-widget-id="quick-launcher"]').waitFor();
  return page;
}
const blocked = [];

try {
  await startEmulator();
  await startWpf();
  await step();
  const initial = await step();
  const page = await openWeb();
  const report = () => page.evaluate(() => window.report);
  const { displays } = await report();
  const primary = displays.find((d) => d.primary);
  const other = displays.find((d) => d.scale !== primary.scale);
  assert.ok(other, 'Mixed-DPI round trip requires displays with different scale factors.');
  console.log('Displays', displays.map((d) => d.name + '@' + d.scale).join(', '));
  const target = page.locator('[data-widget-id="quick-launcher"]');
  await page.locator('summary').filter({ hasText: '정밀 조절' }).first().click();

  const button = (name) => page.getByRole('button', { name, exact: true });
  const keys = async (...names) => {
    for (const key of names) await target.press(key);
    await target.press('Enter');
  };
  const place = (changes) => page.evaluate((change) => window.place(change), changes);
  const pixels = (rect) => {
    const screen = rect.monitor == null ? primary : displays.find((d) => d.name === rect.monitor);
    const { x, y } = rect.monitor == null ? { x: 0, y: 0 } : screen.workArea;
    return [x + rect.x * screen.scale, y + rect.y * screen.scale, rect.width * screen.scale, rect.height * screen.scale].map(
      Math.round,
    );
  };
  assert.deepEqual(initial.pixels, pixels((await report()).widget));
  const verified = new Set();
  async function check(label, perform, checkInput = () => {}) {
    const before = await report();
    const version = before.widget.version;
    await perform();
    await page.waitForFunction(
      (id) => window.report.request?.status === 'pending' && window.report.request.id !== id,
      before.request?.id,
    );
    const { request } = await report();
    const id = request.id;
    assert.ok(!verified.has(id), 'unique request');
    assert.equal(request.baseVersion, version);
    checkInput(request.changes);
    const expected = await page.evaluate(() => window.preview(window.report.request.changes));
    const want = pixels(expected);
    const applied = await step();
    await page.waitForFunction(
      (id) => window.report.request?.id === id && ['applied', 'rejected'].includes(window.report.request.status),
      id,
    );
    assert.equal((await report()).request.status, 'applied', label + ' ' + (await report()).request.reason);
    await page.waitForFunction((v) => window.report.widget.version > v, version);
    await page.locator('[data-widget-id="quick-launcher"][aria-label*="적용됨"]').waitFor();
    // Allow WPF's delayed layout persistence to run, then sync again to catch drift.
    await pause(650);
    const stable = await step();
    const after = await report();
    for (const state of [applied, stable]) {
      assert.ok(state.launcherOpen && !state.pending && !state.controller, label);
      assert.deepEqual(state.pixels, want, label + ' live pixels');
      if (expected.monitor != null) assert.equal(state.dpi, displays.find((d) => d.name === expected.monitor).scale);
      if (request.changes.items) {
        assert.equal(state.dropHint, request.changes.items.includes('drop-hint'));
        assert.deepEqual(state.copy.Items, request.changes.items);
        assert.deepEqual(after.widget.items, request.changes.items);
      }
      const { Monitor: monitor, X: x, Y: y, Width: width, Height: height } = state.copy;
      assert.deepEqual(pixels({ monitor, x, y, width, height }), want, label + ' persisted pixels');
      assert.equal(monitor, expected.monitor);
    }
    assert.equal(after.request.id, id);
    assert.equal(after.widget.version, version + 1, label + ' version drift');
    assert.equal(after.widget.monitor, expected.monitor);
    assert.deepEqual(pixels(after.widget), want, label + ' device copy in browser');
    assert.deepEqual(blocked, []);
    verified.add(id);
    console.log('PASS', label, expected.monitor, want.join(','), 'v' + after.widget.version);
    return stable;
  }
  await check(
    'keyboard move',
    () => keys('ArrowLeft'),
    (changes) => {
      assert.equal(changes.width, undefined);
      assert.equal(changes.height, undefined);
    },
  );
  await check(
    'keyboard shrink',
    () => keys('Shift+ArrowLeft'),
    (changes) => {
      assert.ok(Math.abs(changes.width - 34) <= 0.5 / primary.scale);
      assert.equal(changes.x, undefined);
    },
  );
  await check(
    'pad enlarge',
    async () => {
      await button('너비 +').click();
      await button('요청 보내기').click();
    },
    (changes) => assert.equal(changes.width, 44),
  );
  // Move the real SVG control through the monitor boundary with a browser pointer.
  await check(
    'drag to different DPI',
    async () => {
      await target.scrollIntoViewIfNeeded();
      const drag = await target.evaluate((node, display) => {
        const item = node.querySelector('rect');
        const from = item.getBoundingClientRect();
        const work = display.workArea;
        const to = new DOMPoint(work.x + 100, work.y + 150).matrixTransform(node.getScreenCTM());
        return [from.x + from.width / 2, from.y + from.height / 2, to.x, to.y];
      }, other);
      await page.mouse.move(drag[0], drag[1]);
      await page.mouse.down();
      await page.mouse.move(drag[2], drag[3], { steps: 8 });
      await page.mouse.up();
    },
    (changes) => assert.equal(changes.monitor, other.name),
  );
  await check('resize on different DPI', () => keys('Shift+ArrowLeft'));
  const prior = await report();
  await stopWpf();
  const reopened = await startWpf();
  assert.equal(reopened.dpi, other.scale);
  assert.deepEqual(reopened.pixels, pixels(prior.widget), 'mixed-DPI placement after restart');
  await step();
  await pause(650);
  const resumed = await step();
  assert.deepEqual(resumed.pixels, pixels(prior.widget), 'settled mixed-DPI placement after restart');
  assert.equal((await report()).widget.version, prior.widget.version, 'restart version drift');
  console.log('PASS restart', resumed.pixels.join(','));
  await check('double size', () => place({ width: 88, height: 374 }));
  for (const d of displays.filter((d) => d !== primary && d !== other)) {
    await check('display switch', () => place({ monitor: d.name, x: 40, y: 50 }));
  }
  await check('return to primary', () => place({ monitor: primary.name, x: 100, y: 100 }));
  await check('minimum', () => place({ width: 22, height: 93.5 }));
  await check('touch preset', () => place({ width: 57.2, height: 243.1 }));
  await check('maximum', () => place({ width: 132, height: 561 }));
  await check('default', () => place({ width: 44, height: 187 }));
  await check(
    'corner handle',
    async () => {
      const handle = target.locator('rect[aria-hidden="true"]');
      await handle.scrollIntoViewIfNeeded();
      const box = await handle.boundingBox();
      assert.ok(box);
      const x = box.x + box.width / 2;
      const y = box.y + box.height / 2;
      await page.mouse.move(x, y);
      await page.mouse.down();
      await page.mouse.move(x, y + 24, { steps: 6 });
      await page.mouse.up();
    },
    (changes) => assert.ok(changes.width > 44 && changes.height > 187),
  );
  const scale = other.scale / primary.scale;
  await check('absolute coordinates on secondary', () =>
    place({
      monitor: null,
      x: (other.workArea.x + 80) / primary.scale,
      y: (other.workArea.y + 40) / primary.scale,
      width: 44 * scale,
      height: 187 * scale,
    }),
  );
  await check('named primary after absolute placement', () =>
    place({ monitor: primary.name, x: 100, y: 100, width: 44, height: 187 }),
  );
  // Remove a display only from the fixture's enumeration between submission and claim.
  const home = await report();
  const remote = await place({ monitor: other.name, x: 160, y: 70 });
  await page.waitForFunction((id) => window.report.request?.id === id && window.report.request.status === 'pending', remote.requestId);
  const rejected = await step('sync', { detached: other.name });
  await page.waitForFunction(
    (id) => window.report.request?.id === id && window.report.request.status === 'rejected',
    remote.requestId,
  );
  const result = await report();
  assert.equal(result.request.reason, 'invalid');
  assert.equal(result.widget.version, home.widget.version);
  assert.deepEqual(rejected.pixels, pixels(home.widget));
  assert.deepEqual((await step()).pixels, pixels(home.widget));
  console.log('PASS simulated disconnection rejected, original placement preserved');
  for (const visible of [false, true]) {
    await check(
      'drop hint ' + visible,
      async () => {
        const checkbox = page.getByRole('checkbox', { name: '드롭 안내 문구' });
        assert.equal(await checkbox.isChecked(), !visible);
        await checkbox.click();
        await button('옵션 요청 보내기').click();
      },
      (changes) => assert.deepEqual(changes.items, visible ? ['drop-hint'] : []),
    );
  }
  await stopWpf();
  assert.deepEqual(blocked, []);
  console.log('PASS', verified.size, 'applied launcher requests, one rejected, zero blocked browser requests');
} catch (error) {
  console.error(
    String(error.stack ?? error)
      .replaceAll(mock, 'fixture')
      .slice(-3800),
  );
  if (emulator?.log.includes('Caused by:'))
    console.error(
      emulator.log
        .split('\n')
        .filter((l) => l.startsWith('Caused by:'))
        .slice(-3),
    );
  process.exitCode = 1;
} finally {
  try {
    try {
      await browser?.close();
    } finally {
      if (web?.listening) web.close();
      await stopWpf();
    }
  } finally {
    if (emulator && emulator.child.exitCode == null) {
      emulator.child.kill();
      await emulator.exited;
    }
    // Only remove the uniquely owned fixture directory after the WPF process has closed.
    const expected = join(await realpath(tmpdir()), basename(work));
    if (!wpf && /^geuttun-launcher-[A-Za-z0-9]{6}$/.test(basename(work)) && (await realpath(work)) === expected)
      await rm(expected, { recursive: true, maxRetries: 3 });
  }
}
