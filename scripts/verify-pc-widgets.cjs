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

function load(name, replacements = {}) {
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
  vm.compileFunction(outputText, ['exports', 'require'], { filename })(exports, importFixture);
  return exports;
}

const contract = load('pcSnapshot.ts');
const clock = load('ClockCalendar.tsx');
const forecast = load('forecast.ts');
const notes = load('UsageNotes.tsx');
const speedTest = load('measureInternetSpeed.ts');
const speedTestView = load('InternetSpeedTest.tsx', { './measureInternetSpeed': speedTest });
const systemHistory = load('SystemUsageHistory.tsx');
const controls = { './DevicePanelControls': load('DevicePanelControls.tsx') };
const panels = load('DevicePanels.tsx', {
  './SystemPanel': load('SystemPanel.tsx', { ...controls, './InternetSpeedTest': speedTestView, './SystemUsageHistory': systemHistory }),
  './UsagePanel': load('UsagePanel.tsx', controls),
  './MiraBoxPanel': load('MiraBoxPanel.tsx', { ...controls, './pcSnapshot': contract }),
  './DockPanel': load('DockPanel.tsx', controls),
});
const sourceTime = Date.parse('2024-02-29T14:59:00Z'); // 23:59 on leap day in Korea
const layoutId = 1_812_365_004_517;
const fixtureArt = 'iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jRfcAAAAASUVORK5CYII=';
const [firstProfile, secondProfile, firstPage, secondPage, thirdPage, fourthPage] = ['1', '2', '3', '4', '5', '6'].map(id => id.repeat(32));
const firstLocation = { profileId: firstProfile, pageId: firstPage };
const secondLocation = { profileId: firstProfile, pageId: secondPage };
const thirdLocation = { profileId: secondProfile, pageId: thirdPage };
const localMira = {
  updatedAt: sourceTime, online: true, hasPage: true, layoutId: layoutId + 1, profileTitle: '테스트 프로필',
  following: true, selected: firstLocation, deviceActive: firstLocation,
  profiles: [
    { id: firstProfile, title: '테스트 프로필', preferredPageId: firstPage,
      pages: [{ id: firstPage, number: 1 }, { id: secondPage, number: 2 }] },
    { id: secondProfile, title: '두 번째 프로필', preferredPageId: thirdPage,
      pages: [{ id: thirdPage, number: 1 }, { id: fourthPage, number: 2 }] },
  ],
  slots: [
    { index: 7, kind: '웹', title: '테스트 링크', art: fixtureArt, mode: 'local' },
    { index: 8, kind: '폴더', title: '테스트 폴더', art: 'https://example.invalid/private.png', mode: 'local' },
    { index: 21, kind: '단축키', title: '테스트 단축키', art: 'iVBORw0KGgo=', mode: 'hardware' },
    { index: 23, kind: '앱', title: '테스트 로컬 앱', mode: 'hardware', unavailableReason: 'local-target-unavailable' },
    { index: 30, kind: 'GitHub', title: '테스트 알림', mode: 'confirm' },
    { index: 31, kind: '앱', title: '테스트 앱', mode: 'local' },
  ],
};
const manualMira = { ...localMira, following: false, selected: thirdLocation, profileTitle: '두 번째 프로필', layoutId: layoutId + 2,
  settings: { syncDevice: false, monitorId: null, monitors: [] },
  slots: [{ index: 31, kind: '웹', title: '둘러보는 키', mode: 'local' }] };
const manyMiraProfiles = Array.from({ length: 18 }, (_, index) => {
  const id = (100 + index).toString(16).padStart(32, '0');
  const page = (200 + index).toString(16).padStart(32, '0');
  return { id, title: '장면 ' + String(index + 1).padStart(2, '0'), preferredPageId: page, pages: [{ id: page, number: 1 }] };
});
const syncRevision = 'a'.repeat(32), monitorId = 'b'.repeat(32);
const primaryDisplay = { id: 'c'.repeat(32), label: '1 · 기본' };
const executionDisplay = { id: monitorId, label: '2 · 왼쪽' };
const extraMonitors = Array.from({length: 5}, (_, index) =>
  ({id: (600 + index).toString(16).padStart(32, '0'), label: `${3 + index} · 아래`}));
const syncingMira = { ...localMira, syncRevision, settings: { syncDevice: true, monitorId: null,
  effectiveMonitorId: primaryDisplay.id, monitors: [primaryDisplay, executionDisplay] } };
const localN4 = {
  ...syncingMira, model: 'n4', layoutId: layoutId + 41,
  profileTitle: 'N4 작업', profiles: [{ ...localMira.profiles[0], title: 'N4 작업' }],
  slots: [
    { index: 9, kind: '웹', title: 'N4 링크', art: fixtureArt, mode: 'local' },
    { index: 13, kind: '앱', title: '노브 음량', art: fixtureArt, mode: 'local' },
  ],
};
const sharedN4 = {
  updatedAt: sourceTime, profiles: 1, pages: 2, keys: 2, online: true, layoutId: layoutId + 42,
  slots: [{ index: 9, label: '웹', runnable: true }, { index: 13, label: '앱', runnable: true }],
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
  assert.deepEqual(contract.webPcPanels.map(({ id }) => id), ['system', 'clock', 'usage', 'mirabox', 'mirabox-n4']);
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
  assert.equal(Object.hasOwn(snapshot.usage, 'flow'), false);
  assert.equal(Object.hasOwn(snapshot.usage, 'claudeDaily'), false);
  const usageWith = fields => readPcSnapshot({ ...fixture, usage: { ...fixture.usage, ...fields } }).usage;
  for (const value of [null, {}, '[]', [{ date: '2024-02-30', tokens: 100 }]]) {
    assert.equal(Object.hasOwn(usageWith({ claudeDaily: value }), 'claudeDaily'), false);
  }
  assert.deepEqual(usageWith({ claudeDaily: [] }).claudeDaily, []);
  const claudeDaily = usageWith({ claudeDaily: [
    ...daily.slice().reverse(), { date: '2024-02-28', tokens: 421 },
    { date: '2024-03-01', tokens: 7 }, { date: '2024-03-02', tokens: 44 },
    { date: '2024-04-31', tokens: 55 }, { date: '2024-03-05', tokens: -1 },
    { date: '2024-03-06', tokens: 1.5 }, { date: '2024-03-07', tokens: Number.MAX_SAFE_INTEGER + 1 },
  ] }).claudeDaily;
  assert.deepEqual(claudeDaily.map(row => row.date), ['2024-03-01', '2024-03-02', '2024-03-03', '2024-03-04', '2024-03-05', '2024-03-06', '2024-03-07']);
  assert.deepEqual(claudeDaily.map(row => row.tokens), [7, 2, 3, 4, 5, 6, null]);
  const provider = usageWith({ providers: [
    { id: 'codex', status: 'WAIT', authStatus: 'connected' },
    { id: 'claude', status: 'WAIT', authStatus: 'signed-out' },
    { id: 'antigravity', status: 'WAIT', authStatus: 'private-input' },
  ] }).providers;
  assert.equal(Object.hasOwn(provider[0], 'authStatus'), false);
  assert.equal(provider[1].authStatus, 'signed-out');
  assert.equal(Object.hasOwn(provider[2], 'authStatus'), false);
  assert.equal(Object.hasOwn(usageWith({ providers: [{ id: 'claude', status: 'WAIT', authStatus: 'private-input' }] }).providers[0], 'authStatus'), false);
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
  assert.equal(snapshot.miraboxN4, null, 'previous samples have no N4 reading');
  const n4Sample = readPcSnapshot({ ...fixture, miraboxN4: {
    ...sharedN4, profileTitle: privateText, slots: [...sharedN4.slots, { index: 14, label: '앱', runnable: true }],
  } });
  assert.deepEqual(n4Sample.miraboxN4.slots, [sharedN4.slots[0], { ...sharedN4.slots[1], runnable: false }]);
  assert.equal(n4Sample.miraboxN4.profileTitle, undefined);
  assert.equal(n4Sample.miraboxN4.layoutId, sharedN4.layoutId);
  assert.deepEqual(n4Sample.mirabox, snapshot.mirabox, 'N4 never replaces the XL reading');
  assert.equal(readPcSnapshot({ ...fixture, miraboxN4: { ...sharedN4, layoutId: -1 } }).miraboxN4.layoutId, null);
  const n4 = contract.readLocalMiraBox({ ...localN4, slots: [...localN4.slots,
    { ...localN4.slots[0], index: 14 }, { ...localN4.slots[0], index: 31 }] }, 'n4');
  assert.deepEqual(n4.slots.map(key => [key.index, key.mode]), [[9, 'local'], [13, 'hardware']]);
  assert.equal(n4.slots[1].title, '노브 음량');
  assert.equal(n4.slots[1].art, 'data:image/png;base64,' + fixtureArt);
  assert.equal(contract.readLocalMiraBox(localMira, 'n4'), null, 'a legacy XL reply cannot authorize an N4 key');
  assert.equal(contract.readLocalMiraBox(localN4, 'xl'), null);
  const withPrivateMira = contract.readPcSnapshot({
    ...fixture, localMiraBox: localMira, mirabox: {...fixture.mirabox, profileTitle: localMira.profileTitle,
      profileRecords: localMira.profiles, deviceActive: localMira.deviceActive, selected: localMira.selected, following: true,
      syncRevision, settings: syncingMira.settings,
      unavailableReason: 'unsupported-device',
      slots: [{index: 7, label: '웹', runnable: true, title: '테스트 링크', art: fixtureArt, accent: '#5588EE',
        group: '작업', unavailableReason: 'physical-only'}]},
  });
  assert.equal(withPrivateMira.localMiraBox, undefined);
  assert.equal(withPrivateMira.mirabox.profileTitle, undefined);
  assert.equal(withPrivateMira.mirabox.profileRecords, undefined);
  assert.equal(withPrivateMira.mirabox.deviceActive, undefined);
  assert.equal(withPrivateMira.mirabox.selected, undefined);
  assert.equal(withPrivateMira.mirabox.following, undefined);
  assert.equal(withPrivateMira.mirabox.syncRevision, undefined);
  assert.equal(withPrivateMira.mirabox.settings, undefined);
  assert.equal(withPrivateMira.mirabox.unavailableReason, undefined);
  assert.deepEqual(withPrivateMira.mirabox.slots, [{index: 7, label: '웹', runnable: true}]);
  const pluginSlots = [
    {index: 0, kind: 'Codex', title: '새 채팅', mode: 'confirm', state: 'running', art: fixtureArt},
    {index: 1, kind: 'Codex', title: '프로젝트 전환', mode: 'confirm', state: 'confirmation-needed'},
    {index: 2, kind: 'GitHub', title: '리뷰 요청', mode: 'hardware', unavailableReason: 'plugin-unavailable'},
    {index: 3, kind: 'GitHub', title: '알림', mode: 'confirm', state: 'failed', unavailableReason: 'plugin-unresponsive'},
    {index: 4, kind: 'Codex', title: '분석', mode: 'confirm', state: 'completed', unavailableReason: 'plugin-unsupported'},
    {index: 5, kind: '앱', title: '앱', mode: 'local', state: 'running', unavailableReason: 'plugin-unavailable'},
  ];
  const specialKeys = contract.readLocalMiraBox({...localMira, slots: pluginSlots.map(key => ({...key, bridge: privateText, token: privateText}))});
  assert.deepEqual(specialKeys.slots.map(key => [key.mode, key.state, key.unavailableReason]), [
    ['confirm', 'running', null], ['confirm', 'confirmation-needed', null], ['hardware', null, 'plugin-unavailable'],
    ['confirm', 'failed', 'plugin-unresponsive'], ['hardware', 'completed', 'plugin-unsupported'], ['local', null, null],
  ]);
  assert(!JSON.stringify(specialKeys).includes(privateText));
  const presentation = contract.readLocalMiraBox({
    ...localMira,
    status: { codex: 'Codex 상태 연결됨', gitHub: '테스트 저장소 · PR #12', gitHubFooter: '최근 실패 1', token: privateText },
    slots: [{ ...pluginSlots[1], art: fixtureArt, accent: '#54C3DA', group: '작업', detail: '개발 프로젝트' },
      { index: 12, kind: 'GitHub', mode: 'confirm', detail: '리뷰 2' },
      { index: 13, kind: '웹', mode: 'local', animation: 'google', art: fixtureArt },
      { index: 14, kind: '웹', mode: 'local', animation: '../private', art: fixtureArt },
      { ...pluginSlots[0], art: 'https://example.invalid/remote.png', accent: 'not-a-color', index: 15 }],
  });
  assert.equal(presentation.status.gitHubFooter, '최근 실패 1');
  assert.equal(presentation.slots[0].detail, '개발 프로젝트');
  assert.equal(presentation.slots[0].art, 'data:image/png;base64,' + fixtureArt);
  assert.equal(presentation.slots[0].accent?.toUpperCase(), '#54C3DA');
  assert.equal(presentation.slots[0].group, '작업');
  assert.equal(presentation.slots[2].animation, 'google');
  assert.equal(presentation.slots[3].animation, undefined);
  assert.equal(presentation.slots[4].art, null);
  assert.equal(presentation.slots[4].accent, undefined);
  assert(!JSON.stringify(presentation).includes(privateText));
  const sharedKeys = contract.readPcSnapshot({...fixture, mirabox: {...fixture.mirabox, slots: pluginSlots.slice(0, 4)
    .map(key => ({...key, label: key.kind, runnable: true, token: privateText}))}}).mirabox.slots;
  assert.deepEqual(sharedKeys, pluginSlots.slice(0, 4).map(key => ({index: key.index, label: key.kind, runnable: false})));
  const localDeck = contract.readLocalMiraBox({
    ...localMira, slots: [...localMira.slots, {index: 7, kind: '앱'}, {index: 32, kind: '앱'}],
  });
  assert.equal(localDeck.slots.length, 6);
  assert.equal(localDeck.slots[0].art, 'data:image/png;base64,' + fixtureArt);
  assert.equal(localDeck.slots[1].art, null);
  assert.equal(localDeck.slots.find(key => key.index === 21).unavailableReason, 'physical-only');
  assert.equal(localDeck.slots.find(key => key.index === 23).unavailableReason, 'local-target-unavailable');
  assert.equal(contract.readLocalMiraBox({...localMira, hasPage: false, unavailableReason: 'unsupported-device'}).unavailableReason, 'unsupported-device');
  assert.equal(contract.readLocalMiraBox({...localMira, unavailableReason: 'unsupported-device'}).unavailableReason, null);
  assert.equal(contract.readLocalMiraBox({...localMira, online: false}).layoutId, null);
  assert.equal(contract.readLocalMiraBox({...localMira, hasPage: false}).slots.length, 0);
  assert.deepEqual(localDeck.navigation.selected, firstLocation);
  assert.deepEqual(localDeck.navigation.profiles[1].pages, [{ id: thirdPage, number: 1 }, { id: fourthPage, number: 2 }]);
  assert.equal(contract.readLocalMiraBox({...localMira, following: undefined}).navigation, null, 'previous native replies still display their active page');
  assert.equal(contract.readLocalMiraBox({...localMira, following: 'yes'}), null);
  assert.equal(contract.readLocalMiraBox(manualMira).layoutId, manualMira.layoutId);
  assert.equal(contract.readLocalMiraBox({...manualMira, deviceActive: thirdLocation}).layoutId, manualMira.layoutId);
  assert.equal(contract.readLocalMiraBox({...manualMira, settings: undefined}).layoutId, null);
  assert.equal(contract.readLocalMiraBox({...manualMira, settings: syncingMira.settings}).layoutId, null);
  assert.equal(contract.readLocalMiraBox({...localMira, deviceActive: secondLocation}).layoutId, null);
  assert.equal(contract.readLocalMiraBox(syncingMira).syncRevision, syncRevision);
  assert.equal(contract.readLocalMiraBox({...syncingMira, online: null}).syncRevision, null);
  assert.equal(contract.readLocalMiraBox({...syncingMira, syncRevision: '../unsafe'}).syncRevision, null);
  assert.deepEqual(contract.readLocalMiraBox({...syncingMira, settings: { ...syncingMira.settings, monitorId, effectiveMonitorId: monitorId,
    monitors: [executionDisplay, {...executionDisplay, label: 'Duplicate'}, { id: '../unsafe', label: 'Invalid' }],
  }}).settings, { syncDevice: true, monitorId, effectiveMonitorId: monitorId, monitors: [executionDisplay] });
  const unknownSelection = contract.readLocalMiraBox({...localMira, selected: {...firstLocation, pageId: thirdPage}});
  assert.equal(unknownSelection.hasPage, false);
  assert.equal(unknownSelection.slots.length, 0);
  const numberedPages = Array.from({ length: 257 }, (_, index) => ({ id: (index + 10).toString(16).padStart(32, '0'), number: index + 1 }));
  const catalogue = Array.from({ length: 129 }, (_, index) => ({ id: (index + 10).toString(16).padStart(32, '0'), pages: numberedPages }));
  const bounded = contract.readLocalMiraBox({...localMira, profiles: catalogue});
  assert.equal(bounded.navigation.profiles.length, 128);
  assert.equal(bounded.navigation.profiles[0].pages.length, 256);
  const malformed = contract.readLocalMiraBox({...localMira, profiles: [
    { ...localMira.profiles[0], preferredPageId: '../bad', pages: [{ id: '../bad', number: 1 }, { id: firstPage, number: 1 },
      { id: thirdPage, number: 1 }, { id: firstPage, number: 2 }] },
    { ...localMira.profiles[0], title: 'Duplicate profile' },
    { id: '../path', pages: numberedPages },
  ]});
  assert.deepEqual(malformed.navigation.profiles, [{ id: firstProfile, title: '테스트 프로필', preferredPageId: firstPage,
    pages: [{ id: firstPage, number: 1 }] }]);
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

const claudeUsage = {
  ...fixture.usage,
  providers: [
    fixture.usage.providers[0],
    { id: 'claude', status: 'OK', authStatus: 'connected', short: 0, weekly: 48, measuredAt: sourceTime,
      shortReset: sourceTime + 60 * 60_000, weeklyReset: sourceTime + 3 * 86_400_000 },
    fixture.usage.providers[2],
  ],
  claudeDaily: daily.map((item, index) => ({ ...item, tokens: index === 1 ? null : index * 1024 })),
};

async function checkClaudeUsage() {
  let view;
  const start = now;
  const events = [];
  const normalized = (usage) => contract.readPcSnapshot({ ...fixture, usage }).usage;
  function render(usage) {
    const sample = normalized(usage);
    return element(React.Fragment, null, element(panels.UsagePanel, { usage: sample }),
      element(notes.UsageNotes, { usage: sample, waiting: false, action: target => events.push(target) }));
  }
  function quota() { return view.root.findByProps({ 'data-provider': 'claude' }); }
  function history() { return view.root.findByProps({ 'data-token-history': 'claude' }); }
  await act(async () => { view = create(render(claudeUsage)); });
  try {
    assert.equal(quota().findByProps({ 'aria-label': '5시간 잔여' }).props.value, 0);
    assert.equal(quota().findByProps({ 'aria-label': '7일 잔여' }).props.value, 48);
    assert.equal(quota().findAllByType('small').filter(item => renderedText(item).includes('리셋')).length, 2);
    assert.match(renderedText(quota()), /측정 시점 기준 하루 약 16%p 사용 가능/);
    assert.match(renderedText(quota()), /CLI 로그인 확인됨/);
    assert.match(renderedText(quota()), /Claude Code 상태줄에서 수집/);
    assert.match(renderedText(quota()), /마지막 측정/);
    assert.equal(quota().findByType('time').props.dateTime, new Date(sourceTime).toISOString());
    assert.equal(history().findByProps({ 'aria-label': '날짜별 Claude 토큰 사용량' }).findAllByType('li').length, 7);
    assert.match(renderedText(history()), /측정 PC의 Claude Code 세션 기록 · PC 현지 날짜 기준/);
    assert.match(renderedText(history().findAllByType('li')[0]), /, 0 토큰/);
    assert.match(renderedText(history().findAllByType('li')[1]), /집계 없음/);
    assert.equal(view.root.findByProps({ 'aria-label': '날짜별 Codex 토큰 사용량' }).findAllByType('li').length, 7);
    assert.doesNotMatch(renderedText(view.root), /Flow 크레딧/);
    assert.equal(view.root.findAllByType('form').length, 1);
    await act(async () => view.root.findAllByType('button').find(button => renderedText(button) === '기록 비우기').props.onClick());
    assert.deepEqual(events, ['note/antigravity/-/-']);

    async function update(provider, daily) {
      await act(async () => view.update(render({ ...claudeUsage,
        providers: [claudeUsage.providers[0], { id: 'claude', ...provider }, claudeUsage.providers[2]],
        claudeDaily: daily,
      })));
    }
    await update({ status: 'WAIT', authStatus: 'connected' }, null);
    assert.match(renderedText(quota()), /수집 대기.*CLI 로그인 확인됨/);
    assert.match(renderedText(quota()), /다음 응답/);
    assert.equal(quota().findAllByType('progress').length, 0);
    assert.match(renderedText(history()), /일별 토큰을 확인하지 못했습니다/);
    await update({ status: 'SETUP', authStatus: 'connected' }, []);
    assert.match(renderedText(quota()), /상태줄 연결 필요/);
    assert.match(renderedText(quota()), /기존 상태줄/);
    assert.match(renderedText(history()), /일별 집계 기록이 없습니다/);
    await update({ ...claudeUsage.providers[1], status: 'STALE', authStatus: 'signed-out' }, claudeUsage.claudeDaily);
    assert.match(renderedText(quota()), /CLI 로그아웃 상태/);
    assert.equal(quota().findAllByType('time').length, 0);
    assert.equal(quota().findAllByType('progress').length, 0);
    assert.equal(history().findAllByType('li').length, 7);
    for (const [authStatus, label] of [['checking', /로그인 확인 중/], ['unavailable', /로그인 상태 미확인/]]) {
      await update({ status: 'WAIT', authStatus });
      assert.match(renderedText(quota()), label);
    }
    // The mounted card ages even when a remote PC has sent no new snapshot.
    await update(claudeUsage.providers[1]);
    const resets = () => quota().findAllByType('small').map(renderedText)
      .filter(text => text.includes('리셋')).map(text => text.split(' 리셋')[0]);
    const originalResets = resets();
    async function advance(time) {
      now = time;
      await act(async () => { for (const tick of [...timers.values()]) tick(); });
    }
    await advance(sourceTime + 15 * 60_000);
    assert.match(renderedText(quota()), /조회 완료/);
    await advance(now + 10_000);
    assert.match(renderedText(quota()), /갱신 대기.*마지막 측정/);
    assert.deepEqual(quota().findAllByType('progress').map(meter => meter.props.value), [0, 48]);
    assert.deepEqual(resets(), originalResets);
    assert.equal(quota().findByType('time').props.dateTime, new Date(sourceTime).toISOString());
    assert.doesNotMatch(renderedText(quota()), /하루 약|조회 완료/);
    await update({ ...claudeUsage.providers[1], status: 'STALE' });
    assert.deepEqual(resets(), originalResets, 'persisted native stale windows render after a cold start');
    await update({ ...claudeUsage.providers[1], measuredAt: now, short: 82, weekly: 0,
      shortReset: now + 4 * 3_600_000, weeklyReset: now + 4 * 86_400_000 });
    assert.match(renderedText(quota()), /조회 완료.*마지막 측정/);
    assert.deepEqual(quota().findAllByType('progress').map(meter => meter.props.value), [82, 0]);
    assert.equal(quota().findByType('time').props.dateTime, new Date(now).toISOString());
    assert(resets().every((value, index) => value !== originalResets[index]));
    await advance(start);
    await update({ ...claudeUsage.providers[1], shortReset: sourceTime - 1 }, undefined);
    assert.equal(quota().findAllByType('progress').length, 2);
    assert.match(renderedText(quota()), /갱신 대기.*리셋 시각 지남/);
    await update({ ...claudeUsage.providers[1], status: 'STALE', short: null, shortReset: null });
    assert.deepEqual(quota().findAllByType('progress').map(meter => meter.props.value), [48]);
    await update({ status: 'STALE', measuredAt: sourceTime });
    assert.equal(quota().findAllByType('progress').length, 0, 'an older host without saved percentages cannot supply historical values');
    await update({ ...claudeUsage.providers[1], status: 'STALE', measuredAt: sourceTime + 120_000 });
    assert.equal(quota().findAllByType('progress').length, 0, 'future observations cannot become last-known readings');
    await update({ ...claudeUsage.providers[1], authStatus: undefined, measuredAt: null });
    assert.match(renderedText(quota()), /측정 시각 미제공/);
    assert.doesNotMatch(renderedText(quota()), /하루 약|로그인 확인됨/);
  } finally {
    await act(async () => view.unmount());
    now = start;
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
    assert.match(renderedText(system), /CPU 온도를 읽지 못했습니다.*Core Temp를 실행/);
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
    let edited;
    const custom = 'a'.repeat(32);
    const orderedDock = contract.readPcDock([
      {id:custom, label:'내 문서', part:'tool-shortcuts', kind:'folder', target:'private path'},
      {id:'gemini', label:'Gemini', part:'web-shortcuts', kind:'web'},
      {id:custom, label:'Duplicate', part:'tool-shortcuts', kind:'folder'},
    ]);
    assert.deepEqual(orderedDock.map(item => item.id), [custom, 'gemini']);
    assert(!JSON.stringify(orderedDock).includes('private path'));
    await act(async () => { edited = create(element(panels.DockPanel, { desktop: true, items: orderedDock,
      onEdit: () => events.push('dock-edit'), onAction: id => events.push(id) })); });
    try {
      const buttons = edited.root.findAllByType('button');
      assert.deepEqual(buttons.map(renderedText), ['바로가기 편집', '내 문서', 'Gemini']);
      await act(async () => buttons[1].props.onClick());
      assert.equal(events.pop(), 'dock-item/' + custom);
      await act(async () => buttons[0].props.onClick());
      assert.equal(events.pop(), 'dock-edit');
    } finally { await act(async () => edited.unmount()); }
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
  const provider = { async prices() { return bars; } };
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
  // The 관심 종목 widget hook with the Android bridge recorded: what it would hand the home widget.
  const published = [];
  const mobileSnapshot = load('../_lib/mobileMarketSnapshot.ts');
  const preferences = { instrument: data.indices[0], months: 3, mode: 'line', revision: 4, ready: true };
  const mobileMarket = load('../_lib/mobileMarketWidget.ts', {
    '../market/marketData': data,
    './mobileMarketSnapshot': mobileSnapshot,
    './mobileDashboardWidget': {
      getDashboardPlatform: () => window.__geuttunNativeMarket ? 'windows' : 'android',
      async publishMobileMarket(uid, payload) { published.push({ uid, payload: JSON.parse(JSON.stringify(payload)) }); },
    },
  });
  const Market = load('../market/MarketDashboard.tsx', {
    '@/app/propig/_lib/mobileMarketWidget': mobileMarket,
    '@/lib/desktopWorkspaceRoute': host,
    '@/contexts/AuthContext': { useAuth: () => auth },
    '@/app/propig/_lib/dashboardPreferences': { useMarketView: () => preferences },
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
        return provider.prices(instrument);
      },
    },
    './MarketChart': load('../market/MarketChart.tsx'),
    './marketData': data, './marketConnection': connection,
    './windowsMarketSnapshot': load('../market/windowsMarketSnapshot.ts', {
      '@/app/propig/_lib/mobileMarketSnapshot': mobileSnapshot,
      './marketData': data,
    }),
    './marketClient': {
      async loadPrices(key, instrument) {
        requests.push({ key, code: instrument.code });
        return provider.prices(instrument);
      },
    },
  }).default;
  return { Market, connection, requests, storageCalls, linked, published, preferences, provider };
}

async function checkMarketReconnect() {
  const auth = { currentUser: null, loading: true };
  const host = { isWindowsDashboard: false, isWindowsMenuWidget: false };
  const { Market, connection, requests, storageCalls, linked, published, preferences, provider } = marketFixture(auth, host);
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

    const snapshots = [];
    const requestId = '92e9c1fa-750b-42ab-bf3c-5461fe727b20';
    const bridge = new EventTarget();
    bridge.postMessage = message => snapshots.push(structuredClone(message));
    window.chrome = { webview: bridge };
    window.top = window;
    window.__geuttunNativeMarket = { id: requestId, snapshotOnly: true };
    await reopen();
    assert.equal(view.toJSON(), null, 'the one-shot quote reader mounts no chart or key editor');
    assert.equal(snapshots.length, 1, 'the one-shot reader publishes after its quote requests settle');
    const [{ type, version, id, snapshot }] = snapshots;
    assert.deepEqual([type, version, id], ['market-snapshot', 1, requestId]);
    assert.deepEqual(Object.keys(snapshot).sort(), ['listRevision', 'quotes', 'status', 'watchlist']);
    assert.equal(snapshot.listRevision, 4);
    assert.equal(snapshot.status, 'ready');
    assert.deepEqual(snapshot.quotes.map(quote => quote.code), ['KOSPI', 'KOSDAQ']);
    assert(snapshot.quotes.every(quote => Number.isSafeInteger(quote.quotedAt) && quote.close === 1234.5));
    assert.deepEqual(Object.keys(snapshot.quotes[0]).sort(), ['change', 'close', 'code', 'date', 'quotedAt']);
    assert(!JSON.stringify(snapshots).includes('fixture-windows-profile'), 'the Windows bridge carries no saved key');
    window.__geuttunNativeMarket = { id: requestId, snapshotOnly: false };
    await reopen();
    assert(button('새로고침'), 'the full native detail document keeps the usual market controls');
    start = requests.length;
    const command = id => bridge.dispatchEvent(new MessageEvent('message', {
      data: { type: 'market-command', version: 1, id, action: 'refresh' },
    }));
    await act(async () => command('11111111-1111-4111-a111-111111111111'));
    assert.equal(requests.length, start, 'an old market round cannot trigger a lookup');
    await act(async () => command(requestId));
    expectQuotes('fixture-windows-profile', start);
    preferences.ready = false;
    snapshots.length = 0;
    const existingTimers = new Set(timers.keys());
    await act(async () => view.update(render()));
    assert.equal(snapshots.length, 0, 'the cached account list gets a grace period for server confirmation');
    await act(async () => {
      for (const [timer, callback] of timers) if (!existingTimers.has(timer)) callback();
    });
    assert.equal(snapshots.at(-1)?.snapshot.listRevision, -1, 'a cached account list is unconfirmed');
    preferences.ready = true;
    await act(async () => view.update(render()));
    assert.equal(snapshots.at(-1)?.snapshot.listRevision, 4, 'the server-confirmed list carries its stored revision');
    assert.deepEqual(snapshots.at(-1).snapshot.quotes, snapshots.at(-2).snapshot.quotes,
      'confirming the list does not make already received prices newer');
    const pendingQuotes = new Map();
    const regularPrices = provider.prices;
    provider.prices = instrument => instrument.kind === 'stock'
      ? new Promise(resolve => pendingQuotes.set(instrument.code, resolve))
      : regularPrices(instrument);
    async function serverSelect(code) {
      preferences.instrument = { kind: 'stock', code, name: code, market: 'KOSPI', isin: null };
      await act(async () => view.update(render()));
      assert(pendingQuotes.has(code));
    }
    preferences.revision = 65;
    await serverSelect('035420');
    await serverSelect('000660');
    const bar = close => ({ date: '2024-02-29', close, change: 1.2 });
    await act(async () => pendingQuotes.get('000660')([bar(12345)]));
    const last = snapshots.at(-1).snapshot;
    assert.equal(last.listRevision, 65);
    assert.equal(last.watchlist[0].code, '000660');
    assert(last.quotes.some(quote => quote.code === '000660' && quote.close === 12345));
    start = snapshots.length;
    await act(async () => pendingQuotes.get('035420')([bar(98765)]));
    assert.equal(snapshots.length, start, 'a late quote for a previously confirmed selection cannot republish its list');
    provider.prices = regularPrices;
    preferences.instrument = { kind: 'index', code: 'KOSPI', name: '코스피' };
    preferences.revision = 4;
    delete window.__geuttunNativeMarket;
    delete window.top;

    host.isWindowsMenuWidget = true;
    window.location.pathname = '/propig/desktop/menu';
    const beforeDashboardWidget = storageCalls.length;
    await reopen();
    expectPrompt();
    assert.equal(inputs('checkbox').length, 1);
    assert.equal(inputs('checkbox')[0].props.checked, false, 'account sharing in a detached dashboard requires consent');
    assert.equal(storageCalls.length, beforeDashboardWidget, 'a detached InPrivate dashboard never reads a permanent device key');

    // 관심 종목 widget: signed-in sessions hand over received quotes only, never a key, and guests nothing.
    assert(published.length > 0, 'a signed-in Android dashboard publishes the widget snapshot');
    assert(published.every(entry => entry.uid !== null), 'a guest session publishes nothing');
    const handed = JSON.stringify(published.map(entry => entry.payload));
    for (const key of [accountKey, secondKey, guestKey]) assert(!handed.includes(key), 'no service key reaches the widget');
    for (const entry of published) {
      assert.deepEqual(Object.keys(entry.payload).sort(), ['failed', 'listRevision', 'quotedAt', 'quotes', 'watchlist']);
      assert.deepEqual(entry.payload.watchlist.map(item => item.code), ['KOSPI', 'KOSDAQ']);
      assert.equal(entry.payload.listRevision, 4, 'the server-confirmed list revision orders the widget list');
    }
    assert(published.some(entry => entry.payload.quotes.some(quote => quote.code === 'KOSPI' && quote.close === 1234.5)));
  } finally {
    await act(async () => view.unmount());
    delete window.chrome;
    delete window.__geuttunMarketProfile;
    delete window.__geuttunNativeMarket;
    delete window.top;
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
    onSnapshot: (query, options, next, error) => {
      assert.deepEqual(options, { includeMetadataChanges: true }, 'the PC list learns when a cached answer is confirmed');
      const stream = { query, next, error, stopped: false };
      accounts.push(stream);
      return () => { stream.stopped = true; };
    },
  };
  const Board = load('PcWidgetBoard.tsx', {
    'next/dynamic': () => market,
    '@/lib/desktopWorkspaceRoute': host,
    'firebase/firestore': firestore, '@/firebase/config': { db: {} },
    '@/contexts/AuthContext': { useAuth: () => auth },
    './pcSnapshot': contract, './ClockCalendar': clock, './DevicePanels': panels, './UsageNotes': notes,
    './WeatherPanel': { WeatherPanel: () => element('h2', null, '독립 예보') },
  }).default;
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
      'propig-widgets:todo', 'propig-widgets:todo-planner', 'propig-widgets:memo',
      'propig-widgets:memo-workspace', 'propig-widgets:sticky-notes', 'propig-widgets:habit-daily',
    ], 'the PC widget page launches each independent everyday widget');
    // Launch buttons say what opens where (docs/geuttun-design-rules.md): the filled primary opens the widget, the
    // outlined secondary opens its settings, and the connection status sits beside them.
    const launchLink = target => view.root.findAllByType('a').find(link => link.props.href === 'propig-widgets:' + target);
    const settingsLink = label => view.root.findAllByType('a').find(link => renderedText(link) === `${label} 위젯 설정`);
    assert.equal(settingsLink('시스템 정보').props.href, 'propig-widgets:settings/system');
    assert.equal(renderedText(launchLink('system')), '이 PC에서 시스템 정보 열기');
    assert.match(renderedText(view.root), /그뚠뎃이 설치된 이 PC에서/);
    await act(async () => accounts[0].next({ docs: [device('b', 'A secondary', layoutId + 8), device('a', 'A primary')] }));
    assert.match(renderedText(view.root), /A primary/);
    // The web only knows the PC's last sample, so the status shows when it was measured and how it was received.
    const connectionOf = () => {
      const box = view.root.findAll(node => node.props && Object.hasOwn(node.props, 'data-connection') && typeof node.type === 'string')[0];
      return { kind: box.props['data-connection'], tone: box.props['data-tone'], source: box.props['data-source'],
        text: renderedText(box.findByProps({ role: 'status' })) };
    };
    assert.deepEqual([connectionOf().kind, connectionOf().tone], ['recent', 'applied']);
    assert.match(connectionOf().text, /^선택한 PC · 서버에서 받은 측정값, 측정 뒤 1분 이내측정 \S+ \d\d:\d\d · 그때까지 그뚠뎃이 이 PC에서 공유하고 있었습니다$/);
    assert.doesNotMatch(connectionOf().text, /실행 중/, 'a server sample only proves the PC shared up to its measurement');
    const single = (extra, metadata) => accounts[0].next({ docs: [device('a', 'A primary', layoutId, extra)], metadata });
    const minute = 60_000;
    // Every case names the PC's own measurement time (sampledAt) and, for a cached answer, that the server is still
    // being checked, so an old cached copy never reads like a server-confirmed one.
    const stamp = /측정 \S+ \d\d:\d\d/.source;
    for (const [extra, metadata, kind, tone, source, text] of [
      [{ sampledAt: sourceTime - 2 * minute }, { fromCache: true }, 'cached', 'pending', 'cache',
        new RegExp(`^공유한 PC · 이 기기에 저장된 사본, 서버 확인 중${stamp} · 측정 뒤 2분 · 서버에서 새 값을 받으면 바뀝니다$`)],
      [{ sampledAt: sourceTime - 2 * minute }, { fromCache: false }, 'recent', 'applied', 'server',
        new RegExp(`^공유한 PC · 서버에서 받은 측정값, 측정 뒤 2분${stamp} · 그때까지 그뚠뎃이 이 PC에서 공유하고 있었습니다$`)],
      [{ sampledAt: sourceTime - 5 * minute }, { fromCache: false }, 'stale', 'attention', 'server',
        new RegExp(`^공유한 PC · 측정 뒤 5분 지남, 새 값 없음${stamp} · 그뚠뎃이 꺼져 있거나 공유가 멈췄을 수 있습니다$`)],
      [{ sampledAt: sourceTime - 5 * minute }, { fromCache: true }, 'stale', 'attention', 'cache',
        new RegExp(`^공유한 PC · 측정 뒤 5분 지남, 새 값 없음${stamp} · 그뚠뎃이 꺼져 있거나 공유가 멈췄을 수 있습니다 · 이 기기에 저장된 사본, 서버 확인 중$`)],
      [{ sampledAt: sourceTime + 4 * minute }, { fromCache: false }, 'future', 'attention', 'server',
        new RegExp(`^공유한 PC · 측정 시각이 이 기기보다 4분 앞섭니다${stamp} · PC와 이 기기의 시계를 확인해 주세요$`)],
      [{ source: 'legacy' }, { fromCache: false }, 'legacy', 'attention', 'server',
        new RegExp(`^공유한 PC · 이전 형식의 측정값${stamp} · 그뚠뎃을 업데이트하면 연결 상태가 보입니다$`)],
      [{ source: 'legacy' }, { fromCache: true }, 'legacy', 'attention', 'cache',
        new RegExp(`^공유한 PC · 이전 형식의 측정값${stamp} · 그뚠뎃을 업데이트하면 연결 상태가 보입니다 · 이 기기에 저장된 사본, 서버 확인 중$`)],
    ]) {
      await act(async () => single(extra, metadata));
      const shown = connectionOf();
      assert.deepEqual([shown.kind, shown.tone, shown.source], [kind, tone, source], JSON.stringify(extra) + JSON.stringify(metadata));
      assert.match(shown.text, text);
      assert.doesNotMatch(shown.text, /실행 중|연결됨|마지막 수신/);
    }
    // An empty list from the cache is not final: it waits for the server instead of saying there is no PC.
    await act(async () => accounts[0].next({ docs: [], metadata: { fromCache: true } }));
    assert.deepEqual([connectionOf().kind, connectionOf().tone, connectionOf().source], ['empty-cached', 'pending', 'cache']);
    assert.equal(connectionOf().text, '이 기기에 저장된 PC 목록이 비어 있습니다 · 서버 확인 중');
    assert.doesNotMatch(renderedText(view.root), /공유한 PC가 없습니다/);
    await act(async () => accounts[0].next({ docs: [], metadata: { fromCache: false } }));
    assert.deepEqual([connectionOf().kind, connectionOf().source], [undefined, 'server']);
    assert.equal(connectionOf().text, '공유한 PC가 없습니다.', 'the server answer settles the empty list');
    await act(async () => accounts[0].next({ docs: [device('b', 'A secondary', layoutId + 8), device('a', 'A primary')] }));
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
    const n4Keys = () => view.root.findByProps({ 'aria-label': '현재 페이지 키 배치' });
    assert.equal(n4Keys().findAllByType('button').length, 0, 'the N4 panel cannot launch XL keys from an older PC');
    await act(async () => accounts[0].next({ docs: [device('a', 'A primary'),
      device('b', 'A secondary', layoutId + 8, { miraboxN4: sharedN4 })] }));
    assert.equal(n4Keys().findAllByType('li').length, 10);
    const n4Knobs = view.root.findByProps({ 'aria-label': '터치바·노브' });
    assert.equal(n4Knobs.findAllByType('li').length, 4);
    assert.equal(n4Knobs.findAllByType('button').length, 0);
    await act(async () => n4Keys().findByProps({ 'aria-label': '10번 키, 웹 실행 확인' }).props.onClick());
    assert.equal(window.location.href, 'propig-widgets:press-n4/' + 'b'.repeat(32) + '/' + sharedN4.layoutId + '/9');
    await act(async () => accounts[0].next({ docs: [device('b', 'A secondary', layoutId + 8, {
      miraboxN4: { ...sharedN4, online: false, updatedAt: now },
    }), device('a', 'A primary')] }));
    const offlineDevice = view.root.findByType(panels.MiraBoxPanel);
    assert.match(renderedText(offlineDevice), /측정 시 기기 오프라인/);
    const panelAction = offlineDevice.findByProps({ 'data-widget-part': 'connection' }).parent.findAllByType('button')
      .find(button => renderedText(button) === 'Stream Dock 제어판 열기');
    assert(panelAction && !panelAction.props.disabled);
    await act(async () => panelAction.props.onClick());
    assert.equal(window.location.href, 'propig-widgets:dock/' + 'b'.repeat(32) + '/mira-controls');
    await act(async () => accounts[0].next({ docs: [device('b', 'A secondary', layoutId + 8, {
      alias: '작업실 PC', sharedItems: { system: true, usage: true, mirabox: false }, miraboxN4: sharedN4,
    }), device('a', 'A primary')] }));
    assert.equal(renderedText(chooser.findAllByType('option')[1]), '작업실 PC');
    assert.match(renderedText(view.root), /웹 공유에서 선택하지 않은 항목/);
    assert.equal(view.root.findAllByProps({ 'aria-label': '10번 키, 웹 실행 확인' }).length, 0);
    await act(async () => choosePanel('MiraBox XL').props.onClick());
    assert.match(renderedText(view.root), /웹 공유에서 선택하지 않은 항목/);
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
    await act(async () => choosePanel('시계·날씨').props.onClick());
    assert.match(renderedText(view.root), /독립 예보/);
    assert.doesNotMatch(renderedText(view.root), /로그인하면|PC가 없습니다/);
    const tabLabels = () => view.root.findByType('nav').findAllByType('button').map(renderedText);
    assert.deepEqual(tabLabels(), contract.webPcPanels.map(({ label }) => label));
    for (const retired of ['달력', '바로가기 독', '국내 증시'])
      assert(!tabLabels().includes(retired), `그뚠웹 no longer offers the ${retired} panel`);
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
      host.isWindowsDashboard = true;
      await act(async () => view.update(element(Board)));
      assert.deepEqual(tabLabels(), contract.pcPanels.map(({ label }) => label), 'the 그뚠뎃 dashboard keeps every panel');
      for (const { id, label } of contract.pcPanels) {
        await act(async () => choosePanel(label).props.onClick());
        assert.equal(settingsLink(label).props.href, `propig-widgets:settings/${id}`);
        if (id !== 'market') assert.equal(renderedText(launchLink(id)), `바탕화면에 ${label} 열기`);
        assert.equal(window.location.searchParams.get('panel'), id, `Windows must detach the visible ${id} panel`);
        assert.equal(window.location.searchParams.get('keep'), '1');
        assert.equal(window.location.hash, '#pc');
        assert.equal(activeHistory.state.nextRoute, 'pc-widgets');
      }
      await act(async () => choosePanel('달력').props.onClick());
      assert.match(renderedText(view.root), /2024년/);
      await act(async () => choosePanel('국내 증시').props.onClick());
      assert.match(renderedText(view.root), /시세 데이터 연결/);
      assert.doesNotMatch(renderedText(view.root), /로그인하면|PC 목록을/);
      await act(async () => view.root.findByProps({type: 'password'}).props.onChange({target: {value: 'public-data-test-fixture'}}));
      await act(async () => view.root.findByType('form').props.onSubmit({preventDefault() {}}));
      assert.match(renderedText(view.root), /코스피/);
      assert.match(renderedText(view.root), /1,234.5/);
      assert(view.root.findAllByType('polyline').length > 0);
      assert(view.root.findAllByType('a').some(link => link.props.href === 'propig-widgets:market' && renderedText(link) === '바탕화면에 띄우기'));
      host.isWindowsDashboard = false;
      await act(async () => view.update(element(Board)));
      const current = () => renderedText(view.root.findByType('nav').findByProps({ 'aria-current': 'page' }));
      assert.equal(current(), '시스템 정보', 'a Windows-only panel falls back to the system panel on 그뚠웹');
      assert.doesNotMatch(renderedText(view.root), /시세 데이터 연결|코스피/);
      const beforeWebSelection = window.location.href;
      await act(async () => choosePanel('시계·날씨').props.onClick());
      assert.equal(window.location.href, beforeWebSelection, 'ordinary web panel selection keeps its existing URL');
    } finally {
      window.location = previousLocation;
      delete window.history;
      host.isWindowsDashboard = false;
    }
  } finally { await act(async () => view.unmount()); }

  const response = (id, data, localMiraBox, result, sharingState) => bridge.dispatchEvent(new MessageEvent('message', {
    data: { version: 1, requestId: id, type: 'pc-widget-state', data: { sample: data, sharing: false, ...sharingState }, localMiraBox, result },
  }));
  auth.currentUser = { uid: 'account-a' };
  const first = '2f72dd63-74df-4768-ad80-836fb7f73122';
  const second = '962b86f5-5b40-4120-b4ec-a93f0faedd13';
  await act(async () => { view = create(element(Board, { requestId: first })); });
  try {
    assert.equal(view.root.findAllByProps({ 'aria-labelledby': 'everyday-widgets-title' }).length, 0,
      'the everyday catalog must not take space in an independent widget');
    assert(!view.root.findAllByType('a').some(link => link.props.href?.startsWith('propig-widgets:settings/')),
      'standalone widgets use their native caption settings button');
    assert.equal(accounts.length, 2, 'native panel reads its own PC');
    assert.deepEqual(messages[0], { version: 1, requestId: first, type: 'pc-widget-read' });
    await act(async () => { response(second, fixture); response(first, { version: 2 }); });
    assert.doesNotMatch(renderedText(view.root), /Fixture CPU/);
    await act(async () => response(first, { ...fixture, system: { ...fixture.system, hardware } }, localMira));
    assert.doesNotMatch(renderedText(view.root), /테스트 프로필|두 번째 프로필|테스트 링크/);
    const section = part => view.root.findAllByType('details').find(node => node.props['data-widget-part'] === part);
    assert.equal(section('cpu').props.open, undefined);
    assert.match(renderedText(section('cpu').findByType('summary')), /0%.*0 °C/);
    assert.match(renderedText(section('cpu')), /Fixture CPU · 16코어 · 32스레드/);
    assert.equal(section('memory').props.open, undefined);
    assert.match(renderedText(section('memory')), /DDR5.*64 GiB.*16 GiB.*6,000 MT\/s/);
    assert.equal(section('motherboard').props.open, undefined);
    assert.match(renderedText(section('motherboard')), /Fixture maker/);
    assert.match(renderedText(section('operating-system')), /26100/);
    await act(async () => view.root.findByProps({ 'aria-expanded': false }).props.onClick());
    const share = view.root.findAllByType('button').find(button => renderedText(button) === '이 PC를 내 웹에 공유');
    await act(async () => share.props.onClick());
    assert.deepEqual(messages.at(-1), { version: 1, requestId: first, type: 'pc-widget-action', target: 'share-on' });
    const connection = () => view.root.findByProps({ 'aria-label': 'PC 연결 설정' });
    const connectionButton = text => connection().findAllByType('button').find(button => renderedText(button) === text);
    const retry = () => connectionButton('웹 사본 삭제 다시 시도');
    const sharingReply = (state, result, id = first) => act(async () => response(id, fixture, null, result, state));
    const personalization = { alias: '이전 PC', shareItems: { system: true, usage: true, mirabox: true } };
    await sharingReply({ sharing: false, personalization }, '');
    const form = connection().findByType('form');
    await act(async () => form.findByProps({type: 'text'}).props.onChange({target: {value: '내 작업 / PC'}}));
    await act(async () => form.findAllByProps({type: 'checkbox'})[2].props.onChange({target: {checked: false}}));
    assert.equal(connectionButton('이 PC를 내 웹에 공유').props.disabled, true, 'cannot opt in with unsaved sharing choices');
    await act(async () => form.props.onSubmit({preventDefault() {}}));
    assert.equal(messages.at(-1).target, 'pc-personalize/110/' + encodeURIComponent('내 작업 / PC'));
    const saved = { alias: '내 작업 / PC', shareItems: { ...personalization.shareItems, mirabox: false } };
    await sharingReply({ sharing: false, personalization: saved }, '');
    assert.equal(connectionButton('이 PC를 내 웹에 공유').props.disabled, false);
    await act(async () => connectionButton('이 PC를 내 웹에 공유').props.onClick());
    assert.equal(messages.at(-1).target, 'share-on');
    await sharingReply({ sharing: true, personalization: saved }, '');
    await act(async () => connectionButton('공유 중지 및 웹 측정값 삭제').props.onClick());
    assert.equal(messages.at(-1).target, 'share-off');
    await sharingReply({ removing: true, deletionStatus: 'pending' }, '');
    assert.match(renderedText(connection()), /공유를 중지했어요.*삭제를 기다리는 중/);
    assert.equal(retry().props.disabled, false);
    assert.equal(connectionButton('이 PC를 내 웹에 공유'), undefined);
    await sharingReply({ removing: true, deletionStatus: 'deleting' });
    assert.equal(retry().props.disabled, true);
    assert.match(renderedText(connection()), /삭제하는 중/);
    await sharingReply({ removing: true, deletionStatus: 'failed', cloudStatus: 'older upload result' });
    assert.match(renderedText(connection().findByProps({ role: 'alert' })), /삭제하지 못했어요/);
    assert.doesNotMatch(renderedText(connection()), /삭제하는 중|older upload result/);
    await act(async () => retry().props.onClick());
    assert.equal(messages.at(-1).target, 'share-delete-retry');
    await sharingReply({ removing: true, deletionStatus: 'deleting' }, '');
    await sharingReply({ deletionStatus: 'complete' });
    assert.match(renderedText(connection()), /측정값을 삭제했어요/);
    assert(connectionButton('이 PC를 내 웹에 공유'));
    await sharingReply({ removing: true, deletionStatus: 'failed' }, '', second);
    assert.match(renderedText(connection()), /측정값을 삭제했어요/, 'another document cannot change deletion status');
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
    await act(async () => response(first, fixture, localMira, '오래된 응답'));
    assert.doesNotMatch(renderedText(view.root), /테스트 프로필|오래된 응답/);
    await act(async () => response(second, fixture, {...localMira, updatedAt: now - 60_000}, '준비됨'));
    assert.equal(view.root.findAllByType('li').length, 32);
    assert.match(renderedText(view.root), /테스트 프로필/);
    assert.match(renderedText(view.root.findByProps({role: 'status'})), /준비됨/);
    const clickLocal = view.root.findByProps({ 'aria-label': '8번 키, 테스트 링크 실행' }).props.onClick;
    const beforePress = messages.length;
    await act(async () => { clickLocal(); clickLocal(); });
    assert.equal(messages.length, beforePress + 1, 'only one local key action can be pending');
    assert.equal(messages.at(-1).target, 'mira-key/' + localMira.layoutId + '/7');
    await act(async () => response(second, fixture, localMira));
    assert.match(renderedText(view.root.findByProps({role: 'status'})), /테스트 링크 · 실행을 요청하고 창 위치를 확인하는 중/);
    const changed = {...localMira, layoutId: localMira.layoutId + 2};
    await act(async () => response(second, fixture, changed, '키 배치가 변경되었습니다.'));
    assert.match(renderedText(view.root.findByProps({role: 'status'})), /키 배치가 변경/);
    const refresh = view.root.findAllByType('button').find(button => renderedText(button) === '새로고침');
    await act(async () => refresh.props.onClick());
    assert.equal(messages.at(-1).type, 'pc-widget-read');
    assert.doesNotMatch(renderedText(view.root.findByProps({role: 'status'})), /키 배치가 변경/);
    await act(async () => view.root.findByProps({ 'aria-label': '31번 키, 테스트 알림 실행 확인' }).props.onClick());
    assert.equal(messages.at(-1).target, 'mira-key/' + changed.layoutId + '/30');
    await act(async () => response(second, fixture, {...changed, online: false}, '기기 오프라인'));
    assert.equal(view.root.findAllByProps({ 'aria-label': '8번 키, 테스트 링크 실행' }).length, 0);
    await act(async () => response(second, fixture, changed));
    const tab = view.root.findByProps({ role: 'tab', 'aria-label': '두 번째 프로필' });
    const browseClick = tab.props.onClick;
    const beforeBrowse = messages.length;
    await act(async () => { browseClick(); browseClick(); });
    assert.equal(messages.length, beforeBrowse + 1, 'a browse request shares the local key action lock');
    assert.deepEqual(messages.at(-1), {
      version: 1, type: 'pc-widget-action', requestId: second, target: `mira-view/${secondProfile}/${thirdPage}`,
    });
    await act(async () => response(second, fixture, manualMira, ''));
    assert.equal(tab.props['aria-selected'], true);
    assert.match(renderedText(view.root.findByProps({ role: 'status' })), /고정한 페이지/);
    assert.equal(view.root.findAllByType('li').length, 32);
    assert.match(view.root.findAllByType('li')[31].props.title, /둘러보는 키/);
    await act(async () => view.root.findByProps({ 'aria-label': '32번 키, 둘러보는 키 실행' }).props.onClick());
    assert.equal(messages.at(-1).target, 'mira-key/' + manualMira.layoutId + '/31');
    await act(async () => response(second, fixture, manualMira, ''));
    await act(async () => response(second, fixture, {...manualMira, deviceActive: thirdLocation}));
    assert.equal(tab.props['data-device-active'], true);
    assert.equal(view.root.findAllByType('li').flatMap(row => row.findAllByType('button')).length, 1);
    const returnButton = view.root.findAllByType('button').find(button => renderedText(button) === '기기 활성 페이지로 돌아가기');
    await act(async () => returnButton.props.onClick());
    assert.equal(messages.at(-1).target, 'mira-follow');
    await act(async () => response(second, fixture, {...changed, selected: secondLocation, deviceActive: secondLocation, slots: []}, ''));
    assert.equal(view.root.findByProps({ role: 'tab', 'aria-label': '테스트 프로필 · 기기 활성' }).props['aria-selected'], true);
    assert.equal(view.root.findByProps({ 'aria-label': '다음 페이지' }).props['aria-disabled'], true);
    const enabled = { ...syncingMira, updatedAt: Date.now() };
    const disabled = {...enabled, settings: {...enabled.settings, syncDevice: false }};
    await act(async () => response(second, fixture, disabled, ''));
    const sync = () => view.root.findByProps({ type: 'checkbox' });
    assert.equal(sync().props.checked, false);
    await act(async () => sync().props.onChange({target: {checked: true}}));
    assert.equal(messages.at(-1).target, 'mira-sync-on');
    await act(async () => response(second, fixture, enabled, '동기화 켜짐'));
    assert.equal(sync().props.checked, true);
    await act(async () => view.root.findByProps({ 'aria-label': '다음 페이지' }).props.onClick());
    assert.equal(messages.at(-1).target, `mira-sync/${syncRevision}/${firstProfile}/${secondPage}`);
    assert.match(renderedText(view.root.findByProps({role: 'status'})), /기기에서 결과를 확인하는 중/);
    await act(async () => response(second, fixture, enabled));
    assert.match(renderedText(view.root.findByProps({role: 'status'})), /기기에서 결과를 확인하는 중/);
    const switched = { ...enabled, selected: secondLocation, deviceActive: secondLocation };
    await act(async () => response(second, fixture, switched, '같은 Stream Dock XL에서 요청한 프로필과 페이지를 확인했습니다.'));
    assert.match(renderedText(view.root.findByProps({role: 'status'})), /요청한 프로필과 페이지를 확인/);
    await act(async () => view.root.findByProps({ role: 'tab', 'aria-label': '두 번째 프로필' }).props.onClick());
    assert.equal(messages.at(-1).target, `mira-sync/${syncRevision}/${secondProfile}/${thirdPage}`);
    await act(async () => response(second, fixture, switched, 'Stream Dock 제어판을 열어 주세요.'));
    assert.match(renderedText(view.root.findByProps({role: 'status'})), /제어판을 열어/);
    const monitorButton = label => view.root.findAllByType('button').find(button => renderedText(button) === label);
    assert.equal(monitorButton('자동').props['aria-pressed'], true);
    await act(async () => monitorButton(executionDisplay.label).props.onClick());
    assert.equal(messages.at(-1).target, `mira-monitor/${monitorId}`);
    await act(async () => response(second, fixture, {...switched, settings: {...enabled.settings, monitorId, monitors: [primaryDisplay]}}, ''));
    assert.equal(monitorButton('자동').props['aria-pressed'], false);
    assert.equal(monitorButton(primaryDisplay.label).props['data-effective'], undefined);
    assert.match(renderedText(view.root), /선택한 실행 모니터가 연결되어 있지 않습니다/);
    await act(async () => monitorButton('자동').props.onClick());
    assert.equal(messages.at(-1).target, 'mira-monitor/default');
    await act(async () => response(second, fixture, {...enabled, online: false}, ''));
    assert.equal(view.root.findByProps({ 'aria-label': '다음 페이지' }).props['aria-disabled'], true);
    assert.match(renderedText(view.root), /위젯에서 둘러보려면 기기 동기화를 꺼/);
    await act(async () => sync().props.onChange({target: {checked: false}}));
    assert.equal(messages.at(-1).target, 'mira-sync-off');
    await act(async () => response(second, fixture, disabled, ''));
    await act(async () => view.root.findByProps({ 'aria-label': '다음 페이지' }).props.onClick());
    assert.equal(messages.at(-1).target, `mira-view/${firstProfile}/${secondPage}`);
  } finally {
    await act(async () => view.unmount());
    window.location.search = '';
  }
  window.location.search = '?panel=mirabox-n4';
  await act(async () => { view = create(element(Board, { requestId: second })); });
  try {
    const keyActions = () => view.root.findAllByType('li').flatMap(cell => cell.findAllByType('button'));
    await act(async () => { response(second, fixture, localMira); response(first, fixture, localN4); });
    assert.equal(keyActions().length, 0, 'neither an XL layout nor an N4 reply intended for a different window enables a key');
    assert.doesNotMatch(renderedText(view.root), /테스트 프로필|테스트 링크|N4 작업|N4 링크/);
    await act(async () => response(second, fixture, localN4));
    assert.match(renderedText(view.root), /N4 작업/);
    assert.equal(keyActions().length, 1);
    await act(async () => keyActions()[0].props.onClick());
    assert.equal(messages.at(-1).target, 'mira-key/' + localN4.layoutId + '/9');
    await act(async () => response(second, fixture, { ...localN4, layoutId: null }, ''));
    assert.equal(keyActions().length, 0, 'an N4 page without a valid revision stays read-only');
  } finally {
    await act(async () => view.unmount());
    window.location.search = '';
  }
  const replyTo = (action, result) => bridge.dispatchEvent(new MessageEvent('message', {
    data: { version: 1, type: 'pc-widget-action-result', requestId: action.requestId, actionId: action.actionId, result },
  }));
  const actionDeadline = new Map();
  const setTimeout = window.setTimeout;
  const clearTimeout = window.clearTimeout;
  window.setTimeout = (callback, delay) => {
    const id = setTimeout(callback, delay);
    if (delay === 30_000) actionDeadline.set(id, callback);
    return id;
  };
  window.clearTimeout = id => { actionDeadline.delete(id); clearTimeout(id); };
  const expireAction = () => {
    assert.equal(actionDeadline.size, 1);
    const [[id, expire]] = actionDeadline;
    window.clearTimeout(id);
    expire();
  };
  const statusText = () => renderedText(view.root.findByProps({role: 'status'}));
  try {
    for (const panel of ['mirabox', 'dock']) {
      window.location.search = `?panel=${panel}`;
      window.__geuttunPcWidgetActionIds = true;
      const mira = panel === 'mirabox';
      const state = {...localMira, updatedAt: Date.now()};
      const button = () => mira
        ? view.root.findByProps({'aria-label': '8번 키, 테스트 링크 실행'})
        : view.root.findAllByType('button').find(button => renderedText(button) === 'Chrome');
      const disabled = () => mira ? button().props['aria-disabled'] : button().props.disabled;
      const feedback = value => view.root.findAllByType('li').filter(li => li.props['data-feedback'] === value);
      await act(async () => { view = create(element(Board, { requestId: first })); });
      try {
        await act(async () => response(first, fixture, state));
        const click = button().props.onClick;
        const before = messages.length;
        await act(async () => { click(); click(); });
        assert.equal(messages.length, before + 1, `${panel}: two immediate clicks emit one request`);
        const previous = messages.at(-1);
        assert.equal(previous.actionId, 1);
        assert.equal(disabled(), true);
        if (mira) {
          assert.equal(feedback('pending').length, 1);
          assert.match(feedback('pending')[0].props.title, /테스트 링크/);
          assert.equal(feedback('result').length, 0);
          assert.match(statusText(), /테스트 링크 · 실행을 요청하고/);
        }
        await act(async () => response(first, fixture, state, 'Uncorrelated reply'));
        assert.equal(disabled(), true);
        await act(async () => expireAction());
        assert.match(statusText(), /Windows 응답을 받지 못했습니다.*실행된 창/);
        assert.equal(disabled(), false);
        assert.equal(messages.length, before + 1, `${panel}: timeout does not relaunch`);
        await act(async () => button().props.onClick());
        const current = messages.at(-1);
        assert.equal(current.actionId, 2);
        await act(async () => { replyTo(previous, 'Late first result'); replyTo({...current, requestId: second}, 'Another document'); });
        assert.equal(disabled(), true);
        assert.doesNotMatch(statusText(), /Late|Another/);
        await act(async () => replyTo(current, mira ? '2 · 왼쪽에서 창을 확인했습니다.' : 'Matching result'));
        assert.equal(disabled(), false);
        const expected = mira ? /테스트 링크 · 2 · 왼쪽에서 창을 확인했습니다\./ : /Matching result/;
        assert.match(statusText(), expected);
        if (mira) {
          assert.equal(feedback('pending').length, 0);
          assert.equal(feedback('result').length, 1);
          assert.match(feedback('result')[0].props.title, /테스트 링크/);
        }
        assert.equal(actionDeadline.size, 0);
        await act(async () => replyTo(previous, 'Another late result'));
        assert.match(statusText(), expected);
      } finally { await act(async () => view.unmount()); }
    }

    delete window.__geuttunPcWidgetActionIds;
    window.location.search = '?panel=dock';
    await act(async () => { view = create(element(Board, { requestId: first })); });
    try {
      const chrome = () => view.root.findAllByType('button').find(button => renderedText(button) === 'Chrome');
      await act(async () => response(first, fixture));
      await act(async () => chrome().props.onClick());
      assert.equal(messages.at(-1).actionId, undefined, 'legacy host keeps the version-one action shape');
      await act(async () => expireAction());
      assert.match(statusText(), /다시 열어 주세요/);
      assert.equal(chrome().props.disabled, true, 'an untagged late reply cannot be attributed to a subsequent request');
      await act(async () => response(first, fixture, null, 'Original result'));
      assert.match(statusText(), /Original result/);
      assert.equal(chrome().props.disabled, false);
      await act(async () => chrome().props.onClick());
      assert.equal(actionDeadline.size, 1);
    } finally { await act(async () => view.unmount()); }
    assert.equal(actionDeadline.size, 0);
  } finally {
    delete window.__geuttunPcWidgetActionIds;
    window.location.search = '';
    window.setTimeout = setTimeout;
    window.clearTimeout = clearTimeout;
  }
  window.__geuttunPcWidgetVisibility = true;
  const setInterval = window.setInterval;
  const clearInterval = window.clearInterval;
  const polls = new Map();
  window.setInterval = (callback, delay) => {
    const id = setInterval(callback, delay);
    if (delay === 4000) polls.set(id, callback);
    return id;
  };
  window.clearInterval = id => { polls.delete(id); clearInterval(id); };
  const visibility = (id, expanded) => bridge.dispatchEvent(new MessageEvent('message', {
    data: { version: 1, requestId: id, type: 'pc-widget-visibility', expanded },
  }));
  const tick = () => { for (const poll of polls.values()) poll(); };
  const reads = id => messages.filter(message => message.requestId === id && message.type === 'pc-widget-read').length;
  const initialReads = reads(first);
  const otherReads = reads(second);
  let other;
  try {
    await act(async () => { view = create(element(Board, { requestId: first })); });
    assert.deepEqual(messages.at(-1), { version: 1, requestId: first, type: 'pc-widget-visibility-ready' });
    await act(async () => { visibility(first, false); visibility(second, true); tick(); });
    assert.equal(reads(first), initialReads, 'a renderer connected while folded must not start polling');
    assert.equal(polls.size, 0);
    await act(async () => { other = create(element(Board, { requestId: second })); });
    await act(async () => visibility(second, true));
    assert.equal(reads(second), otherReads + 1);
    await act(async () => visibility(first, true));
    assert.equal(reads(first), initialReads + 1, 'unfolding triggers an immediate read');
    await act(async () => { visibility(first, true); tick(); });
    assert.equal(reads(first), initialReads + 2, 'duplicate expanded messages do not add intervals or immediate reads');
    await act(async () => { visibility(first, false); tick(); });
    assert.equal(polls.size, 1);
    assert.equal(reads(first), initialReads + 2);
    assert.equal(reads(second), otherReads + 3, 'folding one widget leaves the other polling');

    await act(async () => { response(first, fixture); view.root.findByProps({ 'aria-expanded': false }).props.onClick(); });
    await act(async () => view.root.findAllByType('button').find(button => renderedText(button) === '이 PC를 내 웹에 공유').props.onClick());
    assert.deepEqual(messages.at(-1), { version: 1, requestId: first, type: 'pc-widget-action', target: 'share-on' });

    await act(async () => { document.visibilityState = 'hidden'; document.dispatchEvent(new Event('visibilitychange')); visibility(first, true); });
    assert.equal(polls.size, 0);
    await act(async () => { document.visibilityState = 'visible'; document.dispatchEvent(new Event('visibilitychange')); });
    assert.equal(reads(first), initialReads + 3);
    assert.equal(reads(second), otherReads + 4);

    const reloaded = '1048cc23-ffb9-4203-a575-f7a5fc82505f';
    await act(async () => view.update(element(Board, { requestId: reloaded })));
    await act(async () => { visibility(first, true); visibility(reloaded, false); tick(); });
    assert.equal(reads(reloaded), 0, 'a reconnected folded document never inherits old visibility');
    await act(async () => visibility(reloaded, true));
    assert.equal(reads(reloaded), 1);
  } finally {
    await act(async () => { view.unmount(); other?.unmount(); });
    window.setInterval = setInterval;
    window.clearInterval = clearInterval;
    document.visibilityState = 'visible';
    delete window.__geuttunPcWidgetVisibility;
  }
  console.log('PASS native widget polling pauses per collapsed document, resumes immediately, and keeps actions connected.');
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
    bookmarks: '@/app/bookmarks/page',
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
    // The 그뚠 reset fence (docs/account-deletion-device-contract.md 4.2): no reset in this fixture.
    '@/app/propig/_lib/geuttunResetGuard': {
      assertPageGenerationInTx() {}, geuttunResetPath: uid => ['users', uid, 'accountState', 'geuttunReset'],
      GeuttunResetPending: class GeuttunResetPending extends Error {},
    },
    '@/app/propig/_lib/geuttunLocalData': { setDeviceLocal: (_uid, key, value) => window.localStorage.setItem(key, value) },
    'firebase/firestore': {
      runTransaction: async (_db, update) => update({ get: async () => ({ data: () => undefined }), set() {} }),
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
    for (const id of ['', 'unknown', '__proto__', 'dock/share-on', 'bucket']) {
      await open(id);
      assert.equal(view.root.findAllByType('output').length, 0);
      assert.equal(messages.length, 0, 'unregistered screen IDs cannot start an authenticated session');
    }
    const ids = [...Object.keys(screenModules).filter(id => id !== 'habit'), 'calculator', 'habit',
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
      assert.equal(screen['data-screen'], id === 'habit' ? 'habit-daily' : id);
      if (id === 'store') {
        screen.onOpenDashboard();
        assert.equal(messages.at(-1).target, '/propig');
        for (const app of store.PROPIG_STORE_APPS.filter(app => app.status === 'available')) {
          screen.onOpenApp(app.id);
          assert.deepEqual(messages.at(-1), { version: 1, requestId: ready.requestId, type: 'workspace-open', target: app.path });
        }
      } else if (id === 'habit-daily') {
        // 기록·통계·관리·설명서 switch inside this one window instead of asking Windows for another window.
        const sent = messages.length;
        await act(async () => screen.onViewChange('stats'));
        assert.equal(view.root.findByType('output').props['data-screen'], 'habit-stats');
        assert.equal(messages.length, sent, 'a habit view tab does not open another window');
        await act(async () => window.dispatchEvent(new CustomEvent('geuttun-habit-view', { detail: 'manual' })));
        assert.equal(view.root.findByType('output').props['data-screen'], 'habit-manual', 'Windows switches the open habit window');
        await act(async () => window.dispatchEvent(new CustomEvent('geuttun-habit-view', { detail: 'unknown' })));
        assert.equal(view.root.findByType('output').props['data-screen'], 'habit-manual');
        assert.equal(messages.length, sent);
        view.root.findByType('output').props.onWorkspaceWrite();
        assert.equal(messages.at(-1).type, 'workspace-records-changed');
      } else if (id === 'dashboard') {
        screen.onOpenRoute('/habit-tracker');
        assert.equal(messages.at(-1).target, '/habit-tracker');
      }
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
  // 그뚠웹 retired 국내 증시; the registration, widget id and route stay for 그뚠뎃 and 그뚠앱.
  assert.equal(store.isPropigStoreAppOnWeb('market'), false);
  assert(['memos', 'habit', 'todo', 'calculator', 'pc-widgets'].every(store.isPropigStoreAppOnWeb));
  assert.equal(store.isPropigStoreAppOnWeb('bucket'), false);
  assert.equal(store.PROPIG_WIDGET_IDS.includes('bucket'), false);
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
    await checkClaudeUsage();
    await checkPanels(sample);
    console.log('PASS Claude Code account quotas, resets, pace, local daily token provenance, authentication states and legacy snapshots.');
    console.log('PASS system widget disk capacity, network counters and on-demand Internet speed test.');
  } finally {
    Date.now = originalNow;
    globalThis.clearInterval = originalClearInterval;
  }
  console.log('PASS PC widgets: temperature sources, market registration and launch, KST rollover, account changes, device-scoped key links and native session isolation.');
}

function forecastPayload(station, start) {
  const sources = [{ id: 3, observation_type: 'forecast', wmo_station_id: station }];
  const weather = Array.from({ length: 168 }, (_, hour) => ({ source_id: 3, timestamp: new Date(start + hour * 3_600_000).toISOString(),
    temperature: hour % 24 - 3, precipitation_probability_6h: hour < 24 ? 0 : null, icon: 'clear-day' }));
  return { sources, weather };
}

async function checkForecast() {
  const { forecastCities, forecastUrl, startOfKoreanDay, koreanDate, parseForecast, describeForecast, loadForecast } = forecast;
  const seoul = forecastCities[0], start = startOfKoreanDay(sourceTime);
  const url = forecastUrl(seoul, sourceTime);
  assert.equal(url.origin, 'https://api.brightsky.dev');
  assert.equal(url.searchParams.get('tz'), 'Asia/Seoul');
  assert.equal(url.searchParams.get('wmo_station_id'), seoul.station);
  assert.equal(koreanDate(start), '2024-02-29');
  const payload = forecastPayload(seoul.station, start);
  const result = describeForecast(parseForecast(payload, seoul, sourceTime), sourceTime);
  assert.equal(result.days.length, 7);
  assert.equal(result.days[0].high, 20);
  assert.equal(result.days[0].low, -3);
  assert.equal(result.days[0].rain, 0);
  assert.equal(result.days[1].rain, null);
  assert.throws(() => parseForecast(payload, forecastCities[1], sourceTime));
  assert.throws(() => parseForecast({ ...payload, weather: [] }, seoul, sourceTime));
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
    '@/contexts/AuthContext': "export const useAuth = () => ({currentUser: window.memoAuth.currentUser})",
    '@/firebase/config': "export const auth = window.memoAuth = {currentUser: {uid: 'widget-fixture'}}, db = {}, ensureFirestorePersistence = async () => {}",
    'firebase/auth': `
      import {auth} from '@/firebase/config';
      export const inMemoryPersistence = {};
      export async function setPersistence() {}
      export async function signOut() { auth.currentUser = null; }
      export async function signInWithCustomToken() {
        if (window.todoAuthFailure) throw Object.assign(new Error('fixture auth'), {code: window.todoAuthFailure});
        return {user: auth.currentUser = {uid: window.sessionUid}};
      }`,
    'next/dynamic': 'export default function dynamic() { return function UnusedMarket() { return null; } }',
    '../market/MarketDashboard': 'export default function UnusedMarket() { return null; }',
    // The web PC list for the board's connection status. Tests set window.pcDevices before rendering.
    'pc-devices': `
      export const collection = (_, ...segments) => segments.join('/');
      export const limit = size => size;
      export const query = source => source;
      export function onSnapshot(_, __, next) { next(window.pcDevices ?? {docs: [], metadata: {fromCache: false}}); return () => {}; }
    `,
    'weather-preferences': `
      export const doc = (_, ...segments) => segments.join('/');
      export function onSnapshot(_, next) { next({get: () => undefined}); return () => {}; }
      export async function setDoc(ref, data) { (window.weatherWrites ||= []).push([ref, data]); }
    `,
    '@/hooks/useStickyNotes': `
      export function subscribeStickyNotes(_, next) {
        const notes = ['검토 메모', '공유 일정', '내용이 긴 메모', '회의 기록', '보관한 메모'].map((title, index) => ({
          id: 'note-' + index, content: title + '\\n' + (index ? '본문 ' + index : '확인할 본문'),
          isPinned: !index, isArchived: index === 4, tags: [], updatedAt: 10 - index, color: 'sun',
        }));
        window.memoSnapshot = (cached, items = notes) => next(items, cached);
        window.memoSnapshot(Boolean(window.memoOffline));
        return () => { window.memoSnapshot = undefined; };
      }
      export function startStickyNoteText() { return { id: 'new', content: '' }; }
      export function watchMemoGeneration(uid, onChange) {
        const entry = { uid, onChange };
        (window.generationWatchers ||= []).push(entry);
        return () => { window.generationWatchers = window.generationWatchers.filter(item => item !== entry); };
      }
      export async function saveStickyNoteText(_, note) {
        window.memoSaveAttempts = (window.memoSaveAttempts ?? 0) + 1;
        if (window.memoGate) await window.memoGate;
        if (window.memoOffline || window.memoCloudFailure) throw new Error('오프라인');
        (window.memoWrites ||= []).push(note);
      }
    `,
  };
  const { outputFiles } = await runtime('esbuild').build({
    absWorkingDir: repo, bundle: true, write: false, outfile: 'widget-fixture.js', jsx: 'automatic',
    define: { 'process.env.NODE_ENV': '"production"' },
    plugins: [{ name: 'widget-fixtures', setup(build) {
      build.onResolve({ filter: /^firebase\/firestore$/ }, ({ importer }) =>
        importer.endsWith('WeatherPanel.tsx') ? { path: 'weather-preferences', namespace: 'fixture' }
          : importer.endsWith('PcWidgetBoard.tsx') ? { path: 'pc-devices', namespace: 'fixture' } : undefined);
      build.onResolve({ filter: /^(?:@\/|firebase\/auth$|next\/dynamic$|\.\.\/market\/MarketDashboard$)/ }, ({ path }) =>
        Object.hasOwn(services, path) ? { path, namespace: 'fixture' } : undefined);
      build.onLoad({ filter: /.*/, namespace: 'fixture' }, ({ path }) => ({ contents: services[path] }));
    } }],
    stdin: { loader: 'tsx', resolveDir: repo, contents: `
      import {createRoot} from 'react-dom/client';
      import {SystemPanel, UsagePanel, MiraBoxPanel, StandaloneMiraBoxPanel} from './src/app/propig/pc-widgets/DevicePanels';
      import PcWidgetBoard from './src/app/propig/pc-widgets/PcWidgetBoard';
      import DesktopPcWidgetsPage from './src/app/propig/desktop/pc-widgets/page';
      import {CalendarPanel} from './src/app/propig/pc-widgets/ClockCalendar';
      import board from './src/app/propig/pc-widgets/PcWidgetBoard.module.css';
      import session from './src/components/desktop/DesktopSession.module.css';
      import DesktopLayout from './src/app/propig/desktop/layout';
      import Memo from './src/app/propig/desktop/_components/DesktopMemoWidget';
      import Todo from './src/app/propig/desktop/_components/DesktopTodoWidget';
      import TodoPage from './src/app/propig/desktop/todo/page';
      import {todoListService, TODO_ANYTIME_COMPLETION_KEY} from './src/services/todoListService';
      const connected = {fromCache: false, hasPendingWrites: false};
      todoListService.subscribeTasks = (uid, next, fail) => {
        const feed = (items, metadata = connected) => next(items, metadata);
        window.todoTasks = feed;
        window.todoTaskError = fail;
        if (uid === 'widget-fixture') feed([{id: 'done', title: '완료한 항목', categoryId: 'work', time: '08:30',
          recurrence: {mode: 'unscheduled'}, completedDates: [TODO_ANYTIME_COMPLETION_KEY]}]);
        return () => { if (window.todoTasks === feed) delete window.todoTasks; };
      };
      todoListService.subscribeCategories = (uid, next) => {
        const feed = (items, metadata = connected) => next(items, metadata);
        window.todoCategories = feed;
        if (uid === 'widget-fixture') feed([{id: 'work', label: '업무', color: '#338855'}]);
        return () => { if (window.todoCategories === feed) delete window.todoCategories; };
      };
      todoListService.setOccurrenceCompleted = async (...args) => { (window.todoWrites ||= []).push(args); };
      todoListService.create = (uid, draft) => new Promise((resolve, reject) => {
        (window.todoCreates ||= []).push({ uid, draft });
        window.finishTodoCreate = success => success ? resolve() : reject(new Error('fixture write failure'));
      });
      const root = createRoot(document.querySelector('#root'));
      window.showWidget = (id, sample, desktop) => {
        const content = {system: <SystemPanel desktop={desktop} system={sample.system} sensors={sample.sensors}/>,
          usage: <UsagePanel usage={sample.usage}/>, 'pc-board': desktop ? <DesktopPcWidgetsPage/> : <PcWidgetBoard/>, 'todo-page': <TodoPage/>,
          mirabox: <MiraBoxPanel mirabox={sample.mirabox} onPress={(index, revision) => { window.pressedKey = [index, revision]; }}/>,
          'mirabox-local': <StandaloneMiraBoxPanel deck={sample.localMira} settings={false} waiting={!!sample.pendingPress}
            pendingPress={sample.pendingPress} resultPress={sample.resultPress} result={sample.pressResult}
            onSettings={() => {}} onControls={() => {}} onRefresh={() => { window.refreshCount = (window.refreshCount ?? 0) + 1; }}
            onBrowse={(profile, page) => { (window.browsedDeckPages ||= []).push([profile, page]); }}
            onFollow={() => { window.followedDeck = true; }}
            onSyncChange={enabled => { window.toggledDeckSync = enabled; }}
            onMonitorChange={id => { window.chosenDeckMonitor = id; }}
            onPress={(index, revision) => { window.pressedKey = [index, revision]; }}/>,
          calendar: <CalendarPanel/>, memo: <Memo/>,
          'memo-list': <Memo key="memo-list" openNote={note => { window.openedMemo = note; }}/>,
          'memo-note': <Memo key={'memo-' + sample.note.id} detached={sample.note} flushRequestId="fixture-memo"/>, todo: <Todo/>}[id];
        const pc = ['system', 'usage', 'calendar', 'mirabox', 'mirabox-local'].includes(id);
        const surface = pc ? <main className={board.board} data-compact={desktop || undefined} data-local-mira={id === 'mirabox-local' || undefined}>{content}</main> : content;
        const viewport = pc && desktop ? <div className={session.workspace}>{surface}</div> : surface;
        root.render(desktop ? <DesktopLayout>{viewport}</DesktopLayout> : viewport);
      };
    ` },
  });
  const browser = await chromium.launch({ executablePath: process.env.CHROME_PATH || chromium.executablePath() });
  try {
    const context = await browser.newContext({ viewport: { width: 250, height: 360 }, timezoneId: 'Asia/Seoul' });
    const errors = [];
    const layoutErrors = new Set();
    context.on('page', page => page.on('pageerror', error => errors.push(error.message)));
    await context.route(/^https?:/, route => { errors.push('Unexpected network request: ' + route.request().url()); return route.abort(); });
    const fixtureOrigin = 'https://widget-fixture.invalid/';
    await context.route(fixtureOrigin, route => route.fulfill({ contentType: 'text/html', body: '<!doctype html><title>Fixture</title>' }));
    const animations = ['google', 'youtube', 'propig'];
    for (const name of animations) {
      const asset = `widgets/mirabox/${name}-frames.png`;
      await context.route(fixtureOrigin + asset, route => route.fulfill({contentType: 'image/png', path: path.join(repo, 'public', asset)}));
    }
    const weatherArt = new Map([
      ['clear-day', ['clear-day', '맑음']], ['clear-night', ['clear-night', '맑음']],
      ['partly-cloudy-day', ['partly-cloudy-day', '구름 조금']], ['partly-cloudy-night', ['partly-cloudy-night', '구름 조금']],
      ['cloudy', ['overcast', '흐림']], ['fog', ['fog', '안개']], ['wind', ['wind', '바람']],
      ['rain', ['rain', '비']], ['sleet', ['sleet', '진눈깨비']], ['snow', ['snow', '눈']], ['hail', ['hail', '우박']],
      ['thunderstorm', ['thunderstorms-rain', '뇌우']], [null, ['not-available', '예보 없음']],
    ]);
    for (const [file] of weatherArt.values()) {
      const asset = `widgets/weather/${file}.png`;
      await context.route(fixtureOrigin + asset, route => route.fulfill({ contentType: 'image/png', path: path.join(repo, 'public', asset) }));
    }
    const forecastDate = new Date('2026-11-21T23:41:00Z'); // Sunday, November 22 in Seoul.
    const seoulWeek = [
      { icon: 'clear-day', high: 14, low: 5, rain: 0 },
      { icon: 'partly-cloudy-day', high: 12, low: 4, rain: 10 },
      { icon: 'cloudy', high: 11, low: 3, rain: 35 },
      { icon: 'rain', high: 9, low: 2, rain: 80 },
      { icon: 'wind', high: 8, low: -1, rain: null },
      { icon: 'snow', high: 4, low: -3, rain: 65 },
      { icon: 'clear-day', high: 10, low: 1, rain: 5 },
    ];
    const missingDay = { icon: null, high: null, low: null, rain: null };
    const busanWeek = [
      { icon: 'fog', high: 18, low: 9, rain: 95 },
      { ...seoulWeek[1], icon: 'clear-night' }, { ...seoulWeek[2], icon: 'partly-cloudy-night' },
      { ...seoulWeek[3], icon: 'sleet' }, { ...seoulWeek[4], icon: 'hail' },
      { ...seoulWeek[5], icon: 'thunderstorm' }, missingDay,
    ];
    const busanCurrentIcon = 'rain'; // At 08:41 the current icon differs from the noon icon in the first card.
    assert.deepEqual(new Set([...seoulWeek, ...busanWeek].map(day => day.icon)), new Set(weatherArt.keys()));
    const stations = new Map([['47108', seoulWeek], ['47153', busanWeek]]);
    await context.route('https://api.brightsky.dev/weather?*', route => {
      const station = new URL(route.request().url()).searchParams.get('wmo_station_id');
      const days = stations.get(station);
      if (!days) return route.abort();
      const response = forecastPayload(station, forecast.startOfKoreanDay(+forecastDate));
      response.weather.forEach((hour, index) => {
        const date = days[Math.floor(index / 24)];
        hour.temperature = index % 24 < 7 ? date.low : date.high;
        hour.icon = station === '47153' && index === 8 ? busanCurrentIcon : date.icon;
        hour.precipitation_probability_6h = date.rain;
      });
      return route.fulfill({ json: response, headers: { 'Access-Control-Allow-Origin': '*' } });
    });
    async function open() {
      const page = await context.newPage();
      await page.goto(fixtureOrigin);
      // Match the hosted shell's font stack and base table-cell padding.
      await page.setContent('<!doctype html><html lang="ko"><meta charset="utf-8"><style>*,::before,::after{box-sizing:border-box}html,body,#root{width:100%;height:100%;margin:0}body{font-family:"Pretendard Variable",Pretendard,-apple-system,sans-serif}th{padding:14px 24px;text-align:left}td{padding:16px 24px}</style><div id="root"></div></html>');
      await page.addStyleTag({ content: outputFiles.find(file => file.path.endsWith('.css')).text });
      await page.addScriptTag({ content: outputFiles.find(file => file.path.endsWith('.js')).text });
      return page;
    }
    const page = await open(), web = await open();
    const sample = { system: workstationReadings({ drives, network, hardware, ram: 25 }), sensors: fixture.sensors, mirabox: fixture.mirabox,
      usage: contract.readPcSnapshot({ ...fixture, usage: claudeUsage }).usage,
      localMira: contract.readLocalMiraBox({...localMira, updatedAt: Date.now()}) };
    async function render(target, id, desktop = true, note = { id: 'note-0', creation: false }) {
      await target.evaluate(({ id, sample, desktop }) => {
        if (desktop) {
          const query = new URLSearchParams(location.search);
          document.documentElement.dataset.desktopWidget = id === 'pc-board' ? query.get('panel') ?? query.get('public') : id;
        }
        window.__geuttunWidgetGlass = desktop;
        window.showWidget(id, sample, desktop);
      }, { id, sample: { ...sample, note }, desktop });
    }
    const usagePage = await open();
    try {
      await usagePage.clock.setFixedTime(new Date(sourceTime));
      await render(usagePage, 'usage');
      const claude = usagePage.locator('[data-provider=claude]');
      const tokens = usagePage.getByRole('list', { name: '날짜별 Claude 토큰 사용량' });
      for (const width of [250, 380, 850]) {
        await usagePage.setViewportSize({ width, height: 460 });
        await claude.getByRole('progressbar', { name: '7일 잔여' }).waitFor();
        assert.equal(await claude.getByRole('progressbar', { name: '5시간 잔여' }).getAttribute('value'), '0');
        assert.equal(await claude.getByRole('progressbar', { name: '7일 잔여' }).getAttribute('value'), '48');
        assert.equal(await tokens.getByRole('listitem').count(), 7);
        assert(await usagePage.evaluate(() => document.documentElement.scrollWidth <= innerWidth + 1), 'Claude usage should fit the window width');
      }
      await usagePage.evaluate(() => {
        const custom = document.head.appendChild(document.createElement('style'));
        custom.textContent = '[data-widget-part="history"] { display: none !important; }';
      });
      assert(!await tokens.isVisible() && !await usagePage.getByRole('list', { name: '날짜별 Codex 토큰 사용량' }).isVisible());
      assert.equal(await usagePage.getByText('Flow 크레딧').count(), 0);
    } finally {
      await usagePage.close();
    }
    console.log('PASS Chromium Claude usage at three widths and history presentation settings.');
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
    async function checkSizes(id, selector, narrowColumns, wideColumns) {
      const shapes = new Map();
      const instance = await page.locator('#root > :first-child').elementHandle();
      // At 125% WebView zoom a 220 DIP client area has 176 CSS px for its content.
      // The 224px step also exercises the larger browser default font size.
      for (const [width, height] of [[176, 170], [224, 200], [420, 360], [900, 650], [420, 360], [224, 200], [176, 170]]) {
        await page.setViewportSize({ width, height });
        await page.evaluate(enlarge => { document.documentElement.style.fontSize = enlarge ? '125%' : ''; }, width === 224);
        const overflow = await page.evaluate(() => {
          const limit = document.documentElement.clientWidth;
          const nodes = [...document.querySelectorAll('main,section,form,button,input,textarea,select,progress,table,th,td,ul,ol,li,label,h1,h2')];
          const outside = nodes.filter(node => {
            if (node.closest('details:not([open])') && !node.checkVisibility()) return false;
            const box = node.getBoundingClientRect();
            return box.width > 1 && (box.x < -1 || box.right > limit + 1);
          }).map(node => node.getAttribute('aria-label') || node.tagName);
          if (document.documentElement.scrollWidth > limit + 1) outside.push('document');
          if (document.documentElement.dataset.desktopWidget === 'calendar') {
            for (const cell of document.querySelectorAll('table th')) {
              const edges = cell.getBoundingClientRect();
              const label = document.createRange();
              label.selectNodeContents(cell);
              if ([...label.getClientRects()].some(box => box.left < edges.left - 1 || box.right > edges.right + 1)) {
                outside.push(cell.textContent);
              }
            }
          }
          const title = document.querySelector('input[aria-label="할 일 제목"]');
          if (title) {
            const style = getComputedStyle(title), canvas = document.createElement('canvas').getContext('2d');
            canvas.font = style.font;
            const available = title.clientWidth - parseFloat(style.paddingInlineStart) - parseFloat(style.paddingInlineEnd);
            if (canvas.measureText(title.placeholder).width > available + 1) outside.push('할 일 입력 안내');
          }
          return outside;
        });
        if (overflow.length) layoutErrors.add(`${id} at ${width}×${height}: ${[...new Set(overflow)].join(', ')}`);
        const columns = await page.locator(selector).evaluateAll(nodes => {
          const boxes = nodes.map(node => node.getBoundingClientRect()).filter(box => box.width && box.height);
          return boxes.filter(box => Math.abs(box.y - boxes[0].y) <= 1).length;
        });
        if (shapes.has(width)) assert.equal(columns, shapes.get(width), `${id} restores its layout at ${width}px`);
        shapes.set(width, columns);
      }
      const counts = [...shapes.values()];
      assert.equal(counts[0], narrowColumns, `${id} at 176px`);
      assert.equal(counts.at(-1), wideColumns, `${id} at 900px`);
      assert.deepEqual(counts, [...counts].sort((a, b) => a - b), `${id} layout fits the available width`);
      assert(await instance.evaluate(node => node.isConnected), `${id} keeps the same mounted surface`);
      await instance.dispose();
    }

    await render(page, 'system');
    await render(web, 'system', false);
    const storage = page.getByRole('region', { name: '저장 공간' });
    const summary = part => page.locator(`details[data-widget-part="${part}"] > summary`);
    await summary('cpu').waitFor();
    assert.equal(await page.locator('html').getAttribute('data-widget-chrome'), 'glass');
    assert.equal(await page.locator('main[data-compact]').evaluate(element => getComputedStyle(element).backgroundColor), 'rgba(0, 0, 0, 0)');
    assert(await page.locator('main[data-compact]').evaluate(element => parseFloat(getComputedStyle(element).paddingInlineStart) <= 10));
    assert.equal(await page.getByRole('heading', { name: '시스템 정보', exact: true }).isVisible(), false);
    assert(await web.getByRole('heading', { name: '시스템 정보', exact: true }).isVisible());
    assert.equal(await web.locator('html').getAttribute('data-widget-chrome'), null);
    await page.setViewportSize({ width: 270, height: 274 });
    for (const [part, value] of [['cpu', /0%.*0 °C/], ['gpu', /39.5%/], ['memory', /25%/], ['network', /수신 10 Mbps.*송신 0 Mbps/]]) {
      assert.match(await summary(part).textContent(), value);
      const box = await summary(part).boundingBox();
      assert(box && box.y + box.height < 274, part + ' appears in the first compact screen');
    }
    assert.equal(await page.locator('details[open]').count(), 0, 'hardware details start folded');
    await checkSizes('system summaries', 'details[data-widget-part="cpu"],details[data-widget-part="gpu"]', 1, 1);
    await summary('cpu').focus();
    await page.keyboard.press('Enter');
    assert(await page.getByRole('progressbar', { name: 'CPU 사용률' }).isVisible());
    await page.keyboard.press('Space');
    assert.equal(await page.getByRole('progressbar', { name: 'CPU 사용률' }).isVisible(), false);
    await hide('disks', 'gpu');
    assert.equal(await summary('disks').isVisible(), false);
    assert.equal(await summary('gpu').isVisible(), false);
    await summary('speed-test').click();
    assert(await page.getByRole('button', { name: '속도 측정' }).isEnabled());
    await page.getByRole('button', { name: '속도 측정' }).click({ trial: true });
    assert(await web.getByRole('region', { name: '저장 공간' }).isVisible());
    await hide();
    await summary('disks').click();
    assert(await storage.isVisible());

    async function nativePc(panel, now) {
      const target = await open();
      if (now) await target.clock.setFixedTime(now);
      await target.setViewportSize({ width: panel === 'system' ? 288 : 650, height: 480 });
      const deck = panel === 'mirabox-n4' ? localN4 : { ...syncingMira, profiles: [...localMira.profiles, ...manyMiraProfiles],
        slots: [...localMira.slots, ...animations.map((animation, i) => ({
          index: i, kind: '웹', title: animation, mode: 'local', animation, art: fixtureArt,
        }))],
        settings: { ...syncingMira.settings, monitors: [primaryDisplay, executionDisplay, ...extraMonitors] } };
      await target.evaluate(({ panel, fixture, deck }) => {
        history.replaceState(null, '', '/propig/desktop/pc-widgets?panel=' + panel);
        window.__geuttunCaptionSettings = true;
        window.__geuttunMiraSkinFrame = panel === 'mirabox' || panel === 'mirabox-n4';
        window.__geuttunPcWidgetVisibility = true;
        window.__geuttunPcWidgetActionIds = true;
        window.sessionUid = 'widget-fixture';
        window.nativeActions = [];
        window.fixturePcSample = fixture;
        const bridge = Object.assign(new EventTarget(), { postMessage(message) {
          if (message.type === 'workspace-ready') {
            window.pcReady = message;
            queueMicrotask(() => bridge.dispatchEvent(new MessageEvent('message', {data: {
              type: 'workspace-session', version: 1, requestId: message.requestId, uid: window.sessionUid, customToken: 'fixture.header.signature',
            }})));
          }
          if (message.type === 'pc-widget-action') {
            window.nativeActions.push(message.target);
            queueMicrotask(() => bridge.dispatchEvent(new MessageEvent('message', {data: {
              version: 1, requestId: message.requestId, type: 'pc-widget-action-result', actionId: message.actionId, result: '',
            }})));
          }
          if (message.type === 'pc-widget-visibility-ready') queueMicrotask(() => bridge.dispatchEvent(new MessageEvent('message', {data: {
            version: 1, requestId: message.requestId, type: 'pc-widget-visibility', expanded: true,
          }})));
          if (message.type === 'pc-widget-read') queueMicrotask(() => bridge.dispatchEvent(new MessageEvent('message', { data: {
            type: 'pc-widget-state', version: 1, requestId: message.requestId, data: { sample: window.fixturePcSample, sharing: false },
            localMiraBox: { ...deck, ...window.fixtureMiraState, updatedAt: Date.now() },
          } })));
        } });
        window.chrome = { webview: bridge };
      }, { panel, fixture, deck });
      await render(target, 'pc-board');
      const ready = await target.waitForFunction(() => window.pcReady);
      const capabilities = await ready.jsonValue();
      const isMiraBox = panel === 'mirabox' || panel === 'mirabox-n4';
      for (const key of ['miraPresentation', 'miraSkinSurface', 'miraFluidLayout']) {
        assert.equal(capabilities[key], isMiraBox ? true : undefined, `${panel} workspace-ready ${key}`);
      }
      assert.equal(capabilities.miraN4Layout, panel === 'mirabox-n4' ? true : undefined, `${panel} workspace-ready miraN4Layout`);
      await ready.dispose();
      return target;
    }
    const nextTime = sourceTime + 16 * 60_000;
    const usageCaption = await nativePc('usage', new Date(nextTime));
    try {
      await usageCaption.setViewportSize({ width: 250, height: 430 });
      const card = usageCaption.locator('[data-provider="claude"]');
      const observed = claudeUsage.providers[1];
      async function report(row) {
        await usageCaption.evaluate(usage => { window.fixturePcSample.usage = usage; }, {
          ...claudeUsage, providers: [claudeUsage.providers[0], row, claudeUsage.providers[2]],
        });
      }
      await report({ ...observed, status: 'STALE' });
      await card.getByText('갱신 대기', { exact: true }).waitFor();
      assert.equal(await card.getByRole('progressbar', { name: '5시간 잔여' }).getAttribute('value'), '0');
      assert.equal(await card.getByRole('progressbar', { name: '7일 잔여' }).getAttribute('value'), '48');
      assert.equal(await card.locator('time').getAttribute('datetime'), new Date(sourceTime).toISOString());
      const staleResets = await card.locator('small').filter({ hasText: '리셋' }).allTextContents();
      assert.equal(staleResets.length, 2);
      assert(await usageCaption.evaluate(() => document.documentElement.scrollWidth <= innerWidth + 1));
      const mounted = await card.elementHandle();
      await report({ ...observed, status: 'OK', measuredAt: nextTime, short: 82, weekly: 0,
        shortReset: nextTime + 3_600_000, weeklyReset: nextTime + 4 * 86_400_000 });
      await card.getByText('조회 완료', { exact: true }).waitFor();
      assert(await mounted.evaluate(node => node.isConnected), 'normal bridge polling updates the existing Claude card');
      assert.equal(await card.getByRole('progressbar', { name: '5시간 잔여' }).getAttribute('value'), '82');
      assert.equal(await card.getByRole('progressbar', { name: '7일 잔여' }).getAttribute('value'), '0');
      assert.equal(await card.locator('time').getAttribute('datetime'), new Date(nextTime).toISOString());
      const freshResets = await card.locator('small').filter({ hasText: '리셋' }).allTextContents();
      assert.equal(freshResets.length, 2);
      assert(freshResets.every((text, i) => text !== staleResets[i]));
      await mounted.dispose();
    } finally {
      await usageCaption.close();
    }
    console.log('PASS Chromium stale Claude quota and automatic replacement through the desktop polling bridge.');
    const systemCaption = await nativePc('system'), miraCaption = await nativePc('mirabox');
    await systemCaption.getByRole('region', { name: '시스템 정보', exact: true }).first().waitFor();
    await systemCaption.evaluate(() => window.dispatchEvent(new Event('geuttun-pc-connection-settings')));
    const connection = systemCaption.getByRole('region', { name: 'PC 연결 설정' });
    await connection.waitFor();
    assert(await connection.getByRole('heading', { name: '이 PC 연결' }).evaluate(el => el === document.activeElement));
    await connection.getByRole('button', { name: '연결 설정 닫기' }).press('Enter');
    assert.equal(await connection.count(), 0);
    await miraCaption.getByRole('region', { name: 'MiraBox', exact: true }).first().waitFor();
    const deckCells = miraCaption.getByRole('list', {name: '선택한 페이지 키 배치'}).getByRole('listitem');
    const tabs = miraCaption.getByRole('tablist', {name: 'MiraBox 프로필'});
    const monitors = miraCaption.getByRole('group', {name: '실행 모니터', exact: true});
    await deckCells.nth(31).waitFor();
    const n4Caption = await nativePc('mirabox-n4');
    const n4Keys = n4Caption.getByRole('list', {name: '선택한 페이지 키 배치'}).getByRole('listitem');
    const n4Knobs = n4Caption.getByRole('list', {name: '터치바·노브'}).getByRole('listitem');
    await n4Caption.getByRole('tab', {name: 'N4 작업'}).waitFor();
    assert.equal(await n4Keys.count(), 10);
    assert.equal(await n4Knobs.count(), 4);
    assert.match(await n4Knobs.last().textContent(), /노브 음량/);
    assert.equal(await n4Knobs.getByRole('button').count(), 0);
    for (const [width, height] of [[288, 275], [650, 480]]) {
      await n4Caption.setViewportSize({width, height});
      const boxes = cells => cells.evaluateAll(items => items.map(item => item.getBoundingClientRect().toJSON()));
      const keys = await boxes(n4Keys), knobs = await boxes(n4Knobs);
      for (const rect of [...keys, ...knobs]) {
        assert(rect.width > 0 && rect.height > 0 && rect.left >= -1 && rect.right <= width + 1
          && rect.top >= -1 && rect.bottom <= height + 1, `N4 cell fits its ${width}×${height} window`);
      }
      for (let i = 0; i < keys.length; i++) {
        assert(Math.abs(keys[i].x - keys[i % 5].x) < 1 && Math.abs(keys[i].y - keys[i - i % 5].y) < 1);
        if (i % 5) assert(keys[i].left >= keys[i - 1].right - 1);
        if (i >= 5) assert(keys[i].top >= keys[i - 5].bottom - 1);
      }
      assert(knobs[0].top >= keys[9].bottom - 1, 'the N4 knob strip sits below the second LCD row');
      assert(knobs.every((knob, i) => Math.abs(knob.y - knobs[0].y) < 1 && (i === 0 || knob.left >= knobs[i - 1].right - 1)));
    }
    await n4Keys.last().getByRole('button').press('Enter');
    await n4Caption.getByRole('button', {name: executionDisplay.label, exact: true}).click();
    await n4Caption.getByRole('button', {name: '다음 페이지', exact: true}).click();
    assert.deepEqual(await n4Caption.evaluate(() => window.nativeActions), [
      `mira-key/${localN4.layoutId}/9`, 'mira-monitor/' + monitorId, `mira-sync/${syncRevision}/${firstProfile}/${secondPage}`,
    ]);
    assert.deepEqual(await miraCaption.evaluate(() => window.nativeActions), [], 'N4 interactions stay in its own window');
    await n4Caption.close();
    await deckCells.nth(7).locator('picture img').evaluate(image => image.decode());
    // Include independent width/height changes and the compact viewport at 125% zoom.
    for (const [width, height] of [[802, 514], [802, 320], [1150, 320], [420, 180], [360, 720], [288, 275], [176, 170], [900, 680]]) {
      await miraCaption.setViewportSize({width, height});
      const label = `MiraBox at ${width}×${height}`;
      const layout = await deckCells.evaluateAll(cells => {
        const skin = cells[0].closest('section'), board = skin.closest('main');
        const grid = cells[0].parentElement;
        const box = element => element.getBoundingClientRect().toJSON();
        const tablist = skin.querySelector('[role="tablist"]'), pager = skin.querySelector('[aria-label="MiraBox 페이지"]');
        const monitors = skin.querySelector('[aria-label="실행 모니터"]'), footer = skin.querySelector('footer');
        const extraEdges = [];
        for (let element = skin; element; element = element.parentElement) {
          const style = getComputedStyle(element);
          if (['Top', 'Right', 'Bottom', 'Left'].some(side => parseFloat(style['border' + side + 'Width']) > 0)
            || parseFloat(style.borderRadius) > 0 || style.boxShadow !== 'none') extraEdges.push(element.tagName);
        }
        const scrollers = [document.scrollingElement, board, skin].filter(element =>
          element.scrollWidth > element.clientWidth + 1 || element.scrollHeight > element.clientHeight + 1);
        // Inspect the current view before any Playwright action can scroll an occluded control into view.
        const targets = [...skin.querySelectorAll('header button, [role="tab"], [aria-label="MiraBox 페이지"] button, [aria-label="실행 모니터"] button, footer summary, footer [role="status"]'),
          cells.at(-1).querySelector('button')];
        const unreachable = targets.filter(element => {
          const rect = box(element);
          if (!rect.width || !rect.height || rect.left < -1 || rect.right > innerWidth + 1 || rect.top < -1 || rect.bottom > innerHeight + 1) return true;
          return !element.matches(':disabled, [aria-disabled="true"]') &&
            !element.contains(document.elementFromPoint(rect.x + rect.width / 2, rect.y + rect.height / 2));
        }).map(element => element.getAttribute('aria-label') || element.textContent.trim());
        const badArt = [...grid.querySelectorAll('picture img, svg, [data-animation]')].filter(art => {
          const tile = art.closest('li'), rect = box(art), cell = box(tile);
          const minIcon = parseFloat(getComputedStyle(tile.querySelector('strong')).fontSize) / 2;
          if (rect.width < minIcon || rect.height < minIcon || rect.left < cell.left - 1 || rect.right > cell.right + 1 ||
              rect.top < cell.top - 1 || rect.bottom > cell.bottom + 1) return true;
          if (art.hasAttribute('data-animation')) return Math.abs(rect.width - rect.height) > 1;
          if (art instanceof HTMLImageElement) return !['contain', 'scale-down'].includes(getComputedStyle(art).objectFit) &&
            Math.abs(rect.width - rect.height * art.naturalWidth / art.naturalHeight) > 1;
          const matrix = art.getScreenCTM();
          return Math.abs(Math.hypot(matrix.a, matrix.b) - Math.hypot(matrix.c, matrix.d)) > .01;
        }).map(art => art.closest('li').title);
        return { rects: cells.map(box), skin: box(skin), tabs: box(tablist), pager: box(pager), monitors: box(monitors),
          footer: box(footer), extraEdges, scrollers: scrollers.map(element => element.tagName), unreachable, badArt };
      });
      const {rects, skin, tabs: tabBounds, pager, monitors: monitorBounds, footer} = layout;
      assert([skin.left, skin.top, width - skin.right, height - skin.bottom].every(inset => Math.abs(inset) <= 1),
        `${label} skin fills its client area: ${JSON.stringify(skin)}`);
      assert.deepEqual(layout.extraEdges, [], `${label} leaves the outer edge to the native window`);
      assert.deepEqual(layout.scrollers, [], `${label} needs no scrolling`);
      assert.deepEqual(layout.unreachable, [], `${label} controls and footer accept pointer hits inside the window`);
      assert.deepEqual(layout.badArt, [], `${label} key art stays inside its cell with its original proportions`);
      assert.equal(rects.length, 32);
      for (const [i, cell] of rects.entries()) {
        assert(cell.width > 0 && cell.height > 0);
        assert(Math.abs(cell.x - rects[i % 8].x) < 1 && Math.abs(cell.y - rects[i - i % 8].y) < 1,
          `XL slot ${i} keeps physical row ${Math.floor(i / 8)} and column ${i % 8} at ${width}px`);
        if (i % 8) assert(cell.left > rects[i - 1].right - .5);
        if (i >= 8) assert(cell.top > rects[i - 8].bottom - .5);
      }
      const first = rects[0], last = rects[31];
      assert(first.left >= -1 && last.right <= width + 1 && first.left + (width - last.right) <= first.width,
        `${label} uses the available width for all eight columns`);
      assert(tabBounds.y < pager.bottom && pager.y < tabBounds.bottom && first.top >= Math.max(tabBounds.bottom, pager.bottom) - 1,
        `${label} keeps the profile and page controls together above the first row`);
      assert(last.bottom <= monitorBounds.top + 1 && monitorBounds.bottom <= footer.top + 1 && footer.bottom <= height + 1 &&
        height - footer.bottom < footer.height, `${label} keeps the monitor strip and footer below all four rows at the bottom`);
      assert(monitorBounds.top - last.bottom <= monitorBounds.height && first.top - tabBounds.bottom <= tabBounds.height,
        `${label} allocates the space between navigation and monitors to the keys`);
    }
    // Exercise the real desktop board while device sync is on. Strip navigation must stay local.
    await tabs.getByRole('tab').first().hover();
    await miraCaption.mouse.wheel(0, 100);
    await tabs.getByRole('tab', {name: '장면 04'}).waitFor();
    assert.equal(await tabs.getByRole('tab').first().textContent(), '두 번째 프로필');
    assert.equal(await tabs.getByRole('tab').count(), 5);
    await miraCaption.mouse.wheel(0, -100);
    await tabs.getByRole('tab', {name: '테스트 프로필 · 기기 활성', selected: true}).waitFor();
    await monitors.getByRole('button', {name: executionDisplay.label}).hover();
    await miraCaption.mouse.wheel(0, 100);
    await monitors.getByRole('button', {name: '6 · 아래'}).waitFor();
    assert.equal(await monitors.getByRole('button', {name: /^\d+ · /}).first().textContent(), executionDisplay.label);
    assert.equal(await monitors.getByRole('button', {name: /^\d+ · /}).count(), 5);
    assert.deepEqual(await miraCaption.evaluate(() => window.nativeActions), [],
      'Browsing either strip sends no key, page switch, sync, or monitor selection to Windows');
    await miraCaption.emulateMedia({reducedMotion: 'no-preference'});
    const art = miraCaption.locator('[data-animation]');
    for (const name of animations) {
      const frames = await art.locator(`img[src$="/${name}-frames.png"]`).evaluate(async image => {
        await image.decode();
        const icon = image.closest('[data-animation]');
        const animations = icon.getAnimations({subtree: true});
        animations.forEach(animation => animation.pause());
        const samples = [0, 59, 60, 420, 480, 2820, 2880].map(time => {
          animations.forEach(animation => { animation.currentTime = time; });
          const viewport = icon.getBoundingClientRect(), sheet = image.getBoundingClientRect();
          const column = Math.round((viewport.left - sheet.left) / (sheet.width / 8));
          const row = Math.round((viewport.top - sheet.top) / (sheet.height / 6));
          return row * 8 + column;
        });
        return {width: image.naturalWidth, height: image.naturalHeight, samples};
      });
      assert.equal(frames.width, name === 'propig' ? 1024 : 2048);
      assert.equal(frames.height, name === 'propig' ? 768 : 1536);
      assert.deepEqual(frames.samples, [0, 0, 1, 7, 8, 47, 0], `${name} paints each XL frame for 60 ms and wraps after frame 48`);
    }
    await miraCaption.emulateMedia({reducedMotion: 'reduce'});
    assert(await art.evaluateAll(icons => icons.length === 3 && icons.every(icon => !icon.getAnimations({subtree: true}).length)),
      'All three web keys respect reduced motion');
    await miraCaption.emulateMedia({reducedMotion: 'no-preference'});
    const setExpanded = expanded => miraCaption.evaluate(expanded => {
      window.chrome.webview.dispatchEvent(new MessageEvent('message', {data: {
        version: 1, requestId: window.pcReady.requestId, type: 'pc-widget-visibility', expanded,
      }}));
    }, expanded);
    await setExpanded(false);
    assert(await art.evaluateAll(icons => icons.length === 3 && icons.every(icon => !icon.getAnimations({subtree: true}).length)),
      'The native collapse event stops the three animations');
    await setExpanded(true);
    assert(await art.evaluateAll(icons => icons.length === 3 && icons.every(icon => icon.getAnimations({subtree: true}).length > 0)),
      'Opening the widget resumes motion');
    await miraCaption.evaluate(() => window.dispatchEvent(new CustomEvent('geuttun-pc-connection-settings', { detail: 'mirabox-local' })));
    const miraSettings = miraCaption.locator('summary').filter({ hasText: 'MiraBox 로컬 설정' });
    await miraSettings.waitFor();
    assert(await miraSettings.evaluate(el => el.parentElement.open && el === document.activeElement));
    for (const [width, height] of [[176, 170], [288, 275]]) {
      await miraCaption.setViewportSize({width, height});
      const controls = await miraSettings.evaluate(summary => [...summary.parentElement.querySelectorAll('label, button')]
        .map(control => control.getBoundingClientRect().toJSON()));
      assert(controls.length >= 2 && controls.every(box => box.width > 0 && box.left >= -1 && box.right <= width + 1 &&
        box.top >= -1 && box.bottom <= height + 1), `Opened local settings remain usable at ${width}×${height}`);
    }
    await miraSettings.press('Space');
    assert.equal(await miraSettings.evaluate(el => el.parentElement.open), false);
    assert.equal(await miraCaption.getByRole('region', { name: 'PC 연결 설정' }).count(), 0);
    await miraCaption.setViewportSize({ width: 288, height: 275 });
    await miraCaption.evaluate(() => { window.fixtureMiraState = { online: false, settings: null }; });
    await miraCaption.getByRole('button', { name: '새로고침', exact: true }).click();
    const directControls = miraCaption.getByRole('button', { name: 'Stream Dock 제어판 열기', exact: true });
    await directControls.waitFor();
    assert(await miraCaption.getByText('기기 연결 끊김', { exact: true }).isVisible());
    assert(await directControls.evaluate(button => {
      const rect = button.getBoundingClientRect();
      return !button.closest('details') && rect.bottom <= innerHeight && rect.top >= 0;
    }), 'The disconnected XL exposes the control panel without opening local settings or scrolling');
    await directControls.press('Enter');
    await miraCaption.waitForFunction(() => window.nativeActions.includes('mira-controls'));
    await miraCaption.getByRole('button', {name: '위젯 설정', exact: true}).click();
    await miraCaption.getByRole('button', {name: '미라박스 닫기'}).click();
    assert.deepEqual(await miraCaption.evaluate(() => window.nativeActions), ['mira-controls', 'mira-window-settings', 'mira-window-close'],
      'The dedicated title bar controls the native widget window');
    await Promise.all([systemCaption.close(), miraCaption.close()]);

    const publicMira = await open();
    await publicMira.setViewportSize({width: 1100, height: 275});
    await publicMira.evaluate(() => {
      window.memoAuth.currentUser = null;
      history.replaceState(null, '', '/propig/pc-widgets?panel=mirabox');
    });
    await render(publicMira, 'pc-board', false);
    const publicKeys = publicMira.getByRole('list', {name: '현재 페이지 키 배치'}).getByRole('listitem');
    await publicKeys.last().waitFor();
    const navigation = publicMira.getByRole('navigation', {name: 'PC 위젯 선택'});
    assert.equal(await navigation.getByRole('button', {name: 'MiraBox XL', exact: true}).getAttribute('aria-current'), 'page');
    assert.equal(await publicKeys.getByRole('button').count(), 0, 'anonymous visitors cannot press device keys');
    assert(await publicMira.getByRole('button', { name: 'PC에서 MiraBox 컨트롤 열기' }).isDisabled());
    assert(await publicMira.getByRole('main').evaluate(board => board.getBoundingClientRect().width < innerWidth &&
      parseFloat(getComputedStyle(board).paddingLeft) > 0 && !board.hasAttribute('data-local-mira')),
      'The ordinary MiraBox dashboard retains its inset web layout');
    await publicKeys.last().scrollIntoViewIfNeeded();
    assert(await publicMira.evaluate(() => document.scrollingElement.scrollTop > 0), 'The public page scrolls down to the shared keys');
    await publicMira.setViewportSize({width: 390, height: 640});
    await navigation.getByRole('button', {name: 'MiraBox N4', exact: true}).click();
    assert.equal(await publicKeys.count(), 10);
    assert.equal(await publicMira.getByRole('list', {name: '터치바·노브'}).getByRole('listitem').count(), 4);
    assert.equal(await publicKeys.getByRole('button').count(), 0, 'guest N4 has no actionable readings');
    assert(await publicMira.evaluate(() => document.scrollingElement.scrollWidth <= innerWidth + 1));
    await publicMira.close();
    console.log('PASS Chromium MiraBox XL and N4 windows, N4 LCD and knob geometry, model-scoped controls and public dashboards.');

    // Forced colours (Windows high contrast): the connection status icon must follow the system text colour. Its own
    // orange (#FFAD6B) is 1.84:1 on a white Canvas, so no orange pixel may remain in the status at 390 or 1440.
    const forced = await open();
    // Ten minutes before the page's own clock, so the status is 확인 필요 (orange) in normal colours.
    await forced.evaluate(base => {
      const at = Date.now() - 10 * 60_000;
      const sample = JSON.stringify({ ...base, alias: '데모 PC', sampledAt: at, system: { ...base.system, updatedAt: at } });
      window.memoAuth.currentUser = { uid: 'widget-fixture' };
      window.pcDevices = { docs: [{ id: 'a'.repeat(32), get: key => key === 'sample' ? sample : undefined }], metadata: { fromCache: false } };
      history.replaceState(null, '', '/propig/pc-widgets?panel=system');
    }, fixture);
    await render(forced, 'pc-board', false);
    const status = forced.locator('[data-connection="stale"] p[role="status"]');
    await status.waitFor();
    const orangePixels = async () => forced.evaluate(async base64 => {
      const image = await createImageBitmap(await (await fetch('data:image/png;base64,' + base64)).blob());
      const context = new OffscreenCanvas(image.width, image.height).getContext('2d');
      context.drawImage(image, 0, 0);
      const data = context.getImageData(0, 0, image.width, image.height).data;
      let count = 0;
      for (let i = 0; i < data.length; i += 4) {
        const [r, g, b] = [data[i], data[i + 1], data[i + 2]];
        if (r > 200 && g > 120 && g < 200 && b < 150 && r - b > 90) count++;
      }
      return count;
    }, (await status.locator('svg').screenshot()).toString('base64')); // the icon's own box: text edges are excluded
    for (const width of [390, 1440]) {
      await forced.setViewportSize({ width, height: 900 });
      await forced.emulateMedia({ forcedColors: 'none', colorScheme: 'dark' });
      assert(await orangePixels() > 0, `the attention icon is orange in normal colours at ${width}px`);
      for (const colorScheme of ['light', 'dark']) {
        await forced.emulateMedia({ forcedColors: 'active', colorScheme });
        assert.equal(await orangePixels(), 0, `no orange pixel remains in the forced-colour status (${colorScheme}, ${width}px)`);
        assert.equal(await status.locator('svg').evaluate(icon => getComputedStyle(icon).color),
          await status.evaluate(node => getComputedStyle(node).color), 'the icon uses the forced text colour');
      }
    }
    await forced.close();
    console.log('PASS Chromium PC connection status icon follows the system text colour in forced colours at 390 and 1440.');

    const weather = await open();
    await weather.clock.setFixedTime(forecastDate);
    let serveForecast = false;
    await weather.route('https://api.brightsky.dev/weather?*', route => serveForecast ? route.fallback()
      : route.fulfill({ status: 503, body: '', headers: { 'Access-Control-Allow-Origin': '*' } }));
    await weather.evaluate(() => {
      window.memoAuth.currentUser = null;
      history.replaceState(null, '', '/propig/desktop/pc-widgets?public=clock');
    });
    await render(weather, 'pc-board');
    const update = weather.getByRole('status').filter({ hasText: /예보|마지막 갱신/ });
    const stamp = update.locator('time');
    const retryWeather = weather.getByRole('button', { name: '예보 다시 시도' });
    const refreshSavedForecast = weather.getByRole('button', { name: '날씨 새로고침' });
    await update.getByText(/저장된 예보가 없습니다/).waitFor();
    assert.equal(await stamp.count(), 0, 'an unsuccessful first request has no last-success time');
    serveForecast = true;
    await retryWeather.press('Enter');
    await stamp.waitFor();
    assert.equal(await stamp.getAttribute('datetime'), forecastDate.toISOString());
    const lastSuccess = new Date(+forecastDate + 120_000);
    await weather.clock.setFixedTime(lastSuccess);
    serveForecast = false;
    await refreshSavedForecast.click();
    await update.getByText('갱신 실패 · 저장된 예보').waitFor();
    assert.equal(await stamp.getAttribute('datetime'), forecastDate.toISOString(), 'a failed refresh keeps the previous update time');
    assert(await weather.locator('[data-widget-part="forecast"]').first().isVisible());
    serveForecast = true;
    await retryWeather.press('Enter');
    await update.locator(`time[datetime="${lastSuccess.toISOString()}"]`).waitFor();
    await context.setOffline(true);
    await update.getByText('오프라인 · 저장된 예보').waitFor();
    assert.equal(await stamp.getAttribute('datetime'), lastSuccess.toISOString());
    await retryWeather.press('Enter');
    assert(await weather.locator('[data-widget-part="forecast"]').first().isVisible());
    await context.setOffline(false);
    await refreshSavedForecast.waitFor();
    await weather.close();
    console.log('PASS forecast recovery from initial request failure, saved forecast on refresh failure, keyboard retry and last successful update.');

    await render(page, 'calendar');
    await page.getByRole('cell').first().waitFor();
    const previousMonth = await page.getByRole('heading', { level: 2 }).textContent();
    await page.getByRole('button', { name: '다음 달' }).click();
    const selectedMonth = await page.getByRole('heading', { level: 2 }).textContent();
    assert.notEqual(selectedMonth, previousMonth);
    await checkSizes('calendar', 'thead th', 7, 7);
    assert.equal(await page.getByRole('heading', { level: 2 }).textContent(), selectedMonth);
    await hide('weekends', 'adjacent-dates');
    assert.equal(await page.getByRole('columnheader').count(), 5);
    await page.getByRole('button', { name: '다음 달' }).click();
    await page.getByRole('button', { name: '오늘' }).click();
    await hide();
    assert.equal(await page.getByRole('columnheader').count(), 7);

    async function checkWeatherImage(container, condition) {
      const [file, label] = weatherArt.get(condition);
      const image = container.getByRole('img', { name: label, exact: true });
      assert(await image.isVisible(), label + ' is visible');
      const actual = await image.evaluate(async element => {
        if (!(element instanceof HTMLImageElement)) return null;
        await element.decode();
        return [element.currentSrc, element.alt, element.naturalWidth, element.naturalHeight];
      });
      const size = file === 'wind' ? 256 : 192;
      assert.deepEqual(actual, [fixtureOrigin + 'widgets/weather/' + file + '.png', label, size, size], label + ' local artwork');
    }

    async function checkWeek(target, days, { archived = false, currentIcon = archived ? days.at(-1).icon : days[0].icon } = {}) {
      const list = target.getByRole('list', { name: archived ? '저장된 7일 예보' : '7일 예보', exact: true });
      const items = list.getByRole('listitem');
      const high = days[0].high === null ? '—' : days[0].high + '°';
      await items.first().locator('[data-reading="high"]').filter({ hasText: new RegExp('^' + high + '$') }).waitFor();
      assert.equal(await items.count(), 7);
      await checkWeatherImage(target.locator('[data-widget-part="weather"]'), currentIcon);
      const readings = [['high', '최고 기온', '°'], ['low', '최저 기온', '°'], ['rain', '최대 강수확률', '%']];
      for (const [index, day] of days.entries()) {
        const item = items.nth(index), date = item.locator('time');
        const iso = '2026-11-' + (22 + index);
        assert.equal(await date.getAttribute('datetime'), iso);
        assert.equal(await date.getAttribute('aria-current'), !archived && !index ? 'date' : null);
        assert.match(await date.getAttribute('aria-label'), new RegExp('11월 ' + (22 + index) + '일'));
        const weekday = !archived && !index ? '오늘' : '일월화수목금토'[index];
        assert.equal(await date.locator('b').innerText(), weekday);
        assert((await date.innerText()).includes(String(22 + index)), iso + ' shows its day of month');
        await checkWeatherImage(item, day.icon);
        const snapshot = await item.ariaSnapshot();
        for (const [kind, label, unit] of readings) {
          const value = day[kind] === null ? '—' : day[kind] + unit;
          assert.equal(await item.locator(`[data-reading="${kind}"]`).innerText(), value, iso + ' ' + label);
          assert(snapshot.includes(label + ' ' + (day[kind] === null ? '자료 없음' : value)), iso + ' accessible ' + label);
        }
      }
      return list;
    }

    async function checkWeekViewport(list, inFirstScreen) {
      const issues = await list.evaluate(async (week, firstScreen) => {
        await document.fonts.ready;
        await new Promise(requestAnimationFrame);
        const issues = [], tiles = [...week.children], top = tiles[0].getBoundingClientRect().top;
        let right = 0;
        for (const tile of tiles) {
          const box = tile.getBoundingClientRect(), date = tile.querySelector('time').dateTime;
          if (box.width <= 0 || box.height <= 0 || Math.abs(box.top - top) > 1 || box.left < right - 1
            || box.right > innerWidth + 1 || (firstScreen && (top < -1 || box.bottom > innerHeight + 1)))
            issues.push(`${date} occupies (${Math.round(box.left)},${Math.round(box.top)})–(${Math.round(box.right)},${Math.round(box.bottom)})`);
          right = box.right;
          for (const content of tile.querySelectorAll('time b, time span, img, [data-reading]')) {
            if (!content.checkVisibility({ visibilityProperty: true })) {
              if (content instanceof HTMLImageElement) issues.push(date + ' hidden ' + content.alt);
              continue;
            }
            const edge = content.getBoundingClientRect();
            if (edge.width < 1 || edge.height < 1 || edge.left < box.left - 1 || edge.right > box.right + 1
              || edge.top < box.top - 1 || edge.bottom > box.bottom + 1) issues.push(date + ' ' + (content.alt || content.textContent));
          }
        }
        for (const element of [week, week.closest('main'), document.scrollingElement]) {
          if (element.scrollWidth > element.clientWidth + 1) issues.push(element.tagName + ' requires horizontal scrolling');
        }
        if (firstScreen) {
          const panel = week.closest('[aria-label="시계와 날씨"]');
          const artwork = panel.querySelector('[data-widget-part="weather"] img');
          const current = artwork.getBoundingClientRect();
          if (!artwork.checkVisibility({ visibilityProperty: true }) || !current.width || !current.height || current.top < -1 || current.left < -1
            || current.right > innerWidth + 1 || current.bottom > innerHeight + 1) issues.push('current weather image');
          for (const control of panel.querySelectorAll('select, button, summary')) {
            const rect = control.getBoundingClientRect();
            const hit = document.elementFromPoint(rect.left + rect.width / 2, rect.top + rect.height / 2);
            if (rect.bottom > innerHeight + 1 || !control.contains(hit)) issues.push(control.getAttribute('aria-label') || control.textContent);
          }
        }
        return issues;
      }, inFirstScreen);
      assert.deepEqual(issues, [], 'Seven distinct forecast columns and their readings fit at ' + list.page().viewportSize().width + 'px');
    }

    await page.clock.setFixedTime(forecastDate);
    await page.evaluate(() => {
      window.memoAuth.currentUser = null;
      history.replaceState(null, '', '/propig/desktop/pc-widgets?public=clock');
    });
    await render(page, 'pc-board');
    const week = await checkWeek(page, seoulWeek);
    await checkSizes('clock forecast', '[data-widget-part="forecast"] ol > li', 7, 7);
    // The WPF small, default and wide presets leave these inner WebView areas after the frame.
    const presetClients = [[378, 234], [540, 244], [690, 256]];
    // Also cover saved widths and their 125% WebView zoom equivalents.
    for (const [width, height] of [...presetClients, [560, 244], [306, 341], [240, 300], [245, 273], [192, 240]]) {
      await page.setViewportSize({ width, height });
      await checkWeekViewport(week, true);
      if (presetClients.some(([presetWidth]) => width === presetWidth)) {
        const overflow = await week.evaluate(list => {
          const board = list.closest('main[data-compact]');
          return board.scrollHeight - board.clientHeight;
        });
        assert(overflow <= 1, 'The collapsed forecast details must fit without a vertical scrollbar in the ' + width + 'px preset');
      }
    }
    await page.setViewportSize({ width: 560, height: 244 });
    const clockDate = page.locator('[data-widget-part="date"]');
    await hide('date');
    assert(!await clockDate.isVisible() && await week.isVisible());
    await hide('forecast');
    assert(await clockDate.isVisible() && !await week.isVisible());
    await hide('weather');
    assert(!await page.locator('[data-widget-part="weather"]').first().isVisible() && await week.isVisible());
    await hide();
    assert(await clockDate.isVisible() && await week.isVisible());

    const refreshWeather = page.getByRole('button', { name: '날씨 새로고침' });
    const weatherRequest = target => target.waitForRequest(request => new URL(request.url()).origin === 'https://api.brightsky.dev');
    const [manual] = await Promise.all([weatherRequest(page), refreshWeather.press('Enter')]);
    assert.equal(new URL(manual.url()).searchParams.get('wmo_station_id'), '47108');
    await page.waitForFunction(() => document.querySelector('button[aria-label="날씨 새로고침"]')?.getAttribute('aria-disabled') === 'false');
    const publicClock = await open();
    await publicClock.setViewportSize({ width: 1000, height: 650 });
    await publicClock.evaluate(() => {
      window.memoAuth.currentUser = null;
      history.replaceState(null, '', '/propig/pc-widgets?panel=clock');
    });
    await context.setOffline(true);
    await page.getByRole('status').filter({ hasText: '오프라인 · 저장된 예보' }).waitFor();
    await checkWeek(page, seoulWeek);
    const guestCity = page.getByRole('combobox', { name: '예보 지역' });
    await guestCity.selectOption({ label: '대구' });
    await page.getByRole('status').filter({ hasText: '오프라인입니다. 저장된 예보가 없습니다.' }).waitFor();
    await checkWeek(page, Array(7).fill(missingDay));
    await guestCity.selectOption({ label: '서울' });
    await page.getByRole('status').filter({ hasText: '오프라인 · 저장된 예보' }).waitFor();
    await checkWeek(page, seoulWeek);
    await publicClock.clock.setFixedTime(new Date('2026-12-01T00:41:00Z'));
    await render(publicClock, 'pc-board', false);
    await publicClock.getByRole('status').filter({ hasText: '오프라인 · 저장된 예보' }).waitFor();
    const archived = await checkWeek(publicClock, seoulWeek, { archived: true });
    await checkWeekViewport(archived, false);
    assert.equal(await publicClock.getByRole('button', { name: '시계·날씨', exact: true }).getAttribute('aria-current'), 'page');
    await publicClock.getByText('예보 정보', { exact: true }).click();
    assert(await publicClock.getByRole('link', { name: 'Bright Sky' }).isVisible());
    await publicClock.close();
    await page.clock.setFixedTime(forecastDate);
    await context.setOffline(false);
    await page.getByRole('status').filter({ hasText: '오프라인' }).waitFor({ state: 'hidden' });

    const signedClock = await nativePc('clock', forecastDate);
    const signedWeek = await checkWeek(signedClock, seoulWeek);
    for (const [width, height] of presetClients) {
      await signedClock.setViewportSize({ width, height });
      await checkWeekViewport(signedWeek, true);
    }
    const signedCity = signedClock.getByRole('combobox', { name: '예보 지역' });
    const [changedCity] = await Promise.all([weatherRequest(signedClock), signedCity.selectOption({ label: '부산' })]);
    assert.equal(new URL(changedCity.url()).searchParams.get('wmo_station_id'), '47153');
    await checkWeek(signedClock, busanWeek, { currentIcon: busanCurrentIcon });
    assert.deepEqual(await signedClock.evaluate(() => window.weatherWrites), [['users/widget-fixture/pcWidgetSettings/weather', { station: '47153' }]]);
    assert.equal(await page.getByRole('combobox', { name: '예보 지역' }).inputValue(), '47108', 'guest city stays independent');
    await signedClock.close();
    await page.evaluate(() => { window.memoAuth.currentUser = { uid: 'widget-fixture' }; });
    console.log('PASS Chromium seven-day forecast, 13 local weather images, zoomed layouts, guest, signed-in and public views, date and forecast settings, city change, refresh and archived offline cache.');

    await render(page, 'mirabox');
    const lastKey = page.getByRole('button', { name: '32번 키, 폴더 실행 확인' });
    await lastKey.waitFor();
    await checkSizes('mirabox', 'ol > li', 8, 8);
    await lastKey.click();
    assert.deepEqual(await page.evaluate(() => window.pressedKey), [31, layoutId], 'resizing keeps keys tied to their original device positions');

    await page.setViewportSize({width: 782, height: 468}); // Also exercise an existing saved client size.
    sample.localMira.updatedAt = Date.now();
    await render(page, 'mirabox-local');
    const localGrid = page.getByRole('list', {name: '선택한 페이지 키 배치'});
    const cells = localGrid.locator('li');
    await localGrid.waitFor();
    assert.equal(await cells.count(), 32);
    const shell = page.locator('main[data-local-mira]');
    const height = await shell.evaluate(el => [el.scrollHeight, el.clientHeight]);
    assert(height[0] <= height[1] + 1, `all keys and the status fit the restored client area (${height.join(' / ')}px)`);
    const painted = cells.nth(7).locator('img');
    await painted.waitFor();
    assert(await painted.evaluate(el => el.complete && el.naturalWidth > 0), 'profile key art reaches the rendered key');
    assert.equal(await cells.nth(8).locator('svg').count(), 1, 'absent profile art uses the kind icon');
    await cells.nth(21).locator('svg').waitFor();
    assert.equal(await cells.nth(21).getAttribute('data-mode'), 'hardware');
    assert.equal(await cells.nth(22).getAttribute('data-mode'), 'empty');
    assert.equal(await cells.nth(22).textContent(), '');
    assert(await cells.nth(22).evaluate(element => {
      const style = getComputedStyle(element);
      return parseFloat(style.borderTopWidth) > 0 && (style.backgroundImage !== 'none' || style.backgroundColor !== 'rgba(0, 0, 0, 0)');
    }), 'An unassigned device position keeps its tile surface');
    assert.equal(await cells.nth(22).getByRole('button').count(), 0);
    await page.setViewportSize({width: 288, height: 275});
    const tinyGrid = await localGrid.boundingBox(), tinyShell = await shell.boundingBox();
    assert(tinyGrid && tinyShell && tinyGrid.y + tinyGrid.height <= tinyShell.y + tinyShell.height, `all four rows fit in the small widget: ${JSON.stringify({tinyGrid, tinyShell})}`);
    await page.setViewportSize({width: 782, height: 468});
    const refresh = page.getByRole('button', {name: '새로고침'});
    await refresh.press('Enter');
    assert.equal(await page.evaluate(() => window.refreshCount), 1);
    const activeTab = page.getByRole('tab', {name: '테스트 프로필 · 기기 활성'});
    const secondTab = page.getByRole('tab', {name: '두 번째 프로필'});
    const tabIndicators = tab => tab.evaluate(el => {
      const dot = getComputedStyle(el, '::before');
      const underline = getComputedStyle(el, '::after');
      return {
        dot: dot.content !== 'none' && parseFloat(dot.width) > 0 && parseFloat(dot.height) > 0 && parseFloat(dot.borderRadius) > 0,
        underline: underline.content !== 'none' && parseFloat(underline.width) > 0 && parseFloat(underline.borderBottomWidth) > 0,
      };
    });
    assert.equal(await activeTab.getAttribute('tabindex'), '0');
    await activeTab.focus();
    assert.deepEqual(await tabIndicators(activeTab), { dot: true, underline: true });
    assert.deepEqual(await tabIndicators(secondTab), { dot: false, underline: false });
    await page.keyboard.press('ArrowRight');
    assert(await secondTab.evaluate(el => el === document.activeElement));
    assert.equal(await secondTab.getAttribute('aria-selected'), 'false', 'moving keyboard focus does not switch pages');
    await page.keyboard.press('Home');
    assert(await activeTab.evaluate(el => el === document.activeElement));
    await page.keyboard.press('End');
    await page.keyboard.press('Space');
    assert.deepEqual(await page.evaluate(() => window.browsedDeckPages), [[secondProfile, thirdPage]]);
    const previousPage = page.getByRole('button', {name: '이전 페이지'});
    const nextPage = page.getByRole('button', {name: '다음 페이지'});
    assert.equal(await previousPage.getAttribute('aria-disabled'), 'true');
    await previousPage.press('Enter');
    assert.equal(await page.evaluate(() => window.browsedDeckPages.length), 1);
    await nextPage.press('Enter');
    assert.deepEqual(await page.evaluate(() => window.browsedDeckPages.at(-1)), [firstProfile, secondPage]);
    const localKey = page.getByRole('button', {name: '8번 키, 테스트 링크 실행'});
    await page.keyboard.press('Tab');
    assert(await localKey.evaluate(el => el === document.activeElement));
    await page.keyboard.press('Space');
    assert.deepEqual(await page.evaluate(() => window.pressedKey), [7, localMira.layoutId]);
    const pending = { index: 7, layoutId: localMira.layoutId, name: '테스트 링크' };
    sample.pendingPress = pending;
    await render(page, 'mirabox-local');
    const pressedFace = page.locator('li[data-feedback="pending"]');
    await pressedFace.waitFor();
    assert.equal(await pressedFace.count(), 1);
    assert.equal(await pressedFace.evaluate(element => getComputedStyle(element).borderTopStyle), 'dashed');
    const otherKey = page.getByRole('button', {name: '9번 키, 테스트 폴더 실행'});
    assert.equal(await otherKey.getAttribute('aria-disabled'), 'true');
    assert.equal(await otherKey.evaluate(element => getComputedStyle(element).opacity), '1');
    delete sample.pendingPress;
    sample.resultPress = pending;
    sample.pressResult = '2 · 왼쪽에서 창을 확인했습니다.';
    await render(page, 'mirabox-local');
    await page.getByRole('status').filter({hasText: '테스트 링크 · 2 · 왼쪽에서 창을 확인했습니다.'}).waitFor();
    assert.equal(await page.locator('li[data-feedback="result"]').count(), 1);
    delete sample.resultPress;
    delete sample.pressResult;
    const activeDeck = sample.localMira;
    await render(page, 'mirabox-local');
    for (const [index, hint] of [[21, '기기 전용'], [23, '대상 없음']]) {
      const face = cells.nth(index);
      assert.equal(await face.getByRole('button').count(), 0);
      assert((await face.getAttribute('title')).includes(hint));
    }
    const gitHubHeader = '테스트 저장소 · PR #12';
    sample.localMira = contract.readLocalMiraBox({...localMira, updatedAt: Date.now(),
      status: {gitHub: gitHubHeader, gitHubFooter: '최근 24시간 실패 1'}, slots: [
      {index: 0, kind: 'Codex', title: '작성창 포커스', mode: 'confirm', state: 'confirmation-needed',
        art: fixtureArt, accent: '#54C3DA', group: '편집'},
      {index: 1, kind: 'GitHub', title: '리뷰 요청', mode: 'hardware', unavailableReason: 'plugin-unavailable'},
      {index: 2, kind: 'GitHub', title: '알림', mode: 'confirm', state: 'failed', unavailableReason: 'plugin-unresponsive'},
      {index: 3, kind: 'GitHub', title: 'PR ＃12', mode: 'confirm'},
      {index: 4, kind: 'GitHub', title: '실패 2', mode: 'confirm'},
      {index: 5, kind: 'GitHub', title: '리뷰 1', mode: 'confirm'},
    ]});
    await render(page, 'mirabox-local');
    await page.getByRole('button', {name: /1번 키, 작성창 포커스, 확인 필요 실행 확인/}).waitFor();
    assert.equal(await cells.nth(0).locator('img').getAttribute('src'), 'data:image/png;base64,' + fixtureArt);
    assert.match(await cells.nth(0).getAttribute('title'), /편집/);
    assert.equal(await cells.nth(0).evaluate(cell => getComputedStyle(cell, '::before').backgroundColor), 'rgb(255, 225, 125)',
      'The confirmation phase takes precedence over the configured Codex accent');
    assert.match(await cells.nth(3).getAttribute('title'), /테스트 저장소 · PR #12/);
    assert.equal(await cells.nth(4).getByText('실패 2').evaluate(label => getComputedStyle(label).color), 'rgb(255, 143, 161)');
    assert.equal(await cells.nth(5).getByText('리뷰 1').evaluate(label => getComputedStyle(label).color), 'rgb(255, 217, 138)');
    const heading = page.getByRole('heading', {name: 'MiraBox XL', exact: true});
    const [headBox, statusBox] = await Promise.all([heading.boundingBox(), page.getByText(gitHubHeader, {exact: true}).boundingBox()]);
    assert(headBox && statusBox && headBox.y < statusBox.y + statusBox.height && statusBox.y < headBox.y + headBox.height,
      'The plugin summary shares the title row');
    assert.match(await page.getByRole('status').textContent(), /최근 24시간 실패 1/);
    assert.match(await cells.nth(1).getAttribute('title'), /플러그인 없음/);
    assert.equal(await cells.nth(1).getByRole('button').count(), 0);
    await page.getByRole('button', {name: /3번 키, 알림, 플러그인 응답 없음, 실행 확인 실패 실행 확인/}).waitFor();
    sample.localMira = contract.readLocalMiraBox({ ...localMira, updatedAt: Date.now(), hasPage: false,
      unavailableReason: 'unsupported-device', online: null, profiles: [], selected: null, deviceActive: null });
    await render(page, 'mirabox-local');
    await page.getByRole('status').filter({hasText: 'Stream Dock에서 XL을 선택해야 키를 사용할 수 있습니다.'}).waitFor();
    await page.getByRole('button', {name: 'Stream Dock 열기'}).waitFor();
    sample.localMira = activeDeck;
    await render(page, 'mirabox-local');
    await secondTab.focus();
    sample.localMira = contract.readLocalMiraBox({...manualMira, deviceActive: secondLocation, updatedAt: Date.now()});
    await render(page, 'mirabox-local');
    const widgetPage = page.getByText('위젯 표시 · 두 번째 프로필 · 1 / 2 페이지', { exact: true });
    const devicePage = page.getByText('기기 활성 · 테스트 프로필 · 2페이지', { exact: true });
    await widgetPage.waitFor();
    await devicePage.waitFor();
    assert.equal(await secondTab.getAttribute('aria-selected'), 'true');
    assert.deepEqual(await tabIndicators(secondTab), { dot: false, underline: true });
    assert.deepEqual(await tabIndicators(activeTab), { dot: true, underline: false });
    assert(await secondTab.evaluate(el => el === document.activeElement), 'updating the two page labels keeps tab focus');
    await checkSizes('MiraBox separate locations', 'ol > li', 8, 8);
    assert.equal(await cells.locator('button').count(), 1);
    await page.getByRole('button', {name: '32번 키, 둘러보는 키 실행'}).press('Enter');
    assert.deepEqual(await page.evaluate(() => window.pressedKey), [31, manualMira.layoutId]);
    assert.equal(await cells.count(), 32);
    const returnToDevice = page.getByRole('button', {name: '기기 활성 페이지로 돌아가기'});
    await returnToDevice.press('Enter');
    assert(await page.evaluate(() => window.followedDeck));
    sample.localMira = activeDeck;
    await render(page, 'mirabox-local');
    await checkSizes('standalone MiraBox', 'ol > li', 8, 8);

    const lateScene = manyMiraProfiles.at(-1);
    const lateSceneLocation = { profileId: lateScene.id, pageId: lateScene.preferredPageId };
    const manyScenes = { ...localMira, updatedAt: Date.now(), profiles: [...localMira.profiles, ...manyMiraProfiles] };
    sample.localMira = contract.readLocalMiraBox(manyScenes);
    await render(page, 'mirabox-local');
    const profileTabs = page.getByRole('tablist', { name: 'MiraBox 프로필' });
    assert.equal(await profileTabs.getByRole('tab').count(), 5);
    const nextScenes = page.getByRole('button', { name: '다음 프로필 목록' });
    await nextScenes.press('Enter');
    assert.equal(await profileTabs.getByRole('tab').first().textContent(), '두 번째 프로필');
    assert.equal(await profileTabs.getByRole('tab').last().textContent(), '장면 04');
    await profileTabs.getByRole('tab').first().press('End');
    const finalTab = profileTabs.getByRole('tab', { name: '장면 18' });
    await finalTab.waitFor();
    assert(await finalTab.evaluate(el => el === document.activeElement));
    assert.equal(await nextScenes.getAttribute('aria-disabled'), 'true');
    await finalTab.press('Space');
    assert.deepEqual(await page.evaluate(() => window.browsedDeckPages.at(-1)), [lateScene.id, lateScene.preferredPageId]);
    sample.localMira = contract.readLocalMiraBox({ ...manyScenes, settings: manualMira.settings,
      following: false, selected: lateSceneLocation, profileTitle: lateScene.title });
    await render(page, 'mirabox-local');
    await profileTabs.getByRole('tab', { name: '장면 18', selected: true }).waitFor();
    await page.getByText('위젯 표시 · 장면 18 · 1 / 1 페이지', { exact: true }).waitFor();
    await page.getByText('기기 활성 · 테스트 프로필 · 1페이지', { exact: true }).waitFor();
    await checkSizes('MiraBox paged scene tabs', 'ol > li', 8, 8);
    sample.localMira = contract.readLocalMiraBox(manyScenes);
    await render(page, 'mirabox-local');
    await profileTabs.getByRole('tab', { name: '테스트 프로필 · 기기 활성', selected: true }).waitFor();

    sample.localMira = contract.readLocalMiraBox({ ...syncingMira, updatedAt: Date.now(),
      settings: { ...syncingMira.settings, syncDevice: false, monitors: [...syncingMira.settings.monitors, ...extraMonitors] } });
    await render(page, 'mirabox-local');
    await page.locator('summary').filter({hasText: 'MiraBox 로컬 설정'}).click();
    const syncToggle = page.getByRole('checkbox', {name: '기기 동기화'});
    await syncToggle.click();
    assert.equal(await page.evaluate(() => window.toggledDeckSync), true);
    const monitorChoice = page.getByRole('group', {name: '실행 모니터'});
    const auto = monitorChoice.getByRole('button', {name: '자동'});
    assert.equal(await auto.getAttribute('aria-pressed'), 'true');
    assert.equal(await monitorChoice.getByRole('button', {name: /^\d+ · /}).count(), 5);
    assert(await monitorChoice.evaluate(element =>
      element.compareDocumentPosition(document.querySelector('ol[aria-label="선택한 페이지 키 배치"]')) & Node.DOCUMENT_POSITION_PRECEDING));
    const currentDisplay = monitorChoice.getByRole('button', {name: executionDisplay.label});
    await currentDisplay.focus();
    await currentDisplay.press('PageDown');
    const last = monitorChoice.getByRole('button', {name: '7 · 아래'});
    await last.waitFor();
    assert.equal(await last.evaluate(element => document.activeElement === element), true);
    assert.equal(await monitorChoice.getByRole('button', {name: /^\d+ · /}).count(), 5);
    await last.press('Home');
    const primaryButton = monitorChoice.getByRole('button', {name: primaryDisplay.label});
    await primaryButton.waitFor();
    assert.equal(await primaryButton.evaluate(element => document.activeElement === element), true);
    await primaryButton.press('ArrowRight');
    await currentDisplay.press('Enter');
    assert.equal(await page.evaluate(() => window.chosenDeckMonitor), monitorId);
    sample.localMira = contract.readLocalMiraBox({ ...syncingMira, updatedAt: Date.now(), online: false,
      settings: { ...syncingMira.settings, monitorId, monitors: [primaryDisplay] } });
    await render(page, 'mirabox-local');
    await monitorChoice.getByText('선택한 실행 모니터가 연결되어 있지 않습니다. 화면을 다시 선택해 주세요.', { exact: true }).waitFor();
    assert.equal(await primaryButton.getAttribute('data-effective'), null);
    assert.equal(await auto.getAttribute('aria-pressed'), 'false');
    assert.equal(await nextPage.getAttribute('aria-disabled'), 'true');
    await checkSizes('MiraBox local device settings', 'ol > li', 8, 8);

    await render(page, 'memo-list');
    await page.getByRole('button', { name: '검토 메모 열기' }).waitFor();
    await checkSizes('memo list', 'ul[aria-label="메모 목록"] > li', 1, 3);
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
      window.memoOffline = true;
      window.memoSnapshot(true);
      window.cachedMemoFeed = window.memoSnapshot;
    });
    const reloadMemos = page.getByRole('button', { name: '다시 연결', exact: true });
    await reloadMemos.waitFor();
    assert(await page.getByRole('button', { name: '검토 메모 열기' }).isVisible());
    await page.evaluate(() => window.memoSnapshot(true, []));
    await page.getByText('계정의 메모 목록을 확인하지 못했어요.', { exact: true }).waitFor();
    await page.evaluate(() => { window.memoOffline = false; });
    await reloadMemos.press('Enter');
    await page.waitForFunction(() => window.memoSnapshot && window.memoSnapshot !== window.cachedMemoFeed);
    await reloadMemos.waitFor({ state: 'hidden' });

    await page.evaluate(() => {
      window.memoBridge = new EventTarget();
      window.memoReplies = [];
      window.memoBridge.postMessage = message => window.memoReplies.push(message);
      window.chrome ||= {};
      window.chrome.webview = window.memoBridge;
      const originalSet = Storage.prototype.setItem;
      Storage.prototype.setItem = function(key, value) {
        if (key.startsWith('geuttun-memo-draft:')) window.memoDraftWrites = (window.memoDraftWrites ?? 0) + 1;
        if (window.memoBlockStorage && key.startsWith('geuttun-memo-draft:')) throw new DOMException('Fixture', 'QuotaExceededError');
        if (!window.memoDropStorage || !key.startsWith('geuttun-memo-draft:')) originalSet.call(this, key, value);
      };
      Object.defineProperty(navigator, 'clipboard', { value: {
        writeText: async value => { window.memoCopied = value; },
      }});
    });
    const editor = page.getByRole('textbox', { name: '메모 내용' });
    const managerState = async (noteId, status, hasAccountCopy, title) => {
      const storage = { ok: 'ok', local: 'local-only', attention: 'needs-check' }[status];
      await page.waitForFunction(expected => {
        const state = window.memoReplies.findLast(reply => reply.type === 'workspace-memo-state');
        const legacy = window.memoReplies.findLast(reply => reply.type === 'workspace-memo-storage');
        return state?.version === 1 && state.requestId === 'fixture-memo' && state.noteId === expected.noteId &&
          state.status === expected.status && state.hasAccountCopy === expected.hasAccountCopy &&
          (expected.title === undefined || state.title === expected.title) && legacy?.status === expected.storage;
      }, { noteId, status, hasAccountCopy, title, storage });
      assert.deepEqual(await page.evaluate(() => window.memoReplies.findLast(reply => reply.type === 'workspace-memo-storage')),
        { type: 'workspace-memo-storage', version: 1, requestId: 'fixture-memo', status: storage });
    };
    const requestRecovery = fields => page.evaluate(async data => {
      window.memoBridge.dispatchEvent(new MessageEvent('message', { data }));
      await new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve)));
    }, { type: 'workspace-memo-show-recovery', version: 1, requestId: 'fixture-memo', ...fields });
    const copyMemo = page.getByRole('button', { name: '내용 복사' });
    const retryMemo = page.getByRole('button', { name: '다시 저장' });
    const recoveryPanel = page.getByRole('region', { name: '메모 저장 복구' });

    await render(page, 'memo-note', true, { id: 'fresh-note', creation: true });
    await editor.waitFor();
    await managerState('fresh-note', 'ok', false);
    const longTitle = '회의 준비'.repeat(24);
    const privateBody = '관리자에 보낼 수 없는 본문';
    const newText = `  ${longTitle.replace(' ', '\t')}\n${privateBody}`;
    const shortTitle = longTitle.slice(0, 80);
    await page.evaluate(() => { window.memoOffline = true; window.memoSnapshot(true); });
    await editor.fill(newText);
    await managerState('fresh-note', 'local', false, shortTitle);
    await hide('memo-editor-status');
    assert(await recoveryPanel.getByText('이 PC에만 저장됨', { exact: true }).isVisible());
    assert(await retryMemo.isVisible() && await copyMemo.isVisible(), 'a local-only note offers recovery with ordinary status hidden');
    await hide();
    await render(page, 'memo-list');
    await page.getByRole('searchbox', { name: '메모 검색' }).waitFor();
    await render(page, 'memo-note', true, { id: 'fresh-note', creation: true });
    await editor.waitFor();
    assert.equal(await editor.inputValue(), newText);
    await page.evaluate(() => { window.memoOffline = false; window.memoSnapshot(false); });
    await page.waitForFunction(() => window.memoWrites.some(note => note.id === 'fresh-note'));
    await managerState('fresh-note', 'ok', true, shortTitle);
    await hide('memo-editor-status');
    assert(!await page.locator('footer').getByText('계정에 저장됨', { exact: true }).isVisible());
    await hide();
    assert.equal(await page.evaluate(body => window.memoReplies.some(message => JSON.stringify(message).includes(body)), privateBody), false);

    await page.evaluate(() => { window.memoReplies.length = 0; });
    await render(page, 'memo-note');
    await editor.waitFor();
    await managerState('note-0', 'ok', true, '검토 메모');
    await editor.fill('회의 준비\n관리자에 표시하지 않을 본문');
    await page.waitForFunction(() => window.memoReplies.some(message => message.type === 'workspace-memo-title' && message.title === '회의 준비'));
    assert.deepEqual(await page.evaluate(() => window.memoReplies.findLast(message => message.type === 'workspace-memo-title')),
      { type: 'workspace-memo-title', version: 1, requestId: 'fixture-memo', title: '회의 준비' });
    await page.getByRole('button', { name: '색상' }).click();
    await page.getByRole('button', { name: '보라' }).click();
    await editor.fill('크기를 바꾸며 편집');
    await page.setViewportSize({ width: 176, height: 170 });
    assert(await editor.evaluate(input => input === document.activeElement));
    assert.equal(await editor.inputValue(), '크기를 바꾸며 편집');
    await page.waitForFunction(() => window.memoWrites?.some(note => note.content === '크기를 바꾸며 편집' && note.color === 'violet'));
    assert.deepEqual(await page.evaluate(() => [...new Set(window.memoReplies.filter(reply =>
      reply.type === 'workspace-memo-storage').map(reply => reply.status))]), ['ok'], 'ordinary online edits do not raise a manager warning');

    const sendClose = (attemptId, cancel = false, requestId = 'fixture-memo') => page.evaluate(data => {
      window.memoBridge.dispatchEvent(new MessageEvent('message', { data }));
    }, { type: cancel ? 'workspace-memo-flush-cancel' : 'workspace-memo-flush', version: 1, requestId, attemptId });
    const nextAttempt = () => require('node:crypto').randomUUID();
    const closeReply = async attempt => {
      await page.waitForFunction(id => window.memoReplies.some(reply => reply.attemptId === id), attempt);
      const replies = await page.evaluate(id => window.memoReplies.filter(reply => reply.attemptId === id), attempt);
      assert.equal(replies.length, 1);
      assert.deepEqual(Object.keys(replies[0]).sort(), ['attemptId', 'requestId', 'status', 'type', 'version']);
      return replies[0].status;
    };
    const clean = nextAttempt();
    await sendClose(clean);
    assert.equal(await closeReply(clean), 'unchanged');
    await sendClose(clean, true);

    const local = nextAttempt();
    await page.evaluate(() => { window.memoGate = new Promise(resolve => { window.memoRelease = resolve; }); });
    await editor.fill('닫기 직전의 마지막 입력');
    await sendClose(local);
    await sendClose(local);
    assert.equal(await closeReply(local), 'draft', 'a confirmed draft closes even when the server is delayed');
    assert(await editor.getAttribute('readonly') !== null, 'the verified revision remains fixed until close or cancel');
    assert.equal(await page.evaluate(() => JSON.parse(localStorage.getItem('geuttun-memo-draft:v1:widget-fixture:note-0')).content),
      '닫기 직전의 마지막 입력');
    await sendClose(local, true);
    await page.evaluate(() => { window.memoRelease(); window.memoGate = undefined; });
    await page.waitForFunction(() => window.memoWrites.at(-1).content === '닫기 직전의 마지막 입력');

    await render(page, 'memo-list');
    await page.getByRole('button', { name: '검토 메모 열기' }).waitFor();
    await render(page, 'memo-note');
    await editor.waitFor();
    await page.evaluate(() => { window.memoOffline = true; window.memoSnapshot(true); });
    await editor.fill('오프라인에서 쓴 초안');
    await managerState('note-0', 'local', true, '오프라인에서 쓴 초안');
    await render(page, 'memo-list');
    await page.getByRole('button', { name: '오프라인에서 쓴 초안 열기' }).waitFor();
    await page.evaluate(() => { window.memoReplies.length = 0; });
    await render(page, 'memo-note');
    await editor.waitFor();
    await managerState('note-0', 'local', true, '오프라인에서 쓴 초안');
    assert.equal(await editor.inputValue(), '오프라인에서 쓴 초안');
    const savesBeforeRecovery = await page.evaluate(() => [window.memoSaveAttempts, window.memoDraftWrites]);
    await editor.focus();
    for (const invalid of [{ noteId: 'fresh-note' }, { noteId: null }, { version: 2, noteId: 'note-0' },
      { requestId: 'another-document', noteId: 'note-0' }, { requestId: 'different-note-session' }]) {
      await requestRecovery(invalid);
      assert(await editor.evaluate(input => input === document.activeElement));
    }
    await page.evaluate(() => {
      window.previousMemoAccount = window.memoAuth.currentUser;
      window.memoAuth.currentUser = { uid: 'other-fixture' };
    });
    for (const fields of [{ noteId: 'note-0' }, {}]) {
      await requestRecovery(fields);
      assert(await editor.evaluate(input => input === document.activeElement), 'a previous account cannot open recovery');
    }
    await page.evaluate(() => { window.memoAuth.currentUser = window.previousMemoAccount; });
    // The installed host identifies the editor by its document. The newer host also sends the note ID.
    for (const fields of [{}, { noteId: 'note-0' }]) {
      await editor.focus();
      await requestRecovery(fields);
      await retryMemo.waitFor();
      await copyMemo.waitFor();
      assert(await page.getByRole('region', { name: '메모 저장 복구' })
        .evaluate(region => region.contains(document.activeElement) && document.activeElement.tagName === 'BUTTON'));
    }
    assert(await editor.isEditable(), 'opening recovery keeps the note editable');
    assert.deepEqual(await page.evaluate(() => [window.memoSaveAttempts, window.memoDraftWrites]), savesBeforeRecovery,
      'opening recovery does not start a save');
    assert.equal(await page.evaluate(() => window.memoReplies.some(reply => reply.type === 'workspace-memo-flushed')), false);
    assert.equal(await page.evaluate(() => window.memoCopied), undefined);
    await copyMemo.click();
    assert.equal(await page.evaluate(() => window.memoCopied), '오프라인에서 쓴 초안');
    const offline = nextAttempt();
    await sendClose(offline);
    assert.equal(await closeReply(offline), 'draft');
    await web.evaluate(() => { window.memoOffline = true; });
    await render(web, 'memo-note');
    assert.equal(await web.getByRole('textbox', { name: '메모 내용' }).inputValue(), '오프라인에서 쓴 초안');
    await render(page, 'memo-list');
    await page.getByRole('button', { name: '오프라인에서 쓴 초안 열기' }).waitFor();
    await web.evaluate(() => { window.memoOffline = false; window.memoSnapshot(false); });
    await web.waitForFunction(() => window.memoWrites?.at(-1)?.content === '오프라인에서 쓴 초안');
    await page.waitForFunction(() => !Object.keys(localStorage).some(key => key.startsWith('geuttun-memo-draft:')));
    await page.evaluate(() => { window.memoOffline = false; });

    await render(page, 'memo-note');
    await editor.waitFor();
    await managerState('note-0', 'ok', true, '검토 메모');
    await page.evaluate(() => { window.memoCloudFailure = true; });
    await editor.fill('계정 저장 재시도가 필요한 초안');
    await managerState('note-0', 'local', true, '계정 저장 재시도가 필요한 초안');
    await page.evaluate(() => { window.memoCloudFailure = false; });
    await retryMemo.click();
    await managerState('note-0', 'ok', true, '계정 저장 재시도가 필요한 초안');
    await page.evaluate(() => { window.memoBlockStorage = true; });
    await editor.fill('계정에서만 복구 가능한 메모');
    const online = nextAttempt();
    await sendClose(online);
    assert.equal(await closeReply(online), 'saved');
    await sendClose(online, true);

    await page.evaluate(() => { window.memoBlockStorage = false; window.memoDropStorage = true; window.memoCloudFailure = true; });
    await editor.fill('복사해야 하는 메모');
    await managerState('note-0', 'attention', true, '복사해야 하는 메모');
    await hide('memo-editor-status');
    assert(await recoveryPanel.getByText('저장 확인 필요', { exact: true }).isVisible());
    assert(await retryMemo.isVisible() && await copyMemo.isVisible(), 'an unverified disk write still exposes retry and copy');
    await hide();
    const failed = nextAttempt();
    await sendClose(failed);
    assert.equal(await closeReply(failed), 'blocked', 'a silent local write without a matching read cannot authorize close');
    await managerState('note-0', 'attention', true, '복사해야 하는 메모');
    assert.equal(await editor.inputValue(), '복사해야 하는 메모');
    await page.getByRole('button', { name: '내용 복사' }).click();
    assert.equal(await page.evaluate(() => window.memoCopied), '복사해야 하는 메모');
    await page.evaluate(() => { window.memoDropStorage = false; window.memoCloudFailure = false; });
    await page.getByRole('button', { name: '다시 저장' }).click();
    await page.getByText('계정에 저장했어요.').waitFor();
    await managerState('note-0', 'ok', true, '복사해야 하는 메모');

    await editor.dispatchEvent('compositionstart');
    const composing = nextAttempt();
    await sendClose(composing);
    assert.equal(await closeReply(composing), 'blocked');
    await editor.dispatchEvent('compositionend');
    await page.evaluate(() => {
      window.memoBlockStorage = true;
      window.memoGate = new Promise(resolve => { window.memoRelease = resolve; });
    });
    await editor.fill('늦은 응답이 있는 메모');
    const delayed = nextAttempt();
    await sendClose(delayed);
    await sendClose(delayed);
    await sendClose(nextAttempt(), false, 'other-window');
    await page.waitForFunction(() => document.querySelector('textarea[data-memo-editor]').readOnly);
    await sendClose(delayed, true);
    await editor.fill('취소 뒤 변경한 메모');
    const updated = nextAttempt();
    await sendClose(updated);
    await page.evaluate(() => { window.memoRelease(); window.memoGate = undefined; });
    assert.equal(await closeReply(updated), 'saved');
    assert.equal(await page.evaluate(id => window.memoReplies.some(reply => reply.attemptId === id), delayed), false);
    assert.equal(await page.evaluate(() => window.memoWrites.at(-1).content), '취소 뒤 변경한 메모');
    await sendClose(updated, true);

    await page.evaluate(() => { window.memoGate = new Promise(resolve => { window.memoRelease = resolve; }); });
    await editor.fill('계정 전환 전에 작성한 메모');
    const priorAccount = nextAttempt();
    await sendClose(priorAccount);
    await page.evaluate(() => {
      window.memoAccountSwitch = window.memoReplies.length;
      window.memoAuth.currentUser = { uid: 'other-fixture' };
      window.memoRelease();
      window.memoGate = undefined;
    });
    await render(page, 'memo-note');
    await editor.waitFor();
    await managerState('note-0', 'ok', true, '검토 메모');
    assert.equal(await page.evaluate(() => window.memoReplies.slice(window.memoAccountSwitch)
      .some(state => state.title === '계정 전환 전에 작성한 메모')), false);
    assert.equal(await page.evaluate(id => window.memoReplies.some(reply => reply.attemptId === id), priorAccount), false);
    assert.doesNotMatch(await editor.inputValue(), /계정 전환/);
    await page.evaluate(() => {
      window.memoBridge.dispatchEvent(new MessageEvent('message', {
        data: { type: 'workspace-memo-flush', version: 1, requestId: 'fixture-memo' },
      }));
    });
    await page.waitForFunction(() => window.memoReplies.some(reply => reply.type === 'workspace-memo-flushed' && reply.attemptId === undefined));
    assert.deepEqual(await page.evaluate(() => window.memoReplies.findLast(reply => reply.type === 'workspace-memo-flushed')),
      { type: 'workspace-memo-flushed', version: 1, requestId: 'fixture-memo' }, 'installed hosts get their original reply shape');
    console.log('PASS detached memo manager titles and save states, cold local drafts, recovery actions, account isolation and installed-host compatibility.');

    await page.evaluate(() => { window.memoAuth.currentUser = { uid: 'widget-fixture' }; });

    // Codex review of 4809ff1: a 그뚠 reset while the detached editor holds input that is not kept anywhere (its draft
    // write failed), or while a Hangul composition is in progress, never loses that input. The editor stops showing the
    // memo at once and the input goes to the reset's held copies; when even that fails, only a recovery panel (hold
    // again, copy the input) stays.
    const notifyReset = () => page.evaluate(() => {
      for (const watcher of window.generationWatchers || []) if (watcher.uid === 'widget-fixture') watcher.onChange(1800000000000);
    });
    const heldDrafts = () => page.evaluate(() => Object.keys(localStorage).filter(key => key.startsWith('geuttun-held:v2:'))
      .map(key => JSON.parse(localStorage.getItem(key))).filter(entry => entry.key.startsWith('geuttun-memo-draft:v1:widget-fixture:'))
      .map(entry => JSON.parse(entry.value).content));
    const resetNotice = page.getByText('그뚠 데이터가 지워져 편집 중이던 메모를 닫았어요.', { exact: false });
    await page.evaluate(() => {
      for (const key of Object.keys(localStorage)) if (key.startsWith('geuttun-held:v2:') || key.startsWith('geuttun-memo-draft:')) localStorage.removeItem(key);
      window.memoOffline = true; // no account save: the input exists only in the editor (and its failed draft)
      window.memoBlockStorage = true;
    });
    await render(page, 'memo-note', true, { id: 'note-1', creation: false });
    await editor.waitFor();
    await editor.fill('리셋 전에 저장하지 못한 입력');
    await notifyReset();
    await editor.waitFor({ state: 'detached' });
    await resetNotice.waitFor();
    assert.deepEqual(await heldDrafts(), ['리셋 전에 저장하지 못한 입력'], 'input whose draft write failed is held by the reset');
    assert.equal(await page.getByText('리셋 전에 저장하지 못한 입력', { exact: false }).count(), 0, 'and not shown');

    await page.evaluate(() => { window.memoBlockStorage = false; });
    await render(page, 'memo-note', true, { id: 'note-2', creation: false });
    await editor.waitFor();
    await editor.press('End');
    const composition = await page.context().newCDPSession(page);
    await composition.send('Input.imeSetComposition', { text: '조합 중', selectionStart: 4, selectionEnd: 4 });
    await notifyReset();
    await editor.waitFor({ state: 'detached' });
    await composition.detach();
    await resetNotice.waitFor();
    assert.ok((await heldDrafts()).some(content => content.includes('조합 중')), 'input of a composition in progress is held');
    assert.equal(await page.evaluate(() => localStorage.getItem('geuttun-memo-draft:v1:widget-fixture:note-2')), null,
      'no draft of the older memo stays to come back as a memo of the new generation');

    await page.evaluate(() => {
      const set = Storage.prototype.setItem;
      Storage.prototype.setItem = function(key, value) {
        if (key.startsWith('geuttun-held:v2:')) throw new DOMException('Fixture', 'QuotaExceededError');
        return set.call(this, key, value);
      };
      window.allowHeld = () => { Storage.prototype.setItem = set; };
      window.memoBlockStorage = true;
      window.memoCopied = undefined;
    });
    await render(page, 'memo-note', true, { id: 'note-3', creation: false });
    await editor.waitFor();
    await editor.fill('보관도 하지 못한 입력');
    await notifyReset();
    const resetPanel = page.getByRole('alert', { name: '리셋 뒤 입력 보관' });
    await resetPanel.waitFor();
    assert.equal(await editor.count(), 0, 'the older memo is not shown');
    assert.equal(await page.getByText('본문 3', { exact: false }).count(), 0, 'nor its body');
    await resetPanel.getByRole('button', { name: '입력 복사' }).click();
    await page.waitForFunction(() => window.memoCopied === '보관도 하지 못한 입력');
    await page.evaluate(() => window.allowHeld());
    await resetPanel.getByRole('button', { name: '다시 보관' }).click();
    await resetNotice.waitFor();
    assert.ok((await heldDrafts()).includes('보관도 하지 못한 입력'), 'holding again keeps the input');
    await page.evaluate(() => { window.memoBlockStorage = false; window.memoOffline = false; });
    console.log('PASS a reset during a failed draft write, an IME composition or a failed hold keeps the detached editor\'s input (held, or a recovery panel) without showing the older memo.');
    await render(page, 'todo');
    const task = page.getByRole('checkbox', { name: '완료한 항목' });
    assert.equal(await task.isVisible(), false);
    await page.locator('summary').filter({ hasText: '완료한 할 일' }).click();
    await task.waitFor();
    const title = page.getByRole('textbox', { name: '할 일 제목' });
    await title.fill('작성 중');
    await hide('todo-completed', 'todo-date');
    assert.equal(await task.isVisible(), false);
    await checkSizes('todo composer', 'section[aria-label="오늘 일정"],section[aria-label="상시 할 일"]', 1, 2);
    assert(await title.evaluate(input => input === document.activeElement), 'resizing keeps focus in the task title');
    assert.equal(await title.inputValue(), '작성 중');
    assert(await page.getByRole('button', { name: '추가', exact: true }).isEnabled());
    await hide();
    assert(await task.isChecked());
    await task.click({ trial: true }); // The restored task remains reachable below the composer in a short window.

    async function openTodo(uid, failure, time = new Date('2026-11-22T14:59:00Z')) {
      const target = await open();
      await target.clock.setFixedTime(time);
      await target.evaluate(({ uid, failure }) => {
        window.memoAuth.currentUser = null;
        window.sessionUid = uid;
        window.todoAuthFailure = failure === 'auth' ? 'auth/network-request-failed' : undefined;
        const bridge = Object.assign(new EventTarget(), { postMessage(message) { window.todoReady = message; } });
        window.chrome = { webview: bridge };
        window.__geuttunTodoCache = true;
      }, { uid, failure });
      await render(target, 'todo-page');
      await target.waitForFunction(() => window.todoReady?.type === 'workspace-ready' && window.todoReady?.offlineTodo === true);
      const postSession = (type, matching) => target.evaluate(({ type, matching }) => {
        window.chrome.webview.dispatchEvent(new MessageEvent('message', { data: {
          type, version: 1, requestId: matching ? window.todoReady.requestId : 'wrong-window',
          uid: window.sessionUid, customToken: 'fixture.header.signature',
        } }));
      }, { type, matching });
      await postSession('workspace-todo-offline', false);
      assert.equal(await target.getByText('오프라인', { exact: true }).count(), 0, 'mismatched offline messages never unlock the view');
      if (failure === 'transport') {
        await postSession('workspace-todo-offline', true);
      } else {
        await postSession('workspace-session', true);
        if (failure === 'auth') {
          await target.waitForFunction(() => window.todoReady?.type === 'workspace-todo-network-failed');
          await postSession('workspace-todo-offline', true);
        } else {
          await target.waitForFunction(() => !!window.todoTasks && !!window.todoCategories);
        }
      }
      return target;
    }
    const account = 'isolated-a';
    const todayKey = '2026-11-22';
    const taskRecord = (id, title, startDate, mode = 'once', fields = {}) => ({
      id, title, startDate, note: '저장하면 안 되는 본문', time: '', categoryId: 'work', completedDates: [],
      createdAt: '2026-01-01T00:00:00Z', updatedAt: '2026-01-01T00:00:00Z',
      recurrence: { mode, weekdays: [], monthDays: [], dates: [], ...fields },
    });
    const firstTodo = await openTodo('first-todo-account');
    const firstTitle = firstTodo.getByRole('textbox', { name: '할 일 제목' });
    const addTask = firstTodo.getByRole('button', { name: '추가', exact: true });
    await firstTodo.evaluate(() => {
      const cached = { fromCache: true, hasPendingWrites: false };
      window.todoTasks([], cached);
      window.todoCategories([], cached);
    });
    await firstTodo.getByText('서버에서 할 일 목록을 확인하는 중입니다.').waitFor();
    assert(!await firstTitle.isVisible(), 'a cached empty feed alone cannot enable a new task');
    await firstTodo.evaluate(item => window.todoTasks([item], { fromCache: true, hasPendingWrites: false }),
      taskRecord('previous', '이 기기의 기록', todayKey));
    await firstTodo.getByText(/이 기기에 저장된 목록/).waitFor();
    assert(await firstTodo.getByRole('checkbox', { name: '이 기기의 기록' }).isDisabled());
    assert(!await firstTitle.isVisible());
    await firstTodo.evaluate(() => { window.todoTasks([]); window.todoCategories([]); });
    await firstTitle.waitFor();
    const options = firstTodo.locator('summary').filter({ hasText: '시간·분류' });
    assert(!await options.evaluate(summary => summary.parentElement.open));
    await firstTitle.focus();
    const ime = await context.newCDPSession(firstTodo);
    await ime.send('Input.imeSetComposition', { text: '회의 준비', selectionStart: 5, selectionEnd: 5 });
    await firstTitle.press('Enter');
    assert.equal(await firstTodo.evaluate(() => window.todoCreates?.length ?? 0), 0, 'Hangul composition Enter does not submit');
    await ime.send('Input.insertText', { text: '회의 준비' });
    await ime.detach();
    await firstTodo.keyboard.down('Enter');
    await firstTodo.waitForFunction(() => window.todoCreates?.length === 1);
    const initialCreate = await firstTodo.evaluate(() => window.todoCreates[0]);
    assert.deepEqual([initialCreate.uid, initialCreate.draft.title, initialCreate.draft.categoryId, initialCreate.draft.time,
      initialCreate.draft.startDate, initialCreate.draft.recurrenceMode], ['first-todo-account', '회의 준비', '', '', todayKey, 'once']);
    assert(await firstTitle.evaluate(input => input === document.activeElement));
    await firstTitle.fill('다음 할 일');
    await firstTodo.keyboard.down('Enter');
    assert.equal(await firstTodo.evaluate(() => window.todoCreates.length), 1, 'a pending write cannot be submitted twice');
    await firstTodo.evaluate(() => window.finishTodoCreate(true));
    await firstTodo.waitForFunction(() => !document.querySelector('form[aria-label="오늘 할 일 추가"] button[type="submit"]').disabled);
    assert.equal(await firstTitle.inputValue(), '다음 할 일', 'finishing the previous save preserves the next draft');
    await firstTodo.keyboard.down('Enter');
    await firstTodo.keyboard.up('Enter');
    assert.equal(await firstTodo.evaluate(() => window.todoCreates.length), 1, 'holding Enter through acknowledgement does not submit the next title');
    await firstTodo.evaluate(() => window.todoCategories([{ id: 'work', label: '업무', color: '#338855' }]));
    await options.click();
    const category = firstTodo.getByRole('combobox', { name: /^분류/ });
    assert.equal(await category.inputValue(), '');
    await category.selectOption({ label: '업무' });
    await firstTodo.getByLabel('시간', { exact: true }).fill('10:30');
    await firstTitle.press('Enter');
    await firstTodo.waitForFunction(() => window.todoCreates.length === 2);
    const secondDraft = await firstTodo.evaluate(() => window.todoCreates[1].draft);
    assert.deepEqual([secondDraft.title, secondDraft.categoryId, secondDraft.time], ['다음 할 일', 'work', '10:30']);
    await firstTodo.evaluate(() => window.finishTodoCreate(false));
    await firstTodo.getByRole('alert').filter({ hasText: /추가하지 못|저장하지 못/ }).waitFor();
    assert.equal(await firstTitle.inputValue(), '다음 할 일');
    await firstTitle.fill('별개 새 초안');
    await firstTodo.getByRole('button', { name: /다시 시도/ }).click();
    await firstTodo.waitForFunction(() => window.todoCreates.length === 3);
    assert.deepEqual(await firstTodo.evaluate(() => window.todoCreates[2].draft), secondDraft);
    await firstTodo.evaluate(() => window.finishTodoCreate(true));
    await firstTodo.waitForFunction(() => !document.querySelector('form[aria-label="오늘 할 일 추가"] button[type="submit"]').disabled);
    assert.equal(await firstTitle.inputValue(), '별개 새 초안');
    await addTask.click();
    await firstTodo.waitForFunction(() => window.todoCreates.length === 4);
    assert.equal(await firstTodo.evaluate(() => window.todoCreates[3].draft.title), '별개 새 초안');
    await firstTodo.evaluate(() => window.finishTodoCreate(true));
    await firstTodo.waitForFunction(() => document.querySelector('input[aria-label="할 일 제목"]').value === '');
    assert(await addTask.isDisabled());
    assert.equal(await category.inputValue(), '');
    assert(await firstTitle.evaluate(input => input === document.activeElement));
    await firstTodo.close();
    const due = [
      taskRecord('old', '지난 일정', '2026-11-21'),
      taskRecord('today', '오늘 일정 확인', todayKey),
      taskRecord('daily', '매일 반복', '2024-02-28', 'daily'),
      taskRecord('monthly', '31일 반복', '2024-02-29', 'monthly', { monthDays: [31] }),
      taskRecord('weekly', '일요일 반복', '2026-01-04', 'weekly', { weekdays: [0] }),
      taskRecord('dates', '지정 날짜', '2026-11-05', 'dates', { dates: ['2026-11-18', todayKey, todayKey] }),
      taskRecord('anytime', '상시 항목', '2026-11-21', 'unscheduled'),
    ];
    const todo = await openTodo(account);
    await todo.evaluate(() => {
      const emptyFromCache = { fromCache: true, hasPendingWrites: false };
      window.todoTasks([], emptyFromCache);
      window.todoCategories([], emptyFromCache);
    });
    await todo.getByText('서버에서 할 일 목록을 확인하는 중입니다.').waitFor();
    assert.equal(await todo.getByRole('heading', { name: '오늘 일정' }).count(), 0);
    const sendTodo = (tasks, metadata) => todo.evaluate(({ tasks, metadata }) => {
      window.todoTasks(tasks, metadata);
      window.todoCategories([{ id: 'work', label: '업무', color: '#338855' }], metadata);
    }, { tasks, metadata });
    await sendTodo(due);
    const past = todo.getByRole('region', { name: '지난 미완료' });
    const oldItem = past.getByRole('checkbox', { name: '지난 일정 · 2026-11-21' });
    await oldItem.click();
    assert.deepEqual(await todo.evaluate(() => window.todoWrites), [[account, 'old', '2026-11-21', true]]);
    assert.equal(await past.getByRole('checkbox', { name: /매일 반복/ }).count(), 1);
    assert.equal(await past.getByRole('checkbox', { name: '31일 반복 · 2026-10-31' }).count(), 1);
    assert.equal(await past.getByRole('checkbox', { name: '일요일 반복 · 2026-11-15' }).count(), 1);
    assert.equal(await past.getByRole('checkbox', { name: '지정 날짜 · 2026-11-18' }).count(), 1);
    assert.equal(await past.getByRole('checkbox', { name: /상시 항목/ }).count(), 0);
    const confirmed = due.map(item => item.id === 'old' ? { ...item, completedDates: ['2026-11-21'] } : item);
    await sendTodo(confirmed);
    await oldItem.waitFor({ state: 'detached' });
    const afterMidnight = new Date('2026-11-22T15:01:00Z');
    await todo.clock.setFixedTime(afterMidnight);
    await todo.evaluate(() => window.dispatchEvent(new Event('focus')));
    await past.getByRole('checkbox', { name: '오늘 일정 확인 · 2026-11-22' }).waitFor();
    assert.equal(await todo.getByRole('region', { name: '오늘 일정' }).getByText('오늘 일정 확인').count(), 0);
    await sendTodo([...confirmed, taskRecord('pending', '미확인 변경', '2026-11-23')], { fromCache: false, hasPendingWrites: true });
    await todo.getByText('미확인 변경', { exact: true }).waitFor();
    assert(!await todo.getByText('동기화됨', { exact: true }).isVisible(), 'unacknowledged writes have not synchronized');
    await context.setOffline(true);
    await todo.getByText('마지막으로 확인한 목록을 표시합니다.').waitFor();
    assert.equal(await todo.getByText('미확인 변경', { exact: true }).count(), 0);
    assert(await past.getByRole('checkbox', { name: '오늘 일정 확인 · 2026-11-22' }).isDisabled());
    await context.setOffline(false);
    await sendTodo(confirmed);
    await todo.getByText('동기화됨').waitFor();
    assert(!await past.getByRole('checkbox', { name: '오늘 일정 확인 · 2026-11-22' }).isDisabled());
    for (const code of ['unavailable', 'permission-denied']) {
      await todo.evaluate(errorCode => {
        window.previousTodoFeed = window.todoTasks;
        window.todoTaskError(Object.assign(new Error(errorCode), { code: errorCode }));
      }, code);
      const notice = todo.getByRole('alert');
      await notice.waitFor();
      assert(!await todo.getByRole('textbox', { name: '할 일 제목' }).isVisible());
      if (code === 'unavailable') {
        assert(await notice.getByText('마지막으로 확인한 목록을 표시합니다.').isVisible());
        assert(await past.getByRole('checkbox', { name: '오늘 일정 확인 · 2026-11-22' }).isDisabled());
      } else {
        assert.match(await notice.innerText(), /접근|권한/);
        assert.equal(await todo.getByRole('checkbox').count(), 0, 'permission loss hides even previously confirmed tasks');
        const revokedCold = await openTodo(account, 'transport', afterMidnight);
        await revokedCold.getByRole('alert').filter({ hasText: /접근|권한/ }).waitFor();
        assert.equal(await revokedCold.getByRole('checkbox').count(), 0, 'an offline restart cannot reopen the revoked account cache');
        await revokedCold.close();
      }
      await todo.getByRole('button', { name: '다시 연결' }).click();
      await todo.waitForFunction(() => window.todoTasks && window.todoTasks !== window.previousTodoFeed);
      if (code === 'permission-denied') {
        await todo.evaluate(items => {
          window.todoTasks(items);
          window.todoCategories([], { fromCache: true, hasPendingWrites: false });
        }, confirmed);
        assert.equal(await todo.getByRole('checkbox').count(), 0, 'both feeds require server confirmation after access loss');
      }
      await sendTodo(confirmed);
      await todo.getByText('동기화됨').waitFor();
      assert(await past.getByRole('checkbox', { name: '오늘 일정 확인 · 2026-11-22' }).isEnabled());
    }
    assert.equal(await todo.evaluate(() => Object.values(localStorage).some(value => value.includes('저장하면 안 되는 본문'))), false);
    const cold = await openTodo(account, 'transport');
    await cold.getByText('마지막으로 확인한 목록을 표시합니다.').waitFor();
    assert(await cold.getByRole('checkbox', { name: '오늘 일정 확인' }).isDisabled());
    const other = await openTodo('isolated-b', 'auth');
    await other.getByText('이 계정에서 확인한 목록이 없습니다.', { exact: false }).waitFor();
    assert.equal(await other.getByText('오늘 일정 확인').count(), 0);
    await sendTodo([]);
    await todo.getByRole('region', { name: '오늘 일정' }).getByText('표시할 할 일이 없습니다.').waitFor();
    const empty = await openTodo(account, 'transport');
    await empty.getByText('마지막으로 확인한 목록은 비어 있습니다.').waitFor();
    const webTodo = await open();
    await render(webTodo, 'todo-page');
    await webTodo.getByText('Windows 앱에서 열어 주세요').waitFor();
    assert.equal(await webTodo.getByText('마지막으로 확인한 목록은 비어 있습니다.').count(), 0);
    console.log('PASS quick Todo transport and auth offline launch, confirmed empty vs unseen cache, account and web isolation, recurring dates, exact completion, midnight and reconnection.');

    assert.deepEqual([...layoutErrors], [], 'visible controls and text must fit their resized window and cells');
    assert.deepEqual(errors, []);
    console.log('PASS Chromium widget resizing, MiraBox keyboard navigation, notes search, detached launch, auto-save, close flush, offline recovery, editor focus and web isolation.');
  } finally { await browser.close(); }
}

const verify = process.argv.includes('--responsive') ? checkResponsiveWidgets : main;
verify().catch(error => { console.error(error); process.exitCode = 1; });
