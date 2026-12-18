// Edit through NAVER's rendered controls. A separate command is required for
// every transition. Never run on auth, mail, a subframe or another site.
function naverAction(request,read){
  const {tab,stage,op,old,draft}=request;
  const host={calendar:'calendar',tasks:'calendar',memo:'memo'}[tab];
  const result=code=>({code});
  const blocked=result('unsupported'),wait=result('wait'),changed=result('changed');
  if(!host||top!==self||location.origin!=='https://'+host+'.naver.com'||
      !['add','inspect','edit','remove'].includes(op))return blocked;
  const visible=n=>n&&n.getClientRects().length&&getComputedStyle(n).visibility!=='hidden';
  const all=(s,root=document)=>root?[...root.querySelectorAll(s)].filter(visible):[];
  const one=(s,root=document)=>{const a=all(s,root);return a.length===1?a[0]:null};
  const text=n=>(n?.innerText||'').trim().replace(/\s+/g,' ');
  const line=s=>(s||'').replace(/\r\n?/g,'\n').replace(/\u00a0/g,' ').trim();
  const click=(n,code)=>{if(!n||n.disabled||n.getAttribute('aria-disabled')==='true')return blocked;n.click();return result(code)};
  const set=(n,v)=>{
    if(!n||n.disabled||n.readOnly)return false;
    if(n.value===v)return true;
    n.focus();
    // WinForms keeps keyboard focus on the widget. The calendar commits its
    // time model on blur even if an off-screen form already shows the new text.
    const background=!document.hasFocus();
    if(background){n.dispatchEvent(new FocusEvent('focus'));n.dispatchEvent(new FocusEvent('focusin',{bubbles:true}));}
    Object.getOwnPropertyDescriptor(Object.getPrototypeOf(n),'value').set.call(n,v);
    for(const evt of ['input','change'])n.dispatchEvent(new Event(evt,{bubbles:true}));
    n.blur();
    if(background){n.dispatchEvent(new FocusEvent('blur'));n.dispatchEvent(new FocusEvent('focusout',{bubbles:true}));}
    return true;
  };
  const ymd=n=>n?.value?.trim().replaceAll('.','-');
  const clock=n=>{
    const m=n?.value?.trim().match(/^(?:(오전|오후)\s*)?(\d{1,2}):(\d{2})$/);
    if(!m)return '';
    return String(m[1]?+m[2]%12+(m[1]==='오후'?12:0):+m[2]).padStart(2,'0')+':'+m[3];
  };
  const localTime=s=>(+s.slice(0,2)<12?'오전 ':'오후 ')+String(+s.slice(0,2)%12||12).padStart(2,'0')+s.slice(2);
  const editText=(n,v)=>{
    if(!n?.isContentEditable)return false;
    if(line(n.innerText)===v)return true;
    n.focus();
    if(!document.hasFocus()){n.dispatchEvent(new FocusEvent('focus'));n.dispatchEvent(new FocusEvent('focusin',{bubbles:true}));}
    const range=document.createRange(),sel=getSelection();
    range.selectNodeContents(n);
    sel.removeAllRanges();sel.addRange(range);
    // Let the editor own its undo history and save events.
    return document.execCommand('insertText',false,v);
  };
  const newItem=op==='add';
  const matches=(it)=>old && it.title===old.title&&(it.day||'')===(old.day||'')&&
    (it.time||'')===(old.time||'')&&(it.anchor||'')===(old.anchor||'');
  if(stage==='open'||stage==='verify'){
    const rows=[];
    const card=read(tab,(it,node)=>rows.push({it,node}));
    if(!card)return wait;
    const found=rows.filter(r=>matches(r.it));
    const same=rows.filter(({it})=>draft&&(
      tab==='memo'?(it.title===textOf(draft.text)||it.title.startsWith(textOf(draft.text)+' · ')):
      it.title===draft.text&&(tab!=='calendar'||(it.day===draft.day&&(it.time||'')===(draft.time||'')))));
    function textOf(s){return s.replace(/[\s\u200b]+/g,' ').trim().slice(0,200)}
    if(stage==='verify'){
      if(op==='remove')return !found.length&&(!old.anchor||!rows.some(({it})=>it.anchor===old.anchor))?result('verified'):wait;
      if(same.length!==1||(old?.anchor&&same[0].it.anchor!==old.anchor&&tab!=='calendar'))return wait;
      const index=card.items.indexOf(same[0].it);
      return index<0?wait:{code:'verified',index};
    }
    if(newItem){
      if(same.length)return result('duplicate');
      const add=one({calendar:'a.write_schedule',tasks:'a._openNewTaskForm',memo:'a.btn_write'}[tab]);
      if(!add||!({calendar:/일정\s*쓰기/,tasks:/할\s*일\s*쓰기/,memo:/메모\s*쓰기/})[tab].test(text(add)))return blocked;
      return click(add,'opened');
    }
    if(found.length!==1)return changed;
    if(op==='edit'&&same.some(r=>r!==found[0]))return result('duplicate');
    const node=found[0].node;
    if(tab==='memo')return click(one('button.paper_link',node),'opened');
    if(tab==='tasks')return click(one('a._detail.btn_more',node),'opened');
    if(tab==='calendar'){
      const link=one('.info a',node);
      if(!link||!node.matches('div._schedule'))return blocked;
      const r=link.getBoundingClientRect();
      for(const type of ['mouseover','mousedown','mouseup','click'])
        link.dispatchEvent(new MouseEvent(type,{bubbles:true,cancelable:true,view:window,button:0,
          buttons:type==='mousedown'?1:0,clientX:r.left+5,clientY:r.top+5,detail:1}));
      return result('opened');
    }
    return blocked;
  }
  const memo=one('.memo_detail_area');
  const task=one('.ly_todo_basic');
  const cal=one('input._content_text');
  const box=tab==='tasks'?task:tab==='calendar'?cal:memo;
  if(stage==='settle'){
    if(tab==='memo'&&op==='remove'){
      const popup=one('.layer_common');
      if(!popup)return !box?result('closed'):wait;
      const del=one('button.btn_layer.alert',popup);
      if(!box||!old||!del||text(del)!=='삭제'||all('button',popup).length!==2||
          !/삭제/.test(text(one('h3',popup)))||!/메모/.test(text(popup))||!/이동/.test(text(popup))||
          !/30일/.test(text(popup))||/모든|비우기/.test(text(popup)))return blocked;
      return click(del,'confirmed');
    }
    if(!box)return result('closed');
    if(tab==='memo'&&op!=='remove'){
      const saved=all('li.paper_item').some(n=>[one('.paper_title',n),one('.paper_contents',n)].some(k=>text(k).startsWith(textOfInput(draft.text).slice(0,120))));
      if(!saved)return wait;
      return click(one('.tool_bar button.btn_close',memo.closest('.memo_wrap')),'confirmed');
    }
    return wait;
  }
  if(!box&&stage==='inspect'&&tab==='calendar'&&old){
    const layer=one('._quick_schedule_view');
    if(!layer)return wait;
    if(text(one('a._title_text',layer))!==old.title)return changed;
    if(all('[class*=repeat],[class*=recur],[class*=invite]',layer).length)return wait;
    return click(one('button._modify_btn',layer),'wait');
  }
  if(!box)return wait;
  const inspect= (data,rev='')=>({code:'draft',draft:data,revision:rev});
  const sent='sent',filled=result('filled');
  if(tab==='calendar'){
    const calendar=document.querySelector('._calendar_selectbox select');
    const match=n=>calendar?.value && n.getAttribute('calendarid')===calendar.value;
    if(stage==='inspect'&&(!calendar?.value||!all('li._calendar._private').length))return wait;
    const personal=all('li._calendar._private').filter(match).length===1&&!all('li._calendar:not(._private)').some(match);
    const invite=one('._invitee_area .address_block._input_area input.nodata');
    if(!personal||!invite||invite.value.includes('@')||all('._invitee_area .address_block').length!==1||
        text(one('._repeat_btn'))!=='반복')return blocked;
    const date=one('._date_time_area'), start=one('input._start_date',date), end=one('input._end_date',date);
    const times=all('input.selectbox-label',date), whole=one('._all_day_area input',date);
    if(!date||!start||!end||!whole)return blocked;
    const get=()=>({text:cal.value.trim(),day:ymd(start),time:whole.checked?null:clock(times[0]),until:whole.checked?null:clock(times[1]),allDay:whole.checked});
    if(stage==='inspect'){
      if(newItem&&cal.value.trim())return changed;
      if(!newItem&&(ymd(start)!==ymd(end)||!old||old.title!==textOfInput(cal.value)||old.day!==ymd(start)))return blocked;
      return inspect(get());
    }
    if(stage==='privacy'&&newItem){
      const priv=one('input._public_private');
      if(!priv)return blocked;
      if(!priv.checked)priv.click();
      for(const n of all('.article.alarm a.alarm_del'))n.click();
      return result('prepared');
    }
    if(stage==='fill'){
      if(!set(cal,draft.text))return blocked;
      if(whole.checked!==draft.allDay)whole.click();
      const d=draft.day.replaceAll('-','.');
      if(!set(start,d)||!set(end,d))return blocked;
      const t=all('input.selectbox-label',date);
      if(!draft.allDay&&(!set(t[0],localTime(draft.time))||!set(t[1],localTime(draft.until))))return blocked;
      return filled;
    }
    if(stage==='submit'){
      if(op==='remove')return old&&textOfInput(cal.value)===old.title&&ymd(start)===old.day?
        click(one('.schedule_header button._del_btn'),sent):changed;
      const cur=get();
      if(newItem&&(!one('input._public_private')?.checked||all('.article.alarm a.alarm_del').length))return blocked;
      if(ymd(end)!==draft.day||Object.keys(cur).some(k=>cur[k]!==draft[k]))return blocked;
      return click(one('button._save_btn._save'),sent);
    }
  }else if(tab==='tasks'){
    const title=one('._contentField input._content',task), check=one('._endDateField ._check',task), due=one('._endDateField input._text',task);
    if(!title||!check||!due||text(one('button._recurrence',task))!=='반복')return blocked;
    if(stage==='inspect'){
      if(newItem?title.value.trim():!old||textOfInput(title.value)!==old.title)return changed;
      return inspect({text:title.value.trim(),day:check.checked?ymd(due):null});
    }
    if(stage==='fill'){
      if(!set(title,draft.text))return blocked;
      if(check.checked!==!!draft.day)check.click();
      if(draft.day&&!set(due,draft.day.replaceAll('-','.')))return blocked;
      return filled;
    }
    if(stage==='submit'){
      if(op==='remove')return old&&textOfInput(title.value)===old.title?click(one('button._delete',task),sent):changed;
      if(newItem&&one('._alarmField .ck_alarm',task)?.checked)return blocked;
      if(title.value.trim()!==draft.text||check.checked!==!!draft.day||draft.day&&ymd(due)!==draft.day)return blocked;
      return click(one('button._save',task),sent);
    }
  }else{
    const title=one('h2.edit_title',memo),body=one('.workseditor-content',memo);
    if(!title||!body)return wait;
    const titleOnly=!!line(title.innerText)||!!body.querySelector('img,a,video,table,ul,ol,figure,strong,b,i,[contenteditable=false]');
    const target=titleOnly?title:body;
    const value=line(target.innerText);
    if(stage==='inspect'){
      if(newItem&&(value||line(body.innerText)))return changed;
      if(!newItem&&!value&&!line(body.innerText))return wait;
      if(old&&![title,body].some(n=>text(n)&&old.title.startsWith(text(n).slice(0,100))))return changed;
      return inspect({text:value,titleOnly},line(body.innerText).slice(0,4000));
    }
    if(stage==='focus'){
      if(!!draft.titleOnly!==titleOnly||!target.isContentEditable)return blocked;
      target.focus();
      if(!document.hasFocus()){target.dispatchEvent(new FocusEvent('focus'));target.dispatchEvent(new FocusEvent('focusin',{bubbles:true}));}
      return result('focused');
    }
    if(stage==='fill'){
      if(!one('button.btn_save',memo)||!!draft.titleOnly!==titleOnly||!editText(target,draft.text))return blocked;
      return filled;
    }
    if(stage==='submit'){
      if(op==='remove')return click(one('.btn_task.delete',memo),sent);
      if(value!==draft.text)return blocked;
      const button=one('button.btn_save',memo);
      if(!button||text(button)!=='저장')return blocked;
      return click(button,sent);
    }
  }
  return blocked;
  function textOfInput(s){return s.trim().replace(/\s+/g,' ')}
}
