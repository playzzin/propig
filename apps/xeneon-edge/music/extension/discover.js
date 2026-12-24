// Isolated world. Parse only rendered cards, never page state or private APIs.
(() => {
  const clean = s => String(s || '').replace(/\s+/g,' ').trim().slice(0,220);
  const text = el => clean(el?.textContent);
  const shown = el => el && !el.closest('[hidden],[aria-hidden=true],[inert],ytmusic-search-suggestions-section') &&
    getComputedStyle(el).visibility !== 'hidden' && el.getBoundingClientRect().width > 0;
  const all = (root,css) => [...root.querySelectorAll(css)].filter(shown);
  const single = rows => rows.length === 1 ? rows[0] : null;
  const wait = ms => new Promise(done=>setTimeout(done,ms));
  const here = link => link?.origin === location.origin;
  const {rows,card,owned,cardLink,watchId,matchesCard,preferCard}=globalThis.edgeRows;
  const art = row => {
    const [image]=owned(row,'ytmusic-thumbnail-renderer img,img');
    return [image?.currentSrc,image?.src,image?.getAttribute('data-src')].find(src=>
      /^https:\/\/(?:lh3\.googleusercontent\.com|yt3\.(?:ggpht|googleusercontent)\.com|i\.ytimg\.com)\//.test(src)) || '';
  };
  function identify(a) {
    if (!here(a)) return;
    const q=new URLSearchParams(a.search), id=a.pathname.split('/')[2];
    const video=watchId(a);
    if (video) {
      return {kind:'song',id:'S-'+video,video};
    }
    if (/^\/(?:browse|channel)\/UC[\w-]{20,30}\/?$/.test(a.pathname)) return {kind:'artist',id};
    if (/^\/browse\/MPRE[\w-]{4,130}\/?$/.test(a.pathname)) return {kind:'album',id};
    if (a.pathname==='/playlist' && /^(?:OLAK5uy[\w-]{5,130}|PL[\w-]{8,120}|RD[\w-]{6,130}|LM)$/.test(q.get('list')))
      return {kind:q.get('list').startsWith('OLAK')?'album':'list',id:q.get('list')};
  }
  function item(row) {
    const isCard=row.matches(card);
    const title=(isCard && cardLink(row)) || owned(row,'.title-column .title,.title-column,.title,#title')[0];
    const link=title?.matches('a[href]') ? title : title?.querySelector('a[href]') ||
      row.querySelector(':scope > a[href]');
    const found=identify(link);
    if (!found || !text(title) || link.closest(rows)!==row) return;
    if (isCard && found.kind==='song' && !matchesCard(row,found.video,text(title)))return;
    const [sub]=owned(row,'.secondary-flex-columns .flex-column,.subtitle,.byline,.flex-column');
    const desc=text(sub);
    if (/^(?:동영상|팟캐스트|에피소드|프로필|video|podcast|episode|profile)(?:$|\s|•)/i.test(desc)) return;
    const artist=text(sub?.querySelector('a[href*="channel/"],a[href*="browse/UC"]')) || desc;
    return {...found,title:text(title),artist,art:art(row)};
  }
  function scan(mode) {
    const found = new Map(),cards=new Set();
    const add = (row,group) => {
      const record=item(row);
      if (!record || (group==='top' && record.kind!=='song') || (group==='albums' && record.kind!=='album')) return;
      if ((group==='mix'||group==='again') && record.kind==='artist') return;
      if (group==='mix' && record.kind==='song') {
        const [link]=owned(row,'.title a[href*="list="],a.title[href*="list="]');
        const list=new URLSearchParams(link?.search).get('list');
        if (!/^RD[\w-]{6,130}$/.test(list)) return;
        Object.assign(record,{kind:'list',id:list,video:undefined});
      }
      const key=(group||'')+record.id;
      const firstCard=mode==='find' && row.matches(card) && record.kind==='song' && !cards.has(key);
      if(firstCard)cards.add(key);
      if (!found.has(key) || firstCard) found.set(key,{...record,group});
    };
    if (mode==='find') {
      for (const row of all(document,rows)) {
        if (!row.closest('ytmusic-player-queue,ytmusic-guide-renderer,ytmusic-nav-bar')) add(row);
      }
    } else {
      const groups=mode==='artist' ?
        [['top',/^(인기곡|인기 노래|top songs|songs)$/i],['albums',/^(앨범|albums)$/i]] :
        [['again',/^(다시 듣기|listen again)$/i],['mix',/^(맞춤 믹스|나만의 믹스|맞춤 믹스 재생목록|mixes for you|mixed for you|your mixes|made for you)$/i]];
      for (const shelf of all(document,'ytmusic-carousel-shelf-renderer,ytmusic-shelf-renderer,ytmusic-grid-renderer')) {
        const heading=text(shelf.querySelector('[role=heading],h2,h3,.title'));
        const group=groups.find(([,re])=>re.test(heading))?.[0];
        if (group) for (const row of all(shelf,rows)) add(row,group);
      }
      if (mode==='suggest' && ![...found.values()].some(x=>x.group==='mix') && document.visibilityState==='hidden') {
        all(document,'ytmusic-carousel-shelf-renderer').at(-1)?.scrollIntoView({block:'end',behavior:'instant'});
        window.scrollTo(0,document.documentElement.scrollHeight);
      }
    }
    const arr=[...found.values()];
    if (mode==='find')return {items:[...arr.filter(x=>cards.has(x.id)),...arr.filter(x=>!cards.has(x.id))].slice(0,40)};
    const primary=mode==='suggest'?'again':'top';
    return {depth:document.querySelectorAll('ytmusic-carousel-shelf-renderer').length,items:[...arr.filter(r=>r.group===primary).slice(0,20),...arr.filter(r=>r.group!==primary).slice(0,20)]};
  }
  const header='ytmusic-responsive-header-renderer,ytmusic-detail-header-renderer';
  function storeControl() {
    const button=single(all(document,header).flatMap(h=>all(h,'button[aria-pressed]')).filter(b=>
      /^(보관함에 저장|보관함에 추가|보관함에서 삭제|보관함에서 제거|보관함에 저장됨|save to library|add to library|remove from library|saved to library)$/i.test(b.getAttribute('aria-label'))));
    if (!button || button.disabled || !/^(true|false)$/.test(button.getAttribute('aria-pressed'))) return;
    return button;
  }
  globalThis.edgeAlbumState=()=>{
    const button=storeControl();
    if (button) return button.getAttribute('aria-pressed')==='true';
  };
  const songId=()=>new URLSearchParams(document.querySelector('ytmusic-player-queue-item[selected] a[href*="watch"]')?.search ||
    location.search).get('v');
  let entered='';
  async function command(q) {
    q.step='track';
    const live=()=>Date.now()<q.expires;
    const safe=async()=>live() && !!q.account && await globalThis.edgeIdentity()===q.account && live();
    const until=async (fn,ms=2300) => {
      const end=Date.now()+ms;
      while (live() && Date.now()<end) {const value=fn(); if (value) return value; await wait(100);}
    };
    const missing={error:'missing'}, unverified={error:'verify'};
    const bar=single(all(document,'ytmusic-player-bar'));
    if (!bar || songId()!==q.current) return {error:'trackChanged'};
    if (q.action==='related') {
      const unique=new Map();
      for (const link of all(bar,'.byline a[href]')) {
        const record=identify(link);
        if (record && text(link) && ['artist','album'].includes(record.kind))
          unique.set(record.id,{...record,title:text(link),art:record.kind==='album'?art(bar):''});
      }
      return {items:[...unique.values()]};
    }
    if (!await safe()) return {error:'checking'};
    if (q.action==='dislike') {
      q.step='button';
      const button=single(all(bar,'#button-shape-dislike button,button[aria-label="싫어요"],button[aria-label="Dislike"]'));
      if (!button || button.closest('ytmusic-like-button-renderer') || button.disabled || !/^(false|true)$/.test(button.getAttribute('aria-pressed'))) return missing;
      if (button.getAttribute('aria-pressed')==='true') return {error:'already'};
      if (songId()!==q.current) return {error:'trackChanged'};
      button.click();
      q.step='verify';
      const switched=()=>songId() && songId()!==q.current;
      if (await until(switched,1750)) return {ok:true};
      const next=single(all(bar,'.next-button,#next-button'));
      if (next && !next.disabled && button.getAttribute('aria-pressed')==='true' && await safe() && songId()===q.current)
        globalThis.edgeControl(next)?.click();
      return await until(switched) ? {ok:true}:unverified;
    }
    // Queues belong to the playing tab. An isolated reader's queue is never used.
    const candidates=()=>preferCard(all(document,rows).filter(row=>{
      if(row.closest('ytmusic-player-queue,ytmusic-guide-renderer,ytmusic-nav-bar'))return false;
      const song=item(row);
      return song?.video===q.video && song.title===q.title;
    }));
    const menu='ytmusic-menu-popup-renderer';
    if (all(document,menu).length || all(document,'[role=dialog]').length) return {error:'busy'};
    if (!candidates().length) {
      const input=single(all(document,'ytmusic-search-box input,ytmusic-search-box-renderer input'));
      if (!input || input===document.activeElement || input.disabled || input.value && input.value!==entered) return {error:'queue'};
      input.value=entered=q.query || q.video;
      input.dispatchEvent(new Event('input',{bubbles:true}));
      for (const type of ['keydown','keyup'])
        input.dispatchEvent(new KeyboardEvent(type,{key:'Enter',code:'Enter',keyCode:13,bubbles:true}));
      if (!await until(()=>candidates().length,4300)) return {error:'queue'};
    }
    q.step='menu';
    const selected=single(candidates());
    if (!selected) return {error:'ambiguous'};
    const button=globalThis.edgeActionMenu(selected);
    if (!button || all(document,menu).length || !await safe() || songId()!==q.current ||
        single(candidates())!==selected || globalThis.edgeActionMenu(selected)!==button)return {error:'noMenu'};
    button.click();
    const popup=await until(()=>single(all(document,menu)));
    if (!popup) return {error:'noMenu'};
    q.step='option';
    const re=q.action==='queueNext'?/^(다음에 재생|play next)$/i:/^(현재 재생목록에 추가|대기열에 추가|add to queue)$/i;
    const choice=()=>single(all(popup,'ytmusic-menu-service-item-renderer,[role=menuitem]').filter(n=>
      !n.closest('ytmusic-like-button-renderer,[disabled],[aria-disabled=true]') && re.test(text(n))));
    const option=choice();
    if (!option || !await safe() || songId()!==q.current || single(candidates())!==selected ||
        single(all(document,menu))!==popup || choice()!==option || all(document,'[role=dialog]').length)
      return {error:'noMenu'};
    const count=()=>[...document.querySelectorAll('ytmusic-player-queue-item')].filter(row=>
      [...row.querySelectorAll('a[href]')].some(a=>identify(a)?.video===q.video)).length;
    const before=count();
    const notice=()=>all(document,'ytmusic-notification-action-renderer,ytmusic-toast-renderer,tp-yt-paper-toast').map(text).join(' ');
    const prev=notice();
    q.step='verify';
    option.click();
    const seen=await until(()=>count()>before || (notice()!==prev && /추가했|추가되|다음에 재생|added to queue|play next/i.test(notice())));
    return seen?{ok:true}:unverified;
  }
  (globalThis.edgeLife?.listen || (fn=>chrome.runtime.onMessage.addListener(fn)))((q,sender,reply)=>{
    if (sender.id!==chrome.runtime.id || !(q.expires>Date.now())) return;
    if (q.type==='collectionStatus' && location.pathname==='/browse/'+q.album)
      return void reply({kept:globalThis.edgeAlbumState()});
    if (q.type==='musicDiscover') return void reply(scan(q.mode));
    if (['nowAction','queueAction'].includes(q.type)) {
      command(q).catch(()=>({error:'verify'})).then(result=>reply({...result,
        stage:result.error?(result.error==='checking'?'account':q.step):undefined}));
      return true;
    }
  });
})();
