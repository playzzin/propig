// Korean Music controls observed by the reviewer, 2026-12-13.
// Only synthetic IDs, playlists and loopback endpoints are used.
import assert from 'node:assert/strict';
export const counts={vote:0,wrong:0,repeat:0,outer:0,override:0,playerMenu:0,library:0,shortcut:0};
export function checkSafety(){
  assert.deepEqual(counts,{vote:0,wrong:0,repeat:0,outer:0,override:0,playerMenu:0,library:0,shortcut:0});
  console.log('SAFETY like/dislike clicks 0, non-target writes 0, repeated saves 0, outer clicks 0, overrides 0, player menus 0, library actions 0, card shortcuts 0');
}
export function audit(req,res){
  const path=new URL(req.url,'http://127.0.0.1').pathname;
  if(!path.startsWith('/guard/'))return false;
  const kind=path.split('/')[2];
  if(Object.hasOwn(counts,kind))counts[kind]++;
  res.end('ok');return true;
}
export const menuButton=(on,name='작업 메뉴')=>'<ytmusic-menu-renderer><ytmusic-like-button-renderer>'+
  '<button aria-label="좋아요" onclick="navigator.sendBeacon(\'/guard/vote\')">좋아요</button>'+
  '<button aria-label="싫어요" onclick="navigator.sendBeacon(\'/guard/vote\')">싫어요</button></ytmusic-like-button-renderer>'+
  '<button aria-label="'+name+'" onclick="'+on+'">•••</button></ytmusic-menu-renderer>';
export const recommended='<ytmusic-shelf-renderer><h2>추천 곡</h2>'+Array.from({length:7},(_,i)=>
  '<ytmusic-responsive-list-item-renderer><div class="title-column"><a href="/watch?v=rec0000000'+i+'">추천 '+i+'</a></div>'+
  menuButton("navigator.sendBeacon('/guard/wrong')")+'<button onclick="navigator.sendBeacon(\'/guard/wrong\')">재생목록에 저장</button>'+
  '</ytmusic-responsive-list-item-renderer>').join('')+'</ytmusic-shelf-renderer>';
export function plShelf(title,rows,n,controls=''){
  return '<ytmusic-responsive-header-renderer><h1>'+title+'</h1><span>트랙 '+n+'개</span>'+controls+
    '</ytmusic-responsive-header-renderer><ytmusic-playlist-shelf-renderer>'+rows+'</ytmusic-playlist-shelf-renderer>'+recommended;
}
// The outer row is intentionally inert. Saving twice in one document
// bypasses the picker, exactly the case that the editor must never reach.
export function saveScript(records,endpoint){
  return `<script>
  const choices=${JSON.stringify(records)};
  let lastList;
  function receipt(message,action){
    const t=document.createElement('ytmusic-notification-action-renderer');
    const b=document.createElement('button');b.textContent=action;
    b.onclick=()=>navigator.sendBeacon('/guard/override');
    t.textContent=message+' ';t.append(b);document.body.append(t);
  }
  function selectPlaylist(song){
    const save=index=>{
      const item=choices[index];
      if(item.songs?.includes(song))return receipt('이미 재생목록에 추가된 트랙입니다.','무시하고 추가');
      lastList=index;
      const url=(${endpoint})(item.id,song);
      fetch(url);
      receipt(item.title+'에 저장되었습니다.','변경');
    };
    if(lastList!==undefined){navigator.sendBeacon('/guard/repeat');return save(lastList);}
    setTimeout(()=>{
      const picker=document.createElement('ytmusic-add-to-playlist-renderer');
      picker.style.display='block';
      for(const [i,item] of choices.entries()){
        const row=document.createElement('ytmusic-playlist-add-to-option-renderer');
        const button=document.createElement('button'),name=document.createElement('yt-formatted-string');
        name.id='title';name.textContent=item.title;
        button.setAttribute('aria-label',item.title+' 트랙 '+(item.songs?.length||0)+'개');
        row.onclick=e=>{if(e.target===row)navigator.sendBeacon('/guard/outer');};
        button.onclick=()=>{picker.remove();save(i);};
        button.append(name);row.append(button);picker.append(row);
      }
      document.body.append(picker);
    },1000);
  }
  </script>`;
}
