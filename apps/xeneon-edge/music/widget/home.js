window.createMusicHome=({$,element,tools,request,toast,start,showMusic})=>{
  const main=$('player'),open=$('launchMusic'),home=$('home');
  let idle=true,online=false,scope,canOpen,flags={},shown=false,key='',serial=0,waiting;
  const liked={id:'LM',title:'좋아요 표시한 음악'};
  let waitingForPlayer=false;
  const locked=()=>flags.playerGuard && ((flags.checking && !flags.readOnly) || !/^[a-f0-9]{64}$/.test(scope));
  async function readHome(action,version){
    const current=()=>version===serial && !home.hidden;
    const load=()=>request('library',{action,offset:0},current).catch(()=>null);
    const first=await load();
    if(!current() || first?.side==='reader' || !['account','stale','checking'].includes(first?.error))return first;
    // A new scope will trigger its own paint. For an unchanged scope wait
    // for the next confirmed state sample, then try once, without a loop.
    await new Promise(done=>setTimeout(done,550));
    if(!current())return null;
    if(locked()){waitingForPlayer=true;return null;}
    return load();
  }
  const wide=()=>['xl','l'].includes(main.dataset.size)&&!main.classList.contains('vertical');
  function draw(group,rows,offline=false) {
    const strip=$(group);
    const prior=strip.scrollLeft;
    strip.replaceChildren(...rows.map(record=>{
      const item=record.id.startsWith('S-')?{...record,kind:'song'}:record;
      const card=element('button','pick');
      card.setAttribute('aria-label',item.title+' 바로 재생');
      const cover=element('span','pickCover');
      cover.append(tools.artwork(item,'pickImage'),element('span','pickPlay','▶'));
      const text=element('span','pickText');
      text.append(element('strong','',item.title),element('small','',item.artist||''));
      card.append(cover,text);
      card.onclick=()=>offline?launch(item):start(item,card);
      return card;
    }));
    strip.scrollLeft=prior;
    strip.parentElement.hidden=!rows.length;
  }
  function paint(){
    const openPanel=!$('library').hidden||!$('explore').hidden;
    const visible=!openPanel && (main.classList.contains('triple') ?
      (shown || !online || scope==='out' || flags.reloadNeeded || locked()) :
      (main.dataset.panel==='cover' && (idle || shown || wide())));
    home.hidden=!visible;
    main.classList.toggle('idle',idle);
    main.classList.toggle('wideMusic',wide());
    main.classList.toggle('inMenu',visible||openPanel);
    const which=!$('explore').hidden?'openSearch':!$('library').hidden?'openAlbums':visible?'openHome':'showPlayer';
    for(const id of ['openHome','openSearch','openAlbums','showPlayer'])$(id).setAttribute('aria-pressed',String(which===id));
    if(main.classList.contains('triple'))$('openHome').setAttribute('aria-pressed',String(visible && !flags.reloadNeeded));
    else if(main.dataset.panel!=='cover')$('showPlayer').setAttribute('aria-pressed','false');
    if(!visible || (online && waiting))return;
    // Saving the first live result creates an offline ticket. It must not cancel the in-flight recommendations.
    const next=[online,scope,online?'':flags.covers?.ticket,canOpen,flags.discover,flags.reloadNeeded,flags.audibleReload,flags.attention].join('/');
    if(next===key && !(waitingForPlayer && !locked()))return;
    key=next;
    const version=++serial;
    const ready=online && scope!=='out';
    const offline=flags.covers?.items||[];
    $('homeNotice').hidden=!!flags.reloadNeeded || ready || offline.length>0;
    $('homeNotice').textContent=scope==='out'?'YouTube Music에 로그인해 주세요.':canOpen?
      'YouTube Music을 열어 음악을 들어보세요.':'PC 연결 프로그램을 실행해 주세요.';
    $('checkMusic').hidden=!flags.reloadNeeded;
    if(flags.reloadNeeded){
      $('checkMusic').querySelector('span').hidden=true;
      $('checkMusic').querySelector('strong').hidden=true;
      draw('picks',[]);draw('again',[]);draw('mix',[]);
      return;
    }
    if(!ready){
      waitingForPlayer=false;
      draw('picks',offline,true);draw('again',[]);draw('mix',[]);
      return;
    }
    if(!$('picks').children.length)draw('picks',[liked]);
    if(locked()){waitingForPlayer=true;return;}
    waitingForPlayer=false;
    if(scope)void readHome('home',version).then(result=>{
      if(version!==serial || !result?.items)return;
      const list=result.items.slice();
      draw('picks',list.length?list:[liked]);
    }).catch(()=>{});
    if(flags.discover && !$('again').children.length){
      // Keep the reader available for immediate search or library input.
      setTimeout(async()=>{
        if(home.hidden||version!==serial)return;
        const result=await readHome('suggest',version);
        if(version!==serial||!result?.items)return;
        for(const group of ['again','mix'])draw(group,result.items.filter(r=>r.group===group));
      },shown ? 90 : idle ? 800 : 4500);
    }
  }
  function stop(message){
    if(waiting)clearTimeout(waiting.timeout);
    waiting=null;$('launchWait').hidden=true;
    if(message)toast(message);
  }
  function resume(){
    if(!waiting || !online)return;
    if(scope==='out')return stop('YouTube Music에 로그인한 뒤 다시 눌러 주세요.');
    if(!flags.surface && flags.workerVersion)return stop('Chrome에서 Edge Music 확장을 최신 버전으로 적용해 주세요.');
    if(!scope || flags.checking || !/^[a-f0-9]{64}$/.test(scope))return;
    if(!flags.covers?.ready || flags.covers.ticket!==waiting.ticket)
      return stop('계정이 바뀌어 재생하지 않았어요.');
    const {item,ticket}=waiting;
    stop();
    void start({...item,resume:ticket},open);
  }
  async function launch(item){
    if(online || waiting)return;
    if(!item || !flags.covers?.ticket)return showMusic();
    $('launchWait').hidden=false;$('launchTitle').textContent=item.title;
    $('launchStep').textContent='YouTube Music 여는 중';
    waiting={item,ticket:flags.covers.ticket,timeout:setTimeout(()=>stop('Chrome의 연결 상태를 확인해 주세요.'),60000)};
    const current=waiting;
    const direct=flags.directLaunch && /^(PL[\w-]{8,120}|LM|OLAK5uy[\w-]{5,130}|RD[\w-]{6,130})$/.test(item.id);
    if(!await showMusic(direct?{view:'playlist',album:item.id,resume:waiting.ticket}:undefined) && waiting===current)stop();
  }
  $('cancelLaunch').onclick=()=>stop('자동 재생을 취소했어요.');
  main.classList.add('simple');
  return {
    pendingLaunch:()=>!!waiting,launch,
    show(show){shown=show;if(home.hidden)key='';paint();},
    invalidate(){serial++;key='';},
    resize:paint,
    update(next,available,account,launchable,features){
      if(scope!==account){
        for(const id of ['picks','again','mix'])draw(id,[]);
        key='';
      }
      if(idle&&!next&&!main.classList.contains('triple'))shown=false;
      idle=next;online=available;scope=account;canOpen=launchable;flags=features;
      if(home.hidden && !($('library').hidden&&$('explore').hidden))key='';
      paint();resume();
    }
  };
};
