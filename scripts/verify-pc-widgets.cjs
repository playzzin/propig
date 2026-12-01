// The real snapshot decoder and React widgets run against local readings and simulated time.
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');
const { createRequire } = require('node:module');

const repo = path.resolve(__dirname, '..');
const runtime = createRequire(path.join(process.env.PROPIG_TEST_RUNTIME || repo, 'package.json'));
const qa = process.env.PROPIG_QA_TOOLS ? createRequire(path.join(process.env.PROPIG_QA_TOOLS, 'package.json')) : runtime;
const ts = runtime('typescript');
const React = qa('react');
const { create, act } = qa('react-test-renderer');
const { renderToString } = qa('react-dom/server');
const widgets = path.join(repo, 'src/app/propig/pc-widgets');
const icons = new Proxy({}, {
  get: (cache, name) => cache[name] ??= function Icon(props) { return React.createElement('svg', { ...props, 'data-icon': name }); },
});

function load(name, replacements = {}, globals = {}) {
  const filename = path.join(widgets, name);
  const source = fs.readFileSync(filename, 'utf8');
  const { outputText } = ts.transpileModule(source, {
    fileName: filename,
    compilerOptions: { target: ts.ScriptTarget.ES2022, jsx: ts.JsxEmit.ReactJSX, module: ts.ModuleKind.CommonJS, esModuleInterop: true },
  });
  const exports = {};
  function importFixture(id) {
    if (Object.hasOwn(replacements, id)) return replacements[id];
    if (id === 'react' || id === 'react/jsx-runtime') return qa(id);
    if (id.endsWith('.module.css')) return {};
    if (id === 'lucide-react') return icons;
    throw new Error(`Unexpected widget dependency: ${id}`);
  }
  vm.compileFunction(outputText, ['exports', 'require', ...Object.keys(globals)], { filename })(exports, importFixture, ...Object.values(globals));
  return exports;
}

const contract = load('pcSnapshot.ts');
const clock = load('ClockCalendar.tsx');
const forecast = load('forecast.ts');
const notes = load('UsageNotes.tsx');
const speedTest = load('measureInternetSpeed.ts');
const speedTestView = load('InternetSpeedTest.tsx', { './measureInternetSpeed': speedTest });
const systemHistory = load('SystemUsageHistory.tsx');
const panels = load('DevicePanels.tsx', { './InternetSpeedTest': speedTestView, './SystemUsageHistory': systemHistory, './pcSnapshot': contract });
const sourceTime = Date.parse('2024-02-29T14:59:00Z'); // 23:59 on leap day in Korea
const layoutId = 1_812_365_004_517;
const localXl = {
  updatedAt: sourceTime, online: true, hasPage: true, layoutId: layoutId + 1,
  profileTitle: 'XL 장면', slots: [{ index: 31, kind: '웹', title: 'XL 링크', mode: 'local' }],
};
const localN4 = {
  model: 'n4', updatedAt: sourceTime, online: true, hasPage: true, layoutId: layoutId + 2,
  profileTitle: 'N4 장면', slots: [
    ...[0, 1, 2, 3, 9].map(index => ({ index, kind: index % 2 ? '웹' : '앱', title: 'N4 항목 ' + (index + 1), mode: 'local' })),
    { index: 13, kind: '노브', title: 'N4 볼륨', mode: 'local' },
  ],
};
const sharedN4 = {
  updatedAt: sourceTime, profiles: 1, pages: 1, keys: 2, online: true, layoutId: layoutId + 3,
  slots: [{ index: 9, label: '웹', runnable: true }, { index: 13, label: '노브', runnable: true }],
};
const gib = 1024 ** 3;
const drives = [
  { letter: 'C:', totalBytes: 128 * gib, freeBytes: 32 * gib },
  { letter: 'D:', totalBytes: 2 * 1024 * gib, freeBytes: 0 },
];
const network = { receiveBytesPerSecond: 1_250_000, sendBytesPerSecond: 0 };
const hardware = {
  boardManufacturer: 'Fixture maker', boardModel: 'Fixture board', memoryTypes: ['DDR5'], memorySpeeds: [6000],
  memoryModules: 2, memoryInstalledBytes: 64 * gib, memoryUsableBytes: 63 * gib, memoryUsedBytes: 16 * gib,
  cpuCores: 16, cpuThreads: 32, osBuild: 26100, osArchitecture: 'X64',
};
let now = sourceTime;
const daily = Array.from({ length: 7 }, (_, index) => ({
  date: new Date(sourceTime + index * 86400000).toISOString().slice(0, 10), tokens: index === 1 ? null : index,
}));
const fixture = {
  version: 1, source: 'windows', sampledAt: sourceTime,
  system: { updatedAt: sourceTime, cpu: 0, ram: null, swap: null, disk: 100, cpuName: 'Fixture CPU', gpuName: null },
  sensors: { updatedAt: sourceTime, cpuTemp: 0, gpuTemp: null, gpu: 39.5 },
  usage: {
    updatedAt: sourceTime, providers: [
      { id: 'codex', status: 'OK', short: 0, weekly: 30, weeklyReset: sourceTime + 86400000 },
      { id: 'claude', status: 'LOGIN' }, { id: 'antigravity', status: 'IDE' },
    ], daily, resets: [], flow: { balance: 0, reset: null, recorded: '2024-02-29' },
  },
  mirabox: {
    updatedAt: sourceTime, profiles: 2, pages: 3, keys: 4, online: null, layoutId,
    slots: [
      { index: 0, label: '웹', runnable: true }, { index: 14, label: '키 15' },
      { index: 27, label: '비활성' }, { index: 31, label: '폴더', runnable: true },
    ],
  },
  weather: {
    updatedAt: sourceTime, current: { temperature: 0, code: 0, day: false },
    days: daily.map(({ date }, index) => ({ date, code: 71, high: 3, low: -1, rain: index === 0 ? 0 : null })),
  },
};

function workstationReadings(fields) {
  return contract.readPcSnapshot({ ...fixture, system: { ...fixture.system, ...fields } }).system;
}

function checkDecoder() {
  const { readPcSnapshot, isPcPanel, pcPanels } = contract;
  assert.deepEqual(pcPanels.map(({ id }) => id), ['system', 'clock', 'calendar', 'usage', 'mirabox', 'mirabox-n4', 'dock', 'market']);
  assert(pcPanels.every(({ id }) => isPcPanel(id)));
  assert.equal(isPcPanel('unknown'), false);
  for (const invalid of [null, {}, [], '{', ' '.repeat(32769), { ...fixture, version: 2 }, { ...fixture, system: {} }]) {
    assert.equal(readPcSnapshot(invalid), null);
  }
  const snapshot = readPcSnapshot(JSON.stringify(fixture));
  assert.deepEqual(snapshot, readPcSnapshot(fixture));
  assert.equal(snapshot.sensors.cpuTempSource, undefined);
  const sensorReading = (temp, source) => readPcSnapshot({ ...fixture, sensors: { ...fixture.sensors, cpuTemp: temp, cpuTempSource: source } }).sensors;
  assert.equal(sensorReading(57.5, 'core-temp').cpuTempSource, 'core-temp');
  assert.equal(sensorReading(0, 'firmware').cpuTempSource, 'firmware');
  assert.equal(sensorReading(null, 'core-temp').cpuTempSource, undefined);
  assert.equal(sensorReading(57.5, 'unknown').cpuTempSource, undefined);
  assert.equal(snapshot.system.cpu, 0);
  assert.equal(snapshot.system.ram, null);
  assert.deepEqual(snapshot.system.drives, []);
  assert.equal(snapshot.system.network, null);
  assert.equal(snapshot.system.hardware, undefined);
  assert.deepEqual(workstationReadings({ hardware }).hardware, hardware);
  const unreliable = workstationReadings({ hardware: { ...hardware, boardModel: 'invalid\u0000model',
    memorySpeeds: [0, 6000, 6000, '5000'], memoryUsedBytes: hardware.memoryUsableBytes + 1 } }).hardware;
  assert.equal(unreliable.boardModel, null);
  assert.deepEqual(unreliable.memorySpeeds, [6000]);
  assert.equal(unreliable.memoryUsedBytes, null);
  const storage = workstationReadings({ drives, network });
  assert.deepEqual(storage.drives, drives);
  assert.deepEqual(storage.network, network);
  const privateText = 'do-not-surface-this';
  const invalidDrives = [
    { ...drives[0], volumeLabel: privateText },
    { ...drives[0], freeBytes: 1 },
    { ...drives[1], letter: 'Z:', freeBytes: drives[1].totalBytes + 1 },
    { ...drives[1], letter: privateText },
    { ...drives[1], letter: 'E:', totalBytes: Number.MAX_SAFE_INTEGER + 1 },
    { ...drives[1], letter: 'F:', freeBytes: -1 },
    { ...drives[1], letter: 'G:', totalBytes: 0 },
    drives[1],
  ];
  const filtered = workstationReadings({ drives: invalidDrives, network: { ...network, adapterName: privateText } });
  assert.deepEqual(filtered.drives, drives);
  assert.deepEqual(filtered.network, network);
  for (const invalid of [null, {}, { ...network, sendBytesPerSecond: -1 }, { ...network, receiveBytesPerSecond: Infinity }, { ...network, sendBytesPerSecond: '0' }]) {
    assert.equal(workstationReadings({ network: invalid }).network, null);
  }
  assert.equal(snapshot.usage.daily[0].tokens, 0);
  assert.equal(snapshot.usage.daily[1].tokens, null);
  const previousStore = readPcSnapshot({ ...fixture, source: undefined });
  assert.equal(previousStore.source, 'legacy');
  assert.equal(previousStore.system.cpu, 0);
  assert.equal(previousStore.mirabox, null);
  assert.equal(previousStore.usage, null);
  assert.equal(previousStore.sensors, null);
  const legacy = readPcSnapshot({ ...fixture, source: 'legacy', system: { ...fixture.system, drives, network } });
  assert.deepEqual(legacy.system.drives, []);
  assert.equal(legacy.system.network, null);
  assert(!('weather' in snapshot));
  assert.equal(snapshot.mirabox.online, null);
  assert.equal(snapshot.mirabox.layoutId, layoutId);
  assert.equal(snapshot.miraboxN4, null, 'older snapshots have no N4 deck');
  const both = readPcSnapshot({ ...fixture, localMiraBox: localN4, miraboxN4: {
    ...sharedN4, profileTitle: privateText, slots: [...sharedN4.slots, { index: 14, label: '앱', runnable: true }],
  } });
  assert.deepEqual(both.mirabox, snapshot.mirabox);
  assert.equal(both.miraboxN4.layoutId, sharedN4.layoutId);
  assert.deepEqual(both.miraboxN4.slots, [sharedN4.slots[0], { ...sharedN4.slots[1], runnable: false }]);
  assert(!JSON.stringify(both).includes(privateText));
  assert.equal(both.localMiraBox, undefined);
  assert.equal(contract.readLocalMiraBox(localXl, 'n4'), null, 'earlier native payloads are XL only');
  assert.equal(contract.readLocalMiraBox(localN4, 'xl'), null);
  const n4 = contract.readLocalMiraBox({ ...localN4, slots: [...localN4.slots, { index: 14, kind: '웹', mode: 'local' }] }, 'n4');
  assert.deepEqual(n4.slots.map(slot => slot.index), [0, 1, 2, 3, 9, 13]);
  assert.equal(n4.slots.at(-1).mode, 'hardware');
  assert.equal(n4.slots.at(-1).title, 'N4 볼륨');
  for (const invalidLayout of [undefined, 0, -1, '2', 3.5, Number.MAX_SAFE_INTEGER + 1]) {
    assert.equal(readPcSnapshot({ ...fixture, mirabox: { ...fixture.mirabox, layoutId: invalidLayout } }).mirabox.layoutId, null);
  }
  const noisy = structuredClone(fixture);
  noisy.command = privateText;
  noisy.system.ram = 101;
  noisy.sensors.gpu = -1;
  noisy.usage.providers[0].short = '0';
  noisy.usage.providers[1].status = privateText;
  noisy.usage.providers[0].details = privateText;
  noisy.usage.daily.push({ date: '2024-03-08', tokens: 99 });
  noisy.mirabox.slots = Array.from({ length: 33 }, (_, index) => ({ index, label: 'Codex', path: privateText }));
  noisy.mirabox.slots[0].label = privateText;

  const cleaned = readPcSnapshot(noisy);
  assert(!JSON.stringify(cleaned).includes(privateText));
  assert.equal(cleaned.system.ram, null);
  assert.equal(cleaned.sensors.gpu, null);
  assert.equal(cleaned.usage.providers[0].short, null);
  assert.equal(cleaned.usage.providers[1].status, 'ERROR');
  assert.equal(cleaned.usage.daily.length, 7);
  assert.equal(cleaned.mirabox.slots.length, 32);
  assert.equal(cleaned.mirabox.slots[0].label, '키 1');
  assert.equal(readPcSnapshot({ ...fixture, mirabox: { ...fixture.mirabox, keys: null } }).mirabox, null);
  assert.equal(readPcSnapshot({ ...fixture, mirabox: { ...fixture.mirabox, keys: 0, slots: [] } }).mirabox.keys, 0);
  assert.equal(readPcSnapshot({ ...fixture, usage: {} }).usage, null);
  return snapshot;
}

const timers = new Map();
let timerId = 0;
const schedule = callback => { timers.set(++timerId, callback); return timerId; };
const cancel = id => timers.delete(id);
const htmlAttributes = new Set();
const document = Object.assign(new EventTarget(), { hidden: false, visibilityState: 'visible', documentElement: {
  toggleAttribute(name, enabled) { if (enabled) htmlAttributes.add(name); else htmlAttributes.delete(name); },
  removeAttribute(name) { htmlAttributes.delete(name); },
} });
globalThis.IS_REACT_ACT_ENVIRONMENT = true;
globalThis.document = document;
globalThis.window = Object.assign(new EventTarget(), {
  setTimeout: schedule, clearTimeout: cancel, setInterval: schedule, clearInterval: cancel,
  location: { pathname: '/propig', search: '', assign(value) { this.href = value; } },
  navigator: { userAgent: 'Windows NT 10.0', platform: 'Win32' },
});

const element = React.createElement;
const heading = calendar => calendar.findByType('h2').children.join('');
function renderedText(node) {
  if (typeof node === 'string') return node;
  return (node.children ?? []).map(renderedText).join('');
}

async function checkSystemHistory() {
  const { appendReading, SystemUsageHistory } = systemHistory;
  let points = [];
  for (let i = 1; i <= 35; i++) points = appendReading(points, i * 4000, i);
  assert.equal(points.length, 30);
  assert.equal(points[0].value, 6);
  assert.strictEqual(appendReading(points, 35 * 4000, 35), points);
  assert.strictEqual(appendReading(points, 4000, 88), points);
  const chart = (time, value, size = 'standard') => element(SystemUsageHistory,
    { label: 'CPU', at: time, now: time, value, gapMs: 30_000, size });
  let view;
  await act(async () => { view = create(chart(4000, 0)); });
  try {
    await act(async () => view.update(chart(8000, null)));
    await act(async () => view.update(chart(12000, 35)));
    await act(async () => view.update(chart(16000, 40)));
    await act(async () => view.update(chart(80000, 70)));
    const trace = view.root.findByType('svg').findAllByType('path').at(-1).props.d;
    assert.equal((trace.match(/M/g) || []).length, 3, 'missing and interrupted measurements start new segments');
    assert.equal((trace.match(/L/g) || []).length, 1);
    assert.match(view.root.findByType('svg').props['aria-label'], /최저 0%.*최고 70%/);
    await act(async () => view.update(chart(80000, 70, 'hidden')));
    assert.equal(view.root.findAllByType('svg').length, 0);
  } finally { await act(async () => view.unmount()); }
}

async function checkInternetSpeedTest() {
  const previousFetch = globalThis.fetch;
  const previousClock = Object.getOwnPropertyDescriptor(performance, 'now');
  const transfers = [];
  let elapsed = 0, mode = 'success', pendingSignal, view;
  Object.defineProperty(performance, 'now', { configurable: true, value: () => elapsed });
  globalThis.fetch = async (target, options) => {
    const url = new URL(target), upload = url.pathname === '/__up';
    const bytes = upload ? options.body.byteLength : Number(url.searchParams.get('bytes'));
    transfers.push({ url, options, upload, bytes });
    if (mode === 'pending') return new Promise((_, reject) => {
      pendingSignal = options.signal;
      pendingSignal.addEventListener('abort', () => reject(pendingSignal.reason), { once: true });
    });
    if (mode === 'offline') throw new TypeError('offline');
    // Each request transfers at a known decimal bit rate against a monotonic clock.
    elapsed += Math.max(1, bytes * 8 / (upload ? 10_000 : 20_000));
    const received = mode === 'short' ? Math.max(bytes - 1, 0) : bytes;
    return new Response(upload ? null : new Uint8Array(received));
  };
  async function click(label) {
    const button = view.root.findAllByType('button').find(item => renderedText(item) === label);
    assert(button, label);
    await act(async () => { button.props.onClick(); });
  }
  try {
    await act(async () => { view = create(element(speedTestView.InternetSpeedTest)); });
    assert.equal(transfers.length, 0, 'mounting a system widget must not start an Internet speed test');
    await click('속도 측정');
    assert.deepEqual(view.root.findAllByType('dt').map(renderedText), ['다운로드', '업로드']);
    assert.deepEqual(view.root.findAllByType('dd').map(renderedText), ['20 Mbps', '10 Mbps']);
    assert(transfers.some(row => row.upload && row.bytes > 0));
    assert(transfers.some(row => !row.upload && row.bytes > 0));
    assert(transfers.reduce((total, row) => total + row.bytes, 0) <= 16_000_000, 'one test stays within the advertised payload limit');
    for (const { url, options, upload } of transfers) {
      assert.equal(url.origin, 'https://speed.cloudflare.com');
      assert.equal(url.pathname, upload ? '/__up' : '/__down');
      assert.equal(options.method || 'GET', upload ? 'POST' : 'GET');
      assert.equal(options.credentials, 'omit');
      assert.equal(options.cache, 'no-store');
      assert.equal(options.referrerPolicy, 'no-referrer');
    }
    mode = 'short';
    await assert.rejects(speedTest.measureInternetSpeed(new AbortController().signal, () => {}), 'truncated transfers must fail');
    mode = 'offline';
    await click('다시 측정');
    assert.match(renderedText(view.root.findByProps({ role: 'status' })), /인터넷 연결/);
    assert.equal(view.root.findAllByType('dd').length, 0, 'a failed retry clears the old connection speed');
    mode = 'pending';
    await click('다시 측정');
    assert.equal(pendingSignal.aborted, false);
    await click('측정 취소');
    assert(pendingSignal.aborted, 'cancel stops the in-flight request');
    assert.match(renderedText(view.root.findByProps({ role: 'status' })), /취소/);
    await click('다시 측정');
    assert.equal(pendingSignal.aborted, false);
    await act(async () => view.unmount());
    view = null;
    assert(pendingSignal.aborted, 'closing the widget stops the in-flight request');
  } finally {
    if (view) await act(async () => view.unmount());
    globalThis.fetch = previousFetch;
    if (previousClock) Object.defineProperty(performance, 'now', previousClock);
    else delete performance.now;
  }
}

async function checkDashboardBrands() {
  const location = window.location, navigator = window.navigator;
  const cases = [
    ['Windows browser', {}, '그뚠웹'],
    ['Android browser', { device: 'Android' }, '그뚠웹'],
    ['iPhone browser', { device: 'iPhone' }, '그뚠웹'],
    ['Android app', { device: 'Android', capacitor: 'android' }, '그뚠앱'],
    ['iPhone app', { device: 'iPhone', capacitor: 'ios' }, '그뚠앱'],
    ['installed Android PWA', { device: 'Android', standalone: true }, '그뚠앱'],
    ['installed iPhone PWA', { device: 'iPhone', appleStandalone: true }, '그뚠앱'],
    ['Windows browser app', { standalone: true }, '그뚠웹'],
    ['Windows dashboard', { bridge: true, search: '?windows=dashboard' }, '그뚠뎃'],
    ['dashboard URL in a browser', { search: '?windows=dashboard' }, '그뚠웹'],
    ['Windows market widget', { bridge: true, path: '/propig/desktop/market' }, '그뚠뎃'],
    ['market widget URL in a browser', { path: '/propig/desktop/market' }, '그뚠웹'],
    ['Windows menu widget', { bridge: true, path: '/propig/desktop/menu', search: '?widget=calculator' }, '그뚠뎃'],
    ['menu widget URL in a browser', { path: '/propig/desktop/menu', search: '?widget=calculator' }, '그뚠웹'],
  ];
  try {
    for (const [name, env, expected] of cases) {
      window.location = { ...location, pathname: env.path ?? '/propig', search: env.search ?? '' };
      window.navigator = env.device ? { userAgent: env.device, platform: env.device, standalone: env.appleStandalone } : navigator;
      window.chrome = env.bridge ? { webview: {} } : undefined;
      window.Capacitor = env.capacitor ? { getPlatform: () => env.capacitor } : undefined;
      window.matchMedia = query => ({ matches: query === '(display-mode: standalone)' && !!env.standalone });
      const desktop = load('../../../lib/desktopWorkspaceRoute.ts');
      const mobile = load('../_lib/mobileDashboardWidget.ts', { '@/lib/desktopWorkspaceRoute': desktop });
      const brand = load('../_lib/dashboardBrand.ts', { '@/lib/desktopWorkspaceRoute': desktop, './mobileDashboardWidget': mobile });
      assert.equal(brand.getDashboardBrand(), expected, name);
      if (env.standalone || env.appleStandalone) assert.equal(mobile.getDashboardPlatform(), 'web', 'PWA naming preserves web capabilities');
      if (name === 'Windows market widget') {
        const Header = () => element('h1', null, brand.useDashboardBrand());
        assert.match(renderToString(element(Header)), /그뚠웹/);
        let header;
        await act(async () => { header = create(element(Header)); });
        try { assert.equal(renderedText(header.root), expected); }
        finally { await act(async () => header.unmount()); }
      }
    }
  } finally {
    window.location = location; window.navigator = navigator;
    delete window.chrome; delete window.Capacitor; delete window.matchMedia;
  }
}

async function checkPanels(sample) {
  assert.match(renderToString(element(clock.ClockFace)), /––:––/);
  let view;
  const events = [];
  function render(snapshot, desktop = false) {
    return element(React.Fragment, null,
      element(clock.ClockFace),
      element(clock.CalendarPanel),
      element(panels.SystemPanel, { system: snapshot.system, sensors: snapshot.sensors }),
      element(panels.UsagePanel, { usage: snapshot.usage }),
      element(panels.MiraBoxPanel, {
        mirabox: snapshot.mirabox, onAction: id => events.push(id), onPress: (index, revision) => events.push([index, revision]),
      }),
      element(panels.DockPanel, { desktop, onAction: desktop ? id => events.push(id) : undefined }));
  }
  await act(async () => { view = create(render(sample)); });
  try {
    const calendar = view.root.findByType(clock.CalendarPanel);
    const weather = view.root.findByType(clock.ClockFace);
    const mira = view.root.findByType(panels.MiraBoxPanel);
    const usage = view.root.findByType(panels.UsagePanel);
    const system = view.root.findByType(panels.SystemPanel);
    const marked = (panel, token) => panel.findAll(node => typeof node.type === 'string' && node.props['data-widget-part'] === token);
    for (const [panel, tokens] of [[system, ['cpu', 'gpu', 'memory', 'thermal-cards', 'usage-history', 'commit', 'disks', 'network', 'speed-test', 'sensors']],
      [calendar, ['weekends', 'adjacent-dates']], [weather, ['date']], [usage, ['credits', 'history']], [mira, ['connection']]]) {
      for (const token of tokens) assert(marked(panel, token).length > 0, `widget settings require content marked ${token}`);
    }
    assert.equal(heading(calendar), '2024년 2월');
    assert.equal(calendar.findByProps({ 'aria-current': 'date' }).props.dateTime, '2024-02-29');
    assert.equal(calendar.findAllByType('td').length, 42);
    await act(async () => calendar.findByProps({ 'aria-label': '다음 달' }).props.onClick());
    assert.equal(heading(calendar), '2024년 3월');
    await act(async () => calendar.findAllByType('button').find(button => renderedText(button) === '오늘').props.onClick());
    assert.equal(heading(calendar), '2024년 2월');
    assert.equal(weather.findAllByType('time')[0].children[0], '23:59');
    assert.equal(system.findByProps({ 'aria-label': 'CPU 사용률' }).props.value, 0);
    assert.equal(system.findByProps({ 'aria-label': '시스템 드라이브' }).props.value, 100, 'earlier Windows snapshots retain their disk percentage');
    assert.match(renderedText(system.findByProps({ 'aria-label': 'PC 네트워크 사용량' })), /측정값 없음/);
    await act(async () => view.update(render({ ...sample, system: workstationReadings({ drives, network }) })));
    assert.equal(system.findByProps({ 'aria-label': 'C: 드라이브' }).props.value, 75);
    assert.equal(system.findByProps({ 'aria-label': 'D: 드라이브' }).props.value, 100);
    const storage = system.findByProps({ 'aria-label': '저장 공간' });
    assert.deepEqual(storage.findAllByType('dd').map(renderedText), ['96 GiB', '128 GiB', '32 GiB', '2 TiB', '2 TiB', '0 B']);
    const traffic = system.findByProps({ 'aria-label': 'PC 네트워크 사용량' });
    assert.deepEqual(traffic.findAllByType('dt').map(renderedText), ['수신', '송신']);
    assert.deepEqual(traffic.findAllByType('dd').map(renderedText), ['10 Mbps', '0 Mbps']);
    await act(async () => view.update(render({ ...sample, sensors: { ...sample.sensors, cpuTemp: 57.5, cpuTempSource: 'core-temp' } })));
    assert.match(renderedText(system), /57.5 °C/);
    assert.match(renderedText(system), /Core Temp · 최고 측정 온도/);
    await act(async () => view.update(render({ ...sample, sensors: null })));
    assert.match(renderedText(system), /CPU 온도 연결 방법/);
    await act(async () => view.update(render(sample)));
    assert.equal(system.findByProps({ 'aria-label': '메모리 측정값 없음' }).props.role, 'img');
    assert.equal(usage.findByProps({ 'aria-label': '5시간 잔여' }).props.value, 0);
    assert.equal(usage.findByProps({ 'data-provider': 'claude' }).findAllByType('progress').length, 0);
    assert.equal(mira.findAllByType('li').length, 32);
    const rows = mira.findAllByType('li');
    const firstKey = rows[0].findByType('button');
    assert.equal(firstKey.props['aria-label'], '1번 키, 웹 실행 확인');
    assert.equal(firstKey.props.type, 'button');
    assert.notEqual(firstKey.props.tabIndex, -1, 'an enabled key retains native keyboard activation');
    assert.equal(rows[31].findByType('button').props['aria-label'], '32번 키, 폴더 실행 확인');
    for (const index of [1, 14, 27]) {
      assert.equal(rows[index].findAllByType('button').length, 0, 'empty, unrecognized and disabled keys are read-only');
      assert.match(rows[index].props.title, new RegExp('^' + (index + 1) + '번 키, '));
    }
    await act(async () => firstKey.props.onClick());
    assert.deepEqual(events.pop(), [0, layoutId], 'displayed key 1 addresses native index 0 and the rendered layout only');
    assert.match(renderedText(mira), /기기 연결 미확인/);
    const controls = mira.findAllByType('button').find(button => renderedText(button).includes('컨트롤 열기'));
    await act(async () => controls.props.onClick());
    assert.deepEqual(events, ['mira-controls']);
    await act(async () => view.update(render({ ...sample, mirabox: { ...sample.mirabox, layoutId: null } })));
    assert(mira.findAllByType('li').every(slot => slot.findAllByType('button').length === 0), 'a legacy layout can be viewed without executing keys');
    const dock = view.root.findByType(panels.DockPanel);
    for (const token of ['web-shortcuts', 'app-shortcuts', 'tool-shortcuts']) assert(marked(dock, token).length > 0, token);
    assert(dock.findAllByType('button').every(button => button.props.disabled));
    assert(dock.findAllByType('a').some(link => link.props.href === 'https://chatgpt.com/'));
    await act(async () => view.update(render(sample, true)));
    for (const name of ['ChatGPT', 'Gemini']) {
      await act(async () => dock.findAllByType('button').find(button => renderedText(button) === name).props.onClick());
    }
    assert.deepEqual(events.slice(-2), ['chatgpt', 'gemini'], 'native web shortcuts use the approved host actions');

    now += 60_000;
    await act(async () => document.dispatchEvent(new Event('visibilitychange')));
    assert.equal(heading(calendar), '2024년 3월');
    assert.equal(weather.findAllByType('time')[0].children[0], '00:00');
    assert.equal(calendar.findByProps({ 'aria-current': 'date' }).props.dateTime, '2024-03-01');
    now += 3600000;
    await act(async () => {
      document.dispatchEvent(new Event('visibilitychange'));
      for (const tick of [...timers.values()]) tick();
      view.update(render({ ...sample, mirabox: { ...sample.mirabox, online: true } }));
    });
    assert.match(renderedText(mira), /마지막 측정 시 연결됨/);
    assert.equal(mira.findByProps({ 'data-live': false }).props['data-live'], false);
  } finally {
    await act(async () => view.unmount());
  }
  assert.equal(timers.size, 0, 'widget timers stop on unmount');
}

function marketFixture(auth, host) {
  const saved = new Map();
  const linked = new Set();
  const changes = new EventTarget();
  const requests = [];
  const storageCalls = [];
  const data = load('../../../../functions/src/shared/koreanMarket.ts');
  const bars = [{ date: '2024-02-29', close: 1234.5, open: 1200, high: 1300, low: 1190, change: 1.2 }];
  const connection = {
    ...load('../market/marketConnection.ts', { './marketData': data }),
    async readMarketConnection(scope) { storageCalls.push('read'); return saved.get(scope) ?? null; },
    async saveMarketConnection(scope, key) {
      storageCalls.push('save'); saved.set(scope, key); changes.dispatchEvent(new Event(scope)); return true;
    },
    async forgetMarketConnection(scope) {
      storageCalls.push('forget'); saved.delete(scope); changes.dispatchEvent(new Event(scope));
    },
    subscribeMarketConnection(scope, read) {
      storageCalls.push('subscribe'); changes.addEventListener(scope, read);
      return () => changes.removeEventListener(scope, read);
    },
  };
  const Market = load('../market/MarketDashboard.tsx', {
    '@/lib/desktopWorkspaceRoute': host,
    '@/contexts/AuthContext': { useAuth: () => auth },
    '@/app/propig/_lib/dashboardPreferences': { useMarketView: () => ({ instrument: data.indices[0], months: 3, mode: 'line', ready: true }) },
    './accountMarketClient': {
      watchAccountMarket(uid, handler) {
        const notify = () => handler(linked.has(uid));
        changes.addEventListener('account:' + uid, notify);
        notify();
        return () => changes.removeEventListener('account:' + uid, notify);
      },
      async connectAccountMarket(uid) { linked.add(uid); changes.dispatchEvent(new Event('account:' + uid)); },
      async disconnectAccountMarket(uid) { linked.delete(uid); changes.dispatchEvent(new Event('account:' + uid)); },
      async loadAccountPrices(uid, instrument) {
        assert(linked.has(uid));
        requests.push({ uid, code: instrument.code });
        return bars;
      },
    },
    './MarketChart': load('../market/MarketChart.tsx'),
    './marketData': data, './marketConnection': connection,
    './marketClient': {
      async loadPrices(key, instrument) {
        requests.push({ key, code: instrument.code });
        return bars;
      },
    },
  }).default;
  return { Market, connection, requests, storageCalls, linked };
}

async function checkMarketReconnect() {
  const auth = { currentUser: null, loading: true };
  const host = { isWindowsDashboard: false, isWindowsMenuWidget: false };
  const { Market, connection, requests, storageCalls, linked } = marketFixture(auth, host);
  const accountKey = 'fixture-first-account', secondKey = 'fixture-second-account', guestKey = 'fixture-guest-market';
  let view, compact = false;
  const render = () => element(Market, { compact });
  const inputs = type => view.root.findAllByProps({ type }).filter(node => node.type === 'input');
  async function reopen() {
    if (view) await act(async () => view.unmount());
    await act(async () => { view = create(render()); });
  }
  async function selectUser(uid) {
    auth.currentUser = uid === null ? null : { uid };
    auth.loading = false;
    await act(async () => view.update(render()));
  }
  function expectPrompt() {
    assert.equal(inputs('password').length, 1, 'a disconnected profile asks for its own key');
    assert.equal(inputs('password')[0].props.value, '');
    assert.equal(view.root.findAllByType('polyline').length, 0, 'previous prices are hidden');
  }
  async function connect(key, remember) {
    if (remember !== undefined) {
      const choice = inputs('checkbox')[0];
      assert(choice, 'the profile offers the remember option');
      if (choice.props.checked !== remember) await act(async () => choice.props.onChange({ target: { checked: remember } }));
    }
    await act(async () => inputs('password')[0].props.onChange({ target: { value: key } }));
    await act(async () => view.root.findByType('form').props.onSubmit({ preventDefault() {} }));
  }
  function expectQuotes(key, since) {
    const batch = requests.slice(since);
    assert.deepEqual(batch.map(item => item.code).sort(), ['KOSDAQ', 'KOSPI']);
    assert(batch.every(item => item.key === key), 'both requests use only the active profile key');
    assert(view.root.findAllByType('polyline').length > 0, 'the quote history is charted');
    assert(!renderedText(view.root).includes(key), 'the key is absent from visible text');
  }
  async function expectReconnection(key) {
    const start = requests.length;
    await reopen();
    expectQuotes(key, start);
  }
  await reopen();
  try {
    assert.equal(inputs('password').length, 0, 'auth resolution cannot expose guest or account credentials');
    assert.equal(storageCalls.length, 0);
    await selectUser('first');
    expectPrompt();
    assert.equal(inputs('checkbox')[0]?.props.checked, true);
    await connect(accountKey, true);
    assert.equal(linked.size, 0, 'remembering on a device cannot share its credential');
    expectQuotes(accountKey, 0);
    await expectReconnection(accountKey);

    let start = requests.length;
    await selectUser('second');
    expectPrompt();
    assert.equal(requests.length, start, 'switching to a new UID cannot query with the previous UID key');
    await connect(secondKey, true);
    expectQuotes(secondKey, start);
    start = requests.length;
    await selectUser(null);
    expectPrompt();
    assert.equal(requests.length, start, 'a guest cannot inherit the signed-in connection');
    await connect(guestKey, true);
    expectQuotes(guestKey, start);
    await expectReconnection(guestKey);

    start = requests.length;
    await selectUser('first');
    expectQuotes(accountKey, start);
    const edit = view.root.findAllByType('button').find(button => renderedText(button) === '인증키 변경');
    await act(async () => edit.props.onClick());
    expectPrompt();
    start = requests.length;
    await connect('fixture-replaced-key', true);
    expectQuotes('fixture-replaced-key', start);
    await expectReconnection('fixture-replaced-key');
    const forget = view.root.findAllByType('button').find(button => renderedText(button) === '인증키 지우기');
    await act(async () => forget.props.onClick());
    expectPrompt();
    start = requests.length;
    await reopen();
    expectPrompt();
    assert.equal(requests.length, start, 'forgetting the key survives a fresh mount');
    await selectUser('second');
    expectQuotes(secondKey, start);
    start = requests.length;
    await selectUser(null);
    expectQuotes(guestKey, start);

    const read = connection.readMarketConnection;
    let finishRead;
    connection.readMarketConnection = scope => scope === connection.marketConnectionScope('delayed')
      ? new Promise(resolve => { finishRead = resolve; }) : read(scope);
    await selectUser('delayed');
    assert.equal(view.root.findAllByType('polyline').length, 0, 'a pending account lookup hides the previous chart');
    start = requests.length;
    await selectUser('second');
    expectQuotes(secondKey, start);
    start = requests.length;
    await act(async () => finishRead('fixture-obsolete-key'));
    assert.equal(requests.length, start, 'a late storage reply from a previous account cannot issue a price request');
    connection.readMarketConnection = read;

    await selectUser('temporary');
    start = requests.length;
    await connect('fixture-session-only', false);
    expectQuotes('fixture-session-only', start);
    await reopen();
    expectPrompt();

    const save = connection.saveMarketConnection;
    const denied = async () => { throw new Error('Storage access denied'); };
    connection.readMarketConnection = denied;
    connection.saveMarketConnection = denied;
    await selectUser('blocked');
    expectPrompt();
    assert.match(renderedText(view.root), /저장된 연결을 확인할 수 없습니다/);
    start = requests.length;
    await connect('fixture-blocked-storage', true);
    expectQuotes('fixture-blocked-storage', start);
    assert.match(renderedText(view.root), /(?:현재|이번|이) (?:창|화면|세션)|저장할 수 없/);
    await reopen();
    expectPrompt();
    connection.readMarketConnection = read;
    connection.saveMarketConnection = save;

    compact = true;
    window.chrome = { webview: { postMessage() { throw new Error('the public market widget has no native message bridge'); } } };
    window.location.pathname = '/propig/desktop/market';
    const beforeLegacy = storageCalls.length;
    await reopen();
    expectPrompt();
    assert.equal(inputs('checkbox').length, 1, 'signed-in legacy profile only offers explicit account sharing');
    assert.equal(inputs('checkbox')[0].props.checked, false);
    assert.match(renderedText(view.root), /그뚠뎃을 업데이트/);
    start = requests.length;
    await connect('fixture-legacy-window');
    expectQuotes('fixture-legacy-window', start);
    await reopen();
    expectPrompt();
    assert.equal(storageCalls.length, beforeLegacy, 'an older InPrivate widget never tries to remember its session');

    window.__geuttunMarketProfile = 'persistent';
    await reopen();
    assert.match(renderedText(view.root), /이 기기에서 자동 연결/, 'the native account profile preserves its former local slot');
    await act(async () => view.root.findAllByType('button').find(b => renderedText(b) === '인증키 변경').props.onClick());
    start = requests.length;
    await connect('fixture-windows-profile', true);
    expectQuotes('fixture-windows-profile', start);
    await expectReconnection('fixture-windows-profile');

    const button = label => view.root.findAllByType('button').find(b => renderedText(b) === label);
    await act(async () => button('계정에 연결').props.onClick());
    assert.equal(inputs('checkbox')[0].props.checked, false);
    assert.equal(button('계정에 연결').props.disabled, true);
    assert.equal(linked.size, 0);
    await act(async () => inputs('checkbox')[0].props.onChange({target:{checked:true}}));
    start = requests.length;
    await act(async () => view.root.findByType('form').props.onSubmit({preventDefault(){}}));
    assert(linked.has('blocked'));
    assert(requests.slice(start).every(req => req.uid === 'blocked' && !('key' in req)));
    assert.match(renderedText(view.root), /이 계정으로 자동 연결/);
    await reopen();
    assert.match(renderedText(view.root), /이 계정으로 자동 연결/);
    await act(async () => button('계정 연결 해제').props.onClick());
    assert.equal(linked.size, 0);
    assert.match(renderedText(view.root), /이 기기에서 자동 연결/);

    host.isWindowsMenuWidget = true;
    window.location.pathname = '/propig/desktop/menu';
    const beforeDashboardWidget = storageCalls.length;
    await reopen();
    expectPrompt();
    assert.equal(inputs('checkbox').length, 1);
    assert.equal(inputs('checkbox')[0].props.checked, false, 'account sharing in a detached dashboard requires consent');
    assert.equal(storageCalls.length, beforeDashboardWidget, 'a detached InPrivate dashboard never reads a permanent device key');
  } finally {
    await act(async () => view.unmount());
    delete window.chrome;
    delete window.__geuttunMarketProfile;
    window.location.pathname = '/propig';
  }
}

async function checkAccountAndBridge() {
  const accounts = [];
  const messages = [];
  const host = { isWindowsDashboard: false };
  const auth = { currentUser: { uid: 'account-a' }, loading: false };
  const { Market: market } = marketFixture(auth, host);
  const firestore = {
    collection: (_db, ...segments) => segments.join('/'),
    limit: size => size,
    query: (source, limit) => ({ source, limit }),
    onSnapshot: (query, next, error) => {
      const stream = { query, next, error, stopped: false };
      accounts.push(stream);
      return () => { stream.stopped = true; };
    },
  };
  const boardModules = {
    'next/dynamic': () => market,
    '@/lib/desktopWorkspaceRoute': host,
    'firebase/firestore': firestore, '@/firebase/config': { db: {} },
    '@/contexts/AuthContext': { useAuth: () => auth },
    './pcSnapshot': contract, './ClockCalendar': clock, './DevicePanels': panels, './UsageNotes': notes,
    './WeatherPanel': { WeatherPanel: () => element('h2', null, '독립 예보') },
  };
  const Board = load('PcWidgetBoard.tsx', boardModules).default;
  const bridge = Object.assign(new EventTarget(), { postMessage: message => messages.push(message) });
  window.chrome = { webview: bridge };
  const device = (hex, model, revision = layoutId, extra = {}) => ({
    id: hex.repeat(32),
    get: key => key === 'sample' ? JSON.stringify({
      ...fixture, system: { ...fixture.system, cpuName: model, hardware }, mirabox: { ...fixture.mirabox, layoutId: revision }, ...extra,
    }) : undefined,
  });
  let view;
  await act(async () => { view = create(element(Board)); });
  try {
    assert.equal(accounts[0].query.source, 'users/account-a/pcWidgetDevices');
    assert.equal(messages.length, 0, 'a normal page cannot send native requests');
    const everyday = view.root.findByProps({ 'aria-labelledby': 'everyday-widgets-title' });
    assert.deepEqual(everyday.findAllByType('a').map(link => link.props.href), [
      'propig-widgets:todo', 'propig-widgets:todo-planner', 'propig-widgets:bucket', 'propig-widgets:memo',
      'propig-widgets:memo-workspace', 'propig-widgets:sticky-notes', 'propig-widgets:habit', 'propig-widgets:habit-daily',
    ], 'the PC widget page launches each independent everyday widget');
    await act(async () => accounts[0].next({ docs: [device('b', 'A secondary', layoutId + 8), device('a', 'A primary')] }));
    assert.match(renderedText(view.root), /A primary/);
    assert.doesNotMatch(renderedText(view.root), /Fixture board|DDR5/, 'new hardware details appear only in the native widget');
    const chooser = view.root.findByProps({ 'aria-label': '표시할 PC' });
    await act(async () => chooser.props.onChange({ target: { value: 'b'.repeat(32) } }));
    assert.match(renderedText(view.root), /A secondary/);
    const choosePanel = label => view.root.findByType('nav').findAllByType('button').find(button => renderedText(button) === label);
    await act(async () => choosePanel('MiraBox XL').props.onClick());
    await act(async () => view.root.findByProps({ 'aria-label': '1번 키, 웹 실행 확인' }).props.onClick());
    assert.equal(window.location.href, 'propig-widgets:press/' + 'b'.repeat(32) + '/' + (layoutId + 8) + '/0');
    assert.equal(messages.length, 0, 'browser actions enter the local app through the device-scoped link');
    await act(async () => choosePanel('MiraBox N4').props.onClick());
    const publicKeys = () => view.root.findByProps({ 'aria-label': '현재 페이지 키 배치' });
    const publicKnobs = () => view.root.findByProps({ 'aria-label': '터치바·노브' });
    assert.equal(publicKeys().findAllByType('button').length, 0, 'an XL reading cannot authorize N4 launches');
    await act(async () => accounts[0].next({ docs: [device('b', 'A secondary', layoutId + 8, { miraboxN4: sharedN4 })] }));
    assert.equal(publicKeys().findAllByType('li').length, 10);
    assert.equal(publicKnobs().findAllByType('li').length, 4);
    assert.equal(publicKnobs().findAllByType('button').length, 0);
    await act(async () => publicKeys().findByProps({ 'aria-label': '10번 키, 웹 실행 확인' }).props.onClick());
    assert.equal(window.location.href, 'propig-widgets:press-n4/' + 'b'.repeat(32) + '/' + sharedN4.layoutId + '/9');
    await act(async () => accounts[0].next({ docs: [device('b', 'A secondary', layoutId + 8, {
      sharedItems: { system: true, usage: true, mirabox: false }, miraboxN4: sharedN4,
    })] }));
    assert.equal(view.root.findAllByProps({ 'aria-label': '10번 키, 웹 실행 확인' }).length, 0);
    await act(async () => choosePanel('MiraBox XL').props.onClick());
    assert.equal(view.root.findAllByProps({ 'aria-label': '1번 키, 웹 실행 확인' }).length, 0);
    await act(async () => choosePanel('시스템 정보').props.onClick());
    auth.currentUser = { uid: 'account-b' };
    await act(async () => view.update(element(Board)));
    assert(accounts[0].stopped);
    assert.equal(accounts[1].query.source, 'users/account-b/pcWidgetDevices');
    await act(async () => accounts[0].next({ docs: [device('b', 'old account value')] }));
    assert.doesNotMatch(renderedText(view.root), /old account value|A primary|A secondary/);
    await act(async () => accounts[1].next({ docs: [device('b', 'B device'), device('z', 'Invalid document')] }));
    assert.match(renderedText(view.root), /B device/);
    assert.equal(view.root.findAllByProps({ 'aria-label': '표시할 PC' }).length, 0,
      'a single registered device does not need a PC chooser');
    await act(async () => accounts[1].error(new Error('Fixture permission denied')));
    assert.match(renderedText(view.root), /PC 목록을 불러오지 못했습니다/);
    assert.doesNotMatch(renderedText(view.root), /B device/);
    auth.currentUser = null;
    await act(async () => view.update(element(Board)));
    assert.match(renderedText(view.root), /로그인하면/);
    assert(accounts[1].stopped);
    for (const label of ['MiraBox N4', 'MiraBox XL']) {
      await act(async () => choosePanel(label).props.onClick());
      assert.equal(publicKeys().findAllByType('button').length, 0, 'a signed-out visitor cannot run device keys');
      assert(view.root.findAllByType('button').find(button => renderedText(button) === 'PC에서 MiraBox 컨트롤 열기').props.disabled);
    }
    await act(async () => choosePanel('시계·날씨').props.onClick());
    assert.match(renderedText(view.root), /독립 예보/);
    assert.doesNotMatch(renderedText(view.root), /로그인하면|PC가 없습니다/);
    await act(async () => choosePanel('달력').props.onClick());
    assert.match(renderedText(view.root), /2024년/);
    await act(async () => choosePanel('국내 증시').props.onClick());
    assert.match(renderedText(view.root), /시세 데이터 연결/);
    assert.doesNotMatch(renderedText(view.root), /로그인하면|PC 목록을/);
    assert(!view.root.findAllByType('a').some(link => link.props.href === 'propig-widgets:market'));
    await act(async () => view.root.findByProps({type: 'password'}).props.onChange({target: {value: 'public-data-test-fixture'}}));
    await act(async () => view.root.findByType('form').props.onSubmit({preventDefault() {}}));
    assert.match(renderedText(view.root), /코스피/);
    assert.match(renderedText(view.root), /1,234.5/);
    assert(view.root.findAllByType('polyline').length > 0);
    host.isWindowsDashboard = true;
    await act(async () => view.update(element(Board)));
    assert.notEqual(window.location.href, 'propig-widgets:market');
    assert(view.root.findAllByType('a').some(link => link.props.href === 'propig-widgets:market' && renderedText(link) === '바탕화면에 띄우기'));
    const previousLocation = window.location;
    window.location = new URL('https://widget.example/propig/pc-widgets?panel=market&keep=1#pc');
    const activeHistory = {
      state: { nextRoute: 'pc-widgets' },
      replaceState(state, _title, url) {
        this.state = state;
        window.location = new URL(url, window.location);
      },
    };
    window.history = activeHistory;
    try {
      for (const { id, label } of contract.pcPanels) {
        await act(async () => choosePanel(label).props.onClick());
        assert.equal(window.location.searchParams.get('panel'), id, `Windows must detach the visible ${id} panel`);
        assert.equal(window.location.searchParams.get('keep'), '1');
        assert.equal(window.location.hash, '#pc');
        assert.equal(activeHistory.state.nextRoute, 'pc-widgets');
      }
      host.isWindowsDashboard = false;
      const beforeWebSelection = window.location.href;
      await act(async () => choosePanel('달력').props.onClick());
      assert.equal(window.location.href, beforeWebSelection, 'ordinary web panel selection keeps its existing URL');
    } finally {
      window.location = previousLocation;
      delete window.history;
      host.isWindowsDashboard = false;
    }
  } finally { await act(async () => view.unmount()); }

  const response = (id, sample, localMiraBox, result) => bridge.dispatchEvent(new MessageEvent('message', {
    data: { version: 1, requestId: id, type: 'pc-widget-state', data: { sample, sharing: false }, localMiraBox, result },
  }));
  auth.currentUser = { uid: 'account-a' };
  const first = '2f72dd63-74df-4768-ad80-836fb7f73122';
  const second = '962b86f5-5b40-4120-b4ec-a93f0faedd13';
  await act(async () => { view = create(element(Board, { requestId: first })); });
  try {
    assert.equal(view.root.findAllByProps({ 'aria-labelledby': 'everyday-widgets-title' }).length, 0,
      'the everyday catalog must not take space in an independent widget');
    assert.equal(accounts.length, 2, 'native panel reads its own PC');
    assert.deepEqual(messages[0], { version: 1, requestId: first, type: 'pc-widget-read' });
    await act(async () => { response(second, fixture); response(first, { version: 2 }); });
    assert.doesNotMatch(renderedText(view.root), /Fixture CPU/);
    await act(async () => response(first, { ...fixture, system: { ...fixture.system, hardware } }));
    const section = part => view.root.findAllByType('details').find(node => node.props['data-widget-part'] === part);
    assert.equal(section('cpu').props.open, true);
    assert.match(renderedText(section('cpu')), /Fixture CPU · 16코어 · 32스레드/);
    assert.equal(section('memory').props.open, true);
    assert.match(renderedText(section('memory')), /DDR5.*64 GiB.*16 GiB.*6,000 MT\/s/);
    assert.equal(section('motherboard').props.open, undefined);
    assert.match(renderedText(section('motherboard')), /Fixture maker/);
    assert.match(renderedText(section('operating-system')), /26100/);
    await act(async () => view.root.findByProps({ 'aria-expanded': false }).props.onClick());
    const share = view.root.findAllByType('button').find(button => renderedText(button) === '이 PC를 내 웹에 공유');
    await act(async () => share.props.onClick());
    assert.deepEqual(messages.at(-1), { version: 1, requestId: first, type: 'pc-widget-action', target: 'share-on' });
    await act(async () => view.update(element(Board, { requestId: second })));
    await act(async () => response(first, fixture));
    assert.doesNotMatch(renderedText(view.root), /Fixture CPU/, 'a reply from a retired native session stays hidden');
  } finally { await act(async () => view.unmount()); }

  window.location.search = '?panel=mirabox';
  await act(async () => { view = create(element(Board, { requestId: second })); });
  try {
    await act(async () => response(second, fixture));
    await act(async () => view.root.findByProps({ 'aria-label': '32번 키, 폴더 실행 확인' }).props.onClick());
    assert.deepEqual(messages.at(-1), {
      version: 1, requestId: second, type: 'pc-widget-action', target: 'key/' + layoutId + '/31',
    });
  } finally {
    await act(async () => view.unmount());
    window.location.search = '';
  }
  let xl, n4;
  const keyGrid = widget => widget.root.findByProps({ 'aria-label': '선택한 페이지 키 배치' });
  function windowFor(model) {
    const hostWindow = Object.assign(new EventTarget(), window, { location: { ...window.location, search: '?panel=' + model } });
    return load('PcWidgetBoard.tsx', boardModules, { window: hostWindow }).default;
  }
  try {
    const XlBoard = windowFor('mirabox'), N4Board = windowFor('mirabox-n4');
    await act(async () => {
      xl = create(element(XlBoard, { requestId: first }));
      n4 = create(element(N4Board, { requestId: second }));
    });
    await act(async () => { response(second, fixture, localXl); response(first, fixture, localN4); });
    assert.equal(keyGrid(n4).findAllByType('button').length, 0, 'N4 rejects an XL response addressed to its session');
    assert.doesNotMatch(renderedText(n4.root), /XL 장면|N4 장면/);
    await act(async () => { response(first, fixture, localXl); response(second, fixture, localN4); });
    assert.match(renderedText(xl.root), /XL 장면/);
    assert.doesNotMatch(renderedText(xl.root), /N4 장면/);
    assert.match(renderedText(n4.root), /N4 장면/);
    assert.doesNotMatch(renderedText(n4.root), /XL 장면/);
    assert.equal(keyGrid(xl).findAllByType('li').length, 32);
    assert.equal(keyGrid(n4).findAllByType('li').length, 10);
    const knobs = n4.root.findByProps({ 'aria-label': '터치바·노브' });
    assert.equal(knobs.findAllByType('li').length, 4);
    assert.equal(knobs.findAllByType('button').length, 0);
    assert.equal(keyGrid(n4).findAllByType('button').length, 5);
    for (const { index, title } of localN4.slots.slice(0, 5)) {
      await act(async () => keyGrid(n4).findByProps({ 'aria-label': (index + 1) + '번 키, ' + title + ' 실행' }).props.onClick());
      assert.deepEqual(messages.at(-1), { version: 1, requestId: second, type: 'pc-widget-action', target: 'mira-key/' + localN4.layoutId + '/' + index });
      await act(async () => response(second, fixture, localN4, '열었습니다'));
    }
    await act(async () => keyGrid(xl).findByProps({ 'aria-label': '32번 키, XL 링크 실행' }).props.onClick());
    assert.deepEqual(messages.at(-1), { version: 1, requestId: first, type: 'pc-widget-action', target: 'mira-key/' + localXl.layoutId + '/31' });
    await act(async () => response(second, fixture, { ...localN4, layoutId: null }, ''));
    assert.equal(keyGrid(n4).findAllByType('button').length, 0, 'N4 keys need a current revision');
  } finally {
    await act(async () => { n4?.unmount(); xl?.unmount(); });
  }
  assert.equal(timers.size, 0, 'board timers stop on unmount');
}

async function checkMenuWidgets(store) {
  const auth = { currentUser: null };
  const context = { useAuth: () => ({ currentUser: auth.currentUser, loading: false }) };
  const session = load('../../../components/desktop/DesktopSession.tsx', {
    '@/contexts/AuthContext': context, '@/firebase/config': { auth },
    'firebase/auth': {
      inMemoryPersistence: 'memory', async setPersistence(_, mode) { assert.equal(mode, 'memory'); },
      async signInWithCustomToken() { return { user: auth.currentUser = { uid: 'fixture-menu-account' } }; },
      async signOut() { auth.currentUser = null; },
    },
  });
  const screenModules = {
    dashboard: '@/components/propig/PropigDashboard', store: '@/components/propig/PropigStore',
    'memo-workspace': '../../memos/page', 'todo-planner': '@/components/todo-list/TodoListApp',
    bucket: '@/app/bucket-list/page', bookmarks: '@/app/bookmarks/page',
    'sticky-notes': '@/app/sticky-notes/page', guide: '../../about/WidgetGuide', habit: '@/components/habits/HabitTrackerApp',
  };
  const screens = Object.fromEntries(Object.entries(screenModules).map(([id, file]) => [
    file, { __esModule: true, default: props => element('output', { ...props, 'data-screen': id === 'habit' ? 'habit-' + props.initialView : id }) },
  ]));
  // Use the actual calculator to verify that an approved window can read and operate on its account's data.
  const styledTag = tag => () => tag;
  const styled = new Proxy(styledTag, { get: (_factory, tag) => styledTag(tag) });
  const calculator = load('../../../components/propig/PropigCalculator.tsx', {
    '@/contexts/AuthContext': context, '@/firebase/config': { db: {} },
    '@/app/propig/_lib/dashboardBrand': { useDashboardBrand: () => '그뚠뎃' },
    'styled-components': { __esModule: true, default: styled, keyframes: () => '' }, sonner: { toast: { success() {} } },
    'firebase/firestore': {
      doc: (_db, ...segments) => segments.join('/'),
      onSnapshot(ref, next) {
        assert.equal(ref, 'users/fixture-menu-account/propigCalculator/workspace');
        next({ exists: () => true, data: () => ({ expression: '6×7' }) });
        return () => {};
      },
    },
  });
  const Page = load('../desktop/menu/page.tsx', {
    ...screens, '@/components/propig/PropigCalculator': calculator,
    '@/components/desktop/DesktopSession': session, '@/constants/propigStore': store,
    'next/navigation': { useSearchParams: () => new URLSearchParams(window.location.search) },
  }).default;
  const previousLocation = window.location, messages = [];
  const bridge = Object.assign(new EventTarget(), { postMessage: message => messages.push(message) });
  let view;
  async function open(id) {
    window.location = new URL('https://widget.example/propig/desktop/menu');
    window.location.searchParams.set('widget', id);
    await act(async () => { if (view) view.update(element(Page)); else view = create(element(Page)); });
  }
  async function reply(requestId) {
    await act(async () => bridge.dispatchEvent(new MessageEvent('message', { data: {
      type: 'workspace-session', version: 1, requestId, uid: 'fixture-menu-account', customToken: 'fixture.header.signature',
    } })));
  }
  try {
    await open('calculator');
    assert.match(renderedText(view.root), /Windows 앱에서 열어/);
    window.crypto = require('node:crypto').webcrypto;
    window.chrome = { webview: bridge };
    for (const id of ['', 'unknown', '__proto__', 'dock/share-on']) {
      await open(id);
      assert.equal(view.root.findAllByType('output').length, 0);
      assert.equal(messages.length, 0, 'unregistered screen IDs cannot start an authenticated session');
    }
    const ids = [...Object.keys(screenModules).filter(id => id !== 'habit'), 'calculator',
      ...['daily', 'stats', 'manage', 'manual'].map(view => 'habit-' + view)];
    for (const id of ids) {
      await open(id);
      const ready = messages.at(-1);
      assert.equal(ready.type, 'workspace-ready', id);
      if (id === 'dashboard') await reply('unrelated-session-id');
      assert.equal(view.root.findAllByType('output').length, 0, 'private screens await the matching session');
      await reply(ready.requestId);
      assert.equal(messages.at(-1).type, 'workspace-connected', id);
      if (id === 'calculator') {
        assert.equal(view.root.findByType('input').props.value, '6×7');
        await act(async () => view.root.findAllByType('button').find(b => b.props['aria-label'] === '계산').props.onClick());
        assert.equal(view.root.findByType('input').props.value, '42');
        continue;
      }
      const screen = view.root.findByType('output').props;
      assert.equal(screen['data-screen'], id);
      if (id === 'store') {
        screen.onOpenDashboard();
        assert.equal(messages.at(-1).target, '/propig');
        for (const app of store.PROPIG_STORE_APPS.filter(app => app.status === 'available')) {
          screen.onOpenApp(app.id);
          assert.deepEqual(messages.at(-1), { version: 1, requestId: ready.requestId, type: 'workspace-open', target: app.path });
        }
      } else if (id === 'habit-daily') {
        screen.onViewChange('stats');
        assert.equal(messages.at(-1).target, '/habit-tracker/stats');
        screen.onWorkspaceWrite();
        assert.equal(messages.at(-1).type, 'workspace-records-changed');
      } else if (id === 'dashboard') {
        screen.onOpenRoute('/bucket-list');
        assert.equal(messages.at(-1).target, '/bucket-list');
      }
    }
    for (const [path, panel, surface] of [
      ['/propig/desktop/pc-widgets', 'mirabox', 'xl'],
      ['/propig/desktop/pc-widgets/', 'mirabox-n4', 'n4'],
      ['/propig/desktop/pc-widgets', 'system', null],
      ['/propig/pc-widgets', 'mirabox-n4', null],
    ]) {
      window.location = new URL(path + '?panel=' + panel, 'https://widget.example');
      const before = messages.length;
      await act(async () => view.update(element(session.DesktopSession, { key: window.location.href }, () => null)));
      const ready = messages.slice(before).find(message => message.type === 'workspace-ready');
      assert(ready, 'the native session advertises its renderer on startup');
      assert.equal(ready.miraPresentation, surface ? true : undefined);
      assert.equal(ready.miraSkinSurface, surface ? true : undefined);
      assert.equal(ready.miraFluidLayout, surface ? true : undefined);
      assert.equal(ready.miraN4Layout, surface === 'n4' ? true : undefined);
    }
  } finally {
    if (view) await act(async () => view.unmount());
    window.location = previousLocation;
    delete window.crypto; delete window.chrome;
  }
}

async function main() {
  const sample = checkDecoder();
  await checkSystemHistory();
  const store = load('../../../constants/propigStore.ts');
  assert(store.isAvailablePropigStoreAppId('market'));
  assert(store.PROPIG_WIDGET_IDS.includes('market'));
  assert.equal(store.getPropigStoreAppForWidget('market').path, '/propig/market');
  assert(store.PROPIG_STORE_MENU_ITEMS.some(item => item.id === 'shop-market' && item.propigAppId === 'market'));
  const originalNow = Date.now;
  const originalClearInterval = globalThis.clearInterval;
  Date.now = () => now;
  globalThis.clearInterval = cancel;
  try {
    await checkInternetSpeedTest();
    await checkForecast();
    await checkDashboardBrands();
    await checkMarketReconnect();
    console.log('PASS dashboard host names, saved market connections and profile isolation.');
    await checkMenuWidgets(store);
    console.log('PASS desktop menu widgets: 13 screen selections, account handshake, calculator interaction and app navigation.');
    await checkAccountAndBridge();
    await checkPanels(sample);
    console.log('PASS system widget disk capacity, network counters and on-demand Internet speed test.');
  } finally {
    Date.now = originalNow;
    globalThis.clearInterval = originalClearInterval;
  }
  console.log('PASS PC widgets: temperature sources, market registration and launch, KST rollover, account changes, device-scoped key links and native session isolation.');
}

async function checkForecast() {
  const { forecastCities, forecastUrl, startOfKoreanDay, koreanDate, parseForecast, describeForecast, loadForecast } = forecast;
  const seoul = forecastCities[0], start = startOfKoreanDay(sourceTime);
  const url = forecastUrl(seoul, sourceTime);
  assert.equal(url.origin, 'https://api.brightsky.dev');
  assert.equal(url.searchParams.get('tz'), 'Asia/Seoul');
  assert.equal(url.searchParams.get('wmo_station_id'), seoul.station);
  assert.equal(koreanDate(start), '2024-02-29');
  const stations = [{ id: 3, observation_type: 'forecast', wmo_station_id: seoul.station }];
  const rows = Array.from({ length: 168 }, (_, hour) => ({ source_id: 3, timestamp: new Date(start + hour * 3_600_000).toISOString(),
    temperature: hour % 24 - 3, precipitation_probability_6h: hour < 24 ? 0 : null, icon: 'clear-day' }));
  const payload = { sources: stations, weather: rows };
  const result = describeForecast(parseForecast(payload, seoul, sourceTime), sourceTime);
  assert.equal(result.days.length, 7);
  assert.equal(result.days[0].high, 20);
  assert.equal(result.days[0].low, -3);
  assert.equal(result.days[0].rain, 0);
  assert.equal(result.days[1].rain, null);
  assert.throws(() => parseForecast(payload, forecastCities[1], sourceTime));
  assert.throws(() => parseForecast({ sources: stations, weather: [] }, seoul, sourceTime));
  const originalFetch = globalThis.fetch;
  const requests = [];
  globalThis.fetch = async (target, options) => { requests.push({target, options}); return {ok:true, json: async () => payload}; };
  try {
    const [first, second] = await Promise.all([loadForecast(seoul), loadForecast(seoul)]);
    assert.equal(first, second);
    assert.equal(requests.length, 1);
    assert.equal(requests[0].options.credentials, 'omit');
    await loadForecast(seoul);
    assert.equal(requests.length, 1, 'a fresh station forecast is reused');
    globalThis.fetch = async () => { throw new Error('offline'); };
    await assert.rejects(loadForecast(seoul, true));
    assert.equal(forecast.readCachedForecast(seoul).fetchedAt, first.fetchedAt);
  } finally { globalThis.fetch = originalFetch; }
}
// Run with --responsive and CHROME_PATH (or an installed Playwright Chromium).
// Only account I/O is replaced. The widgets, controls and bundled CSS modules are the app's own.
async function checkResponsiveWidgets() {
  const { chromium } = runtime('playwright-core');
  const services = {
    '@/contexts/AuthContext': "export const useAuth = () => ({currentUser: {uid: 'widget-fixture'}})",
    '@/firebase/config': "export const auth = {currentUser: {uid: 'widget-fixture'}}, db = {}, ensureFirestorePersistence = async () => {}",
    '@/hooks/useStickyNotes': `
      export function subscribeStickyNotes(_, next) {
        const notes = ['검토 메모', '공유 일정', '내용이 긴 메모', '회의 기록', '보관한 메모'].map((title, index) => ({
          id: 'note-' + index, content: title + '\\n' + (index ? '본문 ' + index : '확인할 본문'),
          isPinned: !index, isArchived: index === 4, tags: [], updatedAt: 10 - index, color: 'sun',
        }));
        window.memoSnapshot = cached => next(notes, cached);
        window.memoSnapshot(Boolean(window.memoOffline));
        return () => { window.memoSnapshot = undefined; };
      }
      export function startStickyNoteText() { return { id: 'new', content: '' }; }
      export async function saveStickyNoteText(_, note) {
        if (window.memoOffline) throw new Error('오프라인');
        (window.memoWrites ||= []).push(note);
      }
    `,
  };
  const { outputFiles } = await runtime('esbuild').build({
    absWorkingDir: repo, bundle: true, write: false, outfile: 'widget-fixture.js', jsx: 'automatic',
    define: { 'process.env.NODE_ENV': '"production"' },
    plugins: [{ name: 'widget-fixtures', setup(build) {
      build.onResolve({ filter: /^@\// }, ({ path }) => Object.hasOwn(services, path) ? { path, namespace: 'fixture' } : undefined);
      build.onLoad({ filter: /.*/, namespace: 'fixture' }, ({ path }) => ({ contents: services[path] }));
    } }],
    stdin: { loader: 'tsx', resolveDir: repo, contents: `
      import {createRoot} from 'react-dom/client';
      import {StandaloneMiraBoxPanel, SystemPanel} from './src/app/propig/pc-widgets/DevicePanels';
      import {CalendarPanel} from './src/app/propig/pc-widgets/ClockCalendar';
      import board from './src/app/propig/pc-widgets/PcWidgetBoard.module.css';
      import DesktopLayout from './src/app/propig/desktop/layout';
      import Memo from './src/app/propig/desktop/_components/DesktopMemoWidget';
      import Todo from './src/app/propig/desktop/_components/DesktopTodoWidget';
      import {todoListService, TODO_ANYTIME_COMPLETION_KEY} from './src/services/todoListService';
      todoListService.subscribeTasks = (_, next) => {
        next([{id: 'done', title: '완료한 항목', categoryId: 'work', time: '08:30',
          recurrence: {mode: 'unscheduled'}, completedDates: [TODO_ANYTIME_COMPLETION_KEY]}]);
        return () => {};
      };
      todoListService.subscribeCategories = (_, next) => {
        next([{id: 'work', label: '업무', color: '#338855'}]);
        return () => {};
      };
      const root = createRoot(document.querySelector('#root'));
      window.showWidget = (id, sample, desktop) => {
        if (id === 'mirabox' || id === 'mirabox-n4') {
          const deck = id === 'mirabox-n4' ? sample.n4 : sample.xl;
          root.render(<DesktopLayout><main className={board.board} data-local-mira>
            <StandaloneMiraBoxPanel deck={deck} model={deck.model} waiting={false} onRefresh={() => {}}
              onPress={(index, revision) => { window.lastMiraPress = [index, revision]; }}/>
          </main></DesktopLayout>);
          return;
        }
        const content = {system: <SystemPanel system={sample.system} sensors={sample.sensors}/>,
          calendar: <CalendarPanel/>, memo: <Memo/>,
          'memo-list': <Memo key="memo-list" openNote={note => { window.openedMemo = note; }}/>,
          'memo-note': <Memo key={'memo-' + sample.note.id} detached={sample.note} flushRequestId="fixture-memo"/>, todo: <Todo/>}[id];
        const viewport = id === 'system' || id === 'calendar'
          ? <main className={board.board} data-compact={desktop || undefined}>{content}</main> : content;
        root.render(desktop ? <DesktopLayout>{viewport}</DesktopLayout> : viewport);
      };
    ` },
  });
  const browser = await chromium.launch({ executablePath: process.env.CHROME_PATH || chromium.executablePath() });
  try {
    const context = await browser.newContext({ viewport: { width: 250, height: 360 } });
    const errors = [];
    context.on('page', page => page.on('pageerror', error => errors.push(error.message)));
    await context.route(/^https?:/, route => { errors.push('Unexpected network request: ' + route.request().url()); return route.abort(); });
    const fixtureOrigin = 'https://widget-fixture.invalid/';
    await context.route(fixtureOrigin, route => route.fulfill({ contentType: 'text/html', body: '<!doctype html><title>Fixture</title>' }));
    async function open() {
      const page = await context.newPage();
      await page.goto(fixtureOrigin);
      await page.setContent('<!doctype html><html lang="ko"><meta charset="utf-8"><style>*,::before,::after{box-sizing:border-box}html,body,#root{width:100%;height:100%;margin:0}</style><div id="root"></div></html>');
      await page.addStyleTag({ content: outputFiles.find(file => file.path.endsWith('.css')).text });
      await page.addScriptTag({ content: outputFiles.find(file => file.path.endsWith('.js')).text });
      return page;
    }
    const page = await open(), web = await open();
    const sample = { system: workstationReadings({ drives, network }), sensors: fixture.sensors,
      n4: contract.readLocalMiraBox(localN4, 'n4'), xl: contract.readLocalMiraBox(localXl, 'xl') };
    async function render(target, id, desktop = true, note = { id: 'note-0', creation: false }) {
      await target.evaluate(({ id, sample, desktop }) => {
        if (desktop) document.documentElement.dataset.desktopWidget = id;
        window.__geuttunWidgetGlass = desktop;
        window.showWidget(id, sample, desktop);
      }, { id, sample: {...sample, note}, desktop });
    }
    const xlWindow = await open(), n4Window = await open();
    await render(xlWindow, 'mirabox');
    await render(n4Window, 'mirabox-n4');
    const keypad = target => target.getByRole('list', { name: '선택한 페이지 키 배치' });
    const knobs = n4Window.getByRole('list', { name: '터치바·노브' });
    await n4Window.getByText('N4 장면', { exact: true }).waitFor();
    await xlWindow.getByText('XL 장면', { exact: true }).waitFor();
    assert.equal(await keypad(xlWindow).getByRole('listitem').count(), 32);
    assert.equal(await keypad(n4Window).getByRole('listitem').count(), 10);
    assert.equal(await knobs.getByRole('listitem').count(), 4);
    assert.equal(await knobs.getByRole('button').count(), 0);
    for (const [width, height] of [[240, 180], [420, 360]]) {
      await n4Window.setViewportSize({ width, height });
      const columns = grid => grid.evaluate(el => getComputedStyle(el).gridTemplateColumns.split(' ').length);
      assert.equal(await columns(keypad(n4Window)), 5);
      assert.equal(await columns(knobs), 4);
      assert(await n4Window.evaluate(() => document.scrollingElement.scrollWidth <= innerWidth + 1));
    }
    const n4Button = keypad(n4Window).getByRole('button', { name: '10번 키, N4 항목 10 실행' });
    await n4Button.click();
    assert.deepEqual(await n4Window.evaluate(() => window.lastMiraPress), [9, localN4.layoutId]);
    assert.equal(await xlWindow.evaluate(() => window.lastMiraPress), undefined);
    await n4Window.close();
    await xlWindow.close();
    console.log('PASS Chromium separate N4 and XL profiles, N4 two-row keypad and four hardware controls.');
    // Reproduce the native host's per-document presentation contract while keeping React mounted.
    async function hide(...parts) {
      await page.evaluate(tokens => {
        const html = document.documentElement;
        html.dataset.widgetHidden = tokens.join(' ');
        const style = document.querySelector('#widget-presentation') || document.head.appendChild(document.createElement('style'));
        style.id = 'widget-presentation';
        style.textContent = tokens.map(token => `[data-widget-part="${token}"]{display:none!important}`).join('\n');
      }, parts);
    }
    async function checkSizes(id) {
      for (const [width, height] of [[900, 650], [420, 360], [250, 220]]) {
        await page.setViewportSize({ width, height });
        const overflow = await page.evaluate(() => {
          const limit = document.documentElement.clientWidth;
          const visible = [...document.querySelectorAll('main,section,form,button,input,textarea,select,progress,table')];
          return visible.filter(node => {
            const box = node.getBoundingClientRect();
            return box.width > 1 && (box.x < -1 || box.right > limit + 1);
          }).map(node => node.getAttribute('aria-label') || node.tagName);
        });
        assert.deepEqual(overflow, [], `${id} controls and content fit ${width}×${height}`);
        if (id === 'system' && width !== 420) {
          const cards = page.getByRole('group', { name: 'CPU와 GPU 온도' });
          const cpu = await cards.locator('[data-widget-part="cpu"]').boundingBox();
          const gpu = await cards.locator('[data-widget-part="gpu"]').boundingBox();
          assert(cpu && gpu);
          assert(Math.abs(cpu.y - gpu.y) <= 1 && gpu.x >= cpu.x + cpu.width - 1 && gpu.x + gpu.width <= width + 1,
            'both thermal cards stay together and fit the widget');
          assert.equal(await page.locator('[data-widget-part="usage-history"]:visible').count(), 3);
        }
      }
    }

    await render(page, 'system');
    await render(web, 'system', false);
    const storage = page.getByRole('region', { name: '저장 공간' });
    await storage.waitFor();
    assert.equal(await page.locator('html').getAttribute('data-widget-chrome'), 'glass');
    assert.equal(await page.locator('main[data-compact]').evaluate(element => getComputedStyle(element).backgroundColor), 'rgba(0, 0, 0, 0)');
    assert(await page.locator('main[data-compact]').evaluate(element => parseFloat(getComputedStyle(element).paddingInlineStart) <= 10));
    assert.equal(await page.getByRole('heading', { name: '시스템 정보', exact: true }).isVisible(), false);
    assert(await web.getByRole('heading', { name: '시스템 정보', exact: true }).isVisible());
    assert.equal(await web.locator('html').getAttribute('data-widget-chrome'), null);
    await checkSizes('system');
    await hide('disks', 'gpu');
    assert.equal(await storage.isVisible(), false);
    assert.equal(await page.getByRole('progressbar', { name: 'GPU 사용률' }).isVisible(), false);
    assert(await page.getByRole('progressbar', { name: 'CPU 사용률' }).isVisible());
    assert(await page.getByRole('button', { name: '속도 측정' }).isEnabled());
    assert(await web.getByRole('region', { name: '저장 공간' }).isVisible());
    await hide();
    assert(await storage.isVisible());

    await render(page, 'calendar');
    await page.getByRole('cell').first().waitFor();
    await checkSizes('calendar');
    await hide('weekends', 'adjacent-dates');
    assert.equal(await page.getByRole('columnheader').count(), 5);
    await page.getByRole('button', { name: '다음 달' }).click();
    await page.getByRole('button', { name: '오늘' }).click();
    await hide();
    assert.equal(await page.getByRole('columnheader').count(), 7);

    await render(page, 'memo-list');
    await page.getByRole('button', { name: '검토 메모 열기' }).waitFor();
    await checkSizes('memo list');
    await hide('memo-body', 'memo-pin');
    assert.equal(await page.getByText('확인할 본문', { exact: true }).isVisible(), false);
    await hide();
    assert(await page.getByText('확인할 본문', { exact: true }).isVisible());
    await page.keyboard.press('Control+f');
    const search = page.getByRole('searchbox', { name: '메모 검색' });
    assert(await search.evaluate(input => input === document.activeElement));
    await search.fill('확인할 본문');
    assert.equal(await page.getByRole('listitem').count(), 1);
    await page.getByRole('button', { name: '검토 메모 열기' }).click();
    assert.deepEqual(await page.evaluate(() => window.openedMemo), { id: 'note-0', creation: false });
    await page.keyboard.press('Control+n');
    assert.deepEqual(await page.evaluate(() => window.openedMemo), { id: 'new', creation: true });
    await page.getByRole('button', { name: '보관함' }).click();
    await page.getByRole('button', { name: '보관한 메모 복원' }).click();
    assert.deepEqual(await page.evaluate(() => [window.memoWrites.at(-1).id, window.memoWrites.at(-1).archive]), ['note-4', false]);
    await page.getByRole('button', { name: '전체 메모' }).click();

    await page.evaluate(() => {
      window.memoBridge = new EventTarget();
      window.memoBridge.postMessage = message => { if (message.type === 'workspace-memo-flushed') window.memoReply = message; };
      window.chrome ||= {};
      window.chrome.webview = window.memoBridge;
    });
    await render(page, 'memo-note');
    const editor = page.getByRole('textbox', { name: '메모 내용' });
    await editor.waitFor();
    await page.getByRole('button', { name: '색상' }).click();
    await page.getByRole('button', { name: '보라' }).click();
    await editor.fill('크기를 바꾸며 편집');
    await page.setViewportSize({ width: 176, height: 170 });
    assert(await editor.evaluate(input => input === document.activeElement));
    assert.equal(await editor.inputValue(), '크기를 바꾸며 편집');
    await page.waitForFunction(() => window.memoWrites?.some(note => note.content === '크기를 바꾸며 편집' && note.color === 'violet'));

    await editor.fill('닫기 직전의 마지막 입력');
    await page.evaluate(() => window.memoBridge.dispatchEvent(new MessageEvent('message', {
      data: { type: 'workspace-memo-flush', requestId: 'fixture-memo', version: 1 },
    })));
    await page.waitForFunction(() => window.memoReply?.type === 'workspace-memo-flushed');
    assert.equal(await page.evaluate(() => window.memoWrites.at(-1).content), '닫기 직전의 마지막 입력');
    assert(await editor.evaluate(input => input.readOnly), 'The acknowledged editor must not accept another edit before the native window closes.');
    await render(page, 'memo-list');
    await page.getByRole('searchbox', { name: '메모 검색' }).waitFor();
    await render(page, 'memo-note');
    await editor.waitFor();

    await page.evaluate(() => { window.memoOffline = true; window.memoSnapshot(true); });
    await editor.fill('오프라인에서 쓴 초안');
    await web.evaluate(() => { window.memoOffline = true; });
    await render(web, 'memo-note');
    assert.equal(await web.getByRole('textbox', { name: '메모 내용' }).inputValue(), '오프라인에서 쓴 초안');
    await render(page, 'memo-list');
    await page.getByRole('button', { name: '오프라인에서 쓴 초안 열기' }).waitFor();
    await web.evaluate(() => { window.memoOffline = false; window.memoSnapshot(false); });
    await web.waitForFunction(() => window.memoWrites?.at(-1)?.content === '오프라인에서 쓴 초안');
    await page.waitForFunction(() => !Object.keys(localStorage).some(key => key.startsWith('geuttun-memo-draft:')));
    await page.evaluate(() => { window.memoOffline = false; });

    await render(page, 'todo');
    const task = page.getByRole('checkbox', { name: '완료한 항목' });
    await task.waitFor();
    const title = page.getByRole('textbox', { name: '할 일 제목' });
    await title.fill('작성 중');
    await hide('todo-completed', 'todo-date');
    assert.equal(await task.isVisible(), false);
    await checkSizes('todo composer');
    assert.equal(await title.inputValue(), '작성 중');
    assert(await page.getByRole('button', { name: '추가', exact: true }).isEnabled());
    await hide();
    assert(await task.isChecked());
    await task.click({ trial: true }); // The restored task remains reachable below the composer in a short window.
    assert.deepEqual(errors, []);
    console.log('PASS Chromium widget resizing at 250/420/900px, display items, calendar navigation, memo search, close-save, offline recovery, todo state and web isolation.');
  } finally { await browser.close(); }
}

const verify = process.argv.includes('--responsive') ? checkResponsiveWidgets : main;
verify().catch(error => { console.error(error); process.exitCode = 1; });
