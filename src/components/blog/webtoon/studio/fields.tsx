'use client';

import { useId, type ReactNode } from 'react';
import { Emo, GEUTTUN_EMOTICONS, type EmoId } from '@/components/corp/GeuttunStoryMotion';
import { useFullDialog } from '../screen';
import styles from './Studio.module.css';

export const messageOf = (error: unknown) => (error instanceof Error ? error.message : '작업을 마치지 못했습니다. 다시 시도해 주세요.');

/** 이름표와 입력 칸 한 벌. children 에 넘겨주는 id 를 입력 칸에 단다. */
export function Field({ label, hint, children }: { label: string; hint?: ReactNode; children: (id: string) => ReactNode }) {
  const id = useId();
  return <div className={styles.field}><label htmlFor={id}>{label}</label>{children(id)}{hint ? <small>{hint}</small> : null}</div>;
}

export function Choice<T extends string>({ label, options, value, onChange }: {
  label: string; options: readonly { id: T; label: string }[]; value: T | readonly T[]; onChange: (id: T) => void;
}) {
  const on = (id: T) => (Array.isArray(value) ? value.includes(id) : value === id);
  return (
    <div className={styles.field} role="group" aria-label={label}>
      <b>{label}</b>
      <div className={styles.choices}>
        {options.map((option) => <button key={option.id} type="button" aria-pressed={on(option.id)} onClick={() => onChange(option.id)}>{option.label}</button>)}
      </div>
    </div>
  );
}

export function Range({ label, min, max, step = 1, value, onChange }: { label: string; min: number; max: number; step?: number; value: number; onChange: (value: number) => void }) {
  return (
    <label className={styles.range}>
      <span>{label}</span>
      <input type="range" min={min} max={max} step={step} value={value} onChange={(event) => onChange(Number(event.currentTarget.value))} />
      <output>{Math.round(value)}</output>
    </label>
  );
}

export function GeuttunPicker({ label, value, onChange }: { label: string; value: EmoId; onChange: (id: EmoId) => void }) {
  return (
    <div className={styles.field} role="group" aria-label={label}>
      <b>{label}</b>
      <div className={styles.emotes}>
        {GEUTTUN_EMOTICONS.map((emo) => (
          <button key={emo.id} type="button" aria-pressed={emo.id === value} aria-label={emo.label} title={emo.label} onClick={() => onChange(emo.id)}>
            <Emo id={emo.id} play={emo.id === value} />
          </button>
        ))}
      </div>
    </div>
  );
}

/** 되돌릴 수 없는 일을 하기 전에 그뚠이가 한 번 더 묻는다 */
export function Confirm({ title, children, yes, no, busy, onYes, onNo }: {
  title: string; children: ReactNode; yes: string; no: string; busy?: boolean; onYes: () => void; onNo: () => void;
}) {
  const id = useId();
  const dialog = useFullDialog(() => { if (!busy) onNo(); });
  return (
    <dialog {...dialog} className={styles.confirm} aria-labelledby={id}>
      <Emo id="shock" className={styles.confirmEmo} />
      <h3 id={id}>{title}</h3>
      <div>{children}</div>
      <footer>
        <button type="button" className={styles.plain} onClick={onNo} disabled={busy}>{no}</button>
        <button type="button" className={styles.danger} onClick={onYes} disabled={busy}>{busy ? '처리하는 중…' : yes}</button>
      </footer>
    </dialog>
  );
}
