// The extension acts on Music's own rendered controls. A changed layout,
// a duplicate name or a missing confirmation must never select a similar item.
(() => {
  const clean = value => (value || '').replace(/\s+/g, ' ').trim();
  const label = node => clean(node?.textContent);
  const visible = el => !el.closest('[hidden],[aria-hidden=true],[inert],[disabled],[aria-disabled=true]') &&
    el.getBoundingClientRect().width > 0 && getComputedStyle(el).visibility !== 'hidden';
  const all = (root, selector) => [...root.querySelectorAll(selector)].filter(visible);
  const single = rows => rows.length === 1 ? rows[0] : null;
  const matches = (el, re) => [label(el), el.getAttribute('aria-label'), el.title].some(s => s && re.test(clean(s)));
  const button = (root, re) => single(all(root, 'button,[role=button],tp-yt-paper-button')
    .filter(node => matches(node, re) && !node.querySelector('button')));
  const delay = ms => new Promise(resolve => setTimeout(resolve, ms));
  const manual = { error: 'manual' }, stale = { error: 'stale' };
  const dialogs = 'ytmusic-playlist-form,ytmusic-add-to-playlist-renderer,ytmusic-confirm-dialog-renderer,' +
    'ytmusic-dialog,ytmusic-playlist-editor-renderer,yt-confirm-dialog-renderer,tp-yt-paper-dialog,[role=dialog]';
  const header = 'ytmusic-responsive-header-renderer,ytmusic-detail-header-renderer,ytmusic-immersive-header-renderer,' +
    'ytmusic-editable-playlist-detail-header-renderer,ytmusic-playlist-header-renderer';
  const menuItems = 'ytmusic-menu-popup-renderer ytmusic-menu-service-item-renderer,' +
    'ytmusic-menu-popup-renderer ytmusic-menu-navigation-item-renderer,[role=menu] [role=menuitem]';
  const actions = {
    add: /^(재생목록에 (저장|추가)|save to playlist|add to playlist)$/i,
    rename: /^(재생목록 (수정|편집)|edit playlist)$/i,
    delete: /^(재생목록 삭제|delete playlist)$/i,
    remove: /^(재생목록에서 (삭제|제거)|remove from (this )?playlist)$/i,
    top: /^(맨 위로 이동|move to top)$/i, bottom: /^(맨 아래로 이동|move to bottom)$/i
  };
  const videoId = link => link && link.origin === location.origin && link.pathname === '/watch' &&
    new URLSearchParams(link.search).get('v');
  const listId = () => new URL(location.href).searchParams.get('list');
  const innermost = nodes => nodes.filter(a => !nodes.some(b => a !== b && a.contains(b)));
  const dialog = () => single(innermost(all(document, dialogs)));
  function click(el) {
    if (!el || !visible(el)) throw Error('Missing control');
    el.click();
  }
  let busy = false;
  async function edit(q) {
    const { action, album, source, current, title, name, video, songTitle, expires } = q;
    const start = location.href;
    const background = document.visibilityState === 'hidden';
    const stillHere = () => Date.now() < expires && location.href === start &&
      (!background || current || document.visibilityState === 'hidden');
    const wait = async (find, timeout = 2400) => {
      const until = Math.min(expires, Date.now() + timeout);
      while (stillHere() && Date.now() < until) {
        const el = find();
        if (el) return el;
        await delay(130);
      }
    };
    const create = action === 'create';
    const checkSource = () => current ? label(document.querySelector('ytmusic-player-bar .title')) === songTitle :
      create ? location.pathname === '/library/playlists' :
      source?.startsWith('MPRE') ? (location.pathname === '/browse/' + source ||
        (location.pathname === '/playlist' && /^OLAK5uy[\w-]+$/.test(listId()))) :
      location.pathname === '/playlist' && listId() === (source || album);
    if (!checkSource() || !stillHere() || dialog() || all(document, menuItems).length) return stale;
    let scope;
    if (create) {
      const newList = /^(새 재생목록( 만들기)?|new playlist|create (a )?(new )?playlist)$/i;
      const target = await wait(() => all(document, 'ytmusic-new-playlist-button-renderer,ytmusic-two-row-item-renderer,' +
        'ytmusic-guide-entry-renderer,button,[role=button]').find(el => matches(el, newList)), 4400);
      if (!target) return manual;
      click(target.querySelector('button') || target);
    } else {
      if (!(action in actions)) return stale;
      if (current) {
        scope = document.querySelector('ytmusic-player-bar');
        const selected = document.querySelector('ytmusic-player-queue-item[selected] a[href*="watch"]');
        const id = videoId(selected) || new URL(start).searchParams.get('v');
        if (!scope || (id && id !== current) || video !== current) return stale;
      } else if (video) {
        scope = await wait(() => {
          const rows = all(document, 'ytmusic-responsive-list-item-renderer').filter(row =>
            !row.closest('ytmusic-carousel-shelf-renderer,ytmusic-player-queue'));
          const match = rows.filter(row => [...row.querySelectorAll('a[href]')].some(link => videoId(link) === video)
            && label(row.querySelector('.title-column .title,.title-column,.title,#title,a[href*="watch"]')) === songTitle);
          if (!match.length) rows.at(-1)?.scrollIntoView({ block: 'end' });
          return single(match);
        }, 4800);
      } else {
        scope = await wait(() => all(document, header).find(root =>
          all(root, 'h1,.title,#title').some(el => label(el) === title)), 4500);
      }
      if (!scope || !checkSource()) return stale;
      const direct = action === 'rename' && button(scope, actions.rename);
      if (direct) click(direct);
      else {
        const menu = scope.querySelector('ytmusic-menu-renderer #button,ytmusic-menu-renderer button,' +
          'ytmusic-menu-renderer tp-yt-paper-icon-button,#menu-button') ||
          button(scope, /^(더보기|더보기 메뉴|more actions|more options|more)$/i);
        if (!menu || !visible(menu)) return manual;
        click(menu);
        const entry = await wait(() => single(innermost(all(document, menuItems).filter(el => matches(el, actions[action])))));
        if (!entry || !stillHere() || !checkSource()) return manual;
        click(entry);
        if (['remove','top','bottom'].includes(action)) {
          // Some variants ask a second question. Don't mistake it for success.
          await delay(360);
          return dialog() ? manual : { submitted: true };
        }
      }
    }
    const form = await wait(dialog, 3000);
    if (!form || !stillHere() || !checkSource()) return manual;
    if (action === 'add') {
      const option = await wait(() => {
        const rows = innermost(all(form, 'ytmusic-playlist-add-to-option-renderer,ytmusic-playlist-item-renderer,' +
          'ytmusic-add-to-playlist-option-renderer,ytmusic-responsive-list-item-renderer,[role=option],tp-yt-paper-checkbox'));
        const sameName = rows.filter(row => label(row.querySelector('.title,#title,#label,.primary-text') || row) === title);
        const link = row => row.querySelector('a[href*="list="]');
        const exact = sameName.filter(row => link(row) && new URLSearchParams(link(row).search).get('list') === album);
        return single(exact) || (q.unique && single(sameName) && !link(sameName[0]) ? sameName[0] : null);
      });
      if (!option || !stillHere() || !checkSource()) return manual;
      if (option.matches('[checked],[aria-checked=true]') || option.querySelector('[checked],[aria-checked=true]')) {
        return { error: 'duplicate' };
      }
      click(option);
      await delay(320);
      if (form.isConnected && visible(form)) {
        const done = button(form, /^(완료|저장|done|save)$/i);
        if (!done || !stillHere()) return manual;
        click(done);
      }
    } else if (action === 'delete') {
      // Never approve a generic account deletion dialog or an ambiguous title.
      const yes = button(form, /^(삭제|재생목록 삭제|delete|delete playlist)$/i);
      if (!yes || !title || !q.unique || !label(form).includes(title) ||
          !/(재생목록.*삭제|delete.*playlist)/i.test(label(form)) || listId() !== album) return manual;
      click(yes);
    } else {
      const input = single(all(form, 'input:not([type]),input[type=text],textarea').filter(el =>
        /제목|title|name|이름/i.test([el.placeholder, el.getAttribute('aria-label'), el.id, el.name].join(' ')))) ||
        single(all(form, 'input:not([type]),input[type=text]'));
      if (!input || (create ? input.value.trim() : clean(input.value) !== title)) return manual;
      const proto = input instanceof HTMLTextAreaElement ? HTMLTextAreaElement.prototype : HTMLInputElement.prototype;
      Object.getOwnPropertyDescriptor(proto, 'value').set.call(input, name);
      input.dispatchEvent(new Event('input', { bubbles: true, composed: true }));
      input.dispatchEvent(new Event('change', { bubbles: true }));
      // Never assume an unknown privacy setting is private.
      if (create && !all(form, 'select option:checked, [aria-selected=true], #privacy, .privacy, ' +
        'ytmusic-dropdown-renderer, tp-yt-paper-dropdown-menu, button').some(el => matches(el, /^(비공개|private)$/i))) return manual;
      const save = await wait(() => button(form, create ? /^(만들기|생성|create)$/i : /^(저장|완료|save|done)$/i));
      if (!save || !stillHere() || !checkSource() || input.value !== name) return manual;
      click(save);
    }
    await delay(450);
    return form.isConnected && visible(form) ? manual : { submitted: true };
  }
  chrome.runtime.onMessage.addListener((q, sender, respond) => {
    if (sender.id !== chrome.runtime.id || q.type !== 'playlistEdit' || !(q.expires > Date.now())) return;
    if (busy) { respond({ error: 'busy' }); return; }
    busy = true;
    edit(q).catch(() => ({ error: 'verify' })).then(respond).finally(() => { busy = false; });
    return true;
  });
})();
