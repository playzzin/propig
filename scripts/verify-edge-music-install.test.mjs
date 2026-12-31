import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import { readFileSync } from 'node:fs';
import test from 'node:test';
import { fileURLToPath } from 'node:url';
import { matches, verify } from './verify-edge-music-install.mjs';

for (const [name, slot] of [['widget/player.js', '__WIDGET_KEY__'], ['extension/worker.js', '__PLAYER_KEY__']]) {
  test(name + ' skips the substitution and checks everything around it', () => {
    const source = readFileSync(new URL('../apps/xeneon-edge/music/' + name, import.meta.url), 'utf8');
    for (const newline of ['\n', '\r\n', 'mixed']) {
      const template = Buffer.from(source.replace(/\r?\n/g, '\n'));
      const text = template.toString();
      const copy = Buffer.from(newline === 'mixed' ? text.replace('\n', '\r\n') : text.replaceAll('\n', newline));
      const start = copy.indexOf(slot);
      const data = Buffer.concat([copy.subarray(0, start), Buffer.alloc(64, 42), copy.subarray(start + slot.length)]);
      const check = bytes => matches(name, template, bytes.length, (offset, length) => {
        assert.ok(offset + length <= start || offset >= start + 64, 'protected range read');
        return bytes.subarray(offset, offset + length);
      });
      assert.equal(check(data), true);
      for (const i of [0, start - 1, start + 64, data.length - 1]) {
        const changed = Buffer.from(data);
        changed[i] ^= 1;
        assert.equal(check(changed), false);
      }
      assert.equal(check(data.subarray(0, -1)), false);
      assert.equal(matches(name, Buffer.from('absent'), 1, () => assert.fail()), false);
    }
  });
}

test('only known files are checked, including the copied keyboard and both players', () => {
  const targets = [];
  const result = verify(name => name, 'app', 'live', (folder, path, name, source) => {
    targets.push([folder, path, name, source]);
    return true;
  });
  assert.deepEqual(result, { ok: true, lines: ['app 40/40', 'keyboard 1/1', 'iCUE 16/16'] });
  assert.equal(targets.length, 57);
  assert.equal(new Set(targets.map(([folder, path]) => folder + '/' + path)).size, 57);
  assert.ok(targets.every(([, path, name, source]) => !/pair\.json/i.test(path + name) && name === source));
  assert.equal(targets.filter(([, , name]) => name === 'widget/player.js').length, 2);
  assert.ok(targets.some(([, path, name]) => path === 'extension/keyboard.js' && name === 'widget/keyboard.js'));
});

test('a mixed line ending is accepted, but an extra CR or an altered byte is not', () => {
  const css = Buffer.from('one\ntwo\n');
  const check = text => matches('widget/albums.css', css, text.length, () => Buffer.from(text));
  assert.equal(check('one\r\ntwo\n'), true);
  assert.equal(check('one\r\r\ntwo\n'), false);
  assert.equal(check('one\r\ntxo\n'), false);
});

test('failures include neither source text, raw errors nor installation paths', () => {
  const privateValue = 'must-not-appear';
  const result = verify(name => {
    if (name === 'extension/worker.js') throw new Error(privateValue);
    return privateValue;
  }, privateValue, privateValue, (_, path) => path !== 'player.js');
  assert.deepEqual(result, { ok: false, lines: [
    'app extension/worker.js unavailable', 'app 39/40', 'keyboard 1/1', 'iCUE player.js mismatch', 'iCUE 15/16',
  ] });
});

test('invalid arguments are rejected before opening the installation and not echoed', () => {
  const cli = fileURLToPath(new URL('./verify-edge-music-install.mjs', import.meta.url));
  const value = 'a'.repeat(64);
  const result = spawnSync(process.execPath, [cli, value], { encoding: 'utf8', windowsHide: true });
  assert.equal(result.status, 2);
  assert.equal(result.stdout, '');
  assert.ok(!result.stderr.includes(value));
});
