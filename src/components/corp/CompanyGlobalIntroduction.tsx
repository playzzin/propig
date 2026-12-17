'use client';

import { Fragment, useEffect, useRef, useState, type CSSProperties, type PointerEvent } from 'react';
import { useSystem } from '@/contexts/SystemContext';
import { SITE_MODE_NAMES } from '@/constants/siteHome';
import { useCorpHydrated } from './motion/Motion';
import { MapCompass } from './tour/StudioExtras';
import { useTourPaused } from './tour/Tour';
import CompanyGlobalAmbient from './CompanyGlobalAmbient';
import CompanyMaedungIntro from './CompanyMaedungIntro';
import CompanyGlobalStoryStage, { deskSleepArtwork, getStoryActionArtwork, getStoryArtwork, globalIntroArtwork } from './CompanyGlobalStoryStage';
import { introChapters, introMaps, type IntroDestination, type IntroMapScope, type IntroRegion } from './companyGlobalIntroStory';
import styles from './CompanyGlobalIntroduction.module.css';

const artwork = globalIntroArtwork;
const mapWidth = 895.92;
const mapHeight = 471.76;
const nationalRouteStart = 780;
const nationalRouteInterval = 410;
const mapView = `0 0 ${mapWidth} ${mapHeight}`;
const otherScope = { korea: 'world', world: 'korea' } as const;

// 해안 물결이 번지는 폭, 땅 두께, 그림자 크기. 세계 지도는 섬이 많아 더 가늘게 잡는다.
const reliefByScope = {
  korea: { shore: 13, slab: 6, drop: 11, blur: 6 },
  world: { shore: 6, slab: 3.5, drop: 7, blur: 4 },
} as const;

// 세계 지도(밀러 도법)의 위도선 60°N · 30°N · 30°S 와 적도, 30° 간격 경도선
const worldParallels = [122.1, 215.9, 369.7];
const worldEquator = 292.8;
const worldMeridians = Array.from({ length: 11 }, (_, index) => ((index + 1) * mapWidth) / 12);
const koreaRings = [90, 180, 270, 360];

// 귀퉁이에 넣는 작은 길잡이 지도: 전국 지도에는 세계가, 세계 지도에는 대한민국이 들어간다.
const insets = {
  korea: { label: '세계 지도', box: [676, 322, 204, 132], art: 'translate(686 350) scale(0.205)', pin: [843, 391] },
  world: { label: '전국 지도', box: [16, 320, 134, 136], art: 'translate(-38.2 332.4) scale(0.27)', pin: [71.4, 361.8] },
} as const;

type ChapterView = {
  kind: 'chapter';
  index: number;
  status: 'ready' | 'playing' | 'paused' | 'complete';
  elapsed: number;
  revision: number;
};

type IntroView = ChapterView | { kind: 'region'; scope: IntroMapScope; region: IntroRegion; revision: number };

const startingView: ChapterView = { kind: 'chapter', index: 0, status: 'ready', elapsed: 0, revision: 0 };

function RouteArrow({ origin, destination, delay, highlighted }: {
  origin: IntroRegion;
  destination: IntroDestination;
  delay: number;
  highlighted: boolean;
}) {
  const [startX, startY] = origin.point;
  const [endX, endY] = destination.point;
  const [bendX, bendY] = destination.bend;
  const direction = Math.atan2(endY - bendY, endX - bendX) * 180 / Math.PI;
  const path = `M${startX} ${startY} Q${bendX} ${bendY} ${endX} ${endY}`;
  // 그림자는 땅에 붙어 가도록 휘어짐을 줄이고 살짝 아래로 내린다.
  const midX = (startX + endX) / 2;
  const midY = (startY + endY) / 2;
  const shadow = `M${startX} ${startY + 5} Q${midX + (bendX - midX) * 0.4} ${midY + (bendY - midY) * 0.4 + 9} ${endX} ${endY + 5}`;
  const paint = `company-global-route-${destination.id}`;
  const style = { '--route-color': destination.color, '--route-delay': `${delay}ms` } as CSSProperties;

  return (
    <g className={styles.route} style={style} data-highlighted={highlighted} data-route-destination={destination.id}>
      <linearGradient id={paint} gradientUnits="userSpaceOnUse" x1={startX} y1={startY} x2={endX} y2={endY}>
        <stop offset={0} stopColor={origin.color} />
        <stop offset={1} stopColor={destination.color} />
      </linearGradient>
      <path className={styles.routeShadow} d={shadow} pathLength={1} />
      <path className={styles.routeTrail} d={path} />
      <path className={styles.routeGlow} d={path} pathLength={1} />
      <path className={styles.routeLine} d={path} pathLength={1} style={{ stroke: `url(#${paint})` }} />
      <path className={styles.routeComet} d={path} pathLength={1} />
      <g transform={`translate(${endX} ${endY}) rotate(${direction})`}>
        <path className={styles.routeTip} d="M-22 -6 -9 0 -22 6 -18 0Z" />
      </g>
    </g>
  );
}

/** 글자 수로 알약 라벨의 너비를 잡는다 (한글 1em, 가운뎃점은 좁게). */
function labelWidth(text: string, size: number) {
  let em = 0;
  for (const letter of text) em += letter === '·' ? 0.36 : /[\u3131-\uD79D]/.test(letter) ? 1 : 0.6;
  return em * size;
}

function MapLabel({ region, selected }: { region: IntroRegion; selected: boolean }) {
  if (!region.labelOffset) return null;
  const text = region.shortLabel ?? region.label;
  const width = labelWidth(text, 19) + 36;
  const toLeft = region.labelSide ? region.labelSide === 'end' : region.labelOffset[0] < 0;
  const [x, y] = [region.point[0] + region.labelOffset[0], region.point[1] + region.labelOffset[1]];

  return (
    <g className={styles.mapLabel} data-map-label={region.id} data-selected={selected} transform={`translate(${x} ${y})`} style={{ '--pin-color': region.color } as CSSProperties}>
      <g className={styles.labelChip}>
        <rect x={toLeft ? -width : 0} y={-21} width={width} height={28} rx={14} />
        <circle cx={toLeft ? -13 : 13} cy={-7} r={4} />
        <text x={toLeft ? -24 : 24} y={-7} textAnchor={toLeft ? 'end' : 'start'} dominantBaseline="central">{text}</text>
      </g>
    </g>
  );
}

/** 맨 아래 층: 바다 무늬와 해안 물결·땅 두께. 한 번 그리면 다시 그릴 일이 없도록 따로 둔다. */
function MapSea({ scope }: { scope: IntroMapScope }) {
  const { origin, destinations, file, seas } = introMaps[scope];
  const relief = reliefByScope[scope];
  const [originX, originY] = origin.point;
  const right = mapWidth - 12;
  const bottom = mapHeight - 12;
  // 길잡이 지도가 놓이는 귀퉁이에는 모서리 표시를 그리지 않는다.
  const marks = [
    'M12 30V12H30',
    `M${right - 18} 12H${right}V30`,
    scope === 'world' ? '' : `M30 ${bottom}H12V${bottom - 18}`,
    scope === 'korea' ? '' : `M${right} ${bottom - 18}V${bottom}H${right - 18}`,
  ].join('');

  return (
    <svg className={styles.mapSea} viewBox={mapView} aria-hidden="true">
      <defs>
        <radialGradient id="company-global-sea" gradientUnits="userSpaceOnUse" cx={originX} cy={originY} r={scope === 'korea' ? 340 : 310}>
          <stop offset={0} stopColor="#46a8dd" stopOpacity={0.28} />
          <stop offset={0.55} stopColor="#1f6f9e" stopOpacity={0.1} />
          <stop offset={1} stopColor="#0b2f52" stopOpacity={0} />
        </radialGradient>
        <filter id="company-global-relief" filterUnits="userSpaceOnUse" x={0} y={0} width={mapWidth} height={mapHeight} colorInterpolationFilters="sRGB">
          {/* 땅 모양을 흐리게 번지게 한 뒤 두 단계로 끊어, 해안을 따라 도는 얕은 바다 띠를 만든다. 작은 섬은 띠가 생기지 않는다. */}
          <feGaussianBlur in="SourceAlpha" stdDeviation={relief.shore} result="spread" />
          <feComponentTransfer in="spread" result="bands">
            <feFuncA type="discrete" tableValues="0 0.42 0.42 1 1 1 1 1 1 1" />
          </feComponentTransfer>
          <feGaussianBlur in="bands" stdDeviation={0.7} result="shelf" />
          <feFlood floodColor="#6cc8f6" floodOpacity={0.2} />
          <feComposite in2="shelf" operator="in" result="halo" />
          <feOffset in="SourceAlpha" dy={relief.drop} result="drop" />
          <feGaussianBlur in="drop" stdDeviation={relief.blur} result="soft" />
          <feFlood floodColor="#010814" floodOpacity={0.6} />
          <feComposite in2="soft" operator="in" result="shadow" />
          <feOffset in="SourceAlpha" dy={relief.slab} result="side" />
          <feFlood floodColor="#0d2d4a" />
          <feComposite in2="side" operator="in" result="slab" />
          <feMerge>
            <feMergeNode in="halo" />
            <feMergeNode in="shadow" />
            <feMergeNode in="slab" />
            <feMergeNode in="SourceGraphic" />
          </feMerge>
        </filter>
      </defs>
      <rect width={mapWidth} height={mapHeight} fill="url(#company-global-sea)" />
      {scope === 'world' ? (
        <>
          <path className={styles.seaLine} d={`${worldParallels.map(y => `M0 ${y}H${mapWidth}`).join('')}${worldMeridians.map(x => `M${x.toFixed(1)} 0V${mapHeight}`).join('')}`} />
          <path className={styles.seaLine} data-kind="equator" d={`M0 ${worldEquator}H${mapWidth}`} />
        </>
      ) : (
        <>
          {koreaRings.map(radius => <circle key={radius} className={styles.seaLine} data-kind="ring" cx={originX} cy={originY} r={radius} />)}
          <g className={styles.compass} transform="translate(846 64)">
            <circle r={21} />
            <path data-needle="north" d="M0 -15 5 0H-5Z" />
            <path data-needle="south" d="M0 15 5 0H-5Z" />
            <text y={-27} textAnchor="middle">N</text>
          </g>
        </>
      )}
      {seas.map(sea => (
        <text key={sea.label} className={styles.seaLabel} x={sea.point[0]} y={sea.point[1]} textAnchor="middle">{sea.label}</text>
      ))}
      <path className={styles.frameMarks} d={marks} />
      <g className={styles.coast} filter="url(#company-global-relief)">
        {[origin, ...destinations].map(region => <use key={region.id} href={`${artwork}/${file}#${region.id}`} />)}
      </g>
    </svg>
  );
}

/** 귀퉁이 길잡이 지도. 누르면 그 지도로 넘어간다. */
function MapInset({ scope, onOpen }: { scope: IntroMapScope; onOpen: () => void }) {
  const { label, box, art, pin } = insets[scope];
  const target = introMaps[otherScope[scope]];
  const [x, y, width, height] = box;

  return (
    <g className={styles.inset} data-map-inset={otherScope[scope]} onClick={onOpen}>
      <rect className={styles.insetFrame} x={x} y={y} width={width} height={height} rx={10} />
      <g className={styles.insetLand} transform={art}>
        {[target.origin, ...target.destinations].map(region => <use key={region.id} href={`${artwork}/${target.file}#${region.id}`} />)}
      </g>
      <circle className={styles.insetRing} cx={pin[0]} cy={pin[1]} r={8} />
      <circle className={styles.insetPin} cx={pin[0]} cy={pin[1]} r={3.5} />
      <text className={styles.insetLabel} x={x + 12} y={y + 19}>{label}</text>
      <path className={styles.insetHint} d={`M${x + width - 21} ${y + 11}h9v9m0 -9 -10 10`} />
    </g>
  );
}

function PlugMoment({ region, delay }: { region: IntroRegion; delay: number }) {
  const [x, y] = region.point;
  const style = { '--plug-delay': `${delay}ms`, '--plug-color': region.color } as CSSProperties;

  return (
    <g className={styles.plugMoment} transform={`translate(${x} ${y})`} style={style} data-plug-moment={region.id}>
      <g className={styles.plugMascot}>
        <image href={`${artwork}/connect.webp`} transform="scale(-1 1)" x={-24} y={3} width={106} height={71} />
      </g>
      <g className={styles.plugFlash}>
        <circle r={17} />
        <path d="M0 -22v-9M21 -12l7 -5M23 9l8 4M-21 -12l-7 -5M-23 9l-8 4" />
        <text x={15} y={-22}>딸깍!</text>
      </g>
    </g>
  );
}

const mapConfetti = [
  [-52, -31, -65, 70], [-28, -66, 39, 150], [18, -59, 97, 215],
  [56, -28, -77, 295], [46, 18, 70, 370], [-49, 17, -103, 470],
] as const;

function MapCelebration({ region, kind }: { region: IntroRegion; kind: 'contract' | 'cash' }) {
  const isCash = kind === 'cash';
  const [x, y] = region.point;

  return (
    <g className={styles.mapCelebration} data-map-effect={kind} transform={`translate(${x} ${y})`}>
      <circle className={styles.impact} r={18} />
      {mapConfetti.map(([dx, dy, turn, delay]) => (
        <g key={delay} className={styles.mapToken} style={{ '--x': `${dx}px`, '--y': `${dy}px`, '--turn': `${turn}deg`, '--delay': `${delay}ms` } as CSSProperties}>
          {isCash ? (
            <>
              <rect className={styles.note} x={-10} y={-6} width={20} height={12} rx={2} />
              <circle className={styles.noteSeal} r={2.75} />
            </>
          ) : (
            <>
              <rect className={styles.document} x={-7} y={-10} width={14} height={20} rx={2} />
              <path className={styles.documentLines} d="M-3 -5h6m-6 3h6m-6 3h4" />
              <circle className={styles.documentSeal} cx={3} cy={5} r={2} />
            </>
          )}
        </g>
      ))}
    </g>
  );
}

function AnimatedLetters({ text, offset = 0 }: { text: string; offset?: number }) {
  return Array.from(text).map((letter, index) => (
    <span key={`${letter}-${index}`} className={styles.letter} style={{ '--i': index + offset } as CSSProperties}>
      {letter}
    </span>
  ));
}

function PaperPlane() {
  return (
    <svg className={styles.plane} viewBox="0 0 40 32" aria-hidden="true">
      <path className={styles.planeBody} d="M2 15 38 2 26 30 19 19Z" />
      <path className={styles.planeFold} d="M38 2 19 19 17 27 13 18Z" />
    </svg>
  );
}

function pauseView(current: IntroView, startedAt: number | null): IntroView {
  if (current.kind !== 'chapter' || current.status !== 'playing') return current;
  const elapsed = startedAt === null ? 0 : window.performance.now() - startedAt;
  return { ...current, status: 'paused', elapsed: current.elapsed + elapsed };
}

export default function CompanyGlobalIntroduction({ onPin }: { onPin: (pin: { label: string; color: string }) => void }) {
  const interactive = useCorpHydrated();
  const suspended = useTourPaused();
  const [view, setView] = useState<IntroView>(startingView);
  const beganAt = useRef<number | null>(null);
  const heroRef = useRef<HTMLElement>(null);
  const autoStarted = useRef(false);
  const autoPaused = useRef(false);
  const chapter = view.kind === 'chapter' ? introChapters[view.index] : undefined;
  const scope = view.kind === 'region' ? view.scope : introChapters[view.index].scope;
  const { origin, destinations, file, caption, lights } = introMaps[scope];
  const mapFile = `${artwork}/${file}`;
  const regions = [origin, ...destinations];
  const selected = view.kind === 'region' ? view.region : introChapters[view.index].region;
  const scene = chapter?.scene ?? selected;
  const isPlaying = view.kind === 'chapter' && view.status === 'playing';
  const isPaused = view.kind === 'chapter' && view.status === 'paused';
  const isOrigin = selected.id === origin.id;
  const isWake = scene.pose === 'wake';
  const quietMap = scene.pose === 'room' || isWake;
  const isNationwide = chapter?.id === 'korea';
  const isWorldDream = chapter?.id === 'world';
  const originStops = isNationwide ? [origin, ...destinations] : destinations.slice(0, 3);
  const plugStops = quietMap ? [] : isOrigin ? originStops : [selected];
  const firstPlugDelay = isNationwide ? 90 : isOrigin ? 630 : 190;
  const effect = scene.pose === 'contract' || scene.pose === 'cash' ? scene.pose : undefined;
  const revision = `${chapter?.id ?? selected.id}-${view.revision}`;
  const regionStyle = { '--scene-color': selected.color } as CSSProperties;
  const chapterIndex = view.kind === 'chapter' ? view.index : -1;
  const isTouring = view.kind === 'chapter' && view.status !== 'ready';
  const badge = chapter ? `${String(chapterIndex + 1).padStart(2, '0')} · ${chapter.label}` : selected.label;
  const { settings } = useSystem();
  const companyLogo = settings.envLogos?.corp ?? settings.logoUrl;
  const showCompanyReel = view.kind === 'chapter' && view.status === 'complete' && chapter?.id === 'wake';
  const sceneCopy = showCompanyReel
    ? {
      region: `회사 소개 · ${SITE_MODE_NAMES.corp}`,
      title: `${SITE_MODE_NAMES.corp}, Maedung Entertainer입니다.`,
      description: `방구석에서 꾼 꿈을 현장의 도구와 이야기로 만듭니다. 위 화면의 START를 눌러 ${SITE_MODE_NAMES.corp}를 선택할 이유를 확인해 보세요.`,
    }
    : { region: chapter ? `${chapter.label} · ${selected.label}` : selected.label, title: scene.title, description: scene.description };
  const titleWords = sceneCopy.title.split(' ');

  useEffect(() => {
    if (view.kind !== 'chapter') return;
    const current = introChapters[view.index];
    const next = introChapters[view.index + 1];
    if (next) {
      const nextImage = new window.Image();
      nextImage.src = getStoryArtwork(next.scene.pose);
      const actionArtwork = getStoryActionArtwork(next.scene.pose);
      if (actionArtwork && window.matchMedia('(prefers-reduced-motion: no-preference)').matches) {
        const actionImage = new window.Image();
        actionImage.src = actionArtwork;
      }
      if (next.scene.pose === 'wake') {
        const sleepImage = new window.Image();
        sleepImage.src = deskSleepArtwork;
      }
      if (next.scope !== current.scope) {
        const nextMap = new window.Image();
        nextMap.src = `${artwork}/${introMaps[next.scope].file}`;
      }
    }
    if (view.status !== 'playing') return;

    beganAt.current = window.performance.now();
    const remaining = Math.max(0, current.duration - view.elapsed);
    const timer = window.setTimeout(() => {
      setView(current => {
        if (current !== view) return current;
        return next ? { ...view, index: view.index + 1, elapsed: 0 } : { ...view, status: 'complete' };
      });
    }, remaining);
    return () => {
      window.clearTimeout(timer);
      beganAt.current = null;
    };
  }, [view]);

  useEffect(() => {
    const hero = heroRef.current;
    if (!hero || !('IntersectionObserver' in window)) return;
    const motion = window.matchMedia('(prefers-reduced-motion: no-preference)');
    const main = hero.closest('main');
    let ratio = 0;
    let scrolling = false;
    let settled = 0;
    const updatePlayback = () => {
      if (!suspended && motion.matches && !document.hidden && !scrolling && ratio >= 0.4) {
        if (!autoStarted.current) {
          autoStarted.current = true;
          setView(current => (
            current.kind === 'chapter' && current.status === 'ready' && current.index === 0
              ? { ...current, status: 'playing' }
              : current
          ));
        } else if (autoPaused.current) {
          autoPaused.current = false;
          setView(current => (current.kind === 'chapter' && current.status === 'paused' ? { ...current, status: 'playing' } : current));
        }
        return;
      }
      if (suspended || !motion.matches || document.hidden || scrolling || ratio < 0.15) {
        const startedAt = beganAt.current;
        setView(current => {
          const next = pauseView(current, startedAt);
          if (next !== current) autoPaused.current = true;
          return next;
        });
      }
    };
    // Don't construct the next animated map in the middle of a scroll.
    // Only the automatic pause can resume, never a visitor's manual pause.
    const onScroll = () => {
      if (!ratio && !scrolling) return;
      if (!scrolling) {
        scrolling = true;
        updatePlayback();
      }
      window.clearTimeout(settled);
      settled = window.setTimeout(() => {
        scrolling = false;
        updatePlayback();
      }, 165);
    };
    const observer = new IntersectionObserver(([entry]) => {
      ratio = entry.intersectionRatio;
      updatePlayback();
    }, { root: main, threshold: [0, 0.15, 0.4, 0.6] });
    observer.observe(hero);
    main?.addEventListener('scroll', onScroll, { passive: true });
    motion.addEventListener('change', updatePlayback);
    document.addEventListener('visibilitychange', updatePlayback);
    return () => {
      observer.disconnect();
      window.clearTimeout(settled);
      main?.removeEventListener('scroll', onScroll);
      motion.removeEventListener('change', updatePlayback);
      document.removeEventListener('visibilitychange', updatePlayback);
    };
  }, [suspended]);

  function tiltStage(event: PointerEvent<HTMLDivElement>) {
    if (event.pointerType !== 'mouse') return;
    const box = event.currentTarget.getBoundingClientRect();
    const x = (event.clientX - box.left) / box.width;
    const y = (event.clientY - box.top) / box.height;
    const target = event.currentTarget.style;
    target.setProperty('--tilt-x', `${((x - 0.5) * 9).toFixed(2)}deg`);
    target.setProperty('--tilt-y', `${((0.5 - y) * 7).toFixed(2)}deg`);
    target.setProperty('--glare-x', `${(x * 100).toFixed(1)}%`);
    target.setProperty('--glare-y', `${(y * 100).toFixed(1)}%`);
  }

  function resetTilt(event: PointerEvent<HTMLDivElement>) {
    const target = event.currentTarget.style;
    ['--tilt-x', '--tilt-y', '--glare-x', '--glare-y'].forEach(name => target.removeProperty(name));
  }

  function selectRegion(region: IntroRegion, regionScope = scope) {
    autoStarted.current = true;
    autoPaused.current = false;
    onPin({ label: region.shortLabel ?? region.label, color: region.color });
    setView(current => ({ kind: 'region', scope: regionScope, region, revision: current.revision + 1 }));
  }

  function selectChapter(index: number) {
    autoStarted.current = true;
    autoPaused.current = false;
    const ending = introChapters[index]?.id === 'wake';
    const quiet = window.matchMedia('(prefers-reduced-motion: reduce)').matches;
    setView(current => ({
      ...startingView,
      index,
      status: ending ? (quiet ? 'complete' : 'playing') : 'ready',
      revision: current.revision + 1,
    }));
  }

  function toggleTour() {
    autoStarted.current = true;
    autoPaused.current = false;
    if (view.kind === 'chapter' && view.status === 'playing') {
      setView(pauseView(view, beganAt.current));
      return;
    }
    if (view.kind === 'chapter' && view.status === 'paused') {
      setView({ ...view, status: 'playing' });
      return;
    }
    setView({ ...startingView, status: 'playing', revision: view.revision + 1 });
  }

  return (
    <section
      ref={heroRef}
      id="company-introduction-hero"
      className={styles.hero}
      aria-labelledby="company-introduction-title"
      aria-busy={!interactive}
      data-intro-chapter={chapter?.id}
      data-paused={isPaused || suspended}
      data-tour-state={view.kind === 'chapter' ? view.status : 'explore'}
      style={regionStyle}
    >
      <CompanyGlobalAmbient accent={selected.color} />
      <div className={styles.intro}>
        <div className={styles.copy}>
          <p className={styles.company}>SIMPLYPIG</p>
          <h1 id="company-introduction-title" aria-label="방구석에서, 세계로!">
            <span className={styles.titleLine} aria-hidden="true"><AnimatedLetters text="방구석에서," /></span>{' '}
            <span className={styles.titleDream} aria-hidden="true">
              <AnimatedLetters text="세계로!" offset={6} />
              <PaperPlane />
            </span>
          </h1>
          <p className={styles.instructions}>{SITE_MODE_NAMES.corp}는 건설 현장의 일을 줄이는 ERP와 협업 도구, 일상을 돕는 위젯과 캐릭터 콘텐츠를 만듭니다.</p>
        </div>
        <div id="company-global-stage" className={styles.art} onPointerMove={tiltStage} onPointerLeave={resetTilt}>
          <div className={styles.tilt}>
            <CompanyGlobalStoryStage key={revision} pose={scene.pose} reaction={scene.reaction} badge={badge} />
          </div>
        </div>
        <div className={styles.controls}>
          <div className={styles.chapters} role="group" aria-label="인트로 장면 선택">
            {introChapters.map((item, index) => {
              const current = chapter?.id === item.id;
              const done = isTouring && index < chapterIndex;
              return (
                <button
                  key={item.id}
                  type="button" disabled={!interactive}
                  data-chapter-select={item.id}
                  data-done={done || undefined}
                  style={{ '--i': index } as CSSProperties}
                  aria-pressed={current}
                  aria-controls="company-global-stage company-global-scene"
                  onClick={() => selectChapter(index)}
                >
                  {item.label}
                  {current && (isPlaying || isPaused) && (
                    <span key={revision} className={styles.progress} style={{ animationDuration: `${item.duration}ms` }} aria-hidden="true" />
                  )}
                </button>
              );
            })}
          </div>
          <div className={styles.actions}>
            <button id="company-global-tour" type="button" disabled={!interactive} className={styles.tourButton} onClick={toggleTour} aria-controls="company-global-stage">
              <span className={isPlaying ? styles.pause : styles.play} aria-hidden="true" />
              {isPlaying ? '일시정지' : isPaused ? '계속 재생' : view.kind === 'chapter' && view.status === 'complete' ? '다시 재생' : '인트로 재생'}
            </button>
            <div className={styles.jumpLinks}>
              <a href="#company-overview" className={styles.brandsLink}>네 브랜드 <span aria-hidden="true">↓</span></a>
              <a href="#company-goals" className={styles.brandsLink}>목표 <span aria-hidden="true">↓</span></a>
              <a href="#dashboard2-operating" className={styles.brandsLink}>일하는 방식 <span aria-hidden="true">↓</span></a>
            </div>
          </div>
        </div>
      </div>

      <div className={styles.explorer}>
        <div className={styles.mapToolbar}>
          <p>{showCompanyReel ? `${SITE_MODE_NAMES.corp} · Maedung Entertainer` : caption}</p>
          <div className={styles.mapChoices} role="group" aria-label="지도 범위 선택">
            <button type="button" disabled={!interactive} data-map-select="korea" aria-pressed={scope === 'korea'} aria-controls="company-global-map" onClick={() => selectRegion(introMaps.korea.origin, 'korea')}>전국 지도</button>
            <button type="button" disabled={!interactive} data-map-select="world" aria-pressed={scope === 'world'} aria-controls="company-global-map" onClick={() => selectRegion(introMaps.world.origin, 'world')}>세계 지도</button>
          </div>
        </div>
        <div id="company-global-map" className={styles.mapFrame} data-map-state={quietMap ? 'waiting' : 'active'} data-wake={isWake} data-company-reel={showCompanyReel || undefined}>
          <span key={`sweep-${revision}`} className={styles.mapSweep} aria-hidden="true" />
          <div key={scope} className={styles.mapStack} data-map-scope={scope}>
            <MapSea scope={scope} />
            <svg
              data-global-intro-map
              data-global-world-map={scope === 'world' || undefined}
              data-map-scope={scope}
              className={styles.map}
              viewBox={mapView}
              aria-hidden="true"
            >
              <defs>
                <pattern id="company-global-pose-fill" patternUnits="userSpaceOnUse" width={48} height={42} patternTransform="rotate(-10)">
                  <image href={`${artwork}/${scope === 'korea' ? 'connect' : selected.pose}.webp`} x={4} y={1} width={34} height={36} />
                </pattern>
                <pattern id="company-global-grain" patternUnits="userSpaceOnUse" width={7} height={7}>
                  <circle cx={2} cy={2} r={0.9} fill="#ffffff" fillOpacity={0.13} />
                </pattern>
                <linearGradient id="company-global-light" gradientUnits="userSpaceOnUse" x1={mapWidth * 0.3} y1={0} x2={mapWidth * 0.62} y2={mapHeight}>
                  <stop offset={0} stopColor="#ffffff" stopOpacity={0.3} />
                  <stop offset={0.5} stopColor="#ffffff" stopOpacity={0.06} />
                  <stop offset={1} stopColor="#031329" stopOpacity={0.2} />
                </linearGradient>
              </defs>
              <g>
                {regions.map((region, index) => {
                  const shape = `${mapFile}#${region.id}`;
                  const chosen = region.id === selected.id;
                  return (
                    <g
                      key={region.id}
                      className={styles.region}
                      data-map-region={region.id}
                      data-selected={chosen}
                      style={{
                        '--region-color': region.color,
                        '--land-delay': `${index === 0 ? 90 : nationalRouteStart + 500 + (index - 1) * nationalRouteInterval}ms`,
                      } as CSSProperties}
                      onClick={() => selectRegion(region)}
                    >
                      {chosen && <use href={shape} className={styles.regionRim} />}
                      <use href={shape} className={styles.regionFill} />
                      {scope === 'korea' && <use href={shape} className={styles.regionGrain} />}
                      <use href={shape} className={styles.regionLight} />
                    </g>
                  );
                })}
              </g>
              {!isOrigin && <use key={revision} href={`${mapFile}#${selected.id}`} className={styles.poseFill} />}
              <MapInset scope={scope} onOpen={() => selectRegion(introMaps[otherScope[scope]].origin, otherScope[scope])} />
            </svg>
            <svg className={styles.mapLive} viewBox={mapView} aria-hidden="true">
              <g className={styles.sonar} transform={`translate(${origin.point.join(' ')})`} style={{ '--pin-color': origin.color } as CSSProperties}>
                <circle r={24} vectorEffect="non-scaling-stroke" />
                <circle r={24} vectorEffect="non-scaling-stroke" />
              </g>
              <g>
                {lights.map(([x, y, owner = 0], index) => (
                  <g
                    key={`${x}-${y}`}
                    className={styles.cityLight}
                    transform={`translate(${x} ${y})`}
                    style={{
                      '--light-delay': `${isNationwide && owner ? nationalRouteStart + 500 + (owner - 1) * nationalRouteInterval : 0}ms`,
                      '--twinkle': `${((index * 37) % 23) * 120}ms`,
                    } as CSSProperties}
                  >
                    <circle className={styles.lightGlow} r={6} />
                    <circle className={styles.lightCore} r={2} />
                  </g>
                ))}
              </g>
              <g key={`routes-${revision}`} className={styles.routeLayer} data-route-origin={origin.id}>
                {destinations.map((destination, index) => (
                  <RouteArrow
                    key={destination.id}
                    origin={origin}
                    destination={destination}
                    delay={isNationwide ? nationalRouteStart + index * nationalRouteInterval : index * 105}
                    highlighted={isOrigin || destination.id === selected.id}
                  />
                ))}
              </g>
              <g className={styles.destinationLayer}>
                {regions.map(region => (
                  <g
                    key={region.id}
                    transform={`translate(${region.point.join(' ')})`}
                    data-map-destination={region.id}
                    data-selected={region.id === selected.id}
                    style={{ '--pin-color': region.color } as CSSProperties}
                    onClick={() => selectRegion(region)}
                  >
                    <circle className={styles.hitArea} r={23} />
                    <circle className={styles.pinGlow} r={21} />
                    {(region.id === selected.id || region.id === origin.id) && <circle className={styles.pinPing} r={12} />}
                    <circle className={styles.pinHalo} r={12} />
                    <rect className={styles.socket} x={-7} y={-6} width={14} height={12} rx={3} />
                    <path className={styles.socketSlots} d="M-2.5 -2v4M2.5 -2v4" />
                  </g>
                ))}
                {regions.map(region => <MapLabel key={region.id} region={region} selected={region.id === selected.id} />)}
              </g>
              <g key={`effects-${revision}`}>
                {isWorldDream && (
                  <g className={styles.mapLaunch} data-map-effect="launch">
                    <image href={`${artwork}/launch.webp`} x={-34} y={-35} width={68} height={70} />
                  </g>
                )}
                {plugStops.map((region, index) => {
                  const delay = isNationwide && index > 0
                    ? nationalRouteStart + 500 + (index - 1) * nationalRouteInterval
                    : firstPlugDelay + index * 720;
                  return <PlugMoment key={region.id} region={region} delay={delay} />;
                })}
                {effect && <MapCelebration region={selected} kind={effect} />}
              </g>
            </svg>
          </div>
          {showCompanyReel && <CompanyMaedungIntro logoUrl={companyLogo}
            onStart={() => onPin({ label: 'START', color: '#ffda76' })}
            onShowMap={() => selectRegion(introMaps.korea.origin, 'korea')} />}
        </div>

        <div className={styles.regionList} role="group" aria-label={scope === 'korea' ? '전국 지도 지역 선택' : '세계지도 지역 선택'}>
          {regions.map(region => (
            <button
              key={region.id}
              data-region-select={region.id}
              type="button" disabled={!interactive}
              aria-label={region.label}
              aria-pressed={region.id === selected.id}
              aria-controls="company-global-scene"
              style={{ '--pin-color': region.color } as CSSProperties}
              onClick={() => selectRegion(region)}
            >
              <span aria-hidden="true" />
              {region.shortLabel ?? region.label}
            </button>
          ))}
        </div>

        <div id="company-global-scene" className={styles.scene} data-region={selected.id} aria-live={isPlaying ? 'off' : 'polite'} aria-atomic="true">
          <div key={showCompanyReel ? 'company-reel' : revision} className={styles.sceneCopy}>
            <p className={styles.sceneRegion}>{sceneCopy.region}</p>
            <h2 aria-label={sceneCopy.title}>
              {titleWords.map((word, index) => (
                <Fragment key={`${word}-${index}`}>
                  {index > 0 && ' '}
                  <span className={styles.word} style={{ '--i': index } as CSSProperties} aria-hidden="true">{word}</span>
                </Fragment>
              ))}
            </h2>
            <p className={styles.sceneDescription}>{sceneCopy.description}</p>
          </div>
        </div>
        <p className={styles.attribution}>
          <MapCompass />
          <span>
            <a href="https://www.mapchart.net/asia-detailed.html">MapChart 대한민국</a> · <a href="https://www.mapchart.net/world.html">MapChart 세계</a>
          </span>
          <span>
            <a href="https://creativecommons.org/licenses/by-sa/4.0/">CC BY-SA 4.0</a> · 경계 및 권역 편집
          </span>
        </p>
      </div>
    </section>
  );
}
