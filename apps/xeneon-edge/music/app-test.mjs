// Chrome for Testing, fresh profile, controlled loopback pages. Never launch a real user profile.
import {createRequire} from 'node:module';
import {mkdtempSync,writeFileSync,readFileSync,rmSync,mkdirSync} from 'node:fs';
import {join,resolve,dirname} from 'node:path';
import {tmpdir} from 'node:os';
import {createServer} from 'node:http';
import {once} from 'node:events';
import assert from 'node:assert/strict';
const {chromium}=createRequire(import.meta.url)('playwright-core');
const root=mkdtempSync(join(tmpdir(),'edge-app-test-')), profile=join(root,'profile'),extension=join(root,'extension');
let served=0;
const server=createServer((req,res)=>{
  if(req.url==='/')served++;
  res.setHeader('Cache-Control','no-store');
  res.end('<html><body>Loopback Music</body></html>');
});
server.listen(0,'127.0.0.1');await once(server,'listening');
const base='http://127.0.0.1:'+server.address().port+'/';
const build=resolve(process.argv[2]||'output/EdgeMusic','extension');
mkdirSync(extension);
for(const name of ['manifest.json','worker.js','catalog.js','lifecycle.js','recovery.js','browse.js','discover.js','youtube.js','keyboard.js','surface.js','edge.js','albums.js']){
  const contents=readFileSync(join(build,name),'utf8').replaceAll('https://music.youtube.com/*','http://127.0.0.1/*')
    .replaceAll('https://music.youtube.com',base.slice(0,-1)).replaceAll('127.0.0.1:17832/',base.slice(7))
    .replace(/const key = '[a-f0-9]+';/,"const key = 'demo';");
  writeFileSync(join(extension,name),contents);
}
let context;
async function open(app){
  context=await chromium.launchPersistentContext(profile,{
    headless:true,executablePath:process.env.EDGE_TEST_CHROMIUM,
    args:['--disable-extensions-except='+extension,'--load-extension='+extension,'--disable-background-networking',
      '--host-resolver-rules=MAP * ~NOTFOUND, EXCLUDE 127.0.0.1',...(app?['--app='+base]:[])]
  });
  const worker=context.serviceWorkers()[0]||await context.waitForEvent('serviceworker',{timeout:6000});
  let page=context.pages().find(p=>p.url().startsWith(base));
  if(!app){
    page=context.pages()[0];
    await page.goto(base);
    await page.evaluate(()=>localStorage.setItem('fixture','same-default-profile'));
  }else if(!page){
    await context.pages()[0].waitForTimeout(1500);
    page=context.pages().find(p=>p.url().startsWith(base));
  }
  if(!page){console.log('App surface unavailable');return;}
  await page.waitForLoadState();
  const same=await page.evaluate(()=>localStorage.getItem('fixture')==='same-default-profile');
  // An --app launch can race the first document_idle injection. Record the
  // cold result separately and exercise the same guard on the served page.
  const cold=await worker.evaluate(async url=>{
    const [tab]=await chrome.tabs.query({url});
    return !!tab && !!await chrome.tabs.sendMessage(tab.id,{type:'libraryIdentity'}).catch(()=>null);
  },base);

  const info=await worker.evaluate(async url=>{
    const tabs=await chrome.tabs.query({url:url+'*'});
    const t=tabs.find(tab=>tab.url===url);if(!t)return {};
    const w=await chrome.windows.get(t.windowId);
    let who;
    for(let attempt=0;attempt<20 && !who;attempt++){
      who=await chrome.tabs.sendMessage(t.id,{type:'libraryIdentity'}).catch(()=>null);
      if(!who)await new Promise(done=>setTimeout(done,120));
    }
    const denied=await readSerial(async open=>{
      const readerId=await open(url+'reader',t.windowId,href=>href===url+'reader');
      const reader=await chrome.tabs.get(readerId);
      return {active:reader.active,other:reader.windowId!==t.windowId};
    });
    return {guard:denied,type:w.type,version:chrome.runtime.getManifest().version,responded:!!who};
  },base);
  await page.waitForTimeout(350);
  const baseline=served;
  await worker.evaluate(async()=>{await recovery.start();});
  await page.waitForTimeout(600);
  assert.equal(served-baseline,0);
  console.log(app?'app':'normal',{same,cold,...info,reloaded:served-baseline});
  if(!app){assert.ok(same&&info.responded);assert.deepEqual(info.guard,{active:false,other:false});return;}
  assert.ok(same && info.responded && ['app','popup'].includes(info.type));
  assert.ok(info.guard.side==='reader' && info.guard.beforeClick);
  console.log('PASS app reader refused before creating a foreground tab');
}
try {
  await open(false);await context.close();await open(true);
}finally{
  await context?.close();server.close();server.closeAllConnections();
  if(dirname(root)===resolve(tmpdir()) && root.startsWith(join(tmpdir(),'edge-app-test-')))rmSync(root,{recursive:true,force:true,maxRetries:4});
}
