// The build substitutes a per-install credential here, outside the content script.
const key = '__PLAYER_KEY__';
const session = crypto.randomUUID();
const pattern = 'https://music.youtube.com/*';
const sleep = ms => new Promise(resolve => setTimeout(resolve, ms));
let preferred;
let running = false;

async function exchange(data, route = 'sync') {
  const response = await fetch('http://127.0.0.1:17832/' + route, {
    method: 'POST', credentials: 'omit', redirect: 'error',
    headers: { 'Content-Type': 'application/json', 'X-Edge-Key': key },
    body: JSON.stringify({ ...data, session }), signal: AbortSignal.timeout(4800)
  });
  if (!response.ok) throw new Error('Bridge unavailable');
  return response.json();
}

// Temporary read-only tabs are separate from the user's player. Retain only
// the current collection and one open album, in this worker's memory.
const readers = new Set();
chrome.tabs.onActivated.addListener(({ tabId }) => readers.delete(tabId));
let albums;
let lists;
let detail;
let libraryBusy = false;
let adding = false;
const covers = new Map();
const thumbnail = row => row?.art || (/^[\w-]{11}$/.test(row?.video) ? 'https://i.ytimg.com/vi/' + row.video + '/hqdefault.jpg' : '');
const fresh = shelf => shelf && Date.now() - shelf.time < 15 * 60 * 1000;
const tell = (tabId, data) => chrome.tabs.sendMessage(tabId, data, { frameId: 0 });
const libraryPath = id => !id ? '/library/albums' : /^MPRE[\w-]{4,130}$/.test(id) ? '/browse/' + id :
  /^(?:OLAK5uy[\w-]{5,130}|PL[\w-]{8,120}|LM)$/.test(id) ? '/playlist?list=' + id : null;

async function collect(album, expires, windowId, firstOnly = false) {
  const path = album === 'songs' ? '/library/songs' : album === 'lists' ? '/library/playlists' : libraryPath(album);
  if (!path) return { error: 'stale' };
  const url = 'https://music.youtube.com' + path;
  const tab = await chrome.tabs.create({ url, windowId, active: false });
  readers.add(tab.id);
  const items = new Map();
  let changed = Date.now(), empty = false, stable = false;
  // A Music /browse/MPRE… album can resolve to its /playlist?list=OLAK5uy… page.
  const expected = href => {
    if (href === url) return true;
    if (!href || !album.startsWith('MPRE')) return false;
    const next = new URL(href);
    return next.origin === new URL(url).origin && next.pathname === '/playlist' &&
      /^OLAK5uy[\w-]{5,130}$/.test(next.searchParams.get('list'));
  };
  const owns = current => current && readers.has(tab.id) && !current.active && !current.audible &&
    expected(current.url) && (!current.pendingUrl || expected(current.pendingUrl));
  try {
    while (Date.now() < expires - 950) {
      const current = await chrome.tabs.get(tab.id);
      if (current.active || current.audible || !readers.has(tab.id)) return { error: 'busy' };
      if (current.status === 'complete' && !owns(current)) return { error: 'login' };
      const scan = await tell(tab.id, { type: 'albumScan', album, expires, advance: !firstOnly }).catch(() => null);
      if (scan?.error) return { error: scan.error };
      if (scan?.items) {
        if (firstOnly && (scan.items.length || scan.empty)) return { art: thumbnail(scan.items[0]) };
        const previous = items.size;
        for (const item of scan.items) {
          if (!album && !libraryPath(item.id)) continue;
          if (album === 'songs' && (!item.album || !libraryPath(item.album))) continue;
          if (!items.has(item.id) && items.size >= 2000) break;
          if (scan.list && !item.list) item.list = scan.list;
          if (!item.art && items.get(item.id)?.art) item.art = items.get(item.id).art;
          items.set(item.id, item);
        }
        if (previous !== items.size) changed = Date.now();
        empty = scan.empty && !items.size;
        if (items.size >= 2000) break;
        if ((items.size || empty) && Date.now() - changed > 1250) {
          stable = true;
          break;
        }
      }
      await sleep(310);
    }
    if (!items.size && !empty) return { error: 'unavailable' };
    const rows = Array.from(items.values());
    if (album && album !== 'lists') for (const row of rows) row.id = crypto.randomUUID();
    return { rows, album, time: Date.now(), partial: !stable };
  } finally {
    const current = await chrome.tabs.get(tab.id).catch(() => null);
    if (owns(current)) await chrome.tabs.remove(tab.id).catch(() => {});
    readers.delete(tab.id);
  }
}

async function collection(expires, windowId) {
  const read = id => collect(id, expires, windowId).catch(() => ({ error: 'unavailable' }));
  const [records, saved] = await Promise.all([read(''), read('songs')]);
  const byId = new Map();
  for (const album of records.rows || []) byId.set(album.id, { ...album, savedSongs: [] });
  for (const track of saved.rows || []) {
    if (!byId.has(track.album)) {
      byId.set(track.album, { id: track.album, title: track.albumTitle, artist: track.artist, art: track.art, savedSongs: [] });
    }
    const entry = byId.get(track.album);
    entry.art ||= track.art;
    entry.savedSongs.push(track);
  }
  if (!byId.size && (records.error || saved.error)) return { error: records.error || saved.error };
  // Hidden Music tabs can leave every lazy thumbnail blank. Prefer the
  // actual cover from any row, then the saved track's YouTube thumbnail.
  for (const entry of byId.values()) {
    const video = entry.savedSongs.find(row => /^[\w-]{11}$/.test(row.video))?.video;
    if (!entry.art && video) entry.art = 'https://i.ytimg.com/vi/' + video + '/hqdefault.jpg';
  }
  const partial = !!(records.error || saved.error || records.partial || saved.partial || byId.size > 2000);
  return { rows: [...byId.values()].slice(0, 2000), time: Date.now(), partial };
}

async function openRecord(record, expires, windowId) {
  const data = await collect(record.id, expires, windowId);
  const saved = record.savedSongs || [];
  if (data.error && (!saved.length || !['unavailable', 'timeout'].includes(data.error))) return data;
  const byVideo = new Map(saved.map(row => [row.video, row]));
  const rows = data.rows || [];
  if (!record.art && thumbnail(rows[0])) {
    record.art = thumbnail(rows[0]);
    covers.set(record.id, record.art);
  }
  for (const row of rows) {
    row.saved = byVideo.delete(row.video);
    row.artist ||= record.artist;
  }
  // A library version and the currently published edition can have different track IDs.
  for (const row of byVideo.values()) rows.push({ ...row, id: crypto.randomUUID(), saved: true });
  return { rows, album: record.id, time: Date.now(), partial: !!data.partial || !data.rows };
}

async function playFromAlbum({ album, song, expires }, target) {
  if (!fresh(detail) || detail.album !== album) return { error: 'stale' };
  const row = detail.rows.find(entry => entry.id === song);
  if (!row || row.disabled || Date.now() >= expires) return { error: 'unplayable' };
  const list = album === 'LM' || /^PL/.test(album) ? album : row.list || (album.startsWith('OLAK5uy') ? album : '');
  const result = await tell(target, { type: 'albumNavigate', album, video: row.video, list, expires }).catch(() => ({ error: 'reload' }));
  if (!result?.ok) return result || { error: 'reload' };
  let clicked = !!row.video, initial, attempted = false, matched = false, pausedAt;
  while (Date.now() < expires - 400) {
    await sleep(220);
    if (!clicked) {
      const response = await tell(target, { type: 'albumRow', album, index: row.index, title: row.title, expires })
        .catch(() => null);
      if (response && !response.loading && !response.ok) return { error: 'unplayable' };
      clicked = !!response?.ok;
      continue;
    }
    const state = (await read({ id: target }))?.state;
    if (!state || (row.video ? state.id !== row.video : state.title !== row.title)) continue;
    matched = true;
    if (state.playing) {
      if (initial !== undefined && state.position > initial + 0.05) return { ok: true };
      initial = state.position;
    } else if (row.video && !attempted && initial === undefined && state.duration) {
      pausedAt ||= Date.now();
      if (Date.now() - pausedAt > 750) {
        attempted = true;
        await tell(target, { type: 'startSelected', video: row.video, expires }).catch(() => null);
      }
    }
  }
  return { error: matched ? 'paused' : 'unplayable' };
}

// Edits are never retried. Only the IDs returned in this worker's last list
// and track pages can be selected. The postcondition is a fresh Music page.
async function editPlaylist(query, tab) {
  const { action, album, source, song, current, name, expires } = query;
  if (!fresh(lists) || !lists.rows) return { error: 'stale' };
  const record = lists.rows.find(item => item.id === album);
  if (action !== 'create' && !record) return { error: 'stale' };
  if (name && lists.rows.some(row => row.title === name)) return { error: 'duplicate' };
  const url = 'https://music.youtube.com' + (action === 'create' ? '/library/playlists' :
    libraryPath(source || album));
  if (action === 'manage') {
    await chrome.tabs.create({ url, windowId: tab.windowId, active: true });
    return { error: 'manual' };
  }
  let track;
  if (current) {
    const player = await read(tab);
    if (player?.state.id !== current) return { error: 'stale' };
    track = { video: current, title: player.state.title };
  } else if (song) {
    if (!fresh(detail) || detail.album !== (source || album)) return { error: 'stale' };
    track = detail.rows?.find(row => row.id === song);
    if (!track?.video || track.disabled) return { error: 'unplayable' };
    if (action !== 'add' && (detail.partial || detail.rows.filter(row => row.video === track.video).length !== 1)) {
      await chrome.tabs.create({ url, windowId: tab.windowId, active: true });
      return { error: 'manual' };
    }
  }
  const before = action === 'add' ? await collect(album, expires, tab.windowId) : null;
  if (before?.error) return before;
  if (before?.partial) return { error: 'verify' };
  if (before?.rows.some(row => row.video === track.video)) return { error: 'duplicate' };
  if (Date.now() > expires - 5500) return { error: 'timeout' };
  const editor = current ? tab : await chrome.tabs.create({ url, windowId: tab.windowId, active: false });
  if (!current) readers.add(editor.id);
  let retain = false;
  try {
    if (!current) {
      for (;;) {
        const state = await chrome.tabs.get(editor.id);
        if (!readers.has(editor.id) || state.active || state.audible) return { error: 'busy' };
        if (state.status === 'complete') {
          if (state.url !== url) return { error: 'login' };
          break;
        }
        if (Date.now() > expires - 5500) return { error: 'timeout' };
        await sleep(200);
      }
    } else if ((await read(tab))?.state.id !== current) return { error: 'stale' };
    const answer = await tell(editor.id, { type: 'playlistEdit', action, album, source, current,
      title: record?.title, name, video: track?.video, songTitle: track?.title,
      unique: !!record && !lists.partial && lists.rows.filter(item => item.title === record.title).length === 1,
      expires: Math.min(expires - 3500, Date.now() + 11500) }).catch(() => ({ error: current ? 'reload' : 'verify' }));
    if (!answer?.submitted) {
      if (answer?.error === 'manual') {
        retain = true;
        await chrome.tabs.update(editor.id, { active: true });
      }
      return { error: answer?.error || 'verify' };
    }
    await sleep(650);
    const index = ['rename','delete','create'].includes(action);
    const updated = await collect(index ? 'lists' : album, expires, tab.windowId).catch(() => null);
    if (!updated?.rows || updated.partial) return { error: 'verify' };
    if (index) lists = updated;
    const rows = updated.rows;
    const verified = action === 'create' ? rows.filter(row => row.title === name).length === 1 :
      action === 'rename' ? rows.some(row => row.id === album && row.title === name) :
      action === 'delete' ? !rows.some(row => row.id === album) :
      action === 'remove' ? !rows.some(row => row.video === track.video) :
      action === 'top' ? rows[0]?.video === track.video :
      action === 'bottom' ? rows.at(-1)?.video === track.video :
      rows.some(row => row.video === track.video);
    if (detail?.album === album) detail = null;
    return verified ? { ok: true } : { error: 'verify' };
  } finally {
    if (!current) {
      const state = await chrome.tabs.get(editor.id).catch(() => null);
      if (!retain && readers.has(editor.id) && state && !state.active && !state.audible &&
          state.url === url && !state.pendingUrl) await chrome.tabs.remove(editor.id).catch(() => {});
      readers.delete(editor.id);
    }
  }
}

async function libraryRequest(query, tab) {
  if (!tab || Date.now() >= query.expires) return { error: 'offline' };
  const { action, offset, album, expires } = query;
  if (action === 'cover') {
    const record = fresh(lists) && lists.rows?.find(row => row.id === album);
    if (!record) return { error: 'stale' };
    if (!covers.has(album)) {
      const result = await collect(album, expires, tab.windowId, true);
      if (!result.error) covers.set(album, result.art || '');
    }
    return { art: covers.get(album) || '' };
  }
  if (action === 'lists') {
    if (!offset && (!query.cached || !fresh(lists) || !lists.rows)) {
      lists = await collect('lists', expires, tab.windowId);
      if (lists.rows) {
        covers.clear();
        if (!lists.rows.some(row => row.id === 'LM')) lists.rows.push({ id: 'LM', title: '좋아요 표시한 음악' });
        for (const row of lists.rows) {
          if (row.id === 'LM') row.title = '좋아요 표시한 음악';
          row.art = thumbnail(row);
        }
      }
    }
  } else if (action === 'albums') {
    if (!offset) {
      detail = null;
      albums = await collection(expires, tab.windowId);
    }
  } else if (['create','rename','delete','add','remove','top','bottom','manage'].includes(action)) {
    return editPlaylist(query, tab);
  } else {
    const cache = album === 'LM' || album.startsWith('PL') ? lists : albums;
    const record = fresh(cache) && cache.rows?.find(row => row.id === album);
    if (!record) return { error: 'stale' };
    if (action === 'play') return playFromAlbum(query, tab.id);
    if (action !== 'tracks') return { error: 'unavailable' };
    if (!offset) detail = await openRecord(record, expires, tab.windowId);
  }
  const shelf = action === 'albums' ? albums : action === 'lists' ? lists : detail;
  if (shelf?.error) return { error: shelf.error };
  if (!fresh(shelf) || (album && album !== shelf.album)) return { error: 'stale' };
  const items = shelf.rows.slice(offset, offset + 40).map(({ id, title, artist, art, duration, disabled, saved, savedSongs, video }) =>
    ({ id, title, artist, art: art || covers.get(id), duration, disabled, saved, savedCount: savedSongs?.length,
      trackId: action === 'tracks' ? video : undefined }));
  return { items, more: shelf.rows.length > offset + items.length, partial: shelf.partial };
}

async function serveLibrary(query, tab) {
  let result = { error: 'busy' };
  const add = query.action === 'add', cover = query.action === 'cover';
  if (cover || (add ? !adding && !libraryBusy : !libraryBusy && (!adding || ['albums','lists','tracks','play'].includes(query.action)))) {
    if (add) adding = true;
    else if (!cover) libraryBusy = true;
    try { result = await libraryRequest(query, tab); }
    catch { result = { error: 'unavailable' }; }
    finally { if (add) adding = false; else if (!cover) libraryBusy = false; }
  }
  if (Date.now() < query.expires) {
    await exchange({ nonce: query.nonce, ...result }, 'library-result').catch(() => {});
  }
}

async function read(tab) {
  try {
    const state = await Promise.race([
      chrome.tabs.sendMessage(tab.id, { type: 'snapshot' }, { frameId: 0 }),
      sleep(1000).then(() => null)
    ]);
    return state?.id ? { state, tabId: tab.id } : null;
  } catch {
    return null;
  }
}

async function run() {
  if (running) return;
  running = true;
  let ack;
  try {
    for (;;) {
      const tabs = (await chrome.tabs.query({ url: pattern, discarded: false })).filter(tab => !readers.has(tab.id));
      if (!tabs.length) {
        if (libraryBusy || adding) { await sleep(300); continue; }
        albums = detail = lists = null;
        covers.clear();
        break;
      }
      // Prefer the recently playing tab even when another tab becomes active.
      const players = (await Promise.all(tabs.map(read))).filter(Boolean);
      const player = players.find(p => p.tabId === preferred && p.state.playing) ||
        players.find(p => p.state.playing) || players.find(p => p.tabId === preferred) || players[0];
      if (player) preferred = player.tabId;
      try {
        const { command, library } = await exchange({ state: player?.state ?? null, ack, library: true, playlists: true, version: '1.2.1' });
        ack = undefined;
        if (library) {
          const target = tabs.find(t => t.id === player?.tabId) || tabs.find(t => t.active) || tabs[0];
          void serveLibrary(library, target);
        }
        if (command && player) {
          const { nonce, ...request } = command;
          ack = { nonce, ok: false };
          if (player.state.id === request.id && Date.now() < request.expires) {
            const response = await Promise.race([
              chrome.tabs.sendMessage(player.tabId, { ...request, type: 'command' }, { frameId: 0 }),
              sleep(1600).then(() => null)
            ]);
            ack.ok = response?.ok === true;
          }
        }
      } catch {
        await sleep(700);
      }
    }
  } finally {
    running = false;
  }
}

chrome.runtime.onMessage.addListener((message, sender) => {
  if (message.type === 'player' && sender.tab && !readers.has(sender.tab.id) && sender.url?.startsWith('https://music.youtube.com/')) {
    preferred = sender.tab.id;
    run();
  }
});
chrome.runtime.onStartup.addListener(run);
chrome.runtime.onInstalled.addListener(run);
