// Exercise the real content listener against a reused video, without network access.
import assert from 'node:assert/strict';
import {createRequire} from 'node:module';
import {readFileSync} from 'node:fs';
import {execFileSync} from 'node:child_process';

const {chromium}=createRequire(import.meta.url)('playwright-core');
const previous=process.argv.includes('--previous');
const priorRelease=process.argv.includes('--before-localization');
const priorRoute=process.argv.includes('--before-browse');
const script=previous||priorRelease||priorRoute?execFileSync('git',['show',(previous?'2f5856a5':priorRelease?'517899a6':'d212da13')+':apps/xeneon-music/extension/youtube.js'],
  {encoding:'utf8',windowsHide:true}):readFileSync(new URL('./extension/youtube.js',import.meta.url),'utf8');
const browser=await chromium.launch({headless:true,executablePath:process.env.EDGE_TEST_CHROMIUM});
try{
  const page=await browser.newPage();
  await page.route('**/*',route=>route.fulfill({contentType:'text/html',body:
    '<div id="movie_player"><video></video></div><ytmusic-player-bar><div class="title">A</div>'+
    '<span class="time-info"></span><div id="progress-bar"><div id="sliderBar" style="height:8px"></div></div></ytmusic-player-bar>'}));
  await page.goto('http://127.0.0.1/watch?v=aaaaaaaaaaa');
  await page.evaluate(()=>{
    let listener;
    chrome.runtime={id:'test',onMessage:{addListener:fn=>{listener=fn;}},sendMessage:async()=>{}};
    window.seekRequest=msg=>new Promise(resolve=>listener(msg,{id:'test'},answer=>resolve(answer?.ok)));
    window.request=msg=>{
      let reply;
      listener(msg,{id:'test'},answer=>{reply=answer;});
      return reply;
    };
    Object.defineProperties(document.querySelector('video'),{
      currentTime:{writable:true,value:0},duration:{writable:true,value:283},paused:{writable:true,value:false}
    });
  });
  await page.addScriptTag({content:script});
  const results=await page.evaluate(async()=>{
    const video=document.querySelector('video'),slider=document.querySelector('#progress-bar');
    const time=document.querySelector('.time-info'),title=document.querySelector('.title');
    const snapshot=()=>request({type:'snapshot'});
    const seek=value=>seekRequest({type:'command',id:snapshot()?.id,action:'seek',value});
    const rail=slider.querySelector('#sliderBar');
    let start=0;
    rail.onclick=event=>{
      const rect=rail.getBoundingClientRect();
      const target=(event.clientX-rect.left)*Number(slider.getAttribute('aria-valuemax'))/rect.width;
      video.currentTime=start+target;
      slider.setAttribute('aria-valuenow',Math.floor(target));
    };
    const track=name=>{title.textContent=name;history.replaceState({},'','/watch?v='+name.repeat(11));};
    const sample=(raw,now,max)=>{
      rail.style.width=max*500+'px';
      video.currentTime=raw;
      slider.setAttribute('aria-valuenow',now);
      slider.setAttribute('aria-valuemax',max);
      return snapshot();
    };
    const cases={};
    const near=(a,b)=>Math.abs(a-b)<.01;
    const test=(label,pass)=>{cases[label]=!!pass;};
    const at=(s,p,d)=>near(s?.position,p)&&s?.duration===d&&s.capabilities.includes('seek');
    const hold=s=>!s || (!s.duration && !s.position && !s.capabilities.includes('seek'));
    test('zero offset',at(sample(21.4,21,283),21.4,283));
    test('first seek',await seek(85)&&near(video.currentTime,85));
    sample(85,85,283);
    sample(282.8,282,283);
    track('b');start=283;video.duration=365;
    test('stale bar after next',hold(sample(283,282,283))&&!await seek(40));
    test('new max with stale position',hold(sample(283.1,282,302))&&!await seek(100));
    test('second track',at(sample(283,0,302),0,302));
    test('283s accumulated',at(sample(304,21,302),21,302));
    test('interpolation',at(sample(304.47,21,302),21.47,302));
    const late=sample(305.05,21,302);
    test('late second tick',late.position>=21.9 && late.position<=22.06 && late.duration===302);
    video.duration=900;
    test('growing buffer',at(sample(305.18,22,302),22.18,302));
    for(const pct of [.30,.99]){
      const target=pct*302,raw=283+target;
      const ok=await seek(target);
      test('seek '+Math.round(pct*100)+'%',ok&&near(video.currentTime,raw));
      const lag=snapshot();
      test('no offset drift '+pct,(!lag.duration||near(lag.position,target))&&at(sample(raw,Math.floor(target),302),target,302));
    }
    test('range',!await seek(-1)&&!await seek(302.1)&&await seek(302)&&video.currentTime<585&&video.currentTime>=584);
    sample(584.94,301,302);
    track('c');
    test('two prior tracks',at(sample(585,0,240),0,240)&&at(sample(600.7,15,240),15.7,240));
    test('missing slider',(()=>{slider.remove();time.textContent='0:16 / 4:00';video.currentTime=601.3;return at(snapshot(),16.3,240);})());
    time.textContent='';
    test('lost both clocks',hold(snapshot())&&!await seek(10));
    time.textContent='0:17 / 4:00';video.currentTime=602;
    test('restore text',at(snapshot(),17,240));
    document.body.append(slider);
    test('aria ahead of text',at(sample(824.9,239,240),239.9,240));
    start=825;
    test('repeat same id',at(sample(825,0,240),0,240)&&at(sample(825.55,0,240),.55,240)&&await seek(110)&&near(video.currentTime,935));
    sample(935,110,240);
    track('b');
    test('previous with stale clock',hold(sample(935.3,110,240))&&!await seek(10));
    test('previous resets media',at(sample(.1,0,302),.1,302));
    document.querySelector('#movie_player').classList.add('ad-showing');
    test('advert',!sample(10,10,20)&&!await seek(20));
    document.querySelector('#movie_player').classList.remove('ad-showing');
    test('stale advert clock',hold(snapshot())&&!await seek(1));
    time.textContent='';
    test('invalid slider',hold(sample(200,301,300))&&!await seek(200));
    slider.remove();time.textContent='1:00:01 / 1:02:03';video.currentTime=3601;video.duration=9999;
    test('hours',at(snapshot(),3601,3723));
    time.textContent='0:00 / 3:21';
    test('bar changed before title',hold(snapshot())&&!await seek(1));
    track('d');
    test('title catches up',at(snapshot(),0,201));
    document.body.append(slider);
    track('e');
    start=285;video.duration=382;
    test('observed 306 to 21',at(sample(306,21,302),21,302));
    test('seek with observed delta',await seek(90.6)&&near(video.currentTime,375.6));
    // Same video and OS metadata, only the translated player label changed.
    track('f');title.textContent='To You My Light';
    const metadata={title:title.textContent};
    Object.defineProperty(navigator,'mediaSession',{value:{metadata}});
    video.paused=true;
    sample(0,0,283);
    test('paused before translation',at(sample(40,40,283),40,283));
    title.textContent='오늘도 빛나는 너에게';
    test('paused translation',at(snapshot(),40,283) && snapshot().localized);
    video.paused=false;
    test('same timeline after translation',at(sample(40.45,40,283),40.45,283));
    track('g');title.textContent='To You My Light';
    test('different id blocks stale translation',hold(snapshot()));
    sample(0,0,283);sample(51,51,283);
    metadata.title='Another song';
    title.textContent='다른 곡';
    test('different OS metadata blocks stale translation',hold(snapshot()));
    // In a collapsed queue the selected item may have no link. Browsing
    // removes the watch query, but the video and the stopped slider remain.
    const bar=document.querySelector('ytmusic-player-bar');
    video.paused=true;
    const byline=document.createElement('div');
    byline.className='byline';byline.textContent='Artist';bar.append(byline);
    const row=document.createElement('ytmusic-player-queue-item');
    row.setAttribute('selected','');row.innerHTML='<span class="song-title">h</span>';
    document.body.append(row);
    const browse=()=>history.pushState({},'','/playlist?list=PLsample00001');
    const select=name=>{
      track(name);row.firstChild.textContent=metadata.title=name;
      sample(0,0,260);sample(19.31,19,260);
    };
    select('h');
    browse();
    test('paused playlist keeps clock',at(snapshot(),19.31,260));
    const wall=Date.now();
    Date.now=()=>wall+46000;
    history.pushState({},'','/library');
    test('paused library after 46s keeps clock',at(snapshot(),19.31,260));
    track('h');
    test('return to same watch',at(snapshot(),19.31,260));
    select('i');browse();
    row.removeAttribute('selected');
    test('unproven row',hold(snapshot()));
    row.setAttribute('selected','');
    select('j');browse();byline.textContent='Other';
    test('new artist',hold(snapshot()));
    select('k');browse();video.currentTime=0;
    test('reset media',hold(snapshot()));
    select('l');browse();slider.setAttribute('aria-valuemax',261);
    test('stale slider on browse',hold(snapshot()));
    select('m');browse();snapshot();
    history.pushState({},'','/watch?v=nnnnnnnnnnn');
    test('same title but another recording',hold(snapshot()));
    select('n');video.paused=false;browse();
    test('not paused anymore',hold(snapshot()));
    video.paused=true;
    select('o');browse();row.replaceWith(row.cloneNode(true));
    test('replaced selected occurrence',hold(snapshot()));
    return cases;
  });
  const errors=Object.keys(results).filter(k=>!results[k]);
  console.log(previous?'1.6.1':priorRelease?'1.8.4':priorRoute?'1.9.2':'current',Object.keys(results).length,'checks, failures',errors);
  if(previous)for(const key of ['283s accumulated','seek 30%','seek 99%','two prior tracks','stale bar after next','growing buffer'])assert.ok(errors.includes(key));
  else if(priorRelease||priorRoute)assert.deepEqual(errors,[
    ...(priorRelease?['paused translation','same timeline after translation']:[]),
    'paused playlist keeps clock','paused library after 46s keeps clock','return to same watch'
  ]);
  else assert.deepEqual(errors,[]);
}finally{await browser.close();}
