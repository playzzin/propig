// Isolated world. Read only the player and its visible queue, never page credentials.
(() => {
  const clean = text => (text || '').replace(/\s+/g, ' ').trim().slice(0, 240);
  const label = node => clean(node?.textContent || node?.title);
  const image = node => node?.currentSrc || node?.src || '';
  const enabled = node => node && !node.closest('[disabled], [aria-disabled="true"], [hidden]');
  const on = '[aria-pressed="true"], [active], [toggled], .style-default-active';
  const pressed = node => !!(node?.matches(on) || node?.querySelector(on));

  function videoId(href) {
    if (!href) return '';
    const match = href.match(/[?&]v=([\w-]{11})(?:&|$)/);
    return match?.[1] || '';
  }

  function readQueue() {
    const rows = [...document.querySelectorAll('ytmusic-player-queue-item')];
    const current = rows.findIndex(row => row.matches('[selected], [play-button-state="playing"]'));
    const start = Math.max(0, current - 9);
    return rows.slice(start, current + 21).map((row, index) => {
      const title = label(row.querySelector('.song-title, #song-title, .title') || row.querySelector('a[href*="watch"]'));
      const artist = label(row.querySelector('.byline, #byline, .subtitle'));
      const link = row.querySelector('a[href*="watch"]');
      const art = image(row.querySelector('img'));
      // Some versions of the queue render no watch link. Bind the index to the
      // displayed song so a reordered queue cannot redirect a pending tap.
      const id = videoId(link?.href) || ('row-' + index + '-' + title + '-' + artist).slice(0, 210);
      const target = row.querySelector('ytmusic-play-button-renderer, #play-button, .song-title') || link || row;
      return { item: { id, title, artist, art, current: start + index === current }, target, upcoming: start + index > current };
    }).filter(row => row.item.title && enabled(row.target));
  }

  function readPlayer() {
    const bar = document.querySelector('ytmusic-player-bar');
    const media = document.querySelector('#movie_player video') || document.querySelector('video.html5-main-video') ||
      (document.querySelectorAll('video, audio').length === 1 && document.querySelector('video, audio'));
    if (!bar || !media || document.querySelector('#movie_player.ad-showing')) return null;
    const find = selector => bar.querySelector(selector);
    const metadata = navigator.mediaSession?.metadata;
    const title = label(find('.title')) || clean(metadata?.title);
    if (!title) return null;
    const byline = find('.byline');
    const parts = label(byline).split(/\s*[•·]\s*/);
    const artist = parts[0] || clean(metadata?.artist);
    const album = parts[1] || clean(metadata?.album);
    const art = metadata?.artwork?.at(-1)?.src || image(find('img.image, .image img, yt-img-shadow img, img'));
    const current = document.querySelector('ytmusic-player-queue-item[selected] a[href*="watch"]');
    const video = videoId(current?.href) || videoId(location.href);
    const id = video || (title + '|' + artist).slice(0, 210);
    const toggle = regex => [...bar.querySelectorAll('ytmusic-toggle-button-renderer, button, tp-yt-paper-icon-button')]
      .find(button => regex.test(button.getAttribute('aria-label') || button.title || ''));
    const controls = {
      playPause: find('#play-pause-button, .play-pause-button'),
      next: find('.next-button, #next-button'),
      previous: find('.previous-button, #previous-button'),
      like: find('#button-shape-like button, #like-button-renderer #like-button, ytmusic-like-button-renderer #like-button, ytmusic-like-button-renderer .like') ||
        toggle(/^(좋아요|like\b)/i),
      shuffle: find('.shuffle, #shuffle-button, .shuffle-button') || toggle(/셔플|무작위|랜덤|shuffle/i),
      repeat: find('.repeat, #repeat-button, .repeat-button') || toggle(/반복|repeat/i)
    };
    const queue = readQueue();
    const duration = Number.isFinite(media.duration) ? media.duration : 0;
    const capabilities = Object.keys(controls).filter(key => enabled(controls[key]));
    capabilities.push('volume');
    if (duration > 0) capabilities.push('seek');
    if (queue.length) capabilities.push('queue');
    const loop = controls.repeat;
    const once = loop?.getAttribute('icon')?.includes('repeat-one') || loop?.hasAttribute('repeat-one') ||
      /repeat one|한 곡/i.test(loop?.getAttribute('aria-label') || '') && pressed(loop);
    const snapshot = {
      id, title, artist, album, art, hasVideo: !!video,
      playing: !media.paused && !media.ended,
      position: media.currentTime || 0, duration, volume: media.muted ? 0 : media.volume,
      liked: find('ytmusic-like-button-renderer')?.getAttribute('like-status') === 'LIKE' || pressed(controls.like),
      shuffle: pressed(controls.shuffle),
      repeat: once ? 'one' : (pressed(loop) || loop?.hasAttribute('repeat') ? 'all' : 'off'),
      capabilities, queue: queue.filter(row => row.upcoming).map(row => row.item),
      history: queue.filter(row => !row.upcoming).map(row => row.item)
    };
    return { media, snapshot, controls, queue };
  }

  function apply(player, { id, action, value, expires }) {
    if (expires !== undefined && (!Number.isFinite(expires) || Date.now() >= expires)) return false;
    if (!player || player.snapshot.id !== id || !player.snapshot.capabilities.includes(action)) return false;
    const { media, controls, queue, snapshot } = player;
    if (action === 'seek') {
      if (!Number.isFinite(value) || value < 0 || value > snapshot.duration) return false;
      media.currentTime = value;
    } else if (action === 'volume') {
      if (!Number.isFinite(value) || value < 0 || value > 1) return false;
      media.volume = value;
      media.muted = value === 0;
    } else if (action === 'queue') {
      const row = queue.find(entry => !entry.item.current && entry.item.id === value);
      if (!row) return false;
      row.target.click();
    } else {
      const button = controls[action];
      (button.querySelector('button') || button).click();
    }
    return true;
  }

  chrome.runtime.onMessage.addListener((message, sender, reply) => {
    if (sender.id !== chrome.runtime.id) return;
    try {
      const player = readPlayer();
      if (message.type === 'snapshot') reply(player?.snapshot || null);
      else if (message.type === 'startSelected' && Date.now() < message.expires &&
          player?.snapshot.id === message.video && player.snapshot.duration && !player.snapshot.playing) {
        player.media.play().then(() => reply({ ok: true }), () => reply({ ok: false }));
        return true;
      }
      else if (message.type === 'command') reply({ ok: apply(player, message) });
    } catch {
      reply(message.type === 'snapshot' ? null : { ok: false });
    }
  });

  const hello = () => { if (chrome.runtime.id !== undefined) chrome.runtime.sendMessage({ type: 'player' }).catch(() => {}); };
  document.addEventListener('playing', hello, true);
  window.addEventListener('pageshow', hello);
  hello();
})();
