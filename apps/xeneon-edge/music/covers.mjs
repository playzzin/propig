import { readFileSync, writeFileSync, mkdirSync, renameSync, rmSync } from 'node:fs';
import { join } from 'node:path';
import { randomUUID,createHmac } from 'node:crypto';

// One display snapshot. A keyed local tag binds it to the last confirmed account.
// Never expose an account identifier to the offline view or accept navigation data from it.
export function createCovers(folder,key) {
  const file=folder && join(folder,'quick-covers.json');
  const owner=scope=>/^[a-f0-9]{64}$/.test(scope)?createHmac('sha256',key).update('covers/'+scope).digest('hex'):'';
  function sanitize(rows) {
    if(!Array.isArray(rows))return [];
    return rows.filter(r=>typeof r?.id==='string' && /^(?:S-[\w-]{11}|LM|(?:PL|RD|OLAK5uy|MPRE)[\w-]{4,130})$/.test(r.id)
      && typeof r.title==='string'&&r.title.trim()).slice(0,24).map(r=>({
        id:r.id,title:r.title.trim().slice(0,220),art:typeof r.art==='string' &&
          /^https:\/\/(?:lh3\.googleusercontent\.com|i\.ytimg\.com|yt3\.ggpht\.com|yt3\.googleusercontent\.com)\//.test(r.art)
          ? r.art.split(/[?#]/)[0].slice(0,1500):''
      }));
  }
  let tag='',items=[],recent='',ticket=randomUUID();
  try {
    if(file) {
      const data=JSON.parse(readFileSync(file,'utf8'));
      if(/^[a-f0-9]{64}$/.test(data.tag)){tag=data.tag;items=sanitize(data.items);recent=items.some(i=>i.id===data.recent)?data.recent:'';}
    }
  } catch { /* First use or an unreadable snapshot. */ }
  function observe(scope) {
    const next=owner(scope);
    if(scope==='out'||(tag && next && next!==tag)) {
      tag='';items=[];recent='';library=[];ticket=randomUUID();
      try{if(file)rmSync(file,{force:true});}catch{ /* Memory remains empty. */ }
    }
  }
  function save(scope,rows,last) {
    const next=owner(scope);
    if(!next)return;
    observe(scope);
    const clean=sanitize(rows);
    const recentId=clean.some(i=>i.id===last)?last:'';
    if(!clean.length || recentId===recent && next===tag && JSON.stringify(items)===JSON.stringify(clean))return;
    items=clean;tag=next;recent=recentId;
    if(!file)return;
    try {
      mkdirSync(folder,{recursive:true});
      writeFileSync(file+'.tmp',JSON.stringify({tag,items,recent}),{mode:0o600});
      renameSync(file+'.tmp',file);
    }catch{ /* In-memory fallback. */ }
  }
  let library=[];
  function refresh(scope,rows,last,home){
    const next=owner(scope);
    if(!next)return;
    observe(scope);
    if(!home)library=rows;
    const current=home||!items.length?rows:items;
    const match=[...rows,...library,...current].find(r=>r.id===last);
    save(scope,match?[match,...current.filter(r=>r.id!==last)]:current,last);
  }
  return {observe,save,refresh,mark(scope,id){
    if(tag===owner(scope))refresh(scope,items,id,true);
  },offline:(expected,id)=>!!tag && ticket===expected && items.some(i=>i.id===id),view(scope,online,checking){
    if(!tag)return;
    if(!online)return {ticket,items,...(recent?{recent}:{})};
    return {ticket,ready:!checking && owner(scope)===tag};
  },accept(scope,expected,id){return !!tag && owner(scope)===tag && expected===ticket && items.some(i=>i.id===id);}};
}
