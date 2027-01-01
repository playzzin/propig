// One read at a time. A late response cannot reopen a closed view or play a different song.
window.createAlbumBrowser = ({ $, request, sync, act, note, element, toast, prepare, showPlayHelp, setPanel }) => {
  const panel = $('library'), body = $('shelfBody'), search = $('albumSearch');
  // Correlate replacement reads from this panel only, including an immediate reopen.
  const panelId = Math.random().toString(36).slice(2) + Date.now().toString(36);
  const sortLabels = ['보관함순', '앨범명순', '가수명순'];
  const errors = {
    checking: 'YouTube Music 계정을 확인하지 못했어요. 로그인 상태를 확인해 주세요.',
    document: '계정을 확인할 수 없어 다른 탭이 필요한 편집은 할 수 없어요.',
    ambiguous:'일치하는 항목이 여러 개라 선택하지 않았어요.',
    missing:'정확한 곡이나 버튼을 찾을 수 없어요.',
    noMenu:'이 곡의 작업 메뉴를 확인할 수 없어요.',
    noAlbum:'현재 곡의 앨범 링크를 찾을 수 없어요.',
    noArtist:'현재 곡의 아티스트 링크를 찾을 수 없어요.',
    queue:'재생 탭에서 같은 곡을 찾을 수 없어 대기열을 바꾸지 않았어요.',
    verify:'결과를 확인하지 못했어요. 다시 누르기 전에 상태를 확인해 주세요.',
    already:'이미 싫어요로 표시한 곡이에요.',
    trackChanged:'재생 곡이 바뀌어 취소했어요.',
    offline: 'Chrome에서 YouTube Music과 확장을 열어 주세요.',
    reload: 'YouTube Music 화면을 확인해 주세요',
    update: 'YouTube Music을 다시 연결해 주세요.',
    login: 'Chrome에서 YouTube Music 로그인 상태를 확인해 주세요.',
    playlistRead:'재생목록을 끝까지 읽지 못했어요. 잠시 후 다시 시도해 주세요.',
    unavailable: '보관함을 읽지 못했어요. 잠시 후 다시 시도해 주세요.',
    busy: '다른 조회가 진행 중이에요. 잠시 후 다시 시도해 주세요.',
    timeout: '보관함 응답이 늦어지고 있어요.',
    stale: '목록이 변경되었어요. 다시 불러와 주세요.',
    unplayable: '이 곡은 지금 재생할 수 없어요.',
    account: '계정이 바뀌었어요. 보관함을 다시 열어 주세요.',
    empty: '재생할 수 있는 곡이 없어요.',
    helper: 'PC 연결 프로그램과 Chrome 확장을 최신 버전으로 실행해 주세요.'
  };
  let albums = [], songs = [], selected, page = 0, sort = 0, epoch = 0;
  const main=$('player');
  const triple=()=>main.classList.contains('triple');
  let mode = 'lists', scope, starting = false;
  let docked=false, recommended=false, autoPanel=false, nowList='', idle=true;
  function tabs(){
    $('viewRecords').setAttribute('aria-pressed', String(!panel.hidden && mode==='albums'));
    $('viewLists').setAttribute('aria-pressed', String(!panel.hidden && mode==='lists'));
  }
  function defaultShelf() {
    mode='lists'; sort=page=0;
    $('sortAlbums').querySelector('span').textContent=sortLabels[0];
    search.value='';
    recommended=false;
  }
  // Only the XL landscape player owns a permanent shelf. Smaller players
  // switch panels. Do not silently open a new reader while disconnected.
  function dock(){
    if(!triple()){
      if(docked && autoPanel && !panel.hidden)toggle(false);
      docked=false;
      return;
    }
    if(!docked){
      docked=true;
      if(panel.hidden && !recommended)defaultShelf();
    }
    if(!online || scope==='out' || features.reloadNeeded){
      if(!panel.hidden)toggle(false);
      tabs();
      return;
    }
    // An offline cover must finish the account check and send its one
    // playback request before the automatic shelf can take the reader.
    if(!recommended && !home.pendingLaunch() && !starting && panel.hidden &&
        $('explore').hidden && (!features.checking || features.readOnly)){
      toggle(true);
      autoPanel=true;
    }
    tabs();
  }
  const shelves = new Map();
  const details=new Map(), offsets=new Map();
  let opening=false;
  const contextPage=()=>{
    if(main.classList.contains('readingLyrics'))return {view:'music'};
    if(!$('explore').hidden){
      const term=$('query').value.trim();
      return term?{view:'search',query:term}:{view:'search'};
    }
    if(!panel.hidden){
      if(selected && /^(PL|LM|OLAK5uy)/.test(selected.id))return {view:'playlist',album:selected.id,title:selected.title};
      if(!triple())return {view:mode==='lists'?'lists':'albums'};
    }
    return {view:'music'};
  };
  async function showMusic(route=contextPage()){
    if(features.reloadNeeded)route={view:'music'};
    if(opening)return toast('이미 YouTube Music을 열고 있어요.');
    if(window.edgeDemo)return toast('미리보기에서는 YouTube Music을 열지 않아요.');
    const btn=$('launchMusic');
    const openError=message=>toast(message,6500);
    opening=true;btn.disabled=true;btn.setAttribute('aria-busy','true');
    btn.querySelector('span').textContent='여는 중…';
    try{
      const result=await request('surface',route);
      if(!result?.ok){
        openError(({monitor:'제논엣지 연결과 확장 화면 설정을 확인해 주세요.',identify:'음악 창을 식별하지 못했어요. 다시 열어 주세요.',
          player:'재생 탭이 바뀌었거나 응답하지 않아요. 음악 탭을 확인해 주세요.',
          tabs:'음악 전용 창에 다른 탭이 있어요. 다시 열어 주세요.',
          audibleReload:'확장 업데이트가 필요해요. 음악을 다 들은 뒤 Chrome을 다시 열어 주세요.',
          reload:features.attention||errors.reload,
          changed:'음악 탭이나 주소가 바뀌어 창을 열지 않았어요.',
          old:'확장 업데이트가 필요해요. 음악을 다 들은 뒤 Chrome을 다시 열어 주세요.',
          busy:'음악 창이 열려 있거나 여는 중이에요.',bounds:'제논엣지에 창을 맞추지 못했어요.',
          returning:'위젯으로 돌아오는 중이에요. 잠시 후 다시 열어 주세요.',
          closed:'음악 창 연결이 끊겼어요. 다시 열어 주세요.',
          timeout:'음악 창이 제시간에 열리지 않았어요. 다시 눌러 주세요.',
          worker:'Chrome 확장이 응답하지 않아요. Edge Music 확장을 확인해 주세요.',
          popup:'Chrome에서 음악 전용 창을 만들지 못했어요. 다시 열어 주세요.',
          helper:'창 배치 도우미가 응답하지 않아요. PC 연결 프로그램을 확인해 주세요.',
          route:'이 페이지로 이동할 수 없어요. 홈에서 열어 주세요.',
          chrome:'Chrome 설치 상태를 확인해 주세요.'})[result?.error]||'음악 창을 열지 못했어요. 연결을 확인해 주세요.');
      }
      return result?.ok===true;
    }catch(error){
      openError(error.name==='TimeoutError'?'창 열기 응답이 늦어요. 다시 눌러 주세요.':'PC 연결 프로그램에 연결하지 못했어요.');
      return false;
    }
    finally{opening=false;btn.disabled=false;btn.removeAttribute('aria-busy');btn.querySelector('span').textContent='YouTube Music 열기';}
  }
  $('launchMusic').onclick=()=>showMusic();
  const tools=window.createCollectionTools({$,request,element,toast,errors,showMusic,changed(){
    home.invalidate();
    if(!panel.hidden){if(selected)tracks();else grid();}
  }});
  const home = window.createMusicHome({ $, element, request, tools, toast, start, showMusic, browse() {
    if (mode !== 'lists') {
      mode = 'lists';
      loadedAt = page = 0;
      search.value = '';
    }
    toggle(true);
  } });
  let features={}, external=false, resume=false;
  const playback=(data,item)=>prepare(data,item,tools.artwork(item,'albumImage'));
  const explorer=window.createExplorer({$,element,tools,request,toast,sync,act,problem,playback,showMusic,layout:home.resize,
    details(record,restore) {
      external=true;
      resume=restore;
      selected=record;
      onlySaved=false;
      toggle(true);
    },
    finish() { if (!panel.hidden) toggle(false);if(!triple())home.show(false);home.invalidate(); },
    openMix() { if (!panel.hidden) toggle(false); }
  });
  let loadedAt = 0, partial = false, busy = false, playing = false, online = false, onlySaved = false;
  const fold = s => s.normalize('NFKC').toLocaleLowerCase('ko').replace(/\s+/g, '');
  const finder=$('shelfFinder'),local=$('localQuery');
  let keypad, trackQuery='', trackList;
  // Keep a private draft while the keyboard is open. Applying a filter never
  // sends the text to the music window, the helper or search history.
  function matchesFilter(text) {
    const needle=fold(text);
    const korean='ᄀᄁᄂᄃᄄᄅᄆᄇᄈᄉᄊᄋᄌᄍᄎᄏᄐᄑᄒ';
    const initial=word=>word.replace(/[가-힣]/g,c=>korean[Math.floor((c.charCodeAt(0)-44032)/588)]);
    const initialsOnly=/^[ᄀ-ᄒ]+$/.test(needle);
    return row=>{
      const title=fold(row.title||''),artist=fold(row.artist||'');
      return !needle || (title+artist).includes(needle) ||
        (initialsOnly && (initial(title).includes(needle)||initial(artist).includes(needle)));
    };
  }
  function hideFinder(){
    if(finder.hidden)return;
    finder.hidden=true;
    panel.inert=false;
    local.value='';
    keypad.destroy();
    keypad=undefined;
    $('localHints').replaceChildren();
  }
  function filterTracks(text) {
    trackQuery=text.trim();
    tracks();
  }
  function applyFilter(){
    if(finder.hidden || panel.hidden)return;
    const value=local.value.trim();
    hideFinder();
    if(selected)filterTracks(value);
    else {search.value=value;page=0;grid();}
  }
  function suggestLocal(){
    if(finder.hidden)return;
    const items=selected ? songs.filter(row=>!onlySaved || row.saved) : albums;
    const results=items.filter(matchesFilter(local.value));
    $('resetQuery').hidden=!local.value;
    $('localCount').textContent=results.length+(selected?'곡':mode==='lists'?'개':'장');
    const hints=$('localHints');
    hints.replaceChildren();
    if(!local.value.trim() || !results.length){
      hints.append(element('span','',results.length?'초성으로도 찾을 수 있어요':'일치하는 항목이 없어요'));
      return;
    }
    for(const row of results.slice(0,2)){
      const hit=element('button','localHit');
      const text=element('span','');
      text.append(element('strong','',row.title),element('small','',row.artist||''));
      hit.append(text,element('span','hitAction',selected?'▶':'열기'));
      hit.disabled=!!row.disabled;
      hit.onclick=()=>{
        if(finder.hidden || !(selected?songs:albums).includes(row))return;
        hideFinder();
        if(selected)void play(row);
        else {selected=row;onlySaved=false;void reload();}
      };
      hints.append(hit);
    }
  }
  function showFinder(){
    if(busy || playing || panel.hidden || !finder.hidden)return;
    keypad ||= window.edgeKeyboard($('localKeys'),local,applyFilter,suggestLocal,'결과 보기');
    local.placeholder=selected?'곡 제목 또는 가수':mode==='lists'?'재생목록 이름':'앨범 또는 가수';
    local.setAttribute('aria-label',local.placeholder);
    local.value=selected?trackQuery:search.value;
    finder.hidden=false;
    panel.inert=true;
    suggestLocal();
    local.focus({preventScroll:true});
    local.setSelectionRange(local.value.length,local.value.length);
  }
  $('cancelFinder').onclick=hideFinder;
  $('resetQuery').onclick=()=>{
    keypad.reset();
    local.value='';
    suggestLocal();
    local.focus({preventScroll:true});
  };
  finder.onkeydown=event=>{
    if(event.key==='Escape' && !event.isComposing){event.preventDefault();hideFinder();}
  };
  $('findTrack').onclick=showFinder;
  $('resetTrack').onclick=()=>filterTracks('');
  search.onclick=showFinder;
  for(const id of ['musicNav','listenTabs','source','moreNow'])$(id).addEventListener('click',hideFinder,true);
  function capacity(total) {
    const size = $('player').dataset.size, vertical = $('player').classList.contains('vertical');
    const cols = triple() ? (idle && total>4 ? (total>6 ? 4 : 3) : 2) : (vertical ? { s: 2, m: 2, l: 2, xl: 2 } : { s: 3, m: 2, l: 3, xl: 4 })[size];
    const rows = triple() ? Math.min(4,Math.max(2,Math.ceil(total/cols))) : vertical && size === 'xl' ? 3 : vertical && size === 'l' ? 2 : 1;
    panel.classList.toggle('spacious', triple() && rows===2);
    panel.style.setProperty('--cols', cols);
    panel.style.setProperty('--rows', rows);
    return cols * rows;
  }
  let nowMatch = '', nowPlaying = false;
  const img = item => tools.artwork(item, 'albumImage');
  function markCurrent() {
    for (const card of body.querySelectorAll('.albumCard')) {
      const current=!!nowList && card.dataset.list===nowList;
      card.setAttribute('aria-current',String(current));
      card.querySelector('.playingBadge').hidden=!current;
    }
    for (const row of body.querySelectorAll('.trackRow')) {
      const active = !!nowMatch && row.dataset.match === nowMatch &&
        (!nowList || !selected || !/^(PL|LM)/.test(selected.id) || selected.id===nowList);
      row.setAttribute('aria-current', String(active));
      const indicator = row.querySelector('.trackNumber');
      indicator.textContent = active ? nowPlaying ? '▶' : 'Ⅱ' : indicator.dataset.number;
      row.querySelector('.playingBadge').hidden=!active;
    }
  }
  function heading(count = '') {
    panel.classList.toggle('detail', !!selected);
    if(trackList!==selected){
      trackList=selected;
      trackQuery='';
    }
    $('findTrack').hidden=!selected || busy || !count || !songs.length;
    $('findTrack').querySelector('span').textContent=trackQuery||'곡 찾기';
    $('findTrack').setAttribute('aria-pressed',String(!!trackQuery));
    $('resetTrack').hidden=$('findTrack').hidden || !trackQuery;
    $('albumBack').hidden = !selected;
    $('shelfTools').hidden = !!selected;
    $('onlySaved').hidden = true;
    $('shelfTitle').hidden = !selected;
    $('shelfTitle').textContent = selected?.title || '';
    $('shelfModes').hidden = !!selected;
    tabs();
    search.placeholder = triple()?'필터':'검색';
    search.setAttribute('aria-label', mode === 'lists' ? '재생목록 검색' : '앨범명 또는 가수 검색');
    $('shelfCount').textContent = count;
    $('shelfMore').disabled = busy || playing;
    $('sortAlbums').disabled = busy || !loadedAt;
    search.disabled = busy || !loadedAt;
    $('pager').hidden = true;
    $('shelfHint').textContent = '';
    body.setAttribute('aria-busy', String(busy));
    body.className = '';
  }
  // Preserve the actual nodes (including loaded images, focus and scroll) across a quiet refresh.
  function reconcile(parent,children) {
    const keep=new Set(children);
    for(const el of [...parent.children])if(!keep.has(el))el.remove();
    children.forEach((el,i)=>{
      if(parent.children[i]!==el)parent.insertBefore(el,parent.children[i]||null);
    });
  }
  function countLabel(item){
    const read=details.get(item.id);
    if(read && !read.partial)return read.songs.length.toLocaleString('ko')+'곡';
    const metadata=item.artist||'';
    const count=metadata.match(/(?:트랙\s*)?([\d,]+)\s*(?:곡|개|tracks?\b|songs?\b)/i)?.[1];
    return count ? count+'곡' : '';
  }
  function grid() {
    const q = search.value.trim();
    const visible = q?albums.filter(matchesFilter(q)):albums.slice();
    if (sort) {
      const key = sort === 1 ? 'title' : 'artist';
      visible.sort((a, b) => a[key].localeCompare(b[key], 'ko', { numeric: true }) || a.title.localeCompare(b.title, 'ko'));
    }
    const rank = row => row.id === 'LM' ? 1 : 2;
    visible.sort((a, b) => rank(a) - rank(b));
    const n = capacity(visible.length), pages = Math.ceil(visible.length / n);
    page = Math.min(page, Math.max(0, pages - 1));
    heading((q ? visible.length + ' / ' : '') + albums.length + (mode === 'lists' ? '개' : '장'));
    if (partial) $('shelfHint').textContent = '일부만 불러옴';
    if (!visible.length) {
      if (q) return note(body, '검색 결과가 없어요.', '검색 지우기', () => { search.value = ''; grid(); });
      if (mode === 'lists') return note(body, '아직 재생목록이 없어요.', 'YouTube Music에서 열기', () => showMusic({view:'lists'}));
      return note(body, '저장한 앨범이 없어요.\nYouTube Music에서 앨범을 보관함에 추가해 보세요.', '다시 불러오기', reload);
    }
    body.className = 'albumGrid';
    const previous=new Map([...body.children].map(node=>[node.rowKey,node]));
    reconcile(body,visible.slice(n * page, n * (page + 1)).map(item => {
      const count=mode==='lists'?countLabel(item):'';
      const key=JSON.stringify([item,count]);
      if(features.cacheAware && previous.has(key))return previous.get(key);
      const tile = element('button', 'albumTile');
      tile.title = item.title + ' · ' + item.artist;
      const caption = count || [item.artist, item.savedCount ? '저장 ' + item.savedCount + '곡' : ''].filter(Boolean).join(' · ');
      tile.append(img(item), element('strong', '', item.title), element('small', '', caption));
      tile.onclick = () => { selected = item; onlySaved = false; void reload(); };
      const card = element('div', 'albumCard');
      const playAll = element('button', 'playAll', '▶');
      playAll.setAttribute('aria-label', item.title + ' 전체 재생');
      playAll.onclick = () => start(item, playAll);
      card.rowKey=key;
      card.dataset.list=item.id;
      card.append(tile, playAll, element('span','playingBadge','재생 중'));
      return card;
    }));
    markCurrent();
    $('pager').hidden = pages < 2;
    $('albumPage').textContent = (page + 1) + ' / ' + pages;
    $('prevAlbums').disabled = !page;
    $('nextAlbums').disabled = page + 1 === pages;
  }
  function tracks() {
    const saved = songs.filter(item => item.saved);
    if (!saved.length) onlySaved = false;
    if(trackList!==selected)trackQuery='';
    const source=onlySaved?saved:songs;
    const visible=trackQuery?source.filter(matchesFilter(trackQuery)):source;
    heading(visible.length + (trackQuery?' / '+source.length:'') + '곡');
    $('onlySaved').hidden = !saved.length;
    $('onlySaved').textContent = onlySaved ? '전체 곡' : '저장한 곡';
    $('onlySaved').title = onlySaved ? '전체 수록곡' : '저장한 곡 ' + saved.length + '개';
    $('onlySaved').setAttribute('aria-pressed', String(onlySaved));
    if (!visible.length && songs.length)
      return note(body,'일치하는 곡이 없어요.','전체 보기',()=>filterTracks(''));
    if (!songs.length && selected.id === 'LM') return note(body, '좋아요 표시한 곡이 없어요.', '다시 불러오기', reload);
    if (!songs.length) return mode === 'lists' ? note(body, '아직 담은 곡이 없어요.', 'YouTube Music에서 열기', () => showMusic()) : note(body, '이 앨범에서 수록곡을 찾지 못했어요.', '다시 시도', reload);
    body.className = 'albumDetail';
    const id=selected.id;
    const info=element('div','recordInfo'),list=body.querySelector('.trackRows')||element('div','trackRows');
    const previous=new Map([...list.children].map(node=>[node.rowKey,node]));
    const same=list.albumId===id && list.query===trackQuery;
    const remembered=offsets.get(id);
    const scroll=same?list.scrollTop:trackQuery?0:remembered||0;
    // Preserve the first visible song across insertions and removals above it.
    const top=list.getBoundingClientRect().top;
    const anchor=same && scroll>0 && [...list.children].find(el=>el.getBoundingClientRect().bottom>top+2);
    const anchorKey=anchor && (anchor.dataset.match||anchor.firstElementChild?.dataset.match);
    const delta=anchor?anchor.getBoundingClientRect().top-top:0;
    list.albumId=id;
    list.query=trackQuery;
    list.onscroll=()=>{if(list.isConnected && !list.query)offsets.set(id,list.scrollTop);};
    const first = visible.find(item => !item.disabled);
    const start = element('button', 'startAlbum', '▶ 재생');
    start.disabled = !first;
    start.onclick = () => play(first);
    const shuffle = element('button', 'shuffleAlbum', '셔플');
    shuffle.disabled = !first;
    shuffle.onclick = () => {
      const choices = visible.filter(row => !row.disabled);
      void play(choices[Math.floor(Math.random() * choices.length)], true);
    };
    const buttons = element('div', 'recordActions');
    buttons.append(start, shuffle);
    if(/^PL/.test(selected.id)){
      const edit=element('button','editPlaylist','YouTube Music에서 편집');
      const route={view:'playlist',album:selected.id,title:selected.title};
      edit.onclick=()=>showMusic(route);
      buttons.append(edit);
    }
    info.append(img(selected), element('strong', '', selected.artist), buttons);
    const indexes=new Map(songs.map((song,i)=>[song,i]));
    const newRows=visible.map(song => {
      const index=indexes.get(song);
      const key=JSON.stringify([id,external,selected.artist,index,song]);
      if(previous.has(key))return previous.get(key);
      const row = element('button', 'trackRow');
      row.disabled = !!song.disabled;
      const label = element('span', 'trackLabel');
      const subtitle = element('small', '', song.artist || selected.artist);
      if (song.saved) subtitle.prepend(element('b', 'savedTag', '저장됨'));
      label.append(element('strong', '', song.title), subtitle);
      row.append(element('span', 'trackNumber', String(index + 1).padStart(2, '0')), label,
        element('span', 'trackTime', song.disabled ? '재생 불가' : song.duration));
      row.append(element('span','playingBadge','재생 중'));
      row.onclick=()=>play(song);
      row.dataset.match = song.match || '';
      row.firstChild.dataset.number = row.firstChild.textContent;
      row.rowKey=key;
      if (selected.id === 'LM' && !features.discover) return row;
      const listRoute=/^(PL|LM|OLAK5uy)/.test(selected.id);
      const group = element('div', 'songGroup');
      const edit = element('button', selected.id==='LM'?'trackOptions':'songMore', '•••');
      edit.setAttribute('aria-label', '곡 메뉴 ' + song.title);
      edit.disabled = !!song.disabled && !listRoute;
      edit.onclick = () => tools.songActions(selected, song, listRoute, features.discover?explorer.extras(selected.id,song):null);
      group.rowKey=key;
      group.append(row, edit);
      return group;
    });
    reconcile(list,newRows);
    reconcile(body,[info,list]);
    markCurrent();
    let target=scroll;
    if(anchorKey){
      const matches=newRows.filter(el=>(el.dataset.match||el.firstElementChild?.dataset.match)===anchorKey);
      if(matches.length===1)target=list.scrollTop+matches[0].getBoundingClientRect().top-list.getBoundingClientRect().top-delta;
    }else if(!same && !trackQuery && remembered===undefined && nowList===id){
      const active=list.querySelector('.trackRow[aria-current=true]');
      if(active)target=list.scrollTop+active.getBoundingClientRect().top-list.getBoundingClientRect().top-active.offsetHeight;
    }
    list.scrollTop=target;

  }
  function back() {
    if (external) {
      const restore=resume;
      toggle(false);
      if (restore) explorer.resume();
      return;
    }
    if (!loadedAt) { selected=null;void reload();return; }
    epoch++;
    busy = playing = false;
    selected = null;
    songs = [];
    void reload();
  }
  panel.addEventListener('pointerdown',()=>{autoPanel=false;});
  function toggle(open) {
    hideFinder();
    autoPanel=false;
    panel.hidden = !open;
    if(open && !triple())setPanel('cover');
    if(open)recommended=false;
    if(open && triple())home.show(false);
    else home.resize();
    $('openAlbums').setAttribute('aria-expanded', String(open));
    tabs();

    if (!open) {
      external=resume=false;
      epoch++;
      busy = playing = false;
      selected = null;
      songs = [];
      body.replaceChildren();
      if(!triple())$('openAlbums').focus({ preventScroll: true });
    } else {
      void reload();
      if(!triple())$('closeAlbums').focus({ preventScroll: true });
    }
  }
  function problem(code,record) {
    if (code==='reload')return showPlayHelp(features.attention||errors.reload,()=>showMusic({view:'music'}));
    if (code==='manualPlay'){
      const id=record?.id,title=record?.title?.trim();
      const route=record?.kind!=='song' && /^(PL[\w-]{8,120}|LM|OLAK5uy[\w-]{5,130}|RD[\w-]{6,130})$/.test(id) ?
        {view:'playlist',album:id,...(title?{title:title.slice(0,240)}:{})} :
        record?.kind!=='song' && /^MPRE[\w-]{4,130}$/.test(id)?{view:'album',album:id} :
        title?{view:'search',query:[title,record.artist].filter(Boolean).join(' ').slice(0,90)}:contextPage();
      return showPlayHelp('YouTube Music에서 열어 재생해 주세요',()=>showMusic(route));
    }
    if (code === 'paused') return showPlayHelp();
    if (code === 'stale') { loadedAt = 0; shelves.delete(mode); }
    toast(errors[code] || errors.unplayable);
  }
  async function start(record, button) {
    if (starting || busy || playing) return;
    starting = true;
    const version = epoch;
    button.setAttribute('aria-busy', 'true');
    try {
      if (features.discover) {
        const result=await playback(record.kind==='song' ?
          {action:'playSong',source:'search',song:record.id,resume:record.resume} : {action:'startList',album:record.id,resume:record.resume},record);
        if (version!==epoch) return;
        if (!result.ok) return problem(result.error,record);
        if (!triple() && !panel.hidden) toggle(false);
        home.invalidate(); await sync();
        toast('재생 중 · '+record.title);
        return;
      }
      if (!scope && record.id === 'LM') {
        const lists = await request('library', { action: 'lists', cached: true });
        if (!lists.items) return problem(lists.error);
      }
      let offset = 0;
      while (version === epoch) {
        const result = await request('library', { action: 'tracks', album: record.id, offset });
        if (version !== epoch) return;
        if (!result.items) return problem(result.error);
        if (!offset) tools.rememberCover(record, result.items[0]);
        const first = result.items.find(row => !row.disabled);
        if (first) return await play(first, false, record);
        if (!result.more || !result.items.length) return problem('empty');
        offset += result.items.length;
      }
    } catch { if (version === epoch) problem('helper'); }
    finally { button.removeAttribute('aria-busy'); starting = false; }
  }
  async function play(song, shuffle = false, record = selected) {
    if (playing || busy || !song || song.disabled || !record) return;
    const version = epoch;
    playing = true;
    $('shelfMore').disabled = true;
    $('shelfHint').textContent = '재생 요청 중…';
    try {
      // Worker row IDs are positional. After an edit, an old row number may
      // refer to a different song. Resolve the tap against the completed read.
      if(record===selected && refreshing?.version===version){
        $('shelfHint').textContent='곡 목록을 확인하는 중…';
        const latest=await refreshing.done;
        if(epoch!==version || record!==selected)return;
        if(!latest?.songs)return;
        const matches=latest.songs.filter(row=>!row.disabled && (song.match ?
          row.match===song.match : row.id===song.id && row.title===song.title && row.artist===song.artist));
        if(matches.length!==1)return toast('목록이 바뀌었어요. 재생할 곡을 다시 선택해 주세요.');
        song=matches[0];
      }
      if(record===selected && details.get(record.id)?.dirty)
        return toast('최신 곡을 확인하지 못했어요. 목록을 다시 열어 주세요.');
      const result = await playback({ action: 'play', album: record.id, song: song.id, shuffle },
        { ...song, id: record.id, art: song.art || record.art });
      if (epoch !== version) return;
      if (!result.ok) return problem(result.error,record);
      if (!triple() && !panel.hidden) toggle(false);
      home.invalidate();
      await sync();
      if (shuffle && !scope && !$('player').querySelector('[data-action=shuffle][aria-pressed=true]')) await act('shuffle');
      toast(shuffle && result.shuffled === false ? '재생 중이에요. 셔플 상태를 확인해 주세요.' : '재생 중 · ' + song.title);
    } catch {
      if (epoch === version) problem('helper');
    } finally {
      if (version === epoch) {
        playing = false;
        $('shelfMore').disabled = false;
        $('shelfHint').textContent = '';
      }
    }
  }
  // Show the last good content first. Only the corresponding open view may apply a later response.
  let refreshing;
  async function reload(force = false) {
    if(force===true && refreshing?.version===epoch)return;
    force=force===true;
    const version=++epoch,record=selected,kind=record?'tracks':mode;
    const key=record?.id||kind;
    const cached=record?details.get(key):shelves.get(key);
    let painted=false;
    function paint(entry){
      busy=false;
      if(record){
        songs=entry.songs;
        tools.rememberCover(record,songs[0]);
        tracks();
      }else{
        ({albums,partial,loadedAt}=entry);
        grid();
      }
      if(entry.partial)$('shelfHint').textContent='일부만 불러옴';
      painted=true;
    }
    if(cached?.dirty && !force){
      // After a visit to Music keep the current view operable while re-reading.
      force=true;
      const showing=record ? cached.songs===songs && body.classList.contains('albumDetail') :
        cached.albums===albums && body.classList.contains('albumGrid');
      if(showing)painted=true;
      else paint(cached);
    }else if(cached && !force){
      paint(cached);
      if(!features.cacheAware || (Date.now()-cached.loadedAt<30000 && !(cached.partial && record?.id.startsWith('PL'))))return;
    }else{
      busy=true;
      if(!record)loadedAt=0;
      heading();
      note(body,record?'수록곡을 불러오는 중…':kind==='lists'?'재생목록을 불러오는 중…':'앨범을 불러오는 중…');
    }
    const read=async warm=>{
      const items=[];
      let data;
      do {
        data=await request('library',{action:kind,panelId,album:record?.id,offset:items.length,cached:warm,force},
          ()=>version===epoch).catch(()=>({error:'helper'}));
        if(version!==epoch)return;
        if(!data.items){
          busy=false;
          const playlist=kind==='lists'||record?.id.startsWith('PL');
          const error=playlist && ['unavailable','timeout'].includes(data.error)?'playlistRead':data.error;
          if(painted){toast(errors[error]||errors.unavailable);return;}
          heading();
          note(body,errors[error]||errors.unavailable,'다시 시도',()=>reload(true));
          return;
        }
        items.push(...data.items);
      }while(data.more && data.items.length && items.length<2000);
      const entry={partial:data.partial,loadedAt:data.observed||Date.now()};
      if(record)Object.assign(entry,{songs:items,kept:data.kept});else entry.albums=items;
      const store=record?details:shelves;
      const old=store.get(key);
      store.set(key,entry);
      if(record && details.size>24)details.delete(details.keys().next().value);
      const same=old && JSON.stringify(old.songs||old.albums)===JSON.stringify(items)
        && old.kept===entry.kept && old.partial===entry.partial;
      if(!painted || !same)paint(entry);
      if(!finder.hidden)suggestLocal();
      if(!record && !same)home.invalidate();
      return entry;
    };
    const warm=!force && !cached;
    const done=read(warm).then(entry=>{
      if(warm && entry && features.cacheAware && version===epoch && Date.now()-entry.loadedAt>=30000)return read(false);
      return entry;
    });
    refreshing={version,done};
    try { await done; }
    finally { if(refreshing?.version===version)refreshing=null; }
  }
  $('openAlbums').onclick = () => {
    explorer.hide();
    if(!panel.hidden)toggle(false);
    defaultShelf();
    toggle(true);
  };
  $('openSearch').onclick=()=>{
    if(!window.edgeDemo && (features.surface || !online))return showMusic({view:'search'});
    if(!panel.hidden)toggle(false);
    if(!triple())setPanel('cover');
    explorer.open();home.resize();
  };
  function playerView(forceHome){
    if(!panel.hidden)toggle(false);
    explorer.hide();
    if(!triple())setPanel('cover');
    recommended=forceHome;
    home.show(forceHome);
  }
  $('openHome').onclick=()=>playerView(true);
  $('showPlayer').onclick=()=>playerView(false);
  for(const id of ['words','list'])$(id).addEventListener('click',()=>{
    if(triple())return;
    if(!panel.hidden)toggle(false);
    explorer.hide();home.show(false);
  });
  function changeMode(next) {
    autoPanel=false;
    if(playing || starting)return;
    if(triple()){
      if(!online || scope==='out' || features.reloadNeeded)return void showMusic({view:next});
      explorer.hide();
      recommended=false;
      if(selected || panel.hidden || next!==mode){
        selected=null;external=resume=onlySaved=false;
        defaultShelf();
        mode=next;
        toggle(true);
        return;
      }
    }
    if(mode===next){
      if(!selected && page){page=0;grid();}
      return;
    }
    mode = next;
    albums = [];
    page = 0;
    search.value = '';
    void reload();
  }
  $('viewLists').onclick = () => changeMode('lists');
  $('viewRecords').onclick = () => changeMode('albums');
  $('shelfMore').onclick=()=>{
    const item=selected;
    const entries=[];
    if(item && item.id!=='LM')entries.push(['사진 및 고정',()=>tools.profile(item),'','profileAlbum']);
    entries.push(['YouTube Music에서 열기',()=>showMusic()]);
    entries.push(['다시 불러오기',()=>reload(true),'','refreshAlbums']);
    tools.options(item?.title||'보관함',entries);
    if(!item){
      const version=epoch, grid=$('dialogBody').firstElementChild;
      void tools.profiles().then(()=>{
        if(version===epoch && grid===$('dialogBody').firstElementChild && $('collectionDialog').open)
          tools.shortcuts(albums,row=>{selected=row;onlySaved=false;void reload();});
      });
    }
  };
  $('closeAlbums').onclick = $('miniSong').onclick = () => toggle(false);
  $('albumBack').onclick = back;
  $('onlySaved').onclick = () => {
    if (!playing && !busy) { onlySaved = !onlySaved; tracks(); }
  };
  $('miniToggle').onclick = () => act('playPause');

  $('sortAlbums').onclick = () => {
    sort = (sort + 1) % sortLabels.length;
    $('sortAlbums').querySelector('span').textContent = sortLabels[sort];
    page = 0;
    grid();
  };
  search.oninput = () => { page = 0; grid(); };
  $('prevAlbums').onclick = () => { page--; grid(); };
  $('nextAlbums').onclick = () => { page++; grid(); };
  panel.onkeydown = event => {
    if (event.key === 'Escape' && !(event.target === search && search.value)) {
      if (selected) back();
      else if(!triple())toggle(false);
    }
  };
  return {
    showMusic,
    recent(id){
      if(!online)return features.covers?.items?.find(item=>item.id===id);
      return shelves.get('lists')?.albums.find(item=>item.id===id);
    },
    resume(item,button){if(online)void start(item,button);else void home.launch(item);},
    idleForUpdate(){
      return !busy && !playing && !opening && !starting && !home.pendingLaunch() && !refreshing &&
        finder.hidden && $('explore').hidden && (panel.hidden ||
          (triple() && !selected && !search.value && mode==='lists' && !page && !sort));
    },
    resumeShelf(){
      if(!online || panel.hidden || busy || playing || refreshing || !finder.hidden)return;
      const entry=selected?details.get(selected.id):shelves.get(mode);
      if(entry && Date.now()-entry.loadedAt>=30000)void reload();
    },
    resize() { dock();home.resize();if (!panel.hidden && !busy && !selected && loadedAt) grid(); },
    update(song, canToggle, available, remote, preferences, account, canOpen, flags) {
      const returned=features.displayed && !flags.displayed;
      features=flags;
      $('launchMusic').disabled=opening;
      const changedAccount = scope !== account;
      scope = account;
      if (changedAccount || (online && !available)) {
        hideFinder();
        home.invalidate();
        explorer.clear();
        tools.clear();
        shelves.clear();details.clear();offsets.clear();
        albums = [];
        defaultShelf();
        loadedAt = 0;
        search.value = '';
        if (!panel.hidden && (online || changedAccount && !available)) toggle(false);
        else ++epoch;
      }else if(returned && available){
        home.invalidate();
        for(const entry of [...shelves.values(),...details.values()])entry.dirty=true;
        if(!panel.hidden && !busy)void reload();
      }
      const wasIdle=idle;
      idle=!song.id;
      if(idle && !wasIdle && !triple())setPanel('cover');
      online=available;
      dock();
      home.update(idle, available, scope, canOpen, flags);
      if(triple() && idle!==wasIdle && !panel.hidden && !selected && !busy && loadedAt)grid();
      explorer.update(remote, features, available && scope!=='out');
      if (nowMatch !== remote?.match || nowPlaying !== song.playing || nowList!==remote?.list) {
        nowList=remote?.list;
        nowMatch = remote?.match;
        nowPlaying = song.playing;
        if (!panel.hidden) markCurrent();
      }
      $('miniSong').textContent = song.artist ? song.title + ' · ' + song.artist : song.title;
      $('miniToggle').disabled = !canToggle;
      $('miniToggle').setAttribute('aria-label', song.playing ? '일시정지' : '재생');
      $('miniToggle').querySelector('use').setAttribute('href', song.playing ? '#i-pause' : '#i-play');
    }
  };
};
