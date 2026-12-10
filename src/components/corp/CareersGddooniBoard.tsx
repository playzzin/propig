'use client';

import { useEffect, useRef, useState, type CSSProperties } from 'react';
import Link from 'next/link';
import styles from './CareersGddooniBoard.module.css';
import {
  GDDOONI_JOBS,
  type GddooniJob,
  type GddooniJobId,
} from './careersGddooni';

const TAB_COUNT = 5;
const ROTATIONS = [-2.5, 2, -1.5, 2.5];
const FX = ['zoom', 'slide', 'flip', 'drop'] as const;
const POSTER_TICK = 1100;

function usePrefersReducedMotion() {
  const [reduced, setReduced] = useState(false);
  useEffect(() => {
    const query = window.matchMedia('(prefers-reduced-motion: reduce)');
    const update = () => setReduced(query.matches);
    update();
    query.addEventListener('change', update);
    return () => query.removeEventListener('change', update);
  }, []);
  return reduced;
}

type Style = CSSProperties & Record<`--${string}`, string | number>;

export default function CareersGddooniBoard() {
  const [activeId, setActiveId] = useState<GddooniJobId>('rookie');
  const [tick, setTick] = useState(0);
  const reduced = usePrefersReducedMotion();
  useEffect(() => {
    if (reduced) return undefined;
    const id = window.setInterval(() => {
      if (!document.hidden) setTick((value) => value + 1);
    }, POSTER_TICK);
    return () => window.clearInterval(id);
  }, [reduced]);
  const [torn, setTorn] = useState<Record<string, number[]>>({});
  // 지원 창구에서 '공고 다시 보기'로 돌아오면 그 공고를 펼쳐 둔다
  useEffect(() => {
    const frameId = window.requestAnimationFrame(() => {
      const id = new URLSearchParams(window.location.search).get('job');
      const job = GDDOONI_JOBS.find((item) => item.id === id);
      if (!job) return;
      setActiveId(job.id);
      window.requestAnimationFrame(() => sheetRef.current?.scrollIntoView({ block: 'start' }));
    });
    return () => window.cancelAnimationFrame(frameId);
  }, []);
  const sheetRef = useRef<HTMLDivElement>(null);
  const active = (GDDOONI_JOBS.find((job) => job.id === activeId) ?? GDDOONI_JOBS[0]) as GddooniJob;

  const select = (id: GddooniJobId) => {
    setActiveId(id);
    if (window.matchMedia('(max-width: 860px)').matches) {
      window.requestAnimationFrame(() => sheetRef.current?.scrollIntoView({ behavior: 'smooth', block: 'start' }));
    }
  };

  const tear = (id: GddooniJobId, index: number) => {
    setTorn((current) => {
      const list = current[id] ?? [];
      if (list.includes(index)) return current;
      return { ...current, [id]: [...list, index] };
    });
  };

  return (
    <section className={styles.board} aria-labelledby="careers-title">
      <header className={styles.head}>
        <div className={styles.headCopy}>
          <p className={styles.kicker}>그뚠상사 · 상시 대규모 채용</p>
          <h1 id="careers-title" className={styles.title}>
            <span>열정만 가져오세요.</span>
            <span className={styles.titleHot}>월급은… 같이 찾아봐요.</span>
          </h1>
          <p className={styles.lead}>
            장시간 노동, 저임금, 쓸데없는 복지. 대신 <b>세상에서 제일 재미있게</b> 일합니다.
            공고를 눌러 보고, 쪽지도 뜯어 가고, 마음에 드는 공고가 있으면 지원하기로 넘어오세요.
          </p>
        </div>
        <dl className={styles.stats}>
          <div><dt>오늘 지원자</dt><dd>0<small>명</small></dd></div>
          <div><dt>오늘 퇴사자</dt><dd>2<small>명</small></dd></div>
          <div><dt>사장</dt><dd>1<small>명 (겸 전 직원)</small></dd></div>
          <div data-hot><dt>여자친구</dt><dd>0<small>명 · 급구</small></dd></div>
        </dl>
      </header>

      <div className={styles.cork}>
        <p className={styles.corkLabel}>그뚠상사 구인 게시판 <span>쪽지는 마음껏 뜯어 가세요</span></p>
        <ul className={styles.posters}>
          {GDDOONI_JOBS.map((job, index) => (
            <Poster
              key={job.id}
              job={job}
              index={index}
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
        <JobSheet key={active.id} job={active} reduced={reduced} />
      </div>

      <Link href={`/corp/careers/apply?job=${active.id}`} className={styles.applyRoad}>
        <span className={styles.applyRoadKicker}>보고 있는 공고 · {active.title}</span>
        <strong>이 공고로 지원하러 가기 →</strong>
        <small className={styles.applyRoadNote}>마음에 드는 공고를 들고 지원하기로 넘어가세요. 나머지는 거기서 알려 드려요.</small>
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
  frame,
  torn,
  onSelect,
  onTear,
}: {
  job: GddooniJob;
  index: number;
  active: boolean;
  frame: number;
  torn: number[];
  onSelect: () => void;
  onTear: (tab: number) => void;
}) {
  const left = TAB_COUNT - torn.length;
  const style: Style = { '--c': job.color, '--ink': job.ink, '--rot': `${ROTATIONS[index % ROTATIONS.length]}deg`, '--i': index };
  return (
    <li className={styles.poster} style={style} data-active={active || undefined} data-special={job.id === 'girlfriend' || undefined}>
      <span className={styles.pin} aria-hidden="true" />
      <button type="button" className={styles.posterHit} aria-pressed={active} onClick={onSelect}>
        <span className={styles.stamp}>{job.tag}</span>
        <span className={styles.posterImage}>
          {job.frames.map((item, k) => (
            <img
              key={item.src}
              src={item.src}
              alt=""
              loading={k === 0 ? 'eager' : 'lazy'}
              decoding="async"
              data-visible={k === frame || undefined}
              data-fx={FX[k % FX.length]}
            />
          ))}
          <span key={frame} className={styles.posterCaption}>{job.frames[frame]?.caption}</span>
          <span className={styles.posterDots} aria-hidden="true">
            {job.frames.map((item, k) => <i key={item.src} data-on={k === frame || undefined} />)}
          </span>
        </span>
        <span className={styles.posterKicker}>모집 부문</span>
        <strong className={styles.posterTitle}>{job.title}</strong>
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
            disabled={torn.includes(tab)}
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

function JobSheet({ job, reduced }: { job: GddooniJob; reduced: boolean }) {
  const [real, setReal] = useState(false);
  const [slide, setSlide] = useState(0);
  const [hold, setHold] = useState(false);
  const style: Style = { '--c': job.color, '--ink': job.ink };

  useEffect(() => {
    if (reduced || hold) return undefined;
    const id = window.setInterval(() => {
      if (!document.hidden) setSlide((value) => (value + 1) % job.frames.length);
    }, 3200);
    return () => window.clearInterval(id);
  }, [reduced, hold, job.frames.length]);

  const current = job.frames[slide];
  return (
    <article className={styles.sheet} style={style} aria-labelledby="job-sheet-title">
      <div
        className={styles.sheetGallery}
        onMouseEnter={() => setHold(true)}
        onMouseLeave={() => setHold(false)}
        onFocus={() => setHold(true)}
        onBlur={() => setHold(false)}
      >
        <div className={styles.sheetImage}>
          {job.frames.map((item, k) => (
            <img
              key={item.src}
              src={item.src}
              alt={k === slide ? `${job.title} 그뚠이: ${item.caption}` : ''}
              data-visible={k === slide || undefined}
              data-fx={FX[k % FX.length]}
            />
          ))}
          <span className={styles.sheetStamp}>{job.tag}</span>
          <span key={slide} className={styles.sheetCaption}>
            <b>{String(slide + 1).padStart(2, '0')}</b>{current?.caption}
          </span>
          {!reduced && !hold ? <i key={`bar-${slide}`} className={styles.sheetTimer} aria-hidden="true" /> : null}
        </div>
        <div className={styles.thumbs} role="group" aria-label="공고 사진 넘기기">
          {job.frames.map((item, k) => (
            <button key={item.src} type="button" aria-pressed={k === slide} aria-label={item.caption} onClick={() => setSlide(k)}>
              <img src={item.src} alt="" loading="lazy" />
            </button>
          ))}
        </div>
      </div>
      <div className={styles.sheetBody}>
        <p className={styles.sheetKicker}>그뚠상사 모집 부문 No.{String(GDDOONI_JOBS.indexOf(job) + 1).padStart(3, '0')}</p>
        <h2 id="job-sheet-title" className={styles.sheetTitle}>{job.title} 모집</h2>
        <dl className={styles.sheetTable}>
          <div><dt>급여</dt><dd>{job.salary}</dd></div>
          <div><dt>근무</dt><dd>{job.hours}</dd></div>
          <div><dt>복지</dt><dd>{job.perk}</dd></div>
          <div><dt>마감</dt><dd>{job.closing}</dd></div>
        </dl>
        <Link href={`/corp/careers/apply?job=${job.id}`} className={styles.sheetApply}>
          <span className={styles.sheetApplyStamp} aria-hidden="true">지원</span>
          <span>
            <strong>{job.id === 'girlfriend' ? '용기 내서 지원서 내기 🌹' : '이 공고에 지원서 내기'}</strong>
            <small>옆방 지원 창구에서 면접관 그뚠이가 직접 읽어요 →</small>
          </span>
        </Link>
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
              <button type="button" role="switch" aria-checked={real} className={styles.switch} onClick={() => setReal((value) => !value)}>
                <span>{real ? '현실' : '공고'}</span>
              </button>
            </div>
            <ul className={styles.flips} data-real={real || undefined}>
              {job.translations.map((line, index) => (
                <li key={line.ad} style={{ '--i': index } as Style}>
                  <span className={styles.flipInner}>
                    <span className={styles.flipFront}>“{line.ad}”</span>
                    <span className={styles.flipBack}>{line.real}</span>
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
