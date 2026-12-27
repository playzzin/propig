import type { EmoId } from '@/components/corp/GeuttunStoryMotion';

// 기본 네 컷과 같은 복장의 단독 포즈만 쓴다.
const poses = {
  wave: 'products/iot/gddooni-wave', walk: 'products/iot/gddooni-walk',
  stretch: 'products/iot/gddooni-yawn', shy: 'products/iot/gddooni-sneak',
  jump: 'products/iot/gddooni-dance', startled: 'products/iot/gddooni-shock',
  cold: 'products/iot/gddooni-cold', hot: 'products/iot/gddooni-hot',
  call: 'products/dev/dev-phone', please: 'products/dev/dev-pray',
  panic: 'products/dev/dev-panic', tired: 'products/dev/dev-tired',
  waiting: 'products/packages/layers/pkg-web-ai-char',
} as const;
const marks = ['heart', 'star', 'drop', 'puff', 'dust', 'note', 'bang', 'question', 'bulb', 'cross', 'flame', 'anger'] as const;
type Pose = `${EmoId}${1 | 2 | 3 | 4}` | keyof typeof poses;
type Mark = typeof marks[number] | 'sun' | 'moon' | 'rays' | 'tick' | 'dots' | 'z';
type Position = [x?: number, y?: number, size?: number, degrees?: number, opacity?: number];
type Key<T> = [time: number, art: T, ...position: Position];
export type Clip = {
  id: string; label: string; word: string; color: string; ms: number; poster: number;
  layers: [Key<Pose>[], ...Key<Mark>[][]];
};

// 맨 앞은 그뚠이의 몸짓, 그 뒤는 작은 감정 기호다. 시간과 좌표는 모두 0~100 기준이다.
export function clip(id: string, label: string, word: string, color: string, ms: number, poster: number, ...layers: Clip['layers']): Clip {
  return { id, label, word, color, ms, poster, layers };
}

export function act(...beats: Key<Pose>[]) {
  const [time, ...last] = beats[beats.length - 1];
  if (time < 100) beats.push([100, ...last]);
  return beats;
}

function mark(art: Mark, ...keys: [time: number, ...position: Position][]): Key<Mark>[] {
  return keys.map(([time, ...position]) => [time, art, ...position]);
}

export function pop(art: Mark, at: number, x: number, y: number, size: number, end = 91, tilt = 0) {
  return mark(art, [at, x, y, 0, tilt - 12], [at + 7, x, y, size * 1.18, tilt + 6],
    [at + 12, x, y, size, tilt], [end - 6, x, y, size, tilt], [end, x, y, 0, tilt]);
}

export function float(art: Mark, at: number, x: number, y: number, size: number, dx: number, dy: number, duration = 40) {
  return mark(art, [at, x, y, 0], [at + 6, x + dx * .12, y + dy * .12, size, -8],
    [at + duration * .7, x + dx * .7, y + dy * .7, size * 1.12, 8],
    [at + duration, x + dx, y + dy, size, 13, 0]);
}

function sprite(art: Pose | Mark) {
  if (art in poses) return { path: poses[art as keyof typeof poses] };
  if (marks.some(name => name === art)) return { path: 'story/items/' + art };
  const frame = Number(art.slice(-1)) - 1;
  if (frame >= 0) return { path: 'story/emoticons/' + art.slice(0, -1), frame };
  return null;
}

// 가는 기호는 작은 채팅창과 어두운 배경에서도 보이도록 흰 테두리를 둔다.
function symbol(ctx: CanvasRenderingContext2D, art: Pose | Mark) {
  ctx.lineCap = ctx.lineJoin = 'round';
  ctx.beginPath();
  switch (art) {
    case 'rays':
      for (const angle of [-.65, 0, .65]) {
        ctx.moveTo(Math.cos(angle) * .38 - .58, Math.sin(angle) * .38);
        ctx.lineTo(Math.cos(angle) * .87 - .58, Math.sin(angle) * .87);
      }
      break;
    case 'tick':
      ctx.moveTo(-.4, -.02); ctx.lineTo(-.12, .31); ctx.lineTo(.41, -.33);
      break;
    case 'z':
      ctx.moveTo(-.32, -.35); ctx.lineTo(.32, -.35);
      ctx.lineTo(-.32, .35); ctx.lineTo(.32, .35);
      break;
    case 'dots':
      for (const x of [-.36, 0, .36]) {
        ctx.moveTo(x + .09, 0); ctx.arc(x, 0, .09, 0, Math.PI * 2);
      }
      break;
    case 'sun':
      ctx.arc(0, 0, .27, 0, Math.PI * 2);
      for (let i = 0; i < 8; i++) {
        ctx.moveTo(0, -.4); ctx.lineTo(0, -.5); ctx.rotate(Math.PI / 4);
      }
      break;
    case 'moon':
      ctx.arc(0, 0, .44, 0, Math.PI * 1.5);
      ctx.bezierCurveTo(-.1, -.13, .11, .1, .44, 0);
      break;
    default: return;
  }
  const color = art === 'sun' || art === 'moon' ? '#ffad13'
    : art === 'tick' ? '#159d72' : art === 'z' ? '#6574da' : '#382737';
  const fill = art === 'sun' || art === 'moon' || art === 'dots';
  const weight = fill ? .065 : .155;
  ctx.lineWidth = weight + .14;
  ctx.strokeStyle = '#fff';
  ctx.stroke();
  ctx.lineWidth = weight;
  ctx.strokeStyle = color;
  ctx.stroke();
  if (fill) {
    ctx.fillStyle = color;
    ctx.fill();
  }
}

export async function loadClip(clip: Clip) {
  const images = new Map<string, HTMLImageElement>();
  const layers = clip.layers.map(track => track.map(([time, art, x = 50, y = 51, size = 94, angle = 0, alpha = 1]) => {
    const source = sprite(art);
    let image = source && images.get(source.path);
    if (source && !image) {
      image = new Image();
      image.src = '/images/corp/' + source.path + '.webp';
      images.set(source.path, image);
    }
    return { time, art, x, y, size, angle, alpha, image, frame: source?.frame };
  }));
  await Promise.all(Array.from(images.values(), image => image.decode()));

  return (ctx: CanvasRenderingContext2D, time: number) => {
    ctx.clearRect(0, 0, 100, 100);
    for (const track of layers) {
      if (time < track[0].time || time > track[track.length - 1].time) continue;
      let i = 0;
      while (i + 1 < track.length && track[i + 1].time <= time) i++;
      const a = track[i];
      const b = track[i + 1] ?? a;
      const t = a === b ? 0 : (time - a.time) / (b.time - a.time);
      const ease = t * t * (3 - 2 * t);
      const mix = (from: number, to: number) => from + (to - from) * ease;
      const w = mix(a.size, b.size);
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
      } else {
        ctx.scale(w, w);
        symbol(ctx, a.art);
      }
      ctx.restore();
    }
  };
}
