// The reviewer supplied the Korean/English catalogue metadata only.
// The text, all replies and the recording controls below are synthetic.
import assert from 'node:assert/strict';
import {execFileSync} from 'node:child_process';
import {dirname} from 'node:path';
import {fileURLToPath} from 'node:url';
const baseline=process.argv.includes('--baseline');
const previous=process.argv.includes('--before-195');
const moduleURL=baseline||previous?'data:text/javascript;base64,'+execFileSync('git',
  ['show',(baseline?'731f5a76':'f50243c4')+':apps/xeneon-music/lyrics.mjs'],{cwd:dirname(fileURLToPath(import.meta.url))}).toString('base64'):'./lyrics.mjs';
const {lookup}=await import(moduleURL);
const timed=(trackName,artistName,duration,marker='synced')=>({trackName,artistName,duration,syncedLyrics:'[00:04]'+marker});
const plain=(trackName,artistName,duration)=>({trackName,artistName,duration,plainLyrics:'plain'});
const input=(title,artist,duration)=>({title,artist,duration,album:'합성 음반',id:'private-id'});
const light=input('오늘도 빛나는 너에게','이영현 및 박민혜',283);
const english=input('To You My Light','Lee Young Hyun 및 PARK MIN HYE',283);
const star=input('밤 하늘의 별을(2020)','경서',218);
const part=input('그녀를 사랑해줘요','하동균',260);
const duet=timed('To You My Light','Lee Young Hyun, Park Min Hye',282,'duet');
const alternatives=[timed(duet.trackName,'Maktub',259,'other'),timed(duet.trackName,'Lee Young Hyun',282,'solo'),
  timed(duet.trackName,'Maktub',266,'other')];
const nested=timed('Shiny Star(2020) (밤 하늘의 별을(2020))','KyoungSeo',218,'nested');
const part2=plain('그녀를 사랑해줘요 Part.2','하동균',253);
const compact=['밤하늘의 별을 (2020)','밤하늘의 별을(2020)'].map(t=>plain(t,'경서',217));
const catalogue=p=>{
  if(p.get('q')==='To You My Light')return [...alternatives,duet];
  if(p.get('q')==='밤하늘의 별을 경서')return compact;
  if(p.get('q')==='그녀를 사랑해줘요 하동균')return [part2];
  if(p.size===1 && p.get('track_name')==='밤 하늘의 별을')return [nested];
  if(p.size===1 && p.get('track_name')===part.title)return [part2];
  return [];
};
async function check(song,reply=catalogue,budget){
  let route,deadline;
  const requests=[];
  const result=await lookup(song,async (url,options)=>{
    const u=new URL(url);
    assert.equal(u.origin,'https://lrclib.net');
    assert.ok(['/api/search','/api/get'].includes(u.pathname));
    assert.ok([...u.searchParams.keys()].every(k=>['q','track_name','artist_name','duration','album_name'].includes(k)));
    assert.doesNotMatch(url,/private-id/);
    assert.equal(options.redirect,'error');
    deadline??=options.signal;assert.equal(deadline,options.signal);
    requests.push(u.searchParams);
    const matches=reply(u.searchParams);
    return u.pathname.endsWith('/get') ? new Response(null,{status:404}) : Response.json(matches);
  },undefined,r=>{route=r;},budget);
  assert.ok(requests.length<=4);
  assert.equal(new Set(requests.map(p=>p.toString())).size,requests.length);
  return {route,marker:result.lines[0]?.text||result.plain,requests};
}
for(const song of [light,star,part,{...part,duration:0}]){
  const result=await check(song);
  const marker=!baseline && song===light?'duet':!baseline && song===star?'nested':'';
  assert.equal(result.marker,marker);
  console.log(baseline?'BASE':'PASS',song===light?'duet':song===star?'year':song.duration?'part':'unknown',result.route,result.requests.length);
}
if(!baseline){
  for(const song of [light,english,{...light,album:''},{...english,album:''}]){
    const a=await check(song,catalogue,{left:4,reserve:true});
    assert.equal(a.marker,'duet');
    assert.ok(a.requests.some(p=>p.get('q')==='To You My Light'));
    for(const wrong of [...alternatives,{...duet,artistName:'Lee Young Hyun, Other'},
      {...duet,duration:259},{...duet,duration:0},{...duet,trackName:'To You My Light (Live)'}]){
      assert.equal((await check(song,()=>[wrong])).marker,'',wrong.artistName);
    }
  }
  const notThisDuo=await check({...light,artist:'이영현 및 다른 가수'});
  assert.ok(!notThisDuo.requests.some(p=>p.get('q')==='To You My Light'));
  assert.equal(notThisDuo.marker,'');
  assert.equal((await check({...star,title:'밤하늘의 별을 (2020)'})).marker,'nested');
  assert.equal((await check({...star,title:'Shiny Star(2020)',artist:'KyoungSeo'})).marker,'nested');
  assert.equal((await check(star,p=>p.get('q')==='밤하늘의 별을 경서'?compact:[])).marker,'plain');
  for(const song of [light,star]){
    const budget={left:4};
    const first=await check({...song,duration:0},catalogue,budget);
    const final=await check(song,catalogue,budget);
    assert.ok(first.requests.length+final.requests.length<=4);
    assert.equal(final.marker,song===star?'nested':'duet');
  }
  for(const modified of [
    'Shiny Star(2019) (밤 하늘의 별을(2020))','Shiny Star (밤 하늘의 별을(2019))',
    'Shiny Star (밤 하늘의 별을 (MR))','Shiny Star (밤 하늘의 별을 (Live))',
    'Shiny Star (밤 하늘의 별을(2020)','Shiny Star (밤 하늘의 별을 Part.2)',
    'Wrong Title (2020)','Shiny Star (전혀 다른 제목(2020))'
  ])assert.equal((await check(star,()=>[{...nested,trackName:modified}])).marker,'',modified);
  assert.equal((await check(star,()=>[{...nested,artistName:'Other Singer'}])).marker,'');
  assert.equal((await check(star,()=>[{...nested,trackName:'Other (밤 하늘의 별을(2020))',artistName:'Other Singer'}])).marker,'');
  for(const suffix of [' Part.2',' (Part.2)',' [Pt. 2]',' (파트 2)']){
    assert.equal((await check(part,()=>[{...part2,trackName:part.title+suffix,duration:260}])).marker,'');
  }
  assert.equal((await check(part,()=>[part2,plain(part.title,part.artist,260)])).marker,'plain');
  const another=input('가상 곡 (2023)','가상 가수',240);
  assert.equal((await check(another,()=>[timed('Test [가상 곡 (2023)]',another.artist,240)])).marker,'synced');
  console.log('PASS complete bilingual credits, compact fallback, nested groups, unbalanced/part/edition/artist rejection');
}

if(!baseline){
  const song=input('헤어지자 말해요','박재정',244);
  const credited=timed('Let’s Say Goodbye (헤어지자 말해요)','박재정',244,'credited');
  const roman=timed(credited.trackName,'Parc Jae Jung',244,'unverified');
  const mixed=p=>p.get('track_name')!==song.title?[]:p.has('artist_name')?[credited]:[roman,credited,roman];
  for(const test of [song,{...song,album:''}]){
    assert.equal((await check(test,()=>[credited])).marker,'credited');
    const result=await check(test,mixed);
    assert.equal(result.marker,previous?'':'credited');
    console.log(previous?'REPRO':'PASS','same title, conflicting scripts',result.route,result.requests.length);
  }
  if(!previous){
    const another=input('어떤 노래','가상 가수',212);
    const matching=timed("Someone's Song [어떤 노래]",another.artist,212,'matching');
    const outsider=timed('Someone’s Song [어떤 노래]','Other Voice',212,'unverified');
    for(const result of [[outsider,matching],[matching,outsider]]){
      assert.equal((await check(another,()=>result)).marker,'matching');
      assert.equal((await check(another,p=>p.has('artist_name')?[]:result)).marker,'matching');
    }
    for(const result of [[outsider,{...outsider,artistName:'Unknown'}],[{...matching,artistName:'타인'}],
        [{...matching,trackName:'A (어떤 노래) (Live)'}],[{...matching,trackName:'A (어떤 노래 Part.2)'}]]){
      assert.equal((await check(another,()=>result)).marker,'');
    }
  }
  const pairs=[
    ['벚꽃 엔딩','버스커 버스커',261,'Cherry Blossom Ending','Busker Busker'],
    ['취중고백','김민석',228,'Drunken Confession','Kim Min Seok'],
    ['가상 곡','가상 가수',220,'New Fixture Title','Any Artist']
  ];
  for(const [title,artist,duration,english,artistName] of pairs){
    const korean=input(title,artist,duration),alternate={title:english,artist:artistName};
    const candidate=timed(english.toUpperCase(),artistName,duration,'match');
    const reply=p=>p.get('q')===english?[candidate]:p.get('track_name')==='취중고백'?[plain('취중고백','필',234)]:[];
    const onlyKorean=await check(korean,reply);
    assert.equal(onlyKorean.marker,'');
    assert.ok(!onlyKorean.requests.some(p=>p.get('q')===english));
    const supplied=await check(korean,reply,{left:4,alternate});
    assert.equal(supplied.marker,previous?'':'match');
    if(!previous){
      assert.equal(supplied.route,'observed');
      const first=await check({...korean,...alternate},reply,{left:4,reserve:true});
      assert.equal(first.marker,'match');
      for(const wrong of [{artistName:'Someone else'},{artistName:artistName+', Guest'},{duration:duration+4},
        {duration:null},{instrumental:true},{trackName:english+' Part.2'},{trackName:english+' (Live)'}]){
        const fail=await check(korean,p=>p.get('q')===english?[{...candidate,...wrong}]:[],{left:4,alternate});
        assert.equal(fail.marker,'');
      }
    }
    console.log(previous?'BASE':'PASS','Korean-only',onlyKorean.route,'with observed English label',supplied.route,supplied.requests.length);
  }
}
