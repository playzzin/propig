// No account or persistent cache. Requests are made only after an explicit touch.
export function parseLrc(text) {
  const lines = [];
  for (const row of text.split(/\r?\n/)) {
    const matches = [...row.matchAll(/\[(\d{1,3}):(\d{2})(?:[.:](\d{1,3}))?\]/g)];
    const content = row.slice((matches.at(-1)?.index ?? 0) + (matches.at(-1)?.[0].length || 0)).trim();
    if (!content) continue;
    for (const [, min, sec, fraction] of matches) {
      if (Number(sec) >= 60) continue;
      lines.push({ at: 60 * Number(min) + Number(sec) + Number('0.' + (fraction || '0')), text: content.slice(0, 320) });
    }
  }
  return lines.sort((a, b) => a.at - b.at).slice(0, 600);
}

const normalized = value => typeof value === 'string' ?
  value.normalize('NFKC').toLowerCase().replace(/[\s\p{P}]/gu, '') : '';
const credits = value => value.normalize('NFKC').split(/\s*(?:,|&)\s*|\s+(?:및|x|feat\.?)\s+/i).map(s=>s.trim());
const firstName = value => credits(value)[0];
const sameCredits = (a,b) => {
  const left=credits(a),right=credits(b);
  return left.length===right.length && left.every((name,i)=>normalized(name) && normalized(name)===normalized(right[i]));
};
const empty = () => ({ lines: [], plain: '' });

function content(row) {
  const lines = parseLrc(typeof row?.syncedLyrics === 'string' ? row.syncedLyrics : '');
  const plain = typeof row?.plainLyrics === 'string' ? row.plainLyrics.trim().slice(0, 30000) : '';
  return lines.length || plain ? { lines, plain: lines.length ? '' : plain } : null;
}

// Treat alternate names as complete labels, never as substrings. A version
// qualifier stays attached to its title. Production credits are not aliases.
const version = /^(?:inst(?:rumental)?|live|remix|acoustic|karaoke|mr|cover|demo|remaster(?:ed)?|라이브|반주|연주곡)(?:$|[\s.,/-])|(?:^|\s)(?:ver\.?|version|mix|remix|live|mr|버전)$|^(?:part|pt|파트)\.?\s*\d/i;
const editionYear = /^(?:19|20)\d{2}$/;
const credit = /^(?:prod(?:uced)?|feat|ft|with|mv|official|music video)(?:$|[\s.:])/i;
function names(value, track=false) {
  const text = value.normalize('NFKC');
  const parts=[],years=new Set(),stack=[{body:''}];
  const full=()=>({main:text,aliases:[],locked:true,keys:new Set([normalized(text)].filter(Boolean))});
  // An alternate title may have its own edition year. Do not lift a
  // nested qualifier, another year or an incomplete group into an alias.
  for(const c of text){
    if(c==='(' || c==='[')stack.push({end:c==='('?')':']',body:''});
    else if(c===')' || c===']'){
      if(stack.at(-1).end!==c)return full();
      const part=stack.pop().body.replace(/\s+/g,' ').trim();
      if(track && editionYear.test(part))years.add(part);
      else if(stack.length>1 || (track && version.test(part)))return full();
      else if(part && !credit.test(part))parts.push(part);
      stack.at(-1).body+=' ';
    }else stack.at(-1).body+=c;
  }
  if(stack.length!==1 || years.size>1)return full();
  const main=stack[0].body.replace(/\s+/g,' ').trim() || text;
  const [year]=years;
  return { main, aliases:parts, year, locked:false, keys: new Set([main, ...parts].map(normalized).filter(Boolean)) };
}
const overlaps = (a,b) => [...a].some(name=>b.has(name));
const scripts = [/\p{Script=Hangul}/u, /\p{Script=Latin}/u, /\p{Script=Han}/u,
  /[\p{Script=Hiragana}\p{Script=Katakana}]/u, /\p{Script=Cyrillic}/u];
function artistMatch(wanted, actual) {
  // A shared romanization must not hide two conflicting Korean names.
  for (const script of scripts) {
    const left = [...wanted].filter(name=>script.test(name));
    const right = [...actual].filter(name=>script.test(name));
    if (left.length && right.length && !left.some(name=>right.includes(name))) return 'different';
  }
  if (overlaps(wanted,actual)) return 'same';
  const recognized = keys => [...keys].some(name=>scripts.some(script=>script.test(name)));
  return recognized(wanted) && recognized(actual) ? 'unverified' : 'different';
}

function untimed(row, lyrics) {
  const plain = (typeof row.plainLyrics==='string' && row.plainLyrics.trim()) ||
    lyrics.lines.map(line=>line.text).join('\n');
  const label = value => value.replace(/\s+/g,' ').trim().slice(0,240);
  return {lines:[], plain:plain.slice(0,30000), catalog:{title:label(row.trackName),artist:label(row.artistName)}};
}

// A bilingual catalogue credit supplied in the review. This changes one
// search term only, never the title/artist/duration checks on a response.
const artistHints = new Map([['아이유','IU']]);
// Reviewed pairs of public catalogue labels, not a general translation
// rule. Require the full billing, edition and clock for cross-label hits.
const bilingual=[
  {title:'오늘도 빛나는 너에게',artist:'이영현, 박민혜',english:'To You My Light',credit:'Lee Young Hyun, Park Min Hye'},
  {title:'밤 하늘의 별을',compact:'밤하늘의 별을',artist:'경서',english:'Shiny Star',credit:'KyoungSeo',year:'2020'}
];
function recording(song,artist){
  if(song.locked || song.aliases.length)return;
  return bilingual.find(r=>song.year===r.year && (
    (normalized(song.main)===normalized(r.title) && sameCredits(artist,r.artist)) ||
    (normalized(song.main)===normalized(r.english) && sameCredits(artist,r.credit))));
}
const korean = value=>/\p{Script=Hangul}/u.test(value);
const latin = value=>/\p{Script=Latin}/u.test(value) && !korean(value);
export function localizedPair(a,b){
  const english=x=>latin(x.title) && latin(firstName(x.artist));
  const hangul=x=>korean(x.title) && korean(firstName(x.artist));
  const left=names(a.title,true),right=names(b.title,true);
  if(left.locked || right.locked || left.year!==right.year || credits(a.artist).length!==credits(b.artist).length)return false;
  if([a,b].some(x=>/(?:^|\s)(?:part|pt|파트)\.?\s*\d|(?:^|\s)(?:live|remix|mr|inst\.?|반주)$/i.test(x.title)))return false;
  return (english(a) && hangul(b)) || (hangul(a) && english(b));
}

export async function lookup({ title, artist, album, duration }, request = fetch, signal, report = () => {}, budget) {
  const found = (route,result) => { report(result?route:'missing'); return result || empty(); };
  if (!title || !artist) return found('missing');
  const headers = { 'User-Agent': 'XeneonEdgeMusic/1.8 (personal desktop player)' };
  const timeout = AbortSignal.timeout(8000);
  const options = { headers, signal: signal ? AbortSignal.any([timeout, signal]) : timeout, redirect: 'error' };
  const responses = new Map();
  async function read(method, params) {
    const url = 'https://lrclib.net/api/' + method + '?' + new URLSearchParams(params);
    if (responses.has(url)) return responses.get(url);
    if (responses.size >= 4 || (budget && budget.left<=0)) return [];
    options.signal.throwIfAborted();
    if(budget)budget.left--;
    const response = await request(url, options);
    if (response.status !== 404 && !response.ok) throw new Error('lyrics unavailable');
    const data = response.ok ? await response.json() : [];
    const rows = Array.isArray(data) ? data : [data];
    responses.set(url, rows);
    return rows;
  }
  const known = Number.isFinite(duration) && duration > 0;
  const primary = firstName(artist);
  const song = names(title,true), singer = names(primary);
  const stripped = song.main;
  const label=recording(song,artist);
  if (!song.keys.size || !singer.keys.size) return found('missing');

  // Hold weaker matches until the last search. A later result can have the
  // right length or reveal another singer with the same translated title.
  const candidates = [];
  function collect(rows, source) {
    for (const row of rows) {
      if (typeof row?.trackName!=='string' || typeof row.artistName!=='string' || row.instrumental) continue;
      const track = names(row.trackName,true);
      if(song.year && track.year && song.year!==track.year)continue;
      const distance = known && Number.isFinite(row.duration) && row.duration>0 ? Math.abs(row.duration-duration) : Infinity;
      if(label && normalized(track.main)===normalized(label.english)){
        if(track.locked || track.year!==label.year || distance>3 || !sameCredits(row.artistName,label.credit) ||
           track.aliases.some(a=>normalized(a)!==normalized(label.title)))continue;
        const lyrics=content(row);
        const route=sameCredits(artist,label.credit)?(source==='get'?'get':'exact'):'bilingual';
        if(lyrics)candidates.push({row,lyrics,performer:singer,route,distance,fits:true});
        continue;
      }
      if (!overlaps(song.keys,track.keys)) continue;
      const lead = firstName(row.artistName);
      const performer = names(lead);
      const relation = artistMatch(singer.keys,performer.keys);
      if (relation==='different') continue;
      if(label && relation==='unverified')continue;
      const sameTitle = normalized(row.trackName)===normalized(title);
      const sameArtist = sameCredits(row.artistName,artist);
      const exact = sameTitle && sameArtist;
      const alias = song.aliases.length || track.aliases.length ||
        (relation==='same' && (singer.aliases.length || performer.aliases.length));
      // One shortened credit is useful only for a close match. Two
      // different duet credits cannot be identified by the lead alone.
      if (!sameArtist && primary!==artist && lead!==row.artistName) continue;
      if (!sameArtist && (primary!==artist || lead!==row.artistName) && distance>3) continue;
      if (!Number.isFinite(distance) && !exact && !(alias && relation==='same')) continue;

      let route;
      if (exact) route = source==='get' ? 'get' : 'exact';
      else if (alias) route = 'alias';
      else if (relation==='unverified') {
        // With no translated label, keep the old title-only two-second bound.
        if (source!=='titleOnly' || !(sameTitle || normalized(row.trackName)===normalized(stripped)) || distance>2) continue;
        route = 'titleOnly';
      } else route = source==='query' ? 'query' : sameTitle ? 'primary' : 'stripped';

      const lyrics = content(row);
      if (!lyrics) continue;
      const fits = distance <= (route==='titleOnly' ? 2 : 3);
      // A full artist match on a printed translation is stronger than a
      // guess made only because the performer's script differs.
      const credited=route==='alias' && sameArtist && fits && lyrics.lines.length>0 &&
        !track.locked && track.aliases.some(a=>normalized(a)===normalized(stripped));
      candidates.push({row,lyrics,performer,route,distance,fits,credited});
    }
  }
  function best(directOnly=false) {
    if (!candidates.length) return;
    const explicit=candidates.filter(c=>c.credited).sort((a,b)=>a.distance-b.distance)[0];
    if(explicit && candidates.every(c=>normalized(c.row.trackName)===normalized(explicit.row.trackName)))return explicit;
    // Require a single recorded name that links every spelling. Never infer
    // that two unrelated performers are the same based on song length.
    const singers = candidates.map(c=>c.performer.keys);
    const anchor = singers.reduce((a,b)=>a.size>=b.size?a:b);
    if (singers.some(keys=>artistMatch(anchor,keys)!=='same')) return;
    const syncedFirst = (a,b) => Number(!!b.lyrics.lines.length)-Number(!!a.lyrics.lines.length);
    if (directOnly) return candidates.filter(c=>c.fits && c.route!=='alias' && c.route!=='titleOnly')
      .sort((a,b)=>syncedFirst(a,b) || a.distance-b.distance)[0];
    return candidates.sort((a,b)=>a.distance-b.distance || syncedFirst(a,b))[0];
  }
  function finish(hit) {
    if (!hit) return found('missing');
    if (!hit.fits) return found('aliasPlain',untimed(hit.row,hit.lyrics));
    return found(hit.route,hit.lyrics);
  }
  // A confirmed video can first show English metadata and later switch to
  // Korean. Re-use the final search slot for the new spelling; no second
  // four-request waterfall. The candidate must match the new names.
  if(budget?.translated){
    if(latin(title) && latin(primary))collect(await read('search',{q:stripped}),'query');
    else collect(await read('search',{track_name:stripped}),'titleOnly');
    const hit=best();
    if(hit?.fits && hit.route!=='titleOnly')return found('localized',hit.lyrics);
    return finish(hit);
  }
  const full = { track_name:title, artist_name:artist };
  if (album && known && !(label?.compact && budget?.left<4)) {
    collect(await read('get',{...full,album_name:album,duration:String(Math.round(duration))}),'get');
    const hit = best();
    if (hit?.route==='get' && hit.fits) return finish(hit);
  }
  if(known && label?.compact){
    // Indexed without the year or without the internal space. Leave room
    // for the title alone (nested bilingual editions) even with an album.
    collect(await read('search',{track_name:label.title,artist_name:label.artist}),'stripped');
    let hit=best(true);
    if(hit?.lyrics.lines.length)return finish(hit);
    collect(await read('search',{track_name:label.title}),'titleOnly');
    hit=best();
    if(hit?.fits && hit.lyrics.lines.length)return finish(hit);
    collect(await read('search',{q:label.compact+' '+label.artist}),'query');
    return finish(best());
  }
  // An early response with no clock can be followed by a timed request.
  // Do not spend another slot repeating the identical empty search.
  const exactRows=budget?.emptyExact?[]:await read('search',full);
  if(!known && budget && !exactRows.length)budget.emptyExact=true;
  collect(exactRows,'exact');
  let hit = best(true);
  if (hit) return finish(hit);
  if (!known) return finish(best());

  // A same-video label observed by the bridge, never an arbitrary widget
  // parameter. An English title alone cannot identify a recording.
  const alternate=budget?.alternate;
  if(alternate && latin(alternate.title) && localizedPair({title,artist},alternate)){
    const rows=await read('search',{q:alternate.title});
    const matches=[];
    for(const row of rows){
      if(row?.instrumental || typeof row?.artistName!=='string' || !sameCredits(row.artistName,alternate.artist) ||
        normalized(row.trackName)!==normalized(alternate.title) || !Number.isFinite(row.duration) ||
        row.duration<=0 || Math.abs(row.duration-duration)>3)continue;
      const lyrics=content(row);
      if(lyrics)matches.push({lyrics,distance:Math.abs(row.duration-duration)});
    }
    const bestMatch=matches.sort((a,b)=>Number(!!b.lyrics.lines.length)-Number(!!a.lyrics.lines.length) || a.distance-b.distance)[0];
    if(bestMatch)return found('observed',bestMatch.lyrics);
  }
  if(label){
    collect(await read('search',{q:label.english}),'query');
    hit=best(true);
    if(hit)return finish(hit);
  } else if (song.aliases.length) {
    collect(await read('search',{track_name:song.aliases[0]}),'titleOnly');
  } else if (primary!==artist || stripped!==title) {
    collect(await read('search',{track_name:stripped,artist_name:primary}),'stripped');
    hit = best(true);
    if (hit) return finish(hit);
  }
  // Reserve the final request for the title alone. Prefer the printed
  // Korean subtitle over guessing a romanization for an artist.
  if (responses.size<3 && (!budget || budget.left>1) && /\p{Script=Hangul}/u.test(stripped) && !song.aliases.length) {
    const hint=artistHints.get(primary);
    collect(await read('search',{track_name:'('+stripped+')',...(hint?{artist_name:hint}:{})}),'query');
  }
  const english=latin(title) && latin(primary);
  const reserve=budget?.reserve && english;
  if (responses.size<3 && (!budget || budget.left>1)) {
    collect(await read('search',{q:english?stripped:stripped+' '+primary}),'query');
    hit = best(true);
    if (hit) return finish(hit);
  }
  if(reserve && budget.left===1 && !candidates.length){
    // Use the title-only fallback on an explicit retry if no translation arrives.
    return found('missing');
  }
  collect(await read('search',{track_name:stripped}),'titleOnly');
  return finish(best());
}
