import {readFileSync,writeFileSync,renameSync,mkdirSync} from 'node:fs';
import {join} from 'node:path';

const pathNames=new Set(['/','/watch','/browse','/playlist','/library','/search','/explore','/channel','external']);
export function createRecovery(file=new URL('./extension/manifest.json',import.meta.url),now=Date.now,folder){
  const budget=folder && join(folder,'extension-attempts.json');
  let version='',cachedAt=-Infinity,from,attempts=0,lastTry=-Infinity,started=-Infinity;
  let waitingAt,retiredSession;
  const events=[];
  // Five enum values survive a service handoff. No timestamps, user IDs,
  // track data, URLs or interaction history are written alongside them.
  const history=folder && join(folder,'first-play.json');
  const outcome=s=>s==='touch'||s==='direct'||s==='blocked';
  const firstPlay=[];
  if(history)try{
    const saved=JSON.parse(readFileSync(history,'utf8'));
    if(Array.isArray(saved))firstPlay.push(...saved.filter(outcome).slice(-5));
  }catch{ /* A fresh install starts empty. */ }
  function firstResult(result){
    firstPlay.push(outcome(result)?result:'blocked');
    if(firstPlay.length>5)firstPlay.shift();
    if(history)try{
      mkdirSync(folder,{recursive:true});
      writeFileSync(history+'.tmp',JSON.stringify(firstPlay),{mode:0o600});
      renameSync(history+'.tmp',history);
    }catch{ /* Playback must not depend on a writable diagnostic file. */ }
  }
  const overdue=()=>waitingAt!==undefined && (now()<waitingAt || now()-waitingAt>=12000);
  function persist(count,waiting){
    if(!budget)return true;
    try{
      mkdirSync(folder,{recursive:true});
      writeFileSync(budget+'.tmp',JSON.stringify({version,attempts:count,waitingAt:waiting}),{mode:0o600});
      renameSync(budget+'.tmp',budget);return true;
    }catch{return false;}
  }
  function manifest(){
    if(now()-cachedAt>=600){
      cachedAt=now();
      try{
        const next=JSON.parse(readFileSync(file,'utf8')).version;
        if(/^\d+(?:\.\d+){2,3}$/.test(next) && next!==version){
          version=next;attempts=0;lastTry=started=-Infinity;from=waitingAt=retiredSession=undefined;
          if(budget)try{
            const saved=JSON.parse(readFileSync(budget,'utf8'));
            if(saved.version===next && [1,2].includes(saved.attempts)){
              attempts=saved.attempts;
              if(Number.isSafeInteger(saved.waitingAt))waitingAt=saved.waitingAt;
            }
          }catch{ /* First install. */ }
        }
      }catch{ /* An installer may still be replacing the file. */ }
    }
    return version;
  }
  function offer(data,safe){
    const target=manifest();
    if(!target || !data.version)return;
    if(data.version===target){
      if(waitingAt!==undefined)persist(attempts,undefined);
      started=-Infinity;from=waitingAt=retiredSession=undefined;return;
    }
    if(waitingAt!==undefined){
      // Never repeat the instruction while the same worker is going away.
      // A late heartbeat from an old build cannot restart an expired attempt.
      if(overdue() || !data.session || !retiredSession || data.session===retiredSession)return;
      waitingAt=retiredSession=undefined;persist(attempts,undefined);
    }
    if(!safe && !attempts){from=undefined;started=-Infinity;}
    if(!data.autoUpdate || !safe)return;
    if(!from){from=data.version;started=now();}
    if(attempts>=2 || now()-lastTry<3500)return;
    return target;
  }
  function apply(data,safe){
    // An offer may race the start of a gesture. Until a permit is issued
    // there is no failed update and nothing for the user to recover.
    if(!safe && !attempts && waitingAt===undefined){from=undefined;started=-Infinity;}
    if(waitingAt!==undefined || !safe || !from || data.version!==from || data.want!==manifest() || data.version===data.want ||
       attempts>=2 || now()-lastTry<3500)return false;
    const at=now();
    if(!persist(attempts+1,at)){attempts=2;return false;}
    lastTry=waitingAt=at;retiredSession=data.session;
    attempts++;return true;
  }
  function status(){
    manifest();
    if(waitingAt!==undefined)return overdue()?'unreturned':'pending';
    if(!from)return '';
    return now()-started<18000 && (attempts<2 || now()-lastTry<4500)?'pending':'failed';
  }
  function trace(batch){
    if(!Array.isArray(batch))return;
    for(const row of batch.slice(-20)){
      if(!['beforeunload','navigate','pending','dialog'].includes(row?.kind))continue;
      const event={kind:row.kind,at:Number.isSafeInteger(row.at)&&Math.abs(row.at-now())<60000?row.at:now()};
      if(row.kind==='navigate'||row.kind==='pending')event.path=pathNames.has(row.path)?row.path:'other';
      if(row.kind==='navigate')Object.assign(event,{user:row.user===true,recent:row.recent===true,blocked:row.blocked===true,
        mode:['push','replace','reload','traverse'].includes(row.mode)?row.mode:'other'});
      if(row.kind==='dialog'){
        event.action=['cancelled','unsafe','shown','absent'].includes(row.action)?row.action:'unsafe';
        if(['check','show'].includes(row.step))event.step=row.step;
        if(['idle','opening','returning','shown','inspecting','parked'].includes(row.lease))event.lease=row.lease;
      }
      events.push(event);
      if(events.length>20)events.shift();
    }
  }
  return {manifest,offer,apply,status,trace,events,firstResult,firstPlay};
}
