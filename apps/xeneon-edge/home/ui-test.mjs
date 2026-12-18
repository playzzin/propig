// Test the assembled WinForms web resources in an isolated page with a stub WebView2 channel.
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { createRequire } from 'node:module';
const { chromium } = createRequire(import.meta.url)('playwright-core');
const build=process.argv[2];
const read=f=>fs.readFileSync(path.join(build,f+'.html'),'utf8');
let html=read('Dashboard');
for(const [tag,file] of Object.entries({CY:'CyBoard',EXTRAS:'Extras',HOME:'Home',ALBUM:'Album'}))
  html=html.replace('<!-- '+tag+' -->',()=>read(file));
assert(Buffer.byteLength(html,'utf16le')<2e6);
const today='2026-12-14';
const time=today+'T09:15';
const days=Array.from({length:7},(_,i)=>'2026-12-'+(14+i));
const hourly={time:days.flatMap(d=>Array.from({length:24},(_,h)=>d+'T'+String(h).padStart(2,'0')+':00'))};
for (const [name,base] of [['temperature_2m',3],['weather_code',1],['precipitation_probability',20]])
  hourly[name]=hourly.time.map((_,i)=>base+i%3);
const daily={time:days,sunrise:days.map(d=>d+'T07:33'),sunset:days.map(d=>d+'T17:21'),
  weather_code:[1,61,71,3,0,45,2],precipitation_probability_max:[30,55,80,0,0,30,30],
  temperature_2m_max:[7,5,4,2,3,4,1],temperature_2m_min:[-2,-3,0,-1,-3,-4,-3]};
const brief={type:'brief',weather:{hourly,daily,current:{time,is_day:1,weather_code:1,temperature_2m:5,apparent_temperature:2,relative_humidity_2m:61}},
  air:{current:{time,pm10:47,pm2_5:12}},state:'idle',
  todo:{items:[{key:'a'.repeat(32),day:today,title:'주간 계획 정리'},{key:'b'.repeat(32),day:today,title:'도서관 책 반납'}],done:[today+'/'+'b'.repeat(32)],link:'setup'},
  calendar:{rangeStart:'2026-11-01',rangeEnd:'2027-12-01',retrieved:time,
    events:[{start:today+'T11:00:00+09:00',end:today+'T12:00:00+09:00',key:'c'.repeat(24),title:'오전 회의'},
      {start:'2026-12-25',end:'2026-12-26',holiday:true,key:'d'.repeat(24),title:'성탄절'}]},
  board:{revision:1,items:[{kind:'note',id:'1',title:'주말 산책 코스 찾아보기',pin:true},
    {kind:'habit',id:'2',title:'물 마시기',day:today,days:'1111111',on:true},
    {kind:'habit',id:'3',title:'아침 스트레칭',day:'2026-12-03',days:'1111100',on:true}],
    checks:['3/'+today],snoozes:{}}};
(async()=>{
 const browser=await chromium.launch({executablePath:process.env.EDGE_TEST_CHROMIUM,headless:true});
 const errors=[];
 try{
  const page=await browser.newPage({viewport:{width:2560,height:720},timezoneId:'Asia/Seoul',locale:'ko-KR',hasTouch:true});
  page.setDefaultTimeout(2400);
  page.on('pageerror',e=>{console.error(e.stack);errors.push(e.message);});
  await page.route('**/*',r=>{errors.push('unexpected network request');return r.abort()});
  await page.clock.setFixedTime(new Date('2026-12-14T09:15:00+09:00'));
  await page.evaluate(()=>{
    window.sent=[];
    window.chrome.webview={postMessage:s=>window.sent.push(s),addEventListener:(_,fn)=>window.receive=d=>fn({data:d})};
  });
  await page.setContent(html);
  const send=d=>page.evaluate(x=>window.receive(x),d);
  const tap=sel=>page.locator(sel).first().tap();
  const byName=async(s,scope='#home')=>page.locator(scope).getByRole('button',{name:s,exact:true}).first().tap();
  const label=sel=>page.locator(sel).first().innerText();
  const count=async(sel,n)=>assert.equal(await page.locator(sel).count(),n,sel);
  const shot=async name=>{
    await page.screenshot({path:path.join(build,'preview-'+name+'.png')});
    const outside=await page.evaluate(()=>Array.from(document.querySelectorAll('#home button,#home select,#home textarea,#home .hub-panel')).filter(n=>{
      if(!n.checkVisibility())return false;
      const box=n.getBoundingClientRect();
      return box.width<1||box.left<0||box.top<0||box.right>innerWidth+1||box.bottom>innerHeight+1;
    }).map(n=>n.id||n.className||n.innerText));
    assert.deepEqual(outside,[],name);
  };
  const receipt=async(op,kind)=>{
    const last=await page.evaluate(()=>sent.filter(m=>m.startsWith('plan:')||m.startsWith('list:')).at(-1));
    const idx=last.indexOf(':',5), list=last.startsWith('list:');
    const row=JSON.parse(last.slice(list?5:idx+1));
    assert.equal(row.op||row.action,op);
    if(kind)assert.equal(row.item.kind,kind);
    if(!list){
      assert.equal(row.revision,brief.board.revision);brief.board.revision++;
      if(op==='put'){
        if(row.id)brief.board.items=brief.board.items.filter(a=>a.id!==row.id);
        brief.board.items.push({...row.item,id:row.id||'id'+brief.board.revision});
      }
      if(op==='mark')brief.board.checks.push(row.id+'/'+row.day);
    }
    await send({...brief,receipt:list?row.request:last.slice(5,idx)});
    return row;
  };
  await send(brief);
  await page.waitForTimeout(160);
  await shot('home');
  assert(await page.evaluate(()=>sent.includes('home-layout-ok')));
  await count('#wk-days button',7);
  assert.deepEqual(await page.locator('#wk-days small').allTextContents(),[...'월화수목금토일']);
  assert.equal(await label('#hub-title'),'2026년 12월');
  const panel = '#h-naver-menu';
  await count('#home-footer #h-naver',1);
  await send({type:'naver',feed:{state:'login',cards:{}}});
  await tap('#h-naver');
  await count(panel+':not([hidden]) [data-naver]',4);
  await count('#h-naver[aria-expanded=true]',1);
  await count('[data-naver=calendar][aria-pressed=true]',1);
  await shot('naver');
  assert(await page.evaluate(()=>[...document.querySelectorAll('#h-naver,.naver-links button')].every(b=>
    b.clientHeight>=56 && b.scrollWidth<=b.clientWidth+1 && b.querySelector('svg,.naver-mark'))));
  const slot=await page.locator('#h-naver-content').boundingBox();
  assert(slot.x>=920 && slot.y>=98 && slot.width>=1300 && slot.height>=400 &&
    slot.x+slot.width<=2560 && slot.y+slot.height<=628,JSON.stringify(slot));
  const edges=[slot.x,slot.y,slot.x+slot.width,slot.y+slot.height].map(Math.round).join(':');
  const lastMessage=()=>page.evaluate(()=>sent.at(-1));
  assert.equal(await lastMessage(),'naver:calendar:'+edges);
  assert(await page.locator('.hub-now').isVisible());
  assert(await page.locator('.hub-menu').isHidden());
  for(const [name,key] of [['일정','calendar'],['할 일','tasks'],['메모','memo'],['메일','mail']]){
    await byName(name,panel);
    assert.equal(await lastMessage(),'naver:'+key+':'+edges);
    await count('[data-naver='+key+'][aria-pressed=true]',1);
  }
  await send({type:'naver',state:'login',back:true});
  assert.match(await label('#h-naver-status'),/로그인 상태 유지/);
  await tap('#h-naver-back');assert.equal(await lastMessage(),'naver:back');
  await send({type:'naver',state:'ready',tab:'memo'});
  await count('[data-naver=memo][aria-pressed=true]',1);
  await send({type:'naver',state:'offline'});await shot('naver-offline');
  assert.match(await label('#h-naver-content'),/새로고침/);
  await tap('#h-naver-reload');assert.equal(await lastMessage(),'naver:reload');
  await send({type:'naver',state:'ready'});await send(brief);
  await tap('#h-naver-close');
  assert.equal(await lastMessage(),'naver:close');
  await count(panel+'[hidden]',1);
  await tap('#h-naver');await page.keyboard.press('Escape');await count(panel+'[hidden]',1);
  await tap('#h-naver');await send({type:'naver',state:'closed'});await count(panel+'[hidden]',1);
  await tap('#h-naver');await tap('[data-open=calendar]');await count(panel+'[hidden]',1);
  assert.equal(await page.evaluate(()=>sent.includes('close')),false);
  assert.equal(await label('#hub-title'),'2026년 12월');
  console.log('PASS inline Naver, slot '+edges+', four tabs, touch, back, refresh, dismiss and home restoration');
  assert.deepEqual(await page.locator('.wk-metrics b').allTextContents(),['20%','61%','보통47','좋음12']);
  const recent=[
    {id:'11223344',sender:'하늘 디자인',subject:'12월 시안 검토 요청',sent:time,unread:true},
    {id:'22334455',sender:'모임 운영팀',subject:'연말 일정과 참석 안내',sent:today+'T08:42',unread:true},
    {id:'33445566',sender:'기록 보관소',subject:'주간 활동 보고서가 도착했습니다',sent:'2026-12-13T18:04',unread:false},
    {id:'44556677',sender:'정하늘',subject:'다음 주 회의 자료와 변경된 일정 공유',sent:'2026-12-12T15:30',unread:false}
  ];
  const summary={state:'ready',count:1248,updated:time};
  await send({...brief,mail:summary});
  await count('.hub-menu button',5);
  const feed={state:'ready',updated:time,cards:{
    calendar:{count:2,items:[{title:'시장 장보기',day:today,time:'14:30'},{title:'친구와 저녁',day:days[1],time:'19:00'}]},
    tasks:{count:1,items:[{title:'선물 포장하기',detail:'오늘'}]},
    memo:{count:2,items:[{title:'수프 재료'},{title:'전시회 정보'}]},
    mail:{count:84,items:[{key:'a'.repeat(64),detail:'책방 소식',title:'이달의 추천 도서',time:'09:00',unread:true},
      {detail:'종로 문화원',title:'겨울 전시 일정',time:'어제'}]}
  }};
  await tap('#h-naver');
  await send({type:'naver',state:'login'});
  await send({type:'naver',feed});
  await count(panel+'[hidden]',1);
  assert.equal(await lastMessage(),'naver:close');
  assert.equal(await label('.naver-label'),'네이버 동기화');
  await count('.source-counts',4);
  await count('.hub-menu button',5);
  await count('.hub-month .naver-day',2);
  assert.match(await label('[data-summary=mail]'),/84통/);
  assert.match(await label('[data-open=mail] b'),/1,248통/);
  assert.match(await label('[data-summary=calendar]'),/1건/);
  await shot('naver-home');
  assert.ok(await page.evaluate(()=>[...document.querySelectorAll('.hub-menu button')].every(el=>
    el.clientHeight>=90&&el.scrollHeight<=el.clientHeight+1&&el.scrollWidth<=el.clientWidth+1)));
  const navSlots={calendar:'events',tasks:'tasks',memo:'notes',mail:'mail'};
  const openJoint=key=>tap('[data-open='+navSlots[key]+']');
  const addNaver=async name=>{await byName(name+' 추가','#hub-tools');await byName('네이버','#h-dialog');};
  for(const [key,primary] of Object.entries({calendar:'오전 회의',tasks:'주간 계획 정리',memo:'주말 산책 코스 찾아보기',mail:'합친 편지함'})){
    await openJoint(key);
    if(key==='mail'){
      const msg={id:'66554433',sender:'모임',subject:primary,sent:today+'T09:47:00+09:00',unread:true};
      await send({...brief,mail:{...summary,recent:[msg],unread:[msg]}});
    }
    const content=await label('#hub-content');
    assert(content.includes(feed.cards[key].items[0].title)&&content.includes(primary),key);
    assert(await page.locator('#hub-content .source-chip[data-provider="네이버"]').count()>0);
    assert(await page.locator('#hub-content .source-chip:not([data-provider="네이버"])').count()>0);
    if(key==='calendar')assert(content.indexOf('오전 회의')<content.indexOf('시장 장보기'));
    await shot('combined-'+key);
  }
  await count('#hub-content .mail-row',3);
  await byName('안 읽음','#hub-tools');await count('.mail-row',2);
  const bodyRequest=async(provider,id)=>{
    await count('#h-letter:not([hidden])',1);
    const parts=(await lastMessage()).split(':');
    assert.deepEqual(parts.slice(0,3),['mail','body',provider]);
    assert.match(parts[3],/^[a-z0-9]+$/);assert.equal(parts[4],id);
    return {type:'letter',provider,request:parts[3],code:'ok'};
  };
  await tap('.mail-row:has([data-provider="네이버"])');
  const selectedN=await bodyRequest('n','a'.repeat(64));
  assert.match(await label('#h-letter-title'),/추천 도서/);
  await send({...selectedN,provider:'g',body:'다른 계정'});
  assert.equal(await label('#h-letter-text'),'');
  const nText='안녕하세요.\n이달의 추천 도서 목록입니다.\n<img onerror="alert()" src=x> https://example.invalid/';
  const files=[
    {name:'이번 달 읽을 책.pdf',kind:'pdf',supported:true},
    {name:'준비물.txt',kind:'text',supported:true},
    {name:'본문 이미지 1',kind:'image',inline:true,external:true,supported:true,places:[{at:nText.indexOf('이달'),order:0}]},
    {name:'미지원.exe',kind:'unsupported',supported:false}
  ];
  const canvas=await page.evaluate(()=>{
    const c=document.createElement('canvas');c.width=1480;c.height=960;
    const ctx=c.getContext('2d');
    ctx.fillStyle='#f9f6ee';ctx.fillRect(0,0,c.width,c.height);ctx.fillStyle='#195849';ctx.fillRect(0,0,25,960);
    ctx.font='bold 36px sans-serif';ctx.fillText('책방 소식     /     12월',96,93);
    ctx.fillStyle='#172d37';ctx.font='bold 78px sans-serif';ctx.fillText('이달의 추천 도서',96,230);
    ctx.font='40px sans-serif';ctx.fillText('따뜻한 차와 함께 읽기 좋은 책 세 권을 소개합니다.',96,320);
    for(let i=0;i<3;i++){
      ctx.fillStyle=['#255d85','#287565','#ad472a'][i];ctx.fillRect(96+430*i,401,342,460);
      ctx.fillStyle='#fff';ctx.font='bold 45px sans-serif';ctx.fillText(['눈 오는 마을','작은 숲','오후의 식탁'][i],139+430*i,515);
    }
    return c.toDataURL();
  });
  const preview=async(req,index,num=0)=>{
    const params=(await lastMessage()).split(':');
    assert.deepEqual(params.slice(0,4),['mail','file',req.provider,req.request]);
    assert.deepEqual(params.slice(5),[String(index),String(num)]);
    return {...req,preview:params[4],code:'preview',view:{image:canvas,page:num,pages:index===0?2:1}};
  };
  const haveFile=()=>page.waitForFunction(()=>document.querySelector('#h-media-image')?.naturalWidth>0);
  const auto=async req=>{
    const jobs=await page.evaluate(r=>sent.filter(m=>m.startsWith('mail:file:'+r.provider+':'+r.request+':')&&m.endsWith(':inline')),req);
    return jobs.map(m=>({...req,preview:m.split(':')[4],index:+m.split(':')[5],code:'preview',view:{image:canvas,page:0,pages:1}}));
  };
  await send({...selectedN,body:nText,files});
  await count('#h-letter img,#h-letter a,#h-letter [aria-label="본문 이미지 보기"]',0);
  const [im]=await auto(selectedN);assert.equal(im.index,2);
  await send({...im,provider:'g'});await count('#h-letter img',0);
  await send(im);await page.waitForFunction(()=>document.querySelector('#h-letter-text img')?.naturalWidth>0);
  assert.equal(await page.locator('#h-letter-text').textContent(),nText);
  assert.ok(await page.locator('#h-letter-text').evaluate(el=>el.firstChild.data.startsWith('안녕')&&el.childNodes[1].querySelector('img')&&el.lastChild.data.startsWith('이달')));
  await count('#h-letter a',0);
  await shot('mail-files');
  await byName('첨부파일 보기');
  const pdf=await preview(selectedN,0);await send(pdf);await haveFile();
  assert.equal(await label('#h-media-count'),'1 / 2');
  await shot('mail-pdf');
  await tap('#h-media-next');await send(pdf);
  await count('#h-media img',0);
  await send(await preview(selectedN,0,1));await haveFile();
  assert.equal(await label('#h-media-count'),'2 / 2');
  await tap('#h-media-more');await tap('#h-media-fit');
  assert.ok(await page.locator('#h-media-scroll').evaluate(el=>el.scrollHeight<=el.clientHeight+1));
  await tap('[data-file="1"]');
  await send({...await preview(selectedN,1),view:{text:'한글 문서 <script>',page:0,pages:1}});
  assert.equal(await label('#h-media-text'),'한글 문서 <script>');
  await tap('[data-file="3"]');assert.match(await label('#h-media-status'),/지원하지/);
  await tap('#h-media-back');
  await tap('#h-letter-text img');await haveFile();
  assert.equal((await auto(selectedN)).length,1);
  await tap('#h-media-back');await count('#h-media img',0);await send(im);await count('#h-media img',0);
  assert.equal(await page.locator('#h-letter-text').textContent(),nText);
  await tap('#h-letter-back');
  assert.equal(await lastMessage(),'mail:cancel');
  await count('.mail-row',2);
  assert.equal(await page.locator('#h-letter-text').textContent(),'');
  assert.equal(await page.evaluate(()=>sent.filter(s=>s.startsWith('mail:open')).length),0);
  await tap('.mail-row:has([data-provider="네이버"])');
  const nInline=await bodyRequest('n','a'.repeat(64));
  await send({...nInline,body:'',files:[{...files[2],external:false,places:[{at:0,order:0}]}]});
  await send((await auto(nInline))[0]);
  await page.waitForFunction(()=>document.querySelector('#h-letter-text img')?.naturalWidth>0);
  await shot('mail-inline');
  assert.ok(await page.locator('#h-letter-scroll').evaluate(el=>el.scrollHeight>el.clientHeight&&el.scrollWidth<=el.clientWidth));
  await tap('#h-letter-text img');await haveFile();
  await send({type:'letter',code:'park'});
  await count('#h-letter[hidden]',1);assert.equal(await page.locator('#h-letter-text').textContent(),'');
  await count('#h-letter img',0);
  await openJoint('mail');
  await byName('메일 새로고침','#hub-tools');assert.deepEqual(await page.evaluate(()=>sent.slice(-2)),['naver:refresh','mail:refresh']);
  await send({type:'naver',feed:{...feed,cards:{...feed.cards,mail:{...feed.cards.mail,count:999,more:true}}}});
  assert.match(await label('[data-summary=mail]'),/999\+통/);
  await send({type:'naver',feed:{...feed,cards:{...feed.cards,mail:{count:null,items:[{title:'<img src=x>',detail:'무제',unread:true}]}}}});
  await count('.mail-row img',0);assert.equal(await label('.mail-row:has([data-provider="네이버"]) span'),'<img src=x>');
  await openJoint('tasks');await tap('#h-naver');
  assert.equal(await lastMessage(),'naver:refresh');
  await count(panel+'[hidden]',1);
  await count('#hub-tools .hub-new',1);
  const navCommand=async op=>{
    const sent=await lastMessage();assert.ok(sent.startsWith('naver:edit:'),sent.slice(0,16));
    const req=JSON.parse(sent.slice(11));assert.equal(req.op,op);
    return req;
  };
  const navReceipt=(req,code='ok',detail={})=>send({type:'naver',result:{request:req.request,code,...detail}});
  const navFeed=structuredClone(feed);
  for(const key of ['calendar','tasks','memo'])navFeed.cards[key].items.forEach((it,i)=>it.key=key+i);
  const paired=structuredClone(brief);
  paired.todo.signed=true;
  paired.todo.link='linked';
  paired.mail=summary;
  await send(paired);
  const duplicate=structuredClone(navFeed);
  duplicate.cards.tasks.items[0].title=paired.todo.items[0].title;
  await send({type:'naver',feed:duplicate});await openJoint('tasks');
  await count('#hub-content .hub-read[aria-label="주간 계획 정리"]',2);
  await tap('#hub-content .hub-read:has([data-provider="네이버"])');
  const bound=await navCommand('inspect');assert.equal(bound.key,'tasks0');
  await navReceipt(bound,'draft',{token:'same-title',draft:{text:'주간 계획 정리'}});
  await count('#h-edit[data-naver=tasks]:not([hidden])',1);await tap('#h-cancel');
  await tap('#hub-content .hub-read:has([data-provider="Google"])');
  await count('#h-edit:not([data-naver]):not([hidden])',1);await tap('#h-cancel');
  await byName('할 일 추가','#hub-tools');await byName('Google','#h-dialog');
  await count('#h-edit:not([data-naver]):not([hidden])',1);await tap('#h-cancel');
  await send({type:'naver',feed:navFeed});
  await openJoint('calendar');await shot('combined-linked');
  console.log('PASS shared lists with same-title Google and NAVER edits routed to their source');
  for(const [key,name] of [['calendar','일정'],['tasks','할 일'],['memo','메모']]){
    await openJoint(key);
    await addNaver(name);
    await count('#h-edit[data-naver='+key+']:not([hidden])',1);
    await page.fill('#h-text','동기화 확인');
    if(key==='calendar'){
      await page.fill('[aria-label="시작"]','10:20');
      await page.fill('[aria-label="종료"]','11:10');
      await shot('naver-editor');
    }
    if(key==='tasks')await byName('마감일','#h-options');
    if(key==='memo'){
      await tap('.n-heading');
      for(const letter of 'ㅈㅔㅁㅗㄱ')await byName(letter,'#h-keypad');
      assert.equal(await page.inputValue('.n-heading'),'제목');
      await tap('#h-text');await byName('줄바꿈','#h-keypad');
      assert.ok((await page.inputValue('#h-text')).includes('\n'));
      await page.fill('#h-text','동기화 확인');
      await shot('naver-memo-editor');
    }
    await tap('#h-save');const create=await navCommand('add');
    assert.equal(create.tab,key);assert.equal(create.draft.text,'동기화 확인');
    if(key!=='memo')assert.equal(create.draft.day,today);
    if(key==='calendar'){assert.equal(create.draft.until,'11:10');assert.equal(create.draft.endDay,today);}
    if(key==='memo')assert.equal(create.draft.heading,'제목');
    await count('#h-edit[inert]',1);
    await navReceipt(create);await count('#h-edit[hidden]',1);
    const target=navFeed.cards[key].items[0];
    const inspect=async()=>{
      await byName(target.title,'#hub-content');const loading=await navCommand('inspect');
      assert.equal(loading.key,target.key);
      const draft={text:target.title,day:target.day,time:target.time,until:key==='calendar'?'16:30':null};
      if(key==='memo')draft.heading='기존 제목';
      await navReceipt(loading,'draft',{token:'checked',draft});
      assert.equal(await page.inputValue('#h-text'),target.title);
    };
    await inspect();
    if(key==='memo'){
      assert.equal(await page.inputValue('.n-heading'),'기존 제목');
      await page.fill('.n-heading','새 제목');
    }
    await page.fill('#h-text','바뀐 내용');await tap('#h-save');
    const edit=await navCommand('edit');assert.equal(edit.key,target.key);assert.equal(edit.token,'checked');
    if(key==='memo'){
      assert.deepEqual(edit.draft,{heading:'새 제목',text:'바뀐 내용'});
      await navReceipt(edit,'changed');await byName('확인','#h-dialog');
      assert.equal(await page.inputValue('#h-text'),'바뀐 내용');await tap('#h-cancel');
    }else await navReceipt(edit);
    await inspect();await byName('네이버에서 삭제','#h-edit');await byName('취소','#h-dialog');
    await navCommand('inspect');
    await byName('네이버에서 삭제','#h-edit');await byName('삭제','#h-dialog');
    const remove=await navCommand('remove');assert.equal(remove.token,'checked');
    assert.equal(remove.key,target.key);assert.equal(remove.draft,null);
    await navReceipt(remove);await count('#h-edit[hidden]',1);
  }
  await openJoint('calendar');await addNaver('일정');
  await page.fill('#h-text','화요일 · 목요일 회의');
  await page.fill('[aria-label="네이버 일정 시작일"]','2026-12-15');
  await byName('반복 설정','#h-options');
  await byName('목','#h-dialog');await byName('횟수','#h-dialog');
  await page.fill('[aria-label="반복 횟수"]','6');await shot('naver-repeat');
  await byName('반복 적용','#h-dialog');await tap('#h-save');
  const recurring=await navCommand('add');
  assert.deepEqual(recurring.draft.repeat,{frequency:'week',interval:1,weekdays:'24',ordinal:false,count:6,through:null});
  await navReceipt(recurring);
  const openSeries=async(scope,label)=>{
    await openJoint('calendar');
    await byName('시장 장보기','#hub-content');
    const first=await navCommand('inspect');
    await navReceipt(first,'choose',{choices:['this','after','all']});
    if(scope==='all')await shot('naver-scope');
    await byName(label,'#h-dialog');const second=await navCommand('inspect');
    assert.equal(second.scope,scope);
    await navReceipt(second,'draft',{token:'bound',draft:{text:'시장 장보기',day:today,endDay:today,time:'14:30',until:'16:00',
      repeat:scope==='this'?null:{frequency:'day',interval:1,weekdays:'',ordinal:false,through:null,count:3}}});
  };
  await openSeries('this','이 일정만');await count('#h-options .repeat-open',0);await tap('#h-cancel');
  await openSeries('all','전체 반복 일정');
  await byName('반복 설정','#h-options');await byName('매월','#h-dialog');await byName('날짜','#h-dialog');
  await page.fill('[aria-label="반복 종료일"]','2027-05-12');await byName('반복 적용','#h-dialog');
  await tap('#h-save');await byName('수정','#h-dialog');
  const seriesEdit=await navCommand('edit');assert.equal(seriesEdit.scope,'all');
  assert.equal(seriesEdit.draft.repeat.frequency,'month');assert.equal(seriesEdit.draft.repeat.through,'2027-05-12');
  await navReceipt(seriesEdit);
  await openSeries('after','이 일정부터 이후 모두');
  await byName('네이버에서 삭제','#h-edit');assert.match(await label('#h-dialog'),/이후/);
  await byName('삭제','#h-dialog');const sliced=await navCommand('remove');assert.equal(sliced.scope,'after');
  await navReceipt(sliced);
  await openJoint('calendar');await byName('월별 일정','#hub-tools');
  await byName('다음 달','#hub-content');
  assert.equal(await lastMessage(),'naver:month:2027-01');
  const january={...navFeed,wanted:'2027-01',selected:{month:'2027-01',count:2,items:[
    {title:'새해 여행',day:'2027-01-01',endDay:'2027-01-05',before:true,time:'',key:'travel'},
    {title:'전시 준비',day:'2027-01-28',endDay:'2027-01-31',after:true,time:'14:30',key:'show'}
  ]}};
  await send({type:'naver',feed:january});
  assert.match(await label('[data-summary=calendar]'),/1건/);
  assert.match(await label('#hub-content'),/이전 달부터/);
  assert.match(await label('#hub-content'),/다음 달까지/);
  await shot('naver-month');
  await byName('새해 여행','#hub-content');
  const source=await navCommand('inspect');
  await navReceipt(source,'draft',{token:'cross',draft:{
    text:'새해 여행',day:'2026-12-31',endDay:'2027-01-05',time:'16:20',until:'10:30',allDay:false
  }});
  const startDay='[aria-label="네이버 일정 시작일"]',endDay='[aria-label="네이버 일정 종료일"]';
  assert.equal(await page.inputValue(startDay),'2026-12-31');
  assert.equal(await page.inputValue(endDay),'2027-01-05');
  await page.fill(startDay,'2027-02-26');
  await page.fill(endDay,'2027-03-03');
  await shot('naver-period');
  await tap('#h-save');
  const period=await navCommand('edit');
  assert.deepEqual(period.draft,{text:'새해 여행',day:'2027-02-26',endDay:'2027-03-03',time:'16:20',until:'10:30',allDay:false});
  await navReceipt(period);
  assert.equal(await page.inputValue('.naver-caption input'),'2027-02');
  await byName('이전 달','#hub-content');
  await send({type:'naver',feed:january});
  await addNaver('일정');
  assert.equal(await page.inputValue(startDay),'2027-01-01');
  await page.fill('#h-text','종일 여행');
  await byName('종일','#h-options');
  await page.fill(endDay,'2026-12-30');
  await tap('#h-save');await count('#h-edit:not([hidden]):not([inert])',1);
  await page.fill(endDay,'2027-02-02');
  await tap('#h-save');
  const whole=await navCommand('add');
  assert.deepEqual(whole.draft,{text:'종일 여행',day:'2027-01-01',endDay:'2027-02-02',allDay:true});
  await navReceipt(whole);
  await tap('[data-open=calendar]');
  await count('.hub-month .naver-day[data-date^="2027-01"]',9);
  await tap('[data-date="2027-01-03"]');assert.match(await label('#hub-content'),/새해 여행/);
  await byName('월별 일정','#hub-tools');await byName('이번 달','#hub-content');
  assert.equal(await lastMessage(),'naver:month:2026-12');
  await send({type:'naver',feed:navFeed});
  await openJoint('mail');await count('#hub-tools .hub-new',0);
  console.log('PASS NAVER widget create, inspect, edit, conflict, confirmed delete, read-only mail');
  await send({type:'naver',feed:{state:'login',cards:{}}});
  await send({...brief,mail:summary});
  await count('.source-counts',0);await count('.hub-month .naver-day',0);
  assert.equal(await page.locator('#home').innerText().then(t=>t.includes('선물 포장하기')),false);
  assert.equal(await label('.naver-label'),'네이버 로그인');
  console.log('PASS NAVER widget data, calendar, separate counts, on-demand mail, sign-out cleanup and safe text');
  assert.equal(await label('[data-open=mail] b'),'1,248통');
  assert.equal(await page.locator('#home').innerText().then(t=>t.includes('하늘 디자인')),false);
  await tap('[data-open=mail]');
  assert.equal(await page.evaluate(()=>sent.at(-1)),'mail:show');
  const mail={...summary,recent,unread:recent.slice(0,2)};
  await send({...brief,mail});
  await count('.mail-row',4);await count('.mail-row.unread',2);
  assert.equal(await label('.mail-row b'),'하늘 디자인');
  assert.equal(await label('.mail-row span'),'12월 시안 검토 요청');
  await shot('mail');
  await byName('첨부','#hub-tools');assert.equal(await lastMessage(),'mail:files');
  const sentFiles={...mail,files:[recent[0]]};
  await send({...brief,mail:sentFiles});await count('.mail-row',1);
  await tap('.mail-row');
  const onlyImage=await bodyRequest('g','11223344');
  const mixed=Array.from({length:4},(_,i)=>({...files[2],name:'사진 '+i,places:[{at:i+1,order:i}]}));
  mixed[0].places.push({at:5,order:5});
  await send({...onlyImage,body:'가나다라마바',files:mixed});
  const first=await auto(onlyImage);assert.deepEqual(first.map(j=>j.index),[0,1,2]);
  await send(first[2]);await send(first[0]);
  const jobs=await auto(onlyImage);assert.equal(jobs.length,4);
  await send({...first[1],view:{image:'https://example.invalid/never',page:0,pages:1}});
  await send(jobs[3]);await count('#h-letter-text img',4);
  await byName('이미지 다시 불러오기');const retry=(await auto(onlyImage)).at(-1);
  assert.equal(retry.index,1);await send(retry);
  await count('#h-letter-text img',5);
  assert.deepEqual(await page.locator('#h-letter-text img').evaluateAll(a=>a.map(i=>i.alt)),['사진 0','사진 1','사진 2','사진 3','사진 0']);
  assert.equal(await page.locator('#h-letter-text').textContent(),'가나다라마바');
  await tap('#h-letter-text img');await haveFile();
  await send({...brief,mail:{state:'account'}});
  await count('#h-letter[hidden]',1);await count('#h-media img',0);
  await send({...brief,mail});await byName('최근','#hub-tools');
  await count('.mail-row',4);
  console.log('PASS automatic Gmail and NAVER pictures, ordering, duplicates, retry, attachment paging, zoom and stale-request guards');
  assert.ok(await page.evaluate(()=>[...document.querySelectorAll('.hub-menu button')].every(el=>
    el.clientHeight>=90&&el.scrollHeight<=el.clientHeight+1&&el.scrollWidth<=el.clientWidth+1)));
  await byName('안 읽음','#hub-tools');await count('.mail-row',2);
  await tap('.mail-row');
  const firstG=await bodyRequest('g','11223344');
  assert.match(await label('#h-letter-title'),/12월 시안/);
  await send({...firstG,code:'unavailable'});
  await tap('#h-letter-retry');
  const selectedG=await bodyRequest('g','11223344');
  assert.notEqual(firstG.request,selectedG.request);
  await send({...firstG,body:'오래된 응답'});
  assert.equal(await label('#h-letter-text'),'');
  const sampleBody='안녕하세요.\n다음 주 회의에 앞서 12월 시안 검토를 부탁드립니다.\n\n회의 일정은 월요일 오전 10시입니다.\n수정할 부분을 금요일까지 알려 주시면 최종 시안에 반영하겠습니다.\n\n감사합니다.\n하늘 디자인 드림\n\n'+
    Array.from({length:35},(_,i)=>(i+1)+'. 검토 항목').join('\n')+'\n'+'X'.repeat(512);
  await send({...selectedG,body:sampleBody});
  assert.equal(await label('#h-letter-text'),sampleBody);
  await shot('mail-reader');
  const font=()=>page.locator('#h-letter-text').evaluate(el=>parseFloat(getComputedStyle(el).fontSize));
  const beforeFont=await font();await tap('#h-letter-larger');assert.ok(await font()>beforeFont);
  await tap('#h-letter-smaller');
  assert.ok(await page.locator('#h-letter-scroll').evaluate(el=>el.scrollHeight>el.clientHeight&&el.scrollWidth<=el.clientWidth));
  await tap('#h-letter-down');await page.waitForFunction(()=>document.querySelector('#h-letter-scroll').scrollTop>0);
  await tap('#h-letter-back');await count('.mail-row',2);
  await tap('.mail-row');const late=await bodyRequest('g','11223344');
  await tap('#h-letter-back');await send({...late,body:'이미 닫은 메일'});
  await count('#h-letter[hidden]',1);
  assert.equal(await page.locator('#h-letter-text').textContent(),'');
  assert.equal(await page.evaluate(()=>sent.filter(x=>x.startsWith('mail:open')).length),0);
  await byName('메일 새로고침','#hub-tools');assert.equal(await page.evaluate(()=>sent.at(-1)),'mail:refresh');
  await send({...brief,mail:{...mail,count:0,unread:[]}});
  assert.match(await label('#hub-content'),/안 읽은 메일이 없어요/);
  await byName('최근','#hub-tools');
  const hostile={...recent[0],sender:'보낸 사람'.repeat(40),subject:'<img src=x onerror=alert()>'.repeat(10)};
  await send({...brief,mail:{...mail,recent:Array(12).fill(hostile)}});
  await count('.mail-row',12);await count('.mail-row img',0);
  assert.ok(await page.locator('#hub-content').evaluate(el=>el.scrollHeight>el.clientHeight&&el.scrollWidth<=el.clientWidth));
  await page.locator('.mail-row').last().scrollIntoViewIfNeeded();
  assert.ok(await page.locator('#hub-content').evaluate(el=>el.scrollTop>0));
  await send({...brief,mail:{...mail,recent:[hostile]}});
  await tap('.mail-row');await send({...await bodyRequest('g','11223344'),body:'본문'});
  await count('#h-letter img',0);await shot('mail-detail');
  await send({...brief,mail:{state:'account'}});
  await count('#h-letter[hidden]',1);await count('.mail-row',0);
  assert.equal(await page.locator('#h-letter-text').textContent(),'');
  assert.match(await label('#hub-content'),/계정이 달라요/);
  await send({...brief,mail:{state:'offline'}});
  assert.equal(await label('[data-open=mail] b'),'–');
  assert.match(await label('#hub-content'),/불러오지 못했어요/);
  await tap('[data-open=weekly]');await count('.wk-agenda',7);
  assert.equal(await page.evaluate(()=>sent.filter(x=>x.startsWith('mail:')).at(-1)),'mail:hide');
  await send(brief);
  console.log('PASS inbox totals, recent/unread, long subjects, stale/account errors, inline Gmail/NAVER text, retry, cancellation, font size and scrolling');
  assert.match(await label('.wk-agenda'),/오전 회의/);
  await shot('week');
  await tap('#wk-next'); await tap('#wk-today');
  await tap('[data-open=calendar]');await byName('다음 달');assert.equal(await label('#hub-title'),'2027년 1월');
  await byName('오늘 날짜로');await tap('[data-date="2026-12-25"]');assert.match(await label('#hub-content'),/성탄절/);
  await tap('[data-open=weather]');await count('.hub-hour',6);await shot('hour');
  await byName('다음 6시간');assert.match(await label('.hub-timeline'),/15:00/);
  await byName('주간','#hub-tools');await count('.hub-weekday',7);await shot('forecast');
  await tap('[data-open=events]');await byName('오전 회의');
  await page.selectOption('#h-dialog select','10');await byName('알림 저장');
  assert.equal((await receipt('put','reminder')).item.link,'c'.repeat(24));
  await byName('일정 추가'); await page.fill('#h-text','영화 보기');
  await page.selectOption('[aria-label="일정 알림"]','5');
  await tap('#h-save');assert.equal((await receipt('put','event')).item.lead,5);
  await tap('[data-open=tasks]');await tap('.hub-tick');await receipt('check');
  await byName('할 일 추가');await page.fill('#h-text','1111');await page.keyboard.type('15');await count('#home',1);
  await tap('#h-save');assert.equal((await receipt('add')).title,'111115');
  await tap('[data-open=notes]');await byName('메모 추가');
  for(const letter of 'ㅎㅏㄴㄱㅡㄹ')await byName(letter,'#h-keypad');
  assert.equal(await page.inputValue('#h-text'),'한글');
  await shot('keypad');await tap('#h-save');await receipt('put','note');
  await byName('한글');await byName('삭제','#h-edit');await byName('취소','#h-dialog');await tap('#h-cancel');
  await tap('[data-open=habits]');await byName('물 마시기 완료');await receipt('mark');
  await byName('주간','#hub-tools');await shot('habits');await count('.hub-history',3);
  await byName('월간','#hub-tools');await count('.hub-days',2);
  await byName('습관 추가');await byName('습관 알림');await byName('평일');await page.fill('#h-text','독서');
  await shot('habit-edit');await tap('#h-save');assert.equal((await receipt('put','habit')).item.days,'1111100');
  await tap('[data-open=alarms]');await byName('알람 추가');await byName('평일');await byName('시 늘리기');
  await page.fill('#h-text','커피 타임');await tap('#h-save');const alarm=await receipt('put','alarm');assert.equal(alarm.item.time,'10:45');
  await shot('alarms');await tap('.al-switch');assert.equal((await receipt('put','alarm')).item.on,false);
  await tap('#h-link'); await shot('setup');await tap('#h-setup-close');
  const busy=structuredClone(brief);
  const longTitle='긴 제목을 넘겨 읽을 수 있도록 확인하는 문장입니다. '.repeat(4);
  busy.board.items.find(i=>i.kind==='note').title=longTitle+'\n'.repeat(40);
  busy.board.items.find(i=>i.kind==='habit').title=longTitle.slice(0,40);
  busy.todo.items[0].title=longTitle;
  busy.calendar.events[0].title=longTitle;
  busy.air.current.pm10=158;busy.air.current.pm2_5=108;
  Object.assign(busy.weather.current,{temperature_2m:-15,apparent_temperature:-22,weather_code:1});
  busy.weather.daily.temperature_2m_min[0]=-21;busy.weather.daily.temperature_2m_max[0]=-11;
  await send(busy);await tap('[data-open=notes]');await shot('long');
  await tap('[data-open=habits]');await byName('월간','#hub-tools');await shot('long-habits');
  await tap('[data-open=calendar]');await byName('다음 달');await byName('다음 달');
  await byName('다음 달');await byName('다음 달');await byName('다음 달');
  await count('.hub-month button',42);
  await shot('six-weeks');
  assert.equal(await page.evaluate(()=>document.querySelector('#hub-content').scrollHeight-document.querySelector('#hub-content').clientHeight),0);
  assert.equal(await page.evaluate(()=>document.querySelector('#home').dataset.season),'winter');
  await tap('[data-open=weather]');await byName('다음 6시간');await byName('다음 6시간');
  const oldWeather=structuredClone(brief);
  oldWeather.weather.hourly.time=hourly.time.slice(0,10);
  await send(oldWeather);await count('.hub-hour',1);
  await tap('#h-naver');
  await send({type:'page',page:4,id:1});await count('#home',0);await send({type:'page',page:1,id:2});await send(brief);
  await count(panel+'[hidden]',1);
  await page.clock.setFixedTime(new Date('2026-12-15T00:00:00+09:00'));await page.waitForTimeout(1120);
  await count('#wk-days [data-day="2026-12-15"][aria-current=date]',1);
  await send({...brief,weather:null,air:null,calendar:null});
  await tap('[data-open=weather]');await shot('night');
  await count('.hub-empty',1);
  for(const [month,season] of [['04','spring'],['07','summer'],['10','autumn']]){
    await page.clock.setFixedTime(new Date('2027-'+month+'-09T09:15:00+09:00'));
    await send({...brief,weather:null,air:null});
    assert.equal(await page.evaluate(()=>document.querySelector('#home').dataset.season),season);
  }
  assert.equal(await page.evaluate(()=>sent.filter(s=>s==='calendar-sync'||s.startsWith('tasks:')).length),0);

  // Google linked: one sign-in covers tasks, events, notes and habits.
  await page.clock.setFixedTime(new Date('2026-12-14T09:15:00+09:00'));
  const linked=structuredClone(brief);
  Object.assign(linked.todo,{link:'linked',signed:true,hasClient:true,waiting:0});
  Object.assign(linked.todo.items[0],{external:true,provider:'내 할 일'});
  Object.assign(linked.calendar.events[0],{id:'own',edit:true});
  linked.calendar.events.push({start:today+'T15:00:00+09:00',end:today+'T16:00:00+09:00',key:'e'.repeat(24),title:'초대받은 모임'});
  linked.board.items=[{kind:'note',id:'n1',title:'주말 산책 코스 찾아보기',pin:true},{kind:'habit',id:'h1',title:'물 마시기',day:today,days:'1111111',on:true},
    {kind:'event',id:'e1',title:'방금 추가한 일정',day:today,time:'18:00',lead:-1}];
  const answer=async(channel,action)=>{
    const last=await page.evaluate(c=>sent.filter(m=>m.startsWith(c+':')).at(-1),channel);
    const row=JSON.parse(last.slice(channel.length+1));assert.equal(row.action,action);
    await send({...linked,receipt:row.request});return row;
  };
  await send({type:'page',page:4,id:3});await send({type:'page',page:1,id:4});await send(linked);
  assert.equal(await label('#h-link'),'Google 연결됨');assert.match(await label('#h-syncstamp'),/^Google 09:15 갱신/);
  await tap('[data-open=tasks]');assert.match(await label('#hub-content'),/내 할 일/);
  await byName('주간 계획 정리');assert.match(await label('#h-origin'),/Google 할 일에 저장/);
  await page.fill('#h-text','주간 계획 완성');await tap('#h-save');
  assert.equal((await answer('list','rename')).title,'주간 계획 완성');await count('#h-edit[hidden]',1);
  await tap('[data-open=events]');await shot('linked');
  assert.match(await label('#hub-content'),/Google 전송 대기/);
  await byName('오전 회의');assert.match(await label('#h-origin'),/Google 캘린더에 저장/);await byName('시 늘리기');
  await page.selectOption('[aria-label="일정 알림"]','10');await tap('#h-save');
  assert.deepEqual((({time,lead,key})=>({time,lead,key}))(await answer('gcal','put')),{time:'12:00',lead:10,key:'c'.repeat(24)});
  await byName('오전 회의');await byName('삭제','#h-edit');await byName('삭제','#h-dialog');await answer('gcal','remove');
  await count('#h-edit[hidden]',1);
  await byName('초대받은 모임');assert.match(await label('#h-dialog'),/읽기 전용/);await byName('닫기','#h-dialog');
  // A note changed on the phone while it is open here must not be overwritten.
  await tap('[data-open=notes]');await byName('주말 산책 코스 찾아보기');await page.fill('#h-text','제논에서 수정');
  linked.board={...linked.board,revision:linked.board.revision+1,items:linked.board.items.map(i=>i.id==='n1'?{...i,title:'폰에서 수정'}:i)};
  await send(linked);await tap('#h-save');
  const saved=await page.evaluate(()=>sent.filter(m=>m.startsWith('plan:')).at(-1));
  const copy=JSON.parse(saved.slice(saved.indexOf(':',5)+1));
  assert.deepEqual([copy.id,copy.item.title],['','제논에서 수정']);
  await send({...linked,receipt:saved.slice(5,saved.indexOf(':',5))});await count('#h-edit[hidden]',1);
  linked.todo.waiting=2;await send({...linked,state:'offline'});
  assert.equal(await label('#h-syncstamp'),'오프라인 · 2건 보관');
  await tap('#h-sync');assert.equal(await page.evaluate(()=>sent.at(-1)),'calendar-sync');
  Object.assign(linked.todo,{link:'auth',signed:false});await send({...linked,state:'partial'});
  await count('#h-setup:not([hidden])',1);assert.match(await label('#h-callout'),/다시 로그인/);await shot('expired');
  await tap('#h-glogin');assert.equal(await page.evaluate(()=>sent.at(-1)),'tasks:login');
  linked.todo.link='authorizing';await send({...linked,state:'busy'});
  assert.equal(await label('#h-link'),'로그인 취소');assert.equal(await label('#h-sync-label'),'로그인 대기');
  assert.equal(await page.evaluate(()=>{const b=document.querySelector('#h-sync');return b.scrollWidth<=b.clientWidth;}),true);await tap('#h-link');
  assert.equal(await page.evaluate(()=>sent.at(-1)),'tasks:cancel');
  linked.todo.link='timeout';await send({...linked,state:'partial'});
  await tap('#h-gapi');assert.equal(await page.evaluate(()=>sent.at(-1)),'tasks:api');
  assert.deepEqual(errors,[]);
  console.log('PASS 2560x720 • 7 dates, day/week/month, hourly/7 days, reminders, tasks, Korean input, notes, habits, alarms, page return, midnight, offline, Google link.');
 } finally{await browser.close();}
})().catch(e=>{console.error(e);process.exitCode=1});
