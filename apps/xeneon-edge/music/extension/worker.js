// The build substitutes a per-install credential here, outside the content script.
const key = '__PLAYER_KEY__';
const session = crypto.randomUUID();
let inspected, lastMusic;
const sameMusic=(t,ref)=>!!t && !!ref && t.id===ref.id && t.windowId===ref.windowId && t.url===ref.url && t.incognito===false && !t.pendingUrl;
const pattern = 'https://music.youtube.com/*';
const sleep = ms => new Promise(resolve => setTimeout(resolve, ms));
let preferred;
let running = false;
const version=chrome.runtime.getManifest?.().version || '1.9.6';
let recovery,displayTouch,interactionUntil=0;
function screenState(engaged){
  return {...displayTouch?.snapshot(),recent:engaged===true || Date.now()<interactionUntil};
}
const bindPopup=(id,win)=>{musicPopup={id,win};recovery?.changed(id);};

async function exchange(data, route = 'sync', limit=4800) {
  const response = await fetch('http://127.0.0.1:17832/' + route, {
    method: 'POST', credentials: 'omit', redirect: 'error',
    headers: { 'Content-Type': 'application/json', 'X-Edge-Key': key },
    body: JSON.stringify({ ...data, session, ...(['sync','edge-next','apply-update'].includes(route)?{screen:screenState(data.engaged)}:{}) }), signal: AbortSignal.timeout(limit)
  });
  if (!response.ok) throw new Error('Bridge unavailable');
  const result=await response.json();
  if(result?.applyVersion)recovery?.update(result.applyVersion);
  return result;
}

// Temporary readers are separate from the player. Persist the scoped index only.
const readers = new Set();
// Popups cannot contain an inactive second tab. Permit a companion reader
// only for the specific player moved by this worker into its own popup.
let musicPopup;
const companions = new Map();
// Ownership is per creation, never reconstructed from URLs or old sessions.
function releaseReader(id){if(readers.delete(id))recovery?.changed(id);}
chrome.tabs.onActivated.addListener(({tabId})=>releaseReader(tabId));
chrome.tabs.onUpdated?.addListener((id,change)=>{
  if(change.audible)releaseReader(id);
  if(musicPopup?.id===id && change.url && !change.url.startsWith(musicOrigin+'/')){
    musicPopup=undefined;recovery?.changed(id,true);
  }
  if(confirmed?.tab===id && change.url && !change.url.startsWith(musicOrigin+'/'))forgetPlayer();
});
chrome.tabs.onDetached?.addListener(id=>{
  readers.delete(id);
  if(musicPopup?.id===id)musicPopup=undefined;
  recovery?.changed(id);
  if(confirmed?.tab===id)forgetPlayer();
});
let albums;
let lists;
let detail;
const pages=new Map();
function retainDetail(data) {
  if(!data?.rows || data.error)return;
  const prior=pages.get(data.album);
  // Preserve the public row handle across a refresh for unambiguous, unchanged tracks.
  const ids=new Map();
  for(const row of prior?.rows||[]) if(row.video)ids.set(row.video,ids.has(row.video)?null:row.id);
  for(const row of data.rows)if(ids.get(row.video)){row.id=ids.get(row.video);ids.delete(row.video);}
  pages.delete(data.album);
  pages.set(data.album,data);
  if(pages.size>24)pages.delete(pages.keys().next().value);
}
const recentPage=page=>page?.rows && !page.standalone && Date.now()-page.time<30000;
let libraryBusy = false;

const thumbnail = row => row?.art || (/^[\w-]{11}$/.test(row?.video) ? 'https://i.ytimg.com/vi/' + row.video + '/hqdefault.jpg' : '');
const fresh = shelf => shelf && Date.now() - shelf.time < 15 * 60 * 1000;
const tell = (tabId, data) => chrome.tabs.sendMessage(tabId, data, { frameId: 0 });
// Accept canonical form encoding (+ versus %20), reordered parameters and
// tracking parameters only. A second q/list cannot select a different target.
function routeFor(url){
  const target=new URL(url);
  const required=['q','list'].filter(name=>target.searchParams.has(name));
  return href=>{
    let page;
    try{page=new URL(href);}catch{return false;}
    if(page.origin!==musicOrigin || target.origin!==musicOrigin || page.pathname!==target.pathname ||
       page.username || page.password)return false;
    return required.every(name=>{
      const values=page.searchParams.getAll(name);
      return values.length===1 && values[0]===target.searchParams.get(name);
    });
  };
}
function albumRoute(url,album){
  const same=routeFor(url);
  return href=>{
    if(same(href))return true;
    if(!href || !album.startsWith('MPRE'))return false;
    try{
      const next=new URL(href),ids=next.searchParams.getAll('list');
      return next.origin===musicOrigin && next.pathname==='/playlist' && !next.username && !next.password &&
        ids.length===1 && /^OLAK5uy[\w-]{5,130}$/.test(ids[0]);
    }catch{return false;}
  };
}
const libraryPath = id => !id ? '/library/albums' : /^MPRE[\w-]{4,130}$/.test(id) ? '/browse/' + id :
  /^(?:OLAK5uy[\w-]{5,130}|RD[\w-]{6,130}|PL[\w-]{8,120}|LM)$/.test(id) ? '/playlist?list=' + id : null;

if (globalThis.indexedDB) globalThis.importScripts('catalog.js');
const catalog = globalThis.edgeCatalog || { load() {}, save() {} };
let account, revision = 0, recent = [], accountTab, uncertainAt = 0, temporary;
const grace = 8000;
const isDocument = key => /^temp-[a-f0-9]{8}-(?:[a-f0-9]{4}-){3}[a-f0-9]{12}$/.test(key);
function checking() {
  if (account === 'out') return false;
  if (knownAccount(account)) return !!uncertainAt;
  return !temporary || temporary.id !== account || temporary.tab !== accountTab || Date.now() - temporary.since < grace;
}
const knownAccount = key => /^[a-f0-9]{64}$/.test(key);
const newShelf = () => ({ history:[], mappings:new Map(), recentRows:[], results:new Map(), suggestions:null });
let extra = newShelf();
const musicOrigin = 'https://music.youtube.com';
if (typeof importScripts === 'function') importScripts('browse.js');
const editing = new Set(['queueNext','queueLast','dislike','forget']);
function lookupRecord(id) {
  return (isList(id) ? lists : albums)?.rows?.find(row => row.id === id) || extra.results.get(id) ||
    extra.suggestions?.rows.find(row => row.id === id) || extra.recentRows.find(row => row.id === id) ||
    (id === 'LM' ? likes() : null);
}
function knownArt(id){
  const ids=new Set([id,extra.mappings.get(id)]);
  for(const [album,list] of extra.mappings)if(list===id)ids.add(album);
  for(const source of [lists?.rows,albums?.rows,extra.recentRows,extra.suggestions?.rows,extra.results.values()]){
    if(source)for(const row of source)if(row.art && ids.has(row.id))return row.art;
  }
  return '';
}
const catalogSong = (source,song) => source === 'search' ? extra.results.get(song) ||
  extra.suggestions?.rows.find(row => row.id === song) || extra.recentRows.find(row => row.id === song) :
  fresh(pages.get(source)) && pages.get(source).rows.find(row => row.id === song);
async function rememberPlay(row) {
  recent = [row.id, ...recent.filter(id => id !== row.id)].slice(0, 12);
  extra.recentRows = [row, ...extra.recentRows.filter(x => x.id !== row.id)].slice(0,12);
  await saveCatalog();
}
const isList = id => id === 'LM' || /^(PL|RD)/.test(id);
const likes = () => ({ id: 'LM', title: '좋아요 표시한 음악', artist: 'YouTube Music' });
const saveCatalog = () => !inherited && catalog.save(account, albums, lists, recent, extra);
const playerInfo = async (tab,inspectPage=false) => {
  const detail=await Promise.race([
    tell(tab.id,{type:'libraryIdentity',detail:true,inspectPage}).catch(()=>undefined),
    sleep(850).then(()=>undefined)
  ]);
  return typeof detail==='string'?{scope:detail}:detail;
};
const identity = tab => Promise.race([
  tell(tab.id, { type: 'libraryIdentity' }).catch(() => undefined),
  sleep(850).then(() => undefined)
]);
async function switchAccount(next) {
  if (account === next) return;
  revision++;
  account = next;
  albums = lists = detail = null;
  pages.clear();
  recent = [];
  extra = newShelf();
  const expected = revision;
  const data = await catalog.load(account);
  if (!data || expected !== revision) return;
  extra.history = data.history || [];
  extra.suggestions = data.suggestions;
  extra.mappings = new Map(data.mappings || []);
  extra.recentRows = data.recentRows?.rows || [];
  albums = data.albums;
  lists = data.lists;
  recent = data.recent || [];
}
// Continuity lives only in this worker instance. A hidden *new document*
// in this same normal tab can read, but never approve an account change.
let confirmed, inherited, reconnectAt=0, missingSince=0, reloadNeeded=false;
const readActions=new Set(['home','lists','albums','tracks','history','find','artist','related','suggest','play','startList','playSong']);
function forgetPlayer(){
  confirmed=inherited=undefined;
}
function followsConfirmed(page,info){
  return confirmed && confirmed.tab===page.id && confirmed.windowId===page.windowId &&
    confirmed.scope===account && page.incognito===false && !page.pendingUrl &&
    page.url?.startsWith(musicOrigin+'/') && info?.hidden===true && isDocument(info.scope) &&
    info.scope===info.document && info.document!==confirmed.document;
}
async function observeAccount(tab, who, page, info) {
  if(tab!==accountTab || who==='out')forgetPlayer();
  const prior=inherited;
  if(knownAccount(who)){
    const owner=confirmed;
    forgetPlayer();
    if(page?.id===tab && page.incognito===false && isDocument(info?.document) &&
        page.url?.startsWith(musicOrigin+'/') && !page.pendingUrl){
      confirmed=owner?.tab===tab && owner.windowId===page.windowId && owner.scope===who && owner.document===info.document ?
        owner : {tab,scope:who,windowId:page.windowId,document:info.document};
    }
  }
  inherited=undefined;
  if (!isDocument(who)) temporary = undefined;
  else if (temporary?.tab !== tab || temporary.id !== who) temporary = {tab, id:who, since:Date.now()};
  if (tab === accountTab && knownAccount(account) && (!who || isDocument(who))) {
    uncertainAt ||= Date.now();
    if(page && followsConfirmed(page,info)){
      inherited=info.document;
      return;
    }
    if(prior)uncertainAt=Date.now();
    if (Date.now() - uncertainAt < grace) return;
    forgetPlayer();
  }
  accountTab = tab;
  uncertainAt = 0;
  await switchAccount(who || '');
}
// Bind a request to the ORIGINAL player tab and account, including while
// waiting for the single inactive reader. A different tab with the same
// avatar is not a substitute. Only a positively reported temporary document
// can use this exception. No reply is not a temporary document.
const bindPlayer=(tab,generation=revision,action)=>({tab,generation,scope:account,allowHidden:readActions.has(action)});
const denied=(side,error='checking')=>({error,side});
const playerError=error=>denied('player',error);
const readerError=error=>denied('reader',error);
const getTab=id=>chrome.tabs.get(id).catch(()=>null);
function playerState({tab,generation,scope,allowHidden}){
  if(reloadNeeded)return playerError('reload');
  if(account==='out')return playerError('login');
  if(generation!==revision || scope!==account || tab.id!==accountTab)return playerError('account');
  if(!knownAccount(scope) || (checking() && !(allowHidden && inherited)) || readers.has(tab.id))return playerError();
}
function inWindow(page,tab) {
  // Chrome creates this tab inside the player's existing profile/window.
  // Both must remain normal top-level Music tabs, never incognito.
  return tab.incognito===false && page?.incognito===false && page.windowId===tab.windowId &&
    page.url?.startsWith(musicOrigin+'/') && !page.pendingUrl && !page.discarded;
}
function readerInWindow(reader,player) {
  const pair=companions.get(reader?.id);
  if(!pair)return inWindow(reader,player);
  return pair.owner===musicPopup && player.id===pair.owner.id && player.windowId===pair.owner.win &&
    player.incognito===false && inWindow(reader,{windowId:pair.windowId,incognito:false});
}
async function playerProblem(ctx){
  const stale=playerState(ctx);
  if(stale)return stale;
  const {tab,scope}=ctx;
  const page=await getTab(tab.id);
  if(!inWindow(page,tab))return playerError();
  const info=await playerInfo(page),who=info?.scope;
  if(who==='out'){forgetPlayer();return playerError('login');}
  if(ctx.allowHidden && inherited && info?.document===inherited && followsConfirmed(page,info))return playerState(ctx);
  if(knownAccount(who) && who!==scope)forgetPlayer();
  if(who!==scope)return playerError(knownAccount(who)?'account':'checking');
  return playerState(ctx);
}
async function verified(tab,generation) {
  return !await playerProblem(bindPlayer(tab,generation));
}
async function readerProblem(ctx,id,expected){
  const reader=await getTab(id);
  if(!reader || reader.active || reader.audible || !readers.has(id))return readerError('busy');
  if(!readerInWindow(reader,ctx.tab))return readerError('account');
  if(!expected(reader.url))return readerError('stale');
  const who=await identity(reader);
  if(inherited && (who==='out' || (knownAccount(who) && who!==ctx.scope)))forgetPlayer();
  if(who==='out')return readerError('login');
  if(who!==ctx.scope && !isDocument(who))return readerError(knownAccount(who)?'account':'checking');
  return playerState(ctx);
}
async function checkPair(ctx,id,expected){
  const issue=await readerProblem(ctx,id,expected) || await playerProblem(ctx);
  if(issue)return issue;
  const [reader,player]=await Promise.all([getTab(id),getTab(ctx.tab.id)]);
  if(!inWindow(player,ctx.tab))return playerError();
  if(!readerInWindow(reader,ctx.tab))return readerError('account');
  if(!expected(reader.url))return readerError('stale');
  if(reader.active || reader.audible || !readers.has(id))return readerError('busy');
  return playerState(ctx);
}
function normalizeLists(data) {
  if (!data?.rows) return data;
  if (!data.rows.some(row => row.id === 'LM')) data.rows.unshift(likes());
  for (const row of data.rows) if (row.id === 'LM') row.title = likes().title;
  return data;
}
function mergeArt(prior, result) {
  if (prior?.rows && result?.rows) {
    const images = new Map(prior.rows.map(row => [row.id, row.art]));
    for (const row of result.rows) row.art ||= images.get(row.id);
  }
  return result;
}
function quickPicks(pins) {
  const all = new Map([...extra.recentRows, ...(lists?.rows || []), ...(albums?.rows || [])].map(row => [row.id, row]));
  if (!all.has('LM')) all.set('LM', likes());
  const ids = new Set([...pins, ...recent.filter(id => id !== 'LM'), 'LM']);
  const rows = [...ids].filter(id => all.has(id)).map(id => ({ ...all.get(id), recent: recent.includes(id) }));
  for (const row of all.values()) {
    if (rows.length >= 8) break;
    if (!ids.has(row.id)) rows.push({...row, group:'extra'});
  }
  return {rows};
}

// Serialize all readers. A library
// refresh visits Albums and Songs in the SAME inactive tab, then closes it.
let readerTail = Promise.resolve();
function readSerial(task) {
  const run = readerTail.then(async () => {
    let tabId, accepts, originalWindow;
    const unsupportedWindow=new Error('reader window');
    // A redirect invalidates the operation, not ownership of our inactive tab.
    const owns = tab => tab && tab.windowId===originalWindow && tab.incognito===false &&
      !tab.active && !tab.audible && readers.has(tab.id);
    const navigateReader = async (url, windowId, expected) => {
      if (!tabId) {
        // Chrome silently redirects tabs.create(popup) into an arbitrary
        // normal window. Choose an existing normal window in this profile
        // explicitly, and pin both endpoints until the final account check.
        let target=await chrome.windows.get(windowId).catch(()=>null);
        let owner;
        if(target?.type==='popup' && target.incognito===false && musicPopup?.win===windowId){
          owner=musicPopup;
          const normal=await chrome.windows.getAll({windowTypes:['normal']});
          target=normal.find(w=>w.type==='normal' && w.incognito===false);
          windowId=target?.id;
        }
        if(target?.type!=='normal' || target.incognito!==false || (owner && owner!==musicPopup))throw unsupportedWindow;
        const created = await chrome.tabs.create({ url, windowId, active: false });
        originalWindow=windowId;
        tabId = created.id;
        if(created.active || created.audible || created.windowId!==windowId || created.incognito!==false)throw new Error('busy');
        if(owner)companions.set(tabId,{owner,windowId});
        readers.add(tabId);
      } else {
        const page=await getTab(tabId);
        if (!owns(page) || !accepts(page.url) || page.pendingUrl) throw new Error('busy');
        await chrome.tabs.update(tabId, { url });
      }
      accepts = expected;
      return tabId;
    };
    try { return await task(navigateReader); }
    catch(error){
      if(error===unsupportedWindow)return {...readerError('unavailable'),beforeClick:true,knownFailure:true};
      throw error;
    }finally {
      if (tabId) {
        const current = await chrome.tabs.get(tabId).catch(() => null);
        if (owns(current)) await chrome.tabs.remove(tabId).catch(() => {});
        readers.delete(tabId);
        companions.delete(tabId);
        recovery?.changed(tabId,true);
      }
    }
  });
  readerTail = run.catch(() => {});
  return run;
}
async function collect(album, expires, ctx, navigateReader, owner) {
  if (owner && owner !== libraryBusy) return {error:'stale'};
  if (!navigateReader) return readSerial(reader => collect(album, expires, ctx, reader, owner));
  if (Date.now() >= expires - 950) return { error: 'timeout' };
  const initial=await playerProblem(ctx);
  if(initial)return initial;
  const path = album === 'songs' ? '/library/songs' : album === 'lists' ? '/library/playlists' : libraryPath(album);
  if (!path) return { error: 'stale' };
  const url = musicOrigin + path;
  const items = new Map();
  let changed = Date.now(), empty = false, stable = false;
  const expected = albumRoute(url,album);
  const tabId = await navigateReader(url, ctx.tab.windowId, expected);
  const started = Date.now();
  const playlist=/^PL[\w-]{8,120}$/.test(album);
  let checked = false, kept, count, rowCount, signature, settledAt, samples=0;
  while (Date.now() < expires - 950) {
    if (owner && owner !== libraryBusy) return {error:'stale'};
    const current = await chrome.tabs.get(tabId);
    if (current.active || current.audible || !readers.has(tabId)) return readerError('busy');
    if (!expected(current.url) || current.pendingUrl || current.status!=='complete') {
      if (!expected(current.url) && current.status === 'complete' && !current.pendingUrl && Date.now() - started > 1200) return readerError('stale');
      await sleep(140);
      continue;
    }
    const problem=checked ? await readerProblem(ctx,tabId,expected) : await checkPair(ctx,tabId,expected);
    if(problem){
      if(!checked && problem.side==='reader' && problem.error==='checking' && Date.now()-started<1400){await sleep(140);continue;}
      return problem;
    }
    checked=true;
    const scan = await tell(tabId, { type: 'albumScan', album, expires, advance: true }).catch(() => null);
    if (scan?.error === 'unavailable' && Date.now() - started < 1200) { await sleep(160); continue; }
    if (scan?.error) return await checkPair(ctx,tabId,expected) ||
      (scan.error==='login' ? readerError('login') : {error:scan.error});
    if(playlist && !scan?.items){settledAt=undefined;samples=0;}
    if (scan?.items) {
      if (typeof scan.kept === 'boolean') kept = scan.kept;
      const previous = items.size;
      // Positional row IDs are reused while Music loads the next page. Never
      // combine the tail of an old playlist with a newly rendered prefix.
      const prior=playlist?new Map(items):items;
      if(playlist)items.clear();
      for (const item of scan.items) {
        if (!album && !libraryPath(item.id)) continue;
        if (album === 'songs' && (!item.album || !libraryPath(item.album))) continue;
        if (!items.has(item.id) && items.size >= 2000) break;
        if (scan.list && !item.list) item.list = scan.list;
        const old=prior.get(item.id);
        if (!item.art && old?.art && (!playlist || old.video===item.video)) item.art=old.art;
        items.set(item.id, item);
      }
      empty = scan.empty && !items.size;
      if(playlist){
        count=scan.count;
        rowCount=scan.rowCount;
        const now=Date.now();
        const order=JSON.stringify([rowCount,scan.items.map(row=>[row.index,row.video,row.title,row.disabled])]);
        if(signature!==order){
          signature=order;changed=now;settledAt=undefined;samples=0;
        }
        if(rowCount>=2000 || items.size>=2000)break;
        if(scan.loading || !scan.atEnd || !(rowCount || empty)){
          settledAt=undefined;samples=0;
        }else{
          settledAt??=now;
          samples++;
          const quiet=rowCount>=50?3000:count===rowCount?1250:2350;
          if(samples>=3 && now-settledAt>=quiet){stable=true;break;}
        }
        if(settledAt===undefined && now-changed>9500)break;
      }else{
        if (previous !== items.size) changed = Date.now();
        if (items.size >= 2000) break;
        if ((items.size || empty) && Date.now() - changed > 1250){stable=true;break;}
      }
    }
    await sleep(310);
  }
  const finalCheck=await checkPair(ctx,tabId,expected);
  if(finalCheck)return finalCheck;
  if (!items.size && !empty && !rowCount) return { error: playlist?'playlistRead':'unavailable' };
  const rows = Array.from(items.values());
  if (album && album !== 'lists') for (const row of rows) row.id = crypto.randomUUID();
  return { rows, album, kept, count, rowCount, time: Date.now(), partial: !stable };
}

async function collection(expires, ctx, owner) {
  const [records, saved] = await readSerial(async navigateReader => {
    const read = (id, end) => collect(id, end, ctx, navigateReader, owner).catch(() => ({ error: 'unavailable' }));
    const albumsPage = await read('', Math.min(expires, Date.now() + 14200));
    if (albumsPage.side || ['checking','busy','account','login','stale'].includes(albumsPage.error)) return [albumsPage, albumsPage];
    return [albumsPage, await read('songs', expires)];
  });
  if (saved.side || ['checking','stale','account','login','busy'].includes(saved.error)) return saved;
  const issue=await playerProblem(ctx);
  if(issue)return issue;
  const byId = new Map();
  for (const album of records.rows || []) byId.set(album.id, { ...album, savedSongs: [] });
  for (const track of saved.rows || []) {
    if (!byId.has(track.album)) {
      byId.set(track.album, { id: track.album, title: track.albumTitle, artist: track.artist, art: track.art, savedSongs: [] });
    }
    const entry = byId.get(track.album);
    entry.art ||= track.art;
    entry.savedSongs.push(track);
  }
  if (!byId.size && (records.error || saved.error)) return { error: records.error || saved.error };
  // Hidden Music tabs can leave every lazy thumbnail blank. Prefer the
  // actual cover from any row, then the saved track's YouTube thumbnail.
  for (const entry of byId.values()) {
    const video = entry.savedSongs.find(row => /^[\w-]{11}$/.test(row.video))?.video;
    if (!entry.art && video) entry.art = 'https://i.ytimg.com/vi/' + video + '/hqdefault.jpg';
  }
  const partial = !!(records.error || saved.error || records.partial || saved.partial || byId.size > 2000);
  return { rows: [...byId.values()].slice(0, 2000), time: Date.now(), partial };
}

async function openRecord(record, expires, ctx, owner) {
  const data = await collect(record.id, expires, ctx, undefined, owner);
  const issue=await playerProblem(ctx);
  if(issue)return issue;
  if (owner && owner !== libraryBusy) return {error:'stale'};
  const saved = record.savedSongs || [];
  if (data.error && (data.side || !saved.length || !['unavailable', 'timeout'].includes(data.error))) return data;
  const byVideo = new Map(saved.map(row => [row.video, row]));
  const rows = data.rows || [];
  if (rows[0] && isList(record.id)) rows[0].art ||= thumbnail(rows[0]);
  if (!record.art && thumbnail(rows[0])) record.art = thumbnail(rows[0]);
  for (const row of rows) {
    row.saved = byVideo.delete(row.video);
    row.artist ||= record.artist;
  }
  // A library version and the currently published edition can have different track IDs.
  for (const row of byVideo.values()) rows.push({ ...row, id: crypto.randomUUID(), saved: true });
  return { rows, kept: data.kept, album: record.id, time: Date.now(), partial: !!data.partial || !data.rows };
}

function mapAlbum(record, data) {
  if (!record.id.startsWith('MPRE')) return;
  const ids = new Set((data.rows || []).map(x => x.list).filter(id => /^OLAK5uy[\w-]{5,130}$/.test(id)));
  if (ids.size === 1) extra.mappings.set(record.id,[...ids][0]);
}
async function startList(record, tab, expires, generation) {
  const album = record.id;
  let list = album.startsWith('MPRE') ? extra.mappings.get(album) : album;
  if (!list) {
    const data = await openRecord(record,expires,bindPlayer(tab,generation,'startList'));
    if (generation !== revision) return {error:'account'};
    if (data.error) return data;
    mapAlbum(record,data);
    await saveCatalog();
    list = extra.mappings.get(album);
    if (!list) {
      const first = data.rows.find(x=>!x.disabled);
      if (!first) return {error:'empty'};
      return playSelected(first,album,first.list,tab.id,expires);
    }
  }
  if (!libraryPath(list) || !libraryPath(list).startsWith('/playlist')) return {error:'missing'};
  return playSelected({title:record.title},album,list,tab.id,expires,false,true);
}
async function playFromAlbum({ album, song, expires, shuffle }, target) {
  const row = catalogSong(album,song);
  if (!row || row.disabled || Date.now() >= expires) return { error: 'unplayable' };
  const list = isList(album) ? album : row.list || (album.startsWith('OLAK5uy') ? album : '');
  return playSelected(row, album, list, target, expires, shuffle);
}
const gestureJobs=new Map();
// hasBeenActive tells us to prepare a fallback, not whether Chrome allows
// sound. Once a route has selected a song, both attempts are resume-only.
async function firstStart(target,job,initial,list='',since=Date.now()){
  const id=initial.id,scope=account,generation=revision,doc=job.docToken;
  const changed=()=>target!==accountTab || revision!==generation || scope!==account || Date.now()>=job.expires;
  const same=s=>s?.id===id && (!list || s.list===list);
  const stopped={error:'trackChanged'};
  if(changed() || !doc || !same(initial))return stopped;
  const deadline=Math.min(since+1850,job.expires-300);
  let point=initial.playing && initial.duration ? initial.position : undefined;
  if(!initial.playing){
    const attempt={type:'attemptResume',id,list,doc,scope,expires:Math.min(job.expires,Date.now()+1850)};
    const response=await Promise.race([tell(target,attempt).catch(()=>null),
      sleep(Math.max(100,deadline-Date.now())).then(()=>({waiting:true}))]);
    if(!response || response.error || changed())return stopped;
    if(response.denied)point=null;
  }
  while(point!==null && Date.now()<deadline){
    const state=(await read({id:target}))?.state;
    if(changed() || !same(state))return stopped;
    if(state.playing && state.duration && !state.timingPending){
      if(point!==undefined && state.position>point+.05)return {ok:true,firstPlay:'direct'};
      point=state.position;
    }
    await sleep(110);
  }
  const details=await playerInfo({id:target});
  const latest=(await read({id:target}))?.state;
  if(changed() || details?.document!==doc || details.scope!==scope || !same(latest))return stopped;
  if(latest.playing && latest.duration && typeof point==='number' && latest.position>point+.05)
    return {ok:true,firstPlay:'direct'};
  const result=await displayTouch(target,{type:'resume',id,list,doc},job,scope);
  if(changed())return stopped;
  return result?.ok?{ok:true,firstPlay:result.firstPlay==='direct'?'direct':'touch'}:result||{error:'paused'};
}

async function playSelected(row,album,list,target,expires,shuffle=false,direct=false) {
  const generation = revision;
  if (expires <= Date.now()) return {error:'timeout'};
  const touch=gestureJobs.get(expires);
  const intent={ type:'albumNavigate', album, video:row.video, list, expires, direct, title:direct?row.title:undefined };
  const since=Date.now();
  if(touch)intent.doc=touch.docToken;
  const result = await Promise.race([
    tell(target, intent)
      .catch(()=>({error:'reload'})),
    sleep(5100).then(()=>({error:'reload'}))
  ]);
  if (!result?.ok) return result || { error: 'reload' };
  const rowDeadline=Date.now()+4500;
  let clicked = direct || !!row.video, selectedId, initial, attempted = false, matched = false, pausedAt;
  while (Date.now() < expires - 400) {
    await sleep(180);
    if (revision !== generation || target !== accountTab) return {error:'account'};
    if (!clicked) {
      if(Date.now()>rowDeadline)return {error:'manualPlay'};
      const response = await Promise.race([
        tell(target, { type:'albumRow', album, index:row.index, title:row.title, expires:Math.min(expires,rowDeadline) }).catch(()=>null),
        sleep(1400).then(()=>null)
      ]);
      if(!response)return {error:'reload'};
      if (!response.loading && !response.ok) return { error: 'manualPlay' };
      clicked = !!response?.ok;
      continue;
    }
    const state = (await read({ id: target }))?.state;
    if (!state) continue;
    if(touch && result.selected && state.id!==result.selected){
      if(Date.now()-since>2400)return {error:'trackChanged'};
      continue;
    }
    if (direct || list?.startsWith('RDAMVM')) {
      const tab = await chrome.tabs.get(target);
      const url = new URL(tab.url);
      if (!direct && state.id!==row.video) continue;
      if (tab.pendingUrl || url.origin !== musicOrigin || url.pathname !== '/watch' ||
          url.searchParams.get('list') !== list || !/^[\w-]{11}$/.test(state.id) ||
          (url.searchParams.has('v') && url.searchParams.get('v') !== state.id)) continue;
    } else if (row.video ? state.id !== row.video : state.title !== row.title) continue;
    if(touch && displayTouch && !touch.firstPlay){
      const outcome=await firstStart(target,touch,state,list,since);
      if(!outcome.ok)return outcome;
      touch.firstPlay=outcome.firstPlay;
      if(!shuffle || state.shuffle)return {ok:true,started:state.id,shuffled:!!state.shuffle};
      attempted=true;
      selectedId=state.id;
      continue;
    }
    if(touch && selectedId && state.id!==selectedId)return {error:'trackChanged'};
    if (state.id !== selectedId) { selectedId = state.id; initial = pausedAt = undefined; }
    matched = true;
    if (!state.duration) { initial = pausedAt = undefined; continue; }
    if (state.playing) {
      if (initial !== undefined && state.position > initial + 0.05) {
        if (!shuffle || state.shuffle) return { ok: true, started: state.id, shuffled: !!state.shuffle };
        if (!state.capabilities.includes('shuffle')) return { ok: true, started: state.id, shuffled: false };
        const sent = await tell(target, { type: 'command', id: state.id, action: 'shuffle', expires }).catch(() => null);
        const end = Math.min(expires - 300, Date.now() + 1900);
        while (sent?.ok && Date.now() < end) {
          await sleep(160);
          const next = (await read({ id: target }))?.state;
          if (next?.shuffle) return { ok: true, started: state.id, shuffled: true };
        }
        return { ok: true, started: state.id, shuffled: false };
      }
      initial = state.position;
    } else if ((direct || row.video) && !attempted && initial === undefined && state.duration) {
      pausedAt ||= Date.now();
      if (Date.now() - pausedAt > 750) {
        attempted = true;
        await tell(target, { type: 'startSelected', video: selectedId, expires }).catch(() => null);
      }
    }
  }
  return { error: matched ? 'paused' : 'manualPlay' };
}

const explorer = globalThis.createBrowse?.({ origin:musicOrigin, routeFor, libraryPath, tell, readSerial, sleep, bindPlayer, playerProblem, checkPair,
  owns:id=>readers.has(id), verified, state:()=>({account,revision,checking:checking(),extra,albums}),
  lookupRecord, catalogSong, thumbnail, knownArt, saveCatalog, rememberPlay, playSelected, read });
async function libraryRequest(query, tab) {
  if (!tab || Date.now() >= query.expires) return { error: 'offline' };
  if(['focus','create','rename','delete','add','remove','manage','keep','unkeep','top','bottom'].includes(query.action))return {error:'retired'};
  const generation=revision,ctx=bindPlayer(tab,generation,query.action);
  const { action, offset, album, expires } = query;
  const initial=await playerProblem(ctx);
  if(initial)return initial;
  if(query.resume && query.resume!==ctx.scope)return playerError('account');
  if (explorer?.has(action)) return explorer.request(query,tab,generation);
  let shelf;
  if (action === 'home') {
    shelf = quickPicks(query.pins || []);
  } else if (action === 'lists' || action === 'albums') {
    const playlist = action === 'lists';
    shelf = playlist ? lists : albums;
    if (!offset && (query.force || !shelf?.rows || shelf.standalone || (!query.cached && !recentPage(shelf)))) {
      const data = playlist ? normalizeLists(await collect('lists', expires, ctx, undefined, query)) :
        await collection(expires, ctx, query);
      if (libraryBusy !== query) return {error:'stale'};
      if (generation !== revision) return playerError('account');
      if (data.error) return data;
      const issue=await playerProblem(ctx);
      if(issue)return issue;
      shelf = mergeArt(shelf, data);
      if (playlist) lists = shelf;
      else albums = shelf;
      await saveCatalog();
    }
  } else {
    const record = lookupRecord(album) || (query.resume && libraryPath(album)?{id:album,title:'YouTube Music'}:null);
    if (!record) return { error: 'stale' };
    if (action === 'play' || action === 'startList') {
      if(action==='play')detail=pages.get(album);
      const result = action === 'startList' ? await startList(record,tab,expires,generation) : await playFromAlbum(query, tab.id);
      if (generation === revision && result.ok) await rememberPlay(record);
      return result;
    }
    if (action !== 'tracks') return { error: 'unavailable' };
    detail=pages.get(album);
    if (!offset && (query.force || !detail || (detail.partial && /^PL/.test(album)) || (!query.cached && !recentPage(detail)))) {
      const data = await openRecord(record, expires, ctx, query);
      if (libraryBusy !== query) return {error:'stale'};
      if (generation !== revision) return playerError('account');
      if(data.error)return data;
      detail = data;
      retainDetail(data);
      mapAlbum(record,data);
      if (!lists && album === 'LM') {
        // Keep a standalone LM cover without marking the whole list index loaded.
        lists = { rows: [record], standalone: true, time: 0 };
      }
      await saveCatalog();
    }
    shelf = detail;
  }
  const finalCheck=await playerProblem(ctx);
  if(finalCheck)return finalCheck;
  if (shelf?.error) return { error: shelf.error };
  if (!shelf?.rows || (album && album !== shelf.album)) return { error: 'stale' };
  const items = shelf.rows.slice(offset, offset + 40).map(({ id, title, artist, art, duration, disabled, saved, savedSongs, video, recent, group, kind }) =>
    ({ id, title, artist, art, duration, disabled, saved, group, kind, savedCount: savedSongs?.length, recent,
      trackId: action === 'tracks' ? video : undefined }));
  return { items, observed:shelf.time, kept:shelf.kept, more: shelf.rows.length > offset + items.length, partial: shelf.partial };
}

// The helper retains the exact row read by this worker, even across a service worker restart.
let suggestion;
async function serveLibrary(query, tab, docToken) {
  if (!['history','home'].includes(query.action) && suggestion) suggestion.cancelled=true;
  if (query.action==='suggest') suggestion=query;
  let result = { error: 'busy' };
  const home = ['history','home','suggest'].includes(query.action);
  const replaced = query.panelId && libraryBusy?.panelId === query.panelId;
  const playback=['playSong','startList','play','radio'].includes(query.action);
  if (home || playback || !libraryBusy || replaced) {
    if (!home && !playback) libraryBusy=query;
    try {
      const ctx=bindPlayer(tab,revision,query.action);
      if(playback && query.touch)gestureJobs.set(query.expires,Object.assign(query,{docToken}));
      result=await libraryRequest(query,tab);
      if(!result.error && !playback){
        const issue=await playerProblem(ctx);
        if(issue)result=editing.has(query.action)?{error:'verify',side:issue.side}:issue;
      }
    }
    catch { result = { error: 'unavailable' }; }
    finally { if(query.touch)gestureJobs.delete(query.expires);if (libraryBusy===query) libraryBusy = false; }
  }
  if (Date.now() < query.expires) {
    await exchange({ nonce: query.nonce, firstPlay:query.firstPlay, ...result }, 'library-result').catch(() => {});
  }
}

async function read(tab) {
  try {
    const state = await Promise.race([
      chrome.tabs.sendMessage(tab.id, { type: 'snapshot' }, { frameId: 0 }),
      sleep(1000)
    ]);
    // null is an explicit idle/ad reply. A timeout or a missing receiver
    // is different, even if the identity listener is still attached.
    if (state === undefined) return undefined;
    return state?.id ? { state, tabId: tab.id } : null;
  } catch {
    return undefined;
  }
}

// A live Music tab without a selected song still answers libraryIdentity.
// Dead extension contexts can survive an update and must not win by preference.
async function choosePlayer(tabs){
  const samples=await Promise.all(tabs.map(async tab=>{
    const [player,info]=await Promise.all([read(tab),playerInfo(tab,true)]);
    return {tab,player,info};
  }));
  if(samples.some(({info})=>info?.page?.visible && (info.page.isActive || info.page.recent)))
    interactionUntil=Date.now()+1600;
  const responding=samples.filter(s=>s.info?.scope);
  const playing=responding.find(s=>s.tab.id===preferred && s.player?.state.playing) ||
    responding.find(s=>s.player?.state.playing);
  if(playing)return playing;
  // During an extension update Chrome preserves the audible document but
  // detaches its scripts. A different, paused tab must never take its place.
  const detached=samples.find(s=>s.tab.audible && (!s.info?.scope || s.player===undefined));
  if(detached)return {tab:detached.tab,audibleReload:true};
  // An unanswered modal can also stop the sound. Keep the last proven
  // player ahead of unrelated, paused tabs until a different tab plays.
  const stalled=samples.find(s=>sameMusic(s.tab,lastMusic) && (!s.info?.scope || s.player===undefined));
  if(stalled && !responding.some(s=>s.tab.audible))return stalled;
  const audible=responding.find(s=>s.tab.audible);
  if(audible)return audible;
  const pool=responding.length?responding:samples;
  return pool.find(s=>s.tab.id===preferred && s.player) ||
    pool.find(s=>s.player) || pool.find(s=>s.tab.id===preferred) || pool.find(s=>s.tab.active) || pool[0];
}
async function chooseForDisplay(tabs,inspect){
  const choice=await choosePlayer(tabs);
  if(inspect && lastMusic && !sameMusic(choice.tab,lastMusic))throw Error('changed');
  if(!choice.info?.scope || choice.player===undefined){
    if(tabs.length>1 && !sameMusic(choice.tab,lastMusic) &&
        !(choice.tab.audible && tabs.filter(t=>t.audible).length===1))throw Error('identify');
    return {...choice,inspect:true};
  }
  return choice;
}
let lastTarget, gone = false, modalAttempt;
async function markGone() {
  if (gone || !lastTarget) return;
  gone = true;
  await exchange({},'gone').catch(()=>{gone = false;});
}
chrome.tabs.onRemoved?.addListener(async tabId => {
  readers.delete(tabId);
  if(musicPopup?.id===tabId)musicPopup=undefined;
  recovery?.changed(tabId,true);
  if(inspected?.id===tabId)inspected=undefined;
  if(lastMusic?.id===tabId)lastMusic=undefined;
  if(confirmed?.tab===tabId)forgetPlayer();
  if (tabId !== lastTarget) return;
  const tabs = await chrome.tabs.query({url:pattern});
  if (!tabs.some(tab => !readers.has(tab.id))) await markGone();
});
async function run() {
  if (running) return;
  running = true;
  let ack;
  try {
    await recovery?.start();
    for (;;) {
      const tabs = (await chrome.tabs.query({ url: pattern, discarded: false })).filter(tab => tab.incognito!==true && !readers.has(tab.id));
      if (!tabs.length) {
        if (libraryBusy) { await sleep(300); continue; }
        if (!(await chrome.tabs.query({url:pattern})).some(tab=>!readers.has(tab.id))) await markGone();
        temporary = inspected = lastMusic = undefined;
        forgetPlayer();missingSince=reconnectAt=0;reloadNeeded=false;
        uncertainAt = 0;
        await switchAccount(undefined);
        break;
      }
      const {tab:target,player,info,audibleReload}=await choosePlayer(tabs);
      if(player)preferred=player.tabId;
      const responds=!!info?.scope && player!==undefined;
      if(responds)recovery?.healthy(target.id);
      else if(recovery && target.status==='complete' && !target.pendingUrl)
        void recovery.attach(target,true);
      if(responds)reconnectAt=0;
      else reconnectAt ||= Date.now();
      const reconnecting=!!recovery && !responds && recovery.recovering(target.id) && Date.now()-reconnectAt<6800;
      if(responds || !sameMusic(target,inspected))inspected=undefined;
      if(responds && target.incognito===false && !target.pendingUrl)lastMusic={id:target.id,windowId:target.windowId,url:target.url};
      const ownedPopup=musicPopup?.id===target.id && musicPopup.win===target.windowId;
      if(responds || (!ownedPopup && (target.status!=='complete' || target.pendingUrl)))missingSince=0;
      else missingSince ||= Date.now();
      reloadNeeded=!!audibleReload || (!responds && Date.now()-reconnectAt>=6800) || (!!missingSince && Date.now()-missingSince>=1200);
      if(responds)modalAttempt=undefined;
      if(reloadNeeded && !responds && musicPopup?.id===target.id && musicPopup.win===target.windowId &&
         modalAttempt!==target.id && target.incognito===false && target.active){
        const only=await chrome.tabs.query({windowId:target.windowId});
        const win=await chrome.windows.get(target.windowId).catch(()=>null);
        if(only.length===1 && only[0].id===target.id && win?.type==='popup' && win.incognito===false){
          modalAttempt=target.id;
          const action=await exchange({id:target.id},'dialog').catch(()=>null);
          if(action?.cancelled){missingSince=0;continue;}
        }
      }
      const screenChecked=!!inspected && Date.now()-inspected.time>=1500;
      // A frozen page has no identity response. Do not treat the missing
      // response as a change of user, or transfer its scope to another tab.
      if(responds || !sameMusic(target,lastMusic))await observeAccount(target.id,info?.scope,target,info);
      lastTarget = target.id;
      gone = false;
      try {
        const outgoing=ack;
        const sample=responds?player?.state:undefined;
        const playerIssue=responds?undefined:audibleReload?'audible':info?.scope?'snapshot':player===undefined?'both':'identity';
        // The widget gets its playlists from the account library, not the guide.
        const page=info?.page && {...info.page,
          libraryPlaylists:new Set((lists?.rows||[]).filter(r=>r.id && r.title).map(r=>r.id)).size,
          libraryRead:!!lists?.rows && !lists.standalone,libraryPartial:!!lists?.partial,
          queueRows:sample?.queueRows??info.page.queueRows,queueVisible:sample?.queueTotal||0,queueFallback:!!sample?.queueFallback,
          queueShown:(sample?.history?.length||0)+(sample?.queue?.length||0),
          queueUpcoming:sample?.upcomingTotal||0,queueNextShown:sample?.queue?.length||0};
        const { command, library, pause } = await exchange({ state: sample ?? null, ack, library: true, playlists: true, version,autoUpdate:!!recovery,reconnecting,playerIssue,page,touchRequired:!!info?.touchRequired, screenChecked, audibleReload, surface:true, playerGuard:true, readOnly:!!inherited, reloadNeeded, playlistGuard:true, checking:checking()||!responds, discover:true, scoped:true, scope:account });
        if(ack===outgoing)ack = undefined;
        if (pause && player?.state.id === pause) {
          await tell(target.id,{ type:'sleepPause',id:pause,expires:Date.now()+950 }).catch(()=>{});
          await sleep(120);
        }
        if (library) {
          void serveLibrary(library, target, info?.document);
        }
        if (command && player) {
          const { nonce, ...request } = command;
          ack = { nonce, ok: false };
          if (player.state.id === request.id && Date.now() < request.expires &&
              (request.action !== 'like' || await verified(target,revision))) {
            if(request.action==='playPause' && request.touch && !player.state.playing && displayTouch){
              ack=undefined;
              void firstStart(target.id,{...command,docToken:info?.document},player.state)
                .then(result=>{ack={nonce,ok:!!result?.ok,firstPlay:result?.firstPlay};},()=>{ack={nonce,ok:false};});
              continue;
            }
            const response = await Promise.race([
              chrome.tabs.sendMessage(player.tabId, { ...request, type: 'command' }, { frameId: 0 }),
              sleep(request.action==='seek'?3600:1600).then(() => null)
            ]);
            ack.ok = response?.ok === true;
          }
        }
      } catch {
        await sleep(700);
      }
    }
  } finally {
    running = false;
  }
}

chrome.runtime.onMessage.addListener((message, sender) => {
  if(sender.tab?.incognito)return;
  if(message.type==='edgeNavigation' && sender.id===chrome.runtime.id && sender.frameId===0 && sender.tab &&
      sender.url?.startsWith(musicOrigin+'/') && !readers.has(sender.tab.id)){
    const {kind,at,path,mode,user,blocked,recent}=message;
    recovery?.record({kind,at,path,mode,user,blocked,recent});return;
  }
  if(message.type==='player' && sender.id===chrome.runtime.id && sender.frameId===0 && sender.tab &&
      sender.url?.startsWith(musicOrigin+'/')){
    recovery?.remember(sender);
    if(message.playing)releaseReader(sender.tab.id);
    if(readers.has(sender.tab.id))return;
    preferred = sender.tab.id;
    run();
  }
});
chrome.runtime.onStartup.addListener(run);
chrome.runtime.onInstalled.addListener(run);

// Startup recovers listeners in place. A verified, hidden browser prompt
// is the only automatic promotion that does not follow a widget press.
if(globalThis.indexedDB && chrome.windows?.create){
  if(chrome.scripting){
    importScripts('recovery.js');
    recovery=globalThis.createRecovery({catalog,readers,tabById:getTab,pattern,origin:musicOrigin,tell,sleep,version,
      popup:()=>musicPopup,onPopup:bindPopup,trigger:run,exchange});
    void run();
  }
  importScripts('edge.js');
  displayTouch=globalThis.edgeDisplay({exchange,pattern,musicOrigin,tell,sleep,readers,choosePlayer:chooseForDisplay,run,
    revealed:tab=>{inspected={id:tab.id,windowId:tab.windowId,url:tab.url,time:Date.now()};},
    bound:bindPopup,restore:()=>musicPopup,ready:()=>recovery?.start(),select:id=>{preferred=id;},target:()=>lastTarget});
}
