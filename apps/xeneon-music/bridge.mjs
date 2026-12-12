import { createServer } from 'node:http';
import { randomUUID } from 'node:crypto';
import { readFileSync } from 'node:fs';
import { pathToFileURL } from 'node:url';
import { lookup } from './lyrics.mjs';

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

export function createBridge({ widgetKey, playerKey }, getLyrics = lookup) {
  if (![widgetKey, playerKey].every(k => /^[a-f0-9]{64}$/.test(k)) || widgetKey === playerKey) {
    throw new Error('Invalid pairing. Rebuild the matching widget, extension and helper.');
  }
  let state = null;
  let updated = 0;
  let activeSession;
  let poll;
  let pending;
  let lyrics;
  const fresh = () => state && Date.now() - updated < 5000;

  function dispatch() {
    if (!poll || !pending || pending.sent) return;
    pending.sent = true;
    poll({ command: pending.command });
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
    if (req.method !== 'POST' || key !== (req.url === '/sync' ? playerKey : widgetKey)) return send(403);
    if (!req.headers['content-type']?.startsWith('application/json')) return send(415);

    let data;
    try { data = await body(req); } catch { return send(400); }
    if (req.url === '/sync') {
      if (!string(data.session)) return send(400);
      if (activeSession && activeSession !== data.session) {
        if (Date.now() - updated < 5000) return send(409);
        pending?.finish(false);
      }
      activeSession = data.session;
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
      return send(200, { state: fresh() ? { ...state, sampled: updated } : null });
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
  const server = createBridge(keys);
  server.on('error', error => {
    console.error(error.code === 'EADDRINUSE' ? 'Port 17832 is already in use.' : 'Could not start local helper.');
    process.exitCode = 1;
  });
  server.listen(17832, '127.0.0.1', () => console.log('Edge Music is running on 127.0.0.1:17832'));
}
