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

export async function lookup({ title, artist, album, duration }, request = fetch) {
  const headers = { 'User-Agent': 'XeneonEdgeMusic/1.0 (personal desktop player)' };
  const options = { headers, signal: AbortSignal.timeout(8000), redirect: 'error' };
  const params = new URLSearchParams({
    track_name: title, artist_name: artist, album_name: album, duration: String(Math.round(duration))
  });
  let result;
  if (album && duration) {
    const response = await request('https://lrclib.net/api/get?' + params, options);
    if (response.ok) result = await response.json();
    else if (response.status !== 404) throw new Error('lyrics unavailable');
  }
  if (!result) {
    params.delete('album_name');
    params.delete('duration');
    const response = await request('https://lrclib.net/api/search?' + params, options);
    if (!response.ok) throw new Error('lyrics unavailable');
    const normalize = value => value?.toLowerCase().replace(/[\s\p{P}]/gu, '');
    result = (await response.json()).filter(track =>
      normalize(track.trackName) === normalize(title) &&
      normalize(track.artistName) === normalize(artist) &&
      (!duration || Math.abs(track.duration - duration) < 4)
    ).sort((a, b) => Number(!!b.syncedLyrics) - Number(!!a.syncedLyrics))[0];
  }
  const lines = parseLrc(result?.syncedLyrics || '');
  return { lines, plain: lines.length ? '' : (result?.plainLyrics || '').slice(0, 30000) };
}
