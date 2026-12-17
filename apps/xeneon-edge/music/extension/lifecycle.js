// One listener set per isolated world. A DOM event also reaches the old
// world after extension reload. It carries no data and only retires listeners.
(()=>{
  const event='edge-music-dispose-v1';
  document.dispatchEvent(new Event(event));
  const controller=new AbortController(),{signal}=controller;
  const retire=()=>controller.abort();
  function cleanup(fn){signal.addEventListener('abort',fn,{once:true});}
  const active=()=>{
    try{if(!signal.aborted && chrome.runtime.id)return true;}catch{ /* invalidated */ }
    retire();return false;
  };
  document.addEventListener(event,retire,{once:true,signal});
  const timer=setInterval(active,1000);
  cleanup(()=>clearInterval(timer));
  function listen(fn){
    const handler=(...args)=>active()?fn(...args):undefined;
    chrome.runtime.onMessage.addListener(handler);
    cleanup(()=>{try{chrome.runtime.onMessage.removeListener(handler);}catch{ /* invalidated */ }});
  }
  const version=chrome.runtime.getManifest().version;
  const life=globalThis.edgeLife={signal,listen,cleanup,version,active,ready:false};
  listen((m,sender,reply)=>{
    if(sender.id===chrome.runtime.id && m.type==='edgeReady')reply({ready:life.ready,version,engaged:!!life.control?.() ||
      (document.visibilityState==='visible' && (!!navigator.userActivation?.isActive || performance.now()-lastInput<5000))});
  });
  // 1.6.x has no retirement listener. Only remove its exact return overlay
  // and its adjacent private stylesheet. Its own pulse timeout stops its listeners.
  let legacyRemoved=false;
  for(const host of document.querySelectorAll('div[popover="manual"]')){
    const root=host.shadowRoot;
    if(root?.querySelector('button.back[aria-label="위젯으로"]') && root.querySelector('.pad .keys') &&
        root.querySelector('.notice') && host.style.zIndex==='2147483647'){
      const style=host.previousElementSibling;
      if(style?.tagName==='STYLE' && style.textContent.includes('--ytmusic-guide-mini-width:96px!important') &&
        style.textContent.includes('ytmusic-playlist-add-to-option-renderer'))style.remove();
      legacyRemoved=true;host.remove();
    }
  }
  // DOM presence only, including idle pages without a usable player snapshot.
  // Do not infer or enumerate listeners in another extension world.
  life.page=()=>{
    const bar=document.querySelector('ytmusic-player-bar');
    const progress=bar?.querySelector('#progress-bar')||document.querySelector('#progress-bar');
    const count=selector=>bar?.querySelectorAll(selector).length||0;
    const guides=[...document.querySelectorAll('ytmusic-guide-entry-renderer')].filter(row=>
      !row.closest('[hidden],[inert],[aria-hidden=true]') && (!row.checkVisibility || row.checkVisibility({visibilityProperty:true})));
    const rows=new Set();
    for(const row of guides){
      const playlist=row.querySelector('a[href*="/playlist?list="]');
      const id=playlist && new URLSearchParams(playlist.search).get('list');
      if(id || row.querySelector('ytmusic-playlist-play-button-renderer'))
        rows.add(id || row.querySelector('.title')?.textContent.trim() || row);
    }
    const overlays=[...document.querySelectorAll('div[popover="manual"]')].filter(el=>
      el.shadowRoot?.querySelector('button.back[aria-label="위젯으로"]'));
    const activation=navigator.userActivation;
    return {contentVersion:version,playerBar:!!bar,progressBar:!!progress,slider:!!progress?.querySelector('#sliderBar'),
      ariaValueMax:Number(progress?.getAttribute('aria-valuemax'))>0,play:count('#play-pause-button,.play-pause-button'),
      previous:count('#previous-button,.previous-button'),next:count('#next-button,.next-button'),
      guidePlaylists:rows.size,guideEntries:guides.length,queueRows:document.querySelectorAll('ytmusic-player-queue-item').length,
      hasBeenActive:!!activation?.hasBeenActive,isActive:!!activation?.isActive,visible:document.visibilityState==='visible',
      control:!!life.control?.(),
      recent:document.visibilityState==='visible' && performance.now()-lastInput<5000,
      legacyRemnants:overlays.length>1 || overlays.some(el=>!el.hasAttribute('data-edge-music')),legacyRemoved};
  };
  const report=detail=>{
    if(!active())return;
    try{chrome.runtime.sendMessage({type:'edgeNavigation',at:Date.now(),...detail}).catch(()=>{});}catch{retire();}
  };
  // Never log query strings, record IDs, search text or other origins.
  const path=url=>{
    try{
      const dest=new URL(url);
      if(dest.origin!==location.origin)return 'external';
      return ['','watch','search','browse','playlist','library','channel','explore'].includes(dest.pathname.split('/')[1])?
        '/'+dest.pathname.split('/')[1]:'other';
    }catch{return 'other';}
  };
  // A delegated click can use location APIs, which report userInitiated=false.
  // Allow a short asynchronous follow-up only while the page stays visible.
  let lastInput=-Infinity;
  const gesture=e=>{
    if(!e.isTrusted || e.composedPath().some(el=>el?.hasAttribute?.('data-edge-music')))return;
    if(document.visibilityState==='visible')lastInput=performance.now();
  };
  document.addEventListener('visibilitychange',()=>{if(document.hidden)lastInput=-Infinity;},{signal});
  for(const type of ['pointerdown','click','keydown','input','submit'])window.addEventListener(type,gesture,{capture:true,signal});
  window.navigation?.addEventListener('navigate',e=>{
    if(!active())return;
    const cross=e.navigationType==='reload'||!e.destination.sameDocument;
    const recent=document.visibilityState==='visible' && performance.now()-lastInput<5000;
    const stop=cross && e.cancelable && !e.userInitiated && !recent && !!life.hasSong?.();
    if(stop)e.preventDefault();
    report({kind:'navigate',path:path(e.destination.url),mode:e.navigationType,user:e.userInitiated,recent,blocked:stop});
  },{signal,capture:true});
  window.addEventListener('beforeunload',()=>report({kind:'beforeunload'}),{signal,capture:true});
})();
