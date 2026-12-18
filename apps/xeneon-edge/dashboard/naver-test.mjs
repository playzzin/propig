// Local fixtures only. Never use a browser profile, actual mailbox or live network.
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { createRequire } from 'node:module';
const { chromium }=createRequire(import.meta.url)('playwright-core');
const reader=readFileSync(new URL('./NaverReader.js',import.meta.url),'utf8');
const browser=await chromium.launch({executablePath:process.env.EDGE_TEST_CHROMIUM,headless:true});
try{
  const page=await browser.newPage({viewport:{width:1600,height:620},locale:'ko-KR',timezoneId:'Asia/Seoul'});
  await page.clock.setFixedTime(new Date('2026-12-18T11:15:00+09:00'));
  await page.route('**/*',r=>r.fulfill({contentType:'text/html; charset=utf-8',body:'<!doctype html><html lang="ko"><body></body></html>'}));
  async function read(host,html,key=host){
    await page.goto('https://'+host+'.naver.com/');
    await page.setContent('<!doctype html><html lang="ko"><body>'+html+'</body></html>');
    return page.evaluate('('+reader+')('+JSON.stringify(key)+')');
  }
  const inbox='<div>메일 쓰기</div><ul><li><a>받은메일함</a><a class="count">1,031</a></li></ul>';
  const row='<li class="mail_item unread"><span class="mail_sender"><button class="button_sender">도서관</button></span><a class="mail_title_link"><span class="text">신청 안내</span></a><time class="mail_date">10:03</time></li>';
  const mail=inbox+'<ul class="mail_list">'+row+'<li class="mail_item" style="display:none"><a>hidden</a></li></ul>'+
    '<input type="text" value="private"><div class="message_body">personal</div>';
  assert.deepEqual(await read('mail',mail),{count:1031,items:[{title:'신청 안내',unread:true,detail:'도서관',time:'10:03'}],more:false});
  assert.equal(await read('nid',mail,'mail'),null);
  assert.equal(await read('mail',inbox),null);
  assert.equal(await read('mail',mail,'memo'),null);
  assert.equal((await read('mail',mail.replace('1,031',''))).count,null);
  const linked=id=>row.replace('class="mail_title_link"', 'class="mail_title_link" href="/v2/a/read/0/'+id+'" onclick="event.preventDefault();document.body.dataset.opened='+id+'"');
  const pair=inbox+'<ul class="mail_list">'+linked(122)+linked(123)+'</ul>';
  const selected=(await read('mail',pair)).items[1];
  const letter=(stage,fields=selected)=>page.evaluate('('+reader+')("mail",null,'+JSON.stringify({...fields,stage})+')');
  assert.ok(selected.anchor&&!JSON.stringify(selected).includes('/read/'));
  assert.equal(await page.getAttribute('body','data-opened'),null);
  assert.deepEqual(await letter('open'),{code:'opened'});
  assert.equal(await page.getAttribute('body','data-opened'),'123');
  await read('mail',pair.replaceAll('122','123'));
  assert.deepEqual(await letter('open'),{code:'changed'});
  await read('mail',pair.replace('/v2/a/read/0/123','https://example.invalid/v2/read/0/123'));
  assert.deepEqual(await letter('open'),{code:'changed'});
  await page.setContent('<div>다른 목록</div><div class="mail_view_inner selected"><div class="mail_view_header"><h4 class="mail_title"><span class="text">메일 제목 신청 안내</span></h4></div>'+
    '<div class="mail_view_body"><div class="mail_view_contents_inner">첫 문단<br>다음 줄 <b>강조</b><span style="display:none">숨김</span></div></div></div>');
  await page.evaluate(()=>history.replaceState({},'','/v2/read/0/122'));
  assert.equal(await letter('read'),null);
  await page.evaluate(()=>history.replaceState({},'','/v2/read/0/123'));
  assert.equal(await letter('read',{...selected,title:'바뀐 제목'}),null);
  assert.deepEqual(await letter('read'),{code:'ok',body:'첫 문단\n다음 줄 강조'});
  const filter='<a class="item svg_attachments selected">첨부파일이 있는 메일</a>';
  const mailbox=(id,box)=>linked(id).replace('<span class="text">','<span class="mailbox_title">'+box+'</span><span class="text">');
  await read('mail',inbox+filter+'<ul class="mail_list">'+mailbox(121,'보낸메일함')+mailbox(123,'받은메일함')+'</ul>');
  const attached=await letter('filtered');
  assert.equal(attached.items.length,1);
  const target={...attached.items[0],filtered:true};
  assert.deepEqual(await letter('open',target),{code:'opened'});
  const pdf='https://download.mail.naver.com/sample';
  const file='<div class="file_attachments"><li class="file_item"><a class="file_link" href="'+pdf+'"><strong class="file_title">문서</strong><span class="file_extension">.pdf</span></a></li></div>';
  const message='<div class="mail_view_inner selected"><div class="mail_view_header"><h4 class="mail_title"><span class="text">메일 제목 신청 안내</span></h4></div>'+
    '<div class="mail_view_body">'+file+'<div class="mail_view_contents_inner"><img width="1" data-src="https://example.invalid/pixel"><img data-src="https://example.invalid/photo.jpg">'+file+'</div></div></div>';
  await page.setContent(message);
  await page.evaluate(()=>history.replaceState({},'','/v2/read/-1/122'));
  assert.equal(await letter('read',target),null);
  await page.evaluate(()=>history.replaceState({},'','/v2/read/-1/123'));
  const result=await letter('read',target);
  assert.deepEqual(result.files,[{name:'문서.pdf',inline:false,url:pdf},{name:'본문 이미지 1',inline:true,url:'https://example.invalid/photo.jpg',places:[{at:0,order:0}]}]);
  await page.setContent(message.replaceAll('download.mail.naver.com','bad.invalid'));
  assert.equal((await letter('read',target)).files.length,1);
  const mixedMail=message.replace(/<div class="mail_view_contents_inner">.*<\/div><\/div><\/div>$/,
    '<div class="mail_view_contents_inner">첫째<img data-src="https://example.invalid/1">둘째<img data-src="https://example.invalid/2">셋째<img data-src="https://example.invalid/1">끝</div></div></div>');
  await page.setContent(mixedMail);
  const interleaved=await letter('read',target);
  assert.equal(interleaved.body,'첫째둘째셋째끝');
  assert.deepEqual(interleaved.files[1].places,[{at:2,order:0},{at:6,order:2}]);
  assert.deepEqual(interleaved.files[2].places,[{at:4,order:1}]);
  assert.equal(await page.locator('.mail_view_contents_inner').innerText(),'첫째둘째셋째끝');
  console.log('PASS NAVER virtual folder -1, attachment guards and interleaved image positions');
  const task='<b>할 일 쓰기</b><b>전체 할 일</b>';
  assert.equal((await read('calendar',task+'<p>등록된 할 일이 없습니다.</p>','tasks')).count,0);
  assert.equal(await read('calendar',task,'tasks'),null);
  const item='<input type="checkbox"><span class="task_title">예약 확인</span>';
  const todo=await read('calendar',task+'<ul style="margin-left:320px"><li>'+item+'</li><li>'+item.replace('checkbox"','checkbox" checked')+'</li></ul>','tasks');
  assert.deepEqual(todo.items.map(t=>t.title),['예약 확인']);
  const notes=await read('memo','<button>메모 쓰기</button><ul><li class="memo_item" style="height:180px"><p class="memo_content">준비물 &lt;검토&gt;</p></li></ul>');
  assert.deepEqual(notes.items.map(x=>x.title),['준비물 <검토>']);
  let grid='<style>table{border-collapse:collapse;width:100%}td{height:70px;width:14.28%}</style>일정 쓰기 월간<table>';
  for(let i=0;i<35;i++){
    if(i%7===0)grid+='<tr>';
    grid+='<td class="'+(i===19?'today':'')+'">'+(i===19?'<a class="schedule">11:30 회의</a>':i===21?'<a class="event">저녁 약속</a>':'')+'</td>';
    if(i%7===6)grid+='</tr>';
  }
  const cal=await read('calendar',grid+'</table>');
  assert.deepEqual(cal.items,[{day:'2026-12-18',title:'회의',time:'11:30'},{day:'2026-12-20',title:'저녁 약속',time:''}]);
  assert.equal(await read('calendar',grid.replace('today','')+'</table>'),null);
  const sidebar='<div class="smart_tab"><a>받은메일함</a></div><div class="mailbox_link">'+
    '<a class="mailbox_label svg_inbox">받은메일함</a><a class="unread_mail"><span class="count">257<br>안읽음</span></a></div>';
  const marked=row.replace('mail_item unread','mail_item').replace('<button','<div class="toggle_read_wrap"><label aria-label="읽지 않은 메일"></label></div><button');
  const checked=await read('mail','메일 쓰기'+sidebar+'<ul>'+marked+'</ul>');
  assert.equal(checked.count,257);assert.equal(checked.items[0].unread,true);
  const capped=await read('mail','메일 쓰기'+sidebar.replace('257<br>안읽음','999<span class="plus">이상</span>')+'<ul>'+marked+'</ul>');
  assert.equal(capped.count,999);assert.equal(capped.more,true);assert.equal(checked.more,false);
  const paper='<li class="paper_item" style="height:200px"><button></button><strong class="paper_title">외출</strong><p class="paper_contents">우산</p></li>';
  assert.equal((await read('memo','메모 쓰기<ul>'+paper+'</ul>')).items[0].title,'외출 · 우산');
  const noTasks='<div class="todo_calendar"><div class="todo_list"><div class="no_list">할 일이 없습니다.</div></div></div>';
  assert.equal((await read('calendar',task+noTasks,'tasks')).count,0);
  const calendar='<style>table{width:100%;border-collapse:collapse}td{height:85px;width:14.28%}tr.date td{height:26px} .month_row{position:relative} .schedule_list{position:absolute;inset:0} .entry td{height:24px}</style>'+
    '일정 쓰기 월간<div class="monthly_calendar"><div class="month_table">'+
    Array.from({length:5},(_,w)=>'<div class="month_row"><table class="grid"><tr>'+
      Array.from({length:7},(_,d)=>'<td class="_month_cell'+(w*7+d===19?' today_area':'')+'"></td>').join('')+
      '</tr></table><table class="schedule_list"><tr class="date">'+'<td class="holiday">25 휴일</td>'.repeat(7)+'</tr>'+
      (w===2?'<tr class="entry">'+'<td></td>'.repeat(5)+'<td><a class="schedule">오후 2:30 외출</a></td><td></td></tr>':'')+
      '</table></div>').join('')+'</div></div>';
  assert.deepEqual((await read('calendar',calendar)).items,[{day:'2026-12-18',time:'14:30',title:'외출'}]);
  assert.equal(await read('calendar',calendar.replaceAll('class="grid"','class="absent"')),null);
  assert.equal((await read('calendar',calendar.replace('오후 2:30 외출',''))).count,0);
  const writer=readFileSync(new URL('./NaverWriter.js',import.meta.url),'utf8');
  const act=async payload=>page.evaluate('('+writer+')('+JSON.stringify(payload)+',('+reader+'))');
  const schedule='<div class="_schedule schedule" key="private/key"><div class="info"><span class="time">오후 2:30 </span><a title="외출">외출</a></div></div>';
  // A January month starting on Friday. The same ID appears on both sides
  // of the first week boundary and the start of the event is in December.
  let week=0;
  const jan='<div class="date_view"><span class="date">2027.01</span></div>'+calendar
    .replace(/<tr class="entry">.*?<\/tr>/,'')
    .replace('<td class="holiday">25 휴일</td>'.repeat(7),
      '<td class="holiday">25 휴일</td>'.repeat(5)+'<td><strong class="_move_day_view">1</strong></td><td>2</td>')
    .replace(/<\/tr><\/table><\/div>/g,()=>{const n=week++;
      const bar=n<2?'<tr class="entry">'+(n===0?'<td></td>'.repeat(4):'')+
        '<td colspan="3">'+schedule.replace('오후 2:30 ','[오후 2:30] ')+'</td>'+(n===1?'<td></td>'.repeat(4):'')+'</tr>':'';
      return '</tr>'+bar+'</table></div>';
    });
  const span=await read('calendar',jan);
  assert.equal(span.month,'2027-01');
  assert.equal(span.items.length,1);
  assert.equal(span.items[0].day,'2027-01-01');
  assert.equal(span.items[0].endDay,'2027-01-05');
  assert.equal(span.items[0].time,'14:30');
  assert.ok(span.items[0].before);
  assert.equal(await read('calendar',jan.replace('_move_day_view">1','_move_day_view">2')),null);
  const painted=calendar.replace('<a class="schedule">오후 2:30 외출</a>',schedule);
  const slot=(await read('calendar',painted)).items;
  assert.equal(slot.length,1);
  assert.equal(slot[0].title,'외출');
  assert.ok(slot[0].anchor&&!slot[0].anchor.includes('private'));
  assert.equal((await read('calendar',painted.replace('_schedule schedule','_task schedule'))).items.length,0);
  const prompt=del=>'<div class="_schedule_entry_popup"><div class="'+(del?'_repeat_del':'_repeat')+'">'+
    '<h1>반복 일정을 '+(del?'삭제':'수정')+'하시겠습니까?</h1><ul class="_repeat_option">'+
    [['this','이 일정만'],['after','이 일정부터 이후 일정 모두'],['all','전체 반복일정']].map(([k,v])=>
      '<li><input type="radio" name="choice" class="_'+k+'" value="'+k+'">'+v+' '+(del?'삭제':'수정')+'</li>').join('')+
    '</ul></div><button class="_ok" onclick="document.body.dataset.chosen=document.querySelector(\'input:checked\').value">확인</button></div>';
  const range={tab:'calendar',op:'inspect',old:{title:'여행',day:'2027-02-03'},stage:'inspect'};
  await read('calendar',prompt(false));
  assert.deepEqual(await act(range),{code:'choose',choices:['this','after','all']});
  const chosen=()=>page.locator('body').getAttribute('data-chosen');
  assert.equal(await chosen(),null);
  assert.equal((await act({...range,scope:'unknown'})).code,'unsupported');
  assert.equal((await act({...range,scope:'after'})).code,'wait');
  assert.equal(await chosen(),'after');
  const deletion={...range,stage:'deleteSeries',op:'remove',scope:'all'};
  assert.equal((await act(deletion)).code,'unsupported');
  await read('calendar',prompt(true).replace('전체 반복일정 삭제','다른 동작'));
  assert.equal((await act(deletion)).code,'unsupported');assert.equal(await chosen(),null);
  await read('calendar',prompt(true));
  assert.equal((await act({...deletion,scope:null})).code,'unsupported');assert.equal(await chosen(),null);
  assert.equal((await act(deletion)).code,'sent');assert.equal(await chosen(),'all');
  const personal='<div class="_calendar_selectbox"><select><option value="c">개인</option></select></div>'+
    '<ul><li class="_calendar _private" calendarid="c">개인</li></ul>'+
    '<div class="_invitee_area"><div class="address_block _input_area"><input class="nodata"></div></div>'+
    '<input class="_content_text" value="여행"><a class="_repeat_btn all_change">수정</a>';
  const namedRule='<div class="_repeat_layer"><div class="_frequency_select"><select><option value="week">매주</option></select></div>'+
    '<input class="_repeat_cycle_txt" value="2"><div class="_repeat_week">'+
    ['sun','mon','tue','wed','thu','fri','sat'].map(d=>'<input type="checkbox" value="'+d+'" '+(d==='wed'?'checked':'')+'>').join('')+'</div>'+
    '<input type="radio" class="_repeat_finish_date"><input type="radio" class="_repeat_finish_count" checked>'+
    '<div class="_lunar_type"><select><option value="0">양력</option></select></div>'+
    '<input class="_repeat_start_date" value="2027.02.03"><input class="_repeat_end_count" value="3">'+
    '<div class="_repeat_gap"><select><option value="1">1일 뒤</option></select></div><input type="checkbox" class="_fulltime" checked>'+
    '<button class="_cancel">취소</button><button class="_save">설정</button></div>';
  await read('calendar',personal+namedRule);
  const request={...range,scope:'all'};
  const full=(await act(request)).draft;
  assert.equal(full.endDay,'2027-02-04');
  assert.deepEqual(full.repeat,{frequency:'week',interval:2,ordinal:false,weekdays:'3',count:3,through:null});
  assert.equal((await act({...request,stage:'applyRule',draft:full})).code,'applied');
  assert.equal((await act({...request,stage:'applyRule',draft:{...full,repeat:{...full.repeat,count:5}}})).code,'unsupported');
  await read('calendar',personal+namedRule.replace('value="0">양력','value="1">음력'));
  assert.equal((await act(request)).code,'unsupported');
  await read('calendar',personal.replace('_private','_shared').replace('</ul>','<li class="_calendar _private" calendarid="other">개인</li></ul>')+namedRule);
  assert.equal((await act(request)).code,'unsupported');
  console.log('PASS NAVER recurrence readback, explicit scope, mismatched delete, lunar and shared guards');
  const list='<div class="todo_calendar"><div class="todo_list"><ul><li class="_task" data-id="task1"><a class="_detail btn_more">더보기</a><p class="inp_txt"><a class="_content">같은 이름</a></p></li></ul></div></div>';
  const actual=await read('calendar',task+list,'tasks');
  const open={tab:'tasks',stage:'open',op:'inspect',old:actual.items[0]};
  assert.equal((await act(open)).code,'opened');
  assert.equal((await act({...open,op:'add',draft:{text:'같은 이름'}})).code,'duplicate');
  await read('calendar',task+list.replace('task1','task2'),'tasks');
  assert.equal((await act(open)).code,'changed');
  await read('calendar',task+list.replace('같은 이름','다른 기기에서 수정'),'tasks');
  assert.equal((await act(open)).code,'changed');
  assert.equal(await read('calendar',task+list+list,'tasks'),null);
  await read('calendar',task+list.replace(/<li.*<\/li>/,row=>row+row),'tasks');
  assert.equal((await act(open)).code,'changed');
  await read('nid',task+list,'tasks');
  assert.equal((await act(open)).code,'unsupported');
  await read('mail',mail);
  assert.equal((await act({...open,tab:'mail',op:'remove'})).code,'unsupported');
  const edit='<div class="ly_todo_basic"><div class="_contentField"><input class="_content" value="기존"></div>'+
    '<div class="_endDateField"><input type="checkbox" class="_check"><input class="_text"></div>'+
    '<button class="_recurrence">반복</button><button class="_delete" onclick="document.body.dataset.deleted=1">삭제</button></div>';
  await read('calendar',edit,'tasks');
  assert.equal((await act({...open,stage:'submit',op:'remove'})).code,'changed');
  assert.equal(await page.locator('body').getAttribute('data-deleted'),null);
  const memoRequest={tab:'memo',op:'edit',stage:'fill'};
  const memoEdit='<div class="memo_detail_area"><h2 class="edit_title" contenteditable="true">기존</h2>'+
    '<div class="workseditor-content" contenteditable="true"><strong>서식 보존</strong></div><button class="btn_save">저장</button></div>';
  await read('memo',memoEdit);
  const inspect=await act({tab:'memo',op:'inspect',stage:'inspect',old:{title:'기존 · 서식 보존'}});
  assert.deepEqual(inspect.draft,{heading:'기존',text:'서식 보존'});
  assert.equal((await act({...memoRequest,draft:{heading:'다른 제목',text:'서식 보존'}})).code,'filled');
  assert.equal(await page.locator('strong').innerText(),'서식 보존');
  assert.equal(await page.locator('h2').innerText(),'다른 제목');
  const note={heading:'새 제목',text:'고친 본문\n둘째 줄'};
  assert.equal((await act({...memoRequest,draft:note})).code,'filled');
  assert.equal((await act({...memoRequest,stage:'submit',draft:note})).code,'sent');
  const embedded='<div contenteditable="false" class="memo_og_tag">미리보기</div><div>내용</div>';
  await read('memo',memoEdit.replace('<strong>서식 보존</strong>',embedded));
  const linkedNote=await act({tab:'memo',op:'inspect',stage:'inspect',old:{title:'기존'}});
  assert.equal(linkedNote.draft.text,'⟦첨부 1⟧\n내용');
  assert.equal((await act({...memoRequest,draft:note})).code,'unsupported');
  const safe={heading:'공책',text:'⟦첨부 1⟧\n바뀐 설명'};
  assert.equal((await act({...memoRequest,draft:safe})).code,'filled');
  assert.equal(await page.locator('.memo_og_tag').innerText(),'미리보기');
  assert.equal((await act({...memoRequest,stage:'submit',draft:safe})).code,'sent');
  console.log('PASS NAVER month boundaries, week spans, memo heading, body, newlines and attachments');
  console.log('PASS NAVER control binding, stale and ambiguous targets, duplicate checks and protected content');
  console.log('PASS four NAVER readers, login and origin guards, header-only polling, explicit body selection and message ID checks');
} finally {await browser.close()}
