// Offline player. No extension, account, preferences file or live lyric provider.
import assert from 'node:assert/strict';
import { createRequire } from 'node:module';
import { resolve } from 'node:path';
import { mkdirSync,readFileSync } from 'node:fs';
import { pathToFileURL } from 'node:url';
const {chromium}=createRequire(import.meta.url)('playwright-core');
const release=JSON.parse(readFileSync(new URL('./widget/manifest.json',import.meta.url),'utf8')).version.replaceAll('.','');
assert.match(release,/^\d+$/);
const file=pathToFileURL(resolve(process.argv[2]||'output/EdgeMusic'+release+'-test','widget/index.html')).href;
const shots=resolve('output/edge-'+release+'-captures');
mkdirSync(shots,{recursive:true});
const browser=await chromium.launch({headless:true,executablePath:process.env.EDGE_TEST_CHROMIUM});
const page=await browser.newPage({viewport:{width:2536,height:696},hasTouch:true,reducedMotion:'reduce',offline:true});
const errors=[];
page.setDefaultTimeout(4800);
page.on('pageerror',error=>errors.push(error.message));
const mock=()=>{
  const demo=window.edgeDemo;
  delete window.edgeDemo;
  const fixture=window.sample={idle:true,lyrics:'off',calls:[],surfaces:[],commands:[],requests:[]};
  window.fetch=async (url,options)=>{
    const path=new URL(url).pathname.slice(1);
    const data=JSON.parse(options.body);
    const send=value=>Response.json(value);
    if(path==='surface'){fixture.surfaces.push(data);return send({ok:true});}
    if(path==='lyrics'){
      fixture.calls.push(data);
      if(fixture.lyrics==='plain')return send({lines:[],plain:'조용히 바람이 불어오면\n작은 길을 따라 걸어요\n'.repeat(15)});
      if(fixture.lyrics==='aliasPlain')return send({lines:[],plain:'예시 가사 한 줄\n'.repeat(30),
        catalog:{title:'Through the Night (밤편지)',artist:'IU (아이유)'}});
      if(fixture.lyrics==='missing')return send({lines:[],plain:''});
      if(fixture.lyrics==='error')throw Error('network');
      if(fixture.lyrics==='off')throw Error('disabled');
    }
    if(path==='profiles' && data.action==='preferences')throw Error('Do not change preferences in this fixture');
    if(path==='command')fixture.commands.push(data);
    if(path==='library' && ['play','startList'].includes(data.action))fixture.idle=false;
    if(path==='library')fixture.requests.push(data);
    const response=await demo.request(path,data);
    if(path==='library' && data.action==='tracks' && data.force && fixture.edit){
      if(fixture.block){
        await new Promise(done=>{fixture.release=done;});
        delete fixture.release;
      }
      response.items.unshift({title:'첫 노래',artist:'예시',match:'first'});
      if(fixture.edit==='remove')response.items=response.items.filter(row=>row.title!=='유리 정원');
      response.items.forEach((row,i)=>{row.id=String(i);});
    }
    if(path==='state'){
      response.displayed=fixture.seen=!!fixture.displayed;
      response.reloadNeeded=!!fixture.attention;
      response.preferences={allowLyrics:fixture.lyrics!=='off',recent:fixture.recent||''};
      response.recovery=fixture.recovery;
      response.surface=true;response.cacheAware=true;response.workerVersion='1.6.5';response.bridgeVersion='1.7.0';
      response.scope=(fixture.account||'a').repeat(64);
      if(fixture.idle)response.state=null;
      else{
        response.state.id=String(response.state.id)+'-'+fixture.lyrics;
        response.state.timingPending=fixture.pending;
        if(fixture.longQueue){
          const song=response.state.queue[0];
          response.state.queueTotal=155;
          response.state.upcomingTotal=145;
          response.state.queue=Array.from({length:20},(_,i)=>({...song,disabled:i===2,id:'q'+i,title:'다음 곡 '+(i+1),art:i%2?song.art:'',duration:i%2?189:0}));
          response.state.history=[...Array.from({length:9},(_,i)=>({...song,id:'p'+i,title:'지난 곡 '+i})),...response.state.history];
        }
        response.state.position=82;
        response.state.sampled=Date.now();
      }
    }
    return send(response);
  };
};
await page.addInitScript({content:readFileSync(new URL('preview.js',import.meta.url),'utf8')+'\n('+mock.toString()+')();'});
const q=s=>page.locator(s);
const change=data=>page.evaluate(value=>Object.assign(window.sample,value),data);
const tap=s=>q(s).first().tap();
const shot=async name=>{
  await page.waitForTimeout(260);
  await page.screenshot({path:resolve(shots,name+'.png'),animations:'disabled'});
};
const resize=async(width,height)=>{
  await page.setViewportSize({width,height});
  await page.waitForTimeout(150);
};
const fixture=key=>page.evaluate(key=>window.sample[key],key);

// Touch and text are measured at the physical iCUE sizes. The preview
// thumbnails are separately tested at their scaled resolution in explore-test.
async function verifyControls(label){
  await page.waitForTimeout(160);
  const failures=await page.evaluate(()=>{
    const problems=[];
    const targets='button,input,#song,#artist,.trackLabel strong,.albumTile strong,.albumTile small,#shelfCount,.note,.pickText small';
    for(const el of document.querySelectorAll(targets)){
      const rect=el.getBoundingClientRect(),style=getComputedStyle(el);
      if(!rect.width || style.visibility==='hidden')continue;
      // Scrolling carousels and tracks may have partially visible trailing rows.
      if(el.closest('.homeStrip,.trackRows') && el.closest('.pick,.songGroup')?.previousElementSibling)continue;
      const name=el.id||el.dataset.action||el.className||el.textContent.slice(0,6);
      if(el.matches('button,input') && Math.min(rect.width,rect.height)<63.8)problems.push(name+' <64');
      if(rect.bottom>innerHeight+1 || rect.right>innerWidth+1 || rect.left<-.5 || rect.top<-.5)problems.push(name+' outside');
      if(el.matches('button') && el.scrollWidth>el.clientWidth+2 && !el.matches('.albumTile,.trackRow'))problems.push(name+' overflow');
      const middle=document.elementFromPoint(rect.x+rect.width/2,rect.y+rect.height/2);
      if(!el.contains(middle) && !el.closest('.note') && !el.closest('button')?.disabled)problems.push(name+' obscured');
      if(el.textContent && parseFloat(style.fontSize)<21.95)problems.push(name+' <22');
    }
    return [...new Set(problems)];
  });
  assert.equal(failures.length,0,JSON.stringify([page.viewportSize(),label,failures]));
}
async function verifyPhysicalSizes(){
  await resize(2536,696);
  await page.reload();
  await q('.albumTile').first().waitFor();
  await verifyControls('idle');
  for(const [w,h] of [[1688,696],[840,696],[840,344],[696,416],[696,840],[696,1688],[696,2536]]){
    await resize(w,h);
    await tap('#words');
    await q('.lyricsConsent button').waitFor();
    await verifyControls('idle lyrics');
    await tap('#words');
  }
  assert.equal((await fixture('calls')).length,0);
  await resize(2536,696);
  await change({idle:false});
  await q('.lyricsConsent').waitFor();
  for(const [w,h] of [[2536,696],[1688,696],[840,696],[840,344],[696,416],[696,840],[696,1688],[696,2536]]){
    await resize(w,h);
    if(w!==2536 && await q('#closeAlbums').isVisible())await tap('#closeAlbums');
    await verifyControls('player');
    if(w!==2536)await tap('#words');
    await q('.lyricsConsent button').waitFor();
    await verifyControls('lyrics');
    if(w!==2536)await tap('#openAlbums');
    await q('.albumTile').first().waitFor();
    await verifyControls('lists');
    await tap('.albumCard[data-list=PLexample0] .albumTile');
    await q('.trackRow').first().waitFor();
    await verifyControls('tracks');
    await tap('#albumBack');
    if(w!==2536)await tap('#closeAlbums');
  }
  await change({lyrics:'timed'});
  for(const [w,h] of [[2536,696],[1688,696],[840,696],[840,344],[696,416],[696,840],[696,1688],[696,2536],
    [316,129],[316,262],[633,262],[956,262]]){
    await resize(w,h);
    if(!await q('.lyrics').isVisible())await tap('#words');
    await q('#disable').waitFor();
    assert.ok(await q('#disable').evaluate(el=>{
      const r=el.getBoundingClientRect();
      return Math.min(r.height,r.width)>=48 && r.top>=0 && r.left>=0 && r.right<=innerWidth+1 &&
        r.bottom<=innerHeight+1 && el.contains(document.elementFromPoint(r.x+r.width/2,r.y+r.height/2));
    }),w+'x'+h+' lyrics off target');
    if(w>=696 && h>=344)await verifyControls('lyrics off target');
  }
  console.log('PASS lyric off control >=48px at all 12 sizes');
  await change({longQueue:true});
  for(const [width,height] of [[2536,696],[1688,696],[840,696],[840,344],[696,416],[696,840],[696,1688],[696,2536],
    [316,129],[316,262],[633,262],[956,262]]){
    await resize(width,height);
    if(!await q('.queue').isVisible())await tap('#list');
    await q('#playlist').click();
    await q('#count').filter({hasText:'30곡 · 전체 155곡'}).waitFor();
    const issues=await page.evaluate(()=>{
      const problems=[];
      for(const el of document.querySelectorAll('#count,#playlist,.queueNow,.queueLength,.queueStatus,.queueInfo')){
        const r=el.getBoundingClientRect();
        if(!r.width && el.matches('.queueNow') && document.querySelector('[data-size=s]'))continue;
        if(!r.width || r.right>innerWidth+1 || r.left<-.5 || el.scrollWidth>el.clientWidth+1)problems.push(el.id||el.className);
      }
      const b=document.querySelector('#count').getBoundingClientRect();
      const t=document.querySelector('#playlist').getBoundingClientRect();
      const panel=document.querySelector('#count').parentElement.getBoundingClientRect();
      if(t.right>b.left+.1 || b.right>panel.right+1)problems.push('overlap');
      return [...new Set(problems)];
    });
    assert.deepEqual(issues,[],width+'x'+height+' '+issues);
  }
  console.log('PASS queue count, labels and duration fit all 12 layouts');
  console.log('PASS 64px controls, 22px text, hit targets and bounds at 8 physical sizes');
}
async function verifyNewControls(){
  await resize(2536,696);
  await page.reload();
  await q('.albumTile').first().waitFor();
  await change({idle:false,lyrics:'timed'});
  await q('.line.current').waitFor();
  const centered=()=>q('.line.current').evaluate(el=>{
    const rect=el.getBoundingClientRect(),box=el.parentElement.getBoundingClientRect();
    return Math.abs(rect.y+rect.height/2-box.y-box.height/2)<3;
  });
  await tap('#expandLyrics');
  await shot('xl-large');
  assert.ok(await centered());
  assert.ok(await q('.line.current').evaluate(el=>parseFloat(getComputedStyle(el).fontSize)>=60));
  assert.ok(await q('.play').isVisible());
  assert.ok(await q('#library').isHidden());
  await q('#lines').evaluate(el=>{
    el.dispatchEvent(new WheelEvent('wheel',{deltaY:300}));
    el.scrollTop=120;
  });
  await q('#followLine').waitFor();
  assert.ok(!await centered());
  await tap('#followLine');
  assert.ok(await centered());
  assert.deepEqual(await fixture('commands'),[]);
  await change({lyrics:'timed-2'});
  await page.waitForFunction(()=>window.sample.calls.length>=2);
  await q('.line.current').waitFor();
  assert.equal(await q('#expandLyrics').getAttribute('aria-pressed'),'true');
  await tap('#expandLyrics');
  await q('#library').waitFor();
  assert.ok(await centered());
  await change({lyrics:'plain'});
  await q('.plain').waitFor();
  await tap('#expandLyrics');
  assert.ok(await q('.plain').evaluate(el=>parseFloat(getComputedStyle(el).fontSize)>=48));
  assert.equal(await q('.lyricVersion').count(),0);
  await change({lyrics:'aliasPlain'});
  await q('.lyricSource').waitFor();
  assert.match(await q('.lyricVersion').innerText(),/다른 버전일 수 있어요 · 박자 없음/);
  assert.equal(await q('.lyricSource').innerText(),'Through the Night (밤편지) · IU (아이유)');
  assert.equal(await q('#lines .line').count(),0);
  await tap('#expandLyrics');
  await shot('xl-alternate');
  const scroll=await q('#lines').evaluate(el=>{el.scrollTop=174;return el.scrollTop;});
  assert.ok(scroll>0);
  await page.waitForTimeout(5250);
  assert.equal(await q('#lines').evaluate(el=>el.scrollTop),scroll);
  assert.ok(await q('#followLine').isHidden());
  for(const [w,h] of [[2536,696],[1688,696],[840,696],[840,344],[696,416],[696,840],[696,1688],[696,2536],
    [316,129],[316,262],[633,262],[956,262]]){
    await resize(w,h);
    if(!await q('.lyrics').isVisible())await tap('#words');
    await q('.lyricSource').waitFor();
    assert.ok(await q('#lines').evaluate(el=>{
      el.scrollTop=0;
      const box=el.getBoundingClientRect(),note=el.querySelector('.lyricVersion').getBoundingClientRect();
      return el.scrollWidth<=el.clientWidth+1 && note.top>=box.top-1 && note.bottom<=box.bottom+1;
    }),w+'x'+h+' alternate version label');
  }
  await resize(2536,696);
  console.log('PASS alternate version label and source in 12 sizes, no highlight or automatic recenter');
  await tap('#list');
  assert.ok(await q('#library').isVisible());
  await tap('#words');
  await change({lyrics:'timed'});
  await q('.line.current').waitFor();
  assert.equal(await q('.lyricVersion').count(),0);

  const key=async label=>q('#localKeys').getByRole('button',{name:label,exact:true}).tap();
  const type=async letters=>{for(const ch of letters)await key(ch);};
  const reads=(await fixture('requests')).length;
  await tap('#albumSearch');
  await type('ㅊㄱㄱ');
  assert.equal(await q('.localHit strong').innerText(),'출근길');
  await shot('xl-find');
  await key('결과 보기');
  assert.equal(await q('.albumTile').count(),1);
  assert.equal(await q('.albumTile strong').innerText(),'출근길');
  assert.equal((await fixture('requests')).length,reads);
  await tap('.albumTile');
  await q('.trackRow').first().waitFor();
  const count=(await fixture('requests')).length;
  await tap('#findTrack');
  await type('ㄷㅏㄹㅇㅣ');
  assert.equal(await q('#localQuery').inputValue(),'달이');
  await key('⌫');
  await tap('#resetQuery');
  await type('ㄷㅇ');
  await shot('xl-find-track');
  assert.equal(await q('.localHit strong').innerText(),'달이 머문 자리');
  await key('결과 보기');
  assert.equal(await q('.trackNumber').innerText(),'02');
  await shot('xl-filtered');
  await tap('#findTrack');
  await q('#localQuery').fill('모래 시계');
  await q('#localQuery').press('Enter');
  assert.equal(await q('.trackRow').count(),6);
  await tap('#findTrack');
  await tap('#resetQuery');
  await key('ABC');await key('q');await key('123');await key('3');
  assert.equal(await q('#localQuery').inputValue(),'q3');
  await key('결과 보기');
  await q('#shelfBody .note button').waitFor();
  await tap('#resetTrack');
  assert.equal(await q('.trackRow').count(),6);
  assert.equal((await fixture('requests')).length,count);
  assert.deepEqual(await fixture('surfaces'),[]);
  await tap('#findTrack');
  await q('#localQuery').fill('달이');
  await tap('.localHit');
  await page.waitForFunction(()=>window.sample.requests.some(row=>row.action==='play'));
  assert.deepEqual((await fixture('requests')).filter(row=>row.action==='play').map(row=>row.song),['1']);
  await q('#preparing').waitFor({state:'hidden'});
  await q('.trackRow[aria-current=true]').waitFor();
  await tap('#albumBack');
  assert.equal(await q('#albumSearch').inputValue(),'ㅊㄱㄱ');
  await tap('#albumSearch');await tap('#resetQuery');await key('결과 보기');
  await q('.albumCard[data-list=LM]').waitFor();
  await tap('.albumCard[data-list=PLexample0] .albumTile');
  await q('.trackRow').first().waitFor();

  // The real site numbers rows by their current positions. A song inserted
  // above a pending tap must not change which recording gets the play request.
  const scroller=q('.trackRows');
  const row=q('.trackRow').filter({hasText:'유리 정원'});
  await scroller.evaluate(el=>{el.scrollTop=el.scrollHeight;});
  await page.waitForTimeout(200);
  const top=(await row.boundingBox()).y;
  await tap('.editPlaylist');
  await change({displayed:true});
  await page.waitForFunction(()=>window.sample.seen===true);
  await change({displayed:false,edit:'insert',block:true});
  await page.waitForFunction(()=>!!window.sample.release);
  assert.ok(await row.isVisible());
  await row.tap();
  assert.equal((await fixture('requests')).filter(r=>r.action==='play').length,1);
  await page.evaluate(()=>window.sample.release());
  await page.waitForFunction(()=>window.sample.requests.filter(row=>row.action==='play').length===2);
  assert.equal((await fixture('requests')).filter(r=>r.action==='play').at(-1).song,'3');
  await q('#preparing').waitFor({state:'hidden'});
  assert.ok(Math.abs((await row.boundingBox()).y-top)<2,'preserve viewport after insertion');
  assert.equal(await q('.trackRow').count(),7);
  await change({displayed:true});
  await page.waitForFunction(()=>window.sample.seen===true);
  await change({displayed:false,edit:'remove',block:true});
  await page.waitForFunction(()=>!!window.sample.release);
  await row.tap();
  await page.evaluate(()=>window.sample.release());
  await q('#toast').filter({hasText:'목록이 바뀌었어요'}).waitFor();
  assert.equal((await fixture('requests')).filter(r=>r.action==='play').length,2);
  assert.equal(await row.count(),0);
  await tap('#findTrack');await q('#localQuery').fill('임시');
  await change({account:'b',lyrics:'off'});
  await q('#shelfFinder').waitFor({state:'hidden'});
  assert.equal(await q('#localQuery').inputValue(),'');
  assert.equal(await q('.localHit').count(),0);
  assert.ok(await q('#toast').isHidden());
  await change({idle:true,attention:true});
  await q('#checkMusic').waitFor();
  await shot('xl-check');
  await tap('#playHelp');
  assert.equal((await fixture('surfaces')).at(-1).view,'music');
  await change({attention:false});
  await q('#checkMusic').waitFor({state:'hidden'});
  await q('.albumTile').first().waitFor();

  // The large layouts use a panel and S uses the full display for four key rows.
  await tap('.albumCard[data-list=PLexample0] .albumTile');
  await q('.trackRow').first().waitFor();
  await tap('#findTrack');
  const sizes=[[2536,696],[1688,696],[840,696],[840,344],[696,416],[696,840],[696,1688],[696,2536],
    [316,129],[316,262],[633,262],[956,262]];
  for(const [width,height] of sizes){
    await resize(width,height);
    const issues=await q('#shelfFinder').evaluate(panel=>{
      const rem=parseFloat(getComputedStyle(document.documentElement).fontSize);
      return [...panel.querySelectorAll('button,input')].filter(el=>{
        const r=el.getBoundingClientRect();
        return r.width && (Math.min(r.width,r.height)<rem*6.39 || r.left<-.5 || r.top<-.5 ||
          r.bottom>innerHeight+.5 || r.right>innerWidth+.5 ||
          !el.contains(document.elementFromPoint(r.x+r.width/2,r.y+r.height/2)));
      }).map(el=>el.id||el.innerText);
    });
    assert.deepEqual(issues,[],width+'x'+height+' '+issues);
    if(width===840 && height===344)await shot('s-keyboard');
  }
  await tap('#cancelFinder');
  await resize(2536,696);
  await change({idle:false});
  await q('#player:not(.idle)').waitFor();
  await tap('#findTrack');
  await q('#localQuery').fill('모래 시계');
  await tap('#localKeys .go');
  await q('#resetTrack').waitFor();
  for(const [width,height] of sizes){
    await resize(width,height);
    const issues=await q('.shelfHead').evaluate(head=>{
      // Stress both playlist and album headers with long strings at the same viewport.
      const title=head.querySelector('#shelfTitle'),saved=head.querySelector('#onlySaved');
      const rem=parseFloat(getComputedStyle(document.documentElement).fontSize),bounds=head.getBoundingClientRect();
      const problems=[];
      title.textContent='좋아요 표시한 음악에 다시 추가한 저녁의 플레이리스트';
      head.querySelector('#findTrack span').textContent='테스트로 입력한 매우 긴 가수의 제목';
      head.querySelector('#shelfCount').textContent='120 / 1230곡';
      for(const album of [false,true]){
        saved.hidden=!album;
        if(title.getBoundingClientRect().width<9*rem)problems.push('title');
        for(const el of head.querySelectorAll('button')){
          const r=el.getBoundingClientRect();
          if(r.width && (r.x<bounds.x-1 || r.right>bounds.right+1 || !el.contains(document.elementFromPoint(r.x+r.width/2,r.y+r.height/2))))problems.push(el.id);
        }
      }
      return problems;
    });
    assert.deepEqual(issues,[],width+'x'+height+' '+issues);
  }
  console.log('PASS large lyrics and return, Korean initials, keyboard and IME, local-only search, insertion/removal during return, account reset, unresponsive tab, keyboard and long headers at 12 sizes');
}
try{
  await page.goto(file);
  await q('.albumTile').first().waitFor();
  await shot('xl-idle');
  await change({recent:'PLexample0'});
  await q('#resumeList').filter({hasText:'출근길 이어 듣기'}).waitFor();
  await shot('xl-resume');
  await q('#resumeList').click();
  await q('#player:not(.idle)').waitFor();
  assert.deepEqual((await fixture('requests')).filter(r=>r.action==='startList').map(r=>r.album),['PLexample0']);
  await page.reload();await q('.albumTile').first().waitFor();
  await change({attention:true,recovery:'pending'});
  await q('#reconnecting').waitFor();
  assert.ok(!await q('#playHelp').isVisible());
  await change({recovery:''});
  await q('#playHelp').waitFor();
  await change({attention:false});
  await q('#playHelp').waitFor({state:'hidden'});
  const card=q('#recoveryCard');
  await change({recovery:'legacy'});
  await q('#playHelp').filter({hasText:'연결 방법 보기'}).click();
  await card.waitFor();
  assert.equal(await card.locator('strong').innerText(),'Chrome을 완전히 닫았다가 다시 열어 주세요');
  await page.waitForTimeout(9350);
  assert.ok(await card.isVisible());
  await shot('xl-reconnect');
  await change({recovery:''});
  await card.waitFor({state:'hidden'});
  await change({recovery:'unreturned'});
  await card.waitFor();
  assert.match(await card.locator('span').innerText(),/다시 연결되지/);
  assert.match(await card.locator('strong').innerText(),/Edge Music 확장이 켜져/);
  assert.ok(!await q('#playHelp').isVisible());
  for(const [w,h] of [[840,344],[696,416],[696,840],[1688,696],[2536,696]]){
    await resize(w,h);
    assert.ok(await card.evaluate(el=>{
      const b=el.getBoundingClientRect();
      return b.left>=0 && b.top>=0 && b.bottom<=innerHeight && b.right<=innerWidth && el.scrollWidth<=el.clientWidth;
    }),w+'x'+h);
  }
  await change({recovery:''});
  await card.waitFor({state:'hidden'});
  console.log('PASS connection card stays pinned past 9s, opens automatically on missing worker, clears on reconnect');
  assert.equal(await q('.lyrics').isVisible(),false);
  assert.equal(await q('.albumTile strong').first().textContent(),'좋아요 표시한 음악');
  assert.equal(await q('#viewLists').getAttribute('aria-pressed'),'true');
  await change({idle:false});
  await q('.lyricsConsent').waitFor();
  assert.match(await q('.lyricsConsent').innerText(),/곡 제목, 가수, 앨범 이름과 곡 길이/);
  await shot('xl-off');
  assert.equal((await fixture('calls')).length,0);
  assert.equal(await q('#words').getAttribute('aria-pressed'),'true');
  assert.equal(await q('.albumCard[aria-current=true] .playingBadge').innerText(),'재생 중');
  await change({lyrics:'timed',pending:true});
  await q('#lines[aria-busy=true]').waitFor();
  assert.equal((await fixture('calls')).length,0);
  await change({pending:false});
  await q('.line.current').waitFor();
  assert.equal(await q('#disable').innerText(),'가사 끄기');
  assert.ok((await q('#disable').boundingBox()).height>=48);
  await shot('xl-lyrics');
  assert.ok(await q('.line.current').evaluate(el=>parseFloat(getComputedStyle(el).fontSize)>=40));
  await tap('.line.current');
  assert.deepEqual(await fixture('commands'),[]);
  await change({lyrics:'missing'});
  await q('.openLyrics').waitFor();
  await shot('xl-missing');
  await tap('.openLyrics');
  await tap('#lines .note button');
  assert.equal((await fixture('calls')).at(-1).retry,true);
  await change({lyrics:'plain'});
  await q('.plain').waitFor();
  assert.ok(await q('#lines').evaluate(el=>el.scrollHeight>el.clientHeight));
  await change({lyrics:'error'});
  await q('.openLyrics').waitFor();
  await change({lyrics:'timed'});
  await q('.line.current').waitFor();
  await tap('#list');
  await q('#items .item').first().waitFor();
  assert.ok(await q('#listenTabs #playlist').isVisible());
  assert.ok(!await q('.queue .sectionTitle').isVisible());
  assert.equal(await q('#listenTabs [aria-pressed=true]').count(),1);
  await shot('xl-next');
  await change({longQueue:true});
  await q('#count').filter({hasText:'20곡 · 전체 145곡'}).waitFor();
  const qrows=q('#items .item');
  assert.equal(await qrows.count(),20);
  assert.equal(await qrows.nth(0).locator('img,time').count(),0);
  assert.equal(await qrows.nth(1).locator('time').innerText(),'3:09');
  assert.ok((await qrows.nth(0).boundingBox()).height<(await qrows.nth(1).boundingBox()).height);
  await tap('#playlist');
  assert.equal(await q('#count').innerText(),'30곡 · 전체 155곡');
  const playing=q('.item[aria-current=true]');
  assert.ok(await playing.evaluate(row=>{
    const b=row.getBoundingClientRect(),box=row.parentElement.getBoundingClientRect();
    return b.top>=box.top && b.bottom<=box.bottom;
  }));
  assert.ok(await playing.isDisabled());
  assert.equal(await playing.locator('.queueNow').count(),1);
  await shot('xl-queue');
  await change({longQueue:false});
  await q('#count').filter({hasText:'6곡'}).waitFor();
  assert.equal(await q('#playlist').getAttribute('aria-pressed'),'true');
  assert.equal(await q('#listenTabs [aria-pressed=true]').count(),1);
  await tap('#list');
  assert.equal(await q('#list').getAttribute('aria-pressed'),'true');
  assert.equal(await q('#playlist').getAttribute('aria-pressed'),'false');
  await tap('#words');
  await tap('.albumCard[data-list=LM] .albumTile');
  await q('.trackRow[aria-current=true]').waitFor();
  await tap('#albumBack');
  await tap('.albumCard[data-list=PLexample0] .playAll');
  await q('.albumCard[data-list=PLexample0][aria-current=true]').waitFor();
  await page.waitForTimeout(2700);
  await tap('.albumCard[data-list=PLexample0] .albumTile');
  await q('.trackRow[aria-current=true] .playingBadge').waitFor();
  await shot('xl-tracks');
  await tap('.editPlaylist');
  await tap('#albumBack');
  await tap('#openSearch');
  await tap('#launchMusic');
  assert.deepEqual(await fixture('surfaces'),[{view:'music'},{view:'playlist',album:'PLexample0',title:'출근길'},{view:'search'},{view:'music'}]);
  await tap('#moreNow');
  const menu=await q('#dialogBody button').allTextContents();
  assert.equal(menu[0],'YouTube Music에서 이 곡 보기');
  assert.equal(menu.includes('가사') || menu.includes('다음 곡'),false);
  await tap('#dialogBody button');
  await page.waitForFunction(()=>window.sample.surfaces.length===5);
  assert.deepEqual((await fixture('surfaces')).at(-1),{view:'music'});
  await tap('#openHome');
  await q('#again .pick').first().waitFor();
  await tap('#viewRecords');
  await q('#viewRecords[aria-pressed=true]').waitFor();
  await change({idle:true});
  await q('#player.idle').waitFor();
  assert.equal(await q('.lyrics').isVisible(),false);
  await change({idle:false});
  await q('.line.current').waitFor();
  await change({account:'b',lyrics:'off'});
  await q('#viewLists[aria-pressed=true]').waitFor();
  await q('.lyricsConsent').waitFor();
  assert.equal(await q('.line.current').count(),0);
  await tap('#viewRecords');
  await q('#viewRecords[aria-pressed=true]').waitFor();
  await page.reload();
  await q('#viewLists[aria-pressed=true]').waitFor();
  await change({idle:false,lyrics:'timed'});
  await q('.line.current').waitFor();
  for (const [name,w,h] of [['l',1688,696],['m',840,696],['s',840,344]]){
    await resize(w,h);
    await tap('#words');
    await q('.lyrics').waitFor();
    await shot(name+'-lyrics');
    await tap('#openAlbums');
    await q('.albumTile').first().waitFor();
    await shot(name+'-lists');
    assert.equal(await q('#viewLists').getAttribute('aria-pressed'),'true');
    await tap('#closeAlbums');
  }
  await verifyNewControls();
  await verifyPhysicalSizes();
  assert.deepEqual(errors,[]);
  console.log('PASS XL idle, default lists, opt-out, pending, timed, missing, plain, retry, no lyric seek, queue, one-tap start, current list/track, search, edit, 22 captures');
} finally {
  if(errors.length)console.log(errors.slice(0,3));
  await browser.close();
}
