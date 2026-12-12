window.createCollectionTools = ({ $, request, element, toast, errors, changed }) => {
  const dialog = $('collectionDialog'), body = $('dialogBody'), actions = $('dialogActions');
  const note = text => { $('dialogNotice').textContent = text; };
  const messages = { ...errors, duplicate: '이미 담은 곡이거나 같은 이름의 목록이 있어요.',
    manual: 'Chrome에 열린 YouTube Music에서 마무리하고, 위젯에서 새로고침하세요.',
    verify: '변경 결과를 확인할 수 없어요. 다시 누르기 전에 목록을 새로고침하세요.',
    readonly: '직접 만든 재생목록에서 편집할 수 있어요.',
    storage: '프로필을 저장할 수 없어요. PC 연결 프로그램을 확인하세요.',
    conflict: '다른 화면에서 변경한 프로필입니다. 닫고 다시 열어 주세요.',
    limit: '프로필은 최대 100개입니다. 다른 표지나 고정을 해제해 주세요.' };
  const resultText = { create: '새 재생목록을 만들었어요.', rename: '목록 이름을 변경했어요.', add: '재생목록에 담았어요.',
    remove: '목록에서 곡을 뺐어요.', delete: '재생목록을 삭제했어요.', top: '맨 위로 옮겼어요.', bottom: '맨 아래로 옮겼어요.' };
  let current, revision = 0, working = false, saved = new Map(), signature = '';
  const cache = new Map();
  let listCache, adding = false, recent = '';
  const artworkCache = new Map();
  let artworkQueue = Promise.resolve();
  function remember(items, partial) {
    listCache = { items: items.filter(item => item.id !== 'LM'), partial, time: Date.now() };
  }
  function clear() {
    listCache = null;
    artworkCache.clear();
    cache.clear();
  }
  function monogram(item) {
    const name = item.title.trim();
    let hue = 0;
    for (const ch of name) hue = (hue * 31 + ch.codePointAt(0)) % 360;
    const initial = name.codePointAt(0) || 9835;
    return 'data:image/svg+xml,' + encodeURIComponent('<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 200 200">' +
      '<defs><linearGradient id="g" x2="1" y2="1"><stop stop-color="hsl(' + hue + ',54%,41%)"/>' +
      '<stop offset="1" stop-color="hsl(' + ((hue + 42) % 360) + ',65%,18%)"/></linearGradient></defs>' +
      '<rect width="200" height="200" fill="url(#g)"/><circle cx="100" cy="100" r="80" fill="none" stroke="#ffffff33"/>' +
      '<text x="100" y="135" text-anchor="middle" font-size="96" fill="white" font-family="Malgun Gothic, sans-serif" font-weight="700">&#' +
      initial + ';</text></svg>');
  }
  function artwork(item, cls = '') {
    const img = element('img', cls);
    img.alt = '';
    const list = item.id === 'LM' || item.id.startsWith('PL');
    const fallback = list ? monogram(item) : 'icon.svg';
    let attempted = false;
    function firstSong() {
      if (attempted || !list || saved.get(item.id)?.hasPhoto || window.edgeDemo) return;
      attempted = true;
      // Only visible cards without covers need a Music page. Limit to one reader.
      artworkQueue = artworkQueue.then(async () => {
        if (!img.isConnected || !img.getClientRects().length || saved.get(item.id)?.hasPhoto) return;
        if (!artworkCache.has(item.id)) {
          const result = await request('library', { action: 'cover', album: item.id });
          if (!result.error) artworkCache.set(item.id, result.art || '');
        }
        const src = artworkCache.get(item.id);
        if (src && img.isConnected && !saved.get(item.id)?.hasPhoto) img.src = src;
      }).catch(() => {});
    }
    img.onerror = () => { if (img.src !== fallback) img.src = fallback; firstSong(); };
    img.src = item.art || artworkCache.get(item.id) || fallback;
    if (list && !item.art && !artworkCache.has(item.id)) {
      const observer = new IntersectionObserver(entries => {
        if (entries.some(entry => entry.isIntersecting)) { observer.disconnect(); firstSong(); }
      });
      observer.observe(img);
    }
    decorate(item, img);
    return img;
  }
  const valid = serial => revision === serial && dialog.open;
  const label = (text, cls = 'dialogText') => element('p', cls, text);
  function button(text, callback, cls = '') {
    const el = element('button', cls, text);
    el.onclick = () => { if (!working) callback(); };
    return el;
  }
  function show(title, hint = '') {
    ++revision;
    $('dialogTitle').textContent = title;
    note(hint);
    body.replaceChildren();
    actions.replaceChildren();
    if (!dialog.open) dialog.showModal();
    body.scrollTop = 0;
    $('cancelDialog').focus();
    return revision;
  }
  function lock(active) {
    working = active;
    body.inert = actions.inert = $('cancelDialog').disabled = active;
    dialog.setAttribute('aria-busy', String(active));
  }
  function close() { if (!working) { ++revision; dialog.close(); } }
  $('cancelDialog').onclick = close;
  dialog.oncancel = event => { event.preventDefault(); close(); };
  function problem(error) {
    show('확인이 필요해요');
    body.append(label(messages[error] || messages.verify));
    actions.append(button('확인', close, 'primary'));
  }
  function index(items) {
    const next = JSON.stringify(items);
    if (next === signature) return false;
    signature = next;
    saved = new Map(items.map(item => [item.id, item]));
    cache.clear();
    return true;
  }
  async function profiles() {
    try {
      const result = await request('profiles', { action: 'list' });
      return Array.isArray(result.items) && index(result.items);
    } catch { return false; }
  }
  const pinned = item => !!saved.get(item.id)?.pinned;
  async function decorate(item, img) {
    const info = saved.get(item.id);
    if (!info?.hasPhoto) return;
    try {
      if (!cache.has(info.version)) cache.set(info.version, request('profiles', { action: 'get', id: item.id }));
      const value = await cache.get(info.version);
      if (info.version === value.version && value.photo && img.isConnected) img.src = value.photo;
    } catch { cache.delete(info.version); }
  }
  async function photoData(file) {
    if (!file || !/^image\/(jpeg|png|webp)$/.test(file.type) || file.size > 12582912) throw Error();
    const image = await createImageBitmap(file, { imageOrientation: 'from-image' });
    try {
      const side = Math.min(image.width, image.height);
      const canvas = document.createElement('canvas');
      canvas.width = canvas.height = Math.min(side, 512);
      const ctx = canvas.getContext('2d');
      ctx.fillStyle = '#101822';
      ctx.fillRect(0, 0, canvas.width, canvas.height);
      ctx.drawImage(image, (image.width - side) / 2, (image.height - side) / 2, side, side, 0, 0, canvas.width, canvas.height);
      for (const q of [.9, .74, .57, .35]) {
        const data = canvas.toDataURL('image/jpeg', q);
        if (data.length <= 146000) return data;
      }
      throw Error();
    } finally { image.close(); }
  }
  async function profile(item) {
    const serial = show('앨범 프로필', '이 PC의 위젯에만 적용됩니다.');
    const data = await request('profiles', { action: 'get', id: item.id }).catch(() => ({}));
    if (!valid(serial)) return;
    if (typeof data.version !== 'string') return problem('storage');
    let photo = data.photo, pin = data.pinned;
    const frame = element('div', 'profileLayout');
    const preview = element('img', 'profilePreview');
    preview.alt = '표지 미리보기';
    preview.onerror = () => { preview.onerror = null; preview.src = 'icon.svg'; };
    preview.src = photo || item.art || 'icon.svg';
    const fields = element('div', 'profileFields');
    const file = element('input', '');
    file.type = 'file';
    file.accept = 'image/jpeg,image/png,image/webp';
    file.hidden = true;
    file.onchange = async () => {
      if (!file.files.length) return;
      lock(true);
      try {
        photo = await photoData(file.files[0]);
        preview.src = photo;
        note('사진을 정사각형으로 잘랐어요. 저장하면 적용됩니다.');
      } catch { note('12MB 이하의 JPG, PNG, WebP 사진을 선택하세요.'); }
      finally { file.value = ''; lock(false); }
    };
    const toggle = button('', () => { pin = !pin; refresh(); }, 'pinChoice');
    function refresh() {
      toggle.setAttribute('aria-pressed', String(pin));
      toggle.textContent = pin ? '✓ 맨 앞에 고정됨' : '맨 앞에 고정';
    }
    refresh();
    fields.append(label(item.title, 'dialogItem'), toggle, file,
      button('내 사진 선택', () => file.click()),
      button('기본 표지', () => { photo = ''; preview.src = item.art || 'icon.svg'; }));
    frame.append(preview, fields);
    body.append(frame);
    actions.append(button('취소', close), button('프로필 저장', async () => {
      lock(true);
      const result = await request('profiles', { action: 'save', id: item.id, pinned: pin, photo, version: data.version })
        .catch(() => ({}));
      lock(false);
      if (!result.items) return problem(result.error || 'storage');
      index(result.items);
      close();
      changed('profile');
      toast('프로필을 저장했어요.');
    }, 'primary'));
  }
  async function send(payload, next) {
    if (working) return;
    lock(true);
    note('YouTube Music에서 확인 중…');
    const result = await request('library', { ...payload, confirm: true }).catch(() => ({ error: 'verify' }));
    lock(false);
    if (!result.ok) return problem(result.error);
    listCache = null;
    artworkCache.delete(payload.album);
    close();
    toast(resultText[payload.action]);
    if (next) next();
    else changed(payload.action, payload.album);
  }
  function confirm(title, text, payload, danger = false) {
    show(title, '같은 YouTube Music 계정의 다른 기기에도 반영됩니다.');
    body.append(label(text));
    actions.append(button('취소', close), button(title, () => send(payload), danger ? 'danger' : 'primary'));
  }
  function nameForm(record, next) {
    const edit = !!record;
    show(edit ? '재생목록 이름 변경' : '새 재생목록', edit ? '현재 공개 범위는 그대로 유지합니다.' : 'YouTube Music에 비공개로 만듭니다.');
    const input = element('input', 'listName');
    input.maxLength = 80;
    input.placeholder = '재생목록 이름';
    input.setAttribute('aria-label', input.placeholder);
    input.value = record?.title || '';
    body.append(input);
    const submit = button(edit ? '이름 변경' : '목록 만들기', () => {
      const name = input.value.trim();
      if (!name || name === record?.title || /[<>\x00-\x1f]/.test(name)) return note('다른 이름을 입력하세요. < > 기호는 쓸 수 없어요.');
      send({ action: edit ? 'rename' : 'create', name, album: record?.id }, next);
    }, 'primary');
    actions.append(button('취소', close), submit);
    input.onkeydown = e => { if (e.key === 'Enter' && !e.isComposing) submit.click(); };
    input.focus(); input.select();
  }
  async function addTo(item, payload) {
    if (adding || item.id === 'LM') return;
    adding = true;
    close();
    toast(item.title + '에 담는 중…');
    try {
      const result = await request('library', { action: 'add', ...payload, album: item.id, confirm: true });
      if (!result.ok) {
        if (result.error === 'stale') listCache = null;
        return toast(messages[result.error] || messages.verify);
      }
      recent = item.id;
      artworkCache.delete(item.id);
      void request('profiles', { action: 'preferences', recent }).catch(() => {});
      toast('✓ ' + item.title + '에 담았어요.');
      changed('add', item.id);
    } catch { toast(messages.verify); }
    finally { adding = false; }
  }
  async function pick(track, source, target) {
    if (adding) return toast('앞선 곡을 담고 있어요.');
    const payload = source ? { source: source.id, song: track.id } : { current: track.id };
    const choose = item => addTo(item, payload);
    if (target) return choose(target);
    const serial = show('재생목록에 담기', '목록을 불러오는 중…');
    if (!listCache || Date.now() - listCache.time > 120000) {
      const items = [];
      let result;
      do {
        result = await request('library', { action: 'lists', offset: items.length, cached: true }).catch(() => ({ error: 'helper' }));
        if (!valid(serial)) return;
        if (!result.items) return problem(result.error);
        items.push(...result.items);
      } while (result.more && result.items.length && items.length < 2000);
      remember(items, result.partial);
      await profiles();
    }
    if (!valid(serial)) return;
    const lists = listCache.items.slice();
    note(listCache.partial ? '일부만 표시됩니다. 누르면 바로 담깁니다.' : '선택하면 YouTube Music 재생목록에 바로 담깁니다.');
    body.append(label(track.title, 'dialogItem'));
    const grid = element('div', 'choiceGrid');
    const rank = item => item.id === recent ? 2 : Number(pinned(item));
    for (const item of lists.sort((a, b) => rank(b) - rank(a))) {
      if (source?.id === item.id) continue;
      const option = button('', () => choose(item), 'listChoice');
      option.append(artwork(item), element('span', '', (pinned(item) ? '★ ' : '') + item.title));
      if (item.id === recent) option.append(element('small', 'recentBadge', '최근'));
      grid.append(option);
    }
    body.append(grid);
    if (!grid.children.length) note('새 재생목록을 만들어 첫 곡을 담아 보세요.');
    actions.append(button('＋ 새 재생목록', () => nameForm(null, () => pick(track, source)), 'primary'));
  }
  function addCurrent(target) {
    if (!current) return dialog.open ? note($('quickSave').title) : toast($('quickSave').title);
    void pick(current, null, target);
  }
  function manage(item) {
    show('재생목록 편집', '직접 만든 목록에서 사용할 수 있어요.');
    body.append(label(item.title, 'dialogItem'));
    const grid = element('div', 'choiceGrid');
    grid.append(button('현재 곡 담기', () => addCurrent(item)), button('이름 변경', () => nameForm(item)),
      button('Chrome에서 열기', () => send({ action: 'manage', album: item.id })),
      button('재생목록 삭제', () => confirm('목록 전체 삭제', '「' + item.title + '」을 계정에서 삭제합니다.\n이 작업은 되돌릴 수 없습니다.',
        { action: 'delete', album: item.id }, true), 'warning'));
    body.append(grid);
  }
  function songActions(record, track, list) {
    if (!list) return void pick(track, record);
    show('곡 편집', record.title);
    body.append(label(track.title, 'dialogItem'));
    const change = (action, title) => confirm(title, '「' + track.title + '」\n' + record.title +
      (action === 'remove' ? '에서 이 곡만 뺍니다.' : ''), { action, album: record.id, song: track.id }, action === 'remove');
    const grid = element('div', 'choiceGrid');
    grid.append(button('맨 위로 이동', () => change('top', '맨 위로 이동')),
      button('맨 아래로 이동', () => change('bottom', '맨 아래로 이동')),
      button('다른 목록에 담기', () => pick(track, record)),
      button('이 목록에서 빼기', () => change('remove', '한 곡 빼기'), 'warning'));
    body.append(grid);
  }
  return { profiles, pinned, artwork, remember, clear, profile, addCurrent, manage, songActions, newList: () => nameForm(),
    now(song, preferences) {
      if (!adding && preferences?.recent !== undefined) recent = preferences.recent;
      current = song && (window.edgeDemo || (song.match !== '' && /^[\w-]{11}$/.test(song.id))) ? song : null;
      const btn = $('quickSave');
      btn.setAttribute('aria-disabled', String(!current));
      btn.disabled = false;
      btn.title = current ? '현재 곡 담기' : song ? '곡 ID를 읽지 못했어요. YouTube Music에서 곡을 다시 열어 주세요.' :
        'YouTube Music을 연결하고 먼저 곡을 재생하세요.';
      btn.setAttribute('aria-description', btn.title);
    }
  };
};
