window.createCollectionTools = ({ $, request, element, toast, errors, showMusic, changed }) => {
  const dialog = $('collectionDialog'), body = $('dialogBody'), actions = $('dialogActions');
  const note = text => { $('dialogNotice').textContent = text; };
  const messages = { ...errors, unavailable:errors.playlistRead,timeout:errors.playlistRead,duplicate: '이미 담은 곡이거나 같은 이름의 목록이 있어요.',
    manual: 'YouTube Music에서 해당 메뉴를 찾지 못했어요.',
    verify: '변경 결과를 확인할 수 없어요. 다시 누르기 전에 목록을 다시 열어 주세요.',
    readonly: '직접 만든 재생목록에서 편집할 수 있어요.',
    storage: '프로필을 저장할 수 없어요. PC 연결 프로그램을 확인하세요.',
    conflict: '다른 화면에서 변경한 프로필입니다. 닫고 다시 열어 주세요.',
    limit: '프로필은 최대 100개입니다. 다른 표지나 고정을 해제해 주세요.' };
  let revision=0, working=false, saved=new Map(), signature='',generation=0;
  const cache = new Map();
  const artworkCache = new Map();
  function clear() {
    if (working) toast('계정이나 음악 페이지가 바뀌어 편집을 중단했어요.');
    generation++;
    if (dialog.open) { lock(false); close(); }
    signature = '';
    saved.clear();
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
  function rememberCover(album, first) {
    if (!first?.art || album.art) return;
    artworkCache.set(album.id, first.art);
    album.art = first.art;
  }
  function artwork(item, cls = '') {
    const img = element('img', cls);
    img.alt = '';
    const fallback = monogram(item);
    const src = item.art || artworkCache.get(item.id);
    const size = cls === 'albumImage' ? 640 : cls === 'pickImage' ? 480 : 144;
    const larger = src?.startsWith('https://lh3.googleusercontent.com/') ?
      src.replace(/=(?:w\d+-h\d+|s\d+)([-\w]*)(?=\?|$)/, (match, tail) =>
        (match.startsWith('=s') ? '=s' + size : '=w' + size + '-h' + size) + tail) : src;
    let tried = larger === src;
    img.onerror = () => {
      if (img.src.startsWith('data:image/jpeg')) return;
      if (!tried) { tried = true; img.src = src; }
      else { img.onerror = null; img.src = fallback; }
    };
    img.onload = () => {
      if (img.src.startsWith('https://i.ytimg.com/') && img.naturalWidth <= 120 && img.naturalHeight <= 90) {
        img.src = fallback;
      }
    };
    img.src = larger || fallback;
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
    dialog.classList.remove('naming');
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
    const start = generation;
    try {
      const result = await request('profiles', { action: 'list' });
      if (generation !== start) return false;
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
    if (typeof data.version !== 'string') return problem(data.error || 'storage');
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
      toggle.textContent = pin ? '✓ 더보기에 고정됨' : '더보기에 고정';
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
  function shortcuts(rows,open) {
    const grid=body.querySelector('.choiceGrid');
    if(!grid)return;
    for(const item of rows.filter(pinned)){
      const choice=button('',()=>{close();open(item);},'listChoice');
      const img=artwork(item);
      choice.append(img,element('span','','★ '+item.title));grid.append(choice);
      void decorate(item,img);
    }
  }
  function options(title, entries, hint = '') {
    show(title,hint);
    const grid=element('div','choiceGrid');
    for (const [name,fn,cls,id] of entries) {
      const option=button(name,()=>{close();fn();},cls);
      if(id)option.id=id;
      grid.append(option);
    }
    body.append(grid);
  }
  function songActions(record,track,list,extras) {
    const route=list?{view:'playlist',album:record.id,title:record.title}:{view:'search',query:track.title.slice(0,90)};
    options(track.title,[['YouTube Music에서 열기',()=>showMusic(route)],...(extras||[])]);
  }
  return {profiles,options,shortcuts,artwork,rememberCover,clear,profile,songActions};
};
