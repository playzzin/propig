
(()=>{
 const units=__UNITS__,key="__KEY__",main=document.querySelector('main');
 main.textContent="장치 확인 중";
 let device,unit,provider,widget,phase='init',started=false,ready=false,revision=0,epoch='',seq=0;
 const images=[],changed=new Set(),held=new Set(),timers=new Map();
 function send(i,value){
  if(!provider||!widget||!Number.isInteger(i)||i<0||i>=images.length)return;
  if(held.has(i)===value)return;
  if(value){held.add(i);timers.set(i,setTimeout(()=>send(i,false),4500))}else{held.delete(i);clearTimeout(timers.get(i))}
  provider.sendKeyPress(widget,i,value);
 }
 function icon(wid,i,data){
  if(wid!==widget||!images[i]||typeof data!=='string')return;
  if(!data.startsWith('data:image/'))return;
  ready=true;phase='live';
  if(images[i].getAttribute('src')!==data){images[i].src=data;changed.add(i);revision++}
 }
 function init(){
  if(started)return;
  if(typeof uniqueId==='undefined'){main.textContent='장치 대기';return;}
  device=typeof virtualDeviceId==='string'?virtualDeviceId.toLowerCase().replace(/[{}]/g,''):'';
  const ui=String(uniqueId).toLowerCase().replace(/[{}]/g,'');unit=units.find(u=>u.id===device)||units.find(u=>u.uids.includes(ui));
  if(!unit){main.textContent='연결 ID 대기 · '+ui.slice(0,6);return;}
  if(!window.plugins?.Streamdeck){main.textContent='플러그인 대기';return;}
  main.replaceChildren();
  widget=uniqueId;provider=window.plugins.Streamdeck;started=true;
  main.style.gridTemplateColumns='repeat('+unit.columns+',minmax(0,1fr))';
  main.style.gridTemplateRows='repeat('+unit.rows+',minmax(0,1fr))';
  for(let i=0;i<unit.columns*unit.rows;i++){
   const im=document.createElement('img');images.push(im);main.append(im);
   im.onpointerdown=e=>{if(e.isTrusted){e.preventDefault();im.setPointerCapture(e.pointerId);send(i,true)}};
   im.onpointerup=im.onpointercancel=im.onlostpointercapture=()=>send(i,false);
  }
  phase='connecting';link();
  try{
   provider.buttonIconUpdated.connect(icon);
   for(const k of ['streamdeckUnreachable','authenticationRequired','authenticationRejected','streamdeckAuthenticated','virtualDeviceCreated']){
    if(provider[k])provider[k].connect(id=>{if(id===widget&&(!ready||k==='streamdeckUnreachable'||k==='authenticationRejected'))phase=k});
   }
   setTimeout(()=>{try{provider.connectStreamDeck(widget,unit.id,unit.columns,unit.rows)}catch{phase='connect-error'}},950+unit.index*180);
  }catch{phase='error'}
 }
 async function link(){
  if(!unit)return;
  let delay=10,items={};
  for(const i of changed){items[i]=images[i].getAttribute('src');changed.delete(i)}
  const ctl=new AbortController(),timer=setTimeout(()=>ctl.abort(),3800);
  try{
   const res=await fetch('http://127.0.0.1:17867/deck',{method:'POST',headers:{'Content-Type':'application/json','X-Edge-Widget':key},body:JSON.stringify({unit:unit.index,phase,epoch,items,revision,seq}),signal:ctl.signal,cache:'no-store'});
   if(!res.ok)throw Error();
   const data=await res.json();
   if(epoch!==data.epoch){epoch=data.epoch;seq=0;images.forEach((im,i)=>{if(im.hasAttribute('src'))changed.add(i)})}
   for(const e of data.events||[]){if(e.seq>seq){seq=e.seq;send(e.index,e.down)}}
   if(data.fetch&&changed.size===0)delay=70;
  }catch{for(const i of Object.keys(items))changed.add(Number(i));delay=1800;}
  finally{clearTimeout(timer);setTimeout(link,delay)}
 }
 window.icueEvents={onICUEInitialized:()=>setTimeout(init,240),onDataUpdated:()=>setTimeout(init,300)};
 window.pluginStreamdeckEvents={onInitialized:()=>setTimeout(init,420)};
 window.addEventListener('pagehide',()=>{for(const i of held)send(i,false)});
 const wait=setInterval(()=>{if(started)clearInterval(wait);else init()},400);
 setTimeout(init,500);
})();
