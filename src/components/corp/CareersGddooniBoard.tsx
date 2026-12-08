'use client';

import { useEffect, useRef, useState, type CSSProperties } from 'react';
import Link from 'next/link';
import styles from './CareersGddooniBoard.module.css';
import {
  GDDOONI_JOBS,
  GIRLFRIEND_ANSWERS,
  GIRLFRIEND_DOCUMENTS,
  HEART_DOCUMENTS,
  LADDER_ENDS,
  LADDER_STARTS,
  LOVE_LAW,
  LOVE_LAW_EPILOGUE,
  LOVE_LAW_TOTAL,
  PLEDGES,
  SALARY_REELS,
  TICKER_LINES,
  WELFARE_ITEMS,
  type GddooniJob,
  type GddooniJobId,
  type GirlfriendAnswer,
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
      <div className={styles.ticker} aria-hidden="true">
        <div className={styles.tickerTrack}>
          {[0, 1].map((copy) => (
            <span key={copy}>
              {TICKER_LINES.map((line) => (
                <b key={line}>{line}<i>★</i></b>
              ))}
            </span>
          ))}
        </div>
      </div>

      <header className={styles.head}>
        <div className={styles.headCopy}>
          <p className={styles.kicker}>그뚠상사 · 상시 대규모 채용</p>
          <h1 id="careers-title" className={styles.title}>
            <span>열정만 가져오세요.</span>
            <span className={styles.titleHot}>월급은… 같이 찾아봐요.</span>
          </h1>
          <p className={styles.lead}>
            장시간 노동, 저임금, 쓸데없는 복지. 대신 <b>세상에서 제일 재미있게</b> 일합니다.
            공고를 눌러 보고, 쪽지도 뜯어 가고, 연봉 슬롯도 당겨 보세요.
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

      <div className={styles.games}>
        <SalarySlot />
        <WelfareGacha />
        <CareerLadder />
      </div>

      <Pledge />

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
        {job.id === 'girlfriend' ? (
          <GirlfriendInterview />
        ) : (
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
      {job.id === 'girlfriend' ? <LoveLawBook /> : null}
    </article>
  );
}

function GirlfriendInterview() {
  const [answer, setAnswer] = useState<GirlfriendAnswer | null>(null);
  const [submitted, setSubmitted] = useState<string[]>([]);
  const docs = answer === 'heart'
    ? GIRLFRIEND_DOCUMENTS.filter((doc) => (HEART_DOCUMENTS as readonly string[]).includes(doc.id))
    : GIRLFRIEND_DOCUMENTS;
  const done = answer !== null && answer !== 'pretty' && docs.every((doc) => submitted.includes(doc.id));

  const choose = (next: GirlfriendAnswer) => {
    setAnswer(next);
    setSubmitted([]);
  };

  return (
    <div className={styles.interview} data-answer={answer ?? undefined}>
      <p className={styles.interviewKicker}>그뚠이 사장의 1차 면접</p>
      <h3 className={styles.interviewQ}>솔직히… 이쁘십니까?</h3>
      <div className={styles.interviewAnswers}>
        {GIRLFRIEND_ANSWERS.map((item) => (
          <button key={item.id} type="button" aria-pressed={answer === item.id} onClick={() => choose(item.id)}>
            {item.label}
          </button>
        ))}
      </div>

      {answer === 'pretty' ? (
        <div className={styles.pass} role="status">
          <div className={styles.passHearts} aria-hidden="true">
            {Array.from({ length: 10 }, (_, i) => <i key={i} style={{ '--i': i } as Style} />)}
          </div>
          <span className={styles.passStamp}>즉시 합격</span>
          <strong>서류 · 면접 전부 면제! 바로 합격입니다 💘</strong>
          <p>그뚠이가 기절했습니다. 깨어나면 컵라면 반 개 들고 연락드립니다.</p>
        </div>
      ) : null}

      {answer && answer !== 'pretty' ? (
        <div className={styles.docs} role="status">
          <strong>
            {answer === 'heart'
              ? '마음이 이쁘시다면… 서류 3종만 받겠습니다.'
              : '그렇다면 서류 전형으로 진행합니다. 아래 서류를 제출해 주세요.'}
          </strong>
          <ul>
            {docs.map((doc, index) => {
              const isIn = submitted.includes(doc.id);
              return (
                <li key={doc.id} style={{ '--i': index } as Style} data-in={isIn || undefined}>
                  <div>
                    <b>{doc.name}</b>
                    <small>{doc.note}</small>
                  </div>
                  <button type="button" disabled={isIn} onClick={() => setSubmitted((list) => [...list, doc.id])}>
                    {isIn ? '제출 완료' : '제출하기'}
                  </button>
                </li>
              );
            })}
          </ul>
          <p className={styles.docsMeter}>제출 {docs.filter((doc) => submitted.includes(doc.id)).length} / {docs.length}</p>
          {done ? (
            <p className={styles.docsResult}>서류 검토 결과… 사실 처음부터 합격이었습니다 💘</p>
          ) : (
            <p className={styles.docsNote}>※ 실제로 서류를 받지 않습니다. 버튼만 눌러 보세요.</p>
          )}
        </div>
      ) : null}
    </div>
  );
}

const EPILOGUE_ID = 'epilogue';

function LoveLawBook() {
  const [chapterId, setChapterId] = useState<string>(LOVE_LAW[0]?.id ?? EPILOGUE_ID);
  const [agreed, setAgreed] = useState<number[]>([]);
  const [slam, setSlam] = useState(0);
  const chapter = LOVE_LAW.find((item) => item.id === chapterId);
  const count = agreed.length;
  const percent = Math.round((count / LOVE_LAW_TOTAL) * 100);
  const verdict =
    count === LOVE_LAW_TOTAL
      ? '만장일치 합격! 그뚠이가 무릎을 꿇었습니다 💍'
      : count >= Math.ceil(LOVE_LAW_TOTAL / 2)
        ? '유력 후보 — 계속 심리 중'
        : count > 0
          ? '심리 진행 중…'
          : '개정 대기 중';

  const open = (id: string) => {
    setChapterId(id);
    setSlam((value) => value + 1);
  };
  const toggle = (no: number) =>
    setAgreed((list) => (list.includes(no) ? list.filter((item) => item !== no) : [...list, no]));
  const confessAll = () => {
    setAgreed(LOVE_LAW.flatMap((item) => item.articles.map((article) => article.no)));
    setSlam((value) => value + 1);
  };

  return (
    <section className={styles.law} aria-labelledby="love-law-title" data-done={count === LOVE_LAW_TOTAL || undefined}>
      <header className={styles.lawHead}>
        <div className={styles.lawCover}>
          <p>자격 요건 · 상세</p>
          <h2 id="love-law-title">그뚠이 연애법</h2>
          <span>전 7장 · {LOVE_LAW_TOTAL}조 · 부칙</span>
        </div>
        <span key={slam} className={styles.gavel} aria-hidden="true">🔨</span>
        <div className={styles.lawScore}>
          <p>해당 조항 <b>{count}</b> / {LOVE_LAW_TOTAL}</p>
          <div className={styles.lawMeter}><span style={{ '--p': `${percent}%` } as Style} /></div>
          <strong key={verdict} aria-live="polite">{verdict}</strong>
          <div className={styles.lawActions}>
            <button type="button" onClick={confessAll}>전 조항 해당 (자백)</button>
            <button type="button" onClick={() => setAgreed([])} disabled={count === 0}>다시 심리</button>
          </div>
        </div>
      </header>

      <div className={styles.lawTabs} role="group" aria-label="연애법 장 선택">
        {LOVE_LAW.map((item) => {
          const done = item.articles.filter((article) => agreed.includes(article.no)).length;
          return (
            <button key={item.id} type="button" aria-pressed={chapterId === item.id} onClick={() => open(item.id)}>
              <b>{item.label}</b>
              <span>{item.title}</span>
              <i>{done}/{item.articles.length}</i>
            </button>
          );
        })}
        <button type="button" aria-pressed={chapterId === EPILOGUE_ID} onClick={() => open(EPILOGUE_ID)} data-epilogue>
          <b>부칙</b>
          <span>마지막 조항</span>
          <i>♥</i>
        </button>
      </div>

      <div key={`${chapterId}-${slam}`} className={styles.lawPage}>
        {chapter ? (
          <>
            <h3 className={styles.lawChapter}>{chapter.label} <span>{chapter.title}</span></h3>
            <ol className={styles.articles}>
              {chapter.articles.map((article, index) => {
                const on = agreed.includes(article.no);
                return (
                  <li key={article.no} style={{ '--i': index } as Style}>
                    <button type="button" aria-pressed={on} onClick={() => toggle(article.no)} data-on={on || undefined}>
                      <span className={styles.articleNo}>제{article.no}조 <small>({article.title})</small></span>
                      <span className={styles.articleText}>{article.text}</span>
                      <span className={styles.articleStamp} aria-hidden="true">{on ? '해당' : '심리'}</span>
                    </button>
                  </li>
                );
              })}
            </ol>
            <p className={styles.lawHint}>조항을 누르면 “해당” 도장이 찍힙니다. 전 조항 해당 시 즉시 합격.</p>
          </>
        ) : (
          <div className={styles.epilogue}>
            <div className={styles.epilogueHearts} aria-hidden="true">
              {Array.from({ length: 12 }, (_, i) => <i key={i} style={{ '--i': i } as Style} />)}
            </div>
            <p className={styles.epilogueLabel}>부칙 제1조 (이 법의 목적)</p>
            <blockquote>
              {LOVE_LAW_EPILOGUE.map((line, index) => (
                <span key={line} style={{ '--i': index } as Style}>{line}</span>
              ))}
            </blockquote>
            <p className={styles.epilogueSign}>— 그뚠이, 여자친구 상시 급구 중</p>
          </div>
        )}
      </div>
    </section>
  );
}

const SLOT_LINES = [
  '축하합니다! 열정 풀코스 당첨.',
  '이 정도면 업계 평균… 의 반의반.',
  '통장은 비어도 마음은 꽉 찹니다.',
  '협상 결과: 사장님이 이겼습니다.',
  '내년엔 오를 수도 있습니다 (0에서).',
];

function SalarySlot() {
  const [indexes, setIndexes] = useState([0, 0, 0]);
  const [stopped, setStopped] = useState([true, true, true]);
  const [pulls, setPulls] = useState(0);
  const timers = useRef<number[]>([]);

  useEffect(() => () => timers.current.forEach((id) => window.clearTimeout(id)), []);

  const spinning = stopped.some((value) => !value);
  const pull = () => {
    if (spinning) return;
    const next = SALARY_REELS.map((reel) => Math.floor(Math.random() * reel.length));
    setStopped([false, false, false]);
    setPulls((value) => value + 1);
    timers.current = [0, 1, 2].map((reel) =>
      window.setTimeout(() => {
        setIndexes((current) => current.map((value, i) => (i === reel ? (next[reel] ?? 0) : value)));
        setStopped((current) => current.map((value, i) => (i === reel ? true : value)));
      }, 700 + reel * 420),
    );
  };

  const [a = 0, b = 0, c = 0] = indexes;
  const jackpot = !spinning && pulls > 0 && a === 5;
  const line = pulls === 0 ? '레버를 당겨 내 연봉을 확인하세요.' : jackpot ? '₩3,000,000 당첨! *단, 잘되면 지급.' : SLOT_LINES[(a + b * 2 + c) % SLOT_LINES.length];

  return (
    <article className={styles.game} data-game="slot">
      <header>
        <p>GAME 01</p>
        <h2>연봉 슬롯머신</h2>
      </header>
      <div className={styles.slot} data-jackpot={jackpot || undefined}>
        <div className={styles.slotLights} aria-hidden="true">{Array.from({ length: 12 }, (_, i) => <i key={i} style={{ '--i': i } as Style} />)}</div>
        <div className={styles.reels}>
          {SALARY_REELS.map((reel, reelIndex) => (
            <div key={reelIndex} className={styles.reel} data-spin={!stopped[reelIndex] || undefined}>
              <span className={styles.reelLabel}>{['기본급', '상여', '복지'][reelIndex]}</span>
              <div className={styles.reelWindow}>
                <div className={styles.reelStrip} style={{ '--idx': indexes[reelIndex] } as Style}>
                  {[...reel, ...reel].map((item, i) => <span key={`${item}-${i}`}>{item}</span>)}
                </div>
              </div>
            </div>
          ))}
        </div>
        <button type="button" className={styles.lever} onClick={pull} disabled={spinning} data-pulled={spinning || undefined} aria-label="연봉 슬롯 레버 당기기">
          <span className={styles.leverKnob} />
        </button>
      </div>
      <p className={styles.gameResult} aria-live="polite" key={`${pulls}-${spinning}`}>{spinning ? '두구두구두구…' : line}</p>
      <button type="button" className={styles.gameButton} onClick={pull} disabled={spinning}>
        {pulls === 0 ? '레버 당기기' : `한 번 더 (${pulls}회 시도)`}
      </button>
    </article>
  );
}

const RARITY_WEIGHT: Record<string, number> = { N: 50, R: 28, SR: 15, SSR: 7 };
type GachaPhase = 'idle' | 'turning' | 'drop' | 'open';

function WelfareGacha() {
  const [phase, setPhase] = useState<GachaPhase>('idle');
  const [current, setCurrent] = useState<number | null>(null);
  const [collected, setCollected] = useState<number[]>([]);
  const timers = useRef<number[]>([]);

  useEffect(() => () => timers.current.forEach((id) => window.clearTimeout(id)), []);

  const play = () => {
    if (phase === 'turning' || phase === 'drop') return;
    const total = WELFARE_ITEMS.reduce((sum, item) => sum + (RARITY_WEIGHT[item.rarity] ?? 0), 0);
    let roll = Math.random() * total;
    let picked = 0;
    for (let i = 0; i < WELFARE_ITEMS.length; i += 1) {
      roll -= RARITY_WEIGHT[WELFARE_ITEMS[i]?.rarity ?? 'N'] ?? 0;
      if (roll <= 0) { picked = i; break; }
    }
    setCurrent(picked);
    setPhase('turning');
    timers.current = [
      window.setTimeout(() => setPhase('drop'), 750),
      window.setTimeout(() => {
        setPhase('open');
        setCollected((list) => (list.includes(picked) ? list : [...list, picked]));
      }, 1500),
    ];
  };

  const item = current === null ? null : WELFARE_ITEMS[current];
  return (
    <article className={styles.game} data-game="gacha">
      <header>
        <p>GAME 02</p>
        <h2>쓸데없는 복지 뽑기</h2>
      </header>
      <div className={styles.gacha} data-phase={phase} data-rarity={item?.rarity}>
        <div className={styles.gachaDome} aria-hidden="true">
          {Array.from({ length: 9 }, (_, i) => <i key={i} style={{ '--i': i } as Style} />)}
        </div>
        <div className={styles.gachaBody} aria-hidden="true">
          <span className={styles.gachaKnob} />
          <span className={styles.gachaSlot} />
        </div>
        <span className={styles.capsule} aria-hidden="true"><i /><i /></span>
        {phase === 'open' && item ? (
          <div className={styles.prize} role="status">
            <span className={styles.prizeRarity}>{item.rarity}</span>
            <span className={styles.prizeIcon}>{item.icon}</span>
            <strong>{item.name}</strong>
            <small>{item.note}</small>
          </div>
        ) : null}
      </div>
      <ol className={styles.dex} aria-label={`복지 도감 ${collected.length}/${WELFARE_ITEMS.length}`}>
        {WELFARE_ITEMS.map((entry, i) => (
          <li key={entry.name} data-on={collected.includes(i) || undefined} title={collected.includes(i) ? entry.name : '???'}>
            {collected.includes(i) ? entry.icon : '?'}
          </li>
        ))}
      </ol>
      <button type="button" className={styles.gameButton} onClick={play} disabled={phase === 'turning' || phase === 'drop'}>
        {collected.length === WELFARE_ITEMS.length ? '도감 완성! 그래도 또 뽑기' : `복지 뽑기 (도감 ${collected.length}/${WELFARE_ITEMS.length})`}
      </button>
    </article>
  );
}

const COLS = [50, 150, 250];
const ROWS = [62, 90, 118, 146, 174, 202];
const TOP = 34;
const BOTTOM = 230;
type Rung = { row: number; left: 0 | 1 };

const DEFAULT_RUNGS: Rung[] = [
  { row: 0, left: 0 },
  { row: 1, left: 1 },
  { row: 2, left: 0 },
  { row: 4, left: 1 },
  { row: 5, left: 0 },
];

function randomRungs(): Rung[] {
  const rungs: Rung[] = [];
  ROWS.forEach((_, row) => {
    const roll = Math.random();
    if (roll < 0.42) rungs.push({ row, left: 0 });
    else if (roll < 0.84) rungs.push({ row, left: 1 });
  });
  return rungs.length >= 3 ? rungs : DEFAULT_RUNGS;
}

function tracePath(start: number, rungs: Rung[]) {
  let col = start;
  let d = `M ${COLS[col]} ${TOP}`;
  ROWS.forEach((y, row) => {
    const rung = rungs.find((item) => item.row === row);
    if (!rung) return;
    if (rung.left === col) {
      col += 1;
      d += ` V ${y} H ${COLS[col]}`;
    } else if (rung.left === col - 1) {
      col -= 1;
      d += ` V ${y} H ${COLS[col]}`;
    }
  });
  d += ` V ${BOTTOM}`;
  return { d, end: col };
}

function CareerLadder() {
  const [rungs, setRungs] = useState<Rung[]>(DEFAULT_RUNGS);
  const [play, setPlay] = useState<{ start: number; d: string; end: number; key: number } | null>(null);
  const [revealed, setRevealed] = useState(false);
  const motionRef = useRef<SVGAnimateMotionElement>(null);
  const timer = useRef<number | undefined>(undefined);

  useEffect(() => () => window.clearTimeout(timer.current), []);
  useEffect(() => {
    if (play) motionRef.current?.beginElement();
  }, [play]);

  const go = (start: number) => {
    const nextRungs = randomRungs();
    const { d, end } = tracePath(start, nextRungs);
    setRungs(nextRungs);
    setRevealed(false);
    setPlay((current) => ({ start, d, end, key: (current?.key ?? 0) + 1 }));
    window.clearTimeout(timer.current);
    timer.current = window.setTimeout(() => setRevealed(true), 2000);
  };

  const ending = play && revealed ? LADDER_ENDS[play.end] : null;
  return (
    <article className={styles.game} data-game="ladder">
      <header>
        <p>GAME 03</p>
        <h2>커리어 사다리타기</h2>
      </header>
      <div className={styles.ladder}>
        <div className={styles.ladderStarts}>
          {LADDER_STARTS.map((label, i) => (
            <button key={label} type="button" onClick={() => go(i)} aria-pressed={play?.start === i} disabled={Boolean(play) && !revealed}>
              {label}
            </button>
          ))}
        </div>
        <svg viewBox="0 0 300 260" className={styles.ladderSvg} role="img" aria-label="커리어 사다리">
          {COLS.map((x) => <line key={x} x1={x} x2={x} y1={TOP} y2={BOTTOM} className={styles.rail} />)}
          {rungs.map((rung) => (
            <line key={`${rung.row}-${rung.left}`} x1={COLS[rung.left]} x2={COLS[rung.left + 1]} y1={ROWS[rung.row]} y2={ROWS[rung.row]} className={styles.rung} />
          ))}
          {play ? (
            <g key={play.key}>
              <path d={play.d} pathLength={1} className={styles.trail} />
              <g className={styles.token}>
                <circle r="13" />
                <text textAnchor="middle" dy="5">🐷</text>
                <animateMotion ref={motionRef} dur="1.9s" begin="indefinite" fill="freeze" path={play.d} />
              </g>
            </g>
          ) : null}
        </svg>
        <div className={styles.ladderEnds}>
          {LADDER_ENDS.map((end, i) => (
            <span key={end.id} data-hit={(revealed && play?.end === i) || undefined} style={{ '--c': end.tone } as Style}>{end.label}</span>
          ))}
        </div>
      </div>
      {ending ? (
        <div className={styles.ending} style={{ '--c': ending.tone } as Style} role="status">
          <img src={ending.image} alt="" />
          <div>
            <strong>{ending.title}</strong>
            <p>{ending.text}</p>
          </div>
        </div>
      ) : (
        <p className={styles.gameResult}>{play ? '그뚠이가 사다리를 타는 중…' : '출발점을 골라 그뚠이의 커리어를 확인하세요.'}</p>
      )}
    </article>
  );
}

function Pledge() {
  const [checked, setChecked] = useState<boolean[]>(() => PLEDGES.map(() => false));
  const count = checked.filter(Boolean).length;
  const ready = count === PLEDGES.length;
  const percent = Math.round((count / PLEDGES.length) * 100);
  return (
    <div className={styles.pledge} data-ready={ready || undefined}>
      <div className={styles.pledgeHead}>
        <p>지원 전 마지막 관문</p>
        <h2>각오 체크리스트</h2>
        <div className={styles.meter} aria-label={`각오 지수 ${percent}%`}>
          <span style={{ '--p': `${percent}%` } as Style} />
          <b>각오 지수 {percent}%</b>
        </div>
      </div>
      <ul className={styles.pledgeList}>
        {PLEDGES.map((line, i) => (
          <li key={line}>
            <label>
              <input
                type="checkbox"
                checked={checked[i]}
                onChange={() => setChecked((list) => list.map((value, index) => (index === i ? !value : value)))}
              />
              <span>{line}</span>
            </label>
          </li>
        ))}
      </ul>
      <div className={styles.pledgeActions}>
        {ready ? <span className={styles.pledgeStamp}>각오 완료</span> : null}
        <Link href="/corp/careers/apply" className={styles.applyLink} aria-disabled={!ready} tabIndex={ready ? undefined : -1} onClick={(event) => { if (!ready) event.preventDefault(); }}>
          {ready ? '그래도 지원하기 →' : `각오 ${PLEDGES.length - count}개 남음`}
        </Link>
        <Link href="/corp/careers/apply" className={styles.realLink}>농담 말고 진지하게 문의하기 →</Link>
      </div>
    </div>
  );
}
