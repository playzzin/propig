// Real Chromium storage, Web Locks, editing and close messages. Only the account transport is a fixture.
const assert = require('node:assert/strict');
const fs = require('node:fs');
const os = require('node:os');
const path = require('node:path');
const { createRequire } = require('node:module');

const root = path.resolve(__dirname, '..');
const runtime = createRequire(path.join(process.env.PROPIG_TEST_RUNTIME || root, 'package.json'));
const { chromium } = runtime('playwright-core');
const origin = 'https://local-memo-fixture.invalid/';
const requestId = 'fixture-request';
const attemptId = '12345678-1234-1234-1234-123456789abc';

const stubs = {
  '@/contexts/AuthContext': 'export const useAuth = () => ({currentUser: window.account.currentUser});',
  '@/firebase/config': `
    export const auth = window.account = {currentUser: null};
    export const db = {};
    export const ensureFirestorePersistence = async () => {};
  `,
  '@/hooks/useStickyNotes': `
    export const startStickyNoteText = () => ({
      id: crypto.randomUUID(), content: '', layout: {x:120, y:120, w:280, h:240, zIndex:1}
    });
    export function subscribeStickyNotes(uid, next) {
      window.subscriptions.push(uid);
      next(window.remoteNotes || [], false);
      return () => {};
    }
    export async function saveStickyNoteText() { throw new Error('Unexpected legacy write'); }
    // Category names for the colour palette (read only in the widget).
    export function subscribeMemoCategoryNames(_, next) { next({}); return () => {}; }
    // Records the reset-generation watchers so a check can deliver a reset notice (this tab or another).
    export function watchMemoGeneration(uid, onChange) {
      const entry = { uid, onChange };
      (window.generationWatchers ||= []).push(entry);
      return () => { window.generationWatchers = window.generationWatchers.filter(item => item !== entry); };
    }
  `,
  'firebase/firestore': `
    export const doc = (_db, ...parts) => parts.join('/');
    // 그뚠 reset generation (users/{uid}/accountState/geuttunReset), read before any upload.
    // window.markerLandsLater: the reset lands after the pass's check, so only the write transaction sees it.
    export async function getDocFromServer(key) {
      if (window.markerLandsLater && key.endsWith('/geuttunReset')) return { exists: () => false, get: () => undefined };
      return { exists: () => window.cloud.has(key), get: field => window.cloud.get(key)?.[field] };
    }
    export const serverTimestamp = () => Date.now();
    // window.beforeTx: runs once before the next transaction (another tab acting after this tab read its queue).
    export async function runTransaction(_db, run) {
      if (window.beforeTx) { const hook = window.beforeTx; window.beforeTx = null; await hook(); }
      const result = await run({
        get: async key => ({ exists: () => window.cloud.has(key), data: () => window.cloud.get(key) }),
        set(key, value) { window.cloud.set(key, value); window.writes.push([key, value]); },
        update(key, patch) { window.cloud.set(key, {...window.cloud.get(key), ...patch}); window.writes.push([key, patch]); },
      });
      if (window.waitForAck) await window.waitForAck;
      return result;
    }
  `,
};

async function bundle() {
  const build = await runtime('esbuild').build({
    absWorkingDir: root, bundle: true, write: false, jsx: 'automatic', outfile: 'local-memo.js',
    define: { 'process.env.NODE_ENV': '"production"' },
    plugins: [{ name: 'isolated-account', setup(builder) {
      builder.onResolve({ filter: /.*/ }, args =>
        Object.hasOwn(stubs, args.path) ? { path: args.path, namespace: 'fixture' } : undefined);
      builder.onLoad({ filter: /.*/, namespace: 'fixture' }, args => ({ contents: stubs[args.path] }));
    } }],
    stdin: { resolveDir: root, loader: 'tsx', contents: `
      import {createRoot} from 'react-dom/client';
      import {LocalDesktopMemoWidget} from './src/app/propig/desktop/_components/DesktopMemoWidget';
      import * as journal from './src/app/propig/desktop/_components/desktopMemoJournal';
      window.journal = journal;
      window.cloud = new Map();
      window.writes = [];
      window.messages = [];
      window.subscriptions = [];
      window.bridge = Object.assign(new EventTarget(), {postMessage: message => window.messages.push(message)});
      window.chrome.webview = window.bridge;
      const root = createRoot(document.getElementById('root'));
      window.mount = ({uid, authenticated, selection, requestId}) => {
        window.account.currentUser = authenticated ? {uid} : null;
        root.render(<LocalDesktopMemoWidget uid={uid} authenticated={authenticated}
          detached={selection} flushRequestId={selection ? requestId : undefined} />);
      };
    ` },
  });
  return {
    js: build.outputFiles.find(file => file.path.endsWith('.js')).text,
    css: build.outputFiles.find(file => file.path.endsWith('.css')).text,
  };
}

async function profile(directory, offline) {
  const context = await chromium.launchPersistentContext(directory, {
    executablePath: process.env.CHROME_PATH || chromium.executablePath(), headless: true, offline,
  });
  await context.route('**/*', route => route.request().url() === origin
    ? route.fulfill({ contentType: 'text/html; charset=utf-8', body: '<!doctype html><html lang="ko"><meta charset="utf-8"><div id="root"></div></html>' })
    : route.abort());
  return context;
}

async function open(context, assets, errors) {
  const page = await context.newPage();
  page.on('pageerror', error => errors.push(String(error)));
  await page.goto(origin);
  await page.addScriptTag({ content: assets.js });
  await page.addStyleTag({ content: assets.css });
  return page;
}

const mount = (page, uid, authenticated, selection) =>
  page.evaluate(options => window.mount(options), { uid, authenticated, selection, requestId });
const button = (page, name) => page.getByRole('button', { name, exact: true });
const editor = page => page.getByRole('textbox', { name: '메모 내용' });
const readRows = (page, uid) => page.evaluate(owner => window.journal.readLocalMemos(owner), uid);
const waitForText = (page, uid, text) => page.waitForFunction(({ uid, text }) =>
  window.journal.readLocalMemos(uid).some(row => row.note.content === text), { uid, text });
const host = (page, type, extra = {}) => page.evaluate(data =>
  window.bridge.dispatchEvent(new MessageEvent('message', { data })), { type, version: 1, requestId, ...extra });
const checkpoint = (page, durable) => page.waitForFunction(value =>
  window.messages.filter(message => message.type === 'workspace-memo-checkpoint').at(-1)?.durable === value, durable);
const reply = (page, attempt, status) => page.waitForFunction(({ attempt, status }) =>
  window.messages.some(message => message.type === 'workspace-memo-flushed' && message.attemptId === attempt && message.status === status), { attempt, status });

async function denyJournalWrites(page) {
  await page.evaluate(() => {
    const original = Storage.prototype.setItem;
    Storage.prototype.setItem = function(key, value) {
      if (key.startsWith('geuttun-local-memo:')) throw new DOMException('Full', 'QuotaExceededError');
      return original.call(this, key, value);
    };
    window.restoreStorage = () => { Storage.prototype.setItem = original; };
  });
}

async function guestFlow(page) {
  await mount(page, null, false);
  await button(page, '새 메모').click();
  await editor(page).fill('게스트 자료');
  await waitForText(page, '', '게스트 자료');
  await button(page, '목록').click();
  await button(page, '게스트 자료 고정').click();
  await page.waitForFunction(() => window.journal.readLocalMemos('')[0].note.isPinned);
  await button(page, '게스트 자료 열기').click();
  await button(page, '메모 보관').click();
  await denyJournalWrites(page);
  await button(page, '보관').click();
  await page.getByText('이 PC에 저장하지 못했어요.', { exact: false }).waitFor();
  assert.equal(!!(await readRows(page, ''))[0].note.isArchived, false);
  await page.evaluate(() => window.restoreStorage());
  await button(page, '다시 저장').click();
  await button(page, '메모 목록').click();
  await button(page, '보관함').click();
  await button(page, '게스트 자료 복원').click();
  await page.waitForFunction(() => !window.journal.readLocalMemos('')[0].note.isArchived);
  assert.deepEqual(await page.evaluate(() => [window.writes.length, window.subscriptions.length]), [0, 0]);
  return (await readRows(page, ''))[0].note.id;
}

async function offlineClose(page, id) {
  await mount(page, null, false, { id, creation: false });
  await editor(page).waitFor();
  assert.equal(await editor(page).inputValue(), '게스트 자료');
  await checkpoint(page, true);
  await editor(page).evaluate(input => input.dispatchEvent(new CompositionEvent('compositionstart', { bubbles: true })));
  await checkpoint(page, false);
  await host(page, 'workspace-memo-flush', { attemptId });
  await reply(page, attemptId, 'blocked');
  await editor(page).evaluate(input => input.dispatchEvent(new CompositionEvent('compositionend', { bubbles: true })));
  await editor(page).fill('확인된 초안');
  await waitForText(page, '', '확인된 초안');
  await checkpoint(page, true);

  await denyJournalWrites(page);
  await editor(page).fill('복구한 마지막 본문');
  await page.getByText('이 PC에 저장하지 못했어요.', { exact: false }).waitFor();
  await checkpoint(page, false);
  const failed = '22345678-1234-1234-1234-123456789abc';
  await host(page, 'workspace-memo-flush', { attemptId: failed });
  await reply(page, failed, 'blocked');
  assert.equal((await readRows(page, ''))[0].note.content, '확인된 초안');
  await page.evaluate(() => window.restoreStorage());
  await button(page, '다시 저장').click();
  await waitForText(page, '', '복구한 마지막 본문');
  await checkpoint(page, true);
  const final = '32345678-1234-1234-1234-123456789abc';
  await host(page, 'workspace-memo-flush', { attemptId: final });
  await reply(page, final, 'draft');
  const proofs = await page.evaluate(() => window.messages.filter(message => message.type === 'workspace-memo-checkpoint'));
  assert(proofs.every(message => message.noteId === id && message.requestId === requestId));
  assert.deepEqual(Object.keys(proofs.at(-1)).sort(), ['durable', 'noteId', 'requestId', 'revision', 'type', 'version']);
  assert(proofs.every((message, i) => i === 0 || message.revision >= proofs[i - 1].revision));
}

async function accountFlow(page, context) {
  await mount(page, 'account-A', false);
  await button(page, '새 메모').waitFor();
  assert.equal(await button(page, '복구한 마지막 본문 열기').count(), 0);
  await button(page, '새 메모').click();
  const input = await editor(page).elementHandle();
  await editor(page).fill('오프라인 계정');
  await waitForText(page, 'account-A', '오프라인 계정');
  const id = (await readRows(page, 'account-A'))[0].note.id;
  assert.equal(await page.evaluate(() => window.writes.length), 0);
  await context.setOffline(false);
  await mount(page, 'account-A', true);
  await page.waitForFunction(() => window.journal.readLocalMemos('account-A').some(row => row.base && !row.pending));
  assert.equal(await input.evaluate(node => node === document.querySelector('textarea')), true, 'same editor survives account authentication');
  assert.deepEqual(await page.evaluate(() => window.writes.map(([key, value]) => [key, value.content])), [
    ['users/account-A/stickyNotes/' + id, '오프라인 계정'],
  ]);
  await mount(page, 'account-B', false);
  await button(page, '새 메모').waitFor();
  assert.equal(await button(page, '오프라인 계정 열기').count(), 0);
  assert.equal((await readRows(page, ''))[0].note.content, '복구한 마지막 본문');
}

async function concurrentEdits(page, peer) {
  const old = await page.evaluate(async () => {
    window.account.currentUser = { uid: 'race' };
    const note = { ...window.journal.newLocalMemo('shared'), content: '원본' };
    await window.journal.cacheRemoteMemos('race', [note], () => true);
    window.cloud.set('users/race/stickyNotes/shared', { ...note, untouched: 42 });
    await window.journal.changeLocalMemo('race', note, { content: '첫 수정' });
    window.waitForAck = new Promise(resolve => { window.releaseAck = resolve; });
    window.syncing = window.journal.syncLocalMemos('race', () => true);
    return note;
  });
  await page.waitForFunction(() => window.writes.some(([, patch]) => patch.content === '첫 수정'));
  await peer.evaluate(async () => {
    const note = window.journal.readLocalMemos('race')[0].note;
    await window.journal.changeLocalMemo('race', note, { content: '다음 수정' });
  });
  await page.evaluate(async () => {
    window.releaseAck();
    await window.syncing;
    window.waitForAck = null;
  });
  const [queued] = await readRows(page, 'race');
  assert.deepEqual([queued.note.content, queued.base.content, queued.pending], ['다음 수정', '첫 수정', true]);
  await page.evaluate(() => window.journal.syncLocalMemos('race', () => true));
  assert.equal(await page.evaluate(() => window.cloud.get('users/race/stickyNotes/shared').untouched), 42);
  await peer.evaluate(async previous => {
    await window.journal.changeLocalMemo('race', previous, { content: '다른 창의 초안' }, { recoveryId: 'local-recovery' });
  }, old);
  const copy = (await readRows(page, 'race')).find(row => row.note.id === 'local-recovery');
  assert.deepEqual([copy.recovery, copy.note.content, copy.pending], [true, '다른 창의 초안', false]);
  const final = await page.evaluate(async () => {
    const j = window.journal;
    const { note } = j.readLocalMemos('race').find(row => row.note.id === 'shared');
    await j.changeLocalMemo('race', note, { content: '이 PC의 변경' });
    const key = 'users/race/stickyNotes/shared';
    window.cloud.set(key, { ...window.cloud.get(key), content: '원격 기기의 변경' });
    await j.syncLocalMemos('race', () => true);
    const conflict = j.readLocalMemos('race').find(row => row.note.id === 'shared');
    const id = await j.saveMemoConflictCopy('race', 'shared');
    await j.syncLocalMemos('race', () => true);
    return [conflict.conflict, conflict.note.content, window.cloud.get(key).content, window.cloud.get('users/race/stickyNotes/' + id).content];
  });
  assert.deepEqual(final, [true, '이 PC의 변경', '원격 기기의 변경', '이 PC의 변경']);
}

/** Memos queued before a newer 그뚠 reset are dropped, never uploaded (geuttunResetGuard). */
async function resetFlow(page) {
  const result = await page.evaluate(async () => {
    const j = window.journal;
    window.account.currentUser = { uid: 'reset-user' };
    const note = { ...j.newLocalMemo('before-reset'), content: '원본' };
    await j.cacheRemoteMemos('reset-user', [note], () => true);
    await j.changeLocalMemo('reset-user', note, { content: '리셋 전 메모' });
    const queued = j.readLocalMemos('reset-user').filter(row => row.pending).length;
    window.cloud.set('users/reset-user/accountState/geuttunReset', { resetAt: { toMillis: () => Date.now() } });
    const before = window.writes.length;
    await j.syncLocalMemos('reset-user', () => true);
    return { queued, wrote: window.writes.length - before, left: j.readLocalMemos('reset-user').length };
  });
  assert.deepEqual(result, { queued: 1, wrote: 0, left: 0 });
}

/** A reset that lands after the pass's check is caught inside the write transaction: nothing uploads, the queue goes. */
async function lateResetFlow(page) {
  const result = await page.evaluate(async () => {
    const j = window.journal;
    window.account.currentUser = { uid: 'late-reset-user' };
    const note = { ...j.newLocalMemo('late-reset'), content: '원본' };
    await j.cacheRemoteMemos('late-reset-user', [note], () => true);
    await j.changeLocalMemo('late-reset-user', note, { content: '검사 뒤 리셋' });
    const queued = j.readLocalMemos('late-reset-user').filter(row => row.pending).length;
    window.cloud.set('users/late-reset-user/accountState/geuttunReset', { resetAt: { toMillis: () => Date.now() } });
    window.markerLandsLater = true;
    const before = window.writes.length;
    await j.syncLocalMemos('late-reset-user', () => true);
    window.markerLandsLater = false;
    return { queued, wrote: window.writes.length - before, left: j.readLocalMemos('late-reset-user').length };
  });
  assert.deepEqual(result, { queued: 1, wrote: 0, left: 0 });
}

/** Another tab applied the reset after this tab's check but before its write: the old queued row is still refused. */
/** A row written by an older version (no resetGen) is the oldest generation, whatever another tab applied since. */
async function legacyRowFlow(page) {
  const result = await page.evaluate(async () => {
    const j = window.journal, uid = 'legacy-row-user';
    window.account.currentUser = { uid };
    const note = { ...j.newLocalMemo('legacy-row'), content: '원본' };
    // The memo exists on the server, so an old row that slips through really is uploaded.
    window.cloud.set('users/' + uid + '/stickyNotes/legacy-row', { content: '원본', color: 'sun', isArchived: false, isPinned: false });
    await j.cacheRemoteMemos(uid, [note], () => true);
    await j.changeLocalMemo(uid, note, { content: '이전 버전이 남긴 편집' });
    const key = 'geuttun-local-memo:v1:account:' + encodeURIComponent(uid) + ':legacy-row';
    const row = JSON.parse(localStorage.getItem(key));
    delete row.resetGen; // as an older version stored it
    localStorage.setItem(key, JSON.stringify(row));
    const resetAt = Date.now();
    window.cloud.set('users/' + uid + '/accountState/geuttunReset', { resetAt: { toMillis: () => resetAt } });
    window.markerLandsLater = true;
    localStorage.setItem('geuttun-reset-seen:v1:' + encodeURIComponent(uid), String(resetAt)); // another tab applied it
    const before = window.writes.length;
    await j.syncLocalMemos(uid, () => true);
    window.markerLandsLater = false;
    return { wrote: window.writes.length - before, left: j.readLocalMemos(uid).filter(row => row.pending).length };
  });
  assert.deepEqual(result, { wrote: 0, left: 0 });
}

/** Refusing an old edit after another tab applied the reset keeps the edits that tab queued after it. */
async function keepNewEditsFlow(page) {
  const result = await page.evaluate(async () => {
    const j = window.journal, uid = 'keep-new-user';
    window.account.currentUser = { uid };
    const old = { ...j.newLocalMemo('old-edit'), content: '원본' };
    await j.cacheRemoteMemos(uid, [old], () => true);
    await j.changeLocalMemo(uid, old, { content: '리셋 전 편집' });
    const resetAt = Date.now();
    window.markerLandsLater = true;
    // After this tab read its queue: the other tab applies the reset (clears, records it) and writes a new memo.
    window.beforeTx = async () => {
      window.cloud.set('users/' + uid + '/accountState/geuttunReset', { resetAt: { toMillis: () => resetAt } });
      localStorage.removeItem('geuttun-local-memo:v1:account:' + encodeURIComponent(uid) + ':old-edit');
      localStorage.setItem('geuttun-reset-seen:v1:' + encodeURIComponent(uid), String(resetAt));
      await j.changeLocalMemo(uid, j.newLocalMemo('new-edit'), { content: '리셋 뒤 새 메모' }, { creating: true });
    };
    const before = window.writes.length;
    await j.syncLocalMemos(uid, () => true);
    const kept = j.readLocalMemos(uid).filter(row => row.pending).map(row => row.note.id);
    const wroteOld = window.writes.length - before;
    window.markerLandsLater = false;
    await j.syncLocalMemos(uid, () => true);
    return { wroteOld, kept, uploadedNew: window.writes.some(([key]) => key.endsWith('/stickyNotes/new-edit')) };
  });
  assert.deepEqual(result, { wroteOld: 0, kept: ['new-edit'], uploadedNew: true });
}

async function otherTabResetFlow(page) {
  const result = await page.evaluate(async () => {
    const j = window.journal;
    window.account.currentUser = { uid: 'tab-reset-user' };
    const note = { ...j.newLocalMemo('tab-reset'), content: '원본' };
    await j.cacheRemoteMemos('tab-reset-user', [note], () => true);
    await j.changeLocalMemo('tab-reset-user', note, { content: '다른 탭 리셋 전 편집' });
    const queued = j.readLocalMemos('tab-reset-user').filter(row => row.pending).length;
    const resetAt = Date.now();
    window.cloud.set('users/tab-reset-user/accountState/geuttunReset', { resetAt: { toMillis: () => resetAt } });
    // This tab's pass check ran before the reset (marker not visible to it); the other tab then recorded the new
    // generation as applied in the shared storage.
    window.markerLandsLater = true;
    localStorage.setItem('geuttun-reset-seen:v1:' + encodeURIComponent('tab-reset-user'), String(resetAt));
    const before = window.writes.length;
    await j.syncLocalMemos('tab-reset-user', () => true);
    window.markerLandsLater = false;
    return { queued, wrote: window.writes.length - before, left: j.readLocalMemos('tab-reset-user').length };
  });
  assert.deepEqual(result, { queued: 1, wrote: 0, left: 0 });
}

/**
 * Codex review of 02f3ce8: a 그뚠 reset learnt or applied while an editor is open closes it, embedded and detached, for an
 * existing memo and for a new one; the detached window shows that it was closed, never the older text; what this device
 * had stays in its journal (the reset's hold sorts it).
 */
async function resetEditorFlow(page) {
  const uid = 'reset-editor';
  const notify = () => page.evaluate(owner => {
    for (const watcher of window.generationWatchers || []) if (watcher.uid === owner) watcher.onChange(1800000000000);
  }, uid);
  const notice = () => page.getByText('그뚠 데이터가 지워져 편집 중이던 메모를 닫았어요.', { exact: false });
  // Embedded editor of a new memo, then of the existing one.
  await mount(page, uid, false);
  await button(page, '새 메모').click();
  await editor(page).fill('리셋 전에 쓰던 메모');
  await waitForText(page, uid, '리셋 전에 쓰던 메모');
  const id = (await readRows(page, uid))[0].note.id;
  await notify();
  await editor(page).waitFor({ state: 'detached' });
  await notice().waitFor();
  await button(page, '리셋 전에 쓰던 메모 열기').click();
  await editor(page).waitFor();
  assert.equal(await notice().count(), 0, 'opening a memo again clears the notice');
  await notify();
  await editor(page).waitFor({ state: 'detached' });
  // Detached editor of the existing memo: the window shows the notice, not the older text.
  await mount(page, uid, false, { id, creation: false });
  await editor(page).waitFor();
  await notify();
  await editor(page).waitFor({ state: 'detached' });
  await notice().waitFor();
  await button(page, '메모 목록').waitFor();
  // Detached editor of a new memo.
  await mount(page, uid, false, { id: 'reset-new-memo', creation: true });
  await editor(page).waitFor();
  await notify();
  await editor(page).waitFor({ state: 'detached' });
  await notice().waitFor();
  assert.ok((await readRows(page, uid)).some(row => row.note.content === '리셋 전에 쓰던 메모'), 'the device copy is not deleted');
  // Codex review of 4809ff1: input this PC's journal could not keep (its write failed) is held by the reset, never lost
  // with the closed editor.
  await mount(page, uid, false, { id, creation: false });
  await editor(page).waitFor();
  await denyJournalWrites(page);
  await editor(page).fill('저널에 쓰지 못한 입력');
  await page.getByText('이 PC에 저장하지 못했어요.', { exact: false }).waitFor();
  await notify();
  await editor(page).waitFor({ state: 'detached' });
  await notice().waitFor();
  await page.evaluate(() => window.restoreStorage());
  const held = await page.evaluate(() => Object.keys(localStorage).filter(key => key.startsWith('geuttun-held:v2:'))
    .map(key => JSON.parse(localStorage.getItem(key))).filter(entry => entry.key.startsWith('geuttun-memo-draft:'))
    .map(entry => JSON.parse(entry.value).content));
  assert.ok(held.includes('저널에 쓰지 못한 입력'), 'the input the journal could not keep is held');
}

async function main() {
  const assets = await bundle();
  const directory = fs.mkdtempSync(path.join(os.tmpdir(), 'propig-local-memo-'));
  const errors = [];
  let context;
  try {
    context = await profile(directory, true);
    const guest = await guestFlow(await open(context, assets, errors));
    await context.close();
    context = await profile(directory, true);
    await offlineClose(await open(context, assets, errors), guest);
    await accountFlow(await open(context, assets, errors), context);
    await concurrentEdits(await open(context, assets, errors), await open(context, assets, errors));
    await resetFlow(await open(context, assets, errors));
    await lateResetFlow(await open(context, assets, errors));
    await otherTabResetFlow(await open(context, assets, errors));
    await legacyRowFlow(await open(context, assets, errors));
    await keepNewEditsFlow(await open(context, assets, errors));
    await resetEditorFlow(await open(context, assets, errors));
    assert.deepEqual(errors, []);
    console.log('PASS real Chromium local memo, cold guest restart, archive and pin, account isolation, IME, failed storage and close checkpoint, background replay, multi-window edits, protected conflict copies and no upload of memos queued before a 그뚠 reset (also when the reset lands after the pass check, or another tab applied it first: the write transaction compares with the generation pinned on the edit; a row from an older version counts as the oldest; edits another tab queued after the reset stay; a reset notice closes embedded and detached editors, existing and new, without showing the older text, and holds input the journal could not keep).');
  } finally {
    if (context) await context.close();
    if (path.dirname(directory) === path.resolve(os.tmpdir()) && path.basename(directory).startsWith('propig-local-memo-')) {
      fs.rmSync(directory, { recursive: true, force: true });
    }
  }
}

main().catch(error => { console.error(error); process.exitCode = 1; });
