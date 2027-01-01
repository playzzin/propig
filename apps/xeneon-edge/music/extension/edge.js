// Only the worker can receive a display lease. Never accept routes, window
// identifiers or geometry from a page or a content script.
globalThis.edgeDisplay=({exchange,pattern,musicOrigin,tell,sleep,readers,choosePlayer,run,select,target,bound,revealed,restore,ready})=>{
  let saved,current;
  const tabById=id=>chrome.tabs.get(id).catch(()=>null);
  const music=t=>t && !t.incognito && !t.pendingUrl && !t.discarded && t.url?.startsWith(musicOrigin+'/');
  // A browser-owned confirmation may have a pending destination. While
  // inspecting only that dialog, pin the last committed Music document.
  const matches=(t,item)=>music(t) || !!(item.dialog && item.inspect && item.reuse && t?.pendingUrl &&
    t.pendingUrl===item.pending && !t.incognito && !t.discarded && t.url===item.url && t.url?.startsWith(musicOrigin+'/'));
  const ask=(id,type,data={})=>Promise.race([
    tell(id,{type,...data}).catch(()=>null), sleep(1100).then(()=>null)
  ]);
  const send=(item,step,error)=>exchange({ticket:item.ticket,step,error,...(step==='recover' && item.restored?{restored:true}:{})},'edge-window');
  async function check(item,step){
    if(current!==item)throw Error('closed');
    const answer=await send(item,step);
    if(!answer.ok)throw Error(answer.error);
    if(current!==item)throw Error('closed');
  }
  async function single(item){
    const tabs=await chrome.tabs.query({windowId:item.win});
    return tabs.length===1 && tabs[0].id===item.id && tabs[0].active && matches(tabs[0],item);
  }
  let returning,rescue,inspecting,observed='none',lastReturn='none';
  const snapshot=()=>({
    phase:returning?'returning':current?(current.timer?'active':'opening'):rescue?'returnOnly':'idle',
    popup:observed,lastReturn
  });
  // Only a popup we bound, or recovered by Chrome document ID. Never adopt
  // another Music window based on its title, position or visibility.
  async function owned(owner){
    if(!owner || restore?.()!==owner)return;
    const win=await chrome.windows.get(owner.win).catch(()=>null);
    if(!win || win.type!=='popup' || win.incognito!==false || !await single(owner) || restore()!==owner)return;
    return win.state;
  }
  function endRescue(){
    const old=rescue;
    rescue=undefined;
    if(old)void ask(old.id,'surfaceEnd',{ticket:old.ticket});
  }
  async function verifyReturn(item){
    const owner=restore?.();
    if(!owner || owner.id!==item.id || owner.win!==item.win || item.borrowed)return 'unverified';
    // DisplayHost releases topmost and posts an asynchronous minimize.
    // Do not report completion until Chrome has observed the transition.
    if(!item.passive)await sleep(140);
    const mode=await owned(owner);
    if(mode==='minimized'){observed=mode;return 'minimized';}
    if(mode!=='fullscreen' || !item.doc || (await ask(item.id,'surfaceInfo'))?.doc!==item.doc ||
       await owned(owner)!=='fullscreen')return 'unverified';
    await chrome.windows.update(item.win,{state:'minimized'}).catch(()=>{});
    const ok=await waitFor(async()=>await owned(owner)==='minimized',550);
    if(ok){observed='minimized';return 'recovered';}
    return 'unconfirmed';
  }
  // A user can restore the parked popup through Windows, or the worker
  // can restart after the native lease ended. Give this exact popup a
  // return control only. Never focus, move, navigate or elevate it.
  async function audit(){
    if(current || returning || inspecting)return;
    const owner=restore?.();
    if(!owner){observed='none';endRescue();return;}
    inspecting=true;
    const valid=()=>!current && !returning && restore()===owner;
    try{
      const mode=await owned(owner);
      if(!valid())return;
      observed=mode==='minimized'||mode==='fullscreen'?mode:mode?'other':'unknown';
      if(mode!=='fullscreen'){endRescue();return;}
      if(rescue && rescue.owner===owner){
        const reply=await ping(rescue,'surfacePulse');
        if(!valid() || (reply?.live && reply.doc===rescue?.doc))return;
      }
      endRescue();
      const info=await ask(owner.id,'surfaceInfo');
      if(!info?.doc || !valid() || await owned(owner)!=='fullscreen' || !valid())return;
      const item={...owner,owner,passive:true,doc:info.doc,ticket:crypto.randomUUID()};
      rescue=item;
      const reply=await ask(item.id,'surfaceStart',{ticket:item.ticket,doc:item.doc,returnOnly:true});
      if(rescue===item && (!valid() || reply?.doc!==item.doc))endRescue();
    }finally{inspecting=false;}
  }
  function stop(item,why,reason){
    if(returning || !item || (current!==item && rescue!==item))return returning;
    const task=closeSurface(item,why,reason).catch(()=>{lastReturn='unconfirmed';}).finally(()=>{
      returning=undefined;
      void audit().catch(()=>{});
    });
    returning=task;
    return task;
  }
  async function closeSurface(item,why,reason){
    if(item.passive)rescue=undefined;
    else current=null;
    const held=saved;
    clearInterval(item.timer);
    if(why==='hide' && !item.passive && !await single(item).catch(()=>false))why='detach';
    if(why!=='hide' || item.borrowed)saved=null;
    if(why==='hide' && held?.id===item.id) {
      const tab=await tabById(item.id);
      if(music(tab) && tab.windowId===item.win)held.url=tab.url;
    }
    const result=item.passive?{ok:true}:await send(item,why,reason).catch(()=>null);
    if(why==='hide')lastReturn=await verifyReturn(item).catch(()=>'unconfirmed');
    else lastReturn=why==='detach'?'detached':'aborted';
    if(item.id)void ask(item.id,'surfaceEnd',{ticket:item.ticket});
    if(!result?.ok && held===saved)saved=null;
    // Only a stranded, still-identical extension page can be closed.
    if(item.blank){
      const blank=await tabById(item.blank);
      if(blank?.windowId===item.win && blank.url===item.markerUrl && !blank.pendingUrl)
        await chrome.tabs.remove(blank.id).catch(()=>{});
    }
  }
  chrome.runtime.onMessage.addListener((m,sender,reply)=>{
    const item=current || rescue;
    if(m.type!=='surfaceBack' || !item || m.ticket!==item.ticket || sender.id!==chrome.runtime.id ||
       sender.frameId!==0 || sender.tab?.id!==item.id || sender.tab.windowId!==item.win)return;
    void stop(item,'hide');reply({ok:true});
  });
  // Only the exact tab Chrome still reports as the sole Music document.
  // No DOM calls, new targets, navigation, activation of other tabs or reload.
  async function existing(item){
    if(current!==item)throw Error('closed');
    const tabs=await chrome.tabs.query({windowId:item.win});
    if(current!==item)throw Error('closed');
    if(tabs.length!==1)throw Error('tabs');
    const t=tabs[0];
    if(!matches(t,item) || !t.active || t.id!==item.id || t.windowId!==item.win || t.url!==item.url)throw Error('changed');
    return t;
  }
  async function recover(item){
    await existing(item);
    const win=await chrome.windows.get(item.win);
    if(win.incognito!==false || !['normal','popup'].includes(win.type))throw Error('identify');
    // A persisted, document-proven popup remains ours after rebinding.
    item.restored=win.type==='popup' && restore?.()?.id===item.id && restore().win===item.win;
    item.borrowed=!item.restored;
    const hex=item.marker.replaceAll('-','');
    const byte=i=>parseInt(hex.slice(i,i+2),16);
    // A title challenge cannot be written while the renderer is blocked.
    // The helper independently measures both sizes on one pre-existing HWND.
    let normal,requested;
    try{
      if(win.state!=='normal'){
        await existing(item);
        await chrome.windows.update(item.win,{state:'normal'});
        if(!await waitFor(async()=>(await chrome.windows.get(item.win)).state==='normal',700))throw Error('bounds');
      }
      normal=await chrome.windows.get(item.win);
      if(normal.state!=='normal')throw Error('bounds');
      for(let n=0;n<2;n++){
        const width=(n?1100:760)+2*(byte(n*4)%128);
        const height=(n?560:420)+2*(byte(n*4+2)%64);
        await existing(item);
        requested={width,height};
        await chrome.windows.update(item.win,requested);
        if(!await waitFor(async()=>{
          const w=await chrome.windows.get(item.win);
          return w.state==='normal' && Math.abs(w.width-width)<=2 && Math.abs(w.height-height)<=2;
        },650))throw Error('bounds');
        await existing(item);
        await check(item,n?'recover':'measure');
        await existing(item);
      }
    }catch(error){
      // Undo only our own challenge, never a user's resize or tab switch.
      try{
        const w=await chrome.windows.get(item.win);
        if(requested && w.state==='normal' && Math.abs(w.width-requested.width)<=2 && Math.abs(w.height-requested.height)<=2){
          await existing(item);
          const {left,top,width,height}=normal;
          await chrome.windows.update(item.win,{left,top,width,height});
          if(win.state!=='normal'){
            await existing(item);
            await chrome.windows.update(item.win,{state:win.state});
          }
        }
      }catch{ /* No further changes when the original window cannot be verified. */ }
      throw error;
    }
  }
  const ping=(item,type)=>Promise.race([
    tell(item.id,{type,ticket:item.ticket}).catch(()=>null),sleep(370).then(()=>null)
  ]);
  async function unresponsive(item){
    const tab=await existing(item);
    if(!item.blocked){
      item.blocked=Date.now();
      revealed(tab);
    }
    // Without a renderer the in-page Back button cannot run. The native
    // Esc path and watchdog stay active, with a bounded exposure as backup.
    if(Date.now()-item.blocked>60000)return stop(item,'hide');
    await check(item,'beat');
    const info=await ping(item,'surfaceInfo');
    if(!info?.doc || current!==item)return;
    await existing(item);
    if(item.doc && info.doc!==item.doc)return stop(item,'hide');
    const reply=await ask(item.id,'surfaceStart',{ticket:item.ticket,doc:info.doc});
    if(reply?.doc!==info.doc)return;
    item.doc=info.doc;
    item.inspect=false;
    item.blocked=0;
  }
  async function watch(item){
    if(current!==item || item.checking)return;
    item.checking=true;
    try{
      if(item.inspect)return await unresponsive(item);
      if(!await single(item))return await stop(item,'detach');
      const reply=await ping(item,'surfacePulse');
      if(!reply){
        const t=await tabById(item.id);
        if(!music(t) || t.windowId!==item.win)return await stop(item,'detach');
        item.url=t.url;
        item.inspect=true;
        return await unresponsive(item);
      }
      if(reply.doc!==item.doc || reply.live!==true)return await stop(item,'hide');
      await check(item,'beat');
    }catch(error){await stop(item,['tabs','changed'].includes(error.message)?'detach':'abort','closed');}
    finally{item.checking=false;}
  }
  chrome.tabs.onActivated.addListener(({tabId,windowId})=>{
    if(current?.timer && current.win===windowId && current.id!==tabId)void stop(current,'detach');
  });
  chrome.tabs.onDetached.addListener(id=>{
    if(current?.timer && current.id===id)void stop(current,'detach');
    if(saved?.id===id)saved=null;
  });
  chrome.tabs.onRemoved.addListener(id=>{
    if(current?.id===id)void stop(current,'detach');
    if(saved?.id===id)saved=null;
  });
  chrome.windows.onBoundsChanged?.addListener(win=>{
    const item=current;
    if(item?.timer && item.win===win.id && win.state!=='fullscreen'){
      // A delayed bounds notification can describe the earlier prepare step.
      void chrome.windows.get(win.id).then(latest=>{
        if(current===item && latest.state!=='fullscreen')void stop(item,'hide');
      }).catch(()=>{if(current===item)void stop(item,'detach');});
    }
  });
  const players=async()=> (await chrome.tabs.query({url:pattern})).filter(t=>t.incognito===false && !readers.has(t.id));
  async function waitFor(fn,ms=1800){
    const until=Date.now()+ms;
    do{const r=await fn();if(r)return r;await sleep(35);}while(Date.now()<until);
  }
  async function open(item){
    if(returning)await Promise.race([returning,sleep(1200)]);
    if(current || returning)return send(item,'abort','busy');
    endRescue();
    current=item;
    try{
      await check(item,'accept');
      const list=await players();
      if(!list.length && item.inspect)throw Error('changed');
      let choice;
      if(item.inspect && item.route?.dialog){
        const tab=list.find(t=>t.id===saved?.id && t.windowId===saved.win);
        if(!item.reuse || !tab || !tab.active || tab.url!==saved.url || !saved.doc)throw Error('changed');
        item.dialog=true;item.pending=tab.pendingUrl;item.url=tab.url;
        choice={tab,inspect:true};
      }else choice=list.length?await choosePlayer(list,item.inspect):null;
      const player=choice?.tab;
      if(player){
        if(!matches(player,item) || (target() && list.some(t=>t.id===target()) && target()!==player.id))throw Error('player');
        const before=choice.inspect ? null : await ask(player.id,'surfaceInfo');
        item.inspect=!!item.inspect || !before?.doc;
        item.doc=item.dialog?saved.doc:before?.doc;
        item.id=player.id;
        item.url=player.url;
        item.win=player.windowId;
      }
      if(item.reuse){
        if(!saved || !player || saved.id!==player.id || player.windowId!==saved.win)throw Error('identify');
        if(!await single(item))throw Error('tabs');
        if(item.inspect)await existing(item);
      }else if(item.inspect || (player && restore?.()?.id===player.id && restore().win===player.windowId)){
        saved=null;
        await recover(item);
      }else{
        saved=null;
        if(player){
          // Only this confirmed Music tab moves. Extra tabs in a previous
          // normal window, including ones opened externally, stay there.
          const same=await tabById(player.id);
          if(!music(same) || same.windowId!==player.windowId || (await ask(player.id,'surfaceInfo'))?.doc!==item.doc)
            throw Error('player');
          if(current!==item)throw Error('closed');
          const win=await chrome.windows.create({type:'popup',tabId:player.id,focused:false,state:'minimized'}).catch(()=>{throw Error('popup');});
          item.win=win.id;
          if(win.type!=='popup' || win.incognito!==false || win.tabs?.length!==1 ||
             win.tabs[0].id!==player.id || !await single(item))throw Error('identify');
          select(player.id);
          const marker=async()=>{
            const [tab]=await chrome.tabs.query({windowId:win.id});
            return current===item && tab?.id===item.id && tab.title==='EdgeMusic-'+item.marker &&
              await single(item) && (await ask(item.id,'surfaceInfo'))?.doc===item.doc;
          };
          const proof={doc:item.doc,marker:item.marker};
          try{
            if((await ask(item.id,'surfaceMark',proof))?.doc!==item.doc || !await waitFor(marker))throw Error('identify');
            await check(item,'bind');
            if(!await marker())throw Error('identify');
          }finally{
            await ask(item.id,'surfaceUnmark',proof);
          }
        }else{
          item.markerUrl=chrome.runtime.getURL('identify.html#'+item.marker);
          const win=await chrome.windows.create({type:'popup',url:item.markerUrl,focused:false,state:'minimized'}).catch(()=>{throw Error('popup');});
          item.win=win.id;
          item.blank=win.tabs?.[0]?.id;
          if(win.type!=='popup' || win.incognito!==false || !item.blank || win.tabs.length!==1)throw Error('identify');
          const marker=async()=>{
            const tabs=await chrome.tabs.query({windowId:item.win});
            const t=tabs[0];
            return tabs.length===1 && t.id===item.blank && !t.pendingUrl && t.url===item.markerUrl &&
              t.title==='EdgeMusic-'+item.marker && t.status==='complete';
          };
          if(!await waitFor(marker))throw Error('identify');
          await check(item,'bind');
          // A cold press can create the first Music document, never a second.
          if((await players()).length || !await marker() || current!==item)throw Error('player');
          item.id=item.blank;item.blank=null;item.created=true;
          const cold=item.route?.cold && item.route.view==='playlist' &&
            /^(?:PL[\w-]{8,120}|LM|OLAK5uy[\w-]{5,130}|RD[\w-]{6,130})$/.test(item.route.album);
          await chrome.tabs.update(item.id,{url:musicOrigin+(cold?'/playlist?list='+item.route.album:'/')});
          select(item.id);
          void run();
          const info=await waitFor(()=>ask(item.id,'surfaceInfo'),6500);
          if(!info?.doc)throw Error('player');
          item.doc=info.doc;
        }
      }
      if(!await single(item))throw Error('tabs');
      if(item.inspect)await existing(item);
      else if((await ask(item.id,'surfaceInfo'))?.doc!==item.doc)throw Error('player');
      if(!item.reuse && !item.borrowed)bound(item.id,item.win);
      if(item.created && item.route?.cold && item.route?.quiet){
        // Only the new, still-minimized popup. Keep its verified binding for
        // a later gesture without showing it or taking focus.
        const tab=await tabById(item.id);
        if(!matches(tab,item) || tab.windowId!==item.win || current!==item)throw Error('changed');
        await check(item,'park');
        saved={id:item.id,win:item.win,url:tab.url,doc:item.doc};
        current=null;return;
      }
      await check(item,'prepare');
      if(!await waitFor(async()=>current===item && (await send(item,'check')).ok,650))throw Error('bounds');
      if(current!==item || !await single(item))throw Error('tabs');
      const win=await chrome.windows.get(item.win);
      if((win.type!=='popup' && !(item.borrowed && win.type==='normal')) || win.incognito!==false)throw Error('identify');
      if(item.inspect)await existing(item);
      if(win.state!=='fullscreen')await chrome.windows.update(item.win,{state:'fullscreen'});
      if(!await waitFor(async()=>current===item && (await chrome.windows.get(item.win)).state==='fullscreen',900))throw Error('bounds');
      if(!await single(item))throw Error('tabs');
      if(item.inspect)await existing(item);
      else{
        const reply=await ask(item.id,'surfaceStart',{ticket:item.ticket,doc:item.doc});
        if(reply?.doc!==item.doc)throw Error('player');
      }
      if(current!==item)throw Error('closed');
      if(item.inspect)await existing(item);
      await chrome.windows.update(item.win,{focused:true});
      if(item.inspect)await existing(item);
      await check(item,'show');
      if(item.inspect){
        const t=await existing(item);
        item.blocked=Date.now();
        revealed(t);
      }
      if(!item.borrowed){
        const tab=await tabById(item.id);
        if(current!==item || !matches(tab,item) || tab.windowId!==item.win)throw Error('changed');
        saved={id:item.id,win:item.win,url:tab.url,doc:item.doc};
      }
      observed=item.borrowed?'other':'fullscreen';
      item.timer=setInterval(()=>void watch(item),350);
      if(!item.inspect && !item.route?.cold)void ask(item.id,'surfaceRoute',{ticket:item.ticket,route:item.route});
    }catch(error){
      await stop(item,['tabs','changed'].includes(error.message)?'detach':'abort',error.message);
    }
  }
  async function listen(){
    await ready?.();
    await audit().catch(()=>{});
    for(;;){
      try{
        const item=await exchange({version:chrome.runtime.getManifest().version,autoUpdate:!!chrome.scripting},'edge-next');
        if(item.ticket)await open(item);
        if(item.error || item.applyVersion)await sleep(850);
      }catch{await sleep(1100);}
    }
  }
  void listen();
  // A trusted tap on the already leased surface. Never route to another tab.
  const touch=async(id,request,job,scope)=>{
    if(current?.created && current.route?.quiet)await waitFor(()=>!current || !!current.timer,8500);
    if(!current){
      const shown=await exchange({nonce:job.nonce},'gesture',14500).catch(()=>null);
      if(!shown?.ok)return {error:shown?.error||'manualPlay'};
    }
    const item=current;
    if(item && !item.timer)await waitFor(()=>current!==item || !!item.timer,9000);
    if(!item || current!==item || !item.timer || item.id!==id || item.inspect || !item.doc || !await single(item))return {error:'manualPlay'};
    const left=job.expires-Date.now()-2500;
    if(left<=0)return {error:'timeout'};
    return await Promise.race([
      tell(id,{type:'surfaceTouch',doc:item.doc,ticket:item.ticket,scope,request,expires:job.expires-2200}).catch(()=>null),
      sleep(left).then(()=>null)
    ]) || {error:'manualPlay'};
  };
  setInterval(()=>{if(restore?.() || rescue)void audit().catch(()=>{});},850);
  return Object.assign(touch,{snapshot,audit});
};
