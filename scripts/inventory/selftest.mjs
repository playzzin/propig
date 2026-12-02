#!/usr/bin/env node
// Regression check for the static/run-time comparison. Needs no emulator:
//
//   node scripts/inventory/selftest.mjs
//
// It runs the real static scan, then compare.mjs against small dump fixtures (paths and field names only):
// - normal-run.json: the 23 user-linked paths of the passing run 46888036510 -> must exit 0.
// - codex-default-database.json: users/{uid}/todoWidgetSync/{id} in `(default)`; the web writes it in `pppp`
//   -> must exit 1 (a different database is not a match).
// - codex-unknown-parent.json: users/{uid}/inventoryCannotMatch/{id}/widgets/{id}; only the last collection
//   name is known -> must exit 1 (no suffix matching).
// Plus a failed check and a missing dump on the normal fixture -> must exit 1.
import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import { copyFileSync, mkdtempSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const here = path.dirname(fileURLToPath(import.meta.url));
const work = mkdtempSync(path.join(tmpdir(), 'inventory-selftest-'));
const results = [];
try {
  const scan = spawnSync(process.execPath, [path.join(here, 'static-paths.mjs')], { encoding: 'utf8', maxBuffer: 64 * 1024 * 1024 });
  assert.equal(scan.status, 0, scan.stderr);
  const staticFile = path.join(work, 'static.json');
  writeFileSync(staticFile, scan.stdout);

  function compare(name, fixture, runs) {
    const dir = path.join(work, name);
    rmSync(dir, { recursive: true, force: true });
    const dumps = path.join(dir, 'dumps');
    spawnSync(process.execPath, ['-e', `require('fs').mkdirSync(${JSON.stringify(dumps)}, { recursive: true })`]);
    if (fixture) copyFileSync(path.join(here, 'fixtures', fixture), path.join(dumps, 'fixture.json'));
    const runsFile = path.join(dir, 'runs.tsv');
    writeFileSync(runsFile, runs);
    return spawnSync(process.execPath, [path.join(here, 'compare.mjs'), dumps, staticFile, runsFile], { encoding: 'utf8' });
  }

  const cases = [
    ['normal run matches every path', 'normal-run.json', 'fixture\t0\t0\t0\tfixture\n', 0, null],
    ['(default) database is not the web pppp path', 'codex-default-database.json', 'fixture\t0\t0\t0\tfixture\n', 1,
      /\(default\):users\/\{uid\}\/todoWidgetSync\/\{id\} was written at run time but the static scan has no matching path/],
    ['unknown parent is not matched by its last collection', 'codex-unknown-parent.json', 'fixture\t0\t0\t0\tfixture\n', 1,
      /pppp:users\/\{uid\}\/inventoryCannotMatch\/\{id\}\/widgets\/\{id\} was written at run time but the static scan has no matching path/],
    ['failed check fails', 'normal-run.json', 'fixture\t7\t0\t0\tfixture\n', 1, /fixture: check exited 7/],
    ['missing dump fails', null, 'fixture\t0\t0\t0\tfixture\n', 1, /fixture: dump file missing/],
  ];
  for (const [label, fixture, runs, expected, message] of cases) {
    const result = compare(label.replace(/\W+/g, '-'), fixture, runs);
    assert.equal(result.status, expected, `${label}: exit ${result.status}\n${result.stderr}`);
    if (message) assert.match(result.stderr, message, `${label}: ${result.stderr}`);
    results.push(`${label}: exit ${result.status}`);
  }
} finally {
  rmSync(work, { recursive: true, force: true });
}
for (const line of results) console.log(`PASS ${line}`);
