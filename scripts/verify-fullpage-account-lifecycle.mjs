import path from 'node:path';
import fs from 'node:fs';
import vm from 'node:vm';
import {createRequire} from 'node:module';
import assert from 'node:assert/strict';
const require=createRequire(path.resolve(process.env.PROPIG_TEST_RUNTIME||process.cwd(),'package.json'));
const ts=require('typescript'), React=require('react'), {act,create}=require('react-test-renderer');
globalThis.IS_REACT_ACT_ENVIRONMENT=true;
const base=path.join(process.cwd(),'src/components/');
const deferred=()=>{let resolve;const promise=new Promise(r=>resolve=r);return {promise,resolve}};
async function checkHabitTracker(){
 const name='HabitTracker';
 const source=fs.readFileSync(base+'habits/HabitTrackerApp.tsx','utf8');
 const sf=ts.createSourceFile('fixture.tsx',source,99,true,4);
 const fn=n=>sf.statements.find(x=>ts.isFunctionDeclaration(x)&&x.name?.text===n).getText(sf);
 let inner=fn(name+'Account');
 inner=inner.slice(0,inner.indexOf('  const habitCountByCategory'))+`\n capture({workspace,hasLoaded,persistWorkspace}); return null; }`;
 const auth={currentUser:{uid:'A'}}, listeners=[],writes=[];let out,persistence=Promise.resolve();
 const ctx={...React,React,DesktopHabitWriteContext:React.createContext(undefined),auth,exports:{},console:{error(){}},useAuth:()=>({currentUser:auth.currentUser,loading:false}),capture:x=>out=x,
 ensureFirestorePersistence:()=>persistence,createHabitWorkspaceRef:x=>x,onSnapshot:(uid,ok,error)=>{const l={uid,ok,error,closed:false};listeners.push(l);return()=>l.closed=true},
 createInitialWorkspace:()=>({habits:[],categories:[],records:{}}),normalizeWorkspace:x=>x,sanitizeWorkspaceMetadata:x=>x,saveHabitWorkspaceFields:async(uid,data)=>{await persistence;if(auth.currentUser?.uid===uid)writes.push({uid,data})},toDateKey:()=>'',useDailyRecordLayout:()=>({}),createHabitDraft:()=>({}),CATEGORY_COLORS:['red'],sortCategoriesByOrder:x=>x,sortHabitsByOrder:x=>x,
 toast:{success(){},error(){},info(){}}};
 vm.createContext(ctx);vm.runInContext(ts.transpile(fn(name+'App')+'\n'+inner,{target:99,module:1,jsx:2}),ctx);
 let root;await act(async()=>root=create(React.createElement(React.StrictMode,null,React.createElement(ctx.exports[name+'App']))));
 const live=listeners.filter(x=>!x.closed);await act(async()=>live[0].ok({exists:()=>true,data:()=>({habits:[{id:'A-private'}],categories:[],records:{}})}));
 const d=deferred();persistence=d.promise;let save;await act(async()=>{save=out.persistWorkspace(out.workspace,['habits'])});auth.currentUser={uid:'B'};await act(async()=>root.update(React.createElement(React.StrictMode,null,React.createElement(ctx.exports[name+'App']))));await act(async()=>{d.resolve();await save});assert.equal(writes.length,0)
 assert.equal(out.workspace.habits.length,0);
 const b=listeners.filter(x=>x.uid==='B'&&!x.closed).at(-1);await act(async()=>b.error(new Error('denied')));await act(async()=>out.persistWorkspace(out.workspace,['habits']));assert.equal(writes.length,0);assert.equal(out.hasLoaded,false);await act(async()=>b.ok({exists:()=>true,data:()=>({habits:[{id:'B-own'}],categories:[],records:{}})}));await act(async()=>out.persistWorkspace(out.workspace,['habits']));assert.equal(writes[0].uid,'B');assert.equal(writes[0].data.habits[0].id,'B-own')
 await act(async()=>root.unmount());
 console.log('PASS HabitTracker actual source lifecycle / StrictMode / account isolation');
}
await checkHabitTracker();
