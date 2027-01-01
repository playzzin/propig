// This isolated-world script remains inert until the worker proves ownership
// of the one Edge window. Nothing is added to ordinary tabs.
(()=>{
  const doc=crypto.randomUUID();
  if(globalThis.edgeLife)globalThis.edgeLife.control=()=>!!host?.isConnected;
  let routing,ticket,expires,host,root,style,observer,input,keyboard,noteTimer,trip;
  const isShown=node=>node && !node.closest('[hidden],[inert],[aria-hidden=true]') &&
    node.getBoundingClientRect().width>0 && getComputedStyle(node).visibility==='visible';
  const searchBox='ytmusic-search-box input:not([type=hidden]),ytmusic-search-box-renderer input:not([type=hidden])';
  const fields=searchBox+',ytmusic-playlist-form #title-input input';
  const available=el=>el?.matches?.(fields) && !el.readOnly && !el.disabled;
  const el=(tag,text,cls)=>{
    const node=document.createElement(tag);node.textContent=text||'';node.className=cls||'';return node;
  };
  let dismissTouch;
  async function offerTouch({ticket:offer,request,scope,expires},reply){
    const life=globalThis.edgeLife;
    const valid=()=>ticket===offer && root && life?.active() && Date.now()<expires;
    if(!valid() || !request || dismissTouch)return reply({error:'busy'});
    const badge=life.badge(),known=await globalThis.edgeIdentity();
    if(!valid() || !badge || badge!==life.badge() || known!==scope || known==='out')return reply({error:'account'});
    const matches=p=>p?.snapshot.id===request.id && (!request.list || p.snapshot.list===request.list);
    // The normal path already routed the player. Never navigate from a retry.
    if(request.type!=='resume' || request.doc!==life.docToken || !matches(life.player())){
      reply({error:'trackChanged'});return back();
    }
    fold();
    const tap=el('button','','activate');
    tap.append(el('span','▶'),el('strong','화면 아무 곳이나 한 번 눌러 주세요'));
    root.append(tap);
    let timer,poll,settled=false,first,deadline=expires;
    const answer=value=>{if(!settled){settled=true;reply(value);}};
    const close=()=>{
      clearTimeout(timer);clearInterval(poll);tap.remove();dismissTouch=null;
      answer({error:'cancelled'});
    };
    const stop=error=>{
      answer({error});close();
      if(ticket===offer)back();
    };
    dismissTouch=close;
    timer=setTimeout(()=>stop('paused'),Math.max(0,expires-Date.now()));
    tap.onclick=e=>{
      if(!e.isTrusted || !valid() || tap.disabled)return;
      e.preventDefault();e.stopPropagation();
      const current=life.player();
      if(life.badge()!==badge || !matches(current))return stop('trackChanged');
      tap.disabled=true;
      tap.querySelector('strong').textContent='재생 준비 중…';
      deadline=Math.min(expires,Date.now()+10500);
      // Execute inside the trusted gesture, before waiting for anything.
      if(current.media.paused)current.media.play().catch(()=>{if(!settled)stop('paused');});
    };
    // A delayed start may also arrive while Chrome is raising the window.
    poll=setInterval(()=>{
      if(!valid() || Date.now()>=deadline)return stop('paused');
      const current=life.player();
      if(badge!==life.badge() || !matches(current))return stop('trackChanged');
      const next=current.snapshot;
      if(!next.playing || !next.duration){first=undefined;return;}
      if(first===undefined){first=next.position;return;}
      if(next.position<=first+.05)return;
      clearInterval(poll);clearTimeout(timer);
      answer({ok:true,firstPlay:tap.disabled?'touch':'direct'});
      tap.disabled=true;tap.querySelector('strong').textContent='재생 중';
      timer=setTimeout(()=>{if(valid())back();else close();},1200);
    },140);
  }
  function finish(){
    dismissTouch?.();
    clearTimeout(expires);clearTimeout(noteTimer);
    routing?.abort();trip?.abort();observer?.disconnect();
    keyboard?.destroy();keyboard=input=null;
    host?.remove();style?.remove();host=style=root=null;ticket=null;
  }
  function back(){
    if(!ticket)return;
    const message={type:'surfaceBack',ticket};
    // Keep the control until the worker confirms release. Losing a request
    // must not strand the user on a fullscreen page with no way back.
    const failed=()=>{if(ticket===message.ticket)hint('돌아가지 못했어요. 위젯으로를 다시 눌러 주세요.');};
    try{chrome.runtime.sendMessage(message).then(answer=>{if(!answer?.ok)failed();},failed);}catch{failed();}
  }
  function pulse(){clearTimeout(expires);expires=setTimeout(finish,2600);}
  function hint(text){
    if(!root)return;
    const note=root.querySelector('.notice');
    note.hidden=false;note.textContent=text;
    clearTimeout(noteTimer);noteTimer=setTimeout(()=>{note.hidden=true;},4800);
  }
  function fold(){
    if(!root)return;
    keyboard?.destroy();input=keyboard=null;
    root.querySelector('.pad').hidden=true;
  }
  function showKeys(field){
    if(!available(field) || !root)return;
    if(field===input)return;
    fold();input=field;
    const panel=root.querySelector('.pad'),keys=root.querySelector('.keys');
    panel.hidden=false;
    const search=field.matches(searchBox);
    const submit=()=>{
      if(input!==field)return;
      field.focus({preventScroll:true});fold();
      if(search)enter(field);
      else field.blur();
    };
    keyboard=window.edgeKeyboard(keys,field,submit,()=>{
      field.dispatchEvent(new InputEvent('input',{bubbles:true,composed:true,inputType:'insertText'}));
    },search?'검색':'완료',true);
  }
  // Never fall back to assigning location, reloading, or dispatching a
  // synthetic history entry. Permit only Music's in-document navigation.
  function sameDocument(action){
    if(!window.navigation){hint('음악을 유지하려면 화면에서 직접 선택해 주세요.');return;}
    routing?.abort();
    const scope=routing=new AbortController();
    const options={signal:scope.signal,capture:true};
    // Music can resolve a route asynchronously. Guard the default navigation
    // until the user's next gesture, including delayed location redirects.
    window.navigation.addEventListener('navigate',e=>{
      if(!e.destination.sameDocument && !e.hashChange && e.cancelable)e.preventDefault();
    },options);
    for(const type of ['pointerdown','keydown'])window.addEventListener(type,e=>{
      if(e.isTrusted)scope.abort();
    },options);
    setTimeout(()=>scope.abort(),4200);
    action();
  }
  function enter(field){
    sameDocument(()=>{
      const start=location.href;
      const key=type=>field.dispatchEvent(new KeyboardEvent(type,{
        key:'Enter',code:'Enter',keyCode:13,which:13,charCode:13,
        bubbles:true,composed:true,cancelable:true
      }));
      key('keydown');
      // Music submits on keypress. A handler that already navigated on
      // keydown must not get a second submission.
      if(location.href===start && field.isConnected)key('keypress');
      key('keyup');
    });
  }
  const excluded='ytmusic-player-bar,ytmusic-player-queue,ytmusic-play-button-renderer,ytmusic-menu-renderer,'+
    'ytmusic-like-button-renderer,ytmusic-playlist-play-button-renderer,#play-button,button,a[role="button"],'+
    '[role="button"][aria-label="재생"],[role="button"][aria-label="Play"]';
  function safeNode(node){
    if(!isShown(node) || node.closest(excluded) || node.matches('[disabled],[aria-disabled=true]'))return false;
    const name=node.getAttribute('aria-label') || node.getAttribute('title') || '';
    return !/(?:^|\s)(?:재생|play)(?:$|\s)/i.test(name.trim());
  }
  function follow(node){
    // Only invoke the site's own handler. A plain link must never replace the player document.
    const prevent=e=>e.preventDefault();
    window.addEventListener('click',prevent);
    try{sameDocument(()=>node.click());}finally{window.removeEventListener('click',prevent);}
    return true;
  }
  const sameList=(url,album)=>{
    const q=new URLSearchParams(url.search);
    return url.pathname==='/playlist' && !q.has('v') && q.getAll('list').length===1 && q.get('list')===album;
  };
  function navigateLink(path,album){
    const links=[...document.querySelectorAll('a[href]')].filter(a=>
      a.origin===location.origin && a.pathname===path && (!a.target || a.target==='_self') &&
      !a.hasAttribute('download') && !new URLSearchParams(a.search).has('v') &&
      (!album || sameList(a,album)) && safeNode(a));
    const link=links.find(a=>a.closest('ytmusic-guide-entry-renderer'))||links[0];
    return !!link && follow(link);
  }
  // Compare rendered text only. A label never becomes a selector or a URL.
  function guide(names){
    const entry='ytmusic-guide-entry-renderer';
    const matches=[...document.querySelectorAll(entry)].filter(row=>
      [...row.querySelectorAll('.title')].some(label=>label.closest(entry)===row && isShown(label) &&
        names.includes(label.textContent.trim())));
    if(matches.length!==1)return {ambiguous:matches.length>1};
    const row=matches[0];
    const items=[...row.querySelectorAll('tp-yt-paper-item')].filter(node=>node.closest(entry)===row && safeNode(node));
    if(items.length!==1)return {ambiguous:items.length>1};
    // Do not click a descendant button, including a playlist's hover play button.
    const item=items[0];
    if(item.closest('a[href]') || item.querySelector('a[href]'))return {};
    return {item};
  }
  globalThis.edgeGuideEntry=title=>guide([title]).item;
  const inLibrary=()=>['/library','/library/playlists'].includes(location.pathname);
  function openLibrary(){
    if(inLibrary())return true;
    const {item}=guide(['보관함','Library']);
    return item?follow(item):navigateLink('/library') || navigateLink('/library/playlists');
  }
  async function navigate(route){
    const lease=ticket;
    if(!route || route.view==='music')return;
    // An explicit gesture or returning to the widget cancels any delayed fallback.
    let touched=false;
    const cancel=e=>{if(e.isTrusted)touched=true;};
    const active=()=>ticket===lease && !touched;
    for(const type of ['pointerdown','keydown'])window.addEventListener(type,cancel,{capture:true,signal:trip.signal});
    const wait=async(fn,ms)=>{
      const until=Date.now()+ms;
      do{if(!active())return;const value=fn();if(value)return value;await new Promise(done=>setTimeout(done,85));}while(Date.now()<until);
    };
    if(route.view==='search'){
      const field=await wait(()=>[...document.querySelectorAll(searchBox)].find(node=>available(node) && isShown(node)),1600);
      if(!active())return;
      if(!field)return hint('YouTube Music의 검색창을 눌러 주세요.');
      field.focus({preventScroll:true});
      if(!route.query){field.select();showKeys(field);return;}
      const setter=Object.getOwnPropertyDescriptor(HTMLInputElement.prototype,'value').set;
      setter.call(field,route.query);field.dispatchEvent(new Event('input',{bubbles:true,composed:true}));
      fold();enter(field);
      if(!await wait(()=>location.pathname==='/search' && new URLSearchParams(location.search).get('q')===route.query,1500)
        && active())hint('검색창에서 검색을 눌러 주세요.');
      return;
    }
    const library=async()=>await wait(openLibrary,1400) && await wait(inLibrary,1700);
    if(route.view==='lists'){
      if(!await library()){
        if(active())hint('왼쪽 메뉴에서 보관함을 열어 주세요.');
      }
      return;
    }
    if(route.view==='album' && /^MPRE[\w-]{4,130}$/.test(route.album)){
      const path='/browse/'+route.album;
      if(location.pathname===path)return;
      if(!navigateLink(path)){
        openLibrary();
        await wait(inLibrary,1200);
        if(!active())return;
        navigateLink('/library/albums');
        await wait(()=>location.pathname===path || navigateLink(path),1600);
      }
      if(!await wait(()=>location.pathname===path,1500) && active())hint('보관함에서 앨범을 직접 선택해 주세요.');
      return;
    }
    if(route.view==='albums'){
      const here=()=>location.pathname==='/library/albums';
      if(here())return;
      if(!navigateLink('/library/albums')){
        openLibrary();
        await wait(()=>here() || navigateLink('/library/albums'),1600);
      }
      if(!await wait(here,1600) && active())hint('보관함에서 앨범을 선택해 주세요.');
      return;
    }
    if(route.view!=='playlist')return;
    const {album,title}=route;
    const here=()=>sameList(location,album);
    if(here())return;
    const fallback=async text=>{
      if(!active())return;
      await library();
      if(active())hint(text);
    };
    const choose=()=>{
      const target=title?guide([title]):{};
      if(target.ambiguous)return 'duplicate';
      if(target.item)return follow(target.item);
      return navigateLink('/playlist',album);
    };
    let from=location.href;
    let opened=choose();
    if(!opened){
      openLibrary();
      await wait(inLibrary,1200);
      from=location.href;
      opened=await wait(choose,1600);
    }
    if(!active())return;
    if(opened==='duplicate')return fallback('같은 이름의 목록이 여러 개예요. 보관함에서 직접 선택해 주세요.');
    if(!opened)return hint('보관함에서 원하는 목록을 직접 선택해 주세요.');
    const status=await wait(()=>here()?'match':
      location.href!==from && location.pathname==='/playlist'?'wrong':null,1900);
    if(!active() || status==='match')return;
    if(status==='wrong' || location.href!==from || (title && location.pathname==='/playlist'))
      return fallback('선택한 재생목록과 달라요. 보관함에서 다시 선택해 주세요.');
    hint('재생을 유지했어요. 보관함에서 목록을 직접 선택해 주세요.');
  }
  function mount(returnOnly=false){
    trip=new AbortController();
    const listen=(type,fn)=>window.addEventListener(type,fn,{capture:true,signal:trip.signal});
    if(!returnOnly){
      style=el('style',touch);
      document.documentElement.append(style);
    }
    host=el('div');host.setAttribute('popover','manual');host.setAttribute('data-edge-music','');
    host.style.cssText='all:initial;position:fixed;inset:0;width:100vw;height:100vh;pointer-events:none;background:transparent;z-index:2147483647;overflow:visible;';
    root=host.attachShadow({mode:'open'});
    const button=el('button','위젯으로','back');
    button.setAttribute('aria-label','위젯으로');
    const mark=el('span','‹');mark.setAttribute('aria-hidden','true');button.prepend(mark);
    button.onclick=e=>{if(e.isTrusted)back();};
    const note=el('div','','notice');note.hidden=true;note.setAttribute('role','status');
    const panel=el('section','','pad');panel.hidden=true;
    const close=el('button','키보드 닫기','close');close.onclick=fold;
    const keys=el('div','','keys');
    panel.append(keys,close);
    root.append(el('style',chromeStyle),button,note,panel);
    const front=()=>{
      if(!host)return;
      const parent=document.querySelector('dialog:modal')||document.documentElement;
      if(host.parentNode!==parent)parent.append(host);
      if(host.showPopover && !host.matches(':popover-open'))host.showPopover();
    };
    front();
    observer=new MutationObserver(front);
    observer.observe(document.documentElement,{childList:true,subtree:true,attributeFilter:['open']});
    listen('keydown',e=>{
      if(e.isTrusted && e.key==='Escape'){e.preventDefault();e.stopImmediatePropagation();back();}
      else if(e.key==='Enter' && !e.isComposing && e.target===input)fold();
    });
    listen('pagehide',back);
    if(returnOnly)return;
    listen('focusin',e=>{if(available(e.target))showKeys(e.target);});
    listen('pointerdown',e=>{
      if(e.target===host)return;
      if(available(e.target))showKeys(e.target);
      else fold();
    });
  }
  // Chrome popups cannot have a second extension tab. Temporarily label only
  // the newly detached document. This one-use challenge is never the lease.
  let mark;
  function unmark(){
    if(!mark)return;
    clearTimeout(mark.timer);
    if(document.title===mark.label)document.title=mark.title;
    mark=null;
  }
  (globalThis.edgeLife?.listen || (fn=>chrome.runtime.onMessage.addListener(fn)))((m,sender,reply)=>{
    if(sender.id!==chrome.runtime.id)return;
    if(m.type==='surfaceInfo')return void reply({doc});
    if(m.type==='surfaceMark' && m.doc===doc && /^[a-f0-9-]{36}$/.test(m.marker)){
      unmark();
      mark={label:'EdgeMusic-'+m.marker,title:document.title,timer:setTimeout(unmark,2600)};
      document.title=mark.label;
      return void reply({doc});
    }
    if(m.type==='surfaceUnmark' && m.doc===doc && mark?.label==='EdgeMusic-'+m.marker){
      unmark();
      return void reply({doc});
    }
    if(m.type==='surfaceStart' && m.doc===doc && m.ticket){
      finish();ticket=m.ticket;mount(m.returnOnly===true);pulse();reply({doc});
    }else if(ticket && m.ticket===ticket){
      if(m.type==='surfaceTouch' && m.doc===doc){
        offerTouch(m,reply).catch(()=>reply({error:'manualPlay'}));return true;
      }
      if(m.type==='surfacePulse'){pulse();reply({doc,live:!!host?.isConnected});}
      if(m.type==='surfaceEnd'){finish();reply({ok:true});}
      if(m.type==='surfaceRoute'){reply({ok:true});void navigate(m.route);}
    }
  });
  if(globalThis.edgeLife){
    globalThis.edgeLife.cleanup(()=>{finish();unmark();});
    globalThis.edgeLife.ready=true;
  }
  const touch=`
    /* Keep Music's length-valued content variables intact. Carousel cards
       divide those lengths inside containers with indefinite widths. */
    :root,ytmusic-app {
      --ytmusic-nav-bar-height:80px!important;--ytmusic-player-bar-height:80px!important;
      --ytmusic-guide-width:236px!important;--ytmusic-guide-mini-width:96px!important;
      --ytmusic-responsive-list-item-renderer-height:72px!important;
    }
    /* The right cluster can be absolutely positioned outside nav's flow.
       Reserve the return button's space on that cluster itself. */
    ytmusic-nav-bar {box-sizing:border-box!important;min-height:80px!important}
    ytmusic-nav-bar :is(#right-content,.right-content,#right-section,.right-section,#end,.end)
      :is(ytmusic-settings-button,ytmusic-cast-button){flex-shrink:0!important}
    ytmusic-nav-bar :is(#right-content,.right-content,#right-section,.right-section,#end,.end):not(
      :is(#right-content,.right-content,#right-section,.right-section,#end,.end) *) {
      margin-right:248px!important
    }
    ytmusic-nav-bar:not(:has(#right-content,.right-content,#right-section,.right-section,#end,.end))
      :is(ytmusic-settings-button,ytmusic-cast-button,#avatar-btn,#cast-button,ytmusic-history-button):not(
        :is(ytmusic-settings-button,ytmusic-cast-button) *){translate:-248px 0!important}
    ytmusic-search-box,ytmusic-search-box input,ytmusic-playlist-form #title-input input{font-size:24px!important;min-height:64px!important}
    ytmusic-search-box{max-width:1100px!important}

    /* Enlarge controls without enlarging the artwork inside them. */
    :is(ytmusic-app,ytmusic-menu-popup-renderer,ytmusic-dialog,ytmusic-add-to-playlist-renderer)
      :is(button,[role=button],tp-yt-paper-icon-button,yt-icon-button):not(yt-icon,svg,img,yt-img-shadow),
    ytmusic-guide-entry-renderer,ytmusic-guide-entry-renderer tp-yt-paper-item,
    ytmusic-playlist-add-to-option-renderer button,ytmusic-menu-service-item-renderer,
    ytmusic-menu-navigation-item-renderer,ytmusic-dropdown-item-renderer {
      min-height:64px!important;min-width:64px!important;box-sizing:border-box!important
    }
    ytmusic-nav-bar :is(#avatar-btn,ytmusic-settings-button) :is(img,yt-img-shadow){
      max-width:36px!important;max-height:36px!important;object-fit:cover!important
    }
    :is(ytmusic-nav-bar,ytmusic-carousel-shelf-renderer) :is(button,yt-icon-button,tp-yt-paper-icon-button) :is(yt-icon,svg) {
      max-width:28px!important;max-height:28px!important
    }
    ytmusic-guide-entry-renderer yt-formatted-string.title{
      font-size:20px!important;white-space:nowrap!important;overflow:hidden!important;text-overflow:ellipsis!important
    }
    ytmusic-chip-cloud-renderer :is(ytmusic-chip-cloud-chip-renderer,yt-formatted-string,button,#text),
    ytmusic-add-to-playlist-renderer :is(yt-formatted-string,small,.subtitle,#subtitle,#new-playlist-button,button) {
      font-size:19px!important;line-height:1.3!important
    }
    ytmusic-browse-response #contents.ytmusic-section-list-renderer,
    ytmusic-search-page #contents.ytmusic-section-list-renderer,
    ytmusic-browse-response .content-wrapper,ytmusic-search-page .content-wrapper {
      margin-inline:0!important;padding-inline:28px!important;width:auto!important;max-width:none!important
    }
    ytmusic-two-column-browse-results-renderer{
      max-width:none!important;margin-inline:0!important;padding-inline:32px!important;width:auto!important;box-sizing:border-box!important
    }
    ytmusic-two-column-browse-results-renderer #primary{flex:0 0 400px!important;max-width:400px!important}
    /* At 720p the 80px player covers the last part of a full-sized
       playlist header. Limit both the artwork and its aspect-ratio box. */
    ytmusic-two-column-browse-results-renderer #primary :is(ytmusic-responsive-header-renderer,ytmusic-detail-header-renderer)
      :is(.thumbnail-wrapper,.thumbnail-container,#thumbnail-container,#thumbnail,.thumbnail,ytmusic-thumbnail-renderer,
          ytmusic-cropped-square-thumbnail-renderer) {
      width:min(34vh,260px)!important;height:min(34vh,260px)!important;
      max-width:100%!important;max-height:min(34vh,260px)!important;box-sizing:border-box!important
    }
    ytmusic-two-column-browse-results-renderer #primary :is(ytmusic-thumbnail-renderer,ytmusic-cropped-square-thumbnail-renderer)
      :is(yt-img-shadow,img,.cover){width:100%!important;height:100%!important;object-fit:cover!important}
    ytmusic-two-column-browse-results-renderer #secondary{flex:1 1 auto!important;max-width:none!important;width:auto!important;min-width:0!important}
    ytmusic-tabbed-search-results-renderer>.content{
      margin-inline:0!important;width:100%!important;max-width:none!important;padding-inline:32px!important;box-sizing:border-box!important
    }
    ytmusic-search-page :is(ytmusic-section-list-renderer,ytmusic-item-section-renderer,ytmusic-shelf-renderer,ytmusic-card-shelf-renderer,#items,#contents),
    ytmusic-search-page ytmusic-card-shelf-renderer>:is(.content,#content,.card-content),
    ytmusic-search-page ytmusic-item-section-renderer ytmusic-responsive-list-item-renderer {
      margin-inline:0!important;width:100%!important;max-width:none!important;box-sizing:border-box!important
    }
    ytmusic-search-page ytmusic-card-shelf-renderer,
    ytmusic-search-page :is(#items,#contents,.content-wrapper,.card-container):has(>ytmusic-card-shelf-renderer),
    ytmusic-search-page ytmusic-card-shelf-renderer :is(.card-container,#card-container,.card-content,.card,#card,
        .content-wrapper,.content,#content,#contents,#container,.primary-content,#primary):not(
          ytmusic-responsive-list-item-renderer *,ytmusic-menu-renderer *) {
      grid-column:1 / -1!important;width:100%!important;max-width:none!important;
      flex-basis:100%!important;min-width:0!important;margin-inline:0!important;box-sizing:border-box!important
    }
    ytmusic-search-page ytmusic-chip-cloud-renderer{margin-inline:0!important;max-width:none!important}

    ytmusic-responsive-list-item-renderer {min-height:72px!important;font-size:22px!important}
    ytmusic-responsive-list-item-renderer :is(.title,.title-column,.flex-column,.fixed-column,yt-formatted-string),
    ytmusic-playlist-add-to-option-renderer #title,ytmusic-menu-popup-renderer yt-formatted-string {font-size:21px!important;line-height:1.32!important}
    ytmusic-responsive-list-item-renderer :is(#menu,ytmusic-menu-renderer,ytmusic-menu-renderer #button),
    ytmusic-card-shelf-renderer ytmusic-menu-renderer{opacity:1!important;visibility:visible!important}
    ytmusic-responsive-list-item-renderer :is(ytmusic-menu-renderer yt-button-shape,.menu yt-button-shape){opacity:1!important}
    ytmusic-responsive-list-item-renderer ytmusic-menu-renderer{overflow:visible!important;min-width:64px!important;width:auto!important;flex:none!important}
    ytmusic-responsive-list-item-renderer:not(ytmusic-player-bar *) ytmusic-like-button-renderer{display:none!important}
    ytmusic-responsive-list-item-renderer button:is([aria-label="작업 메뉴"],[aria-label="Action menu"],[aria-label="More actions"]){
      background:rgba(255,255,255,.12)!important;border-radius:50%!important
    }

    tp-yt-iron-dropdown:has(ytmusic-menu-popup-renderer),tp-yt-paper-dialog:has(ytmusic-add-to-playlist-renderer){max-width:none!important}
    ytmusic-menu-popup-renderer,ytmusic-add-to-playlist-renderer {
      box-sizing:border-box!important;max-height:calc(100vh - 110px)!important;overflow-y:auto!important
    }
    ytmusic-menu-popup-renderer{width:440px!important;min-width:440px!important;max-width:440px!important}
    ytmusic-menu-popup-renderer #items{width:100%!important;box-sizing:border-box!important}
    ytmusic-menu-popup-renderer #items>*:not([hidden],[aria-hidden=true],[role=separator]){
      min-height:64px!important;height:64px!important;width:100%!important;display:flex!important;align-items:center!important;
      box-sizing:border-box!important;padding-inline:22px!important;margin:0!important
    }
    ytmusic-menu-popup-renderer yt-formatted-string{white-space:nowrap!important}
    ytmusic-menu-popup-renderer ytmusic-menu-service-item-download-renderer{justify-content:flex-start!important}
    ytmusic-menu-popup-renderer ytmusic-menu-service-item-download-renderer :is(
      tp-yt-paper-item,ytmusic-menu-service-item-renderer,button,#button,.content,#content,.item) {
      display:flex!important;justify-content:flex-start!important;align-items:center!important;
      width:100%!important;gap:inherit!important;margin-inline:0!important;padding-inline:0!important;text-align:start!important
    }
    ytmusic-menu-popup-renderer ytmusic-menu-service-item-download-renderer :is(yt-formatted-string,.label,#text){
      margin-inline:0!important;text-align:start!important
    }
    ytmusic-add-to-playlist-renderer{width:760px!important;max-width:760px!important}
  `;
  const chromeStyle=`
    *{box-sizing:border-box;font:600 23px "Malgun Gothic",sans-serif}
    [hidden]{display:none!important}
    button{touch-action:manipulation;cursor:pointer;color:white;border:0;min-width:64px;height:68px;pointer-events:auto}
    .back{position:fixed;top:6px;right:22px;display:flex;gap:12px;align-items:center;padding:0 30px;border-radius:40px;
      color:#17181b;background:white;box-shadow:0 3px 18px #0005;font-weight:700}
    .activate{position:fixed;inset:0;width:100%;height:100%;display:flex;flex-direction:column;gap:32px;
      align-items:center;justify-content:center;background:radial-gradient(ellipse at center,#243644fa,#091018fb)}
    .activate span{display:grid;place-items:center;padding-left:10px;border-radius:50%;width:138px;height:138px;background:#98f6e2;color:#0b1820;font-size:62px}
    .activate strong{font-size:clamp(28px,3vw,58px);font-weight:700}
    .back{z-index:2}
    .back span{font:40px/1 sans-serif;margin-top:-6px}
    .notice{position:fixed;bottom:98px;left:50%;transform:translateX(-50%);color:white;background:#262628;padding:20px 32px;border-radius:16px}
    .pad{position:fixed;bottom:8px;left:50%;width:min(1500px,96vw);transform:translateX(-50%);display:flex;padding:14px;gap:12px;
      background:#141418;border:1px solid #45454a;border-radius:26px;box-shadow:0 4px 42px #0009;pointer-events:auto}
    .keys{flex:1}.keys>div{display:flex;gap:8px;margin:6px}
    .keys button,.close{font-size:27px;flex:1;background:#303035;border-radius:14px}
    .keys .space{flex:4}.keys .go,.keys .shifted{background:white;color:#151519}.keys .wide,.keys .go{flex:1.35}
    .close{flex:0 0 155px;font-size:20px;background:#212126;align-self:flex-end;margin-bottom:6px}
    button:active{background:#e53a4d!important;color:white!important}
  `;
})();
