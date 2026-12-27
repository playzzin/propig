'use client';

import { ImageUp, MessageCircle, Play, Smile, Trash2, Type } from 'lucide-react';
import { useEffect, useRef, useState, type KeyboardEvent, type PointerEvent } from 'react';
import type { EmoId } from '@/components/corp/GeuttunStoryMotion';
import { CutView } from '../CutView';
import { BUBBLES, CAMERAS, EFFECTS, ENTERS, TAILS, TONES, type WebtoonCut, type WebtoonSticker } from '../webtoonModel';
import { newSticker } from './draft';
import { Choice, Field, GeuttunPicker, Range } from './fields';
import styles from './Studio.module.css';

const STICKER_NAME = { geuttun: '그뚠이', bubble: '말풍선', sfx: '효과음' } as const;
const clamp = (value: number, low: number, high: number) => Math.min(high, Math.max(low, value));
const tidy = (value: number) => Math.round(clamp(value, -10, 100) * 10) / 10;

function StickerForm({ sticker, onChange, onRemove }: { sticker: WebtoonSticker; onChange: (sticker: WebtoonSticker) => void; onRemove: () => void }) {
  return (
    <div className={styles.stickerForm}>
      <header><b>{STICKER_NAME[sticker.type]}</b><button type="button" className={styles.plain} onClick={onRemove}><Trash2 size={16} aria-hidden="true" />빼기</button></header>
      {sticker.type === 'geuttun' ? (
        <>
          <GeuttunPicker label="표정" value={sticker.emo as EmoId} onChange={(emo) => onChange({ ...sticker, emo })} />
          <Field label="한마디">{(id) => <input id={id} value={sticker.line} maxLength={60} placeholder="비워 두면 말하지 않습니다" onChange={(event) => onChange({ ...sticker, line: event.currentTarget.value })} />}</Field>
          <Range label="크기" min={8} max={90} value={sticker.size} onChange={(size) => onChange({ ...sticker, size })} />
        </>
      ) : null}
      {sticker.type === 'bubble' ? (
        <>
          <Field label="대사">{(id) => <textarea id={id} rows={2} value={sticker.text} maxLength={160} onChange={(event) => onChange({ ...sticker, text: event.currentTarget.value })} />}</Field>
          <Choice label="모양" options={BUBBLES} value={sticker.kind} onChange={(kind) => onChange({ ...sticker, kind })} />
          <Choice label="꼬리" options={TAILS} value={sticker.tail} onChange={(tail) => onChange({ ...sticker, tail })} />
          <Range label="최대 폭" min={12} max={96} value={sticker.size} onChange={(size) => onChange({ ...sticker, size })} />
        </>
      ) : null}
      {sticker.type === 'sfx' ? (
        <>
          <Field label="효과음">{(id) => <input id={id} value={sticker.text} maxLength={24} onChange={(event) => onChange({ ...sticker, text: event.currentTarget.value })} />}</Field>
          <Choice label="색" options={TONES} value={sticker.tone} onChange={(tone) => onChange({ ...sticker, tone })} />
          <Range label="크기" min={3} max={30} value={sticker.size} onChange={(size) => onChange({ ...sticker, size })} />
          <Range label="기울기" min={-45} max={45} value={sticker.rotate} onChange={(rotate) => onChange({ ...sticker, rotate })} />
          <label className={styles.check}><input type="checkbox" checked={sticker.stamp} onChange={(event) => onChange({ ...sticker, stamp: event.currentTarget.checked })} />도장처럼 테두리 두르기</label>
        </>
      ) : null}
      <Range label="가로 자리" min={-10} max={100} value={sticker.x} onChange={(x) => onChange({ ...sticker, x })} />
      <Range label="세로 자리" min={-10} max={100} value={sticker.y} onChange={(y) => onChange({ ...sticker, y })} />
    </div>
  );
}

/** 컷 하나의 연출. 그림 위에서 끌어 자리를 잡고, 재생을 누르면 독자가 볼 모습 그대로 움직인다. */
export function CutEditor({ cut, index, first, busy, thumb, onChange, onReplace, onRemove, onThumb }: {
  cut: WebtoonCut; index: number; first: boolean; busy: boolean; thumb: boolean;
  onChange: (cut: WebtoonCut) => void; onReplace: (file: File) => void; onRemove: () => void; onThumb: () => void;
}) {
  const [picked, setPicked] = useState<string | null>(null);
  const [run, setRun] = useState({ key: 0, on: false });
  const stage = useRef<HTMLDivElement>(null);
  const drag = useRef<{ id: string; x: number; y: number; left: number; top: number } | null>(null);
  const sticker = cut.stickers.find((item) => item.id === picked);
  const setSticker = (next: WebtoonSticker) => onChange({ ...cut, stickers: cut.stickers.map((item) => (item.id === next.id ? next : item)) });

  const play = () => setRun((now) => ({ key: now.key + 1, on: true }));
  useEffect(() => {
    if (!run.on) return undefined;
    const timer = window.setTimeout(() => setRun((now) => ({ ...now, on: false })), 5200);
    return () => window.clearTimeout(timer);
  }, [run]);

  const add = (type: WebtoonSticker['type']) => {
    const next = newSticker(type);
    onChange({ ...cut, stickers: [...cut.stickers, next] });
    setPicked(next.id);
    setRun((now) => ({ ...now, on: false }));
  };
  const grab = (id: string, event: PointerEvent<HTMLElement>) => {
    const item = cut.stickers.find((entry) => entry.id === id);
    if (!item || event.button !== 0) return;
    event.preventDefault();
    setPicked(id);
    stage.current?.focus({ preventScroll: true });
    drag.current = { id, x: event.clientX, y: event.clientY, left: item.x, top: item.y };
    stage.current?.setPointerCapture(event.pointerId);
  };
  const move = (event: PointerEvent<HTMLDivElement>) => {
    const state = drag.current;
    const box = stage.current?.getBoundingClientRect();
    const item = cut.stickers.find((entry) => entry.id === state?.id);
    if (!state || !box || !item) return;
    setSticker({ ...item, x: tidy(state.left + ((event.clientX - state.x) / box.width) * 100), y: tidy(state.top + ((event.clientY - state.y) / box.height) * 100) });
  };
  const nudge = (event: KeyboardEvent<HTMLDivElement>) => {
    if (!sticker) return;
    const by = event.shiftKey ? 5 : 1;
    if (event.key === 'Delete' || event.key === 'Backspace') { event.preventDefault(); onChange({ ...cut, stickers: cut.stickers.filter((item) => item !== sticker) }); return; }
    const [dx, dy] = event.key === 'ArrowLeft' ? [-by, 0] : event.key === 'ArrowRight' ? [by, 0] : event.key === 'ArrowUp' ? [0, -by] : event.key === 'ArrowDown' ? [0, by] : [0, 0];
    if (!dx && !dy) return;
    event.preventDefault();
    setSticker({ ...sticker, x: tidy(sticker.x + dx), y: tidy(sticker.y + dy) });
  };

  return (
    <div className={styles.cutEditor}>
      <header className={styles.cutHead}>
        <h4>{index + 1}번째 컷</h4>
        <button type="button" className={styles.go} onClick={play}><Play size={17} aria-hidden="true" />연출 재생</button>
      </header>
      <div className={styles.cutBody}>
        <div className={styles.preview}>
          <div
            ref={stage} className={styles.stage} tabIndex={0} role="group" aria-label={sticker ? `${STICKER_NAME[sticker.type]} 고름. 화살표로 옮기고 Delete 로 뺍니다.` : '컷 미리보기'}
            onPointerMove={move} onPointerUp={() => { drag.current = null; }} onPointerCancel={() => { drag.current = null; }} onKeyDown={nudge}
            onPointerDown={(event) => { if (!(event.target as Element).closest('[data-grab]')) setPicked(null); }}
          >
            <CutView key={`${cut.path}-${run.key}`} cut={cut} label={`${index + 1}번째 컷 미리보기`} stage={run.on ? 'on' : 'still'} edit={{ selected: picked, grab }} />
          </div>
          <div className={styles.adders}>
            <button type="button" onClick={() => add('geuttun')} disabled={cut.stickers.length >= 8}><Smile size={18} aria-hidden="true" />그뚠이</button>
            <button type="button" onClick={() => add('bubble')} disabled={cut.stickers.length >= 8}><MessageCircle size={18} aria-hidden="true" />말풍선</button>
            <button type="button" onClick={() => add('sfx')} disabled={cut.stickers.length >= 8}><Type size={18} aria-hidden="true" />효과음</button>
          </div>
          <small className={styles.tip}>{cut.stickers.length ? '얹은 것을 끌어서 옮기세요. 한 컷에 8개까지 올립니다.' : '그림 위에 그뚠이, 말풍선, 효과음을 얹을 수 있습니다.'}</small>
        </div>
        <div className={styles.stack}>
          {sticker ? (
            <StickerForm key={sticker.id} sticker={sticker} onChange={setSticker} onRemove={() => { onChange({ ...cut, stickers: cut.stickers.filter((item) => item !== sticker) }); setPicked(null); }} />
          ) : null}
          <Choice label="등장" options={ENTERS} value={cut.enter} onChange={(enter) => { onChange({ ...cut, enter }); play(); }} />
          <Choice label="카메라" options={CAMERAS} value={cut.camera} onChange={(camera) => { onChange({ ...cut, camera }); play(); }} />
          <Choice label="효과 (3개까지)" options={EFFECTS} value={cut.fx} onChange={(id) => {
            onChange({ ...cut, fx: cut.fx.includes(id) ? cut.fx.filter((item) => item !== id) : [...cut.fx, id].slice(-3) });
            play();
          }} />
          <Field label="그림 설명" hint="화면을 소리로 듣는 독자에게 읽어 줍니다.">{(id) => <input id={id} value={cut.alt} maxLength={300} onChange={(event) => onChange({ ...cut, alt: event.currentTarget.value })} />}</Field>
          {first ? null : (
            <label className={styles.check}><input type="checkbox" checked={cut.joined} onChange={(event) => onChange({ ...cut, joined: event.currentTarget.checked })} />앞 컷과 틈 없이 잇기 <small>긴 원고를 나눈 조각에 씁니다. 등장과 카메라는 꺼집니다.</small></label>
          )}
          <div className={styles.cutTools}>
            <button type="button" className={styles.plain} onClick={onThumb} disabled={thumb}>{thumb ? '대표 그림입니다' : '대표 그림으로 쓰기'}</button>
            <label className={styles.plain} data-disabled={busy || undefined}><ImageUp size={17} aria-hidden="true" />그림 바꾸기
              <input type="file" accept="image/png,image/jpeg,image/webp,image/gif" disabled={busy} onChange={(event) => { const file = event.currentTarget.files?.[0]; event.currentTarget.value = ''; if (file) onReplace(file); }} />
            </label>
            <button type="button" className={styles.plain} onClick={onRemove}><Trash2 size={17} aria-hidden="true" />컷 지우기</button>
          </div>
        </div>
      </div>
    </div>
  );
}
