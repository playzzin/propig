// The build substitutes a per-install credential here, outside the content script.
const key = '__PLAYER_KEY__';
const session = crypto.randomUUID();
const pattern = 'https://music.youtube.com/*';
const sleep = ms => new Promise(resolve => setTimeout(resolve, ms));
let preferred;
let running = false;

async function exchange(data) {
  const response = await fetch('http://127.0.0.1:17832/sync', {
    method: 'POST', credentials: 'omit', redirect: 'error',
    headers: { 'Content-Type': 'application/json', 'X-Edge-Key': key },
    body: JSON.stringify({ ...data, session }), signal: AbortSignal.timeout(4800)
  });
  if (!response.ok) throw new Error('Bridge unavailable');
  return response.json();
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
      const tabs = await chrome.tabs.query({ url: pattern, discarded: false });
      if (!tabs.length) break;
      // Prefer the recently playing tab even when another tab becomes active.
      const players = (await Promise.all(tabs.map(read))).filter(Boolean);
      const player = players.find(p => p.tabId === preferred && p.state.playing) ||
        players.find(p => p.state.playing) || players.find(p => p.tabId === preferred) || players[0];
      if (player) preferred = player.tabId;
      try {
        const { command } = await exchange({ state: player?.state ?? null, ack });
        ack = undefined;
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
  if (message.type === 'player' && sender.tab && sender.url?.startsWith('https://music.youtube.com/')) {
    preferred = sender.tab.id;
    run();
  }
});
chrome.runtime.onStartup.addListener(run);
chrome.runtime.onInstalled.addListener(run);
