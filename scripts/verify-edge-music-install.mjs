// Local QA only. No recursive reads, no installed script execution and no raw diffs.
import { execFileSync } from 'node:child_process';
import { closeSync, fstatSync, lstatSync, openSync, readSync } from 'node:fs';
import { dirname, join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';

const script = fileURLToPath(import.meta.url);
const root = dirname(dirname(script));
const helper = [
  'bridge.mjs', 'bridge-service.mjs', 'covers.mjs', 'edge-window.mjs', 'launcher.mjs',
  'lyrics.mjs', 'profiles.mjs', 'recovery.mjs', 'sleep.mjs', 'startup.js', 'startup.ps1',
];
const extension = [
  'albums.js', 'browse.js', 'catalog.js', 'discover.js', 'edge.js', 'identify.html',
  'identify.js', 'lifecycle.js', 'manifest.json', 'recovery.js', 'surface.js', 'worker.js', 'youtube.js',
];
const widget = [
  'albums.css', 'albums.js', 'collections.css', 'collections.js', 'explore.css', 'explore.js',
  'home.css', 'home.js', 'icon.svg', 'index.html', 'jobs.css', 'keyboard.js', 'manifest.json',
  'player.js', 'translation.json', 'widget.css',
];
const slots = new Map([['extension/worker.js', '__PLAYER_KEY__'], ['widget/player.js', '__WIDGET_KEY__']]);

// Both bundled scripts have a fixed-width substitution. Read *around* that region,
// including the quotes and the rest of the declaration in the comparison.
export function matches(name, template, size, read) {
  const slot = slots.get(name);
  // Latin-1 keeps a one-to-one mapping of bytes even with multibyte Korean text.
  // Windows checkouts can have mixed LF and CRLF within a single file.
  const normalize = bytes => bytes.toString('latin1').replaceAll('\r\n', '\n');
  const expected = normalize(template);
  const min = expected.length + (slot ? 64 - slot.length : 0);
  if (size < min || size > min + expected.split('\n').length - 1) return false;
  if (!slot) return normalize(read(0, size)) === expected;
  const start = expected.indexOf(slot);
  if (start < 1 || start !== expected.lastIndexOf(slot)) return false;
  // Read one complete prefix line at a time so an extra CR can't shift the skip.
  let offset = 0;
  for (const part of expected.slice(0, start).match(/[^\n]*\n|[^\n]+$/g)) {
    const bytes = read(offset, part.length);
    offset += part.length;
    if (part.endsWith('\n') && bytes.at(-1) === 13) {
      if (bytes.toString('latin1') !== part.slice(0, -1) + '\r' || read(offset++, 1)[0] !== 10) return false;
    } else if (bytes.toString('latin1') !== part) return false;
  }
  offset += 64;
  return offset <= size && normalize(read(offset, size - offset)) === expected.slice(start + slot.length);
}

function compare(folder, relative, name, source) {
  const file = join(folder, relative);
  if (!lstatSync(folder).isDirectory() || !lstatSync(dirname(file)).isDirectory() ||
      !lstatSync(file).isFile()) return false;
  const fd = openSync(file, 'r');
  try {
    const info = fstatSync(fd);
    return info.isFile() && info.nlink === 1 && matches(name, source, info.size, (offset, length) => {
      const bytes = Buffer.alloc(length);
      return bytes.subarray(0, readSync(fd, bytes, 0, length, offset));
    });
  } finally {
    closeSync(fd);
  }
}

// All report labels and paths come from the allowlist, never from an error,
// the user's directory listings, the contents being compared or a CLI argument.
export function verify(source, installed, live, check = compare) {
  const lines = [];
  let ok = true;
  function group(label, folder, entries) {
    let count = 0;
    for (const [path, name = path] of entries) {
      let result = 'unavailable';
      try {
        if (check(folder, path, name, source(name))) {
          count++;
          continue;
        }
        result = 'mismatch';
      } catch { /* Never emit raw filesystem or Git errors. */ }
      ok = false;
      lines.push(label + ' ' + path + ' ' + result);
    }
    lines.push(label + ' ' + count + '/' + entries.length);
  }
  group('app', installed, [
    ...helper.map(name => [name]), ...extension.map(name => ['extension/' + name]),
    ...widget.map(name => ['widget/' + name]),
  ]);
  group('keyboard', installed, [['extension/keyboard.js', 'widget/keyboard.js']]);
  group('iCUE', live, widget.map(name => [name, 'widget/' + name]));
  return { ok, lines };
}

function git(...args) {
  return execFileSync('git', args, { cwd: root, windowsHide: true, stdio: ['ignore', 'pipe', 'ignore'] });
}

if (process.argv[1] && resolve(process.argv[1]) === script) {
  try {
    const ref = process.argv[2];
    if (process.argv.length !== 3 || !/^[0-9a-f]{8,40}$/i.test(ref)) throw new Error();
    const commit = git('rev-parse', '--verify', ref + '^{commit}').toString().trim();
    const sources = new Map();
    const report = verify(name => {
      if (!sources.has(name)) sources.set(name, git('show', commit + ':apps/xeneon-edge/music/' + name));
      return sources.get(name);
    }, join(process.env.USERPROFILE, 'XeneonMusic'),
    join(process.env.APPDATA, 'Corsair/CUE5/html_widgets/com/playzzin/edgemusic'));
    console.log(report.lines.join('\n'));
    if (!report.ok) process.exitCode = 1;
  } catch {
    console.error('Cannot verify installation. Specify a local commit ID in this Windows checkout.');
    process.exitCode = 2;
  }
}
