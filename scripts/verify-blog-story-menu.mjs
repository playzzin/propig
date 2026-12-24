import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import vm from 'node:vm';
import ts from 'typescript';

// Execute the real menu service and its local dependencies without remote writes.
const modules = new Map();
const storage = new Map();
function load(relative) {
  const filename = path.resolve(relative);
  if (modules.has(filename)) return modules.get(filename);
  const exports = {};
  modules.set(filename, exports);
  const output = ts.transpileModule(fs.readFileSync(filename, 'utf8'), {
    compilerOptions: { target: ts.ScriptTarget.ES2022, module: ts.ModuleKind.CommonJS },
  }).outputText;
  vm.runInNewContext(output, {
    exports,
    console,
    setTimeout,
    clearTimeout,
    window: { localStorage: { getItem: (key) => storage.get(key) ?? null, setItem: (key, value) => storage.set(key, value) } },
    require(id) {
      if (id === 'firebase/firestore') return {};
      if (id === '@/firebase/config') return { auth: { currentUser: null }, db: {} };
      assert.ok(id.startsWith('@/'), `Unexpected dependency: ${id}`);
      return load(`src/${id.slice(2)}.ts`);
    },
  }, { filename });
  return exports;
}

const { menuService } = load('src/services/menuService.ts');
const { MENU_SETTINGS_VERSION } = load('src/constants/menuSettingsContract.ts');
const { MENU_PAGE_OPTIONS } = load('src/constants/menuPages.ts');
const { BLOG_PATHS } = load('src/constants/blogMenu.ts');
const copy = (value) => JSON.parse(JSON.stringify(value));
const outline = (menu) => copy(menu).map((item) => [item.text, item.path, (item.sub ?? []).map((child) => [child.text, child.path])]);
const migrate = (sites, version) => copy(menuService.migrateData(copy(sites), version, false).data);

const expected = [
  ['그뚠스토리', '/blog', [['브랜드소개', '/blog/brand'], ['캐릭터소개', '/blog/characters']]],
  ['그뚠웹툰', '/blog/webtoon', []],
  ['그뚠영상', '/blog/video', []],
];

const defaults = copy(menuService.getDefaultSites());
assert.equal(defaults.blog.name, '그뚠스토리');
assert.deepEqual(outline(defaults.blog.menu), expected);

// A stored v46 menu receives only the new blog entries.
const { sub: _sub, ...plainHome } = defaults.blog.menu[0];
const stored = {
  ...migrate(defaults, MENU_SETTINGS_VERSION),
  blog: { ...defaults.blog, name: '블로그', menu: [{ ...plainHome, text: '블로그 대시보드', type: 'link' }] },
};
const promoted = migrate(stored, 46);
assert.equal(promoted.blog.name, '그뚠스토리');
assert.deepEqual(outline(promoted.blog.menu), expected);
for (const siteId of Object.keys(stored).filter((id) => id !== 'blog')) {
  assert.deepEqual(promoted[siteId], stored[siteId], `${siteId} menu must not change`);
}

// Once saved at the current version, administrator edits and the trash win.
const edited = copy(promoted);
edited.blog.trash = edited.blog.menu.splice(2, 1);
edited.blog.menu[0].sub.pop();
const kept = migrate(edited, MENU_SETTINGS_VERSION);
assert.deepEqual(outline(kept.blog.menu), outline(edited.blog.menu), 'administrator edits must survive');
assert.deepEqual(outline(migrate(edited, 46).blog.menu).map(([text]) => text), ['그뚠스토리', '그뚠웹툰'], 'trashed entries must not return');

// Every blog address opens a real page and can be picked in the menu editor.
for (const pathname of Object.values(BLOG_PATHS)) {
  assert.ok(fs.existsSync(path.join('src/app', pathname, 'page.tsx')), `${pathname} page is missing`);
  assert.ok(MENU_PAGE_OPTIONS.some((option) => option.path === pathname), `${pathname} is not registered`);
}

console.log(`PASS blog story menu contract (version ${MENU_SETTINGS_VERSION})`);
