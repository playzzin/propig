'use client';

import { useEffect, useState, type CSSProperties } from 'react';
import styles from './CareersGddooniBoard.module.css';
import Image from 'next/image';
import { PLEDGES, type GddooniJobId, type JobCovenant } from './careersGddooni';
import { art, editions } from './careersFate';
import pledgeStyles from './CareersFate.module.css';

type Style = CSSProperties & Record<`--${string}`, string | number>;

const EPILOGUE_ID = 'epilogue';

/** 직무별 채용 전 각서 — 여자친구는 그뚠이 연애법, 나머지는 신입·경력·기술 각서 */
export default function CareersCovenantBook({
  covenant,
  onProgress,
}: {
  covenant: JobCovenant;
  onProgress?: (agreed: number, total: number) => void;
}) {
  const total = covenant.chapters.reduce((sum, chapter) => sum + chapter.articles.length, 0);
  const [chapterId, setChapterId] = useState<string>(covenant.chapters[0]?.id ?? EPILOGUE_ID);
  const [agreed, setAgreed] = useState<number[]>([]);
  const [slam, setSlam] = useState(0);
  const chapter = covenant.chapters.find((item) => item.id === chapterId);
  const count = agreed.length;
  const percent = Math.round((count / total) * 100);
  const verdict =
    count === total
      ? covenant.verdicts.all
      : count >= Math.ceil(total / 2)
        ? covenant.verdicts.half
        : count > 0
          ? covenant.verdicts.some
          : covenant.verdicts.none;

  useEffect(() => {
    onProgress?.(count, total);
  }, [count, total, onProgress]);

  const open = (id: string) => {
    setChapterId(id);
    setSlam((value) => value + 1);
  };
  const toggle = (no: number) =>
    setAgreed((list) => (list.includes(no) ? list.filter((item) => item !== no) : [...list, no]));
  const agreeAll = () => {
    setAgreed(covenant.chapters.flatMap((item) => item.articles.map((article) => article.no)));
    setSlam((value) => value + 1);
  };

  const titleId = `covenant-title-${covenant.jobId}`;
  return (
    <section
      className={styles.law}
      aria-labelledby={titleId}
      data-done={count === total || undefined}
      data-covenant={covenant.jobId}
      style={{ '--law-accent': covenant.accent, '--law-soft': covenant.soft, '--tabs': covenant.chapters.length + 1 } as Style}
    >
      <header className={styles.lawHead}>
        <div className={styles.lawCover}>
          <p>{covenant.kicker}</p>
          <h2 id={titleId}>{covenant.title}</h2>
          <span>전 {covenant.chapters.length}장 · {total}조 · 부칙</span>
        </div>
        <span key={slam} className={styles.gavel} aria-hidden="true">{covenant.gavel}</span>
        <div className={styles.lawScore}>
          <p>{covenant.scoreLabel} <b>{count}</b> / {total}</p>
          <div className={styles.lawMeter}><span style={{ '--p': `${percent}%` } as Style} /></div>
          <strong key={verdict} aria-live="polite">{verdict}</strong>
          <div className={styles.lawActions}>
            <button type="button" onClick={agreeAll}>{covenant.allLabel}</button>
            <button type="button" onClick={() => setAgreed([])} disabled={count === 0}>{covenant.resetLabel}</button>
          </div>
        </div>
      </header>

      <div className={styles.lawTabs} role="group" aria-label={`${covenant.title} 장 선택`}>
        {covenant.chapters.map((item) => {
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
                      <span className={styles.articleStamp} aria-hidden="true">{on ? covenant.stampOn : covenant.stampOff}</span>
                    </button>
                  </li>
                );
              })}
            </ol>
            <p className={styles.lawHint}>{covenant.hint}</p>
          </>
        ) : (
          <div className={styles.epilogue}>
            <div className={styles.epilogueHearts} aria-hidden="true">
              {Array.from({ length: 12 }, (_, i) => <i key={i} style={{ '--i': i } as Style} />)}
            </div>
            <p className={styles.epilogueLabel}>{covenant.epilogueTitle}</p>
            <blockquote>
              {covenant.epilogue.map((line, index) => (
                <span key={line} style={{ '--i': index } as Style}>{line}</span>
              ))}
            </blockquote>
            <p className={styles.epilogueSign}>{covenant.sign}</p>
          </div>
        )}
      </div>
    </section>
  );
}

export function PledgeChecklist({ onReadyChange }: { onReadyChange?: (ready: boolean) => void }) {
  const [checked, setChecked] = useState<boolean[]>(() => PLEDGES.map(() => false));
  const count = checked.filter(Boolean).length;
  const ready = count === PLEDGES.length;
  const percent = Math.round((count / PLEDGES.length) * 100);
  useEffect(() => {
    onReadyChange?.(ready);
  }, [ready, onReadyChange]);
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
        <button type="button" className={styles.realLink} onClick={() => setChecked(PLEDGES.map(() => true))} disabled={ready}>
          {ready ? '각오 지수 100%! 이제 지원서만 남았어요' : `각오 ${PLEDGES.length - count}개 남음 · 한 번에 다 체크하기`}
        </button>
      </div>
    </div>
  );
}

export function BossPledge({ job }: { job: GddooniJobId }) {
  const [marks, setMarks] = useState([false, false]);
  const signed = marks.every(Boolean);
  return (
    <fieldset className={pledgeStyles.pledge}>
      <legend>그뚠이 사장 각서 · 선택</legend>
      <p>사장에게 지킬 각오가 있는지 확인해 주세요. 도장 없이도 지원할 수 있어요.</p>
      {editions[job].promises.map((promise, i) => (
        <label key={promise}>
          <input type="checkbox" checked={marks[i]} onChange={() => setMarks(values => values.map((v, j) => i === j ? !v : v))} />
          {promise}
        </label>
      ))}
      <div role="status">{signed && <span><Image src={art('seal')} unoptimized width={40} height={40} alt="" /> 도장 쾅! 그뚠 사장, 약속 접수</span>}</div>
    </fieldset>
  );
}
