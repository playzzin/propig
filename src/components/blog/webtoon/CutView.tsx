'use client';

import { RotateCcw } from 'lucide-react';
import { useState, type CSSProperties, type PointerEvent, type PointerEventHandler } from 'react';
import { Emo } from '@/components/corp/GeuttunStoryMotion';
import type { ReaderCut, WebtoonSticker } from './webtoonModel';
import styles from './CutView.module.css';

type Style = CSSProperties & Record<`--${string}`, string | number>;

const item = (name: string) => `/images/corp/story/items/${name}.webp`;
/** 반짝이·하트가 떠오르는 자리(%)와 크기, 시작 시간 */
const FLOATS = [[8, 18, 9, 0], [82, 12, 11, 420], [64, 58, 8, 900], [18, 70, 10, 1300], [90, 78, 7, 300], [42, 8, 7, 1700]] as const;

/** 그림 위에 얹은 그뚠이, 말풍선, 효과음. 자리와 크기는 컷 폭에 맞춰 함께 커진다. */
function Sticker({ sticker, index, play, selected, onPointerDown }: {
  sticker: WebtoonSticker; index: number; play: boolean; selected?: boolean; onPointerDown?: PointerEventHandler<HTMLElement>;
}) {
  const style: Style = { '--x': `${sticker.x}%`, '--y': `${sticker.y}%`, '--size': sticker.size, '--i': index };
  const shared = { style, onPointerDown, 'data-selected': selected || undefined, 'data-grab': onPointerDown ? '' : undefined };
  if (sticker.type === 'geuttun') {
    return (
      <span {...shared} className={styles.geuttun} data-side={sticker.x > 50 ? 'right' : 'left'}>
        <Emo id={sticker.emo} play={play} fx={play} className={styles.emo} />
        {sticker.line ? <b className={styles.line}>{sticker.line}</b> : null}
      </span>
    );
  }
  if (sticker.type === 'sfx') {
    return (
      <b {...shared} className={styles.sfx} data-tone={sticker.tone} data-stamp={sticker.stamp || undefined} style={{ ...style, '--r': `${sticker.rotate}deg` } as Style}>
        {sticker.text}
      </b>
    );
  }
  return <p {...shared} className={styles.bubble} data-kind={sticker.kind} data-tail={sticker.tail}>{sticker.text}</p>;
}

/** 그림 위에 겹치는 날씨와 집중선. 화면 밖에서는 멈춘다. */
function Effects({ fx }: { fx: ReaderCut['fx'] }) {
  return fx.map((name) => {
    if (name === 'shake') return null;
    if (name === 'sparkle' || name === 'heart') {
      return (
        <span key={name} className={styles.fx} data-fx={name}>
          {FLOATS.map(([x, y, size, delay]) => (
            <img key={delay} src={item(name === 'heart' ? 'heart' : 'star')} alt="" width={96} height={96}
              style={{ '--x': `${x}%`, '--y': `${y}%`, '--size': size, '--d': `${delay}ms` } as Style} />
          ))}
        </span>
      );
    }
    return <span key={name} className={styles.fx} data-fx={name} />;
  });
}

/**
 * 웹툰의 한 컷. stage 가 wait 면 아직 등장하지 않은 상태, on 이면 연출을 재생하고, still 이면 움직임 없이 다 보여 준다.
 * load 가 꺼져 있어도 자리는 그림 비율대로 잡아 두어 스크롤 위치가 흔들리지 않는다.
 */
export function CutView({ cut, label, stage, load = true, live = true, eager = false, edit }: {
  cut: ReaderCut; label: string; stage: 'wait' | 'on' | 'still'; load?: boolean; live?: boolean; eager?: boolean;
  /** 작업실에서만: 얹은 것을 골라 끌어 옮긴다 */
  edit?: { selected: string | null; grab: (id: string, event: PointerEvent<HTMLElement>) => void };
}) {
  const [failed, setFailed] = useState(0);
  const broken = failed % 2 === 1;
  const play = stage === 'on' && live;
  return (
    <figure
      className={styles.cut} aria-label={label} data-stage={stage} data-enter={cut.enter} data-live={live ? '' : undefined}
      data-shake={cut.fx.includes('shake') || undefined} style={{ '--ratio': `${cut.width} / ${cut.height}` } as Style}
    >
      <div className={styles.body}>
        <div className={styles.frame}>
          {load && !broken ? (
            <img
              key={failed} className={styles.art} data-camera={cut.camera} src={cut.src} alt={cut.alt} width={cut.width} height={cut.height}
              decoding={eager ? 'sync' : 'async'} draggable={false} onError={() => setFailed((count) => count + 1)}
            />
          ) : null}
          {load && stage !== 'wait' ? <span aria-hidden="true"><Effects fx={cut.fx} /></span> : null}
          {broken ? (
            <button type="button" className={styles.retry} onClick={() => setFailed((count) => count + 1)}>
              <RotateCcw size={20} aria-hidden="true" />그림을 불러오지 못했습니다. 다시 불러오기
            </button>
          ) : null}
        </div>
        {load && stage !== 'wait' ? cut.stickers.map((sticker, index) => (
          <Sticker
            key={sticker.id} sticker={sticker} index={index} play={play} selected={edit?.selected === sticker.id}
            onPointerDown={edit ? (event) => edit.grab(sticker.id, event) : undefined}
          />
        )) : null}
      </div>
    </figure>
  );
}
