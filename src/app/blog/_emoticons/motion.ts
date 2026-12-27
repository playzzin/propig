import type { EmoId } from '@/components/corp/GeuttunStoryMotion';

// 한 줄짜리 원화는 4컷, 단독 원화는 원래 가로세로 비율로 그린다.
const staff = ['commute', 'leave', 'nod', 'overtime', 'sit', 'stamp', 'yes', 'face-clone', 'face-human'] as const;
const cast = [
  'dragon-down', 'dragon-fire', 'dragon-idle', 'dragon-roar', 'fly',
  'fx-impact', 'fx-fire', 'fx-slash',
  'geuttun-sword-dash', 'geuttun-sword-flail', 'geuttun-sword-jump', 'geuttun-sword-ready',
  'geuttun-sword-scared', 'geuttun-sword-slash', 'geuttun-sword-victory',
] as const;
const items = ['heart', 'star', 'coin', 'flame', 'anger', 'drop', 'puff', 'dust', 'note', 'bang', 'question', 'bulb', 'moth', 'cross', 'paper'] as const;
type Icon = 'box' | 'cash' | 'drink' | 'mail' | 'palm' | 'pin' | 'plane' | 'smoke' | 'steam' | 'wheel';
const stills = {
  sigh: 'ceo-show/ceo-sigh', empty: 'ceo-show/ceo-broke', slip: 'ceo-show/side-payslip',
  rider: 'ceo-show/side-rider', multitask: 'ceo-show/ceo-juggle', director: 'ceo-show/ceo-director',
  point: 'products/packages/layers/pkg-iot-starter-char', bored: 'products/packages/layers/pkg-web-ai-char',
  boss: 'products/automation/geudduni-pc', call: 'products/automation/geudduni-phone', dictate: 'products/automation/geudduni-voice',
  cold: 'products/iot/gddooni-cold', hot: 'products/iot/gddooni-hot', stretch: 'products/iot/gddooni-yawn',
  snack: 'products/iot/gddooni-snack', flop: 'products/iot/gddooni-sleep', sneak: 'products/iot/gddooni-sneak',
  remote: 'products/iot/gddooni-remote', vacuum: 'products/iot/robot-vacuum', type: 'products/iot/gddooni-type',
  sofa: 'products/iot/recliner-gddooni', bed: 'products/iot/recliner-sleep',
  brag: 'products/dev/dev-brag', tired: 'products/dev/dev-tired', panic: 'products/dev/dev-panic',
  pray: 'products/dev/dev-pray', hermit: 'products/dev/dev-hermit', wild: 'products/dev/dev-hermit-shock',
  bragging: 'products/global/ddunddun-success', show: 'products/global/ddunddun-point',
  riches: 'global-intro/cash', launch: 'global-intro/launch', globe: 'global-intro/orbit',
  headphones: 'products/commerce/geudduni-headphones', clock: 'products/commerce/geudduni-clock',
  camera: 'products/commerce/geudduni-camera', study: 'products/commerce/geudduni-lamp',
};

type Strip = EmoId | typeof staff[number] | typeof cast[number];
type Art = `${Strip}${1 | 2 | 3 | 4}` | keyof typeof stills | typeof items[number] | Icon | 'cup' | 'chairGhost' | 'ring' | `:${string}`;
// 첫 값은 재생 길이의 백분율. 위치는 그림 중심, 크기는 무대 폭 대비 %, 각도는 시계 방향.
type Position = [x?: number, y?: number, width?: number, degrees?: number, opacity?: number];
type Beat = [time: number, art: Art, ...position: Position];
export type Clip = {
  id: string; label: string; word: string; color: string; ms: number; poster: number; layers: Beat[][];
};

export function clip(id: string, label: string, word: string, color: string, ms: number, poster: number, ...layers: Beat[][]): Clip {
  return { id, label, word, color, ms, poster, layers };
}

export function act(...beats: Beat[]) {
  const [time, art, ...position] = beats[beats.length - 1];
  if (time < 100) beats.push([100, art, ...position]);
  return beats;
}

export function prop(art: Art, ...keys: [time: number, ...position: Position][]): Beat[] {
  return keys.map(([time, ...position]) => [time, art, ...position]);
}

export function pop(art: Art, at: number, x: number, y: number, size = 18, end = 96, angle = 0) {
  return prop(art, [at, x, y, 0, angle - 12], [at + 5, x, y, size * 1.2, angle + 5],
    [at + 9, x, y, size, angle], [end - 4, x, y, size, angle], [end, x, y, 0, angle]);
}

export function float(art: Art, at: number, x: number, y: number, size: number, dx: number, dy: number, duration = 30) {
  return prop(art, [at, x, y, 0], [at + 6, x + dx * .2, y + dy * .2, size, -8],
    [at + duration * .72, x + dx * .68, y + dy * .68, size * 1.15, 8],
    [at + duration, x + dx, y + dy, size * 1.26, 15, 0]);
}

export function burst(art: Art, at: number, x: number, y: number, radius = 30, size = 13) {
  return [-150, -106, -64, -22, 20].map((degrees, i) => {
    const r = degrees * Math.PI / 180;
    const dx = Math.cos(r) * radius;
    const dy = Math.sin(r) * radius;
    return prop(art, [at, x, y, 0], [at + 8, x + dx * .8, y + dy * .8, size, i * 30],
      [at + 21, x + dx * 1.25, y + dy + 12, size * .65, i * 65, 0]);
  });
}

export function impact(at: number, x: number, y: number, size: number): Beat[] {
  return [[at, 'fx-impact1', x, y, size], [at + 3, 'fx-impact2', x, y, size],
    [at + 7, 'fx-impact3', x, y, size * 1.1], [at + 12, 'fx-impact4', x, y, size * 1.3],
    [at + 18, 'fx-impact4', x, y, size * 1.4, 0, 0]];
}

function sprite(art: Art) {
  if (art === 'cup' || art === 'chairGhost' || art === 'ring' || art.startsWith(':')) return null;
  const strip = art.slice(0, -1);
  const frame = Number(art.slice(-1)) - 1;
  if (frame >= 0) {
    const folder = staff.some(name => name === strip) ? 'staff/gddooni/motion'
      : cast.some(name => name === strip) ? 'ceo-show/cast' : 'story/emoticons';
    return { path: folder + '/' + strip, frame };
  }
  if (art in stills) return { path: stills[art as keyof typeof stills] };
  return { path: (items.some(name => name === art) ? 'story/items/' : 'company-goal/icons/') + art };
}

// 이미지와 프레임의 대응은 한 번만 만든다. 재생 중에는 그 장면의 그림만 참조한다.
export async function loadClip(clip: Clip) {
  const images = new Map<string, HTMLImageElement>();
  const layers = clip.layers.map(track => track.map(([time, art, x = 50, y = 52, width = 92, angle = 0, alpha = 1]) => {
    const source = sprite(art);
    let image = source && images.get(source.path);
    if (source && !image) {
      image = new Image();
      image.src = '/images/corp/' + source.path + '.webp';
      images.set(source.path, image);
    }
    return { time, art, x, y, width, angle, alpha, image, frame: source?.frame };
  }));
  await Promise.all(Array.from(images.values(), image => image.decode()));

  // 컷은 즉시 교체하고 중심·회전·크기만 보간해 프레임 사이에 잔상이 남지 않는다.
  return (ctx: CanvasRenderingContext2D, time: number) => {
    ctx.clearRect(0, 0, 100, 100);
    for (const track of layers) {
      if (time < track[0].time || time > track[track.length - 1].time) continue;
      let i = 0;
      while (i + 1 < track.length && track[i + 1].time <= time) i++;
      const a = track[i];
      const b = track[i + 1] ?? a;
      const ratio = a === b ? 0 : (time - a.time) / (b.time - a.time);
      const mix = (from: number, to: number) => from + (to - from) * ratio;
      const w = mix(a.width, b.width);
      if (!w) continue;
      ctx.save();
      ctx.globalAlpha = mix(a.alpha, b.alpha);
      ctx.translate(mix(a.x, b.x), mix(a.y, b.y));
      ctx.rotate(mix(a.angle, b.angle) * Math.PI / 180);
      if (a.image) {
        const sw = a.frame === undefined ? a.image.naturalWidth : a.image.naturalWidth / 4;
        const sh = a.image.naturalHeight;
        const h = w * sh / sw;
        ctx.drawImage(a.image, (a.frame ?? 0) * sw, 0, sw, sh, -w / 2, -h / 2, w, h);
      } else if (a.art === 'cup') {
        drawCup(ctx, w);
      } else if (a.art === 'chairGhost') {
        drawChairGhost(ctx, w);
      } else if (a.art === 'ring') {
        ctx.lineWidth = w / 8;
        ctx.strokeStyle = '#fffefa';
        ctx.beginPath();
        ctx.ellipse(0, 0, w * .29, w * .47, 0, 0, Math.PI * 2);
        ctx.stroke();
      } else {
        ctx.font = '1000 40px "Malgun Gothic", sans-serif';
        ctx.textAlign = 'center';
        ctx.textBaseline = 'middle';
        ctx.lineJoin = 'round';
        ctx.lineWidth = 8;
        ctx.strokeStyle = '#fffdf4';
        ctx.fillStyle = '#2b2118';
        ctx.scale(w / 40, w / 40);
        ctx.strokeText(a.art.slice(1), 0, 0);
        ctx.fillText(a.art.slice(1), 0, 0);
      }
      ctx.restore();
    }
  };
}

// 의자가 부서진 뒤, 등받이에 작은 날개가 달려 올라간다.
function drawChairGhost(ctx: CanvasRenderingContext2D, width: number) {
  ctx.scale(width / 100, width / 100);
  ctx.lineCap = 'round';
  for (const side of [-1, 1]) {
    ctx.save();
    ctx.scale(side, 1);
    ctx.beginPath();
    ctx.moveTo(12, 13);
    ctx.quadraticCurveTo(11, -5, 49, -21);
    ctx.quadraticCurveTo(50, -10, 42, -6);
    ctx.quadraticCurveTo(48, 4, 33, 6);
    ctx.quadraticCurveTo(37, 15, 12, 13);
    ctx.fillStyle = '#fff';
    ctx.fill();
    ctx.strokeStyle = '#937988';
    ctx.lineWidth = 2;
    ctx.stroke();
    ctx.restore();
  }
  ctx.strokeStyle = '#efa600';
  ctx.lineWidth = 5;
  ctx.beginPath();
  ctx.ellipse(0, -33, 16, 5, 0, 0, Math.PI * 2);
  ctx.stroke();
  ctx.fillStyle = '#454456';
  ctx.beginPath();
  ctx.roundRect(-15, -20, 30, 27, 6);
  ctx.roundRect(-20, 8, 40, 9, 4);
  ctx.fill();
  ctx.fillRect(-3, 16, 6, 12);
  ctx.fillRect(-14, 26, 28, 4);
  ctx.fillRect(-14, 30, 5, 5);
  ctx.fillRect(9, 30, 5, 5);
}

function drawCup(ctx: CanvasRenderingContext2D, width: number) {
  ctx.scale(width / 100, width / 100);
  const red = ctx.createLinearGradient(-48, 0, 48, 0);
  red.addColorStop(0, '#951921');
  red.addColorStop(.32, '#ff6848');
  red.addColorStop(.72, '#df2619');
  red.addColorStop(1, '#8b170c');
  ctx.fillStyle = red;
  ctx.beginPath();
  ctx.moveTo(-45, -33);
  ctx.lineTo(-33, 38);
  ctx.quadraticCurveTo(0, 47, 33, 38);
  ctx.lineTo(45, -33);
  ctx.fill();
  ctx.lineWidth = 6;
  ctx.strokeStyle = '#ffecd7';
  ctx.fillStyle = '#c46a40';
  ctx.beginPath();
  ctx.ellipse(0, -32, 45, 10, 0, 0, Math.PI * 2);
  ctx.fill();
  ctx.stroke();
  ctx.fillStyle = '#fff8df';
  ctx.font = '1000 27px "Malgun Gothic", sans-serif';
  ctx.textAlign = 'center';
  ctx.fillText('뚠면', 0, 19);
}
