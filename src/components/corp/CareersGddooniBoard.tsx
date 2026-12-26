'use client';

import { useEffect, useRef, useState, type CSSProperties } from 'react';
import Link from 'next/link';
import { getCareerTrack } from '@/constants/careersExperience';
import { useNearbyArt, useQuietMotion, useScene } from './motion/Motion';
import { useArrival } from './tour/Tour';
import { OfficeBadge } from './CorpGuide';
import { CareerFacts, CareersBrief, fields } from './CareersBrief';
import { JobPin, useDiscoveryPair, VacancyDesk } from './tour/WorkshopExtras';
import styles from './CareersGddooniBoard.module.css';
import {
  GDDOONI_JOBS,
  JOB_TO_TRACK,
  takeBoardReturn,
  type BoardReturn,
  type GddooniJob,
  type GddooniJobId,
} from './careersGddooni';

const TAB_COUNT = 5;
const ROTATIONS = [-2.5, 2, -1.5, 2.5];
const FX = ['zoom', 'slide', 'flip', 'drop'] as const;
const POSTER_TICK = 1100;
type Style = CSSProperties & Record<`--${string}`, string | number>;

export default function CareersGddooniBoard() {
  const badgeColor = useArrival('jobs');
  const [activeId, setActiveId] = useState<GddooniJobId>('rookie');
  const [ready, setReady] = useState(false);
  const [tick, setTick] = useState(0);
  const reduced = useQuietMotion();
  const { ref: posterRef, visible: postersVisible } = useScene<HTMLUListElement>();
  const [postersPaused, setPostersPaused] = useState(false);
  useEffect(() => {
    if (reduced || !postersVisible || postersPaused) return undefined;
    const id = window.setInterval(() => {
      if (!document.hidden) setTick((value) => value + 1);
    }, POSTER_TICK);
    return () => window.clearInterval(id);
  }, [reduced, postersVisible, postersPaused]);
  const [torn, setTorn] = useState<Record<string, number[]>>({});
  const sheetRef = useRef<HTMLDivElement>(null);
  const [photoIndex, setPhotoIndex] = useState(0);

  useEffect(() => {
    let frame = window.requestAnimationFrame(() => {
      const saved = takeBoardReturn();
      const params = new URLSearchParams(window.location.search);
      const openBrief = params.get('track') === 'open';
      const id = openBrief ? 'girlfriend' : params.get('job') ?? saved?.job;
      const job = GDDOONI_JOBS.find((item) => item.id === id);
      setReady(true);
      if (!job) return;
      setActiveId(job.id);
      if (saved?.job === job.id && Number.isInteger(saved.photo) && job.frames[saved.photo]) setPhotoIndex(saved.photo);
      frame = window.requestAnimationFrame(() => {
        const main = sheetRef.current?.closest('main');
        if (main && saved?.job === job.id && Number.isFinite(saved.top)) {
          main.scrollTop = saved.top;
          main.querySelector<HTMLElement>(saved.brief ? '[data-apply-brief]' : saved.road ? '[data-apply-road]' : '[data-apply-sheet]')?.focus({ preventScroll: true });
        } else if (!openBrief) {
          sheetRef.current?.scrollIntoView({ block: 'start' });
          sheetRef.current?.querySelector('h2')?.focus({ preventScroll: true });
        }
      });
    });
    return () => window.cancelAnimationFrame(frame);
  }, []);

  const rememberSheet = (source: 'road' | 'brief' | 'sheet') => {
    const top = sheetRef.current?.closest('main')?.scrollTop ?? 0;
    const careerSheet: BoardReturn = { job: activeId, photo: photoIndex, top, road: source === 'road', brief: source === 'brief' };
    window.history.replaceState({ ...window.history.state, careerSheet }, '');
  };
  const active = (GDDOONI_JOBS.find((job) => job.id === activeId) ?? GDDOONI_JOBS[0]) as GddooniJob;

  const select = (id: GddooniJobId, reveal = true) => {
    const url = new URL(window.location.href);
    if (id === 'girlfriend' && !reveal) {
      url.searchParams.delete('job');
      url.searchParams.set('track', 'open');
    } else {
      url.searchParams.delete('track');
      url.searchParams.set('job', id);
    }
    window.history.replaceState({ ...window.history.state, careerSheet: null }, '', url);
    if (id !== activeId) setPhotoIndex(0);
    setActiveId(id);
    if (!reveal) return;
    window.requestAnimationFrame(() => {
      sheetRef.current?.scrollIntoView({ block: 'start', behavior: 'instant' });
      sheetRef.current?.querySelector('h2')?.focus({ preventScroll: true });
    });
  };

  const tear = (id: GddooniJobId, index: number) => {
    setTorn((current) => {
      const list = current[id] ?? [];
      if (list.includes(index)) return current;
      return { ...current, [id]: [...list, index] };
    });
  };

  return (
    <section className={styles.board} aria-labelledby="careers-title" aria-busy={!ready}>
      <header className={styles.head} data-motion-scene>
        <div className={styles.headCopy}>
          <p className={styles.kicker}>
            그뚠상사 · 채용정보
            {badgeColor && <OfficeBadge blank color={badgeColor} />}
          </p>
          <h1 id="careers-title" className={styles.title}>
            <span>열정만 가져오세요.</span>
            <span className={styles.titleHot}>월급은… 같이 찾아봐요.</span>
          </h1>
          <p className={styles.lead}>
            운영·콘텐츠·제품 분야의 <b>인재풀 지원과 협업 제안</b>을 받아요.
            새로운 역할도 이메일로 제안해 주세요.
          </p>
        </div>
        <CareersBrief active={active} ready={ready}
          onSelect={id => select(id, false)}
          onDetails={() => select(active.id)}
          onApply={() => rememberSheet('brief')} />
      </header>

      <div className={styles.cork}>
        <div className={styles.corkTop} data-motion-scene>
          <div>
            <h2 className={styles.corkLabel}>그뚠상사 구인 게시판</h2>
            <p className={styles.corkNote}>급여·근무 조건과 숫자는 농담이에요. 쪽지는 마음껏 뜯어 가세요.</p>
            {ready && !reduced && (
              <button type="button" className={styles.galleryToggle} onClick={() => setPostersPaused(value => !value)}>
                {postersPaused ? '포스터 재생' : '포스터 일시정지'}
              </button>
            )}
          </div>
          <dl className={styles.stats}>
            <div><dt>오늘 지원자</dt><dd>0<small>명</small></dd></div>
            <div><dt>오늘 퇴사자</dt><dd>2<small>명</small></dd></div>
            <div><dt>사장</dt><dd>1<small>명 (겸 전 직원)</small></dd></div>
            <div data-hot><dt>여자친구</dt><dd>0<small>명 · 급구</small></dd></div>
          </dl>
        </div>
        <ul ref={posterRef} className={styles.posters} data-motion-scene>
          {GDDOONI_JOBS.map((job, index) => (
            <Poster
              key={job.id}
              job={job}
              index={index}
              ready={ready}
              active={job.id === activeId}
              frame={Math.floor((tick + index) / 4) % job.frames.length}
              torn={torn[job.id] ?? []}
              onSelect={() => select(job.id)}
              onTear={(tab) => tear(job.id, tab)}
            />
          ))}
        </ul>
      </div>

      <div ref={sheetRef} className={styles.sheetAnchor}>
        <JobSheet key={active.id} ready={ready} job={active} reduced={reduced} slide={photoIndex} onPhoto={setPhotoIndex} onApply={() => rememberSheet('sheet')} />
      </div>

      <Link href={`/corp/careers/apply?job=${active.id}`} className={styles.applyRoad} data-motion-scene data-apply-road onNavigate={() => rememberSheet('road')}>
        <span className={styles.applyRoadKicker}>보고 있는 공고 · {active.title}</span>
        <strong>{active.id === 'girlfriend' ? '여자친구 패러디 체험하기' : '이 공고로 지원하러 가기'} →</strong>
        <small className={styles.applyRoadNote}>{active.id === 'girlfriend' ? '면접부터 운명 뽑기까지, 재미로 즐기는 체험이에요.' : '지원서 작성 후 이메일 앱에서 직접 보내 주세요.'}</small>
      </Link>

      <p className={styles.disclaimer}>
        ※ 이 게시판의 공고는 그뚠이식 패러디입니다. 실제 채용 시에는 역할·급여·근무 조건을 서면으로 먼저 맞추고
        법정 근로조건을 지킵니다. 어디서든 임금 문제가 생기면 고용노동부 고객상담센터 <b>1350</b>.
      </p>
    </section>
  );
}

function Poster({
  job,
  index,
  active,
  ready,
  frame,
  torn,
  onSelect,
  onTear,
}: {
  job: GddooniJob;
  index: number;
  active: boolean;
  ready: boolean;
  frame: number;
  torn: number[];
  onSelect: () => void;
  onTear: (tab: number) => void;
}) {
  const left = TAB_COUNT - torn.length;
  const style: Style = { '--c': job.color, '--ink': job.ink, '--rot': `${ROTATIONS[index % ROTATIONS.length]}deg`, '--i': index };
  return (
    <li className={styles.poster} data-motion-scene style={style} data-active={active || undefined} data-special={job.id === 'girlfriend' || undefined}>
      <span className={styles.pin} aria-hidden="true" />
      <button type="button" id={`poster-${job.id}`} disabled={!ready} className={styles.posterHit} aria-label={`${job.title} 공고 자세히 보기`} aria-controls="job-sheet-title" aria-pressed={active} onClick={onSelect}>
        <span className={styles.posterImage}>
          <img
            key={`photo-${frame}`}
            src={job.frames[frame].src}
            alt=""
            decoding="async"
            loading={index === 0 && frame === 0 ? 'eager' : 'lazy'}
            fetchPriority={index === 0 && frame === 0 ? 'high' : 'auto'}
            data-visible
            data-fx={FX[frame % FX.length]}
            onError={(event) => { event.currentTarget.style.visibility = 'hidden'; }}
          />
          <span className={styles.photoFallback}>사진 없이 공고 보기 →</span>
          <span key={`caption-${frame}`} className={styles.posterCaption}>{job.frames[frame]?.caption}</span>
          <span className={styles.posterDots} aria-hidden="true">
            {job.frames.map((item, k) => <i key={item.src} data-on={k === frame || undefined} />)}
          </span>
        </span>
        <span className={styles.posterKicker}>{job.id === 'girlfriend' ? '패러디 체험' : getCareerTrack(JOB_TO_TRACK[job.id]).label}</span>
        <span className={styles.posterName}>
          <strong className={styles.posterTitle}>{job.title}</strong>
          <span className={styles.stamp}>{job.tag}</span>
        </span>
        <span className={styles.posterSpecs}>
          <span><b>급여</b>{job.salary}</span>
          <span><b>근무</b>{job.hours}</span>
          <span><b>복지</b>{job.perk}</span>
        </span>
        <span className={styles.posterMore}>공고 자세히 보기 →</span>
      </button>
      <div className={styles.tabs} aria-label={`${job.title} 연락처 쪽지`}>
        {Array.from({ length: TAB_COUNT }, (_, tab) => (
          <button
            key={tab}
            type="button"
            className={styles.tab}
            data-torn={torn.includes(tab) || undefined}
            disabled={!ready || torn.includes(tab)}
            aria-label={`연락처 쪽지 ${tab + 1} 뜯기`}
            onClick={() => onTear(tab)}
          >
            {job.tabLabel}
          </button>
        ))}
        {left === 0 ? <span className={styles.soldOut}>쪽지 완판! 인기 공고 🔥</span> : null}
        {torn.length > 0 && left > 0 ? <span key={torn.length} className={styles.tearToast}>찌익! 연락은… 기다릴게요</span> : null}
      </div>
    </li>
  );
}

function JobSheet({ job, ready, reduced, slide, onPhoto, onApply }: {
  job: GddooniJob;
  ready: boolean;
  reduced: boolean;
  slide: number;
  onPhoto: (index: number) => void;
  onApply: () => void;
}) {
  const track = getCareerTrack(JOB_TO_TRACK[job.id]);
  const [real, setReal] = useState(false);
  const [paused, setPaused] = useState(slide !== 0);
  const photos = useDiscoveryPair('10B');
  const showPhoto = (index: number) => {
    setPaused(true);
    photos.record(index);
    onPhoto(index);
  };
  const { ref: galleryRef, visible } = useScene<HTMLDivElement>();
  const { ref: thumbsRef, near } = useNearbyArt<HTMLDivElement>();
  const [failedPhoto, setFailedPhoto] = useState<string>();
  const [hold, setHold] = useState(false);
  const style: Style = { '--c': job.color, '--ink': job.ink };

  useEffect(() => {
    if (reduced || hold || paused || !visible) return;
    const id = window.setInterval(() => {
      if (!document.hidden) onPhoto((slide + 1) % job.frames.length);
    }, 3200);
    return () => window.clearInterval(id);
  }, [reduced, hold, paused, visible, job.frames.length, onPhoto, slide]);

  const current = job.frames[slide];
  return (
    <article className={styles.sheet} style={style} aria-labelledby="job-sheet-title">
      <div className={styles.sheetHeader}>
        <div>
          <p className={styles.sheetKicker}>{job.id === 'girlfriend' ? '패러디 체험' : `인재풀 · ${track.label}`}</p>
          <h2 id="job-sheet-title" className={styles.sheetTitle} tabIndex={-1}>{job.title} 모집</h2>
        </div>
        <button type="button" disabled={!ready} onClick={() => {
          const poster = document.getElementById(`poster-${job.id}`);
          poster?.focus({ preventScroll: true });
          poster?.scrollIntoView({ block: 'center', behavior: 'instant' });
        }}>↑ 공고 목록</button>
      </div>
      <div className={styles.sheetBody} onMouseEnter={() => setHold(true)} onMouseLeave={() => setHold(false)}
        onFocus={() => setHold(true)} onBlur={() => setHold(false)}>
        {job.id === 'girlfriend' ? (
          <p className={styles.requirements}>
            재미로 즐기는 모의 면접이에요. 함께할 업무를 제안하려면
            {' '}<Link href="/corp/careers/apply?track=open">새 역할 제안서</Link>를 작성해 주세요.
          </p>
        ) : (
          <>
            <CareerFacts job={job} />
            <p className={styles.requirements}>{track.summary} {track.mission}</p>
          </>
        )}
        <Link href={`/corp/careers/apply?job=${job.id}`} className={styles.sheetApply} data-apply-sheet onNavigate={onApply}>
          <span className={styles.sheetApplyStamp} aria-hidden="true">{job.id === 'girlfriend' ? '체험' : '지원'}</span>
          <span>
            <strong>{job.id === 'girlfriend' ? '여자친구 패러디 체험하기' : `${job.title} 공고로 지원하기`} →</strong>
            <small>{job.id === 'girlfriend' ? '모의 면접 · 서류 20종 · 그뚠이 연애법' : `${track.label} · 인재풀 및 협업 제안`}</small>
          </span>
        </Link>
      </div>
      <div ref={galleryRef} className={styles.sheetGallery} data-motion-scene>
        <div className={styles.sheetImage} onMouseEnter={() => setHold(true)} onMouseLeave={() => setHold(false)}>
          {failedPhoto === current.src ? (
            <div className={styles.photoFallback}>
              사진을 불러오지 못했어요.
              <button type="button" className={styles.galleryToggle} onClick={() => setFailedPhoto(undefined)}>다시 불러오기</button>
            </div>
          ) : (
            <img
              key={current.src}
              src={current.src}
              alt={`${job.title} 그뚠이: ${current.caption}`}
              loading="eager"
              decoding="async"
              data-visible
              data-fx={FX[slide % FX.length]}
              onError={() => { setPaused(true); setFailedPhoto(current.src); }}
            />
          )}
          <span className={styles.sheetStamp}><JobPin job={job.id} />{job.tag}</span>
          <span key={slide} className={styles.sheetCaption}>
            <b>{String(slide + 1).padStart(2, '0')}</b>{current?.caption}
          </span>
          {!reduced && visible && !hold && !paused ? <i key={`bar-${slide}`} className={styles.sheetTimer} aria-hidden="true" /> : null}
        </div>
        <div ref={thumbsRef} className={styles.thumbs} role="group" aria-label="공고 사진 넘기기" onFocus={() => setHold(true)} onBlur={() => setHold(false)}>
          {job.frames.map((item, k) => (
            <button
              key={item.src}
              type="button"
              disabled={!ready}
              aria-pressed={k === slide}
              aria-label={`${k + 1} / ${job.frames.length} · ${item.caption}`}
              onClick={() => showPhoto(k)}
              onKeyDown={(event) => {
                const last = job.frames.length - 1;
                const keys: Record<string, number> = {
                  ArrowRight: (k + 1) % job.frames.length,
                  ArrowLeft: (k + last) % job.frames.length,
                  Home: 0,
                  End: last,
                };
                const target = keys[event.key];
                if (target === undefined) return;
                event.preventDefault();
                showPhoto(target);
                event.currentTarget.parentElement?.querySelectorAll('button')[target]?.focus();
              }}
            >
              <span aria-hidden="true">{k + 1}</span>
              {near && <img src={item.src} alt="" loading="lazy" onError={(event) => { event.currentTarget.style.visibility = 'hidden'; }} />}
            </button>
          ))}
        </div>
        {ready && !reduced && (
          <button className={styles.galleryToggle} type="button" onClick={() => setPaused((value) => !value)}>
            {paused ? '사진 자동 넘김 재생' : '사진 자동 넘김 정지'}
          </button>
        )}
        <VacancyDesk job={job.id} count={photos.count} detail={fields[job.id].work} />
      </div>
      <div className={styles.sheetBody}>
        <p className={styles.parody}>그뚠이의 패러디 공고 · 아래 내용은 모두 농담이에요.</p>
        <dl className={styles.sheetTable}>
          <div><dt>급여</dt><dd>{job.salary}</dd></div>
          <div><dt>근무</dt><dd>{job.hours}</dd></div>
          <div><dt>복지</dt><dd>{job.perk}</dd></div>
          <div><dt>마감</dt><dd>{job.closing}</dd></div>
        </dl>
        <div className={styles.sheetLists}>
          <section><h3>담당 업무</h3><ul>{job.duties.map((item) => <li key={item}>{item}</li>)}</ul></section>
          <section><h3>자격 요건</h3><ul>{job.requires.map((item) => <li key={item}>{item}</li>)}</ul></section>
          <section><h3>우대 사항</h3><ul>{job.prefers.map((item) => <li key={item}>{item}</li>)}</ul></section>
        </div>
        {job.skills ? (
          <div className={styles.skills}>
            <h3>보유 기술 레벨</h3>
            <ul>
              {job.skills.map((skill, index) => (
                <li key={skill.name} style={{ '--lv': `${skill.level}%`, '--i': index } as Style} data-low={skill.level < 20 || undefined}>
                  <span>{skill.name}</span>
                  <i />
                  <b>Lv.{skill.level}</b>
                </li>
              ))}
            </ul>
          </div>
        ) : null}
        {job.id === 'girlfriend' ? null : (
          <div className={styles.translator}>
            <div className={styles.translatorHead}>
              <h3>공고 → 현실 번역기</h3>
              <button type="button" role="switch" aria-label="패러디 공고 현실 번역" aria-checked={real} className={styles.switch} onClick={() => setReal((value) => !value)}>
                <span>{real ? '현실' : '공고'}</span>
              </button>
            </div>
            <ul className={styles.flips} data-real={real || undefined}>
              {job.translations.map((line, index) => (
                <li key={line.ad} style={{ '--i': index } as Style}>
                  <span className={styles.flipInner}>
                    <span className={styles.flipFront} aria-hidden={real}>“{line.ad}”</span>
                    <span className={styles.flipBack} aria-hidden={!real}>{line.real}</span>
                  </span>
                </li>
              ))}
            </ul>
          </div>
        )}
      </div>
    </article>
  );
}
