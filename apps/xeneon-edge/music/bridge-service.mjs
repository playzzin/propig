// Version changes are published by replacing bridge.mjs last. On Windows the
// successor binds the port itself. Until it proves it is listening, the old
// process stays alive and can take the port back without terminating a peer.
import {createHmac,randomUUID,timingSafeEqual} from 'node:crypto';
import {readFileSync} from 'node:fs';
import {spawn} from 'node:child_process';
import {dirname} from 'node:path';
import {setTimeout as wait} from 'node:timers/promises';

const host='127.0.0.1';
const versionPattern=/^\d+\.\d+\.\d+$/;
const newer=(next,current)=>next.split('.').map(Number).map((n,i)=>n-Number(current.split('.')[i])).find(n=>n!==0)>0;
const equal=(a,b)=>typeof a==='string' && /^[a-f0-9]{64}$/.test(a) && timingSafeEqual(Buffer.from(a),Buffer.from(b));
function listen(server,port){
  return new Promise((resolve,reject)=>{
    const failed=err=>{server.off('listening',started);reject(err);};
    const started=()=>{server.off('error',failed);resolve();};
    server.once('error',failed);
    server.once('listening',started);
    server.listen({host,port,exclusive:true});
  });
}

export async function runInstalled({file,version,keys,create,port=17832}){
  const auth=(kind,target,nonce,at)=>createHmac('sha256',keys.playerKey)
    .update(JSON.stringify(['edge-local-handoff-1',keys.widgetKey,file,port,kind,target,nonce,at])).digest('hex');
  const published=()=>{
    try{return readFileSync(file,'utf8').match(/^const serviceVersion='(\d+\.\d+\.\d+)';$/m)?.[1];}
    catch{return undefined;}
  };
  let active,transfer=false,watch,nextLaunch=0,lastCandidate,attempt=0;
  const used=new Map();
  async function exchange(kind,target,nonce=randomUUID()){
    const at=Date.now();
    try{
      const response=await fetch('http://'+host+':'+port+'/bridge-handoff',{
        method:'POST',redirect:'error',credentials:'omit',signal:AbortSignal.timeout(420),
        headers:{'Content-Type':'application/json','Connection':'close'},
        body:JSON.stringify({kind,target,nonce,at,proof:auth(kind,target,nonce,at)})});
      if(!response.ok)return false;
      const reply=await response.json();
      return equal(reply.proof,auth(kind+'-ok',target,nonce,at));
    }catch{return false;}
  }
  function startWatch(){
    clearInterval(watch);
    watch=setInterval(()=>{
      if(transfer || Date.now()<nextLaunch || !active.idleForUpdate())return;
      const candidate=published();
      if(!candidate || !newer(candidate,version))return;
      if(lastCandidate!==candidate){lastCandidate=candidate;attempt=0;}
      // Do not run a file which is still being copied.
      if(!attempt){attempt=1;return;}
      nextLaunch=Date.now()+Math.min(60000,5000*attempt++);
      const child=spawn(process.execPath,[file],{cwd:dirname(file),shell:false,detached:true,windowsHide:true,stdio:'ignore'});
      child.on('error',()=>{});child.unref();
    },900);
  }
  async function relinquish(old,target,nonce){
    clearInterval(watch);
    old.drainForUpdate();
    old.close();
    // A version number or a listening socket alone is not an acknowledgement.
    // Only the new process that requested this transfer knows its ticket.
    const until=Date.now()+1800;
    while(Date.now()<until){
      await wait(55);
      if(await exchange('ready',target,nonce)){
        old.closeIdleConnections();
        return; // No handles left. Let Node finish the old process normally.
      }
    }
    // Failed bind or crashed before confirming. Never kill the other listener.
    const replacement=makeServer();
    for(;;){
      try{
        await listen(replacement,port);
        active=replacement;transfer=false;startWatch();return;
      }catch{
        if(await exchange('ready',target,nonce))return;
        await wait(350);
      }
    }
  }
  function makeServer(ticket){
    const server=create();
    server.handoff=(data,send)=>{
      const {kind,target,nonce,at,proof}=data||{};
      if(!['take','ready'].includes(kind) || typeof target!=='string' || !versionPattern.test(target) ||
         typeof nonce!=='string' || !/^[a-f0-9-]{36}$/.test(nonce) ||
         !Number.isSafeInteger(at) || Math.abs(Date.now()-at)>4000 ||
         !equal(proof,auth(kind,target,nonce,at)))return send(403);
      if(kind==='ready'){
        if(ticket!==nonce || version!==target || server!==active || !server.listening)return send(409);
        return send(200,{proof:auth('ready-ok',target,nonce,at)});
      }
      for(const [id,until] of used)if(until<Date.now())used.delete(id);
      if(transfer || server!==active || used.has(nonce) || published()!==target ||
         !newer(target,version) || !server.idleForUpdate())return send(409);
      used.set(nonce,Date.now()+9000);
      transfer=true;
      send(200,{proof:auth('take-ok',target,nonce,at)});
      void relinquish(server,target,nonce);
    };
    return server;
  }
  const ticket=randomUUID();
  active=makeServer(ticket);
  try{await listen(active,port);}
  catch(err){
    if(err.code!=='EADDRINUSE' || published()!==version || !await exchange('take',version,ticket))throw err;
    const until=Date.now()+1150;
    for(;;){
      try{await listen(active,port);break;}
      catch(bindError){
        if(bindError.code!=='EADDRINUSE' || Date.now()>=until)throw bindError;
        await wait(35);
      }
    }
  }
  startWatch();
  return active;
}
