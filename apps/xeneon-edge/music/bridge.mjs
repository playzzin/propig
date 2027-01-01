import { createServer } from 'node:http';
import { randomUUID, createHash } from 'node:crypto';
import { readFileSync } from 'node:fs';
import { runInstalled } from './bridge-service.mjs';
import { fileURLToPath, pathToFileURL } from 'node:url';
import { lookup, localizedPair } from './lyrics.mjs';
import { createProfiles } from './profiles.mjs';
import { join } from 'node:path';
import { homedir } from 'node:os';
import { createSleep } from './sleep.mjs';
import { createRecovery } from './recovery.mjs';
import { createCovers } from './covers.mjs';
import { createSurface, createScreenGuard, viewRequest } from './edge-window.mjs';
import { launchMusic } from './launcher.mjs';

const actions = new Set(['playPause', 'previous', 'next', 'shuffle', 'repeat', 'like', 'queue', 'seek', 'volume']);
const string = value => typeof value === 'string' ? value.slice(0, 240).trim() : '';
const bounded = (n, max) => Number.isFinite(n) && n >= 0 && n <= max;
const skip = action => action === 'previous' || action === 'next';
const matchKey = id => typeof id === 'string' && /^[\w-]{11}$/.test(id) ?
  createHash('sha256').update(id).digest('hex').slice(0, 20) : '';
const artwork = value => typeof value === 'string' && value.length <= 1800 &&
  /^https:\/\/(?:lh3\.googleusercontent\.com|i\.ytimg\.com|yt3\.ggpht\.com|yt3\.googleusercontent\.com)\//i.test(value)
  ? value : '';

function track(item) {
  return { id: string(item?.id), title: string(item?.title), artist: string(item?.artist), art: artwork(item?.art),
    current: item?.current === true };
}

function queueTrack(item){
  const result=track(item);
  if(item?.disabled===true)result.disabled=true;
  if(item?.repeated===true && result.id.startsWith('row-'))result.repeated=true;
  if(typeof item?.art==='string' && item.art.length<=3000 && /^data:image\/jpeg;base64,\/9j\/[a-zA-Z0-9+/]+={0,2}$/.test(item.art))
    result.art=item.art;
  result.duration=bounded(item?.duration,86400)?item.duration:0;
  return result;
}
function normalize(input) {
  const base = track(input);
  if (!base.id || !base.title || !Array.isArray(input.capabilities)) return null;
  return {
    ...base, album: string(input.album),
    list: typeof input.list === 'string' && /^(?:LM|PL[\w-]{8,120}|OLAK5uy[\w-]{5,130}|RD[\w-]{6,130})$/.test(input.list) ? input.list : '', playing: input.playing === true,
    match: input.hasVideo === false ? '' : matchKey(base.id),
    duration: bounded(input.duration, 86400) ? input.duration : 0,
    position: bounded(input.position, 86400) ? input.position : 0,
    timingPending: input.timingPending === true, touchRequired:input.touchRequired===true,
    volume: bounded(input.volume, 1) ? input.volume : 0,
    repeat: ['all', 'one'].includes(input.repeat) ? input.repeat : 'off',
    shuffle: input.shuffle === true, liked: input.liked === true,
    queueTotal: Number.isSafeInteger(input.queueTotal) && bounded(input.queueTotal,100000)?input.queueTotal:0,
    upcomingTotal: Number.isSafeInteger(input.upcomingTotal) && bounded(input.upcomingTotal,100000)?input.upcomingTotal:0,
    queue: Array.isArray(input.queue) ? input.queue.slice(0, 20).map(queueTrack).filter(x => x.id && x.title) : [],
    history: Array.isArray(input.history) ? input.history.slice(-10).map(queueTrack).filter(x => x.id && x.title) : [],
    capabilities: [...actions].filter(key => input.capabilities.includes(key))
  };
}

const queueChoice=(state,id)=>[...state.history,...state.queue].find(item=>!item.current && !item.disabled && item.id===id);
// Verification only, after the worker has acknowledged the original row.
// A new DOM tree gives each duplicate a new opaque ID. Align the two
// windows by absolute queue position, never by "first matching title".
function redrawnRow(selection,state,selected){
  const {item,prior,progress}=selection;
  selection.progress=undefined;
  if(!selected?.repeated || !selected.id.startsWith('row-') ||
     !prior.queueTotal || prior.queueTotal!==state.queueTotal || prior.list!==state.list)return 'queueChanged';
  const windowOf=s=>{
    const rows=[...s.history,...s.queue];
    const index=s.queueTotal-s.upcomingTotal-1;
    const first=index+1-s.history.length;
    if(first<0 || first+rows.length>s.queueTotal || !s.history.at(-1)?.current ||
       rows.filter(r=>r.current).length!==1 || new Set(rows.map(r=>r.id)).size!==rows.length)return;
    return {rows,index,first};
  };
  const a=windowOf(prior),b=windowOf(state);
  if(!a || !b)return 'noContext';
  if(a.first+a.rows.indexOf(item)!==b.index)return 'wrongPosition';
  if(a.rows.some(row=>row.id===selected.id) || b.rows.some(row=>row.id===item.id))return 'wrongRow';
  const anchors=new Set();
  for(let n=Math.max(a.first,b.first);n<Math.min(a.first+a.rows.length,b.first+b.rows.length);n++){
    const old=a.rows[n-a.first],next=b.rows[n-b.first];
    if(old.title!==next.title || old.artist!==next.artist || old.duration!==next.duration)return 'orderChanged';
    if(old.id!==next.id && (!old.id.startsWith('row-') || !next.id.startsWith('row-') ||
       a.rows.some(x=>x.id===next.id) || b.rows.some(x=>x.id===old.id)))return 'orderChanged';
    if(old.title!==item.title || old.artist!==item.artist)anchors.add(JSON.stringify([old.title,old.artist]));
  }
  if(anchors.size<2)return 'noContext';
  if(state.title!==item.title || !item.artist || state.artist!==item.artist)return 'labels';
  if(state.timingPending || !item.duration || !state.duration || Math.abs(item.duration-state.duration)>2 ||
     state.position>6)return 'clock';
  // With a replacement tree the marker alone is not proof of playback.
  // Require two matching samples and a clock that has actually advanced.
  selection.progress={id:state.id,position:state.position};
  if(progress?.id!==state.id || state.position<=progress.position)return 'progress';
  return 'sequence';
}
function queueReached(selection,state){
  const wait=reason=>{selection.proof=reason;return false;};
  if(!state?.playing){
    selection.progress=undefined;
    return wait(state?'paused':'noPlayer');
  }
  const {item,prior}=selection;
  const selected=state.history.find(row=>row.current);
  const labelsMatch=row=>row.title===item.title && row.artist===item.artist;
  // Equal titles cannot confirm which occurrence was activated. Require
  // the exact row and a fresh song clock when replaying the same recording.
  const proof=item.repeated && selected?.id!==item.id?redrawnRow(selection,state,selected):'row';
  if(proof!=='row' && proof!=='sequence')return wait(proof);
  selection.proof=proof;
  if(state.id===prior.id && state.title===prior.title && state.artist===prior.artist){
    const previous=prior.history.find(row=>row.current);
    return (item.repeated && previous && previous.id!==item.id && labelsMatch(state) &&
      !state.timingPending && state.duration>0 && state.position<=6 &&
      (prior.position<2 || state.position<prior.position)) || wait('clock');
  }
  // Selection often changes before the player bar. Never acknowledge the
  // previous title, a different selected row, or a paused target.
  const hasVideo=/^[\w-]{11}$/.test(item.id);
  if(hasVideo && state.match && state.id!==item.id)return wait('video');
  if(selected && selected.id!==item.id && !(item.id.startsWith('row-') && labelsMatch(selected)))return wait('wrongRow');
  if(hasVideo && state.id===item.id)return state.title===item.title || state.title!==prior.title || wait('labels');
  return (state.title===item.title && (selected?.id===item.id || labelsMatch(state))) || wait('labels');
}

function validCommand({ action, value }, state) {
  if (!state.capabilities.includes(action)) return false;
  switch (action) {
    case 'volume': return bounded(value, 1);
    case 'seek': return state.duration > 0 && bounded(value, state.duration);
    case 'queue': return !!queueChoice(state,value);
    default: return value === undefined;
  }
}

// The widget can only select opaque IDs from the worker's last collection.
// Navigation targets and DOM handles never cross the loopback connection.
const retired = new Set(['create','rename','delete','add','remove','manage','top','bottom','keep','unkeep']);
const modern = new Set(['focus','find','artist','suggest','related','radio','startList','playSong','queueNext','queueLast','dislike','history','forget']);
const playback = action => ['play','playSong','radio','startList'].includes(action);
const changing = action => ['queueNext','queueLast','dislike','forget'].includes(action);
const stageNames=new Set(["account","preflight","reader","source","track","menu","button","form","dialog","title","privacy","submit","option","confirm","verify"]);
const stageOf=(action,stage)=>stageNames.has(stage)?action+'_'+stage:undefined;
const readable=new Set(['home','lists','albums','tracks','history','find','artist','related','suggest','play','startList','playSong']);
const idOK = value => typeof value === 'string' && /^[\w-]{1,150}$/.test(value);
function libraryQuery({ action, album, song, offset = 0, name, source, current, cached, shuffle, scope }) {
  if (modern.has(action)) {
    if (['focus','history','forget','suggest'].includes(action)) return {action};
    if (action === 'find') return typeof name === 'string' && name.trim() && name.length <= 90 &&
      !/[\x00-\x1f]/.test(name) ? {action, name:name.trim()} : undefined;
    if (['dislike','related'].includes(action) || (action === 'radio' && current))
      return typeof current === 'string' && /^[\w-]{11}$/.test(current) ? {action,current} : undefined;
    if (['artist','startList'].includes(action)) {
      if (!idOK(album)) return;
      return {action,album};
    }
    return idOK(song) && idOK(source) ? {action,source,song} : undefined;
  }
  if (!Number.isInteger(offset) || !bounded(offset, 2000)) return;
  if (['albums','lists','home'].includes(action)) return { action, offset, cached: cached === true };
  if (scope && typeof scope !== 'string') return;
  if (typeof album !== 'string' || (album !== 'LM' && !/^[\w-]{5,150}$/.test(album))) return;
  if (action === 'tracks') return { action, album, offset };
  if (action === 'play' && typeof song === 'string' && /^[\w-]{1,150}$/.test(song)) {
    return { action, album, song, shuffle: shuffle === true };
  }
}

function libraryReply(query, result) {
  if (result.error) {
    const codes = ['playlistRead','login', 'unavailable', 'stale', 'timeout', 'busy', 'offline', 'unplayable',
      'duplicate', 'misplaced', 'manual', 'verify', 'readonly', 'reload', 'paused', 'trackChanged', 'account', 'empty','ambiguous','checking','missing','queue','notSaved','manualPlay','noArtist','noAlbum','noMenu','noResults','already','document'];
    const reply={error: codes.includes(result.error) ? result.error : 'unavailable'};
    if(stageNames.has(result.stage))reply.stage=result.stage;
    if(result.side==='player'||result.side==='reader')reply.side=result.side;
    return reply;
  }
  if (query.action === 'history') return { history: Array.isArray(result.history) ? result.history.slice(0,12).map(string) : [] };
  if (result.ok && playback(query.action) &&
      typeof result.started === 'string' && /^[\w-]{11}$/.test(result.started)) {
    const confirmation = { ok:true, started:result.started };
    if (query.shuffle) confirmation.shuffled = result.shuffled === true;
    return confirmation;
  }
  if (modern.has(query.action) && !['related','artist','find','suggest'].includes(query.action))
    return result.ok === true ? { ok: true } : {error:'verify'};
  if (query.action === 'play' && result.ok && query.shuffle) return { ok: true, shuffled: result.shuffled === true };
  if (query.action === 'play') return result.ok === true ? { ok: true } : { error: 'unplayable' };
  if (!Array.isArray(result.items) || result.items.length > 40) return { error: 'unavailable' };
  const items = result.items.map(row => ({
    id: string(row?.id), title: string(row?.title), artist: string(row?.artist),
    match: query.action === 'tracks' ? matchKey(row?.trackId) : '',
    kind: ['album','list','artist','song'].includes(row?.kind) ? row.kind : undefined,
    group: ['again','mix','top','albums','extra'].includes(row?.group) ? row.group : undefined,
    recent: query.action === 'home' && row?.recent === true,
    art: artwork(row?.art), duration: string(row?.duration).slice(0, 12), disabled: row?.disabled === true,
    saved: row?.saved === true, savedCount: Number.isInteger(row?.savedCount) && bounded(row.savedCount, 2000) ? row.savedCount : 0
  })).filter(row => /^[\w-]{1,150}$/.test(row.id) && row.title);
  return { items, observed:Number.isFinite(result.observed)?result.observed:undefined, kept: typeof result.kept === 'boolean' ? result.kept : undefined, more: result.more === true && items.length > 0, partial: result.partial === true };
}

async function body(req) {
  let bytes = 0;
  const chunks = [];
  for await (const chunk of req) {
    bytes += chunk.length;
    if (bytes > 192000) throw new Error('oversize');
    chunks.push(chunk);
  }
  const data = JSON.parse(Buffer.concat(chunks).toString());
  if (!data || typeof data !== 'object' || Array.isArray(data)) throw new Error('invalid message');
  return data;
}

// The surface protocol is pinned to the installed extension independently of the helper release.
function pageCheck(info){
  if(!info || typeof info.contentVersion!=='string' || !/^\d{1,3}(?:\.\d{1,3}){2,3}$/.test(info.contentVersion))return;
  const safe={contentVersion:info.contentVersion};
  for(const key of ['playerBar','progressBar','slider','ariaValueMax','hasBeenActive','isActive','visible','legacyRemnants','legacyRemoved','libraryRead','libraryPartial','queueFallback'])
    safe[key]=info[key]===true;
  if(typeof info.control==='boolean')safe.control=info.control;
  for(const key of ['play','previous','next','guideEntries','guidePlaylists','libraryPlaylists','queueRows','queueVisible','queueShown','queueUpcoming','queueNextShown'])
    safe[key]=Number.isSafeInteger(info[key]) && info[key]>=0 && info[key]<=100000?info[key]:0;
  return safe;
}
// A check from a regular browser must not make a hidden or unopened
// embedded widget look visible. Keep only an ephemeral, bounded roster.
function widgetReports(now){
  const clients=new Map();
  const hosts=['webview2','icue','browser','legacy'];
  return data=>{
    const time=now();
    for(const [id,item] of clients)if(time-item.seen>=5000)clients.delete(id);
    if(typeof data.widgetVisible==='boolean'){
      const modern=hosts.slice(0,3).includes(data.widgetHost) &&
        typeof data.widgetInstance==='string' && /^[0-9a-f]{16}$/.test(data.widgetInstance) &&
        typeof data.widgetVersion==='string' && /^\d{1,3}\.\d{1,3}\.\d{1,3}$/.test(data.widgetVersion);
      const host=modern?data.widgetHost:'legacy';
      const id=modern?host+data.widgetInstance:host;
      clients.delete(id);
      clients.set(id,{host,visible:data.widgetVisible,version:modern?data.widgetVersion:'unknown',seen:time});
      if(clients.size>24)clients.delete(clients.keys().next().value);
    }
    const widgets={};
    for(const host of hosts){
      const live=[...clients.values()].filter(c=>c.host===host);
      if(!live.length)continue;
      const versions=[...new Set(live.map(c=>c.version))];
      widgets[host]={visible:live.filter(c=>c.visible).length,hidden:live.filter(c=>!c.visible).length,
        version:versions.length===1?versions[0]:'mixed'};
    }
    const embedded=[widgets.webview2,widgets.icue].filter(Boolean);
    return {widgets,widget:embedded.some(c=>c.visible)?'visible':embedded.length?'hidden':'unknown'};
  };
}

const serviceVersion='1.9.6';
export function createBridge({ widgetKey, playerKey }, getLyrics = lookup, localProfiles = createProfiles(), launch, now = Date.now, folder, display = createSurface({wake:launch}), manifest) {
  if (![widgetKey, playerKey].every(k => /^[a-f0-9]{64}$/.test(k)) || widgetKey === playerKey) {
    throw new Error('Invalid pairing. Rebuild the matching widget, extension and helper.');
  }
  const timerState = createSleep(now);
  const covers=createCovers(folder,widgetKey);
  const recovery=createRecovery(manifest,now,folder);
  const {firstResult,firstPlay}=recovery;
  const diagnostics={navigation:recovery.events,firstPlay,queueRecent:[]};
  const screen=createScreenGuard(display,now);
  let reconnecting=false,touchRequired=false,retiring,upgradeNeeded=false;
  const widgets=widgetReports(now);
  const canApply=()=>!screen.snapshot().hold && !pending && !jobs.size && !skips.length;
  // The incumbent pair must still accept normal commands while a newer
  // manifest waits for a safe opportunity to apply.
  const currentVersion=version=>version===recovery.manifest();
  const compatible=version=>version==='1.9.2' || currentVersion(version);
  function record(action,error,side,stage) {
    if (actions.has(action)||modern.has(action)||['albums','tracks','lists','launch','home'].includes(action)){
      const source=side==='player'||side==='reader'?side+'_':'';
      diagnostics[action]=error?source+error:'ok';
      const key=action+'Stage';
      delete diagnostics[key];
      if(error && (changing(action)||action==='like')){
        const fallback=side?'account':error==='verify'||error==='unchanged'?'verify':'preflight';
        diagnostics[key]=stageOf(action,stage)||stageOf(action,fallback);
      }
    }
  }
  function blocked(action,error='checking'){
    record(action,error,'player');
    return {error,side:'player'};
  }
  let playerGuard=false,readOnly=false,reloadNeeded=false,audibleReload=false,screenChecked=false;
  const canRead=action=>readOnly && readable.has(action) && /^[a-f0-9]{64}$/.test(scope);
  const unconfirmed=()=>playerGuard && (checking || !/^[a-f0-9]{64}$/.test(scope));
  let noTab = false, checking = false, modernWorker = false;
  let state = null;
  let remembered='';
  function rememberList(id){
    if(checking || !/^[a-f0-9]{64}$/.test(scope) || !/^PL[\w-]{8,120}$/.test(id) || remembered===id)return;
    try{
      if(profiles({action:'preferences'}).recent!==id)profiles({action:'preferences',recent:id});
      covers.mark(scope,id);
      remembered=id;
    }catch{ /* Optional resume shortcut. */ }
  }
  let updated = 0;
  let activeSession;
  let poll;
  let pending;
  const lyrics = new Map();
  let lyricTrack,observedLabel,localized=false;
  // The widget may have been hidden while this exact video was first
  // labelled in English. Keep only its current continuous observation.
  // The content script marks an in-place translation after matching the
  // document's media session, video ID and both playback clocks.
  function observeLabel(verifiedVideo){
    if(!state?.match || !verifiedVideo || !state.artist || state.timingPending || !state.duration ||
       checking || !/^[a-f0-9]{64}$/.test(scope) || !permitted()){
      observedLabel=undefined;
      return;
    }
    const {title,artist,match}=state;
    const seconds=Math.round(state.duration),time=now();
    const previous=observedLabel;
    const same=previous?.match===match && previous.seconds===seconds && time-updated<5000;
    if(same && previous.title===title && previous.artist===artist)return;
    observedLabel={title,artist,match,seconds,since:time};
    if(same && localized && time-previous.since>=2500 && localizedPair(previous,state)){
      observedLabel.alternate={title:previous.title,artist:previous.artist};
    }
  }
  // Count outcomes of played tracks, not panel openings or HTTP calls.
  // The last slot can change after localization, a late clock or a retry.
  const outcomes=[];
  let sample={};
  let interrupted;
  function forgetInterruption(){
    interrupted=undefined;
    delete diagnostics.playerRecovery;
  }
  // A missed snapshot may be followed by the very same recording. Do
  // not return its old state to callers or count a second lyric result.
  function observePlayer(issue,prior,previousSample,route){
    const at=now();
    const gap=diagnostics.playerRecovery;
    if(['both','snapshot','identity','audible'].includes(issue)){
      const ongoing=gap && gap.status!=='restored';
      if(!ongoing && prior && route && permitted())
        interrupted={key:lyricKey(prior),sample:previousSample,route};
      const start=ongoing?gap.at:at;
      const ms=Math.max(0,at-start);
      if(ms>8000)interrupted=undefined;
      diagnostics.playerRecovery={at:start,issue:ongoing?gap.issue:issue,ms,
        samples:ongoing?gap.samples+1:1,status:reconnecting?'pending':'attention'};
    }else if(gap && gap.status!=='restored' && !reconnecting && !reloadNeeded){
      gap.status='restored';
      gap.ms=Math.max(0,at-gap.at);
      if(interrupted && state && gap.ms<=8000 && permitted() && interrupted.key===lyricKey(state)){
        sample=interrupted.sample;
        diagnostics.lyrics=interrupted.route;
      }
      interrupted=undefined;
    }
  }
  function reportLyrics(kind){
    sample.kind=kind;
    if(!sample.played || !kind)return;
    if(sample.counted)outcomes[outcomes.length-1]=kind;
    else {
      sample.counted=true;
      outcomes.push(kind);
      if(outcomes.length>50)outcomes.shift();
    }
    const counts={total:outcomes.length,timed:0,plain:0,missing:0,error:0};
    for(const value of outcomes)counts[value]++;
    diagnostics.lyricStats=counts;
  }
  // No album is used by the untimed search. It often appears together
  // with the clock and must not turn the next lookup into a new budget.
  const lyricKey=s=>JSON.stringify([s.id,s.title,s.artist,Math.round(s.duration)?s.album:'',Math.round(s.duration)]);
  function clearLyrics() {
    for (const entry of lyrics.values()) entry.controller.abort();
    lyricTrack=observedLabel=interrupted=undefined;lyrics.clear();delete diagnostics.lyrics;
    sample={};outcomes.length=0;delete diagnostics.lyricStats;
  }
  function permitted(){
    try { return scope !== 'out' && profiles({ action:'preferences' }).allowLyrics === true; }
    catch { return false; }
  }
  let hasLibrary = false;
  let hasPlaylists = false;
  const jobs = new Map();
  let playlistGuard=false, cacheAware=false;
  let workerVersion = '';
  let profiles = localProfiles, scope = '';
  let fastUntil = 0, lastSkip;
  const skips = [];
  const libraryOnline = () => hasLibrary && now() - updated < 5000;
  const fresh = () => state && now() - updated < 5000;

  function dispatch() {
    if (!poll) return;
    if (!pending && skips.length && fresh()) {
      // Wait for the new metadata, except when Previous restarted the same song.
      if (!lastSkip || state.id !== lastSkip.id || Date.now() - lastSkip.at >= 1150) {
        const item = skips.shift();
        if (validCommand(item.data, state)) item.start();
        else item.cancel('disabled');
      }
    }
    if (pending && !pending.sent) {
      pending.sent = true;
      poll({ command: pending.command });
    } else {
      const job = [...jobs.values()].find(item => !item.sent);
      if (!job)return;
      job.sent = true;
      poll({ library: job.query });
    }
  }

  let draining=false,lyricReads=0;
  const server=createServer({ requestTimeout: 6000, headersTimeout: 5000 }, async (req, res) => {
    const send = (code, payload = {}) => {
      if (res.writableEnded || res.destroyed) return;
      res.writeHead(code, { 'Content-Type': 'application/json', 'Cache-Control': 'no-store' });
      res.end(JSON.stringify(payload));
    };
    const { host, origin, 'x-edge-key': key } = req.headers;
    if (host !== '127.0.0.1:' + req.socket.localPort ||
        (origin && /^https?:/i.test(origin))) return send(403);
    if(draining)return send(503);
    if(req.url==='/bridge-handoff'){
      if(!server.handoff || req.method!=='POST' || origin || req.socket.remoteAddress!=='127.0.0.1' ||
        !req.headers['content-type']?.startsWith('application/json'))return send(403);
      let packet;
      try{packet=await body(req);}catch{return send(400);}
      return server.handoff(packet,send);
    }
    // Qt uses an opaque origin. No cookies or ambient authority; separate role keys.
    res.setHeader('Access-Control-Allow-Origin', '*');
    res.setHeader('Access-Control-Allow-Methods', 'POST');
    res.setHeader('Access-Control-Allow-Headers', 'Content-Type, X-Edge-Key');
    res.setHeader('Access-Control-Allow-Private-Network', 'true');
    if (req.method === 'OPTIONS') return send(204);
    const fromPlayer = ['/edge-next','/edge-window','/dialog','/apply-update','/navigation','/gesture'].includes(req.url) || req.url === '/sync' || req.url === '/gone' || req.url === '/library-result' || req.url === '/operation-result' || req.url === '/operation-ready';
    if (req.method !== 'POST' || key !== (fromPlayer ? playerKey : widgetKey)) return send(403);
    if (!req.headers['content-type']?.startsWith('application/json')) return send(415);

    let data;
    try { data = await body(req); } catch { return send(400); }
    if(draining)return send(503);
    const disconnect=()=>{
      const client=new AbortController();
      if(res.destroyed)client.abort();
      else res.once('close',()=>client.abort());
      return client.signal;
    };
    async function openSurface(route){
      const inspect=libraryOnline() && reloadNeeded;
      const result=libraryOnline() && !compatible(workerVersion) ? {error:audibleReload?'audibleReload':'old'} :
        await display.request(inspect?{view:'music'}:route,disconnect(),inspect).catch(()=>({error:'helper'}));
      diagnostics.surface=result.ok?'ok':result.error;
      return send(200,result);
    }
    if(req.url==='/dialog'){
      if(activeSession!==data.session || display.displayed() || !Number.isInteger(data.id))return send(409);
      const lease=display.phase?.();
      const log=(action,step)=>recovery.trace([{kind:'dialog',action,step,lease}]);
      const action=await display.confirm?.(data.session).catch(()=>'unsafe');
      if(action==='inspect' && activeSession===data.session && !display.displayed()){
        // The native guard recognized the exact hidden beforeunload dialog,
        // but could not press Cancel. Reuse only that bound window.
        void display.request({view:'music',dialog:true},undefined,true).then(result=>{
          log(result?.ok?'shown':'unsafe','show');
        }).catch(()=>log('unsafe','show'));
      }else log(action,'check');
      fastUntil=Date.now()+3500;
      return send(200,{cancelled:action==='cancelled'});
    }
    if(req.url==='/navigation'){
      if(activeSession===data.session || !libraryOnline())recovery.trace(data.events);
      return send(200,{ok:true});
    }
    if(req.url==='/gesture'){
      const match=pending?.command.nonce===data.nonce?pending.command:jobs.get('playback')?.query;
      if(!match?.touch || data.session!==activeSession || data.nonce!==match.nonce ||
        match.expires<=Date.now() || match.presented)return send(409);
      match.presented=true;
      return openSurface({view:'music'});
    }
    if((req.url==='/sync' || req.url==='/edge-next' || req.url==='/apply-update') &&
        (!libraryOnline() || data.session===activeSession) && data.session!==retiring)
      screen.observe(data);
    if(req.url==='/apply-update'){
      const ok=(!libraryOnline()||activeSession===data.session) && recovery.apply(data,canApply());
      if(ok){
        retiring=data.session;
        display.lost(data.session);
        poll?.({});
      }
      return send(200,{ok});
    }
    if(req.url==='/edge-next'||req.url==='/sync'){
      if(req.url==='/sync' && data.session!==activeSession && activeSession &&
          (retiring===activeSession || (currentVersion(data.version) && !currentVersion(workerVersion)))){
        updated=0;
      }
      if((!libraryOnline() || activeSession===data.session) && data.session!==retiring){
        const applyVersion=recovery.offer(data,canApply());
        if(applyVersion)return send(200,{applyVersion});
      }
    }
    if(req.url==='/edge-next'){
      if(!compatible(data.version))return send(200,{error:'old'});
      return send(200,await display.next(data.session,libraryOnline()?activeSession:null,disconnect()));
    }
    if(req.url==='/edge-window')return send(200,await display.signal(data).catch(()=>({error:'helper'})));
    if(req.url==='/surface'){
      const {resume,...view}=data||{};
      const route=viewRequest(view);
      if(!route)return send(400);
      if(resume!==undefined){
        if(libraryOnline() || route.view!=='playlist' || !covers.offline(resume,route.album))return send(409);
        route.cold=true;route.quiet=true;
      }
      return openSurface(route);
    }
    if (req.url === '/gone') {
      if (!activeSession || data.session !== activeSession) return send(409);
      hasLibrary = hasPlaylists = checking = readOnly = reloadNeeded = audibleReload = screenChecked = false;
      updated = 0; state = null; noTab = true;delete diagnostics.page;
      forgetInterruption();
      timerState.gone(); display.lost(activeSession);screen.reset();
      poll?.({}); pending?.finish(false,'offline');
      for (const item of skips.splice(0)) item.cancel('offline');
      for (const job of jobs.values()) job.finish({error:'offline'});
      lastSkip = null;
      clearLyrics();
      return send(200);
    }
    if (req.url === '/sync') {
      if (!string(data.session)) return send(400);
      if (activeSession && activeSession !== data.session) {
        if (now() - updated < 5000 && retiring!==activeSession) return send(409);
        display.lost(activeSession);
        pending?.finish(false, 'offline');
        for (const item of skips.splice(0)) item.cancel('offline');
        lastSkip = null;
        for (const job of jobs.values()) job.finish({ error: 'offline' });
        clearLyrics();
        forgetInterruption();
      }
      activeSession = data.session;
      if(data.session!==retiring)retiring=undefined;
      touchRequired=data.touchRequired===true;
      reconnecting=data.reconnecting===true;
      diagnostics.page=pageCheck(data.page);
      upgradeNeeded=!!data.surface && !currentVersion(data.version) && !data.autoUpdate;
      noTab = false;
      modernWorker = data.discover === true;
      checking = data.checking === true;
      playerGuard=data.playerGuard===true;
      audibleReload=playerGuard && data.audibleReload===true;
      reloadNeeded=audibleReload || (playerGuard && data.reloadNeeded===true);
      screenChecked=reloadNeeded && data.screenChecked===true;
      readOnly=playerGuard && !reloadNeeded && data.readOnly===true;
      if(readOnly||reloadNeeded)checking=true;
      if (checking) {
        for (const job of jobs.values()) if (changing(job.query.action)) job.finish({error:'checking',side:'player'});
      }
      hasLibrary = data.library === true;
      hasPlaylists = data.playlists === true;
      workerVersion = string(data.version);
      const nextScope = data.scoped === true ?
        (/^(?:[a-f0-9]{64}|temp-[a-f0-9-]{36}|out)$/.test(data.scope) ? data.scope : 'temporary') : '';
      timerState.observe(nextScope);covers.observe(nextScope);
      playlistGuard=data.playlistGuard===true;
      cacheAware=data.operations===true || data.surface===true;
      if (nextScope !== scope) {
        if(/^[a-f0-9]{64}$/.test(scope) && (nextScope==='out'||/^[a-f0-9]{64}$/.test(nextScope)))display.lost(activeSession);
        remembered='';
        scope = nextScope;
        profiles = scope ? localProfiles.forAccount(scope) : localProfiles;
        for (const job of jobs.values()) {
          job.finish({error:playerGuard && nextScope==='out'?'login':'account',side:'player'});
        }
        pending?.finish(false, 'stale');
        diagnostics.queueRecent.length=0;
        delete diagnostics.queue;
        delete diagnostics.queueProof;
        forgetInterruption();
        for (const item of skips.splice(0)) item.cancel('stale');
        lastSkip = null;
        clearLyrics();
      }
      const prior=state,previousSample=sample,route=diagnostics.lyrics;
      if(state?.id!==data.state?.id || audibleReload){lyricTrack=undefined;sample={};delete diagnostics.lyrics;}
      localized=data.state?.localized===true;
      state = audibleReload ? null : normalize(data.state);
      observePlayer(data.playerIssue,prior,previousSample,route);
      observeLabel(data.state?.hasVideo===true);
      if(state?.playing && !sample.played){
        sample.played=true;
        if(sample.kind)reportLyrics(sample.kind);
      }
      if(state?.playing && !jobs.has('playback'))rememberList(state.list);
      updated = now();
      if (pending) {
        const ack=data.ack?.nonce===pending.command.nonce;
        if(pending.selection){
          if(ack && data.ack.ok!==true)pending.finish(false,'rejected');
          else{
            if(ack)pending.selection.sent=true;
            if(pending.selection.sent && queueReached(pending.selection,state))pending.finish(true);
          }
        }else if (ack) pending.finish(data.ack.ok === true,undefined,data.ack.firstPlay);
        else if (pending.command.id !== state?.id) pending.finish(false, 'stale');
      }
      const pause = timerState.sample(state);
      if (pause) return send(200,{pause});
      // Hold the worker's request briefly so a tap can wake it immediately.
      poll?.({});
      const finish = payload => {
        clearTimeout(timer);
        if (poll === finish) poll = null;
        send(200, payload);
      };
      const timer = setTimeout(() => finish({}), timerState.fast() ? 90 : Date.now() < fastUntil || skips.length ? 140 : state ? 680 : 880);
      res.once('close', () => finish({}));
      poll = finish;
      dispatch();
      return;
    }
    if (req.url === '/state') {
      diagnostics.screen={...screen.snapshot(),...widgets(data)};
      if(data.widgetVisible===false && data.heartbeat===true)return send(200,{idle:true});
      let preferences;
      try { preferences = scope && !libraryOnline() ? { allowLyrics: false } : profiles({ action: 'preferences' }); }
      catch { preferences = { allowLyrics: false }; }
      return send(200, { widgetTarget:serviceVersion,directLaunch:true,state: fresh() ? { ...state, sampled: updated } : null, library: libraryOnline(),
        recovery:recovery.status() || (upgradeNeeded && libraryOnline()?'legacy':reconnecting && libraryOnline()?'pending':''),
        touchRequired:libraryOnline() && touchRequired,operations:false, surface:display.connected(), displayed:diagnostics.screen.displayed, cacheAware, diagnostics,
        covers:covers.view(scope,libraryOnline(),checking),
        playlists: libraryOnline() && hasPlaylists, bridgeVersion:serviceVersion, workerVersion: libraryOnline() ? workerVersion : '',
        noTab, checking, playerGuard, readOnly, reloadNeeded:libraryOnline() && reloadNeeded, screenChecked:libraryOnline() && screenChecked, audibleReload:libraryOnline() && audibleReload, discover: libraryOnline() && modernWorker, sleep: timerState.view(), sleepNotice: timerState.notice(),
        scope: libraryOnline() ? scope : '', canOpen: !!launch, preferences });
    }
    if (req.url === '/sleep') {
      if (data.value === 'cancel') { timerState.clear(); return send(200,{ok:true}); }
      if (!modernWorker || !fresh() || data.id !== state.id || scope === 'out' || scope !== data.scope) return send(409,{error:'stale'});
      if (!timerState.set(data.value,state,scope)) return send(400);
      return send(200,{ok:true,sleep:timerState.view()});
    }
    if (req.url==='/open-music'){
      if(Object.keys(data).length)return send(400);
      if(libraryOnline() && reloadNeeded)return openSurface({view:'music'});
      if(libraryOnline())return send(200,{ok:true,reused:true});
      return openSurface({view:'music'});
    }
    if (req.url === '/profiles') {
      if (checking && !['list','get','photo'].includes(data.action)) return send(200,{error:'checking'});
      if (scope && (!libraryOnline() || data.scope !== scope || scope === 'out')) return send(200, { error: 'account' });
      try {
        const result=profiles(data);
        if(data.action==='preferences' && result.allowLyrics===false)clearLyrics();
        return send(200,result);
      }
      catch { return send(200, { error: 'storage' }); }
    }
    if(['/operation-ready','/operation-result','/operations'].includes(req.url))return send(410,{error:'retired'});
    if (req.url === '/library-result') {
      const job = [...jobs.values()].find(item => item.query.nonce === data.nonce);
      if (!job?.sent || data.session !== activeSession) return send(409);
      const reply=unconfirmed() && !canRead(job.query.action) && !playback(job.query.action) && job.query.action!=='focus' ?
        blocked(job.query.action,reloadNeeded?'reload':scope==='out'?'login':'checking'):libraryReply(job.query,data);
      if (reply.items && cacheAware && !job.query.offset && !checking) {
        if(['home','lists'].includes(job.query.action)){
          try{covers.refresh(scope,reply.items,profiles({action:'preferences'}).recent,job.query.action==='home');}catch{ /* display only */ }
        }
      }
      if(reply.ok && playback(job.query.action))rememberList(job.query.album);
      job.finish(reply,data.firstPlay);
      return send(200);
    }
    if (req.url === '/library') {
      if(retired.has(data.action))return send(410,{error:'retired'});
      if(data.action==='focus')return openSurface({view:'music'});
      const query = libraryQuery(data);
      if (!query) return send(400);
      if (['lists','tracks','albums'].includes(query.action) && cacheAware) {
        query.cached=data.cached===true;query.force=data.force===true;
      }
      if (!libraryOnline()) return send(200, { error: 'offline' });
      if (modern.has(query.action) && !modernWorker) return send(200,{error:'update'});
      if(reloadNeeded && query.action!=='focus')return send(200,blocked(query.action,'reload'));
      if (scope==='out' && query.action!=='focus')return send(200,blocked(query.action,'login'));
      if (query.action!=='focus' && !canRead(query.action) && (unconfirmed() || checking && changing(query.action)))return send(200,blocked(query.action));
      if(!playlistGuard && ['queueNext','queueLast','dislike'].includes(query.action))return send(200,{error:'update'});
      if(data.resume!==undefined) {
        const id=query.action==='playSong'?query.song:query.action==='startList'?query.album:'';
        if(checking || !cacheAware || !covers.accept(scope,data.resume,id))return send(200,{error:'account'});
        query.resume=scope;
      }
      if (scope && scope !== data.scope) return send(200, blocked(query.action,'account'));
      if (query.action === 'home' && !scope) return send(200, { error: 'update' });
      if (query.action === 'home') query.pins = [];
      if (!hasPlaylists && query.action === 'lists') return send(200, { error: 'update' });
      if (query.current && (!fresh() || state.id !== query.current)) return send(200, { error: 'trackChanged' });
      const kind = ['history','home','suggest'].includes(query.action) ? query.action : playback(query.action)?'playback':'main';
      // Allow a newer shelf read in the same widget to supersede only another shelf read.
      if (['albums','lists','tracks'].includes(query.action) && typeof data.panelId === 'string' &&
          /^[a-z0-9]{8,40}$/.test(data.panelId)) {
        query.panelId = data.panelId;
        const previous = jobs.get(kind);
        if (previous?.query.panelId === query.panelId) previous.finish({error:'stale'});
      }
      if (jobs.has(kind)) {
        return send(200, { error: 'busy' });
      }
      if(playback(query.action))fastUntil=Date.now()+2400;
      query.nonce = randomUUID();
      if(kind==='playback' && touchRequired && !state?.playing && compatible(workerVersion))query.touch=true;
      query.expires = Date.now() + (query.touch?39500:query.action==='albums'?29000:15500);
      const finish = (result,firstPlay) => {
        if (jobs.get(kind)?.query !== query) return;
        if(query.touch)firstResult(result.ok && firstPlay);
        clearTimeout(timer);
        jobs.delete(kind);
        record(query.action,result.error,result.side,result.stage);
        send(200, result);
      };
      const timer = setTimeout(() => finish({ error: 'timeout' }), query.expires - Date.now());
      res.once('close', () => finish({ error: 'offline' }));
      jobs.set(kind, { query, finish });
      dispatch();
      return;
    }
    const navigate = req.url === '/command' && skip(data.action);
    if (!fresh() && !(navigate && libraryOnline() && lastSkip && Date.now() - lastSkip.at < 1700)) {
      return send(409, { error: 'offline' });
    }
    const follows = navigate && lastSkip && Date.now() - lastSkip.at < 2400 && data.id === lastSkip.id;
    if (data.id !== state?.id && !follows) return send(409, { error: 'stale' });
    if (req.url === '/command') {
      if (data.action==='like' && (scope==='out' || unconfirmed()))return send(409,blocked('like',scope==='out'?'login':'checking'));
      if ((pending && !(navigate && skip(pending.command.action))) || (!navigate && skips.length) ||
          skips.length >= 8) return send(409, { error: 'busy' });
      if (state && !validCommand(data, state)) return send(400, { error: 'disabled' });
      const item = { data, start, cancel };
      const queuedTimer = setTimeout(() => cancel('timeout'), 8500);
      function cancel(error) {
        clearTimeout(queuedTimer);
        const idx = skips.indexOf(item);
        if (idx >= 0) skips.splice(idx, 1);
        send(409, { ok: false, error });
      }
      function start() {
        clearTimeout(queuedTimer);
        const touch=data.action==='playPause' && !state.playing && touchRequired && compatible(workerVersion);
        const selection=data.action==='queue'?{item:queueChoice(state,data.value),prior:state,started:now()}:undefined;
        const ttl=touch?39500:selection?5800:data.action==='seek' ? 4200 : 2300;
        if(selection)fastUntil=Date.now()+2500;
        const command = { ...(touch?{touch:true}:{}),id: state.id, action: data.action, value: data.value,
          expires: Date.now() + ttl, nonce: randomUUID() };
        const finish = (ok, error = 'rejected',firstPlay) => {
          if (pending?.command !== command) return;
          if(touch)firstResult(ok && firstPlay);
          clearTimeout(timer);
          pending = null;
          record(command.action,ok?undefined:error,undefined,command.action==='like'?'button':undefined);
          if(selection){
            // Last outcomes only, in memory. No track, row, or account IDs.
            const at=now();
            diagnostics.queueProof=selection.proof || 'noAck';
            diagnostics.queueRecent.push({at,ms:Math.max(0,at-selection.started),
              direction:selection.prior.queue.includes(selection.item)?'upcoming':'past',
              ...(diagnostics.queueProof!=='row'?{proof:diagnostics.queueProof}:{}),
              repeated:!!selection.item.repeated,result:diagnostics.queue});
            if(diagnostics.queueRecent.length>10)diagnostics.queueRecent.shift();
          }
          fastUntil = Date.now() + 2000;
          if (navigate && ok) lastSkip = { id: command.id, at: Date.now() };
          send(ok ? 200 : 409, ok ? { ok } : { ok, error });
        };
        const timer = setTimeout(() => finish(false, selection?.sent?'unconfirmed':'timeout'), ttl+100);
        pending = { command, finish, selection };
      }
      if (navigate) {
        skips.push(item);
        res.once('close', () => { if (skips.includes(item)) cancel('offline'); });
      } else start();
      dispatch();
      return;
    }
    if (req.url === '/lyrics') {
      if (!permitted()) return send(403,{error:'disabled'});
      if (state.timingPending || !state.artist) return send(200, { lines: [], plain: '' });
      const key=lyricKey(state),song=state;
      const seconds=Math.round(state.duration);
      let entry = lyrics.get(key);
      lyrics.delete(key);
      const alternate=observedLabel?.alternate;
      // A newly verified English label can repair a miss cached from an
      // earlier play. A normal poll or reopen cannot start a new search.
      const newEvidence=alternate && entry?.empty && !entry.usedAlternate;
      if (!entry || newEvidence || (data.retry === true && entry.empty)) {
        const controller = new AbortController();
        if(newEvidence)entry=undefined;
        // If the length arrives late, the provisional and final lookups
        // share the four-call limit for these exact, account-local labels.
        let budget=!data.retry && seconds>0 ? lyrics.get(lyricKey({...song,duration:0}))?.provisional : undefined;
        if(!seconds)budget={left:4};
        // A stable exact video ID, unchanged duration and a language switch
        // are all required. Forget the association on tab/account/track loss.
        if(song.match && seconds>0 && song.artist){
          if(!budget && !data.retry && lyricTrack?.match===song.match && lyricTrack.seconds===seconds &&
              now()-lyricTrack.since>=2500 && localizedPair(lyricTrack,song)){
            const previous=lyrics.get(lyricTrack.key);
            if(previous){
              if(previous.empty===false && localized)entry={...previous,controller,route:'localized'};
              budget=lyricTrack.budget;
              budget.translated=true;
            }
          }
          if(!budget?.translated){
            budget??={left:4,reserve:!data.retry};
            if(alternate)budget.alternate=alternate;
            lyricTrack={match:song.match,title:song.title,artist:song.artist,seconds,key,since:now(),budget};
          }
        }
        if(!entry || data.retry)entry = { controller, usedAlternate:!!alternate, provisional:!seconds?budget:undefined, result: Promise.resolve().then(()=>getLyrics(song, undefined, controller.signal,route=>{
          if(['get','exact','primary','stripped','query','titleOnly','alias','aliasPlain','localized','bilingual','observed','missing'].includes(route))entry.route=route;
        },budget)) };
      }
      lyrics.set(key,entry);
      if (lyrics.size > 50) {
        const oldest=lyrics.keys().next().value;
        lyrics.get(oldest).controller.abort();
        lyrics.delete(oldest);
      }
      lyricReads++;
      try {
        const result = await entry.result;
        entry.empty = !result.lines?.length && !result.plain;
        if(!fresh() || data.id!==state.id || song.title!==state.title || song.artist!==state.artist ||
           (!seconds && state.duration>0) || lyrics.get(key)!==entry || !permitted())return send(409);
        diagnostics.lyrics=entry.route || (entry.empty?'missing':'matched');
        sample.played ||= state.playing;
        reportLyrics(result.lines?.length?'timed':result.plain?'plain':'missing');
        return send(200,result);
      } catch {
        if (lyrics.get(key) === entry){
          lyrics.delete(key);
          if(fresh() && key===lyricKey(state) && permitted()){
            diagnostics.lyrics='error';
            sample.played ||= state.playing;
            reportLyrics('error');
          }
        }
        return send(502);
      } finally { lyricReads--; }
    }
    send(404);
  });
  server.idleForUpdate=()=>!draining && canApply() && !lyricReads && !timerState.view() && recovery.status()!=='pending';
  server.drainForUpdate=()=>{draining=true;poll?.({});display.close();};
  server.on('close',()=>{clearLyrics();display.close();});
  return server;
}

if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href) {
  const keys = JSON.parse(readFileSync(new URL('pair.json', import.meta.url), 'utf8'));
  const folder = join(process.env.LOCALAPPDATA || homedir(), 'XeneonMusic', 'User');
  try{
    await runInstalled({file:fileURLToPath(import.meta.url),version:serviceVersion,keys,
      create:()=>createBridge(keys,lookup,createProfiles(folder),launchMusic,Date.now,folder)});
    console.log('Edge Music is running on 127.0.0.1:17832');
  }catch(error){
    console.error(error.code==='EADDRINUSE'?'A helper is already running.':'Could not start local helper.');
    process.exitCode=1;
  }
}
