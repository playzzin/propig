'use client';

import Image from 'next/image';
import { useEffect, useRef, useState, type CSSProperties } from 'react';
import { useWorkshopClock } from './tour/WorkshopExtras';
import { art, capsule, conditions, editions, machines, rarity, type Machine, type Prize } from './careersFate';
import { GDDOONI_JOBS, type GddooniJobId } from './careersGddooni';
import styles from './CareersFate.module.css';

type Draw = Record<Machine, number>;
type Turn = { id: number; draw: Draw; spinning: Machine[]; target: Machine | 'all' };
const start: Draw = { pay: 0, perk: 0, path: 0 };
const duration = { pay: 1650, perk: 2090, path: 2730 };
const colors = ['#ffcc48', '#86daca', '#ff9266', '#fbf1cd', '#89bff6', '#ff9db5', '#cbef91', '#d3baff'];
const wheel = colors.map((color, i) => `${color} ${i * 45}deg ${(i + 1) * 45}deg`).join(',');
const vars = (value: Record<string, string | number>) => value as CSSProperties;

function Icon({ name, size = 64 }: { name: string; size?: number }) {
  return <Image alt="" unoptimized src={art(name)} width={size} height={size} draggable={false} />;
}

function Reels({ prizes, index, active }: { prizes: Prize[]; index: number; active: boolean }) {
  return (
    <div className={styles.slot}>
      <div className={styles.windows}>
        {[0, 1, 2].map(i => (
          <div className={styles.window} key={i}>
            <div className={styles.strip} data-filled={active} style={vars({ '--reel': i })}>
              {(active ? [3, 6, 1, 5, 2, 4, 7, 0] : [2 * i]).map(offset => (
                <Icon key={offset} name={prizes[(index + offset + (offset && active ? i : 0)) % prizes.length][0]} />
              ))}
            </div>
          </div>
        ))}
      </div>
      <div className={styles.bank}>
        <Icon name="pig" />
        {active && [0, 1, 2, 3, 4, 5].map(i => (
          <i key={i} style={vars({ '--coin': i, '--drop': (i % 3) * 26 + 9 + '%' })}><Icon name="coin" /></i>
        ))}
      </div>
    </div>
  );
}

function Capsules({ index, prize, active }: { index: number; prize: Prize; active: boolean }) {
  return (
    <div className={styles.gacha}>
      <div className={styles.dome}>
        <div className={styles.balls}>
          {['pink', 'gold', 'blue', 'blue', 'pink', 'blue', 'gold', 'pink', 'blue'].map((name, i) =>
            <Icon key={i} name={name} />)}
        </div>
      </div>
      <div className={styles.chute}><b /></div>
      {active && (
        <div className={styles.opening}>
          <div className={styles.prize}><Icon name={prize[0]} /></div>
          <span><Icon name={capsule(index)} /></span><span><Icon name={capsule(index)} /></span>
          <i>✦</i>
        </div>
      )}
    </div>
  );
}

function Wheel({ prizes, index, from }: { prizes: Prize[]; index: number; from: number }) {
  return (
    <div className={styles.wheel}>
      <div className={styles.disc} style={vars({
        '--wheel': `conic-gradient(from -22.5deg, ${wheel})`,
        '--from': -45 * from + 'deg', '--to': 1440 - 45 * index + 'deg',
      })}>
        {prizes.map(([icon, name], i) => (
          <span key={name} style={{ transform: `rotate(${45 * i}deg)` }}><Icon name={icon} /></span>
        ))}
        <b>★</b>
      </div>
      <i />
    </div>
  );
}

export function CareersGames({ job, reduced, chooseJob, apply, onReady }: {
  job: GddooniJobId;
  reduced: boolean;
  chooseJob: (value: GddooniJobId) => void;
  apply: () => void;
  onReady: (line: string) => void;
}) {
  const config = editions[job];
  const { ref, visible, after, clear } = useWorkshopClock<HTMLDivElement>();
  const [turn, setTurn] = useState<Turn>({ id: 0, draw: start, spinning: [], target: 'all' });
  const [collection, setCollection] = useState<number[]>([]);
  const [previous, setPrevious] = useState(start);
  const [reaction, setReaction] = useState(config.pose);
  const [speech, setSpeech] = useState(config.intro);
  const pending = useRef<(() => void) | null>(null);
  const busy = turn.spinning.length > 0;
  const complete = turn.id > 0 && !busy;
  const { draw } = turn;
  const card = useRef<HTMLDivElement>(null);

  // Finish an in-flight draw exactly once if the visitor turns motion off.
  useEffect(() => {
    if (!reduced || !pending.current) return;
    clear();
    pending.current();
  }, [reduced, clear]);

  function spin(target: Machine | 'all') {
    if (busy || pending.current || (!complete && target !== 'all')) return;
    if (target === 'all') ref.current?.scrollIntoView({ block: 'start', behavior: 'instant' });
    const spinning = target === 'all' ? machines : [target];
    const next = { ...draw };
    for (const key of spinning) next[key] = Math.floor(Math.random() * config[key].length);
    const result = (key: Machine) => config[key][next[key]];
    const id = turn.id + 1;
    const finish = () => {
      pending.current = null;
      setTurn({ id, draw: next, target, spinning: [] });
      if (spinning.includes('perk')) {
        setCollection(book => book.includes(next.perk) ? book : [...book, next.perk]);
      }
      const last = target === 'all' ? 'path' : target;
      setReaction(last === 'perk' ? 'sad' : last === 'pay' ? 'pigboss' : config.pose);
      setSpeech(result(last)[2]);
      onReady('[입사 운명 뽑기 · 풍자] ' + machines.map(key =>
        config.titles[key] + ' — ' + result(key)[1] + ' (' + result(key)[2] + ')').join(' / '));
    };
    setPrevious(draw);
    if (reduced) { finish(); return; }
    pending.current = finish;
    onReady('');
    setTurn({ id, draw: next, spinning, target });
    setReaction('cheer');
    setSpeech(target === 'all' ? '세 기계가 돌면 제 저금통도 바빠집니다!' : '이것만 다시! 나머지는 제가 꼭 잡고 있어요.');
    spinning.forEach((key, i) => {
      after(duration[key] + i * 260, () => {
        if (i === spinning.length - 1) { finish(); return; }
        setTurn(value => ({ ...value, spinning: value.spinning.filter(k => k !== key) }));
        setReaction(key === 'perk' ? 'sad' : 'pigboss');
        setSpeech(key === 'pay' && job === 'rookie' && next.pay === 0
          ? '연봉 두 배! 어라, 원래 연봉이 얼마였더라…'
          : result(key)[2]);
      });
    });
  }

  return (
    <div className={styles.arcade} ref={ref} data-fate={job} data-paused={!visible} data-busy={busy}>
      <div role="group" aria-label="뽑기 공고 변경" className={styles.switcher}>
        {GDDOONI_JOBS.map(item => (
          <button key={item.id} type="button" aria-pressed={job === item.id} onClick={() => chooseJob(item.id)}>{item.title}</button>
        ))}
      </div>
      <div className={styles.console}>
        <div className={styles.host}>
          <div className={styles.actor} key={reaction}><Icon name={reaction} size={152} /></div>
          <p><b>그뚠 사장</b>{speech}</p>
        </div>
        <button type="button" className={styles.lever} aria-disabled={busy} onClick={() => spin('all')}>
          <span aria-hidden="true"><i key={turn.id} data-pull={turn.id > 0 && turn.target === 'all'} /></span>
          운명 한 번에 돌리기
        </button>
      </div>
      <div className={styles.machines}>
        {machines.map((key, i) => {
          const rolling = turn.spinning.includes(key);
          const active = turn.id > 0 && (turn.target === 'all' || turn.target === key);
          const item = config[key][draw[key]];
          const shown = turn.id > 0 && !rolling;
          return (
            <article key={key} className={styles.machine} data-machine={key} data-rolling={rolling}>
              <h3>{config.titles[key]}</h3>
              <div aria-hidden="true" key={active ? turn.id : 0} className={styles.visual} data-draw={active}
                style={vars({ '--lag': (turn.target === 'all' ? i * 260 : 0) + 'ms' })}>
                {key === 'pay' ? <Reels prizes={config.pay} index={draw.pay} active={turn.id > 0} />
                  : key === 'perk' ? <Capsules index={draw.perk} prize={item} active={turn.id > 0} />
                  : <Wheel prizes={config.path} index={draw.path} from={previous.path} />}
              </div>
              <div className={styles.verdict} data-verdict={shown ? draw[key] : undefined}>
                {shown ? <>
                  <strong>{key === 'perk' && <small>{rarity(draw.perk)}</small>}{item[1]}</strong>
                  <span key={turn.id} className={active && key === 'pay' && job === 'rookie' && draw.pay === 0 ? styles.fine : undefined}>{item[2]}</span>
                </> : <strong>{rolling ? ['협상 중…', '개봉 중…', '발령 중…'][i] : ['릴 세 개가 맞으면?', '전설 캡슐을 노려요', '돌고 돌아 어디로?'][i]}</strong>}
              </div>
              <button type="button" className={styles.retry} disabled={!complete} onClick={() => spin(key)}
                aria-label={config.titles[key] + ' 다시 돌리기'}>↻ 이것만 다시</button>
            </article>
          );
        })}
      </div>
      <div className={styles.below}>
        <details className={styles.album}>
          <summary>{job === 'girlfriend' ? '선물' : '복지'} 도감 {collection.length}/12</summary>
          <ol>
            {config.perk.map(([icon, name], i) => (
              <li key={name}>{collection.includes(i)
                ? <><Icon name={icon} size={36} /><span><b>{rarity(i)}</b> {name}</span></>
                : <span>#{String(i + 1).padStart(2, '0')} 미발견</span>}</li>
            ))}
          </ol>
        </details>
        {complete && <button type="button" onClick={() => {
          card.current?.scrollIntoView({ block: 'start', behavior: 'instant' });
          card.current?.focus({ preventScroll: true });
        }}>결과 보기 ↓</button>}
      </div>
      <span className={styles.sr} role="status">{busy ? '운명을 뽑고 있어요.' : complete ? machines.map(k => config[k][draw[k]][1]).join(', ') + '. ' + speech : ''}</span>
      {complete && (
        <div key={turn.id} className={styles.result} data-motion-scene data-contract={job} ref={card} tabIndex={-1}>
          <div className={styles.sheet}>
            <p>그뚠상사 근로계약 조건(풍자)</p>
            <h3>{config.record}</h3>
            <dl>
              {machines.map(key => {
                const [icon, name, joke] = config[key][draw[key]];
                return <div key={key}><dt>{(job === 'girlfriend' ? ['데이트 비용', '선물', '연애'] : ['연봉', '복지', '커리어'])[machines.indexOf(key)]}</dt>
                  <dd><Icon name={icon} size={34} /><span>{name}<small>{joke}</small></span></dd></div>;
              })}
              <div><dt>{job === 'girlfriend' ? '약속 시간' : '근무시간'}</dt><dd>{config.hours}</dd></div>
              <div><dt>{job === 'girlfriend' ? '약속 장소' : '근무지'}</dt><dd>{config.place}</dd></div>
            </dl>
            <div className={styles.sign} data-motion-scene>
              <span>※ 본 계약서는 농담입니다</span><b>그뚠<br />사장</b>
              <div className={styles.stamper} aria-hidden="true"><Icon name="slam" size={142} /></div>
            </div>
          </div>
          <p className={styles.notice}>{conditions}</p>
          <button type="button" className={styles.accept} onClick={apply}>이 조건으로 지원하기 →</button>
        </div>
      )}
    </div>
  );
}
