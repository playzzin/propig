// Isolated content script. Read rendered Music controls, never account data or the page's JS state.
(() => {
  const text = node => (node?.textContent || node?.title || '').replace(/\s+/g, ' ').trim().slice(0, 220);
  const visible = node => !node.closest('[hidden], [aria-hidden="true"], ytmusic-carousel-shelf-renderer, ytmusic-player-queue');
  const playlist = id => id === 'LM' || /^PL[\w-]{8,120}$/.test(id);
  const validList = id => /^OLAK5uy[\w-]{5,130}$/.test(id) || playlist(id);
  const albumPath = id => /^MPRE[\w-]{4,130}$/.test(id) ? '/browse/' + id :
    validList(id) ? '/playlist?list=' + id : '';
  function albumId(url) {
    if (url.origin !== location.origin) return '';
    if (url.pathname === '/browse/VLLM') return 'LM';
    const id = url.pathname === '/playlist' ? new URLSearchParams(url.search).get('list') :
      url.pathname.match(/^\/browse\/([^/]+)\/?$/)?.[1];
    return id && albumPath(id) ? id : '';
  }

  function cover(row) {
    const img = row.querySelector('ytmusic-thumbnail-renderer img, img');
    return [img?.currentSrc, img?.src, img?.getAttribute('data-src')].find(s => s?.startsWith('https://'))?.slice(0, 1500);
  }

  function readAlbum(row, lists = false) {
    const links = [...row.querySelectorAll('a[href]')];
    const link = links.find(a => albumId(a) && playlist(albumId(a)) === lists);
    if (!link) return;
    const title = text(row.querySelector('.title, #title, .title-column')) || text(link);
    if (!title) return;
    const sub = row.querySelector('.subtitle, #subtitle, .secondary-flex-columns, .byline');
    const artist = text(sub?.querySelector('a[href*="browse/UC"], a[href*="channel/"]')) ||
      text(sub).split(/\s*[•·]\s*/).filter(part => !/^(album|앨범|single|싱글|ep|정규 앨범|\d{4})$/i.test(part)).join(' · ');
    const first = links.find(a => a.origin === location.origin && a.pathname === '/watch');
    const video = first && new URLSearchParams(first.search).get('v');
    return { id: albumId(link), title, artist, art: cover(row), video: /^[\w-]{11}$/.test(video) ? video : '' };
  }

  function trackRows() {
    const rows = document.querySelectorAll(
      'ytmusic-shelf-renderer ytmusic-responsive-list-item-renderer, ' +
      'ytmusic-playlist-shelf-renderer ytmusic-responsive-list-item-renderer, ' +
      'ytmusic-responsive-list-item-renderer[play-button-state]');
    return Array.from(rows).filter(visible);
  }

  function readSong(row, index) {
    const link = row.querySelector('a[href*="watch?v="], a[href*="&v="]');
    const title = text(row.querySelector('.title-column .title, .title-column, .title, #title')) || text(link);
    if (!title) return;
    const q = new URLSearchParams(link?.search);
    const video = q.get('v');
    const list = q.get('list');
    const duration = [...row.querySelectorAll('.fixed-column, .duration, .time')].map(text)
      .find(t => /^\d{1,3}:\d\d(:\d\d)?$/.test(t));
    const artist = text(row.querySelector('.flex-column a[href*="channel/"], .byline, .flex-column a[href*="browse/UC"]')) ||
      text([...row.querySelectorAll('.flex-column')].find(col => !col.querySelector('a[href*="MPRE"], a[href*="OLAK5uy"]')));
    const button = row.querySelector('ytmusic-play-button-renderer, #play-button, .play-button');
    return {
      id: 'track-' + index, title, artist, duration, index, art: cover(row),
      video: link?.origin === location.origin && /^[\w-]{11}$/.test(video) ? video : '',
      list: validList(list) ? list : '',
      disabled: row.matches('[disabled], [aria-disabled="true"], [unplayable]') || (!button && !link)
    };
  }

  function readSaved(row, index) {
    const anchor = [...row.querySelectorAll('a[href]')].find(a => albumId(a) && !playlist(albumId(a)) && text(a));
    if (!anchor) return;
    const song = readSong(row, index);
    if (!song?.video) return;
    return { ...song, id: song.video, album: albumId(anchor), albumTitle: text(anchor), art: cover(row) };
  }

  function matchesAlbum(album) {
    const id = albumId(location);
    return id === album || (album.startsWith('MPRE') && id.startsWith('OLAK5uy'));
  }

  function scan(album, advance) {
    const saved = album === 'songs';
    const lists = album === 'lists';
    const path = location.pathname.replace(/\/$/, '');
    if (lists ? path !== '/library/playlists' : saved ? path !== '/library/songs' : album ? !matchesAlbum(album) : path !== '/library/albums') {
      return { error: 'unavailable' };
    }
    if ([...document.querySelectorAll('a[href*="accounts.google.com/ServiceLogin"], ytmusic-nav-bar [href*="signin"]')]
      .some(a => visible(a) && a.getBoundingClientRect().width)) {
      return { error: 'login' };
    }
    const rows = album && !lists ? trackRows() : [...document.querySelectorAll(
      'ytmusic-two-row-item-renderer, ytmusic-responsive-list-item-renderer')].filter(visible);
    const items = rows.map(saved ? readSaved : album && !lists ? readSong : row => readAlbum(row, lists)).filter(Boolean);
    const zero = playlist(album) && !rows.length && [...document.querySelectorAll(
      'ytmusic-responsive-header-renderer,ytmusic-detail-header-renderer')].some(el =>
      visible(el) && /(?:^|[^\d])0\s*(?:곡|songs?\b)/i.test(el.textContent));
    const empty = zero || (lists && rows.length > 0 && !items.length) || [...document.querySelectorAll('ytmusic-message-renderer, ytmusic-background-promo-renderer, ' +
      'ytmusic-library-empty-state-renderer')].some(el => visible(el) && text(el));
    if (advance && rows.length) rows.at(-1).scrollIntoView({ block: 'end', behavior: 'instant' });
    return { items, empty, rowCount: rows.length, list: validList(albumId(location)) ? albumId(location) : '' };
  }

  chrome.runtime.onMessage.addListener((message, sender, reply) => {
    if (sender.id !== chrome.runtime.id || !(message.expires > Date.now())) return;
    if (message.type === 'albumScan') {
      reply(scan(message.album, message.advance));
    } else if (message.type === 'albumNavigate') {
      const { video, list, album } = message;
      const path = /^[\w-]{11}$/.test(video) ? '/watch?v=' + video + (validList(list) ? '&list=' + list : '') :
        albumPath(album);
      if (!path) return reply({ ok: false });
      reply({ ok: true });
      // Let Chrome deliver the response before the document is replaced.
      setTimeout(() => { if (Date.now() < message.expires) location.assign(path); }, 0);
    } else if (message.type === 'albumRow' && matchesAlbum(message.album)) {
      // A few Music variants only render a play button. Recheck the exact row after navigation.
      const row = trackRows()[message.index];
      if (!row) return reply({ loading: true });
      const song = readSong(row, message.index);
      const button = row.querySelector('ytmusic-play-button-renderer, #play-button, .play-button');
      if (!song || song.disabled || song.title !== message.title || !button) return reply({ ok: false });
      (button.querySelector('button') || button).click();
      reply({ ok: true });
    }
  });
})();
