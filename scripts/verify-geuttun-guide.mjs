#!/usr/bin/env node
// 그뚠 시작하기 안내(/propig/about)와 관제탑 개요 빈 상태 카드의 구조 검사. 네트워크·Firebase 없이 실제 컴포넌트를
// 서버 렌더링으로 그린다(의존 모듈은 고정값으로 바꾼다).
//
// - 시작하기 5단계가 계정 → 그뚠뎃 → 그뚠앱 → 위젯 추가 → 관제탑 순서다.
// - 스토어 링크는 미게시(null → 자리 표시)와 게시(공개 스토어 주소 → 받기 버튼) 두 상태를 모두 받는다.
//   그래서 게시(점검표 5절)와 되돌리기(4.4절)는 guideContent.ts만 바꾼다. 기존 Windows 테스터(MSIX) 경로는 남아 있다.
// - 도움말 항목(동기화·로그인·목록에서 빼기·요청 상태·클릭 통과·안 보일 때)과 개인정보 절이 있다.
// - 전체 숨김 단축키가 그뚠뎃 WidgetVisibilityHotkey.cs와 같다.
// - 그뚠뎃 위젯 설정이 숨기는 표시 항목(data-widget-part 'mobile'·'features')이 남아 있다.
// - 기기가 없는 로그인 사용자에게만 관제탑 개요가 시작하기 카드(/propig/about#start)를 보여 준다.
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { createRequire } from 'node:module';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import vm from 'node:vm';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const require = createRequire(import.meta.url);
const ts = require('typescript');
const React = require('react');
const { renderToStaticMarkup } = require('react-dom/server');

function load(file, replacements) {
  const filename = path.join(root, file);
  const { outputText } = ts.transpileModule(readFileSync(filename, 'utf8'), {
    fileName: filename,
    compilerOptions: { target: ts.ScriptTarget.ES2022, jsx: ts.JsxEmit.ReactJSX, module: ts.ModuleKind.CommonJS, esModuleInterop: true },
  });
  const exports = {};
  const module = { exports };
  const fixture = id => {
    if (Object.hasOwn(replacements, id)) return replacements[id];
    if (id === 'react' || id === 'react/jsx-runtime') return require(id);
    if (id.endsWith('.module.css')) return new Proxy({}, { get: (_, key) => (typeof key === 'string' && key !== '__esModule' ? key : undefined) });
    if (id.endsWith('.css')) return {};
    if (id === 'lucide-react') return new Proxy({}, { get: (_, key) => () => React.createElement('svg', { 'data-icon': String(key) }) });
    throw new Error(`Unexpected dependency of ${file}: ${id}`);
  };
  vm.compileFunction(outputText, ['exports', 'require', 'module'], { filename })(exports, fixture, module);
  return module.exports;
}

const NextLink = ({ href, prefetch: _prefetch, children, ...rest }) => React.createElement('a', { href, ...rest }, children);
const link = { __esModule: true, default: NextLink };
const results = [];
const check = (name, fn) => {
  fn();
  results.push(name);
};

// --- Guide --------------------------------------------------------------------------------------
const content = load('src/app/propig/about/guideContent.ts', {});
const control = {
  REQUEST_STATUS_LABELS: new Proxy({}, { get: (_, key) => `status:${String(key)}` }),
  REQUEST_REASON_TEXT: new Proxy({}, { get: (_, key) => `reason:${String(key)}` }),
};
const guideWith = links => load('src/app/propig/about/WidgetGuide.tsx', {
  'next/link': link, '@/lib/geuttunControl': control, './guideContent': { ...content, STORE_LINKS: links },
}).default;
const html = renderToStaticMarkup(React.createElement(guideWith(content.STORE_LINKS)));
const text = html.replace(/<[^>]+>/g, ' ').replace(/\s+/g, ' ');

// STORE_LINKS is either unpublished (null → placeholder) or a public store page (→ link, no placeholder).
// Both states pass, so publishing (checklist 5) and reverting to null (checklist 4.4) each change only
// guideContent.ts. A set link must be the real public page, not a tester or example address.
const STORE_PAGES = {
  play: { store: 'Google Play', pattern: /^https:\/\/play\.google\.com\/store\/apps\/details\?id=com\.propig\.app$/ },
  microsoft: { store: 'Microsoft Store', pattern: /^https:\/\/apps\.microsoft\.com\/detail\/9P80XDSKT26X$/ },
};
const escapeRegExp = value => value.replace(/[.*+?^${}()|[\]\\]/g, '\\$&');
const assertStoreSlot = (markup, key, href) => {
  const { store } = STORE_PAGES[key];
  const placeholder = new RegExp(`data-store-placeholder="${store}"`);
  if (href === null) {
    assert.match(markup, placeholder, `${store}: placeholder while unpublished`);
  } else {
    assert.match(markup, new RegExp(`href="${escapeRegExp(href)}"[^>]*>${store}에서 받기`), `${store}: store button`);
    assert.doesNotMatch(markup, placeholder, `${store}: no placeholder once published`);
  }
};

check('store links are unpublished (placeholder) or the public store page', () => {
  assert.deepEqual(Object.keys(content.STORE_LINKS).sort(), ['microsoft', 'play']);
  for (const [key, href] of Object.entries(content.STORE_LINKS)) {
    if (href !== null) assert.match(href, STORE_PAGES[key].pattern, `STORE_LINKS.${key} is not the public store page`);
    assertStoreSlot(html, key, href);
  }
});

check('both link states render: unpublished, partly published, fully published', () => {
  const play = 'https://play.google.com/store/apps/details?id=com.propig.app';
  const microsoft = 'https://apps.microsoft.com/detail/9P80XDSKT26X';
  for (const links of [{ play: null, microsoft: null }, { play, microsoft: null }, { play, microsoft }]) {
    const markup = renderToStaticMarkup(React.createElement(guideWith(links)));
    for (const [key, href] of Object.entries(links)) assertStoreSlot(markup, key, href);
  }
});

check('existing Windows tester (MSIX) path is kept', () => {
  assert.equal(content.TESTER_LINKS.windows, 'https://apps.microsoft.com/detail/restricted/9P80XDSKT26X');
  assert.ok(html.includes(`href="${content.TESTER_LINKS.windows}"`));
});

check('start steps run account → 그뚠뎃 → 그뚠앱 → widgets → control tower', () => {
  const steps = [...html.matchAll(/<li class="step"[^>]*>.*?<h3>(.*?)<\/h3>/g)].map(match => match[1]);
  assert.deepEqual(steps, ['계정에 로그인하기', 'Windows에 그뚠뎃 설치하기', 'Android에 그뚠앱 설치하기', '기기마다 위젯 추가하기', '관제탑에서 한눈에 관리하기']);
  assert.ok(html.includes('id="start"') && html.includes('id="help"') && html.includes('id="privacy"'));
  assert.ok(html.includes('href="/propig/manage"'));
});

check('help topics are present', () => {
  for (const topic of ['동기화 상태', '로그인이 만료', '목록에서 빼려면', '요청 상태', '클릭 통과', '위젯이 안 보여요']) {
    assert.ok(text.includes(topic), `missing help topic: ${topic}`);
  }
  for (const state of ['pending', 'applying', 'applied', 'rejected', 'expired']) assert.ok(text.includes(`status:${state}`), state);
  for (const reason of ['conflict', 'locked', 'unsupported', 'invalid']) assert.ok(text.includes(`reason:${reason}`), reason);
  for (const heading of ['계정에 동기화되는 것', '이 기기에 남는 것', '보내지 않는 것', '로그아웃하면']) assert.ok(text.includes(heading), heading);
  assert.ok(!text.includes('로그인 토큰은 기기 밖으로'), 'tokens are sent for auth, never described as never leaving');
});

check('hide-all shortcut matches the Windows hotkey', () => {
  const hotkey = readFileSync(path.join(root, 'apps/habit-windows/WidgetVisibilityHotkey.cs'), 'utf8');
  const shortcut = hotkey.match(/Shortcut = "([^"]+)"/)?.[1];
  assert.equal(content.HIDE_ALL_SHORTCUT.join('+'), shortcut);
  assert.ok(text.includes(shortcut));
  const tray = readFileSync(path.join(root, 'apps/habit-windows/WidgetTray.cs'), 'utf8');
  assert.ok(tray.includes('"위젯 편집…"') && text.includes('위젯 편집…'), 'tray item name');
});

check('그뚠뎃 display parts mobile/features are kept', () => {
  const presentation = readFileSync(path.join(root, 'apps/habit-windows/WidgetPresentation.cs'), 'utf8');
  const parts = [...presentation.match(/"guide" => \[(.*)\]/)[1].matchAll(/new\("([^"]+)"/g)].map(match => match[1]);
  for (const part of parts) assert.match(html, new RegExp(`data-widget-part="${part}"`), part);
});

// The same three captures as scripts/verify-geuttun-guide-browser.mjs. 오늘 습관 is retired on Android
// (docs/geuttun-android-widgets.md), so its capture and the six-widget list are gone.
check('example screenshots exist and have alt text', () => {
  const images = [...html.matchAll(/<img src="([^"]+)" alt="([^"]+)"/g)];
  const expected = [
    ['/images/geuttun-guide/android-light-todo-4x2.webp', '오늘 할 일 위젯'],
    ['/images/geuttun-guide/android-dark-summary-4x2.webp', '오늘 요약 위젯'],
    ['/images/geuttun-guide/android-light-memo-4x2.webp', '고정 메모 위젯'],
  ];
  assert.deepEqual(images.map(([, src]) => src), expected.map(([src]) => src));
  images.forEach(([, src, alt], index) => {
    readFileSync(path.join(root, 'public', src));
    assert.ok(alt.length > 10 && alt.startsWith(expected[index][1]), `${src} alt: ${alt}`);
  });
  assert.ok(!html.includes('android-dark-habit'), 'no 오늘 습관 capture');
});

const retiredHabitName = readFileSync(path.join(root, 'android/app/src/main/res/values/strings.xml'), 'utf8')
  .match(/<string name="habit_widget_name">([^<]+)<\/string>/)?.[1];
check('Android widget list matches the four widgets', () => {
  assert.equal(retiredHabitName, '오늘 습관 (제공 종료)');
  assert.ok(text.includes('오늘 할 일, 고정 메모, 오늘 요약, 시계·날씨·달력 4종'), 'four Android widgets');
  assert.doesNotMatch(text, /국내 증시|관심 종목/, 'the guide must not advertise the discontinued widget');
  assert.ok(text.includes('‘오늘 습관’ 위젯은 더 이상 제공되지 않습니다'), 'retired 오늘 습관 note');
  // The picker flag is only a launcher hint (docs/geuttun-android-widgets.md), so the guide must not promise it is gone.
  assert.ok(text.includes(`런처에 따라 ‘${retiredHabitName}’로 남아 보일 수 있으며`), 'launcher hint note uses the Android label');
  assert.ok(!text.includes('버킷리스트'), 'the retired bucket list is not described as a feature');
  assert.ok(!text.includes('6종'), 'no six-widget count');
});

// --- Control tower overview empty state -----------------------------------------------------------
function overview({ uid, devices }) {
  const ready = { state: 'ready', value: devices, fromCache: false };
  const Overview = load('src/app/propig/manage/ManageOverview.tsx', {
    'next/link': link,
    '@/contexts/AuthContext': { useAuth: () => ({ currentUser: uid ? { uid } : null, loading: false }) },
    '@/lib/geuttunControl': {
      countRequests: () => ({ pending: 0, applying: 0, failed: 0 }),
      deviceHealth: () => 'connected',
    },
    '@/lib/geuttunDevices': { deviceName: device => device.reportedName },
    './devices/deviceUi': {
      CachedNote: () => null, LoadingList: () => null, OfflinePanel: () => null, StatePanel: () => null,
      SignedOut: () => React.createElement('p', null, 'signed-out'),
      lastSeenText: () => '', loadErrorText: () => '', useNow: () => 0, useServerTimeout: () => false,
    },
    // The overview counts requests on the retired-widget boundary (manage/retiredWidgets.ts) once copies arrive.
    './retiredWidgets': { shownRequests: (_kind, requests) => requests },
    './useManageData': {
      useDevices: () => ready,
      useDeviceBundles: () => Object.fromEntries(devices.map(device => [device.id, { requests: [], widgets: [] }])),
    },
  }).default;
  return renderToStaticMarkup(React.createElement(Overview));
}

check('signed-in account without devices gets the start card', () => {
  const empty = overview({ uid: 'qa', devices: [] });
  assert.match(empty, /<a [^>]*href="\/propig\/about#start"[^>]*data-overview-empty="start"/);
  assert.ok(empty.includes('첫 기기 연결하기'));
});

check('accounts with devices and signed-out visitors do not', () => {
  const one = overview({ uid: 'qa', devices: [{ id: 'a'.repeat(32), reportedName: 'PC', lastSeenAt: null }] });
  assert.doesNotMatch(one, /data-overview-empty/);
  const signedOut = overview({ uid: null, devices: [] });
  assert.doesNotMatch(signedOut, /data-overview-empty/);
  assert.ok(signedOut.includes('signed-out'));
});

for (const name of results) console.log(`PASS ${name}`);
