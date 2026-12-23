// Isolated world. Read only the player and its active queue, never page credentials.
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

  const thumbCache=new WeakMap();
  // Encode only pixels already available to this document. Never fetch a
  // second copy, probe a CDN or work around a cross-origin canvas restriction.
  function thumbnail(row){
    const img=row.querySelector('yt-img-shadow img, img.image, .thumbnail img, img');
    if(!img?.complete || img.naturalWidth<16 || img.naturalHeight<16)return '';
    const src=image(img);
    if(!src)return '';
    const cached=thumbCache.get(img);
    if(cached?.src===src)return cached.data;
    let data='';
    try{
      const canvas=document.createElement('canvas'),side=Math.min(img.naturalWidth,img.naturalHeight);
      canvas.width=canvas.height=64;
      canvas.getContext('2d').drawImage(img,(img.naturalWidth-side)/2,(img.naturalHeight-side)/2,side,side,0,0,64,64);
      const encoded=canvas.toDataURL('image/jpeg',.65);
      if(encoded.length<=3000)data=encoded;
    }catch{ /* Missing or opaque artwork has no reserved column. */ }
    thumbCache.set(img,{src,data});
    return data;
  }
  function lengthOf(row){
    const text=label(row.querySelector('.duration,#duration,.song-duration,#song-duration,.length,#length,yt-formatted-string.time'));
    if(!/^(?:\d{1,2}:)?\d{1,2}:[0-5]\d$/.test(text))return 0;
    const seconds=clockValue(text);
    return seconds<=86400?seconds:0;
  }
  // A collapsed player page hides *all* of its descendants. Apply the
  // visibility rules only within the queue, both when reading and clicking.
  function queueRow(row,collapsed=false){
    const container=row.closest('ytmusic-player-queue') || row;
    for(let node=row;node;node=node.parentElement){
      if(node.matches('[disabled],[aria-disabled="true"]'))return false;
      if(collapsed && node===container && node!==row)break;
      if(node.matches('[hidden],[aria-hidden="true"],[inert]') ||
         node.style.visibility==='hidden' || getComputedStyle(node).display==='none')return false;
      if(node===container)break;
    }
    return true;
  }
  function markedRow(rows){
    return rows.find(row=>queueRow(row)) || rows[0];
  }
  const rowTag='ytmusic-player-queue-item';
  const excluded='ytmusic-menu-renderer,ytmusic-like-button-renderer,[download]';
  function queueTarget(row,video){
    const inside=el=>el.closest(rowTag)===row && !el.closest(excluded);
    const watches=[...row.querySelectorAll('a[href*="watch"]')].filter(inside);
    if(watches.some(link=>!video || link.origin!==location.origin || link.pathname!=='/watch' ||
       link.username || link.password || link.hash || (link.target && link.target!=='_self') ||
       new URLSearchParams(link.search).getAll('v').length!==1 || videoId(link.href)!==video))return;
    // Only a play control or this row's title, never a generic first button,
    // the byline, a download, the vote buttons or the overflow menu.
    for(const selector of ['ytmusic-play-button-renderer','#play-button','.song-title, #song-title','.title','a[href*="watch"]']){
      const nodes=[...row.querySelectorAll(selector)].filter(inside);
      if(nodes.length>1)return;
      if(!nodes.length)continue;
      const target=nodes[0];
      const link=target.closest('a[href]');
      if(link && !watches.includes(link))return;
      if(row.contains(target.closest('[disabled],[aria-disabled=true]')))return;
      if(row.contains(target.closest('[inert],[hidden],[aria-hidden=true]')))continue;
      return target;
    }
  }
  // Unique tracks survive rerenders. Repetitions without a video link must
  // stay bound to their exact DOM row, never the nth match or another queue.
  let handles=new Map();
  function readQueue() {
    const raw=[...document.querySelectorAll(rowTag)];
    const active=markedRow(raw.filter(row=>row.hasAttribute('selected'))) ||
      markedRow(raw.filter(row=>row.matches('[play-button-state="playing"]')));
    const container=(active || raw.find(row=>queueRow(row)) || raw[0])?.closest('ytmusic-player-queue');
    const rows=raw.filter(row=>row.closest('ytmusic-player-queue')===container);
    const entries=new Map(),nextHandles=new Map(),counts=new Map();
    function add(row){
      const link=row.querySelector('a[href*="watch"]');
      const artist=label(row.querySelector('.byline, #byline, .subtitle'));
      const titleNode=row.querySelector('.song-title, #song-title, .title') || link;
      const title=label(titleNode);
      if(!title || row.contains(titleNode.closest('[disabled],[aria-disabled="true"],[hidden]')))return;
      const video=videoId(link?.href);
      if(video && entries.has(video)){
        if(row!==active)return;
        entries.delete(video);
      }
      const identity=JSON.stringify([title,artist,lengthOf(row)]);
      counts.set(identity,(counts.get(identity)||0)+1);
      entries.set(video || row,{row,video,identity,item:{title,artist,current:row===active}});
    }
    rows.filter(row=>queueRow(row)).forEach(add);
    const queueFallback=!entries.size && raw.length>0;
    if(queueFallback){
      const index=rows.indexOf(active);
      rows.slice(Math.max(0,index-9),index+21).filter(row=>queueRow(row,true)).forEach(add);
    }
    const all=[...entries.values()];
    const current=all.findIndex(entry=>entry.item.current);
    const start=Math.max(0,current-9);
    const queue=all.slice(start,current+21).map(({row,item,video,identity},index)=>{
      let id=video;
      if(!id){
        const repeated=counts.get(identity)>1;
        const key=repeated?row:identity;
        const last=handles.get(key);
        id=last && last.container===container && last.identity===identity
          ? last.id : 'row-'+crypto.randomUUID();
        nextHandles.set(key,{container,identity,id});
        if(repeated)item.repeated=true;
      }
      const target=queueTarget(row,video);
      return {item:{...item,id,art:thumbnail(row),duration:lengthOf(row),disabled:!target},
        row,target,video,upcoming:start+index>current};
    });
    handles=nextHandles;
    return {queue,queueTotal:all.length,upcomingTotal:all.length-current-1,queueRows:raw.length,queueFallback};
  }

  // The video element can span several songs. Music's slider and time label
  // describe just one. Never infer this song's length from the buffer end.
  function clockValue(text) {
    const parts = text.split(':').map(Number);
    return parts.reduce((seconds, value) => seconds * 60 + value, 0);
  }
  const progressBar = bar => bar?.querySelector('#progress-bar') || document.querySelector('#progress-bar');
  function playerClock(bar) {
    const slider = progressBar(bar);
    const number = name => {
      const text = slider?.getAttribute(name)?.trim();
      return text && /^\d+(?:\.\d+)?$/.test(text) ? Number(text) : NaN;
    };
    const valid = (p,d) => d > 0 && d <= 86400 && p >= 0 && p <= d;
    let position = number('aria-valuenow'), duration = number('aria-valuemax');
    if (valid(position,duration)) return { position, duration };
    const label = bar.querySelector('.time-info');
    const match = clean(label?.textContent).match(/^(\d+(?::[0-5]\d){1,2})\s*\/\s*(\d+(?::[0-5]\d){1,2})$/);
    if (match) {
      position = clockValue(match[1]);
      duration = clockValue(match[2]);
      if (valid(position,duration)) return { position, duration };
    }
    return slider || label ? null : undefined;
  }

  let clock;
  const unknown = { position:0, duration:0 };
  function songTime(media, bar, {id,title,artist,video,metadata,row,fromWatch}) {
    const key=JSON.stringify([id,title]);
    const systemTitle=clean(metadata?.title);
    const raw = media.currentTime;
    const value = playerClock(bar);
    const sameElement = clock?.media === media;
    // A linkless queue row uses the watch URL as its last source of an
    // ID. Browsing away and back can change just that source. Retain the
    // clock only, never fabricate a video ID for a command or a lookup.
    const leaving=clock?.fromWatch && !video && /^\/(?:playlist|library|browse|search|explore)(?:\/|$)/.test(location.pathname);
    const returning=fromWatch && video && video===clock?.watch;
    if(sameElement && clock.key!==key && (leaving || returning) &&
       media.paused && clock.paused && !media.seeking && !clock.pending &&
       row && clock.row===row && title===clock.title && artist && artist===clock.artist &&
       systemTitle===clock.systemTitle && label(row.querySelector('.song-title,#song-title,.title'))===title &&
       media.currentSrc===clock.source && raw===clock.raw && value && clock.last &&
       value.duration===clock.last.duration && value.position===clock.last.position &&
       Math.abs(raw-clock.offset-value.position)<=1.5){
      clock.watch=leaving?clock.video:undefined;
      clock.key=key;
      clock.localized=false;
    }
    // The visible label can be translated in place, even while paused.
    // Keep the proven offset only when both independent clocks and the
    // underlying video and media-session label all agree.
    if(sameElement && clock.key!==key && video && video===clock.video && systemTitle &&
       systemTitle===clock.systemTitle && [clock.title,title].includes(systemTitle) &&
       /\p{Script=Hangul}/u.test(clock.title)!==/\p{Script=Hangul}/u.test(title) &&
       clock.last && value && !clock.pending && value.duration===clock.last.duration &&
       Math.abs(value.position-clock.last.position)<=1 && Math.abs(raw-clock.offset-value.position)<=1.5)
      Object.assign(clock,{key,localized:true});
    if (!sameElement || clock.key !== key) {
      // A replacement video for the same song needs a fresh offset, not
      // the previous-song guard against an unchanged slider label.
      const prior = clock?.key === key ? clock.prior : clock?.last || clock?.prior;
      clock = { media, key, prior, since:Date.now(), hadClock:!!clock?.hadClock, hadSlider:!!clock?.hadSlider,
        replacement:!sameElement && clock?.key===key && !!clock.last && !!clock.hadSlider,
        reused:sameElement && (clock.reused || raw > 1) };
    }
    Object.assign(clock,{title,artist,video,systemTitle,row,fromWatch,raw,paused:media.paused,source:media.currentSrc});
    if (value !== undefined) clock.hadClock = true;
    if (progressBar(bar)) clock.hadSlider = true;
    if (!Number.isFinite(raw) || raw < 0 || media.seeking) return unknown;
    // Standalone players without either Music control still have a native
    // timeline. Once a Music clock has appeared, losing it is not a fallback.
    if (!value) {
      if (clock.hadClock || clock.reused || !Number.isFinite(media.duration) || !(media.duration > 0) || raw > media.duration) return unknown;
      return { position:raw, duration:media.duration, offset:0 };
    }
    const { position, duration } = value;
    const { prior, last, pending } = clock;
    // Title, queue ID and slider attributes can render in different frames.
    // Neither a new max with the old position nor a new title is a clock.
    if (prior) {
      const settling = Date.now() - clock.since < 1200;
      if (position > 2 && (position === prior.position ||
          (settling && Math.abs(position - prior.position) <= 2))) return unknown;
      if (settling && duration === prior.duration && position >= prior.position) return unknown;
    }
    if (last && duration !== last.duration && position + 2 < last.position) {
      clock.resetAt ??= Date.now();
      if (Date.now() - clock.resetAt < 1200) return unknown;
    }
    clock.resetAt = undefined;
    // A newly created video may start at zero in the middle of the same
    // song. Its origin can be later than the origin of the Music slider.
    if (raw + 1 < position && !clock.replacement) return unknown;
    let offset = clock.offset;
    const mapped = raw - offset;
    if (pending) {
      // A seek fires before the slider catches up. Don't learn an offset
      // from the old label or issue a second seek against that label.
      if (Math.abs(position - pending.value) > 1 && Math.abs(mapped - position) > 1) {
        if (Date.now() < pending.until || position === last?.position) return unknown;
      }
      clock.pending = null;
    }
    // The next label may be posted a frame or two after the second turns.
    // Cap interpolation during that lag without adding a second to the offset.
    if (last && position === last.position && duration === last.duration &&
        Math.abs(mapped - position) > 1.5) return unknown;
    if (offset === undefined || mapped < position - .01 || mapped > position + 1.5) {
      // Discontinuities include repeat-one, external seeks and buffer resets.
      // Keep fractional progress between consecutive integer slider samples.
      offset = raw <= position + 1 && raw + 1 >= position ? 0 : raw - position;
    }
    clock.offset = offset;
    clock.prior = null;
    clock.last = value;
    return { position:Math.max(0,Math.min(duration,position + .999,raw - offset)), duration, offset };
  }

  function songIdentity(bar) {
    const metadata = navigator.mediaSession?.metadata;
    const title = label(bar.querySelector('.title')) || clean(metadata?.title);
    const byline = bar.querySelector('.byline');
    const parts = label(byline).split(/\s*[•·]\s*/);
    const artist = parts[0] || clean(metadata?.artist);
    const album = parts[1] || clean(metadata?.album);
    const row = markedRow([...document.querySelectorAll('ytmusic-player-queue-item[selected]')]);
    const current = row?.querySelector('a[href*="watch"]');
    const video = videoId(current?.href) || videoId(location.href);
    const id = video || (title + '|' + artist).slice(0, 210);
    return { metadata, title, artist, album, video, id, row,
      fromWatch:!current && !!video && location.pathname==='/watch' };
  }

  function readPlayer(withQueue=false) {
    const bar = document.querySelector('ytmusic-player-bar');
    const media = document.querySelector('#movie_player video') || document.querySelector('video.html5-main-video') ||
      (document.querySelectorAll('video, audio').length === 1 && document.querySelector('video, audio'));
    if (document.querySelector('#movie_player.ad-showing, #movie_player.ad-interrupting')) {
      clock = { media, key:null, last:bar && playerClock(bar), hadClock:true, hadSlider:!!clock?.hadSlider };
      return null;
    }
    if (!bar || !media) return null;
    const find = selector => bar.querySelector(selector);
    const song = songIdentity(bar);
    const { metadata, title, artist, album, video, id } = song;
    if (!title) return null;
    const art = metadata?.artwork?.at(-1)?.src || image(find('img.image, .image img, yt-img-shadow img, img'));
    const unique=(selector,test=()=>true)=>{
      const matches=[...bar.querySelectorAll(selector)].filter(node=>enabled(node) && test(node) &&
        node.getBoundingClientRect().width>0 && getComputedStyle(node).visibility==='visible');
      const leaves=matches.filter(node=>!matches.some(other=>other!==node && node.contains(other)));
      return leaves.length===1?leaves[0]:null;
    };
    const toggle = regex => unique('ytmusic-toggle-button-renderer, button, tp-yt-paper-icon-button',
      button=>regex.test(button.getAttribute('aria-label') || button.title || ''));
    const controls = {
      playPause: unique('#play-pause-button, .play-pause-button'),
      next: unique('.next-button, #next-button'),
      previous: unique('.previous-button, #previous-button'),
      like: unique('#button-shape-like button, #like-button-renderer #like-button, ytmusic-like-button-renderer #like-button, ytmusic-like-button-renderer .like') ||
        toggle(/^(좋아요|like\b)/i),
      shuffle: unique('.shuffle, #shuffle-button, .shuffle-button') || toggle(/셔플|무작위|랜덤|shuffle/i),
      repeat: unique('.repeat, #repeat-button, .repeat-button') || toggle(/반복|repeat/i)
    };
    const {queue,queueTotal,upcomingTotal,queueRows,queueFallback} = withQueue ? readQueue() : {queue:[]};
    const { position, duration, offset } = songTime(media, bar, song);
    const capabilities = Object.keys(controls).filter(key => enabled(controls[key]));
    capabilities.push('volume');
    if (duration > 0) capabilities.push('seek');
    if (queue.length) capabilities.push('queue');
    const loop = controls.repeat;
    const once = loop?.getAttribute('icon')?.includes('repeat-one') || loop?.hasAttribute('repeat-one') ||
      /repeat one|한 곡/i.test(loop?.getAttribute('aria-label') || '') && pressed(loop);
    const snapshot = {
      touchRequired:navigator.userActivation?.hasBeenActive===false,
      list: new URLSearchParams(location.search).get('list') || '',
      id, title, artist, album, art, hasVideo: !!video, localized: !!clock.localized,
      playing: !media.paused && !media.ended,
      position, duration, timingPending: !duration && (clock.hadClock || clock.reused), volume: media.muted ? 0 : media.volume,
      liked: find('ytmusic-like-button-renderer')?.getAttribute('like-status') === 'LIKE' || pressed(controls.like),
      shuffle: pressed(controls.shuffle),
      repeat: once ? 'one' : (pressed(loop) || loop?.hasAttribute('repeat') ? 'all' : 'off'),
      capabilities,queueTotal,upcomingTotal,queueRows,queueFallback, queue: queue.filter(row => row.upcoming).map(row => row.item),
      history: queue.filter(row => !row.upcoming).map(row => row.item)
    };
    return { media, snapshot, controls, queue, offset };
  }

  // A stitched media buffer is not a song timeline. Let Music resolve its
  // own slider gesture and verify the displayed song time, including when
  // the player replaces the video while fetching an unbuffered range.
  let seekSequence = 0;
  const life=globalThis.edgeLife;
  if(life){
    life.hasSong=()=>{
      const bar=document.querySelector('ytmusic-player-bar');
      return bar && !!songIdentity(bar).title;
    };
    life.cleanup(()=>{seekSequence++;});
    life.player=readPlayer;
  }
  async function seekSlider(player, { id, value, expires = Date.now() + 4200 }) {
    const sequence = ++seekSequence;
    const original = player?.snapshot;
    if (!original || original.id !== id || !original.duration || !Number.isFinite(expires) ||
        !Number.isFinite(value) || value < 0 || value > original.duration) return false;
    const target = Math.min(value, Math.max(0, original.duration - .1));
    const context = () => {
      if (sequence !== seekSequence || Date.now() >= expires) return;
      const bar = document.querySelector('ytmusic-player-bar');
      if (!bar || document.querySelector('#movie_player.ad-showing, #movie_player.ad-interrupting')) return;
      const current = songIdentity(bar);
      if (current.id !== id || current.title !== original.title) return;
      const slider = progressBar(bar);
      const max = slider?.getAttribute('aria-valuemax')?.trim();
      const now = slider?.getAttribute('aria-valuenow')?.trim();
      // During a video replacement the bar may also disappear for a
      // frame. Never click until all values are valid again.
      if (!max || !now) return {};
      if (Number(max) !== original.duration || !/^\d+(?:\.\d+)?$/.test(now) || Number(now) > Number(max)) return;
      return { slider, now:Number(now), max:Number(max) };
    };
    const confirmed = () => {
      const current = context();
      if (!current) return 'stale';
      return Math.abs(current.now - target) <= 1.5 ? 'ok' : 'waiting';
    };
    const verify = slider => new Promise(resolve => {
      // Hidden tabs throttle timers. Observe the actual ARIA update as well.
      const observer = new MutationObserver(() => check(false));
      const timer = setTimeout(() => check(true), Math.min(850, Math.max(0,expires-Date.now())));
      function check(last) {
        const state = confirmed();
        if (!last && state === 'waiting') return;
        clearTimeout(timer);
        observer.disconnect();
        life?.signal.removeEventListener('abort',abort);
        resolve(state);
      }
      life?.signal.addEventListener('abort',abort,{once:true});
      function abort(){clearTimeout(timer);observer.disconnect();resolve('stale');}
      observer.observe(slider,{attributes:true,attributeFilter:['aria-valuenow','aria-valuemax']});
      check(false);
    });
    for (let attempt=0; attempt<2; attempt++) {
      const state = context();
      const track = state?.slider?.querySelector('#sliderBar');
      if (!enabled(track) || !enabled(state.slider)) return false;
      if (attempt && confirmed()==='ok') return true;
      const box = track.getBoundingClientRect();
      if (!(box.width>0 && box.height>0)) return false;
      const clientX = box.left + box.width * target / state.max;
      const clientY = box.top + box.height / 2;
      for (const type of ['mousedown','mouseup','click']) {
        if (context()?.slider !== state.slider || !track.isConnected) return false;
        track.dispatchEvent(new MouseEvent(type,{bubbles:true,composed:true,cancelable:true,view:window,
          clientX,clientY,button:0,buttons:type==='mousedown'?1:0}));
      }
      const outcome = await verify(state.slider);
      if (outcome !== 'waiting') return outcome === 'ok' && confirmed()==='ok';
    }
    return false;
  }

  function apply(player, { id, action, value, expires }) {
    if (expires !== undefined && (!Number.isFinite(expires) || Date.now() >= expires)) return false;
    if (!player || player.snapshot.id !== id || !player.snapshot.capabilities.includes(action)) return false;
    const { media, controls, queue, snapshot } = player;
    if (action === 'seek') {
      // Legacy pages only. Never fall back for an unready or broken slider.
      if (clock.hadSlider || !Number.isFinite(value) || value < 0 || value > snapshot.duration) return false;
      const target = Math.min(value, Math.max(0,snapshot.duration - .1));
      media.currentTime = player.offset + target;
      if (clock.hadClock) clock.pending = { value:target, until:Date.now() + 1800 };
    } else if (action === 'volume') {
      if (!Number.isFinite(value) || value < 0 || value > 1) return false;
      media.volume = value;
      media.muted = value === 0;
    } else if (action === 'queue') {
      const row = queue.find(entry => !entry.item.current && entry.item.id === value);
      if(!row?.target || row.item.disabled || row.target.closest(rowTag)!==row.row)return false;
      if(globalThis.edgeQueueClick)return globalThis.edgeQueueClick(row.target,row.row,row.video);
      // Standalone legacy builds have no album router. Do not activate
      // an anchor that could unload the document.
      if(row.target.closest('a[href]'))row.target.addEventListener('click',e=>e.preventDefault(),{once:true});
      row.target.click();
    } else {
      const button = controls[action];
      const children=[...button.querySelectorAll('button')];
      const choices=children.filter(node=>enabled(node) && node.getBoundingClientRect().width>0 && getComputedStyle(node).visibility==='visible');
      const target=children.length ? (choices.length===1?choices[0]:null) : button;
      if(!target || (action!=='like' && target.closest('ytmusic-like-button-renderer')))return false;
      target.click();
    }
    return true;
  }

  (globalThis.edgeLife?.listen || (fn=>chrome.runtime.onMessage.addListener(fn)))((message, sender, reply) => {
    if (sender.id !== chrome.runtime.id) return;
    try {
      const player = readPlayer(message.type==='snapshot' || message.action==='queue');
      if (message.type === 'snapshot') reply(player?.snapshot || null);
      else if (message.type === 'sleepPause' && Date.now() < message.expires && message.id === player?.snapshot.id) {
        if (!player.media.paused) player.media.pause();
        reply({ok:player.media.paused});
      }
      else if(message.type==='attemptResume'){
        // Never toggle. A playlist link can already have started playback.
        const badge=life?.badge?.();
        const same=p=>p && p.snapshot.id===message.id && (!message.list || p.snapshot.list===message.list);
        if(!same(player) || !badge || badge==='out' || life.docToken!==message.doc)return reply({error:'stale'});
        globalThis.edgeIdentity().then(async scope=>{
          const actual=readPlayer();
          if(!life.active() || !same(actual) || scope!==message.scope || badge!==life.badge() ||
             !(Date.now()<message.expires))return reply({error:'stale'});
          if(actual.media.paused)await actual.media.play();
          reply({ok:true});
        }).catch(e=>reply({denied:e?.name==='NotAllowedError'}));
        return true;
      }
      else if (message.type === 'startSelected' && Date.now() < message.expires &&
          player?.snapshot.id === message.video && player.snapshot.duration && !player.snapshot.playing) {
        player.media.play().then(() => reply({ ok: true }), () => reply({ ok: false }));
        return true;
      }
      else if (message.type === 'command' && message.action === 'seek' && clock?.hadSlider) {
        seekSlider(player,message).then(ok=>reply({ok}),()=>reply({ok:false}));
        return true;
      }
      else if (message.type === 'command') reply({ ok: apply(player, message) });
    } catch {
      reply(message.type === 'snapshot' ? null : { ok: false });
    }
  });

  const hello = event => { if (chrome.runtime.id !== undefined) chrome.runtime.sendMessage({ type: 'player', playing: event?.type==='playing' }).catch(() => {}); };
  document.addEventListener('playing', hello, {capture:true,signal:life?.signal});
  window.addEventListener('pageshow', hello, {signal:life?.signal});
  hello();
})();
