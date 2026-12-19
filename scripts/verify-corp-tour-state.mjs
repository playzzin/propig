// Browser-free tests of the same reducer, route hand-off and tab-local storage
// used by the interactive tour. No application data or network connection.
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import vm from 'node:vm';
import ts from 'typescript';

function load(name, context) {
  const source = readFileSync(new URL(`../src/components/corp/tour/${name}.ts`, import.meta.url), 'utf8');
  const { outputText } = ts.transpileModule(source, {
    compilerOptions: { target: ts.ScriptTarget.ES2022, module: ts.ModuleKind.CommonJS },
  });
  const exports = {};
  vm.runInNewContext(outputText, { exports, ...context }, { filename: name + '.ts' });
  return exports;
}

const data = load('tourData', {});
const docs = new Map([['untouched', 'keep']]);
const storage = {
  getItem: key => docs.get(key) ?? null,
  setItem: (key, value) => docs.set(key, value),
  removeItem: key => docs.delete(key),
};
const document = { hidden: false };
const instantiate = (sessionStorage = storage) => load('tourState', {
  document, window: { sessionStorage }, require: name => {
    assert.equal(name, './tourData');
    return data;
  },
});
const visit = instantiate();
const state = () => visit.readTour();
const key = visit.storageKey;
const ids = Object.keys(data.titles);
assert.equal(new Set(data.stops.map(stop => stop.path)).size, 11);
assert.equal(ids.length, 22);
assert(ids.every(id => data.isEgg(id)));
assert.equal(data.isEgg('toString'), false);
assert.equal(data.isEgg('01C'), false);
for (const value of [null, 'null', 'false', '{broken', JSON.stringify({ found: {} }), 'x'.repeat(4200)]) {
  assert.equal(visit.parseProgress(value).found.length, 0);
}
const bad = visit.parseProgress(JSON.stringify({
  found: ['01A','01A',null,'99B','constructor','03B',{}],
  clues: ['02A','00B','09B','09B'], coffee: 'anything', secret: 1,
}));
assert.deepEqual([...bad.found], ['01A', '03B']);
assert.deepEqual([...bad.clues], ['09B']);
assert.equal(bad.coffee, 'idle');
assert.equal('secret' in bad, false);

function expect(count, scenes, phase) {
  assert.equal(data.stamps(state().found), count);
  assert.equal(state().found.length, scenes);
  assert.equal(data.ending(state().found), phase);
}
function watch(id, mark) {
  visit.startShort(id, 'not-saved');
  visit.startShort('11B');
  assert.equal(state().active, id);
  visit.stampFrame(id);
  visit.stampFrame(id);
  assert.equal(state().mark, mark);
  visit.closeTour();
  assert.equal(state().paused, false);
  assert(!docs.get(key).includes('not-saved'));
}
expect(0, 0, 0);
let calls = 0;
const leave = visit.subscribe(() => calls++);
visit.rememberClue('01B');
visit.rememberClue('01B');
leave();
visit.startShort('01B');
visit.closeTour();
visit.stampFrame('01B');
assert.equal(calls, 1);
expect(0, 0, 0);
watch('01A', 'stamp');
watch('01A', null);
expect(1, 1, 0);
watch('01B', 'star');
expect(1, 2, 0);
watch('02A', 'stamp');
expect(2, 3, 0);
watch('03A', 'stamp');
expect(3, 4, 1);
for (const stop of data.stops.slice(3)) {
  watch(stop.key + 'B', 'stamp');
  const count = Number(stop.key);
  expect(count, count + 1, count === 11 ? 3 : count >= 7 ? 2 : 1);
}
for (const id of ids) if (!state().found.includes(id)) watch(id, 'star');
expect(11, 22, 3);
assert.equal(instantiate().readTour().found.length, 22);
assert.deepEqual(Object.keys(JSON.parse(docs.get(key))).sort(), ['clues', 'coffee', 'found']);

for (const [id, previous] of [['09A', '06A'], ['07B', '03B']]) {
  assert(!data.hasBonus(id, [id]));
  assert(data.hasBonus(id, [previous]));
  assert(data.hasBonus(id, [id, previous]));
  assert(!data.hasBonus(previous, [id]));
}
visit.requestReplay('02A');
visit.enterRoute('/corp');
assert.equal(state().active, null);
visit.requestReplay('02A');
visit.enterRoute('/corp/company/introduction');
assert.equal(state().active, '02A');
visit.closeTour();
visit.markTransfer('staff');
assert(!visit.acceptTransfer('erp'));
assert(visit.acceptTransfer('staff'));
assert(!visit.acceptTransfer('staff'));
visit.markTransfer('jobs', '#54cebd');
assert.equal(visit.acceptTransfer('jobs'), '#54cebd');
assert.equal(visit.acceptTransfer('jobs'), null);

for (const cups of [4, 5, 6, 7]) visit.coffeeAtDesk(cups);
assert.equal(state().coffee, 'pending');
visit.coffeeAtDesk(0);
assert(!visit.takeCoffeeStamp());
visit.coffeeAtDesk(6);
document.hidden = true;
assert(!visit.takeCoffeeStamp());
document.hidden = false;
visit.showTour('book');
assert(!visit.takeCoffeeStamp());
visit.closeTour();
assert(visit.takeCoffeeStamp());
visit.coffeeAtDesk(0);
visit.coffeeAtDesk(6);
assert(!visit.takeCoffeeStamp());
expect(11, 22, 3);
visit.resetTour();
expect(0, 0, 0);
assert.equal(state().resetVersion, 1);
assert.deepEqual([...docs], [['untouched', 'keep']]);
const blocked = instantiate(new Proxy({}, { get() { throw Error('disabled'); } }));
blocked.startShort('11B');
blocked.stampFrame('11B');
blocked.enterRoute('/corp');
assert.deepEqual([...blocked.readTour().found], ['11B']);
blocked.resetTour();
assert.equal(blocked.readTour().found.length, 0);
console.log('PASS tour state · 11 stamps, 22 scenes, marks, endings, callbacks, replays, tab storage, reset and privacy');
