// Edit through NAVER's rendered controls. A separate command is required for
// every transition. Never run on auth, mail, a subframe or another site.
function naverAction(request,read){
  const {tab,stage,op,old,draft,scope}=request;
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
  const editText=(n,v,selection)=>{
    if(!n?.isContentEditable)return false;
    n.focus();
    if(!document.hasFocus()){n.dispatchEvent(new FocusEvent('focus'));n.dispatchEvent(new FocusEvent('focusin',{bubbles:true}));}
    const range=selection||document.createRange(),sel=getSelection();
    if(!selection)range.selectNodeContents(n);
    sel.removeAllRanges();sel.addRange(range);
    // Let the editor own its undo history and save events.
    return document.execCommand(v?'insertText':'delete',false,v);
  };
  const newItem=op==='add';
  const matches=(it)=>old && it.title===old.title&&(it.day||'')===(old.day||'')&&
    (it.time||'')===(old.time||'')&&(it.anchor||'')===(old.anchor||'');
  if(stage==='reopen'&&(tab!=='calendar'||!old||newItem||all('input._content_text,._quick_schedule_view,._schedule_entry_popup').length))return blocked;
  if(stage==='open'||stage==='reopen'||stage==='verify'){
    const rows=[];
    const card=read(tab,(it,node)=>rows.push({it,node}));
    if(!card)return wait;
    const found=rows.filter(r=>matches(r.it));
    const same=rows.filter(({it})=>draft&&(
      tab==='memo'?((op==='edit'&&old?.anchor&&it.anchor===old.anchor)||
        it.title===textOf(draft.heading||draft.text)||it.title.startsWith(textOf(draft.heading||draft.text)+' · ')):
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
    if(op==='edit'&&!scope&&same.some(r=>r!==found[0]))return result('duplicate');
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
    if(tab==='calendar'&&one('._schedule_entry_popup'))return wait;
    if(!box)return result('closed');
    if(tab==='memo'&&op!=='remove'){
      const saved=all('li.paper_item').some(n=>[one('.paper_title',n),one('.paper_contents',n)].some(k=>text(k).startsWith(textOfInput(draft.heading||draft.text).slice(0,120))));
      if(!saved)return wait;
      return click(one('.tool_bar button.btn_close',memo.closest('.memo_wrap')),'confirmed');
    }
    return wait;
  }
  if(!box&&(stage==='inspect'||stage==='deleteSeries')&&tab==='calendar'&&old){
    const layer=one('._quick_schedule_view');
    const popup=one('._schedule_entry_popup');
    const deleting=stage==='deleteSeries';
    if(popup){
      const panel=one(deleting?'._repeat_del':'._repeat',popup);
      if(!panel)return blocked;
      const action=deleting?'삭제':'수정';
      const heading=text(one('h1',panel));
      if(!heading.includes(action)||!heading.includes('일정')||/초대|공유|발송/.test(text(panel)))return blocked;
      const radios=all('input[type=radio]',panel).filter(n=>!n.disabled&&['this','after','all'].includes(n.value)&&
        n.matches('._'+n.value)&&text(n.closest('li')).includes(action));
      if(!scope&&!deleting&&radios.length)return {code:'choose',choices:radios.map(n=>n.value)};
      const target=radios.filter(n=>n.value===scope);
      const ok=one('button._ok',popup);
      if(target.length!==1||!ok||text(ok)!=='확인')return blocked;
      const expected={this:'이 일정만',after:'이 일정부터 이후',all:'전체 반복일정'}[scope];
      if(!text(target[0].closest('li')).includes(expected))return blocked;
      if(!target[0].checked)target[0].click();
      if(!target[0].checked||radios.filter(n=>n.checked).length!==1)return blocked;
      return click(ok,deleting?'sent':'wait');
    }
    if(!layer)return wait;
    if(text(one('a._title_text',layer))!==old.title)return changed;
    if(all('[class*=invite]',layer).length)return blocked;
    if(deleting){
      if(op!=='remove'||!scope||!one('._repeat_content',layer))return blocked;
      return click(one('button._del_btn',layer),'wait');
    }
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
    if(!personal||!invite||invite.value.includes('@')||all('._invitee_area .address_block').length!==1)return blocked;
    // The recurrence dialog owns its own dates, time, interval and end rule.
    // Never convert an unrecognised or lunar rule into an ordinary event.
    const alarms=all('.article.alarm a.alarm_del');
    const alarmState=()=>alarms.map(a=>text(a.parentElement).slice(0,100)).join('|')+'#'+alarms.length;
    if(stage==='keepAlarms'){
      if(request.revision==='#0'){
        for(const n of alarms)n.click();
      }else if(request.revision!==alarmState())return blocked;
      return result('prepared');
    }
    const repeat=one('._repeat_btn'),active=repeat?.classList.contains('all_change');
    const single=!!one('._repeat_exception_btn');
    const dialog=one('._repeat_layer');
    const freq=one('._frequency_select select',dialog);
    const startInput=one('input._repeat_start_date',dialog);
    const cycle=one('input._repeat_cycle_txt',dialog);
    const days=all('._repeat_week input',dialog);
    const ordinal=one('._repeat_index input',dialog);
    const byCount=one('input._repeat_finish_count',dialog);
    const byDate=one('input._repeat_finish_date',dialog);
    const dayNames=['sun','mon','tue','wed','thu','fri','sat'];
    const readRule=()=>{
      if(!freq||!startInput||!byCount||!byDate||one('._lunar_type select',dialog)?.value!=='0')return null;
      const frequency=freq.value;
      if(!['day','weekday','week','month','year'].includes(frequency))return null;
      if(frequency==='week'&&(days.length!==7||days.some((n,i)=>n.value!==dayNames[i])))return null;
      const interval=Number(cycle?.value||1);
      const weekdays=days.map((n,i)=>n.checked?i:'').join('');
      const count=byCount.checked?Number(one('input._repeat_end_count',dialog)?.value):null;
      const through=byDate.checked?ymd(one('input._repeat_end_date',dialog)):null;
      if(!interval||byCount.checked&&!count||byDate.checked&&!through||
         !byCount.checked&&!byDate.checked&&!one('input._repeat_finish',dialog)?.checked)return null;
      const day=ymd(startInput),gap=one('._repeat_gap select',dialog);
      const date=new Date(day+'T00:00:00Z');
      const whole=one('input._fulltime',dialog),times=all('input.selectbox-label',dialog);
      if(!whole||!gap||isNaN(+date)||!whole.checked&&times.length!==2)return null;
      date.setUTCDate(date.getUTCDate()+Number(gap.value));
      return {text:cal.value.trim(),day,endDay:date.toISOString().slice(0,10),
        allDay:whole.checked,time:whole.checked?null:clock(times[0]),until:whole.checked?null:clock(times[1]),
        repeat:{frequency,interval,weekdays,ordinal:!!ordinal?.checked,count,through}};
    };
    const rule=draft?.repeat;
    if(stage==='inspect'&&active){
      if(newItem||!old||old.title!==textOfInput(cal.value))return changed;
      if(!['after','all'].includes(scope))return blocked;
      if(!dialog)return click(repeat,'wait');
      const data=readRule();
      if(!data)return blocked;
      if(scope==='after'&&(data.day>old.day||data.endDay<old.day))return changed;
      if(click(one('button._cancel',dialog),'cancel').code!=='cancel')return blocked;
      return inspect(data,alarmState());
    }
    if(stage==='resetRule'){
      if(dialog)return wait;
      if(!active||!['all','after'].includes(scope)||!old||old.title!==textOfInput(cal.value))return changed;
      return click(one('._repeat_del_btn'),'reset');
    }
    if(stage==='renameSeries'){
      if(dialog)return wait;
      return active&&old&&old.title===textOfInput(cal.value)&&set(cal,draft.text)?filled:blocked;
    }
    if(stage==='beginRule'){
      if(!rule||single||active||cal.value.trim()!==draft.text||text(repeat)!=='반복')return blocked;
      return click(repeat,'opened');
    }
    if(stage==='frequency'){
      if(!freq||!startInput)return wait;
      if(!rule||ymd(startInput)!==draft.day)return blocked;
      if(freq.value===rule.frequency)return result('selected');
      const option=[...freq.options].find(o=>o.value===rule.frequency);
      if(!option)return blocked;
      const press=n=>{
        const r=n.getBoundingClientRect();
        for(const type of ['mouseover','mousedown','mouseup','click'])
          n.dispatchEvent(new MouseEvent(type,{bubbles:true,cancelable:true,view:window,button:0,
            buttons:type==='mousedown'?1:0,clientX:r.left+4,clientY:r.top+4,detail:1}));
      };
      const matches=all('li.selectbox-item').filter(n=>text(n)===option.text.trim());
      if(matches.length>1)return blocked;
      const control=matches[0]||one('._frequency_select .selectbox-label',dialog);
      if(!control)return blocked;
      press(control);return wait;
    }
    if(stage==='rule'){
      if(!rule||freq?.value!==rule.frequency||!byCount||!byDate)return blocked;
      if(cycle&&Number(cycle.value)!==rule.interval&&!set(cycle,String(rule.interval)))return blocked;
      if(rule.frequency==='week'){
        if(days.length!==7||days.some((n,i)=>n.value!==dayNames[i]))return blocked;
        // Add new selections before removing the last old weekday.
        for(const on of [true,false])days.forEach((n,i)=>{
          if(rule.weekdays.includes(String(i))===on&&n.checked!==on)n.click();
        });
      }
      if(ordinal&&ordinal.checked!==rule.ordinal){
        const choice=rule.ordinal?ordinal:one('._repeat_date input',dialog);
        if(!choice)return blocked;
        choice.click();
      }
      const end=rule.count?byCount:rule.through?byDate:one('input._repeat_finish',dialog);
      if(!end)return blocked;
      if(!end.checked)end.click();
      if(rule.count&&!set(one('input._repeat_end_count',dialog),String(rule.count)))return blocked;
      if(rule.through&&!set(one('input._repeat_end_date',dialog),rule.through.replaceAll('-','.')))return blocked;
      return filled;
    }
    if(stage==='applyRule'){
      const cur=readRule(),save=one('button._save',dialog);
      if(!cur||!rule||Object.keys(cur).some(k=>k!=='repeat'&&cur[k]!==draft[k])||
         Object.keys(cur.repeat).some(k=>cur.repeat[k]!==rule[k])||text(save)!=='설정')return blocked;
      return click(save,'applied');
    }
    if(stage==='privacy'&&newItem){
      const priv=one('input._public_private');
      if(!priv)return blocked;
      if(!priv.checked)priv.click();
      for(const n of all('.article.alarm a.alarm_del'))n.click();
      return result('prepared');
    }
    if(stage==='submit'&&!newItem&&op!=='remove'&&request.revision!==alarmState())return changed;
    if(stage==='submit'&&op!=='remove'&&rule){
      if(!active||dialog||single||cal.value.trim()!==draft.text||!text(one('._repeat_text')))return blocked;
      if(newItem&&(!one('input._public_private')?.checked||all('.article.alarm a.alarm_del').length))return blocked;
      return click(one('button._save_btn._save'),sent);
    }
    if(active||dialog||!single&&text(repeat)!=='반복')return blocked;
    if(stage==='inspect'&&single&&!scope)return {code:'choose',choices:['this']};
    if(stage==='inspect'&&(scope==='this'&&!single||scope&&scope!=='this'))return changed;
    const date=one('._date_time_area'), start=one('input._start_date',date), end=one('input._end_date',date);
    const times=all('input.selectbox-label',date), whole=one('._all_day_area input',date);
    if(!date||!start||!end||!whole)return blocked;
    const get=()=>({text:cal.value.trim(),day:ymd(start),endDay:ymd(end),time:whole.checked?null:clock(times[0]),until:whole.checked?null:clock(times[1]),allDay:whole.checked});
    if(stage==='inspect'){
      if(newItem&&cal.value.trim())return changed;
      if(!newItem&&(!old||old.title!==textOfInput(cal.value)||old.day<ymd(start)||old.day>ymd(end)))return blocked;
      return inspect(get(),alarmState());
    }
    if(stage==='fill'){
      if(!set(cal,draft.text))return blocked;
      if(whole.checked!==draft.allDay)whole.click();
      const d=draft.day.replaceAll('-','.'), last=draft.endDay.replaceAll('-','.');
      if(!set(start,d)||!set(end,last))return blocked;
      const t=all('input.selectbox-label',date);
      if(!draft.allDay&&(!set(t[0],localTime(draft.time))||!set(t[1],localTime(draft.until))))return blocked;
      return filled;
    }
    if(stage==='submit'){
      if(op==='remove')return old&&textOfInput(cal.value)===old.title&&ymd(start)<=old.day&&old.day<=ymd(end)?
        click(one('.schedule_header button._del_btn'),sent):changed;
      const cur=get();
      if(newItem&&(!one('input._public_private')?.checked||all('.article.alarm a.alarm_del').length))return blocked;
      if(ymd(end)!==draft.endDay||Object.keys(cur).some(k=>cur[k]!==draft[k]))return blocked;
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
    const heading=line(title.innerText);
    // Keep embeds, links and lists in their original editor. Each token maps
    // to a real node. Select only intervening text, never the protected nodes.
    const keep='a,img,video,audio,figure,table,ul,ol,iframe,.memo_og_tag,[contenteditable=false]';
    const children=[...body.childNodes];
    const blocks=children.filter(n=>n.nodeType===1&&(n.matches(keep)||n.querySelector(keep)));
    const marker=i=>'⟦첨부 '+(i+1)+'⟧';
    const section=i=>{
      const r=document.createRange();
      r.selectNodeContents(body);
      if(i)r.setStartAfter(blocks[i-1]);
      if(i<blocks.length)r.setEndBefore(blocks[i]);
      return r;
    };
    const parts=Array.from({length:blocks.length+1},(_,i)=>{
      if(!blocks.length)return line(body.innerText);
      const box=document.createElement('div');
      box.style.cssText='position:fixed;left:-200vw;white-space:pre-wrap';
      box.append(section(i).cloneContents());
      document.body.append(box);
      try{return line(box.innerText);}finally{box.remove();}
    });
    const value=parts.flatMap((s,i)=>i?[marker(i-1),s]:[s]).filter(Boolean).join('\n');
    const matchesPreview=!old||[title,body].some(n=>text(n)&&old.title.startsWith(text(n).slice(0,100)));
    if(stage==='inspect'){
      if(newItem&&(heading||value))return changed;
      if(!newItem&&!heading&&!value)return wait;
      if(!matchesPreview)return changed;
      if(heading.length>100||value.length>4000)return blocked;
      return inspect({heading,text:value},line(body.innerText).slice(0,4000));
    }
    if(stage==='focus'){
      if(!title.isContentEditable||!body.isContentEditable||!matchesPreview)return blocked;
      body.focus();
      if(!document.hasFocus()){body.dispatchEvent(new FocusEvent('focus'));body.dispatchEvent(new FocusEvent('focusin',{bubbles:true}));}
      return result('focused');
    }
    if(stage==='fill'){
      if(!one('button.btn_save',memo)||typeof draft.heading!=='string')return blocked;
      const tokens=draft.text.match(/⟦첨부 \d+⟧/g)||[];
      if(tokens.length!==blocks.length||tokens.some((token,i)=>token!==marker(i)))return blocked;
      const edits=draft.text.split(/⟦첨부 \d+⟧/).map(line);
      for(let i=parts.length-1;i>=0;i--){
        if(parts[i]!==edits[i]&&!editText(body,edits[i],section(i)))return blocked;
      }
      if(heading!==draft.heading&&!editText(title,draft.heading))return blocked;
      return filled;
    }
    if(stage==='submit'){
      if(op==='remove')return matchesPreview?click(one('.btn_task.delete',memo),sent):changed;
      if(heading!==draft.heading||value!==draft.text)return blocked;
      const button=one('button.btn_save',memo);
      if(!button||text(button)!=='저장')return blocked;
      return click(button,sent);
    }
  }
  return blocked;
  function textOfInput(s){return s.trim().replace(/\s+/g,' ')}
}
