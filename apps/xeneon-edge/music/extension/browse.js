// Classic MV3 worker. All navigation is limited to rows read from a Music page.
globalThis.createBrowse = api => {
  const {origin, routeFor, tell, readSerial, sleep, bindPlayer, playerProblem, checkPair, verified, state,
    catalogSong, saveCatalog, rememberPlay, playSelected, read} = api;
  const actions = new Set(['find','artist','history','forget','suggest','related','queueNext','queueLast',
    'playSong','radio','dislike']);
  const results = rows => ({items:rows.slice(0,40).map(({id,title,artist,group,kind,art,video})=>({id,title,artist,group,kind,art,trackId:video}))});
  const changed = {error:'account',side:'player'};
  async function request(q,tab,generation) {
    const { action, album, current, source, song, name, expires } = q;
    const {extra, account} = state();
    const ctx=bindPlayer(tab,generation,action);
    const writing = ['forget','dislike','queueNext','queueLast'].includes(action);
    const live = () => !q.cancelled && state().revision === generation && (!writing || !state().checking) && Date.now() < expires;
    const probe = (path, mode, options = {}) => readSerial(async open => {
      if (!live())return q.cancelled?{error:'stale'}:changed;
      const initial=await playerProblem(ctx);
      if(initial)return initial;
      const url=origin+path, expected=routeFor(url);
      const id=await open(url,tab.windowId,expected);
      const check=()=>checkPair(ctx,id,expected);
      const finish=async response=>await check()||response;
      let last, since=Date.now(), previousCount=-1, depth=0, scanned=false;
      while (live() && Date.now() < expires-900) {
        const reader = await chrome.tabs.get(id);
        if (reader.active || reader.audible || !api.owns(id)) return {error:'busy'};
        if (reader.pendingUrl || reader.status === 'loading') { await sleep(160); continue; }
        if (!expected(reader.url))return {error:'stale',side:'reader'};
        const problem=await check();
        if(problem){
          if(!scanned && problem.side==='reader' && problem.error==='checking' && Date.now()-since<1400){await sleep(160);continue;}
          return problem;
        }
        if(!live())return q.cancelled?{error:'stale'}:changed;
        const reply = await tell(id,{type:'musicDiscover',mode,expires,...options}).catch(()=>null);
        if(reply?.error)return finish(reply);
        if(reply)scanned=true;
        if (reply?.items?.length) {
          last=reply;
          if (reply.items.length !== previousCount) { since=Date.now(); previousCount=reply.items.length; }
          const complete = mode!=='suggest' || reply.items.some(x=>x.group==='mix') && reply.items.some(x=>x.group==='again');
          if (mode==='suggest' && !complete && reply.depth>depth) {depth=reply.depth;since=Date.now();}
          if (Date.now()-since >= (complete ? 480 : 2800)) return finish(reply);
        } else if (Date.now()-since > 5300) break;
        await sleep(200);
      }
      if(!live())return q.cancelled?{error:'stale'}:changed;
      return finish(last || {error:scanned?'noResults':'unavailable'});
    });
    function register(rows) {
      for (const row of rows) {
        if(!row.art && row.kind==='song')row.art=api.thumbnail(row);
        if(!row.art && ['list','album'].includes(row.kind))row.art=api.knownArt(row.id);
        const prior=extra.results.get(row.id);
        if (prior?.query && prior.title===row.title && !row.query) row.query=prior.query;
        extra.results.set(row.id,row);
        if (extra.results.size>500) extra.results.delete(extra.results.keys().next().value);
      }
      return results(rows);
    }
    if (action==='history') return {history:extra.history};
    if (action==='forget') { extra.history=[];
      for (const row of extra.results.values()) delete row.query; await saveCatalog(); return {ok:true}; }
    if (action==='find' || action==='artist' || action==='suggest') {
      const artist=extra.results.get(album);
      if (action==='artist' && (artist?.kind!=='artist' || !/^UC[\w-]{20,30}$/.test(album))) return {error:'noArtist'};
      if (action==='suggest' && extra.suggestions?.time > Date.now()-30*60000) return register(extra.suggestions.rows);
      const path=action==='find'?'/search?q='+encodeURIComponent(name):action==='artist'?'/channel/'+album:'/';
      const result=await probe(path,action);
      if(!live())return q.cancelled?{error:'stale'}:changed;
      const problem=await playerProblem(ctx);
      if(problem)return problem;
      if (result.error) {
        if (action==='suggest' && result.error==='noResults' && extra.suggestions) return register(extra.suggestions.rows);
        return result;
      }
      if (action==='find') {
        extra.history=[name,...extra.history.filter(x=>x!==name)].slice(0,12);
        for (const row of result.items) if (row.kind==='song') row.query=name;
      }
      if (action==='suggest') extra.suggestions={rows:result.items,time:Date.now()};
      if (action!=='artist') await saveCatalog();
      return !live()?changed:register(result.items);
    }
    if (current && (await read(tab))?.state.id!==current) return {error:'trackChanged'};
    if (action==='related' || action==='dislike') {
      const result=await tell(tab.id,{type:'nowAction',action,current,account,expires});
      if (!live()) return changed;
      const issue=await playerProblem(ctx);
      if(issue)return issue;
      return result?.items ? register(result.items) : result || {error:'missing'};
    }
    const row=current ? {video:current} : catalogSong(source,song);
    if (!row || row.disabled || !/^[\w-]{11}$/.test(row.video) || (source==='search' && row.kind!=='song')) return {error:'missing'};
    if (action==='queueNext' || action==='queueLast') {
      const player=await read(tab);
      if (!player) return {error:'queue'};
      if (!await verified(tab,generation)) return {error:'checking'};
      return tell(tab.id,{type:'queueAction',action,video:row.video,title:row.title,query:row.query || [row.title,row.artist].filter(Boolean).join(' '),
        current:player.state.id,account,expires}).catch(()=>({error:'verify'}));
    }
    if (!live()) return changed;
    const radio=action==='radio';
    const result=await playSelected(row,'',radio?'RDAMVM'+row.video:'',tab.id,expires);
    if (!radio && result.ok && source==='search' && live()) await rememberPlay(row);
    return result;
  }
  return {has:action=>actions.has(action),request};
};
