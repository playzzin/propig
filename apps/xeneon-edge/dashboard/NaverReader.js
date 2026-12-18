// Executed only inside the isolated NAVER view. Use rendered lists,
// never credentials, cookies or private endpoints. Only a tap requests a mail body.
function readNaver(tab,bind,letter) {
  const expected={calendar:'calendar',tasks:'calendar',memo:'memo',mail:'mail'}[tab];
  if(!expected || location.origin!=='https://'+expected+'.naver.com' || !document.body)return null;
  const nodes=(root,selector)=>Array.from(root.querySelectorAll(selector));
  const shown=n=>!!n && n.getClientRects().length>0 && getComputedStyle(n).visibility!=='hidden';
  const clean=(s,max=200)=>(s||'').replace(/[\s\u200b]+/g,' ').trim().slice(0,max);
  const text=n=>shown(n)?clean(n.innerText):'';
  function first(root,selectors){
    for(const s of selectors)for(const el of nodes(root,s))if(text(el))return text(el);
    return '';
  }
  // The edit path can only select a unique row in the freshly rendered list.
  // Never send DOM nodes to the home view.
  function fingerprint(raw){
    let a=2166136261,b=5381;
    for(const c of raw){a=Math.imul(a^c.charCodeAt(0),16777619);b=Math.imul(b,33)^c.charCodeAt(0);}
    return (a>>>0).toString(16)+'-'+(b>>>0).toString(16);
  }
  function entry(items,item,el){
    const anchor=el.getAttribute('data-id')||el.getAttribute('data-task-id')||el.getAttribute('data-schedule-id');
    // Keep a short, stable row discriminator in memory. Calendar keys can
    // include a private address and must not be forwarded to the home screen.
    const raw=anchor||el.getAttribute('key')||el.getAttribute('taskid');
    if(raw)item.anchor=fingerprint(raw);
    // NAVER splits a long event into separate bars at each week boundary.
    // Keep a single handle and retain the whole visible interval.
    if(tab==='calendar'&&item.anchor){
      const existing=items.find(i=>i.anchor===item.anchor&&i.title===item.title&&
        Date.parse(item.day)-Date.parse(i.endDay||i.day)===86400000);
      if(existing){
        if(item.day<existing.day)existing.day=item.day;
        if((item.endDay||item.day)>(existing.endDay||existing.day))existing.endDay=item.endDay||item.day;
        existing.before=existing.before||item.before;
        existing.after=item.after;
        return;
      }
    }
    items.push(item);
    bind?.(item,el);
  }
  const date=d=>[d.getFullYear(),String(d.getMonth()+1).padStart(2,'0'),String(d.getDate()).padStart(2,'0')].join('-');
  const clock=s=>{
    const m=s.replace(/^[\s[(]+/,'').match(/^(?:(오전|오후)\s*)?([01]?\d|2[0-3]):([0-5]\d)/);
    if(!m)return '';
    const hour=m[1]?Number(m[2])%12+(m[1]==='오후'?12:0):Number(m[2]);
    return String(hour).padStart(2,'0')+':'+m[3];
  };
  const page=document.body.innerText;
  function list(items,limit=16){
    return {items:items.slice(0,limit),count:Math.min(items.length,limit),more:items.length>limit};
  }
  if(tab==='mail'){
    // This runs only for an explicit tap. The normal poll returns headers only.
    // Bind to the message in the rendered inbox, never a URL from the widget.
    function identity(address){
      try{
        const url=new URL(address,location.href);
        if(url.origin!==location.origin||url.username||url.password||url.search||url.hash)return '';
        // The attachment filter links to the real inbox folder, then NAVER
        // switches to the virtual folder -1. Always bind the exact message number.
        const path=url.pathname.match(/^\/v2(?:\/[^/]+)?(\/read\/(?:-1|\d+)\/(\d+))\/?$/);
        if(!path)return '';
        return fingerprint(letter?.filtered||letter?.stage==='filtered'?'/read/-1/'+path[2]:path[1]);
      }catch{return '';}
    }
    if(letter?.stage==='read'){
      if(top!==self||!letter.anchor||identity(location.href)!==letter.anchor)return null;
      const shownViews=nodes(document,'.mail_view_inner.selected').filter(shown);
      if(shownViews.length!==1)return null;
      const view=shownViews[0];
      const heading=nodes(view,'.mail_view_header h4.mail_title .text').find(shown);
      if(!heading)return null;
      // The detail view includes an accessible "메일 제목" prefix.
      const title=clean(heading.innerText,256).replace(/^메일\s*제목\s*/,'');
      if(!title||clean(title)!==letter.title)return null;
      const bodies=nodes(view,'.mail_view_body .mail_view_contents_inner').filter(shown);
      if(bodies.length!==1)return null;
      const files=[];
      // Only NAVER's own attachment panel may provide a signed file URL.
      for(const row of nodes(view,'.mail_view_body .file_attachments .file_item')){
        if(row.closest('.mail_view_contents,.mail_view_contents_inner')||files.length>=35)continue;
        const link=row.querySelector('a.button_svg_download[href],a.file_link[href]');
        if(!link||link.protocol!=='https:'||link.hostname!=='download.mail.naver.com'||link.port||link.username||link.password)continue;
        let name=clean(row.querySelector('.file_title')?.textContent,210)||'첨부 파일';
        const ext=clean(row.querySelector('.file_extension')?.textContent,15);
        if(/^\.[a-z0-9]+$/i.test(ext)&&!name.toLowerCase().endsWith(ext.toLowerCase()))name+=ext;
        files.push({name,url:link.href,inline:false});
      }
      // Read the rendered text in one pass. Temporary text nodes preserve the
      // positions of images through innerText's whitespace and table handling.
      const token='X'+crypto.randomUUID().replaceAll('-','')+'X';
      const markers=[],indexes=new Map();
      let size=0,images=0,marked;
      try{
        for(const image of nodes(bodies[0],'img')){
          if(markers.length>=160)break;
          const style=getComputedStyle(image);
          if(!shown(image)||style.opacity==='0'||['width','height'].some(k=>
            /^[01](px)?$/i.test(image.getAttribute(k)||'')||/^[01]px$/.test(image.style[k])))continue;
          const source=['data-src','data-original','data-original-src','data-image-src','src'].map(k=>image.getAttribute(k)).find(s=>/^(https?:|\/\/|data:image\/|\/[^/])/i.test(s||''));
          if(!source)continue;
          let url;try{url=new URL(source,location.href).href;}catch{continue;}
          let index=indexes.get(url);
          if(index===undefined){
            if(images>=45||size+url.length>1400000)continue;
            index=files.length;indexes.set(url,index);size+=url.length;
            files.push({name:'본문 이미지 '+(++images),url,inline:true,places:[]});
          }
          const node=document.createTextNode(token+index+'X');
          markers.push(node);image.before(node);
        }
        marked=bodies[0].innerText.replace(/\r\n?/g,'\n').replace(/[\u0000-\u0008\u000b-\u001f\u202a-\u202e\u2066-\u2069]/g,'');
      }finally{for(const node of markers)node.remove();}
      let removed=0,order=0;
      const plain=marked.replace(new RegExp(token+'(\\d+)X','g'),(marker,index,offset)=>{
        files[+index].places.push({at:offset-removed,order:order++});removed+=marker.length;
        return '';
      });
      const leading=plain.length-plain.trimStart().length,raw=plain.trim();
      for(const file of files)for(const pos of file.places||[])pos.at=Math.max(0,Math.min(400000,raw.length,pos.at-leading));
      if(!raw&&!files.length)return {code:'empty'};
      return {code:'ok',body:raw.length>400000?raw.slice(0,400000)+'\n\n[긴 메일의 앞부분만 표시합니다.]':raw,...(files.length?{files}:{})};
    }
    const filtered=nodes(document,'a.item.svg_attachments.selected').some(shown);
    if(letter?.stage==='filter'){
      if(filtered)return true;
      const links=nodes(document,'a.item.svg_attachments').filter(a=>shown(a)&&
        [a.title,a.ariaLabel,a.innerText].some(s=>clean(s)==='첨부파일이 있는 메일'));
      if(links.length!==1||top!==self)return false;
      links[0].click();return true;
    }
    if(letter?.stage==='filtered'&&!filtered)return null;
    const matches=[];
    if(!/받은\s*메일함/.test(page) || !/메일\s*쓰기/.test(page))return null;
    // The "받은메일함" tab above the messages has no badge. Its namesake
    // in the side rail owns the folder's unread count.
    const group=nodes(document,'.mailbox_link .mailbox_label.svg_inbox').find(shown)||
      nodes(document,'a,button').find(n=>shown(n)&&!n.closest('.smart_tab')&&/^받은\s*메일함(?:\s|$|\d)/.test(text(n)));
    const folder=group?.closest('.mailbox_link,li')||group?.parentElement;
    const label=text(folder);
    const badge=first(folder||document.createElement('div'),['.unread_mail .count','.count','.unread_count','.num','[class*="count"]']);
    const value=(badge||label).match(/\d[\d,]*/);
    const count=value?Number(value[0].replaceAll(',','')):group&&label.replace(/\s/g,'')==='받은메일함'?0:null;
    let rows=nodes(document,'li.mail_item,.mail_list > li,.mail_list [role=listitem]').filter(shown);
    if(!rows.length)rows=nodes(document,'li').filter(n=>shown(n)&&n.querySelector('input[type=checkbox]')&&n.querySelector('a')&&n.getBoundingClientRect().width>innerWidth/2);
    const items=[];
    if(filtered&&!rows.some(n=>n.querySelector('.mailbox_title'))&&!/메일이 없(습니다|어요)/.test(page))return null;
    for(const row of rows.slice(0,15)){
      if(filtered&&!/받은\s*메일함/.test(row.querySelector('.mailbox_title')?.textContent||''))continue;
      const title=first(row,['.mail_title_link .text','.mail_title_link','.mail_title .text','.subject a','a[href*="/read/"]','.mail_title','a']);
      const sender=first(row,['.mail_sender .text','.button_sender','.mail_sender','.sender','.name','[class*="sender"]','button[title]']).replace(/^보낸\s*사람\s*/,'');
      if(!title||!sender)continue;
      const stamp=first(row,['.mail_date','.date','time','[class*="date"]']);
      const readLabel=row.querySelector('.toggle_read_wrap label')?.getAttribute('aria-label')||'';
      const unread=/안\s*읽은|읽지\s*않은/.test(readLabel)||row.classList.contains('unread')||!!row.querySelector('.unread,.is_unread,[aria-label="읽음으로 표시"]')||
        nodes(row,'button').some(b=>/읽음으로 (표시|변경)|안읽은 메일/.test(text(b))&&!/안\s*읽음으로/.test(text(b)));
      const item={title:clean(title.replace(/^메일\s*제목\s*/,'')),detail:clean(sender,120),time:clean(stamp,18),unread};
      const links=nodes(row,'a.mail_title_link').filter(shown);
      if(links.length===1){
        const anchor=identity(links[0].href);
        if(anchor){
          item.anchor=anchor;
          if(letter?.stage==='open'&&letter.anchor===anchor&&letter.title===item.title&&letter.detail===item.detail)
            matches.push(links[0]);
        }
      }
      items.push(item);
    }
    if(letter?.stage==='filtered')return {items,count:items.length,more:false};
    if(!items.length&&!/(받은\s*)?메일이 없(습니다|어요)|메일함이 비어/.test(page))return null;
    if(letter){
      if(top!==self||letter.stage!=='open'||matches.length!==1)return {code:'changed'};
      matches[0].click();return {code:'opened'};
    }
    // The inbox may display a capped value with a nested plus sign ("이상").
    const more=count!=null&&(/이상|\+/.test(badge||label)||!!folder?.querySelector('.count .plus'));
    return {items,count:count===0&&items.some(m=>m.unread)?null:count,more};
  }
  if(tab==='memo'){
    if(!/메모\s*쓰기|새\s*메모/.test(page))return null;
    const rows=nodes(document,'li').filter(n=>shown(n)&&n.getBoundingClientRect().height>65 && !n.querySelector('li') &&
      (n.querySelector('input[type=checkbox],button')||/memo_item|memo_list_item/.test(n.className)));
    const items=[];
    for(const row of rows){
      const heading=first(row,['.paper_title']);
      const body=first(row,['.paper_contents']);
      const summary=clean(heading&&body&&body!==heading?heading+' · '+body:body||heading);
      const title=summary||first(row,['.memo_title','.memo_content','.memo_text','.memo_cont','.memo_preview','.memo_desc','.content','.text','p','pre'])||
        row.innerText.split('\n').map(s=>clean(s)).find(s=>s&&!/^(중요|선택|삭제|메모 쓰기|메모 선택|더보기|수정|공유|고정)$/.test(s));
      if(!title || /메모를 작성해|새 메모를|여기에 메모|메모를 입력/.test(title))continue;
      const detail=first(row,['.memo_date','.date','time']);
      entry(items,{title,detail:clean(detail,32)},row);
    }
    if(!items.length&&!/메모가 없(습니다|어요)|메모를 작성해 보세요/.test(page))return null;
    return list(items);
  }
  if(tab==='tasks'){
    if(!/할\s*일\s*(쓰기|추가)/.test(page) || !/전체\s*할\s*일/.test(page))return null;
    const items=[],seen=new Set();
    const taskLists=nodes(document,'.todo_calendar .todo_list').filter(shown);
    if(taskLists.length>1)return null;
    const taskList=taskLists[0];
    if(taskList)for(const row of nodes(taskList,'li._task')){
      if(!shown(row)||row.matches('.complete,.completed,.done,.finish')||row.querySelector('._complete.on,._complete[aria-checked=true]'))continue;
      const title=first(row,['p.inp_txt a._content']);
      if(!title)continue;
      seen.add(row);
      entry(items,{title,detail:clean(first(row,['a._end_date']),48)},row);
    }
    const boxes=nodes(taskList||document,'input[type=checkbox],[role=checkbox]').filter(n=>n.checked!==true&&n.getAttribute('aria-checked')!=='true');
    for(const box of boxes){
      const row=box.closest('li,tr,.task_item,.task,[class*="task_item"],[class*="todo_item"]');
      if(!row||!shown(row)||seen.has(row)||row.getBoundingClientRect().left<innerWidth*.1)continue;
      seen.add(row);
      const title=first(row,['.task_title','.task_name','.task_txt','.todo_title','.subject','.tit','.title','.text','a[title]','label']);
      if(!title||/완료.*포함|전체 선택|전체 할 일|환경설정|할 일 쓰기|완료된 할 일/.test(title))continue;
      const detail=first(row,['.date','time','.due','.deadline','.task_date']);
      entry(items,{title,detail:clean(detail,48)},row);
    }
    if(!items.length&&!/할\s*일이 없(습니다|어요)|할\s*일을 등록해/.test(taskList?text(taskList):page))return null;
    return list(items);
  }
  if(tab!=='calendar'||!/일정\s*쓰기/.test(page)||!/월간/.test(page))return null;
  const now=new Date();
  // The date headers and events are painted over a separate 7-column grid.
  // Keep the mini calendar, the header rows and holiday labels out of the count.
  const month=nodes(document,'.monthly_calendar .month_table').find(shown);
  const cells=month?nodes(month,'table.grid td._month_cell').filter(shown):
    nodes(document,'tr').filter(row=>shown(row)&&row.getBoundingClientRect().width>innerWidth*.55 &&
      nodes(row,'td').length===7 && row.getBoundingClientRect().height>24).flatMap(row=>nodes(row,'td'));
  if(cells.length<28||cells.length%7)return null;
  const heading=first(document,['.date_view .date']).match(/^(\d{4})[.년\s]+(\d{1,2})/);
  const firstDay=heading?new Date(+heading[1],+heading[2]-1,1):new Date(now.getFullYear(),now.getMonth(),1);
  const headers=month?nodes(month,'table.schedule_list tr.date td').filter(shown):[];
  const current=cells.findIndex(c=>c.matches('.today,.today_area')||c.querySelector('.today,[aria-current=date]'));
  let offset=current-now.getDate()+1;
  if(heading){
    if(headers.length!==cells.length)return null;
    offset=headers.findIndex(n=>!n.matches('.disable')&&Number(first(n,['strong._move_day_view','strong']))===1);
    if(offset<0||offset>=7)return null;
  }else if(current<0)return null;
  const firstDate=date(firstDay),lastDate=date(new Date(firstDay.getFullYear(),firstDay.getMonth()+1,0));
  const boxes=cells.map(c=>c.getBoundingClientRect());
  const today=boxes[0];
  const items=[];
  // Month view paints event links over the date grid. Match their position
  // against actual cell rectangles, including the leading/trailing weekdays.
  const candidates=nodes(month||document,'[class*="schedule"],[class*="event"],[class*="sch_"],[class*="plan_"],a[title],a[role=button],.tit,.subject,.schedule_list tr:not(.date) td');
  const used=new Set();
  for(const el of candidates){
    if(!shown(el)||el.matches('th,tr,table')||el.closest('tr.date,table.grid')||el.querySelector('table'))continue;
    // NAVER paints dated tasks alongside events in the month grid.
    if(el.closest('div._task')||el.closest('div._schedule')&&!el.matches('div._schedule'))continue;
    if(el.matches('td')&&el.querySelector('a,.tit,.subject,[class*="schedule"],[class*="event"]'))continue;
    const r=el.getBoundingClientRect();
    if(r.width<5||r.height>today.height*.85||r.height<7)continue;
    const x=r.left+3,y=r.top+r.height/2;
    const index=boxes.findIndex(b=>b.left<=x&&x<b.right&&b.top<=y&&y<b.bottom);
    if(index<0)continue;
    const span=Math.max(1,Math.min(7,el.closest('td')?.colSpan||1));
    const at=delta=>date(new Date(firstDay.getFullYear(),firstDay.getMonth(),1+index-offset+delta));
    const from=at(0),to=at(span-1);
    if(to<firstDate||from>lastDate)continue;
    const raw=text(el);
    const title=first(el,['.info a'])||clean(raw.replace(/^(오전|오후)?\s*\d{1,2}:\d{2}\s*/,''));
    if(!title || /^(?:음력\s*)?[\d.+/\- ]+일?$|^더보기$|^일정 쓰기$|^오늘$|^새 일정$/.test(title))continue;
    const day=from<firstDate?firstDate:from,time=clock(first(el,['.info .time'])||raw);
    const id=day+'|'+time+'|'+title;
    if(used.has(id)&&!el.matches('div._schedule'))continue;
    used.add(id);
    const item={day,title,time};
    if(span>1||el.querySelector('.more_left,.more_right')){
      item.endDay=to>lastDate?lastDate:to;
      item.before=from<firstDate||day===firstDate&&!!el.querySelector('.more_left');
      item.after=to>lastDate||item.endDay===lastDate&&!!el.querySelector('.more_right');
    }
    entry(items,item,el);
  }
  items.sort((a,b)=>(a.day+a.time).localeCompare(b.day+b.time));
  return {...list(items,80),month:firstDate.slice(0,7)};
}
