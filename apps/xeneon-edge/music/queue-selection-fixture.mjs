// An offline headless player and the installed widget code in independent
// windows. Minimize just the disposable player, leaving the widget usable.
import assert from 'node:assert/strict';

export async function queueSelection({page,browser,state,post,until,chromium,api,widgetURL,before}){
  const cdp=await browser.newCDPSession(page);
  const {windowId}=await cdp.send('Browser.getWindowForTarget');
  const windowState=async minimized=>{
    await cdp.send('Browser.setWindowBounds',{windowId,bounds:{windowState:minimized?'minimized':'normal'}});
    if(!minimized)await page.bringToFront();
    await until(async()=>await page.evaluate(()=>document.hidden)===minimized,'player visibility');
  };
  await page.bringToFront();
  await page.click('#play-pause-button');
  const repeats=process.argv.includes('--repeat-queue');
  const redraw=process.argv.includes('--redraw');
  await page.evaluate(({repeats,redraw})=>{
    history.replaceState({},'','/search?q=fixture');
    const bar=document.querySelector('ytmusic-player-bar');
    const v=document.querySelector('video');
    document.querySelector('ytmusic-player-queue-item').remove();
    const panel=document.createElement('section');
    panel.id='panel';panel.hidden=true;
    document.body.append(panel);
    const queue=document.createElement('ytmusic-player-queue');
    panel.append(queue);
    const stats=window.queueStats={clicks:[],forbidden:0,ignore:false,delay:0};
    function row(number,title,artist,video){
      const el=document.createElement('ytmusic-player-queue-item');
      el.dataset.index=number;
      const titleTag=video?'a':'yt-formatted-string';
      el.innerHTML='<ytmusic-like-button-renderer><button>좋아요</button></ytmusic-like-button-renderer>'+
        '<'+titleTag+' class="song-title">'+title+'</'+titleTag+'><span class="byline">'+artist+'</span>'+
        '<span class="duration">4:22</span><ytmusic-menu-renderer><button>작업 메뉴</button></ytmusic-menu-renderer>';
      if(video)el.querySelector('a').href='/watch?v='+video;
      if(redraw)el.querySelector('.duration').textContent='3:19';
      if(number===5)el.setAttribute('selected','');
      el.addEventListener('click',event=>{
        if(event.target.closest('ytmusic-menu-renderer,ytmusic-like-button-renderer') || el.parentElement!==queue){
          stats.forbidden++;return;
        }
        stats.clicks.push(number);
        if(stats.ignore)return;
        const select=()=>{
          queue.querySelector('[selected]')?.removeAttribute('selected');
          el.setAttribute('selected','');
          if(redraw){
            // The click was valid. Re-render the rows only after dispatch.
            for(const old of [...queue.children]){
              if(old.hidden)continue;
              const n=Number(old.dataset.index);
              const next=row(n,old.querySelector('.song-title').textContent,old.querySelector('.byline').textContent);
              next.toggleAttribute('selected',n===number);
              old.replaceWith(next);
            }
          }
          bar.querySelector('.title').textContent=title;
          bar.querySelector('.byline').textContent=artist;
          v.currentTime=0;
          if(v.paused)v.play().catch(()=>{});
        };
        if(stats.delay)setTimeout(select,stats.delay);else select();
      });
      return el;
    }
    const names={5:['Monologue','테이'],6:['밤 하늘의 별을(2020)','경서']};
    // Same positions and multiplicities as the 20 observed upcoming rows.
    // Deliberately omit video links, titles/artist labels are synthetic.
    const pattern=[1,2,3,4,5,6,7,8,1,1,2,3,4,5,6,7,7,9,10,11];
    for(let n=0;n<99;n++){
      if(repeats && n>=6 && n<26){
        const group=pattern[n-6];
        queue.append(row(n,'반복 곡 '+group,'예시 '+group));
        continue;
      }
      const [title,artist]=names[n]||['가상 곡 '+n,'가수 '+n];
      queue.append(row(n,title,artist,n===8?'abcdefghijk':null));
    }
    const stale=document.createElement('ytmusic-player-queue');
    const old=row(200,'밤 하늘의 별을(2020)','경서');
    old.setAttribute('play-button-state','playing');stale.append(old);panel.prepend(stale);
    const hidden=row(201,'밤 하늘의 별을(2020)','경서');
    hidden.hidden=true;queue.prepend(hidden);
    window.prependSong=()=>queue.prepend(row(202,'앞에 들어온 곡','검증'));
    // Keep the initial 99 entries identical for the old and new readers.
    window.addUnsafeCases=()=>{
      queue.append(row(203,'가상 곡 9','가수 9'));
      const blocked=queue.querySelector('[data-index="13"]');
      blocked.insertAdjacentHTML('afterbegin','<ytmusic-play-button-renderer disabled></ytmusic-play-button-renderer>');
      const wrong=queue.querySelector('[data-index="14"]');
      wrong.insertAdjacentHTML('beforeend','<a href="https://example.invalid/watch?v=foreign0001">외부</a>');
    };
    bar.querySelector('.title').textContent='Monologue';
    bar.querySelector('.byline').textContent='테이';
  },{repeats,redraw});
  const stats=()=>page.evaluate(()=>window.queueStats);
  const sample=async()=> (await state()).state;
  await windowState(true);
  await until(async()=>{const s=await state();return !s.diagnostics.page?.visible && s.state?.id==='Monologue|테이' && s.state.playing;},'repro state');
  const first=await sample();
  assert.equal(first.queueTotal,99);assert.equal(first.upcomingTotal,93);
  assert.equal(first.queue.length,20);assert.equal(first.history.length,6);
  assert.equal(await page.evaluate(()=>document.querySelector('[selected]').getBoundingClientRect().width),0);
  const send=(s,item)=>post('command',{id:s.id,action:'queue',value:item.id});
  if(repeats && process.argv.includes('--blocked-repeats')){
    assert.equal(first.queue.filter(i=>i.disabled).length,16);
    assert.equal((await send(first,first.queue[0])).error,'disabled');
    assert.deepEqual((await stats()).clicks,[]);
    console.log('REPRO 16 of 20 upcoming rows disabled, first selection blocked before click');
    return;
  }
  if(before){
    assert.equal(first.queue[0].id,'row-6-밤 하늘의 별을(2020)-경서');
    const result=await send(first,first.queue[0]);
    assert.equal(result.error,'rejected');
    assert.deepEqual((await stats()).clicks,[]);
    console.log('REPRO hidden player with 99 items,', (await state()).workerVersion,'rejected before dispatch, zero clicks');
    return;
  }
  const ui=await chromium.launch({headless:true,executablePath:process.env.EDGE_TEST_CHROMIUM});
  try{
    const widget=await ui.newPage({viewport:{width:2536,height:696},reducedMotion:'reduce'});
    const errors=[],routes=[];
    await widget.route(api+'/surface',async route=>{
      routes.push(route.request().postDataJSON());
      await route.fulfill({headers:{'access-control-allow-origin':'*'},json:{ok:true}});
    });
    widget.on('pageerror',e=>errors.push(e.message));
    await widget.route(/^https?:/,r=>r.request().url().startsWith(api+'/')?r.fallback():r.abort());
    widget.setDefaultTimeout(7000);
    await widget.goto(widgetURL);
    const row=title=>widget.locator('#items .item').filter({hasText:title}).first();
    await widget.locator('#list').click();
    const choose=async(title,n)=>{
      const start=Date.now();
      await row(title).click();
      await until(async()=>{const s=await sample();return s?.title===title && s.playing &&
        s.history.some(i=>i.current && i.title===title);},'verified selection '+n,7000);
      await until(async()=> (await state()).diagnostics.queue==='ok' && !await widget.locator('#items [aria-busy=true]').count(),'widget result');
      assert.equal((await stats()).clicks.at(-1),n);
      assert.equal(await widget.locator('#playHelp').isVisible(),false);
      console.log('PASS one tap',n,'in',Date.now()-start,'ms');
    };
    if(repeats){
      assert.equal(first.queue.filter(i=>i.disabled).length,0);
      assert.equal(first.queue.filter(i=>i.repeated).length,16);
      assert.equal(new Set(first.queue.map(i=>i.id)).size,20);
      const firstId=first.queue[0].id,thirdId=first.queue[9].id;
      if(redraw){
        const beforeFix=process.argv.includes('--before-redraw');
        const verify=async(s,item,index,direction)=>{
          const started=Date.now();
          const response=await send(s,item);
          const after=await sample();
          const current=after.history.find(i=>i.current);
          assert.equal(current.title,item.title);
          assert.notEqual(current.id,item.id);
          assert.equal(after.queueTotal-after.upcomingTotal-1,index);
          assert.equal(after.playing,true);
          const report=(await state()).diagnostics;
          assert.equal(report.queueRecent.at(-1).direction,direction);
          if(beforeFix)assert.equal(response.error,'unconfirmed');
          else{
            assert.equal(response.ok,true);
            assert.equal(report.queueProof,'sequence');
            assert.doesNotMatch(JSON.stringify(report),/반복|예시|row-/);
          }
          console.log(beforeFix?'REPRO':'PASS','redrawn after click',direction,index,report.queue,Date.now()-started,'ms');
          return after;
        };
        const third=await verify(first,first.queue[9],15,'upcoming');
        const previous=await verify(third,third.history[0],6,'past');
        await windowState(false);
        await verify(previous,previous.queue[7],14,'upcoming');
        assert.deepEqual((await stats()).clicks,[15,6,14]);
        assert.equal((await stats()).forbidden,0);
        assert.equal(await page.evaluate(()=>window.stats.unload),0);
        assert.deepEqual(errors,[]);
        return;
      }
      const pick=async(index,id,number)=>{
        await widget.locator('#items .item').nth(index).click();
        await until(async()=>{const s=await sample();return s.playing && s.history.some(i=>i.current && i.id===id);},'correct occurrence');
        await until(async()=> (await state()).diagnostics.queue==='ok' && !await widget.locator('#items [aria-busy=true]').count(),'selection confirmation');
        assert.equal((await stats()).clicks.at(-1),number);
        assert.equal(await widget.locator('#playHelp').isVisible(),false);
      };
      await pick(9,thirdId,15);
      await widget.locator('#playlist').click();
      await until(()=>widget.locator('#items .item').first().isEnabled(),'past duplicate');
      await pick(0,firstId,6);
      const prev=await sample(),second=prev.queue[7];
      assert.equal(second.title,'반복 곡 1');
      await page.evaluate(()=>{
        const a=document.querySelector('[data-index="14"]'),b=document.querySelector('[data-index="15"]');
        a.before(b);
      });
      await until(async()=>(await sample()).queue[7]?.id===thirdId,'identical rows swapped');
      assert.ok((await send(prev,second)).ok);
      assert.equal((await stats()).clicks.at(-1),14);
      const old=await sample(),removed=old.queue[0];
      assert.equal(removed.repeated,true);
      await page.evaluate(()=>{
        const a=document.querySelector('[data-index="16"]');
        a.replaceWith(a.cloneNode(true));
      });
      await until(async()=>(await sample()).queue[0].id!==removed.id,'duplicate node replaced');
      assert.equal((await send(old,removed)).error,'disabled');
      const log=(await state()).diagnostics.queueRecent;
      assert.deepEqual(log.map(e=>[e.direction,e.result,e.repeated]),[['upcoming','ok',true],['past','ok',true],['upcoming','ok',true]]);
      assert.doesNotMatch(JSON.stringify(log),/반복|예시|row-/);
      assert.deepEqual((await stats()).clicks,[15,6,14]);
      assert.equal((await stats()).forbidden,0);
      assert.equal(await page.evaluate(()=>window.stats.unload),0);
      assert.deepEqual(errors,[]);
      console.log('PASS all 20 enabled, 16 repeated, exact third occurrence, same song in history, reordered and replaced nodes, no wrong clicks');
      return;
    }
    await choose('밤 하늘의 별을(2020)',6);
    await widget.locator('#playlist').click();
    assert.equal(await row('밤 하늘의 별을(2020)').getAttribute('aria-current'),'true');
    await choose('Monologue',5);
    await windowState(false);
    for(const [kind,n] of [['display',6],['aria',5],['visible',8],['container',5],['inert',6],['visible',5]]){
      await page.evaluate(kind=>{
        const p=document.querySelector('#panel');
        p.hidden=false;p.inert=kind==='inert';
        p.style.display=kind==='display'?'none':'';
        p.setAttribute('aria-hidden',String(kind==='aria'));
        p.querySelector('ytmusic-player-queue:last-child').hidden=kind==='container';
      },kind);
      await choose(n===5?'Monologue':n===6?'밤 하늘의 별을(2020)':'가상 곡 8',n);
    }
    await page.evaluate(()=>{
      document.querySelector('ytmusic-player-queue:last-child').hidden=false;
    });
    await until(async()=>(await sample()).queueTotal===99,'restore');
    const previous=await sample(),target=previous.queue.find(i=>i.title==='가상 곡 7');
    await page.evaluate(()=>window.prependSong());
    await until(async()=>(await sample()).queueTotal===100,'reordered');
    const after=await sample();
    assert.equal(after.queue.find(i=>i.title===target.title).id,target.id);
    assert.equal((await send(previous,target)).ok,true);
    assert.equal((await stats()).clicks.at(-1),7);
    await page.evaluate(()=>window.addUnsafeCases());
    await until(async()=>(await sample()).queueTotal===101,'duplicate');
    await until(()=>row('가상 곡 13').isDisabled(),'unsafe rows disabled');
    assert.ok(await row('가상 곡 9').isEnabled());
    assert.equal((await send(await sample(),(await sample()).queue.find(i=>i.title==='가상 곡 13'))).error,'disabled');
    for(const id of [13,14]){
      const unavailable=row('가상 곡 '+id);
      assert.ok(await unavailable.isDisabled());
      assert.match(await unavailable.innerText(),/YouTube Music에서 직접 선택/);
    }
    await page.evaluate(()=>{window.queueStats.delay=1250;});
    const request=await sample();
    const start=Date.now();
    assert.ok((await send(request,request.queue.find(i=>i.title==='가상 곡 10'))).ok);
    assert.ok(Date.now()-start>=1200,'dispatch alone was mistaken for confirmation');
    await until(async()=>await row('가상 곡 10').getAttribute('aria-current')==='true','widget receives selection made directly through the bridge');
    await page.evaluate(()=>{window.queueStats.ignore=true;window.queueStats.delay=0;});
    await row('가상 곡 11').click();
    await widget.locator('#items [aria-busy=true]').waitFor();
    await until(async()=> (await state()).diagnostics.queue==='unconfirmed','ignored selection was not confirmed',9000);
    await widget.locator('#playHelp').filter({hasText:'대기열'}).waitFor();
    assert.equal((await state()).diagnostics.queue,'unconfirmed');
    assert.equal((await sample()).title,'가상 곡 10');
    assert.deepEqual((await stats()).clicks,[6,5,6,5,8,5,6,5,7,10,11]);
    await widget.locator('#playHelp').click();
    await until(()=>routes.length===1,'one touch opens music');
    assert.deepEqual(routes,[{view:'music'}]);
    assert.equal((await stats()).forbidden,0);
    assert.equal(await page.evaluate(()=>window.stats.unload),0);
    assert.deepEqual(errors,[]);
    console.log('PASS no-ID reorder, unsafe row lockout, delayed selection, ignored click with touch help, 0 retries/forbidden clicks/unloads');
  }finally{await ui.close();}
}
