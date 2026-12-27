'use client';

import { useLayoutEffect, useRef } from 'react';
import { useTourPaused } from '../tour/Tour';
import styles from './PageTrail.module.css';

const staff = '/images/corp/staff/gddooni/motion';
const story = '/images/corp/story/emoticons';

// Every strip holds four square frames on one row.
const strips = {
  walk: `${staff}/commute.webp`,
  leave: `${staff}/leave.webp`,
  run: `${story}/run.webp`,
  hello: `${story}/hello.webp`,
  phone: `${story}/phone.webp`,
  sleep: `${story}/sleep.webp`,
  bow: `${story}/bow.webp`,
  wallet: `${story}/wallet.webp`,
  ok: `${story}/ok.webp`,
  think: `${story}/think.webp`,
  coffee: `${story}/coffee.webp`,
  fighting: `${story}/fighting.webp`,
  work: `${story}/work.webp`,
  shock: `${story}/shock.webp`,
  cry: `${story}/cry.webp`,
  lol: `${story}/lol.webp`,
  eat: `${story}/eat.webp`,
  dance: `${story}/dance.webp`,
  heart: `${story}/heart.webp`,
} as const;
type Strip = keyof typeof strips;

// One beat of acting: strip, frame, how long to hold it.
type Beat = readonly [Strip, number, number];
type Scene = { line: string; beats: readonly Beat[] };
type Cast = { idle: Scene; wait: Scene; end: Scene };

const greeting: Scene = {
  line: '천천히 둘러보세요',
  beats: [['hello', 0, 190], ['hello', 1, 170], ['hello', 0, 190], ['hello', 1, 170], ['hello', 2, 420], ['hello', 3, 260]],
};
const phone: Scene = {
  line: '',
  beats: [['phone', 0, 1500], ['phone', 1, 1300], ['phone', 0, 1500], ['phone', 2, 420], ['phone', 3, 1600], ['phone', 0, 1000]],
};

const casts = {
  company: {
    idle: greeting,
    wait: phone,
    end: { line: '다 봤다… 졸려', beats: [['sleep', 0, 700], ['sleep', 1, 900], ['sleep', 3, 700], ['sleep', 2, 1000]] },
  },
  staff: {
    idle: greeting,
    wait: phone,
    end: { line: '오늘은 이만 퇴근!', beats: [['leave', 1, 650], ['leave', 0, 420], ['leave', 1, 260], ['leave', 0, 1000]] },
  },
  partnership: {
    idle: { line: '잘 부탁드립니다!', beats: [['bow', 0, 240], ['bow', 1, 150], ['bow', 2, 820], ['bow', 3, 190], ['bow', 0, 700]] },
    wait: { line: '제휴가… 필요합니다', beats: [['wallet', 0, 1000], ['wallet', 1, 700], ['wallet', 2, 700], ['wallet', 1, 400], ['wallet', 3, 1600]] },
    end: { line: '콜! 같이 합시다', beats: [['ok', 0, 260], ['ok', 1, 170], ['ok', 2, 900], ['ok', 3, 240], ['ok', 2, 1000]] },
  },
  careers: {
    idle: { line: '어디에 지원하지?', beats: [['think', 0, 760], ['think', 1, 760], ['think', 0, 600], ['think', 2, 1000]] },
    wait: { line: '', beats: [['coffee', 0, 1100], ['coffee', 1, 900], ['coffee', 2, 1000], ['coffee', 3, 1200]] },
    end: { line: '좋아, 지원 가자!', beats: [['fighting', 0, 480], ['fighting', 1, 260], ['fighting', 2, 300], ['fighting', 3, 260], ['fighting', 2, 300], ['fighting', 3, 1000]] },
  },
  // 그뚠스토리: 화면마다 짧은 이야기 하나. 첫 대사와 마지막 대사가 이어진다.
  story: {
    idle: { line: '불 켜 놨어, 들어와', beats: greeting.beats },
    wait: { line: '마감이… 언제였더라', beats: [['work', 0, 900], ['work', 1, 420], ['work', 0, 600], ['work', 1, 420], ['work', 2, 1500], ['work', 0, 900]] },
    end: { line: '헉, 마감이 오늘?!', beats: [['shock', 0, 620], ['shock', 1, 520], ['shock', 2, 620], ['shock', 3, 1200]] },
  },
  storyBrand: {
    idle: { line: '처음 뵙겠습니다', beats: [['bow', 0, 240], ['bow', 1, 150], ['bow', 2, 820], ['bow', 3, 190], ['bow', 0, 700]] },
    wait: { line: '서버비는 제가 냅니다', beats: [['wallet', 0, 1000], ['wallet', 1, 700], ['wallet', 2, 700], ['wallet', 1, 400], ['wallet', 3, 1600]] },
    end: { line: '웃음으로 받을게요', beats: [['heart', 0, 260], ['heart', 1, 200], ['heart', 2, 760], ['heart', 3, 420], ['heart', 2, 1000]] },
  },
  storyCharacters: {
    idle: { line: '화난 거 아니에요', beats: greeting.beats },
    wait: { line: '', beats: [['coffee', 0, 1100], ['coffee', 1, 900], ['coffee', 2, 1000], ['coffee', 3, 1200]] },
    end: { line: '저 웃을 줄도 알아요', beats: [['lol', 0, 420], ['lol', 1, 340], ['lol', 2, 300], ['lol', 1, 300], ['lol', 2, 300], ['lol', 3, 1100]] },
  },
  storyWebtoon: {
    idle: { line: '한 컷만 보고 가', beats: [['think', 0, 620], ['think', 1, 620], ['think', 2, 1200]] },
    wait: phone,
    end: { line: '벌써 다 봤어…?', beats: [['cry', 0, 620], ['cry', 1, 820], ['cry', 2, 620], ['cry', 1, 820], ['cry', 2, 1000]] },
  },
  // 웹툰 보기 화면. 읽은 만큼 걷고, 끝까지 읽으면 다음 화를 조른다.
  webtoonReader: {
    idle: { line: '자, 시작한다', beats: [['hello', 0, 190], ['hello', 1, 170], ['hello', 2, 620]] },
    wait: { line: '', beats: [['eat', 0, 760], ['eat', 1, 620], ['eat', 2, 760], ['eat', 3, 1200]] },
    end: { line: '다음 화 내놔!', beats: [['shock', 0, 420], ['shock', 1, 420], ['shock', 2, 520], ['shock', 3, 1200]] },
  },
  storyVideo: {
    idle: { line: '팝콘 대신 컵라면', beats: [['eat', 0, 620], ['eat', 1, 620], ['eat', 2, 760], ['eat', 3, 900]] },
    wait: phone,
    end: { line: '앙코르는 춤으로!', beats: [['dance', 0, 300], ['dance', 1, 240], ['dance', 2, 300], ['dance', 3, 240], ['dance', 0, 300], ['dance', 1, 240], ['dance', 2, 1100]] },
  },
} satisfies Record<string, Cast>;
export type TrailCast = keyof typeof casts;

const stripsOf = (cast: Cast) => [...new Set<Strip>([
  'walk', 'run', ...[cast.idle, cast.wait, cast.end].flatMap(scene => scene.beats.map(([strip]) => strip)),
])];

// The yawn is a treat, not a nervous tic: once in every four strides.
const stride = [0, 1, 2, 1, 0, 1, 2, 1, 0, 1, 2, 1, 0, 1, 2, 3] as const;
// Lying poses are centred in their frame; bring them down to the ground.
const LYING = 13;
const clamp = (value: number, low: number, high: number) => Math.min(high, Math.max(low, value));

/** 스크롤한 만큼 그뚠이가 실제로 걸어가는 진행 표시줄. 걸음은 시간이 아니라 이동 거리에 맞춘다. */
export function PageTrail({ cast = 'company', quiet = false }: { cast?: TrailCast; quiet?: boolean }) {
  const ref = useRef<HTMLDivElement>(null);
  const tourPaused = useTourPaused();
  const still = quiet || tourPaused;

  useLayoutEffect(() => {
    const rail = ref.current;
    const main = rail?.closest<HTMLElement>('main, [data-trail-root]');
    const body = rail?.querySelector<HTMLElement>('[data-trail-body]');
    const bubble = rail?.querySelector<HTMLElement>('[data-trail-line]');
    if (!rail || !main || !body || !bubble) return;
    const images = new Map([...body.querySelectorAll('img')].map(image => [image.dataset.strip, image]));
    const dust = [...rail.querySelectorAll<HTMLElement>('[data-trail-dust]')];
    const { idle, wait, end } = casts[cast];
    const reduced = window.matchMedia('(prefers-reduced-motion: reduce)');

    let size = 48;
    let target = 0;
    let x = 0;
    let velocity = 0;
    let steps = 0;
    let face = 1;
    let turn = 1;
    let running = false;
    let skidUntil = 0;
    let atEnd = false;
    let placed = false;
    let greeted = false;
    let frame = 0;
    let last = 0;
    let timer = 0;
    let puff = 0;
    let shown: HTMLImageElement | undefined;
    let live = true;
    let pendingBeat: (() => void) | undefined;
    const decoded = new Set<Strip>();
    const requests = new Map<Strip, Promise<void>>();

    const calm = () => still || reduced.matches;
    const load = (strip: Strip) => {
      const request = requests.get(strip);
      if (request) return request;
      const image = images.get(strip);
      if (!image) return Promise.resolve();
      if (!image.hasAttribute('src')) image.src = strips[strip];
      // Keep the current drawing visible until the next strip is decoded.
      const ready = image.decode().then(() => {
        decoded.add(strip);
        if (live && calm() && atEnd) follow();
      }, () => { /* Keep the walking pose if the strip is unavailable. */ });
      requests.set(strip, ready);
      return ready;
    };
    const preload = () => {
      for (const strip of stripsOf(casts[cast])) void load(strip);
    };
    const show = (strip: Strip, index: number) => {
      const wanted = images.get(strip);
      const ready = decoded.has(strip);
      const image = ready ? wanted : images.get('walk');
      if (!image) return;
      if (image !== shown) {
        shown?.removeAttribute('data-on');
        image.setAttribute('data-on', '');
        shown = image;
      }
      const drop = strip === 'sleep' || strip === 'phone' ? LYING : 0;
      image.style.transform = `translate(${(ready ? index : 1) * -25}%, ${ready ? drop : 0}%)`;
    };
    const pose = (lift = 0, lean = 0) => {
      rail.style.setProperty('--x', `${x.toFixed(2)}px`);
      rail.style.setProperty('--lift', lift.toFixed(3));
      body.style.transform = `translateY(${(-lift * size).toFixed(2)}px) scaleX(${turn.toFixed(3)}) rotate(${lean.toFixed(2)}deg)`;
    };
    const say = (line: string) => {
      bubble.textContent = line;
      rail.toggleAttribute('data-bubble-left', x > (main.clientWidth - size) / 2);
      rail.toggleAttribute('data-talking', line !== '');
    };
    const kick = () => {
      const cloud = dust[puff++ % dust.length];
      if (!cloud) return;
      const from = x + size * (face > 0 ? .22 : .64);
      cloud.animate([
        { opacity: .75, transform: `translate(${from}px, ${size * .86}px) scale(.35)` },
        { opacity: 0, transform: `translate(${from - face * size * .42}px, ${size * .7}px) scale(1.25)` },
      ], { duration: 420, easing: 'ease-out' });
    };
    const quietDown = () => {
      window.clearTimeout(timer);
      pendingBeat = undefined;
      rail.removeAttribute('data-resting');
      say('');
    };
    const act = (scene: Scene, done?: () => void) => {
      let index = 0;
      const beat = () => {
        const next = scene.beats[index];
        if (!next) { done?.(); return; }
        if (index++ === 0) say(scene.line);
        show(next[0], next[1]);
        timer = window.setTimeout(beat, next[2]);
      };
      const first = scene.beats[0];
      if (!first || decoded.has(first[0])) { beat(); return; }
      // A scroll or pause can cancel this scene while its drawing is in flight.
      pendingBeat = beat;
      void load(first[0]).then(() => {
        if (pendingBeat !== beat) return;
        pendingBeat = undefined;
        if (decoded.has(first[0])) beat();
        else { show('walk', 1); done?.(); }
      });
    };
    // Standing around plays once and then stops, so an open tab does not keep working.
    const rest = () => {
      rail.setAttribute('data-resting', '');
      if (atEnd) { act(end, () => { timer = window.setTimeout(say, 900, ''); }); return; }
      show('walk', 1);
      timer = window.setTimeout(() => {
        const daydream = () => {
          say('');
          show('walk', 1);
          timer = window.setTimeout(() => act(wait, () => { say(''); }), 6000);
        };
        if (greeted) daydream();
        else { greeted = true; act(idle, daydream); }
      }, 700);
    };

    const tick = (now: number) => {
      const dt = Math.min(.034, (now - last) / 1000 || .016);
      last = now;
      const before = x;
      const top = Math.max(900, main.clientWidth * 1.3);
      // A critically damped spring: he sets off, catches up and brakes instead of being dragged.
      velocity = clamp(velocity + (196 * (target - x) - 28 * velocity) * dt, -top, top);
      x += velocity * dt;
      const speed = Math.abs(velocity);
      if (speed > 12) face = Math.sign(velocity);
      turn += clamp(face - turn, -dt * 11, dt * 11);

      const wasRunning = running;
      running = speed > (running ? 130 : 270);
      if (wasRunning && !running && Math.abs(target - x) < size) {
        skidUntil = now + 240;
        kick();
      }
      const skidding = now < skidUntil;
      if (!skidding && turn * face > 0) {
        const old = Math.floor(steps);
        const length = size * (running ? .5 : .33);
        // Feet follow the ground, but never blur faster than legs can be read.
        steps += Math.min(Math.abs(x - before) / length, dt * (running ? 17 : 11));
        if (running && Math.floor(steps) !== old && Math.floor(steps) % 2 === 0) kick();
      }
      if (skidding) {
        show('run', 0);
        pose(0, -11 * ((skidUntil - now) / 240));
      } else {
        const index = Math.floor(steps);
        const rise = Math.sin((steps - index) * Math.PI);
        if (running) show('run', index % 4);
        else show('walk', stride[index % stride.length] ?? 0);
        pose((index % 2 ? rise : 0) * (running ? .1 : .035), running ? clamp(speed / 110, 2, 8) : clamp(speed / 90, 0, 2));
      }

      if (!skidding && Math.abs(target - x) < .4 && speed < 6 && Math.abs(turn - face) < .01) {
        x = target;
        velocity = 0;
        frame = 0;
        pose();
        rail.removeAttribute('data-walking');
        rest();
        return;
      }
      frame = requestAnimationFrame(tick);
    };

    const follow = () => {
      const distance = main.scrollHeight - main.clientHeight;
      const progress = distance > 0 ? clamp(main.scrollTop / distance, 0, 1) : 0;
      const next = progress * Math.max(0, main.clientWidth - size);
      const arrived = distance > 1 && distance - main.scrollTop <= 1;
      rail.hidden = distance <= 1;
      rail.style.setProperty('--progress', String(progress));
      rail.toggleAttribute('data-end', arrived);
      const changed = Math.abs(next - target) > .1 || arrived !== atEnd;
      target = next;
      atEnd = arrived;
      if (calm() || !placed) {
        placed = true;
        cancelAnimationFrame(frame);
        running = false;
        skidUntil = 0;
        frame = 0;
        x = target;
        velocity = 0;
        turn = face = 1;
        pose();
        rail.removeAttribute('data-walking');
        quietDown();
        if (!calm()) { rest(); return; }
        const last = end.beats[end.beats.length - 1];
        if (atEnd && last) { void load(last[0]); show(last[0], last[1]); }
        else show('walk', 1);
        return;
      }
      if (!changed || frame) return;
      quietDown();
      preload();
      rail.setAttribute('data-walking', '');
      last = performance.now();
      frame = requestAnimationFrame(tick);
    };
    const measure = () => {
      const bounds = main.getBoundingClientRect();
      size = main.clientWidth <= 720 ? 42 : 48;
      rail.style.top = `${bounds.top}px`;
      rail.style.left = `${bounds.left}px`;
      rail.style.width = `${main.clientWidth}px`;
      rail.style.setProperty('--size', `${size}px`);
      follow();
    };
    const clearDust = () => {
      for (const cloud of dust) for (const animation of cloud.getAnimations()) animation.cancel();
    };
    const wake = () => {
      clearDust();
      placed = false;
      follow();
    };

    // The other poses can wait until the page itself has settled.
    const warmup = window.setTimeout(() => { if (!calm()) preload(); }, 1200);
    const resize = new ResizeObserver(measure);
    resize.observe(main);
    for (const child of main.children) if (child !== rail) resize.observe(child);
    main.addEventListener('scroll', follow, { passive: true });
    window.addEventListener('resize', measure);
    reduced.addEventListener('change', wake);
    measure();
    return () => {
      main.removeEventListener('scroll', follow);
      window.removeEventListener('resize', measure);
      reduced.removeEventListener('change', wake);
      live = false;
      clearDust();
      resize.disconnect();
      window.clearTimeout(warmup);
      cancelAnimationFrame(frame);
      quietDown();
      shown?.removeAttribute('data-on');
    };
  }, [cast, still]);

  return (
    <div className={styles.rail} ref={ref} aria-hidden="true" data-page-trail="" data-cast={cast}>
      <i className={styles.dust} data-trail-dust="" />
      <i className={styles.dust} data-trail-dust="" />
      <i className={styles.dust} data-trail-dust="" />
      <span className={styles.runner}>
        <i className={styles.shadow} />
        <span className={styles.body} data-trail-body="">
          <span className={styles.frame}>
            {stripsOf(casts[cast]).map(strip => (
              <img key={strip} data-strip={strip} src={strip === 'walk' ? strips.walk : undefined}
                alt="" draggable={false} fetchPriority="low" decoding="async" />
            ))}
          </span>
        </span>
        <span className={styles.bubble} data-trail-line="" />
      </span>
    </div>
  );
}
