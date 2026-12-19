// One read at a time. A late response cannot reopen a closed view or play a different song.
window.createAlbumBrowser = ({ $, request, sync, act, note, element, toast }) => {
  const panel = $('library'), body = $('shelfBody'), search = $('albumSearch');
  const sortLabels = ['보관함순', '앨범명순', '가수명순'];
  const errors = {
    offline: 'Chrome에서 YouTube Music을 열고\nEdge Music 확장 1.2 이상을 켜 주세요.',
    reload: 'Chrome에서 YouTube Music 탭을 새로고침해 주세요.',
    update: 'Chrome에서 Edge Music 확장을 새로고침한 뒤\nYouTube Music 탭도 새로고침해 주세요.',
    login: 'Chrome에서 YouTube Music 로그인 상태를 확인해 주세요.',
    unavailable: '보관함을 읽지 못했어요. Chrome에서 앨범이 보이는지 확인해 주세요.',
    busy: '다른 조회가 진행 중이에요. 잠시 후 다시 시도해 주세요.',
    timeout: '보관함 응답이 늦어지고 있어요.',
    stale: '목록이 변경되었어요. 앨범을 다시 불러와 주세요.',
    unplayable: '이 곡은 지금 재생할 수 없어요.',
    paused: '곡은 열렸어요. Chrome에서 재생을 한 번 눌러 주세요.',
    helper: 'PC 연결 프로그램과 Chrome 확장을 최신 버전으로 실행해 주세요.'
  };
  let albums = [], songs = [], selected, page = 0, sort = 0, epoch = 0;
  let mode = 'albums';
  const tools = window.createCollectionTools({ $, request, element, toast, errors, changed(action, id) {
    if (panel.hidden) { loadedAt = 0; return; }
    if (action === 'profile') { if (selected) tracks(); else grid(); return; }
    if (mode !== 'lists') return;
    if (action === 'rename' || action === 'delete' || action === 'create') {
      selected = null; search.value = ''; void reload();
    } else if (selected?.id === id) void reload();
  }});
  let loadedAt = 0, partial = false, busy = false, playing = false, online = false, onlySaved = false;
  const fold = s => s.normalize('NFKC').toLocaleLowerCase('ko').replace(/\s+/g, '');
  function capacity() {
    const size = $('player').dataset.size, vertical = $('player').classList.contains('vertical');
    const cols = (vertical ? { s: 2, m: 2, l: 2, xl: 2 } : { s: 3, m: 2, l: 4, xl: 6 })[size];
    const rows = vertical && size === 'xl' ? 3 : vertical && size === 'l' ? 2 : 1;
    panel.style.setProperty('--cols', cols);
    panel.style.setProperty('--rows', rows);
    return cols * rows;
  }
  let nowMatch = '', nowPlaying = false;
  const img = item => tools.artwork(item, 'albumImage');
  function markCurrent() {
    for (const row of body.querySelectorAll('.trackRow')) {
      const active = !!nowMatch && row.dataset.match === nowMatch;
      row.setAttribute('aria-current', String(active));
      const indicator = row.querySelector('.trackNumber');
      indicator.textContent = active ? nowPlaying ? '▶' : 'Ⅱ' : indicator.dataset.number;
    }
  }
  function heading(count = '') {
    $('albumBack').hidden = !selected;
    $('shelfTools').hidden = !!selected;
    $('onlySaved').hidden = true;
    $('shelfTitle').hidden = !selected;
    $('shelfTitle').textContent = selected?.title || '';
    $('shelfModes').hidden = !!selected;
    $('viewRecords').setAttribute('aria-pressed', String(mode === 'albums'));
    $('viewLists').setAttribute('aria-pressed', String(mode === 'lists'));
    $('newList').hidden = !!selected || mode !== 'lists' || busy || !loadedAt;
    $('profileAlbum').hidden = !selected || selected.id === 'LM' || busy;
    $('editList').hidden = !selected || selected.id === 'LM' || mode !== 'lists' || busy;
    search.placeholder = mode === 'lists' ? '재생목록 검색' : '앨범 · 가수';
    $('shelfCount').textContent = count;
    $('refreshAlbums').disabled = busy || playing;
    $('sortAlbums').disabled = busy || !loadedAt;
    search.disabled = busy || !loadedAt;
    $('pager').hidden = true;
    $('shelfHint').textContent = '';
    body.setAttribute('aria-busy', String(busy));
    body.className = '';
  }
  function grid() {
    const q = fold(search.value);
    const visible = albums.filter(item => !q || fold(item.title + ' ' + item.artist).includes(q));
    if (sort) {
      const key = sort === 1 ? 'title' : 'artist';
      visible.sort((a, b) => a[key].localeCompare(b[key], 'ko', { numeric: true }) || a.title.localeCompare(b.title, 'ko'));
    }
    visible.sort((a, b) => Number(tools.pinned(b)) - Number(tools.pinned(a)));
    const n = capacity(), pages = Math.ceil(visible.length / n);
    page = Math.min(page, Math.max(0, pages - 1));
    heading((q ? visible.length + ' / ' : '') + albums.length + (mode === 'lists' ? '개' : '장'));
    if (partial) $('shelfHint').textContent = '일부만 불러옴';
    if (!visible.length) {
      if (q) return note(body, '검색 결과가 없어요.', '검색 지우기', () => { search.value = ''; grid(); });
      if (mode === 'lists') return note(body, '아직 재생목록이 없어요.', '새 재생목록 만들기', () => tools.newList());
      return note(body, '저장한 앨범이 없어요.\nYouTube Music에서 앨범을 보관함에 추가해 보세요.', '새로고침', reload);
    }
    body.className = 'albumGrid';
    body.replaceChildren(...visible.slice(n * page, n * (page + 1)).map(item => {
      const tile = element('button', 'albumTile');
      tile.title = item.title + ' · ' + item.artist;
      const caption = [item.artist, item.savedCount ? '저장 ' + item.savedCount + '곡' : ''].filter(Boolean).join(' · ');
      tile.append(img(item), element('strong', '', item.title), element('small', '', caption));
      if (tools.pinned(item)) tile.append(element('span', 'pinTag', '고정'));
      tile.onclick = () => { selected = item; onlySaved = false; void reload(); };
      return tile;
    }));
    $('pager').hidden = pages < 2;
    $('albumPage').textContent = (page + 1) + ' / ' + pages;
    $('prevAlbums').disabled = !page;
    $('nextAlbums').disabled = page + 1 === pages;
  }
  function tracks() {
    const saved = songs.filter(item => item.saved);
    if (!saved.length) onlySaved = false;
    const visible = onlySaved ? saved : songs;
    heading(visible.length + '곡');
    $('onlySaved').hidden = !saved.length;
    $('onlySaved').textContent = onlySaved ? '전체 수록곡' : '저장한 곡 ' + saved.length + '개';
    $('onlySaved').setAttribute('aria-pressed', String(onlySaved));
    if (!songs.length && selected.id === 'LM') return note(body, '좋아요 표시한 곡이 없어요.', '새로고침', reload);
    if (!songs.length) return mode === 'lists' ? note(body, '아직 담은 곡이 없어요.', '현재 곡 담기',
      () => tools.addCurrent(selected)) : note(body, '이 앨범에서 수록곡을 찾지 못했어요.', '다시 시도', reload);
    body.className = 'albumDetail';
    const info = element('div', 'recordInfo'), list = element('div', 'trackRows');
    const first = visible.find(item => !item.disabled);
    const start = element('button', 'startAlbum', onlySaved ? '첫 저장곡 재생' : '첫 곡부터 재생');
    start.disabled = !first;
    start.onclick = () => play(first);
    info.append(img(selected), element('strong', '', selected.artist), start);
    list.append(...visible.map((song, index) => {
      const row = element('button', 'trackRow');
      row.disabled = !!song.disabled;
      const label = element('span', 'trackLabel');
      const subtitle = element('small', '', song.artist || selected.artist);
      if (song.saved) subtitle.prepend(element('b', 'savedTag', '저장됨'));
      label.append(element('strong', '', song.title), subtitle);
      row.append(element('span', 'trackNumber', String(index + 1).padStart(2, '0')), label,
        element('span', 'trackTime', song.disabled ? '재생 불가' : song.duration));
      row.onclick = () => play(song);
      row.dataset.match = song.match || '';
      row.firstChild.dataset.number = row.firstChild.textContent;
      if (selected.id === 'LM') return row;
      const group = element('div', 'songGroup');
      const edit = element('button', 'songMore', mode === 'lists' ? '•••' : '＋');
      edit.setAttribute('aria-label', (mode === 'lists' ? '곡 편집 ' : '곡 담기 ') + song.title);
      edit.disabled = !!song.disabled && mode !== 'lists';
      edit.onclick = () => tools.songActions(selected, song, mode === 'lists');
      group.append(row, edit);
      return group;
    }));
    body.replaceChildren(info, list);
    markCurrent();
  }
  function back() {
    epoch++;
    busy = playing = false;
    selected = null;
    songs = [];
    grid();
  }
  function toggle(open) {
    panel.hidden = !open;
    $('openAlbums').setAttribute('aria-expanded', String(open));
    for (const node of $('player').children) {
      if (node !== panel && node !== $('toast')) node.inert = open;
    }
    if (!open) {
      epoch++;
      busy = playing = false;
      selected = null;
      songs = [];
      body.replaceChildren();
      $('openAlbums').focus({ preventScroll: true });
    } else {
      if (loadedAt && Date.now() - loadedAt < 5 * 60 * 1000) {
        grid();
        void tools.profiles().then(changed => {
          if (changed && !panel.hidden && !busy && loadedAt) { if (selected) tracks(); else grid(); }
        });
      } else void reload();

      $('closeAlbums').focus({ preventScroll: true });
    }
  }
  async function play(song) {
    if (playing || busy || !song || song.disabled) return;
    const version = epoch;
    playing = true;
    $('refreshAlbums').disabled = true;
    $('shelfHint').textContent = '재생 요청 중…';
    try {
      const result = await request('library', { action: 'play', album: selected.id, song: song.id });
      if (epoch !== version) return;
      if (!result.ok) {
        if (result.error === 'stale') loadedAt = 0;
        return toast(errors[result.error] || errors.unplayable);
      }
      toggle(false);
      toast('재생 중 · ' + song.title);
      await sync();
    } catch {
      if (epoch === version) toast(errors.helper);
    } finally {
      if (version === epoch) {
        playing = false;
        $('refreshAlbums').disabled = false;
        $('shelfHint').textContent = '';
      }
    }
  }
  async function reload() {
    const version = ++epoch;
    busy = true;
    if (!selected) loadedAt = 0;
    heading();
    if (!selected) {
      await tools.profiles();
      if (version !== epoch) return;
    }
    const found = [];
    let error, incomplete;
    do {
      const message = selected ? '수록곡을 불러오는 중' : '보관함을 불러오는 중';
      note(body, message + (found.length ? ' · ' + found.length : '…'));
      let data;
      try {
        data = await request('library', {
          action: selected ? 'tracks' : mode, album: selected?.id, offset: found.length
        });
      } catch { data = { error: 'helper' }; }
      if (epoch !== version) return;
      if (!Array.isArray(data.items)) { error = data.error || 'unavailable'; break; }
      found.push(...data.items);
      incomplete = data.partial;
      if (!data.more || !data.items.length || found.length >= 2000) break;
    } while (true);
    busy = false;
    if (error) {
      heading();
      if (error === 'stale') loadedAt = 0;
      note(body, errors[error] || errors.unavailable, error === 'stale' ? '보관함 갱신' : '다시 시도', () => {
        if (error === 'stale') selected = null;
        void reload();
      });
    } else if (selected) {
      songs = found;
      tracks();
      if (incomplete) $('shelfHint').textContent = '일부만 불러옴';
    } else {
      albums = found;
      if (mode === 'lists') tools.remember(albums, incomplete);
      loadedAt = Date.now();
      partial = incomplete;
      page = 0;
      grid();
    }
  }
  $('openAlbums').onclick = () => toggle(true);
  function changeMode(next) {
    if (mode === next || busy) return;
    mode = next;
    albums = [];
    page = 0;
    search.value = '';
    void reload();
  }
  $('viewLists').onclick = () => changeMode('lists');
  $('viewRecords').onclick = () => changeMode('albums');
  $('newList').onclick = () => tools.newList();
  $('profileAlbum').onclick = () => tools.profile(selected);
  $('editList').onclick = () => tools.manage(selected);
  $('quickSave').onclick = () => tools.addCurrent();
  $('closeAlbums').onclick = $('miniSong').onclick = () => toggle(false);
  $('albumBack').onclick = back;
  $('onlySaved').onclick = () => {
    if (!playing && !busy) { onlySaved = !onlySaved; tracks(); }
  };
  $('miniToggle').onclick = () => act('playPause');
  $('refreshAlbums').onclick = reload;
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
      else toggle(false);
    }
  };
  return {
    resize() { if (!panel.hidden && !busy && !selected && loadedAt) grid(); },
    update(song, canToggle, available, remote, preferences) {
      tools.now(available ? remote : null, preferences);
      if (nowMatch !== remote?.match || nowPlaying !== song.playing) {
        nowMatch = remote?.match;
        nowPlaying = song.playing;
        if (selected && !panel.hidden) markCurrent();
      }
      $('miniSong').textContent = song.artist ? song.title + ' · ' + song.artist : song.title;
      $('miniToggle').disabled = !canToggle;
      $('miniToggle').setAttribute('aria-label', song.playing ? '일시정지' : '재생');
      $('miniToggle').querySelector('use').setAttribute('href', song.playing ? '#i-pause' : '#i-play');
      if (online && !available) {
        tools.clear();
        albums = [];
        loadedAt = 0;
        search.value = '';
        if (!panel.hidden) toggle(false);
      }
      online = available;
    }
  };
};
