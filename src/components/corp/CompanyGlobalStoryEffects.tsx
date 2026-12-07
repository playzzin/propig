import Image from 'next/image';
import { useState, type CSSProperties } from 'react';
import type { GlobalIntroPose } from './CompanyGlobalStoryStage';
import styles from './CompanyGlobalStoryEffects.module.css';

type Particle = readonly [kind: 'paper' | 'spark' | 'parcel' | 'note' | 'coin', x: number, y: number, turn: number, delay: number];

type SceneMotion = {
  cue: 'unfold' | 'power' | 'orbit' | 'deal' | 'windfall' | 'wake';
  particles?: readonly Particle[];
};

const sceneMotion: Partial<Record<GlobalIntroPose, SceneMotion>> = {
  room: {
    cue: 'unfold', particles: [
      ['paper', -37, -20, -156, 0], ['paper', 36, -16, 187, 55], ['paper', -28, -27, -124, 100],
      ['paper', 55, -11, 205, 145], ['paper', 24, -29, 138, 225],
    ],
  },
  nationwide: {
    cue: 'power', particles: [
      ['spark', -20, 4, -146, 0], ['spark', -12, -14, -113, 44], ['spark', 7, 9, 47, 78],
      ['spark', 20, -8, -37, 116], ['spark', 32, 5, 14, 152], ['spark', 40, 12, 26, 190],
      ['parcel', 29, -13, -97, 310], ['parcel', 42, -25, 123, 470], ['parcel', 57, -11, 144, 660],
    ],
  },
  dream: { cue: 'orbit' },
  contract: {
    cue: 'deal', particles: [
      ['paper', -23, -14, -203, 5], ['paper', -10, -22, 151, 72], ['paper', 6, -25, -190, 138],
      ['paper', 21, -22, 239, 196], ['paper', 34, -17, -189, 238], ['paper', 47, -21, 264, 286],
      ['paper', 55, -9, -238, 355], ['paper', 68, -13, 199, 410], ['paper', 78, -7, 242, 477],
      ['paper', -14, -6, -285, 555], ['paper', 30, -26, 237, 638], ['paper', 64, -16, -276, 729],
    ],
  },
  cash: {
    cue: 'windfall', particles: [
      ['note', -49, -8, -118, 0], ['coin', 48, -23, 167, 35], ['note', 43, 2, 148, 67],
      ['coin', -37, -13, -179, 112], ['note', -39, -21, 119, 156], ['note', 47, -15, -96, 208],
      ['coin', 34, -12, 215, 252], ['note', -44, 7, -116, 290], ['note', 51, 4, 108, 355],
      ['coin', -26, -29, -207, 436], ['note', -36, -30, -145, 507], ['note', 32, -33, 209, 579],
      ['coin', 24, -28, 269, 650], ['note', 44, 11, 180, 719], ['coin', -42, 3, -118, 790],
    ],
  },
  wake: { cue: 'wake' },
};

function ChairFlight({ source, fallback }: { source: string; fallback: string }) {
  const [loaded, setLoaded] = useState(false);

  return (
    <div className={styles.flight} data-flight-ready={loaded}>
      <span className={styles.speedLines} />
      <span className={styles.trail} />
      <picture className={styles.flightArt}>
        <source media="(prefers-reduced-motion: no-preference)" srcSet={source} />
        <Image data-flight-art src={fallback} alt="" width={920} height={613} unoptimized loading="eager" onLoad={() => setLoaded(true)} />
      </picture>
    </div>
  );
}

export default function CompanyGlobalStoryEffects({ pose, flightArtwork, fallback }: {
  pose: GlobalIntroPose;
  flightArtwork?: string;
  fallback: string;
}) {
  const motion = sceneMotion[pose];
  if (!motion) return null;

  const { cue, particles } = motion;
  return (
    <div className={styles.motion} data-motion-cue={cue} aria-hidden="true">
      {flightArtwork ? <ChairFlight source={flightArtwork} fallback={fallback} /> : <span className={styles.impact} />}
      {cue === 'wake' && <div className={styles.doze}><span>z</span><span>z</span><span>z</span></div>}
      {particles?.map(([kind, x, y, turn, delay]) => (
        <span
          key={delay}
          className={styles.particle}
          data-motion-token={kind}
          style={{ '--x': `${x}cqw`, '--y': `${y}cqw`, '--turn': `${turn}deg`, '--delay': `${delay}ms` } as CSSProperties}
        />
      ))}
    </div>
  );
}
