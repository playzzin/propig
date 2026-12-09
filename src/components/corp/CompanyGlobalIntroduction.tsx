'use client';

import { Fragment, useEffect, useRef, useState, type CSSProperties, type PointerEvent } from 'react';
import { useSystem } from '@/contexts/SystemContext';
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
  const [endX, endY] = destination.point;
  const [bendX, bendY] = destination.bend;
  const direction = Math.atan2(endY - bendY, endX - bendX) * 180 / Math.PI;
  const path = `M${origin.point.join(' ')} Q${bendX} ${bendY} ${endX} ${endY}`;
  const style = { '--route-color': destination.color, '--route-delay': `${delay}ms` } as CSSProperties;

  return (
    <g className={styles.route} style={style} data-highlighted={highlighted} data-route-destination={destination.id}>
      <path className={styles.routeTrail} d={path} />
      <path className={styles.routeLine} d={path} pathLength={1} />
      <path className={styles.routeComet} d={path} pathLength={1} />
      <g transform={`translate(${endX} ${endY}) rotate(${direction})`}>
        <path className={styles.routeTip} d="M-22 -6 -9 0 -22 6 -18 0Z" />
      </g>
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

export default function CompanyGlobalIntroduction() {
  const [view, setView] = useState<IntroView>(startingView);
  const beganAt = useRef<number | null>(null);
  const heroRef = useRef<HTMLElement>(null);
  const autoStarted = useRef(false);
  const autoPaused = useRef(false);
  const chapter = view.kind === 'chapter' ? introChapters[view.index] : undefined;
  const scope = view.kind === 'region' ? view.scope : introChapters[view.index].scope;
  const { origin, destinations, file, caption } = introMaps[scope];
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
      region: '회사 소개 · 그냥돼지',
      title: '그냥돼지, Maedung Entertainer입니다.',
      description: '방구석에서 꾼 꿈을 현장의 도구와 이야기로 만듭니다. 청연 ERP, 전국시스템인력, 그뚠, 그뚠스토리 네 브랜드로 일하는 하루를 조금 더 재미있게 바꿉니다.',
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
    if (!window.matchMedia('(prefers-reduced-motion: no-preference)').matches) return;

    const observer = new IntersectionObserver(([entry]) => {
      if (!entry) return;
      if (entry.isIntersecting && entry.intersectionRatio >= 0.4) {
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
      if (entry.intersectionRatio < 0.15) {
        const startedAt = beganAt.current;
        setView(current => {
          const next = pauseView(current, startedAt);
          if (next !== current) autoPaused.current = true;
          return next;
        });
      }
    }, { threshold: [0, 0.15, 0.4, 0.6] });

    observer.observe(hero);
    return () => observer.disconnect();
  }, []);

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
    setView(current => ({ kind: 'region', scope: regionScope, region, revision: current.revision + 1 }));
  }

  function selectChapter(index: number) {
    autoStarted.current = true;
    autoPaused.current = false;
    setView(current => ({ ...startingView, index, revision: current.revision + 1 }));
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
      data-intro-chapter={chapter?.id}
      data-paused={isPaused}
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
          <p className={styles.instructions}>서울의 작은 방에서 전국으로. 꿈이 어디까지 커지는지 그뚠이를 따라가 보세요.</p>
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
                  type="button"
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
            <button id="company-global-tour" type="button" className={styles.tourButton} onClick={toggleTour} aria-controls="company-global-stage">
              <span className={isPlaying ? styles.pause : styles.play} aria-hidden="true" />
              {isPlaying ? '일시정지' : isPaused ? '계속 재생' : view.kind === 'chapter' && view.status === 'complete' ? '다시 재생' : '인트로 재생'}
            </button>
            <a href="#company-brands" className={styles.brandsLink}>브랜드 보기 <span aria-hidden="true">↓</span></a>
          </div>
        </div>
      </div>

      <div className={styles.explorer}>
        <div className={styles.mapToolbar}>
          <p>{showCompanyReel ? '그냥돼지 · Maedung Entertainer' : caption}</p>
          <div className={styles.mapChoices} role="group" aria-label="지도 범위 선택">
            <button type="button" data-map-select="korea" aria-pressed={scope === 'korea'} aria-controls="company-global-map" onClick={() => selectRegion(introMaps.korea.origin, 'korea')}>전국 지도</button>
            <button type="button" data-map-select="world" aria-pressed={scope === 'world'} aria-controls="company-global-map" onClick={() => selectRegion(introMaps.world.origin, 'world')}>세계 지도</button>
          </div>
        </div>
        <div id="company-global-map" className={styles.mapFrame} data-map-state={quietMap ? 'waiting' : 'active'} data-wake={isWake} data-company-reel={showCompanyReel || undefined}>
          <span key={`sweep-${revision}`} className={styles.mapSweep} aria-hidden="true" />
          <svg
            key={scope}
            data-global-intro-map
            data-global-world-map={scope === 'world' || undefined}
            data-map-scope={scope}
            className={styles.map}
            viewBox={`0 0 ${mapWidth} ${mapHeight}`}
            aria-hidden="true"
          >
            <defs>
              <pattern id="company-global-pose-fill" patternUnits="userSpaceOnUse" width={48} height={42} patternTransform="rotate(-10)">
                <image href={`${artwork}/${scope === 'korea' ? 'connect' : selected.pose}.webp`} x={4} y={1} width={34} height={36} />
              </pattern>
            </defs>
            <g className={styles.land}>
              {regions.map((region, index) => (
                <use
                  key={region.id}
                  href={`${mapFile}#${region.id}`}
                  data-map-region={region.id}
                  data-selected={region.id === selected.id}
                  style={{
                    '--region-color': region.color,
                    '--land-delay': `${index === 0 ? 90 : nationalRouteStart + 500 + (index - 1) * nationalRouteInterval}ms`,
                  } as CSSProperties}
                  onClick={() => selectRegion(region)}
                />
              ))}
            </g>
            {!isOrigin && <use key={revision} href={`${mapFile}#${selected.id}`} className={styles.poseFill} />}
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
                  {(region.id === selected.id || region.id === origin.id) && <circle className={styles.pinPing} r={12} />}
                  <circle className={styles.pinHalo} r={12} />
                  <rect className={styles.socket} x={-7} y={-6} width={14} height={12} rx={3} />
                  <path className={styles.socketSlots} d="M-2.5 -2v4M2.5 -2v4" />
                </g>
              ))}
              {regions.map(region => region.labelOffset && (
                <g
                  className={styles.mapLabel}
                  key={region.id}
                  data-map-label={region.id}
                  data-selected={region.id === selected.id}
                  transform={`translate(${region.point[0] + region.labelOffset[0]} ${region.point[1] + region.labelOffset[1]})`}
                >
                  <text textAnchor={region.labelOffset[0] < 0 ? 'end' : 'start'}>{region.label}</text>
                </g>
              ))}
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
          {showCompanyReel && <CompanyMaedungIntro logoUrl={companyLogo} onShowMap={() => selectRegion(introMaps.korea.origin, 'korea')} />}
        </div>

        <div className={styles.regionList} role="group" aria-label={scope === 'korea' ? '전국 지도 지역 선택' : '세계지도 지역 선택'}>
          {regions.map(region => (
            <button
              key={region.id}
              data-region-select={region.id}
              type="button"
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
          <a href="https://www.mapchart.net/asia-detailed.html">MapChart 대한민국</a> · <a href="https://www.mapchart.net/world.html">MapChart 세계</a> · <a href="https://creativecommons.org/licenses/by-sa/4.0/">CC BY-SA 4.0</a> · 경계 및 권역 편집
        </p>
      </div>
    </section>
  );
}
