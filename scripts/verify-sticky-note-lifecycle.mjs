import { createRequire } from 'node:module';
import fs from 'node:fs';
import path from 'node:path';
import os from 'node:os';
import assert from 'node:assert/strict';
const root = process.env.PROPIG_ROOT || process.cwd();
const runtime = path.resolve(process.env.PROPIG_TEST_RUNTIME || root, 'node_modules');
const tools = runtime;
const tempDir=fs.mkdtempSync(path.join(os.tmpdir(),'propig-sticky-test-'));
const outputFile=path.join(tempDir,'hook.cjs');
const require = createRequire(`${tools}/react/package.json`);
const React = require('react');
const {act, create} = require('react-test-renderer');
const {build} = require('esbuild');
globalThis.IS_REACT_ACT_ENVIRONMENT = true;
const storage = new Map();
const localWrites = [];
let timers = new Map(), nextTimer = 0;
const storageListeners=new Set();
globalThis.window = { addEventListener:(type,listener)=>{if(type==='storage')storageListeners.add(listener);}, removeEventListener:(type,listener)=>{if(type==='storage')storageListeners.delete(listener);}, localStorage: {getItem:k=>storage.get(k)??null,setItem:(k,v)=>{localWrites.push(k);storage.set(k,v)},removeItem:k=>{storage.delete(k)},key:i=>[...storage.keys()][i]??null,get length(){return storage.size;}}, setTimeout:fn=>{timers.set(++nextTimer,fn);return nextTimer;},clearTimeout:id=>timers.delete(id)};
let user = {uid:'A'}, authLoading=false, harnessOptions, calls=[], records=new Map(), hold=null, persistenceHold=null, deleteFailure=false, writeFailure=false, serverEmpty=false;
globalThis.__stickyMock = {
 auth:{get currentUser(){return authLoading?null:user;}}, useAuth:()=>({currentUser:authLoading?null:user,loading:authLoading}), db:{},
 ensureFirestorePersistence:()=>persistenceHold?.promise ?? Promise.resolve(),
 collection:(_, ...p)=>p.join('/'),doc:(_, ...p)=>p.join('/'),query:x=>x,
 serverTimestamp:()=>123, onSnapshot:(target,a,b)=>{const next=typeof a==="function"?a:b;if(serverEmpty&&target==='users/A/stickyNotes')next({empty:true,forEach(){},metadata:{fromCache:false}});return ()=>{};},getDocs:async()=>({docs:[]}),writeBatch:()=>({delete(){},commit:async()=>{}}),
 // Only the import's create-if-missing goes through a transaction here (the desktop writer is covered by the emulator fixture).
 runTransaction:async(_,run)=>{const writes=[];await run({get:async path=>({exists:()=>records.has(path),data:()=>records.get(path)}),set:(path,data)=>writes.push([path,data]),update:(path,data)=>writes.push([path,data])});for(const [path,data] of writes){calls.push(['set',path,data]);if(writeFailure)throw new Error('permission-denied');records.set(path,{...records.get(path),...data});}},
 setDoc:async(path,data)=>{calls.push(['set',path,data]);if(writeFailure)throw new Error('permission-denied');if(hold){const h=hold;hold=null;await h.promise;}records.set(path,{...records.get(path),...data});},
 deleteDoc:async(path)=>{calls.push(['delete',path]);if(deleteFailure)throw new Error('permission-denied');records.delete(path);}
};
await build({entryPoints:[`${root}/src/hooks/useStickyNotes.ts`],outfile:outputFile,bundle:true,platform:'node',format:'cjs',nodePaths:[tools,runtime],plugins:[{name:'mocks',setup(b){
 b.onResolve({filter:/^react$/},()=>({path:`${tools}/react/index.js`,external:true}));
 b.onResolve({filter:/^(firebase\/firestore|@\/contexts\/AuthContext|@\/firebase\/config)$/},a=>({path:a.path,namespace:'mock'}));
 b.onLoad({filter:/.*/,namespace:'mock'},()=>({contents:'const m=globalThis.__stickyMock; export const {auth,useAuth,db,ensureFirestorePersistence,collection,doc,query,runTransaction,serverTimestamp,onSnapshot,getDocs,writeBatch,setDoc,deleteDoc}=m;',loader:'js'}));
 b.onResolve({filter:/^@\//},a=>({path:`${root}/src/${a.path.slice(2)}.ts`}));
}}]});
const {useStickyNotes}=require(outputFile);
let api, renderer;
function Harness(){api=useStickyNotes(harnessOptions);return null;}
const drain=async()=>{for(let i=0;i<20;i++)await Promise.resolve();};
const deferred=()=>{let resolve;const promise=new Promise(r=>resolve=r);return {promise,resolve};};
async function mount(uid='A'){user=uid?{uid}:null;await act(async()=>{renderer=create(React.createElement(React.StrictMode,null,React.createElement(Harness)));await drain();});}
async function unmount(){await act(async()=>{renderer.unmount();await drain();});}
async function tick(){await act(async()=>{const active=[...timers.values()];timers.clear();for(const fn of active)fn();await drain();});}
async function reset(){storage.clear();records.clear();calls=[];timers.clear();hold=null;persistenceHold=null;await mount();}
async function add(){let id;await act(async()=>{id=api.createNote();});return id;}
function saved(uid='A'){const entry=[...storage.entries()].find(([k])=>k.includes(uid)&&!k.toLowerCase().includes('tag'));assert.ok(entry,'UID local payload exists');return JSON.parse(entry[1]).notes;}
await reset();
let id=await add();
await act(async()=>{api.updateNote(id,{content:'edited'});api.deleteNote(id);});
await tick();assert.equal(records.has(`users/A/stickyNotes/${id}`),false);assert.equal(calls.filter(c=>c[0]==='set').length,0);assert.equal(saved().length,0);await unmount();
console.log('PASS delete-after-edit (StrictMode, pending create/edit cancelled)');
await reset();id=await add();const flight=deferred();hold=flight;await tick();assert.equal(calls[0][0],'set');
await act(async()=>{api.updateNote(id,{content:'late'});api.deleteNote(id);});await tick();assert.equal(calls.length,1);
await act(async()=>{flight.resolve();await drain();});assert.deepEqual(calls.map(c=>c[0]),['set','delete']);assert.equal(records.size,0);await unmount();
console.log('PASS inflight delete (delete waits for existing setDoc)');
await reset();id=await add();await act(async()=>{api.updateNote(id,{content:'last input'});renderer.unmount();await drain();});
assert.equal(saved()[0].content,'last input');assert.equal(records.get(`users/A/stickyNotes/${id}`).content,'last input');
await mount();assert.equal(api.notes[0].content,'last input');await unmount();
console.log('PASS same-batch edit/unmount (durable local + captured UID flush + remount)');
await reset();id=await add();await act(async()=>api.updateNote(id,{content:'A private'}));
await act(async()=>{user={uid:'B'};renderer.update(React.createElement(React.StrictMode,null,React.createElement(Harness)));await drain();});await tick();
assert.equal(calls.length,0);assert.equal(api.notes.length,0);assert.equal(saved('A')[0].content,'A private');assert.equal(saved('B').length,0);await unmount();
console.log('PASS auth UID replacement (no old patch or local notes written as B)');
await reset();id=await add();const gate=deferred();persistenceHold=gate;await tick();
await act(async()=>{user={uid:'B'};renderer.update(React.createElement(React.StrictMode,null,React.createElement(Harness)));gate.resolve();await drain();});assert.equal(calls.length,0);await unmount();
console.log('PASS auth replacement during persistence await (write-time UID fence)');
await reset(); id=await add(); await act(async()=>api.updateNote(id,{content:'restore me'}));
deleteFailure=true; await act(async()=>{api.deleteNote(id);await drain();});
assert.equal(api.notes[0].content,'restore me'); assert.ok(api.storageError.includes('복원'));
deleteFailure=false; await act(async()=>{api.deleteNote(id);await drain();}); assert.equal(api.notes.length,0); await unmount();
console.log('PASS failed deletion restores editable note and supports explicit retry');
await reset(); id=await add();
await act(async()=>api.updateNote(id,{content:'체크\n[x] 완료',memoType:'checklist',checklistItems:[{id:'i',text:'완료',isChecked:true,comments:[]}],priority:'high',reminderAt:100}));
const undoNote=structuredClone(api.notes[0]);
const undoGate=deferred(); hold=undoGate; await tick();
await act(async()=>{api.deleteNote(id);api.restoreNote(undoNote);});
await tick(); await act(async()=>{undoGate.resolve();await drain();});
assert.equal(api.notes.length,1); assert.equal(api.notes[0].id,id);
assert.equal(saved()[0].checklistItems[0].isChecked,true);
assert.equal(records.get(`users/A/stickyNotes/${id}`).priority,'high');
assert.deepEqual(calls.map(call=>call[0]),['set','delete','set']);
await unmount(); console.log('PASS undo keeps ID/metadata and serializes restore after inflight write/delete');
await reset(); id=await add(); const healthy=structuredClone(api.notes[0]); await unmount();
const malformed=JSON.stringify({version:1,notes:[healthy,{...healthy,id:'invalid',checklistItems:[{id:'bad',text:'x',isChecked:'invalid'}]}]});
storage.set('sticky_notes:v1:A',malformed);
await mount(); assert.equal(api.notes.length,1); assert.equal(storage.get('sticky_notes:v1:A'),malformed);
assert.equal(storage.get('sticky_notes:v1:A:recovery'),malformed);
await act(async()=>api.updateNote(healthy.id,{content:'복구 후 편집'}));
assert.equal(saved()[0].content,'복구 후 편집'); assert.equal(storage.get('sticky_notes:v1:A:recovery'),malformed);
await unmount(); console.log('PASS invalid single memo recovers healthy data and preserves raw recovery copy');
await reset(); id=await add();
await act(async()=>{api.updateNote(id,{content:'알림 직전 편집'});});
writeFailure=true;
await act(async()=>{await assert.rejects(api.flushNote(id), /permission-denied/);});
writeFailure=false;
await act(async()=>{await api.flushNote(id);});
assert.equal(records.get(`users/A/stickyNotes/${id}`).content,'알림 직전 편집');
await unmount(); console.log('PASS reminder flush propagates write failure and retries latest memo before scheduling');
await reset(); id=await add();
await act(async()=>api.updateNote(id,{content:'보존할 본문',memoType:'checklist',checklistItems:[{id:'line',text:'항목',isChecked:true,comments:[]}],priority:'high',reminderAt:100}));
await unmount();
const restoredRaw=storage.get('sticky_notes:v1:A'); localWrites.length=0;
await mount();
assert.equal(localWrites.filter(k=>k==='sticky_notes:v1:A').length,0);
assert.equal(storage.get('sticky_notes:v1:A'),restoredRaw);
assert.equal(api.notes[0].checklistItems[0].isChecked,true);
assert.equal(api.notes[0].reminderAt,100);
await act(async()=>{api.updateNote(id,{content:'복원 직후 편집'});renderer.unmount();await drain();});
assert.equal(saved()[0].content,'복원 직후 편집');
assert(localWrites.includes('sticky_notes:v1:A'));
console.log('PASS normal hydration does not rewrite durable payload; smart metadata preserved and immediate edit remains durable');
const normalSetItem=window.localStorage.setItem;
window.localStorage.setItem=(key,value)=>{if(key==='sticky_notes:v1:A')throw Error('quota');normalSetItem(key,value);};
await mount(); assert.equal(api.notes[0].content,'복원 직후 편집');assert.equal(api.storageError,null);
await unmount();window.localStorage.setItem=normalSetItem;
console.log('PASS healthy persisted notes hydrate even when notes storage quota rejects writes');
storage.set('sticky_notes:v1:A','{broken');
window.localStorage.setItem=(key,value)=>{if(key.startsWith('sticky_notes:v1:A'))throw Error('quota');normalSetItem(key,value);};
await mount();await act(async()=>api.createNote());
assert.equal(storage.get('sticky_notes:v1:A'),'{broken');assert.equal(api.notes.length,0);
assert(api.storageError.includes('원본'));await unmount();window.localStorage.setItem=normalSetItem;
console.log('PASS failed recovery backup preserves corrupt original and blocks subsequent local mutation');
// 그뚠 reset generation (docs/account-deletion-device-contract.md 4.2): a delete carries no generation, so a memo written
// again from a copy after a reset (undo across the reset, import) must not reuse an ID from before it, or a delete queued
// before the reset would remove it. An undo within one generation keeps the ID other devices (the Android memo widget)
// know. Every ID must pass 그뚠뎃's memo ID check as it is (MemoWindowTarget.IsValidId, checked against its source).
Object.defineProperty(globalThis,'localStorage',{value:window.localStorage,configurable:true,writable:true});
const windowsSource=fs.readFileSync(path.join(root,'apps/habit-windows/DesktopWidgetMessages.cs'),'utf8');
assert.ok(windowsSource.includes("internal static bool IsValidId(string? id) => id is { Length: >= 1 and <= 128 }")
  &&windowsSource.includes("&& id.All(value => char.IsAsciiLetterOrDigit(value) || value is '-' or '_');"),'그뚠뎃 memo ID check is the one mirrored here');
const windowsAccepts=(memoId)=>typeof memoId==='string'&&memoId.length>=1&&memoId.length<=128&&/^[A-Za-z0-9_-]+$/.test(memoId);
const RESET=1_800_000_000_000;
// Same generation (after a reset): create, delete, undo keeps the ID.
await reset(); storage.set('geuttun-reset-seen:v1:A',String(RESET));
id=await add(); await tick();
let sameGeneration=structuredClone(api.notes[0]);
await act(async()=>{api.deleteNote(id);await drain();});
let restoredId; await act(async()=>{restoredId=api.restoreNote(sameGeneration);}); await tick();
assert.equal(restoredId,id,'an undo in the same generation keeps the ID');
assert.deepEqual(api.notes.map(note=>note.id),[id]);
await unmount();
// Before any reset: the same.
await reset(); id=await add(); await tick();
sameGeneration=structuredClone(api.notes[0]);
await act(async()=>{api.deleteNote(id);await drain();});
await act(async()=>{restoredId=api.restoreNote(sameGeneration);}); await tick();
assert.equal(restoredId,id,'an undo before any reset keeps the ID');
// Across a reset: deleted before it, restored after it (this browser applied the reset meanwhile).
storage.set('geuttun-reset-seen:v1:A',String(RESET));
await act(async()=>{api.deleteNote(id);await drain();});
storage.set('geuttun-reset-seen:v1:A',String(RESET+5));
await act(async()=>{restoredId=api.restoreNote(sameGeneration);}); await tick();
assert.equal(restoredId,`${id}_r${RESET+5}`,'an undo across a reset moves the memo to an ID of the new generation');
assert.ok(windowsAccepts(restoredId),'그뚠뎃 accepts the new ID: '+restoredId);
assert.deepEqual(api.notes.map(note=>note.id),[restoredId]);
assert.ok(records.has(`users/A/stickyNotes/${restoredId}`),'written under the new ID');
await unmount(); console.log('PASS undo keeps the memo ID within a generation (before and after a reset) and moves it to an ID of the new generation across a reset, in 그뚠뎃\'s ID format');
// A copy made before any reset, and one made after a reset (it carries that generation): both imported under their own
// ID. The second was made in the generation it goes up in, the ID this page's own writes use, so an edit made before the
// server answered and the import are one document (Codex review of 4809ff1); no delete from before the reset names it.
for(const [seen,expected] of [[null,(noteId)=>noteId],[RESET,(noteId)=>noteId]]){
  await reset(); if(seen)storage.set('geuttun-reset-seen:v1:A',String(seen));
  id=await add(); await tick(); await unmount();
  records.clear(); calls=[]; serverEmpty=true;
  await mount(); await act(async()=>{await drain();});
  serverEmpty=false;
  assert.deepEqual([...records.keys()],[`users/A/stickyNotes/${expected(id)}`],`import ${seen?'after a reset':'before any reset'}`);
  assert.ok(windowsAccepts(expected(id)),'그뚠뎃 accepts the imported ID');
  await unmount();
}
// Codex review of 7be51b3: a copy from before the reset (another tab wrote it back while the reset was being held) is not
// shown or imported as a memo of the new generation: it goes to the held copies and the memo store keeps the rest.
await reset(); id=await add(); await tick(); await unmount();
records.clear(); calls=[]; serverEmpty=true;
storage.set('geuttun-reset-seen:v1:A',String(RESET));
await mount(); await act(async()=>{await drain();});
serverEmpty=false;
assert.equal(api.notes.length,0,'the older memo does not show');
assert.equal(records.size,0,'nor is it imported');
assert.ok([...storage.keys()].some(key=>key.startsWith('geuttun-held:v2:')),'it is held, not deleted');
assert.equal(JSON.parse(storage.get('sticky_notes:v1:A')).notes.length,0,'the memo store keeps only memos of the generation');
await unmount();
console.log('PASS import into an empty server: before any reset and after one (each under its own ID, 그뚠뎃 format); a copy from before the reset is held, never shown or imported');
// Codex reviews of 49ac6cd and ef9d0bd (docs/memo-performance.md 4.1): no memo of an account shows before Auth's first
// notice names that account, whatever this browser remembers about the last sign-in; what shows and what is written
// follow the same Auth state, as on develop. A late first notice (the SDK restoring a saved session) shows and writes
// for that account only from then on; another tab's storage event changes nothing by itself (Firebase Auth carries a
// sign-out between tabs and its notice hides the memos).
const rerender=async()=>{await act(async()=>{renderer.update(React.createElement(React.StrictMode,null,React.createElement(Harness)));await drain();});};
const otherTab=async(newValue,key='propig-last-account:v1')=>{await act(async()=>{for(const listener of [...storageListeners])listener({key,newValue});await drain();});};
await reset(); id=await add(); await act(async()=>api.updateNote(id,{content:'A의 비밀 메모'})); await tick(); await unmount();
const seenBy=()=>JSON.stringify(api.notes);
const writesToA=()=>calls.filter(call=>String(call[1]).startsWith('users/A/'));
for(const [label,answer] of [['no session',null],['revoked session',null],['another account',{uid:'B'}]]){
  storage.set('propig-last-account:v1','A'); harnessOptions={previewOwner:'A'}; calls=[];
  authLoading=true; await mount(); await tick();
  assert.ok(!seenBy().includes('A의 비밀 메모'),`${label}: nothing of A before Auth answers`);
  user=answer; authLoading=false; await rerender(); await tick();
  assert.ok(!seenBy().includes('A의 비밀 메모'),`${label}: nothing of A after Auth answered ${answer?answer.uid:'no account'}`);
  assert.equal(writesToA().length,0,`${label}: nothing written for A`);
  await unmount(); user={uid:'A'};
}
// Late first notice: another tab signs out while this one starts, then the SDK restores the saved session anyway.
storage.set('propig-last-account:v1','A'); harnessOptions={previewOwner:'A'}; calls=[];
authLoading=true; await mount();
await otherTab(null);
await act(async()=>{api.createNote();api.updateNote(id,{content:'인증 전 편집'});}); await tick();
assert.ok(!seenBy().includes('A의 비밀 메모'),'still nothing of A while Auth starts');
assert.equal(writesToA().length,0,'no write for A before Auth names A');
authLoading=false; await rerender(); await tick();
assert.equal(api.notes.find(note=>note.id===id)?.content,'A의 비밀 메모','the late notice names A: A\'s memos show');
await act(async()=>api.updateNote(id,{content:'늦은 통지 뒤 편집'})); await tick();
assert.equal(records.get(`users/A/stickyNotes/${id}`).content,'늦은 통지 뒤 편집','and writes go to A, under the same state');
// Another tab's storage event alone neither hides nor blocks: both follow Auth.
await otherTab(null);
assert.equal(api.notes.find(note=>note.id===id)?.content,'늦은 통지 뒤 편집','a storage event does not hide what Auth still names');
await act(async()=>api.updateNote(id,{content:'같은 상태'})); await tick();
assert.equal(records.get(`users/A/stickyNotes/${id}`).content,'같은 상태','nor stop its writes: display and writes agree');
// Auth's sign-out notice (Firebase Auth carries the other tab's sign-out here): gone, and nothing more is written.
calls=[]; user=null; await rerender(); await tick();
assert.ok(!seenBy().includes(id),'Auth\'s sign-out notice hides A\'s memos');
await act(async()=>api.updateNote(id,{content:'로그아웃 뒤 편집'})); await tick();
assert.equal(writesToA().length,0,'and nothing more is written for A');
await unmount(); user={uid:'A'}; harnessOptions=undefined;
assert.equal(storageListeners.size,0,'no storage listener left behind');
console.log('PASS no memo before Auth\'s first notice (none, revoked, another account); a late notice shows and writes under the same state; storage events alone change nothing; the sign-out notice hides');
console.log('15 lifecycle regressions PASS; real React hook + esbuild, mocked Firebase/browser storage, no remote access.');

fs.rmSync(tempDir,{recursive:true,force:true});
