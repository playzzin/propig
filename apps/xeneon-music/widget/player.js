(() => {
  const $ = id => document.getElementById(id);
  const main = $('player');
  const source = $('source').querySelector('span');
  const demo = window.edgeDemo;
  const key = '__WIDGET_KEY__';
  const actions = [...document.querySelectorAll('[data-action]')];
  const basic = { playPause: 'triggerPlayPause', next: 'triggerNextTrack', previous: 'triggerPreviousTrack' };
  let media, windowsState, remote, current;
  let connected = false;
  let libraryAvailable = false;
  let playlistAvailable = false;
  let queueKey, trackKey, artKey, toastTimeout, dragging, previousVolume = .7;
  let includePlayed = false;
  let allowLyrics = !!demo;
  let lyricVersion = 0;
  let lines = [], active = -1;
  const empty = { title: 'Edge Music', artist: '음악을 재생해 주세요', queue: [], capabilities: [] };

  function layout() {
    const ratio = innerWidth / innerHeight;
    // The S and L landscape aspect ratios are almost identical. Preview
    // viewports in the iCUE editor are scaled to roughly 37.5 percent.
    const size = ratio < .33 || ratio > 3 ? 'xl' : ratio < .65 ? 'l' :
      ratio < 1.53 ? 'm' : (innerWidth > 1150 || (innerWidth > 521 && innerWidth < 670 && ratio > 2.15)) ? 'l' : 's';
    const vertical = ratio < 1;
    const [w, h] = vertical ? [696, { m: 840, l: 1688, xl: 2536 }[size]] :
      [{ s: 840, m: 840, l: 1688, xl: 2536 }[size], size === 's' ? 344 : 696];
    document.documentElement.style.fontSize = 10 * Math.min(innerWidth / w, innerHeight / h) + 'px';
    main.dataset.size = size;
    main.classList.toggle('vertical', vertical);
    if (size !== 'm' && main.dataset.panel === 'lyrics') setPanel('cover');
    centerLine();
  }

  function setPanel(panel) {
    main.dataset.panel = panel;
    $('words').setAttribute('aria-pressed', String(panel === 'lyrics'));
    $('list').setAttribute('aria-pressed', String(panel === 'queue'));
    centerLine();
  }
  function toast(message) {
    clearTimeout(toastTimeout);
    $('toast').textContent = message;
    $('toast').hidden = false;
    toastTimeout = setTimeout(() => { $('toast').hidden = true; }, 2500);
  }

  async function request(path, data = {}) {
    if (demo) return demo.request(path, data);
    const response = await fetch('http://127.0.0.1:17832/' + path, {
      method: 'POST', credentials: 'omit', redirect: 'error',
      headers: { 'Content-Type': 'application/json', 'X-Edge-Key': key },
      body: JSON.stringify(data), signal: AbortSignal.timeout(path === 'library' ? 31500 : path === 'lyrics' ? 10000 : 3200)
    });
    if (!response.ok) throw new Error('Unavailable');
    return response.json();
  }

  // Use the documented Qt plugin properties/signals when the browser helper
  // is disconnected. No installation paths or vendor wrapper files needed.
  function bindMedia() {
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
    main.style.removeProperty('--accent');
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
          main.style.setProperty('--accent', 'rgb(' + accent.join(',') + ')');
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
    const signature = JSON.stringify([includePlayed, items]);
    if (signature === queueKey) return;
    queueKey = signature;
    $('count').textContent = items.length ? String(items.length) : '';
    if (!items.length) return note($('items'), '다음 곡이 없습니다');
    $('items').replaceChildren(...items.map(item => {
      const button = element('button', 'item');
      const cover = element('img', '');
      cover.alt = '';
      cover.loading = 'lazy';
      cover.onerror = () => { cover.onerror = null; cover.src = 'icon.svg'; };
      cover.src = item.art || 'icon.svg';
      const info = element('span', '');
      info.append(element('strong', '', item.title), element('small', '', item.artist));
      button.append(cover, info);
      button.disabled = !!item.current;
      button.onclick = () => act('queue', item.id);
      return button;
    }));
  }

  function centerLine() {
    const row = $('lines').children[active];
    if (!row || !$('lines').clientHeight) return;
    $('lines').scrollTo({
      top: row.offsetTop - ($('lines').clientHeight - row.offsetHeight) / 2,
      behavior: matchMedia('(prefers-reduced-motion: reduce)').matches ? 'instant' : 'smooth'
    });
  }

  async function loadLyrics() {
    const version = ++lyricVersion;
    const parent = $('lines');
    parent.scrollTop = 0;
    lines = [];
    active = -1;
    $('disable').hidden = !allowLyrics || !!demo;
    if (!remote) return note(parent, 'Chrome에서 YouTube Music을 연결하면\n가사를 볼 수 있어요.');
    if (!allowLyrics) return note(parent, '이 위젯을 닫을 때까지 곡명, 가수, 앨범, 길이를\nLRCLIB에 보내 가사를 찾습니다.', '가사 켜기', () => {
      allowLyrics = true;
      loadLyrics();
    });
    note(parent, '가사를 찾는 중…');
    try {
      const data = await request('lyrics', { id: remote.id });
      if (version !== lyricVersion) return;
      lines = data.lines;
      if (lines.length) {
        parent.replaceChildren(...lines.map(({ text, at }) => {
          const row = element('button', 'line', text);
          row.onclick = () => act('seek', at);
          return row;
        }));
        tick();
      } else if (data.plain) parent.replaceChildren(element('div', 'plain', data.plain));
      else note(parent, '등록된 가사가 없습니다.');
    } catch {
      if (version === lyricVersion) note(parent, '가사를 불러오지 못했어요.', '다시 시도', loadLyrics);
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
    if (!current) return;
    const elapsed = current.playing && current.sampled ? Math.max(0, Date.now() - current.sampled) / 1000 : 0;
    const time = Math.min(current.duration || 0, (current.position || 0) + elapsed);
    if (dragging !== 'seek') {
      $('seek').value = time;
      fill($('seek'));
      $('position').textContent = current.duration ? clock(time) : '–:––';
    }
    if (lines.length) {
      const index = lines.findLastIndex(line => line.at <= time);
      if (index === active) return;
      $('lines').children[active]?.classList.remove('current');
      active = index;
      $('lines').children[index]?.classList.add('current');
      centerLine();
    }
  }

  function render() {
    current = remote || windowsState || empty;
    const s = current;
    const titleKey = JSON.stringify([!!remote, s.id, s.title, s.artist]);
    if (titleKey !== trackKey) {
      trackKey = titleKey;
      dragging = null;
      $('song').textContent = s.title;
      $('artist').textContent = s.artist || s.album || '';
      loadLyrics();
    }
    source.textContent = remote ? 'YouTube Music' : windowsState ? 'Windows 미디어' : '연결 안내';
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
    artwork(s.art || '');
    showQueue();
    albums.update(s, can('playPause'), connected && libraryAvailable, remote);
    tick();
  }

  let received = 0;
  async function sync() {
    const serial = ++received;
    try {
      const response = await request('state');
      if (serial !== received) return;
      remote = response.state;
      libraryAvailable = response.library === true;
      playlistAvailable = response.playlists === true || !!demo;
      connected = true;
    } catch {
      if (serial !== received) return;
      connected = false;
      remote = null;
    }
    render();
  }

  async function act(action, value) {
    if (!current?.capabilities.includes(action)) return;
    try {
      if (remote) {
        const result = await request('command', { id: remote.id, action, value });
        if (!result.ok) throw new Error('No confirmation');
        await sync();
      } else if (media && basic[action]) media[basic[action]]();
    } catch {
      toast('연결과 현재 곡을 확인해 주세요');
    }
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
  $('list').onclick = () => setPanel(main.dataset.panel === 'queue' ? 'cover' : 'queue');
  for (const button of [$('upcoming'), $('playlist')]) {
    button.onclick = () => {
      includePlayed = button === $('playlist');
      $('playlist').setAttribute('aria-pressed', String(includePlayed));
      $('upcoming').setAttribute('aria-pressed', String(!includePlayed));
      $('items').scrollTop = 0;
      showQueue();
    };
  }
  $('disable').onclick = () => { allowLyrics = false; loadLyrics(); };
  $('source').onclick = () => {
    $('report').textContent = demo ? '미리보기 · 예시 음악과 가사' :
      [media ? 'iCUE 미디어 연결됨' : 'iCUE 미디어 대기 중',
        connected ? 'PC 연결 프로그램 실행 중' : 'PC 연결 프로그램을 실행하세요.',
        remote ? 'YouTube Music 연결됨' : 'YouTube Music에서 곡을 재생하세요.',
        connected && playlistAvailable ? '앨범과 재생목록 연결됨' : connected && libraryAvailable ?
          'Chrome에서 Edge Music 확장과 음악 탭을 새로고침하세요.' : '내 앨범은 Chrome 확장 1.2 이상이 필요합니다.'].join('\n');
    $('status').hidden = false;
  };
  $('dismiss').onclick = () => { $('status').hidden = true; };
  const albums = window.createAlbumBrowser({ $, request, sync, act, note, element, toast });
  addEventListener('resize', layout);
  addEventListener('resize', albums.resize);
  layout();
  bindMedia();
  render();
  setInterval(tick, 240);
  (async function poll() {
    bindMedia();
    await sync();
    if (!demo || connected) setTimeout(poll, connected ? 900 : 3800);
  })();
})();
