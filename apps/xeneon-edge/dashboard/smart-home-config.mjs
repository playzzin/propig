// Emit one HA view or one automation. No connection to HA or the local hardware.
import { pathToFileURL } from 'node:url';

export function smartHomeConfig(temp, humidity, motion, away, room) {
  if (![temp,humidity].every(x=>/^sensor\.[a-z0-9_]+$/.test(x)) || temp===humidity ||
      !/^binary_sensor\.[a-z0-9_]+$/.test(motion) || !/^input_boolean\.[a-z0-9_]+$/.test(away) ||
      !/^[\p{L}\p{N} -]{1,32}$/u.test(room??'') || !room.trim()) throw Error('엔티티 ID와 센서 위치를 확인해 주세요.');
  const is=(entity_id,state)=>({condition:'state',entity_id,state});
  const toggle=(on,id)=>({trigger:'state',entity_id:away,to:on,id});
  const automation={
    alias:'제논엣지 10 · 외출 중 움직임 알림',mode:'restart',
    description:'외출 선택 후 60초 대기. 센서 해제 후 새 움직임만 알리고 귀가·연결 끊김·서버 재시작 시 멈춥니다.',
    triggers:[toggle('on','leave'),toggle('off','return'),
      {trigger:'state',entity_id:motion,to:['unknown','unavailable'],id:'disconnect'},
      {trigger:'homeassistant',event:'start',id:'start'},
      {trigger:'event',event_type:'automation_reloaded',id:'reload'}],
    conditions:[],
    actions:[{
      choose:[{
        conditions:[{condition:'trigger',id:'leave'},is(away,'on'),is(motion,['on','off'])],
        sequence:[{delay:'00:01:00'},{repeat:{while:[is(away,'on')],sequence:[
          {wait_template:"{{ is_state('"+motion+"', 'off') }}"},
          {wait_for_trigger:[{trigger:'state',entity_id:motion,from:'off',to:'on'}]},
          is(away,'on'),
          {action:'persistent_notification.create',data:{
            notification_id:'xeneon_ten_away_motion',title:'외출 중 움직임 감지',
            message:'{{ now().strftime("%m월 %d일 %H:%M:%S") }} · '+room+'에서 움직임이 감지됐습니다. 센서 위치를 확인해 주세요.'
          }},
          {delay:'00:05:00'}
        ]}}]
      }],
      default:[is(away,'on'),{action:'input_boolean.turn_off',target:{entity_id:away}}]
    }]
  };
  const graph=(entity,name,color)=>({type:'sensor',entity,name,color,graph:'line',hours_to_show:24,detail:2});
  const modeButton=leave=>({
    type:'conditional',conditions:[{condition:'state',entity:away,state:leave?'off':'on'},
      ...(leave?[{condition:'state',entity:motion,state:['on','off']}]:[])],
    card:{type:'button',name:leave?'외출 모드 켜기':'귀가 · 외출 알림 끄기',
      icon:leave?'mdi:home-export-outline':'mdi:home-import-outline',icon_height:'38px',
      hold_action:{action:'none'},
      tap_action:{action:'perform-action',perform_action:leave?'input_boolean.turn_on':'input_boolean.turn_off',
        target:{entity_id:away},
        ...(leave?{confirmation:{text:'외출 모드를 켤까요? 60초 뒤 '+room+' 센서가 해제되고 새 움직임이 생기면 집 안 알림에 표시해요. 5분 동안 중복 알림은 보내지 않아요.'}}:{})}}
  });
  const when=entity=>`{{ as_local(states.${entity}.last_updated).strftime('%H:%M') if has_value('${entity}') else '연결 확인' }}`;
  const view={
    title:'우리 집 · 제논엣지 10',path:'ten',subview:true,back_path:'/home-sensors/edge',icon:'mdi:monitor-dashboard',type:'panel',
    cards:[{type:'vertical-stack',cards:[
      {type:'grid',columns:3,square:false,cards:[
        graph(temp,'실내 온도','deep-orange'),graph(humidity,'실내 습도','teal'),
        {type:'vertical-stack',cards:[
          {type:'entity',entity:motion,name:room+' 움직임',state_color:true},
          {type:'history-graph',title:room+' 감지 기록',hours_to_show:6,entities:[{name:room,entity:motion}]}
        ]}
      ]},
      {type:'markdown',content:`**최근 변경**　 온도 ${when(temp)}　 ·　 습도 ${when(humidity)}　 ·　 움직임 ${when(motion)}　 |　 **확인** {{ now().strftime('%H:%M') }}`},
      {type:'horizontal-stack',cards:[{type:'markdown',content:`{% if not has_value('${motion}') %}
### 센서 연결 확인 필요
${room} 움직임 센서가 돌아올 때까지 외출 알림을 쉴게요.
{% elif is_state('${away}', 'on') %}
### 외출 중 · {{ as_local(states.${away}.last_changed).strftime('%H:%M:%S') }} 시작
60초 뒤 해제 후 새 움직임부터 알립니다. 귀가하면 꺼 주세요.
{% elif is_state('${away}', 'off') %}
### 집에 있어요 · 외출 알림 꺼짐
외출 중 감지하면 Home Assistant의 알림에만 남겨요.
{% else %}
### 외출 설정 확인 필요
도우미 연결을 확인해 주세요.
{% endif %}`},modeButton(true),modeButton(false)]}
    ]}]
  };
  return {view,automation,console:makeConsole(temp,humidity,motion,away,room,modeButton)};
}

// A self-contained HA panel. The SVG contains labels and outlines only, never readings.
// HA supplies the live values, availability, entity history, authorization and confirmation.
function artwork(){
  const svg=(w,h,body)=>'data:image/svg+xml;base64,'+Buffer.from(
    '<svg xmlns="http://www.w3.org/2000/svg" width="'+w+'" height="'+h+'" viewBox="0 0 '+w+' '+h+'">'+
    '<g font-family="Segoe UI, Malgun Gothic, sans-serif" font-weight="600" fill="#f3f8ff">'+body+'</g></svg>').toString('base64');
  const rect=(x,y,w,h,fill='#1c2a40',border='#344961')=>
    '<rect x="'+x+'" y="'+y+'" width="'+w+'" height="'+h+'" rx="20" fill="'+fill+'" stroke="'+border+'"/>';
  const text=(x,y,size,value,fill='#f3f8ff',anchor='start')=>
    '<text x="'+x+'" y="'+y+'" fill="'+fill+'" text-anchor="'+anchor+'" font-size="'+size+'" letter-spacing="-0.65">'+value+'</text>';
  const icon=(x,y,c,d)=>'<g transform="translate('+x+' '+y+') scale(1.8)" fill="none" stroke="'+c+'" stroke-width="1.7" stroke-linecap="round" stroke-linejoin="round"><path d="'+d+'"/></g>';
  const pos=(x,y,w)=>({left:x+'%',top:y+'%',width:w+'%',transform:'translate(-50%, -50%)'});
  return {svg,rect,text,icon,pos};
}

function makeConsole(temp,humidity,motion,away,room,modeButton){
  const {svg,rect,text,icon,pos}=artwork();
  const short=Array.from(room).slice(0,10).join('')+(Array.from(room).length>10?'…':'');
  const base=svg(836,584,
    '<rect width="836" height="584" fill="#0d1926"/>'+
    rect(1,1,409,209,'#1b2c40')+rect(426,1,409,209,'#172f42')+
    icon(23,24,'#ffb18e','M9 14V5a3 3 0 0 1 6 0v9a5 5 0 1 1-6 0M12 10v8M18 5h3M18 9h2')+text(79,55,27,'실내 온도')+
    icon(450,24,'#83c5fc','M12 2C9 7 4 10 4 15a8 8 0 0 0 16 0c0-5-5-8-8-13M8 15q0 3 3 4')+text(506,55,27,'실내 습도')+
    rect(1,226,834,139,'#17273b')+
    icon(25,274,'#acb9ff','M11 4a2 2 0 1 0 4 0 2 2 0 1 0-4 0M5 13l2-4 5-1 4 4 4 1M13 9l-2 6 4 2 1 5M11 15l-3 6H4M1 6h5M1 10h2')+
    text(83,308,short.length>7?23:29,short+' 움직임')+
    rect(1,381,834,202,'#122e34','#275054')+
    icon(25,409,'#74ead5','M3 10l9-8 9 8v10h-7M3 10v10h4m2-6h10m-4-4 4 4-4 4')+text(83,442,28,'외출 모드')+
    text(33,505,23,'60초 뒤 감지 시작','#c1d7df')+text(33,545,23,'알림 후 5분간 중복 방지','#c1d7df'));
  const label=(entity,title,x,y,w,size,color)=>({type:'state-label',entity,title,
    style:{...pos(x,y,w),'text-align':'center','font-family':'Segoe UI, Malgun Gothic, sans-serif',
      'font-size':size+'vw','font-weight':'650','letter-spacing':'-.13vw',color,'white-space':'nowrap'},
    tap_action:{action:'more-info'},hold_action:{action:'none'}});
  const reading=(entity,title,x,color)=>[
    {type:'conditional',conditions:[{entity,state_not:['unavailable','unknown']}],
      elements:[label(entity,title,x,23,47,7.35,color)]},
    {type:'conditional',conditions:[{entity,state:['unavailable','unknown']}],
      elements:[label(entity,title,x,23,47,2.8,'#ffb18e')]}];
  const action=leave=>{
    const {conditions,card}=modeButton(leave);
    const image=svg(340,106,rect(1,1,338,104,leave?'#74ead5':'#ffddab',leave?'#aaffef':'#ffdda2')+
      text(170,64,30,leave?'외출 모드 켜기':'귀가 · 알림 끄기','#0b3039','middle'));
    return {type:'conditional',conditions,elements:[{type:'image',image,title:card.name,
      style:{...pos(76,82.5,40),'border-radius':'2.4vw',overflow:'hidden'},tap_action:card.tap_action,
      hold_action:{action:'none'},double_tap_action:{action:'none'}}]};
  };
  return {title:'그뚠뎃 · 우리 집',path:'console',subview:true,back_path:'/home-sensors/ten',
    type:'panel',icon:'mdi:remote-tv',cards:[{type:'picture-elements',image:base,elements:[
      ...reading(temp,'실내 온도',24.5,'#ffbc97'),...reading(humidity,'실내 습도',75.5,'#98d5ff'),
      label(motion,room+' 움직임',77,50.6,42,3.4,'#c8d2ff'),
      {...label(away,'외출 알림 상태',35,73.7,19,2.8,'#74ead5'),tap_action:{action:'none'}},
      action(true),action(false)
    ]}]};
}

// Bind only individually verified curtain entities. Never expand a group or
// another cover (garage, shutter, blind) based on discovery order.
export function curtainView(left,right){
  if(left===right||![left,right].every(id=>typeof id==='string'&&/^cover\.[a-z0-9_]+$/.test(id)))
    throw Error('서로 다른 왼쪽·오른쪽 커튼 ID를 확인해 주세요.');
  const {svg,rect,text,icon,pos}=artwork();
  const keys=[
    {verb:'open',title:'열기',path:'M3 12h18M8 7l-5 5 5 5M16 7l5 5-5 5'},
    {verb:'stop',title:'정지',path:'M6 6h12v12H6z'},
    {verb:'close',title:'닫기',path:'M1 12h9M5 7l5 5-5 5M23 12h-9M19 7l-5 5 5 5'}
  ];
  const bg='#0d1926',noGesture={hold_action:{action:'none'},double_tap_action:{action:'none'}};
  // Each key occupies 360 x 180 in the same 1200 x 400 coordinate space.
  const keyFace=({verb,title,path},live)=>{
    const stop=verb==='stop',ink=!live?'#96a9bf':stop?'#083137':'#e2f2ff';
    return rect(1,1,358,178,!live?'#192737':stop?'#74ead5':'#213f5e',
      !live?'#334659':stop?'#aaffef':'#5483ac')+
      '<g transform="translate(145 18) scale(1.6)">'+icon(0,0,ink,path)+'</g>'+
      text(180,146,43,title,ink,'middle');
  };
  const footer=live=>'<rect width="1200" height="100" fill="'+bg+'"/>'+
    '<circle cx="50" cy="48" r="9" fill="'+(live?'#74ead5':'#ffca88')+'"/>'+
    text(78,59,32,live?'연결됨':'연결 대기',live?'#74ead5':'#ffca88')+
    text(1164,59,30,live?'열기와 닫기는 확인 후 실행해요. 정지는 즉시 실행해요.':'연결되면 이 커튼의 버튼이 켜져요.','#b5c9df','end');
  const side=(entity,name)=>{
    // The muted row is just artwork. Only a known, available state adds action targets.
    const base=svg(1200,400,'<rect width="1200" height="400" fill="'+bg+'"/>'+
      icon(39,36,'#9fcaff','M2 3h20M4 3v18h5l-2-8q5-3 5-10M20 3v18h-5l2-8q-5-3-5-10')+
      text(110,74,46,name)+keys.map((key,i)=>
        '<g transform="translate('+(36+384*i)+' 120)">'+keyFace(key,false)+'</g>').join('')+
      '<g transform="translate(0 300)">'+footer(false)+'</g>');
    const commands=keys.map((key,i)=>({
      type:'image',title:name+' '+key.title,image:svg(360,180,keyFace(key,true)),
      style:{...pos(18+32*i,52.5,30),cursor:'pointer'},...noGesture,
      tap_action:{action:'perform-action',perform_action:'cover.'+key.verb+'_cover',target:{entity_id:entity},
        ...(key.verb==='stop'?{}:{confirmation:{text:name+'을 '+(key.verb==='open'?'열까요?':'닫을까요?')}})}
    }));
    return {type:'vertical-stack',cards:[
      {type:'picture-elements',image:base,elements:[
        {type:'state-label',entity,title:name+' 상태',style:{...pos(78,14,40),'text-align':'right',
          'font-size':'1.5vw','font-weight':'600',color:'#c8ddf1','white-space':'nowrap'},
          tap_action:{action:'more-info'},...noGesture},
        {type:'conditional',conditions:[{condition:'state',entity,state:['open','closed','opening','closing']}],
          elements:[...commands,{type:'image',image:svg(1200,100,footer(true)),title:name+' 연결됨',
            style:pos(50,87.5,100),tap_action:{action:'none'},...noGesture}]}
      ]},
      {type:'history-graph',hours_to_show:6,entities:[{entity,name}]}
    ]};
  };
  return {title:'우리 집 · 커튼',path:'curtains',subview:true,back_path:'/home-sensors/console',
    type:'panel',icon:'mdi:curtains',cards:[{type:'grid',columns:2,square:false,
      cards:[side(left,'왼쪽 커튼'),side(right,'오른쪽 커튼')]}]};
}

if(process.argv[1] && import.meta.url===pathToFileURL(process.argv[1]).href){
  const [part,...args]=process.argv.slice(2);
  if(part==='curtains'&&args.length===2)console.log(JSON.stringify(curtainView(...args),null,2));
  else if(['view','automation','console'].includes(part)&&args.length===5)console.log(JSON.stringify(smartHomeConfig(...args)[part],null,2));
  else throw Error('view|console|automation <온도> <습도> <움직임> <토글> <위치> 또는 curtains <왼쪽 커튼> <오른쪽 커튼>');
}
