(() => {
  const $ = id => document.getElementById(id);
  const main = $('player');
  const source = $('source').querySelector('span');
  const demo = window.edgeDemo;
  const key = '__WIDGET_KEY__';
  const widgetVersion='1.9.6';
  const widgetInstance=Array.from(crypto.getRandomValues(new Uint8Array(8)),n=>n.toString(16).padStart(2,'0')).join('');
  const widgetHost=window.chrome?.webview?.postMessage?'webview2':
    /QtWebEngine\//.test(navigator.userAgent)||window.qt?.webChannelTransport?'icue':'browser';
  const embedded=!demo && widgetHost!=='browser';
  const widgetReport=()=>({widgetInstance,widgetHost,widgetVersion,widgetVisible:!document.hidden});
  let requests=0,lastInput=Date.now(),resuming=false;
  const fingers=new Set();
  const actions = [...document.querySelectorAll('[data-action]')];
  const basic = { playPause: 'triggerPlayPause', next: 'triggerNextTrack', previous: 'triggerPreviousTrack' };
  let media, windowsState, remote, current;
  let connected = false;
  let libraryAvailable = false;
  let playlistAvailable = false;
  let queueKey, queuePending, trackKey, artKey, toastTimeout, dragging, previousVolume = .7;
  let includePlayed = false;
  let allowLyrics = !!demo, lastLyricsScope;
  let savingConsent = false, localOff = false, manualUntil = 0, resumeTimer, movingUntil = 0;
  let features = {}, preferences, account = '', canOpen = false;
  let pendingView, viewTimeout, timerNotice;
  const sleepReasons = {
    logout: '로그아웃되어 취침 타이머를 해제했어요.',
    account: '계정이 바뀌어 취침 타이머를 해제했어요.',
    expired: '만료 후 2분간 재생을 확인할 수 없어 타이머를 해제했어요.',
    changed: '곡이 바뀌어 취침 타이머를 해제했어요.',
    gone: '음악 탭을 닫아 곡 끝 타이머를 해제했어요.',
    paused: '취침 시간이 되어 재생이 멈췄어요.',
    unconfirmed: '일시정지를 확인하지 못해 곡 끝 타이머를 해제했어요.'
  };
  const audibleHint = 'YouTube Music 다시 열기';
  const resumeList=$('resumeList');
  let recentItem;
  resumeList.onclick=()=>{if(recentItem)albums.resume(recentItem,resumeList);};
  let lyricVersion = 0, waitingForTime = false, provisional = false, trackReadAt=0;
  let lines = [], active = -1;
  const empty = { title: 'Edge Music', artist: '음악을 재생해 주세요', queue: [], capabilities: [] };

  function layout() {
    if(!innerWidth || !innerHeight)return;
    const ratio = innerWidth / innerHeight;
    // The S and L landscape aspect ratios are almost identical. Preview
    // viewports in the iCUE editor are scaled to roughly 37.5 percent.
    const size = ratio < .33 || ratio > 3 ? 'xl' : ratio < .65 ? 'l' :
      ratio < 1.53 ? 'm' : (innerWidth > 1150 || (innerWidth > 521 && innerWidth < 670 && ratio > 2.15)) ? 'l' : 's';
    const vertical = ratio < 1;
    const [w, h] = vertical ? [696, { m: 840, l: 1688, xl: 2536 }[size]] :
      [{ s: 840, m: 840, l: 1688, xl: 2536 }[size], size === 's' ? 344 : 696];
    // The shorter 696×416 layout has a different aspect ratio from 840×344.
    const short = size==='s' && ratio<2;
    main.classList.toggle('short',short);
    document.documentElement.style.fontSize = 10 * Math.min(innerWidth / (short?696:w), innerHeight / (short?416:h)) + 'px';
    main.dataset.size = size;
    main.classList.toggle('vertical', vertical);
    const triple = size === 'xl' && !vertical;
    const compact = vertical || size === 's' || size === 'm';
    const previous = main.classList.contains('triple');
    main.classList.toggle('triple',triple);
    const nav=$('musicNav'), utilities=main.querySelector('.utilities');
    $('listenTabs').hidden=!triple;
    if (triple && !previous) {
      $('listenTabs').prepend($('words'),$('list'),$('playlist'),$('count'));
      $('listenTabs').append($('disable'));
      nav.prepend($('viewLists'),$('viewRecords'));
      $('openHome').querySelector('span').textContent='추천';
      setPanel('lyrics');
    } else if (!triple) {
      if(previous){
        sizeLyrics(false);
        $('shelfModes').append($('viewLists'),$('viewRecords'));
        main.querySelector('.lyrics .sectionTitle').append($('disable'));
        $('upcoming').after($('playlist'),$('count'));
        $('openHome').querySelector('span').textContent='홈';
        setPanel('cover');
      }
      if($('list').parentElement!==utilities)utilities.insertBefore($('list'),utilities.lastElementChild);
      if(compact)nav.insertBefore($('words'),$('launchMusic'));
      else utilities.insertBefore($('words'),$('list'));
    }
    centerLine();
  }

  function setPanel(panel) {
    if(main.classList.contains('triple') && panel==='cover')panel='lyrics';
    if(panel!=='lyrics')sizeLyrics(false);
    main.dataset.panel = panel;
    $('words').setAttribute('aria-pressed', String(panel === 'lyrics'));
    const combined=main.classList.contains('triple');
    $('list').setAttribute('aria-pressed', String(panel === 'queue' && (!combined || !includePlayed)));
    $('playlist').setAttribute('aria-pressed', String(includePlayed && (!combined || panel==='queue')));
    centerLine();
  }
  function toast(message, duration=2500) {
    clearTimeout(toastTimeout);
    $('toast').textContent = message.replace(/\s*\n\s*/g,' ');
    $('toast').hidden = false;
    toastTimeout = setTimeout(() => { $('toast').hidden = true; }, duration);
  }

  const recoveryCard=$('recoveryCard');
  function explainUpdate(reason){
    hidePlayHelp();
    const text=reason==='legacy'?'확장에 새 연결 방식이 아직 적용되지 않았어요.':
      reason==='unreturned'?'업데이트 후 확장이 다시 연결되지 않았어요.':'확장 업데이트를 완료하지 못했어요.';
    const action=recoveryCard.querySelector('strong');
    const message=reason==='unreturned'?'Chrome에서 Edge Music 확장이 켜져 있는지 확인해 주세요':'Chrome을 완전히 닫았다가 다시 열어 주세요';
    if(action.textContent!==message)action.textContent=message;
    const sub=recoveryCard.querySelector('span');
    if(sub.textContent!==text)sub.textContent=text;
    recoveryCard.hidden=false;
  }
  const playHelp = $('playHelp');
  const pausedHelp=playHelp.textContent;
  let playHelpTimer, guide;
  function hidePlayHelp() {
    clearTimeout(playHelpTimer);
    guide=undefined;
    playHelp.hidden=true;
  }
  function showPlayHelp(message=pausedHelp,open,sticky=false) {
    clearTimeout(playHelpTimer);
    guide={open,sticky,id:remote?.id,account};
    playHelp.textContent=message;
    playHelp.hidden=false;
    if(!sticky)playHelpTimer=setTimeout(hidePlayHelp,open?14000:9000);
  }
  playHelp.onclick=()=>guide?.open ? guide.open() : $('launchMusic').click();

  // Only repeat reads rejected before they started. Edits and playback are never retried.
  const queries = new Set(['albums','lists','tracks','history','related','artist','find','suggest']);
  async function request(path, data = {}, currentRequest = () => true) {
    const original = account;
    const until = Date.now() + 30500;
    const read = path === 'library' && queries.has(data.action);
    for (;;) {
      if (!currentRequest()) return {error:'stale'};
      if (read && original !== account) return {error:'account'};
      let result;
      if(path!=='state')requests++;
      try{result=await sendRequest(path,data);}
      finally{if(path!=='state')requests--;}
      if (!read || !['busy','checking'].includes(result?.error) || Date.now() >= until) return result;
      // The preceding read still owns the single reader, or its profile image is not ready.
      if (result.error === 'checking' && (result.side==='reader' || !features.checking)) return result;
      await new Promise(done => setTimeout(done, 240));
    }
  }
  async function sendRequest(path, data) {
    if (path === 'library' || path === 'profiles' || path === 'sleep') data = { ...data, scope: account };
    if (demo) return demo.request(path, data);
    const response = await fetch('http://127.0.0.1:17832/' + path, {
      method: 'POST', credentials: 'omit', redirect: 'error',
      headers: { 'Content-Type': 'application/json', 'X-Edge-Key': key },
      body: JSON.stringify(data), signal: AbortSignal.timeout(path === 'surface' ? 15000 : path === 'library' ? 43500 : path === 'lyrics' ? 10000 :
        path === 'state' ? 1400 : path==='command' && data.action==='queue' ? 7300 : path === 'command' && ['next','previous'].includes(data.action) ? 11500 :
        path === 'command' && data.action==='seek' ? 5200 : path==='command' && data.action==='playPause' ? 42500 : 3200)
    });
    if (!response.ok) {
      const failure = await response.json().catch(() => ({}));
      throw new Error(failure.error || (response.status === 409 ? 'stale' : 'offline'));
    }
    return response.json();
  }

  // Use the documented Qt plugin properties/signals when the browser helper
  // is disconnected. No installation paths or vendor wrapper files needed.
  function bindMedia() {
    try{attachMedia();}catch{ /* Optional iCUE provider can be initializing while Chrome is ready. */ }
  }
  function attachMedia() {
    const api = window.plugins?.Mediadataprovider;
    if (!api || media === api || demo) return;
    media = api;
    const fields = ['songName', 'artist', 'album', 'thumbnail', 'isPlaying'];
    const values = {};
    const requests = new Map();
    let sequence = 0;
    function display() {
      if (api !== media) return;
      windowsState = values.songName ? {
        id: values.songName, title: values.songName, artist: values.artist || values.album || 'Windows 미디어',
        art: values.thumbnail || '', playing: values.isPlaying, queue: [],
        capabilities: Object.keys(basic).filter(a => typeof api[basic[a]] === 'function')
      } : null;
      if (!remote) render();
    }
    api.asyncResponse?.connect((id, value) => {
      const prop = requests.get(id);
      if (!prop) return;
      requests.delete(id);
      values[prop] = value;
      display();
    });
    function refresh() {
      requests.clear();
      for (const prop of fields) {
        const getter = 'get' + prop[0].toUpperCase() + prop.slice(1);
        if (api[prop] !== undefined) values[prop] = api[prop];
        else if (api.asyncResponse && typeof api[getter] === 'function') {
          requests.set(++sequence, prop);
          api[getter](sequence);
        }
      }
      display();
    }
    for (const prop of fields) api[prop + 'Changed']?.connect(refresh);
    refresh();
  }
  window.pluginMediadataproviderEvents = { onInitialized: bindMedia };
  window.icueEvents = { onICUEInitialized: bindMedia };

  function artwork(src) {
    if (src === artKey) return;
    artKey = src;
    const img = $('albumArt');
    const backdrop = $('backdrop');
    img.hidden = true;
    backdrop.style.backgroundImage = '';
    main.style.removeProperty('--image');
    document.documentElement.style.removeProperty('--accent');
    if (!src) return;
    img.onload = () => {
      img.hidden = false;
      const cover = 'url(' + JSON.stringify(img.src) + ')';
      backdrop.style.backgroundImage = cover;
      main.style.setProperty('--image', cover);
      try {
        const canvas = document.createElement('canvas');
        canvas.width = canvas.height = 12;
        const ctx = canvas.getContext('2d');
        ctx.drawImage(img, 0, 0, 12, 12);
        const data = ctx.getImageData(0, 0, 12, 12).data;
        const rgb = [0, 0, 0];
        let weight = 0;
        for (let i = 0; i < data.length; i += 4) {
          const color = data.subarray(i, i + 3);
          const chroma = Math.max(...color) - Math.min(...color);
          for (let k = 0; k < 3; k++) rgb[k] += color[k] * chroma;
          weight += chroma;
        }
        if (weight > 1200) {
          const high = Math.max(...rgb);
          const accent = rgb.map(c => Math.round(106 + 149 * c / high));
          document.documentElement.style.setProperty('--accent', 'rgb(' + accent.join(',') + ')');
        }
      } catch { /* A non-CORS cover can still be displayed. */ }
    };
    img.onerror = () => {
      if (img.hasAttribute('crossorigin')) {
        img.removeAttribute('crossorigin');
        img.src = src;
      } else img.hidden = true;
    };
    if (src.startsWith('https:')) img.crossOrigin = 'anonymous';
    else img.removeAttribute('crossorigin');
    img.src = src;
  }

  function element(type, name, text) {
    const el = document.createElement(type);
    el.className = name;
    if (text) el.textContent = text;
    return el;
  }
  function note(parent, text, button, handler) {
    const div = element('div', 'note', text);
    if (button) {
      const btn = element('button', '', button);
      btn.onclick = handler;
      div.append(btn);
    }
    parent.replaceChildren(div);
  }

  function showQueue() {
    const items = includePlayed ? [...(current.history || []), ...current.queue] : current.queue;
    const total=Math.max(items.length,(includePlayed?current.queueTotal:current.upcomingTotal)||0);
    const supported=!!current.capabilities?.includes('queue');
    const signature = JSON.stringify([includePlayed,total,includePlayed && current.playing,items,queuePending,supported]);
    if (signature === queueKey) return;
    queueKey = signature;
    $('count').dataset.short = total>items.length ? items.length+'/'+total : items.length ? items.length+'곡' : '';
    $('count').textContent = total>items.length ? items.length+'곡 · 전체 '+total+'곡' : items.length ? items.length+'곡' : '';
    if (!items.length) return note($('items'), '다음 곡이 없습니다');
    $('items').replaceChildren(...items.map(item => {
      const button = element('button', 'item');
      if(item.art){
        const cover = element('img', '');
        cover.alt = '';
        cover.loading = 'lazy';
        cover.onerror = () => cover.remove();
        cover.src = item.art;
        button.append(cover);
      }
      const info = element('span', 'queueInfo');
      info.append(element('strong', '', item.title));
      if(item.artist)info.append(element('small', '', item.artist));
      button.append(info);
      if(item.current){
        button.setAttribute('aria-current','true');
        button.append(element('span','queueNow',current.playing?'재생 중':'현재 곡'));
      }
      const unavailable=!item.current && (item.disabled || !supported);
      const choosing=!item.current && queuePending===item.id;
      if(choosing || unavailable){
        const message=choosing?'선택 중…':'선택 불가';
        button.append(element('span','queueStatus',message));
        if(choosing)button.setAttribute('aria-busy','true');
        if(unavailable)info.append(element('small','queueHint','YouTube Music에서 직접 선택'));
      }else if(item.duration>0)button.append(element('time','queueLength',clock(item.duration)));
      button.disabled = !!(item.current || unavailable || queuePending);
      button.onclick = async()=>{
        if(queuePending || unavailable || item.current)return;
        queuePending=item.id;
        hidePlayHelp();
        showQueue();
        let selected=false;
        try{selected=await act('queue',item.id);}
        finally{
          queuePending=undefined;
          showQueue();
          if(selected && main.dataset.panel==='queue')centerQueue();
        }
      };
      return button;
    }));
  }

  function sizeLyrics(expand) {
    const button=$('expandLyrics');
    if(main.classList.contains('readingLyrics')===expand)return;
    const pane=$('lines');
    const fraction=pane.scrollTop/Math.max(1,pane.scrollHeight-pane.clientHeight);
    main.classList.toggle('readingLyrics',expand);
    button.setAttribute('aria-pressed',String(expand));
    button.setAttribute('aria-label',expand?'가사 기본 크기로':'가사 크게 보기');
    button.querySelector('span').textContent=expand?'기본 크기':'크게';
    button.querySelector('use').setAttribute('href',expand?'#i-shrink':'#i-expand');
    if(lines.length)followLyrics();
    else pane.scrollTop=fraction*Math.max(0,pane.scrollHeight-pane.clientHeight);
  }
  function followLyrics(){
    clearTimeout(resumeTimer);
    manualUntil=0;
    $('followLine').hidden=true;
    centerLine();
  }
  $('followLine').onclick=followLyrics;
  $('expandLyrics').onclick=()=>sizeLyrics(!main.classList.contains('readingLyrics'));
  $('musicNav').addEventListener('click',()=>sizeLyrics(false),true);
  document.addEventListener('keydown',event=>{
    if(event.key==='Escape' && !$('collectionDialog').open && $('status').hidden)sizeLyrics(false);
  });
  function centerLine() {
    if (Date.now() < manualUntil) return;
    const row = $('lines').children[active];
    if (active<0 && lines.length) {
      movingUntil=Date.now()+800;
      $('lines').scrollTop=0;
      return;
    }
    if (!row || !$('lines').clientHeight) return;
    movingUntil = Date.now() + 1000;
    $('lines').scrollTo({
      top: row.offsetTop - ($('lines').clientHeight - row.offsetHeight) / 2,
      behavior: matchMedia('(prefers-reduced-motion: reduce)').matches ? 'instant' : 'smooth'
    });
  }

  function holdLines() {
    if(!lines.length)return;
    const now = Date.now();
    if (now >= manualUntil && now < movingUntil) $('lines').scrollTo({ top: $('lines').scrollTop, behavior: 'instant' });
    movingUntil = 0;
    manualUntil = now + 5000;
    clearTimeout(resumeTimer);
    $('followLine').hidden=active<0;
    resumeTimer = setTimeout(followLyrics, 5010);
  }
  for (const event of ['wheel','touchmove','keydown']) {
    $('lines').addEventListener(event, holdLines, { passive: true });
  }
  $('lines').addEventListener('scroll', () => {
    if (Date.now() >= movingUntil && lines.length) holdLines();
  }, { passive: true });

  async function consent(value) {
    if (savingConsent) return;
    const capturedScope=account;
    savingConsent = true;
    if (!value) {
      localOff = true;
      allowLyrics = false;
      loadLyrics();
    }
    const result = await request('profiles', { action: 'preferences', allowLyrics: value }).catch(() => null);
    savingConsent = false;
    if (account!==capturedScope)return;
    if (result?.allowLyrics === value) {
      localOff = false;
      allowLyrics = value;
    } else {
      localOff = true;
      allowLyrics = false;
      toast(result?.error==='checking' ? '계정 확인이 끝난 뒤 가사 설정을 다시 선택해 주세요.' :
        '가사 설정을 저장하지 못했어요. 연결을 확인해 주세요.');
    }
    loadLyrics();
  }

  function missingLyrics(parent) {
    sizeLyrics(false);
    $('expandLyrics').hidden=true;
    note(parent,'가사를 찾지 못했어요','다시 찾기',()=>loadLyrics(true));
    const open=element('button','openLyrics','YouTube Music에서 가사 보기');
    open.onclick=()=>albums.showMusic({view:'music'});
    parent.firstChild.append(open);
  }
  async function loadLyrics(retry=false) {
    waitingForTime = false;
    provisional=false;
    const version = ++lyricVersion;
    const parent = $('lines');
    if (!remote || !allowLyrics)sizeLyrics(false);
    $('expandLyrics').hidden=!main.classList.contains('readingLyrics');
    $('followLine').hidden=true;
    clearTimeout(resumeTimer);
    manualUntil = 0;
    movingUntil = Date.now() + 800;
    parent.scrollTop = 0;
    lines = [];
    active = -1;
    parent.setAttribute('aria-busy','false');
    $('disable').hidden = !allowLyrics || !!demo;
    if (!remote && (!libraryAvailable || account==='out')) return note(parent, 'Chrome에서 YouTube Music을 연결하면\n가사를 볼 수 있어요.');
    if (!allowLyrics) {
      note(parent,'가사를 찾기 위해 곡 제목, 가수, 앨범 이름과 곡 길이를 LRCLIB에 보냅니다. 이 PC에서 끌 때까지 기억합니다.', '가사 켜기', () => consent(true));
      parent.firstChild.classList.add('lyricsConsent');
      return;
    }
    if (!remote) return note(parent, '곡을 재생하면 여기에 가사가 표시됩니다.');
    parent.setAttribute('aria-busy','true');
    note(parent, '가사를 찾는 중…');
    if (remote.timingPending || (!retry && !remote.duration && Date.now()-trackReadAt<3000)) {
      waitingForTime = true; return;
    }
    provisional=!remote.duration;
    try {
      const data = await request('lyrics', { id: remote.id, ...(retry?{retry:true}:{}) });
      if (version !== lyricVersion) return;
      lines = data.lines;
      $('expandLyrics').hidden=!(lines.length || data.plain);
      if (lines.length) {
        parent.replaceChildren(...lines.map(({text})=>element('div','line',text)));
        tick();
      } else if (data.plain) {
        parent.replaceChildren(element('div','plain',data.plain));
        if (data.catalog) {
          const versionNote = element('div','lyricVersion','다른 버전일 수 있어요 · 박자 없음');
          versionNote.append(element('small','lyricSource',data.catalog.title+' · '+data.catalog.artist));
          parent.prepend(versionNote);
        }
      } else missingLyrics(parent);
    } catch {
      if (version === lyricVersion) missingLyrics(parent);
    } finally {
      if (version === lyricVersion) parent.setAttribute('aria-busy','false');
    }
  }

  function clock(value) {
    const sec = Math.floor(value || 0);
    return Math.floor(sec / 60) + ':' + String(sec % 60).padStart(2, '0');
  }
  function fill(range) {
    range.style.setProperty('--fill', range.valueAsNumber / Number(range.max) * 100 + '%');
  }
  function tick() {
    if (!current || holding) return;
    const elapsed = current.playing && current.sampled ? Math.max(0, Date.now() - current.sampled) / 1000 : 0;
    const time = Math.min(current.duration || 0, (current.position || 0) + elapsed);
    if (dragging !== 'seek') {
      $('seek').value = time;
      fill($('seek'));
      $('position').textContent = current.duration ? clock(time) : '–:––';
    }
    if (current.duration && lines.length) {
      const index = lines.findLastIndex(line => line.at <= time);
      if (index === active) return;
      $('lines').children[active]?.classList.remove('current');
      active = index;
      $('lines').children[index]?.classList.add('current');
      centerLine();
    }
  }

  let preparation;
  async function prepare(payload,item,cover) {
    if (preparation) return {error:'busy'};
    const selected = preparation = {title:item.title, art:cover.src, scope:account};
    clearTimeout(toastTimeout);
    $('toast').hidden = true;
    $('preparingTitle').textContent = item.title;
    $('preparingCover').replaceChildren(cover);
    $('preparing').hidden = false;
    render();
    try {
      const result = await request('library',payload);
      if (result.ok) {
        // Library success already confirms playhead movement in the worker.
        hidePlayHelp();
        // The worker may acknowledge playback before the bridge receives its next sample.
        const end = Date.now()+2400;
        do {
          await sync();
          if (preparation !== selected || (remote && (!result.started || result.started === remote.id))) break;
          await new Promise(done=>setTimeout(done,120));
        } while (Date.now()<end);
      }
      return result;
    } finally {
      if (preparation === selected) stopPreparing();
      render();
    }
  }
  function stopPreparing() {
    preparation = null;
    $('preparing').hidden = true;
    $('preparingCover').replaceChildren();
    $('preparingTitle').textContent = '';
  }
  function render() {
    current = features.reloadNeeded ? empty : remote ? projected(remote) : windowsState || empty;
    const s = current;
    const titleKey = JSON.stringify([!!remote, libraryAvailable, s.id, s.title, s.artist, account]);
    const changed=titleKey!==trackKey;
    if(changed)trackReadAt=Date.now();
    const timed=remote && !remote.timingPending && remote.duration>0;
    if (changed || (waitingForTime && remote && !remote.timingPending && (timed || Date.now()-trackReadAt>=3000)) ||
        (provisional && timed)) {
      trackKey = titleKey;
      if(changed)dragging = null;
      loadLyrics();
    }
    if (pendingView && (!remote || (remote.id !== pendingView.id && navigationCount <= 1) || Date.now() > pendingView.until)) {
      pendingView = null;
    }
    const display = preparation || pendingView?.item || s;
    $('transition').hidden = !pendingView;
    if ($('song').textContent !== display.title) $('song').textContent = display.title;
    $('artist').textContent = features.reloadNeeded ? 'YouTube Music' : preparation ? '재생 준비 중' : !s.id && libraryAvailable ? '재생할 음악을 선택하세요' : display.artist || display.album || '';
    source.textContent = remote || (libraryAvailable && !windowsState) ? 'YouTube Music' : windowsState ? 'Windows 미디어' : '연결 안내';
    main.classList.toggle('playing', !!s.playing);
    const can = action => s.capabilities.includes(action);
    for (const button of actions) {
      const a = button.dataset.action;
      button.disabled = !can(a);
      if (['shuffle', 'like', 'repeat'].includes(a)) {
        const selected = a === 'like' ? s.liked : a === 'shuffle' ? s.shuffle : ['one', 'all'].includes(s.repeat);
        button.setAttribute('aria-pressed', String(!!selected));
        button.classList.toggle('one', s.repeat === 'one' && a === 'repeat');
      }
    }
    const play = main.querySelector('.play');
    play.setAttribute('aria-label', s.playing ? '일시정지' : '재생');
    play.querySelector('use').setAttribute('href', s.playing ? '#i-pause' : '#i-play');
    $('seek').disabled = !can('seek');
    $('seek').max = s.duration || 1;
    $('duration').textContent = s.duration ? clock(s.duration) : '–:––';
    $('volume').disabled = $('mute').disabled = !can('volume');
    if (dragging !== 'volume') {
      $('volume').value = s.volume || 0;
      fill($('volume'));
    }
    $('mute').setAttribute('aria-pressed', String(s.volume === 0));
    artwork(display.art || '');
    showQueue();
    const visibleSong = preparation ? { ...s, id:'preparing', title:preparation.title, artist:'재생 준비 중' } : s;
    albums.update(visibleSong, can('playPause'), connected && libraryAvailable, remote, preferences, account, canOpen, features);
    const recent=preferences?.recent || features.covers?.recent;
    recentItem=recent && !visibleSong.id && !features.reloadNeeded && !preparation && albums.recent(recent);
    resumeList.hidden=!recentItem;
    if(recentItem){
      const box=main.classList.contains('wideMusic')?main.querySelector('.meta'):$('home');
      if(resumeList.parentNode!==box)box.prepend(resumeList);
      const label=recentItem.title+' 이어 듣기';
      if(resumeList.querySelector('span').textContent!==label)resumeList.querySelector('span').textContent=label;
    }else resumeList.querySelector('span').textContent='';
    tick();
  }

  // Reconcile each tap against subsequent player samples, never a pre-click response.
  const fields = { playPause: 'playing', like: 'liked', shuffle: 'shuffle', repeat: 'repeat' };
  const optimistic = new Map();
  const nextValue = (field, old) => field === 'repeat' ? ({ off: 'all', all: 'one', one: 'off' }[old] || 'off') : !old;
  function projected(state) {
    const view = { ...state };
    for (const [field, plan] of optimistic) {
      if (state.id !== plan.id || (plan.sent && state[field] === plan.value)) {
        optimistic.delete(field);
      } else if (Date.now() >= plan.deadline) {
        if (field === 'playing' && plan.value && plan.sent) {
          // A click acknowledgement is not playback. Restore the actual button
          // on schedule but allow a slow start to settle before offering help.
          const checkAt = plan.checkAt + (state.timingPending ? 4000 : 0);
          if ((state.sampled || Date.now()) < checkAt) continue;
          showPlayHelp();
        } else toast('변경을 확인하지 못해 원래 상태로 돌아왔어요.');
        optimistic.delete(field);
      } else {
        view[field] = plan.value;
        if (field === 'playing' && !plan.value) view.position = plan.position;
      }
    }
    return view;
  }
  const commandErrors = { login: 'YouTube Music에 로그인해 주세요.', checking: '계정을 확인하고 있어요.', stale: '곡이 바뀌어 요청을 취소했어요.', busy: '다른 명령을 처리 중이에요.',
    timeout: '재생 명령 응답이 늦어요.', disabled: '이 곡에서는 지원하지 않는 동작입니다.',
    rejected: 'YouTube Music에서 명령을 실행하지 못했어요.', offline: '음악 플레이어 연결을 확인하세요.' };
  let received = 0, disconnectedAt = 0, transient = false, switchingUntil = 0;
  // Preserve the loaded view during a short gap. The old queue and clock
  // are display-only. No tap against them can be replayed on reconnect.
  let holding=false;
  const playbackControls=main.querySelectorAll('[data-action],.timeline,.sound,#items,#miniToggle,#shelfBody,#home,#resumeList,#moreNow');
  function holdPlayer(value){
    if(holding===value)return;
    holding=value;
    if(holding)dragging=null;
    for(const control of playbackControls)control.inert=value;
  }
  async function sync() {
    const serial = ++received;
    const suspended=embedded && document.hidden;
    let response;
    try {
      response = await request('state', {...widgetReport(),heartbeat:suspended});
    } catch { /* Keep the last good view during short network interruptions. */ }
    if (serial !== received || suspended || (embedded && document.hidden)) return;
    transient = !response || (libraryAvailable && !response.library && !response.noTab);
    if (transient) {
      disconnectedAt ||= Date.now();
      if (Date.now() - disconnectedAt < 5000 && connected) {
        holdPlayer(true);
        $('reconnecting').hidden = false;
        return;
      }
    } else disconnectedAt = 0;
    const recovering=response?.recovery==='pending';
    $('reconnecting').hidden=!recovering;
    holdPlayer(recovering);
    if(recovering && !(account && response.scope && account!==response.scope)){
      if(guide)hidePlayHelp();
      recoveryCard.hidden=true;
      $('toast').hidden=true;
      return;
    }
    const update=['failed','legacy','unreturned'].includes(response?.recovery);
    if(response && !update && (response.library || response.surface))recoveryCard.hidden=true;
    if(update && !response?.state?.playing)response.reloadNeeded=true;
    main.classList.toggle('needsAttention',!!response?.reloadNeeded);
    const attention=update?'연결 방법 보기':response?.screenChecked?audibleHint:'YouTube Music 화면을 확인해 주세요';
    if (response?.reloadNeeded) {
      if(!features.reloadNeeded){pendingView=null;stopPreparing();}
      if(update && (!recoveryCard.hidden || response.recovery!=='legacy'))explainUpdate(response.recovery);
      else if(recoveryCard.hidden && (!guide?.sticky || playHelp.textContent!==attention))
        showPlayHelp(attention,update?()=>explainUpdate(response.recovery):undefined,true);
    } else if(guide?.sticky || response?.noTab || (guide?.open ?
      (response?.scope!==guide.account || (response?.state?.playing && response.state.id!==guide.id)) :
      response?.state?.playing))hidePlayHelp();
    // Keep the controls tappable during the brief empty sample between tracks.
    if (response?.reloadNeeded || response?.state || !response?.library || Date.now() >= switchingUntil) remote = response?.state || null;
    libraryAvailable = response?.library === true;
    playlistAvailable = response?.playlists === true || !!demo;
    connected = !!response;
    features = { attention, directLaunch:!!response?.directLaunch,touchRequired:!!response?.touchRequired, bridgeVersion:response?.bridgeVersion, audibleReload:!!response?.audibleReload, audibleHint, reloadNeeded:!!response?.reloadNeeded, readOnly:!!response?.readOnly, playerGuard:!!response?.playerGuard, covers:response?.covers,diagnostics:response?.diagnostics,surface:!!response?.surface,displayed:!!response?.displayed,cacheAware:!!response?.cacheAware, workerVersion:response?.workerVersion, discover: !!response?.discover, checking: !!response?.checking, sleep: response?.sleep };
    if (account !== (response?.scope || '')) {
      clearTimeout(toastTimeout);
      $('toast').hidden = true;
      $('toast').textContent = '';
    }
    const notice = response?.sleepNotice;
    if (notice && sleepReasons[notice.reason] && timerNotice !== notice.at + '/' + notice.id) {
      timerNotice = notice.at + '/' + notice.id;
      toast(sleepReasons[notice.reason]);
    }
    preferences = response?.preferences;
    account = response?.scope || '';
    if (preparation) {
      const navigating = [preparation.scope,account].every(id=>id==='temporary'||id.startsWith('temp-'));
      if (response?.noTab || (preparation.scope!==account && !navigating)) stopPreparing();
    }
    canOpen = !!response?.canOpen;
    if (!demo && account!==lastLyricsScope) {
      sizeLyrics(false);
      lastLyricsScope=account;
      allowLyrics=false;
      localOff=false;
      trackKey=null;
    }
    if (response?.preferences && !demo && !savingConsent && !localOff && allowLyrics !== response.preferences.allowLyrics) {
      allowLyrics = response.preferences.allowLyrics === true;
      trackKey = null;
    }
    if (!remote) optimistic.clear();
    render();
    if(resuming){
      resuming=false;
      document.body.style.visibility='';
      document.body.inert=false;
      $('reconnecting').style.visibility='';
      layout();
      if(main.dataset.panel==='queue')centerQueue();
      if(response?.library)albums.resumeShelf();
    }
    checkWidgetUpdate(response);
  }

  let commandTail = Promise.resolve(), navigationCount = 0;
  async function act(action, value) {
    if (holding || !current?.capabilities.includes(action)) return;
    if (!remote) {
      if (media && basic[action]) media[basic[action]]();
      return;
    }
    const original = remote.id, field = fields[action], navigate = ['next','previous'].includes(action);
    let plan;
    if (field) {
      plan = { id: original, value: nextValue(field, current[field]), position: $('seek').valueAsNumber,
        deadline: Date.now() + (action==='playPause' && features.touchRequired && !current.playing ? 41500:6000), sent: false };
      optimistic.set(field, plan);
      render();
    }
    let view;
    if (navigate) {
      navigationCount++;
      switchingUntil = Date.now() + 1700;
      const prediction = action === 'next' ? remote.queue || [] : (remote.history || []).filter(row => !row.current).reverse();
      const step = pendingView?.action === action && pendingView.id === original ? pendingView.step + 1 : 0;
      view = pendingView = { action, step, id: original, item: prediction[step], until: Date.now() + 3200 };
      clearTimeout(viewTimeout);
      viewTimeout = setTimeout(() => { pendingView = null; render(); }, 3250);
      render();
    }
    async function execute() {
      try {
        if(holding){
          if(plan && optimistic.get(field)===plan)optimistic.delete(field);
          if(navigate && pendingView===view)pendingView=null;
          return;
        }
        if (!navigate && original !== remote?.id) throw new Error('stale');
        const id = navigate ? remote?.id || original : original;
        const result = await request('command', { id, action, value });
        if (!result.ok) throw new Error(result.error || 'rejected');
        if (plan) {
          plan.sent = true;
          plan.deadline = Date.now() + 2600;
          if (field === 'playing' && plan.value) plan.checkAt = Date.now() + 6000;
        }
        await sync();
        if(action==='queue')return true;
        if (navigate && navigationCount > 1) {
          const end = Date.now() + 1150;
          while ((!remote || remote.id === id) && Date.now() < end) {
            await new Promise(resolve => setTimeout(resolve, 115));
            await sync();
          }
        }
      } catch (error) {
        if (navigate && pendingView === view) { pendingView = null; render(); }
        if (plan && optimistic.get(field) === plan) {
          optimistic.delete(field);
          render();
          if (field === 'playing' && plan.value && remote?.id === original && !remote.playing &&
              ['rejected','paused'].includes(error.message)) return showPlayHelp();
        }
        if(action==='queue'){
          if(error.message==='stale' || error.message==='disabled')
            return toast('대기열이 바뀌었어요. 곡을 다시 선택해 주세요.',5000);
          if(error.message==='busy')return toast(commandErrors.busy);
          return showPlayHelp('YouTube Music을 열어 대기열에서 곡을 선택해 주세요',()=>albums.showMusic({view:'music'}));
        }
        if (action==='seek' && (error.message==='rejected' || error.message==='timeout' || error.name==='TimeoutError'))
          return toast('재생 위치를 확인하지 못했어요. 잠시 후 다시 이동해 주세요.',5500);
        toast(commandErrors[error.name === 'TimeoutError' ? 'timeout' : error.message] || commandErrors.offline);
      } finally {
        if (navigate) {
          navigationCount--;
          if (!navigationCount) render();
        }
      }
    }
    commandTail = commandTail.then(execute, execute);
    return commandTail;
  }

  for (const el of document.querySelectorAll('svg:not([width])')) el.setAttribute('viewBox', '0 0 24 24');
  for (const button of actions) button.onclick = () => act(button.dataset.action);
  for (const range of [$('seek'), $('volume')]) {
    range.oninput = () => {
      dragging = range.id;
      fill(range);
      if (range === $('seek')) $('position').textContent = clock(range.valueAsNumber);
    };
    range.onchange = async () => {
      if (dragging === range.id) await act(range.id, range.valueAsNumber);
      dragging = null;
    };
    range.onpointercancel = range.onblur = () => { dragging = null; };
  }
  $('mute').onclick = () => {
    if (current.volume) previousVolume = current.volume;
    act('volume', current.volume ? 0 : previousVolume);
  };
  $('words').onclick = () => setPanel(main.dataset.panel === 'lyrics' ? 'cover' : 'lyrics');
  $('list').onclick = () => {
    if(main.classList.contains('triple')){
      includePlayed=false;
      $('upcoming').setAttribute('aria-pressed','true');
      setPanel('queue');showQueue();$('items').scrollTop=0;
    }else setPanel(main.dataset.panel === 'queue' ? 'cover' : 'queue');
  };
  function centerQueue(){
    const list=$('items');
    list.scrollTop=0;
    if(!includePlayed)return;
    const row=list.querySelector('[aria-current=true]');
    if(!row)return;
    let top=row;
    const room=(list.clientHeight-row.offsetHeight)/2;
    while(top.previousElementSibling && row.offsetTop-top.previousElementSibling.offsetTop<=room+1)
      top=top.previousElementSibling;
    list.scrollTop=Math.max(0,top.getBoundingClientRect().top-list.getBoundingClientRect().top);
  }
  for (const button of [$('upcoming'), $('playlist')]) {
    button.onclick = () => {
      includePlayed = button === $('playlist');
      if(main.classList.contains('triple'))setPanel('queue');
      $('playlist').setAttribute('aria-pressed', String(includePlayed));
      $('upcoming').setAttribute('aria-pressed', String(!includePlayed));
      showQueue();
      centerQueue();
    };
  }
  $('disable').onclick = () => consent(false);
  $('source').onclick = () => {
    $('diagnosticText').hidden=true;$('focusMusic').hidden=!libraryAvailable;
    $('report').textContent = demo ? '미리보기 · 예시 음악과 가사' :
      [widgetHost==='webview2' ? 'WebView2 위젯 '+widgetVersion : media ? 'iCUE 미디어 연결됨' : 'iCUE 미디어 대기 중',
        connected ? 'PC 연결 프로그램 실행 중' : 'PC 연결 프로그램을 실행하세요.',
        features.reloadNeeded?features.attention:
          features.readOnly?'YouTube Music 재생 탭이 백그라운드에 있어요.':account==='out'?'YouTube Music에 로그인하세요.':libraryAvailable?'YouTube Music 연결됨':'Chrome에서 YouTube Music을 열고 확장을 켜 주세요.',
        features.workerVersion?'Chrome 확장 '+features.workerVersion+(features.surface?'':' · 새 버전 적용 필요'):
          playlistAvailable?'음악 탭 연결됨':'확장 연결 대기 중'].join('\n');
    $('status').hidden = false;
  };
  $('focusMusic').onclick=()=>{$('status').hidden=true;$('launchMusic').click();};
  $('copyStatus').onclick=async()=>{
    // A user can open diagnostics before the next regular poll.
    const latest=await request('state').catch(()=>null) || features;
    if($('status').hidden)return;
    const version=/^\d+\.\d+\.\d+$/.test(latest.workerVersion)?latest.workerVersion:'offline';
    const bridge=/^\d+\.\d+\.\d+$/.test(latest.bridgeVersion)?latest.bridgeVersion:'이전 버전';
    const lines=['Edge Music '+widgetVersion,'Bridge '+(connected?bridge:'offline'),'Extension '+version];
    const allowed=new Set(['lyrics','surface','queue','seek','find','focus','home','lists','albums','tracks','launch','add','remove','top','bottom','create','delete',
      'rename','playSong','startList','play','playPause','next','previous','shuffle','like','repeat','suggest','artist','keep','unkeep','related','history','queueNext','queueLast','dislike']);
    for(const [key,value] of Object.entries(latest.diagnostics||{})){
      if(!allowed.has(key)||!/^(?:(?:reader|player)_)?[a-zA-Z]{2,20}$/.test(value))continue;
      const stage=latest.diagnostics[key+'Stage'];
      const valid=typeof stage==='string' && stage.startsWith(key+'_') &&
        /^(?:account|preflight|reader|source|track|menu|button|form|dialog|title|privacy|submit|option|confirm|verify)$/.test(stage.slice(key.length+1));
      lines.push(key+' '+value+(valid?' '+stage:''));
    }
    if(latest.reloadNeeded)lines.push('player reload');
    const text=lines.join('\n');
    const area=$('diagnosticText');
    area.hidden=false;area.value=text;area.focus();area.select();
  };
  $('dismiss').onclick = () => { $('status').hidden = true; };
  const albums = window.createAlbumBrowser({ $, request, sync, act, note, element, toast, prepare, showPlayHelp, setPanel });
  // Reload only the installed *widget* document. The player tab is separate.
  // A stale cache, blocked navigation or unavailable storage must never loop.
  const installed=embedded && location.protocol==='file:' &&
    /\/html_widgets\/com\/playzzin\/edgemusic\/index\.html$/i.test(location.pathname);
  let candidate='',candidateAt=0,attempted='';
  function checkWidgetUpdate(response){
    if(!installed || document.hidden)return;
    const target=response?.widgetTarget;
    if(!/^\d{1,3}\.\d{1,3}\.\d{1,3}$/.test(target) || target!==response.bridgeVersion ||
       response.recovery || response.reloadNeeded || response.displayed || response.diagnostics?.screen?.hold){
      candidate='';return;
    }
    if(target===widgetVersion || attempted===target)return;
    const actual=widgetVersion.split('.');
    const change=target.split('.').map((n,i)=>Number(n)-Number(actual[i])).find(n=>n!==0);
    if(!(change>0))return;
    const time=Date.now();
    if(candidate!==target){candidate=target;candidateAt=time;return;}
    if(time-candidateAt<2000 || time-lastInput<6500 || fingers.size || dragging || savingConsent ||
       requests || optimistic.size || preparation || navigationCount || queuePending || pendingView ||
       manualUntil>time || guide || !$('status').hidden || $('collectionDialog').open ||
       main.classList.contains('readingLyrics') || !albums.idleForUpdate())return;
    attempted=target;
    try{
      const marker='edge-music.widget-update';
      if(sessionStorage.getItem(marker)===target)return;
      if(main.dataset.panel==='queue')sessionStorage.setItem(marker+'-queue',target+(includePlayed?'/all':'/next'));
      else sessionStorage.removeItem(marker+'-queue');
      sessionStorage.setItem(marker,target);
      if(sessionStorage.getItem(marker)===target)location.reload();
    }catch{ /* Keep the working document until the host creates a new one. */ }
  }
  addEventListener('resize', layout);
  addEventListener('resize',()=>{if(innerWidth && innerHeight && !(embedded && document.hidden))albums.resize();});
  layout();
  bindMedia();
  render();
  setInterval(()=>{if(!(embedded && document.hidden))tick();}, 240);
  let pollTimer,pollCycle=0;
  async function poll() {
    const cycle=++pollCycle;
    clearTimeout(pollTimer);
    try {
      if(!(embedded && document.hidden))bindMedia();
      await sync();
    } catch {
      // A transient host exception during iCUE startup cannot end polling.
      // Only resample state. Never replay the last user action.
      transient = true;
    } finally {
      if (cycle===pollCycle && (!demo || connected))
        pollTimer=setTimeout(poll, embedded && document.hidden?2000:transient?600:optimistic.size || navigationCount?160:650);
    }
  }
  if(embedded){
    if(installed)try{
      const name='edge-music.widget-update-queue',choice=sessionStorage.getItem(name);
      sessionStorage.removeItem(name);
      if(choice===widgetVersion+'/next'||choice===widgetVersion+'/all'){
        includePlayed=choice.endsWith('/all');
        setPanel('queue');
        $('upcoming').setAttribute('aria-pressed',String(!includePlayed));
        showQueue();
      }
    }catch{ /* Standalone hosts can restrict file storage. */ }
    for(const event of ['pointerdown','pointerup','pointercancel','keydown','input','click','wheel']){
      addEventListener(event,e=>{
        if(!e.isTrusted)return;
        if(event==='pointerdown')fingers.add(e.pointerId);
        if(event==='pointerup'||event==='pointercancel')fingers.delete(e.pointerId);
        lastInput=Date.now();
      },{capture:true,passive:true});
    }
    const wake=()=>{
      lastInput=Date.now();
      if(document.hidden){
        dragging=null;
        fingers.clear();
        resuming=true;
        document.body.inert=true;
        document.body.style.visibility='hidden';
        $('reconnecting').style.visibility='visible';
        $('reconnecting').hidden=false;
      }
      void poll();
    };
    document.addEventListener('visibilitychange',wake);
    document.addEventListener('resume',wake);
    addEventListener('pageshow',e=>{if(e.persisted)wake();});
  }
  void poll();
})();
