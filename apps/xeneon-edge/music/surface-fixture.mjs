// Synthetic screen for touch geometry, navigation and playback only.
// Rounds 10–15: nested card, suspended popups, linkless guide, keypress
// submission and the before-hover styles from the Korean Music review.
const songs=[
  ['푸른 새벽','소라','이른 시간','4:02'],['나란히 걷는 밤','노을선','오래된 거리','3:35'],
  ['다시 봄','모래','파란 계절','3:16'],['첫차','유진','집으로','4:20'],
  ['여름의 끝','레이','더운 밤','3:54'],['빛의 속도','하루','장면들','2:56'],
  ['하늘 아래','우주','흰 구름','3:20'],['초록빛 순간','은하','기억','4:10']
];
const art=i=>'<div class="cover c'+i+'"><b>'+['DAWN','Night.','SPRING','5:25','AUG','RAY','Cloud','Green'][i]+'</b></div>';
const row=(i,id='fixture000'+i)=>'<ytmusic-responsive-list-item-renderer><div class="index">'+(i+1)+'</div>'+art(i)+
  '<div class="title-column"><a class="title" href="/watch?v='+id+'">'+songs[i][0]+'</a></div><div class="flex-column">'+songs[i][1]+
  '</div><div class="flex-column">'+songs[i][2]+'</div><div class="fixed-column">'+songs[i][3]+'</div>'+
  '<ytmusic-menu-renderer class="menu"><ytmusic-like-button-renderer><button aria-label="좋아요" onclick="window.bad++">♡</button>'+
  '<button aria-label="싫어요" onclick="window.bad++">−</button></ytmusic-like-button-renderer><yt-button-shape>'+
  '<button aria-label="작업 메뉴" onclick="openMenu()">•••</button></yt-button-shape></ytmusic-menu-renderer></ytmusic-responsive-list-item-renderer>';
const list='PLfixture001';
const library='<ytmusic-two-row-item-renderer><a class="title" href="/playlist?list='+list+'">저녁 산책</a></ytmusic-two-row-item-renderer>';
const playlist='<ytmusic-two-column-browse-results-renderer><section id="primary"><ytmusic-responsive-header-renderer>'+
  '<div class="thumbnail-wrapper"><ytmusic-thumbnail-renderer>'+art(1)+'</ytmusic-thumbnail-renderer></div>'+
  '<h1>저녁 산책</h1><span>트랙 8개</span><div id="buttons"><button aria-label="재생" onclick="window.bad++">▶ 재생</button>'+
  '<button aria-label="재생목록 수정">재생목록 수정</button></div></ytmusic-responsive-header-renderer>'+
  '</section><section id="secondary"><ytmusic-playlist-shelf-renderer>'+songs.map((_,i)=>row(i)).join('')+
  '</ytmusic-playlist-shelf-renderer></section></ytmusic-two-column-browse-results-renderer>';
const results='<ytmusic-search-page><ytmusic-tabbed-search-results-renderer><div class="content">'+
  '<ytmusic-chip-cloud-renderer>'+['전체','노래','동영상','앨범','아티스트','재생목록'].map(t=>
    '<ytmusic-chip-cloud-chip-renderer><button><yt-formatted-string>'+t+'</yt-formatted-string></button></ytmusic-chip-cloud-chip-renderer>').join('')+
  '</ytmusic-chip-cloud-renderer><ytmusic-section-list-renderer><div id="contents"><ytmusic-item-section-renderer><div id="items">'+
  '<ytmusic-card-shelf-renderer><div class="card-container"><div class="content">'+art(0)+'<div class="title"><a href="/watch?v=official001">푸른 새벽</a></div>'+
  '<div class="subtitle">노래 · 소라</div><button>▶　재생</button><button>재생목록에 저장</button>'+
  '<button aria-label="작업 메뉴" onclick="openMenu()">•••</button></div></div>'+row(0,'clipOther01')+'</ytmusic-card-shelf-renderer>'+
  '<ytmusic-shelf-renderer>'+songs.slice(1).map((_,i)=>row(i+1)).join('')+'</ytmusic-shelf-renderer></div>'+
  '</ytmusic-item-section-renderer></div></ytmusic-section-list-renderer></div></ytmusic-tabbed-search-results-renderer></ytmusic-search-page>';
const icon=(type,shape)=>'<button aria-label="'+type+'"><yt-icon role="button">'+shape+'</yt-icon></button>';
const group=(title,nums)=>'<ytmusic-carousel-shelf-renderer><header><h2>'+title+'</h2><span>'+icon('이전','‹')+icon('다음','›')+'</span></header><div class="strip">'+nums.map(i=>
  '<ytmusic-two-row-item-renderer>'+art(i)+'<a class="title" href="/watch?v=fixture000'+i+(title==='맞춤 믹스'?'&list=RDCLAK5uy_fixture'+i:'')+'">'+songs[i][0]+
  '</a><div class="subtitle">'+songs[i][1]+'</div></ytmusic-two-row-item-renderer>').join('')+'</div></ytmusic-carousel-shelf-renderer>';
const home=group('다시 듣기',[0,1,2,3,4,5,6,7])+group('맞춤 믹스',[3,6,2,0,7,4,1,5]);
const menu='<tp-yt-iron-dropdown style="display:none"><ytmusic-menu-popup-renderer><div id="items">'+
  ['다음에 재생','현재 재생목록에 추가','좋아요 표시한 노래에 추가','재생목록에 저장','오프라인 저장','재생목록에서 삭제'].map((title,i)=>{
    const name='ytmusic-'+['menu-service-item','menu-service-item','toggle-menu-service-item','menu-navigation-item','menu-service-item-download','menu-service-item'][i]+'-renderer';
    return '<'+name+' onclick="'+(i===3?'saveDialog()':'window.bad++')+'">'+(i===4?'<tp-yt-paper-item>':'')+'<yt-icon>'+['↳','＋','♡','▤','↓','−'][i]+
      '</yt-icon><yt-formatted-string>'+title+'</yt-formatted-string>'+(i===4?'</tp-yt-paper-item>':'')+'</'+name+'>';
  }).join('')+'</div></ytmusic-menu-popup-renderer></tp-yt-iron-dropdown>'+
  '<tp-yt-paper-dialog style="display:none"><ytmusic-add-to-playlist-renderer><h2>재생목록에 저장</h2>'+
  ['저녁 산책','출근길','드라이브','집중할 때'].map((name,i)=>'<ytmusic-playlist-add-to-option-renderer><button onclick="window.writes++" aria-label="'+name+
    ' 트랙 '+(8+i)+'개">'+art(i)+'<yt-formatted-string id="title">'+name+'</yt-formatted-string><small>트랙 '+(8+i)+'개</small></button></ytmusic-playlist-add-to-option-renderer>').join('')+
  '<button id="new-playlist-button" onclick="window.bad++"><yt-formatted-string>＋ 새 재생목록</yt-formatted-string></button>'+
  '<button onclick="this.closest(\'tp-yt-paper-dialog\').style.display=\'none\'">취소</button></ytmusic-add-to-playlist-renderer></tp-yt-paper-dialog>';
const guideRow=(title,url)=>'<ytmusic-guide-entry-renderer><tp-yt-paper-item role="link" data-path="'+url+'">'+
  '<yt-formatted-string class="title">'+title+'</yt-formatted-string>'+
  (url.startsWith('/playlist')?'<button aria-label="재생" onclick="event.stopPropagation();window.bad++">▶</button>':'')+
  '</tp-yt-paper-item></ytmusic-guide-entry-renderer>';
const guide=guideRow('홈','/')+guideRow('보관함','/library')+'<hr><span>재생목록</span>'+
  guideRow('저녁 산책','/playlist?list='+list+'&feature=fixture')+guideRow('같은 이름','/playlist?list=PLduplicate1')+
  guideRow('같은 이름','/playlist?list=PLduplicate2')+guideRow('저녁 산책 길게','/playlist?list=PLdifferent1');
const css=`
  :root{--ytmusic-content-width:1920px;--ytmusic-page-content-width:1920px}

  *{box-sizing:border-box}body{margin:0;background:#080808;color:#fff;font:20px "Malgun Gothic",sans-serif}
  body,main{overflow:hidden}ytmusic-nav-bar,ytmusic-player-bar,aside,main,ytmusic-responsive-list-item-renderer,ytmusic-responsive-header-renderer,
  ytmusic-card-shelf-renderer,ytmusic-two-row-item-renderer,ytmusic-playlist-add-to-option-renderer,ytmusic-carousel-shelf-renderer{display:block}
  a{color:inherit;text-decoration:none}button{cursor:pointer;background:transparent;padding:0 16px;color:white;border:none;border-radius:32px;font:inherit}
  ytmusic-nav-bar{height:80px;padding:0 24px;display:flex;align-items:center;gap:60px;border-bottom:1px solid #ffffff20}
  ytmusic-nav-bar b{font-size:30px;display:flex;align-items:center;gap:10px;width:180px}
  ytmusic-nav-bar b i{background:#f03;color:white;width:42px;line-height:42px;border-radius:50%;text-align:center;font-size:22px;font-style:normal}
  ytmusic-nav-bar button{background:transparent;padding:0;display:grid;place-items:center}ytmusic-nav-bar small{margin-left:18px;color:#aaa}
  ytmusic-nav-bar #right-content{position:absolute;right:112px;top:8px;display:flex;align-items:center;gap:8px}
  yt-icon{display:grid;place-items:center;width:24px;height:24px;font:24px/1 sans-serif}
  #avatar-btn img{width:32px;height:32px;border-radius:100%;background:#575168}
  input{background:#242424;border-radius:14px;border:1px solid #ffffff25;padding:0 26px;width:40vw;color:white;height:54px;font:20px inherit}
  aside{position:absolute;top:80px;bottom:80px;width:236px;border-right:1px solid #ffffff20;padding:18px 14px}
  ytmusic-guide-entry-renderer,tp-yt-paper-item{display:block;font-size:14px}
  tp-yt-paper-item{display:flex;align-items:center;cursor:pointer;padding:0 12px;height:66px;gap:4px}
  tp-yt-paper-item button{margin-left:auto;opacity:0}
  ytmusic-guide-entry-renderer:first-child{background:#ffffff14;border-radius:12px}
  aside hr{margin:22px 18px;opacity:.17}aside span{display:block;color:#bbb;padding:12px 18px}
  main{position:absolute;top:80px;left:236px;right:0;bottom:0;padding:0 0 80px;overflow-y:auto;background:linear-gradient(160deg,#171a21,#080808 65%)}
  h1,h2{margin:12px 0;font-size:32px;letter-spacing:-1.2px}
  header{display:flex;align-items:center;justify-content:space-between}
  header span{display:flex}header button{display:grid;place-items:center}
  ytmusic-carousel-shelf-renderer{padding-inline:32px;max-width:2096px;margin:auto}
  /* Lengths divided in a shrink-wrapped strip. Percentage overrides collapse both. */
  .strip{display:flex;width:0;gap:20px}
  ytmusic-two-row-item-renderer{width:calc((var(--ytmusic-content-width) - 112px) / 8);flex:none;overflow:hidden}
  ytmusic-carousel-shelf-renderer+ytmusic-carousel-shelf-renderer ytmusic-two-row-item-renderer{width:calc((var(--ytmusic-page-content-width) - 112px) / 8)}
  .cover{flex:none;width:56px;height:56px;position:relative;overflow:hidden;border-radius:7px;display:grid;place-items:center;
    background:radial-gradient(ellipse at 60% 50%,#fed698,#c56057 34%,#192a4d 70%);font:8px Georgia;letter-spacing:-.03em;color:white}
  .c1{background:radial-gradient(ellipse at 30% 100%,#276783,#15131b 57%,#6c5165)}
  .c2{background:repeating-linear-gradient(60deg,#cdea96 0 9%,#a6d86b 9% 19%);color:#193a26}
  .c3{background:linear-gradient(150deg,#5459ba,#e690c6,#ffcb87)}
  .c4{background:radial-gradient(ellipse at bottom,#fceab2,#b55323 64%,#602314)}
  .c5{background:repeating-radial-gradient(circle at 0 0,#a92033 0 7%,#e64139 7% 11%)}
  .c6{background:radial-gradient(ellipse at 15% 120%,#fff 0 36%,#439ac5 60%)}
  .c7{background:linear-gradient(50deg,#011,#468957,#313)}
  .strip .cover{width:100%;height:226px;border-radius:12px;font-size:48px}
  .strip a{display:block;margin:12px 0 5px;font-size:23px;font-weight:650}.subtitle,small,.flex-column,.index,.fixed-column{color:#b6b6bd}
  ytmusic-two-column-browse-results-renderer{display:flex;gap:32px;margin:auto;max-width:1297px;padding-top:28px}
  #primary{flex:none;width:400px}#secondary{flex:none;width:865px;max-width:865px}
  #primary :is(.thumbnail-wrapper,ytmusic-thumbnail-renderer,.cover){width:372px;height:372px;font-size:48px}
  #primary ytmusic-thumbnail-renderer{display:block}
  #primary #buttons{display:flex;margin-top:24px;gap:8px}
  #primary button{margin-left:16px}
  ytmusic-responsive-header-renderer button,ytmusic-card-shelf-renderer button,ytmusic-chip-cloud-chip-renderer button{background:#282828}
  ytmusic-card-shelf-renderer .title{font-size:32px;font-weight:700}
  ytmusic-card-shelf-renderer .card-container{width:50%;max-width:860px}
  ytmusic-card-shelf-renderer .content{width:100%;max-width:100%;display:flex;gap:24px;align-items:center;padding:8px 14px;background:#191c22;border-radius:16px}
  ytmusic-card-shelf-renderer .content .subtitle{margin-right:auto}
  ytmusic-search-page,ytmusic-tabbed-search-results-renderer,ytmusic-shelf-renderer,ytmusic-item-section-renderer,ytmusic-section-list-renderer,ytmusic-playlist-shelf-renderer{display:block}
  ytmusic-tabbed-search-results-renderer>.content,ytmusic-item-section-renderer,ytmusic-search-page #items,ytmusic-chip-cloud-renderer{margin-inline:auto;max-width:876px}
  ytmusic-chip-cloud-renderer{display:flex;gap:14px;margin-block:8px;font-size:14px}
  ytmusic-chip-cloud-chip-renderer:first-child button{background:white;color:black}
  ytmusic-responsive-list-item-renderer{display:flex;gap:16px;align-items:center;min-height:48px;border-bottom:1px solid #ffffff19}
  .title-column,.flex-column{flex:1}.title-column{font-weight:600}.index{width:28px}.fixed-column{width:88px}
  ytmusic-menu-renderer{display:flex;align-items:center}
  ytmusic-menu-renderer button{font-size:24px;padding-inline:8px}
  ytmusic-playlist-shelf-renderer yt-button-shape{opacity:1e-06}
  ytmusic-search-page ytmusic-menu-renderer{width:0;overflow:hidden}
  ytmusic-responsive-list-item-renderer:hover yt-button-shape{opacity:1}
  ytmusic-responsive-list-item-renderer:hover ytmusic-menu-renderer{width:auto;overflow:visible}
  ytmusic-like-button-renderer{display:flex}
  ytmusic-player-bar{position:absolute;bottom:0;height:var(--ytmusic-player-bar-height,64px);display:flex;align-items:center;gap:24px;background:#212121;left:0;right:0;padding:0 28px;font-size:23px}
  ytmusic-player-bar:before{content:"";position:absolute;height:3px;top:0;left:0;width:38%;background:#f03}
  ytmusic-player-bar strong{margin-left:auto}ytmusic-player-bar .audio{margin-left:auto;display:flex;align-items:center}video{display:none}
  tp-yt-iron-dropdown,tp-yt-paper-dialog{position:fixed;inset:0;background:#0009;z-index:50;place-items:center}
  ytmusic-menu-popup-renderer,ytmusic-add-to-playlist-renderer{background:#282829;display:block;padding:12px 0;border-radius:22px}
  ytmusic-menu-popup-renderer{width:240px;max-width:240px}
  ytmusic-menu-popup-renderer #items>*{display:flex;gap:18px;height:40px;align-items:center;cursor:pointer;padding-inline:22px}
  ytmusic-menu-service-item-download-renderer{justify-content:center}
  ytmusic-menu-service-item-download-renderer tp-yt-paper-item{gap:18px;width:100%;justify-content:center}
  ytmusic-menu-service-item-download-renderer yt-formatted-string{margin:auto;text-align:center}
  ytmusic-add-to-playlist-renderer{width:440px;max-width:440px;padding-inline:32px}
  ytmusic-playlist-add-to-option-renderer button{display:flex;align-items:center;gap:22px;width:100%;padding:12px 0;font-size:24px}
  ytmusic-playlist-add-to-option-renderer small{margin-left:auto;font-size:13px}
  #new-playlist-button{font-size:14px;color:#a4cff8;margin-right:250px}
`;
export function musicPage(path,player=path==='/'){
 const hidden=!player;
 const content=path.startsWith('/search')?results:path.startsWith('/playlist?')?playlist:path==='/library/playlists'?library:home;
 return `<!doctype html><html lang="ko"><meta charset="utf-8"><title>가상 Music</title><style>${css}</style><body>
 <ytmusic-app><ytmusic-nav-bar><b><i>▶</i> Music</b><ytmusic-search-box><input placeholder="노래, 앨범, 아티스트 검색" aria-label="검색"></ytmusic-search-box>
 <small>EDGE MUSIC 1.6.5　 ·　가상 화면</small><div id="right-content">${icon('전송','▣')}${icon('기록','◴')}<button id="avatar-btn" ${hidden?'':'data-channel-id="UCabcdefghijklmnopqrstuv"'}><img alt="프로필" src="data:image/svg+xml,%3Csvg xmlns='http://www.w3.org/2000/svg' width='32' height='32'%3E%3Ccircle fill='%23cbc2dc' cx='16' cy='12' r='6'/%3E%3Ccircle fill='%23cbc2dc' cx='16' cy='31' r='11'/%3E%3C/svg%3E"></button></div></ytmusic-nav-bar>
 <aside>${guide}</aside>
 <main>${content}</main>
 <ytmusic-player-bar>❙◀　 Ⅱ　 ▶❙　 <small>1:30 / 4:02</small><strong>푸른 새벽</strong> ${art(0)} 소라　 ·　이른 시간 <div class="audio"><ytmusic-like-button-renderer><button aria-label="좋아요" onclick="window.bad++">♡</button></ytmusic-like-button-renderer>　 ━━━━━●━━　 ⤨</div></ytmusic-player-bar>
 ${hidden?'':'<video autoplay muted src="/sound"></video>'}
 ${menu}</ytmusic-app>
 <script>
 window.bad=0;window.writes=0;window.submits=0;window.moves=[];window.enterKeys=[];window.pageIdentity=crypto.randomUUID();
 ${hidden?'window.requestAnimationFrame=()=>0;':''}
 function reveal(tag){
   const d=document.querySelector(tag);d.opened=true;d.setAttribute('opened','');
   requestAnimationFrame(()=>{d.style.display='grid'});
 }
 function openMenu(){reveal('tp-yt-iron-dropdown')}
 function saveDialog(){document.querySelector('tp-yt-iron-dropdown').style.display='none';reveal('tp-yt-paper-dialog')}
 const pages=${JSON.stringify({home,results,playlist,library})};
 function visit(url,key){
   history.pushState({},'',url);
   const main=document.querySelector('main');main.innerHTML=pages[key];main.scrollTop=0;
 }
 for(const type of ['keydown','keypress','keyup'])document.querySelector('input').addEventListener(type,e=>{
   if(e.key!=='Enter')return;
   enterKeys.push([type,e.keyCode,e.which,e.charCode]);
   if(type===(window.searchEvent||'keypress')){
     e.preventDefault();submits++;visit('/search?'+new URLSearchParams({q:e.target.value}),'results');
   }
 });
 document.querySelector('aside').onclick=e=>{
   const item=e.target.closest('tp-yt-paper-item');if(!item)return;
   moves.push(item.dataset.path);
   const url=new URL(item.dataset.path,location.href);
   visit(url.href,url.pathname==='/'?'home':url.pathname==='/playlist'?'playlist':'library');
 };
 ${hidden?'openMenu();reveal("tp-yt-paper-dialog");':''}
 </script></body></html>`;
}
