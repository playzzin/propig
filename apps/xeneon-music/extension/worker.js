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
let detail;
let libraryBusy = false;
const fresh = shelf => shelf && Date.now() - shelf.time < 15 * 60 * 1000;
const tell = (tabId, data) => chrome.tabs.sendMessage(tabId, data, { frameId: 0 });
const libraryPath = id => !id ? '/library/albums' : /^MPRE[\w-]{4,130}$/.test(id) ? '/browse/' + id :
  /^OLAK5uy[\w-]{5,130}$/.test(id) ? '/playlist?list=' + id : null;

async function collect(album, expires, windowId) {
  const path = album === 'songs' ? '/library/songs' : libraryPath(album);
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
      const scan = await tell(tab.id, { type: 'albumScan', album, expires, advance: true }).catch(() => null);
      if (scan?.error) return { error: scan.error };
      if (scan?.items) {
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
    if (album) for (const row of rows) row.id = crypto.randomUUID();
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
  const partial = !!(records.error || saved.error || records.partial || saved.partial || byId.size > 2000);
  return { rows: [...byId.values()].slice(0, 2000), time: Date.now(), partial };
}

async function openRecord(record, expires, windowId) {
  const data = await collect(record.id, expires, windowId);
  const saved = record.savedSongs;
  if (data.error && (!saved.length || !['unavailable', 'timeout'].includes(data.error))) return data;
  const byVideo = new Map(saved.map(row => [row.video, row]));
  const rows = data.rows || [];
  for (const row of rows) {
    row.saved = byVideo.delete(row.video);
    row.artist ||= record.artist;
  }
  // A library version and the currently published edition can have different track IDs.
  for (const row of byVideo.values()) rows.push({ ...row, id: crypto.randomUUID(), saved: true });
  return { rows, album: record.id, time: Date.now(), partial: !!data.partial || !data.rows?.length };
}

async function playFromAlbum({ album, song, expires }, target) {
  if (!fresh(detail) || detail.album !== album) return { error: 'stale' };
  const row = detail.rows.find(entry => entry.id === song);
  if (!row || row.disabled || Date.now() >= expires) return { error: 'unplayable' };
  const list = row.list || (album.startsWith('OLAK5uy') ? album : '');
  const result = await tell(target, { type: 'albumNavigate', album, video: row.video, list, expires });
  if (!result?.ok || row.video) return result;
  while (Date.now() < expires - 400) {
    await sleep(350);
    const response = await tell(target, { type: 'albumRow', album, index: row.index, title: row.title, expires })
      .catch(() => null);
    if (response && !response.loading) return response;
  }
  return { error: 'unplayable' };
}

async function libraryRequest(query, tab) {
  if (!tab || Date.now() >= query.expires) return { error: 'offline' };
  const { action, offset, album, expires } = query;
  if (action === 'albums') {
    if (!offset) {
      detail = null;
      albums = await collection(expires, tab.windowId);
    }
  } else {
    const record = fresh(albums) && albums.rows.find(row => row.id === album);
    if (!record) return { error: 'stale' };
    if (action === 'play') return playFromAlbum(query, tab.id);
    if (action !== 'tracks') return { error: 'unavailable' };
    if (!offset) detail = await openRecord(record, expires, tab.windowId);
  }
  const shelf = action === 'albums' ? albums : detail;
  if (shelf?.error) return { error: shelf.error };
  if (!fresh(shelf) || (album && album !== shelf.album)) return { error: 'stale' };
  const items = shelf.rows.slice(offset, offset + 40).map(({ id, title, artist, art, duration, disabled, saved, savedSongs }) =>
    ({ id, title, artist, art, duration, disabled, saved, savedCount: savedSongs?.length }));
  return { items, more: shelf.rows.length > offset + items.length, partial: shelf.partial };
}

async function serveLibrary(query, tab) {
  let result = { error: 'busy' };
  if (!libraryBusy) {
    libraryBusy = true;
    try { result = await libraryRequest(query, tab); }
    catch { result = { error: 'unavailable' }; }
    finally { libraryBusy = false; }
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
        if (libraryBusy) { await sleep(300); continue; }
        albums = detail = null;
        break;
      }
      // Prefer the recently playing tab even when another tab becomes active.
      const players = (await Promise.all(tabs.map(read))).filter(Boolean);
      const player = players.find(p => p.tabId === preferred && p.state.playing) ||
        players.find(p => p.state.playing) || players.find(p => p.tabId === preferred) || players[0];
      if (player) preferred = player.tabId;
      try {
        const { command, library } = await exchange({ state: player?.state ?? null, ack, library: true });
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
        await sleep(2400);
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
