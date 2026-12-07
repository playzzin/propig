'use client';

import Image from 'next/image';
import { useEffect, useState, type CSSProperties } from 'react';
import styles from './CompanyGlobalIntroduction.module.css';

const artwork = '/images/corp/global-intro';
const mapFile = `${artwork}/world-map.svg`;
const mapWidth = 895.92;
const mapHeight = 471.76;
const tourInterval = 2400;

const poses = {
  orbit: { width: 760, height: 695, description: '지구를 꼭 안은 그뚠이' },
  build: { width: 525, height: 532, description: '노트북을 두드리는 그뚠이' },
  connect: { width: 625, height: 417, description: '플러그를 들고 뛰어오르는 그뚠이' },
  story: { width: 525, height: 525, description: '책에서 별을 꺼내는 그뚠이' },
};

type Point = readonly [x: number, y: number];

type Region = {
  id: string;
  label: string;
  shortLabel?: string;
  color: string;
  point: Point;
  pose: keyof typeof poses;
  title: string;
  description: string;
  reaction: string;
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
    id: 'europe', label: '유럽', color: '#dcbfff', point: [474, 151], bend: [660, 26], pose: 'story',
    title: '오류도 그뚠스토리 한 컷으로.',
    description: '현장과 개발에서 겪은 시행착오를 읽기 편한 웹툰과 콘텐츠로 풀어냅니다.',
    reaction: '이 장면 저장!',
  },
  {
    id: 'north-america', label: '북아메리카', shortLabel: '북미', color: '#8fe6ff', point: [185, 190], bend: [458, -83], pose: 'build',
    title: '키보드가 먼저 도착했습니다.',
    description: '웹사이트와 앱으로 현장의 기록, 고객 화면, 운영 기능을 연결합니다.',
    reaction: '잠깐만, 배포 중!',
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

export default function CompanyGlobalIntroduction() {
  const [selectedIndex, setSelectedIndex] = useState(0);
  const [touring, setTouring] = useState(false);
  const [replay, setReplay] = useState(0);
  const selected = regions[selectedIndex];
  const pose = poses[selected.pose];
  const isOrigin = selected.id === origin.id;
  const plugStops = isOrigin ? destinations.slice(0, 3) : [selected];
  const regionStyle = { '--scene-color': selected.color } as CSSProperties;

  useEffect(() => {
    if (!touring) return;
    const timer = window.setTimeout(() => {
      if (selectedIndex < regions.length - 1) setSelectedIndex(selectedIndex + 1);
      else setTouring(false);
    }, tourInterval);
    return () => window.clearTimeout(timer);
  }, [selectedIndex, touring]);

  function selectRegion(index: number) {
    setTouring(false);
    setSelectedIndex(index);
    setReplay(count => count + 1);
  }

  function toggleTour() {
    if (touring) {
      setTouring(false);
      return;
    }
    setSelectedIndex(0);
    setReplay(count => count + 1);
    setTouring(true);
  }

  return (
    <section id="company-introduction-hero" className={styles.hero} aria-labelledby="company-introduction-title" style={regionStyle}>
      <div className={styles.intro}>
        <div className={styles.copy}>
          <p className={styles.company}>SIMPLYPIG</p>
          <h1 id="company-introduction-title">대한민국에서, <span>세계로!</span></h1>
          <p className={styles.instructions}>그뚠이와 함께 지도를 눌러 기술이 이어지는 이야기를 만나보세요.</p>
        </div>
        <div className={styles.art}>
          <span className={styles.orbit} aria-hidden="true" />
          <span className={styles.orbitGlint} aria-hidden="true" />
          <div key={`${selected.id}-${replay}`} className={styles.mascot} data-pose={selected.pose}>
            <Image
              data-scene-art
              src={`${artwork}/${selected.pose}.webp`}
              alt={pose.description}
              width={pose.width}
              height={pose.height}
              sizes="(max-width: 780px) 38vw, 350px"
              loading="eager"
            />
            <span className={styles.reaction} aria-hidden="true">{selected.reaction}</span>
          </div>
        </div>
        <div className={styles.actions}>
          <button id="company-global-tour" type="button" className={styles.tourButton} onClick={toggleTour} aria-pressed={touring}>
            <span className={touring ? styles.pause : styles.play} aria-hidden="true" />
            {touring ? '둘러보기 멈추기' : '한 바퀴 보기'}
          </button>
          <a href="#company-brands" className={styles.brandsLink}>브랜드 보기 <span aria-hidden="true">↓</span></a>
        </div>
      </div>

      <div className={styles.explorer}>
        <div className={styles.mapFrame}>
          <svg data-global-world-map className={styles.map} viewBox={`0 0 ${mapWidth} ${mapHeight}`} aria-hidden="true">
            <defs>
              <pattern id="company-global-pose-fill" patternUnits="userSpaceOnUse" width={48} height={42} patternTransform="rotate(-10)">
                <image href={`${artwork}/${selected.pose}.webp`} x={4} y={1} width={34} height={36} />
              </pattern>
            </defs>
            <g className={styles.land}>
              {regions.map((region, index) => (
                <use
                  key={region.id}
                  href={`${mapFile}#${region.id}`}
                  data-map-region={region.id}
                  data-selected={region.id === selected.id}
                  onClick={() => selectRegion(index)}
                />
              ))}
            </g>
            {!isOrigin && <use key={selected.id} href={`${mapFile}#${selected.id}`} className={styles.poseFill} />}
            <g key={`routes-${selected.id}-${replay}`} className={styles.routeLayer}>
              {destinations.map((destination, index) => (
                <RouteArrow key={destination.id} destination={destination} index={index} highlighted={isOrigin || destination.id === selected.id} />
              ))}
            </g>
            <g className={styles.destinationLayer}>
              {regions.map((region, index) => (
                <g
                  key={region.id}
                  transform={`translate(${region.point.join(' ')})`}
                  data-map-destination={region.id}
                  data-selected={region.id === selected.id}
                  style={{ '--pin-color': region.color } as CSSProperties}
                  onClick={() => selectRegion(index)}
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
            <g key={`plugs-${selected.id}-${replay}`}>
              {plugStops.map((region, index) => <PlugMoment key={region.id} region={region} delay={isOrigin ? 780 + index * 1030 : 150} />)}
            </g>
          </svg>
        </div>

        <div className={styles.regionList} role="group" aria-label="세계지도 지역 선택">
          {regions.map((region, index) => (
            <button
              key={region.id}
              data-region-select={region.id}
              type="button"
              aria-label={region.label}
              aria-pressed={region.id === selected.id}
              aria-controls="company-global-scene"
              style={{ '--pin-color': region.color } as CSSProperties}
              onClick={() => selectRegion(index)}
            >
              <span aria-hidden="true" />
              {region.shortLabel ?? region.label}
            </button>
          ))}
        </div>

        <div id="company-global-scene" className={styles.scene} data-region={selected.id} aria-live={touring ? 'off' : 'polite'} aria-atomic="true">
          <div key={selected.id} className={styles.sceneCopy}>
            <p className={styles.sceneRegion}>{selected.label}</p>
            <h2>{selected.title}</h2>
            <p className={styles.sceneDescription}>{selected.description}</p>
          </div>
        </div>
        <p className={styles.attribution}>지도 <a href="https://www.mapchart.net/world.html">MapChart</a> · <a href="https://creativecommons.org/licenses/by-sa/4.0/">CC BY-SA 4.0</a> · 경계 단순화 및 지역별 편집</p>
      </div>
    </section>
  );
}
