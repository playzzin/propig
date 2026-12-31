// Only the private loopback Music fixture. Never include a real profile value in diagnostics.
import {plShelf} from './music-dom-fixture.mjs';
import assert from 'node:assert/strict';
import { createHash } from 'node:crypto';
import { playerMenu } from './playlist-fixture.mjs';
import { resolve } from 'node:path';

const fixtureImageSuffix='OnlyFakeProfileCharactersForOfflineTests';
const image=part=>'https://yt3.ggpht.com/'+part+fixtureImageSuffix;
const scope=part=>createHash('sha256').update('edge-shelf-v1|'+image(part)).digest('hex');
const profile=part=>'<ytmusic-nav-bar><div><ytmusic-settings-button><yt-icon-button><button>'+
  '<yt-img-shadow><img id="img" width="30" height="30" src="'+image(part)+'=s88-c-k-c0x00ffffff-no-rj"></yt-img-shadow>'+
  '</button></yt-icon-button></ytmusic-settings-button></div></ytmusic-nav-bar>';
const empty='<ytmusic-nav-bar></ytmusic-nav-bar>';
const first='abc123DEF45',next='uvw123XYZ89',list='PLsample05678',artist='UCabcdefghijklmnopqrstuv';
const song=(id,title)=>'<ytmusic-responsive-list-item-renderer><div class="title-column">'+
  '<a class="title" href="/watch?v='+id+'">'+title+'</a></div><div class="flex-column">예시 가수</div></ytmusic-responsive-list-item-renderer>';
const search=song(next,'새 노래');
const album='<ytmusic-two-row-item-renderer><a class="title" href="/browse/MPRE141album">찾은 앨범</a></ytmusic-two-row-item-renderer>';
const lists='<ytmusic-two-row-item-renderer><a class="title" href="/playlist?list='+list+'">두 번째 목록</a></ytmusic-two-row-item-renderer>';
const blank='<ytmusic-message-renderer>빈 목록</ytmusic-message-renderer>';

export async function recovery({context,pages,base,widget,silentPlayer,playbackLinks,state,nav}) {
  const music=await context.newPage();
  const p=await context.newPage();
  p.setDefaultTimeout(13500);
  const q=css=>p.locator(css), hit=css=>q(css).click();
  const has=(css,text)=>q(css).filter({hasText:text}).first().waitFor();
  const hide=css=>q(css).waitFor({state:'hidden'});
  const menu=async name=>{await hit('#moreNow');await p.getByRole('button',{name,exact:true}).click();};
  async function until(fn,why,limit=11000) {
    const end=Date.now()+limit;
    while (Date.now()<end) {
      if (fn(await state())) return;
      await p.waitForTimeout(120);
    }
    assert.fail(why);
  }
  if(process.env.EDGE_TRACE) p.on('response',async response=>{
    if (response.url().endsWith('/library')) {
      const r=await response.json().catch(()=>({}));
      console.log('recovery',response.request().postDataJSON().action,r.error??r.items?.length??r.ok);
    }
  });
  const replaceNav=async markup=>{
    nav(markup);
    await music.evaluate(text=>{document.querySelector('ytmusic-nav-bar').outerHTML=text;},markup);
  };
  let writes=0;
  music.on('request',request=>{
    if (request.url()===base+'/fake-141-write') {
      writes++;
      pages.set('/playlist?list='+list,plShelf('두 번째 목록',song(first,'별빛 산책'),1));
    }
  });
  let open=0, peak=0;
  const count=tab=>{peak=Math.max(peak,++open);tab.once('close',()=>open--);};
  context.on('page',count);
  const player=silentPlayer(first,'별빛 산책')
    .replace('/channel/artist','/channel/'+artist).replace('/browse/album','/browse/MPRE141album')
    .replace('data-action="like"','data-action="like" onclick="this.setAttribute(\'aria-pressed\',\'true\')"')+
    playerMenu.replace('/changes/add?id='+list,'/fake-141-write');
  pages.set('/watch?v='+first,player);
  pages.set('/library/albums',album);
  pages.set('/library/songs',blank);
  pages.set('/library/playlists',lists);
  pages.set('/browse/MPRE141album','<ytmusic-shelf-renderer>'+search+'</ytmusic-shelf-renderer>');
  pages.set('/playlist?list='+list,plShelf('두 번째 목록','',0));
  pages.set('/fake-141-write','');
  pages.set('/search?q=demo',search);
  pages.set('/channel/'+artist,'<ytmusic-shelf-renderer><h2>인기곡</h2>'+search+'</ytmusic-shelf-renderer>');
  nav(empty);
  await music.goto(base+'/watch?v='+first);
  await p.setViewportSize({width:1688,height:696});
  await p.goto(widget);
  await has('#song','별빛 산책');
  await until(s=>s.scope.startsWith('temp-') && s.checking,'new document must start locked');
  const initial=(await state()).scope;
  const blockedLike=p.waitForResponse(r=>r.url().endsWith('/command'));
  await hit('[data-action=like]');
  assert.equal((await blockedLike).status(),409);
  assert.equal(await music.locator('[data-action=like]').getAttribute('aria-pressed'),'false');
  await until(s=>s.scope===initial&&!s.checking,'temporary document grace did not elapse');
  // Even after eight seconds, an unconfirmed player cannot open a reader or edit.
  await hit('#openAlbums');
  await has('#shelfBody','계정을 확인하지 못했어요');
  assert.ok(!(await q('#shelfBody').textContent()).includes('편집할 수'));
  await hit('#closeAlbums');
  assert.equal(await q('#quickSave,#workBar').count(),0);assert.equal(writes,0);
  await menu('취침 타이머');await p.getByRole('button',{name:'60분',exact:true}).click();
  await q('#timerBadge').waitFor();
  const untilTime=(await state()).sleep.until;
  await music.reload();
  await until(s=>s.scope.startsWith('temp-') && s.scope!==initial && s.checking,'navigation did not re-lock edits');
  assert.equal((await state()).sleep.until,untilTime);
  await p.reload();
  await q('#timerBadge').waitFor();
  // A new player without a confirmed identity cannot return another user's
  // search results or history. The timer remains independent of the reader.
  assert.equal((await state()).sleep.until,untilTime);
  console.log('PASS temporary player cannot read or edit even after grace, relock and timer after reload');
  for (const part of ['','yti/','ytc/','a/','a-/']) {
    await replaceNav(profile(part));
    await until(s=>s.scope===scope(part)&&!s.checking,'profile structure not recognized');
    if (part==='yti/') await has('#toast','계정이 바뀌어');
  }
  await replaceNav(profile('yti/'));
  await until(s=>s.scope===scope('yti/'),'return to profile');
  await p.reload();await has('#song','별빛 산책');
  const historyResult=p.waitForResponse(r=>r.request().method()==='POST' && r.url().endsWith('/library') &&
    r.request().postDataJSON().action==='history');
  await hit('#openSearch');
  assert.deepEqual((await (await historyResult).json()).history,[]);
  assert.equal(await q('.historyChoice').count(),0);
  await hit('#closeSearch');
  console.log('PASS rendered avatar with no channel attribute, bare, yti, ytc, a, a- and timer notice');
  // Fresh reads wait for the original player to confirm its account again.
  // The inactive reader itself never receives an avatar.
  const slow=async()=>{
    await music.evaluate(()=>{document.querySelector('ytmusic-nav-bar').innerHTML='';});
    await until(s=>s.checking,'profile not pending');
    await q('#player.checking').waitFor();
  };
  const restore=async()=>{
    await replaceNav(profile('yti/'));
    await until(s=>s.scope===scope('yti/')&&!s.checking,'profile did not restore');
    await hide('#player.checking');
  };
  await slow();
  await hit('#openSearch');await q('#query').fill('demo');await hit('#submitQuery');
  await p.waitForTimeout(500);assert.equal(await q('.foundMain').count(),0);
  await restore();
  await has('.foundMain','새 노래');await hit('#closeSearch');
  await hit('#openSearch');await has('.historyChoice','demo');await hit('#closeSearch');
  await slow();
  const artistMenu=menu('아티스트 보기');await p.waitForTimeout(520);await restore();await artistMenu;
  await has('.foundMain','새 노래');await hit('#closeSearch');
  await slow();
  const albumMenu=menu('앨범 보기');await p.waitForTimeout(520);await restore();await albumMenu;
  await has('.trackRow','새 노래');await hit('#closeAlbums');
  const route='**/library';
  const failRelated=async intercepted=>{
    if (intercepted.request().method()==='POST' && intercepted.request().postDataJSON().action==='related') {
      return intercepted.fulfill({json:{error:'login'},headers:{'Access-Control-Allow-Origin':'*'}});
    }
    return intercepted.continue();
  };
  await p.route(route,failRelated);
  await menu('아티스트 보기');
  await has('#toast','로그인 상태');
  await p.unroute(route,failRelated);
  console.log('PASS reads during late identity, recent history, related links and actual error reporting');

  // Navigate before a slow read completes. No old reply may steal the selected view.
  const waitRead=action=>p.waitForRequest(r=>r.method()==='POST' && r.url().endsWith('/library') &&
    r.postDataJSON().action===action);
  const albums=waitRead('albums');await hit('#openAlbums');await hit('#viewRecords');await albums;
  await hit('#viewLists');
  assert.equal(await q('#viewLists').getAttribute('aria-pressed'),'true');
  await has('#shelfBody','재생목록을 불러오는 중');
  await has('.albumTile','두 번째 목록');
  assert.equal(await q('.albumTile').filter({hasText:'찾은 앨범'}).count(),0);
  const rows=waitRead('tracks');
  await q('.albumTile').filter({hasText:'두 번째 목록'}).click();await rows;
  await hit('#albumBack');await has('.albumTile','두 번째 목록');
  const refresh=waitRead('lists');await hit('#shelfMore');await hit('#refreshAlbums');await refresh;await hit('#closeAlbums');
  await hide('#library');
  await p.waitForTimeout(2200);
  assert.ok(await q('#library').isHidden());
  await hit('#openAlbums');await has('.albumTile','두 번째 목록');
  await hit('#closeAlbums');
  console.log('PASS immediate list selection, back, close and reopen during pending reads');
  // Leave the player blank long enough for a null /state sample during real navigation.
  pages.set('/watch?v='+next,silentPlayer(next,'새 곡 재생').replace('/channel/artist','/channel/'+artist)+
    '<script>const pendingBar=document.querySelector("ytmusic-player-bar");pendingBar.remove();'+
    'setTimeout(()=>document.body.append(pendingBar),1700);'+
    'addEventListener("DOMContentLoaded",()=>{const nav=document.querySelector("ytmusic-nav-bar");'+
    'const image=nav.innerHTML;nav.innerHTML="";setTimeout(()=>nav.innerHTML=image,5800);});</script>');
  await hit('#openSearch');await q('.historyChoice').first().click();await has('.foundMain','새 노래');
  await playbackLinks(music,['/watch?v='+next],true);
  const failPlay=async intercepted=>{
    if (intercepted.request().method()==='POST' && intercepted.request().postDataJSON().action==='playSong') {
      await new Promise(done=>setTimeout(done,500));
      return intercepted.fulfill({json:{error:'unplayable'},headers:{'Access-Control-Allow-Origin':'*'}});
    }
    return intercepted.continue();
  };
  await p.route(route,failPlay);
  await hit('.foundMain');await has('#song','새 노래');await has('#preparing','재생 준비 중');
  await has('#toast','지금 재생할 수 없어요');
  await hide('#preparing');await has('.foundMain','새 노래');await has('#song','별빛 산책');
  await p.unroute(route,failPlay);
  await p.evaluate(()=>{
    window.idleDuringPlay=false;
    const player=document.querySelector('#player');
    new MutationObserver(()=>{if (player.classList.contains('idle')) window.idleDuringPlay=true;}).observe(player,{attributes:true,attributeFilter:['class']});
  });
  await hit('.foundMain');await has('#preparing','재생 준비 중');await has('#song','새 노래');
  await q('#albumArt').waitFor();
  assert.ok(await q('#toast').isHidden());
  assert.equal(await q('#albumArt').getAttribute('src'),await q('.foundMain img').getAttribute('src'));
  await until(s=>s.library && !s.state,'no empty playback interval',3500);
  assert.ok(!await q('#player.idle').count());
  assert.ok(await q('#preparing').isVisible());
  if(process.env.EDGE_SCREENS) await p.screenshot({path:resolve('output','edge141-preparing.png')});
  await hide('#preparing');await hide('#explore');await has('#song','새 곡 재생');
  assert.equal(await p.evaluate(()=>window.idleDuringPlay),false);
  assert.equal((await state()).checking,true);
  await hit('#openSearch');await has('.historyChoice','demo');await hit('#closeSearch');
  await menu('아티스트 보기');await has('.foundMain','새 노래');await hit('#closeSearch');
  await hide('#player.checking');
  assert.equal(writes,0);
  console.log('PASS failure restores search, selected title and cover through null samples, no home flash, post-play history and artist');
  context.off('page',count);
  assert.ok(peak<=1 && !open);
  await music.close();await p.close();
}
