// Only the disposable loopback document in update-test.mjs. Pause its JS
// execution for brief and prolonged outages without opening a prompt.
import assert from 'node:assert/strict';
import {setTimeout as wait} from 'node:timers/promises';

export async function stall({page,browser,state,post,until,chromium,api,widgetURL,baseline}){
  assert.equal((await state()).bridgeVersion,baseline?'1.9.5':'1.9.6');
  await page.bringToFront();
  await page.evaluate(async()=>{
    const media=document.querySelector('video');
    const loaded=new Promise(resolve=>media.addEventListener('loadedmetadata',resolve,{once:true}));
    media.src=URL.createObjectURL(await (await fetch('/sound')).blob());
    await Promise.race([loaded,new Promise((_,reject)=>setTimeout(()=>reject(Error('local media not ready')),5000))]);
    media.currentTime=158.8;
    document.querySelector('ytmusic-player-queue-item').outerHTML=
      '<ytmusic-player-queue><ytmusic-player-queue-item selected><span class="song-title">Fixture A</span></ytmusic-player-queue-item>'+
      '<ytmusic-player-queue-item><span class="song-title">Fixture B</span></ytmusic-player-queue-item></ytmusic-player-queue>';
    window.replaced=0;
    document.addEventListener('edge-music-dispose-v1',()=>window.replaced++);
  });
  await until(async()=>Math.abs((await state()).state?.position-158.8)<1,'paused sample');
  const popup=await post('surface',{view:'music'});
  assert.ok(popup.ok,'fixture popup '+popup.error);
  await page.locator('.back').click();
  await until(async()=>{const s=await state();return !s.displayed && s.diagnostics.screen.popup==='minimized';},'park');
  await until(()=>page.evaluate(()=>document.hidden),'actual hidden document');
  const ui=await chromium.launch({headless:true,executablePath:process.env.EDGE_TEST_CHROMIUM});
  try{
    const widget=await ui.newPage({hasTouch:true,viewport:{width:2536,height:696}});
    const commands=[],errors=[];
    widget.on('pageerror',e=>errors.push(e.message));
    await widget.route(/^https?:/,r=>{
      const req=r.request();
      if(!req.url().startsWith(api+'/'))return r.abort();
      if(req.method()==='POST' && req.url()===api+'/command')commands.push(req.postDataJSON().action);
      return r.continue();
    });
    widget.setDefaultTimeout(6000);
    await widget.goto(widgetURL);
    await widget.locator('#list').tap();
    await widget.locator('#items .item').filter({hasText:'Fixture B'}).waitFor();
    const cdp=await browser.newCDPSession(page);
    await cdp.send('Debugger.enable');
    const pause=async()=>{
      const paused=new Promise(resolve=>cdp.once('Debugger.paused',resolve));
      void cdp.send('Runtime.evaluate',{expression:'debugger;'}).catch(()=>{});
      await Promise.race([paused,wait(3500).then(()=>{throw Error('fixture pause timeout');})]);
    };
    if(!baseline){
      // Field observation: one unanswered identity/snapshot pair. Exercise
      // real touch hit-testing at the old controls, not synthetic .click().
      const ready=await state();
      const controls=['[data-action=playPause]','[data-action=previous]','[data-action=next]',
        '#seek','#volume','#items .item'];
      const points=await widget.evaluate(selectors=>selectors.map(selector=>{
        const node=document.querySelector(selector),r=node.getBoundingClientRect();
        const x=Math.floor(r.left+r.width*.45),y=Math.floor(r.top+r.height*.5);
        const tappable=!node.disabled && node.contains(document.elementFromPoint(x,y));
        return {selector,x,y,tappable};
      }),controls);
      assert.deepEqual(points.filter(p=>!p.tappable).map(p=>p.selector),[],'controls live before the pause');
      const before=await widget.evaluate(()=>[...document.querySelectorAll('#seek,#volume')].map(n=>n.value));
      try{
        await pause();
        await widget.locator('#reconnecting').waitFor({timeout:3900});
        const gap=await state();
        assert.equal(gap.state,null);
        assert.equal(gap.recovery,'pending');
        assert.equal(gap.reloadNeeded,false);
        assert.equal(gap.diagnostics.playerRecovery?.issue,'both');
        assert.equal(gap.diagnostics.playerRecovery?.samples,1);
        for(const {x,y} of points)await widget.touchscreen.tap(x,y);
        assert.deepEqual(await widget.evaluate(()=>[...document.querySelectorAll('#seek,#volume')].map(n=>n.value)),before);
        assert.ok(await widget.locator('#reconnecting').isVisible());
        assert.ok(await widget.locator('#toast').isHidden());
        assert.ok(await widget.locator('#playHelp').isHidden());
        assert.equal(await widget.locator('#song').textContent(),'Fixture A');
        assert.equal(await widget.locator('#position').textContent(),'2:38');
        assert.match(await widget.locator('#items').textContent(),/Fixture B/);
      }finally{await cdp.send('Debugger.resume').catch(()=>{});}
      await widget.locator('#reconnecting').waitFor({state:'hidden'});
      await until(async()=> (await state()).diagnostics.playerRecovery?.status==='restored','single miss recovery');
      await wait(1050);
      const back=await state();
      assert.equal(back.diagnostics.playerRecovery.samples,1);
      assert.equal(back.diagnostics.navigation.some(e=>e.kind==='dialog'),false);
      assert.equal(back.state.id,ready.state.id);
      assert.equal(back.state.playing,false);
      assert.equal(back.state.volume,ready.state.volume);
      assert.ok(Math.abs(back.state.position-158.8)<1);
      assert.equal(back.reloadNeeded,false);
      assert.equal(back.diagnostics.screen.popup,'minimized');
      assert.deepEqual(commands,[]);
      assert.deepEqual(await page.evaluate(()=>[window.replaced,stats.unload,stats.commands]),[0,0,0]);
      assert.ok(await widget.evaluate(selectors=>selectors.every(s=>!document.querySelector(s).closest('[inert]')),controls));
      console.log('PASS one missed sample, recovery',back.diagnostics.playerRecovery.ms,'ms, six blocked taps, zero commands or dialogs');
    }
    const start=Date.now();
    let notice,probe;
    try{
      await pause();
      await widget.locator('#reconnecting').waitFor({timeout:3900});
      notice=Date.now()-start;
      const gap=await state();
      assert.equal(gap.recovery,'pending');assert.equal(gap.state,null);
      const control=widget.locator('[data-action=next]');
      const rect=await control.boundingBox();
      await widget.touchscreen.tap(rect.x+rect.width/2,rect.y+rect.height/2);
      await wait(300);
      probe=await widget.evaluate(()=>({
        title:document.querySelector('#song').textContent,position:document.querySelector('#position').textContent,
        queue:document.querySelector('#items').textContent.includes('Fixture B'),
        toast:!document.querySelector('#toast').hidden,help:!document.querySelector('#playHelp').hidden
      }));
      await wait(Math.max(0,5250-(Date.now()-start)));
    }finally{await cdp.send('Debugger.resume').catch(()=>{});}
    await until(async()=>{const s=await state();return !s.recovery && s.state?.duration && !s.reloadNeeded;},'automatic recovery');
    await widget.locator('#reconnecting').waitFor({state:'hidden'});
    await wait(950);
    const summary=await state();
    const {replaced,unload,clicks}=await page.evaluate(()=>({replaced:window.replaced,unload:stats.unload,clicks:stats.commands}));
    console.log(baseline?'REPRO':'CHECK',{notice,probe,replaced,unload,clicks,commands,link:summary.diagnostics.playerRecovery});
    assert.deepEqual(errors,[]);assert.equal(unload,0);assert.equal(clicks,0);
    assert.ok(!summary.state.playing && Math.abs(summary.state.position-158.8)<1 && !summary.displayed);
    assert.equal(summary.diagnostics.screen.popup,'minimized');
    if(baseline){
      assert.ok(replaced>0);assert.deepEqual(commands,['next']);
    }else{
      assert.equal(replaced,0);assert.deepEqual(commands,[]);
      assert.deepEqual(probe,{title:'Fixture A',position:'2:38',queue:true,toast:false,help:false});
      assert.equal(summary.diagnostics.playerRecovery?.status,'restored');
      assert.equal(summary.diagnostics.playerRecovery?.issue,'both');
      assert.equal(summary.diagnostics.navigation.filter(e=>e.kind==='dialog').length,1);
      assert.ok(await widget.locator('[data-action=next]').isEnabled());
      const longStart=Date.now();
      try{
        await pause();
        await widget.locator('#reconnecting').waitFor({timeout:3900});
        await widget.locator('#playHelp').waitFor({timeout:11000});
        const long=await state();
        assert.equal(long.diagnostics.playerRecovery.status,'attention');
        assert.equal(long.recovery,'');assert.equal(long.reloadNeeded,true);
        assert.equal(long.diagnostics.navigation.filter(e=>e.kind==='dialog').length,2);
        assert.match(await widget.locator('#playHelp').textContent(),/YouTube Music 화면을 확인해 주세요/);
        console.log('PASS persistent outage, single touch prompt after',Date.now()-longStart,'ms');
      }finally{await cdp.send('Debugger.resume').catch(()=>{});}
      await until(async()=>{const s=await state();return s.diagnostics.playerRecovery?.status==='restored' &&
        !s.reloadNeeded && !s.displayed && Math.abs(s.state?.position-158.8)<1;},'late response');
      await widget.locator('#playHelp').waitFor({state:'hidden'});
      await widget.locator('#items .item').filter({hasText:'Fixture B'}).waitFor();
      assert.deepEqual(await page.evaluate(()=>[window.replaced,stats.unload,stats.commands]),[0,0,0]);
      assert.deepEqual(errors,[]);assert.deepEqual(commands,[]);
      console.log('PASS late recovery without a command, injection, navigation or manual action');
    }
    await cdp.detach();
  }finally{await ui.close();}
}
