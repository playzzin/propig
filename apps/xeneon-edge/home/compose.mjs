// Build the dashboard's embedded resources without reading an installation or browser profile.
import fs from 'node:fs';
import path from 'node:path';
import assert from 'node:assert/strict';

const [out, flavor] = process.argv.slice(2);
if (!out || !['portable', 'local'].includes(flavor)) {
  throw new Error('Usage: node compose.mjs <build-directory> portable|local');
}
const dashboard = path.join(import.meta.dirname, '../dashboard');
const read = (...parts) => fs.readFileSync(path.join(...parts), 'utf8').replace(/^\uFEFF/, '').replace(/\r\n/g, '\n');
const local = flavor === 'local';
const profile = local ? JSON.parse(read(dashboard, '.local', 'profile.json')) : {
  city: '서울', latitude: '37.5665', longitude: '126.9780', cache: 'seoul', taskProject: '',
};

// All substituted strings land in C# literals or inline JS. Don't accept markup or escapes.
function valid(value, pattern) {
  if (typeof value !== 'string' || !pattern.test(value)) throw new Error('Invalid display profile');
}
valid(profile.city, /^[\p{L}0-9 .-]{1,32}$/u);
valid(profile.cache, /^[a-z0-9-]{1,32}$/);
valid(profile.taskProject, local ? /^[a-z][a-z0-9-]{4,28}[a-z0-9]$/ : /^$/);
for (const [value, limit] of [[profile.latitude, 90], [profile.longitude, 180]]) {
  valid(value, /^-?\d{1,3}(\.\d{1,12})?$/);
  if (Math.abs(Number(value)) > limit) throw new Error('Invalid coordinates');
}

const files = new Map();
const location = 'latitude=' + profile.latitude + '&longitude=' + profile.longitude;
files.set('DisplayProfile.g.cs', [
  'namespace XeneonDashboard;',
  'internal static class DisplayProfile',
  '{',
  '    internal const string Location = "' + location + '";',
  '    internal const string CachePrefix = "' + profile.cache + '";',
  '    internal const string TaskProject = "' + profile.taskProject + '";',
  '}', '',
].join('\n'));
let html = read(import.meta.dirname, 'Home.template.html');
for (const asset of ['Panel.css', 'Touch.css', 'Panel.html', 'Keyboard.js', 'Today.js']) {
  const tag = '{{' + asset + '}}';
  assert.equal(html.split(tag).length, 2, 'Missing or repeated asset: ' + asset);
  html = html.replace(tag, () => read(import.meta.dirname, asset));
}
files.set('Home.html', html.replaceAll('{{city}}', profile.city));
files.set('Extras.html', read(dashboard, 'Extras.html').replaceAll('{{city}}', profile.city));
files.set('Dashboard.html', read(dashboard, 'Dashboard.html').replaceAll('{{siteLabel}}', local ? 'CY 통합현황판' : '로컬 현황판'));
files.set('CyBoard.html', local ? read(dashboard, '.local', 'CyBoard.html') : read(dashboard, 'SiteBoard.html'));
files.set('Album.html', read(dashboard, 'Album.html'));

fs.mkdirSync(out, {recursive: true});
for (const [name, value] of files) {
  const target = path.join(out, name);
  if (!fs.existsSync(target) || fs.readFileSync(target, 'utf8') !== value) {
    fs.writeFileSync(target, value, 'utf8');
  }
}
