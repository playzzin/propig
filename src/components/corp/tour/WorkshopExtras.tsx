'use client';

import { useLayoutEffect, useRef, useState, type MouseEventHandler } from 'react';
import { useScene } from '../motion/Motion';
import type { ProductCategoryId } from '../productCatalogData';
import type { GddooniJobId } from '../careersGddooni';
import { TourCue, useClue, useTour } from './Tour';
import styles from './WorkshopExtras.module.css';

type Task = { id?: number; start: number; remaining: number; finish: () => void };

function resumeTask(task: Task) {
  task.start = performance.now();
  task.id = window.setTimeout(task.finish, task.remaining);
}

// Walking, reels, capsules and roulette all resolve once, on their own visible
// clock. A hidden tab, different step or open passport must not consume time.
export function useWorkshopClock<T extends HTMLElement>() {
  const { ref, seen, visible } = useScene<T>();
  const tasks = useRef(new Set<Task>());
  useLayoutEffect(() => {
    if (!visible) return;
    const queue = tasks.current;
    queue.forEach(resumeTask);
    return () => {
      const now = performance.now();
      for (const task of queue) {
        window.clearTimeout(task.id);
        task.remaining = Math.max(0, task.remaining - (now - task.start));
      }
    };
  }, [visible]);
  function after(delay: number, callback: () => void) {
    const task: Task = {
      start: 0, remaining: delay,
      finish: () => {
        tasks.current.delete(task);
        callback();
      },
    };
    tasks.current.add(task);
    if (visible) resumeTask(task);
  }
  function clear() {
    for (const task of tasks.current) window.clearTimeout(task.id);
    tasks.current.clear();
  }
  return { ref, seen, visible, after, clear };
}

// User actions are deliberately separate from the film and gallery clocks. A new
// job remounts JobSheet, so two photos from different jobs never form a pair.
export function useDiscoveryPair(egg: '05B' | '10B') {
  const { resetVersion } = useTour();
  const [ready, reveal] = useClue(egg);
  const [first, setFirst] = useState<{ key: number; version: number }>();
  const selected = first?.version === resetVersion ? first.key : undefined;
  function record(key: number) {
    if (ready) return;
    if (selected === undefined) setFirst({ key, version: resetVersion });
    else if (selected !== key) reveal();
  }
  return { count: ready ? 2 : selected === undefined ? 0 : 1, record };
}

const dispatch = {
  iot: ['설치팀', '리모컨이 또 어디 갔지?', '조명과 커튼을 한 화면에서 제어해요.', 'shock', 'ok'],
  automation: ['자동화팀', '또 같은 칸을 채워야 해요?', '한 번 입력한 정보로 견적서를 만들고 사람이 검토해요.', 'base', 'work'],
  'web-app': ['개발팀', '큰 화면을 손바닥 안에?', '화면 폭에 맞춰 내용과 버튼을 다시 배치해요.', 'no', 'think'],
  media: ['편집팀', '박수는 지금, 자막은 한 박자 뒤?', '컷과 자막을 맞춰 채널에 맞는 영상을 만들어요.', 'dance', 'fighting'],
  partner: ['기획팀', '아이디어가 날아가기 전에!', '기획한 이야기를 이미지와 영상 상품으로 만들어요.', 'wallet', 'hello'],
} as const;

function Demonstration({ category }: { category: ProductCategoryId }) {
  switch (category) {
    case 'iot':
      return (
        <>
          <g className={styles.remotes} fill="#fffefa" stroke="#3e3d52" strokeWidth="2">
            {[-1, 0, 1].map((i) => (
              <g key={i} transform={`translate(${212 + i * 20} ${82 - i * 3}) rotate(${i * 33 + 18})`}>
                <g className={styles.remote}>
                  <rect width="14" height="31" rx="5" />
                  <circle cx="7" cy="7" r="3" fill="#ff7256" stroke="none" />
                  <path d="M5 16h4m-4 6h4" />
                </g>
              </g>
            ))}
          </g>
          <g stroke="#19384a" strokeWidth="2">
            <path d="M233 17h96v76h-96z" fill="#60859b" />
            <path d="M237 21h88v67h-88z" fill="#ffd597" />
            <circle cx="300" cy="41" r="13" fill="#fff9e2" stroke="none" />
            <path d="M237 75l14-10 17 8 21-16 36 25v6h-88z" fill="#51a89e" stroke="none" />
            <path d="M281 20v69M235 51h91" />
            <path d="M235 20h18v70l-9-3-9 3z" fill="#f48f70" className={styles.curtainLeft} />
            <path d="M327 20h-18v70l9-3 9 3z" fill="#f48f70" className={styles.curtainRight} />
            <path d="M231 18h100" stroke="#ffdd8f" strokeWidth="6" />
            <path d="M203 42l-26 56h55l-18-56z" fill="#ffdf72" opacity=".3" stroke="none" className={styles.lit} />
            <path d="M208 11v18" stroke="#dcefff" strokeWidth="3" />
            <circle cx="208" cy="45" r="10" fill="#ffb43f" className={styles.lit} />
            <path d="M202 24h12l11 20h-34z" fill="#ffeb8a" />
          </g>
        </>
      );
    case 'automation':
      return (
        <>
          <g stroke="#22324c" strokeWidth="2">
            {[181, 271].map((x, index) => (
              <g transform={`translate(${x} ${index ? 18 : 28})`} key={x}>
                <rect width="61" height="65" rx="5" fill="#fffbed" />
                <text x="30" y="18" textAnchor="middle" fontSize="14" fontWeight="900" stroke="none" fill="#26354b">{index ? '견적서' : '요청'}</text>
                <g className={index ? styles.copyField : undefined} strokeWidth="8">
                  <path d="M11 31h34" stroke="#ff9876" />
                  <path d="M11 44h23" stroke="#49bdac" />
                </g>
                <path d="M9 55h43" stroke="#a8b2bd" />
              </g>
            ))}
            <path d="M248 57h13l-6-6m6 6-6 6" stroke="#ffdf88" strokeWidth="4" fill="none" />
            <g className={styles.nib}>
              <path d="M185 83l-4-5 30-34 9 8z" fill="#ffc56e" />
              <path fill="#ff7e77" d="M211 44l6-6 9 8-6 6z" />
            </g>
            <g className={styles.helper}>
              <circle cx="258" cy="40" r="22" fill="#ace6d9" />
              <image x="238" y="20" width="40" height="40" href="/images/corp/story/emoticons/thumb/hello.webp" />
            </g>
            <g className={styles.checked}>
              <circle cx="318" cy="82" r="15" fill="#59d9ad" />
              <path d="M311 82l5 6 10-12" fill="none" strokeWidth="4" />
            </g>
          </g>
        </>
      );
    case 'web-app':
      return (
        <g stroke="#243647" strokeWidth="2">
          <rect x="177" y="33" width="90" height="51" rx="5" fill="#fff6df" />
          <path d="M179 44h86M184 39h3m4 0h3" />
          <path d="M184 53h28v23h-28z" fill="#ffbb64" />
          <path d="M220 55h38m-38 6h21" stroke="#768ca7" />
          <rect x="220" y="68" rx="4" width="37" height="8" fill="#34cbbd" stroke="none" />
          <rect x="285" y="10" width="49" height="88" rx="9" fill="#fff6df" strokeWidth="4" />
          <path d="M305 17h9m-12 74h15" />
          <g className={styles.mobileReflow}>
            <path d="M293 26h33v23h-33z" fill="#ffbb64" />
            <path d="M294 56h31m-31 6h22" stroke="#768ca7" />
            <rect x="293" y="70" width="33" height="12" rx="4" fill="#34cbbd" className={styles.keyButton} />
          </g>
          <path d="M267 50l7 6-7 6" stroke="#fdce78" strokeWidth="4" fill="none" />
        </g>
      );
    case 'media':
      return (
        <g stroke="#253445" strokeWidth="2">
          <rect x="178" y="32" width="75" height="56" rx="4" fill="#e5f2fe" />
          <path d="M178 32h75v14h-75z" fill="#374966" />
          <path d="M191 35l-8 8m28-8-8 8m28-8-8 8m25-8-8 8" stroke="#fff8ed" strokeWidth="5" />
          <g className={styles.clap}>
            <path d="M178 32h75V18h-75z" fill="#374966" />
            <path d="M183 21l8 8m12-8 8 8m12-8 8 8m9-8 8 8" stroke="#fff8ed" strokeWidth="5" />
          </g>
          <text x="216" y="76" fontWeight="900" fontSize="24" textAnchor="middle" fill="#253445" stroke="none" className={styles.sync}>짝!</text>
          <path d="M265 42h68m-68 24h68" stroke="#6882a6" strokeWidth="9" />
          <path d="M270 42h26" stroke="#ff945a" strokeWidth="9" />
          <path d="M270 66h26" stroke="#70deca" strokeWidth="9" className={styles.subtitles} />
          <path d="M270 26v56" stroke="#fff2c8" strokeWidth="3" className={styles.rewind} />
        </g>
      );
    case 'partner':
      return (
        <>
          <path d="M168 38h34q13 0 9-10m-31 23h16m-28 12h34q13 0 9 10" fill="none" stroke="#89decf" strokeWidth="3" className={styles.gust} />
          <g className={styles.idea}>
            <path d="M189 30h62v42l-18 16h-44z" fill="#ffe596" />
            <path d="M251 72h-18v16" fill="#e49e52" />
            <path d="M205 58a12 12 0 1 1 16 0v5h-16z" fill="#ffac49" stroke="#644431" strokeWidth="2" />
            <path d="M209 68h9" stroke="#644431" strokeWidth="3" />
          </g>
          <g className={styles.finalArt}>
            <rect x="261" y="17" width="71" height="81" rx="5" fill="#fff9e4" />
            <path d="M269 25h55v50h-55z" fill="#81d7cd" />
            <image href="/images/corp/story/emoticons/thumb/ok.webp" x="272" y="26" width="50" height="50" />
            <path d="M269 85h46" stroke="#da7557" strokeWidth="5" />
            <circle cx="321" cy="74" r="13" fill="#ef6846" />
            <path d="M317 67l10 7-10 7z" fill="#fff" />
          </g>
        </>
      );
  }
}

function ParcelStrip({ category }: { category: ProductCategoryId }) {
  const [, , , before, after] = dispatch[category];
  return (
    <svg viewBox="0 0 350 112" aria-hidden="true" className={styles.strip}>
      <defs>
        {[before, after].map((pose) => (
          <image key={pose} id={`dispatch-${pose}`} x="80" y="6" width="98" height="98" href={`/images/corp/story/emoticons/thumb/${pose}.webp`} />
        ))}
      </defs>
      <path d="M3 100h344" stroke="#547993" strokeWidth="3" />
      <path d="M8 106h327" stroke="#415e81" strokeWidth="3" strokeDasharray="8 11" />
      <g key={`box-${category}`} stroke="#654126" strokeWidth="2.5">
        <path d="M26 41h79v57H26z" fill="#ffc371" />
        <path d="M26 41h79l-13 9H37z" fill="#905223" />
        <path d="M26 41L11 13l8-4 16 27z" fill="#ffe5a8" className={styles.leftLid} />
        <path d="M105 41l15-28-8-4-16 27z" fill="#ffe5a8" className={styles.rightLid} />
        <path d="M62 37h36l-2 8H62z" fill="#ff7651" className={styles.tape} />
      </g>
      <g key={`actor-${category}`} className={styles.receiver}>
        <use className={styles.startPose} href={`#dispatch-${before}`} />
        <use className={styles.endPose} href={`#dispatch-${after}`} />
        <g className={styles.badge}>
          <path d="M112 69l15 14 16-14" stroke="#ffcf69" fill="none" strokeWidth="3" />
          <rect x="98" y="79" width="60" height="22" rx="3" fill="#ffda76" stroke="#674125" strokeWidth="2" />
          <text x="128" y="95" fontWeight="900" fontSize="14" textAnchor="middle" fill="#392725">{dispatch[category][0]}</text>
        </g>
      </g>
      <g key={category} className={styles.demo}><Demonstration category={category} /></g>
    </svg>
  );
}

function Broom() {
  return (
    <svg aria-hidden="true" viewBox="0 0 60 60" className={styles.broom}>
      <path d="M21 24h36v27H21z" fill="#cb8e52" stroke="#543c31" strokeWidth="2" />
      <path d="M39 25v25" stroke="#ffe3a2" strokeWidth="7" />
      <path d="M6 53h52" stroke="#90a5bd" strokeWidth="3" />
      <g transform="rotate(31 30 30)" stroke="#614332" strokeWidth="2.5">
        <rect x="26" y="1" width="7" height="36" rx="3" fill="#e88a40" />
        <path d="M20 32h19l8 22H12z" fill="#ffe493" />
        <path d="M19 32h21v6H19z" fill="#fd785d" />
        <path d="M22 54l2-7m6 7v-8m7 8-2-6" fill="none" />
      </g>
    </svg>
  );
}

export function ParcelDispatch({ category, count, playing, still, onCatalogLink }: {
  category: ProductCategoryId; count: number; playing: boolean; still: boolean;
  onCatalogLink: MouseEventHandler<HTMLAnchorElement>;
}) {
  const { ref, visible } = useScene<HTMLDivElement>();
  const [welcomed, setWelcomed] = useState(false);
  const [team, problem, scope] = dispatch[category];
  return (
    <div ref={ref} data-tour-hero="05" data-frozen={!visible || !playing} data-still={still || undefined} className={styles.dispatch}>
      <div className={styles.workshop}>
        <ParcelStrip category={category} />
        <TourCue egg="05A" detail={scope} label="상자에 붙은 송장의 접힌 귀퉁이 살펴보기" className={styles.invoice} plain>
          <svg aria-hidden="true" viewBox="0 0 64 44">
            <path d="M3 3h57v26L47 41H3Z" fill="#fffdf1" stroke="#72462e" strokeWidth="2.5" />
            <path d="M9 10h10m6 0h13" stroke="#d75b3e" strokeWidth="4" />
            <path d="M10 18v15m6-15v15m7-15v15m5-15v15m8-15v15m6-15v15" stroke="#25354d" strokeWidth="3" />
            <path d="M20 18v15m12-15v15" stroke="#25354d" />
            <path d="M47 41V28h13Z" fill="#ff8953" stroke="#91402c" strokeWidth="2" />
          </svg>
        </TourCue>
        {!welcomed && <span className={styles.firstBadge} onAnimationEnd={() => setWelcomed(true)} aria-hidden="true">로비에서<br />뵀죠?</span>}
      </div>
      <div className={styles.dispatchCopy}>
        <strong>{problem}</strong>
        <span>{scope}</span>
        <a href={`#${category}`} onClick={onCatalogLink}>{team} 패키지·견적 보기 <span aria-hidden="true">↘</span></a>
      </div>
      <div className={styles.floor} role="status">
        {count === 2 ? (
          <TourCue egg="05B" label="상자 밑 빗자루 살펴보기" className={styles.sweep} plain>
            <Broom /><span>빗자루?</span>
          </TourCue>
        ) : (
          <span>직접 고른 분야<br /><b>{count} / 2</b></span>
        )}
      </div>
    </div>
  );
}

function DeskProp({ job }: { job: GddooniJobId }) {
  switch (job) {
    case 'rookie':
      return (
        <>
          <rect x="6" y="10" width="38" height="32" fill="#fffdf2" rx="5" />
          <path d="M6 19h38M15 6v7m19-7v7" />
          <path d="M16 29l7 6 11-12" fill="none" stroke="#048171" strokeWidth="4" />
        </>
      );
    case 'career':
      return (
        <>
          <path d="M5 18l37-14 2 7-37 14zM6 25h38v17H6z" fill="#536e88" />
          <path d="M14 23l6 4m4-8 6 4m3-7 6 4" stroke="#fff8e4" />
          <path d="M19 29v9l10-4Z" fill="#fff" stroke="none" />
        </>
      );
    case 'tech':
      return (
        <>
          <rect x="5" y="9" width="40" height="28" fill="#405b78" rx="4" />
          <path d="M18 19l-6 5 6 5m14-10 6 5-6 5M27 16l-5 15" fill="none" stroke="#8ef6ce" />
          <path d="M2 40h46" strokeWidth="5" />
        </>
      );
    case 'girlfriend':
      return (
        <>
          <path d="M18 34v-3c-17-8-8-26 7-26s22 19 7 26v3Z" fill="#ffd068" />
          <path d="M20 40h10m-5-6V23l-5-4m5 4 5-4" stroke="#6f4835" />
        </>
      );
  }
}

// The pin in the photo becomes the desk prop for the current role.
export function JobPin({ job }: { job: GddooniJobId }) {
  return (
    <svg className={styles.photoPin} viewBox="0 0 50 50" stroke="#2c2a31" strokeWidth="3" aria-hidden="true">
      <DeskProp job={job} />
    </svg>
  );
}

function Chair() {
  return (
    <svg viewBox="0 0 82 100" className={styles.chair} stroke="#25394b" strokeWidth="3" aria-hidden="true">
      <path d="M41 67v16m-22 7 22-7 22 7" strokeWidth="6" fill="none" />
      <circle cx="18" cy="91" r="4" fill="#566c7c" />
      <circle cx="64" cy="91" r="4" fill="#566c7c" />
      <rect x="11" y="6" width="60" height="53" rx="16" fill="#48ad9d" />
      <rect x="19" y="11" width="44" height="36" rx="10" fill="#89d8b9" strokeWidth="2" />
      <path d="M22 53H7V43h8m46 10h14V43h-8" fill="none" strokeWidth="5" />
      <path d="M14 49Q42 57 68 49c11 0 13 18 0 20H14c-13-2-11-20 0-20Z" fill="#53bdae" />
      <g className={styles.dent}>
        <ellipse cx="41" cy="56" rx="18" ry="5" fill="#257b74" stroke="none" />
        <path d="M32 54c7-5 7 7 14 0s8 1 9-1" stroke="#fff8dc" fill="none" strokeWidth="2.5" />
      </g>
      <path d="M31 13l8 9 9-9" fill="none" stroke="#5a5543" strokeWidth="2" />
      <path d="M22 21h36v12l-6 6H22Z" fill="#ffda76" stroke="#6f4428" strokeWidth="2" />
      <path d="M52 39v-6h6m-33-4h12" fill="none" stroke="#6f4428" strokeWidth="2" />
      <circle cx="46" cy="29" r="4" stroke="#b93d2e" fill="none" strokeWidth="2" />
    </svg>
  );
}

function PhotoEnvelope({ mirror }: { mirror: boolean }) {
  return (
    <svg viewBox="0 0 102 82" aria-hidden="true" className={styles.envelope} stroke="#745333" strokeWidth="3">
      <path d="M6 42l27-23q6-4 13 0l30 23v35H6Z" fill="#e6994e" />
      <g transform="rotate(-12 43 39)">
        <path d="M15 25h52v43H15z" fill="#fffdf1" />
        <image href="/images/corp/story/emoticons/thumb/hello.webp" x="20" y="24" width="38" height="38" />
      </g>
      {mirror && (
        <g className={styles.mirror}>
          <path d="M63 69l11-32" strokeWidth="11" />
          <ellipse cx="76" cy="26" rx="21" ry="23" fill="#ff9077" />
          <ellipse cx="76" cy="26" rx="15" ry="17" fill="#ace0e6" strokeWidth="2" />
          <path d="M68 26l10-10m-7 18 13-13" fill="none" stroke="#fff" />
        </g>
      )}
      <path d="M6 42l34 17 36-17v35H6Z" fill="#ffca76" />
      <path d="M7 75l27-17m41 17L46 58" fill="none" strokeWidth="2" />
      <circle cx="41" cy="60" r="7" fill="#fa8462" />
    </svg>
  );
}

export function VacancyDesk({ job, count, detail }: { job: GddooniJobId; count: number; detail: string }) {
  const { ref, visible } = useScene<HTMLDivElement>();
  return (
    <div ref={ref} className={styles.office} data-tour-hero="10" data-job={job} data-frozen={!visible}>
      <div className={styles.desks}>
        <svg aria-hidden="true" viewBox="0 0 224 102" className={styles.clones}>
          <path d="M8 94h208" stroke="#b98855" strokeWidth="3" />
          {['work', 'coffee', 'hello'].map((pose, i) => (
            <g key={pose} transform={`translate(${i * 56} 0)`}>
              <g className={styles.scoot}>
                <rect x="17" y="32" width="43" height="54" rx="13" fill="#5ba799" stroke="#2c3846" strokeWidth="2" />
                <image href={`/images/corp/story/emoticons/thumb/${pose}.webp`} x="2" y="8" width="72" height="72" />
              </g>
            </g>
          ))}
          <path d="M7 65h203v13H7zM21 78v16h8V78m154 0v16h8V78" fill="#d7995d" stroke="#513923" strokeWidth="3" />
          <g transform="translate(172 19)" stroke="#2c2a31" strokeWidth="3">
            <g className={styles.placeProp}><DeskProp job={job} /></g>
          </g>
        </svg>
        <TourCue egg="10A" label="빈 의자 방석의 눌린 자리 살펴보기" className={styles.cushion} plain>
          <Chair />
        </TourCue>
      </div>
      <div className={styles.photoNote} role="status">
        {count === 2 ? (
          <TourCue egg="10B" detail={detail} label="사진 봉투 뒤 연습용 거울 살펴보기" className={styles.rehearsal} plain>
            <PhotoEnvelope mirror /><span>봉투 뒤에 거울이?</span>
          </TourCue>
        ) : (
          <><PhotoEnvelope mirror={false} /><span>직접 넘긴 사진 <b>{count} / 2</b></span></>
        )}
      </div>
    </div>
  );
}

function Paper({ folded }: { folded: boolean }) {
  return (
    <svg aria-hidden="true" viewBox="0 0 58 68" className={styles.note}>
      <path d="M6 6h45v56H6Z" stroke="#604234" strokeWidth="3" fill="#fffdf4" />
      {folded ? (
        <g className={styles.creases} stroke="#37778a" strokeWidth="2" strokeDasharray="4 4" fill="none">
          <path d="M28 7v53M8 27L28 7l21 20M8 55L28 7l21 48" />
        </g>
      ) : <path d="M10 23V10h13" stroke="#accfd5" strokeWidth="3" fill="none" />}
    </svg>
  );
}

function PracticePaper() {
  const [folded, fold] = useClue('11B');
  const paper = useRef<HTMLSpanElement>(null);
  const returnFocus = useRef(false);
  useLayoutEffect(() => {
    if (folded && returnFocus.current) paper.current?.querySelector('button')?.focus({ preventScroll: true });
    returnFocus.current = false;
  }, [folded]);
  return (
    <span ref={paper} className={styles.paper} data-tour-paper>
      {folded ? (
        <TourCue egg="11B" label="접는 선이 생긴 연습 종이 날리기" className={styles.fold} plain>
          <Paper folded /><span>날리기</span>
        </TourCue>
      ) : (
        <button type="button" className={styles.fold} onClick={(event) => {
          returnFocus.current = document.activeElement === event.currentTarget;
          fold();
        }}>
          <Paper folded={false} /><span>종이 접기</span>
        </button>
      )}
    </span>
  );
}

function GameCrate({ finished }: { finished: boolean }) {
  return (
    <svg aria-hidden="true" className={styles.crate} viewBox="0 0 140 90" stroke="#423037" strokeWidth="3">
      <ellipse cx="70" cy="81" rx="58" ry="5" fill="#a25c2d" stroke="none" opacity=".24" />
      <g className={styles.packed}>
        <path d="M29 42h80v34H29Z" fill="#a96737" />
        <g className={styles.lever}>
          <path d="M45 60L24 28" strokeWidth="9" />
          <circle cx="22" cy="22" r="13" fill="#e85749" />
          <path d="M16 20l4-5" strokeWidth="4" stroke="#ffdcc0" />
        </g>
        <g className={styles.capsule}>
          <circle cx="66" cy="22" r="16" fill="#ffffe7" />
          <path d="M50 22a16 16 0 0 1 32 0Z" fill="#43b8a8" />
        </g>
        <g className={styles.wheel}>
          <circle cx="109" cy="27" r="20" fill="#ffc859" />
          <path d="M109 27V7a20 20 0 0 1 20 20zM109 27v20a20 20 0 0 1-20-20z" fill="#f58465" />
          <circle cx="109" cy="27" r="5" fill="#fff" />
        </g>
        <path d="M29 45h80v34H29Z" fill="#efb667" />
        <path d="M29 45H14l8-10 12 7h71l13-7 8 10h-17" fill="#ffd58b" />
        <path d="M61 46h17v32H61Z" stroke="none" fill="#ffe1a4" />
        {finished && <path d="M58 62l8 8 15-16" stroke="#91442c" fill="none" strokeWidth="5" />}
      </g>
    </svg>
  );
}

function PracticeTools() {
  return (
    <>
      <TourCue egg="11A" label="안내 그림에서 뒤틀린 넥타이 바로잡기" className={styles.tie} plain>
        <svg aria-hidden="true" viewBox="0 0 76 88">
          <path d="M4 5h68v77H4z" fill="#fffdf1" stroke="#513434" strokeWidth="3" />
          <image href="/images/corp/story/emoticons/thumb/hello.webp" x="0" y="4" width="76" height="76" />
          <path d="M14 78l4-18 12-6 9 4 10-4 11 6 4 18" fill="#487390" stroke="#302e3b" strokeWidth="2" />
          <path d="M28 55l11 23 10-23-10 4z" fill="#fff" />
          <path d="M33 57h12l-3 5 7 12-5 6-7-4 1-14Z" fill="#f46443" stroke="#602c2b" strokeWidth="2" className={styles.knot} />
        </svg>
      </TourCue>
      <PracticePaper />
    </>
  );
}

export function ApplicationDesk({ job, compact, finished }: { job: string; compact: boolean; finished: boolean }) {
  const { ref, visible } = useScene<HTMLDivElement>();
  const notice = '연습용 소품이에요. 실제 지원과는 무관해요.';
  return (
    <div ref={ref} data-tour-hero="11" className={styles.deskRoot} data-frozen={!visible}>
      {compact ? (
        <details key={String(finished)} className={styles.guide}>
          <summary className={styles.practice} data-finished={finished}>
            <GameCrate finished={finished} />
            <span className={styles.badgeCopy}>
              <strong>{job}</strong>
              <span>{finished ? '작성 후 메일 앱에서 직접 보내세요.' : '체험은 건너뛸 수 있어요.'}</span>
            </span>
            <span className={styles.handle}>연습 소품</span>
          </summary>
          <div className={styles.practice} data-finished="false">
            <span className={styles.badgeCopy}>{notice}</span>
            <PracticeTools />
          </div>
        </details>
      ) : (
        <div className={styles.practice} data-finished="false">
          <GameCrate finished={false} />
          <div className={styles.badgeCopy}><strong>{job}</strong><span>{notice}</span></div>
          <PracticeTools />
        </div>
      )}
    </div>
  );
}
