'use client';

import { useEffect, useLayoutEffect, useRef, useState } from 'react';
import { BookOpen, Camera, PawPrint, RotateCcw } from 'lucide-react';
import { useFilm, Panel } from './Stage';
import { Cat, Fish, Paw } from './StudioArt';
import { useTour } from './Tour';
import { ending, nextHint, stamps } from './tourData';
import { showTour } from './tourState';
import s from './Rooftop.module.css';
import stage from './Stage.module.css';

const names = ['인화 전', '첫 인화', '촬영 실수 모음', '사진사 공개', '한 장 남음'];
const titles = ['101명 전원 사진에 있음', '하나, 둘, 눈 감지 마세요!', '한 컷만 더 부탁드려요', '오늘도 101명 전원 출근', '마지막 한 장은 다 같이'];
const cuts = [[940], [540, 520, 930], [], [600, 700, 900], [720, 720, 720, 1040]];
const accidents = ['꼬리가 앞머리를 가렸다.', '셔터가 반쯤 닫혔다.', '렌즈에 분홍 발도장이 찍혔다.'];
const pose = (name: string) => '/images/corp/story/emoticons/thumb/' + name + '.webp';

function Tripod() {
  return <svg viewBox="0 0 150 150" aria-hidden="true" stroke="#182035" strokeWidth="5" strokeLinejoin="round" fill="#273850">
    <path d="M65 70L27 145M80 70L118 145M72 70V134" fill="none" strokeWidth="8" />
    <path d="M15 19H39L48 5H82L96 19H121Q129 19 129 28V68Q129 76 121 76H15Q7 76 7 68V28Q7 19 15 19Z" />
    <circle cx="61" cy="47" r="29" fill="#8ce6ce" />
    <circle cx="61" cy="47" r="19" fill="#16435b" />
    <path d="M53 45Q55 37 65 37" fill="none" stroke="#fff" />
    <path d="M104 33H116V41H104Z" fill="#ffce57" stroke="none" />
    <path d="M130 29Q167 117 110 97L108 75" stroke="#e74c36" strokeWidth="7" fill="none" />
  </svg>;
}

// Seven existing 4×4 contact sheets become a single static photo. Only a new
// pose (looking down) needs another draw. No live faces or camera permissions.
// Keep the decoded contact sheets for the life of this open album only.
// Switching between prints must not flash a developing screen again.
function useContactSheets() {
  const [sheets, setSheets] = useState<HTMLImageElement[] | null>(null);
  useEffect(() => {
    let cancelled = false;
    const images = Array.from({ length: 7 }, (_, i) => {
      const image = new Image();
      image.src = '/corp/staff-ai-agent-cast-v2-0' + (i + 1) + '.webp';
      return image;
    });
    void Promise.allSettled(images.map(img => img.decode())).then(() => {
      if (cancelled) return;
      setSheets(images.some(img => img.naturalWidth) ? images : []);
    });
    return () => { cancelled = true; };
  }, []);

  return sheets;
}

function Crowd({ down, sheets }: { down: boolean; sheets: HTMLImageElement[] | null }) {
  const canvas = useRef<HTMLCanvasElement>(null);
  useLayoutEffect(() => {
    if (!sheets) return;
    const target = canvas.current;
    const ctx = target?.getContext('2d');
    const fallback = sheets.find(sheet => sheet.naturalWidth);
    if (!ctx || !target || !fallback) return;
    ctx.clearRect(0, 0, target.width, target.height);
    const dx = target.width / 20;
    const dy = target.height / 5;
    // Overlapping silhouettes on five risers instead of a wall of square thumbnails.
    for (let i = 0; i < 100; i++) {
      const row = Math.floor(i / 20);
      const sheet = sheets[Math.floor(i / 16)];
      const img = sheet.naturalWidth ? sheet : fallback;
      const size = img.naturalWidth / 4;
      const w = dx * (.89 + .025 * row);
      const x = (target.width - 20 * w) / 2 + w * (i % 20 + .5);
      const y = dy * row + (down ? 4 : 0);
      ctx.save();
      ctx.translate(x, y);
      ctx.scale(w / 80, w / 80);
      ctx.beginPath();
      ctx.moveTo(-42, 95);
      ctx.quadraticCurveTo(-45, 61, -27, 51);
      ctx.bezierCurveTo(-44, -13, 36, -19, 29, 49);
      ctx.quadraticCurveTo(44, 59, 42, 95);
      ctx.closePath();
      ctx.clip();
      ctx.fillStyle = '#12253a';
      ctx.fillRect(-45, 0, 90, 98);
      ctx.drawImage(img, size * (i % 4 + .135), size * Math.floor(i % 16 / 4), size * .73, size * .79,
        -46, down ? 6 : 0, 92, down ? 92 : 99);
      if (down) {
        ctx.fillStyle = '#361d24';
        for (const eye of [-9, 9]) {
          ctx.beginPath();
          ctx.ellipse(eye, 36, 2.7, 3, 0, 0, Math.PI * 2);
          ctx.fill();
        }
      }
      ctx.restore();
    }
    target.dataset.tourCrowd = '100';
  }, [down, sheets]);

  return <div className={s.crowd}>{sheets && !sheets.length ? <b>AI 분신 100명</b> : <canvas ref={canvas} width="1600" height="434" />}</div>;
}

function Photograph({ level, sheets, showCookie }: {
  level: number;
  sheets: HTMLImageElement[] | null;
  showCookie: () => void;
}) {
  const ready = sheets !== null;
  const [mistake, setMistake] = useState(0);
  const film = useFilm(cuts[level], ready);
  const { found } = useTour();
  const { beat } = film;
  const director = level === 3;
  const cookie = level === 4;
  const selfie = cookie && beat === 4;
  const swap = director && beat === 3;
  const hero = level === 0 ? (beat ? 'think' : 'hello') : level === 1 ? (beat === 3 ? 'ok' : 'hello')
    : level === 2 ? ['shock','hello','no'][mistake] : swap ? 'hello' : selfie ? 'ok' : 'hello';
  const prepared = 'AI 분신 100명, 준비 완료.';
  const lines = [
    ['한 명도 빠짐없이 다 찍혔는데…', <>근데 셔터는 누가 눌렀지?<small>{nextHint(found)}</small></>],
    [prepared, prepared, prepared, '“사장님만 다시 찍을게요.” 눈은 감고 엄지만 척!'],
    accidents.map(text => <span key={text}>{text}<small>촬영비는 현금으로 안 받으심.</small></span>),
    ['프레임 밖에 한 자리가 더 있었다.', '삼각대 뒤에 노란 목걸이…', '찰칵! 이번엔 제가 찍을게요.',
      <>첫 손님인 줄 알았는데, 전속 사진사였습니다.<small>촬영 감독 · 냥 감독 / 출연 · 그뚠이 외 본인 100명</small></>],
    ['셀프타이머를 맞추고… 셋!', '둘! 자리 있어요!', '하나, 여기 봐요!', '101명과 고양이, 드디어 한자리에!', '이제야 다 찍혔다.'],
  ][level];
  return (
    <div className={s.film} data-tour-ending={level} data-beat={beat}
      data-frozen={film.frozen || undefined} data-still={film.still || undefined}>
      <Panel lines={lines} beat={level === 2 ? mistake : beat}>
        <div className={s.photo} data-ready={ready} data-print={level} data-frame={beat} data-fail={mistake}>
          <div className={s.sky} />
          <div className={s.people}>
            <Crowd down={swap} sheets={sheets} />
            <div className={s.boss} data-tour-person="1">
              <img src={pose(hero)} alt="" />
              {level === 1 && beat === 3 && <svg viewBox="0 0 192 192" className={s.eyes}>
                <path stroke="#e29b69" strokeWidth="9" d="M83 31L96 31M104 31L117 31" />
                <path stroke="#3e2529" strokeWidth="2.8" fill="none" d="M83 30Q89 35 96 30M104 30Q111 35 117 30" />
              </svg>}
            </div>
            {cookie && beat === 3 && <div className={s.friends}><Cat pose="sit" /></div>}
          </div>
          {!ready && <span className={s.developing}>사진 현상 중…</span>}
          {level === 0 && <><b className={s.note}>101명 전원 사진에 있음</b><i className={s.who}>?</i></>}
          {level === 1 && beat === 3 && <svg className={s.paw} viewBox="0 0 200 165"><Paw /></svg>}
          {level === 2 && <>
            <div key={mistake} className={s.mistake} data-tour-outtake={mistake}>
              {mistake === 1 ? <i /> : <Cat pose={mistake === 0 ? 'tail' : 'paw'} />}
            </div>
            <span className={s.fish}><Fish /></span>
          </>}
          {((director && beat > 0) || (cookie && !beat)) && <div className={s.tripod}><Tripod /></div>}
          {director && beat > 0 && <div className={s.director}>
            <Cat pose={beat === 1 ? 'sit' : beat === 2 ? 'press' : 'nap'} />
          </div>}
          {cookie && beat < 3 && <>
            <div className={s.dash}><Cat pose={beat === 0 ? 'press' : 'run'} /></div>
            <b key={beat} className={s.count}>{3 - beat}</b>
          </>}
          {selfie && <div className={s.nose}><Cat pose="nose" /></div>}
          {found.includes('01B') && !selfie && <div className={s.lens} data-tour-lens="" />}
        </div>
      </Panel>
      {!ready ? <div className={stage.controls} role="status">사진을 현상하고 있어요…</div> : level === 2 ?
        <div className={stage.controls}>
          <button type="button" onClick={() => setMistake(n => (n + 1) % 3)}><Camera />한 컷 더</button>
          <span className={stage.counter}>{mistake + 1} / 3</span>
        </div> : film.controls}
      {director && found.length === 22 && <div className={s.back}>
        {film.last ?
          <button type="button" data-tour-cookie="" onClick={showCookie}><RotateCcw size={16} />뒷면에 한 장 남음</button>
          : <span className={s.tracks} aria-hidden="true">
            {[0,1,2].map(i => <PawPrint size={18} key={i} opacity={i <= beat ? 1 : .18} />)}
          </span>}
      </div>}
    </div>
  );
}

export default function Rooftop() {
  const { found } = useTour();
  const available = ending(found);
  const sheets = useContactSheets();
  const [level, setLevel] = useState<number>(available);
  const title = useRef<HTMLHeadingElement>(null);
  const select = (value: number) => {
    setLevel(value);
    const heading = title.current;
    heading?.focus({ preventScroll: true });
    heading?.closest('dialog')?.scrollTo(0, 0);
  };
  return (
    <section className={s.roof}>
      <header>
        <small>옥상 사진관 · 방문 도장 {stamps(found)}/11</small>
        <h2 id="tour-title" ref={title} tabIndex={-1}>{titles[level]}</h2>
      </header>
      <Photograph key={level} level={level} sheets={sheets} showCookie={() => select(4)} />
      <nav aria-label="지난 사진 다시 보기">
        {names.slice(0, available + 1).map((name, i) =>
          <button key={name} type="button" aria-pressed={level === i} onClick={() => select(i)}>{name}</button>
        )}
        {!!found.length && <button type="button" onClick={() => showTour('book')}><BookOpen size={17} />견학 수첩</button>}
      </nav>
    </section>
  );
}
