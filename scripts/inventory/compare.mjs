#!/usr/bin/env node
// Merges emulator dumps (dump-emulator.mjs) with the static scan (static-paths.mjs) into a markdown report.
//
//   node scripts/inventory/compare.mjs <dump-dir> <static.json> <runs.tsv> > report.md
//
// runs.tsv lines: "<label>\t<exit code>\t<script>". Prints no field values.
import { readdirSync, readFileSync } from 'node:fs';
import path from 'node:path';

const [dumpDir, staticFile, runsFile] = process.argv.slice(2);
const dumps = readdirSync(dumpDir).filter(name => name.endsWith('.json')).sort()
  .map(name => JSON.parse(readFileSync(path.join(dumpDir, name), 'utf8')));
const scan = JSON.parse(readFileSync(staticFile, 'utf8'));
const runs = runsFile ? readFileSync(runsFile, 'utf8').trim().split('\n').filter(Boolean).map(line => line.split('\t')) : [];

const shape = template => template.replace(/\{(uid|contains-uid|id|\?)\}/g, '{id}');
const collections = template => template.split('/').filter((_, index) => index % 2 === 0).join('/');

const staticShapes = new Map();
for (const { template, files } of scan.firestore) {
  if (template.startsWith('**/')) continue;
  staticShapes.set(shape(template), files);
  // A collection reference (odd length) also covers its documents.
  if (template.split('/').length % 2 === 1) staticShapes.set(shape(`${template}/{id}`), files);
}
const staticCollections = new Set(scan.firestore.map(({ template }) => collections(template)));

const runtime = new Map();
for (const dump of dumps) {
  for (const doc of dump.linkedDocuments) {
    const key = `${doc.database}:${doc.template}`;
    const entry = runtime.get(key) ?? { database: doc.database, template: doc.template, uidFields: new Set(), fields: new Set(), runs: new Set(), uidInPath: false };
    doc.uidFields.forEach(field => entry.uidFields.add(field));
    doc.fields.forEach(field => entry.fields.add(field));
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
out('| 실행 | 결과 | 문서 수 | 사용자 연결 문서 | 사용자 ID 수 |');
out('| --- | --- | --- | --- | --- |');
for (const [label, code, script] of runs) {
  const dump = dumps.find(item => item.label === label);
  out(`| ${label} (\`${script}\`) | ${code === '0' ? '통과' : `실패(${code})`} | ${dump?.totalDocuments ?? '덤프 없음'} | ${dump?.linkedDocuments.length ?? '—'} | ${dump?.userIdCount ?? '—'} |`);
}
out('');
out('## 실제로 생긴 사용자 연결 경로');
out('');
out('| DB | 경로 | uid 위치 | uid가 든 필드 | 정적 스캔 | 실행 |');
out('| --- | --- | --- | --- | --- | --- |');
const sorted = [...runtime.values()].sort((a, b) => a.template.localeCompare(b.template));
for (const entry of sorted) {
  const found = staticShapes.has(shape(entry.template)) || staticCollections.has(collections(entry.template));
  out(`| ${entry.database} | \`${entry.template}\` | ${entry.uidInPath ? '경로' : '필드'} | ${[...entry.uidFields].map(field => `\`${field}\``).join(', ') || '—'} | ${found ? '있음' : '**없음**'} | ${[...entry.runs].join(', ')} |`);
}
out('');
const runtimeCollections = new Set(sorted.map(entry => collections(entry.template)));
out('## 코드로만 확인 (정적 스캔에는 있고 이번 실행에서는 생기지 않은 경로)');
out('');
out('| 경로 | 파일 |');
out('| --- | --- |');
for (const { template, files } of scan.firestore) {
  if (runtimeCollections.has(collections(template))) continue;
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
out('## Auth');
out('');
const auth = dumps.flatMap(dump => dump.auth.map(account => ({ ...account, label: dump.label })));
out(auth.length ? auth.map(account => `- ${account.label}: 제공자 ${account.providers.join(', ') || '없음'}, 이메일 ${account.hasEmail ? '있음' : '없음'}, 사용자 지정 클레임 ${account.customClaims.join(', ') || '없음'}`).join('\n') : '이번 실행에서 Auth 계정을 만든 검사는 없다(검사는 에뮬레이터의 모의 토큰을 쓴다).');
console.log(lines.join('\n'));
