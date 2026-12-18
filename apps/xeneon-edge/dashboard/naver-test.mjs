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
  console.log('PASS four NAVER readers, login and origin guards, incomplete/empty lists, no message body or form data');
} finally {await browser.close()}
