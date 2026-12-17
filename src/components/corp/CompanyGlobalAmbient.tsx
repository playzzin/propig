'use client';

import { useEffect, useRef } from 'react';
import { readTour, subscribe } from './tour/tourState';
import styles from './CompanyGlobalAmbient.module.css';

type Rgb = [number, number, number];
type Layer = 0 | 1 | 2;
type Facade = 'glass' | 'concrete' | 'tower';
type Roof = 'flat' | 'step' | 'slant' | 'antenna' | 'spire';
type Star = { x: number; y: number; depth: number; size: number; speed: number; phase: number; warm: boolean };
type Meteor = { x: number; y: number; start: number; angle: number; length: number };
type Building = {
  layer: Layer; x: number; w: number; h: number; side: number; roofExtra: number;
  facade: Facade; roof: Roof; crown: boolean; sprite: HTMLCanvasElement | null;
  offset: number; count: number; rows: number; beacons: [number, number, number][];
  sweepAt: number; sweepOn: boolean;
};
type BurstKind = 'peony' | 'ring' | 'willow' | 'crackle';
type Rocket = { x: number; y: number; vy: number; burstY: number; color: Rgb; kind: BurstKind; trail: number };
type Spark = { x: number; y: number; px: number; py: number; vx: number; vy: number; age: number; life: number; color: Rgb; size: number; drag: number; gravity: number; twinkle: boolean };
type Flash = { x: number; y: number; age: number; color: Rgb };
type Plane = {
  x: number; y: number; travel: number; baseY: number; dir: 1 | -1; speed: number; amp: number; freq: number; phase: number;
  size: number; loopAt: number; loopRadius: number; looping: number; trail: { x: number; y: number }[]; heading: number;
};
type ShipKind = 'cargo' | 'ferry' | 'boat';
type Ship = { kind: ShipKind; x: number; lane: number; dir: 1 | -1; speed: number; phase: number; tint: number };
type Car = { x: number; lane: 0 | 1; speed: number };

const TAU = Math.PI * 2;
const palette: Rgb[] = [[255, 214, 120], [255, 138, 182], [126, 226, 255], [176, 255, 196], [206, 168, 255], [255, 255, 236]];
const containerColors = ['#7c3a35', '#2d5674', '#a07936', '#3b664b', '#5e4675', '#8a5a2e'];
const panSpeed = [4, 9, 16] as const;
const carColors = ['#e85d5d', '#f5f5f5', '#3b6fd6', '#2c2c2c', '#f2c14e', '#7a8a99'];
const layerSpec = [
  { min: 0.035, max: 0.085, tall: 0.1, tallMax: 0.13, wMin: 12, wMax: 28, gapMin: 0, gapMax: 3, side: 0, win: [1, 1.2, 1.6, 2.4] },
  { min: 0.05, max: 0.115, tall: 0.12, tallMax: 0.19, wMin: 15, wMax: 34, gapMin: 1, gapMax: 6, side: 0.12, win: [1.3, 1.6, 1.9, 2.5] },
  { min: 0.06, max: 0.15, tall: 0.14, tallMax: 0.25, wMin: 19, wMax: 44, gapMin: 3, gapMax: 12, side: 0.16, win: [1.8, 2.2, 2.4, 3] },
] as const;

function seeded(seed: number) {
  let value = seed;
  return () => {
    value |= 0;
    value = (value + 0x6d2b79f5) | 0;
    let mixed = Math.imul(value ^ (value >>> 15), 1 | value);
    mixed = (mixed + Math.imul(mixed ^ (mixed >>> 7), 61 | mixed)) ^ mixed;
    return ((mixed ^ (mixed >>> 14)) >>> 0) / 4294967296;
  };
}

function toRgb(hex: string | undefined): Rgb {
  const clean = (hex ?? '').replace('#', '');
  const full = clean.length === 3 ? clean.split('').map(part => part + part).join('') : clean.slice(0, 6);
  const value = Number.parseInt(full, 16);
  return Number.isNaN(value) ? [255, 218, 132] : [(value >> 16) & 255, (value >> 8) & 255, value & 255];
}

const rgba = ([r, g, b]: Rgb, alpha: number) => `rgba(${r | 0}, ${g | 0}, ${b | 0}, ${Math.max(0, Math.min(1, alpha)).toFixed(3)})`;
const wrap = (value: number, size: number) => ((value % size) + size) % size;

const starSeed = seeded(20261208);
const stars: Star[] = Array.from({ length: 210 }, () => {
  const depth = 0.25 + starSeed() ** 1.7 * 0.75;
  return {
    x: starSeed(), y: starSeed() ** 1.2, depth,
    size: 0.35 + depth * (starSeed() > 0.93 ? 1.8 : 0.9),
    speed: 0.6 + starSeed() * 2.2, phase: starSeed() * TAU, warm: starSeed() > 0.78,
  };
});

function towerInset(building: Building, fromTop: number) {
  if (building.facade !== 'tower') return 0;
  if (fromTop < building.h * 0.2) return building.w * 0.27;
  if (fromTop < building.h * 0.45) return building.w * 0.13;
  return 0;
}

function bodyPath(g: CanvasRenderingContext2D, b: Building, top: number) {
  const { w, h } = b;
  const bottom = top + h;
  g.beginPath();
  if (b.facade === 'tower') {
    const a = w * 0.27;
    const c = w * 0.13;
    g.moveTo(0, bottom);
    g.lineTo(0, top + h * 0.45);
    g.lineTo(c, top + h * 0.45);
    g.lineTo(c, top + h * 0.2);
    g.lineTo(a, top + h * 0.2);
    g.lineTo(a, top);
    g.lineTo(w - a, top);
    g.lineTo(w - a, top + h * 0.2);
    g.lineTo(w - c, top + h * 0.2);
    g.lineTo(w - c, top + h * 0.45);
    g.lineTo(w, top + h * 0.45);
    g.lineTo(w, bottom);
  } else if (b.roof === 'slant') {
    g.moveTo(0, bottom);
    g.lineTo(0, top);
    g.lineTo(w, top - b.roofExtra * 0.9);
    g.lineTo(w, bottom);
  } else {
    g.rect(0, top, w, h);
  }
  g.closePath();
}

export default function CompanyGlobalAmbient({ accent = '#ffda84', time = 'night' }: { accent?: string; time?: 'night' | 'day' }) {
  const canvasRef = useRef<HTMLCanvasElement>(null);
  const targetColor = useRef<Rgb>(toRgb(accent));

  useEffect(() => {
    targetColor.current = toRgb(accent);
  }, [accent]);

  useEffect(() => {
    const canvas = canvasRef.current;
    const context = canvas?.getContext('2d');
    if (!canvas || !context) return;
    const ctx = context;

    const reduced = window.matchMedia('(prefers-reduced-motion: reduce)');
    let still = reduced.matches;
    const day = time === 'day';
    const C = (night: string, light: string) => (day ? light : night);
    const color: Rgb = [...targetColor.current];
    const pointer = { x: 0, y: 0, tx: 0, ty: 0 };
    const rand = seeded(9071);
    let width = 0;
    let height = 0;
    let ratio = 1;
    let base = 500;
    let groundY = 0;
    let waterTop = 0;
    let skylineTop = 0;
    let worldW = 1600;
    let farStrip: HTMLCanvasElement | null = null;
    let mirror: HTMLCanvasElement | null = null;
    let buildings: Building[] = [];
    let winX = new Float32Array(0);
    let winY = new Float32Array(0);
    let winRow = new Uint16Array(0);
    let winW = new Float32Array(0);
    let winH = new Float32Array(0);
    let level = new Float32Array(0);
    let target = new Uint8Array(0);
    let tone = new Uint8Array(0);
    const pan = [0, 0, 0];
    const rockets: Rocket[] = [];
    const sparks: Spark[] = [];
    const flashes: Flash[] = [];
    const meteors: Meteor[] = [];
    const planes: Plane[] = [];
    const ships: Ship[] = [];
    const cars: Car[] = [];
    const glints = Array.from({ length: 46 }, () => ({ x: rand(), y: rand(), w: 4 + rand() * 14, phase: rand() * TAU }));
    const clouds = Array.from({ length: 7 }, () => ({ x: rand() * 1.3 - 0.2, y: 0.08 + rand() * 0.42, s: 0.6 + rand() * 0.9, speed: 5 + rand() * 9 }));
    const birds = Array.from({ length: 6 }, () => ({ x: rand(), y: 0.1 + rand() * 0.32, speed: 22 + rand() * 24, phase: rand() * TAU, size: 4 + rand() * 3 }));
    const balloons: { x: number; y: number; vy: number; size: number; phase: number; color: Rgb }[] = [];
    let nextBalloon = 0.6;
    let nextMeteor = 3;
    let nextRocket = 0.3;
    let nextSweep = 1;
    let frame = 0;
    let visible = true;
    let lastFrame = 0;
    let clock = 0;

    function makeCanvas(w: number, h: number) {
      const sprite = document.createElement('canvas');
      sprite.width = Math.max(1, Math.ceil(w * ratio));
      sprite.height = Math.max(1, Math.ceil(h * ratio));
      const g = sprite.getContext('2d')!;
      g.setTransform(ratio, 0, 0, ratio, 0, 0);
      return { sprite, g };
    }

    function paintBuilding(g: CanvasRenderingContext2D, b: Building, left: number, top: number, bake: boolean) {
      const layer = b.layer;
      g.save();
      g.translate(left, 0);
      if (b.side > 0 && b.facade !== 'tower') {
        const lift = b.side * 0.45;
        g.fillStyle = layer === 2 ? C('#03060e', '#4b6380') : C('#08101f', '#5f7895');
        g.beginPath();
        g.moveTo(b.w, top + b.h);
        g.lineTo(b.w, top);
        g.lineTo(b.w + b.side, top - lift);
        g.lineTo(b.w + b.side, top + b.h);
        g.closePath();
        g.fill();
        if (b.roof !== 'slant') {
          g.fillStyle = layer === 2 ? C('#22355a', '#dbe7f2') : C('#1d2c4c', '#cfdeec');
          g.beginPath();
          g.moveTo(0, top);
          g.lineTo(b.side, top - lift);
          g.lineTo(b.w + b.side, top - lift);
          g.lineTo(b.w, top);
          g.closePath();
          g.fill();
        }
      }

      const face = g.createLinearGradient(0, top, 0, top + b.h);
      if (layer === 0) {
        face.addColorStop(0, C('#1d2d57', '#b4cbe1'));
        face.addColorStop(1, C('#14224a', '#a3bdd6'));
      } else if (b.facade === 'glass' || b.facade === 'tower') {
        face.addColorStop(0, layer === 2 ? C('#1c3360', '#9cc3e4') : C('#1c2f58', '#a9c8e3'));
        face.addColorStop(0.55, layer === 2 ? C('#0e1c3a', '#6f9bc4') : C('#132447', '#86abcd'));
        face.addColorStop(1, layer === 2 ? C('#060c1b', '#4b759f') : C('#0c1733', '#6a90b6'));
      } else {
        face.addColorStop(0, layer === 2 ? C('#222b44', '#ddd4c5') : C('#1f2945', '#d8d1c5'));
        face.addColorStop(1, layer === 2 ? C('#090d18', '#a69c8c') : C('#0f162b', '#b3ab9e'));
      }
      bodyPath(g, b, top);
      g.fillStyle = face;
      g.fill();

      g.save();
      bodyPath(g, b, top);
      g.clip();
      if (layer > 0) {
        if (b.facade !== 'concrete') {
          g.fillStyle = C('rgba(150, 196, 255, 0.07)', 'rgba(255, 255, 255, 0.2)');
          for (let x = 1.5; x < b.w; x += layer === 2 ? 3.2 : 2.6) g.fillRect(x, top, 0.6, b.h);
          const sheen = g.createLinearGradient(0, top, b.w, top + b.h * 0.6);
          sheen.addColorStop(0, 'rgba(160, 205, 255, 0)');
          sheen.addColorStop(0.45, C('rgba(160, 205, 255, 0.1)', 'rgba(255, 255, 255, 0.5)'));
          sheen.addColorStop(0.55, 'rgba(160, 205, 255, 0)');
          g.fillStyle = sheen;
          g.fillRect(0, top - 20, b.w, b.h + 20);
        } else {
          g.fillStyle = C('rgba(255, 255, 255, 0.035)', 'rgba(70, 55, 40, 0.07)');
          for (let y = top + 6; y < top + b.h; y += 7) g.fillRect(0, y, b.w, 0.7);
        }
        g.fillStyle = C('rgba(170, 205, 255, 0.14)', 'rgba(255, 255, 255, 0.5)');
        g.fillRect(0, top, 0.8, b.h);
      }
      for (let index = b.offset; index < b.offset + b.count; index += 1) {
        const lit = bake && target[index];
        g.fillStyle = lit
          ? (tone[index] === 0 ? C('rgba(190, 225, 255, 0.55)', 'rgba(236, 247, 255, 0.8)') : C('rgba(255, 214, 140, 0.6)', 'rgba(208, 230, 250, 0.75)'))
          : layer === 2 ? C('rgba(40, 62, 104, 0.5)', 'rgba(52, 92, 132, 0.42)') : C('rgba(36, 56, 96, 0.4)', 'rgba(70, 110, 150, 0.3)');
        g.fillRect(winX[index]!, winY[index]! + top - b.roofExtra, winW[index]!, winH[index]!);
      }
      const shade = g.createLinearGradient(0, top + b.h * 0.6, 0, top + b.h);
      shade.addColorStop(0, 'rgba(2, 6, 14, 0)');
      shade.addColorStop(1, C('rgba(2, 6, 14, 0.45)', 'rgba(40, 60, 90, 0.22)'));
      g.fillStyle = shade;
      g.fillRect(0, top, b.w, b.h);
      g.restore();

      g.strokeStyle = layer === 2 ? C('rgba(190, 215, 255, 0.22)', 'rgba(255, 255, 255, 0.75)') : C('rgba(170, 200, 255, 0.14)', 'rgba(255, 255, 255, 0.55)');
      g.lineWidth = 0.8;
      g.beginPath();
      if (b.facade === 'tower') {
        g.moveTo(b.w * 0.27, top + 0.4);
        g.lineTo(b.w * 0.73, top + 0.4);
      } else if (b.roof === 'slant') {
        g.moveTo(0, top);
        g.lineTo(b.w, top - b.roofExtra * 0.9);
      } else {
        g.moveTo(0, top + 0.4);
        g.lineTo(b.w, top + 0.4);
      }
      g.stroke();

      g.fillStyle = layer === 0 ? C('#1b2a52', '#9fb6cc') : C('#121d36', '#7d8fa3');
      if (b.roof === 'flat' && layer > 0) {
        const units = 1 + Math.floor((b.w / 14) % 3);
        for (let unit = 0; unit < units; unit += 1) {
          const ux = 3 + unit * (b.w / (units + 0.4));
          g.fillRect(ux, top - 2.6, Math.min(6, b.w * 0.18), 2.6);
        }
        g.fillRect(b.w * 0.7, top - 4.5, 3, 4.5);
        g.beginPath();
        g.ellipse(b.w * 0.7 + 1.5, top - 4.5, 1.5, 0.7, 0, 0, TAU);
        g.fill();
      } else if (b.roof === 'step') {
        g.fillStyle = layer === 0 ? C('#1b2a52', '#9fb6cc') : C('#16233f', '#8ea4ba');
        g.fillRect(b.w * 0.18, top - b.roofExtra * 0.55, b.w * 0.64, b.roofExtra * 0.55);
        g.fillRect(b.w * 0.34, top - b.roofExtra, b.w * 0.32, b.roofExtra * 0.45);
      } else if (b.roof === 'antenna') {
        g.fillRect(b.w * 0.25, top - 3, b.w * 0.5, 3);
        g.strokeStyle = layer === 0 ? C('#22325e', '#8aa0b6') : C('#1a2848', '#5d6f82');
        g.lineWidth = 1;
        g.beginPath();
        g.moveTo(b.w * 0.5, top - 3);
        g.lineTo(b.w * 0.5, top - b.roofExtra);
        g.stroke();
      } else if (b.roof === 'spire') {
        g.fillStyle = layer === 2 ? C('#1a2a4c', '#8fa9c4') : C('#18264a', '#9db4cb');
        g.beginPath();
        g.moveTo(b.w * 0.38, top);
        g.lineTo(b.w * 0.5, top - b.roofExtra);
        g.lineTo(b.w * 0.62, top);
        g.closePath();
        g.fill();
      }
      g.restore();
    }

    function buildCity() {
      const city = seeded(4242);
      const list: Building[] = [];
      const xs: number[] = [];
      const ys: number[] = [];
      const rows: number[] = [];
      const ws: number[] = [];
      const hs: number[] = [];
      worldW = Math.max(width + 360, 1500);

      for (const layer of [0, 1, 2] as const) {
        const spec = layerSpec[layer];
        const landmarks = layer === 0 ? [] : layer === 1 ? [worldW * 0.42] : [worldW * 0.18, worldW * 0.7];
        for (let x = 0; x < worldW - 10;) {
          const nearLandmark = landmarks.some(spot => Math.abs(spot - x) < 30);
          const tall = nearLandmark || city() < 0.08;
          const w = Math.min(worldW - x, tall ? spec.wMin + 8 + city() * 14 : spec.wMin + city() * (spec.wMax - spec.wMin));
          if (w < 8) break;
          const h = base * (tall ? spec.tall + city() * (spec.tallMax - spec.tall) : spec.min + city() * (spec.max - spec.min));
          const pick = city();
          const facade: Facade = nearLandmark && layer > 0 ? 'tower' : pick > 0.55 ? 'glass' : 'concrete';
          const roof: Roof = facade === 'tower' ? 'spire' : tall ? (city() > 0.5 ? 'antenna' : 'step')
            : pick > 0.86 ? 'slant' : pick > 0.7 ? 'antenna' : pick > 0.52 ? 'step' : 'flat';
          const roofExtra = roof === 'spire' ? h * 0.24 : roof === 'antenna' ? 9 + h * 0.08 : roof === 'step' ? 6 : roof === 'slant' ? w * 0.3 : 5;
          const side = Math.round(w * spec.side);
          const building: Building = {
            layer, x, w, h, side, roofExtra: roofExtra + side * 0.5, facade, roof,
            crown: layer > 0 && (facade === 'tower' || (tall && city() > 0.4) || city() > 0.9),
            sprite: null, offset: xs.length, count: 0, rows: 0, beacons: [], sweepAt: -99, sweepOn: true,
          };
          const [ww, wh, gx, gy] = spec.win;
          const cellW = facade === 'concrete' ? ww + gx + 0.6 : ww + gx;
          const cellH = wh + gy;
          const top = building.roofExtra;
          const totalRows = Math.max(1, Math.floor((h - 6) / cellH));
          for (let row = 0; row < totalRows; row += 1) {
            const y = top + 4 + row * cellH;
            const inset = towerInset(building, y - top);
            for (let wx = 2.5 + inset; wx + ww <= w - 2 - inset; wx += cellW) {
              xs.push(wx);
              ys.push(y);
              rows.push(row);
              ws.push(facade === 'concrete' && layer === 2 && city() > 0.85 ? ww * 2 + gx : ww);
              hs.push(wh);
            }
          }
          building.count = xs.length - building.offset;
          building.rows = totalRows;
          if (roof === 'antenna' || roof === 'spire') building.beacons.push([w * 0.5, 1, city() * TAU]);
          if (facade === 'tower') building.beacons.push([w * 0.27, top + 1, city() * TAU], [w * 0.73, top + 1, city() * TAU]);
          list.push(building);
          x += w + spec.gapMin + city() * (spec.gapMax - spec.gapMin) + side;
        }
      }

      const total = xs.length;
      winX = Float32Array.from(xs);
      winY = Float32Array.from(ys);
      winRow = Uint16Array.from(rows);
      winW = Float32Array.from(ws);
      winH = Float32Array.from(hs);
      level = new Float32Array(total);
      target = new Uint8Array(total);
      tone = new Uint8Array(total);
      for (const b of list) {
        const density = b.layer === 0 ? 0.32 : b.facade === 'glass' ? 0.42 : 0.34;
        const coolBias = b.facade === 'glass' ? 0.45 : 0.15;
        for (let index = b.offset; index < b.offset + b.count; index += 1) {
          const on = city() < density ? 1 : 0;
          target[index] = on;
          level[index] = on;
          tone[index] = city() < coolBias ? 0 : city() < 0.75 ? 1 : 2;
        }
      }
      buildings = list;

      const farHeight = base * 0.2;
      const strip = makeCanvas(worldW, farHeight);
      for (const b of list) {
        if (b.layer !== 0) continue;
        paintBuilding(strip.g, b, b.x, farHeight - b.h, true);
      }
      const haze = strip.g.createLinearGradient(0, 0, 0, farHeight);
      haze.addColorStop(0, C('rgba(26, 46, 92, 0.15)', 'rgba(225, 238, 250, 0.15)'));
      haze.addColorStop(1, C('rgba(26, 46, 92, 0.55)', 'rgba(225, 238, 250, 0.5)'));
      strip.g.fillStyle = haze;
      strip.g.fillRect(0, 0, worldW, farHeight);
      farStrip = strip.sprite;

      for (const b of list) {
        if (b.layer === 0) continue;
        const sprite = makeCanvas(b.w + b.side + 2, b.h + b.roofExtra + 2);
        paintBuilding(sprite.g, b, 0, b.roofExtra, false);
        b.sprite = sprite.sprite;
      }
    }

    function spawnShip(anywhere: boolean) {
      const pick = rand();
      const kind: ShipKind = pick > 0.62 ? 'cargo' : pick > 0.3 ? 'ferry' : 'boat';
      const lane = 0.15 + rand() * 0.8;
      const dir: 1 | -1 = rand() > 0.5 ? 1 : -1;
      const speed = kind === 'boat' ? 30 + rand() * 26 : kind === 'ferry' ? 18 + rand() * 12 : 10 + rand() * 8;
      const ship: Ship = { kind, x: 0, lane, dir, speed, phase: rand() * TAU, tint: rand() };
      const velocity = shipVelocity(ship);
      ship.x = anywhere ? rand() * width : velocity > 0 ? -90 : width + 90;
      ships.push(ship);
    }

    function shipScale(ship: Ship) {
      const riverH = height - waterTop;
      return Math.max(0.45, Math.min(1.25, 0.5 + ship.lane * 0.75)) * Math.min(1, riverH / 70 + 0.25);
    }

    function shipVelocity(ship: Ship) {
      const lanePan = panSpeed[2] * (1.05 + ship.lane * 0.5);
      let velocity = ship.dir * ship.speed * shipScale(ship) * 1.4 - lanePan;
      if (Math.abs(velocity) < 8) velocity = velocity < 0 ? -8 : 8;
      return velocity;
    }

    function spawnPlane(time: number, anywhere: boolean) {
      const dir: 1 | -1 = rand() > 0.5 ? 1 : -1;
      const depth = 0.55 + rand() * 0.45;
      const speed = (46 + rand() * 58) * depth;
      const x = anywhere ? rand() * width : dir > 0 ? -60 : width + 60;
      planes.push({
        x, y: 0, travel: x, baseY: Math.max(30, skylineTop - 40) * (0.12 + rand() * 0.78), dir, speed,
        amp: 10 + rand() * 26, freq: 0.35 + rand() * 0.5, phase: rand() * TAU, size: (7 + rand() * 6) * depth,
        loopAt: rand() > 0.35 ? time + 2 + rand() * 7 : Infinity, loopRadius: 20 + rand() * 16, looping: -1,
        trail: [], heading: dir > 0 ? 0 : Math.PI,
      });
    }

    function resize() {
      const box = canvas!.getBoundingClientRect();
      ratio = Math.min(window.devicePixelRatio || 1, 1.75);
      width = box.width;
      height = box.height;
      if (!width || !height) return;
      canvas!.width = Math.round(width * ratio);
      canvas!.height = Math.round(height * ratio);
      ctx.setTransform(ratio, 0, 0, ratio, 0, 0);
      base = Math.max(380, Math.min(height, 700));
      const riverH = Math.max(46, Math.min(96, height * 0.13));
      waterTop = height - riverH;
      groundY = waterTop - 5;
      skylineTop = groundY - base * 0.27;
      buildCity();
      planes.length = 0;
      ships.length = 0;
      cars.length = 0;
      const compact = width < 700;
      for (let index = 0; index < (compact ? 3 : 5); index += 1) spawnPlane(clock, true);
      for (let index = 0; index < (compact ? 2 : 4); index += 1) spawnShip(true);
      for (let index = 0; index < Math.round(width / 38); index += 1) {
        cars.push({ x: rand() * width, lane: rand() > 0.5 ? 1 : 0, speed: 26 + rand() * 30 });
      }
      if (still) draw(0);
    }

    function launch() {
      const kinds: BurstKind[] = ['peony', 'peony', 'ring', 'willow', 'crackle'];
      const kind = kinds[Math.floor(rand() * kinds.length)] ?? 'peony';
      const tint = rand() > 0.55 ? ([...color] as Rgb) : palette[Math.floor(rand() * palette.length)] ?? palette[0]!;
      const x = width * (0.08 + rand() * 0.84);
      const burstY = Math.min(skylineTop - 50, height * (0.08 + rand() * 0.24));
      const startY = groundY - 4;
      rockets.push({ x, y: startY, vy: -Math.sqrt(2 * 300 * Math.max(80, startY - burstY)) * 1.04, burstY, color: kind === 'willow' ? [255, 206, 120] : tint, kind, trail: 0 });
    }

    function burst(rocket: Rocket) {
      const scale = Math.max(0.6, Math.min(1.05, height / 640));
      const count = rocket.kind === 'ring' ? 48 : rocket.kind === 'willow' ? 80 : 74;
      for (let index = 0; index < count; index += 1) {
        const angle = (index / count) * TAU + rand() * 0.12;
        const power = rocket.kind === 'ring' ? 220 : 100 + rand() * 160;
        const second = rocket.kind === 'peony' && index % 3 === 0;
        sparks.push({
          x: rocket.x, y: rocket.y, px: rocket.x, py: rocket.y,
          vx: Math.cos(angle) * power * scale, vy: Math.sin(angle) * power * scale,
          age: 0, life: rocket.kind === 'willow' ? 2.8 + rand() * 0.7 : 1.9 + rand() * 0.8,
          color: second ? palette[Math.floor(rand() * palette.length)] ?? rocket.color : rocket.color,
          size: rocket.kind === 'willow' ? 1.7 : 2.1, drag: rocket.kind === 'willow' ? 0.978 : 0.962,
          gravity: rocket.kind === 'willow' ? 70 : 52, twinkle: rocket.kind === 'crackle' || rand() > 0.82,
        });
      }
      flashes.push({ x: rocket.x, y: rocket.y, age: 0, color: rocket.color });
      if (sparks.length > 900) sparks.splice(0, sparks.length - 900);
    }

    function updateFireworks(time: number, dt: number) {
      if (time > nextRocket) {
        launch();
        if (rand() > 0.7) launch();
        nextRocket = time + 0.8 + rand() * 1.2;
      }
      for (let index = rockets.length - 1; index >= 0; index -= 1) {
        const rocket = rockets[index]!;
        rocket.vy += 300 * dt;
        rocket.y += rocket.vy * dt;
        rocket.x -= panSpeed[1] * dt;
        rocket.trail += dt;
        if (rocket.y <= rocket.burstY || rocket.vy > -25) {
          burst(rocket);
          rockets.splice(index, 1);
        }
      }
      for (let index = sparks.length - 1; index >= 0; index -= 1) {
        const spark = sparks[index]!;
        spark.age += dt;
        if (spark.age >= spark.life) { sparks.splice(index, 1); continue; }
        spark.px = spark.x;
        spark.py = spark.y;
        const slow = spark.drag ** (dt * 60);
        spark.vx *= slow;
        spark.vy = spark.vy * slow + spark.gravity * dt;
        spark.x += spark.vx * dt - panSpeed[1] * dt;
        spark.y += spark.vy * dt;
      }
      for (let index = flashes.length - 1; index >= 0; index -= 1) {
        const flash = flashes[index]!;
        flash.age += dt;
        flash.x -= panSpeed[1] * dt;
        if (flash.age > 0.6) flashes.splice(index, 1);
      }
    }

    function drawFireworks(time: number) {
      ctx.save();
      ctx.globalCompositeOperation = 'lighter';
      for (const flash of flashes) {
        const fade = 1 - flash.age / 0.6;
        const radius = 70 + flash.age * 320;
        const glow = ctx.createRadialGradient(flash.x, flash.y, 0, flash.x, flash.y, radius);
        glow.addColorStop(0, rgba(flash.color, 0.38 * fade));
        glow.addColorStop(1, rgba(flash.color, 0));
        ctx.fillStyle = glow;
        ctx.fillRect(flash.x - radius, flash.y - radius, radius * 2, radius * 2);
      }
      ctx.lineCap = 'round';
      for (const rocket of rockets) {
        ctx.strokeStyle = 'rgba(255, 236, 190, 0.8)';
        ctx.lineWidth = 1.4;
        ctx.beginPath();
        ctx.moveTo(rocket.x, rocket.y);
        ctx.lineTo(rocket.x + Math.sin(rocket.trail * 30) * 1.2, rocket.y + 14);
        ctx.stroke();
      }
      for (const spark of sparks) {
        const remain = 1 - spark.age / spark.life;
        let alpha = remain ** 0.85;
        if (spark.twinkle && spark.age > spark.life * 0.35) alpha *= Math.sin(time * 40 + spark.vx) > 0 ? 1 : 0.15;
        ctx.strokeStyle = rgba(spark.color, alpha);
        ctx.lineWidth = spark.size * (0.5 + remain * 0.7);
        ctx.beginPath();
        ctx.moveTo(spark.px - (spark.x - spark.px) * 1.5, spark.py - (spark.y - spark.py) * 1.5);
        ctx.lineTo(spark.x, spark.y);
        ctx.stroke();
      }
      ctx.restore();
    }

    function screenX(b: Building) {
      return wrap(b.x - pan[b.layer]! + pointer.x * (b.layer === 2 ? 8 : 4), worldW) - 120;
    }

    function updateWindows(time: number, dt: number) {
      const flips = Math.max(1, Math.round(level.length * 0.0012 * dt * 60 * 0.4));
      for (let count = 0; count < flips; count += 1) {
        const index = Math.floor(rand() * level.length);
        target[index] = target[index] ? (rand() > 0.35 ? 0 : 1) : rand() > 0.45 ? 1 : 0;
      }
      if (time > nextSweep) {
        const candidates = buildings.filter(b => b.layer === 2 && b.rows > 6 && screenX(b) > 0 && screenX(b) < width - b.w);
        const chosen = candidates[Math.floor(rand() * candidates.length)];
        if (chosen) {
          chosen.sweepAt = time;
          chosen.sweepOn = rand() > 0.35;
        }
        nextSweep = time + 1.2 + rand() * 2;
      }
      for (const b of buildings) {
        const elapsed = time - b.sweepAt;
        if (elapsed < 0 || elapsed > b.rows * 0.06 + 0.2) continue;
        const floors = Math.floor(elapsed / 0.06);
        for (let index = b.offset; index < b.offset + b.count; index += 1) {
          const row = winRow[index]!;
          const order = b.sweepOn ? b.rows - 1 - row : row;
          if (order < floors) target[index] = b.sweepOn ? 1 : 0;
        }
      }
      const step = Math.min(1, dt * 6);
      for (let index = 0; index < level.length; index += 1) {
        const goal = target[index]!;
        const current = level[index]!;
        if (current !== goal) level[index] = Math.abs(goal - current) < 0.02 ? goal : current + (goal - current) * step;
      }
    }

    function drawLayer(layer: 1 | 2, time: number) {
      const buckets = Array.from({ length: 15 }, () => new Path2D());
      const crowns: [number, number, number][] = [];
      const beacons: [number, number, number][] = [];
      for (const b of buildings) {
        if (b.layer !== layer || !b.sprite) continue;
        const x = screenX(b);
        if (x > width + 10 || x + b.w + b.side < -10) continue;
        const top = groundY - b.h;
        ctx.drawImage(b.sprite, x, top - b.roofExtra, b.sprite.width / ratio, b.sprite.height / ratio);
        for (let index = b.offset; index < b.offset + b.count; index += 1) {
          const amount = level[index]!;
          if (amount < 0.06) continue;
          const bucket = Math.min(4, Math.floor(amount * 5)) + tone[index]! * 5;
          buckets[bucket]!.rect(x + winX[index]!, top - b.roofExtra + winY[index]!, winW[index]!, winH[index]!);
        }
        if (b.crown) crowns.push([x + (b.facade === 'tower' ? b.w * 0.27 : 0), top + 0.6, b.facade === 'tower' ? b.w * 0.46 : b.w]);
        for (const [bx, by, phase] of b.beacons) beacons.push([x + bx, top - b.roofExtra + by, phase]);
      }
      const tones: Rgb[] = [[186, 226, 255], [255, 212, 138], [255, 168, 112]];
      for (let bucket = 0; bucket < 15 && !day; bucket += 1) {
        const shade = tones[Math.floor(bucket / 5)]!;
        const strength = ((bucket % 5) + 1) / 5;
        ctx.fillStyle = rgba(shade, strength * (layer === 2 ? 0.95 : 0.6));
        ctx.fill(buckets[bucket]!);
      }
      for (const [x, y, w] of crowns) {
        ctx.fillStyle = rgba(color, 0.22);
        ctx.fillRect(x, y - 1.5, w, 3);
        ctx.fillStyle = rgba(color, layer === 2 ? 0.95 : 0.6);
        ctx.fillRect(x, y - 0.5, w, 1);
      }
      for (const [x, y, phase] of beacons) {
        const blink = (still ? 0.8 : Math.max(0, Math.sin(time * 2.4 + phase)) ** 6) * (day ? 0.55 : 1);
        if (blink < 0.02) continue;
        const glow = ctx.createRadialGradient(x, y, 0, x, y, 7);
        glow.addColorStop(0, `rgba(255, 96, 96, ${0.95 * blink})`);
        glow.addColorStop(1, 'rgba(255, 70, 70, 0)');
        ctx.fillStyle = glow;
        ctx.fillRect(x - 7, y - 7, 14, 14);
      }
    }

    function drawCity(time: number) {
      const glow = ctx.createLinearGradient(0, skylineTop - base * 0.12, 0, groundY);
      glow.addColorStop(0, rgba(color, 0));
      glow.addColorStop(0.6, rgba(color, 0.08));
      glow.addColorStop(1, C('rgba(255, 168, 108, 0.24)', 'rgba(255, 246, 225, 0.35)'));
      ctx.fillStyle = glow;
      ctx.fillRect(0, skylineTop - base * 0.12, width, groundY - skylineTop + base * 0.12);

      if (farStrip) {
        const stripW = farStrip.width / ratio;
        const stripH = farStrip.height / ratio;
        const offset = -wrap(pan[0]! - pointer.x * 2, worldW);
        for (let x = offset; x < width; x += stripW) ctx.drawImage(farStrip, x, groundY - stripH, stripW, stripH);
      }
      const hazeTop = groundY - base * 0.2;
      const haze = ctx.createLinearGradient(0, hazeTop, 0, groundY);
      haze.addColorStop(0, C('rgba(16, 34, 72, 0)', 'rgba(220, 235, 250, 0)'));
      haze.addColorStop(1, C('rgba(16, 34, 72, 0.5)', 'rgba(220, 235, 250, 0.55)'));
      ctx.fillStyle = haze;
      ctx.fillRect(0, hazeTop, width, groundY - hazeTop);

      drawLayer(1, time);
      const mist = ctx.createLinearGradient(0, groundY - base * 0.08, 0, groundY);
      mist.addColorStop(0, C('rgba(20, 40, 80, 0)', 'rgba(225, 238, 250, 0)'));
      mist.addColorStop(1, C('rgba(20, 40, 80, 0.35)', 'rgba(225, 238, 250, 0.45)'));
      ctx.fillStyle = mist;
      ctx.fillRect(0, groundY - base * 0.08, width, base * 0.08);
      drawLayer(2, time);

      ctx.fillStyle = C('#060c19', '#7b8a99');
      ctx.fillRect(0, groundY, width, waterTop - groundY + 1);
      ctx.fillStyle = C('rgba(160, 190, 230, 0.16)', 'rgba(255, 255, 255, 0.6)');
      ctx.fillRect(0, groundY, width, 0.7);
      const lampGap = 24;
      const lampShift = wrap(pan[2]!, lampGap);
      for (let x = -lampShift; x < width + lampGap; x += lampGap) {
        if (day) {
          ctx.fillStyle = '#4c5d70';
          ctx.fillRect(x - 0.5, groundY - 7, 1, 7);
          ctx.fillRect(x - 1.5, groundY - 7.5, 3, 1.2);
          continue;
        }
        const lamp = ctx.createRadialGradient(x, groundY - 2.5, 0, x, groundY - 2.5, 6);
        lamp.addColorStop(0, 'rgba(255, 214, 150, 0.85)');
        lamp.addColorStop(1, 'rgba(255, 190, 120, 0)');
        ctx.fillStyle = lamp;
        ctx.fillRect(x - 6, groundY - 8.5, 12, 12);
      }
      for (const car of cars) {
        const y = groundY + (car.lane ? 3.4 : 1.8);
        if (day) {
          ctx.fillStyle = carColors[Math.floor(car.speed) % carColors.length]!;
          ctx.fillRect(car.x, y - 1, 3.4, 1.8);
          continue;
        }
        ctx.fillStyle = car.lane ? 'rgba(255, 246, 220, 0.95)' : 'rgba(255, 80, 80, 0.9)';
        ctx.fillRect(car.x, y - 0.6, 2.2, 1.2);
      }
    }

    function updateTraffic(dt: number) {
      for (const car of cars) {
        car.x += (car.lane ? car.speed : -car.speed) * dt - panSpeed[2] * dt;
        if (car.x < -10) car.x += width + 20;
        if (car.x > width + 10) car.x -= width + 20;
      }
      for (let index = ships.length - 1; index >= 0; index -= 1) {
        const ship = ships[index]!;
        ship.x += shipVelocity(ship) * dt;
        if (ship.x < -140 || ship.x > width + 140) {
          ships.splice(index, 1);
          spawnShip(false);
        }
      }
      pan[0]! += panSpeed[0] * dt;
      pan[1]! += panSpeed[1] * dt;
      pan[2]! += panSpeed[2] * dt;
    }

    function drawWater(time: number) {
      const riverH = height - waterTop;
      ctx.fillStyle = C('#040a18', '#4b8cc2');
      ctx.fillRect(0, waterTop, width, riverH);
      const stretch = 1.5;
      const bandTop = Math.max(0, waterTop - riverH * stretch - 4);
      const bandH = waterTop - bandTop;
      const bandPixels = Math.max(1, Math.round(bandH * ratio));
      if (!mirror) mirror = document.createElement('canvas');
      if (mirror.width !== canvas!.width || mirror.height !== bandPixels) {
        mirror.width = canvas!.width;
        mirror.height = bandPixels;
      }
      const mirrorContext = mirror.getContext('2d')!;
      mirrorContext.clearRect(0, 0, mirror.width, mirror.height);
      mirrorContext.drawImage(canvas!, 0, Math.round(bandTop * ratio), canvas!.width, bandPixels, 0, 0, mirror.width, bandPixels);
      for (let dy = 0; dy < riverH; dy += 2) {
        const sourceY = waterTop - 1 - dy * stretch - 2 * stretch - bandTop;
        if (sourceY < 0) break;
        const ripple = still ? 0 : Math.sin(time * 1.7 + dy * 0.42) * (0.6 + dy * 0.09);
        ctx.globalAlpha = 0.55 * (1 - dy / riverH * 0.7);
        ctx.drawImage(mirror, 0, Math.round(sourceY * ratio), mirror.width, Math.max(1, Math.round(2 * stretch * ratio)), ripple, waterTop + dy, width, 2);
      }
      ctx.globalAlpha = 1;
      const deep = ctx.createLinearGradient(0, waterTop, 0, height);
      deep.addColorStop(0, C('rgba(6, 16, 38, 0.35)', 'rgba(70, 150, 210, 0.35)'));
      deep.addColorStop(1, C('rgba(3, 8, 20, 0.8)', 'rgba(20, 80, 135, 0.6)'));
      ctx.fillStyle = deep;
      ctx.fillRect(0, waterTop, width, riverH);
      for (const flash of flashes) {
        const fade = 1 - flash.age / 0.6;
        const glow = ctx.createRadialGradient(flash.x, waterTop + riverH * 0.4, 0, flash.x, waterTop + riverH * 0.4, 120);
        glow.addColorStop(0, rgba(flash.color, 0.2 * fade));
        glow.addColorStop(1, rgba(flash.color, 0));
        ctx.fillStyle = glow;
        ctx.fillRect(flash.x - 120, waterTop, 240, riverH);
      }
      for (const glint of glints) {
        const shimmer = still ? 0.5 : 0.5 + 0.5 * Math.sin(time * 2.2 + glint.phase);
        const x = wrap(glint.x * width - pan[2]! * 1.2, width + 40) - 20;
        const y = waterTop + 3 + glint.y * (riverH - 5);
        ctx.fillStyle = day ? `rgba(255, 255, 255, ${0.55 * shimmer})` : `rgba(190, 220, 255, ${0.18 * shimmer})`;
        ctx.fillRect(x, y, glint.w * (0.5 + glint.y), 0.8);
      }
      ctx.fillStyle = 'rgba(150, 190, 240, 0.22)';
      ctx.fillRect(0, waterTop, width, 0.8);
    }

    function lightStreak(x: number, y: number, light: Rgb, size: number) {
      const streak = ctx.createLinearGradient(0, y, 0, y + size * 9);
      streak.addColorStop(0, rgba(light, 0.45));
      streak.addColorStop(1, rgba(light, 0));
      ctx.fillStyle = streak;
      ctx.fillRect(x - size * 0.6, y, size * 1.2, size * 9);
    }

    function drawShips(time: number) {
      const riverH = height - waterTop;
      const ordered = [...ships].sort((a, b) => a.lane - b.lane);
      for (const ship of ordered) {
        const s = shipScale(ship);
        const y = waterTop + 5 + ship.lane * (riverH - 10);
        const bob = still ? 0 : Math.sin(time * 1.6 + ship.phase) * 0.5;
        const length = ship.kind === 'cargo' ? 70 : ship.kind === 'ferry' ? 48 : 18;
        const velocity = shipVelocity(ship);
        const sternX = ship.x - ship.dir * length * 0.5 * s;
        const wakeDir = velocity > 0 ? -1 : 1;
        const wake = ctx.createLinearGradient(sternX, 0, sternX + wakeDir * 70 * s, 0);
        wake.addColorStop(0, 'rgba(220, 235, 255, 0.45)');
        wake.addColorStop(1, 'rgba(220, 235, 255, 0)');
        ctx.fillStyle = wake;
        ctx.fillRect(Math.min(sternX, sternX + wakeDir * 70 * s), y - 0.4, 70 * s, 1.1);
        ctx.fillStyle = 'rgba(220, 235, 255, 0.18)';
        ctx.fillRect(Math.min(sternX, sternX + wakeDir * 110 * s), y + 1.6 * s, 110 * s, 0.8);

        ctx.save();
        ctx.translate(ship.x, y + bob);
        ctx.scale(ship.dir * s, s);
        const lights: [number, number, Rgb][] = [];
        if (ship.kind === 'cargo') {
          ctx.fillStyle = '#0b1322';
          ctx.beginPath();
          ctx.moveTo(-35, 0);
          ctx.lineTo(-36, -7);
          ctx.lineTo(34, -7);
          ctx.lineTo(37, -9);
          ctx.lineTo(31, 0);
          ctx.closePath();
          ctx.fill();
          ctx.fillStyle = '#6e2a2a';
          ctx.fillRect(-35, -1.6, 67, 1.6);
          ctx.fillStyle = 'rgba(170, 200, 240, 0.22)';
          ctx.fillRect(-36, -7, 70, 0.7);
          for (let stack = 0; stack < 9; stack += 1) {
            const levels = 1 + ((stack * 7 + Math.floor(ship.tint * 10)) % 3);
            for (let tier = 0; tier < levels; tier += 1) {
              ctx.fillStyle = containerColors[(stack * 3 + tier + Math.floor(ship.tint * 6)) % containerColors.length]!;
              ctx.fillRect(-16 + stack * 5.4, -10.6 - tier * 3.4, 5, 3.2);
            }
          }
          ctx.fillStyle = '#18233a';
          ctx.fillRect(-33, -18, 11, 11);
          ctx.fillRect(-31, -21, 7, 3);
          ctx.fillStyle = 'rgba(255, 220, 150, 0.9)';
          for (let pane = 0; pane < 4; pane += 1) ctx.fillRect(-32 + pane * 2.6, -16, 1.6, 1.2);
          ctx.strokeStyle = '#1b2742';
          ctx.lineWidth = 0.8;
          ctx.beginPath();
          ctx.moveTo(-27.5, -21);
          ctx.lineTo(-27.5, -27);
          ctx.moveTo(30, -9);
          ctx.lineTo(30, -16);
          ctx.stroke();
          lights.push([-27.5, -27, [255, 250, 235]], [30, -16, [255, 250, 235]], [-28, -16, [255, 214, 140]]);
        } else if (ship.kind === 'ferry') {
          ctx.fillStyle = '#7d8ea8';
          ctx.beginPath();
          ctx.moveTo(-24, 0);
          ctx.lineTo(-25, -6);
          ctx.lineTo(22, -6);
          ctx.lineTo(25, -4);
          ctx.lineTo(20, 0);
          ctx.closePath();
          ctx.fill();
          ctx.fillStyle = '#16213a';
          ctx.fillRect(-24, -1.4, 46, 1.4);
          ctx.fillStyle = '#9aabc4';
          ctx.fillRect(-20, -11, 36, 5);
          ctx.fillStyle = '#8b9cb7';
          ctx.fillRect(-14, -15, 22, 4);
          ctx.fillStyle = rgba(color, 0.95);
          ctx.fillRect(-4, -19, 4, 4);
          ctx.fillStyle = 'rgba(255, 222, 160, 0.95)';
          for (let pane = 0; pane < 10; pane += 1) ctx.fillRect(-18.5 + pane * 3.4, -9.4, 2, 1.6);
          for (let pane = 0; pane < 6; pane += 1) ctx.fillRect(-12.5 + pane * 3.3, -13.6, 1.8, 1.4);
          lights.push([-10, -9, [255, 222, 160]], [4, -9, [255, 222, 160]], [12, -13, [255, 222, 160]]);
        } else {
          ctx.fillStyle = '#0f1a2e';
          ctx.beginPath();
          ctx.moveTo(-9, 0);
          ctx.lineTo(-9, -3);
          ctx.lineTo(9, -3);
          ctx.lineTo(6, 0);
          ctx.closePath();
          ctx.fill();
          ctx.fillStyle = '#c3cfdf';
          ctx.fillRect(-5, -6, 6, 3);
          const beam = ctx.createLinearGradient(8, 0, 30, 0);
          beam.addColorStop(0, 'rgba(255, 250, 225, 0.35)');
          beam.addColorStop(1, 'rgba(255, 250, 225, 0)');
          ctx.fillStyle = beam;
          ctx.beginPath();
          ctx.moveTo(8, -2.5);
          ctx.lineTo(30, -6);
          ctx.lineTo(30, 1);
          ctx.closePath();
          ctx.fill();
          lights.push([8, -2.5, [255, 250, 230]], [-2, -6, [255, 96, 96]]);
        }
        ctx.restore();
        for (const [lx, ly, light] of lights) {
          const x = ship.x + lx * ship.dir * s;
          const ly2 = y + bob + ly * s;
          const glow = ctx.createRadialGradient(x, ly2, 0, x, ly2, 4 * s + 1);
          glow.addColorStop(0, rgba(light, 0.9));
          glow.addColorStop(1, rgba(light, 0));
          ctx.fillStyle = glow;
          ctx.fillRect(x - 5, ly2 - 5, 10, 10);
          lightStreak(x, y + 1.5, light, s);
        }
      }
    }

    function updatePlanes(time: number, dt: number) {
      for (let index = planes.length - 1; index >= 0; index -= 1) {
        const plane = planes[index]!;
        const before = { x: plane.x, y: plane.y };
        let offsetX = 0;
        let offsetY = 0;
        if (plane.looping < 0 && time >= plane.loopAt) plane.looping = 0;
        if (plane.looping >= 0) {
          const duration = (TAU * plane.loopRadius) / plane.speed;
          plane.looping += dt;
          const angle = Math.min(TAU, (plane.looping / duration) * TAU);
          offsetX = plane.dir * plane.loopRadius * Math.sin(angle);
          offsetY = -plane.loopRadius * (1 - Math.cos(angle));
          if (plane.looping >= duration) {
            plane.looping = -1;
            plane.loopAt = rand() > 0.5 ? time + 4 + rand() * 6 : Infinity;
          }
        } else {
          plane.travel += plane.dir * plane.speed * dt;
        }
        plane.x = plane.travel + offsetX;
        plane.y = plane.baseY + plane.amp * Math.sin(time * plane.freq + plane.phase) + offsetY;
        const dx = plane.x - before.x;
        const dy = plane.y - before.y;
        if (Math.abs(dx) + Math.abs(dy) > 0.01) plane.heading = Math.atan2(dy, dx);
        plane.trail.push({ x: plane.x, y: plane.y });
        if (plane.trail.length > 34) plane.trail.shift();
        if (plane.x < -90 || plane.x > width + 90) {
          planes.splice(index, 1);
          spawnPlane(time, false);
        }
      }
    }

    function drawPlanes() {
      const shiftX = pointer.x * 14;
      const shiftY = pointer.y * 8;
      for (const plane of planes) {
        ctx.save();
        ctx.translate(shiftX, shiftY);
        ctx.setLineDash([2.5, 4.5]);
        ctx.lineWidth = 1;
        for (let index = 1; index < plane.trail.length; index += 2) {
          const from = plane.trail[index - 1]!;
          const to = plane.trail[index]!;
          ctx.strokeStyle = `rgba(230, 242, 255, ${(index / plane.trail.length) * 0.4})`;
          ctx.beginPath();
          ctx.moveTo(from.x, from.y);
          ctx.lineTo(to.x, to.y);
          ctx.stroke();
        }
        ctx.setLineDash([]);
        const s = plane.size;
        ctx.translate(plane.x, plane.y);
        ctx.rotate(plane.heading);
        if (Math.cos(plane.heading) < 0) ctx.scale(1, -1);
        ctx.shadowColor = 'rgba(2, 8, 20, 0.6)';
        ctx.shadowBlur = 6;
        ctx.shadowOffsetY = 3;
        ctx.fillStyle = '#fff8e2';
        ctx.beginPath();
        ctx.moveTo(s, 0);
        ctx.lineTo(-s, -s * 0.62);
        ctx.lineTo(-s * 0.45, 0);
        ctx.closePath();
        ctx.fill();
        ctx.shadowColor = 'transparent';
        ctx.fillStyle = '#c9def3';
        ctx.beginPath();
        ctx.moveTo(s, 0);
        ctx.lineTo(-s * 0.45, 0);
        ctx.lineTo(-s * 0.78, s * 0.42);
        ctx.closePath();
        ctx.fill();
        ctx.restore();
      }
    }

    function updateDaySky(time: number, dt: number) {
      for (const cloud of clouds) {
        cloud.x += (cloud.speed * dt) / Math.max(1, width);
        if (cloud.x > 1.25) cloud.x = -0.3;
      }
      for (const bird of birds) {
        bird.x += (bird.speed * dt) / Math.max(1, width);
        if (bird.x > 1.1) {
          bird.x = -0.1;
          bird.y = 0.08 + rand() * 0.32;
        }
      }
      if (time > nextBalloon) {
        balloons.push({
          x: width * (0.05 + rand() * 0.9), y: groundY + 10, vy: 26 + rand() * 22, size: 7 + rand() * 6,
          phase: rand() * TAU, color: palette[Math.floor(rand() * palette.length)] ?? palette[0]!,
        });
        nextBalloon = time + 1.4 + rand() * 1.8;
      }
      for (let index = balloons.length - 1; index >= 0; index -= 1) {
        const balloon = balloons[index]!;
        balloon.y -= balloon.vy * dt;
        balloon.x -= panSpeed[1] * dt * 0.5;
        if (balloon.y < -40) balloons.splice(index, 1);
      }
    }

    function drawDaySky(time: number) {
      const sunX = width * 0.82 + pointer.x * 6;
      const sunY = Math.max(40, skylineTop * 0.26) + pointer.y * 4;
      const sun = ctx.createRadialGradient(sunX, sunY, 0, sunX, sunY, 120);
      sun.addColorStop(0, 'rgba(255, 252, 230, 0.95)');
      sun.addColorStop(0.18, 'rgba(255, 236, 160, 0.85)');
      sun.addColorStop(0.32, 'rgba(255, 230, 160, 0.25)');
      sun.addColorStop(1, 'rgba(255, 230, 160, 0)');
      ctx.fillStyle = sun;
      ctx.fillRect(sunX - 120, sunY - 120, 240, 240);
      ctx.save();
      ctx.translate(sunX, sunY);
      ctx.rotate(still ? 0 : time * 0.05);
      ctx.fillStyle = 'rgba(255, 244, 200, 0.18)';
      for (let ray = 0; ray < 12; ray += 1) {
        ctx.rotate(TAU / 12);
        ctx.beginPath();
        ctx.moveTo(-5, 26);
        ctx.lineTo(5, 26);
        ctx.lineTo(0, 96);
        ctx.closePath();
        ctx.fill();
      }
      ctx.restore();

      for (const cloud of clouds) {
        const x = cloud.x * width + pointer.x * 8 * cloud.s;
        const y = cloud.y * skylineTop + pointer.y * 4;
        const r = 18 * cloud.s;
        ctx.fillStyle = 'rgba(160, 196, 230, 0.35)';
        ctx.beginPath();
        ctx.ellipse(x + r * 0.2, y + r * 0.55, r * 2.1, r * 0.5, 0, 0, TAU);
        ctx.fill();
        ctx.fillStyle = 'rgba(255, 255, 255, 0.92)';
        ctx.beginPath();
        ctx.ellipse(x - r, y + r * 0.2, r * 1.1, r * 0.7, 0, 0, TAU);
        ctx.ellipse(x, y - r * 0.25, r * 1.25, r * 1.05, 0, 0, TAU);
        ctx.ellipse(x + r * 1.15, y + r * 0.1, r * 1.05, r * 0.8, 0, 0, TAU);
        ctx.ellipse(x + r * 0.1, y + r * 0.45, r * 2, r * 0.55, 0, 0, TAU);
        ctx.fill();
      }

      ctx.strokeStyle = 'rgba(40, 60, 84, 0.75)';
      ctx.lineWidth = 1.4;
      ctx.lineCap = 'round';
      for (const bird of birds) {
        const x = bird.x * width;
        const y = bird.y * skylineTop + Math.sin(time * 1.3 + bird.phase) * 6;
        const flap = still ? 0.4 : Math.sin(time * 9 + bird.phase) * 0.8;
        const s = bird.size;
        ctx.beginPath();
        ctx.moveTo(x - s, y - s * 0.3 * flap);
        ctx.quadraticCurveTo(x - s * 0.45, y - s * 0.8 * flap - 1, x, y);
        ctx.quadraticCurveTo(x + s * 0.45, y - s * 0.8 * flap - 1, x + s, y - s * 0.3 * flap);
        ctx.stroke();
      }

      for (const balloon of balloons) {
        const sway = Math.sin(time * 1.6 + balloon.phase) * 6;
        const x = balloon.x + sway;
        const y = balloon.y;
        const r = balloon.size;
        ctx.strokeStyle = 'rgba(80, 90, 110, 0.55)';
        ctx.lineWidth = 0.8;
        ctx.beginPath();
        ctx.moveTo(x, y + r * 1.2);
        ctx.quadraticCurveTo(x - sway * 0.6, y + r * 2.4, x + sway * 0.3, y + r * 3.6);
        ctx.stroke();
        const body = ctx.createRadialGradient(x - r * 0.35, y - r * 0.4, r * 0.1, x, y, r * 1.2);
        body.addColorStop(0, 'rgba(255, 255, 255, 0.95)');
        body.addColorStop(0.25, rgba(balloon.color, 1));
        body.addColorStop(1, rgba([balloon.color[0] * 0.7, balloon.color[1] * 0.7, balloon.color[2] * 0.7], 1));
        ctx.fillStyle = body;
        ctx.beginPath();
        ctx.ellipse(x, y, r * 0.9, r * 1.15, 0, 0, TAU);
        ctx.fill();
        ctx.fillStyle = rgba(balloon.color, 1);
        ctx.beginPath();
        ctx.moveTo(x - 2, y + r * 1.2);
        ctx.lineTo(x + 2, y + r * 1.2);
        ctx.lineTo(x, y + r * 1.05);
        ctx.closePath();
        ctx.fill();
      }
    }

    function drawSky(time: number) {
      const compact = width < 700;
      for (const star of stars) {
        if (compact && star.depth < 0.42) continue;
        const drift = still ? 0 : time * 3 * star.depth;
        const x = wrap(star.x * width + drift + pointer.x * 16 * star.depth, width);
        const y = star.y * skylineTop * 0.95 + pointer.y * 10 * star.depth;
        const shimmer = still ? 0.75 : 0.45 + 0.55 * (0.5 + 0.5 * Math.sin(time * star.speed + star.phase));
        const alpha = shimmer * (0.25 + star.depth * 0.7);
        ctx.fillStyle = star.warm ? `rgba(255, 233, 196, ${alpha})` : `rgba(214, 233, 255, ${alpha})`;
        ctx.beginPath();
        ctx.arc(x, y, star.size, 0, TAU);
        ctx.fill();
        if (star.size > 1.45) {
          const spike = star.size * 5 * shimmer;
          ctx.strokeStyle = `rgba(235, 244, 255, ${alpha * 0.4})`;
          ctx.lineWidth = 0.6;
          ctx.beginPath();
          ctx.moveTo(x - spike, y);
          ctx.lineTo(x + spike, y);
          ctx.moveTo(x, y - spike);
          ctx.lineTo(x, y + spike);
          ctx.stroke();
        }
      }
      if (!still && time > nextMeteor) {
        meteors.push({ x: width * (0.35 + rand() * 0.6), y: skylineTop * rand() * 0.4, start: time, angle: Math.PI * (0.8 + rand() * 0.08), length: 110 + rand() * 100 });
        nextMeteor = time + 6 + rand() * 7;
      }
      for (let index = meteors.length - 1; index >= 0; index -= 1) {
        const meteor = meteors[index]!;
        const age = time - meteor.start;
        if (age > 1) { meteors.splice(index, 1); continue; }
        const headX = meteor.x + Math.cos(meteor.angle) * age * 500;
        const headY = meteor.y + Math.sin(meteor.angle) * age * 500;
        const tailX = headX - Math.cos(meteor.angle) * meteor.length;
        const tailY = headY - Math.sin(meteor.angle) * meteor.length;
        const streak = ctx.createLinearGradient(tailX, tailY, headX, headY);
        streak.addColorStop(0, 'rgba(190, 226, 255, 0)');
        streak.addColorStop(1, `rgba(255, 250, 235, ${0.8 * Math.sin(age * Math.PI)})`);
        ctx.strokeStyle = streak;
        ctx.lineWidth = 1.5;
        ctx.lineCap = 'round';
        ctx.beginPath();
        ctx.moveTo(tailX, tailY);
        ctx.lineTo(headX, headY);
        ctx.stroke();
      }
    }

    function draw(dt: number) {
      if (!width || !height) return;
      clock += dt;
      for (let channel = 0; channel < 3; channel += 1) color[channel]! += (targetColor.current[channel]! - color[channel]!) * Math.min(1, dt * 2.5);
      pointer.x += (pointer.tx - pointer.x) * Math.min(1, dt * 3);
      pointer.y += (pointer.ty - pointer.y) * Math.min(1, dt * 3);
      if (!still) {
        updateTraffic(dt);
        if (day) updateDaySky(clock, dt);
        else {
          updateFireworks(clock, dt);
          updateWindows(clock, dt);
        }
        updatePlanes(clock, dt);
      }
      ctx.clearRect(0, 0, width, height);
      if (day) drawDaySky(clock);
      else {
        drawSky(clock);
        drawFireworks(clock);
      }
      drawCity(clock);
      drawWater(clock);
      drawShips(clock);
      drawPlanes();
    }

    function loop(now: number) {
      frame = 0;
      if (!visible || document.hidden) return;
      const dt = lastFrame ? Math.min(0.05, (now - lastFrame) / 1000) : 0.016;
      lastFrame = now;
      draw(dt);
      frame = window.requestAnimationFrame(loop);
    }

    function start() {
      if (still || frame || !visible || document.hidden || readTour().paused) return;
      lastFrame = 0;
      frame = window.requestAnimationFrame(loop);
    }

    function stop() {
      if (frame) window.cancelAnimationFrame(frame);
      frame = 0;
    }

    function follow(event: PointerEvent) {
      if (event.pointerType !== 'mouse') return;
      const box = canvas!.getBoundingClientRect();
      pointer.tx = Math.max(-1, Math.min(1, ((event.clientX - box.left) / box.width - 0.5) * 2));
      pointer.ty = Math.max(-1, Math.min(1, ((event.clientY - box.top) / box.height - 0.5) * 2));
    }

    function onVisibility() {
      if (document.hidden || readTour().paused) stop(); else start();
    }

    function onMotion() {
      still = reduced.matches;
      if (!still) return start();
      stop();
      draw(0);
    }

    const resizer = new ResizeObserver(resize);
    resizer.observe(canvas);
    const watcher = new IntersectionObserver(([entry]) => {
      visible = Boolean(entry?.isIntersecting);
      if (visible) start(); else stop();
    });
    watcher.observe(canvas);
    const unsubscribe = subscribe(onVisibility);
    reduced.addEventListener('change', onMotion);
    window.addEventListener('pointermove', follow, { passive: true });
    document.addEventListener('visibilitychange', onVisibility);
    resize();
    start();

    return () => {
      stop();
      resizer.disconnect();
      watcher.disconnect();
      unsubscribe();
      reduced.removeEventListener('change', onMotion);
      window.removeEventListener('pointermove', follow);
      document.removeEventListener('visibilitychange', onVisibility);
    };
  }, [time]);

  return (
    <div className={styles.ambient} data-time={time} aria-hidden="true">
      <span className={styles.aurora} />
      <span className={styles.aurora} data-second />
      <canvas ref={canvasRef} className={styles.sky} />
      <span className={styles.vignette} />
      <span className={styles.grain} />
    </div>
  );
}
