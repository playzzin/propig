// Classic worker. Ownership records contain only Chrome-generated tab,
// window and document identifiers. A URL alone never gives us ownership.
globalThis.createRecovery=({catalog,readers,tabById,pattern,origin,tell,sleep,version,popup,onPopup,trigger,exchange})=>{
  const docs=new Map(),attempts=new Map(),pending=new Map(),events=[];
  const suspect=new Set();
  let boot,scheduled=false;
  const regular=t=>t?.incognito===false && Number.isInteger(t.id) && !t.discarded && t.url?.startsWith(origin+'/');
  function persist(){
    const owner=popup();
    return catalog.roles?.([...readers,...(owner?[owner.id]:[])].flatMap(id=>{
      const entry=docs.get(id);
      return entry?[{id,win:owner?.id===id?owner.win:entry.win,doc:entry.doc,reader:readers.has(id)}]:[];
    }));
  }
  function changed(id,remove=false){
    if(remove){docs.delete(id);attempts.delete(id);suspect.delete(id);}
    void persist();
  }
  function remember(sender){
    const t=sender.tab;
    if(!regular(t)||!sender.documentId)return;
    docs.set(t.id,{win:t.windowId,doc:sender.documentId});
    if(readers.has(t.id)||popup()?.id===t.id)void persist();
  }
  async function restore(){
    const entries=await catalog.roles?.();
    if(!Array.isArray(entries))return;
    for(const {id,win,doc,reader} of entries){
      const t=await tabById(id);
      if(!regular(t)||t.windowId!==win || t.pendingUrl || !doc)continue;
      if(reader && (t.active||t.audible||t.highlighted))continue;
      // A no-op addressed to this exact Chrome document prevents recycled
      // tab IDs after a browser restart from matching an obsolete record.
      const proof=await Promise.race([chrome.scripting.executeScript({target:{tabId:id,documentIds:[doc]},func:()=>true}).catch(()=>[]),sleep(1100)]);
      if(proof?.length!==1 || proof[0].documentId!==doc || proof[0].frameId!==0)continue;
      const w=await chrome.windows.get(win).catch(()=>null);
      const current=await tabById(id);
      if(!regular(current)||current.windowId!==win||current.pendingUrl||current.url!==t.url||w?.incognito!==false)continue;
      if(reader && w.type==='normal' && !current.active && !current.audible && !current.highlighted &&
          current.lastAccessed===t.lastAccessed){
        readers.add(id);
        await chrome.tabs.remove(id).catch(()=>{});
        readers.delete(id);
      }else if(!reader && w.type==='popup' && (await chrome.tabs.query({windowId:win})).length===1){
        docs.set(id,{win,doc});
        onPopup(id,win);
      }
    }
    await persist();
  }
  const timeout=async(promise,ms)=>Promise.race([promise.catch(()=>null),sleep(ms)]);
  async function attach(t,force=false){
    if(!regular(t)||readers.has(t.id)||t.pendingUrl || !chrome.scripting)return false;
    if(pending.has(t.id))return pending.get(t.id);
    if(force && attempts.get(t.id)?.count>=2)return false;
    const key=t.id;
    const task=(async()=>{
      // A stalled renderer can run every queued injection when it wakes.
      // Distinguish a missing receiver (rejected message) from a timeout.
      const late=Symbol();
      const answer=await Promise.race([tell(key,{type:'edgeReady'}).catch(()=>null),sleep(450).then(()=>late)]);
      if(answer===late)return false;
      if(answer?.version===version && answer.ready){
        // A single dropped snapshot is not a broken content script. A
        // persistent partial listener set still gets a bounded repair.
        if(!force || answer.engaged || !suspect.has(key)){
          if(force)suspect.add(key);
          return true;
        }
      }
      const last=attempts.get(key);
      if(last?.count>=2 || (last && Date.now()-last.at<900))return false;
      const current=await tabById(key);
      if(!regular(current) || current.url!==t.url || current.pendingUrl || current.windowId!==t.windowId || readers.has(key))return false;
      if(current.status==='loading' && !force)return false;
      attempts.set(key,{at:Date.now(),count:(last?.count||0)+1});
      const files=chrome.runtime.getManifest().content_scripts[0].js;
      const applied=await timeout(chrome.scripting.executeScript({target:{tabId:key,frameIds:[0]},files,world:'ISOLATED'}),1600);
      if(!applied?.[0])return false;
      docs.set(key,{win:t.windowId,doc:applied[0].documentId});
      await persist();
      return !!(await timeout(tell(key,{type:'edgeReady'}),500))?.ready;
    })().catch(()=>false).finally(()=>pending.delete(key));
    pending.set(key,task);
    return task;
  }
  async function start(){
    if(!boot)boot=(async()=>{
      await restore().catch(()=>{});
      const tabs=await chrome.tabs.query({url:pattern,discarded:false});
      await Promise.all(tabs.map(t=>attach(t)));
    })().catch(()=>{});
    return boot;
  }
  function update(versionWanted){
    if(scheduled || !/^\d+(?:\.\d+){2,3}$/.test(versionWanted)||versionWanted===version)return;
    scheduled=true;
    void (async()=>{
      // Let an active read close its own tab first. Never cancel an edit,
      // a touch offer, or an active surface for an extension update.
      const end=Date.now()+35000;
      while(readers.size && Date.now()<end)await sleep(250);
      if(readers.size){scheduled=false;return;}
      await persist();
      // Recheck the documents after any wait for a reader. The previous
      // heartbeat may predate a touch or the start of an open operation.
      const tabs=await chrome.tabs.query({url:pattern,discarded:false});
      const checks=await Promise.all(tabs.filter(t=>regular(t)&&!readers.has(t.id))
        .map(t=>timeout(tell(t.id,{type:'edgeReady'}),420)));
      const engaged=checks.some(answer=>answer?.engaged) || readers.size>0;
      const permit=await exchange({version,want:versionWanted,engaged},'apply-update');
      if(permit?.ok)chrome.runtime.reload();
      else scheduled=false;
    })().catch(()=>{scheduled=false;});
  }
  const record=item=>{
    events.push(item);
    if(events.length>20)events.shift();
    if(events.length===1)void flush();
  };
  let sending=false;
  async function flush(){
    if(sending)return;
    sending=true;
    try{
      while(events.length){
        const part=events.splice(0);
        await exchange({events:part},'navigation');
      }
    }catch{ /* No URLs or diagnostics on disk. */ }finally{sending=false;}
  }
  chrome.tabs.onUpdated.addListener((id,change,t)=>{
    if(change.status==='loading'){attempts.delete(id);suspect.delete(id);}
    if(!regular(t) || readers.has(id))return;
    if(t.pendingUrl && (change.status==='loading'||change.pendingUrl)){
      let path='external';
      try{const dest=new URL(t.pendingUrl);if(dest.origin===origin)path='/'+dest.pathname.split('/')[1];}catch{ /* ignored */ }
      record({kind:'pending',at:Date.now(),path});
    }
    if(change.status==='complete')trigger();
  });
  return {start,remember,changed,attach,update,record,healthy(id){attempts.delete(id);suspect.delete(id);},
    recovering:id=>pending.has(id)||(attempts.get(id)?.count||0)<2};
};
