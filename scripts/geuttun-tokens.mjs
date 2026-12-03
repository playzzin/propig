#!/usr/bin/env node
// 그뚠 디자인 토큰 생성기.
//   node scripts/geuttun-tokens.mjs           생성물을 다시 쓴다.
//   node scripts/geuttun-tokens.mjs --check   생성물이 원본과 같은지, 대비가 WCAG AA인지 검사한다.
// 새 의존성 없이 node 기본 모듈만 사용한다.
import { readFileSync, writeFileSync, mkdirSync, existsSync, readdirSync } from 'node:fs';
import { dirname, join, relative, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = resolve(dirname(fileURLToPath(import.meta.url)), '..');
const sourcePath = join(root, 'design/tokens/geuttun.tokens.json');
const out = {
  web: join(root, 'src/styles/geuttun'),
  windows: join(root, 'apps/habit-windows/Themes'),
  android: join(root, 'android/app/src/main/res'),
  androidKotlin: join(root, 'android/app/src/main/java/com/propig/app/widget/ui'),
};
const HEADER = '그뚠 디자인 토큰에서 생성됨. 직접 고치지 말고 design/tokens/geuttun.tokens.json을 고친 뒤 npm run build:tokens를 실행한다.';

// ---------- 공통 도구 ----------

const kebab = (s) => String(s).replace(/([a-z0-9])([A-Z])/g, '$1-$2').replace(/[._\s]+/g, '-').toLowerCase();
const pascal = (s) => String(s).split(/[-_.\s]+/).filter(Boolean).map((p) => p[0].toUpperCase() + p.slice(1)).join('');
const snake = (s) => kebab(s).replace(/-/g, '_');
const xmlEscape = (s) => String(s).replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;').replace(/"/g, '&quot;');

function parseColor(hex) {
  const m = /^#([0-9a-f]{6})([0-9a-f]{2})?$/i.exec(hex);
  if (!m) throw new Error(`색 형식은 #RRGGBB 또는 #RRGGBBAA여야 한다: ${hex}`);
  const n = parseInt(m[1], 16);
  return { r: (n >> 16) & 255, g: (n >> 8) & 255, b: n & 255, a: m[2] ? parseInt(m[2], 16) / 255 : 1 };
}
const hex2 = (v) => Math.round(Math.max(0, Math.min(255, v))).toString(16).padStart(2, '0').toUpperCase();
function formatColor({ r, g, b, a }) {
  return `#${hex2(r)}${hex2(g)}${hex2(b)}${a >= 1 ? '' : hex2(a * 255)}`;
}
// WPF와 Android는 #AARRGGBB 순서를 쓴다.
function argb(hex) {
  const c = parseColor(hex);
  return c.a >= 1 ? `#FF${hex.slice(1, 7).toUpperCase()}` : `#${hex2(c.a * 255)}${hex.slice(1, 7).toUpperCase()}`;
}
function cssColor(hex) {
  const c = parseColor(hex);
  if (c.a >= 1) return hex.toLowerCase();
  return `rgb(${c.r} ${c.g} ${c.b} / ${+c.a.toFixed(3)})`;
}
function composite(fg, bg) {
  const a = fg.a;
  return { r: fg.r * a + bg.r * (1 - a), g: fg.g * a + bg.g * (1 - a), b: fg.b * a + bg.b * (1 - a), a: 1 };
}
function mix(aHex, bHex, weight) {
  const a = parseColor(aHex);
  const b = parseColor(bHex);
  return formatColor({ r: a.r * weight + b.r * (1 - weight), g: a.g * weight + b.g * (1 - weight), b: a.b * weight + b.b * (1 - weight), a: 1 });
}
function luminance({ r, g, b }) {
  const lin = (v) => {
    const c = v / 255;
    return c <= 0.03928 ? c / 12.92 : ((c + 0.055) / 1.055) ** 2.4;
  };
  return 0.2126 * lin(r) + 0.7152 * lin(g) + 0.0722 * lin(b);
}
function contrastRatio(fgHex, bgHex, baseHex) {
  const base = parseColor(baseHex);
  const bg = composite(parseColor(bgHex), base);
  const fg = composite(parseColor(fgHex), bg);
  const [l1, l2] = [luminance(fg), luminance(bg)].sort((x, y) => y - x);
  return (l1 + 0.05) / (l2 + 0.05);
}

// ---------- 원본 해석 ----------

const source = JSON.parse(readFileSync(sourcePath, 'utf8'));
const { base, themes, accents, accentMix, chromeDefaults, contrast } = source;
const chromeKeys = Object.keys(chromeDefaults).filter((k) => k !== 'description');
const themeIds = Object.keys(themes);
if (!themes[source.defaultTheme]) throw new Error(`defaultTheme ${source.defaultTheme}이 themes에 없다.`);

function resolveTheme(id) {
  const theme = themes[id];
  const color = { ...theme.color };
  const scalarColors = Object.keys(themes[source.defaultTheme].color).filter((k) => k !== 'chart');
  for (const key of scalarColors) {
    if (!color[key]) throw new Error(`${id}.color.${key}가 비어 있다.`);
    parseColor(color[key]);
  }
  for (const key of Object.keys(color)) {
    if (key !== 'chart' && !scalarColors.includes(key)) throw new Error(`${id}.color.${key}는 기본 테마에 없는 키다.`);
  }
  if (!Array.isArray(color.chart) || color.chart.length !== themes[source.defaultTheme].color.chart.length) {
    throw new Error(`${id}.color.chart의 개수가 기본 테마와 다르다.`);
  }
  color.chart.forEach(parseColor);
  const chrome = {};
  for (const key of Object.keys(theme.chrome ?? {})) {
    if (!chromeKeys.includes(key)) throw new Error(`${id}.chrome.${key}는 chromeDefaults에 없는 키다.`);
  }
  for (const key of chromeKeys) {
    const raw = theme.chrome?.[key] ?? chromeDefaults[key];
    const ref = /^\{(\w+)\}$/.exec(raw);
    chrome[key] = ref ? color[ref[1]] : raw;
    if (!chrome[key]) throw new Error(`${id}.chrome.${key}의 참조 ${raw}를 찾지 못했다.`);
    parseColor(chrome[key]);
  }
  for (const part of ['surface', 'edge', 'edgeActive']) {
    if (theme.glass[part].length !== theme.glass[`${part}Stops`].length) throw new Error(`${id}.glass.${part} 개수 불일치`);
    theme.glass[part].forEach(parseColor);
  }
  return { id, ...theme, color, chrome };
}
const resolved = Object.fromEntries(themeIds.map((id) => [id, resolveTheme(id)]));

function lookup(theme, path) {
  if (path.startsWith('chrome.')) return theme.chrome[path.slice(7)];
  const glass = /^glass\.(\w+)\.(\d+)$/.exec(path);
  if (glass) return theme.glass[glass[1]][Number(glass[2])];
  const value = theme.color[path];
  if (!value) throw new Error(`대비 쌍의 ${path}를 찾지 못했다.`);
  return value;
}

// 강조색을 덮어쓸 때의 파생 값. 대비 검사와 이후 단계의 런타임 계산이 같은 식을 쓴다.
function accentVariant(theme, accent) {
  const color = { ...theme.color, accent: accent.accent, onAccent: accent.onAccent };
  // Windows draws focus outlines in the accent once an accent preset is chosen.
  const chrome = { ...theme.chrome, focusRing: accent.accent };
  for (const [path, rule] of Object.entries(accentMix)) {
    if (path === 'description') continue;
    const value = mix(accent.accent, lookup(theme, rule.with), rule.weight);
    if (path.startsWith('chrome.')) chrome[path.slice(7)] = value;
    else color[path] = value;
  }
  return { ...theme, color, chrome };
}

// ---------- 대비 검사 ----------

function checkContrast() {
  const failures = [];
  const rows = [];
  for (const theme of Object.values(resolved)) {
    for (const [kind, min] of [['text', 4.5], ['ui', 3]]) {
      for (const [fg, bg] of contrast[kind]) {
        const ratio = contrastRatio(lookup(theme, fg), lookup(theme, bg), theme.color.background);
        rows.push({ theme: theme.id, pair: `${fg} / ${bg}`, ratio, min });
        if (ratio < min) failures.push(`${theme.id}: ${fg} / ${bg} = ${ratio.toFixed(2)} (< ${min})`);
      }
    }
  }
  // 강조색 프리셋은 테마마다 contrast.accent의 모든 쌍(WPF가 실제로 그리는 선택 표면·포커스
  // 윤곽·유리 표면 포함)을 통과한 조합만 허용한다. 이 목록이 manifest themes[].accents의 정본이다.
  const accentPairs = [...contrast.accent.text.map((p) => [...p, 4.5]), ...contrast.accent.ui.map((p) => [...p, 3])];
  const allowedAccents = {};
  const rejectedAccents = [];
  for (const theme of Object.values(resolved)) {
    allowedAccents[theme.id] = [];
    for (const [name, accent] of Object.entries(accents)) {
      const variant = accentVariant(theme, accent);
      const failing = accentPairs
        .map(([fg, bg, min]) => ({ fg, bg, min, ratio: contrastRatio(lookup(variant, fg), lookup(variant, bg), variant.color.background) }))
        .filter((pair) => pair.ratio < pair.min);
      if (failing.length === 0) allowedAccents[theme.id].push(name);
      else rejectedAccents.push(`${theme.id}+${name}: ${failing.map((f) => `${f.fg} / ${f.bg} ${f.ratio.toFixed(2)}`).join(', ')}`);
    }
    if (allowedAccents[theme.id].length < 2) failures.push(`${theme.id}: AA를 통과한 강조색 프리셋이 2개 미만이다.`);
  }
  return { failures, rows, allowedAccents, rejectedAccents };
}

// ---------- 웹 CSS ----------

const px = (v) => (v === 0 ? '0' : `${v}px`);
const fontStack = (list) => list.map((f) => (/^[\w-]+$/.test(f) && !/\s/.test(f) ? f : `'${f}'`)).join(', ');
const bezier = (p) => `cubic-bezier(${p.join(', ')})`;
const shadowCss = (layers) => {
  const visible = layers.filter((l) => parseColor(l.color).a > 0 && (l.blur > 0 || l.y !== 0));
  return visible.length ? visible.map((l) => `${l.x ?? 0}px ${l.y}px ${l.blur}px ${l.spread ?? 0}px ${cssColor(l.color)}`).join(', ') : 'none';
};

function webBase(allowedAccents) {
  const lines = [`/* ${HEADER} */`, '/* 테마와 상관없는 값. [data-geuttun-theme]을 붙인 요소 안에서만 쓰인다. */', ':where([data-geuttun-theme]) {'];
  lines.push(`  --gt-font-sans: ${fontStack(base.font.family.sans.web)};`);
  lines.push(`  --gt-font-mono: ${fontStack(base.font.family.mono.web)};`);
  for (const [k, v] of Object.entries(base.font.size)) lines.push(`  --gt-font-size-${k}: ${px(v)};`);
  for (const [k, v] of Object.entries(base.font.weight)) lines.push(`  --gt-font-weight-${k}: ${v};`);
  for (const [k, v] of Object.entries(base.font.lineHeight)) lines.push(`  --gt-line-height-${k}: ${v};`);
  for (const [k, v] of Object.entries(base.space)) lines.push(`  --gt-space-${k}: ${px(v)};`);
  for (const [k, v] of Object.entries(base.radius)) lines.push(`  --gt-radius-${k}: ${px(v)};`);
  for (const [k, v] of Object.entries(base.motion.duration)) lines.push(`  --gt-duration-${k}: ${v}ms;`);
  for (const [k, v] of Object.entries(base.motion.easing)) lines.push(`  --gt-ease-${k}: ${bezier(v)};`);
  for (const [part, values] of Object.entries(base.widget)) {
    if (typeof values === 'number') lines.push(`  --gt-widget-${kebab(part)}: ${px(values)};`);
    else for (const [k, v] of Object.entries(values)) lines.push(`  --gt-widget-${part}-${kebab(k)}: ${px(v)};`);
  }
  lines.push('}', '');
  const reduced = Object.entries(base.motion.reduced.duration).map(([k, v]) => `  --gt-duration-${k}: ${v}ms;`);
  lines.push('/* 동작 줄이기: OS 설정 또는 data-geuttun-motion="reduce" */');
  lines.push('@media (prefers-reduced-motion: reduce) {', '  :where([data-geuttun-theme]) {', ...reduced.map((l) => `  ${l}`), '  }', '}');
  lines.push(':where([data-geuttun-theme][data-geuttun-motion="reduce"]) {', ...reduced, '}', '');
  lines.push('/* 강조색 덮어쓰기: data-geuttun-accent="<프리셋>" 또는 data-geuttun-accent="custom" + style="--gt-accent-custom: #RRGGBB; --gt-on-accent-custom: #RRGGBB" */');
  lines.push('[data-geuttun-theme][data-geuttun-accent] {');
  for (const [path, rule] of Object.entries(accentMix)) {
    if (path === 'description') continue;
    const name = path.startsWith('chrome.') ? `--gt-chrome-${kebab(path.slice(7))}` : `--gt-color-${kebab(path)}`;
    const withVar = rule.with.startsWith('chrome.') ? `--gt-chrome-${kebab(rule.with.slice(7))}` : `--gt-color-${kebab(rule.with)}`;
    lines.push(`  ${name}: color-mix(in srgb, var(--gt-color-accent) ${Math.round(rule.weight * 100)}%, var(${withVar}));`);
  }
  lines.push('}', '');
  for (const [themeId, names] of Object.entries(allowedAccents)) {
    for (const name of names) {
      const a = accents[name];
      lines.push(`[data-geuttun-theme="${themeId}"][data-geuttun-accent="${name}"] { --gt-accent-custom: ${cssColor(a.accent)}; --gt-on-accent-custom: ${cssColor(a.onAccent)}; }`);
    }
  }
  return lines.join('\n') + '\n';
}

function webTheme(theme) {
  const lines = [`/* ${HEADER} */`, `/* ${theme.label}: ${theme.description} */`, `[data-geuttun-theme="${theme.id}"] {`, `  color-scheme: ${theme.colorScheme};`];
  for (const [k, v] of Object.entries(theme.color)) {
    if (k === 'chart') continue;
    if (k === 'accent') lines.push(`  --gt-color-accent: var(--gt-accent-custom, ${cssColor(v)});`);
    else if (k === 'onAccent') lines.push(`  --gt-color-on-accent: var(--gt-on-accent-custom, ${cssColor(v)});`);
    else lines.push(`  --gt-color-${kebab(k)}: ${cssColor(v)};`);
  }
  theme.color.chart.forEach((v, i) => lines.push(`  --gt-chart-${i + 1}: ${cssColor(v)};`));
  const g = theme.glass;
  const surface = parseColor(theme.color.surface);
  lines.push(`  --gt-glass-blur: ${px(g.blur)};`);
  lines.push(`  --gt-glass-opacity: ${g.opacity};`);
  lines.push(`  --gt-glass-surface: rgb(${surface.r} ${surface.g} ${surface.b} / ${g.opacity});`);
  const gradient = (colors, stops, angle) => `linear-gradient(${angle}, ${colors.map((c, i) => `${cssColor(c)} ${Math.round(stops[i] * 100)}%`).join(', ')})`;
  lines.push(`  --gt-glass-sheen: ${gradient(g.surface, g.surfaceStops, '180deg')};`);
  lines.push(`  --gt-glass-edge: ${gradient(g.edge, g.edgeStops, '145deg')};`);
  lines.push(`  --gt-glass-edge-active: ${gradient(g.edgeActive, g.edgeActiveStops, '145deg')};`);
  for (const [k, v] of Object.entries(theme.shadow)) lines.push(`  --gt-shadow-${k}: ${shadowCss(v)};`);
  for (const [k, v] of Object.entries(theme.chrome)) lines.push(`  --gt-chrome-${kebab(k)}: ${cssColor(v)};`);
  lines.push('}');
  return lines.join('\n') + '\n';
}

function webManifest(allowedAccents) {
  return JSON.stringify({
    $comment: HEADER,
    defaultTheme: source.defaultTheme,
    themes: Object.values(resolved).map((t) => ({ id: t.id, label: t.label, description: t.description, colorScheme: t.colorScheme, accent: t.color.accent, accents: allowedAccents[t.id] })),
    accents: Object.fromEntries(Object.entries(accents).map(([k, v]) => [k, { label: v.label, accent: v.accent, onAccent: v.onAccent }])),
  }, null, 2) + '\n';
}

// ---------- Windows WPF ----------

const xamlHead = (extra = '') => [
  '<?xml version="1.0" encoding="utf-8"?>',
  `<!-- ${HEADER} -->`,
  '<ResourceDictionary xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"',
  '                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"',
  `                    xmlns:sys="clr-namespace:System;assembly=mscorlib">${extra}`,
];
const seconds = (ms) => {
  const s = ms / 1000;
  return `0:0:${s.toFixed(3).replace(/0+$/, '').replace(/\.$/, '')}`;
};

function wpfBase() {
  const l = xamlHead();
  l.push(`    <FontFamily x:Key="GeuttunFontSans">${xmlEscape(base.font.family.sans.windows.join(', '))}</FontFamily>`);
  l.push(`    <FontFamily x:Key="GeuttunFontMono">${xmlEscape(base.font.family.mono.windows.join(', '))}</FontFamily>`);
  for (const [k, v] of Object.entries(base.font.size)) l.push(`    <sys:Double x:Key="GeuttunFontSize${pascal(k)}">${v}</sys:Double>`);
  const weightName = { 400: 'Normal', 500: 'Medium', 600: 'SemiBold', 700: 'Bold' };
  for (const [k, v] of Object.entries(base.font.weight)) l.push(`    <FontWeight x:Key="GeuttunFontWeight${pascal(k)}">${weightName[v]}</FontWeight>`);
  for (const [k, v] of Object.entries(base.font.lineHeight)) l.push(`    <sys:Double x:Key="GeuttunLineHeight${pascal(k)}">${v}</sys:Double>`);
  for (const [k, v] of Object.entries(base.space)) l.push(`    <sys:Double x:Key="GeuttunSpace${pascal(k)}">${v}</sys:Double>`);
  for (const [k, v] of Object.entries(base.radius)) l.push(`    <CornerRadius x:Key="GeuttunRadius${pascal(k)}">${v}</CornerRadius>`);
  for (const [k, v] of Object.entries(base.motion.duration)) l.push(`    <Duration x:Key="GeuttunDuration${pascal(k)}">${seconds(v)}</Duration>`);
  for (const [k, v] of Object.entries(base.motion.reduced.duration)) l.push(`    <Duration x:Key="GeuttunReducedDuration${pascal(k)}">${seconds(v)}</Duration>`);
  for (const [k, v] of Object.entries(base.motion.easing)) l.push(`    <KeySpline x:Key="GeuttunEase${pascal(k)}" ControlPoint1="${v[0]},${v[1]}" ControlPoint2="${v[2]},${v[3]}" />`);
  for (const [part, values] of Object.entries(base.widget)) {
    if (part === 'radius') l.push(`    <CornerRadius x:Key="GeuttunWidgetRadius">${values}</CornerRadius>`);
    else if (typeof values === 'number') l.push(`    <sys:Double x:Key="GeuttunWidget${pascal(part)}">${values}</sys:Double>`);
    else for (const [k, v] of Object.entries(values)) l.push(`    <sys:Double x:Key="GeuttunWidget${pascal(part)}${pascal(k)}">${v}</sys:Double>`);
  }
  l.push('</ResourceDictionary>');
  return l.join('\n') + '\n';
}

function wpfTheme(theme) {
  const l = xamlHead();
  l.push(`    <!-- ${xmlEscape(theme.label)}: ${xmlEscape(theme.description)} -->`);
  l.push('    <ResourceDictionary.MergedDictionaries>', '        <ResourceDictionary Source="Geuttun.Base.xaml" />', '    </ResourceDictionary.MergedDictionaries>');
  l.push(`    <sys:String x:Key="GeuttunThemeId">${theme.id}</sys:String>`);
  l.push(`    <sys:Boolean x:Key="GeuttunThemeIsDark">${theme.colorScheme === 'dark' ? 'True' : 'False'}</sys:Boolean>`);
  const pair = (name, value) => {
    l.push(`    <Color x:Key="GeuttunColor${name}">${argb(value)}</Color>`);
    l.push(`    <SolidColorBrush x:Key="GeuttunBrush${name}" Color="{StaticResource GeuttunColor${name}}" />`);
  };
  for (const [k, v] of Object.entries(theme.color)) if (k !== 'chart') pair(pascal(k), v);
  theme.color.chart.forEach((v, i) => pair(`Chart${i + 1}`, v));
  for (const [k, v] of Object.entries(theme.chrome)) pair(`Chrome${pascal(k)}`, v);
  const g = theme.glass;
  for (const part of ['surface', 'edge', 'edgeActive']) {
    g[part].forEach((c, i) => l.push(`    <Color x:Key="GeuttunGlass${pascal(part)}${i}">${argb(c)}</Color>`));
    g[`${part}Stops`].forEach((s, i) => l.push(`    <sys:Double x:Key="GeuttunGlass${pascal(part)}Stop${i}">${s}</sys:Double>`));
  }
  l.push(`    <sys:Double x:Key="GeuttunGlassBlur">${g.blur}</sys:Double>`);
  l.push(`    <sys:Double x:Key="GeuttunGlassOpacity">${g.opacity}</sys:Double>`);
  for (const [k, layers] of Object.entries(theme.shadow)) {
    const s = layers[0];
    const c = parseColor(s.color);
    l.push(`    <Color x:Key="GeuttunShadow${pascal(k)}Color">${argb(formatColor({ ...c, a: 1 }))}</Color>`);
    l.push(`    <sys:Double x:Key="GeuttunShadow${pascal(k)}Opacity">${+c.a.toFixed(3)}</sys:Double>`);
    l.push(`    <sys:Double x:Key="GeuttunShadow${pascal(k)}Blur">${s.blur}</sys:Double>`);
    l.push(`    <sys:Double x:Key="GeuttunShadow${pascal(k)}Depth">${s.y}</sys:Double>`);
  }
  l.push('</ResourceDictionary>');
  return l.join('\n') + '\n';
}

// ---------- Android ----------

function androidTokens() {
  const l = ['<?xml version="1.0" encoding="utf-8"?>', `<!-- ${HEADER} -->`, '<resources>'];
  for (const theme of Object.values(resolved)) {
    const p = `geuttun_${snake(theme.id)}`;
    l.push(`    <!-- ${xmlEscape(theme.label)} -->`);
    for (const [k, v] of Object.entries(theme.color)) if (k !== 'chart') l.push(`    <color name="${p}_${snake(k)}">${argb(v)}</color>`);
    theme.color.chart.forEach((v, i) => l.push(`    <color name="${p}_chart_${i + 1}">${argb(v)}</color>`));
    for (const [k, v] of Object.entries(theme.chrome)) l.push(`    <color name="${p}_chrome_${snake(k)}">${argb(v)}</color>`);
    const surface = parseColor(theme.color.surface);
    l.push(`    <color name="${p}_glass_surface">${argb(formatColor({ ...surface, a: theme.glass.opacity }))}</color>`);
  }
  for (const [k, v] of Object.entries(base.font.size)) l.push(`    <dimen name="geuttun_font_size_${snake(k)}">${v}sp</dimen>`);
  for (const [k, v] of Object.entries(base.space)) l.push(`    <dimen name="geuttun_space_${snake(k)}">${v}dp</dimen>`);
  for (const [k, v] of Object.entries(base.radius)) l.push(`    <dimen name="geuttun_radius_${snake(k)}">${v}dp</dimen>`);
  for (const [part, values] of Object.entries(base.widget)) {
    if (typeof values === 'number') l.push(`    <dimen name="geuttun_widget_${snake(part)}">${values}dp</dimen>`);
    else for (const [k, v] of Object.entries(values)) l.push(`    <dimen name="geuttun_widget_${snake(part)}_${snake(k)}">${v}dp</dimen>`);
  }
  for (const [k, v] of Object.entries(base.motion.duration)) l.push(`    <integer name="geuttun_duration_${snake(k)}">${v}</integer>`);
  for (const [k, v] of Object.entries(base.motion.reduced.duration)) l.push(`    <integer name="geuttun_reduced_duration_${snake(k)}">${v}</integer>`);
  l.push('</resources>');
  return l.join('\n') + '\n';
}

// 낮에는 paper, 밤에는 기본 어두운 테마를 별칭으로 가리킨다. Glance 위젯은 geuttun_color_*만 쓰면 된다.
function androidAliases(themeId, mode) {
  const theme = resolved[themeId];
  const p = `geuttun_${snake(themeId)}`;
  const l = ['<?xml version="1.0" encoding="utf-8"?>', `<!-- ${HEADER} -->`, `<!-- ${mode}: ${xmlEscape(theme.label)} -->`, '<resources>'];
  for (const k of Object.keys(theme.color)) if (k !== 'chart') l.push(`    <color name="geuttun_color_${snake(k)}">@color/${p}_${snake(k)}</color>`);
  theme.color.chart.forEach((_, i) => l.push(`    <color name="geuttun_color_chart_${i + 1}">@color/${p}_chart_${i + 1}</color>`));
  for (const k of Object.keys(theme.chrome)) l.push(`    <color name="geuttun_color_chrome_${snake(k)}">@color/${p}_chrome_${snake(k)}</color>`);
  l.push(`    <color name="geuttun_color_glass_surface">@color/${p}_glass_surface</color>`);
  l.push('</resources>');
  return l.join('\n') + '\n';
}

// 그뚠앱 위젯이 원격 테마(4단계)를 그릴 때 쓰는 표. 테마마다 위젯이 쓰는 색과, 대비 검사를 통과한
// 강조색만의 파생 값(accentVariant와 같은 식)을 담는다. Kotlin은 이 표만 보고 manifest 허용 목록을 따른다.
const ANDROID_WIDGET_COLORS = ['surface', 'surfaceRaised', 'text', 'textSecondary', 'accent', 'onAccent', 'accentSoft', 'borderStrong', 'danger', 'warning', 'info',
  'statusApplied', 'statusPending', 'statusAttention', 'statusError'];
function androidKotlinTokens(allowedAccents) {
  const hex = (value) => `0x${argb(value).slice(1)}.toInt()`;
  const colors = (color) => ANDROID_WIDGET_COLORS.map((k) => `${k} = ${hex(color[k])}`).join(', ');
  const l = [`// ${HEADER}`, 'package com.propig.app.widget.ui', '', '/** Colours a widget draws for one 그뚠 theme (ARGB). */',
    'data class GeuttunThemeColors(',
    ...ANDROID_WIDGET_COLORS.map((k) => `    val ${k}: Int,`), ')', '',
    '/** One theme: its colours, and each allowed accent preset already mixed into them. */',
    'data class GeuttunThemeTokens(val id: String, val dark: Boolean, val colors: GeuttunThemeColors, val accents: Map<String, GeuttunThemeColors>)', '',
    'object GeuttunTokens {', `    const val DEFAULT_THEME = "${source.defaultTheme}"`, '', '    val themes: Map<String, GeuttunThemeTokens> = mapOf('];
  for (const theme of Object.values(resolved)) {
    l.push(`        "${theme.id}" to GeuttunThemeTokens("${theme.id}", ${theme.colorScheme === 'dark'}, GeuttunThemeColors(${colors(theme.color)}), mapOf(`);
    for (const name of allowedAccents[theme.id]) l.push(`            "${name}" to GeuttunThemeColors(${colors(accentVariant(theme, accents[name]).color)}),`);
    l.push('        )),');
  }
  l.push('    )', '', '    /** Every accent preset ID the manifest knows (allowed by at least one theme or not). */',
    `    val accentIds: Set<String> = setOf(${Object.keys(accents).map((a) => `"${a}"`).join(', ')})`, '}');
  return l.join('\n') + '\n';
}

// ---------- 실행 ----------

const contrastResult = checkContrast();
const files = new Map();
files.set(join(out.web, 'base.css'), webBase(contrastResult.allowedAccents));
for (const t of Object.values(resolved)) files.set(join(out.web, `theme-${t.id}.css`), webTheme(t));
files.set(join(out.web, 'manifest.json'), webManifest(contrastResult.allowedAccents));
files.set(join(out.windows, 'Geuttun.Base.xaml'), wpfBase());
for (const t of Object.values(resolved)) files.set(join(out.windows, `Geuttun.${pascal(t.id)}.xaml`), wpfTheme(t));
files.set(join(out.android, 'values/geuttun_tokens.xml'), androidTokens());
files.set(join(out.android, 'values/geuttun_colors.xml'), androidAliases('paper', '낮'));
files.set(join(out.android, 'values-night/geuttun_colors.xml'), androidAliases(source.defaultTheme, '밤'));
files.set(join(out.androidKotlin, 'GeuttunTokens.kt'), androidKotlinTokens(contrastResult.allowedAccents));

const check = process.argv.includes('--check');
const rel = (p) => relative(root, p).replace(/\\/g, '/');
const normalize = (s) => s.replace(/\r\n/g, '\n');

if (process.argv.includes('--report')) {
  for (const r of contrastResult.rows) console.log(`${r.ratio >= r.min ? 'PASS' : 'FAIL'} ${r.theme.padEnd(10)} ${r.pair.padEnd(44)} ${r.ratio.toFixed(2)}`);
  for (const [id, list] of Object.entries(contrastResult.allowedAccents)) console.log(`accents ${id}: ${list.join(', ')}`);
  for (const line of contrastResult.rejectedAccents) console.log(`excluded ${line}`);
}

// docs/geuttun-design-rules.md의 대비 표. 표를 고칠 때는 손으로 쓰지 않고 이 출력으로 바꾼다.
if (process.argv.includes('--markdown')) {
  const ratio = (theme, fg, bg) => contrastRatio(lookup(theme, fg), lookup(theme, bg), theme.color.background).toFixed(2);
  const themesList = Object.values(resolved);
  const basePairs = [
    ['보조 글자', 'textSecondary', 'surface', 4.5], ['보조 글자', 'textSecondary', 'surfaceRaised', 4.5],
    ['흐린 글자', 'textMuted', 'surface', 4.5], ['흐린 글자', 'textMuted', 'surfaceRaised', 4.5],
    ...['Applied', 'Pending', 'Attention', 'Error'].flatMap((s) => [
      [`상태 글자`, `status${s}`, 'surface', 4.5], [`상태 칩`, `status${s}`, `status${s}Soft`, 4.5]]),
    ['포커스 외곽선', 'chrome.focusRing', 'surface', 3], ['윤곽 버튼 테두리', 'borderStrong', 'surface', 3],
  ];
  const out = ['| 용도 | 글자 / 배경 | 기준 | ' + themesList.map((t) => t.id).join(' | ') + ' |', '| --- | --- | --- |' + themesList.map(() => ' ---: |').join('')];
  for (const [label, fg, bg, min] of basePairs) out.push(`| ${label} | \`${fg}\` / \`${bg}\` | ${min}:1 | ${themesList.map((t) => ratio(t, fg, bg)).join(' | ')} |`);
  out.push('', '| 테마 + 강조색 | 주요 버튼 `onAccent`/`accent` | 켜짐 글자 `accent`/`surface` | 선택 행 글자 `text`/`rowSelected` | 선택 보조 글자 `textSecondary`/`choiceSelected` | 선택 행 위 상태 글자(최저) | 포커스 `focusRing`/`surface` |',
    '| --- | ---: | ---: | ---: | ---: | ---: | ---: |');
  const statuses = ['statusApplied', 'statusPending', 'statusAttention', 'statusError'];
  for (const theme of themesList) {
    const variants = [['기본', theme], ...contrastResult.allowedAccents[theme.id].map((name) => [name, accentVariant(theme, accents[name])])];
    for (const [name, v] of variants) {
      const status = Math.min(...statuses.map((s) => Number(ratio(v, s, 'chrome.rowSelected')))).toFixed(2);
      out.push(`| ${theme.id} + ${name} | ${ratio(v, 'onAccent', 'accent')} | ${ratio(v, 'accent', 'surface')} | ${ratio(v, 'text', 'chrome.rowSelected')} | ${ratio(v, 'textSecondary', 'chrome.choiceSelected')} | ${status} | ${ratio(v, 'chrome.focusRing', 'surface')} |`);
    }
  }
  console.log(out.join('\n'));
  process.exit(0);
}

let failed = false;
if (contrastResult.failures.length) {
  failed = true;
  console.error('대비 검사 실패 (WCAG AA):');
  for (const f of contrastResult.failures) console.error(`  - ${f}`);
}

if (check) {
  const stale = [];
  for (const [path, content] of files) {
    if (!existsSync(path) || normalize(readFileSync(path, 'utf8')) !== content) stale.push(rel(path));
  }
  // 원본에서 사라진 테마의 생성물이 남아 있지 않은지 본다.
  const expected = new Set([...files.keys()].map(rel));
  for (const [dir, pattern] of [[out.web, /^(theme-.+\.css|base\.css|manifest\.json)$/], [out.windows, /^Geuttun\..+\.xaml$/]]) {
    if (!existsSync(dir)) continue;
    for (const name of readdirSync(dir)) if (pattern.test(name) && !expected.has(rel(join(dir, name)))) stale.push(`${rel(join(dir, name))} (원본에 없음)`);
  }
  if (stale.length) {
    failed = true;
    console.error('생성물이 원본과 다르다. npm run build:tokens를 실행해 다시 만든다:');
    for (const s of stale) console.error(`  - ${s}`);
  }
  if (!failed) console.log(`토큰 검사 통과: 생성물 ${files.size}개 일치, 테마 ${themeIds.length}종 대비 ${contrastResult.rows.length}쌍 AA 통과.`);
} else if (!failed) {
  for (const [path, content] of files) {
    mkdirSync(dirname(path), { recursive: true });
    writeFileSync(path, content);
  }
  console.log(`토큰 생성: ${[...files.keys()].map(rel).join(', ')}`);
}
process.exit(failed ? 1 : 0);
