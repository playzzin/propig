'use client';

import type { CSSProperties } from 'react';
import ProductDevShowcase from './ProductDevShowcase';
import styles from './ProductDevStory.module.css';
import { DEV_SHOWCASE_MEDIA, type DevScene, type ToonPanel } from './productDevStory';

type Props = {
  scene: DevScene;
  elapsedMs: number;
  playing: boolean;
  reducedMotion: boolean;
};

type Vars = CSSProperties & Record<`--${string}`, string | number>;

const SPARKS = [0, 1, 2, 3, 4, 5];

function Panel({ panel, index }: { panel: ToonPanel; index: number }) {
  const fx = new Set(panel.fx ?? []);
  return (
    <div
      className={styles.panel}
      data-enter={panel.enter ?? 'pop'}
      data-shake={fx.has('shake') || undefined}
      data-vibrate={fx.has('vibrate') || undefined}
      data-punch={fx.has('punch') || undefined}
      data-glow={fx.has('glowRed') ? 'red' : fx.has('glowGreen') ? 'green' : fx.has('glowWarm') ? 'warm' : undefined}
      data-dark={fx.has('dark') || undefined}
    >
      <div className={styles.art}>
        <img src={panel.image} alt="" draggable={false} style={{ objectPosition: panel.focus ?? '50% 45%' }} />
      </div>
      {fx.has('focus') ? <i className={styles.focusLines} aria-hidden /> : null}
      {fx.has('speed') ? <i className={styles.speedLines} aria-hidden /> : null}
      {fx.has('flash') ? <i className={styles.flash} aria-hidden /> : null}
      {fx.has('sparkle') ? (
        <i className={styles.sparkles} aria-hidden>
          {SPARKS.map(spark => <i key={spark} style={{ '--i': spark } as Vars} />)}
        </i>
      ) : null}
      {(panel.sfx ?? []).map((sfx, sfxIndex) => (
        <b
          key={`sfx-${index}-${sfxIndex}`}
          className={styles.sfx}
          data-tone={sfx.tone ?? 'white'}
          data-size={sfx.size ?? 'm'}
          data-stamp={sfx.stamp || undefined}
          style={{ left: `${sfx.x}%`, top: `${sfx.y}%`, '--r': `${sfx.rot ?? 0}deg`, '--d': `${sfx.at ?? 0}s` } as Vars}
        >
          {sfx.text}
        </b>
      ))}
      {(panel.bubbles ?? []).map((bubble, bubbleIndex) => (
        <p
          key={`bubble-${index}-${bubbleIndex}`}
          className={styles.bubble}
          data-kind={bubble.kind ?? 'speech'}
          data-tail={bubble.kind === 'narration' ? 'none' : bubble.tail ?? 'none'}
          style={{ left: `${bubble.x}%`, top: `${bubble.y}%`, maxWidth: `${bubble.w ?? 56}%`, '--d': `${bubble.at ?? 0}s` } as Vars}
        >
          {bubble.text}
        </p>
      ))}
    </div>
  );
}

export default function ProductDevStory({ scene, elapsedMs, playing, reducedMotion }: Props) {
  if (scene.kind === 'showcase') {
    return <ProductDevShowcase elapsedMs={elapsedMs} reducedMotion={reducedMotion} present={DEV_SHOWCASE_MEDIA.present} thumbs={DEV_SHOWCASE_MEDIA.thumbs} />;
  }
  const second = Math.max(0, elapsedMs / 1000);
  const shown = scene.panels.map(panel => reducedMotion || second >= panel.at);
  const latest = shown.lastIndexOf(true);

  return (
    <figure
      className={styles.film}
      data-layout={scene.layout}
      data-playing={playing}
      data-reduced={reducedMotion}
      aria-label={`${scene.label}: ${scene.title}`}
    >
      <div className={styles.page}>
        <p className={styles.head}>
          <b>EP.{scene.episode}</b>
          <span>{scene.label}</span>
          <em>{scene.day}</em>
        </p>
        <div className={styles.grid}>
          {scene.panels.map((panel, index) => (
            <div key={`${scene.id}-${index}`} className={styles.slot} data-slot={index} data-latest={index === latest || undefined} data-shown={shown[index] || undefined}>
              {shown[index] ? <Panel panel={panel} index={index} /> : null}
            </div>
          ))}
        </div>
      </div>
    </figure>
  );
}
