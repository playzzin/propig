'use client';

import { useEffect, useMemo, useRef, useState, type CSSProperties, type KeyboardEvent } from 'react';
import { Pause, PawPrint, Play, RotateCcw, SkipBack, SkipForward } from 'lucide-react';
import { useQuietMotion, useScene } from './motion/Motion';
import { PartnershipLedger } from './PartnershipLedger';
import { PartnerExtras } from './tour/PartnerExtras';
import {
  buildFilm, money, spendingShares, sponsorshipTotal, type FilmShot, type PartnershipStoryChapter,
} from './partnershipStory';
import styles from './PartnershipFilm.module.css';

const pad = (n: number) => String(n).padStart(2, '0');
const names = { open: '오프닝', hope: '기대', real: '현실', sum: '결산', end: '결말', receipt: '영수증' };
const outcome = (value: number) => value < 0 ? 'loss' : value > 0 ? 'gain' : 'zero';

function Receipt() {
  return (
    <div className={styles.effects}>
      {[0, 1, 2, 3, 4].map(i => <span key={i} style={{ '--i': i } as CSSProperties} className={styles.slip} />)}
      <b className={styles.totalSlip}>합계 <strong>{sponsorshipTotal.toLocaleString('ko-KR')}원</strong></b>
      <div className={styles.smoke}><i /><i /><i /></div>
      <span className={styles.sigh}>후우…</span>
    </div>
  );
}

function ResultEffect({ value }: { value: number }) {
  if (!value) return <div className={styles.weed}>✳</div>;
  return (
    <div className={styles.burst}>
      {Array.from({ length: 7 }, (_, i) => (
        <i key={i} style={{ '--i': i, '--angle': `${-80 + i * 28}deg` } as CSSProperties}>
          {value > 0 ? '✦' : '₩'}
        </i>
      ))}
      {value < 0 && <b>쿵!</b>}
    </div>
  );
}

const valueText = (shot: FilmShot, n: number) => shot.kind === 'open' ? `${n}%` : money(n);

// The number, signed gauge and timeline share the same clock. No React render per tick.
function paint(root: HTMLDivElement, shot: FilmShot, elapsed: number) {
  const fraction = Math.min(1, elapsed / shot.duration);
  const sum = shot.kind === 'sum';
  const dropping = sum || shot.kind === 'real';
  const t = Math.min(1, Math.max(0, (elapsed - (sum ? 760 : 130)) / (sum ? 950 : 690)));
  const eased = dropping ? t * t : 1 - (1 - t) ** 3;
  const amount = Math.round(shot.from + (shot.to - shot.from) * eased);
  const scale = shot.kind === 'open' ? 100 : Math.max(1, shot.from, shot.to);
  const ratio = amount / scale;
  const fill = ratio < 0 ? -Math.sqrt(-ratio) * .5 : Math.sqrt(ratio);
  root.style.setProperty('--progress', String(fraction));
  root.style.setProperty('--level', String(fill));
  const output = root.querySelector('[data-amount]');
  if (output) {
    const text = valueText(shot, amount);
    if (output.textContent !== text) output.textContent = text;
  }
}

interface Playhead {
  index: number;
  previous?: number;
  mode: 'play' | 'pause' | 'still' | 'done';
  take: number;
}

export function PartnershipFilm({ chapter, quietMode }: { chapter: PartnershipStoryChapter; quietMode: boolean }) {
  const shots = useMemo(() => buildFilm(chapter), [chapter]);
  const last = shots.length - 1;
  const [head, setHead] = useState<Playhead>({ index: 0, mode: 'play', take: 0 });
  const { index, previous, mode, take } = head;
  const shot = shots[index]!;
  const { kind, attempt, title } = shot;
  const result = kind === 'real' || kind === 'sum';
  const quiet = useQuietMotion() || quietMode;
  const { ref: stage, visible } = useScene<HTMLDivElement>(.38);
  const player = useRef<HTMLDivElement>(null);
  const elapsed = useRef(0);
  const still = quiet || mode === 'still';
  const running = visible && !quiet && mode === 'play';
  const sponsor = chapter.id === 'sponsorship';
  const ending = kind === 'receipt';
  const status = quiet ? 'manual' : mode === 'done' ? 'complete' : running ? 'playing' : 'paused';
  const titleText = attempt ? `${pad(attempt)} / 06 · ${title}` : title;

  function jump(to: number, play = false) {
    elapsed.current = 0;
    setHead(cur => ({ index: Math.max(0, Math.min(to, last)), take: cur.take + 1, mode: play ? 'play' : 'still' }));
  }

  function toggle() {
    if (quiet) return;
    if (mode === 'done') jump(0, true);
    else if (mode === 'still') jump(index, true);
    else setHead(cur => ({ ...cur, mode: cur.mode === 'play' ? 'pause' : 'play' }));
  }

  function keys(event: KeyboardEvent<HTMLDivElement>) {
    if (event.altKey || event.ctrlKey || event.metaKey) return;
    switch (event.key) {
      case 'ArrowLeft': jump(index - 1); break;
      case 'ArrowRight': jump(index + 1); break;
      case 'Home': jump(0); break;
      case 'End': jump(last); break;
      case ' ':
      case 'Enter':
        if (event.target !== event.currentTarget || quiet) return;
        toggle();
        break;
      default: return;
    }
    event.preventDefault();
  }

  useEffect(() => {
    const element = player.current;
    if (!element) return;
    const restore = () => {
      const hash = location.hash;
      if (!element.clientWidth || !['#partnership-ledger', '#sponsor-ending'].includes(hash)) return;
      observer.disconnect();
      if (hash === '#sponsor-ending' && sponsor) {
        elapsed.current = 0;
        setHead(cur => ({ index: last, mode: 'play', take: cur.take + 1 }));
      }
      element.scrollIntoView({ block: 'start', behavior: 'instant' });
    };
    const observer = new ResizeObserver(restore);
    if (location.hash === '#partnership-ledger' || location.hash === '#sponsor-ending') observer.observe(element);
    window.addEventListener('hashchange', restore);
    return () => {
      observer.disconnect();
      window.removeEventListener('hashchange', restore);
    };
  }, [last, sponsor]);

  useEffect(() => {
    const root = player.current;
    if (!root) return;
    paint(root, shot, still || mode === 'done' ? shot.duration : elapsed.current);
    if (!running) return;
    let frame = 0;
    let start: number | undefined;
    const tick = (now: number) => {
      const image = root.querySelector<HTMLImageElement>('img[data-current]');
      if (image?.complete) {
        start ??= now - elapsed.current;
        elapsed.current = Math.min(shot.duration, now - start);
        paint(root, shot, elapsed.current);
        const next = root.querySelector<HTMLImageElement>('img[data-next]');
        if (elapsed.current >= shot.duration && (!next || next.complete)) {
          if (index === last) setHead(cur => ({ ...cur, mode: 'done' }));
          else {
            elapsed.current = 0;
            setHead({ index: index + 1, previous: index, mode: 'play', take: take + 1 });
          }
          return;
        }
      }
      frame = requestAnimationFrame(tick);
    };
    frame = requestAnimationFrame(tick);
    return () => cancelAnimationFrame(frame);
  }, [index, last, mode, running, shot, still, take]);

  const film = (
    <div className={styles.column} data-ledger={chapter.id}>
      <div id="partnership-ledger" role="group" ref={player} tabIndex={0} onKeyDown={keys}
        aria-label={`${chapter.label} 기대와 현실. 좌우 방향키로 장면 이동, Home과 End로 처음과 끝 이동`}
        className={styles.player} data-kind={kind} data-step={index} data-story-status={status}
        data-still={still || undefined} data-tone={result ? outcome(shot.to) : 'plan'}
        style={{ '--accent': chapter.accent, '--length': shot.duration + 'ms' } as CSSProperties}>
        <div className={styles.hud}>
          <span>기대 합계 <b>{money(shot.expected)}</b></span>
          <span>현실 합계 <b data-loss={shot.actual < 0 || undefined}>{money(shot.actual)}</b></span>
        </div>
        <div className={styles.stage} ref={stage}>
          {/* The slate is behind the photos, so a cached frame never waits for a loading effect. */}
          <div className={styles.slate} aria-hidden="true">
            <b>{chapter.number} · {chapter.label}<PawPrint /></b>
          </div>
          {shots.map((item, i) => {
            const current = i === index;
            const next = visible && i === index + 1;
            if (!(current || next || (i === previous && !still))) return null;
            return (
              <img key={item.src} src={item.src} alt={current ? item.alt : ''} aria-hidden={!current}
                width={1600} height={900} decoding="async" loading="eager"
                fetchPriority={current ? 'high' : 'low'}
                data-current={current || undefined} data-next={next || undefined}
                data-camera={item.attempt ? item.attempt % 2 : i % 2}
                data-half={item.kind} />
            );
          })}
          <div key={take} className={styles.overlay} aria-hidden="true">
            <span className={styles.tag}>{titleText}</span>
            {ending ? <Receipt /> : kind !== 'end' && (
              <>
                <div className={styles.gauge}><i /><span>0</span></div>
                <div className={styles.pop}>
                  <span>{kind === 'open' ? '기대치' : kind === 'sum' ? '기대 → 현실' : names[kind]}</span>
                  <strong data-amount="">{valueText(shot, still ? shot.to : shot.from)}</strong>
                </div>
                {result && <ResultEffect value={shot.to} />}
              </>
            )}
          </div>
        </div>
        <div className={styles.caption} aria-live={running ? 'off' : 'polite'}>
          <span className={styles.sr}>{titleText} {names[kind]} {attempt && money(shot.to)}</span>
          <span className={styles.mobileTag} aria-hidden="true">{titleText}</span>
          <p key={take}>{shot.line}</p>
          {ending && <div className={styles.shares} id="sponsor-ending">
            {spendingShares.map(item => <span key={item.label}>{item.label} {item.share}%</span>)}
          </div>}
        </div>
        <div className={styles.track} role="group" aria-label="장면 선택">
          {shots.map((item, i) => (
            <button key={item.src} type="button" aria-pressed={index === i} data-past={i < index || undefined}
              aria-label={`${i + 1}장면 ${item.title} · ${names[item.kind]}`}
              title={`${item.title} · ${names[item.kind]}`} onClick={() => jump(i)}>
              <i />
            </button>
          ))}
        </div>
        <div className={styles.controls}>
          <button type="button" aria-label="처음부터" onClick={() => jump(0, !quiet)}><RotateCcw size={18} /></button>
          <button type="button" aria-label="이전 장면" disabled={!index} onClick={() => jump(index - 1)}><SkipBack size={18} /></button>
          {!quiet && (
            <button className={styles.play} type="button" aria-label={mode === 'done' ? '다시 재생' : mode === 'play' ? '일시정지' : '재생'} onClick={toggle}>
              {mode === 'play' ? <Pause size={19} fill="currentColor" /> : <Play size={19} fill="currentColor" />}
            </button>
          )}
          <button type="button" aria-label="다음 장면" disabled={index === last} onClick={() => jump(index + 1)}><SkipForward size={18} /></button>
          <span>{quiet ? '직접 넘기기' : names[kind]}</span>
          <b>{pad(index + 1)} / {shots.length}</b>
        </div>
      </div>
      <p className={styles.notice}>숫자는 그뚠이식 풍자예요. 실제 실적·수익률이 아닙니다.
        {chapter.id === 'investment' && ' 투자 권유나 수익 보장이 아닙니다.'}</p>
      <PartnershipLedger id={chapter.id} />
    </div>
  );

  return (
    <>
      {film}
      <PartnerExtras id={chapter.id} kind={kind} take={take} paused={quiet || mode === 'pause'} />
    </>
  );
}
