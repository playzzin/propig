'use client';

import { useEffect, useRef, useState, type ChangeEvent, type CSSProperties } from 'react';
import styles from './CareersGddooniBoard.module.css';
import { GIRLFRIEND_ANSWERS, GIRLFRIEND_DOCUMENTS, type GirlfriendAnswer } from './careersGddooni';

type Style = CSSProperties & Record<`--${string}`, string | number>;
export type GirlfriendOutcome = 'pass' | 'plain' | null;
type JudgePhase = 'empty' | 'scanning' | 'ask' | 'ambiguous' | 'pass';

const SCAN_LINES = ['그뚠이 미모 판정기 가동…', '눈 비비는 중…', '안경 닦는 중…', '판정기 과열 경고!'];

/** 여자친구 1차 면접: 이쁩니다 → 사진 한 장으로 전 과정 프리패스 / 안 이쁩니다 → 서류 전형 */
export function GirlfriendInterview({ reduced, onOutcome }: { reduced: boolean; onOutcome: (outcome: GirlfriendOutcome) => void }) {
  const [answer, setAnswer] = useState<GirlfriendAnswer | null>(null);
  const [photo, setPhoto] = useState<string | null>(null);
  const [phase, setPhase] = useState<JudgePhase>('empty');
  const [scanLine, setScanLine] = useState(0);
  const timers = useRef<number[]>([]);
  const fileRef = useRef<HTMLInputElement>(null);

  useEffect(() => () => timers.current.forEach((id) => window.clearTimeout(id)), []);
  useEffect(() => () => { if (photo) URL.revokeObjectURL(photo); }, [photo]);

  const choose = (next: GirlfriendAnswer) => {
    setAnswer(next);
    onOutcome(next === 'plain' ? 'plain' : null);
  };

  const attach = (event: ChangeEvent<HTMLInputElement>) => {
    const file = event.target.files?.[0];
    event.target.value = '';
    if (!file || !file.type.startsWith('image/')) return;
    setPhoto(URL.createObjectURL(file));
    setPhase('scanning');
    setScanLine(0);
    onOutcome(null);
    timers.current.forEach((id) => window.clearTimeout(id));
    const step = reduced ? 60 : 650;
    timers.current = [
      ...SCAN_LINES.map((_, index) => window.setTimeout(() => setScanLine(index), step * index)),
      window.setTimeout(() => setPhase('ask'), step * SCAN_LINES.length),
    ];
  };

  const confirm = (sure: boolean) => {
    setPhase(sure ? 'pass' : 'ambiguous');
    onOutcome(sure ? 'pass' : null);
  };

  const switchToPlain = () => {
    setAnswer('plain');
    setPhoto(null);
    setPhase('empty');
    onOutcome('plain');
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
        <div className={styles.judge} data-phase={phase}>
          <p className={styles.judgeLead}>
            그럼 증명해 주세요. <b>사진 한 장이면 서류·각서·게임 전 과정이 면제</b>됩니다.
          </p>
          <div className={styles.judgeBody}>
            <button type="button" className={styles.photoFrame} onClick={() => fileRef.current?.click()} aria-label={photo ? '사진 다시 첨부하기' : '사진 첨부하기'}>
              {photo ? <img src={photo} alt="첨부한 사진 미리보기" /> : <span className={styles.photoEmpty}>📷<b>사진 첨부</b><small>눌러서 고르기</small></span>}
              {phase === 'scanning' ? <i className={styles.scanBeam} aria-hidden="true" /> : null}
              {phase === 'pass' ? <span className={styles.photoStamp}>프리패스</span> : null}
            </button>
            <input ref={fileRef} type="file" accept="image/*" className={styles.photoInput} onChange={attach} tabIndex={-1} aria-hidden="true" />

            <div className={styles.judgeResult} aria-live="polite">
              {phase === 'empty' ? (
                <p>왼쪽 액자를 눌러 사진을 골라 주세요.<small>사진은 이 화면에만 잠깐 보이고, 어디에도 저장·전송되지 않아요.</small></p>
              ) : null}
              {phase === 'scanning' ? <p key={scanLine} className={styles.scanText}>{SCAN_LINES[scanLine]}</p> : null}
              {phase === 'ask' ? (
                <>
                  <p><b>판정 결과: 측정 불가.</b> 그뚠이 눈이 부셔서 판정기가 멈췄습니다. 마지막으로 본인 확인만 할게요.</p>
                  <div className={styles.judgeButtons}>
                    <button type="button" onClick={() => confirm(true)}>확실히 이쁩니다 💅</button>
                    <button type="button" onClick={() => confirm(false)}>음… 애매합니다</button>
                  </div>
                </>
              ) : null}
              {phase === 'ambiguous' ? (
                <>
                  <p><b>애매하면 안 이쁨입니다.</b> (그뚠이 기준이 쓸데없이 엄격합니다) ‘안 이쁩니다’로 다시 지원해 주세요.</p>
                  <div className={styles.judgeButtons}>
                    <button type="button" onClick={switchToPlain}>안 이쁩니다로 지원하기 →</button>
                  </div>
                </>
              ) : null}
            </div>
          </div>

          {phase === 'pass' ? (
            <div className={styles.pass} role="status">
              <div className={styles.passHearts} aria-hidden="true">
                {Array.from({ length: 10 }, (_, i) => <i key={i} style={{ '--i': i } as Style} />)}
              </div>
              <span className={styles.passStamp}>프리패스 합격</span>
              <strong>서류·각서·게임 전부 면제! 바로 합격입니다 💘</strong>
              <p>그뚠이가 기절했습니다. 깨어나면 컵라면 반 개 들고 연락드립니다. ‘다음’을 누르면 바로 지원서로 갑니다.</p>
            </div>
          ) : null}
        </div>
      ) : null}

      {answer === 'plain' ? (
        <div className={styles.docsIntro} role="status">
          <strong>솔직하셔서 좋습니다. 그럼 서류 전형으로 진행합니다.</strong>
          <p>다음 단계에서 서류 20종을 제출해 주세요. 그 뒤엔 연애법 심리, 연봉 슬롯, 복지 뽑기, 커리어 룰렛, 각오 체크까지 전부 거칩니다.</p>
        </div>
      ) : null}
    </div>
  );
}

/** '안 이쁩니다' 지원자 서류 전형 20종 */
export function GirlfriendDocuments({ onDoneChange }: { onDoneChange: (done: boolean) => void }) {
  const [submitted, setSubmitted] = useState<string[]>([]);
  const total = GIRLFRIEND_DOCUMENTS.length;
  const count = submitted.length;
  const done = count === total;

  useEffect(() => {
    onDoneChange(done);
  }, [done, onDoneChange]);

  return (
    <div className={styles.docs} data-wide="">
      <strong>서류 전형 · 총 {total}종 (하나라도 빠지면 탈락입니다…라고 그뚠이가 말했습니다)</strong>
      <ul>
        {GIRLFRIEND_DOCUMENTS.map((doc, index) => {
          const isIn = submitted.includes(doc.id);
          return (
            <li key={doc.id} style={{ '--i': index } as Style} data-in={isIn || undefined}>
              <div>
                <b>{String(index + 1).padStart(2, '0')}. {doc.name}</b>
                <small>{doc.note}</small>
              </div>
              <button type="button" disabled={isIn} onClick={() => setSubmitted((list) => [...list, doc.id])}>
                {isIn ? '제출 완료' : '제출하기'}
              </button>
            </li>
          );
        })}
      </ul>
      <div className={styles.docsFoot}>
        <p className={styles.docsMeter}>제출 {count} / {total}</p>
        <button type="button" className={styles.docsAll} onClick={() => setSubmitted(GIRLFRIEND_DOCUMENTS.map((doc) => doc.id))} disabled={done}>
          {done ? '20종 제출 완료' : '한 번에 다 제출(했다 치기)'}
        </button>
      </div>
      {done ? (
        <p className={styles.docsResult}>서류 검토 결과… 20종 다 내셨네요? 이 정성이면 연애법 심리로 넘어갑니다 💘</p>
      ) : (
        <p className={styles.docsNote}>※ 실제로 서류를 받지 않습니다. 버튼만 눌러 보세요. 추가 서류는 그뚠이 기분에 따라 늘어날 수 있습니다.</p>
      )}
    </div>
  );
}
