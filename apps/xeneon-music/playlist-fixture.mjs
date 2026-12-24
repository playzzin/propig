// Fake Music documents served on the test's private loopback port only.
import assert from 'node:assert/strict';

const sample = 'PLsample01234', second = 'PLsample05678';
const track = n => ({ title: '음악 ' + n, video: 'abcdefghij' + n });
const lists = [
  { id: sample, title: '첫 번째 목록', songs: [track(1),track(2)] },
  { id: second, title: '두 번째 목록', songs: [track(3)] }
];
let writes = 0;
const markup = (title, menu) => '<button aria-label="' + title + '" onclick="' + menu + '">' + title + '</button>';
const header = '<meta charset="utf-8"><style>ytmusic-responsive-header-renderer,ytmusic-responsive-list-item-renderer,' +
  'ytmusic-two-row-item-renderer,ytmusic-playlist-add-to-option-renderer{display:block}</style>';
function dialogs(list) {
  return '<script>var record=' + JSON.stringify(list) + ';' +
    'function send(action,value){fetch("/changes/"+action+"?value="+encodeURIComponent(value||"")+"&id="+(record?.id||""));' +
    'document.querySelector("[role=dialog],[role=menu]")?.remove()}' +
    'function popup(html,type="dialog"){document.querySelector("[role=menu]")?.remove();var d=document.createElement("div");' +
    'd.setAttribute("role",type);d.innerHTML=html;document.body.append(d)}' +
    'function openForm(edit){popup(\'<input aria-label="제목"><span id="privacy">비공개</span><button>\'+(edit?"저장":"만들기")+"</button>");' +
    'var input=document.querySelector("input");input.value=edit?record.title:"";' +
    'document.querySelector("[role=dialog] button").onclick=()=>send(edit?"rename":"create",input.value)}' +
    'function del(){popup(record.title+" 재생목록을 삭제할까요?<button>삭제</button>");' +
    'document.querySelector("[role=dialog] button").onclick=()=>send("delete")}' +
    'function showMenu(i){var options=i==null?["재생목록 수정","재생목록 삭제"]:["재생목록에서 삭제","맨 위로 이동","맨 아래로 이동"];' +
    'popup(options.map(s=>\x27<button role="menuitem">\x27+s+"</button>").join(""),"menu");' +
    'document.querySelectorAll("[role=menuitem]").forEach((b,j)=>b.onclick=()=>i==null?(j?del():openForm(true)):send(["remove","top","bottom"][j],i))}' +
    '</script>';
}
export function servePlaylist(req, res) {
  const url = new URL(req.url, 'http://127.0.0.1');
  const id = url.searchParams.get('id') || url.searchParams.get('list');
  const current = lists.find(l => l.id === id);
  let result;
  if (url.pathname === '/library/playlists') {
    result = header + markup('새 재생목록', 'openForm(false)') + lists.map(list =>
      '<ytmusic-two-row-item-renderer><a href="/playlist?list=' + list.id + '" class="title">' + list.title +
      '</a></ytmusic-two-row-item-renderer>').join('') + dialogs(null);
  } else if (url.pathname === '/playlist' && current) {
    result = header + '<ytmusic-responsive-header-renderer><h1>' + current.title + '</h1>' +
      markup('더보기', 'showMenu()') + '</ytmusic-responsive-header-renderer><ytmusic-shelf-renderer>' +
      current.songs.map((t, i) => '<ytmusic-responsive-list-item-renderer><div class="title-column">' +
        '<a href="/watch?v=' + t.video + '&list=' + id + '">' + t.title + '</a></div>' + markup('더보기', 'showMenu(' + i + ')') +
        '</ytmusic-responsive-list-item-renderer>').join('') + '</ytmusic-shelf-renderer>' +
      (!current.songs.length ? '<ytmusic-message-renderer>빈 목록</ytmusic-message-renderer>' : '') + dialogs(current);
  } else if (url.pathname.startsWith('/changes/')) {
    ++writes;
    const op = url.pathname.split('/').pop(), value = url.searchParams.get('value');
    if (op === 'create') lists.push({ id: 'PLfresh000000', title: value, songs: [] });
    if (op === 'rename') current.title = value;
    if (op === 'delete') lists.splice(lists.indexOf(current), 1);
    if (['remove','top','bottom'].includes(op)) {
      const [song] = current.songs.splice(Number(value), 1);
      if (op === 'top') current.songs.unshift(song);
      if (op === 'bottom') current.songs.push(song);
    }
    if (op === 'add') current.songs.push({ video: 'abc123DEF45', title: '별빛 산책' });
    result = '';
  } else return false;
  res.writeHead(200, { 'Content-Type': 'text/html; charset=utf-8', 'Cache-Control': 'no-store' });
  res.end(result);
  return true;
}

export const playerMenu = '<script>var bar=document.querySelector("ytmusic-player-bar");' +
  'var more=document.createElement("button");more.textContent="더보기";bar.append(more);more.onclick=()=>{' +
  'const m=document.createElement("div");m.setAttribute("role","menu");m.innerHTML=\x27<button role="menuitem">재생목록에 추가</button>\x27;' +
  'document.body.append(m);m.querySelector("button").onclick=()=>{m.setAttribute("role","dialog");' +
  'm.innerHTML=\x27<ytmusic-playlist-add-to-option-renderer><a class="title" href="/playlist?list=' +
  second + '">두 번째 목록</a></ytmusic-playlist-add-to-option-renderer>\x27;' +
  'm.firstChild.onclick=()=>{fetch("/changes/add?id=' + second + '");m.remove()}}}</script>';

export async function checkPlaylists(p) {
  const hit = selector => p.locator(selector).click({ timeout: 18000 });
  const choose = name => p.getByRole('button', { name, exact: true }).click({ timeout: 18000 });
  const expect = text => p.getByText(text, { exact: true }).first().waitFor({ timeout: 22000 });
  const primary = () => hit('#dialogActions .primary');
  const finished = () => p.locator('#collectionDialog').waitFor({ state: 'hidden', timeout: 22000 });
  await p.setViewportSize({ width: 1688, height: 696 });
  await hit('#quickSave');
  await choose('두 번째 목록');
  await finished();
  assert.equal(await p.locator('#openAlbums').isEnabled(), true);
  await expect('✓ 두 번째 목록에 담았어요.');
  assert.equal(lists[1].songs[1]?.title, '별빛 산책');
  await hit('#quickSave');
  assert.match(await p.locator('.listChoice').first().textContent(), /두 번째 목록최근/);
  assert.equal(await p.locator('.listChoice').count(), 2);
  await hit('#cancelDialog');
  await hit('#openAlbums');
  await p.locator('.albumTile').first().waitFor();
  await hit('#viewLists');
  await expect('3개');
  await expect('좋아요 표시한 음악');
  const firstCover = p.locator('.albumTile').filter({ hasText: '첫 번째 목록' }).locator('img');
  await firstCover.and(p.locator('[src="https://i.ytimg.com/vi/abcdefghij1/hqdefault.jpg"]')).waitFor();
  await p.locator('.albumTile').filter({ hasText: '좋아요 표시한 음악' }).click();
  await expect('1곡');
  assert.equal(await p.locator('#editList').isVisible(), false);
  assert.equal(await p.locator('.songMore').count(), 0);
  assert.equal(await p.locator('.trackRow[aria-current=true]').count(), 1);
  await hit('#albumBack');
  await p.locator('.albumTile').nth(1).click();
  await expect('2곡');
  await hit('#profileAlbum');
  const png = await p.evaluate(() => {
    const canvas = document.createElement('canvas');
    canvas.width = 90; canvas.height = 55;
    canvas.getContext('2d').fillRect(0, 0, 90, 55);
    return canvas.toDataURL().split(',')[1];
  });
  await p.locator('#dialogBody input[type=file]').setInputFiles({
    name: 'fixture.png', mimeType: 'image/png', buffer: Buffer.from(png, 'base64')
  });
  await p.locator('.profilePreview[src^="data:image/jpeg"]').waitFor();
  await hit('.pinChoice'); await primary(); await finished();
  await hit('#albumBack');
  assert.match(await p.locator('.albumTile').first().textContent(), /두 번째 목록/);
  await p.locator('.albumTile:first-child .albumImage[src^="data:image/jpeg"]').waitFor();
  await hit('#newList'); await p.locator('.listName').fill('새로운 목록'); await primary();
  await expect('4개');
  const emptyCover = p.locator('.albumTile').filter({ hasText: '새로운 목록' }).locator('img');
  const svg = decodeURIComponent(await emptyCover.getAttribute('src'));
  assert.ok(svg.startsWith('data:image/svg+xml,') && svg.includes('&#' + '새'.codePointAt(0) + ';') && svg.includes('hsl('));
  await p.locator('.albumTile').filter({ hasText: '새로운 목록' }).click();
  await expect('0곡'); await hit('#editList'); await choose('이름 변경');
  await p.locator('.listName').fill('수정한 목록'); await primary(); await expect('수정한 목록');
  await p.locator('.albumTile').filter({ hasText: '수정한 목록' }).click();
  await expect('0곡'); await hit('#editList'); await choose('재생목록 삭제');
  await choose('취소'); assert.equal(lists.length, 3);
  await hit('#editList'); await choose('재생목록 삭제'); await hit('#dialogActions .danger'); await expect('3개');
  await p.locator('.albumTile').filter({ hasText: '첫 번째 목록' }).click(); await expect('2곡');
  await p.locator('.songMore').last().click(); await choose('맨 위로 이동'); await primary(); await finished();
  await p.locator('.trackRow').first().waitFor();
  assert.match(await p.locator('.trackRow').first().textContent(), /음악 2/);
  await p.locator('.songMore').first().click(); await choose('이 목록에서 빼기'); await hit('#dialogActions .danger');
  await expect('1곡'); assert.equal(lists[0].songs[0].title, '음악 1');
  assert.equal(writes, 6);
  await hit('#albumBack'); await hit('#viewRecords'); await p.locator('.albumTile').first().waitFor();
  await hit('#closeAlbums');
  console.log('PASS playlist create, rename, current track add, move, remove, delete/cancel, JPEG and pinning');
}
