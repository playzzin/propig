'use client';

import { useEffect, useState, type CSSProperties } from 'react';
import styles from './PartnershipGddooniBoard.module.css';
import { CHEMISTRY_QUIZ, MOU_CLAUSES, PARTNER_IMAGES, PARTNER_WANTED, getPartnerMailto, type PartnerWanted } from './partnershipGddooni';
import type { PartnershipChapterId } from './PartnershipHubExperience';

type Style = CSSProperties & Record<`--${string}`, string | number>;

const TAB_COUNT = 5;
const ROTATIONS = [-2.5, 2, -1.5, 2.5];

export default function PartnershipGddooniBoard({ chapter, scrollOnLoad, productName, onChapterChange }: {
  chapter: PartnershipChapterId;
  scrollOnLoad: boolean;
  productName?: string;
  onChapterChange: (chapter: PartnershipChapterId) => void;
}) {
  const [torn, setTorn] = useState<Record<string, number[]>>({});
  const active = PARTNER_WANTED.find((item) => item.id === chapter) ?? (PARTNER_WANTED[0] as PartnerWanted);

  useEffect(() => {
    if (!scrollOnLoad) return undefined;
    const frame = window.requestAnimationFrame(() => document.getElementById('partnership-sheet')?.scrollIntoView({ block: 'start' }));
    return () => window.cancelAnimationFrame(frame);
  }, [scrollOnLoad]);

  const select = (id: PartnershipChapterId) => {
    onChapterChange(id);
    const reduced = window.matchMedia('(prefers-reduced-motion: reduce)').matches;
    window.requestAnimationFrame(() => document.getElementById('partnership-sheet')?.scrollIntoView({ behavior: reduced ? 'auto' : 'smooth', block: 'start' }));
  };

  const tear = (id: string, tab: number) =>
    setTorn((current) => {
      const list = current[id] ?? [];
      return list.includes(tab) ? current : { ...current, [id]: [...list, tab] };
    });

  return (
    <section id="partnership-board" tabIndex={-1} className={styles.board} aria-labelledby="partnership-board-title">
      <header className={styles.head}>
        <div className={styles.headCopy}>
          <p className={styles.kicker}>그뚠상사 · 제휴 구함 게시판</p>
          <h2 id="partnership-board-title" className={styles.title}>
            <span>같이 할 사람, 진짜로 구합니다.</span>
            <span className={styles.titleHot}>망해도 웃으면서.</span>
          </h2>
          <p className={styles.lead}>
            사업·광고·투자·후원, 그뚠이 혼자 다 해 봤습니다. 이제 <b>같이 할 사람</b>이 필요합니다. 포스터를 눌러 조건을 보고, 쪽지도 뜯어 가세요.
          </p>
        </div>
        <dl className={styles.stats}>
          <div><dt>오늘 제휴 문의</dt><dd>0<small>건</small></dd></div>
          <div><dt>오늘 망한 사업</dt><dd>1<small>건</small></dd></div>
          <div><dt>그뚠이</dt><dd>1<small>명 (겸 전 직원)</small></dd></div>
          <div data-hot><dt>남은 컵라면</dt><dd>3<small>개 · 급구</small></dd></div>
        </dl>
      </header>

      <div className={styles.cork}>
        <p className={styles.corkLabel}>그뚠상사 제휴 구함 <span>쪽지는 마음껏 뜯어 가세요</span></p>
        <ul className={styles.posters}>
          {PARTNER_WANTED.map((item, index) => {
            const tornList = torn[item.id] ?? [];
            const left = TAB_COUNT - tornList.length;
            return (
              <li
                key={item.id}
                className={styles.poster}
                style={{ '--c': item.color, '--ink': item.ink, '--rot': `${ROTATIONS[index % ROTATIONS.length]}deg`, '--i': index } as Style}
                data-active={item.id === active.id || undefined}
              >
                <span className={styles.pin} aria-hidden="true" />
                <button type="button" className={styles.posterHit} data-partner-id={item.id} aria-controls="partnership-sheet" aria-pressed={item.id === active.id} onClick={() => select(item.id)}>
                  <span className={styles.stamp}>{item.tag}</span>
                  <span className={styles.posterImage}><img src={item.image} alt="" loading={index < 2 ? 'eager' : 'lazy'} /></span>
                  <span className={styles.posterKicker}>{item.label}</span>
                  <strong className={styles.posterTitle}>{item.wanted}</strong>
                  <span className={styles.posterSpecs}>
                    {item.specs.map((spec) => <span key={spec.label}><b>{spec.label}</b>{spec.value}</span>)}
                  </span>
                  <span className={styles.posterMore}>제휴 조건 자세히 보기 →</span>
                </button>
                <div className={styles.tabs} aria-label={`${item.wanted} 연락처 쪽지`}>
                  {Array.from({ length: TAB_COUNT }, (_, tab) => (
                    <button key={tab} type="button" className={styles.tab} data-torn={tornList.includes(tab) || undefined} disabled={tornList.includes(tab)} aria-label={`연락처 쪽지 ${tab + 1} 뜯기`} onClick={() => tear(item.id, tab)}>
                      {item.tabLabel}
                    </button>
                  ))}
                  {left === 0 ? <span className={styles.soldOut}>쪽지 완판! 인기 제휴 🔥</span> : null}
                  {tornList.length > 0 && left > 0 ? <span key={tornList.length} className={styles.tearToast}>찌익! 연락은… 기다릴게요</span> : null}
                </div>
              </li>
            );
          })}
        </ul>
      </div>

      <PartnerSheet key={active.id} item={active} index={PARTNER_WANTED.indexOf(active)} productName={productName} />

      <div className={styles.duo}>
        <ChemistryTest />
        <MouContract productName={productName} partner={active} />
      </div>

      <div className={styles.ending}>
        <img src={PARTNER_IMAGES.fail} alt="셔터 내린 가게 앞에서 컵라면을 먹으며 엄지를 든 그뚠이" loading="lazy" />
        <div>
          <p className={styles.endingKicker}>그뚠이의 제휴 철학</p>
          <h3>망해도 웃으면서,<br />그래도 같이 해볼래요?</h3>
          <p>사업·광고·투자·후원 중 이름을 못 정했어도 괜찮습니다. 완벽한 제안서보다 진짜 고민 한 줄이면 충분합니다.</p>
          <a className={styles.cta} href={getPartnerMailto({ productName })}>
            <span className={styles.ctaStamp} aria-hidden="true">제휴</span>
            <span><strong>일단 이야기부터 시작하기</strong><small>이메일 앱이 열리고 다섯 줄 질문이 준비됩니다 →</small></span>
          </a>
        </div>
      </div>

      <p className={styles.disclaimer}>
        ※ 이 게시판의 문구는 그뚠이식 패러디입니다. 실제 제휴·광고·투자·후원은 역할과 조건, 비용, 기간을 서면으로 먼저 맞추고 진행합니다.
        이메일은 자동 전송되지 않으며, 이메일 앱에서 직접 보내야 전달됩니다.
      </p>
    </section>
  );
}

function PartnerSheet({ item, index, productName }: { item: PartnerWanted; index: number; productName?: string }) {
  const [real, setReal] = useState(false);
  return (
    <article id="partnership-sheet" className={styles.sheet} style={{ '--c': item.color, '--ink': item.ink } as Style} aria-labelledby="partnership-sheet-title">
      <div className={styles.sheetGallery}>
        <div className={styles.sheetImage}>
          <img src={item.image} alt={`${item.wanted} 그뚠이: ${item.caption}`} />
          <span className={styles.sheetStamp}>{item.tag}</span>
          <span className={styles.sheetCaption}>{item.caption}</span>
        </div>
        <div className={styles.sheetMeeting}>
          <img src={PARTNER_IMAGES.meeting} alt="" loading="lazy" />
          <p>미팅 전날 그뚠이는 거울 앞에서 넥타이와 싸웁니다. <b>편하게 오세요.</b></p>
        </div>
      </div>
      <div className={styles.sheetBody}>
        <p className={styles.sheetKicker}>그뚠상사 제휴 구함 No.{String(index + 1).padStart(3, '0')}</p>
        <h3 id="partnership-sheet-title" className={styles.sheetTitle}>{item.label} · {item.wanted}</h3>
        <dl className={styles.sheetTable}>
          {item.specs.map((spec) => <div key={spec.label}><dt>{spec.label}</dt><dd>{spec.value}</dd></div>)}
          <div><dt>마감</dt><dd>{item.closing}</dd></div>
        </dl>
        <a className={styles.cta} href={getPartnerMailto({ partner: item, productName })}>
          <span className={styles.ctaStamp} aria-hidden="true">제안</span>
          <span><strong>{item.cta}</strong><small>이메일 앱이 열리고 다섯 줄 질문이 준비됩니다 →</small></span>
        </a>
        <div className={styles.sheetLists}>
          <section><h4>그뚠이가 드리는 것</h4><ul>{item.gives.map((line) => <li key={line}>{line}</li>)}</ul></section>
          <section><h4>이런 파트너 찾아요</h4><ul>{item.wants.map((line) => <li key={line}>{line}</li>)}</ul></section>
          <section><h4>우대 사항</h4><ul>{item.prefers.map((line) => <li key={line}>{line}</li>)}</ul></section>
        </div>
        <div className={styles.translator}>
          <div className={styles.translatorHead}>
            <h4>제안서 → 현실 번역기</h4>
            <button type="button" role="switch" aria-checked={real} className={styles.switch} onClick={() => setReal((value) => !value)}>
              <span>{real ? '현실' : '제안서'}</span>
            </button>
          </div>
          <ul className={styles.flips} data-real={real || undefined}>
            {item.translations.map((line, i) => (
              <li key={line.ad} style={{ '--i': i } as Style}>
                <span className={styles.flipInner}>
                  <span className={styles.flipFront}>“{line.ad}”</span>
                  <span className={styles.flipBack}>{line.real}</span>
                </span>
              </li>
            ))}
          </ul>
        </div>
      </div>
    </article>
  );
}

function ChemistryTest() {
  const [answers, setAnswers] = useState<(boolean | null)[]>(() => CHEMISTRY_QUIZ.map(() => null));
  const answered = answers.filter((value) => value !== null).length;
  const done = answered === CHEMISTRY_QUIZ.length;
  const score = answers.reduce((sum, value, i) => sum + (value !== null && value === CHEMISTRY_QUIZ[i]?.good ? 20 : 0), 0);
  const result = score >= 80
    ? { image: PARTNER_IMAGES.deal, title: '천생연분! 바로 미팅 잡죠', text: '그뚠이가 벌써 도장을 꺼냈습니다. 콜라도 흔들어 놨어요.' }
    : score >= 40
      ? { image: PARTNER_IMAGES.meeting, title: '가능성 있음 · 커피 한 잔부터', text: '그뚠이가 넥타이 매는 연습을 시작했습니다. 일단 만나 봐요.' }
      : { image: PARTNER_IMAGES.fail, title: '망해도 웃으면서 · 그래도 얘기는 해 봐요', text: '궁합은 낮지만, 그뚠이는 원래 궁합 낮은 사업도 다 해 봤습니다.' };

  return (
    <div className={styles.game} data-game="chemistry">
      <header><p>GAME 01</p><h3>제휴 궁합 테스트</h3></header>
      <ol className={styles.quiz}>
        {CHEMISTRY_QUIZ.map((item, i) => (
          <li key={item.q}>
            <span>{item.q}</span>
            <div role="group" aria-label={`${i + 1}번 답`}>
              <button type="button" aria-pressed={answers[i] === true} onClick={() => setAnswers((list) => list.map((v, k) => (k === i ? true : v)))}>예</button>
              <button type="button" aria-pressed={answers[i] === false} onClick={() => setAnswers((list) => list.map((v, k) => (k === i ? false : v)))}>아니오</button>
            </div>
          </li>
        ))}
      </ol>
      {done ? (
        <div key={score} className={styles.quizResult} role="status">
          <img src={result.image} alt="" />
          <div>
            <b>궁합 {score}%</b>
            <strong>{result.title}</strong>
            <p>{result.text}</p>
          </div>
        </div>
      ) : (
        <p className={styles.gameNote} aria-live="polite">{answered} / {CHEMISTRY_QUIZ.length} 답변 · 다 고르면 그뚠이가 궁합을 봐 드려요.</p>
      )}
      <button type="button" className={styles.gameButton} onClick={() => setAnswers(CHEMISTRY_QUIZ.map(() => null))} disabled={answered === 0}>
        {done ? '다시 테스트하기' : '처음부터 다시'}
      </button>
    </div>
  );
}

function MouContract({ productName, partner }: { productName?: string; partner: PartnerWanted }) {
  const [checked, setChecked] = useState<boolean[]>(() => MOU_CLAUSES.map(() => false));
  const [stamped, setStamped] = useState(false);
  const count = checked.filter(Boolean).length;
  const ready = count === MOU_CLAUSES.length;
  const toggleStamp = () => {
    if (stamped) {
      setStamped(false);
      setChecked(MOU_CLAUSES.map(() => false));
    } else {
      setStamped(true);
    }
  };

  return (
    <div className={styles.game} data-game="mou" data-stamped={stamped || undefined}>
      <header><p>GAME 02</p><h3>농담 MOU 도장 찍기</h3></header>
      <div className={styles.mou}>
        <p className={styles.mouTitle}>그뚠상사 제휴 양해각서 <small>(농담 버전)</small></p>
        <ol>
          {MOU_CLAUSES.map(([title, text], i) => (
            <li key={title}>
              <label>
                <input type="checkbox" checked={checked[i]} onChange={() => setChecked((list) => list.map((v, k) => (k === i ? !v : v)))} disabled={stamped} />
                <span><b>제{i + 1}조 ({title})</b>{text}</span>
              </label>
            </li>
          ))}
        </ol>
        <p className={styles.mouSign}><span>갑: 그뚠상사 대표 그뚠이 <i>(인)</i></span><span>을: 당신 <i>{stamped ? '(쾅)' : '(  )'}</i></span></p>
        {stamped ? <span className={styles.mouStamp} aria-hidden="true">체결</span> : null}
      </div>
      {stamped ? (
        <div className={styles.quizResult} role="status">
          <img src={PARTNER_IMAGES.deal} alt="" />
          <div>
            <b>MOU 체결 (농담)</b>
            <strong>그뚠이가 콜라를 터뜨렸습니다 🎉</strong>
            <p>이제 진짜 이야기를 나눌 차례예요. <a href={getPartnerMailto({ partner, productName, extra: ['농담 MOU: 5개 조항 모두 동의 · 도장 쾅'] })}>진짜 제안 보내기 →</a></p>
          </div>
        </div>
      ) : (
        <p className={styles.gameNote}>조항 {count} / {MOU_CLAUSES.length} 동의 · 다 동의하면 도장을 찍을 수 있어요.</p>
      )}
      <button type="button" className={styles.gameButton} onClick={toggleStamp} disabled={!ready && !stamped}>
        {stamped ? '계약 파기하고 다시 (농담)' : ready ? '을 도장 쾅!' : `조항 ${MOU_CLAUSES.length - count}개 남음`}
      </button>
    </div>
  );
}
