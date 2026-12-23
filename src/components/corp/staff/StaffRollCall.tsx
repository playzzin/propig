import { Mail, Megaphone, RotateCcw } from 'lucide-react';
import Image from 'next/image';
import { useEffect, useMemo, useRef, useState, type KeyboardEvent, type RefObject, type SyntheticEvent } from 'react';
import { useQuietMotion, useScene } from '../motion/Motion';
import { DIVISIONS, type Division, type Person } from '../staffDirectory';
import common from '../StaffGddooniExperience.module.css';
import { Face, TEAM_PEOPLE, type Style } from './StaffShared';
import { StaffSprite, useStaffDelay, useStaffMobile, useStaffPreload } from './StaffSprite';
import styles from './StaffRollCall.module.css';

type Phase = 'enter' | 'ready' | 'call' | 'bow' | 'late' | 'done';

function Flap({ value }: { value: number }) {
  return <strong className={styles.flap}><span key={value}>{value}</span></strong>;
}

// On a cold connection the large portrait atlas can arrive after the first answer.
// Keep the small neutral face until the entire tile is available, including on return.
function revealPortrait(event: SyntheticEvent<HTMLUListElement>) {
  const image = event.target;
  if (!(image instanceof HTMLImageElement)) return;
  const portrait = image.parentElement;
  if (!portrait?.classList.contains(styles.photo)) return;
  void image.decode().then(() => portrait.setAttribute('data-loaded', ''), () => {});
}

function useGridColumns() {
  const grid = useRef<HTMLUListElement>(null);
  const [columns, setColumns] = useState(1);
  useEffect(() => {
    const element = grid.current;
    if (!element) return;
    const measure = () => setColumns(getComputedStyle(element).gridTemplateColumns.split(/\s+/).length);
    const resize = new ResizeObserver(measure);
    measure();
    resize.observe(element);
    return () => resize.disconnect();
  }, []);
  return { grid, columns };
}

function Hall({ hallRef, started, walkers, phase, play, arrived, name }: {
  hallRef: RefObject<HTMLDivElement | null>; started: boolean; walkers: number;
  phase: Phase; play: boolean; arrived: number; name?: string;
}) {
  const late = phase === 'done';
  return (
    <div ref={hallRef} className={styles.hall} data-motion-scene data-phase={started ? phase : 'waiting'}>
      <div className={styles.board}>
        <div>출근 <Flap value={arrived} /> <small>/100</small></div>
        <div data-late={late || undefined}>지각 <Flap value={Number(late)} /></div>
        <b aria-live="polite">
          {late ? '사장님 · 사람이라서' : phase === 'enter' ? '출근 중' : phase === 'call' ? '점호 중' :
            phase === 'bow' ? '전원 인사!' : phase === 'late' ? '잠깐, 한 명 더…' : '전원 출근'}
        </b>
      </div>
      <div className={styles.passage} aria-hidden="true">
        <div className={styles.door}><i /></div>
        {started && phase === 'enter' && Array.from({ length: walkers }, (_, i) => (
          <div key={i} className={styles.march} style={{ '--n': i } as Style}>
            <StaffSprite src="commute" repeat ms={2050} size="var(--walker)" play={play} />
          </div>
        ))}
        {phase === 'late' && <div className={styles.runner}>
          <StaffSprite src="run" ms={1340} size={93} play={play} />
        </div>}
        {phase !== 'enter' && phase !== 'late' && <div className={styles.cue}>
          <span>{phase === 'call' ? (name ? name + '!' : '마지막 대답은?') :
            phase === 'bow' ? '오늘도 잘 부탁합니다!' : late ? '늦어서 미안합니다…' : '분신들, 다 왔나?'}</span>
          <StaffSprite src={late ? 'bow' : 'yes'} size={90} play={false} />
        </div>}
      </div>
    </div>
  );
}

function DepartmentLetter({ division }: { division?: Division }) {
  const Prop = division?.icon ?? Mail;
  const pose = (name: string) => (
    <Image src={`/images/corp/story/emoticons/thumb/${name}.webp`} width={192} height={192}
      unoptimized alt="" draggable={false} />
  );
  return (
    <div className={styles.delivery} data-tour-hero="04" data-motion-scene
      data-routed={division ? '' : undefined} style={{ '--paper': division?.accent ?? '#ffda76' } as Style}>
      <div className={styles.relay} aria-hidden="true">
        <span>{pose('work')}</span>
        <span>{pose('think')}</span>
        <span className={styles.reader}>{pose('ok')}{division && pose('shock')}</span>
        <div className={styles.envelope}>
          <div className={styles.document}>
            <Prop strokeWidth={2.7} />
            <i /><i />
          </div>
          <svg viewBox="0 0 70 54" stroke="#17253c" fill="#ffdb74" strokeLinejoin="round" strokeWidth="3">
            <path d="M2 21 34 2 68 21V52H2Z" fill="#e9a44b" />
            <path d="M2 21 34 39 68 21V52H2Z" />
            <path d="M4 52 27 36M66 52 44 36" />
          </svg>
        </div>
      </div>
      <div className={styles.task}>
        <span className={styles.badge} aria-hidden="true"><Prop size={26} /></span>
        <p>
          <strong>{division ? `${division.label}에 도착한 업무` : '사내 우편'}</strong>
          <span>{division?.head.responsibilities[0] ?? '부서를 고르면 그 팀의 업무가 담긴 봉투가 도착해요.'}</span>
        </p>
      </div>
    </div>
  );
}

export function StaffRollCall({ onDivisionColor }: { onDivisionColor: (color?: string) => void }) {
  const { ref, visible } = useScene<HTMLElement>();
  const { ref: hallRef, seen: started } = useScene<HTMLDivElement>(0.6);
  useStaffPreload(hallRef, 'commute', 'yes', 'bow', 'run');
  const { grid, columns } = useGridColumns();
  const reduced = useQuietMotion();
  const [filter, setFilter] = useState<string>('all');
  const [cursor, setCursor] = useState(0);
  const [active, setActive] = useState<{ division: Division; person: Person } | null>(null);
  const dossierRef = useRef<HTMLDialogElement>(null);
  const openerRef = useRef<HTMLButtonElement>(null);
  const directoryRef = useRef<HTMLDivElement>(null);

  useEffect(() => {
    // 주소를 직접 열면 공개 메뉴가 준비되는 동안 명단이 잠시 숨겨져 있을 수 있다.
    const directory = directoryRef.current;
    if (!directory) return;
    const restore = () => {
      if (window.location.hash !== '#staff-directory' || !directory.clientWidth) return;
      observer.disconnect();
      directory.focus({ preventScroll: true });
      directory.scrollIntoView({ block: 'start', behavior: 'instant' });
    };
    const observer = new ResizeObserver(restore);
    const onHashChange = (event: HashChangeEvent) => {
      const previous = new URL(event.oldURL);
      if (!location.hash && previous.hash === '#staff-directory' && previous.pathname === location.pathname) {
        const page = directory.closest('main');
        page?.querySelector<HTMLAnchorElement>('a[href="#staff-directory"]')?.focus({ preventScroll: true });
        page?.scrollTo({ top: 0, behavior: 'instant' });
      } else restore();
    };
    if (window.location.hash === '#staff-directory') observer.observe(directory);
    window.addEventListener('hashchange', onHashChange);
    return () => {
      observer.disconnect();
      window.removeEventListener('hashchange', onHashChange);
    };
  }, []);

  useEffect(() => {
    const dossier = dossierRef.current;
    if (active && dossier && !dossier.open) dossier.showModal();
  }, [active]);

  const closeDossier = () => {
    dossierRef.current?.close();
    setActive(null);
    openerRef.current?.focus({ preventScroll: true });
  };
  const list = useMemo(() => TEAM_PEOPLE.filter((item) => filter === 'all' || item.division.id === filter), [filter]);
  const department = DIVISIONS.find(division => division.id === filter);
  const mobile = useStaffMobile();
  const [{ phase, tick }, setStep] = useState<{ phase: Phase; tick: number }>({ phase: 'enter', tick: 0 });
  const move = (phase: Phase, tick = 0) => setStep({ phase, tick });
  const live = (started || phase !== 'enter') && visible && !active;
  const count = list.length;
  const idle = phase === 'ready' || phase === 'done';
  const speed = count > 20 ? 84 : 150;
  const width = count > 20 ? 5 : 3;
  const perRow = department ? columns : 5;
  const waves = Math.ceil(count / perRow);
  // Keep the same running time at both desktop widths. A ten-seat column spans two ticks.
  const byColumn = !mobile && count === TEAM_PEOPLE.length;
  const ticksPerColumn = byColumn ? waves / columns : 1;
  const waveStep = mobile ? 240 : 160;
  const span = mobile ? 2 : 3;
  const duration = { enter: 214, call: speed, bow: waveStep, late: 1550, done: 0, ready: 0 }[phase];
  useStaffDelay(live && !idle, reduced ? 0 : duration, phase + tick, () => {
    if (reduced) move(phase === 'enter' ? 'ready' : 'done');
    else if (phase === 'enter' && tick >= 21) move('ready');
    else if (phase === 'call' && tick >= count + width - 2) move('bow');
    else if (phase === 'bow' && tick >= waves + span - 2) move('late');
    else if (phase === 'late') move('done');
    else move(phase, tick + 1);
  });
  const filledSteps = Math.floor(tick / ticksPerColumn) * ticksPerColumn;
  const arrived = phase === 'enter' ? Math.min(filledSteps * 5, TEAM_PEOPLE.length) : TEAM_PEOPLE.length;
  const selectDivision = (next: string) => {
    setFilter(next);
    onDivisionColor(DIVISIONS.find(item => item.id === next)?.accent);
    setCursor(0);
    move('ready');
  };
  const navigate = (event: KeyboardEvent<HTMLButtonElement>, index: number) => {
    if (event.altKey || event.ctrlKey || event.metaKey) return;
    const destinations: Record<string, number> = {
      ArrowUp: index - columns, ArrowDown: index + columns,
      ArrowLeft: index - 1, ArrowRight: index + 1, Home: 0, End: count - 1,
    };
    const next = destinations[event.key];
    if (next === undefined) return;
    event.preventDefault();
    grid.current?.querySelectorAll('button')[Math.min(count - 1, Math.max(0, next))]?.focus();
  };
  return (
    <section ref={ref} id="staff-roll" tabIndex={-1} aria-labelledby="staff-roll-title" className={styles.roll}>
      <header className={common.sectionHead}>
        <p>MORNING ROLL CALL</p>
        <h2 id="staff-roll-title">아침 점호 · AI 팀장 {TEAM_PEOPLE.length}명</h2>
        <span>출근 도장은 자동입니다. 아래에서 부서를 고르면 그 부서만 점호합니다.</span>
      </header>
      <Hall hallRef={hallRef} started={started} walkers={mobile ? 4 : 7}
        phase={phase} play={live} arrived={arrived} name={list[tick]?.person.name} />
      <div className={styles.toolbar}>
        <button type="button" className={styles.call} aria-disabled={!idle} onClick={() => {
          if (idle) move(reduced ? 'done' : 'call');
        }}>
          <Megaphone size={18} aria-hidden="true" />
          {phase === 'enter' ? '출근 중…' : phase === 'ready' ? '점호 시작' : phase === 'call' ?
            `점호 중 · ${Math.min(tick + 1, count)}/${count}` : phase === 'done' ? '다시 부르기' : '점호 마무리'}
        </button>
        <p role="status">{phase === 'done' ? `출석 ${count}/${count} 완료! 지각 1 (사장님 · 사람이라서)` :
          phase === 'call' ? '이름을 부르면 손을 들어 주세요.' : phase === 'late' ? '사장님은 지금 출근 중입니다.' :
          phase === 'bow' ? '분신 일동, 차렷. 인사!' : 'AI 팀장의 지각 사유는 서버 점검뿐.'}</p>
        <button className={styles.replay} type="button" aria-label="출근 장면 다시 보기"
          onClick={() => { selectDivision('all'); if (!reduced) move('enter'); }} disabled={!idle}>
          <RotateCcw size={16} aria-hidden="true" /> 출근 다시 보기
        </button>
      </div>
      <div ref={directoryRef} id="staff-directory" className={common.directory} tabIndex={-1}
        onFocus={() => { if (phase === 'enter') move('ready'); }}>
        <h3>부서별 직원 찾기</h3>
        <div className={styles.chips} role="group" aria-label="부서 필터">
          <button type="button" aria-pressed={filter === 'all'} onClick={() => selectDivision('all')}>전체</button>
          {DIVISIONS.map((division) => (
            <button key={division.id} type="button" aria-pressed={filter === division.id} style={{ '--accent': division.accent } as Style} onClick={() => selectDivision(division.id)}>
              {division.label}
            </button>
          ))}
        </div>
        <p className={common.directoryCount}>
          <strong role="status">{department?.label ?? '전체 부서'} · {count}명</strong>
          <span>얼굴을 누르면 인사기록카드가 열립니다. 방향키로도 이동할 수 있어요.</span>
        </p>
        <DepartmentLetter key={filter} division={department} />
      </div>
      <ul ref={grid} onLoadCapture={revealPortrait} className={`${styles.grid} ${common.profiles}`} data-phase={phase}
        aria-label="직원 명단" data-filtered={filter !== 'all' || undefined}>
        {list.map((item, i) => {
          const { person, division } = item;
          const group = byColumn ? (i % columns) * ticksPerColumn : Math.floor(i / perRow);
          const here = phase !== 'enter' || group < filledSteps;
          const answering = phase === 'call' && tick >= i && tick < i + width;
          const bowing = phase === 'bow' && tick >= group && tick < group + span;
          const called = phase === 'call' ? i <= tick : ['bow', 'late', 'done'].includes(phase);
          return (
            <li data-motion-scene key={person.id} style={{ '--accent': division.accent } as Style}
                data-here={here || undefined} data-called={called || undefined}>
              <button type="button" aria-label={`${person.name} · ${person.role}`} title={person.name + ' · ' + person.role}
                tabIndex={cursor === i ? 0 : -1} aria-haspopup="dialog"
                onFocus={() => setCursor(i)} onKeyDown={event => navigate(event, i)}
                onClick={event => { openerRef.current = event.currentTarget; setActive(item); }}>
                {here && <Face className={styles.photo} photoIndex={person.photoIndex} name="" accent={division.accent} />}
                {(answering || bowing) && <StaffSprite className={styles.reply} src={answering ? 'yes' : 'bow'}
                  play={live} seq={answering ? 'hold3' : 'loop'} ms={answering ? width * speed : waveStep * span} size="100%" />}
                <b>{person.name}</b>
                {filter !== 'all' && <small>{person.role}</small>}
                {here && phase === 'enter' && <i className={styles.arrival} aria-hidden="true">출근</i>}
                {answering && <i className={styles.bubble} aria-hidden="true">네!</i>}
              </button>
            </li>
          );
        })}
      </ul>
      <a href="#staff-directory" className={common.backToDirectory}>부서 필터로 돌아가기 ↑</a>
      {active ? (
        <dialog
          ref={dossierRef}
          className={styles.dossierBackdrop}
          aria-labelledby="dossier-title"
          onCancel={(event) => { event.preventDefault(); closeDossier(); }}
          onClick={(event) => { if (event.target === event.currentTarget) closeDossier(); }}
        >
          <div className={styles.dossier} style={{ '--accent': active.division.accent } as Style}>
            <span className={styles.dossierStamp} aria-hidden="true">AI 분신</span>
            <Face photoIndex={active.person.photoIndex} name={active.person.name} size={120} accent={active.division.accent} />
            <div>
              <p className={styles.cardRole}>인사기록카드 · {active.division.label}</p>
              <h3 id="dossier-title">{active.person.name}</h3>
              <dl>
                <div><dt>소속</dt><dd>{active.division.label} · {active.person.role}</dd></div>
                <div><dt>직책</dt><dd>팀장 (부하 직원 0명)</dd></div>
                <div><dt>입사</dt><dd>복제 버튼 누른 날</dd></div>
                <div><dt>특이사항</dt><dd>사장님과 얼굴이 같음</dd></div>
              </dl>
              <ul>{active.person.responsibilities.map((line) => <li key={line}>{line}</li>)}</ul>
              <button type="button" onClick={closeDossier}>닫기</button>
            </div>
          </div>
        </dialog>
      ) : null}
    </section>
  );
}
