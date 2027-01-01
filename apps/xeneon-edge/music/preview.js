// Interactive, entirely offline sample for layout and touch testing. Never packaged in iCUE.
(() => {
  const palette = [
    ['#0a143a', '#267992', '#ffa97f'], ['#1d134e', '#b75b87', '#ffce91'],
    ['#072c38', '#32987d', '#ffe6a0'], ['#301633', '#e3634c', '#ffd57b'],
    ['#1d2152', '#476bc0', '#caeeff'], ['#20182d', '#964449', '#ffd38d']
  ];
  function cover(index) {
    const [dark, mid, light] = palette[index];
    let seed = 3141 + index;
    const rand = () => (seed = seed * 16807 % 2147483647) / 2147483647;
    const repeat = (n, f) => Array.from({ length: n }, (_, i) => f(i)).join('');
    const moon = 225 + index * 15;
    const art = '<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 600 600" width="600" height="600">' +
      '<defs><linearGradient id="sky" x2="0" y2="1"><stop stop-color="' + dark + '"/><stop offset=".59" stop-color="' + mid +
      '"/><stop offset="1" stop-color="' + light + '"/></linearGradient><radialGradient id="glow"><stop stop-color="#ffebc1" stop-opacity=".7"/>' +
      '<stop offset="1" stop-color="#ffe2b2" stop-opacity="0"/></radialGradient></defs>' +
      '<rect width="600" height="380" fill="url(#sky)"/>' +
      repeat(168, () => '<circle fill="#fff" opacity="' + (.2 + rand() * .8) + '" r="' + (.3 + rand() * 1.3) + '" cx="' + rand() * 600 + '" cy="' + rand() * 300 + '"/>') +
      '<circle cx="' + moon + '" cy="256" r="179" fill="url(#glow)"/><circle cx="' + moon + '" cy="256" r="68" fill="#fff1cb"/>' +
      '<path d="M0 325Q80 280 157 334T300 343T430 305T600 242V397H0Z" fill="' + mid + '" opacity=".72"/>' +
      '<path d="M0 312L100 335 225 381 380 345 440 303 495 295 600 200V399H0Z" fill="' + dark + '" opacity=".65"/>' +
      '<rect width="600" height="225" y="375" fill="' + dark + '"/>' +
      repeat(520, () => '<rect x="' + rand() * 600 + '" y="' + (375 + rand() * 220) + '" height="2" width="' + rand() * 86 + '" fill="' + mid + '" opacity="' + rand() * .55 + '"/>') +
      repeat(120, i => '<rect x="' + (moon - 13 + (rand() - .5) * (.7 * i + 5)) + '" y="' + (375 + i * 1.8) + '" height="1.6" width="' + rand() * 51 + '" fill="#ffd9a0" opacity="' + (1 - i / 140) + '"/>') +
      '<path fill="#090f25" d="M0 273Q40 276 95 339L191 380 0 407ZM600 290L500 340 450 382 600 411ZM0 432L80 475 115 525 287 600H0ZM600 441L408 564 322 600H600Z"/>' +
      '<text x="300" y="92" text-anchor="middle" fill="white" font-size="44" font-family="Georgia,serif" letter-spacing="10">TIDELINE</text>' +
      '<text x="300" y="130" text-anchor="middle" fill="white" font-size="15" font-family="sans-serif" letter-spacing="7">STUDIO 07</text></svg>';
    return 'data:image/svg+xml;charset=utf-8,' + encodeURIComponent(art);
  }

  let songs = ['파도 너머', '여름의 끝', '초록빛 순간', '달이 머문 자리', '유리 정원', '늦은 오후'].map((title, i) => ({
    id: String(i), title, artist: ['서하', '온유리', '모래시계', '서하', '윤슬', '밤산책'][i],
    art: cover(i), duration: 225 + i * 7, liked: false
  }));
  function print(i, name) {
    const [dark, mid, light] = palette[i % palette.length];
    const shapes = [
      '<circle cx="300" cy="291" r="213" fill="url(#fade)"/><path d="M20 340L515 56L348 476Z" fill="#fff" opacity=".6"/>',
      Array.from({ length: 12 }, (_, n) => '<ellipse cx="300" cy="290" rx="91" ry="220" transform="rotate(' +
        n * 15 + ' 300 290)" fill="none" stroke="' + light + '" stroke-width="2.8"/>').join('') +
        '<circle cx="300" cy="290" r="56" fill="' + light + '"/>',
      Array.from({ length: 10 }, (_, n) => '<path d="M-40 ' + (130 + n * 43) + 'q190 -185 350 -54t350 -5v330H-40Z" fill="url(#fade)"/>').join(''),
      '<rect x="146" y="90" width="308" height="401" rx="155" fill="url(#fade)"/><circle cx="300" cy="215" r="58" fill="#fff8d9"/>' +
        Array.from({ length: 14 }, (_, n) => '<path stroke="' + dark + '" stroke-width="' + (.8 * n + 1) + '" d="M100 ' + (310 + 14 * n) + 'h400"/>').join(''),
      Array.from({ length: 9 }, (_, n) => '<rect x="91" y="74" width="418" height="418" rx="20" fill="url(#fade)" transform="translate(300 285) rotate(' +
        (12 * n) + ') scale(' + (1 - n * .09) + ') translate(-300 -285)"/>').join('')
    ];
    return 'data:image/svg+xml,' + encodeURIComponent('<svg xmlns="http://www.w3.org/2000/svg" width="600" height="600">' +
      '<defs><linearGradient id="fade" x1="0" y1="0" x2="0.3" y2="1"><stop stop-color="' + light + '"/><stop offset="1" stop-color="' + mid +
      '"/></linearGradient></defs><rect width="600" height="600" fill="' + dark + '"/>' + shapes[(i - 1) % 5] +
      '<text x="300" y="560" font-family="Georgia" font-size="34" letter-spacing="8" text-anchor="middle" fill="white">' + name + '</text></svg>');
  }
  const albums = [
    ['파도의 선', '서하', 'TIDELINE'], ['한여름의 기록', '온유리', 'SOLSTICE'], ['작은 궤도', '모래시계', 'ORBIT'],
    ['노을 사이로', '서하', 'EMBERS'], ['창가의 밤', '윤슬', 'MIDNIGHT'], ['서울의 잔상', '밤산책', 'REWIND'],
    ['빛의 속도', '모래시계', 'VELOCITY'], ['산책자의 노트', '윤슬', 'FIELD NOTES'], ['다음 계절', '시온', 'MOMENTS']
  ].map(([title, artist, label], index) => ({
    id: String(index), title, artist, savedCount: index % 3 === 2 ? 0 : 2, art: index ? print(index, label) : songs[0].art
  }));
  const titles = [...songs.map(s => s.title), '밤의 끝', '메아리', '작은 빛', '고요한 마음', '한 걸음', '다시, 우리'];
  const tracks = album => Array.from({ length: 8 }, (_, i) => ({
    id: String(i), title: titles[(i + Number(album.id)) % titles.length], artist: album.artist,
    album: album.title, duration: 216 + i * 4, art: album.art, saved: !!album.savedCount && (i === 1 || i === 4)
  }));
  const verse = ['푸른 저녁에 발을 담그고', '멈춘 시계는 그냥 놓아둘래', '멀리 번지는 너의 웃음이',
    '파도 너머로 나를 데려가', '우리 둘만 아는 작은 섬으로', '빛이 닿을 때까지 천천히', '오늘을 조금 더 걷자'];
  let current = 0, pos = 83, volume = .64, shuffle = false, repeat = 'off', playing = true;
  let sampled = Date.now();
  const profiles = new Map();
  let sequence = 0;
  const lists = ['출근길', '주말 드라이브', '밤에 듣는 노래', '나의 플레이리스트', '카페에서', '운동할 때', '새로 찾은 노래'].map((title, i) => ({
    id: 'PLexample' + i, title, art: albums[i + 2].art, songs: tracks(albums[i + 2]).slice(0, 6)
  }));
  lists.push({ id: 'LM', title: '좋아요 표시한 음악', songs: songs.slice(0, 2), art: songs[0].art });
  let activeList='LM';
  const preferences = {recent:lists[0].id};
  const work={items:[]};
  let timer, history=[];
  const kept=new Set(['1']);
  const samples=songs.map((row,i)=>({...row,kind:'song',id:'song'+i}));
  const singers=albums.map((a,i)=>({id:'artist'+i,title:a.artist,artist:'아티스트',art:a.art,kind:'artist'}));
  const records=albums.map(a=>({...a,kind:'album'}));
  let idle = window.parent.location.hash === '#start';
  if (idle) profiles.set(lists[0].id, { id: lists[0].id, pinned: true, version: 'demo' });
  const findList = id => lists.find(list => list.id === id);
  const contents = id => id==='search'?samples:findList(id)?.songs || tracks(albums.find(a => a.id === id));
  const skip = step => {
    current = (current + step + songs.length) % songs.length;
    pos = 0;
  };
  window.edgeDemo = {
    async request(path, { action, value, album, song, id, pinned, photo, name, source, current: actual, recent, shuffle: mix, songs:batchRows, batch, batches, redirect, captured: snapshot }) {
      const now = Date.now();
      pos += playing ? (now - sampled) / 1000 : 0;
      sampled = now;
      if (pos >= songs[current].duration) skip(repeat === 'one' ? 0 : 1);
      if(path==='operations'){
        if(action==='undo'){
          for(const op of work.items)if((op.batch===batch||batches?.includes(op.batch)) && op.status==='undo'){
            op.status='cancelled';op.error='undo';op.finished=now;
          }
          return {ok:true};
        }
        if(action==='create'){
          await this.request('library',{action,name});album=lists.at(-1).id;action='add';
        }
        const from=redirect && work.items.find(i=>i.id===redirect);
        if(from){source=from.source;actual=from.actual;batchRows=[from.row];}
        const captured=from?.captured || (actual && songs.find(item=>item.id===actual));
        const target=findList(album),group='batch'+ ++sequence;
        const ops=(batchRows||[]).map(row=>{
          const track=captured||contents(source||album).find(i=>i.id===row);
          return {action,row,album,source,actual,captured,title:track.title,target:target.title,match:track.title+track.artist,id:'op'+ ++sequence,batch:group,
            status:action==='remove'?'undo':'waiting',until:now+6000};
        });
        work.items.push(...ops);
        for(const op of ops)setTimeout(async()=>{
          if(op.status==='cancelled')return;
          const result=await this.request('library',{action,source,album,song:op.row,current:actual,captured});
          if(from && (!result.error || result.error==='duplicate')){from.redirected=true;const old=findList(from.album);old.songs=old.songs.filter(t=>t.title!==from.title);}
          op.finished=Date.now();op.status=result.error||'done';if(action==='add')preferences.recent=album;
        },action==='remove'?6000:430);
        return {ok:true,ids:ops.map(i=>i.id)};
      }
      if (path==='sleep') {
        timer=value==='cancel'?null:value==='end'?{song:id}:{until:now+value*60000};
        return {ok:true,sleep:timer};
      }
      if (path === 'profiles') {
        if (action === 'preferences') { preferences.recent = recent; return preferences; }
        if (action === 'get') return profiles.get(id) || { photo: '', pinned: false, version: '' };
        if (action === 'save') profiles.set(id, { id, pinned, photo, version: String(++sequence), hasPhoto: !!photo });
        return { items: [...profiles.values()] };
      }
      if (path === 'library') {
        if (action==='history') return {history};
        if (action==='forget') {history=[];return {ok:true};}
        if (action==='suggest') return {items:[...records.slice(0,5).map(a=>({...a,group:'again'})),
          ...lists.slice(0,4).map(a=>({...a,kind:'list',group:'mix'}))]};
        if (action==='find') {
          history=[name,...history.filter(x=>x!==name)].slice(0,12);
          const choices=[...samples,...singers,...records,...lists.map(a=>({...a,kind:'list'}))];
          return {items:choices.filter(a=>(a.title+' '+a.artist).includes(name))};
        }
        if (action==='artist') return {items:[...samples.slice(0,3).map(s=>({...s,group:'top'})),
          ...records.slice(0,3).map(r=>({...r,group:'albums'}))]};
        if (action==='keep'||action==='unkeep') {if(action==='keep')kept.add(album);else kept.delete(album);return {ok:true};}
        if (action==='related') return {items:[records[0],singers[0]]};
        if (action==='dislike') {skip(1);return {ok:true};}
        if (action==='playSong'||action==='radio'||action==='queueNext'||action==='queueLast') {
          const item=actual?songs[current]:contents(source).find(x=>x.id===song);
          if (!item) return {error:'missing'};
          if (action.startsWith('queue')) songs.splice(action==='queueNext'?current+1:songs.length,0,{...item,id:'next'+(++sequence)});
          else {songs=[item,...samples.filter(x=>x.id!==item.id)];current=pos=0;playing=true;idle=false;}
          return {ok:true};
        }
        if (action === 'home') return { items: [lists[0], lists[1], lists[2], findList('LM')] };
        if (action === 'albums') return { items: albums };
        if (action === 'lists') return { items: lists.map(({ id, title, art, songs }) => ({ id, title, art, artist: songs.length + '곡' })) };
        const list = findList(album);
        if (action === 'tracks') return { kept:kept.has(album),items: contents(album).map(t => ({
          ...t, match: t.title + t.artist, saved: !list && t.saved, duration: Math.floor(t.duration / 60) + ':' + String(t.duration % 60).padStart(2, '0')
        })) };
        if (action === 'play'||action==='startList') {
          idle = false;
          activeList=album;
          shuffle = !!mix;
          songs = contents(album).slice();
          current = action==='startList'?0:songs.findIndex(x => x.id === song);
          pos = 0;
          playing = true;
          return { ok: true };
        }
        if (action === 'manage') return { error: 'manual' };
        if (name && lists.some(l => l.title === name)) return { error: 'duplicate' };
        if (action === 'create') lists.push({ id: 'PLnewdemo' + ++sequence, title: name, art: albums[0].art, songs: [] });
        if (action === 'rename') list.title = name;
        if (action === 'delete') lists.splice(lists.indexOf(list), 1);
        if (action === 'add') {
          const item = snapshot || (actual !== undefined ? songs.find(t=>t.id===actual) : contents(source).find(row => row.id === song));
          if (list.songs.some(t => t.title === item.title && t.artist === item.artist)) return { error: 'duplicate' };
          list.songs.push({ ...item, id: String(++sequence + 100) });
        }
        if (['remove', 'top', 'bottom'].includes(action)) {
          const [item] = list.songs.splice(list.songs.findIndex(x => x.id === song), 1);
          if (action === 'top') list.songs.unshift(item);
          if (action === 'bottom') list.songs.push(item);
        }
        return { ok: true };
      }
      if (path === 'lyrics') return { lines: Array.from({ length: 46 }, (_, i) => ({ at: i * 5, text: verse[(i + 1) % verse.length] })) };
      if (path === 'command') {
        if (action === 'playPause') playing = !playing;
        if (action === 'next') skip(shuffle ? 2 : 1);
        if (action === 'previous') skip(-1);
        if (action === 'shuffle') shuffle = !shuffle;
        if (action === 'repeat') repeat = { off: 'all', all: 'one', one: 'off' }[repeat];
        if (action === 'like') songs[current].liked = !songs[current].liked;
        if (action === 'queue') skip(songs.findIndex(x => x.id === value) - current);
        if (action === 'volume') volume = value;
        if (action === 'seek') pos = value;
        return { ok: true };
      }
      return { library: true, operations:true,work, discover:true, sleep:timer, scope: 'preview', preferences, state: idle ? null : { ...songs[current], match: songs[current].title + songs[current].artist,
        position: pos, volume, shuffle, repeat, playing, sampled, list:activeList,
        queue: songs.slice(current + 1).concat(songs.slice(0, current)), history: [{ ...songs[current], current: true }],
        capabilities: ['previous', 'playPause', 'next', 'repeat', 'shuffle', 'like', 'queue', 'volume', 'seek'] } };
    }
  };
})();
