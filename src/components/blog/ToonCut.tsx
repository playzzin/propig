'use client';

import type { CSSProperties } from 'react';
import type { ToonPanel } from '@/components/corp/productDevStory';
import styles from './ToonCut.module.css';

type Style = CSSProperties & Record<`--${string}`, string | number>;

/** 네 컷 웹툰의 한 컷. 그림 위에 말풍선과 효과음을 글자로 얹어 화면 읽기와 확대가 된다. */
export function ToonCut({ panel, label, load = true }: { panel: ToonPanel; label: string; load?: boolean }) {
  return (
    <figure className={styles.cut} aria-label={label}>
      <div className={styles.art} data-dark={panel.fx?.includes('dark') || undefined}>
        {load ? <img src={panel.image} alt="" width={1536} height={1024} loading="lazy" decoding="async" draggable={false} /> : null}
        {(panel.sfx ?? []).map((sfx) => (
          <b
            key={`${sfx.text}-${sfx.x}`}
            className={styles.sfx}
            data-tone={sfx.tone ?? 'white'}
            data-size={sfx.size ?? 'm'}
            data-stamp={sfx.stamp || undefined}
            style={{ '--x': `${sfx.x}%`, '--y': `${sfx.y}%`, '--r': `${sfx.rot ?? 0}deg` } as Style}
          >
            {sfx.text}
          </b>
        ))}
        {(panel.bubbles ?? []).map((bubble, index) => (
          <p
            key={bubble.text}
            className={styles.bubble}
            data-kind={bubble.kind ?? 'speech'}
            data-tail={bubble.kind === 'narration' ? 'none' : bubble.tail ?? 'none'}
            style={{ '--x': `${bubble.x}%`, '--y': `${bubble.y}%`, '--w': `${bubble.w ?? 56}%`, '--i': index } as Style}
          >
            {bubble.text}
          </p>
        ))}
      </div>
    </figure>
  );
}
