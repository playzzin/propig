#!/usr/bin/env node
// Merges emulator dumps (dump-emulator.mjs) with the static scan (static-paths.mjs) into a markdown report.
//
//   node scripts/inventory/compare.mjs <dump-dir> <static.json> <runs.tsv> > report.md
//
// runs.tsv lines: "<label>\t<check exit>\t<dump exit>\t<emulators:exec exit>\t<script>".
// Exits non-zero (after printing the report) when a run or its dump failed or is missing, a dump reported a
// problem, or a user-linked path written at run time is not found by the static scan. Prints no field values.
import { existsSync, readdirSync, readFileSync } from 'node:fs';
import path from 'node:path';

const [dumpDir, staticFile, runsFile] = process.argv.slice(2);
const failures = [];
const dumps = existsSync(dumpDir)
  ? readdirSync(dumpDir).filter(name => name.endsWith('.json')).sort().map(name => JSON.parse(readFileSync(path.join(dumpDir, name), 'utf8')))
  : [];
const scan = JSON.parse(readFileSync(staticFile, 'utf8'));
const runs = runsFile && existsSync(runsFile)
  ? readFileSync(runsFile, 'utf8').trim().split('\n').filter(Boolean).map(line => line.split('\t'))
  : [];
if (runs.length === 0) failures.push('no runs recorded');

const shape = template => template.replace(/\{(uid|contains-uid|id|\?)\}/g, '{id}');
const chain = template => template.split('/').filter((_, index) => index % 2 === 0);

// Static entries: { shape, chain, database|null, evidence[] }
const staticEntries = [];
for (const { template, files } of scan.firestore) {
  if (template.startsWith('**/')) continue;
  const full = template.split('/').length % 2 === 1 ? `${template}/{id}` : template;
  staticEntries.push({ template, shape: shape(full), chain: chain(full), database: null, evidence: files });
}
for (const { template, database, evidence } of scan.windows ?? []) {
  staticEntries.push({ template, shape: shape(template), chain: chain(template), database, evidence, windows: true });
}

/** Exact shape match, or a static path built relative to a parent reference (its collection chain is a suffix). */
function staticMatch(database, template) {
  const wanted = shape(template);
  const wantedChain = chain(template);
  const sameDb = entry => entry.database === null || entry.database === database;
  const exact = staticEntries.find(entry => sameDb(entry) && entry.shape === wanted);
  if (exact) return { kind: '같은 경로', entry: exact };
  const suffix = staticEntries.find(entry => sameDb(entry) && entry.chain.length >= 1 && entry.chain.length < wantedChain.length &&
    entry.chain.join('/') === wantedChain.slice(-entry.chain.length).join('/') && entry.chain.length >= (wantedChain.length > 2 ? 1 : 2));
  if (suffix) return { kind: '상위 참조 기준', entry: suffix };
  return null;
}

const runtime = new Map();
for (const dump of dumps) {
  for (const problem of dump.problems ?? []) failures.push(`${dump.label}: ${problem}`);
  for (const doc of dump.linkedDocuments) {
    const key = `${doc.database}:${doc.template}`;
    const entry = runtime.get(key) ?? { database: doc.database, template: doc.template, uidFields: new Set(), runs: new Set(), uidInPath: false };
    doc.uidFields.forEach(field => entry.uidFields.add(field));
    entry.runs.add(dump.label);
    entry.uidInPath ||= doc.uidInPath;
    runtime.set(key, entry);
  }
}

const lines = [];
const out = text => lines.push(text);
out('# 계정 데이터 경로 대조 (에뮬레이터 실행 + 정적 스캔)');
out('');
out('합성 사용자로 기존 에뮬레이터 검사와 서비스 실행을 돌린 뒤 에뮬레이터 데이터를 덤프했다. 값은 기록하지 않고 경로·필드 이름만 적는다.');
out('');
out('## 실행');
out('');
out('| 실행 | 검사 | 덤프 | 에뮬레이터 | 문서 수 | 사용자 연결 문서 |');
out('| --- | --- | --- | --- | --- | --- |');
const mark = code => (code === '0' ? '통과' : `**실패(${code ?? '없음'})**`);
for (const [label, check, dumpStatus, exec, script] of runs) {
  const dump = dumps.find(item => item.label === label);
  out(`| ${label} (\`${script}\`) | ${mark(check)} | ${mark(dumpStatus)} | ${mark(exec)} | ${dump?.totalDocuments ?? '덤프 없음'} | ${dump?.linkedDocuments.length ?? '—'} |`);
  if (check !== '0') failures.push(`${label}: check exited ${check}`);
  if (dumpStatus !== '0') failures.push(`${label}: dump exited ${dumpStatus}`);
  if (exec !== '0') failures.push(`${label}: emulators:exec exited ${exec}`);
  if (!dump) failures.push(`${label}: dump file missing`);
}
out('');
out('## 실제로 생긴 사용자 연결 경로');
out('');
out('| DB | 경로 | uid 위치 | uid가 든 필드 | 정적 스캔 | 실행 |');
out('| --- | --- | --- | --- | --- | --- |');
const sorted = [...runtime.values()].sort((a, b) => a.template.localeCompare(b.template));
for (const entry of sorted) {
  const found = staticMatch(entry.database, entry.template);
  if (!found) failures.push(`${entry.database}:${entry.template} was written at run time but the static scan has no matching path`);
  out(`| ${entry.database} | \`${entry.template}\` | ${entry.uidInPath ? '경로' : '필드'} | ${[...entry.uidFields].map(field => `\`${field}\``).join(', ') || '—'} | ${found ? found.kind : '**없음**'} | ${[...entry.runs].join(', ')} |`);
}
out('');
const seen = new Set(sorted.map(entry => `${entry.database}:${shape(entry.template)}`));
out('## 그뚠뎃(Windows) 경로');
out('');
out('그뚠뎃은 REST 이름을 URL·사용자 루트 속성·컬렉션 상수로 조합한다(`scripts/inventory/windows-paths.mjs`). 같은 DB와 경로의 덤프 기록이 있으면 ‘실행 확인(웹 경로)’이다. 이번 실행은 Windows 앱을 돌리지 않으므로 그뚠뎃 자체의 쓰기는 모두 코드로만 확인한 것이다.');
out('');
out('| DB | 경로 | 근거(파일:줄) | 같은 경로의 덤프 기록 |');
out('| --- | --- | --- | --- |');
for (const entry of scan.windows ?? []) {
  const recorded = seen.has(`${entry.database}:${shape(entry.template)}`);
  out(`| ${entry.database} | \`${entry.template}\` | ${entry.evidence.map(item => `\`${item}\``).join(', ')} | ${recorded ? '있음(웹 경로로 실행 확인)' : '없음(코드로만 확인)'} |`);
}
out('');
const runtimeChains = new Set(sorted.map(entry => chain(entry.template).join('/')));
out('## 코드로만 확인 (정적 스캔에는 있고 이번 실행에서는 생기지 않은 경로)');
out('');
out('| 경로 | 파일 |');
out('| --- | --- |');
for (const { template, files } of scan.firestore) {
  if (runtimeChains.has(chain(template).join('/'))) continue;
  out(`| \`${template}\` | ${files.slice(0, 3).map(file => `\`${file}\``).join(', ')}${files.length > 3 ? ` 외 ${files.length - 3}` : ''} |`);
}
out('');
out('## Storage');
out('');
const storageRuntime = [...new Set(dumps.flatMap(dump => dump.storageLinked))];
out(storageRuntime.length ? `실행에서 생긴 사용자 경로: ${storageRuntime.map(item => `\`${item}\``).join(', ')}` : '이번 실행에서 Storage에 쓴 기능은 없다. 아래는 모두 코드로만 확인한 경로다.');
out('');
out('| 경로 | 파일 |');
out('| --- | --- |');
for (const { template, files } of scan.storage) out(`| \`${template}\` | ${files.slice(0, 3).map(file => `\`${file}\``).join(', ')} |`);
out('');
out('## 판정');
out('');
out(failures.length ? failures.map(item => `- 실패: ${item}`).join('\n') : '- 모든 실행·덤프가 통과했고, 실행에서 생긴 경로는 모두 정적 스캔과 맞는다.');
console.log(lines.join('\n'));
if (failures.length) {
  for (const item of failures) console.error(`FAIL ${item}`);
  process.exitCode = 1;
}
