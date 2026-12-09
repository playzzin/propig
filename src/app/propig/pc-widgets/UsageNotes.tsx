'use client';

import { useState } from 'react';
import type { PcUsage } from './pcSnapshot';
import styles from './PcWidgetBoard.module.css';

type Props = { action: (target: string) => void; waiting: boolean; usage: PcUsage | null };

export function UsageNotes({ action, waiting, usage }: Props) {
  const saved = usage?.providers.find(p => p.id === 'antigravity' && p.status === 'MANUAL');
  const [shortDraft, setShort] = useState<string | null>(null);
  const [weeklyDraft, setWeekly] = useState<string | null>(null);
  const short = shortDraft ?? String(saved?.short ?? '');
  const weekly = weeklyDraft ?? String(saved?.weekly ?? '');
  return <details className={styles.settings}>
    <summary>Gemini 사용량 직접 기록</summary>
    <p>Gemini의 Antigravity 한도 화면에 5시간 또는 주간 잔여율이 표시되면 해당 값만 기록하세요. 최근 자동 측정이 있으면 그 값을 표시합니다.</p>
    <form className={styles.note} onSubmit={e => { e.preventDefault(); action('note/antigravity/'+(short || '-')+'/'+(weekly || '-')); }}>
      <label>5시간 잔여 (%)<input type="number" min="0" max="100" step="any" value={short} onChange={e => setShort(e.target.value)}/></label>
      <label>주간 잔여 (%)<input type="number" min="0" max="100" step="any" value={weekly} onChange={e => setWeekly(e.target.value)}/></label>
      <button disabled={waiting || (!short && !weekly)}>잔여량 저장</button>
      <button type="button" disabled={waiting} onClick={() => { setShort(''); setWeekly(''); action('note/antigravity/-/-'); }}>기록 비우기</button>
    </form>
  </details>;
}
