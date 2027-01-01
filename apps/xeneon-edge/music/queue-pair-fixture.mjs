// Review 30. Preserve the observed positions, not the user's titles, IDs
// or media. Only the loopback test server and an isolated muted tab are used.
import assert from 'node:assert/strict';
import {setTimeout as wait} from 'node:timers/promises';

export async function queuePair({page,browser,state,post,until,chromium,api,widgetURL,baseline,lateClock=false}){
  const cdp=await browser.newCDPSession(page);
  const {windowId}=await cdp.send('Browser.getWindowForTarget');
  await page.bringToFront();
  await page.click('#play-pause-button');
  await page.evaluate(async delayClock=>{
    const bar=document.querySelector('ytmusic-player-bar'),media=document.querySelector('video');
    media.pause();
    // The loopback WAV endpoint serves the full response, not byte
    // ranges. A local Blob makes the paused 19s starting seek available.
    const loaded=new Promise(resolve=>media.addEventListener('loadedmetadata',resolve,{once:true}));
    media.src=URL.createObjectURL(await (await fetch('/sound')).blob());
    await loaded;
    media.currentTime=19;
    document.querySelector('ytmusic-player-queue-item').remove();
    const panel=document.createElement('section'),queue=document.createElement('ytmusic-player-queue');
    panel.hidden=true;
    panel.append(queue);
    document.body.append(panel);
    const stats=window.pairStats={clicks:[],wrong:0};
    // 30..34 also occur elsewhere. 35 and 36 are indistinguishable
    // recordings. The other visible tracks have unique metadata.
    const track=n=>n>=30 && n<=34?n-20:n===36?35:n;
    function render(index){
      const rows=Array.from({length:99},(_,n)=>{
        const row=document.createElement('ytmusic-player-queue-item');
        row.innerHTML='<yt-formatted-string class="song-title"></yt-formatted-string><span class="byline"></span>'+
          '<span class="duration">3:19</span><ytmusic-menu-renderer><button>menu</button></ytmusic-menu-renderer>';
        row.querySelector('.song-title').textContent='Song '+track(n);
        row.querySelector('.byline').textContent='Artist '+track(n);
        row.toggleAttribute('selected',n===index);
        row.onclick=e=>{
          if(!e.target.matches('.song-title') || !row.isConnected){stats.wrong++;return;}
          stats.clicks.push(n);
          setTimeout(()=>{
            render(n);
            // The new selection and labels can precede both the duration
            // and playback, even on a jump between identical recordings.
            if(delayClock && (n===35 || n===36)){
              media.pause();
              media.currentTime=0;
              const slider=bar.querySelector('#progress-bar');
              slider.setAttribute('aria-valuenow','0');
              slider.setAttribute('aria-valuemax','0');
              window.releaseClock=()=>{
                delete window.releaseClock;
                slider.setAttribute('aria-valuemax','199');
                return media.play();
              };
              return;
            }
            media.currentTime=0;
            if(media.paused)void media.play();
          },500);
        };
        return row;
      });
      queue.replaceChildren(...rows);
      bar.querySelector('.title').textContent='Song '+track(index);
      bar.querySelector('.byline').textContent='Artist '+track(index);
      history.replaceState({},'','/watch?v=fixture00'+track(index)+'&list=PLfixture12345');
    }
    render(39);
    window.invalidatePair=()=>render(39);
  },lateClock);
  await cdp.send('Browser.setWindowBounds',{windowId,bounds:{windowState:'minimized'}});
  await until(()=>page.evaluate(()=>document.hidden),'minimized document');
  const sample=async()=>(await state()).state;
  await until(async()=>{
    const s=await sample();
    return s?.upcomingTotal===59 && !s.playing && Math.abs(s.position-19)<1;
  },'paused 40th song');
  const initial=await sample();
  assert.equal(initial.queueTotal,99);
  assert.deepEqual(initial.history.map(x=>!!x.repeated),[true,true,true,true,true,true,true,false,false,false]);
  assert.equal(initial.history[5].title,initial.history[6].title);
  const ui=await chromium.launch({headless:true,executablePath:process.env.EDGE_TEST_CHROMIUM});
  try{
    const widget=await ui.newPage({hasTouch:true,viewport:{width:2536,height:696},reducedMotion:'reduce'});
    const errors=[],commands=[];
    widget.on('pageerror',e=>errors.push(e.message));
    await widget.route(/^https?:/,r=>{
      const req=r.request();
      if(!req.url().startsWith(api+'/'))return r.abort();
      if(req.method()==='POST' && req.url()===api+'/command')commands.push(req.postDataJSON().action);
      return r.continue();
    });
    widget.setDefaultTimeout(8500);
    await widget.goto(widgetURL);
    await widget.locator('#list').tap();
    await widget.locator('#playlist').tap();
    const items=widget.locator('#items .item');
    await until(async()=>await items.count()===30,'30 rendered tracks');
    await widget.evaluate(()=>{
      const help=document.querySelector('#playHelp');
      window.shownHelp=0;
      // Polling also sets hidden=true on an already hidden panel.
      // Count transitions to a visible message, not attribute writes.
      let hidden=help.hidden;
      new MutationObserver(()=>{
        if(hidden && !help.hidden)window.shownHelp++;
        hidden=help.hidden;
      }).observe(help,{attributes:true,attributeFilter:['hidden']});
    });
    // Leave enough time per tap to catch a spurious message at 5.9 s.
    const pick=async(index,target,remaining,repeated)=>{
      const count=commands.length;
      const old=await sample();
      const id=(repeated?old.history:old.queue)[index].id;
      const start=Date.now();
      await items.nth(index).tap();
      await items.nth(index).filter({hasText:'선택 중'}).waitFor();
      if(lateClock && repeated){
        await until(async()=>{
          const s=await sample();
          return s?.upcomingTotal===remaining && s.title===old.history[index].title &&
            !s.playing && s.duration===0 && s.position===0 && s.history.at(-1)?.current;
        },'new selected row before its clock',3500);
        const pending=await state();
        assert.equal(pending.diagnostics.queueRecent.length,count,'selection completed before actual playback');
        assert.equal(pending.recovery,'');
        assert.equal(pending.reloadNeeded,false);
        assert.equal(await widget.locator('#playHelp').isVisible(),false);
        await page.evaluate(()=>window.releaseClock());
        console.log('CHECK new marker with paused 0/0 at slot',target,'not treated as success or a lost tab');
      }
      await until(async()=>{
        const s=await sample();
        return s.playing && s.upcomingTotal===remaining && s.history.at(-1).current &&
          s.title===s.history.at(-1).title && s.artist===s.history.at(-1).artist &&
          !s.timingPending && s.position>0 && s.position<5;
      },'right slot, labels and restarted clock',5500);
      const reached=await sample();
      assert.equal(reached.queueTotal,99);
      assert.equal(reached.history.at(-1).id!==id,repeated);
      assert.equal(reached.title,'Song '+(target===36?35:target));
      await until(async()=> (await state()).diagnostics.queueRecent.length===count+1,'confirmation recorded',7500);
      await wait(Math.max(0,(lateClock?8200:6800)-(Date.now()-start)));
      const after=await state(),s=after.state,entry=after.diagnostics.queueRecent.at(-1);
      const warning=await widget.locator('#playHelp').isVisible();
      if(lateClock)assert.equal(await widget.locator('#toast').isVisible(),false);
      assert.equal(entry.direction,repeated?'past':'upcoming');
      assert.equal(entry.repeated,repeated);
      assert.equal(s.upcomingTotal,remaining);
      assert.ok(s.playing && s.position>reached.position);
      if(repeated){
        assert.equal(await items.nth(9).getAttribute('aria-current'),'true');
        assert.match(await items.nth(9).innerText(),/재생 중/);
      }
      assert.equal(await widget.locator('#items [aria-busy=true]').count(),0);
      assert.equal(await page.evaluate(()=>document.hidden),true);
      assert.equal(await page.evaluate(()=>window.pairStats.clicks.at(-1)),target);
      assert.equal(commands.length,count+1);
      console.log('upcoming',remaining,'result',entry.result,'proof',entry.proof||'-',entry.ms+'ms','help',warning);
      assert.equal(entry.result,baseline && repeated?'unconfirmed':'ok');
      assert.equal(warning,baseline && repeated);
      if(warning)assert.match(await widget.locator('#playHelp').innerText(),/대기열에서 곡을 선택/);
      if(repeated && !baseline)assert.equal(entry.proof,'sequence');
    };
    await pick(6,36,62,true);
    await pick(8,35,63,true);
    await widget.locator('#list').tap();
    await until(async()=>await items.count()===20,'next songs');
    await pick(3,39,59,false);
    const last=await sample();
    assert.deepEqual(last.history.map((r,i)=>initial.history[i].id!==r.id),
      [true,true,true,true,true,true,true,false,false,false]);
    assert.equal(last.queue[0].id,initial.queue[0].id);
    assert.equal(await widget.evaluate(()=>window.shownHelp),baseline?2:0);
    assert.deepEqual(commands,['queue','queue','queue']);
    // A redraw between reading and dispatching cannot retarget a stale ID.
    const stale=last.history[6].id;
    await page.evaluate(()=>window.invalidatePair());
    await until(async()=>(await sample()).history[6].id!==stale,'pre-click ID invalidation');
    assert.equal((await post('command',{id:last.id,action:'queue',value:stale})).error,'disabled');
    assert.deepEqual(await page.evaluate(()=>window.pairStats),{clicks:[36,35,39],wrong:0});
    assert.deepEqual(errors,[]);
    assert.equal(await page.evaluate(()=>window.stats.unload),0);
    console.log(baseline?'REPRO':'PASS','3 widget taps, 7 repeated IDs changed, unchanged unique IDs, no retry, stale ID refused');
  }finally{await ui.close();}
}
