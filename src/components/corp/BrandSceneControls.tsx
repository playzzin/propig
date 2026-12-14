import { ChevronLeft, ChevronRight, Pause, Play } from 'lucide-react';
import styles from './BrandSceneControls.module.css';

type Props = {
  scenes: readonly { title: string; ms: number }[];
  step: number;
  playing: boolean;
  visible: boolean;
  reduced: boolean;
  onSelect: (index: number) => void;
  onPlay: (playing: boolean) => void;
  label?: string;
};

export default function BrandSceneControls({
  scenes, step, playing, visible, reduced, onSelect, onPlay, label = '장면 선택',
}: Props) {
  const select = (index: number) => {
    onPlay(false);
    onSelect((index + scenes.length) % scenes.length);
  };
  return (
    <div className={styles.player}>
      <div className={styles.track} role="group" aria-label={label}>
        {scenes.map(({ title, ms }, i) => (
          <button
            key={title}
            type="button"
            aria-label={`${i + 1}번 장면: ${title}`}
            title={title}
            aria-pressed={i === step}
            onClick={() => select(i)}
          >
            {i === step && visible && playing && !reduced && (
              <i style={{ animationDuration: `${ms}ms` }} />
            )}
          </button>
        ))}
      </div>
      <div className={styles.actions}>
        <span aria-live={playing && !reduced ? 'off' : 'polite'}>
          <b>{String(step + 1).padStart(2, '0')}</b> / {String(scenes.length).padStart(2, '0')}
        </span>
        <button type="button" aria-label="이전 장면" onClick={() => select(step - 1)}><ChevronLeft /></button>
        {!reduced && (
          <button type="button" aria-label={playing ? '모션 일시정지' : '모션 재생'} onClick={() => onPlay(!playing)}>
            {playing ? <Pause /> : <Play />}
          </button>
        )}
        <button type="button" aria-label="다음 장면" onClick={() => select(step + 1)}><ChevronRight /></button>
      </div>
    </div>
  );
}
