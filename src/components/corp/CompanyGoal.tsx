'use client';

import { ChevronLeft, ChevronRight, Pause, Play, RotateCcw } from 'lucide-react';
import Image from 'next/image';
import Link from 'next/link';
import { useEffect, useRef, useState, type CSSProperties, type KeyboardEvent } from 'react';
import { companyGoals, lots, routes, type Goal, type Scene } from './companyGoals';
import { SITE_MODE_NAMES } from '@/constants/siteHome';
import { useQuietMotion, useScene } from './motion/Motion';
import styles from './CompanyGoal.module.css';

const root = '/images/corp/company-goal/';
const picture = (id: string) => root + id + '.webp';
const order = (n: number) => ({ '--order': n } as CSSProperties);

function Prop({ name, className }: { name: string; className?: string }) {
  return <Image unoptimized loading="eager" className={className} src={picture('icons/' + name)} width={256} height={256} alt="" />;
}

function Offers({ sold }: { sold: boolean }) {
  return (
    <div className={styles.offers}>
      {lots.map((name, i) => (
        <div key={name} style={order(sold ? i : lots.length - 1 - i)}>
          <span data-new-product>{name}</span>
          <strong>{sold ? 'SOLD' : '매각 불가'}</strong>
          <Prop name="stamp" className={styles.stamp} />
          {sold && <Prop name={i % 2 ? 'cash' : 'coin'} className={styles.payout} />}
        </div>
      ))}
      {!sold && <b>문의 0건</b>}
    </div>
  );
}

function Trip() {
  return (
    <div className={styles.trip}>
      <div className={styles.atlas}>
        <Image unoptimized loading="eager" src="/images/corp/global-intro/world-map.svg" alt="" width={896} height={472} />
        <svg viewBox="0 0 100 100" preserveAspectRatio="none">
          <path pathLength="1" d="M86 42 Q70 0 50 34 Q38 14 29 39 Q48 20 71 63" />
        </svg>
        <Prop name="plane" className={styles.plane} />
        {[0, 1, 2].map(n => <span key={n} style={order(n)}><Prop name="pin" /></span>)}
      </div>
      {['paris', 'new-york', 'maldives'].map((place, i) => (
        <div key={place} className={styles.photo} style={order(i)}>
          <Image unoptimized loading="eager" src={picture(place)} width={384} height={384} alt="" />
        </div>
      ))}
    </div>
  );
}

function Effects({ id }: { id: Scene['id'] }) {
  switch (id) {
    case 'fork': return <Prop name="coin" className={styles.flip} />;
    case 'build': return (
      <div className={styles.batch}>
        {['앱', '위젯', '키트', '굿즈'].map((label, i) => <span key={label} style={order(i)}>{label}</span>)}
      </div>
    );
    case 'sold':
    case 'unsold': return <Offers sold={id === 'sold'} />;
    case 'deal': return <div className={styles.notice}><Prop name="cash" /> 매각 대금 입금</div>;
    case 'paris': return <Trip />;
    case 'villa': return <div className={styles.holiday}><Prop name="case" /> 숙소 도착</div>;
    case 'pool': return <div className={styles.holiday}><Prop name="drink" /> 일정 0건</div>;
    case 'mail': return <div className={styles.notice}><Prop name="mail" /> 정부지원금 안내</div>;
    case 'hill': return <div className={styles.cart}><Prop name="box" /><Prop name="wheel" /></div>;
    case 'scale': return (
      <div className={styles.notice}>
        <Prop name="needle" className={styles.needle} />
        오늘 수익
        <span className={styles.digits}><b>0<br />90<br />450<br />820<br />1,004</b></span>원
      </div>
    );
    case 'bench': return <><Prop name="steam" className={styles.steam} /><Prop name="smoke" className={styles.smoke} /></>;
    case 'together': return null;
  }
}

type Frame = { index: number; take: number; still: boolean };

function Film({ goal }: { goal: Goal }) {
  const { ref, seen, visible } = useScene<HTMLDivElement>(0.55);
  const quiet = useQuietMotion();
  const [play, setPlay] = useState<boolean | null>(null);
  const [{ index, previous, take, still }, setFrame] = useState<Frame & { previous: Frame | null }>({
    index: 0, previous: null, take: 0, still: false,
  });
  const [loaded, setLoaded] = useState(-1);
  const { scenes } = goal;
  const scene = scenes[index];
  const next = scenes[index + 1];
  const ended = !next;
  const playing = !ended && (play ?? !quiet);
  const ready = loaded === take;
  const running = visible && playing && ready;
  const elapsed = useRef(0);

  // Keep the scene clock and CSS animations frozen together, including while the tab is hidden.
  useEffect(() => {
    if (!running) return;
    const start = performance.now();
    const timer = window.setTimeout(() => {
      setFrame(current => ({
        previous: { index: current.index, take: current.take, still: current.still },
        index: current.index + 1, take: current.take + 1, still: false,
      }));
    }, scene.ms - elapsed.current);
    return () => {
      window.clearTimeout(timer);
      elapsed.current += performance.now() - start;
    };
  }, [running, scene.ms, take]);
  useEffect(() => {
    elapsed.current = 0;
  }, [take]);

  function go(target: number, resume = play ?? !quiet) {
    if (target < 0 || target >= scenes.length) return;
    setPlay(resume);
    setFrame({ previous: ready ? { index, take, still } : previous, index: target, take: take + 1, still: !resume });
  }
  function toggle() {
    if (ended) go(0, true);
    else if (still) go(index, true);
    else setPlay(!playing);
  }
  function onKey(event: KeyboardEvent) {
    if (event.altKey || event.ctrlKey || event.metaKey) return;
    if (event.key === 'ArrowRight' || event.key === 'ArrowLeft') {
      event.preventDefault();
      go(index + (event.key === 'ArrowRight' ? 1 : -1), false);
    }
  }
  // Keep the outgoing layer mounted and frozen until the incoming artwork has decoded.
  const current = { index, take, still };
  const layers = previous ? [previous, current] : [current];
  const caption = scene.route ? (scene.route === 'success' ? '성공' : '현실') : ended ? '엔딩' : '갈림길';
  const label = ended ? '처음부터 재생' : playing ? '일시정지' : '재생';

  return (
    <div className={styles.ticket} data-route={scene.route} data-frame={scene.id} onKeyDown={onKey}>
      <div className={styles.stub}>
        <h3><span>목표 {goal.number} · </span>{goal.title}</h3>
        <p>{goal.pitch}</p>
        <div className={styles.odds}>
          <strong>예상 성공률</strong><small>그뚠이의 뇌피셜</small>
          <div>그뚠이 <b>99%</b><span />통장 잔고 <b>1%</b></div>
        </div>
        <aside className={styles.keep} aria-label="이건 안 팝니다">
          <strong>이건 안 팝니다</strong>
          <ul>
            <li><b>청연 ERP</b>는 고객이 의뢰한 프로젝트라 팔 수 없어요.</li>
            <li><b>전국시스템</b>은 투자를 받아도 지분 25%까지만 내놓습니다.</li>
            <li><b>그뚠앱 · 그뚠뎃 · 그뚠스토리</b>는 그뚠이의 평생 소장품입니다.</li>
          </ul>
        </aside>
        <div className={styles.choices} role="group" aria-label="루트 선택">
          {routes.map(item => (
            <button key={item.id} type="button" aria-pressed={item.id === scene.route}
              onClick={() => go(scenes.findIndex(frame => frame.route === item.id))}>
              {seen && <Prop name={item.icon} />}
              {item.label}
              <ChevronRight size={18} aria-hidden="true" />
            </button>
          ))}
        </div>
      </div>
      <div className={styles.player} data-paused={!running && !ended ? '' : undefined}
        data-still={still || quiet ? '' : undefined} style={{ '--duration': scene.ms + 'ms' } as CSSProperties}>
        <div className={styles.screen} ref={ref} data-motion-scene>
          {seen && (
            <>
              {layers.map(layer => {
                const art = scenes[layer.index];
                const outgoing = layer !== current;
                return (
                  <div key={layer.take} className={styles.frame} aria-hidden={outgoing || undefined} data-art={art.id}
                    data-ready={outgoing ? undefined : ready} data-static={layer.still ? '' : undefined}
                    style={{ '--duration': (art.ms || 1800) + 'ms' } as CSSProperties}>
                    <Image unoptimized fill loading="eager" className={styles.picture} src={picture(art.id)}
                      alt={art.alt} onLoad={() => setLoaded(last => Math.max(last, layer.take))} />
                    <div aria-hidden={art.id !== 'sold' && art.id !== 'unsold'}><Effects id={art.id} /></div>
                  </div>
                );
              })}
              {next && visible && <Image unoptimized hidden width={1} height={1} loading="eager" fetchPriority="low" alt="" src={picture(next.id)} />}
            </>
          )}
        </div>
        <div className={styles.footer}>
          <div className={styles.copy} aria-live={playing ? 'off' : 'polite'}>
            <strong>{scene.title}</strong>
            {ended ? <Link href="/corp/partnership/investment">엑시트를 같이 만들 투자·제휴 문의 →</Link> : <p>{scene.line}</p>}
          </div>
          <div className={styles.seek} role="group" aria-label="장면 바로가기">
            {scenes.map((item, i) => (
              <button key={item.id} type="button" aria-label={`${i + 1}장면 ${item.title}`}
                aria-current={index === i ? 'step' : undefined} data-past={index > i || ended ? '' : undefined}
                onClick={() => go(i, false)}>
                <span>{index === i && !ended && <i key={take} />}</span>
              </button>
            ))}
          </div>
          <div className={styles.controls}>
            <span><b>{String(index + 1).padStart(2, '0')}</b> / {scenes.length} · {caption}</span>
            <button type="button" aria-label="이전 장면" disabled={!index} onClick={() => go(index - 1, false)}><ChevronLeft /></button>
            <button type="button" aria-label={label} title={label} onClick={toggle}>{playing ? <Pause /> : <Play />}</button>
            <button type="button" aria-label="다음 장면" disabled={ended} onClick={() => go(index + 1, false)}><ChevronRight /></button>
            <button type="button" aria-label="다시보기" title="다시보기" onClick={() => go(0, true)}><RotateCcw /></button>
          </div>
        </div>
      </div>
    </div>
  );
}

export default function CompanyGoal() {
  const section = useRef<HTMLElement>(null);
  useEffect(() => {
    const target = section.current;
    if (!target || location.hash !== '#company-goals') return;
    // On a direct link the public layout can still be hidden during fragment navigation.
    const observer = new ResizeObserver(() => {
      if (!target.clientWidth) return;
      observer.disconnect();
      if (location.hash !== '#company-goals') return;
      target.focus({ preventScroll: true });
      target.scrollIntoView({ block: 'start', behavior: 'instant' });
    });
    observer.observe(target);
    return () => observer.disconnect();
  }, []);

  return (
    <section ref={section} id="company-goals" tabIndex={-1} className={styles.section} aria-labelledby="company-goals-title">
      <h2 id="company-goals-title">{SITE_MODE_NAMES.corp}의 목표</h2>
      {companyGoals.map(goal => <Film key={goal.number} goal={goal} />)}
    </section>
  );
}
