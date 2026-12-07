'use client';

import { useEffect, useRef, useState, type CSSProperties } from 'react';
import CompanyGlobalStoryStage, { globalIntroArtwork, type GlobalIntroPose } from './CompanyGlobalStoryStage';
import styles from './CompanyGlobalIntroduction.module.css';

const artwork = globalIntroArtwork;
const mapFile = `${artwork}/world-map.svg`;
const mapWidth = 895.92;
const mapHeight = 471.76;

type Point = readonly [x: number, y: number];

type Scene = {
  pose: GlobalIntroPose;
  title: string;
  description: string;
  reaction: string;
};

type Region = Scene & {
  id: string;
  label: string;
  shortLabel?: string;
  color: string;
  point: Point;
};

type Destination = Region & { bend: Point };

const origin: Region = {
  id: 'origin', label: '대한민국', color: '#ffd981', point: [766, 200], pose: 'orbit',
  title: '지구부터 꼭 잡고 출발!',
  description: 'SIMPLYPIG는 현장에서 발견한 불편을 웹·앱, 업무 도구, 콘텐츠로 해결합니다.',
  reaction: '놓치면 한 바퀴 더!',
};

const destinations: Destination[] = [
  {
    id: 'asia', label: '아시아', color: '#7af0ca', point: [720, 282], bend: [810, 282], pose: 'connect',
    title: '딸깍! 현장이 켜졌습니다.',
    description: 'IoT 센서가 모은 신호를 현장 화면에 연결해 작업 흐름을 한눈에 보여줍니다.',
    reaction: '신호 잡았다!',
  },
  {
    id: 'europe', label: '유럽', color: '#dcbfff', point: [474, 151], bend: [660, 26], pose: 'contract',
    title: '계약서는 하늘로!',
    description: '시연 화면을 같이 보며 무엇을 만들지 정합니다. 합의가 끝나자 그뚠이는 계약서를 꽃가루처럼 뿌립니다.',
    reaction: '사인 한 번, 종이 여덟 장!',
  },
  {
    id: 'north-america', label: '북아메리카', shortLabel: '북미', color: '#8fe6ff', point: [185, 190], bend: [458, -83], pose: 'cash',
    title: '정산 끝! 지폐는 상자로.',
    description: '만들고 운영한 일을 정산 화면에 모읍니다. 날아온 지폐는 그뚠이가 양팔로 쓸어 담습니다.',
    reaction: '한 장도 놓치면 안 돼!',
  },
  {
    id: 'south-america', label: '남아메리카', shortLabel: '남미', color: '#ffb8d4', point: [316, 330], bend: [526, 424], pose: 'story',
    title: '브랜드 이야기, 지도 밖까지.',
    description: '복잡한 제품과 일하는 방식을 한 장면씩 쉽게 이해할 수 있게 만듭니다.',
    reaction: '다음 편도 있어요!',
  },
  {
    id: 'africa', label: '아프리카', color: '#ffbc8a', point: [541, 294], bend: [648, 294], pose: 'build',
    title: '기록을 모으니 일이 보입니다.',
    description: '작업일지와 인력 현황을 ERP에 모아 현장과 사무실이 같은 기록을 봅니다.',
    reaction: '엑셀 창 하나 줄었다!',
  },
  {
    id: 'oceania', label: '오세아니아', color: '#adc5ff', point: [783, 375], bend: [895, 266], pose: 'connect',
    title: '플러그 꽂고, 오늘 할 일 끝!',
    description: '그뚠 위젯으로 메모, 일정, 할 일을 웹·앱·데스크톱에서 이어서 씁니다.',
    reaction: '이번엔 한 번에!',
  },
];

const regions = [origin, ...destinations];
const [asia, europe, northAmerica] = destinations;

const room: Scene = {
  pose: 'room', title: '시작은 방구석 책상 하나.',
  description: '노트북을 켜고 현장에서 겪은 불편을 하나씩 고칩니다. 지도 위로 나갈 준비는 아직 의자에 앉은 채로 시작합니다.',
  reaction: '일단 엔터부터!',
};

const launch: Scene = {
  pose: 'launch', title: '의자째 출발합니다!',
  description: '엔터를 누른 순간 의자가 로켓으로 변합니다. 대한민국에서 시작한 경로가 세계지도 위로 펼쳐집니다.',
  reaction: '의자 바퀴가 왜 떠?!',
};

const chapters = [
  { id: 'room', label: '방구석', region: origin, scene: room, duration: 2600 },
  { id: 'launch', label: '출발', region: origin, scene: launch, duration: 2550 },
  { id: 'connect', label: '연결', region: asia, scene: asia, duration: 2200 },
  { id: 'contract', label: '계약', region: europe, scene: europe, duration: 2550 },
  { id: 'cash', label: '정산', region: northAmerica, scene: northAmerica, duration: 2750 },
  { id: 'world', label: '세계', region: origin, scene: origin, duration: 2200 },
] as const;

type ChapterView = {
  kind: 'chapter';
  index: number;
  status: 'ready' | 'playing' | 'paused' | 'complete';
  elapsed: number;
  revision: number;
};

type IntroView = ChapterView | { kind: 'region'; region: Region; revision: number };

const startingView: ChapterView = { kind: 'chapter', index: 0, status: 'ready', elapsed: 0, revision: 0 };

function RouteArrow({ destination, index, highlighted }: { destination: Destination; index: number; highlighted: boolean }) {
  const [endX, endY] = destination.point;
  const [bendX, bendY] = destination.bend;
  const direction = Math.atan2(endY - bendY, endX - bendX) * 180 / Math.PI;
  const path = `M${origin.point.join(' ')} Q${bendX} ${bendY} ${endX} ${endY}`;
  const style = { '--route-color': destination.color, '--route-delay': `${index * 105}ms` } as CSSProperties;

  return (
    <g className={styles.route} style={style} data-highlighted={highlighted}>
      <path className={styles.routeTrail} d={path} />
      <path className={styles.routeLine} d={path} pathLength={1} />
      <g transform={`translate(${endX} ${endY}) rotate(${direction})`}>
        <path className={styles.routeTip} d="M-22 -6 -9 0 -22 6 -18 0Z" />
      </g>
    </g>
  );
}

function PlugMoment({ region, delay }: { region: Region; delay: number }) {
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

function MapCelebration({ region, kind }: { region: Region; kind: 'contract' | 'cash' }) {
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

export default function CompanyGlobalIntroduction() {
  const [view, setView] = useState<IntroView>(startingView);
  const beganAt = useRef<number | null>(null);
  const chapter = view.kind === 'chapter' ? chapters[view.index] : undefined;
  const selected = view.kind === 'region' ? view.region : chapters[view.index].region;
  const scene = chapter?.scene ?? selected;
  const isPlaying = view.kind === 'chapter' && view.status === 'playing';
  const isPaused = view.kind === 'chapter' && view.status === 'paused';
  const isOrigin = selected.id === origin.id;
  const isRoom = scene.pose === 'room';
  const isLaunch = scene.pose === 'launch';
  const plugStops = isRoom ? [] : isOrigin ? [asia, europe, northAmerica] : [selected];
  const effect = scene.pose === 'contract' || scene.pose === 'cash' ? scene.pose : undefined;
  const revision = `${chapter?.id ?? selected.id}-${view.revision}`;
  const regionStyle = { '--scene-color': selected.color } as CSSProperties;

  useEffect(() => {
    if (view.kind !== 'chapter') return;
    const next = chapters[view.index + 1];
    if (next) {
      const nextImage = new window.Image();
      nextImage.src = `${artwork}/${next.scene.pose}.webp`;
    }
    if (view.status !== 'playing') return;

    beganAt.current = window.performance.now();
    const remaining = Math.max(0, chapters[view.index].duration - view.elapsed);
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

  function selectRegion(region: Region) {
    setView(current => ({ kind: 'region', region, revision: current.revision + 1 }));
  }

  function selectChapter(index: number) {
    setView(current => ({ ...startingView, index, revision: current.revision + 1 }));
  }

  function toggleTour() {
    if (view.kind === 'chapter' && view.status === 'playing') {
      const elapsed = beganAt.current === null ? 0 : window.performance.now() - beganAt.current;
      setView({ ...view, status: 'paused', elapsed: view.elapsed + elapsed });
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
      id="company-introduction-hero"
      className={styles.hero}
      aria-labelledby="company-introduction-title"
      data-intro-chapter={chapter?.id}
      data-paused={isPaused}
      style={regionStyle}
    >
      <div className={styles.intro}>
        <div className={styles.copy}>
          <p className={styles.company}>SIMPLYPIG</p>
          <h1 id="company-introduction-title">방구석에서, <span>세계로!</span></h1>
          <p className={styles.instructions}>노트북 한 대로 시작한 그뚠이. 지도를 눌러 다음 장면을 열어 보세요.</p>
        </div>
        <div id="company-global-stage" className={styles.art}>
          <CompanyGlobalStoryStage key={revision} pose={scene.pose} reaction={scene.reaction} />
        </div>
        <div className={styles.controls}>
          <div className={styles.chapters} role="group" aria-label="인트로 장면 선택">
            {chapters.map((item, index) => {
              const current = chapter?.id === item.id;
              return (
                <button
                  key={item.id}
                  type="button"
                  data-chapter-select={item.id}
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
        <div className={styles.mapFrame} data-map-state={isRoom ? 'waiting' : 'active'}>
          <svg data-global-world-map className={styles.map} viewBox={`0 0 ${mapWidth} ${mapHeight}`} aria-hidden="true">
            <defs>
              <pattern id="company-global-pose-fill" patternUnits="userSpaceOnUse" width={48} height={42} patternTransform="rotate(-10)">
                <image href={`${artwork}/${selected.pose}.webp`} x={4} y={1} width={34} height={36} />
              </pattern>
            </defs>
            <g className={styles.land}>
              {regions.map(region => (
                <use
                  key={region.id}
                  href={`${mapFile}#${region.id}`}
                  data-map-region={region.id}
                  data-selected={region.id === selected.id}
                  onClick={() => selectRegion(region)}
                />
              ))}
            </g>
            {!isOrigin && <use key={revision} href={`${mapFile}#${selected.id}`} className={styles.poseFill} />}
            <g key={`routes-${revision}`} className={styles.routeLayer}>
              {destinations.map((destination, index) => (
                <RouteArrow key={destination.id} destination={destination} index={index} highlighted={isOrigin || destination.id === selected.id} />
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
                  <circle className={styles.pinHalo} r={12} />
                  <rect className={styles.socket} x={-7} y={-6} width={14} height={12} rx={3} />
                  <path className={styles.socketSlots} d="M-2.5 -2v4M2.5 -2v4" />
                </g>
              ))}
              <g className={styles.originLabel} transform={`translate(${origin.point[0] + 19} ${origin.point[1] - 23})`}>
                <text>대한민국</text>
              </g>
            </g>
            <g key={`effects-${revision}`}>
              {isLaunch && (
                <g className={styles.mapLaunch} data-map-effect="launch">
                  <image href={`${artwork}/launch.webp`} x={-34} y={-35} width={68} height={70} />
                </g>
              )}
              {plugStops.map((region, index) => <PlugMoment key={region.id} region={region} delay={isOrigin ? 630 + index * 720 : 190} />)}
              {effect && <MapCelebration region={selected} kind={effect} />}
            </g>
          </svg>
        </div>

        <div className={styles.regionList} role="group" aria-label="세계지도 지역 선택">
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
          <div key={revision} className={styles.sceneCopy}>
            <p className={styles.sceneRegion}>{chapter ? `${chapter.label} · ${selected.label}` : selected.label}</p>
            <h2>{scene.title}</h2>
            <p className={styles.sceneDescription}>{scene.description}</p>
          </div>
        </div>
        <p className={styles.attribution}>지도 <a href="https://www.mapchart.net/world.html">MapChart</a> · <a href="https://creativecommons.org/licenses/by-sa/4.0/">CC BY-SA 4.0</a> · 경계 단순화 및 지역별 편집</p>
      </div>
    </section>
  );
}
