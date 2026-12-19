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
  assert.deepEqual(await page.locator('.wk-metrics b').allTextContents(),['20%','61%','보통47','좋음12']);
  await tap('[data-open=weekly]');await count('.wk-agenda',7);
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
  await send({type:'page',page:4,id:1});await count('#home',0);await send({type:'page',page:1,id:2});await send(brief);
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
  assert.deepEqual(errors,[]);
  console.log('PASS 2560x720 • 7 dates, day/week/month, hourly/7 days, reminders, tasks, Korean input, notes, habits, alarms, page return, midnight, offline.');
 } finally{await browser.close();}
})().catch(e=>{console.error(e);process.exitCode=1});
