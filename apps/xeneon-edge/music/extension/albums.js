// Isolated content script. Read rendered Music controls, never account data or the page's JS state.
(() => {
  const text = node => (node?.textContent || node?.title || '').replace(/\s+/g, ' ').trim().slice(0, 220);
  const visible = node => !node.closest('[hidden], [aria-hidden="true"], ytmusic-carousel-shelf-renderer, ytmusic-player-queue');
  const playlist = id => id === 'LM' || /^PL[\w-]{8,120}$/.test(id);
  const validList = id => /^RD[\w-]{6,130}$/.test(id) || /^OLAK5uy[\w-]{5,130}$/.test(id) || playlist(id);
  const albumPath = id => /^MPRE[\w-]{4,130}$/.test(id) ? '/browse/' + id :
    validList(id) ? '/playlist?list=' + id : '';
  function albumId(url) {
    if (url.origin !== location.origin) return '';
    if (url.pathname === '/browse/VLLM') return 'LM';
    const id = url.pathname === '/playlist' ? new URLSearchParams(url.search).get('list') :
      url.pathname.match(/^\/browse\/([^/]+)\/?$/)?.[1];
    return id && albumPath(id) ? id : '';
  }

  function cover(row) {
    const img = row.querySelector('ytmusic-thumbnail-renderer img, img');
    return [img?.currentSrc, img?.src, img?.getAttribute('data-src')].find(s => s?.startsWith('https://'))?.slice(0, 1500);
  }

  function readAlbum(row, lists = false) {
    const links = [...row.querySelectorAll('a[href]')];
    const link = links.find(a => albumId(a) && playlist(albumId(a)) === lists);
    if (!link) return;
    const title = text(row.querySelector('.title, #title, .title-column')) || text(link);
    if (!title) return;
    const sub = row.querySelector('.subtitle, #subtitle, .secondary-flex-columns, .byline');
    const artist = text(sub?.querySelector('a[href*="browse/UC"], a[href*="channel/"]')) ||
      text(sub).split(/\s*[•·]\s*/).filter(part => !/^(album|앨범|single|싱글|ep|정규 앨범|\d{4})$/i.test(part)).join(' · ');
    const first = links.find(a => a.origin === location.origin && a.pathname === '/watch');
    const video = first && new URLSearchParams(first.search).get('v');
    return { id: albumId(link), title, artist, art: cover(row), video: /^[\w-]{11}$/.test(video) ? video : '' };
  }

  // Only a rendered, uniquely named menu button may open a Music menu.
  // The first two buttons in a track's menu renderer can be votes.
  const actionable=node=>node?.isConnected && node.getBoundingClientRect().width>0 &&
    node.getBoundingClientRect().height>0 && !node.closest(
      'ytmusic-like-button-renderer,[inert],[hidden],[aria-hidden=true],[disabled],[aria-disabled=true]') &&
    getComputedStyle(node).visibility==='visible';
  // A top result can contain independent tracks with their own titles and menus.
  // The nearest row owns a control, even when it is the only one inside a card.
  const card='ytmusic-card-shelf-renderer';
  const rows='ytmusic-responsive-list-item-renderer,ytmusic-two-row-item-renderer,'+card;
  const owned=(root,selector)=>{
    const owner=root.matches(rows)?root:null;
    return [...root.querySelectorAll(selector)].filter(el=>el.closest(rows)===owner);
  };
  const watchId=link=>{
    if(link?.origin!==location.origin || link.pathname!=='/watch')return;
    const ids=new URLSearchParams(link.search).getAll('v');
    if(ids.length===1 && /^[\w-]{11}$/.test(ids[0]))return ids[0];
  };
  const cardLink=row=>{
    const links=owned(row,'.title a[href*="/watch?v="]').filter(actionable);
    if(links.length===1 && watchId(links[0]))return links[0];
  };
  const matchesCard=(row,video,title)=>{
    const link=cardLink(row);
    return !!link && watchId(link)===video && link.textContent.replace(/\s+/g,' ').trim()===title;
  };
  const preferCard=matches=>{
    const cards=matches.filter(row=>row.matches(card));
    return cards.length?cards:matches;
  };
  globalThis.edgeRows={card,rows,owned,watchId,cardLink,matchesCard,preferCard};
  const controlName=node=>{
    const ids=node.getAttribute('aria-labelledby');
    if(ids){
      const labels=[];
      for(const id of ids.trim().split(/\s+/)){
        if(!id)return '';
        const refs=document.querySelectorAll('#'+CSS.escape(id));
        if(refs.length!==1 || refs[0].closest(rows)!==node.closest(rows))return '';
        labels.push(refs[0].textContent);
      }
      return labels.join(' ').trim();
    }
    return (node.getAttribute('aria-label')??(node.childElementCount?'':node.textContent)).trim();
  };
  globalThis.edgeActionMenu=root=>{
    const buttons=owned(root,'button,[role=button]').filter(b=>
      !b.querySelector('button,[role=button]') && !b.closest('[hidden],[aria-hidden=true]') &&
      b.getBoundingClientRect().width>0 && b.getBoundingClientRect().height>0 &&
      getComputedStyle(b).visibility==='visible' &&
      ['작업 메뉴','Action menu','More actions'].includes(controlName(b)));
    return buttons.length===1 && actionable(buttons[0])?buttons[0]:null;
  };
  globalThis.edgeControl=root=>{
    if(!root || !actionable(root))return null;
    const descendants=[...root.querySelectorAll('button')];
    const nodes=descendants.filter(actionable);
    if(descendants.length)return nodes.length===1?nodes[0]:null;
    return root;
  };
  function expectedCount(){
    const headers=[...document.querySelectorAll('ytmusic-responsive-header-renderer,ytmusic-detail-header-renderer,'+
      'ytmusic-immersive-header-renderer,ytmusic-editable-playlist-detail-header-renderer,ytmusic-playlist-header-renderer')].filter(shown);
    const counts=new Set();
    for(const header of headers){
      const copy=header.cloneNode(true);
      for(const el of copy.querySelectorAll('h1,.title,#title,button,[role=button],ytmusic-menu-renderer,[hidden]'))el.remove();
      const labels=[copy.textContent,...[...copy.querySelectorAll('[aria-label]')].map(el=>el.getAttribute('aria-label'))];
      for(const input of labels)for(const match of input.matchAll(/트랙\s*([\d,]+)\s*개|(?:^|[^\d,])([\d,]+)\s*(?:곡|tracks?\b|songs?\b)/ig)){
        const n=(match[1]||match[2]).replaceAll(',','');
        if(/^\d+$/.test(n))counts.add(Number(n));
      }
    }
    return counts.size===1?[...counts][0]:undefined;
  }
  function trackRows(album) {
    if(/^PL[\w-]{8,120}$/.test(album))return [...document.querySelectorAll(
      'ytmusic-playlist-shelf-renderer ytmusic-responsive-list-item-renderer')].filter(visible);
    const rows = document.querySelectorAll(
      'ytmusic-shelf-renderer ytmusic-responsive-list-item-renderer, ' +
      'ytmusic-playlist-shelf-renderer ytmusic-responsive-list-item-renderer, ' +
      'ytmusic-responsive-list-item-renderer[play-button-state]');
    return Array.from(rows).filter(visible);
  }

  function playControl(row){
    const targets=[...row.querySelectorAll('ytmusic-play-button-renderer,#play-button,.play-button')].filter(actionable);
    const buttons=[...new Set(targets.map(globalThis.edgeControl).filter(Boolean))];
    return buttons.length===1?buttons[0]:null;
  }
  function readSong(row, index, strict = false) {
    const link = row.querySelector('a[href*="watch?v="], a[href*="&v="]');
    const title = text(row.querySelector('.title-column .title, .title-column, .title, #title')) || text(link);
    const q = new URLSearchParams(link?.search);
    // Saved songs can use a relative "watch?v=…" link. Only PL checks
    // require a canonical watch link with a single video ID.
    const video = strict ? watchId(link) : q.get('v');
    if (!title && !(strict && video)) return;
    const list = q.get('list');
    const duration = [...row.querySelectorAll('.fixed-column, .duration, .time')].map(text)
      .find(t => /^\d{1,3}:\d\d(:\d\d)?$/.test(t));
    const artist = text(row.querySelector('.flex-column a[href*="channel/"], .byline, .flex-column a[href*="browse/UC"]')) ||
      text([...row.querySelectorAll('.flex-column')].find(col => !col.querySelector('a[href*="MPRE"], a[href*="OLAK5uy"]')));
    const button = playControl(row);
    return {
      id: 'track-' + index, title:title || '재생 불가', artist, duration, index, art: cover(row),
      video: link?.origin === location.origin && /^[\w-]{11}$/.test(video) ? video : '',
      list: validList(list) ? list : '',
      disabled: !title || row.matches('[disabled], [aria-disabled="true"], [unplayable]') || (!button && !link)
    };
  }

  function readSaved(row, index) {
    const anchor = [...row.querySelectorAll('a[href]')].find(a => albumId(a) && !playlist(albumId(a)) && text(a));
    if (!anchor) return;
    const song = readSong(row, index);
    if (!song?.video) return;
    return { ...song, id: song.video, album: albumId(anchor), albumTitle: text(anchor), art: cover(row) };
  }

  function matchesAlbum(album) {
    const id = albumId(location);
    return id === album || (album.startsWith('MPRE') && id.startsWith('OLAK5uy'));
  }

  const shown = node => node && visible(node) && node.getBoundingClientRect().width > 0;
  // A sign-in link can render before the navigation bar mounts.
  const signedOut = () => [...document.querySelectorAll('a[href*="accounts.google.com/ServiceLogin"], ' +
    'ytmusic-nav-bar a[href*="ServiceLogin"],ytmusic-nav-bar [href*="signin"],ytmusic-nav-bar #sign-in-button')].some(shown);

  // The bottom of the playlist is often followed by a separate recommendations
  // shelf. Neither its spinner nor the document's overall scroll height is ours.
  const shelfSelector='ytmusic-playlist-shelf-renderer';
  const loadingSelector='[aria-busy=true],[role=progressbar],ytmusic-continuation-item-renderer,'+
    'ytd-continuation-item-renderer,ytmusic-loading-spinner,ytmusic-spinner,'+
    'tp-yt-paper-spinner[active],tp-yt-paper-spinner-lite[active],paper-spinner[active],'+
    '#spinner[active],#continuations:not(:empty),[loading=true],ytmusic-playlist-shelf-renderer[loading=""]';
  const displayed=node=>visible(node) && getComputedStyle(node).display!=='none' &&
    getComputedStyle(node).visibility==='visible' && node.getClientRects().length>0;
  function playlistProgress(rows,count,advance){
    const shelves=[...document.querySelectorAll(shelfSelector)].filter(node=>visible(node) && getComputedStyle(node).display!=='none');
    const shelf=shelves.length===1?shelves[0]:null;
    const marker=[...document.querySelectorAll(loadingSelector)].find(node=>{
      if(node.closest('ytmusic-shelf-renderer,ytmusic-carousel-shelf-renderer,ytmusic-player-queue,ytmusic-player-bar,'+
        'ytmusic-responsive-list-item-renderer') || !displayed(node))return false;
      if(node.id==='continuations' && ![...node.children].some(displayed))return false;
      return !shelf || shelf.contains(node) || node.contains(shelf) ||
        node.previousElementSibling===shelf || node.closest('#continuations')?.previousElementSibling===shelf;
    });
    const last=rows.at(-1);
    if(advance)(marker && !marker.contains(shelf)?marker:last)?.scrollIntoView({block:'end',behavior:'instant'});
    const empty=!rows.length && (!!shelf || (!shelves.length && count===0));
    const rect=last?.getBoundingClientRect();
    const atEnd=empty || !!(shelf && rect && rect.bottom>0 && rect.bottom<=innerHeight+2);
    return {empty,atEnd,loading:!!marker};
  }
  function scan(album, advance) {
    const saved = album === 'songs';
    const lists = album === 'lists';
    const path = location.pathname.replace(/\/$/, '');
    if (lists ? path !== '/library/playlists' : saved ? path !== '/library/songs' : album ? !matchesAlbum(album) : path !== '/library/albums') {
      return { error: 'unavailable' };
    }
    if (signedOut()) return { error: 'login' };
    const rows = album && !lists ? trackRows(album) : [...document.querySelectorAll(
      'ytmusic-two-row-item-renderer, ytmusic-responsive-list-item-renderer')].filter(visible);
    const pl=/^PL[\w-]{8,120}$/.test(album);
    const items = rows.map(saved ? readSaved : album && !lists ? (row,index)=>readSong(row,index,pl) : row => readAlbum(row, lists)).filter(Boolean);
    const count=playlist(album)?expectedCount():undefined;
    const progress=pl?playlistProgress(rows,count,advance):null;
    const empty = progress?progress.empty:(count===0 && !rows.length) || (lists && rows.length > 0 && !items.length) || [...document.querySelectorAll('ytmusic-message-renderer, ytmusic-background-promo-renderer, ' +
      'ytmusic-library-empty-state-renderer')].some(el => visible(el) && text(el));
    if (!progress && advance && rows.length) rows.at(-1).scrollIntoView({ block: 'end', behavior: 'instant' });
    const kept = globalThis.edgeAlbumState?.();
    return { items, empty, kept, count, ...progress, rowCount: rows.length, list: validList(albumId(location)) ? albumId(location) : '' };
  }

  // A page which the user already touched may have a beforeunload handler.
  // Never replace that document. A plain anchor is not proof of SPA support.
  let navigationGuard;
  const manual=()=>({error:'manualPlay'});
  function guard(){
    if(!globalThis.navigation)return;
    navigationGuard?.abort();
    const controller=navigationGuard=new AbortController();
    const options={capture:true,signal:controller.signal};
    navigation.addEventListener('navigate',e=>{
      if(!e.destination.sameDocument && e.cancelable)e.preventDefault();
    },options);
    for(const type of ['pointerdown','keydown'])window.addEventListener(type,e=>{
      if(e.isTrusted)controller.abort();
    },options);
    setTimeout(()=>controller.abort(),4800);
    return controller.signal;
  }
  function follow(node,signal){
    if(!node || !signal || signal.aborted || !actionable(node) ||
       node.closest('ytmusic-menu-renderer,ytmusic-like-button-renderer,[download]'))return false;
    const link=node.closest('a[href]');
    if(link && !safeLink(link))return false;
    return clickInDocument(node);
  }
  function clickInDocument(node){
    // Music's delegated listener still receives the click. Suppress the
    // browser's default document navigation, including target=_blank.
    const cancel=e=>e.preventDefault();
    window.addEventListener('click',cancel);
    try{node.click();}finally{window.removeEventListener('click',cancel);}
    return true;
  }
  // The player can collapse the queue without unloading it. readQueue()
  // has just verified its active row and control, including internal flags.
  // Keep the document guard and anchor checks; do not relax follow() for
  // ordinary pages or any other buttons.
  globalThis.edgeQueueClick=(node,row,video)=>{
    if(!node?.isConnected || node.closest('ytmusic-player-queue-item')!==row ||
       row.matches('[selected]') || node.closest('ytmusic-menu-renderer,ytmusic-like-button-renderer,[download]'))return false;
    const link=node.closest('a[href]');
    if(link && (!video || watchId(link)!==video || link.hash || link.username || link.password ||
        (link.target && link.target!=='_self')))return false;
    const signal=guard();
    return !!signal && !signal.aborted && clickInDocument(node);
  };
  function safeLink(a){
    return a.origin===location.origin && !a.username && !a.password && !a.hash &&
      (!a.target || a.target==='_self') && !a.hasAttribute('download') && actionable(a) &&
      !a.closest('ytmusic-menu-renderer,ytmusic-like-button-renderer');
  }
  const sole=items=>items.length===1?items[0]:null;
  const byList=(url,id)=>{
    const ids=new URLSearchParams(url.search).getAll('list');
    return id ? ids.length===1 && ids[0]===id : !ids.length;
  };
  const watchLinks=(root,video,list)=>[...root.querySelectorAll('a[href]')].filter(a=>{
    if(!safeLink(a) || a.pathname!=='/watch' || !byList(a,list))return false;
    const q=new URLSearchParams(a.search);
    return (video?watchId(a)===video:!q.has('v')) && [...q.keys()].every(k=>k==='list'||k==='v');
  });
  function queued(video,list){
    if(!video || (list && !byList(location,list)))return;
    const entries=[...document.querySelectorAll('ytmusic-player-queue-item')].filter(row=>{
      if(!actionable(row) || row.matches('[selected]'))return false;
      const links=[...row.querySelectorAll('a[href*="watch"]')];
      return links.length && links.every(a=>watchId(a)===video && safeLink(a) &&
        (!a.search.includes('list=') || byList(a,list)));
    });
    const row=sole(entries);
    return row && (playControl(row) || sole([...row.querySelectorAll('.song-title, #song-title')].filter(actionable)));
  }
  async function navigate({album,video,list,direct,expires,title}){
    if(signedOut())return {error:'login'};
    if((list && !validList(list)) || (video && !/^[\w-]{11}$/.test(video)) ||
        (direct && !validList(list)) || (!direct && !video && !albumPath(album)))return manual();
    const signal=guard();
    const live=()=>signal && !signal.aborted && Date.now()<expires && !signedOut();
    if(!live())return manual();
    const wait=async fn=>{
      const end=Math.min(expires,Date.now()+1600);
      while(live() && Date.now()<end){
        if(fn())return true;
        await new Promise(resolve=>setTimeout(resolve,90));
      }
      return false;
    };
    const exact=()=>location.pathname==='/watch' && byList(location,list) &&
      (direct || (video && watchId(location)===video));
    const start=async link=>{
      if(!live() || !follow(link,signal))return manual();
      return await wait(exact)?{ok:true,selected:watchId(location)||watchId(link)||undefined}:manual();
    };
    if(video || direct){
      const matches=watchLinks(document,direct?'':video,list).filter(a=>!a.closest('ytmusic-player-queue-item'));
      if(matches.length===1)return start(matches[0]);
      if(!direct){
        const entry=queued(video,list);
        if(entry && follow(entry,signal))return {ok:true};
      }
    }
    // An ID-bearing link is preferred. A guide title may only take us
    // to a list, never start playback without checking its resulting ID.
    const record=albumPath(album)?album:list;
    if(!record || !albumPath(record))return manual();
    const here=()=>albumId(location)===record && (location.pathname!=='/playlist' || byList(location,record));
    if(!here()){
      const links=[...document.querySelectorAll('a[href]')].filter(a=>safeLink(a) && albumId(a)===record &&
        (a.pathname!=='/playlist' || byList(a,record)) && !new URLSearchParams(a.search).has('v') &&
        !a.closest('ytmusic-player-bar,ytmusic-play-button-renderer,button,[role=button]'));
      const target=sole(links) || (direct && title && globalThis.edgeGuideEntry?.(title));
      if(!target || !follow(target,signal) || !await wait(here))return manual();
    }
    if(!live() || !here())return manual();
    if(!video && !direct)return {ok:true}; // worker rechecks row index and title
    const shelf=sole([...document.querySelectorAll('ytmusic-playlist-shelf-renderer')].filter(actionable));
    if(!shelf)return manual();
    if(!direct)return start(sole(watchLinks(shelf,video,list)));
    const first=shelf.querySelector('ytmusic-responsive-list-item-renderer');
    if(!first)return manual();
    const links=[...first.querySelectorAll('a[href]')].filter(a=>watchId(a) && safeLink(a) && byList(a,list));
    return start(sole(links));
  }
  // Only the visible account control, never cookies, page JS or account menus.
  const ephemeral = 'temp-' + crypto.randomUUID();
  function badge() {
    if (signedOut()) return 'out';
    const nav = document.querySelector('ytmusic-nav-bar');
    if (!nav) return ephemeral;
    const button = [...nav.querySelectorAll('ytmusic-settings-button, #avatar-btn, #avatar, button[aria-label*="계정"], button[aria-label*="Account"]')].find(shown);
    if (!button) return ephemeral;
    const channel = button.getAttribute('data-channel-id') || button.querySelector('a[href*="/channel/"]')?.pathname?.split('/')[2];
    const avatar = button.matches('img') ? button : button.querySelector('img');
    const src = (avatar?.currentSrc || avatar?.src || '').split(/[=?#]/)[0];
    const stable = /^UC[\w-]{20,30}$/.test(channel) ? channel :
      /^https:\/\/(?:yt3\.(?:ggpht|googleusercontent)\.com|lh3\.googleusercontent\.com)\/(?:(?:yti|ytc|a|a-)\/)?[\w-]{24,}$/.test(src) ? src : '';
    if (!stable) return ephemeral;
    return stable;
  }
  if(globalThis.edgeLife)Object.assign(globalThis.edgeLife,{badge,docToken:ephemeral});
  async function identity(){
    const stable=badge();
    if(stable===ephemeral || stable==='out')return stable;
    const bytes = await crypto.subtle.digest('SHA-256', new TextEncoder().encode('edge-shelf-v1|' + stable));
    return Array.from(new Uint8Array(bytes), byte => byte.toString(16).padStart(2, '0')).join('');
  }
  globalThis.edgeIdentity = identity;
  globalThis.edgeLife?.cleanup(()=>navigationGuard?.abort());
  globalThis.edgeNavigate=navigate;
  (globalThis.edgeLife?.listen || (fn=>chrome.runtime.onMessage.addListener(fn)))((message, sender, reply) => {
    if (sender.id !== chrome.runtime.id) return;
    if (message.type === 'libraryIdentity') {
      identity().then(scope=>reply(message.detail?{scope,document:ephemeral,hidden:document.hidden,page:message.inspectPage?globalThis.edgeLife?.page?.():undefined,touchRequired:navigator.userActivation?.hasBeenActive===false}:scope),()=>reply(''));
      return true;
    }
    if (!(message.expires > Date.now())) return;
    if (message.type === 'albumScan') {
      reply(scan(message.album, message.advance));
    } else if (message.type === 'albumNavigate') {
      if(message.doc && message.doc!==ephemeral)return reply({error:'trackChanged'});
      navigate(message).then(reply,()=>reply(manual()));
      return true;
    } else if (message.type === 'albumRow' && albumId(location)===message.album) {
      // A few Music variants only render a play button. Recheck the exact row after navigation.
      const row = trackRows(message.album)[message.index];
      if (!row) return reply({ loading: true });
      const song = readSong(row, message.index);
      const button = playControl(row);
      if (!song || song.disabled || song.title !== message.title || !button) return reply({ ok: false });
      reply(follow(button,guard())?{ok:true}:manual());
    }
  });
})();
