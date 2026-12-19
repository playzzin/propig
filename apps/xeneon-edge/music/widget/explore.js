window.createExplorer=({$,element,tools,request,toast,sync,problem,layout,details,finish,openMix,playback,showMusic})=>{
  const root=$('explore'), input=$('query'), matches=$('matches'), filters=$('filters');
  let serial=0, mode='', filter='', snapshot, remote, info={}, items=[], artistTitle='', history=[], busy=false;
  const keyboard=window.edgeKeyboard($('keyboard'),input,search,typing);
  function btn(text,fn,cls='') {
    const b=element('button',cls,text);
    b.onclick=fn;
    return b;
  }
  let returnTo;
  function closeSearch(){
    hide();
    const resume=returnTo;returnTo=null;
    resume?.();
  }
  function hide() {serial++;root.hidden=true;$('player').classList.remove('inMenu');root.inert=false;busy=false;root.removeAttribute('aria-busy');layout();}
  function clear() {
    hide();snapshot=null;returnTo=null;history=items=[];input.value='';keyboard.reset();
    filter=artistTitle=mode='';
    matches.replaceChildren();filters.replaceChildren();
  }
  function title() {
    const searching=mode==='search';
    $('queryBox').hidden=$('historyView').hidden=$('submitQuery').hidden=!searching;
    $('searchTitle').hidden=searching;
    $('goBack').hidden=!snapshot;
    $('searchTitle').textContent=mode==='artist'?artistTitle:'추천';
    $('keyboard').hidden=!searching;
    $('clearQuery').hidden=!input.value;
    root.classList.toggle('finding',searching);
    root.classList.toggle('typing',searching && !items.length);
    root.inert=false;
    root.hidden=false;layout();
  }
  function typing() {
    serial++;
    $('clearQuery').hidden=!input.value;
    root.classList.add('typing');
    items=[];
    historyView();
  }
  function notice(message) {
    matches.replaceChildren(element('div','exploreNote',message));
    filters.replaceChildren();
  }
  const types={all:'전체',song:'노래',album:'앨범',artist:'아티스트',list:'재생목록'};
  function historyView() {
    filters.replaceChildren(element('strong','', '최근 검색'));
    matches.replaceChildren();
    if (!history.length) {
      matches.append(element('div','exploreNote','노래 제목이나 가수 이름을 입력해 보세요.'));
      return;
    }
    filters.append(btn('전체 지우기',async()=>{
      const token=++serial;
      const r=await request('library',{action:'forget'}).catch(()=>null);
      if (token!==serial) return;
      if (!r?.ok) return problem(r?.error);
      history=[];historyView();
    },'forget'));
    for (const term of history) matches.append(btn(term,()=>{input.value=term;void search();},'historyChoice'));
  }
  function open(restore) {
    clear();returnTo=restore;
    $('toast').hidden=true;
    mode='search';title();input.focus({preventScroll:true});
    historyView();
    void loadHistory();
  }
  async function loadHistory() {
    const token=serial;
    const result=await request('library',{action:'history'},()=>token===serial).catch(()=>({error:'offline'}));
    if (token!==serial) return;
    if (result.error) return problem(result.error);
    history=result.history||[];
    historyView();
  }
  async function load(payload) {
    const token=++serial;
    items=[];title();notice('불러오는 중…');
    root.classList.remove('typing');
    const result=await request('library',payload,()=>token===serial).catch(()=>({error:'offline'}));
    if (token!==serial) return;
    if (!result.items?.length) {
      notice(result.error==='reload'?'YouTube Music 화면을 확인해 주세요':
        result.error==='checking'?'YouTube Music 계정을 확인하지 못했어요. 잠시 후 다시 시도해 주세요.':
        result.error==='account'?'YouTube Music 계정이 달라요. 로그인 상태를 확인해 주세요.':
        result.error==='busy'?'다른 목록을 읽고 있어요. 잠시 후 다시 시도해 주세요.':
        result.error==='login'?'YouTube Music 로그인이 필요해요.':
        result.error==='offline'?'YouTube Music 연결을 확인해 주세요.':
        result.error && result.error!=='noResults'?'정보를 불러오지 못했어요. 다시 시도해 주세요.':
        '정확한 결과를 찾지 못했어요.');
      return;
    }
    items=result.items;
    if (payload.name) history=[payload.name,...history.filter(x=>x!==payload.name)].slice(0,12);
    render();
  }
  async function search() {
    const name=input.value.trim();
    if (!name) {typing();input.focus();return;}
    keyboard.reset();
    mode='search';filter='all';snapshot=null;
    await load({action:'find',name});
  }
  function artist(item) {
    if (!root.hidden) snapshot={items,mode,filter};
    else {snapshot=null;openMix();}
    mode='artist';artistTitle=item.title;filter='top';
    void load({action:'artist',album:item.id});
  }
  function holdMenu(main,more,options){
    let timer,x,y,held=false;
    const cancel=()=>clearTimeout(timer);
    const open=()=>{cancel();if(!held && main.isConnected && !root.hidden){held=true;options();}};
    main.onpointerdown=event=>{
      cancel();held=false;
      if(more.offsetWidth || event.button!==0)return;
      x=event.clientX;y=event.clientY;
      timer=setTimeout(open,550);
    };
    main.onpointermove=e=>{if(Math.hypot(e.clientX-x,e.clientY-y)>10)cancel();};
    main.onpointercancel=main.onpointerup=main.onpointerleave=cancel;
    main.oncontextmenu=e=>{e.preventDefault();open();};
    main.addEventListener('click',e=>{
      if(held){held=false;e.preventDefault();e.stopImmediatePropagation();}
    },true);
  }
  function render() {
    title();
    const choices=mode==='artist'?{top:'인기곡',albums:'앨범'}:types;
    filters.replaceChildren(...Object.entries(choices).map(([key,name])=>{
      const tab=btn(name,()=>{filter=key;render();});
      tab.setAttribute('aria-pressed',String(key===filter));
      return tab;
    }));
    const rows=items.filter(item=>filter==='all'||(mode==='search'?item.kind:item.group)===filter);
    matches.replaceChildren();
    if (!rows.length) matches.append(element('div','exploreNote',choices[filter]+' 항목을 찾지 못했어요.'));
    for (const item of rows) {
      const row=element('div','found');
      const song=item.kind==='song', person=item.kind==='artist';
      const play=button=>run(song?{action:'playSong',source:'search',song:item.id}:{action:'startList',album:item.id},button,item);
      const main=btn('',()=>{
        if (busy) return;
        if (person) return artist(item);
        if (song) return play(main);
        hide();details(item,true);
      },'foundMain');
      const label=element('span','foundText');
      label.append(element('strong','',item.title),element('small','',[types[item.kind],item.artist].filter(Boolean).join(' · ')));
      main.append(tools.artwork(item),label);row.append(main);
      if (song) {
        const options=()=>tools.songActions({id:'search'},item,false,extras('search',item));
        const more=btn('•••',options,'resultMenu');
        more.setAttribute('aria-label',item.title+' 더보기');
        row.append(more);
        holdMenu(main,more,options);
      } else if (!person) {
        const shortcut=btn('▶',()=>play(shortcut),'instant');
        shortcut.setAttribute('aria-label',item.title+' 전체 재생');row.append(shortcut);
      }
      matches.append(row);
    }
    matches.scrollTop=0;
  }
  function extras(source,song) {
    return [['queueNext','다음에 재생'],['queueLast','대기열 맨 뒤에 추가'],['radio','이 곡으로 라디오']]
      .map(([action,name])=>[name,()=>run({action,source,song:song.id},null,action==='radio'?song:null)]);
  }
  async function run(payload,button,selection) {
    if (busy) return;
    const token=serial;
    busy=true;
    button?.setAttribute('aria-busy','true');
    if (!button && !selection) toast('요청을 확인하고 있어요…');
    try {
      const result=selection ? await playback(payload,selection) : await request('library',payload);
      if (token!==serial) return;
      if (!result.ok) return problem(result.error,selection);
      if (payload.action.startsWith('queue')) return toast(payload.action==='queueNext'?'다음에 재생합니다.':'대기열에 담았어요.');
      hide();finish();await sync();
    } catch { if (token===serial) problem('offline'); }
    finally {busy=false;button?.removeAttribute('aria-busy');}
  }
  function timerView() {
    const sleep=info.sleep, badge=$('timerBadge');
    badge.hidden=!sleep;
    if (!sleep) return;
    const seconds=Math.max(0,Math.ceil((sleep.until-Date.now())/1000));
    const left=Math.max(0,Math.ceil((remote?.duration||0)-(remote?.position||0)));
    const clock=s=>Math.floor(s/60)+':'+String(s%60).padStart(2,'0');
    badge.textContent=sleep.song?'☾ 곡 끝 · '+clock(left):'☾ '+clock(seconds);
  }
  function timer() {
    const id=remote?.id;
    if (!id && !info.sleep) return;
    const choose=async value=>{
      if (value!=='cancel' && id!==remote?.id) return problem('trackChanged');
      const result=await request('sleep',{id,value}).catch(()=>null);
      if (!result?.ok) return toast('재생 중인 곡과 연결을 확인해 주세요.');
      await sync();
      toast(value==='cancel'?'취침 타이머를 취소했어요.':value==='end'?'이 곡이 끝나면 멈춥니다.':value+'분 뒤에 멈춥니다.');
    };
    const choices=[15,30,60,'end'].map(v=>[v==='end'?'이 곡이 끝나면':v+'분',()=>choose(v)]);
    if (info.sleep) choices.push(['타이머 취소',()=>choose('cancel'),'warning']);
    tools.options('취침 타이머',choices,info.sleep?$('timerBadge').textContent:'재생을 자동으로 멈춥니다.');
  }
  async function related(current,kind) {
    const token=serial;
    const result=await request('library',{action:'related',current},()=>token===serial && current===remote?.id).catch(()=>null);
    if (token!==serial) return;
    if (!result || result.error) return problem(result?.error || 'offline');
    if (current!==remote?.id) return problem('trackChanged');
    const candidates=result.items?.filter(row=>row.kind===kind);
    if (candidates?.length!==1) return problem(candidates?.length?'ambiguous':kind==='artist'?'noArtist':'noAlbum');
    if (kind==='artist') return artist(candidates[0]);
    hide();details(candidates[0],false);
  }
  $('moreNow').onclick=()=>{
    const current=remote?.id;
    if (!current) return;
    tools.options('현재 곡',[
      ['YouTube Music에서 이 곡 보기',()=>showMusic({view:'music'})],
      ['이 곡으로 라디오',()=>run({action:'radio',current},null,remote)],
      ['앨범 보기',()=>related(current,'album')],
      ['아티스트 보기',()=>related(current,'artist')],
      ['싫어요 · 다음 곡',()=>run({action:'dislike',current})],
      ['취침 타이머',timer]
    ],remote.title);
  };
  $('timerBadge').onclick=timer;
  $('clearQuery').onclick=()=>{input.value='';keyboard.reset();typing();input.focus();};
  $('historyView').onclick=async()=>{
    serial++;
    items=[];
    root.classList.remove('typing');
    historyView();
    await loadHistory();
  };
  $('submitQuery').onclick=search;
  input.onclick=()=>root.classList.add('typing');
  $('closeSearch').onclick=closeSearch;
  $('goBack').onclick=()=>{
    if (!snapshot) return hide();
    ({items,mode,filter}=snapshot);snapshot=null;serial++;render();
  };
  root.onkeydown=e=>{if(e.key==='Escape' && !e.isComposing) closeSearch();};
  return {clear,open,extras,hide,
    resume:()=>{if(items.length)render();},timer,
    update(song,features,ready) {
      remote=song;info=features;
      const enabled=ready && features.discover;
      $('moreNow').hidden=!enabled||!song?.id;
      $('player').classList.toggle('modern',!!enabled);
      $('player').classList.toggle('checking',!!features.checking && !features.reloadNeeded && !features.readOnly);
      timerView();
    }
  };
};
