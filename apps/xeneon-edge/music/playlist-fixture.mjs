// Fake Music documents served on the test's private loopback port only.
import {plShelf,menuButton} from './music-dom-fixture.mjs';

const sample = 'PLsample01234', second = 'PLsample05678';
const track = n => ({ title: '음악 ' + n, video: 'abcdefghij' + n });
const lists = [
  { id: sample, title: '첫 번째 목록', songs: [track(1),track(2)] },
  { id: second, title: '두 번째 목록', songs: [track(3)] }
];
const header = '<meta charset="utf-8"><style>ytmusic-responsive-header-renderer,ytmusic-responsive-list-item-renderer,' +
  'ytmusic-two-row-item-renderer,ytmusic-playlist-add-to-option-renderer{display:block}</style>';
export function servePlaylist(req, res, accountNav='') {
  const url = new URL(req.url, 'http://127.0.0.1');
  const id = url.searchParams.get('id') || url.searchParams.get('list');
  const current = lists.find(l => l.id === id);
  let result;
  if (url.pathname === '/library/playlists') {
    result = header + lists.map(list =>
      '<ytmusic-two-row-item-renderer><a href="/playlist?list=' + list.id + '" class="title">' + list.title +
      '</a></ytmusic-two-row-item-renderer>').join('');
  } else if (url.pathname === '/playlist' && current) {
    const rows=current.songs.map(t=>'<ytmusic-responsive-list-item-renderer><div class="title-column">'+
      '<a href="/watch?v='+t.video+'&list='+id+'">'+t.title+'</a></div>'+menuButton("navigator.sendBeacon('/guard/wrong')")+
      '</ytmusic-responsive-list-item-renderer>').join('');
    result=header+plShelf(current.title,rows,current.songs.length);
  } else return false;
  res.writeHead(200, { 'Content-Type': 'text/html; charset=utf-8', 'Cache-Control': 'no-store' });
  res.end(result+accountNav);
  return true;
}

export const playerMenu='<script>document.querySelector("ytmusic-player-bar").insertAdjacentHTML("beforeend",'+
  JSON.stringify(menuButton("navigator.sendBeacon('/guard/playerMenu')"))+')</script>';
