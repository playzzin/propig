import { Lightbulb, ScanFace, Timer } from 'lucide-react';
import { memo, useCallback, useEffect, useRef, useState, type KeyboardEvent } from 'react';
import { useQuietMotion, useScene } from '../motion/Motion';
import common from '../StaffGddooniExperience.module.css';
import { StaffSprite, useStaffMobile, useStaffPreload } from './StaffSprite';
import type { Style } from './StaffShared';
import styles from './FindHumanGame.module.css';

const recordKey = 'corp.staff.find-human.best-ms.v1';
const rounds = [
  { count: 16, columns: 4, speed: 2000, line: '이 정도면 출근부 없이도 되겠는데요?' },
  { count: 36, columns: 6, speed: 2070, line: '다음은 전 직원입니다. 사람은 땀이 납니다.' },
  { count: 101, columns: 12, speed: 2700, line: '' },
];
const seconds = (ms: number) => (ms / 1000).toFixed(1) + '초';
const grade = (ms: number) => ms < 4000 ? '인사팀장급 눈썰미' : ms < 12000 ?
  '복제기보다 빠른 눈썰미' : ms < 30000 ? '내일부터 인사팀 출근!' : '혹시 AI세요?';

function bestTime(total: number, previous: number) {
  let best = Math.min(total, previous);
  try {
    const saved = Number(window.localStorage.getItem(recordKey));
    if (Number.isFinite(saved) && saved > 0) best = Math.min(best, saved);
    window.localStorage.setItem(recordKey, String(best));
  } catch { /* Records stay in memory when private browsing blocks storage. */ }
  return best;
}

function useStopwatch(active: boolean, round: number) {
  const clock = useRef({ round: -1, accrued: 0, start: 0 });
  const [elapsed, setElapsed] = useState(0);
  useEffect(() => {
    if (!active) return;
    const state = clock.current;
    if (round !== state.round) {
      state.round = round;
      state.accrued = 0;
    }
    state.start = performance.now();
    const id = window.setInterval(() => setElapsed(state.accrued + performance.now() - state.start), 100);
    return () => {
      state.accrued += performance.now() - state.start;
      window.clearInterval(id);
    };
  }, [active, round]);
  const read = useCallback(() => {
    const state = clock.current;
    return state.round !== round ? 0 : state.accrued + (active ? performance.now() - state.start : 0);
  }, [active, round]);
  return { elapsed, read, reset() { setElapsed(0); clock.current.round = -1; } };
}

// Clamp the hint to a full block, shifting left at the incomplete final row.
function inHint(i: number, answer: number, cols: number, count: number) {
  const row = Math.floor(answer / cols);
  const fullRows = Math.floor(count / cols);
  const startRow = row === fullRows ? row - 2 : Math.max(0, Math.min(row - 1, fullRows - 3));
  const lastWidth = Math.min(cols, count - (startRow + 2) * cols);
  const startCol = Math.max(0, Math.min(answer % cols - 1, lastWidth - 3));
  return Math.floor(i / cols) >= startRow && Math.floor(i / cols) < startRow + 3 &&
    i % cols >= startCol && i % cols < startCol + 3;
}

type FieldProps = {
  index: number; cols: number; answer: number; playing: boolean; visible: boolean;
  hint: boolean; misses: number[]; scan: number; target: number; select: (i: number) => void;
  navigate: (event: KeyboardEvent<HTMLButtonElement>, i: number) => void; setTarget: (i: number) => void;
};

// The clock ticks every 100 ms. Redraw seats only on moves and scan changes.
const Field = memo(function Field({ index, cols, answer, playing, visible, hint, misses, scan, target,
  select, navigate, setTarget }: FieldProps) {
  const { count, speed } = rounds[index];
  const quiet = useQuietMotion();
  return (
    <div className={styles.field} data-round={index + 1} style={{ '--cols': cols } as Style}
      role="group" aria-label={`직원 ${count}명. 방향키로 이동하고 엔터로 선택하세요.`}>
      {Array.from({ length: count }, (_, i) => {
        const human = i === answer;
        const wrong = misses.includes(i);
        const found = human && !playing;
        const flash = index === 2 && ((i + scan * 7) % count) % 37 === 0;
        return (
          <button key={i} type="button" aria-label={`직원 ${i + 1}`} aria-disabled={!playing || wrong}
            tabIndex={playing && target === i ? 0 : -1} data-wrong={wrong || undefined} data-found={found || undefined}
            data-hint={playing && hint && inHint(i, answer, cols, count) || undefined}
            data-edge={i % cols === 0 ? 'left' : i % cols === cols - 1 ? 'right' : undefined}
            onClick={() => select(i)} onFocus={() => setTarget(i)} onKeyDown={event => navigate(event, i)}>
            <StaffSprite priority={human} src={human ? 'face-human' : 'face-clone'} size="100%" seq="hold1"
              thumb={human && playing && !quiet ? 'face-clone' : undefined}
              repeat ms={human ? speed : 2200} play={playing && visible && !wrong && (human || flash)} />
            {found && (
              <svg className={styles.survivor} viewBox="0 0 88 56" aria-hidden="true">
                <path d="M14 9 33 24 44 5 55 24 74 9 68 43Q44 35 20 43Z" fill="#ffda76" stroke="#4d2d24" strokeWidth="4" strokeLinejoin="round" />
                <path d="M39 29 44 22 49 29 44 35Z" fill="#b93d2e" />
                <path d="M7 31 5 40M2 34 10 37M80 20 84 31M77 27 87 24" stroke="#fff" strokeWidth="3" strokeLinecap="round" />
              </svg>
            )}
            {playing && misses.at(-1) === i && <i aria-hidden="true">저는 AI입니다</i>}
          </button>
        );
      })}
    </div>
  );
});

function Score({ value }: { value: number }) {
  return <strong className={styles.time}><Timer aria-hidden="true" size={18} />{seconds(value)}</strong>;
}

export function FindHumanGame() {
  const { ref, visible } = useScene<HTMLElement>();
  useStaffPreload(ref, 'face-human', 'face-clone');
  const mobile = useStaffMobile();
  const quiet = useQuietMotion();
  const [index, setIndex] = useState(0);
  const [answer, setAnswer] = useState(-1);
  const [target, setTarget] = useState(0);
  const [misses, setMisses] = useState<number[]>([]);
  const [hint, setHint] = useState(false);
  const [scores, setScores] = useState<number[]>([]);
  const [best, setBest] = useState(Infinity);
  const board = useRef<HTMLDivElement>(null);
  const arcade = useRef<HTMLDivElement>(null);
  const advance = useRef<HTMLButtonElement>(null);
  const { count, columns, line } = rounds[index];
  const cols = mobile && index === 2 ? 7 : columns;
  const found = scores.length > index;
  const done = scores.length === rounds.length;
  const playing = answer >= 0 && !found;
  const clock = useStopwatch(visible && playing, index);
  const total = scores.reduce((sum, n) => sum + n, 0);
  const penalty = 2000 * misses.length;
  const hintReady = clock.elapsed >= 10000;

  function start() {
    const next = done ? 0 : scores.length;
    if (done) setScores([]);
    setIndex(next);
    setTarget(0);
    setAnswer(Math.floor(Math.random() * rounds[next].count));
    setMisses([]);
    setHint(false);
    clock.reset();
    board.current?.querySelector('button')?.focus({ preventScroll: true });
    arcade.current?.scrollIntoView({ block: 'center', behavior: 'instant' });
  }

  const { read } = clock;
  const select = useCallback((i: number) => {
    if (!playing || misses.includes(i)) return;
    if (i !== answer) {
      setMisses(prev => [...prev, i]);
      return;
    }
    const value = Math.max(1, Math.round(read())) + penalty;
    setScores(prev => [...prev, value]);
    if (index === rounds.length - 1) setBest(bestTime(total + value, best));
    advance.current?.focus({ preventScroll: true });
    arcade.current?.scrollIntoView({ block: 'center', behavior: 'instant' });
  }, [playing, misses, answer, read, penalty, index, total, best]);

  const navigate = useCallback((event: KeyboardEvent<HTMLButtonElement>, i: number) => {
    if (!playing) return;
    const moves: Record<string, number> = {
      ArrowUp: i - cols, ArrowDown: i + cols, ArrowLeft: i - 1, ArrowRight: i + 1, Home: 0, End: count - 1,
    };
    if (!(event.key in moves)) return;
    event.preventDefault();
    const next = Math.min(count - 1, Math.max(0, moves[event.key]));
    board.current?.querySelectorAll('button')[next]?.focus();
  }, [playing, cols, count]);

  return (
    <section ref={ref} id="staff-game" tabIndex={-1} aria-labelledby="staff-game-title">
      <header className={common.sectionHead}>
        <p>FIND THE HUMAN</p>
        <h2 id="staff-game-title">직원 101명 중 진짜 사람은 누구?</h2>
        <span>{quiet ? '사람만 시선을 피하고 식은땀을 흘립니다.' : '다 똑같이 생겼지만, 사람만 눈을 깜빡입니다.'}</span>
      </header>
      <div className={styles.arcade} ref={arcade} data-full={index === 2 || undefined} data-complete={done || undefined}>
        <div className={styles.console}>
          <ol className={styles.rounds} aria-label="라운드">
            {rounds.map(({ count }, n) => <li key={count} aria-current={index === n ? 'step' : undefined}>
              {n + 1}R · {count}명
            </li>)}
          </ol>
          <div className={styles.readout}>
            <Score value={scores[index] ?? clock.elapsed + penalty} />
            <span>오답 {misses.length}회 · +{penalty / 1000}초</span>
          </div>
          <div className={styles.result} role="status" aria-live="polite">
            {found ? <>
              <b>찾았다! 이 회사의 유일한 사람 · {seconds(scores[index])}</b>
              {done ? <span>총 {seconds(total)} · 최고 {seconds(best)}<br />{grade(total)}</span> : <span>{line}</span>}
            </> : playing ? <>
              <b>{misses.length ? `직원 ${misses[misses.length - 1] + 1} · 저는 AI입니다 (+2초)` : '사람 한 명을 골라 주세요.'}</b>
              <span>{hint ? '밝은 칸 안에 사람이 있어요.' : hintReady ? '힌트를 쓸 수 있어요!' : '10초 뒤에 힌트가 열립니다.'}</span>
            </> : <><b>진짜 사람 찾기</b><span>총 세 라운드, 틀릴 때마다 2초 추가!<br />방향키로 이동하고 엔터로 선택할 수 있어요.</span></>}
          </div>
          <div className={styles.controls}>
            <button type="button" ref={advance} aria-disabled={playing} onClick={() => { if (!playing) start(); }}>
              <ScanFace size={20} aria-hidden="true" />{playing ? '탐색 중' : done ? '다시 하기' : found ? '다음 라운드' : '게임 시작'}
            </button>
            <button type="button" disabled={!playing || !hintReady || hint} onClick={() => {
              setHint(true);
              board.current?.querySelector<HTMLButtonElement>('[tabindex="0"]')?.focus({ preventScroll: true });
            }}>
              <Lightbulb size={17} aria-hidden="true" />힌트
            </button>
          </div>
        </div>
        <div className={styles.board} ref={board}>
          <Field index={index} cols={cols} answer={answer} playing={playing} visible={visible}
            misses={misses} hint={hint} scan={index === 2 && !quiet ? Math.floor(clock.elapsed / 2200) : 0} target={target}
            navigate={navigate} select={select} setTarget={setTarget} />
        </div>
      </div>
    </section>
  );
}
