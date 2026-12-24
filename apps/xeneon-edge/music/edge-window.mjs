import {spawn} from 'node:child_process';
import {randomUUID} from 'node:crypto';
import {fileURLToPath} from 'node:url';
import {createInterface} from 'node:readline';

const executable=fileURLToPath(new URL('DisplayHost.exe',import.meta.url));
const errors=new Set(['monitor','identify','bounds','closed','helper','player','old','chrome','busy','route','tabs','returning','timeout','worker','audibleReload','popup','reload','changed']);
const fail=error=>({error:errors.has(error)?error:'helper'});
const uuid=/^[0-9a-f]{8}-(?:[0-9a-f]{4}-){3}[0-9a-f]{12}$/;
export function viewRequest(data){
  if(!data || Array.isArray(data) || typeof data!=='object')return;
  const {view,query,album,title}=data;
  const count=Object.keys(data).length;
  if(count===1 && ['music','lists','search','albums'].includes(view))return {view};
  if(count===2 && view==='search' && typeof query==='string' && query.trim() && query.length<=90 && !/[\x00-\x1f]/.test(query))return {view,query:query.trim()};
  if(count===2 && view==='album' && typeof album==='string' && /^MPRE[\w-]{4,130}$/.test(album))return {view,album};
  if(view==='playlist' && typeof album==='string' && /^(PL[\w-]{8,120}|LM|OLAK5uy[\w-]{5,130}|RD[\w-]{6,130})$/.test(album)){
    // Callers without a title can navigate only by an exact ID-bearing link.
    if(count===2)return {view,album};
    if(count===3 && typeof title==='string' && title.trim() && title.length<=240 && !/[\x00-\x1f\x7f]/.test(title))
      return {view,album,title:title.trim()};
  }
}
export function nativeLink(onLost,file=executable){
  const child=spawn(file,[],{windowsHide:true,shell:false,stdio:['pipe','pipe','ignore']});
  const queue=[];
  let ended=false;
  function close(){
    if(ended)return;
    ended=true;
    child.stdin.end();
    for(const resolve of queue.splice(0))resolve('helper');
    onLost();
  }
  function send(line){
    if(ended)return Promise.resolve('helper');
    return new Promise(resolve=>{
      const timer=setTimeout(close,2400);timer.unref();
      queue.push(value=>{clearTimeout(timer);resolve(value);});
      if(line)child.stdin.write(line+'\n');
    });
  }
  const ready=send();
  child.once('error',close);child.once('close',close);child.stdin.on('error',close);
  createInterface({input:child.stdout}).on('line',value=>{
    if(value.startsWith('!')){close();return;}
    queue.shift()?.(value);
  });
  return {ready,send,close};
}

// A native lease only says which window we raised. An independently
// verified Chrome return control can outlive that lease. Reports expire
// when the worker disappears and never constitute permission to move a window.
export function createScreenGuard(display,now=Date.now){
  let screen,seen=-Infinity,holdUntil=-Infinity;
  function observe({screen:s,page}){
    if(page?.control===true || (page?.visible===true && (page.isActive===true || page.recent===true)) || s?.recent===true)
      holdUntil=now()+2500;
    if(!s || typeof s!=='object')return;
    const clean=(value,choices)=>choices.includes(value)?value:'unknown';
    screen={
      worker:clean(s.phase,['idle','opening','active','returning','returnOnly']),
      popup:clean(s.popup,['none','minimized','fullscreen','other']),
      lastReturn:clean(s.lastReturn,['none','minimized','recovered','unconfirmed','unverified','detached','aborted'])
    };
    seen=now();
  }
  function snapshot(){
    const live=now()>=seen && now()-seen<5000;
    const lease=display.phase?.() || (display.displayed()?'shown':'idle');
    const phase=live?screen.worker:'unknown';
    const displayed=display.displayed() || ['active','returnOnly','returning'].includes(phase);
    const hold=displayed || display.busy?.() || phase==='opening'?'surface':
      now()<holdUntil && holdUntil-now()<=2500?'interaction':'';
    return {lease,worker:phase,popup:live?screen.popup:'unknown',lastReturn:screen?.lastReturn||'none',displayed,hold};
  }
  function reset(){screen=undefined;seen=holdUntil=-Infinity;}
  return {observe,snapshot,reset};
}

// One authenticated worker, one pending press, one disposable lease. The
// window-title challenge is independent of the lease and never identifies a
// window after binding. The widget never sees either token.
export function createSurface({connect=nativeLink,wake}={}){
  let live,invitation,waiting,lastWorker=0,worker,waking=0;
  function release(error='closed'){
    const prior=live;
    live=undefined;
    prior?.link.close();
    if(invitation){const item=invitation;invitation=undefined;item.finish(fail(error));}
  }
  function dispatch(){
    if(!waiting || !invitation || !invitation.ready || invitation.sent)return;
    const item=invitation;
    item.sent=true;
    // A long poll can disconnect just as we write its response. An explicit
    // accept must arrive before the worker may move a tab or bind a window.
    item.acceptTimer=setTimeout(()=>{if(invitation===item && !item.accepted)release('worker');},2100);
    live.session=worker;
    waiting({ticket:item.ticket,marker:live.marker,reuse:live.bound,inspect:item.inspect,route:item.route});
  }
  function next(session,active,signal){
    if(signal?.aborted)return {};
    if(!uuid.test(session) || (active && session!==active))return fail('busy');
    if(worker && worker!==session){
      if(Date.now()-lastWorker<4500)return fail('busy');
      if(live?.session)release();
    }
    worker=session;lastWorker=Date.now();
    waiting?.({});
    return new Promise(resolve=>{
      const finish=value=>{
        signal?.removeEventListener('abort',cancel);
        clearTimeout(timer);if(waiting===finish)waiting=null;
        resolve(value);
      };
      const cancel=()=>finish({});
      signal?.addEventListener('abort',cancel,{once:true});
      const timer=setTimeout(cancel,2100);
      waiting=finish;
      dispatch();
    });
  }
  function request(route,signal,inspect=false){
    if(signal?.aborted)return Promise.resolve(fail('closed'));
    if(['returning','inspecting'].includes(live?.phase))return Promise.resolve(fail('returning'));
    if(invitation || live?.shown)return Promise.resolve(fail('busy'));
    return new Promise(resolve=>{
      const ticket=randomUUID();
      const cancel=()=>{if(invitation===item)release('closed');};
      const timer=setTimeout(()=>{if(invitation===item)release('timeout');},12500);
      const item=invitation={route,ticket,inspect,finish(result){
        signal?.removeEventListener('abort',cancel);
        clearTimeout(timer);clearTimeout(item.acceptTimer);clearTimeout(item.listenerTimer);
        resolve(result);
      }};
      signal?.addEventListener('abort',cancel,{once:true});
      void (async()=>{
        if(!live){
          const link=connect(()=>{if(live?.link===link)release('closed');});
          live={link,marker:randomUUID()};
          const ready=await link.ready;
          if(invitation!==item)return;
          if(ready!=='ok')return release(ready);
        }
        const result=await live.link.send('probe');
        if(invitation!==item)return;
        if(result!=='ok')return release(result);
        if(!inspect && !waiting && Date.now()-lastWorker>5000 && wake && Date.now()-waking>20000){
          waking=Date.now();
          try{await wake();}catch{if(invitation===item)release('chrome');return;}
        }
        if(invitation!==item)return;
        Object.assign(live,{ticket,phase:'offered'});
        item.listenerTimer=setTimeout(()=>{if(invitation===item && !item.sent)release('worker');},6500);
        item.ready=true;dispatch();
      })().catch(()=>{if(invitation===item)release('helper');});
    });
  }
  async function signal(data){
    const {session,ticket,step}=data;
    const owner=live;
    if(!owner || session!==owner.session || ticket!==owner.ticket || !ticket)return fail('closed');
    if(step==='abort'){release(data.error);return {ok:true};}
    if(step==='accept' && owner.phase==='offered' && invitation?.sent){
      invitation.accepted=true;
      clearTimeout(invitation.acceptTimer);
      owner.phase=owner.bound?'bound':'new';
      return {ok:true};
    }
    if(step==='park' && owner.phase==='bound' && invitation?.accepted && invitation.route.cold &&
        invitation.route.quiet && !owner.shown && !owner.borrowed){
      owner.phase='hidden';owner.ticket=null;
      const item=invitation;invitation=null;item.finish({ok:true});
      return {ok:true};
    }
    if(step==='detach' || step==='hide'){
      owner.phase='returning';owner.ticket=null;
      const result=await owner.link.send(step).catch(()=>'helper');
      if(live!==owner)return fail('closed');
      owner.shown=false;
      if(step==='detach')release(data.error==='changed'?'changed':'tabs');
      else if(invitation?.ticket===ticket || result!=='ok')release(result==='ok'?'closed':result);
      else if(owner.borrowed)release();
      else owner.phase='hidden';
      return result==='ok'?{ok:true}:fail(result);
    }
    const allowed={new:step==='measure'?'measure':'bind',measured:'recover',bound:'prepare',prepared:'check',checked:'show',shown:'beat'};
    if(allowed[owner.phase]!==step || (step!=='beat' && !invitation?.sent))return fail('closed');
    owner.phase='working';
    const result=await owner.link.send(['bind','measure','recover'].includes(step)?step+' '+owner.marker:step);
    if(live!==owner || owner.ticket!==ticket)return fail('closed');
    if(result!=='ok'){
      if(step==='check' && result==='bounds')owner.phase='prepared';
      else release(result);
      return fail(result);
    }
    owner.phase=({measure:'measured',recover:'bound',bind:'bound',prepare:'prepared',check:'checked',show:'shown',beat:'shown'})[step];
    if(step==='bind' || step==='recover')owner.bound=true;
    if(step==='recover')owner.borrowed=data.restored!==true;
    if(step==='show'){
      owner.shown=true;
      const item=invitation;invitation=null;item.finish({ok:true});
    }
    return {ok:true};
  }
  async function confirm(session){
    const owner=live;
    if(!owner || owner.session!==session || owner.borrowed || owner.shown || owner.phase!=='hidden' || invitation)return 'unsafe';
    owner.phase='inspecting';
    try{return await owner.link.send('cancel-confirm');}
    finally{if(owner===live && owner.phase==='inspecting')owner.phase='hidden';}
  }
  const busy=()=>!!invitation || ['returning','inspecting'].includes(live?.phase);
  const phase=()=>invitation?'opening':live?.phase==='returning'?'returning':live?.shown?'shown':
    live?.phase==='inspecting'?'inspecting':live?.bound?'parked':'idle';
  return {request,next,signal,confirm,busy,phase,displayed:()=>!!live?.shown,connected:()=>Date.now()-lastWorker<5000,
    lost(session){
      if(worker===session){waiting?.({});worker=undefined;lastWorker=0;}
      if(live?.session===session)release();
    },
    close(){waiting?.({});release();}};
}
