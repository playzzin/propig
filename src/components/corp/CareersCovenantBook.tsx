'use client';

import { useEffect, useState, type CSSProperties } from 'react';
import styles from './CareersGddooniBoard.module.css';
import type { JobCovenant } from './careersGddooni';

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
