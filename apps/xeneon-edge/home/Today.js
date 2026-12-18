// Mounted only on page 1. Data comes from the dashboard, never the preview.
function mountPlanner(app, picture, condition) {
  const get=s=>app.querySelector(s);
  const all=s=>Array.from(app.querySelectorAll(s));
  const body=get('#hub-content'), tools=get('#hub-tools'), heading=get('#hub-title');
  const editor=get('#h-edit'), input=get('#h-text'), options=get('#h-options');
  const $=id=>get('#h-'+id);
  let screenNow=new Date(),today,keyboard,pending,sendTimer,disposed=false;
  let data={todo:{items:[],done:[]},board:{items:[],checks:[],snoozes:{}},state:'idle'};
  let loaded=false,checks=new Set(),appointments=[],calendar={},tasks=[],notes=[],habits=[],reported=false;
  const modal=$('dialog');
  const naver=$('naver'), panel=$('naver-menu'), surface=$('naver-content');
  let service='calendar';
  function markService(tab){
    service=tab;
    for(const link of all('[data-naver]'))link.setAttribute('aria-pressed',String(link.dataset.naver===tab));
  }
  function showNaver(tab){
    panel.hidden=false;
    naver.setAttribute('aria-expanded','true');
    naver.querySelector('.naver-label').textContent='닫기';
    markService(tab);
    naverStatus({state:'loading'});
    // DOM coordinates may be scaled by the Windows display. Send physical edges.
    const r=surface.getBoundingClientRect();
    const x=v=>Math.round(v*2560/innerWidth), y=v=>Math.round(v*720/innerHeight);
    notify(['naver',tab,x(r.left),y(r.top),x(r.right),y(r.bottom)].join(':'));
  }
  function closeNaver(){
    if(panel.hidden)return;
    panel.hidden=true;
    naver.setAttribute('aria-expanded','false');
    updateNaverWidgets();
    notify('naver:close');
  }
  function naverStatus(d){
    if(panel.hidden)return;
    if(d.state==='closed'){
      panel.hidden=true;
      naver.setAttribute('aria-expanded','false');
      updateNaverWidgets();
      return;
    }
    if(d.tab && d.tab!==service)markService(d.tab);
    const labels={loading:'불러오는 중',login:'‘로그인 상태 유지’를 체크하세요',ready:'',offline:'연결 실패',blocked:'지원하지 않는 링크'};
    $('naver-status').textContent=labels[d.state]||'';
    $('naver-back').disabled=!d.back;
    surface.textContent=d.state==='offline'?'네이버에 연결하지 못했어요. 위의 새로고침을 눌러 주세요.':
      d.state==='ready'?'위젯에 표시할 내용을 확인하고 있어요.':d.state==='loading'?'네이버를 불러오는 중입니다.':'';
  }
  naver.onclick=()=>{
    if(!panel.hidden)closeNaver();
    else if(feed?.state==='login')showNaver(service);
    else if(!feed?.busy)notify('naver:refresh');
  };
  for(const link of all('[data-naver]'))link.onclick=()=>showNaver(link.dataset.naver);
  $('naver-close').onclick=closeNaver;
  $('naver-reload').onclick=()=>notify('naver:reload');
  $('naver-back').onclick=()=>notify('naver:back');
  app.addEventListener('click',e=>{
    if(!panel.hidden&&!panel.contains(e.target)&&!naver.contains(e.target))closeNaver();
  },true);
  app.addEventListener('keydown',e=>{
    if(!panel.hidden&&e.key==='Escape'){e.stopPropagation();closeNaver();}
  });
  const week=['월','화','수','목','금','토','일'];
  const quiet='0000000';
  function make(tag,cls='',text){
    const node=document.createElement(tag);
    if(cls)node.className=cls;
    if(text!==undefined)node.textContent=text;
    return node;
  }
  function icon(name){
    const node=make('i');
    node.dataset.lucide=name;
    node.setAttribute('aria-hidden','true');
    return node;
  }
  function btn(cls,label,click,...children){
    const button=make('button',cls);
    button.type='button';
    button.setAttribute('aria-label',label);
    button.append(...children);
    button.onclick=click;
    return button;
  }
  const weekdays=['일','월','화','수','목','금','토'];
  const pad=n=>String(n).padStart(2,'0');
  const keyOf=d=>d.getFullYear()+'-'+pad(d.getMonth()+1)+'-'+pad(d.getDate());
  const dateOf=s=>new Date(s+'T12:00:00');
  const textOf=d=>(d.getMonth()+1)+'월 '+d.getDate()+'일';
  const names={tasks:'오늘 할 일',events:'오늘 일정',notes:'오늘 메모',habits:'오늘 습관',mail:'받은 메일',weather:'날씨',calendar:'달력',weekly:'이번 주 일정',alarms:'알람'};

  const monthOf=d=>d.slice(0,7)+'-01';
  const hm=d=>pad(d.getHours())+':'+pad(d.getMinutes());
  today=keyOf(screenNow);
  const state={view:'calendar',day:today,month:monthOf(today),mode:'hour',hour:0,period:'today',mailTab:'recent'};
  function paintIcons(){
    for(const el of all('[data-lucide]')){
      const svg=homeIcons[el.dataset.lucide];
      if(!svg){el.remove();continue;}
      const t=document.createElement('template');t.innerHTML=svg;
      const node=t.content.firstElementChild;
      node.setAttribute('aria-hidden','true');
      if(el.className)node.setAttribute('class',el.className);
      el.replaceWith(node);
    }
  }
  function dates(d){
    const start=d+'T00:00:00',end=shift(d,1)+'T00:00:00';
    const a=+new Date(start),b=+new Date(end);
    return appointments.filter(e=>e.start<b&&e.end>a).map(e=>({...e,time:e.full?(e.holiday?'공휴일':'종일'):e.start<a?'계속':hm(new Date(e.start))}))
      .sort((u,v)=>Number(u.holiday)-Number(v.holiday)||u.start-v.start);
  }
  function covered(d){
    const cal=data.calendar;
    return !!cal&&d>=cal.rangeStart&&d<cal.rangeEnd;
  }
  function planned(item,d){
    return item.day<=d&&item.days[(dateOf(d).getDay()+6)%7]==='1';
  }
  const marked=(a,d)=>checks.has(a.id+'/'+d);
  const noteDate=d=>textOf(dateOf(d))+' ('+weekdays[dateOf(d).getDay()]+')';
  function ingest(){
    const board=data.board;
    tasks=data.todo.items.filter(t=>t.day===today||!t.day).map(t=>({...t,done:data.todo.done.includes(t.day+'/'+t.key)}))
      .sort((a,b)=>Number(a.done)-Number(b.done)||Number(!a.day)-Number(!b.day));
    notes=board.items.filter(i=>i.kind==='note').sort((a,b)=>Number(b.pin)-Number(a.pin));
    habits=board.items.filter(i=>i.kind==='habit');
    checks=new Set(board.checks);
    const stamp=s=>+new Date(s.length===10?s+'T00:00:00':s);
    appointments=(data.calendar?.events||[]).filter(e=>typeof e?.title==='string'&&typeof e.start==='string'&&typeof e.end==='string')
      .map(e=>({...e,remote:true,full:e.start.length===10,start:stamp(e.start),end:stamp(e.end)})).filter(e=>e.end>e.start);
    for(const i of board.items.filter(i=>i.kind==='event')){
      const start=stamp(i.day+'T'+i.time);
      appointments.push({...i,start,end:start+60000});
    }
    calendar=new Proxy(Object.create(null),{get(cache,d){return cache[d]??(cache[d]=dates(d));}});
  }
  function ready(){
    if(!loaded||data.blocked){info(loaded?'저장된 기록을 확인해 주세요.':'데이터를 읽고 있어요.');return false;}
    if(pending){info('저장 중입니다.');return false;}
    return true;
  }
  function submit(change,after){
    if(!ready())return;
    const id=Date.now().toString(36)+Math.random().toString(36).slice(2,8);
    pending={id,after};
    notify('plan:'+id+':'+JSON.stringify({...change,revision:data.board.revision}));
    clearTimeout(sendTimer);
    sendTimer=setTimeout(()=>{
      if(!pending||disposed)return;
      pending=null;
      info('저장 결과를 확인하지 못했어요. 1페이지를 다시 열어 확인하세요.');
    },patience());
  }
  function putItem(row,after){submit({op:'put',id:row.id||'',item:row},after);}
  const eventChange=(msg,after)=>listChange(msg,after,'gcal');
  function listChange(msg,after,channel='list'){
    if(!ready())return;
    if(data.state==='busy'){info('동기화가 끝나면 다시 눌러 주세요.');return;}
    if(data.todo.bad&&channel==='list'){info('할 일 저장 상태를 확인하세요.');return;}
    const id=Date.now().toString(36);
    pending={id,after};
    notify(channel+':'+JSON.stringify({...msg,request:id}));
    clearTimeout(sendTimer);
    sendTimer=setTimeout(()=>{if(pending){pending=null;info('저장 결과를 확인해 주세요.');}},patience());
  }
  // With Google linked, an edit may wait for one running request to finish.
  const patience=()=>data.todo.signed?25000:5000;
  function candidates(){
    const list=[];
    for(const a of data.board.items){
      const linked=a.kind==='reminder'?appointments.find(e=>e.remote&&e.key===a.link):null;
      const title=linked?.title||a.title;
      const snooze=data.board.snoozes[a.id];
      if(snooze&&(linked||a.kind!=='reminder'))list.push({a,time:+new Date(snooze),title,snoozed:true});
      if(!a.on||a.kind==='note')continue;
      if(a.kind==='event'||a.kind==='reminder'){
        if(a.lead<0)continue;
        const start=linked?.start??+new Date(a.day+'T'+a.time);
        if(start-a.lead*60000>screenNow)list.push({a,time:start-a.lead*60000,title});
        continue;
      }
      if(!a.time)continue;
      for(let off=0;off<=7;off++){
        const day=shift(today,off), t=+new Date(day+'T'+a.time);
        if(t<=screenNow||a.kind==='habit'&&marked(a,day))continue;
        if(a.days===quiet?a.day!==day:!planned(a,day))continue;
        list.push({a,time:t,title});break;
      }
    }
    return list.sort((a,b)=>a.time-b.time);
  }
  function dayWord(d){return d===today?'오늘':d===shift(today,1)?'내일':(dateOf(d).getMonth()+1)+'/'+dateOf(d).getDate();}
  function showClock(){
    const clock=all('.hub-clock span');
    clock[0].textContent=pad(screenNow.getHours());clock[1].textContent=pad(screenNow.getMinutes());
    const first=candidates()[0], rings=get('#hub-rings');
    const next=first&&new Date(first.time);
    rings.textContent=next?dayWord(keyOf(next))+' '+hm(next):'알람 설정';
    if(first)rings.append(make('span','al-caption',(first.snoozed?'미룸 · ':'')+first.title));
    get('.hub-alarm').setAttribute('aria-label',hm(screenNow)+' '+rings.textContent+' 알람 보기');
  }
  let feed=null;
  const nLabels={calendar:'일정',tasks:'할 일',memo:'메모',mail:'메일'};
  const shortcuts={events:'calendar',tasks:'tasks',notes:'memo',mail:'mail'};
  const menu=get('.hub-menu');
  function naverPreview(key,card){
    if(!card)return ['–',feed.busy?'확인 중':'다시 확인'];
    const first=card.items[0], more=card.more?'+':'';
    if(key==='calendar'){
      const rows=card.items.filter(i=>includesDay(i,today));
      const next=rows.find(i=>i.time>=hm(screenNow))||rows[0];
      return [rows.length+'건',next?(naverTime(next,today)+' '+next.title):'오늘 일정 없음'];
    }
    if(key==='mail')return [card.count==null?'메일':card.count.toLocaleString('ko-KR')+more+'통',first?.detail||first?.title||'받은 메일 없음'];
    return [(card.count??card.items.length)+more+'개',first?.title||(key==='tasks'?'할 일 없음':'메모 없음')];
  }
  const linkedNaver=()=>!!feed&&feed.state!=='login'&&(Object.keys(feed.cards).length>0||feed.state==='offline');
  const sourceName=()=>data.todo.signed?'Google':'이 PC';
  function sourceBadge(provider){
    const badge=make('i','source-chip',provider==='네이버'?'N':provider==='이 PC'?'PC':'G');
    badge.dataset.provider=provider;badge.setAttribute('aria-label',provider);
    return badge;
  }
  function updateNaverWidgets(){
    const prompt=!panel.hidden?'닫기':feed?.state==='login'?'네이버 로그인':feed?.busy?'확인 중':'네이버 동기화';
    naver.querySelector('.naver-label').textContent=prompt;
    menu.classList.toggle('with-naver',linkedNaver());
  }
  function naverFeed(d){
    feed=d;
    if(!panel.hidden && ['ready','partial','offline'].includes(d.state))closeNaver();
    if(d.state==='login'){
      if(opened?.provider==='n')closeLetter();
      if(editor.dataset.naver)finishEdit();
      if(modal.dataset.naver){modal.hidden=true;modal.replaceChildren();delete modal.dataset.naver;}
    }
    draw();
  }
  function monthCard(day){
    const month=day.slice(0,7),current=feed?.cards.calendar;
    if(month===(current?.month||today.slice(0,7)))return current;
    return feed?.selected?.month===month?feed.selected:null;
  }
  const includesDay=(i,key)=>i.day<=key&&key<=(i.endDay||i.day);
  const naverTime=(i,key)=>i.before||i.day<key?'진행 중':i.time||'종일';
  function naverDay(key){
    return monthCard(key)?.items.filter(i=>includesDay(i,key))||[];
  }
  function naverDates(i){
    const last=i.endDay||i.day;
    const from=i.day===today?'오늘':textOf(dateOf(i.day));
    return (i.before?'이전 달부터 · ':'')+from+(last===i.day?'':' ~ '+textOf(dateOf(last)))+(i.after?' · 다음 달까지':'');
  }
  const scopes={this:'이 일정만',after:'이 일정부터 이후 모두',all:'전체 반복 일정'};
  const frequencies={day:'매일',weekday:'평일',week:'매주',month:'매월',year:'매년'};
  const dayIndex=day=>String(dateOf(day).getDay());
  function describeRule(r){
    if(!r)return '반복 안 함';
    const base=r.interval>1?r.interval+({day:'일',week:'주',month:'개월'})[r.frequency]+'마다':frequencies[r.frequency];
    const days=r.weekdays.split('').map(d=>weekdays[+d]).join('·');
    return [base,days||r.ordinal&&'같은 순서의 요일',r.count?r.count+'회':r.through?r.through+'까지':'계속'].filter(Boolean).join(' · ');
  }
  function recurrencePicker(day,initial,required,accept){
    const first=dayIndex(day);
    const rule={frequency:'week',interval:1,weekdays:first,ordinal:false,...initial};
    const selected=new Set(rule.weekdays||first);
    selected.add(first);
    let endMode=rule.count?'count':rule.through?'date':'none';
    const row=()=>make('div','edit-row');
    const head=row(),every=row(),on=row(),ends=row(),actions=row();
    const note=make('small','rule-caption');
    const close=()=>{modal.hidden=true;modal.replaceChildren();delete modal.dataset.naver;};
    modal.hidden=false;modal.dataset.naver='rule';
    const number=(label,value,max)=>{
      const n=make('input');n.type='number';n.min='1';n.max=String(max);n.value=String(value);
      n.setAttribute('aria-label',label);return n;
    };
    const interval=number('반복 간격',rule.interval,99),count=number('반복 횟수',rule.count||10,999);
    count.min=initial?.count===1?'1':'2';
    const end=make('input');end.type='date';end.min=day;end.value=rule.through||shift(day,30);
    end.setAttribute('aria-label','반복 종료일');
    const stepper=n=>{
      const group=make('div','repeat-step');
      const label=n.getAttribute('aria-label');
      group.append(btn('',label+' 줄이기',()=>n.stepDown(),'−'),n,btn('',label+' 늘리기',()=>n.stepUp(),'+'));
      return group;
    };
    const toggle=(label,chosen,fn)=>{
      const button=btn('',label,()=>{fn();paint();},label);
      button.setAttribute('aria-pressed',String(chosen));return button;
    };
    function paint(){
      const f=rule.frequency;
      head.replaceChildren(...Object.entries(frequencies).map(([k,label])=>toggle(label,k===f,()=>rule.frequency=k)));
      const unit={day:'일',week:'주',month:'개월'}[f];
      every.hidden=!unit;
      if(unit)every.replaceChildren(make('span','','간격'),stepper(interval),make('span','',unit+'마다'));
      on.replaceChildren();on.hidden=!['week','month','year'].includes(f);
      if(f==='week'){
        for(const d of '1234560'){
          const button=toggle(weekdays[+d],selected.has(d),()=>selected.has(d)?selected.delete(d):selected.add(d));
          button.disabled=d===first;on.append(button);
        }
      }else if(!on.hidden){
        const date=dateOf(day);
        on.append(toggle('같은 날짜',!rule.ordinal,()=>rule.ordinal=false),
          toggle((Math.floor((date.getDate()-1)/7)+1)+'번째 '+weekdays[date.getDay()]+'요일',rule.ordinal,()=>rule.ordinal=true));
      }
      ends.replaceChildren(make('span','','종료'));
      for(const [k,v] of [['none','없음'],['count','횟수'],['date','날짜']])ends.append(toggle(v,endMode===k,()=>endMode=k));
      if(endMode==='count')ends.append(stepper(count),make('span','','회'));
      if(endMode==='date')ends.append(end);
      note.textContent=day+' 시작'+(f==='week'?' · 시작 요일은 자동으로 포함됩니다.':'');
    }
    function apply(){
      const f=rule.frequency;
      const r={frequency:f,interval:every.hidden?1:Number(interval.value),weekdays:f==='week'?[...selected].sort().join(''):'',
        ordinal:['month','year'].includes(f)&&rule.ordinal,count:endMode==='count'?Number(count.value):null,through:endMode==='date'?end.value:null};
      if(!r.interval||!every.hidden&&!interval.validity.valid){note.textContent='간격은 1~99 사이로 입력하세요.';return;}
      if(f==='weekday'&&'06'.includes(first)){note.textContent='평일 반복은 시작일을 월~금으로 선택하세요.';return;}
      if(endMode==='count'&&(!r.count||!count.validity.valid)){note.textContent='횟수는 '+count.min+'~999 사이로 입력하세요.';return;}
      if(endMode==='date'&&(!r.through||!end.validity.valid)){note.textContent='반복 종료일을 확인하세요.';return;}
      close();accept(r);
    }
    if(!required)actions.append(btn('','반복 안 함',()=>{close();accept(null);},'반복 안 함'));
    actions.append(btn('','반복 설정 취소',close,'취소'),btn('primary','반복 적용',apply,'적용'));
    modal.replaceChildren(make('strong','','네이버 반복 설정'),head,every,on,ends,note,actions);paint();
  }
  let nRequest=null,nTimer=null;
  function nLock(lock){
    editor.inert=lock;
    $('save').disabled=lock;
    $('cancel').disabled=lock;
  }
  function nSend(tab,op,item,token,draft,scope){
    if(nRequest||feed?.busy){info('네이버를 확인하고 있어요. 잠시 후 다시 눌러 주세요.');return;}
    if(item&&!item.key){info('목록을 새로고침한 뒤 다시 선택하세요.');return;}
    const request=Date.now().toString(36)+Math.random().toString(36).slice(2,9);
    nRequest={request,tab,op,item,draft,scope};
    if(op==='inspect'){
      dialog('네이버 '+nLabels[tab],'원본을 확인하고 있어요.',[['취소',()=>{nRequest=null;clearTimeout(nTimer);}]]);
      modal.dataset.naver='true';
    }else{
      nLock(true);
      $('origin').textContent=op==='remove'?'네이버에서 삭제 확인 중…':'네이버에 저장하고 확인 중…';
    }
    nTimer=setTimeout(()=>nResult({request,code:'uncertain'}),95000);
    notify('naver:edit:'+JSON.stringify({request,op,tab,key:item?.key,token,draft,scope}));
  }
  function nResult(res){
    if(!nRequest||res.request!==nRequest.request)return;
    const {tab,op,item,draft,scope}=nRequest;
    nRequest=null;clearTimeout(nTimer);nLock(false);
    if(op==='inspect'){
      modal.hidden=true;modal.replaceChildren();delete modal.dataset.naver;
      if(res.code==='choose'&&tab==='calendar'&&!scope){
        const actions=Object.keys(scopes).filter(k=>res.choices?.includes(k)).map(k=>
          [scopes[k],()=>nSend(tab,'inspect',item,null,null,k)]);
        dialog('반복 일정의 수정·삭제 범위',item.title+'\n이후 또는 전체의 날짜·시간을 바꾸거나 삭제하면 따로 수정한 회차도 사라질 수 있어요.',
          [...actions,['취소']]);
        modal.dataset.naver='scope';return;
      }
      if(res.code==='draft'&&res.draft&&res.token){nEdit(tab,item,res.token,res.draft,scope);return;}
    }
    if(res.code==='ok'){
      const patch={view:({calendar:state.view==='agenda'?'agenda':'events',tasks:'tasks',memo:'notes'})[tab]};
      if(tab==='calendar'&&draft?.day){patch.day=draft.day;patch.month=monthOf(draft.day);}
      finishEdit();change(patch);
      info(op==='remove'?'네이버에서 삭제됐어요.':'네이버에 저장됐어요.');return;
    }
    const messages={
      changed:'다른 곳에서 변경되었거나 같은 항목이 여러 개예요. 새로고침 후 다시 선택하세요.',
      duplicate:'같은 내용의 항목이 이미 있어요. 목록을 확인하세요.',
      login:'네이버에 다시 로그인해 주세요.',busy:'동기화 중입니다. 잠시 후 다시 시도하세요.',
      invalid:'내용과 날짜, 시작·종료 시각을 확인하세요.',
      unsupported:'여기서 안전하게 편집할 수 없는 형식입니다. 네이버에서 확인하세요.',
      unavailable:'네이버 원본을 확인할 수 없어요. 잠시 후 새로고침하세요.',
      uncertain:'반영 여부를 확인하지 못했어요. 다시 저장하기 전에 새로고침하세요.'
    };
    if(op!=='inspect')$('origin').textContent='네이버 · 확인 필요';
    dialog('네이버 '+nLabels[tab],messages[res.code]||'네이버 목록을 새로고침해 주세요.',[['확인']]);
    modal.dataset.naver='true';
  }
  function nEdit(tab,item,token,source={},scope){
    if(nRequest||feed?.busy||!editor.hidden)return;
    const calendar=tab==='calendar',memo=tab==='memo';
    info('');editor.hidden=false;editor.dataset.naver=tab;
    $('caption').textContent='네이버 '+nLabels[tab]+(item?' 수정':' 추가');
    $('origin').textContent=calendar?(scopes[scope]||(item?'개인 일정':'비공개 · 알림 없음')):
      memo&&source.text?.includes('⟦첨부 ')?'⟦첨부⟧ 표시는 유지해 주세요':'네이버에 저장';
    input.maxLength=memo?4000:200;
    input.placeholder=memo?'메모 본문':nLabels[tab]+' 제목';
    const heading=memo?make('input','n-heading'):null;
    if(heading){
      heading.type='text';heading.maxLength=100;heading.placeholder='메모 제목';
      heading.setAttribute('aria-label','네이버 메모 제목');
      heading.value=source.heading||'';
      input.setAttribute('aria-label','네이버 메모 본문');
      input.before(heading);
    }
    input.value=source.text||'';
    options.replaceChildren();
    const fields=make('div','edit-row n-date');
    const date=make('input');
    date.type='date';date.setAttribute('aria-label',calendar?'네이버 일정 시작일':'네이버 할 일 마감일');
    const last=make('input');last.type='date';last.setAttribute('aria-label','네이버 일정 종료일');
    const flag=btn('','날짜 설정',()=>{toggle(!on);});
    let on=false;
    const times=make('div','edit-row n-time');
    const toggle=selected=>{
      on=selected;
      flag.setAttribute('aria-pressed',String(on));
      if(calendar)times.hidden=on;
      else date.disabled=!on;
    };
    const timeInput=(label,value)=>{
      const n=make('input');n.type='time';n.value=value;n.setAttribute('aria-label',label);
      times.append(make('span','',label),n);return n;
    };
    let start,end,repeat=source.repeat;
    const repeatButton=btn('repeat-open','반복 설정',()=>{
      if(!date.value){info('시작일을 먼저 선택하세요.');return;}
      recurrencePicker(date.value,repeat,!!source.repeat,r=>{repeat=r;showRule();});
    });
    function showRule(){repeatButton.textContent=repeat?'반복  ·  '+describeRule(repeat):'반복 안 함';}
    if(!memo){
      flag.textContent=calendar?'종일':'마감일';flag.setAttribute('aria-label',flag.textContent);
      date.value=source.day||(calendar?state.day:today);
      if(calendar){
        last.value=source.endDay||date.value;
        let previous=date.value;
        date.onchange=()=>{
          if(!date.value)return;
          if(!last.value||last.value===previous||last.value<date.value)last.value=date.value;
          if(repeat?.frequency==='week'&&!repeat.weekdays.includes(dayIndex(date.value))){
            const set=new Set(repeat.weekdays);
            if(set.size===1)set.clear();
            set.add(dayIndex(date.value));
            repeat={...repeat,weekdays:[...set].sort().join('')};showRule();
          }
          previous=date.value;
        };
        for(const [field,label] of [[date,'시작일'],[last,'종료일']]){
          const group=make('label','',label);group.append(field);fields.append(group);
        }
        const hour=Math.min(22,screenNow.getHours()+1);
        start=timeInput('시작',source.time||pad(hour)+':00');
        end=timeInput('종료',source.until||pad(hour+1)+':00');
      }
      if(!calendar)fields.append(date);
      fields.append(flag);options.append(fields);
      if(calendar){
        options.append(times);
        if(scope!=='this'){showRule();options.append(repeatButton);}
      }
      toggle(calendar?!!source.allDay:!!source.day);
    }
    editor.querySelector('.danger')?.remove();
    if(item){
      const remove=()=>{if(!nRequest){
        const warning=scope&&scope!=='this'?'\n따로 수정한 회차도 함께 삭제될 수 있어요.':'';
        dialog(scope?scopes[scope]+' 삭제할까요?':'네이버에서도 삭제할까요?',(source.heading||source.text||item.title)+warning,
          [['취소'],['삭제',()=>nSend(tab,'remove',item,token,null,scope),'danger']]);
        modal.dataset.naver='true';
      }};
      $('cancel').before(btn('danger','네이버에서 삭제',remove,'삭제'));
    }
    function save(){
      if(nRequest)return;
      const text=(memo?input.value:input.value.replace(/[\r\n\t]+/g,' ')).trim();
      const draft={text};
      if(memo){
        draft.heading=heading.value.replace(/[\r\n\t]+/g,' ').trim();
        const markers=s=>(s?.match(/⟦첨부 \d+⟧/g)||[]).join();
        if(markers(text)!==markers(source.text)){info('첨부 표시는 순서대로 남겨 주세요.');return;}
        if(markers(text))draft.text=text.split(/(⟦첨부 \d+⟧)/g).map(s=>s.trim()).filter(Boolean).join('\n');
      }
      if(!text&&!draft.heading){info(memo?'제목이나 본문을 입력하세요.':'내용을 입력하세요.');return;}
      if(calendar||(!memo&&on)){
        if(!date.value||!date.validity.valid){info(calendar?'시작일을 선택하세요.':'마감일을 선택하세요.');return;}
        draft.day=date.value;
      }
      if(calendar){
        if(!last.value||!last.validity.valid||last.value<date.value){info('종료일은 시작일과 같거나 더 늦어야 해요.');return;}
        draft.endDay=last.value;draft.allDay=on;
        if(!on){
          if(!start.value||!end.value||(draft.day===draft.endDay&&end.value<=start.value)){info('종료 시각은 시작 시각보다 늦어야 해요.');return;}
          draft.time=start.value;draft.until=end.value;
        }
      }
      if(calendar&&repeat){
        const gap=(Date.parse(last.value)-Date.parse(date.value))/86400000;
        if(gap>7&&gap!==14){info('반복 일정은 당일, 1~7일 뒤 또는 14일 뒤에 끝나도록 지정하세요.');return;}
        if(repeat.frequency==='weekday'&&'06'.includes(dayIndex(date.value))){info('시작일을 평일로 선택하세요.');return;}
        if(repeat.through&&repeat.through<draft.day){info('반복 종료일을 확인하세요.');return;}
        draft.repeat=repeat;
      }
      const send=()=>nSend(tab,item?'edit':'add',item,token,draft,scope);
      if(scope==='after'||scope==='all'){
        dialog(scopes[scope]+' 수정할까요?',describeRule(repeat)+'\n날짜·시간 또는 반복 규칙을 바꾸면 따로 수정한 회차가 사라질 수 있어요.',
          [['취소'],['수정',send,'primary']]);
        modal.dataset.naver='true';
      }else send();
    }
    $('save').onclick=save;$('cancel').onclick=finishEdit;
    let active;
    function typeInto(target){
      if(target===active)return;
      active=target;keyboard?.destroy();
      keyboard=window.edgeKeyboard($('keypad'),target,save,()=>{},'저장');
    }
    if(heading){
      heading.onfocus=()=>typeInto(heading);
      input.onfocus=()=>typeInto(input);
    }
    const first=heading&&!item?heading:input;
    typeInto(first);first.focus({preventScroll:true});first.setSelectionRange(first.value.length,first.value.length);
    paintIcons();
  }
  const letter=$('letter'),pageText=$('letter-scroll');
  let opened=null,letterTimer,size=4.2;
  const media=$('media'),fileList=$('media-list'),filePane=$('media-scroll'),filePills=$('letter-files');
  let fileView=null,fileTimer;
  const ticket=()=>Date.now().toString(36)+Math.random().toString(36).slice(2,10);
  function clearFile(){
    clearTimeout(fileTimer);
    $('media-frame').replaceChildren();
    $('media-text').replaceChildren();$('media-text').hidden=true;
    $('media-pages').hidden=true;$('media-again').hidden=true;
    $('media-status').textContent='';
    filePane.scrollTop=filePane.scrollLeft=0;
  }
  function exitFile(){
    if(!fileView)return;
    if(!disposed)notify('mail:cancel-file');
    fileView=null;clearFile();media.hidden=true;
    $('media-name').replaceChildren();fileList.replaceChildren();
    if(opened&&!disposed){pageText.scrollTop=opened.scroll||0;measureLetter();$('letter-back').focus({preventScroll:true});}
  }
  const invalidate=()=>{if(fileView&&opened)fileError('unavailable');};
  function fileError(code){
    if(!fileView)return;
    clearTimeout(fileTimer);fileView.token=null;
    const reason={
      unsupported:'이 형식은 미리보기를 지원하지 않아요.',
      large:'미리보기 용량을 초과했어요. 파일은 20MB까지 열 수 있습니다.'
    };
    $('media-status').textContent=reason[code]||'미리보기를 불러오지 못했어요.\n보호된 문서이거나 이미지 주소가 만료됐을 수 있습니다.';
    $('media-again').hidden=!!reason[code];
  }
  function zoomFile(value){
    if(!fileView)return;
    const frame=$('media-frame').firstElementChild;
    const factor=fileView.zoom=Math.max(.5,Math.min(5,value));
    $('media-less').disabled=factor<=.5;$('media-more').disabled=factor>=5;
    if(frame&&frame.naturalWidth){
      const fit=Math.min(filePane.clientWidth/frame.naturalWidth,filePane.clientHeight/frame.naturalHeight);
      const readable=Math.min(filePane.clientWidth*.91,Math.max(frame.naturalWidth,frame.naturalWidth*fit));
      const width=value===0?frame.naturalWidth*fit:readable*factor;
      frame.style.width=Math.floor(width)+'px';
      fileView.zoom=width/readable;
    }
    $('media-text').style.fontSize=(4.1*(value===0?1:factor))+'vh';
  }
  function displayFile(d){
    if(!fileView||!fileView.token||d.preview!==fileView.token||d.request!==opened?.request||d.provider!==opened.provider)return;
    clearTimeout(fileTimer);fileView.token=null;
    if(d.code!=='preview'||!d.view){fileError(d.code);return;}
    const {image,text,page,pages}=d.view;
    if(page!==fileView.page||!Number.isInteger(pages)||pages<=page){fileError('unavailable');return;}
    $('media-status').textContent='';
    if(typeof image==='string'&&/^data:image\/(?:png|jpeg);base64,/.test(image)){
      const img=make('img');img.id='h-media-image';img.alt=opened.files[fileView.index].name;img.draggable=false;
      img.onload=()=>{if(img.isConnected&&fileView)zoomFile(fileView.zoom);};
      img.onerror=()=>{if(img.isConnected)invalidate();};
      $('media-frame').replaceChildren(img);img.src=image;
    }else if(typeof text==='string'&&text.trim()){
      $('media-text').textContent=text;$('media-text').hidden=false;zoomFile(fileView.zoom);
    }else{fileError('unsupported');return;}
    $('media-pages').hidden=pages<=1;
    $('media-prev').disabled=page<=0;$('media-next').disabled=page+1>=pages;
    $('media-count').textContent=(page+1)+' / '+pages;
  }
  function openFile(index,page=0){
    const file=opened?.files?.[index];
    if(!file)return;
    if(!fileView)opened.scroll=pageText.scrollTop;
    const previous=fileView;
    const token=ticket();
    fileView={index,page,token,zoom:previous?.index===index?previous.zoom:1};
    clearFile();media.hidden=false;
    $('media-name').textContent=file.name;
    if(!previous){
      fileList.replaceChildren();
      for(const group of [false,true]){
        const items=opened.files.map((entry,i)=>({entry,i})).filter(({entry})=>!!entry.inline===group);
        if(!items.length)continue;
        fileList.append(make('small','',(group?'본문 이미지':'첨부파일')+'  '+items.length));
        for(const {entry,i} of items){
          const label=make('span','',entry.name);label.dir='auto';
          const badge=entry.kind==='pdf'?'PDF':entry.kind==='image'?'IMG':entry.kind==='text'?'문서':'파일';
          const button=btn('',entry.name,()=>openFile(i),make('b','',badge),label);
          button.dataset.file=i;fileList.append(button);
        }
      }
    }
    for(const el of fileList.querySelectorAll('[data-file]')){
      const selected=+el.dataset.file===index;el.setAttribute('aria-pressed',String(selected));
      if(selected)el.scrollIntoView({block:'nearest'});
    }
    $('media-back').focus({preventScroll:true});
    if(!file.supported){notify('mail:cancel-file');fileError('unsupported');return;}
    const picture=opened.pictures?.get(index);
    if(picture?.source){showCached(index,picture.source);return;}
    if(picture&&picture.source===undefined){
      fileView.pendingPicture=index;
      $('media-status').textContent='본문 이미지를 불러오고 있어요…';return;
    }
    $('media-status').textContent=file.external?'외부 이미지를 불러오고 있어요…':'미리보기를 불러오고 있어요…';
    fileTimer=setTimeout(()=>{
      if(fileView?.token===token){notify('mail:cancel-file');fileError('unavailable');}
    },85000);
    notify(['mail','file',opened.provider,opened.request,token,index,page].join(':'));
  }
  $('media-back').onclick=exitFile;
  $('media-less').onclick=()=>zoomFile(fileView.zoom-.25);
  $('media-more').onclick=()=>zoomFile(fileView.zoom+.25);
  $('media-fit').onclick=()=>{zoomFile(0);filePane.scrollTop=filePane.scrollLeft=0;};
  $('media-prev').onclick=()=>openFile(fileView.index,fileView.page-1);
  $('media-next').onclick=()=>openFile(fileView.index,fileView.page+1);
  $('media-again').onclick=()=>openFile(fileView.index,fileView.page);
  // Only the host resolves image locations. Insert placeholders in document order
  // before any requests so slow images cannot reorder the rest of the letter.
  function composeLetter(text,files){
    const out=$('letter-text'),places=[];
    out.replaceChildren();filePills.replaceChildren();
    opened.pictures=new Map();opened.queue=[];opened.inFlight=new Map();
    const count=files.filter(f=>!f.inline).length;
    filePills.hidden=count===0;
    if(count){
      const first=files.findIndex(f=>!f.inline);
      const name=(count>1?'첨부 '+count+'개':'첨부')+'  ·  '+files[first].name;
      filePills.append(btn('','첨부파일 보기',()=>openFile(first),make('span','',name)));
    }
    files.forEach((file,index)=>{
      if(!file.inline||file.kind!=='image'||!file.supported)return;
      const points=file.places?.length?file.places:[{at:text.length,order:index}];
      for(const {at,order} of points){
        if(Number.isInteger(at)&&at>=0&&at<=text.length)places.push({at,order,index});
      }
    });
    let offset=0;
    for(const {at,index} of places.sort((a,b)=>a.at-b.at||a.order-b.order)){
      if(at>offset)out.append(document.createTextNode(text.slice(offset,at)));
      offset=at;
      if(!opened.pictures.has(index)){
        opened.pictures.set(index,{boxes:[],index});
        opened.queue.push(index);
      }
      const box=make('span','letter-picture loading','이미지 불러오는 중…');
      opened.pictures.get(index).boxes.push(box);out.append(box);
    }
    if(offset<text.length)out.append(document.createTextNode(text.slice(offset)));
    loadPictures();
  }
  function loadPictures(){
    while(opened?.queue?.length&&opened.inFlight.size<3){
      const index=opened.queue.shift(),token=ticket(),picture=opened.pictures.get(index);
      for(const box of picture.boxes){
        box.className='letter-picture loading';box.textContent='이미지 불러오는 중…';
      }
      opened.inFlight.set(token,picture);
      picture.timer=setTimeout(()=>{
        if(opened?.inFlight?.get(token)===picture)inlinePhoto({provider:opened.provider,request:opened.request,preview:token});
      },82000);
      notify(['mail','file',opened.provider,opened.request,token,index,'inline'].join(':'));
    }
  }
  function failedPicture(picture){
    picture.source=null;
    for(const box of picture.boxes){
      box.className='letter-picture failed';
      box.replaceChildren(btn('','이미지 다시 불러오기',()=>{
        if(opened?.pictures?.get(picture.index)!==picture||picture.retrying)return;
        picture.retrying=true;opened.queue.unshift(picture.index);loadPictures();
      },'이미지를 불러오지 못했어요 · 다시 시도'));
    }
    measureLetter();
  }
  function inlinePhoto(d){
    if(!opened||opened.request!==d.request||opened.provider!==d.provider)return false;
    const picture=opened.inFlight?.get(d.preview);
    if(!picture)return false;
    opened.inFlight.delete(d.preview);clearTimeout(picture.timer);picture.retrying=false;
    const {index}=picture,source=d.view?.image;
    if(d.code==='preview'&&typeof source==='string'&&/^data:image\/(?:png|jpeg);base64,/.test(source)){
      picture.source=source;
      for(const box of picture.boxes){
        const img=make('img');
        img.draggable=false;img.alt=opened.files[index].name;img.tabIndex=0;
        img.setAttribute('role','button');img.setAttribute('aria-label',img.alt+' 확대');
        img.onclick=()=>openFile(index);
        img.onkeydown=e=>{if(e.key==='Enter'||e.key===' '){e.preventDefault();openFile(index);}};
        img.onload=()=>{if(img.isConnected)measureLetter();};
        img.onerror=()=>{if(img.isConnected)failedPicture(picture);};
        box.className='letter-picture';box.replaceChildren(img);img.src=source;
      }
    }else failedPicture(picture);
    if(fileView?.pendingPicture===index)showCached(index,picture.source);
    loadPictures();measureLetter();return true;
  }
  function showCached(index,image){
    if(!fileView||fileView.index!==index)return;
    delete fileView.pendingPicture;
    displayFile({provider:opened.provider,request:opened.request,preview:fileView.token,
      code:image?'preview':'unavailable',view:{page:0,pages:1,image}});
  }
  function measureLetter(){
    if(!opened||disposed)return;
    const max=pageText.scrollHeight-pageText.clientHeight;
    $('letter-up').disabled=pageText.scrollTop<1;
    $('letter-down').disabled=pageText.scrollTop>=max-1;
    $('letter-progress').textContent=max>0?Math.round(100*pageText.scrollTop/max)+'%':'';
    $('letter-smaller').disabled=size<=3.2;
    $('letter-larger').disabled=size>=6.2;
  }
  pageText.onscroll=measureLetter;
  for(const [id,direction] of [['up',-1],['down',1]]){
    $('letter-'+id).onclick=()=>pageText.scrollBy({top:direction*pageText.clientHeight*.83,behavior:'smooth'});
  }
  for(const [id,step] of [['smaller',-.5],['larger',.5]]){
    $('letter-'+id).onclick=()=>{
      const pos=pageText.scrollTop/Math.max(1,pageText.scrollHeight-pageText.clientHeight);
      size=Math.max(3.2,Math.min(6.2,size+step));
      letter.style.setProperty('--letter-size',size+'vh');
      pageText.scrollTop=pos*(pageText.scrollHeight-pageText.clientHeight);measureLetter();
    };
  }
  function closeLetter(){
    if(!opened)return;
    for(const picture of opened.inFlight?.values()||[])clearTimeout(picture.timer);
    opened=null;exitFile();clearTimeout(letterTimer);filePills.replaceChildren();filePills.hidden=true;
    if(!disposed)notify('mail:cancel');
    letter.hidden=true;
    for(const id of ['source','sender','time','title','message','text'])$('letter-'+id).replaceChildren();
    get('.hub-grid').inert=false;get('#home-footer').inert=false;
  }
  $('letter-back').onclick=closeLetter;
  letter.onkeydown=e=>{if(e.key==='Escape'){e.preventDefault();e.stopPropagation();if(fileView)exitFile();else closeLetter();}};
  function letterResult(d){
    if(!opened||opened.request!==d.request||opened.provider!==d.provider||!opened.waiting)return;
    clearTimeout(letterTimer);opened.waiting=false;
    opened.files=d.code==='ok'&&Array.isArray(d.files)?d.files:[];
    const ok=d.code==='ok'&&typeof d.body==='string'&&(!!d.body.trim()||opened.files.length>0);
    const reason={
      changed:'메일 목록이 바뀌었어요. 목록에서 다시 선택하세요.',
      empty:'표시할 본문이나 파일이 없어요.',
      busy:'다른 항목을 동기화하고 있어요. 잠시 후 다시 시도하세요.',
      account:'연결된 메일 계정을 확인하세요.'
    };
    $('letter-message').textContent=ok?'':reason[d.code]||'본문을 불러오지 못했어요. 잠시 후 다시 시도하세요.';
    $('letter-retry').hidden=ok||['empty','changed','account'].includes(d.code);
    // Untrusted message data never becomes a link, HTML or an executable action.
    composeLetter(ok?d.body:'',opened.files);
    measureLetter();
  }
  function requestLetter(){
    if(!opened||opened.waiting)return;
    const {id,provider}=opened;
    const request=ticket();
    opened.request=request;opened.waiting=true;
    $('letter-retry').hidden=true;
    $('letter-message').textContent='본문을 불러오고 있어요…';
    pageText.scrollTop=0;measureLetter();
    if(!id){letterResult({request,provider,code:'changed'});return;}
    letterTimer=setTimeout(()=>{
      if(opened?.request!==request)return;
      notify('mail:cancel');letterResult({request,provider,code:'timeout'});
    },75000);
    notify('mail:body:'+provider+':'+request+':'+id);
  }
  $('letter-retry').onclick=requestLetter;
  function showLetter(provider,item){
    if(opened||state.view!=='mail')return;
    const google=provider==='g';
    opened={provider,id:google?item.id:item.key};
    const at=google&&item.sent?new Date(item.sent):null;
    $('letter-source').replaceChildren(sourceBadge(google?'Google':'네이버'),google?'Gmail':'네이버 메일');
    $('letter-title').textContent=(google?item.subject:item.title)||'(제목 없음)';
    $('letter-sender').textContent=(google?item.sender:item.detail)||'보낸 사람 미표시';
    $('letter-time').textContent=at?at.toLocaleString('ko-KR',{dateStyle:'medium',timeStyle:'short'}):item.time||'';
    letter.hidden=false;get('.hub-grid').inert=true;get('#home-footer').inert=true;
    $('letter-back').focus({preventScroll:true});requestLetter();
  }
  function naverRow(key,item){
    const read=()=>key==='mail'?showLetter('n',item):nSend(key,'inspect',item);
    if(key==='mail'){
      const sender=make('b','',item.detail||'보낸 사람 미표시'),title=make('span','',item.title);
      title.dir=sender.dir='auto';sender.prepend(sourceBadge('네이버'));
      body.append(btn('mail-row'+(item.unread?' unread':''),sender.textContent+', '+item.title,read,
        make('i','mark'),sender,make('time','',item.time||''),title));
    }else{
      const row=make('div','hub-line');
      const link=btn('hub-read',item.title,read);
      link.append(sourceBadge('네이버'));
      if(key==='calendar')link.append(make('time','',naverTime(item,state.view==='agenda'?item.day:state.day)));
      const label=make('span','',item.title);
      const sub=key==='calendar'?naverDates(item):item.detail;
      label.append(make('small','',sub?'네이버 · '+sub:'네이버'));
      link.append(label,icon('pencil'));row.append(link);body.append(row);
    }
  }
  function monthAgenda(){
    const card=monthCard(state.month);
    heading.textContent='월별 일정';
    tools.append(btn('hub-arrow','달력으로 돌아가기',()=>change({view:'calendar'}),icon('calendar-days')));
    newButton('event');
    const strip=make('div','naver-caption');
    const month=make('input');
    month.type='month';month.value=state.month.slice(0,7);month.setAttribute('aria-label','일정 월 선택');
    month.onchange=()=>{if(/^\d{4}-\d{2}$/.test(month.value))chooseDate(month.value+'-01','agenda');};
    function move(step){
      const d=dateOf(state.month);
      d.setMonth(d.getMonth()+step);chooseDate(keyOf(d),'agenda');
    }
    const last=dateOf(state.month);last.setMonth(last.getMonth()+1);
    const from=+new Date(state.month+'T00:00:00'),until=+new Date(keyOf(last)+'T00:00:00');
    const main=appointments.filter(i=>i.start<until&&i.end>from).map(i=>{
      const start=new Date(i.start),day=i.start<from?state.month:keyOf(start);
      return {...i,day,time:i.full?(i.holiday?'공휴일':'종일'):i.start<from?'계속':hm(start)};
    });
    const rows=combinedEvents(main,card?.items||[],state.month,true);
    strip.append(btn('hub-arrow','이전 달',()=>move(-1),icon('chevron-left')),month,
      btn('hub-arrow','다음 달',()=>move(1),icon('chevron-right')),
      btn('','이번 달',()=>chooseDate(today,'agenda'),'이번 달'),make('span','',rows.length+'건'));
    body.append(strip);
    const notice=sourceNotice('calendar',card);
    if(!covered(state.month))body.append(make('small','source-notice','Google 일정 조회 기간 밖입니다.'));
    if(!rows.length&&!notice)empty('선택한 달에 일정이 없어요.');
    appendEntries('event',rows);
  }
  function sourceNotice(key,card){
    if(!linkedNaver()||card)return false;
    body.append(make('small','source-notice',feed.busy?'네이버 확인 중…':'네이버 목록을 불러오지 못했어요. 하단에서 다시 동기화하세요.'));
    return true;
  }
  function combinedEvents(main,items,day,month=false){
    const rows=[...main,...items.map(n=>({naver:n,day:n.day,time:naverTime(n,month?n.day:day),title:n.title}))];
    const key=i=>(month?i.day:day)+(/^\d\d:\d\d$/.test(i.time)?i.time:'');
    return rows.sort((a,b)=>key(a).localeCompare(key(b)));
  }
  function updateCenter(){
    updateNaverWidgets();
    showClock();
    const remaining=tasks.filter(t=>!t.done);
    const dayList=calendar[today]||[];
    const next=dayList.find(e=>!e.full&&e.end>screenNow)||dayList[0];
    const due=habits.filter(a=>planned(a,today)),n=due.filter(a=>marked(a,today)).length;
    const mail=data.mail;
    const badge=Number.isInteger(mail?.count)?mail.count.toLocaleString('ko-KR')+'통':'–';
    const stamp=mail?.updated?hm(new Date(mail.updated)):'';
    const caption=mail?.state==='loading'?'Gmail 확인 중':stamp?'안 읽음 · '+stamp+' 확인':
      mail?.state==='offline'?'다시 확인':mail?.state==='account'?'계정 확인':mail?.state==='setup'||mail?.state==='link'?'연결 확인':'Gmail 확인 중';
    get('[data-open=mail]').dataset.unread=String(mail?.count>0);
    const rows={
      mail:[caption,badge],
      tasks:[remaining[0]?.title||(tasks.length?'모두 완료':'할 일 추가'),tasks.length-remaining.length+' / '+tasks.length],
      events:[next?next.time+' '+next.title:covered(today)?'일정 없음':'캘린더 확인',dayList.length+'건'],
      notes:[notes[0]?.title.split(String.fromCharCode(10))[0]||'빠른 메모',notes.length+'개'],
      habits:[due.length?due.length===n?'모두 완료':due.length+'개 중 '+n+'개 완료':habits.length?'오늘은 쉬는 날':'습관 추가',due.length?Math.round(n/due.length*100)+'%':'–']
    };
    for(const item of all('[data-open]')){
      const which=item.dataset.open;
      item.setAttribute('aria-controls','hub-info');
      const selected=state.view==='agenda'?'events':state.view==='events' && state.day!==today?'weekly':state.view;
      item.setAttribute('aria-pressed',String(which===selected));
      if(!rows[which])continue;
      const [caption,amount]=rows[which];
      const b=item.querySelector('b'),key=shortcuts[which];
      const both=key&&linkedNaver();
      b.classList.toggle('source-counts',!!both);
      let preview=caption;
      if(both){
        const [count,summary]=naverPreview(key,feed.cards[key]);
        const source=which==='mail'||which==='events'&&data.calendar?.events?.length?'Google':sourceName();
        const first=make('span'),second=make('span');
        first.append(sourceBadge(source),amount);
        second.dataset.summary=key;second.append(sourceBadge('네이버'),count);
        b.replaceChildren(first,second);
        if(which==='events'&&naverDay(today).length&&!next||which==='tasks'&&!remaining.length&&feed.cards.tasks?.items.length||
            which==='notes'&&!notes.length&&feed.cards.memo?.items.length)preview=summary;
      }else b.textContent=amount;
      item.querySelector('small').textContent=preview;
    }
  }
  function change(patch){
    const wasMail=state.view==='mail',previousMonth=state.month;
    Object.assign(state,patch);
    const isMail=state.view==='mail';
    if(wasMail!==isMail){
      if(!isMail&&data.mail)data.mail={...data.mail,recent:null,unread:null};
      state.mailTab='recent';
    }
    if(feed?.cards.calendar&&(previousMonth!==state.month||patch.view==='agenda')&&
        (feed.wanted!==state.month.slice(0,7)||!monthCard(state.month))&&
        (feed.wanted||state.month!==monthOf(today)))notify('naver:month:'+state.month.slice(0,7));
    if(isMail&&patch.view==='mail')notify('mail:show');
    if(isMail&&patch.mailTab==='files')notify('mail:files');
    if(wasMail&&!isMail){closeLetter();notify('mail:hide');}
    draw(true);
  }
  all('[data-open]').forEach(node=>{
    node.onclick=()=>{
      const view=node.dataset.open;
      const next={view};
      if(view==='events'){next.day=today;next.month=monthOf(today);}
      if(view==='weather'){next.mode='hour';next.hour=0;}
      if(view==='habits')next.period='today';
      if(view==='calendar')next.month=state.day.slice(0,7)+'-01';
      change(next);
    };
  });
  function switches(key,options){
    for(const [v,label] of options){
      const toggle=btn('',label,()=>change({[key]:v}),label);
      toggle.setAttribute('aria-pressed',String(state[key]===v));
      tools.append(toggle);
    }
  }
  function tick(on,label,fn){
    const button=btn('hub-tick',label,fn,icon(on?'circle-check':'circle'));
    button.setAttribute('aria-pressed',String(on));
    return button;
  }
  function shift(key,n){
    const date=dateOf(key);
    date.setDate(date.getDate()+n);
    return keyOf(date);
  }
  function weekOf(key){
    const first=shift(key,-((dateOf(key).getDay()+6)%7));
    return Array.from({length:7},(_,n)=>shift(first,n));
  }
  function chooseDate(day,view='events'){
    change({view,day,month:day.slice(0,7)+'-01'});
  }
  function moveWeek(n){
    chooseDate(shift(state.day,n*7),'weekly');
  }
  get('#wk-prev').onclick=()=>moveWeek(-1);
  get('#wk-next').onclick=()=>moveWeek(1);
  get('#wk-current').onclick=()=>chooseDate(state.day);
  get('#wk-today').onclick=()=>chooseDate(today);
  function dateStrip(){
    const strip=get('#wk-days');
    strip.replaceChildren();
    get('#wk-current').textContent=textOf(dateOf(state.day));
    get('#wk-today').hidden=state.day===today;
    weekOf(state.day).forEach((key,n)=>{
      const d=dateOf(key);
      const count=(calendar[key]?.length||0)+naverDay(key).length;
      const cell=btn(count?'hub-booked':'',textOf(d)+' '+week[n]+'요일, 일정 '+count+'건',()=>chooseDate(key),make('small','',week[n]),make('b','',d.getDate()));
      cell.dataset.day=key;
      cell.setAttribute('aria-controls','hub-info');
      cell.setAttribute('aria-pressed',String(key===state.day));
      if(key===today)cell.setAttribute('aria-current','date');
      strip.append(cell);
    });
  }
  function drawWeek(){
    const days=weekOf(state.day);
    const labels=days.map(key=>dateOf(key));
    const start=labels[0],end=labels[6];
    const stamp=d=>(d.getMonth()+1)+'.'+d.getDate();
    heading.textContent=stamp(start)+' – '+stamp(end);
    tools.append(btn('hub-arrow','이전 주 일정',()=>moveWeek(-1),icon('chevron-left')),
      btn('','이번 주 일정',()=>chooseDate(today,'weekly'),'이번 주'),
      btn('hub-arrow','다음 주 일정',()=>moveWeek(1),icon('chevron-right')));
    days.forEach((key,n)=>{
      const rows=combinedEvents(calendar[key],naverDay(key),key);
      const entry=btn('wk-agenda',textOf(labels[n])+' '+week[n]+'요일, 일정 '+rows.length+'건',()=>chooseDate(key));
      entry.append(make('strong','',labels[n].getDate()+' '+week[n]));
      if(key===today)entry.setAttribute('aria-current','date');
      if(rows.length)entry.append(make('time','',rows[0].time),make('span','',(rows[0].naver?'N · ':'')+rows[0].title));
      else entry.append(make('span','wk-none',covered(key)?'일정 없음':'조회 범위 밖'));
      entry.append(make('small','',rows.length>1?'+'+(rows.length-1):''),icon('chevron-right'));
      entry.dataset.agenda=key;
      body.append(entry);
    });
  }
  function drawMonth(){
    const first=dateOf(state.month), year=first.getFullYear(), month=first.getMonth();
    heading.textContent=year+'년 '+(month+1)+'월';
    const move=step=>{
      const lastDay=new Date(year,month+step+1,0).getDate();
      const day=Math.min(dateOf(state.day).getDate(),lastDay);
      chooseDate(keyOf(new Date(year,month+step,day)),'calendar');
    };
    tools.append(btn('hub-arrow','이전 달',()=>move(-1),icon('chevron-left')),
      btn('','오늘 날짜로',()=>change({month:monthOf(today),day:today}),'오늘'),
      btn('hub-arrow','다음 달',()=>move(1),icon('chevron-right')));
    const picker=make('div','hub-month');
    week.forEach(d=>picker.append(make('span','',d)));
    const offset=(first.getDay()+6)%7, size=Math.ceil((offset+new Date(year,month+1,0).getDate())/7)*7;
    for(let i=0;i<size;i++){
      const date=new Date(year,month,i-offset+1);
      const key=keyOf(date), extra=naverDay(key).length, num=(calendar[key]?.length||0)+extra;
      const day=btn('',textOf(date)+' '+weekdays[date.getDay()]+'요일, 일정 '+num+'건',()=>change({
        view:'events',day:key,month:keyOf(new Date(date.getFullYear(),date.getMonth(),1))
      }),String(date.getDate()));
      if(calendar[key]?.some(e=>e.holiday))day.classList.add('hub-holiday');
      if(num)day.classList.add('hub-booked');
      if(extra)day.classList.add('naver-day');
      if(date.getMonth()!==month)day.classList.add('hub-other');
      day.setAttribute('aria-pressed',String(key===state.day));
      if(key===today)day.setAttribute('aria-current','date');
      day.dataset.date=key;
      picker.append(day);
    }
    body.append(picker);
  }
  function empty(label){
    const box=make('div','hub-empty',label);
    body.append(box);
  }
  function dialog(title,detail,actions){
    modal.hidden=false;modal.replaceChildren();
    modal.append(make('strong','',title),make('p','',detail));
    const row=make('div','edit-row');
    const close=()=>{modal.hidden=true;modal.replaceChildren();delete modal.dataset.naver;};
    for(const [label,fn,style] of actions)row.append(btn(style||'',label,()=>{close();fn?.();},label));
    modal.append(row);
  }
  function remove(row){
    dialog('삭제할까요?',row.title,[['취소'],['삭제',()=>{
      if(row.gcal)eventChange({action:'remove',key:row.gcal},finishEdit);
      else if(row.key)listChange({action:'remove',key:row.key,day:row.day},finishEdit);
      else submit({op:'remove',id:row.id},finishEdit);
    },'danger']]);
  }
  function finishEdit(){
    delete editor.dataset.naver;
    editor.querySelector('.n-heading')?.remove();
    input.onfocus=null;input.setAttribute('aria-label','내용');
    keyboard?.destroy();keyboard=null;editor.hidden=true;input.value='';
    options.replaceChildren();$('keypad').replaceChildren();
  }
  const defaultsFor={task:'할 일',note:'메모',event:'일정',habit:'습관',alarm:'알람'};
  function chooseTime(time,initial){
    function segment(unit,max,num){
      const wrap=make('div'),value=make('select');
      value.setAttribute('aria-label',unit);
      for(let n=0;n<max;n++)value.append(new Option(pad(n),pad(n)));
      value.value=num;
      const step=by=>{value.value=pad((Number(value.value)+max+by)%max);};
      wrap.append(btn('',unit+' 줄이기',()=>step(-1),icon('minus')),value,btn('',unit+' 늘리기',()=>step(1),icon('plus')));
      time.append(wrap);
      return value;
    }
    const h=segment('시',24,initial.slice(0,2));
    time.append(make('b','',':'));
    const m=segment('분',60,initial.slice(3));
    return ()=>h.value+':'+m.value;
  }
  function repeatDays(row){
    const presets=make('div','al-repeat'),days=make('div','al-week');
    presets.append(make('span','','반복'));
    const refresh=()=>{
      presets.querySelectorAll('button').forEach(b=>b.setAttribute('aria-pressed',String(row.days===b.dataset.rule)));
      Array.from(days.children).forEach((b,i)=>b.setAttribute('aria-pressed',String(row.days[i]==='1')));
    };
    for(const [name,rule] of [['한 번',quiet],['평일','1111100'],['매일','1111111']]){
      if(row.kind==='habit'&&rule===quiet)continue;
      const flag=btn('',name,()=>{row.days=rule;refresh();},name);
      flag.dataset.rule=rule;presets.append(flag);
    }
    week.forEach((name,i)=>days.append(btn('',name+'요일',()=>{
      const days=row.days.slice(0,i)+(row.days[i]==='1'?'0':'1')+row.days.slice(i+1);
      if(days===quiet&&row.kind==='habit'){info('반복 요일을 하나 이상 선택하세요.');return;}
      row.days=days;refresh();
    },name)));
    refresh();
    options.append(presets,days);
  }
  function remindMinutes(a){
    const list=make('select');
    list.setAttribute('aria-label','일정 알림');
    for(const n of [-1,0,5,10,15,30,60])list.append(new Option(n<0?'알림 없음':n===0?'시작할 때':n+'분 전',String(n)));
    list.value=String(a.lead??-1);
    list.onchange=()=>{a.lead=Number(list.value);};
    return list;
  }
  function reminderOf(e){return data.board.items.find(x=>x.kind==='reminder'&&x.link===e.key);}
  function remoteDetail(e){
    const rem=reminderOf(e);
    const a=rem?{...rem}:{kind:'reminder',title:'일정',lead:-1,link:e.key};
    const canRing=!e.full&&e.start>screenNow&&/^[0-9a-f]{24}$/i.test(e.key);
    const actions=[['닫기']];
    if(canRing||rem)actions.push(['알림 저장',()=>{
      if(a.lead>=0)putItem(a);
      else if(rem)submit({op:'remove',id:rem.id});
    },'primary']);
    const date=e.full?noteDate(state.day):noteDate(keyOf(new Date(e.start)));
    dialog(e.holiday?'공휴일':'Google 캘린더 · 읽기 전용',date+'  '+(e.full?e.time:hm(new Date(e.start))+' – '+hm(new Date(e.end)))+'\n'+e.title,actions);
    if(canRing||rem){
      const box=make('label','edit-row','이 PC에서 알림');
      box.append(remindMinutes(a));modal.insertBefore(box,modal.lastChild);
    }
  }
  function edit(kind,src){
    if(!ready())return;
    if(kind==='task'&&data.state==='busy'){info('동기화 중입니다.');return;}
    const signed=!!data.todo.signed;
    if(src?.remote){
      if(!src.edit||!signed){remoteDetail(src);return;}
      const at=new Date(src.start);
      src={gcal:src.key,title:src.title,day:keyOf(at),time:hm(at),lead:reminderOf(src)?.lead??-1};
    }
    if(kind==='task'&&src?.attempt){dialog('동기화 확인 대기',src.title,[['닫기']]);return;}
    const item={id:src?.id||'',kind,title:src?.title||'',day:src?.day||(kind==='event'?state.day:today),time:src?.time||'',
      days:src?.days||(kind==='habit'?'1111111':quiet),on:true,lead:src?.lead??-1,pin:!!src?.pin};
    editor.hidden=false;
    $('caption').textContent=defaultsFor[kind]+(src?' 수정':' 추가');
    const place=signed&&({task:'Google 할 일에 저장',event:'Google 캘린더에 저장',note:'Google 할 일 ‘제논 메모’에 저장',habit:'Google 할 일 ‘제논 습관’에 저장'})[kind]||'이 PC에 저장';
    $('origin').textContent=(kind==='event'?noteDate(item.day)+' · ':'')+place;
    input.maxLength=({task:100,note:4000,event:180,alarm:60,habit:40})[kind];
    input.value=item.title;input.placeholder=kind==='alarm'?'알람 이름 (선택)':defaultsFor[kind]+' 입력';
    options.replaceChildren();
    let getTime;
    if(['event','alarm','habit'].includes(kind)){
      const picker=make('div','al-time');
      const later=new Date(Date.now()+30*60000);
      const initial=kind==='event'&&item.day===today&&keyOf(later)!==today?'23:59':hm(later);
      getTime=chooseTime(picker,item.time||initial);
      if(kind==='habit'){
        picker.hidden=!item.time;
        const toggle=btn('','습관 알림',()=>{picker.hidden=!picker.hidden;toggle.setAttribute('aria-pressed',String(!picker.hidden));},'습관 알림');
        toggle.setAttribute('aria-pressed',String(!picker.hidden));
        const original=getTime;
        getTime=()=>picker.hidden?'':original();
        const row=make('div','edit-row');row.append(toggle,make('span','msg','완료한 날은 알리지 않아요'));options.append(row);
      }
      options.append(picker);
      if(kind==='event'){
        const row=make('label','edit-row','알림');row.append(remindMinutes(item));options.append(row);
      }else repeatDays(item);
    }
    if(kind==='note'){
      const pin=btn('','위에 고정',()=>{item.pin=!item.pin;pin.setAttribute('aria-pressed',String(item.pin));},icon('pin'),'위에 고정');
      pin.setAttribute('aria-pressed',String(item.pin));
      const row=make('div','edit-row');
      row.append(pin);
      if(src)row.append(btn('','할 일로 추가',()=>{
        const text=input.value.trim().split('\n')[0].slice(0,100);
        if(!text)return;
        dialog('오늘 할 일에 추가할까요?',text,[['취소'],['추가',()=>listChange({action:'add',day:today,title:text},()=>{info('오늘 할 일에 추가했어요.');}),'primary']]);
      },'할 일로 추가'));
      options.append(row);
    }
    const old=$('edit').querySelector('.danger');
    old?.remove();
    if(src)$('cancel').before(btn('danger','삭제',()=>remove(src),'삭제'));
    const save=()=>{
      const text=(kind==='note'?input.value:input.value.replace(/[\r\n\t]+/g,' ')).trim();
      if(!text&&kind!=='alarm'){info('내용을 입력하세요.');return;}
      if(kind==='task'){
        listChange({action:src?'rename':'add',day:item.day,title:text,key:src?.key},finishEdit);return;
      }
      item.title=text||'알람';
      if(getTime)item.time=getTime();
      if(item.kind==='event'&&item.lead>=0&&+new Date(item.day+'T'+item.time)-item.lead*60000<=Date.now()){
        info('알림 시각이 지났어요. 시간을 바꾸거나 알림 없음을 선택하세요.');return;
      }
      if(src?.gcal){eventChange({action:'put',key:src.gcal,title:item.title,time:item.time,lead:item.lead},finishEdit);return;}
      const kept=src&&data.board.items.find(x=>x.id===src.id);
      if(kind==='note'&&src&&kept?.title!==src.title){
        // Changed on another device while this editor was open. Keep both versions.
        putItem({...item,id:'',pin:false},()=>{finishEdit();info('다른 기기에서 먼저 바뀌어 새 메모로 저장했어요.');});return;
      }
      putItem(item,finishEdit);
    };
    $('cancel').onclick=finishEdit;
    $('save').onclick=save;
    keyboard=window.edgeKeyboard($('keypad'),input,save,()=>{},'저장');
    input.focus({preventScroll:true});input.setSelectionRange(input.value.length,input.value.length);
    paintIcons();
  }
  function newButton(kind){
    const tab={event:'calendar',task:'tasks',note:'memo'}[kind];
    const add=()=>{
      if(!tab||!linkedNaver()){edit(kind);return;}
      info('');dialog(defaultsFor[kind]+' 추가','저장할 곳을 선택하세요.',[
        [sourceName(),()=>edit(kind)],['네이버',()=>{
          if(!feed.cards[tab]||feed.busy){info('네이버가 준비되면 다시 선택해 주세요.');return;}
          nEdit(tab);
        }],['취소']]);
      modal.dataset.naver='add';
    };
    tools.append(btn('hub-new',defaultsFor[kind]+' 추가',add,icon('plus'),'추가'));
  }
  function interleave(main,extra){
    const rows=[];
    for(let i=0;i<Math.max(main.length,extra.length);i++){
      if(main[i])rows.push(main[i]);
      if(extra[i])rows.push(extra[i]);
    }
    return rows;
  }
  function entries(){
    const view=state.view,tab=shortcuts[view],kind=({tasks:'task',events:'event',notes:'note'})[view];
    const card=kind==='event'?monthCard(state.day):feed?.cards[tab];
    const extra=(card?.items||[]).map(n=>({naver:n,title:n.title}));
    let rows;
    if(kind==='event'){
      rows=combinedEvents(calendar[state.day],naverDay(state.day),state.day);
      if(state.day!==today){
        heading.textContent=textOf(dateOf(state.day))+' 일정';
        tools.append(btn('hub-arrow','달력으로 돌아가기',()=>change({view:'calendar'}),icon('calendar-days')));
      }
      if(linkedNaver())tools.append(btn('compact','월별 일정',()=>change({view:'agenda'}),'월별'));
    }else if(kind==='task'){
      rows=[...interleave(tasks.filter(t=>!t.done),extra),...tasks.filter(t=>t.done)];
      if(tasks.length)heading.append(make('small','',tasks.filter(t=>t.done).length+'개 완료'));
    }else{
      rows=interleave(notes,extra);
    }
    newButton(kind);
    const notice=sourceNotice(tab,card);
    if(!rows.length){
      if(!notice)empty(view==='events'?covered(state.day)?'이날은 일정이 없어요':'캘린더 조회 기간을 확인하세요':view==='tasks'?'오늘 할 일을 추가해 보세요':'메모를 남겨 보세요');
      return;
    }
    appendEntries(kind,rows);
  }
  function appendEntries(kind,rows){
    for(const item of rows){
      if(item.naver){naverRow(({event:'calendar',task:'tasks',note:'memo'})[kind],item.naver);continue;}
      const line=make('div','hub-line');
      if(kind==='task'){
        const on=!!item.done;
        line.append(tick(on,item.title+' 완료',()=>listChange({action:'check',day:item.day,key:item.key,on:!on})));
      }
      const read=btn('hub-read',item.title,()=>edit(kind,item));
      let subtitle='';
      if(linkedNaver())read.append(sourceBadge(item.remote?'Google':sourceName()));
      if(kind==='event'){
        read.append(make('time','',item.time));
        const lead=item.remote?reminderOf(item)?.lead:item.lead;
        const day=state.view==='agenda'?textOf(dateOf(item.day))+' · ':'';
        subtitle=day+(item.remote?item.holiday?'공휴일':'Google 캘린더':data.todo.signed?'Google 전송 대기':'이 PC')+(lead>=0?(lead?' · '+lead+'분 전 알림':' · 시작 알림'):'');
      }
      if(kind==='task')subtitle=(!item.day?'날짜 없음 · ':'')+(item.dirty&&(data.todo.signed||item.external)?'Google 전송 대기':item.provider||'이 PC');
      if(kind==='note')read.append(icon(item.pin?'pin':'sticky-note'));
      const label=make('span','',item.title);
      if(subtitle)label.append(make('small','',subtitle));
      read.append(label,icon(item.remote&&!(item.edit&&data.todo.signed)||item.attempt?'chevron-right':'pencil'));line.append(read);body.append(line);
    }
  }
  function repeatText(a){
    if(a.days===quiet)return a.on?dayWord(a.day)+' 한 번':'한 번';
    if(a.days==='1111111')return '매일';
    if(a.days==='1111100')return '평일';
    if(a.days==='0000011')return '주말';
    return week.filter((_,i)=>a.days[i]==='1').join(' · ');
  }
  function alarmList(){
    const alarms=data.board.items.filter(i=>i.kind==='alarm').sort((x,y)=>x.time.localeCompare(y.time));
    const next=candidates();
    newButton('alarm');
    for(const x of next.filter(x=>x.snoozed||x.a.kind!=='alarm')){
      const line=make('div','al-row'),desc=make('span','al-lab');
      desc.append(make('span','',x.title),make('small','',dayWord(keyOf(new Date(x.time)))+' · '+(x.snoozed?'5분 미룸':x.a.kind==='habit'?'습관 알림':'일정 알림')));
      line.append(btn('al-open',x.title,()=>{
        if(x.snoozed)dialog('미룬 알람',x.title,[['닫기'],['미루기 취소',()=>submit({op:'cancelSnooze',id:x.a.id}),'danger']]);
        else if(x.a.kind==='reminder')remoteDetail(appointments.find(e=>e.key===x.a.link));
        else edit(x.a.kind,x.a);
      },make('time','',hm(new Date(x.time))),desc,icon('chevron-right')));
      body.append(line);
    }
    if(!alarms.length&&!body.children.length)empty('첫 알람을 추가해 보세요');
    for(const a of alarms){
      const row=make('div','al-row'),desc=make('span','al-lab');
      row.dataset.active=String(next[0]?.a===a);
      desc.append(make('span','',a.title),make('small','',repeatText(a)));
      const name=a.time+' '+a.title;
      const open=btn('al-open',name+' 수정',()=>edit('alarm',a),make('time','',a.time),desc,icon('pencil'));
      const on=btn('al-switch',name+' 알람',()=>putItem({...a,on:!a.on}),make('span'));
      on.setAttribute('role','switch');on.setAttribute('aria-checked',String(a.on));
      row.append(open,on);body.append(row);
    }
  }
  function habitView(){
    const range=state.period;
    heading.textContent=range==='week'?'최근 7일':range==='month'?(screenNow.getMonth()+1)+'월 습관':'오늘 습관';
    switches('period',[['today','오늘'],['week','주간'],['month','월간']]);
    tools.append(btn('hub-arrow hub-new','습관 추가',()=>edit('habit'),icon('plus')));
    if(!habits.length){empty('습관을 추가하고 요일을 정해 보세요');return;}
    const dates=Array.from({length:7},(_,i)=>shift(today,i-6));
    if(range==='week'){
      const labels=make('div','hub-history hub-dow');
      labels.append(make('span','','습관'));
      dates.forEach(d=>labels.append(make('span','',d===today?'오늘':dateOf(d).getDate()+'일')));
      body.append(labels);
    }
    const mark=(a,d)=>submit({op:'mark',id:a.id,day:d,on:!marked(a,d)});
    for(const a of habits){
      const line=make('div','hub-line hub-habit');
      if(range==='today'){
        let streak=0;
        for(let d=today;d>=a.day&&streak<999;d=shift(d,-1)){
          if(!planned(a,d))continue;
          if(!marked(a,d)){if(d===today)continue;break;}
          streak++;
        }
        const current=planned(a,today);
        const label=btn('hub-daily',a.title+' 수정',()=>edit('habit',a),icon('pencil'),make('span','',a.title));
        line.append(label,make('small','',current?(streak?streak+'일 연속':a.time||repeatText(a)):'쉬는 날'));
        const flag=tick(marked(a,today),a.title+' 완료',()=>mark(a,today));flag.disabled=!current;line.append(flag);
      }else if(range==='week'){
        line.className='hub-history';
        line.append(btn('name',a.title,()=>edit('habit',a),a.title));
        for(const d of dates){
          const on=marked(a,d),valid=planned(a,d)||on;
          const face=make('span');
          face.append(on?icon('check'):valid?'·':'–');
          const cell=btn('',noteDate(d)+' '+a.title,()=>mark(a,d),face);
          cell.disabled=!valid;cell.setAttribute('aria-pressed',String(on));line.append(cell);
        }
      }else{
        const meter=make('div','hub-days');
        let total=0,done=0;
        for(let d=monthOf(today);d<=today;d=shift(d,1)){
          const on=marked(a,d),valid=planned(a,d)||on;
          if(valid)total++;
          if(on)done++;
          const day=make('span');day.dataset.done=on?'1':'0';if(!valid)day.style.opacity='.24';meter.append(day);
        }
        line.append(btn('hub-monthname',a.title,()=>edit('habit',a),make('span','',a.title)),meter,make('small','',done+'/'+total),make('b','',total?Math.round(100*done/total)+'%':'–'));
      }
      body.append(line);
    }
  }
  function weatherIcon(code,light,id){
    const item=make('span','mini-sky');
    if(Number.isFinite(code))item.innerHTML=picture(code,light,id);
    return item;
  }
  const unit=(value,unit='')=>Number.isFinite(value)?Math.round(value)+unit:'–';
  function forecast(){
    const h=data.weather?.hourly, daily=data.weather?.daily;
    heading.textContent='날씨 예보';
    switches('mode',[['hour','시간별'],['week','주간']]);
    if(state.mode==='week'){
      let shown=0;
      for(let n=0;n<7;n++){
        const d=shift(today,n);
        const i=daily?.time?.indexOf(d)??-1;
        if(i<0)continue;
        shown++;
        const code=daily.weather_code?.[i];
        const line=make('div','hub-weekday');
        line.append(make('span','',n?dateOf(d).getDate()+' '+weekdays[dateOf(d).getDay()]:'오늘'),weatherIcon(code,true,'day'+i),
          make('span','',condition(code)[1]||'–'),make('span','hub-rain',unit(daily.precipitation_probability_max?.[i],'%')),
          make('b','hub-cold',unit(daily.temperature_2m_min?.[i],'°')),make('b','hub-warm',unit(daily.temperature_2m_max?.[i],'°')));
        body.append(line);
      }
      if(!shown)empty('주간 예보를 기다리고 있어요');
      return;
    }
    const start=new Date(screenNow);start.setMinutes(0,0,0);
    const first=h?.time?.findIndex(t=>+new Date(t)>=start)??-1;
    if(first<0){empty('시간별 예보를 기다리고 있어요');return;}
    const slots=make('div','hub-temps');
    if(first+state.hour*6>=h.time.length)state.hour=0;
    const base=first+state.hour*6;
    for(let i=base;i<base+6&&i<h.time.length;i++){
      const time=new Date(h.time[i]),d=keyOf(time),di=daily?.time?.indexOf(d)??-1;
      const light=di>=0&&daily.sunrise?.[di]&&daily.sunset?.[di]?time>=new Date(daily.sunrise[di])&&time<new Date(daily.sunset[di]):time.getHours()>=7&&time.getHours()<18;
      const box=make('div','hub-hour');
      const prob=make('span','hub-rain');
      prob.append(icon('droplet'),unit(h.precipitation_probability?.[i],'%'));
      box.append(make('span','',i===first?'지금':pad(time.getHours())+'시'),weatherIcon(h.weather_code?.[i],light,'hr'+i),
        make('strong','',unit(h.temperature_2m?.[i],'°')),prob);
      slots.append(box);
    }
    const nav=make('div','hub-timeline');
    const prev=btn('','이전 6시간',()=>change({hour:state.hour-1}),icon('chevron-left'));
    const next=btn('','다음 6시간',()=>change({hour:state.hour+1}),icon('chevron-right'));
    prev.disabled=state.hour===0;next.disabled=base+6>=h.time.length||state.hour>=3;
    const t=new Date(h.time[base]),end=new Date(h.time[Math.min(h.time.length-1,base+5)]);
    const when=dayWord(keyOf(t))+' '+hm(t)+' – '+(keyOf(t)===keyOf(end)?'':dayWord(keyOf(end))+' ')+hm(end);
    nav.append(prev,make('span','',when),next);
    body.append(slots,nav);
    const pm=data.air?.current;
    if(pm)body.append(make('small','week-hint','먼지 농도  PM10 '+unit(pm.pm10)+' · PM2.5 '+unit(pm.pm2_5)+' ㎍/㎥  ('+String(pm.time).slice(5,16).replace('T',' ')+')'));
  }
  function conditions(){
    const month=screenNow.getMonth()+1;
    app.dataset.season=month===12||month<3?'winter':month<6?'spring':month<9?'summer':'autumn';
    const c=data.weather?.current,h=data.weather?.hourly,d=data.weather?.daily,p=data.air?.current;
    const age=s=>s?Math.abs(screenNow-new Date(s))/60000:Infinity;
    const current=age(c?.time)<180,air=age(p?.time)<150;
    const todayIndex=d?.time?.indexOf(today)??-1;
    const t=new Date(screenNow);t.setMinutes(0,0,0);
    const slot=h?.time?.findIndex(v=>+new Date(v)>=t)??-1;
    const code=current?c.weather_code:null;
    get('.hub-cloud').innerHTML=current&&Number.isFinite(code)?picture(code,c.is_day===1,'current'):'';
    get('.wk-sky').classList.toggle('tight',current&&(c.temperature_2m<=-10||c.apparent_temperature<=-10));
    get('.wk-sky strong').textContent=unit(current?c.temperature_2m:null,'°');
    get('.wk-condition').textContent=condition(code)[1]||'날씨 대기';
    get('.wk-feels b').textContent=unit(current?c.apparent_temperature:null,'°');
    get('.wk-range .hub-warm').textContent=unit(d?.temperature_2m_max?.[todayIndex],'°');
    get('.wk-range .hub-cold').textContent=unit(d?.temperature_2m_min?.[todayIndex],'°');
    const cells=all('.wk-metrics b');
    cells[0].textContent=unit(current?h?.precipitation_probability?.[slot]:null,'%');
    cells[1].textContent=unit(current?c.relative_humidity_2m:null,'%');
    for(const [i,raw,limits] of [[2,p?.pm10,[30,80,150]],[3,p?.pm2_5,[15,35,75]]]){
      const cell=cells[i];
      if(!air||!Number.isFinite(raw)){cell.textContent='–';delete cell.dataset.g;continue;}
      const grade=limits.filter(limit=>Math.round(raw)>limit).length;
      cell.dataset.g=String(grade);cell.textContent=['좋음','보통','나쁨','매우나쁨'][grade];
      cell.append(make('small','',Math.round(raw)));
    }
    $('issue').textContent='{{city}} · '+(current?(age(c.time)>45?'이전 ':'')+c.time.slice(11,16)+' 기준':'갱신 대기');
    get('.hub-forecast').setAttribute('aria-label','날씨 예보 '+get('.hub-forecast').innerText);
  }
  function mailList(){
    const mail=data.mail;
    const filtered=state.mailTab==='files';
    switches('mailTab',[['recent','최근'],['unread','안 읽음'],['files','첨부']]);
    const refresh=btn('mail-refresh','메일 새로고침',()=>{
      if(filtered){notify('mail:files');return;}
      if(linkedNaver()&&!feed.busy)notify('naver:refresh');
      notify('mail:refresh');
    });
    refresh.innerHTML='<svg viewBox="0 0 24 24" stroke="currentColor" fill="none" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="M20 10A8.2 8.2 0 0 0 5 7L3 10M3 4v6h6M4 14a8.2 8.2 0 0 0 15 3l2-3m0 6v-6h-6"/></svg>';
    refresh.disabled=mail?.state==='loading'||mail?.state==='setup';
    tools.append(refresh);
    const issue={
      offline:'Gmail을 불러오지 못했어요.\n잠시 후 새로고침을 눌러 주세요.',
      link:'Codex의 Gmail 연결을 확인해 주세요.',
      setup:'아래 Google 연결에서 일정 계정을 연결해 주세요.',
      account:'Gmail과 일정의 Google 계정이 달라요.\nCodex의 Gmail 연결을 확인해 주세요.'
    }[mail?.state];
    const card=feed?.cards.mail,rows=mail?.[state.mailTab];
    const nRows=filtered?(feed?.files||[]):card?.items.filter(i=>state.mailTab!=='unread'||i.unread)||[];
    if(filtered){
      const waiting=[];
      if(!rows&&!issue)waiting.push(mail?.fileError?'Gmail 조회 실패':'Gmail 확인 중');
      if(card&&!feed?.files)waiting.push(feed?.fileError?'네이버 조회 실패':'네이버 확인 중');
      if(waiting.length)body.append(make('small','source-notice',waiting.join('  ·  ')));
      if(!nRows.length&&!rows?.length&&waiting.length)return;
    }
    if(issue||(!rows&&!filtered)){
      if(!nRows.length){empty(issue||'Gmail을 확인하고 있어요.');return;}
      body.append(make('small','source-notice',issue||'Gmail을 확인하고 있어요.'));
    }
    if(sourceNotice('mail',card)&&!rows?.length)return;
    if(!rows?.length&&!nRows.length){
      empty(filtered?'첨부파일이 있는 받은 메일이 없어요.':state.mailTab==='unread'?'목록에 안 읽은 메일이 없어요.':'받은 메일이 없어요.');return;
    }
    // NAVER's list uses a clock for today and short dates for older mail.
    // Missing dates stay in provider order below the dated messages.
    const mailTime=i=>{
      const s=i.time?.trim()||'';
      const at=s.match(/^(?:(오전|오후)\s*)?(\d{1,2}):(\d{2})/);
      if(at)return +new Date(today+'T'+pad(at[1]?+at[2]%12+(at[1]==='오후'?12:0):+at[2])+':'+at[3]+':00');
      if(s.startsWith('어제'))return +new Date(shift(today,-1)+'T00:00:00');
      const d=s.match(/^(?:(\d{2}|\d{4})[.\/-])?(\d{1,2})[.\/-](\d{1,2})/);
      if(!d)return 0;
      let year=d[1]?+d[1]+(d[1].length===2?2000:0):screenNow.getFullYear();
      if(!d[1]&&new Date(year,+d[2]-1,+d[3])>screenNow)year--;
      return +new Date(year,+d[2]-1,+d[3]);
    };
    const inbox=[...(rows||[]).map(m=>({m,stamp:Date.parse(m.sent)||0})),...nRows.map(n=>({n,stamp:mailTime(n)}))];
    for(const {m,n} of inbox.sort((a,b)=>b.stamp-a.stamp)){
      if(n){naverRow('mail',n);continue;}
      const at=m.sent?new Date(m.sent):null;
      const when=!at?'':keyOf(at)===today?hm(at):keyOf(at)===shift(today,-1)?'어제':textOf(at);
      const title=make('span','',m.subject), sender=make('b','',m.sender);
      title.dir=sender.dir='auto';
      if(linkedNaver())sender.prepend(sourceBadge('Google'));
      const detail=()=>showLetter('g',m);
      const row=btn('mail-row'+(m.unread?' unread':''),(m.unread?'안 읽음, ':'')+m.sender+', '+m.subject,detail,
        make('i','mark'),sender,make('time','',when),title);
      body.append(row);
    }
  }
  function draw(reset=false){
    const pos=reset?0:body.scrollTop;
    tools.replaceChildren();body.replaceChildren();
    get('#hub-info').dataset.view=state.view;
    heading.textContent=names[state.view];
    updateCenter();dateStrip();conditions();
    if(state.view==='alarms')alarmList();
    else if(state.view==='calendar')drawMonth();
    else if(state.view==='weekly')drawWeek();
    else if(state.view==='weather')forecast();
    else if(state.view==='habits')habitView();
    else if(state.view==='mail')mailList();
    else if(state.view==='agenda')monthAgenda();
    else entries();
    paintIcons();body.scrollTop=pos;
  }
  function receive(d){
    if(disposed)return;
    if(d.type==='letter'){
      if(d.code==='park'){if(state.view==='mail')change({view:'calendar'});}
      else if(d.preview){if(!inlinePhoto(d))displayFile(d);}
      else letterResult(d);
      return;
    }
    if(d.type==='naver'){if(d.result)nResult(d.result);else if(d.feed)naverFeed(d.feed);else naverStatus(d);return;}
    data=d;loaded=true;screenNow=new Date();
    if(opened?.provider==='g'&&![...(d.mail?.recent||[]),...(d.mail?.unread||[]),...(d.mail?.files||[])].some(m=>m.id===opened.id))closeLetter();
    ingest();
    if(d.receipt&&d.receipt===pending?.id){
      clearTimeout(sendTimer);const done=pending.after;pending=null;
      if(d.refusal)info(d.refusal);
      else done?.();
    }
    draw();
    if(!reported)requestAnimationFrame(()=>{
      if(disposed||reported||!app.isConnected)return;
      const panels=all('.hub-grid>.hub-panel');
      const ok=panels.length===3&&panels.every(p=>{
        const b=p.getBoundingClientRect();
        return b.left>=0&&b.width>300&&b.height>200&&b.right<=innerWidth+1&&b.bottom<=innerHeight+1;
      })&&all('#wk-days button').length===7&&all('.wk-metrics b').length===4;
      if(ok){reported=true;notify('home-layout-ok');}
    });
  }
  function minute(){
    screenNow=new Date();
    if(today!==keyOf(screenNow)){
      const wasToday=state.day===today;
      today=keyOf(screenNow);
      if(wasToday){state.day=today;state.month=monthOf(today);}
      ingest();draw();
    }else{
      if(state.view==='weather'||state.view==='alarms'||state.view==='events')draw();
      else{updateCenter();conditions();}
    }
  }
  ingest();draw();
  return {receive,minute,dispose(){disposed=true;closeLetter();clearTimeout(sendTimer);clearTimeout(nTimer);finishEdit();}};
}
