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
  return {view,automation};
}

if(process.argv[1] && import.meta.url===pathToFileURL(process.argv[1]).href){
  const [part,...args]=process.argv.slice(2);
  if(!['view','automation'].includes(part)||args.length!==5)throw Error('view|automation <온도> <습도> <움직임> <토글> <위치>');
  console.log(JSON.stringify(smartHomeConfig(...args)[part],null,2));
}
