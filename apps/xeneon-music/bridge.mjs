import { createServer } from 'node:http';
import { randomUUID } from 'node:crypto';
import { readFileSync } from 'node:fs';
import { pathToFileURL } from 'node:url';
import { lookup } from './lyrics.mjs';
import { createProfiles } from './profiles.mjs';
import { join } from 'node:path';
import { homedir } from 'node:os';

const actions = new Set(['playPause', 'previous', 'next', 'shuffle', 'repeat', 'like', 'queue', 'seek', 'volume']);
const string = value => typeof value === 'string' ? value.slice(0, 240).trim() : '';
const bounded = (n, max) => Number.isFinite(n) && n >= 0 && n <= max;
const artwork = value => typeof value === 'string' && value.length <= 1800 &&
  /^https:\/\/(?:lh3\.googleusercontent\.com|i\.ytimg\.com|yt3\.ggpht\.com|yt3\.googleusercontent\.com)\//i.test(value)
  ? value : '';

function track(item) {
  return { id: string(item?.id), title: string(item?.title), artist: string(item?.artist), art: artwork(item?.art),
    current: item?.current === true };
}

function normalize(input) {
  const base = track(input);
  if (!base.id || !base.title || !Array.isArray(input.capabilities)) return null;
  return {
    ...base, album: string(input.album), playing: input.playing === true,
    duration: bounded(input.duration, 86400) ? input.duration : 0,
    position: bounded(input.position, 86400) ? input.position : 0,
    volume: bounded(input.volume, 1) ? input.volume : 0,
    repeat: ['all', 'one'].includes(input.repeat) ? input.repeat : 'off',
    shuffle: input.shuffle === true, liked: input.liked === true,
    queue: Array.isArray(input.queue) ? input.queue.slice(0, 20).map(track).filter(x => x.id && x.title) : [],
    history: Array.isArray(input.history) ? input.history.slice(-10).map(track).filter(x => x.id && x.title) : [],
    capabilities: [...actions].filter(key => input.capabilities.includes(key))
  };
}

function validCommand({ action, value }, state) {
  if (!state.capabilities.includes(action)) return false;
  switch (action) {
    case 'volume': return bounded(value, 1);
    case 'seek': return state.duration > 0 && bounded(value, state.duration);
    case 'queue': return [...state.history, ...state.queue].some(item => !item.current && item.id === value);
    default: return value === undefined;
  }
}

// The widget can only select opaque IDs from the worker's last collection.
// Navigation targets and DOM handles never cross the loopback connection.
const edits = new Set(['create', 'rename', 'delete', 'add', 'remove', 'top', 'bottom', 'manage']);
const userList = id => typeof id === 'string' && /^PL[\w-]{8,120}$/.test(id);
function libraryQuery({ action, album, song, offset = 0, name, confirm, source, current }) {
  if (!Number.isInteger(offset) || !bounded(offset, 2000)) return;
  if (action === 'albums' || action === 'lists') return { action, offset };
  if (edits.has(action)) {
    if (confirm !== true || offset || (action !== 'create' && !userList(album))) return;
    if (action === 'create' || action === 'rename') {
      if (typeof name !== 'string' || !name.trim() || name.length > 80 || /[<>\x00-\x1f]/.test(name)) return;
      return { action, name: name.trim(), album: action === 'rename' ? album : undefined };
    }
    if (action === 'manage' || action === 'delete') return { action, album };
    if (action === 'add' && typeof current === 'string' && /^[\w-]{11}$/.test(current)) return { action, album, current };
    if (typeof song !== 'string' || !/^[\w-]{1,150}$/.test(song)) return;
    if (action !== 'add') return { action, album, song };
    if (typeof source === 'string' && /^(MPRE|OLAK5uy|PL)[\w-]{4,130}$/.test(source)) return { action, album, source, song };
    return;
  }
  if (typeof album !== 'string' || !/^[\w-]{5,150}$/.test(album)) return;
  if (action === 'tracks') return { action, album, offset };
  if (action === 'play' && typeof song === 'string' && /^[\w-]{1,150}$/.test(song)) {
    return { action, album, song };
  }
}

function libraryReply(query, result) {
  if (result.error) {
    const codes = ['login', 'unavailable', 'stale', 'timeout', 'busy', 'offline', 'unplayable',
      'duplicate', 'manual', 'verify', 'readonly', 'reload'];
    return { error: codes.includes(result.error) ? result.error : 'unavailable' };
  }
  if (query.action === 'play' || edits.has(query.action)) return result.ok === true ? { ok: true } : { error: 'unplayable' };
  if (!Array.isArray(result.items) || result.items.length > 40) return { error: 'unavailable' };
  const items = result.items.map(row => ({
    id: string(row?.id), title: string(row?.title), artist: string(row?.artist),
    art: artwork(row?.art), duration: string(row?.duration).slice(0, 12), disabled: row?.disabled === true,
    saved: row?.saved === true, savedCount: Number.isInteger(row?.savedCount) && bounded(row.savedCount, 2000) ? row.savedCount : 0
  })).filter(row => /^[\w-]{1,150}$/.test(row.id) && row.title);
  return { items, more: result.more === true && items.length > 0, partial: result.partial === true };
}

async function body(req) {
  let bytes = 0;
  const chunks = [];
  for await (const chunk of req) {
    bytes += chunk.length;
    if (bytes > 192000) throw new Error('oversize');
    chunks.push(chunk);
  }
  const data = JSON.parse(Buffer.concat(chunks).toString());
  if (!data || typeof data !== 'object' || Array.isArray(data)) throw new Error('invalid message');
  return data;
}

export function createBridge({ widgetKey, playerKey }, getLyrics = lookup, profiles = createProfiles()) {
  if (![widgetKey, playerKey].every(k => /^[a-f0-9]{64}$/.test(k)) || widgetKey === playerKey) {
    throw new Error('Invalid pairing. Rebuild the matching widget, extension and helper.');
  }
  let state = null;
  let updated = 0;
  let activeSession;
  let poll;
  let pending;
  let lyrics;
  let hasLibrary = false;
  let hasPlaylists = false;
  let libraryJob;
  const libraryOnline = () => hasLibrary && Date.now() - updated < 5000;
  const fresh = () => state && Date.now() - updated < 5000;

  function dispatch() {
    if (!poll) return;
    if (pending && !pending.sent) {
      pending.sent = true;
      poll({ command: pending.command });
    } else if (libraryJob && !libraryJob.sent) {
      libraryJob.sent = true;
      poll({ library: libraryJob.query });
    }
  }

  return createServer({ requestTimeout: 6000, headersTimeout: 5000 }, async (req, res) => {
    const send = (code, payload = {}) => {
      if (res.writableEnded || res.destroyed) return;
      res.writeHead(code, { 'Content-Type': 'application/json', 'Cache-Control': 'no-store' });
      res.end(JSON.stringify(payload));
    };
    const { host, origin, 'x-edge-key': key } = req.headers;
    if (host !== '127.0.0.1:' + req.socket.localPort ||
        (origin && /^https?:/i.test(origin))) return send(403);
    // Qt uses an opaque origin. No cookies or ambient authority; separate role keys.
    res.setHeader('Access-Control-Allow-Origin', '*');
    res.setHeader('Access-Control-Allow-Methods', 'POST');
    res.setHeader('Access-Control-Allow-Headers', 'Content-Type, X-Edge-Key');
    res.setHeader('Access-Control-Allow-Private-Network', 'true');
    if (req.method === 'OPTIONS') return send(204);
    const fromPlayer = req.url === '/sync' || req.url === '/library-result';
    if (req.method !== 'POST' || key !== (fromPlayer ? playerKey : widgetKey)) return send(403);
    if (!req.headers['content-type']?.startsWith('application/json')) return send(415);

    let data;
    try { data = await body(req); } catch { return send(400); }
    if (req.url === '/sync') {
      if (!string(data.session)) return send(400);
      if (activeSession && activeSession !== data.session) {
        if (Date.now() - updated < 5000) return send(409);
        pending?.finish(false);
        libraryJob?.finish({ error: 'offline' });
        lyrics = null;
      }
      activeSession = data.session;
      hasLibrary = data.library === true;
      hasPlaylists = data.playlists === true;
      state = normalize(data.state);
      updated = Date.now();
      if (pending) {
        if (data.ack?.nonce === pending.command.nonce) pending.finish(data.ack.ok === true);
        else if (pending.command.id !== state?.id) pending.finish(false);
      }
      // Hold the worker's request briefly so a tap can wake it immediately.
      poll?.({});
      const finish = payload => {
        clearTimeout(timer);
        if (poll === finish) poll = null;
        send(200, payload);
      };
      const timer = setTimeout(() => finish({}), state ? 900 : 1800);
      res.once('close', () => finish({}));
      poll = finish;
      dispatch();
      return;
    }
    if (req.url === '/state') {
      return send(200, { state: fresh() ? { ...state, sampled: updated } : null, library: libraryOnline(),
        playlists: libraryOnline() && hasPlaylists });
    }
    if (req.url === '/profiles') {
      try { return send(200, profiles(data)); }
      catch { return send(200, { error: 'storage' }); }
    }
    if (req.url === '/library-result') {
      if (!libraryJob?.sent || data.session !== activeSession || data.nonce !== libraryJob.query.nonce) return send(409);
      libraryJob.finish(libraryReply(libraryJob.query, data));
      return send(200);
    }
    if (req.url === '/library') {
      const query = libraryQuery(data);
      if (!query) return send(400);
      if (!libraryOnline()) return send(200, { error: 'offline' });
      if (!hasPlaylists && (query.action === 'lists' || edits.has(query.action))) return send(200, { error: 'update' });
      if (query.current && (!fresh() || state.id !== query.current)) return send(200, { error: 'stale' });
      if (libraryJob) return send(200, { error: 'busy' });
      query.nonce = randomUUID();
      query.expires = Date.now() + (edits.has(query.action) ? 29000 : query.action === 'play' ? 9500 : 15500);
      const finish = result => {
        if (libraryJob?.query !== query) return;
        clearTimeout(timer);
        libraryJob = null;
        send(200, result);
      };
      const timer = setTimeout(() => finish({ error: 'timeout' }), query.expires - Date.now());
      res.once('close', () => finish({ error: 'offline' }));
      libraryJob = { query, finish };
      dispatch();
      return;
    }
    if (!fresh() || data.id !== state.id) return send(409);
    if (req.url === '/command') {
      if (pending) return send(409);
      if (!validCommand(data, state)) return send(400);
      const command = {
        id: state.id, action: data.action, value: data.value,
        expires: Date.now() + 2300, nonce: randomUUID()
      };
      const finish = ok => {
        clearTimeout(timer);
        pending = null;
        send(ok ? 200 : 409, { ok });
      };
      const timer = setTimeout(() => finish(false), 2400);
      pending = { command, finish };
      dispatch();
      return;
    }
    if (req.url === '/lyrics') {
      if (!state.artist) return send(200, { lines: [], plain: '' });
      if (lyrics?.id !== state.id) {
        lyrics = { id: state.id, result: getLyrics(state) };
      }
      const request = lyrics;
      try {
        const result = await request.result;
        return fresh() && data.id === state.id ? send(200, result) : send(409);
      } catch {
        if (lyrics === request) lyrics = null;
        return send(502);
      }
    }
    send(404);
  });
}

if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href) {
  const keys = JSON.parse(readFileSync(new URL('pair.json', import.meta.url), 'utf8'));
  const folder = join(process.env.LOCALAPPDATA || homedir(), 'XeneonMusic', 'User');
  const server = createBridge(keys, lookup, createProfiles(folder));
  server.on('error', error => {
    console.error(error.code === 'EADDRINUSE' ? 'Port 17832 is already in use.' : 'Could not start local helper.');
    process.exitCode = 1;
  });
  server.listen(17832, '127.0.0.1', () => console.log('Edge Music is running on 127.0.0.1:17832'));
}
