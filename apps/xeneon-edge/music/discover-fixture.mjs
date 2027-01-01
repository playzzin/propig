// No user account. Exercise the packaged MV3 extension with native media on loopback.
import {plShelf,menuButton,saveScript} from './music-dom-fixture.mjs';
import assert from 'node:assert/strict';
const artist='UCabcdefghijklmnopqrstuv', album='MPREabc101', olak='OLAK5uy_example140';
const video='xyZabcdef12', now='abc123DEF45', list='PLdisc000101';
const shelf=(title,body)=>'<ytmusic-shelf-renderer><h2>'+title+'</h2>'+body+'</ytmusic-shelf-renderer>';
const row=(href,title,byline,menu='')=>'<ytmusic-responsive-list-item-renderer>'+
  '<div class="title-column"><a class="title" href="'+href+'">'+title+'</a></div>'+
  '<div class="flex-column">'+byline+'</div>'+menu+'</ytmusic-responsive-list-item-renderer>';
const menu=menuButton("openActions()");
const track=row('/watch?v='+video,'테스트 노래','노래 • 예시 가수',menu);
const record=row('/browse/'+album,'테스트 앨범','앨범 • 예시 가수');
const playlist=row('/playlist?list='+list,'테스트 목록','재생목록');
const button='<ytmusic-responsive-header-renderer><button aria-label="보관함에 저장" aria-pressed="false" '+
  'onclick="this.setAttribute(\'aria-pressed\',this.getAttribute(\'aria-pressed\')!==\'true\');fetch(\'/fake-save\')">저장</button></ytmusic-responsive-header-renderer>';
const menuCode=saveScript([{id:list,title:'테스트 목록'}],"()=>'/fake-add'")+`<script>
function openActions(){
 const el=document.createElement('ytmusic-menu-popup-renderer');
 for(const name of ['다음에 재생','현재 재생목록에 추가','재생목록에 저장']){
  const item=document.createElement(name==='재생목록에 저장'?'ytmusic-menu-navigation-item-renderer':'ytmusic-menu-service-item-renderer');
  item.textContent=name;
  item.onclick=()=>{
   el.remove();
   if(name==='재생목록에 저장'){
     selectPlaylist(1);
     return;
   }
   const added=document.createElement('ytmusic-player-queue-item');
   added.innerHTML='<a href="/watch?v=${video}">테스트 노래</a>';
   document.querySelector('ytmusic-player-queue').append(added);
   document.body.dataset.operation=name;
  };
  el.append(item);
 }
 document.body.append(el);
}
</script>`;
const search=shelf('노래',track)+record+playlist+row('/channel/'+artist,'예시 가수','아티스트')+
  row('/watch?v=ignored0000','가짜 비디오','동영상')+row('https://example.invalid/watch?v='+video,'다른 사이트','노래')+menuCode;
const routes=new Map([['/watch?list='+list,'/watch?v='+video+'&list='+list],
  ['/watch?list=LM','/watch?v='+video+'&list=LM'],['/watch?list='+olak,'/watch?v='+video+'&list='+olak],
  ['/watch?list=RDCLAK5uy_example','/watch?v='+video+'&list=RDCLAK5uy_example']]);
let writes=0;
export function serveDiscovery(req,res,pages){
  if (routes.has(req.url)) {res.writeHead(302,{Location:routes.get(req.url)});res.end();return true;}
  if (req.url==='/fake-save'||req.url==='/fake-add'){
    writes++;
    if (req.url==='/fake-save') {
      const key='/browse/'+album;
      pages.set(key,pages.get(key).replace(/aria-pressed="(true|false)"/,(_,s)=>'aria-pressed="'+(s!=='true')+'"'));
    } else pages.set('/playlist?list='+list,plShelf('테스트 목록',track,1));
    res.end();return true;
  }
}
export async function discovery({context,pages,base,widget,silentPlayer,playbackLinks}) {
  const player=silentPlayer(now,'재생 중')
    .replace('/channel/artist','/channel/'+artist).replace('/browse/album','/browse/'+album)
    .replace('</ytmusic-player-bar>','<button aria-pressed="false" aria-label="싫어요" onclick="this.setAttribute(\'aria-pressed\',\'true\');'+
      'document.querySelector(\'ytmusic-player-queue-item[selected] a\').href=\'/watch?v=uvw123XYZ89\';'+
      'document.querySelector(\'ytmusic-player-bar .title\').textContent=\'이동 완료\'">싫어요</button></ytmusic-player-bar>')+
    '<div id="targets">'+track+'</div>'+menuCode;
  pages.set('/watch?v='+now,player);
  pages.set('/search?q=demo',search);
  pages.set('/channel/'+artist,shelf('인기곡',track)+shelf('앨범',record)+shelf('싱글 및 EP',playlist));
  pages.set('/library/playlists',playlist);
  pages.set('/library/albums',record);
  pages.set('/library/songs','<ytmusic-message-renderer>빈 목록</ytmusic-message-renderer>');
  pages.set('/browse/'+album,button+shelf('노래',row('/watch?v='+video+'&list='+olak,'테스트 노래','예시 가수',menu)));
  pages.set('/playlist?list='+list,plShelf('테스트 목록','',0));
  const lateMix=shelf('맞춤 믹스',row('/playlist?list=RDCLAK5uy_example','믹스 1','YouTube Music'));
  pages.set('/',shelf('다시 듣기',track+playlist)+shelf('놓치지 마세요',record)+
    '<script>setTimeout(()=>document.body.insertAdjacentHTML("beforeend",'+JSON.stringify(lateMix)+'),1450)</script>');
  for(const path of [...routes.values(),'/watch?v='+video,'/watch?v='+video+'&list=RDAMVM'+video,'/watch?v='+now+'&list=RDAMVM'+now])
    pages.set(path,silentPlayer(path.includes(now)?now:video,'재생 확인'));
  const music=await context.newPage();
  await music.goto(base+'/watch?v='+now);
  const p=await context.newPage();
  await p.setViewportSize({width:1688,height:696});
  p.setDefaultTimeout(13500);
  const q=sel=>p.locator(sel);
  const hit=sel=>q(sel).click();
  const choice=name=>q('#dialogBody').getByRole('button',{name,exact:true}).click();
  const seen=s=>p.getByText(s,{exact:true}).first().waitFor();
  const hidden=sel=>q(sel).waitFor({state:'hidden'});
  await p.goto(widget);await seen('재생 중');
  if (process.env.EDGE_TRACE) context.on('response',async response=>{
    if(response.url().endsWith('/operations') || response.url().endsWith('/operation-result')){
      const d=response.request().postDataJSON();
      console.log('op',d.action,d.error,d.ok,(await response.json().catch(()=>({}))).error);
    }
    if(response.url().endsWith('/library')) {
      const r=await response.json().catch(()=>({}));
      console.log('test',response.request().postDataJSON().action,r.error??r.items?.length??r.ok);
    }
  });
  let created=0,active=0,peak=0;
  const trackTab=tab=>{created++;active++;peak=Math.max(peak,active);tab.once('close',()=>active--);};
  context.on('page',trackTab);
  async function budget(n) {
    await p.waitForTimeout(180);
    if(n==='cache'){
      assert.ok(created<=1);
      for(let i=0;i<50 && active;i++)await p.waitForTimeout(100);
    }else assert.equal(created,n);
    assert.ok(peak<=1);assert.equal(active,0);
    created=0;peak=0;
  }
  const find=async()=>{
    await hit('#openSearch');await q('#query').fill('demo');await q('#query').press('Enter');
    await q('.foundMain').first().waitFor();assert.equal(await q('.foundMain').count(),4);
  };
  const more=async name=>{await hit('.resultMenu');await choice(name);};
  const nowMenu=async name=>{await hit('#moreNow');await choice(name);};
  const played=async url=>{
    await music.waitForURL(base+url);
    await hidden('#explore');await hidden('#library');
    await music.waitForFunction(()=>!document.querySelector('video').paused && document.querySelector('video').currentTime>.1);
    await p.waitForTimeout(580);
  };
  await nowMenu('취침 타이머');await choice('30분');await q('#timerBadge').waitFor();
  await p.reload();await q('#timerBadge').waitFor();
  await hit('#timerBadge');await choice('타이머 취소');await hidden('#timerBadge');
  await find();
  const at=await music.locator('video').evaluate(v=>v.currentTime);
  assert.ok(at>0 && await music.locator('video').evaluate(v=>!v.paused));
  assert.equal(music.url(),base+'/watch?v='+now);
  await budget(1);
  await q('.foundMain').filter({hasText:'아티스트'}).click();await seen('인기곡');
  assert.equal(await q('.foundMain').count(),1);
  await q('#filters').getByText('앨범',{exact:true}).click();
  await q('.foundMain').filter({hasText:'테스트 앨범'}).waitFor();await hit('#goBack');await budget(1);
  for(const name of ['다음에 재생','대기열 맨 뒤에 추가']){
    await more(name);
    await seen(name==='다음에 재생'?'다음에 재생합니다.':'대기열에 담았어요.');
    assert.equal(await music.locator('body').getAttribute('data-operation'),name==='다음에 재생'?name:'현재 재생목록에 추가');
  }
  await music.evaluate(()=>{const node=document.getElementById('targets');node.append(node.firstChild.cloneNode(true));});
  await more('다음에 재생');await seen('일치하는 항목이 여러 개라 선택하지 않았어요.');
  assert.equal(await music.locator('ytmusic-player-queue-item').count(),4);
  await music.evaluate(()=>document.getElementById('targets').lastChild.remove());
  await budget(0);
  assert.equal(await q('.addResult,#quickSave').count(),0);
  assert.equal(writes,0);
  await hit('#closeSearch');await hit('#openSearch');await seen('demo');await hit('.forget');
  await hidden('.historyChoice');await hit('#closeSearch');await hit('#openSearch');
  await p.waitForTimeout(600);assert.equal(await q('.historyChoice').count(),0);await hit('#closeSearch');
  await nowMenu('앨범 보기');await q('.songMore').first().waitFor();
  assert.equal(await q('#saveRecord').count(),0);
  assert.equal(writes,0);await budget(1);
  await hit('.songMore');await choice('다음에 재생');await seen('다음에 재생합니다.');await hit('#closeAlbums');
  await nowMenu('아티스트 보기');await seen('인기곡');await hit('#closeSearch');await budget(1);
  console.log('PASS isolated gestures, live playback during search, artist, history, timer reload, exact queue, ambiguity, no hidden playlist/album writes');
  await nowMenu('싫어요 · 다음 곡');await seen('이동 완료');
  await music.goto(base+'/watch?v='+now);await seen('재생 중');
  await playbackLinks(music,[...routes.keys(),'/watch?v='+video,'/watch?v='+video+'&list=RDAMVM'+video,
    '/watch?v='+now+'&list=RDAMVM'+now]);
  await nowMenu('이 곡으로 라디오');await played('/watch?v='+now+'&list=RDAMVM'+now);
  await budget(0);
  await find();await more('이 곡으로 라디오');await played('/watch?v='+video+'&list=RDAMVM'+video);await budget(1);
  await find();await q('.foundMain').first().click();await played('/watch?v='+video);await budget(1);
  await find();await budget(1);
  await q('.found').filter({hasText:'테스트 앨범'}).locator('.instant').click();
  await q('.instant[aria-busy=true]').waitFor();
  await played(routes.get('/watch?list='+olak));await budget(0);
  await hit('#openAlbums');await q('.albumTile').filter({hasText:'좋아요 표시한 음악'}).waitFor();await budget('cache');
  await hit('#viewRecords');await q('.albumTile').filter({hasText:'테스트 앨범'}).first().waitFor();await budget(1);
  await hit('#viewLists');await q('.albumTile').filter({hasText:'좋아요 표시한 음악'}).waitFor();
  await budget('cache');await q('.playAll').first().click();await played(routes.get('/watch?list=LM'));await budget(0);
  await hit('#openHome');await q('#mix .pick').first().waitFor();
  await budget(1);
  await music.evaluate(()=>document.querySelector('ytmusic-player-bar').remove());
  await q('#mix .pick').filter({hasText:'믹스 1'}).click();
  await played(routes.get('/watch?list=RDCLAK5uy_example'));await budget(0);
  await nowMenu('취침 타이머');await choice('이 곡이 끝나면');await q('#timerBadge').waitFor();
  await music.locator('video').evaluate(v=>{v.currentTime=v.duration-1.95;});
  await music.waitForFunction(()=>document.querySelector('video').paused,null,{timeout:5500});
  await hidden('#timerBadge');
  const stamp=Date.now();
  await music.close();await q('#launchMusic').waitFor({timeout:1950});
  const elapsed=Date.now()-stamp;
  assert.ok(elapsed<2000);
  assert.equal(await q('#launchMusic').textContent(),'YouTube Music 열기');
  context.off('page',trackTab);
  console.log('PASS radio, dislike, direct song/LM/MPRE, cached mixes, reader peak <= 1, confirmed close '+elapsed+'ms');
}
